using Ravia.Host;
using Ravia.Samples.M2a;

if (args.Contains("--warmup-shader-cache", StringComparer.Ordinal))
{
    return RaviaApp.WarmupShaderCache();
}

bool smokeCheck = args.Contains("--smoke-check", StringComparer.Ordinal);
var options = new WindowOptions(
    Title: "Ravia UI — M2a Core Interactive Controls",
    LogicalWidth: 960f,
    LogicalHeight: 620f,
    SmokeCheckMode: smokeCheck,
    SmokeCheckOptions: smokeCheck
        ? new SmokeCheckOptions(
            AwaitInitialImages: false,
            MaxExpectedDrawCalls: 1,
            MaxIdleFootprintMiB: 50.0,
            MaxActiveFootprintMiB: 60.0,
            VerifyAggressiveImageTrim: false)
        : null);

return RaviaApp.Run(options, new ComponentScene<App>(new App()));
