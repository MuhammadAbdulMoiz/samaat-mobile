using Avalonia;
using Avalonia.iOS;
using Foundation;
using Samaat.Mobile;
using UIKit;

namespace Samaat.iOS;

[Register("AppDelegate")]
public sealed class AppDelegate : AvaloniaAppDelegate<MobileApp>
{
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        MobileApp.RuntimeFactory = IosHost.Get;
        return base.CustomizeAppBuilder(builder).WithInterFont();
    }
}

/// <summary>
/// Puts the window Avalonia made at launch into the app's scene. Avalonia 11.3 knows nothing of scenes, and iOS 27 stops
/// apps that don't use them. Coming back on screen also lands here.
/// </summary>
[Register("SceneDelegate")]
public sealed class SceneDelegate : UIResponder, IUIWindowSceneDelegate
{
    [Export("window")]
    public UIWindow? Window { get; set; }

    [Export("scene:willConnectToSession:options:")]
    public void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions connectionOptions)
    {
        if (scene is not UIWindowScene windowScene || UIApplication.SharedApplication.Delegate is not AppDelegate { Window: { } window })
        {
            return;
        }

        window.WindowScene = windowScene;
        window.Frame = windowScene.CoordinateSpace.Bounds;
        Window = window;
        window.MakeKeyAndVisible();

        // An iPhone goes back with a swipe from the left edge; Avalonia passes no such gesture on.
        var swipe = new UIScreenEdgePanGestureRecognizer(g =>
        {
            if (g.State == UIGestureRecognizerState.Recognized)
            {
                MobileApp.Shell?.GoBack();
            }
        })
        { Edges = UIRectEdge.Left };
        window.AddGestureRecognizer(swipe);
    }

    [Export("sceneDidBecomeActive:")]
    public void DidBecomeActive(UIScene scene) => IosHost.CameBack();
}
