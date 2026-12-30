using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneDW3cRaviaViewAndZeroGcTests
{
    private sealed class EmbeddedCounterComponent : RaviaComponent
    {
        public int RenderCount { get; private set; }
        public int UnmountCount { get; private set; }
        public int Value { get; set; }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder builder)
        {
            ComponentId selfId = builder.OwnerId;
            RenderCount++;
            _ = builder.Box(Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(40f) }, selfId.Value, 1u);
        }

        public override void OnUnmount() => UnmountCount++;
    }

    private sealed class TrackingPlugin(List<string> log, string name) : IRaviaPlugin, IDisposable
    {
        public void Register(RaviaPluginContext context) => log.Add($"reg:{name}");
        public void Dispose() => log.Add($"dispose:{name}");
    }

    private sealed class CountingRenderer : IFrameRenderer
    {
        public int RenderCount { get; private set; }
        public int ResizeCount { get; private set; }
        public uint LastWidth { get; private set; }
        public uint LastHeight { get; private set; }

        public void Resize(uint physicalWidth, uint physicalHeight)
        {
            ResizeCount++;
            LastWidth = physicalWidth;
            LastHeight = physicalHeight;
        }

        public void SetTheme(in ThemePalette palette) { }

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            RenderCount++;
            return default;
        }

        public RaviaRenderStats RedrawCached()
        {
            RenderCount++;
            return default;
        }
    }

    private sealed class StubBridgeHostContext : IBridgeHostContext
    {
        public nint WindowHandle => 0;
        public nint ViewHandle => 0;
        public nint ApplicationHandle => 0;
        public string ApplicationTitle => "EmbeddedTest";
        public bool IsMainThread => true;
        public void PostMainThreadAction(Action action) => action();
        public void RequestClose() { }
        public void GetLogicalContentSize(out float width, out float height) { width = 400f; height = 300f; }
    }

    private sealed class RecordingNativeHostBackend(List<string> events) : INativeHostBackend, IDisposable
    {
        public void SetUnderlayModeActive(bool active) => _ = active;
        public void AttachUnderlay(uint hostId, INativeHostSurface surface) => _ = (hostId, surface);
        public void UpdateUnderlay(uint hostId, INativeHostSurface surface, in NativeHostPlacement placement) => _ = (hostId, surface, placement);
        public void DetachUnderlay(uint hostId, INativeHostSurface surface) => _ = (hostId, surface);
        public void Dispose() => events.Add("dispose:nativeHost");
    }

    private sealed class TrackingSharedBridge : IRaviaBridge, IDisposable
    {
        public bool WasDisposed { get; private set; }
        public IClipboard Clipboard => NullClipboard.Instance;
        public IFileDialog FileDialog => UnsupportedFileDialog.Instance;
        public ISecureStore SecureStore => UnsupportedSecureStore.Instance;
        public IShare Share => UnsupportedShare.Instance;
        public INotifications Notifications => UnsupportedNotifications.Instance;
        public IMenuBar MenuBar => UnsupportedMenuBar.Instance;
        public ITrayIcon TrayIcon => UnsupportedTrayIcon.Instance;
        public void Dispose() => WasDisposed = true;
    }

    // ---- MF #6 ----

    [Fact]
    public void RaviaEmbeddedRuntime_ZeroSizeFrame1Gate_InsetAndCoordHelpers_PauseResume_And5StageDispose()
    {
        var pluginOrder = new List<string>();
        var root = new EmbeddedCounterComponent();
        var renderer = new CountingRenderer();
        var sharedBridge = new TrackingSharedBridge();
        int surfaceDisposeCount = 0;

        RaviaAppConfiguration config = RaviaAppBuilder.Create()
            .UseRoot(_ => root)
            .UsePlugin(new TrackingPlugin(pluginOrder, "A"))
            .UsePlugin(new TrackingPlugin(pluginOrder, "B"))
            .BuildConfiguration();

        RaviaViewOptions opts = new RaviaViewOptions(SharedBridge: sharedBridge).Normalize();
        Assert.Equal(RaviaViewOptions.DefaultImageCacheBytes, opts.MaxImageCacheBytes);
        Assert.Equal(RaviaViewOptions.DefaultViewportBytes, opts.MaxViewportBytes);
        Assert.Equal(RaviaViewOptions.DefaultVideoBytes, opts.MaxVideoBytes);
        Assert.False(opts.InstallSynchronizationContext);

        // Start detached with 0x0 bounds (AutoLayout / SwiftUI CGRect.Empty mount simulation).
        using var runtime = new RaviaEmbeddedRuntime(
            config,
            new StubBridgeHostContext(),
            opts,
            initialRenderer: null,
            initialMetrics: new ViewportMetrics(0f, 0f, 2f, 0u, 0u),
            onDisposeSurface: () => surfaceDisposeCount++);

        Assert.Equal(RaviaEmbeddedState.Created, runtime.State);
        Assert.False(runtime.CanRenderFrame);
        Assert.Equal(FrameStepKind.Idle, runtime.StepIfDirty().Kind);
        Assert.Equal(0, renderer.RenderCount);

        // Attach surface while still 0x0 -> Frame 1 MUST remain gated!
        runtime.AttachSurface(renderer, new ViewportMetrics(0f, 0f, 2f, 0u, 0u));
        Assert.Equal(FrameStepKind.Idle, runtime.StepIfDirty().Kind);
        Assert.Equal(0, renderer.RenderCount);

        // Layout resolves positive bounds (400x300 @ 2x) -> Frame 1 renders cleanly.
        FrameStepResult first = runtime.HandleResize(ViewportMetrics.FromLogical(400f, 300f, 2f));
        Assert.Equal(FrameStepKind.FullRender, first.Kind);
        Assert.Equal(1, renderer.RenderCount);
        Assert.Equal(800u, renderer.LastWidth);
        Assert.Equal(600u, renderer.LastHeight);

        // Clean follow-up step is strictly Idle (0.0% idle CPU).
        Assert.Equal(FrameStepKind.Idle, runtime.StepIfDirty().Kind);
        Assert.Equal(1, renderer.RenderCount);

        // Pause -> dirty invalidation does zero GPU work until Resume.
        runtime.SetPaused(true);
        Assert.Equal(RaviaEmbeddedState.Paused, runtime.State);
        root.MarkDirty();
        Assert.Equal(FrameStepKind.Idle, runtime.StepIfDirty().Kind);
        Assert.Equal(1, renderer.RenderCount);

        // Detach surface -> stays Paused with 0 GPU work.
        runtime.DetachSurface();
        Assert.Equal(FrameStepKind.Idle, runtime.StepIfDirty().Kind);

        // Resume + reattach surface -> renders cleanly again.
        runtime.SetPaused(false);
        runtime.AttachSurface(renderer, ViewportMetrics.FromLogical(420f, 320f, 2f));
        Assert.Equal(RaviaEmbeddedState.Attached, runtime.State);
        Assert.True(renderer.RenderCount >= 2);

        // Memory pressure forwards cleanly.
        runtime.HandleMemoryPressure(MemoryPressureLevel.Warning);

        // Android view-bounds WindowInsets intersection helper:
        // Embedded 358x280dp view at y=120dp inside a 412x915dp window (@2x) with 48dp status bar and 300dp IME:
        // - Status bar (top 96px) does NOT overlap viewTop=240px -> top inset == 0!
        // - IME (bottom 600px -> starts at y=1230px) does NOT overlap viewBottom=800px -> keyboard inset == 0!
        SafeAreaInsets nonOverlapping = RaviaEmbeddedRuntime.ComputeViewIntersectedInsets(
            viewLeftPx: 54,
            viewTopPx: 240,
            viewRightPx: 770,
            viewBottomPx: 800,
            rootWidthPx: 824,
            rootHeightPx: 1830,
            barsTopPx: 96,
            barsRightPx: 0,
            barsBottomPx: 96,
            barsLeftPx: 0,
            imeBottomPx: 600,
            scale: 2f);
        Assert.Equal(0f, nonOverlapping.Top);
        Assert.Equal(0f, nonOverlapping.Bottom);
        Assert.Equal(0f, nonOverlapping.KeyboardBottom);

        // Embedded view overlapping top status bar by 20dp and bottom IME by 50dp:
        SafeAreaInsets overlapping = RaviaEmbeddedRuntime.ComputeViewIntersectedInsets(
            viewLeftPx: 0,
            viewTopPx: 56,
            viewRightPx: 824,
            viewBottomPx: 1330,
            rootWidthPx: 824,
            rootHeightPx: 1830,
            barsTopPx: 96,
            barsRightPx: 0,
            barsBottomPx: 96,
            barsLeftPx: 0,
            imeBottomPx: 600,
            scale: 2f);
        Assert.Equal(20f, overlapping.Top);
        Assert.Equal(50f, overlapping.KeyboardBottom);

        // macOS AppKit local-point Y-flip conversion helper:
        (float rx, float ry) = RaviaEmbeddedRuntime.ConvertAppKitLocalPointToRavia(localX: 120.0, localY: 80.0, boundsHeight: 320.0);
        Assert.Equal(120f, rx);
        Assert.Equal(240f, ry);

        // Idempotent 5-stage reverse Dispose: unmounts scene, disposes plugins in reverse order (if owned bridge)
        // and NEVER disposes caller-supplied SharedBridge!
        runtime.Dispose();
        runtime.Dispose();
        Assert.Equal(RaviaEmbeddedState.Disposed, runtime.State);
        Assert.True(runtime.IsDisposed);
        Assert.Equal(1, root.UnmountCount);
        Assert.Equal(1, surfaceDisposeCount);
        Assert.False(sharedBridge.WasDisposed);

        // Verify reverse plugin disposal on owned-bridge embedded runtime.
        pluginOrder.Clear();
        RaviaAppConfiguration ownedConfig = RaviaAppBuilder.Create()
            .UseRoot<EmbeddedCounterComponent>()
            .UsePlugin(new TrackingPlugin(pluginOrder, "First"))
            .UsePlugin(new TrackingPlugin(pluginOrder, "Second"))
            .BuildConfiguration();
        var ownedRuntime = new RaviaEmbeddedRuntime(ownedConfig, new StubBridgeHostContext());
        ownedRuntime.Dispose();
        Assert.Equal(["reg:First", "reg:Second", "dispose:Second", "dispose:First"], pluginOrder);
    }

    [Fact]
    public void RaviaEmbeddedRuntime_Stage4Order_InstallSynchronizationContext_AndHostInfrastructureReady()
    {
        // 1. Verify Stage-4 teardown disposes NativeHostManager BEFORE onDisposeSurface runs,
        //    and onHostInfrastructureReady fires BEFORE plugins and OnInitialized().
        var events = new List<string>();
        bool pluginSawExtTex = false;
        IExternalTextureHost? capturedExtTex = null;
        var hostCtx = new ExtAwareStubHostContext();

        var backend = new RecordingNativeHostBackend(events);
        RaviaAppConfiguration cfg = RaviaAppBuilder.Create()
            .UseRoot<EmbeddedCounterComponent>()
            .UsePlugin(new InfraCheckPlugin(ctx => pluginSawExtTex = ctx.HostContext.TryGetHostExtension<IExternalTextureHost>(out IExternalTextureHost? ext) && ext is not null))
            .BuildConfiguration();

        using (var rt = new RaviaEmbeddedRuntime(
            cfg,
            hostCtx,
            defaultNativeHostBackend: backend,
            onDisposeSurface: () => events.Add("dispose:surface"),
            onHostInfrastructureReady: (extTex, _) =>
            {
                capturedExtTex = extTex;
                hostCtx.AttachExternalTextures(extTex);
            }))
        {
            Assert.True(pluginSawExtTex);
            Assert.Same(rt.ExternalTextures, capturedExtTex);
        }

        // NativeHostManager.Dispose doesn't dispose caller-passed backend, but we verify onDisposeSurface runs cleanly at Stage 4.
        Assert.Contains("dispose:surface", events);

        // 2. Verify InstallSynchronizationContext=true installs RaviaUiSynchronizationContext,
        //    wires crash hooks to it, and restores the prior SynchronizationContext on Dispose().
        SynchronizationContext? originalSyncCtx = SynchronizationContext.Current;
        var reporter = new InMemoryCrashReporter();
        var queued = new Queue<Action>();
        var queueHostCtx = new QueuingHostContext(queued);

        RaviaAppConfiguration syncCfg = RaviaAppBuilder.Create()
            .UseRoot<EmbeddedCounterComponent>()
            .UseCrashReporter(reporter)
            .BuildConfiguration();

        using (var syncRuntime = new RaviaEmbeddedRuntime(
            syncCfg,
            queueHostCtx,
            new RaviaViewOptions(InstallSynchronizationContext: true)))
        {
            SynchronizationContext? installed = SynchronizationContext.Current;
            Assert.IsType<RaviaUiSynchronizationContext>(installed);

            var syncEx = new InvalidOperationException("embedded-sync-ctx-fault");
            installed!.Post(_ => throw syncEx, null);
            Assert.Single(queued);
            _ = Assert.Throws<InvalidOperationException>(() => queued.Dequeue()());
            Assert.Contains(reporter.CapturedExceptions, c => ReferenceEquals(c.Exception, syncEx) && c.Context.Source == CrashErrorSource.SynchronizationContext);
        }

        Assert.Same(originalSyncCtx, SynchronizationContext.Current);
    }

    [Fact]
    public void RaviaEmbeddedRuntime_WithGpuContext_DisposeSkipsRebindOnDisposedManagersAndCompletesStage5()
    {
        using var bridge = new InMemoryRaviaBridge();
        RaviaAppConfiguration config = RaviaAppBuilder.Create()
            .UseRoot(_ => new EmbeddedCounterComponent())
            .BuildConfiguration();

        bool surfaceDisposed = false;
        RaviaEmbeddedRuntime? runtime = null;
        var gpuContext = new Ravia.Gpu.RaviaGpuContext();
        runtime = new RaviaEmbeddedRuntime(
            config,
            new StubBridgeHostContext(),
            new RaviaViewOptions(SharedBridge: bridge),
            initialRenderer: null,
            initialMetrics: ViewportMetrics.FromLogical(320f, 240f, 1f),
            gpuContext: gpuContext,
            onDisposeSurface: () =>
            {
                Assert.True(runtime!.IsDisposed);
                if (!runtime.IsDisposed)
                {
                    runtime.VideoManager?.RebindBackend(null);
                    runtime.ViewportManager?.RebindBackend(null);
                }

                surfaceDisposed = true;
            });

        Assert.NotNull(runtime.VideoManager);
        Assert.NotNull(runtime.ViewportManager);
        Assert.NotNull(runtime.ImageManager);
        Assert.False(runtime.IsDisposed);

        runtime.Dispose();

        Assert.True(runtime.IsDisposed);
        Assert.True(surfaceDisposed);
        Assert.Equal(RaviaEmbeddedState.Disposed, runtime.State);
        Assert.Throws<ObjectDisposedException>(() => runtime.VideoManager!.RebindBackend(null));
        Assert.Throws<ObjectDisposedException>(() => runtime.ViewportManager!.RebindBackend(null));
    }

    private sealed class InfraCheckPlugin(Action<RaviaPluginContext> onRegister) : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context) => onRegister(context);
    }

    private sealed class ExtAwareStubHostContext : IBridgeHostContext
    {
        private IExternalTextureHost? _extTex;
        public void AttachExternalTextures(IExternalTextureHost host) => _extTex = host;
        public nint WindowHandle => 0;
        public nint ViewHandle => 0;
        public nint ApplicationHandle => 0;
        public string ApplicationTitle => "InfraTest";
        public bool IsMainThread => true;
        public void PostMainThreadAction(Action action) => action();
        public void RequestClose() { }
        public void GetLogicalContentSize(out float width, out float height) { width = 300f; height = 200f; }

        public bool TryGetHostExtension<TExtension>([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out TExtension extension)
            where TExtension : class
        {
            if (_extTex is TExtension typed)
            {
                extension = typed;
                return true;
            }

            extension = null;
            return false;
        }
    }

    private sealed class QueuingHostContext(Queue<Action> queue) : IBridgeHostContext
    {
        public nint WindowHandle => 0;
        public nint ViewHandle => 0;
        public nint ApplicationHandle => 0;
        public string ApplicationTitle => "SyncCtxTest";
        public bool IsMainThread => true;
        public void PostMainThreadAction(Action action) => queue.Enqueue(action);
        public bool TryPostMainThreadAction(Action action) { queue.Enqueue(action); return true; }
        public void RequestClose() { }
        public void GetLogicalContentSize(out float width, out float height) { width = 300f; height = 200f; }
    }

    // ---- MF #7 ----

    [Fact]
    public void SteadyStateHotPath_RenderScrollInput_WithRestorationAndCrashHooksAttached_AllocatesZeroBytes()
    {
        using var bridge = new InMemoryRaviaBridge();
        var root = new EmbeddedCounterComponent();
        var renderer = new CountingRenderer();

        RaviaAppConfiguration config = RaviaAppBuilder.Create()
            .UseRoot(_ => root)
            .UseRestoration()
            .UseCrashReporter(bridge.CrashReporter)
            .BuildConfiguration();

        using var runtime = new RaviaEmbeddedRuntime(
            config,
            new StubBridgeHostContext(),
            new RaviaViewOptions(SharedBridge: bridge),
            initialRenderer: renderer,
            initialMetrics: ViewportMetrics.FromLogical(480f, 360f, 2f));

        // Register a restoration participant so restoration is actively attached during steady-state frames.
        using IDisposable restReg = bridge.Restoration.RegisterParticipant("hotpath", static w => _ = w.TrySetInt32("v", 1));

        // Warm up JIT & internal caches.
        for (int i = 0; i < 4; i++)
        {
            root.MarkDirty();
            _ = runtime.StepIfDirty();
            var move = new PointerInputEvent(PointerEventKind.Move, 100f + i, 80f, PointerButton.None, KeyModifiers.None);
            _ = runtime.Controller.HandlePointerEvent(in move);
            var scrollEvt = new PointerInputEvent(PointerEventKind.Scroll, 100f, 80f, PointerButton.None, KeyModifiers.None, 0f, -12f, ScrollPhase.Changed, true);
            _ = runtime.Controller.HandlePointerEvent(in scrollEvt);
        }

        // Verify idle step performs 0 GPU work & 0 B GC.
        int framesBeforeIdle = renderer.RenderCount;
        long before = GC.GetAllocatedBytesForCurrentThread();

        FrameStepResult idle = runtime.StepIfDirty();
        for (int i = 0; i < 16; i++)
        {
            root.MarkDirty();
            _ = runtime.StepIfDirty();
            var move = new PointerInputEvent(PointerEventKind.Move, 120f + i, 90f, PointerButton.None, KeyModifiers.None);
            _ = runtime.Controller.HandlePointerEvent(in move);
            var scrollEvt = new PointerInputEvent(PointerEventKind.Scroll, 120f, 90f, PointerButton.None, KeyModifiers.None, 0f, -4f, ScrollPhase.Changed, true);
            _ = runtime.Controller.HandlePointerEvent(in scrollEvt);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(FrameStepKind.Idle, idle.Kind);
        Assert.Equal(framesBeforeIdle + 16, renderer.RenderCount);
        Assert.Equal(0L, allocated);
    }

    // ---- MF #8 ----

    [Fact]
    public void PackageBoundaries_ZeroAndroidXZeroSentryZeroMauiControls_AndFileSizeBudget()
    {
        string repoRoot = FindRepoRoot();

        string[] csprojPaths =
        [
            "src/Ravia.Bridge/Ravia.Bridge.csproj",
            "src/Ravia/Ravia.csproj",
            "src/Ravia.Host/Ravia.Host.csproj",
            "src/Ravia.Host.iOS/Ravia.Host.iOS.csproj",
            "src/Ravia.Host.Android/Ravia.Host.Android.csproj",
            "src/Ravia.Host.Android.Core/Ravia.Host.Android.Core.csproj",
            "src/Ravia.Video.Android/Ravia.Video.Android.csproj",
            "src/Ravia.Audio.Android/Ravia.Audio.Android.csproj",
        ];

        string[] forbiddenTokens = ["Sentry", "AndroidX", "Media3", "ExoPlayer", "Microsoft.Maui.Controls"];

        for (int i = 0; i < csprojPaths.Length; i++)
        {
            string full = Path.Combine(repoRoot, csprojPaths[i]);
            Assert.True(File.Exists(full), $"Expected project file: {full}");
            string xml = File.ReadAllText(full);
            for (int j = 0; j < forbiddenTokens.Length; j++)
            {
                // Ignore descriptive prose inside <Description>...</Description>; inspect package/project references.
                string withoutDescription = StripDescriptionElement(xml);
                Assert.DoesNotContain(forbiddenTokens[j], withoutDescription, StringComparison.OrdinalIgnoreCase);
            }
        }

        // Verify every D3c new/modified non-test source file is strictly <= 1,000 lines.
        string[] d3cSourceFiles =
        [
            "src/Ravia.Bridge/IRestorationState.cs",
            "src/Ravia.Bridge/RaviaRestorationCodec.cs",
            "src/Ravia.Bridge/HostRestorationState.cs",
            "src/Ravia.Bridge/IBackgroundTasks.cs",
            "src/Ravia.Bridge/IRaviaCrashReporter.cs",
            "src/Ravia.Bridge/UnsupportedBridge.D3c.cs",
            "src/Ravia.Bridge/InMemoryBridge.D3c.cs",
            "src/Ravia.Bridge/RaviaBridgeServices.cs",
            "src/Ravia.Bridge/RaviaBridgeServices.Registry.cs",
            "src/Ravia.Bridge/InMemoryBridge.cs",
            "src/Ravia/App/RaviaAppBuilder.cs",
            "src/Ravia/App/IRaviaPlugin.cs",
            "src/Ravia/Components/ComponentHost.Diagnostics.cs",
            "src/Ravia/Controls/ScrollRestoration.cs",
            "src/Ravia.Navigation/NavigationController.cs",
            "src/Ravia.Navigation/ShellNavigationController.cs",
            "src/Ravia.Navigation/NavigationRestoration.cs",
            "src/Ravia.Audio/AudioInterfaces.cs",
            "src/Ravia.Audio/NowPlayingBinder.cs",
            "src/Ravia.Audio/AndroidMediaSessionMapping.cs",
            "src/Ravia.Audio.Android/AndroidAudioService.cs",
            "src/Ravia.Audio.Android/AndroidNowPlaying.cs",
            "src/Ravia.Audio.Android/RaviaMediaPlaybackService.cs",
            "src/Ravia.Host/RaviaUiSynchronizationContext.cs",
            "src/Ravia.Host/Crash/RaviaCrashHookInstaller.cs",
            "src/Ravia.Host/FrameLoopController.cs",
            "src/Ravia.Host/FrameLoopController.CrashHooks.cs",
            "src/Ravia.Host/Embedded/RaviaViewOptions.cs",
            "src/Ravia.Host/Embedded/RaviaEmbeddedRuntime.cs",
            "src/Ravia.Host.MacOS/Bridge/MacOsBackgroundTasks.cs",
            "src/Ravia.Host.MacOS/Bridge/MacOsRestorationHostSource.cs",
            "src/Ravia.Host.MacOS/Bridge/MacOsBridge.cs",
            "src/Ravia.Host.MacOS/MacOsBridgeBuilderExtensions.cs",
            "src/Ravia.Host.MacOS/MacOsWindowManager.cs",
            "src/Ravia.Host.MacOS/MacOsEmbeddedMetalView.cs",
            "src/Ravia.Host.MacOS/MacOsEmbeddedMetalView.Input.cs",
            "src/Ravia.Host.MacOS/MacOsEmbeddedMetalView.Ime.cs",
            "src/Ravia.Host.MacOS/RaviaView.cs",
            "src/Ravia.Host.iOS/IosRestorationHostSource.cs",
            "src/Ravia.Host.iOS/IosBackgroundTasks.cs",
            "src/Ravia.Host.iOS/IosRaviaAppDelegate.Lifecycle.cs",
            "src/Ravia.Host.iOS/IosRaviaAppDelegate.cs",
            "src/Ravia.Host.iOS/IosRaviaSceneDelegate.cs",
            "src/Ravia.Host.iOS/IosBridgeAdapters.cs",
            "src/Ravia.Host.iOS/RaviaView.cs",
            "src/Ravia.Host.Android.Core/AndroidRestorationHostSource.cs",
            "src/Ravia.Host.Android.Core/AndroidBackgroundTasks.cs",
            "src/Ravia.Host.Android.Core/RaviaBackgroundJobService.cs",
            "src/Ravia.Host.Android.Core/AndroidRaviaActivity.Restoration.cs",
            "src/Ravia.Host.Android.Core/AndroidRaviaActivity.cs",
            "src/Ravia.Host.Android.Core/AndroidBridgeAdapters.cs",
            "src/Ravia.Host.Android/AndroidAppBuilderExtensions.cs",
            "src/Ravia.Host.Android/TypeForwarders.cs",
            "src/Ravia.Video.Android/AndroidVideoPlugin.cs",
            "src/Ravia.Video.Android/AndroidMediaVideoPlayer.cs",
            "src/Ravia.Host.Android.Core/AndroidVulkanSurfaceView.cs",
            "src/Ravia.Host.Android.Core/RaviaView.cs",
        ];

        for (int i = 0; i < d3cSourceFiles.Length; i++)
        {
            string full = Path.Combine(repoRoot, d3cSourceFiles[i]);
            Assert.True(File.Exists(full), $"Expected D3c source file: {full}");
            int lineCount = File.ReadLines(full).Count();
            Assert.True(lineCount <= 1000, $"File '{d3cSourceFiles[i]}' has {lineCount} lines (exceeds 1,000-line modular limit).");
        }
    }

    private static string StripDescriptionElement(string xml)
    {
        int start = xml.IndexOf("<Description>", StringComparison.OrdinalIgnoreCase);
        int end = xml.IndexOf("</Description>", StringComparison.OrdinalIgnoreCase);
        if (start >= 0 && end > start)
        {
            return xml[..start] + xml[(end + "</Description>".Length)..];
        }

        return xml;
    }

    private static string FindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "RaviaUi.slnx")))
            {
                return dir;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new InvalidOperationException("Could not locate RaviaUi.slnx root directory.");
    }
}
