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
    protected override IRaviaScene CreateScene() => new ComponentScene<App>(new App());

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
        }

        return bridge;
    };
}
