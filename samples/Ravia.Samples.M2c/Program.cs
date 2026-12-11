using Ravia.Host;
using Ravia.Samples.M2c.Shared;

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
    BridgeFactory: smokeCheck ? null : MacOsBridge.CreateDefault);

var scene = new ComponentScene<App>(new App());
return RaviaApp.Run(options, scene);
