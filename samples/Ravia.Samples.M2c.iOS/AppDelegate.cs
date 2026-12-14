using Ravia.Audio.Apple;
using Ravia.Billing.Apple;
using Ravia.Bridge;
using Ravia.Bridge.MauiEssentials;
using Ravia.Camera.Apple;
using Ravia.Host;
using Ravia.Host.iOS;
using Ravia.PushNotifications.Apple;
using Ravia.Samples.M2c.Shared;
using Ravia.WebView.Apple;

namespace Ravia.Samples.M2c.iOS;

/// <summary>Bare net11.0-ios application delegate booting the shared M2c showcase.</summary>
[Register("AppDelegate")]
public sealed class AppDelegate : IosRaviaAppDelegate
{
    /// <inheritdoc />
    protected override void ConfigureBackgroundTasks(IBackgroundTaskRegistry registry)
    {
        registry.RegisterHandler(MediaLabLifecycle.RefreshTaskId, static (_, _) =>
            ValueTask.FromResult(BackgroundTaskExecutionResult.Completed));
        registry.RegisterHandler(MediaLabLifecycle.ProcessingTaskId, static (_, _) =>
            ValueTask.FromResult(BackgroundTaskExecutionResult.Completed));
    }

    /// <inheritdoc />
    protected override IRaviaScene CreateScene() => new ComponentScene<App>(new App());

    /// <summary>Creates a standalone AutoLayout-ready embedded <see cref="Ravia.Host.iOS.RaviaView"/> preview for UIKit modals.</summary>
    public static Ravia.Host.iOS.RaviaView CreateEmbeddedPreviewView() =>
        Ravia.Host.iOS.RaviaView.Create<MediaLabLifecycle>(
            CGRect.Empty,
            configure: static b => b.UseTheme(followMode: ThemeFollowMode.System));

    /// <inheritdoc />
    protected override Func<IBridgeHostContext, IRaviaBridge> BridgeFactory => static context =>
    {
        IRaviaBridge bridge = MauiEssentialsBridge.CreateDefault(context);
        if (bridge is RaviaBridgeServices services)
        {
            _ = services.RegisterAppleWebView();
            _ = services.RegisterAppleCamera();
            _ = services.RegisterAppleAudio(context);
            _ = services.RegisterAppleBilling(context);
            _ = services.RegisterApplePushNotifications(context);
            _ = services.RegisterIosRestoration(context);
            _ = services.RegisterIosBackgroundTasks();
            _ = services.RegisterNativeView<NativeShowcaseProps>(
                NativeShowcaseProps.ViewKey,
                static () => new IosNativeShowcaseAdapter());
        }

        return bridge;
    };
}
