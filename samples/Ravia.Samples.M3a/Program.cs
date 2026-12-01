using Ravia.Host;
using Ravia.Samples.M3a;

bool warmupOnly = Array.Exists(args, static a => string.Equals(a, "--warmup-shader-cache", StringComparison.Ordinal));
if (warmupOnly)
{
    return RaviaApp.WarmupShaderCache(new ComponentScene<App>(new App()));
}

bool smokeCheck = Array.Exists(args, static a => string.Equals(a, "--smoke-check", StringComparison.Ordinal));
var options = new WindowOptions(
    Title: "Ravia UI — M3a Extensible <GpuViewport>",
    LogicalWidth: 1024f,
    LogicalHeight: 680f,
    SmokeCheckMode: smokeCheck,
    MaxViewportBytes: 64UL * 1024 * 1024,
    SmokeCheckOptions: smokeCheck
        ? new SmokeCheckOptions(
            AwaitInitialImages: false,
            MaxExpectedDrawCalls: 3,
            MaxIdleFootprintMiB: 56.0,
            MaxActiveFootprintMiB: 64.0,
            VerifyAggressiveImageTrim: false)
        : null);

var scene = new ComponentScene<App>(new App());
return RaviaApp.Run(options, scene);
