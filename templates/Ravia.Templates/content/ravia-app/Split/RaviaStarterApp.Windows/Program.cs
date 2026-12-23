using Ravia;
using Ravia.Host;
using RaviaStarterApp;

bool warmupOnly = Array.Exists(args, static a => string.Equals(a, "--warmup-shader-cache", StringComparison.Ordinal));
if (warmupOnly)
{
    return RaviaApp.WarmupShaderCache();
}

bool smokeCheck = Array.Exists(args, static a => string.Equals(a, "--smoke-check", StringComparison.Ordinal));
var (root, shell, overlays) = AppBootstrap.CreateShell();
using var shellScope = shell;
using var overlaysScope = overlays;

var options = new WindowOptions(
    Title: "RaviaStarterApp",
    LogicalWidth: 1024f,
    LogicalHeight: 680f,
    SmokeCheckMode: smokeCheck,
    FocusRingMode: FocusRingMode.ExplicitOnly);

var scene = new ComponentScene<AppShell>(root);
return RaviaApp.Run(options, scene);
