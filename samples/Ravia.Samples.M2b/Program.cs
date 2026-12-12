using Ravia.Bridge;
using Ravia.Host;
using Ravia.Samples.M2b;

bool warmupOnly = Array.Exists(args, static a => string.Equals(a, "--warmup-shader-cache", StringComparison.Ordinal));
if (warmupOnly)
{
    return RaviaApp.WarmupShaderCache();
}

bool smokeCheck = Array.Exists(args, static a => string.Equals(a, "--smoke-check", StringComparison.Ordinal));
var options = new WindowOptions(
    Title: "Ravia UI — M2b Bridge & Accessibility",
    LogicalWidth: 960f,
    LogicalHeight: smokeCheck ? 620f : 660f,
    SmokeCheckMode: smokeCheck,
    BridgeFactory: MacOsBridge.CreateDefault,
    MinLogicalWidth: 640f,
    MinLogicalHeight: 420f,
    EnableFileDrop: !smokeCheck,
    ShutdownMode: WindowShutdownMode.OnLastWindowClose);

var scene = new ComponentScene<App>(new App(smokeCheck));
return RaviaApp.Run(options, scene);
