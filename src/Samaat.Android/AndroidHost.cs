using Android.App;
using Android.Bluetooth;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Samaat.Core.Profiles;
using Samaat.Core.Settings;
using Samaat.Drivers;
using Samaat.Handoff.Storage;
using Samaat.Mobile.Diagnostics;
using Samaat.Mobile.Runtime;
using Samaat.Platform.Android;

namespace Samaat.Android;

/// <summary>
/// Builds the phone app's runtime once per process. The activity and the foreground service share it, so the computer
/// link keeps running when the screen goes away.
/// </summary>
internal static class AndroidHost
{
    private static readonly Lock Gate = new();
    private static MobileRuntime? _runtime;
    private static AndroidPhoneAudio? _audio;
    private static readonly HashSet<string> Unpacked = new(StringComparer.Ordinal);

    /// <summary>The activity while it's on screen; prompts and permission requests need it.</summary>
    public static Activity? Foreground { get; set; }

    public static AndroidPhoneAudio? Audio => _audio;

    public static MobileRuntime Get(Context context)
    {
        lock (Gate)
        {
            if (_runtime is not null)
            {
                return _runtime;
            }

            var app = context.ApplicationContext ?? context;
            // Errors the phone handles but mustn't hide: also to logcat, under the tag "Samaat".
            MobileLog.Written += line => global::Android.Util.Log.Warn("Samaat", line);
            var prompt = new AndroidUserPrompt(app, () => Foreground, Resource.Drawable.icon);
            _audio = new AndroidPhoneAudio(app, prompt);
            // The same devices/ folder as the desktop: driver catalog, model profiles and pictures.
            var (devices, packed) = ExtractDevices(app);
            // Every shipped driver (Jieli, Fast Pair, Bose) from the one list the desktop app and CLI use too.
            var registry = BuiltInDrivers.CreateRegistry(devices);
            var store = new PeerStore(Path.Combine(app.FilesDir!.AbsolutePath, "computers.json"));
            _runtime = new MobileRuntime(
                [new AndroidDeviceSource(app, _audio, registry)],
                _audio,
                store,
                PhoneName(app),
                new AndroidBeaconListener(app),
                new AndroidMobilePlatform(app, _audio),
                profiles: DeviceProfileDb.Load(devices, packed.Contains),
                settings: new SettingsStore(Path.Combine(app.FilesDir!.AbsolutePath, "settings.json")),
                notifier: new AndroidNotifier(app, Resource.Drawable.icon),
                bluetooth: new AndroidBluetoothLink(app, _audio))
            {
                // A bitmap reads back and forth in its file, which a packed one can't
                OpenPicture = path =>
                {
                    if (!packed.Contains(path))
                    {
                        return File.OpenRead(path); // the person's own picture
                    }

                    using var asset = app.Assets!.Open("devices" + path[devices.Length..]);
                    var copy = new MemoryStream();
                    asset.CopyTo(copy);
                    copy.Position = 0;
                    return copy;
                },
                // The reader of a 3D shape wants a file. One is a few kilobytes, and written anew once per start: an update can change it.
                UnpackShape = path =>
                {
                    if (!packed.Contains(path))
                    {
                        return false;
                    }

                    lock (Unpacked)
                    {
                        if (!Unpacked.Contains(path))
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                            using var asset = app.Assets!.Open("devices" + path[devices.Length..]);
                            using var file = File.Create(path);
                            asset.CopyTo(file);
                            Unpacked.Add(path); // last: one that failed halfway is written again
                        }
                    }

                    return true;
                },
            };
            return _runtime;
        }
    }

    /// <summary>
    /// Copies the JSON of the devices/ assets into app storage, so the desktop's file-based loaders work unchanged. It's
    /// rewritten on every start: it's small, and an update brings new models. The pictures and 3D shapes are over two thousand
    /// files, so they stay packed and are read from there when one is shown; <c>Packed</c> holds the paths they would have.
    /// </summary>
    private static (string Root, HashSet<string> Packed) ExtractDevices(Context context)
    {
        var root = Path.Combine(context.FilesDir!.AbsolutePath, "devices");
        var packed = new HashSet<string>(StringComparer.Ordinal);
        void Copy(string assetPath, string target)
        {
            foreach (var name in context.Assets?.List(assetPath) ?? [])
            {
                var child = $"{assetPath}/{name}";
                var destination = Path.Combine(target, name);
                if (name.EndsWith(".webp", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".shape", StringComparison.OrdinalIgnoreCase))
                {
                    packed.Add(destination);
                    if (File.Exists(destination))
                    {
                        File.Delete(destination); // earlier versions copied them out
                    }
                }
                else if (name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    Directory.CreateDirectory(target);
                    using var input = context.Assets!.Open(child);
                    using var output = File.Create(destination);
                    input.CopyTo(output);
                }
                else if (!name.Contains('.'))
                {
                    Copy(child, destination);
                }
            }
        }

        try
        {
            Copy("devices", root);
        }
        catch (Exception ex)
        {
            // A failed copy leaves what an earlier start extracted; the app still runs without models or photos.
            MobileLog.Error("Extracting the devices/ assets", ex);
        }

        return (root, packed);
    }

    /// <summary>The name the user gave the phone, as the computer will show it.</summary>
    private static string PhoneName(Context context)
    {
        var name = global::Android.Provider.Settings.Global.GetString(context.ContentResolver, "device_name");
        return string.IsNullOrWhiteSpace(name) ? $"{Build.Manufacturer} {Build.Model}".Trim() : name;
    }

    // Permission requests: the activity forwards results here.
    public const int PermissionRequestCode = 4711;
    private static TaskCompletionSource<bool>? _permission;

    // One request at a time: the start-up request and the notification check can overlap, and the second would
    // replace the first's completion source, leaving its caller waiting forever.
    private static readonly SemaphoreSlim PermissionGate = new(1, 1);

    /// <summary>True when all were granted, false when refused, null when no activity was on screen to ask from.</summary>
    public static async Task<bool?> RequestPermissionsAsync(string[] permissions)
    {
        if (permissions.Length == 0)
        {
            return false;
        }

        await PermissionGate.WaitAsync();
        try
        {
            if (Foreground is not { } activity)
            {
                return null;
            }

            var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _permission = pending;
            activity.RunOnUiThread(() => activity.RequestPermissions(permissions, PermissionRequestCode));
            return await pending.Task;
        }
        finally
        {
            PermissionGate.Release();
        }
    }

    public static void OnPermissionResult(int requestCode, Permission[] results)
    {
        if (requestCode == PermissionRequestCode)
        {
            _permission?.TrySetResult(results.All(r => r == Permission.Granted));
        }
    }
}

/// <summary>What only Android can do for the shared UI.</summary>
internal sealed class AndroidMobilePlatform(Context context, AndroidPhoneAudio audio) : IMobilePlatform
{
    public string Name => "android";

    public async Task<bool> RequestPermissionsAsync()
    {
        var wanted = new List<string>();
        if (OperatingSystem.IsAndroidVersionAtLeast(31))
        {
            // One question for both ("Nearby devices"). Without the second, Samaat works but can't find JBL and QCY controls.
            wanted.Add(global::Android.Manifest.Permission.BluetoothConnect);
            wanted.Add(global::Android.Manifest.Permission.BluetoothScan);
        }

        // Notifications are asked separately, only when battery alerts use them (RequestNotificationPermissionAsync).

        var missing = wanted.Where(p => context.CheckSelfPermission(p) != Permission.Granted).ToArray();
        if (missing.Length > 0)
        {
            await AndroidHost.RequestPermissionsAsync(missing);
        }

        audio.Refresh();
        return audio.Blocker is null;
    }

    /// <summary>Android 13+ asks before an app may post notifications; older versions allow them.</summary>
    public async Task<NotificationPermission> RequestNotificationPermissionAsync()
    {
        try
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(33)
                || context.CheckSelfPermission(global::Android.Manifest.Permission.PostNotifications) == Permission.Granted)
            {
                return NotificationPermission.Granted;
            }

            // The system dialog needs an activity on screen.
            if (AndroidHost.Foreground is null)
            {
                return NotificationPermission.Unavailable;
            }

            // The activity can leave between the check above and the request: that is "ask later", not a refusal.
            return await AndroidHost.RequestPermissionsAsync([global::Android.Manifest.Permission.PostNotifications]) switch
            {
                true => NotificationPermission.Granted,
                false => NotificationPermission.Denied,
                null => NotificationPermission.Unavailable,
            };
        }
        catch (Exception ex)
        {
            MobileLog.Error("Asking to show notifications", ex);
            return NotificationPermission.Denied;
        }
    }

    public bool CanDisconnect => audio.CanDisconnect;

    // "Remove animations" (accessibility) sets the animator duration scale to 0.
    public bool PrefersReducedMotion =>
        global::Android.Provider.Settings.Global.GetFloat(context.ContentResolver, global::Android.Provider.Settings.Global.AnimatorDurationScale, 1f) == 0f;

    // "Font size" in the phone's display settings; Avalonia 11.3 doesn't read it, so FontScaling applies it.
    public double FontScale =>
        Math.Clamp(context.Resources?.Configuration?.FontScale ?? 1f, (float)FontScaling.MinScale, (float)FontScaling.MaxScale);

    public void OpenBluetoothSettings()
    {
        var adapter = (context.GetSystemService(Context.BluetoothService) as BluetoothManager)?.Adapter;
        var action = adapter is { IsEnabled: false } ? BluetoothAdapter.ActionRequestEnable : global::Android.Provider.Settings.ActionBluetoothSettings;
        var intent = new Intent(action).AddFlags(ActivityFlags.NewTask);
        (AndroidHost.Foreground ?? context).StartActivity(intent);
    }

    public void KeepLinkAlive(bool enabled)
    {
        var intent = new Intent(context, typeof(LinkService));
        if (!enabled)
        {
            context.StopService(intent);
            return;
        }

        try
        {
            context.StartForegroundService(intent);
        }
        catch (Java.Lang.Exception ex)
        {
            // Not allowed right now (app in the background on Android 12+); the link still runs while the app is open.
            MobileLog.Error("Starting the link service", ex);
        }
    }
}
