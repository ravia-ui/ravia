using Ravia.Bridge;
using Ravia.Host;
using Ravia.Samples.M2c.Shared;
using Ravia.WebView.Apple;

bool warmupOnly = Array.Exists(args, static a => string.Equals(a, "--warmup-shader-cache", StringComparison.Ordinal));
if (warmupOnly)
{
    return RaviaApp.WarmupShaderCache();
}

bool smokeCheck = Array.Exists(args, static a => string.Equals(a, "--smoke-check", StringComparison.Ordinal));
var options = new WindowOptions(
    Title: "Ravia UI — M2c Mobile & Safe Area Showcase",
    LogicalWidth: 430f,
    LogicalHeight: 844f,
    SmokeCheckMode: smokeCheck,
    BridgeFactory: smokeCheck ? null : ComposeBridge);

var scene = new ComponentScene<App>(new App());
return RaviaApp.Run(options, scene);

static IRaviaBridge ComposeBridge(IBridgeHostContext context)
{
    IRaviaBridge bridge = MacOsBridge.CreateDefault(context);
    if (bridge is RaviaBridgeServices services)
    {
        _ = services.RegisterAppleWebView();
    }

    return bridge;
}
