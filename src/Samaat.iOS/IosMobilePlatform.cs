using CoreBluetooth;
using Foundation;
using Samaat.Core.Diagnostics;
using Samaat.Core.Platform;
using Samaat.Mobile.Diagnostics;
using Samaat.Mobile.Runtime;
using UIKit;
using UserNotifications;

namespace Samaat.iOS;

/// <summary>What only iOS can do for the shared UI.</summary>
internal sealed class IosMobilePlatform(IosBleRadio radio) : IMobilePlatform
{
    public string Name => "ios";

    public PhoneWording Words => PhoneWording.IPhone;

    /// <summary>Apple lets no app end a headphone link; the person does it in Control Centre or Settings.</summary>
    public bool CanDisconnect => false;

    public async Task<bool> RequestPermissionsAsync()
    {
        // iOS asks once, by itself, the first time Bluetooth is used. After a refusal only Settings can change it.
        if (CBManager.Authorization == CBManagerAuthorization.NotDetermined)
        {
            await radio.AskAsync();
        }
        else if (radio.Blocker is not null)
        {
            OpenBluetoothSettings();
        }

        return radio.Blocker is null;
    }

    public async Task<NotificationPermission> RequestNotificationPermissionAsync()
    {
        try
        {
            var (granted, _) = await UNUserNotificationCenter.Current.RequestAuthorizationAsync(UNAuthorizationOptions.Alert | UNAuthorizationOptions.Sound);
            return granted ? NotificationPermission.Granted : NotificationPermission.Denied;
        }
        catch (Exception ex)
        {
            MobileLog.Error("Asking to show notifications", ex);
            return NotificationPermission.Denied;
        }
    }

    public bool PrefersReducedMotion => UIAccessibility.IsReduceMotionEnabled;

    /// <summary>The iPhone's text size, as body text's size over its usual 17 points.</summary>
    public double FontScale => TextSize;

    internal static double TextSize => Math.Clamp(UIFontMetrics.DefaultMetrics.GetScaledValue(17) / 17.0, FontScaling.MinScale, FontScaling.MaxScale);

    /// <summary>Apple lets an app open only its own page in Settings; Bluetooth is one step back from there.</summary>
    public void OpenBluetoothSettings() => UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
        UIApplication.SharedApplication.OpenUrl(new NSUrl(UIApplication.OpenSettingsUrlString), new UIApplicationOpenUrlOptions(), null));

    public void KeepLinkAlive(bool enabled)
    {
        // iOS pauses an app that isn't on screen, and has no permission for this. The link comes back with the app.
    }
}

/// <summary>Battery alerts as iPhone notifications, also while Samaat is on screen.</summary>
internal sealed class IosNotifier : UNUserNotificationCenterDelegate, INotifier
{
    public IosNotifier() => UNUserNotificationCenter.Current.Delegate = this;

    public void Show(string title, string body)
    {
        try
        {
            using var content = new UNMutableNotificationContent { Title = title, Body = body, Sound = UNNotificationSound.Default };
            using var request = UNNotificationRequest.FromIdentifier(Guid.NewGuid().ToString(), content, null);
            UNUserNotificationCenter.Current.AddNotificationRequest(request, error =>
            {
                if (error is not null)
                {
                    SamaatLog.Warn("Notifications", $"Showing a notification: {error.LocalizedDescription}");
                }
            });
        }
        catch (Exception ex)
        {
            MobileLog.Error("Showing a notification", ex);
        }
    }

    public override void WillPresentNotification(UNUserNotificationCenter center, UNNotification notification, Action<UNNotificationPresentationOptions> completionHandler) =>
        completionHandler(UNNotificationPresentationOptions.Banner | UNNotificationPresentationOptions.List | UNNotificationPresentationOptions.Sound);
}
