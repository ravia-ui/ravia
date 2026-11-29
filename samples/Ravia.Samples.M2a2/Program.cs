using Ravia.Host;
using Ravia.Samples.M2a2;

bool warmupOnly = Array.Exists(args, static a => string.Equals(a, "--warmup-shader-cache", StringComparison.Ordinal));
if (warmupOnly)
{
    return RaviaApp.WarmupShaderCache();
}

bool smokeCheck = Array.Exists(args, static a => string.Equals(a, "--smoke-check", StringComparison.Ordinal));
var options = new WindowOptions(
    Title: "Ravia UI — M2a.2 Bounded Images & macOS IME",
    LogicalWidth: 1120f,
    LogicalHeight: 760f,
    SmokeCheckMode: smokeCheck,
    MaxImageCacheBytes: 48UL * 1024 * 1024,
    SmokeCheckOptions: smokeCheck
        ? new SmokeCheckOptions(
            AwaitInitialImages: true,
            MaxExpectedDrawCalls: 4,
            MaxIdleFootprintMiB: 80.0,
            MaxActiveFootprintMiB: 85.0,
            VerifyAggressiveImageTrim: true)
        : null,
    ImageFetcherFactory: HttpImageFetcher.CreateDefault);

var scene = new ComponentScene<App>(new App());
return RaviaApp.Run(options, scene);
