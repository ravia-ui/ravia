using Ravia.Bridge;
using Ravia.Bridge.MauiEssentials;
using Ravia.Host;
using Ravia.Host.iOS;
using Ravia.Samples.M2c.Shared;

namespace Ravia.Samples.M2c.iOS;

/// <summary>Bare net11.0-ios application delegate booting the shared M2c showcase.</summary>
[Register("AppDelegate")]
public sealed class AppDelegate : IosRaviaAppDelegate
{
    /// <inheritdoc />
    protected override IRaviaScene CreateScene() => new ComponentScene<App>(new App());

    /// <inheritdoc />
    protected override Func<IBridgeHostContext, IRaviaBridge> BridgeFactory => MauiEssentialsBridge.CreateDefault;
}
