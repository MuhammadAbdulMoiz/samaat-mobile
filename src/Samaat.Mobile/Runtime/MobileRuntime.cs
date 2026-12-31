using Samaat.Core.Devices;
using Samaat.Core.Platform;
using Samaat.Core.Profiles;
using Samaat.Core.Settings;
using Samaat.Handoff;
using Samaat.Handoff.Bluetooth;
using Samaat.Handoff.Discovery;
using Samaat.Handoff.Moving;
using Samaat.Handoff.Storage;

namespace Samaat.Mobile.Runtime;

/// <summary>What only the phone's OS can do. Android implements it; the simulator and tests use <see cref="NoMobilePlatform"/>.</summary>
/// <summary>The answer to "may Samaat show notifications?".</summary>
public enum NotificationPermission
{
    Granted,
    Denied,
    Unavailable,
}

public interface IMobilePlatform
{
    /// <summary>"android", "simulator", …: shown on the computer.</summary>
    string Name { get; }

    /// <summary>Asks for the Bluetooth and notification permissions. True when Samaat can use Bluetooth.</summary>
    Task<bool> RequestPermissionsAsync();

    void OpenBluetoothSettings();

    /// <summary>
    /// The phone lets Samaat end the earbuds' link itself. Where it doesn't, the page says so up front
    /// (<see cref="PhoneWording.DisconnectYourself"/>) instead of offering a button that can't keep its word.
    /// </summary>
    bool CanDisconnect => true;

    /// <summary>Keeps the computer link alive while the app is in the background (Android: a foreground service).</summary>
    void KeepLinkAlive(bool enabled);

    /// <summary>
    /// The phone asks apps to remove animations (Android: "Remove animations" in accessibility settings, which sets the
    /// animator duration scale to 0). Read again whenever the app comes back to the foreground.
    /// </summary>
    bool PrefersReducedMotion => false;

    /// <summary>The sentences that depend on what this phone lets an app do.</summary>
    PhoneWording Words => PhoneWording.Android;

    /// <summary>Android's "Font size" setting as a multiplier (1 = default). Avalonia ignores it, so <see cref="FontScaling"/> applies it.</summary>
    double FontScale => 1.0;

    /// <summary>
    /// Asks to show notifications (Android 13+ needs the user's yes). <see cref="NotificationPermission.Unavailable"/>
    /// means there is no screen to ask from right now; ask again when the app is next on screen.
    /// </summary>
    Task<NotificationPermission> RequestNotificationPermissionAsync();
}

public sealed class NoMobilePlatform : IMobilePlatform
{
    public string Name => "simulator";

    /// <summary>The preview, the iPhone simulator and tests set it to the phone they stand in for.</summary>
    public PhoneWording Words { get; set; } = PhoneWording.Android;

    public int PermissionRequests { get; private set; }

    public int SettingsOpened { get; private set; }

    public int NotificationRequests { get; private set; }

    /// <summary>What the next notification request answers; tests set it.</summary>
    public NotificationPermission NotificationResult { get; set; } = NotificationPermission.Granted;

    public Task<NotificationPermission> RequestNotificationPermissionAsync()
    {
        NotificationRequests++;
        return Task.FromResult(NotificationResult);
    }

    /// <summary>Tests and the preview clear it to stand in for a phone that leaves disconnecting to the person.</summary>
    public bool CanDisconnect { get; set; } = true;

    /// <summary>Tests and the preview set it to stand in for the phone's "Remove animations" setting.</summary>
    public bool PrefersReducedMotion { get; set; }

    /// <summary>Tests and the preview set it to stand in for the phone's font size setting.</summary>
    public double FontScale { get; set; } = 1.0;

    public Task<bool> RequestPermissionsAsync()
    {
        PermissionRequests++;
        return Task.FromResult(true);
    }

    public void OpenBluetoothSettings() => SettingsOpened++;

    public void KeepLinkAlive(bool enabled)
    {
    }
}

/// <summary>
/// Everything the phone app runs, once per process: the device registry, the phone's audio link and the computer link.
/// On Android the foreground service and the activity share it, so the link outlives the screen.
/// </summary>
public sealed class MobileRuntime : IAsyncDisposable
{
    private int _started;
    private readonly BatteryAlertWatcher _watcher;

    public MobileRuntime(
        IReadOnlyList<IDeviceSource> sources,
        IPhoneAudioLink audio,
        PeerStore store,
        string phoneName,
        IBeaconListener beacons,
        IMobilePlatform platform,
        TimeProvider? time = null,
        PhoneLinkClientOptions? clientOptions = null,
        DeviceProfileDb? profiles = null,
        SettingsStore? settings = null,
        INotifier? notifier = null,
        IBluetoothLink? bluetooth = null)
    {
        Profiles = profiles ?? DeviceProfileDb.Empty;
        Settings = settings;
        Looks = new ArtworkChoices(settings);
        Pictures = settings is null ? null : new UI.OwnPictures(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settings.Path))!, "pictures"));
        Alerts = new BatteryAlertSettings(settings);
        Time = time ?? TimeProvider.System;
        Registry = new DeviceRegistry(sources);
        _watcher = new BatteryAlertWatcher(Registry, Alerts, notifier ?? new NoNotifier());
        Audio = audio;
        Platform = platform;
        PhoneName = phoneName;
        Computer = new PhoneLinkClient(store, phoneName, new PhoneAgent(audio), beacons, Time, clientOptions, bluetooth);
    }

    /// <summary>The settings file, or null when the app runs without one (tests, simulator).</summary>
    public SettingsStore? Settings { get; }

    public DeviceRegistry Registry { get; }

    /// <summary>The devices/ profiles: model names and the desktop's artwork photos.</summary>
    public DeviceProfileDb Profiles { get; }

    /// <summary>The artwork look picked per device ("Change look"), as on the desktop.</summary>
    public ArtworkChoices Looks { get; }

    /// <summary>The pictures people took of their own earbuds, next to the settings file; null without one.</summary>
    public UI.OwnPictures? Pictures { get; }

    /// <summary>Opens a picture by the path its profile gives; a phone whose pictures stay packed in the app sets its own.</summary>
    public Func<string, Stream> OpenPicture { get; init; } = File.OpenRead;

    /// <summary>
    /// Makes sure a model's `.shape` file is there to be read as a file, and says whether it is. A phone whose devices/ stay
    /// packed in the app unpacks this one, when its model is first shown.
    /// </summary>
    public Func<string, bool> UnpackShape { get; init; } = File.Exists;

    /// <summary>Whether this phone is fast enough to turn the models.</summary>
    public ModelSpeed Models { get; init; } = new();

    /// <summary>Asks for a picture; set by the main view, which knows the phone's picker. Null as an answer is no picture.</summary>
    public Func<Task<Stream?>>? PickPicture { get; set; }

    /// <summary>The battery-alert choices: thresholds, the case, system notifications.</summary>
    public BatteryAlertSettings Alerts { get; }

    public IPhoneAudioLink Audio { get; }

    public PhoneLinkClient Computer { get; }

    public IMobilePlatform Platform { get; }

    public string PhoneName { get; }

    public TimeProvider Time { get; }

    /// <summary>Starts discovery and the computer link. Safe to call more than once.</summary>
    public async Task StartAsync()
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            Computer.Wake();
            return;
        }

        Computer.Start();
        await Registry.RefreshAsync();
        _watcher.Start();
    }

    public async ValueTask DisposeAsync()
    {
        _watcher.Dispose();
        await Computer.DisposeAsync();
        await Registry.DisposeAsync();
    }
}

/// <summary>
/// The "Change look" choice per device, kept in <see cref="AppSettings.ArtworkChoices"/> like the desktop.
/// Without a settings file (tests, simulator) choices last until the app closes.
/// </summary>
public sealed class ArtworkChoices(SettingsStore? store)
{
    private readonly Dictionary<string, string> _choices = new(store?.Load().ArtworkChoices ?? new Dictionary<string, string>());

    public string? Get(string deviceId) => _choices.GetValueOrDefault(deviceId);

    public void Set(string deviceId, string? choice)
    {
        if (choice is null or ArtworkLook.Automatic)
        {
            _choices.Remove(deviceId);
        }
        else
        {
            _choices[deviceId] = choice;
        }

        if (store is not null)
        {
            store.Save(store.Load() with { ArtworkChoices = new Dictionary<string, string>(_choices) });
        }
    }
}
