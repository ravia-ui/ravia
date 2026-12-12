using Ravia.Bridge;
using Ravia.Host;
using Ravia.Samples.M3a;

bool checkBundle = Array.Exists(args, static a => string.Equals(a, "--check-bundle", StringComparison.Ordinal));
if (checkBundle)
{
    IRaviaBridge bridge = MacOsBridge.CreateDefault(new BundleProbeContext());
    bool supported = bridge.Notifications.IsSupported;
    Console.WriteLine(supported ? "bundle-notifications-supported=true" : "bundle-notifications-supported=false");
    return supported ? 0 : 1;
}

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

file sealed class BundleProbeContext : IBridgeHostContext
{
    public nint WindowHandle => 0;
    public nint ViewHandle => 0;
    public nint ApplicationHandle => 0;
    public string ApplicationTitle => "Ravia M3a";
    public bool IsMainThread => true;
    public void PostMainThreadAction(Action action) => action();
    public void RequestClose() { }
    public void GetLogicalContentSize(out float width, out float height)
    {
        width = 0f;
        height = 0f;
    }
}
