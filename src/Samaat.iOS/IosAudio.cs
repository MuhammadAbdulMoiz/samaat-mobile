using AVFoundation;
using AVKit;
using CoreGraphics;
using Foundation;
using Samaat.Core.Diagnostics;
using Samaat.Platform.Apple;
using UIKit;

namespace Samaat.iOS;

/// <summary>The Bluetooth outputs in AVAudioSession's current route.</summary>
internal sealed class IosAudioRoute : IAudioRoute
{
    private readonly AVAudioSession _session = AVAudioSession.SharedInstance();
    private readonly NSObject _observer;

    public IosAudioRoute()
    {
        // Ambient mixes with whatever plays, so becoming active to hear about route changes stops nobody's music.
        if (_session.SetCategory(AVAudioSessionCategory.Ambient) is { } category)
        {
            SamaatLog.Warn("iPhone audio", $"Choosing the audio category: {category.LocalizedDescription}");
        }

        if (_session.SetActive(true) is { } active)
        {
            SamaatLog.Warn("iPhone audio", $"Following the audio output: {active.LocalizedDescription}");
        }

        _observer = AVAudioSession.Notifications.ObserveRouteChange((_, _) => Changed?.Invoke(this, EventArgs.Empty));
    }

    public IReadOnlyList<RouteOutput> BluetoothOutputs =>
        [.. _session.CurrentRoute.Outputs
            .Where(o => o.PortType == AVAudioSession.PortBluetoothA2DP || o.PortType == AVAudioSession.PortBluetoothHfp || o.PortType == AVAudioSession.PortBluetoothLE)
            .Select(o => new RouteOutput(o.UID, o.PortName))];

    public event EventHandler? Changed;
}

/// <summary>Tells the person, over whatever page is open, what to tap; it goes away by itself once that happened.</summary>
internal sealed class IosAudioPrompt : IAudioPrompt
{
    private UIAlertController? _alert;
    private AVRoutePickerView? _picker;

    public void AskToConnect(string name) => Show(
        $"Connect {name}",
        $"Choose {name} in the iPhone's audio outputs. If they aren't there, open Control Centre, touch and hold the Bluetooth button and tap them. Samaat waits here.",
        withOutputs: true);

    public void AskToDisconnect(string name) => Show(
        $"Disconnect {name}",
        $"Open Control Centre, touch and hold the Bluetooth button and tap {name}. Samaat waits here.",
        withOutputs: false);

    public void Dismiss() => UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
    {
        _alert?.DismissViewController(true, null);
        _alert = null;
        _picker?.RemoveFromSuperview();
        _picker = null;
    });

    private void Show(string title, string message, bool withOutputs) => UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
    {
        if (UIApplication.SharedApplication.Delegate is not AppDelegate { Window.RootViewController: { } root })
        {
            return;
        }

        _alert = UIAlertController.Create(title, message, UIAlertControllerStyle.Alert);
        if (withOutputs)
        {
            _alert.AddAction(UIAlertAction.Create("Show audio outputs", UIAlertActionStyle.Default, _ => OpenOutputs(root.View!)));
        }

        _alert.AddAction(UIAlertAction.Create("OK", UIAlertActionStyle.Cancel, null));
        root.PresentViewController(_alert, true, null);
    });

    /// <summary>Apple's own output list opens only from its button, so the button is placed out of sight and pressed.</summary>
    private void OpenOutputs(UIView host)
    {
        _picker?.RemoveFromSuperview();
        _picker = new AVRoutePickerView(new CGRect(0, 0, 1, 1)) { Alpha = 0.02f, PrioritizesVideoDevices = false };
        host.AddSubview(_picker);
        _picker.Subviews.OfType<UIButton>().FirstOrDefault()?.SendActionForControlEvents(UIControlEvent.TouchUpInside);
    }
}
