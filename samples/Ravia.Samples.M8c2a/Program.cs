using Ravia.Audio.Apple;
using Ravia.Bridge;
using Ravia.Camera.Apple;
using Ravia.Host;
using Ravia.Samples.M8c2a;
using Ravia.WebView.Apple;

bool warmupOnly = Array.Exists(args, static a => string.Equals(a, "--warmup-shader-cache", StringComparison.Ordinal));
if (warmupOnly)
{
    return RaviaApp.WarmupShaderCache();
}

bool smokeCheck = Array.Exists(args, static a => string.Equals(a, "--smoke-check", StringComparison.Ordinal));
string? startUrl = Array.Find(args, static a => a.StartsWith("http", StringComparison.Ordinal));

// --tab=camera / --tab=audio opens that tab first (lets --smoke-check measure each tab's steady-state frames).
int startTab = Array.Exists(args, static a => string.Equals(a, "--tab=camera", StringComparison.Ordinal)) ? 1
    : Array.Exists(args, static a => string.Equals(a, "--tab=audio", StringComparison.Ordinal)) ? 2
    : 0;
var options = new WindowOptions(
    Title: "Ravia UI — M8c2a Media Lab (<WebView> overlay · <CameraView> capture · Ravia.Audio)",
    LogicalWidth: 960f,
    LogicalHeight: 720f,
    SmokeCheckMode: smokeCheck,
    BridgeFactory: smokeCheck ? null : ComposeBridge);

var scene = new ComponentScene<App>(new App(startUrl, startTab));
return RaviaApp.Run(options, scene);

// RaviaApp.Run has no plugin pipeline on desktop: compose the macOS bridge with the WKWebView, camera and audio adapters
// (lazy factories: the native frameworks load on first use).
static IRaviaBridge ComposeBridge(IBridgeHostContext context)
{
    IRaviaBridge bridge = MacOsBridge.CreateDefault(context);
    if (bridge is RaviaBridgeServices services)
    {
        _ = services.RegisterAppleWebView();
        _ = services.RegisterAppleCamera();
        _ = services.RegisterAppleAudio(context);
    }

    return bridge;
}
