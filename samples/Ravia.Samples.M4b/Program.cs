using Ravia.Controls;
using Ravia.Host;
using Ravia.Navigation;
using Ravia.Samples.M4b;

bool warmupOnly = Array.Exists(args, static a => string.Equals(a, "--warmup-shader-cache", StringComparison.Ordinal));
if (warmupOnly)
{
    return RaviaApp.WarmupShaderCache();
}

bool smokeCheck = Array.Exists(args, static a => string.Equals(a, "--smoke-check", StringComparison.Ordinal));
var routes = new RouteRegistry()
    .MapModule(new DemoRouteModule());

using var navigator = new NavigationController(routes, initialPath: "/");
using var overlays = new OverlayController();

var options = new WindowOptions(
    Title: "Ravia UI — M4b.2a Navigation, Adaptive Shells & Overlays",
    LogicalWidth: 1024f,
    LogicalHeight: 680f,
    SmokeCheckMode: smokeCheck,
    SmokeCheckOptions: smokeCheck
        ? new SmokeCheckOptions(
            AwaitInitialImages: false,
            MaxExpectedDrawCalls: 4,
            MaxIdleFootprintMiB: 56.0,
            MaxActiveFootprintMiB: 64.0,
            VerifyAggressiveImageTrim: false)
        : null);

var root = new M4bDemoShell
{
    Navigator = navigator,
    Overlays = overlays,
};
var scene = new ComponentScene<M4bDemoShell>(root);
return RaviaApp.Run(options, scene);
