using Foundation;
using Samaat.Core.Profiles;
using Samaat.Core.Settings;
using Samaat.Drivers;
using Samaat.Handoff.Storage;
using Samaat.Mobile;
using Samaat.Mobile.Diagnostics;
using Samaat.Mobile.Runtime;
using Samaat.Mobile.Simulation;
using Samaat.Platform.Apple;
using UIKit;

namespace Samaat.iOS;

/// <summary>Builds the iPhone app's runtime, once.</summary>
internal static class IosHost
{
    private static MobileRuntime? _runtime;
    private static AppleAudioLink? _audio;

    public static MobileRuntime Get() => _runtime ??= Create();

    private static MobileRuntime Create()
    {
        // Errors the app handles but mustn't hide: also to the iPhone's console.
        MobileLog.Written += line => Console.WriteLine($"Samaat: {line}");
#if SELF_CHECK
        SelfCheck.Start();
#endif
        // The simulator has no Bluetooth: show the simulated earbuds there, unless asked for the real thing.
        if (ObjCRuntime.Runtime.Arch == ObjCRuntime.Arch.SIMULATOR && Environment.GetEnvironmentVariable("SAMAAT_REAL") is null)
        {
#if SELF_CHECK
            return SelfCheck.CreateRuntime();
#else
            return SimulatedMobile.Create(platform: new NoMobilePlatform { Words = PhoneWording.IPhone });
#endif
        }

        // Library, not Documents: these are the app's own files, not the person's.
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Samaat");
        Directory.CreateDirectory(folder);
        // The pairing secrets are here. iOS encrypts an app's files and lets no other app in; this keeps them out of backups too.
        NSUrl.FromFilename(folder).SetResource(NSUrl.IsExcludedFromBackupKey, NSNumber.FromBoolean(true));

        var radio = new IosBleRadio();
        _audio = new AppleAudioLink(new IosAudioRoute(), radio, new IosAudioPrompt(), new KnownEarbuds(Path.Combine(folder, "earbuds.json")));
        return new MobileRuntime(
            // Every shipped driver, from the one list the desktop app and Android use too.
            [new AppleDeviceSource(_audio, radio, BuiltInDrivers.CreateRegistry(Devices))],
            _audio,
            new PeerStore(Path.Combine(folder, "computers.json")),
            // iOS 16 and later give apps "iPhone" instead of the name in Settings, unless Apple grants more.
            UIDevice.CurrentDevice.Name,
            new NetworkSweep(() => MobileApp.Shell is { IsComputer: true, Computer.IsPaired: false }),
            new IosMobilePlatform(radio),
            profiles: DeviceProfileDb.Load(Devices),
            settings: new SettingsStore(Path.Combine(folder, "settings.json")),
            notifier: new IosNotifier());
    }

    /// <summary>The device catalog, profiles and photos inside the app.</summary>
    public static string Devices => Path.Combine(NSBundle.MainBundle.ResourcePath ?? AppContext.BaseDirectory, "devices");

    /// <summary>Samaat is on screen again: iOS paused it meanwhile, so look at everything that may have changed.</summary>
    public static void CameBack()
    {
        _audio?.Refresh();
        _runtime?.Computer.Wake();
        MobileApp.Shell?.RefreshMotion();
        MobileApp.Shell?.RefreshFontScale();
        // Alerts are about earbuds, so iOS's question waits until there are some; two questions at the first start help nobody.
        if (_audio is { Blocker: null, Earbuds.Count: > 0 })
        {
            MobileApp.Shell?.CheckNotificationPermission();
        }
    }
}
