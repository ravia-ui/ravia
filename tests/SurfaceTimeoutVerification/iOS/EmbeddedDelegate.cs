#if EMBEDDED
using Ravia.Host;
using Panel = Ravia.Host.iOS.RaviaView;

namespace Ravia.Verification.Timeout;

/// <summary>Starts the UIKit embedded panel scene.</summary>
[Register("TimeoutEmbeddedDelegate")]
public sealed class EmbeddedDelegate : UIApplicationDelegate
{
    /// <inheritdoc />
    public override UISceneConfiguration GetConfiguration(UIApplication application,
        UISceneSession connectingSceneSession, UISceneConnectionOptions options) =>
        new("Default Configuration", connectingSceneSession.Role)
        {
            DelegateType = typeof(PanelScene)
        };
}

/// <summary>Owns the embedded window and forwards scene lifecycle.</summary>
[Preserve(AllMembers = true)]
[Register("TimeoutPanelScene")]
public sealed class PanelScene : UIWindowSceneDelegate
{
    /// <inheritdoc />
    public override UIWindow? Window { get; set; }
    private PanelController? _controller;

    /// <inheritdoc />
    public override void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions connectionOptions)
    {
        if (scene is not UIWindowScene windowScene) return;
        _controller = new PanelController();
        Window = new UIWindow(windowScene) { RootViewController = _controller };
        Window.MakeKeyAndVisible();
    }

    /// <inheritdoc />
    public override void DidEnterBackground(UIScene scene) => _controller?.Panel?.Pause();
    /// <inheritdoc />
    public override void WillEnterForeground(UIScene scene) => _controller?.Panel?.Resume();

    /// <inheritdoc />
    public override void DidDisconnect(UIScene scene)
    {
        _controller?.Detach();
        if (Window is not null) Window.RootViewController = null;
        _controller?.Dispose();
        _controller = null;
        Window?.Dispose();
        Window = null;
    }
}

internal sealed class PanelController : UIViewController
{
    internal Panel? Panel { get; private set; }

    /// <inheritdoc />
    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        Panel = Ravia.Host.iOS.RaviaView.Create<RecoveryRoot>(CGRect.Empty,
            options: new RaviaViewOptions(EnableNativeHostUnderlay: true));
        View!.AddSubview(Panel);
    }

    /// <inheritdoc />
    public override void ViewDidLayoutSubviews()
    {
        base.ViewDidLayoutSubviews();
        if (Panel is not null) Panel.Frame = View!.Bounds;
    }

    internal void Reattach()
    {
        if (Panel is null) return;
        Panel.RemoveFromSuperview();
        Panel.Frame = CGRect.Empty;
        View!.AddSubview(Panel);
        View.SetNeedsLayout();
    }

    internal void Detach()
    {
        Panel?.RemoveFromSuperview();
        Panel?.Dispose();
        Panel = null;
    }
}
#endif
