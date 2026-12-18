using Ravia.Bridge;
using Ravia.Host;
using Ravia.Samples.M3a;
#if RAVIA_DIAGNOSTICS
using Ravia;
using Ravia.Diagnostics;
using Ravia.Gpu;
#endif

bool checkBundle = Array.Exists(args, static a => string.Equals(a, "--check-bundle", StringComparison.Ordinal));
if (checkBundle)
{
    IRaviaBridge bridge = MacOsBridge.CreateDefault(new BundleProbeContext());
    bool supported = bridge.Notifications.IsSupported;
    Console.WriteLine(supported ? "bundle-notifications-supported=true" : "bundle-notifications-supported=false");
    return supported ? 0 : 1;
}

#if RAVIA_DIAGNOSTICS
bool checkHotReload = Array.Exists(args, static a => string.Equals(a, "--check-hot-reload", StringComparison.Ordinal));
if (checkHotReload)
{
    return await HotReloadSelfCheckHelper.RunAsync().ConfigureAwait(false);
}

bool checkProfilers = Array.Exists(args, static a => string.Equals(a, "--check-profilers", StringComparison.Ordinal));
if (checkProfilers)
{
    return await ProfilerSelfCheckHelper.RunAsync().ConfigureAwait(false);
}
#endif

bool checkNativeModule = Array.Exists(args, static a => string.Equals(a, "--check-native-module", StringComparison.Ordinal));
if (checkNativeModule)
{
    return M11eNativeModuleSelfCheck.RunCli();
}

bool warmupOnly = Array.Exists(args, static a => string.Equals(a, "--warmup-shader-cache", StringComparison.Ordinal));
if (warmupOnly)
{
    return RaviaApp.WarmupShaderCache(new ComponentScene<App>(new App()));
}

bool smokeCheck = Array.Exists(args, static a => string.Equals(a, "--smoke-check", StringComparison.Ordinal));
bool enableEdr = Array.Exists(args, static a => string.Equals(a, "--enable-edr", StringComparison.Ordinal));
if (smokeCheck && !M11eNativeModuleSelfCheck.Verify().Passed)
{
    Console.Error.WriteLine("M11eNativeModuleSelfCheck failed during --smoke-check.");
    return 1;
}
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
            MaxIdleFootprintMiB: 62.0,
            MaxActiveFootprintMiB: 70.0,
            VerifyAggressiveImageTrim: false)
        : null,
    EnableEdr: enableEdr);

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

#if RAVIA_DIAGNOSTICS
file static class HotReloadSelfCheckHelper
{
    public static async Task<int> RunAsync()
    {
        var scene = new ComponentScene<App>(new App());
        using var arena = new FrameArena();
        var renderer = new NullFrameRenderer();
        var metrics = new ViewportMetrics(1024f, 680f, 1f, 1024u, 680u);
        var controller = new FrameLoopController(scene, arena, renderer, metrics);
        _ = controller.StepIfDirty();

        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            controller,
            new InlineHotReloadDispatcher(),
            new RaviaDiagnosticsHostOptions("Ravia M3a HotReloadCheck", Port: 0));

        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(agent.BoundEndpoint).ConfigureAwait(false);
        DiagnosticsHotReloadStatus before = await driver.GetHotReloadStatusAsync().ConfigureAwait(false);
        RpcHotReloadTriggerResult triggered = await driver.TriggerHotReloadAsync().ConfigureAwait(false);
        DiagnosticsHotReloadStatus after = await driver.GetHotReloadStatusAsync().ConfigureAwait(false);

        bool ok = triggered.UpdateCount > before.UpdateCount &&
            triggered.HotReloadGeneration > before.HotReloadGeneration &&
            after.UpdateCount == triggered.UpdateCount &&
            after.HotReloadGeneration == triggered.HotReloadGeneration &&
            after.ActiveComponentCount > 0;

        Console.WriteLine($"hot-reload-check={(ok ? "ok" : "failed")} updateCount={after.UpdateCount} generation={after.HotReloadGeneration} components={after.ActiveComponentCount}");
        return ok ? 0 : 1;
    }

    private sealed class NullFrameRenderer : IFrameRenderer
    {
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }
        public RaviaRenderStats RenderFrame(FrameArena arena) => default;
        public RaviaRenderStats RedrawCached() => default;
    }

    private sealed class InlineHotReloadDispatcher : IDiagnosticsHostDispatcher
    {
        public bool IsLiveClockHost => false;
        public bool IsUiThread => true;
        public bool TryPost(Action callback)
        {
            callback();
            return true;
        }
    }
}

file static class ProfilerSelfCheckHelper
{
    public static async Task<int> RunAsync()
    {
        RaviaDiagnosticsAgent.EnsureRegistered();
        var scene = new ComponentScene<App>(new App());
        using var arena = new FrameArena();
        var renderer = new NullProfilerRenderer();
        var metrics = new ViewportMetrics(1024f, 680f, 1f, 1024u, 680u);
        var controller = new FrameLoopController(scene, arena, renderer, metrics);
        _ = controller.StepIfDirty();

        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            controller,
            new InlineDispatcher(),
            new RaviaDiagnosticsHostOptions("Ravia M3a ProfilerCheck", Port: 0));

        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(agent.BoundEndpoint).ConfigureAwait(false);
        controller.MarkDirty();
        _ = controller.StepIfDirty();

        DiagnosticsProfilerFramesSnapshot frames = await driver.GetProfilerFramesAsync(limit: 16).ConfigureAwait(false);
        DiagnosticsVramBreakdown vram = await driver.GetVramBreakdownAsync().ConfigureAwait(false);
        DiagnosticsMemoMissSnapshot misses = await driver.GetMemoMissesAsync(limit: 16).ConfigureAwait(false);

        bool ok = frames.Frames.Length > 0 && vram.ProcessFootprintBytes > 0UL && misses.LatestSequence >= 0L;
        Console.WriteLine($"profiler-check={(ok ? "ok" : "failed")} frames={frames.Frames.Length} footprintBytes={vram.ProcessFootprintBytes}");
        return ok ? 0 : 1;
    }

    private sealed class NullProfilerRenderer : IFrameRenderer
    {
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }
        public RaviaRenderStats RenderFrame(FrameArena arena) => new(2u, 20u, 12u, 4096u);
        public RaviaRenderStats RedrawCached() => new(2u, 20u, 12u, 4096u);
        public bool ComputeLayoutOnly(FrameArena arena) => true;
    }

    private sealed class InlineDispatcher : IDiagnosticsHostDispatcher
    {
        public bool IsLiveClockHost => false;
        public bool IsUiThread => true;
        public bool TryPost(Action callback)
        {
            callback();
            return true;
        }
    }
}
#endif
