using Ravia.Host;
using Ravia.Samples.M3b;
using Ravia.Video;
using Ravia.Video.Apple;

AppleRaviaVideo.RegisterAsDefaultPlatformFactory();

bool warmupOnly = Array.Exists(args, static a => string.Equals(a, "--warmup-shader-cache", StringComparison.Ordinal));
if (warmupOnly)
{
    return RaviaApp.WarmupShaderCache();
}

bool smokeCheck = Array.Exists(args, static a => string.Equals(a, "--smoke-check", StringComparison.Ordinal));
string? cliVideoPath = Array.Find(args, static a => !string.IsNullOrWhiteSpace(a) && !a.StartsWith("--", StringComparison.Ordinal));
var options = new WindowOptions(
    Title: "Ravia UI — M3b Zero-Copy <Video> & <NativeHost>",
    LogicalWidth: 1024f,
    LogicalHeight: 680f,
    SmokeCheckMode: smokeCheck,
    MaxVideoBytes: 64UL * 1024 * 1024,
    BridgeFactory: MacOsBridge.CreateDefault,
    VideoPlayerFactory: RaviaVideo.CreateDefaultFactory,
    SmokeCheckOptions: smokeCheck
        ? new SmokeCheckOptions(
            AwaitInitialImages: false,
            MaxExpectedDrawCalls: 4,
            MaxIdleFootprintMiB: 62.0,
            MaxActiveFootprintMiB: 70.0,
            VerifyAggressiveImageTrim: false)
        : null);

var root = smokeCheck
    ? new App(initialSource: "synthetic://nv12", initialPlaying: false)
    : new App(initialSource: cliVideoPath);
var scene = new ComponentScene<App>(root);
return RaviaApp.Run(options, scene);
