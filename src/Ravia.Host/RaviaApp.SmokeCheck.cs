using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host.Diagnostics;
using Ravia.Host.MacOS;

namespace Ravia.Host;

public static partial class RaviaApp
{
    /// <summary>
    /// Executes Stage 3 of the smoke check (O(1) cached theme redraw).
    /// When <paramref name="enableThemeToggleKey"/> is <c>true</c>, dispatches <see cref="KeyCode.T"/>;
    /// when <c>false</c> (single-theme apps), performs a programmatic <see cref="FrameLoopController.SwapThemePalette"/>
    /// with <see cref="FrameLoopController.ActivePalette"/> so the GPU UBO redraw path and double-buffered
    /// footprint are verified without altering single-theme colors.
    /// </summary>
    internal static bool RunSmokeThemeSwapStage(
        FrameLoopController controller,
        bool enableThemeToggleKey,
        out FrameStepResult swapStep)
    {
        int fullBeforeSwap = controller.FullRenderCount;
        int cachedBeforeSwap = controller.CachedRedrawCount;
        if (enableThemeToggleKey)
        {
            controller.HandleKeyDown(KeyCode.T);
        }
        else
        {
            ThemePalette activePalette = controller.ActivePalette;
            controller.SwapThemePalette(in activePalette);
        }

        swapStep = controller.StepIfDirty();
        bool isBuiltInCpu = controller.RendererInfo.ActiveBackend == RaviaRendererBackendKind.BuiltInCpu;
        return isBuiltInCpu
            ? swapStep.Kind == FrameStepKind.FullRender &&
              controller.FullRenderCount == fullBeforeSwap + 1 &&
              controller.CachedRedrawCount == cachedBeforeSwap
            : swapStep.Kind == FrameStepKind.CachedThemeRedraw &&
              controller.FullRenderCount == fullBeforeSwap &&
              controller.CachedRedrawCount == cachedBeforeSwap + 1;
    }

    internal static bool ResolveSmokeThemeToggleEnabled(RaviaAppConfiguration? appConfig, IRaviaScene scene) =>
        (appConfig?.EnableThemeToggleKey ?? true) && scene.EnableThemeToggleKey;

    private static int RunSmokeCheck(
        WindowOptions options,
        IRaviaScene scene,
        RaviaAppConfiguration? appConfig = null,
        IDesktopHostProvider? provider = null)
    {
        RaviaRendererResolution resolution = RaviaRendererCli.ResolvePolicy(
            options.RendererMode,
            appConfig.ResolveCommandLineArgs(),
            Environment.GetEnvironmentVariable(RaviaRendererPolicyResolver.EnvironmentVariableName));
        IRendererFailureReporter failureReporter = appConfig.ResolveFailureReporter(isInteractiveSession: false, provider);

        if (provider is not null)
        {
            bool providerGui = provider.IsGuiSessionAvailable();
            return providerGui || !provider.UsesNativeGpuContext
                ? RunProviderSmokeCheck(provider, options, scene, appConfig, in resolution, failureReporter, providerGui)
                : RunHeadlessSmokeCheck(options, scene, appConfig, in resolution, failureReporter);
        }

        bool hasGui = IsSupportedMacOsHost() && MacOsWindowBackend.IsGuiSessionAvailable();
        return hasGui
            ? RunGuiSmokeCheck(options, scene, appConfig, in resolution, failureReporter)
            : RunHeadlessSmokeCheck(options, scene, appConfig, in resolution, failureReporter);
    }

    [ExcludeFromCodeCoverage]
    private static int RunGuiSmokeCheck(
        WindowOptions options,
        IRaviaScene scene,
        RaviaAppConfiguration? appConfig,
        in RaviaRendererResolution resolution,
        IRendererFailureReporter failureReporter)
    {
        if (!MacOsWindowManager.TryCheckPreWindowSoftwareCompiled(
            in resolution,
            QueryIsSoftwareCompiledSafe(),
            out RaviaRendererFailureInfo preFailure,
            out RaviaRendererAttemptRecord preAttempt))
        {
            Span<RaviaRendererAttemptRecord> preAttempts = stackalloc RaviaRendererAttemptRecord[1];
            preAttempts[0] = preAttempt;
            failureReporter.ReportTerminalFailure(in preFailure, preAttempts, isInteractiveSession: false);
            return 1;
        }

        // Stage 1: Live window backend init & startup selection (GPU vs BuiltInCpu).
        long appKitStartTicks = Stopwatch.GetTimestamp();
        using var arena = new FrameArena();
        bool createMetalLayer = resolution.EffectiveMode != RaviaRendererMode.SoftwareOnly;
        using var backend = new MacOsWindowBackend(options, createMetalLayer: createMetalLayer);
        double appKitIpcMs = Stopwatch.GetElapsedTime(appKitStartTicks).TotalMilliseconds;

        long engineStartTicks = Stopwatch.GetTimestamp();
        using var context = new RaviaGpuContext();
        ViewportMetrics metrics = backend.CurrentMetrics;
        var selectionRequest = new RaviaRendererSelectionRequest(
            AppRequestedMode: resolution.RequestedMode,
            PhysicalWidth: metrics.PhysicalWidth,
            PhysicalHeight: metrics.PhysicalHeight,
            DpiScale: metrics.DpiScale,
            MaxImageCacheBytes: options.MaxImageCacheBytes,
            RequireCpuPresenter: true,
            InheritedBackend: null,
            InheritedPolicyResolution: resolution);

        Span<RaviaRendererAttemptRecord> attempts = stackalloc RaviaRendererAttemptRecord[RaviaRendererSelector.MaxTotalAttempts];
        MacOsWindowRendererSession session;
        using (var probe = new MacOsRendererStartupProbe(backend, options, metrics))
        {
            RaviaRendererSelectionResult selection = RaviaRendererSelector.Select(
                probe,
                in selectionRequest,
                attempts,
                out int attemptCount);
            if (!selection.Succeeded)
            {
                probe.Dispose();
                context.Dispose();
                backend.Dispose();

                RaviaRendererFailureInfo failure = selection.Failure ?? new RaviaRendererFailureInfo(
                    RequestedMode: resolution.RequestedMode,
                    FailureStage: RaviaRendererFailureStage.AllBackendsFailed,
                    StatusCode: (uint)RaviaStatus.GpuInitFailed,
                    AttemptCount: selection.TotalAttempts,
                    Summary: "Renderer startup failed.");
                failureReporter.ReportTerminalFailure(in failure, attempts[..attemptCount], isInteractiveSession: false);
                return 1;
            }

            session = probe.TakeSession(context, in selection, metrics.DpiScale);
        }

        using var sessionScope = session;

        if (session.IsBuiltInCpu)
        {
            return RunCpuGuiSmokeCheck(
                options,
                scene,
                appConfig,
                arena,
                backend,
                context,
                session,
                appKitIpcMs,
                engineStartTicks);
        }

        RaviaGpuSurface surface = session.GpuSurface!;
        using var viewportManager = new GpuViewportManager(surface);
        ulong stagingCap = appConfig is { MaxExternalTextureStagingBytes: > 0 }
            ? appConfig.MaxExternalTextureStagingBytes
            : ExternalTextureHost.DefaultDesktopStagingBytes;
        using var externalTextures = new ExternalTextureHost(backend.TryPostMainThreadAction, stagingCap);
        backend.AttachExternalTextureHost(externalTextures);

        var pluginDisposables = new List<IDisposable>();
        IRaviaBridge? bridge = null;
        Func<IImageFetcher>? imageFetcherFactory = options.ImageFetcherFactory;
        Func<IVideoPlayerFactory>? videoPlayerFactory = options.VideoPlayerFactory;
        INativeHostBackend? nativeHostBackend = backend.NativeHostBackend;

        try
        {
            if (appConfig is not null)
            {
                var bridgeServices = new RaviaBridgeServices();
                bridge = bridgeServices;
                RaviaPluginContext pluginContext = appConfig.ApplyToHost(
                    backend.BridgeHostContext,
                    bridgeServices,
                    externalTextures,
                    pluginDisposables);
                imageFetcherFactory = pluginContext.ImageFetcherFactory;
                videoPlayerFactory = pluginContext.VideoPlayerFactory;
                if (pluginContext.NativeHostBackend is not null)
                {
                    nativeHostBackend = pluginContext.NativeHostBackend;
                }
            }
            else if (options.BridgeFactory is not null)
            {
                bridge = options.BridgeFactory(backend.BridgeHostContext);
            }

            IVideoPlayerFactory? videoFactory = videoPlayerFactory?.Invoke();
            using var videoManager = new VideoManager(surface, videoFactory);
            using var nativeHostManager = new NativeHostManager(nativeHostBackend);
            double gpuSwapchainMs = Stopwatch.GetElapsedTime(engineStartTicks).TotalMilliseconds;

            using var imageManager = new ImageCacheManager(
                context,
                remoteFetcherFactory: imageFetcherFactory);
            imageManager.SetTrimGpuCacheHandler(aggressive => surface.TrimImageCache(context, aggressive));

            IFrameRenderer renderer = session.FrameRenderer;
            if (bridge is not null)
            {
                scene.AttachBridge(bridge);
                scene.AttachPlatformServices(context, clipboard: null, imageManager);
            }
            else
            {
                scene.AttachPlatformServices(context, new InMemoryClipboard(), imageManager);
            }

            scene.AttachViewportManager(viewportManager);
            scene.AttachVideoManager(videoManager);
            scene.AttachNativeHostManager(nativeHostManager);
            scene.AttachSystemMaterialProvider(backend.SystemMaterialProvider);
            ComponentSceneFactory.MountDeferredRootIfPending(scene);
            scene.AttachWakeup(backend.PostWakeup);
            var controller = new FrameLoopController(scene, arena, renderer, metrics);
            AccessibilityPreferences initialPrefs = backend.CurrentAccessibilityPreferences;
            _ = controller.UpdateAccessibilityPreferences(in initialPrefs, renderIfDirty: false);
            controller.SetWindowMaterialTransparentBackdropRequested(backend.IsWindowMaterialActive);
            _ = controller.SetRenderCapabilities(MacOsMaterialPolicy.ResolveEffectiveCapabilities(
                RenderCapabilities.AllGpu,
                backend.IsSystemMaterialSupported,
                backend.IsEdrEnabled,
                backend.CurrentEdrHeadroom));
            backend.SetAccessibilityTarget(controller);
            if (ReferenceEquals(nativeHostBackend, backend.NativeHostBackend))
            {
                backend.AttachNativeOverlayController(controller);
            }
            FrameStepResult firstStep;
            using (backend.EnterAutoreleasePool())
            {
                firstStep = controller.StepIfDirty();
                if (controller.SurfaceTimeoutCount != 0) return 1;
            }

            double engineFirstFrameMs = Stopwatch.GetElapsedTime(engineStartTicks).TotalMilliseconds;

            SmokeCheckOptions? customSmoke = options.SmokeCheckOptions;
            if (customSmoke is { AwaitInitialImages: true } || (scene.HasVideos && controller.IsDirty))
            {
                long imgWaitStart = Stopwatch.GetTimestamp();
                while ((scene.PendingImageDecodeCount > 0 || controller.IsDirty) &&
                       Stopwatch.GetElapsedTime(imgWaitStart).TotalMilliseconds < 5000.0 &&
                       !backend.ShouldClose)
                {
                    backend.WaitAndPumpEvents(0.01);
                    if (controller.SurfaceTimeoutCount != 0) return 1;
                    if (controller.IsDirty)
                    {
                        using (backend.EnterAutoreleasePool())
                        {
                            firstStep = controller.StepIfDirty();
                            if (controller.SurfaceTimeoutCount != 0) return 1;
                        }
                    }
                }
            }

            // Stage 2: Live idle window (1200 ms >= 500 ms, allowing Metal's 1 s transient staging purge
            // timer to settle) verifying 0.0% idle CPU and < 45 MiB steady-state resident footprint.
            int framesBeforeIdle = controller.TotalPresentedFrames;
            long idleStart = Stopwatch.GetTimestamp();
            while (Stopwatch.GetElapsedTime(idleStart).TotalMilliseconds < GuiIdleObserveMs && !backend.ShouldClose)
            {
                backend.WaitAndPumpEvents(0.05);
                if (controller.SurfaceTimeoutCount != 0) return 1;
                if (controller.IsDirty)
                {
                    using (backend.EnterAutoreleasePool())
                    {
                        _ = controller.StepIfDirty();
                        if (controller.SurfaceTimeoutCount != 0) return 1;
                    }
                }
            }

            int idleFrames = controller.TotalPresentedFrames - framesBeforeIdle;
            if (backend.ShouldClose)
            {
                return 1;
            }

            ulong idleFootprintBytes = ProcessMetrics.GetPhysicalFootprintBytes();
            double idleFootprintMiB = idleFootprintBytes / (1024.0 * 1024.0);

            // Stage 3: Live window O(1) theme swap (zero relayout) & active double-buffered Retina footprint.
            bool effectiveThemeToggleKey = ResolveSmokeThemeToggleEnabled(appConfig, scene);
            bool themeSwapOk;
            using (backend.EnterAutoreleasePool())
            {
                themeSwapOk = RunSmokeThemeSwapStage(controller, effectiveThemeToggleKey, out _);
                if (controller.SurfaceTimeoutCount != 0) return 1;
            }

            ulong activeFootprintBytes = ProcessMetrics.GetPhysicalFootprintBytes();
            double activeFootprintMiB = activeFootprintBytes / (1024.0 * 1024.0);

            // Stage 4a: Live CAMetalLayer swapchain drawable cycling & PresentMode::Immediate gate,
            // cycling 8 live frames (4x the 2-drawable pool) inside autorelease pools with 0 B GC allocation.
            using (backend.EnterAutoreleasePool())
            {
                surface.SetPresentMode(RaviaPresentMode.Immediate);
                // Warm up one post-initial FullRender frame (and NativeAOT VSD interface stubs for multi-scene apps)
                // before measuring steady-state 0 B GC across the 8-frame live drawable cycle.
                controller.MarkDirty();
                _ = controller.StepIfDirty();
                if (controller.SurfaceTimeoutCount != 0) return 1;
            }

            int presentedBeforeCycle = controller.TotalPresentedFrames;
            long liveGcBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < LiveSwapchainCycleCount; i++)
            {
                using (backend.EnterAutoreleasePool())
                {
                    controller.MarkDirty();
                    _ = controller.StepIfDirty();
                    if (controller.SurfaceTimeoutCount != 0) return 1;
                }
            }

            long liveGcDeltaBytes = GC.GetAllocatedBytesForCurrentThread() - liveGcBefore;
            int liveCycledFrames = controller.TotalPresentedFrames - presentedBeforeCycle;

            // Stage 4b: Unthrottled 120-frame Retina GPU throughput (< 8.33 ms) & 0-byte GC gate.
            using var retinaBench = new RaviaHeadlessRenderer(metrics.PhysicalWidth, metrics.PhysicalHeight);
            retinaBench.SetImageCacheBudget(options.MaxImageCacheBytes);
            retinaBench.SetViewportBudget(options.MaxViewportBytes);
            retinaBench.SetVideoBudget(options.MaxVideoBytes);
            viewportManager.RebindBackend(retinaBench);
            videoManager.RebindBackend(retinaBench);
            nativeHostManager.RebindBackend(null);
            scene.AttachSystemMaterialProvider(null);
            double[] frameMs = new double[BenchmarkFrameCount];
            long gcDeltaBytes;
            try
            {
                var benchRenderer = new HeadlessFrameRenderer(context, retinaBench);
                var benchController = new FrameLoopController(scene, arena, benchRenderer, metrics);
                _ = benchController.SetRenderCapabilities(RenderCapabilities.StandardGpu);

                if (customSmoke is { AwaitInitialImages: true })
                {
                    for (int p = 0; p < 2; p++)
                    {
                        benchController.MarkDirty();
                        _ = benchController.StepIfDirty();
                        if (benchController.SurfaceTimeoutCount != 0) return 1;
                    }

                    long benchImgWait = Stopwatch.GetTimestamp();
                    while ((scene.PendingImageDecodeCount > 0 || benchController.IsDirty) &&
                           Stopwatch.GetElapsedTime(benchImgWait).TotalMilliseconds < 5000.0)
                    {
                        Thread.Sleep(5);
                        if (benchController.IsDirty)
                        {
                            _ = benchController.StepIfDirty();
                            if (benchController.SurfaceTimeoutCount != 0) return 1;
                        }
                    }
                }

                for (int i = 0; i < WarmupFrameCount; i++)
                {
                    benchController.MarkDirty();
                    _ = benchController.StepIfDirty();
                    if (benchController.SurfaceTimeoutCount != 0) return 1;
                }

                long gcBefore = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < BenchmarkFrameCount; i++)
                {
                    long fStart = Stopwatch.GetTimestamp();
                    benchController.MarkDirty();
                    _ = benchController.StepIfDirty();
                    if (benchController.SurfaceTimeoutCount != 0) return 1;
                    frameMs[i] = Stopwatch.GetElapsedTime(fStart).TotalMilliseconds;
                }

                gcDeltaBytes = (GC.GetAllocatedBytesForCurrentThread() - gcBefore) + liveGcDeltaBytes;
            }
            finally
            {
                // Unbind and dispose retinaBench, then clear any deferred cleanup state for the disposed device.
                try
                {
                    viewportManager.RebindBackend(null);
                    videoManager.RebindBackend(null);
                }
                finally
                {
                    retinaBench.Dispose();
                    viewportManager.NotifyBackendDisposed(retinaBench);
                }
            }

            Array.Sort(frameMs);
            double sum = 0.0;
            for (int i = 0; i < frameMs.Length; i++)
            {
                sum += frameMs[i];
            }

            double meanMs = sum / frameMs.Length;
            double p95Ms = frameMs[(int)(frameMs.Length * 0.95)];

            uint maxDrawCalls = customSmoke?.MaxExpectedDrawCalls ?? 1u;
            double maxIdleMiB = customSmoke?.MaxIdleFootprintMiB ?? MaxIdleFootprintMiB;
            double maxActiveMiB = customSmoke?.MaxActiveFootprintMiB ?? MaxActiveRetinaFootprintMiB;
            RaviaImageCacheStats imgStatsBeforeTrim = surface.GetImageCacheStats();
            bool trimOk = true;
            if (customSmoke is { VerifyAggressiveImageTrim: true })
            {
                surface.TrimImageCache(context, aggressive: true);
                RaviaImageCacheStats imgStatsAfterTrim = surface.GetImageCacheStats();
                trimOk = imgStatsAfterTrim.ResidentBytes == 0;
            }

            Console.WriteLine("[Ravia M0 SmokeCheck] Mode=MetalWindow");
            Console.WriteLine($"  OS AppKit IPC:         {appKitIpcMs:F2} ms (informational)");
            Console.WriteLine($"  GPU Swapchain Init:    {gpuSwapchainMs:F2} ms (gate < {MaxSwapchainInitMs:F2} ms)");
            Console.WriteLine($"  Engine First Frame:    {engineFirstFrameMs:F2} ms (draw_calls={firstStep.Stats.DrawCalls}, instances={firstStep.Stats.InstanceCount}, glyphs={firstStep.Stats.GlyphCount}, gate < {MaxFirstFrameMs:F2} ms)");
            Console.WriteLine($"  Live Idle Frames:      {idleFrames} over {GuiIdleObserveMs:F0} ms (gate == 0)");
            Console.WriteLine($"  Idle phys_footprint:   {idleFootprintMiB:F2} MiB ({idleFootprintBytes} B, gate < {maxIdleMiB:F0} MiB)");
            string themeSwapModeLabel = effectiveThemeToggleKey ? "KeyCode.T" : "programmatic single-theme";
            Console.WriteLine($"  O(1) ThemeSwap:        {(themeSwapOk ? "PASS" : "FAIL")} ({themeSwapModeLabel}, active Retina phys_footprint={activeFootprintMiB:F2} MiB, gate < {maxActiveMiB:F0} MiB)");
            if (customSmoke.HasValue)
            {
                Console.WriteLine($"  GPU Image Cache:       {imgStatsBeforeTrim.ResidentBytes} B / {imgStatsBeforeTrim.BudgetBytes} B (atlas={imgStatsBeforeTrim.AtlasImageCount}, standalone={imgStatsBeforeTrim.StandaloneImageCount}, trim={(trimOk ? "PASS" : "FAIL")})");
            }

            Console.WriteLine($"  Live Drawable Cycle:   {liveCycledFrames}/{LiveSwapchainCycleCount} frames (Immediate, GC={liveGcDeltaBytes} B)");
            Console.WriteLine($"  120 Retina Frames:     mean={meanMs:F3} ms, p95={p95Ms:F3} ms at {metrics.PhysicalWidth}x{metrics.PhysicalHeight} (gate < {MaxWarmFrameMs:F2} ms)");
            Console.WriteLine($"  GC Bytes/120f:         {gcDeltaBytes} B (gate == 0 B)");

            bool passed = true;
            if (liveCycledFrames != LiveSwapchainCycleCount)
            {
                Console.Error.WriteLine($"FAIL: expected {LiveSwapchainCycleCount} live swapchain frames, observed {liveCycledFrames}");
                passed = false;
            }

            if (gpuSwapchainMs >= MaxSwapchainInitMs)
            {
                Console.Error.WriteLine($"FAIL: GPU swapchain init {gpuSwapchainMs:F2} ms >= {MaxSwapchainInitMs:F2} ms");
                passed = false;
            }

            if (engineFirstFrameMs >= MaxFirstFrameMs)
            {
                Console.Error.WriteLine($"FAIL: engine first frame {engineFirstFrameMs:F2} ms >= {MaxFirstFrameMs:F2} ms");
                passed = false;
            }

            if (firstStep.Stats.DrawCalls == 0 || firstStep.Stats.DrawCalls > maxDrawCalls)
            {
                Console.Error.WriteLine($"FAIL: expected 1..{maxDrawCalls} draw calls, observed {firstStep.Stats.DrawCalls}");
                passed = false;
            }

            if (idleFrames != 0)
            {
                Console.Error.WriteLine($"FAIL: observed {idleFrames} spurious idle frames over {GuiIdleObserveMs:F0} ms");
                passed = false;
            }

            if (idleFootprintBytes == 0 || idleFootprintMiB >= maxIdleMiB)
            {
                Console.Error.WriteLine($"FAIL: live idle phys_footprint {idleFootprintMiB:F2} MiB >= {maxIdleMiB:F0} MiB (or unavailable)");
                passed = false;
            }

            if (!themeSwapOk)
            {
                Console.Error.WriteLine("FAIL: O(1) theme swap did not take cached redraw path");
                passed = false;
            }

            if (activeFootprintBytes == 0 || activeFootprintMiB >= maxActiveMiB)
            {
                Console.Error.WriteLine($"FAIL: active double-buffered Retina phys_footprint {activeFootprintMiB:F2} MiB >= {maxActiveMiB:F0} MiB");
                passed = false;
            }

            if (imgStatsBeforeTrim.ResidentBytes > options.MaxImageCacheBytes)
            {
                Console.Error.WriteLine($"FAIL: GPU image cache resident {imgStatsBeforeTrim.ResidentBytes} B > budget {options.MaxImageCacheBytes} B");
                passed = false;
            }

            if (!trimOk)
            {
                Console.Error.WriteLine("FAIL: aggressive image cache trim did not release resident GPU bytes to 0");
                passed = false;
            }

            if (meanMs >= MaxWarmFrameMs || p95Ms >= MaxWarmFrameMs)
            {
                Console.Error.WriteLine($"FAIL: Retina frame latency mean={meanMs:F3} ms / p95={p95Ms:F3} ms >= {MaxWarmFrameMs:F2} ms");
                passed = false;
            }

            if (gcDeltaBytes != 0)
            {
                Console.Error.WriteLine($"FAIL: GC heap allocated {gcDeltaBytes} bytes during 120 warm frames");
                passed = false;
            }

            return passed ? 0 : 1;
        }
        finally
        {
            scene.UnmountScene();
            scene.DetachWakeup();
            backend.SetAccessibilityTarget(null);
            scene.AttachSystemMaterialProvider(null);
            scene.AttachNativeHostManager(null);
            scene.AttachVideoManager(null);
            scene.AttachViewportManager(null);
            scene.AttachBridge(null);
            DisposePluginsReverse(pluginDisposables);
            (bridge as IDisposable)?.Dispose();
            backend.AttachExternalTextureHost(null);
        }
    }

    [ExcludeFromCodeCoverage]
    private static int RunHeadlessSmokeCheck(
        WindowOptions options,
        IRaviaScene scene,
        RaviaAppConfiguration? appConfig,
        in RaviaRendererResolution resolution,
        IRendererFailureReporter failureReporter)
    {
        long startTicks = Stopwatch.GetTimestamp();
        ViewportMetrics metrics = ViewportMetrics.FromLogical(options.LogicalWidth, options.LogicalHeight, 1f);
        using var arena = new FrameArena();
        using var context = new RaviaGpuContext();

        var selectionRequest = new RaviaRendererSelectionRequest(
            AppRequestedMode: resolution.RequestedMode,
            PhysicalWidth: metrics.PhysicalWidth,
            PhysicalHeight: metrics.PhysicalHeight,
            DpiScale: metrics.DpiScale,
            MaxImageCacheBytes: options.MaxImageCacheBytes,
            RequireCpuPresenter: false,
            InheritedBackend: null,
            InheritedPolicyResolution: resolution);

        Span<RaviaRendererAttemptRecord> attempts = stackalloc RaviaRendererAttemptRecord[RaviaRendererSelector.MaxTotalAttempts];
        using var probe = new HeadlessRendererStartupProbe(metrics.PhysicalWidth, metrics.PhysicalHeight);
        RaviaRendererSelectionResult selection = RaviaRendererSelector.Select(
            probe,
            in selectionRequest,
            attempts,
            out int attemptCount);
        if (!selection.Succeeded)
        {
            probe.Dispose();
            RaviaRendererFailureInfo failure = selection.Failure ?? new RaviaRendererFailureInfo(
                RequestedMode: resolution.RequestedMode,
                FailureStage: RaviaRendererFailureStage.AllBackendsFailed,
                StatusCode: (uint)RaviaStatus.GpuInitFailed,
                AttemptCount: selection.TotalAttempts,
                Summary: "Headless renderer startup failed.");
            failureReporter.ReportTerminalFailure(in failure, attempts[..attemptCount], isInteractiveSession: false);
            return 1;
        }

        if (selection.RendererInfo.ActiveBackend == RaviaRendererBackendKind.BuiltInCpu)
        {
            using RaviaSoftwareRenderer software = probe.TakeSoftwareRenderer();
            return RunCpuHeadlessSmokeCheck(
                options,
                scene,
                appConfig,
                arena,
                context,
                software,
                in selection,
                metrics,
                startTicks);
        }

        using RaviaHeadlessRenderer headless = probe.TakeHeadlessRenderer();
        headless.SetImageCacheBudget(options.MaxImageCacheBytes);
        headless.SetViewportBudget(options.MaxViewportBytes);
        headless.SetVideoBudget(options.MaxVideoBytes);
        using var viewportManager = new GpuViewportManager(headless);
        using var headlessHostContext = new HeadlessBridgeHostContext(options.Title, options.LogicalWidth, options.LogicalHeight);
        ulong stagingCap = appConfig is { MaxExternalTextureStagingBytes: > 0 }
            ? appConfig.MaxExternalTextureStagingBytes
            : ExternalTextureHost.DefaultDesktopStagingBytes;
        using var externalTextures = new ExternalTextureHost(headlessHostContext.TryPostMainThreadAction, stagingCap);
        headlessHostContext.AttachExternalTextureHost(externalTextures);

        var pluginDisposables = new List<IDisposable>();
        var bridge = RaviaBridgeServices.WithClipboard(new InMemoryClipboard());
        Func<IImageFetcher>? imageFetcherFactory = options.ImageFetcherFactory;
        Func<IVideoPlayerFactory>? videoPlayerFactory = options.VideoPlayerFactory;
        INativeHostBackend? nativeHostBackend = null;

        try
        {
            if (appConfig is not null)
            {
                RaviaPluginContext pluginContext = appConfig.ApplyToHost(
                    headlessHostContext,
                    bridge,
                    externalTextures,
                    pluginDisposables);
                imageFetcherFactory = pluginContext.ImageFetcherFactory;
                videoPlayerFactory = pluginContext.VideoPlayerFactory;
                nativeHostBackend = pluginContext.NativeHostBackend;
            }
            else
            {
                bridge.RegisterOrUpdateDefault<IExternalTextureHost>(externalTextures, ownsLifetime: false);
            }

            IVideoPlayerFactory? videoFactory = videoPlayerFactory?.Invoke();
            using var videoManager = new VideoManager(headless, videoFactory);
            using var nativeHostManager = new NativeHostManager(nativeHostBackend);
            double initMs = Stopwatch.GetElapsedTime(startTicks).TotalMilliseconds;

            using var imageManager = new ImageCacheManager(
                context,
                remoteFetcherFactory: imageFetcherFactory);
            imageManager.SetTrimGpuCacheHandler(aggressive => headless.TrimImageCache(context, aggressive));

            var renderer = new HeadlessFrameRenderer(context, headless, rendererInfo: selection.RendererInfo);
            scene.AttachBridge(bridge);
            scene.AttachPlatformServices(context, clipboard: null, imageManager);
            scene.AttachViewportManager(viewportManager);
            scene.AttachVideoManager(videoManager);
            scene.AttachNativeHostManager(nativeHostManager);
            ComponentSceneFactory.MountDeferredRootIfPending(scene);
            var controller = new FrameLoopController(scene, arena, renderer, metrics);
            _ = controller.SetRenderCapabilities(RenderCapabilities.StandardGpu);
            FrameStepResult firstStep = controller.StepIfDirty();
            double firstFrameMs = Stopwatch.GetElapsedTime(startTicks).TotalMilliseconds;

            SmokeCheckOptions? customSmoke = options.SmokeCheckOptions;
            if (customSmoke is { AwaitInitialImages: true } || (scene.HasVideos && controller.IsDirty))
            {
                long imgWaitStart = Stopwatch.GetTimestamp();
                while ((scene.PendingImageDecodeCount > 0 || controller.IsDirty) &&
                       Stopwatch.GetElapsedTime(imgWaitStart).TotalMilliseconds < 5000.0)
                {
                    Thread.Sleep(10);
                    if (controller.IsDirty)
                    {
                        firstStep = controller.StepIfDirty();
                    }
                }
            }

            for (int i = 0; i < WarmupFrameCount; i++)
            {
                controller.MarkDirty();
                _ = controller.StepIfDirty();
            }

            double[] frameMs = new double[BenchmarkFrameCount];
            long gcBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < BenchmarkFrameCount; i++)
            {
                long fStart = Stopwatch.GetTimestamp();
                controller.MarkDirty();
                _ = controller.StepIfDirty();
                frameMs[i] = Stopwatch.GetElapsedTime(fStart).TotalMilliseconds;
            }

            long gcDeltaBytes = GC.GetAllocatedBytesForCurrentThread() - gcBefore;

            bool effectiveThemeToggleKey = ResolveSmokeThemeToggleEnabled(appConfig, scene);
            bool themeSwapOk = RunSmokeThemeSwapStage(controller, effectiveThemeToggleKey, out _);

            int framesBeforeIdle = controller.TotalPresentedFrames;
            for (int i = 0; i < 10; i++)
            {
                Thread.Sleep(50);
                _ = controller.StepIfDirty();
            }

            int idleFrames = controller.TotalPresentedFrames - framesBeforeIdle;

            Array.Sort(frameMs);
            double sum = 0.0;
            for (int i = 0; i < frameMs.Length; i++)
            {
                sum += frameMs[i];
            }

            double meanMs = sum / frameMs.Length;
            double p95Ms = frameMs[(int)(frameMs.Length * 0.95)];

            ulong footprintBytes = ProcessMetrics.GetPhysicalFootprintBytes();
            double footprintMiB = footprintBytes / (1024.0 * 1024.0);

            uint maxDrawCalls = customSmoke?.MaxExpectedDrawCalls ?? 1u;
            double maxIdleMiB = customSmoke?.MaxIdleFootprintMiB ?? MaxIdleFootprintMiB;
            RaviaImageCacheStats imgStatsBeforeTrim = headless.GetImageCacheStats();
            bool trimOk = true;
            if (customSmoke is { VerifyAggressiveImageTrim: true })
            {
                headless.TrimImageCache(context, aggressive: true);
                trimOk = headless.GetImageCacheStats().ResidentBytes == 0;
            }

            Console.WriteLine("[Ravia M0 SmokeCheck] Mode=HeadlessMetal");
            Console.WriteLine($"  GPU Init:              {initMs:F2} ms");
            Console.WriteLine($"  First Frame:           {firstFrameMs:F2} ms (draw_calls={firstStep.Stats.DrawCalls}, instances={firstStep.Stats.InstanceCount}, glyphs={firstStep.Stats.GlyphCount})");
            Console.WriteLine($"  120 Warm Frames:       mean={meanMs:F3} ms, p95={p95Ms:F3} ms (gate < {MaxWarmFrameMs:F2} ms)");
            Console.WriteLine($"  GC Bytes/120f:         {gcDeltaBytes} B (gate == 0 B)");
            string themeSwapModeLabel = effectiveThemeToggleKey ? "KeyCode.T" : "programmatic single-theme";
            Console.WriteLine($"  O(1) ThemeSwap:        {(themeSwapOk ? "PASS" : "FAIL")} ({themeSwapModeLabel})");
            Console.WriteLine($"  Idle Frames:           {idleFrames} over 500 ms (gate == 0)");
            Console.WriteLine($"  phys_footprint:        {footprintMiB:F2} MiB ({footprintBytes} B, gate < {maxIdleMiB:F0} MiB)");

            bool passed = true;
            if (firstStep.Stats.DrawCalls == 0 || firstStep.Stats.DrawCalls > maxDrawCalls)
            {
                Console.Error.WriteLine($"FAIL: expected 1..{maxDrawCalls} draw calls, observed {firstStep.Stats.DrawCalls}");
                passed = false;
            }

            if (meanMs >= MaxWarmFrameMs || p95Ms >= MaxWarmFrameMs)
            {
                Console.Error.WriteLine($"FAIL: frame latency mean={meanMs:F3} ms / p95={p95Ms:F3} ms >= {MaxWarmFrameMs:F2} ms");
                passed = false;
            }

            if (gcDeltaBytes != 0)
            {
                Console.Error.WriteLine($"FAIL: GC heap allocated {gcDeltaBytes} bytes during 120 warm frames");
                passed = false;
            }

            if (!themeSwapOk)
            {
                Console.Error.WriteLine("FAIL: O(1) theme swap did not take cached redraw path");
                passed = false;
            }

            if (idleFrames != 0)
            {
                Console.Error.WriteLine($"FAIL: observed {idleFrames} spurious idle frames over 500 ms");
                passed = false;
            }

            if (footprintBytes == 0 || footprintMiB >= maxIdleMiB)
            {
                Console.Error.WriteLine($"FAIL: phys_footprint {footprintMiB:F2} MiB >= {maxIdleMiB:F0} MiB (or unavailable)");
                passed = false;
            }

            if (imgStatsBeforeTrim.ResidentBytes > options.MaxImageCacheBytes || !trimOk)
            {
                Console.Error.WriteLine($"FAIL: GPU image cache budget/trim check failed (resident={imgStatsBeforeTrim.ResidentBytes}, trimOk={trimOk})");
                passed = false;
            }

            return passed ? 0 : 1;
        }
        finally
        {
            scene.UnmountScene();
            scene.AttachNativeHostManager(null);
            scene.AttachVideoManager(null);
            scene.AttachViewportManager(null);
            scene.AttachBridge(null);
            DisposePluginsReverse(pluginDisposables);
            bridge.Dispose();
            headlessHostContext.AttachExternalTextureHost(null);
        }
    }
}
