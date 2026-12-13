using Ravia.Host;
using Ravia.Samples.M10.Shared;

bool warmupOnly = Array.Exists(args, static a => string.Equals(a, "--warmup-shader-cache", StringComparison.Ordinal));
if (warmupOnly)
{
    return RaviaApp.WarmupShaderCache();
}

bool smokeCheck = Array.Exists(args, static a => string.Equals(a, "--smoke-check", StringComparison.Ordinal));
var options = new WindowOptions(
    Title: "Ravia UI — M10.0 Ravia.Three pre-wave seams",
    LogicalWidth: 960f,
    LogicalHeight: 540f,
    SmokeCheckMode: smokeCheck,
    SmokeCheckOptions: smokeCheck
        ? new SmokeCheckOptions(
            AwaitInitialImages: false,
            MaxExpectedDrawCalls: 8,
            MaxIdleFootprintMiB: 90.0,
            MaxActiveFootprintMiB: 96.0,
            VerifyAggressiveImageTrim: false)
        : null);

var scene = new ComponentScene<PrewaveSeams>(new PrewaveSeams());
return RaviaApp.Run(options, scene);
