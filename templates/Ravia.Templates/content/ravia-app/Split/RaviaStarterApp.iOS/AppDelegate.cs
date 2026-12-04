using Ravia.Bridge;
using Ravia.Bridge.MauiEssentials;
using Ravia.Host;
using Ravia.Host.iOS;
using RaviaStarterApp;

namespace RaviaStarterApp.iOS;

[Register("AppDelegate")]
public sealed class AppDelegate : IosRaviaAppDelegate
{
    protected override IRaviaScene CreateScene()
    {
        var (root, _, _) = AppBootstrap.CreateShell();
        root.OwnsControllers = true;
        return new ComponentScene<AppShell>(root);
    }

    protected override Func<IBridgeHostContext, IRaviaBridge> BridgeFactory => MauiEssentialsBridge.CreateDefault;
}
