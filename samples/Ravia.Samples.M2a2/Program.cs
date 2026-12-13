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
            MaxIdleFootprintMiB: 86.0,
            MaxActiveFootprintMiB: 91.0,
            VerifyAggressiveImageTrim: true)
        : null,
    ImageFetcherFactory: static () => new DelayedDemoImageFetcher(HttpImageFetcher.CreateDefault()));

var app = new App();
var scene = new ComponentScene<App>(app);
app.AttachHost(scene.DiagnosticsComponentHost);
return RaviaApp.Run(options, scene);
