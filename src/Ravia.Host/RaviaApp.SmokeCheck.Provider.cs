using System.Diagnostics;
using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host.Diagnostics;

namespace Ravia.Host;

public static partial class RaviaApp
{
    private const int ProviderManagedOnlyIdleSteps = 8;
    private const int ProviderManagedOnlyBenchmarkFrames = 24;

    private static int RunProviderSmokeCheck(
        IDesktopHostProvider provider,
        WindowOptions options,
        IRaviaScene scene,
        RaviaAppConfiguration? appConfig,
        in RaviaRendererResolution resolution,
        IRendererFailureReporter failureReporter,
        bool isGuiSession)
    {
        bool createGpuSurface = isGuiSession && resolution.EffectiveMode != RaviaRendererMode.SoftwareOnly;
        using INativeWindowBackend backend = provider.CreateWindowBackend(options, createGpuSurface);
        long engineStartTicks = Stopwatch.GetTimestamp();
        ViewportMetrics metrics = backend.CurrentMetrics;
        var selectionRequest = new RaviaRendererSelectionRequest(
            AppRequestedMode: resolution.RequestedMode,
            PhysicalWidth: metrics.PhysicalWidth,
            PhysicalHeight: metrics.PhysicalHeight,
            DpiScale: metrics.DpiScale,
            MaxImageCacheBytes: options.MaxImageCacheBytes,
            RequireCpuPresenter: isGuiSession,
            InheritedBackend: null,
            InheritedPolicyResolution: resolution);

        Span<RaviaRendererAttemptRecord> attempts = stackalloc RaviaRendererAttemptRecord[RaviaRendererSelector.MaxTotalAttempts];
        using IDesktopRendererStartupProbe probe = provider.CreateStartupProbe(backend, options, metrics);
        RaviaRendererSelectionResult selection = RaviaRendererSelector.Select(
            probe,
            in selectionRequest,
            attempts,
            out int attemptCount);
        if (!selection.Succeeded)
        {
            RaviaRendererFailureInfo failure = selection.Failure ?? new RaviaRendererFailureInfo(
                RequestedMode: resolution.RequestedMode,
                FailureStage: RaviaRendererFailureStage.AllBackendsFailed,
                StatusCode: (uint)RaviaStatus.GpuInitFailed,
                AttemptCount: selection.TotalAttempts,
                Summary: "Renderer startup failed.");
            failureReporter.ReportTerminalFailure(in failure, attempts[..attemptCount], isInteractiveSession: false);
            return 1;
        }

        using var arena = new FrameArena();
        using RaviaGpuContext? context = provider.UsesNativeGpuContext ? new RaviaGpuContext() : null;
        using IDesktopWindowRendererSession session = probe.TakeSession(context, in selection, metrics.DpiScale);

        var pluginDisposables = new List<IDisposable>();
        IRaviaBridge? bridge = null;
        HeadlessBridgeHostContext? fallbackHostContext = null;
        ExternalTextureHost? externalTextures = null;
        GpuViewportManager? viewportManager = null;
        VideoManager? videoManager = null;
        NativeHostManager? nativeHostManager = null;
        ImageCacheManager? imageManager = null;
        bool attachedExternalToBackend = false;
        try
        {
            IBridgeHostContext? hostContext = backend.BridgeHostContext;
            if (hostContext is null)
            {
                fallbackHostContext = new HeadlessBridgeHostContext(options.Title, metrics.LogicalWidth, metrics.LogicalHeight);
                hostContext = fallbackHostContext;
            }

            ulong stagingCap = appConfig is { MaxExternalTextureStagingBytes: > 0 }
                ? appConfig.MaxExternalTextureStagingBytes
                : ExternalTextureHost.DefaultDesktopStagingBytes;
            externalTextures = new ExternalTextureHost(hostContext.TryPostMainThreadAction, stagingCap);
            if (fallbackHostContext is not null)
            {
                fallbackHostContext.AttachExternalTextureHost(externalTextures);
            }
            else
            {
                backend.AttachExternalTextureHost(externalTextures);
                attachedExternalToBackend = true;
            }

            Func<IImageFetcher>? imageFetcherFactory = options.ImageFetcherFactory;
            Func<IVideoPlayerFactory>? videoPlayerFactory = options.VideoPlayerFactory;
            INativeHostBackend? nativeHostBackend = null;

            if (appConfig is not null)
            {
                var bridgeServices = new RaviaBridgeServices();
                bridge = bridgeServices;
                RaviaPluginContext pluginContext = appConfig.ApplyToHost(
                    hostContext,
                    bridgeServices,
                    externalTextures,
                    pluginDisposables);
                imageFetcherFactory = pluginContext.ImageFetcherFactory;
                videoPlayerFactory = pluginContext.VideoPlayerFactory;
                nativeHostBackend = pluginContext.NativeHostBackend;
            }
            else if (options.BridgeFactory is not null)
            {
                bridge = options.BridgeFactory(hostContext);
            }

            if (session.IsBuiltInCpu)
            {
                viewportManager = new GpuViewportManager(backend: null);
                videoManager = new VideoManager(backend: null, playerFactory: null);
            }
            else if (session.GpuSurface is not null)
            {
                viewportManager = new GpuViewportManager(session.GpuSurface);
                IVideoPlayerFactory? videoFactory = videoPlayerFactory?.Invoke();
                videoManager = new VideoManager(session.GpuSurface, videoFactory);
            }

            nativeHostManager = new NativeHostManager(nativeHostBackend);
            double swapchainInitMs = Stopwatch.GetElapsedTime(engineStartTicks).TotalMilliseconds;

            if (context is not null)
            {
                imageManager = new ImageCacheManager(context, remoteFetcherFactory: imageFetcherFactory);
                if (session.IsBuiltInCpu && session.CpuRenderer is not null)
                {
                    CpuFrameRenderer cpuRenderer = session.CpuRenderer;
                    imageManager.SetTrimGpuCacheHandler(aggressive => cpuRenderer.TrimImageCache(aggressive));
                }
                else if (session.GpuSurface is not null)
                {
                    RaviaGpuSurface surface = session.GpuSurface;
                    RaviaGpuContext capturedCtx = context;
                    imageManager.SetTrimGpuCacheHandler(aggressive => surface.TrimImageCache(capturedCtx, aggressive));
                }

                if (bridge is not null)
                {
                    scene.AttachBridge(bridge);
                    scene.AttachPlatformServices(context, clipboard: null, imageManager);
                }
                else
                {
                    scene.AttachPlatformServices(context, new InMemoryClipboard(), imageManager);
                }
            }
            else if (bridge is not null)
            {
                scene.AttachBridge(bridge);
            }

            if (viewportManager is not null)
            {
                scene.AttachViewportManager(viewportManager);
            }

            if (videoManager is not null)
            {
                scene.AttachVideoManager(videoManager);
            }

            scene.AttachNativeHostManager(nativeHostManager);
            ComponentSceneFactory.MountDeferredRootIfPending(scene);
            scene.AttachWakeup(backend.PostWakeup);

            var controller = new FrameLoopController(scene, arena, session.FrameRenderer, metrics);
            if (session.IsBuiltInCpu)
            {
                controller.SetWindowMaterialTransparentBackdropRequested(false);
                _ = controller.SetRenderCapabilities(RenderCapabilities.None);
            }

            backend.AttachNativeOverlayController(controller);

            FrameStepResult firstStep;
            using (backend.EnterAutoreleasePool())
            {
                firstStep = controller.StepIfDirty();
                if (controller.SurfaceTimeoutCount != 0)
                {
                    return 1;
                }
            }

            double firstFrameMs = Stopwatch.GetElapsedTime(engineStartTicks).TotalMilliseconds;

            // Await initial async image decodes / initial video redraws before measuring idle frames.
            SmokeCheckOptions? customSmoke = options.SmokeCheckOptions;
            bool awaitInitial = customSmoke is { AwaitInitialImages: true } || (!session.IsBuiltInCpu && scene.HasVideos && controller.IsDirty);
            if (awaitInitial)
            {
                long imgWaitStart = Stopwatch.GetTimestamp();
                while ((scene.PendingImageDecodeCount > 0 || controller.IsDirty) &&
                       Stopwatch.GetElapsedTime(imgWaitStart).TotalMilliseconds < 5000.0 &&
                       !backend.ShouldClose)
                {
                    if (isGuiSession)
                    {
                        backend.WaitAndPumpEvents(0.01);
                    }
                    else
                    {
                        Thread.Sleep(5);
                    }

                    if (controller.SurfaceTimeoutCount != 0)
                    {
                        return 1;
                    }

                    if (controller.IsDirty)
                    {
                        using (backend.EnterAutoreleasePool())
                        {
                            firstStep = controller.StepIfDirty();
                            if (controller.SurfaceTimeoutCount != 0)
                            {
                                return 1;
                            }
                        }
                    }
                }
            }

            // Stage 2: Idle observation (0 spurious frames).
            int framesBeforeIdle = controller.TotalPresentedFrames;
            if (provider.UsesNativeGpuContext && isGuiSession)
            {
                double idleObserveMs = session.IsBuiltInCpu ? CpuGuiIdleObserveMs : GuiIdleObserveMs;
                long idleStart = Stopwatch.GetTimestamp();
                while (Stopwatch.GetElapsedTime(idleStart).TotalMilliseconds < idleObserveMs && !backend.ShouldClose)
                {
                    backend.WaitAndPumpEvents(0.05);
                    if (controller.SurfaceTimeoutCount != 0)
                    {
                        return 1;
                    }

                    if (controller.IsDirty)
                    {
                        using (backend.EnterAutoreleasePool())
                        {
                            _ = controller.StepIfDirty();
                            if (controller.SurfaceTimeoutCount != 0)
                            {
                                return 1;
                            }
                        }
                    }
                }
            }
            else
            {
                for (int i = 0; i < ProviderManagedOnlyIdleSteps; i++)
                {
                    using (backend.EnterAutoreleasePool())
                    {
                        _ = controller.StepIfDirty();
                        if (controller.SurfaceTimeoutCount != 0)
                        {
                            return 1;
                        }
                    }
                }
            }

            int idleFrames = controller.TotalPresentedFrames - framesBeforeIdle;
            if (backend.ShouldClose)
            {
                return 1;
            }

            ulong idleFootprintBytes = provider.UsesNativeGpuContext ? ProcessMetrics.GetPhysicalFootprintBytes() : 0UL;

            // Stage 3: Theme swap stage.
            bool toggleEnabled = ResolveSmokeThemeToggleEnabled(appConfig, scene);
            bool themeSwapOk;
            using (backend.EnterAutoreleasePool())
            {
                themeSwapOk = RunSmokeThemeSwapStage(controller, toggleEnabled, out _);
                if (controller.SurfaceTimeoutCount != 0)
                {
                    return 1;
                }
            }

            ulong activeFootprintBytes = provider.UsesNativeGpuContext ? ProcessMetrics.GetPhysicalFootprintBytes() : 0UL;

            // Stage 4 & 5: Backend-specific warm benchmark and acceptance gates.
            if (session.IsBuiltInCpu)
            {
                return RunProviderCpuBenchmarkAndGates(
                    provider,
                    options,
                    customSmoke,
                    backend,
                    session,
                    controller,
                    firstStep,
                    idleFrames,
                    themeSwapOk);
            }

            return RunProviderGpuBenchmarkAndGates(
                provider,
                options,
                customSmoke,
                scene,
                arena,
                backend,
                context,
                session,
                metrics,
                viewportManager,
                videoManager,
                nativeHostManager,
                controller,
                swapchainInitMs,
                firstFrameMs,
                firstStep,
                idleFrames,
                idleFootprintBytes,
                activeFootprintBytes,
                themeSwapOk);
        }
        finally
        {
            Exception? firstTeardownError = null;
            RunTeardownStep(scene.UnmountScene, ref firstTeardownError);
            RunTeardownStep(scene.DetachWakeup, ref firstTeardownError);
            RunTeardownStep(() => backend.AttachNativeOverlayController(null), ref firstTeardownError);
            RunTeardownStep(() => scene.AttachNativeHostManager(null), ref firstTeardownError);
            RunTeardownStep(() => scene.AttachVideoManager(null), ref firstTeardownError);
            RunTeardownStep(() => scene.AttachViewportManager(null), ref firstTeardownError);
            RunTeardownStep(() => scene.AttachBridge(null), ref firstTeardownError);
            RunTeardownStep(() => DisposePluginsReverse(pluginDisposables), ref firstTeardownError);
            RunTeardownStep(() => (bridge as IDisposable)?.Dispose(), ref firstTeardownError);
            RunTeardownStep(() => imageManager?.Dispose(), ref firstTeardownError);
            RunTeardownStep(() => nativeHostManager?.Dispose(), ref firstTeardownError);
            RunTeardownStep(() => videoManager?.Dispose(), ref firstTeardownError);
            RunTeardownStep(() => viewportManager?.Dispose(), ref firstTeardownError);
            if (attachedExternalToBackend)
            {
                RunTeardownStep(() => backend.AttachExternalTextureHost(null), ref firstTeardownError);
            }

            RunTeardownStep(() => externalTextures?.Dispose(), ref firstTeardownError);
            RunTeardownStep(() => fallbackHostContext?.Dispose(), ref firstTeardownError);

            if (firstTeardownError is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(firstTeardownError).Throw();
            }
        }
    }

    private static int RunProviderCpuBenchmarkAndGates(
        IDesktopHostProvider provider,
        WindowOptions options,
        SmokeCheckOptions? customSmoke,
        INativeWindowBackend backend,
        IDesktopWindowRendererSession session,
        FrameLoopController controller,
        FrameStepResult firstStep,
        int idleFrames,
        bool themeSwapOk)
    {
        if (provider.UsesNativeGpuContext && session.CpuRenderer is null)
        {
            Console.Error.WriteLine("FAIL: native CPU provider smoke check requires a live CpuFrameRenderer.");
            return 1;
        }

        for (int i = 0; i < CpuWarmupFrameCount; i++)
        {
            controller.MarkDirty();
            using (backend.EnterAutoreleasePool())
            {
                _ = controller.StepIfDirty();
                if (controller.SurfaceTimeoutCount != 0)
                {
                    return 1;
                }
            }
        }

        double[] frameMs = new double[CpuBenchmarkFrameCount];
        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < CpuBenchmarkFrameCount; i++)
        {
            long fStart = Stopwatch.GetTimestamp();
            controller.MarkDirty();
            using (backend.EnterAutoreleasePool())
            {
                _ = controller.StepIfDirty();
                if (controller.SurfaceTimeoutCount != 0)
                {
                    return 1;
                }
            }

            frameMs[i] = Stopwatch.GetElapsedTime(fStart).TotalMilliseconds;
        }

        long gcDeltaBytes = GC.GetAllocatedBytesForCurrentThread() - gcBefore;
        ComputeLatencyStats(frameMs, out double meanMs, out double p95Ms);

        bool verifyTrim = customSmoke?.VerifyAggressiveImageTrim ?? false;
        RaviaImageCacheStats imgBefore = default;
        bool hasBefore = session.CpuRenderer is not null && session.CpuRenderer.TryGetImageCacheStats(out imgBefore);
        ulong residentBefore = hasBefore ? imgBefore.ResidentBytes : 0UL;
        bool hasAfter = false;
        ulong residentAfter = 0UL;
        if (verifyTrim && session.CpuRenderer is not null)
        {
            session.CpuRenderer.TrimImageCache(aggressive: true);
            hasAfter = session.CpuRenderer.TryGetImageCacheStats(out RaviaImageCacheStats imgAfter);
            residentAfter = hasAfter ? imgAfter.ResidentBytes : 0UL;
        }

        bool trimOk = session.CpuRenderer is null
            ? true
            : EvaluateAggressiveImageTrim(verifyTrim, hasBefore, hasAfter, residentAfter);
        bool hasMetalLayer = backend.SurfaceKind == RaviaSurfaceKind.CoreAnimationLayer &&
            backend.NativeSurfaceHandle != 0;

        Console.WriteLine($"[Ravia M14 SmokeCheck] Mode=ProviderCpuWindow ({provider.PlatformId})");
        Console.WriteLine($"  Active Backend:        {session.RendererInfo.ActiveBackend} (WgpuInitialized={session.RendererInfo.WgpuInitialized}, HasMetalLayer={hasMetalLayer}, ActiveCapabilities={session.RendererInfo.ActiveCapabilities})");
        Console.WriteLine($"  Engine First Frame:    kind={firstStep.Kind}, draw_calls={firstStep.Stats.DrawCalls}, instances={firstStep.Stats.InstanceCount}, glyphs={firstStep.Stats.GlyphCount}");
        Console.WriteLine($"  Live Idle Frames:      {idleFrames} (gate == 0)");
        Console.WriteLine($"  SW2 ThemeSwap:         {(themeSwapOk ? "PASS (FullRender)" : "FAIL")}");
        Console.WriteLine($"  {CpuBenchmarkFrameCount} Warm CPU Frames:   mean={meanMs:F3} ms, p95={p95Ms:F3} ms");
        Console.WriteLine($"  GC Bytes/{CpuBenchmarkFrameCount}f:          {gcDeltaBytes} B (gate == 0 B)");

        return EvaluateCpuSmokeGates(
            session.RendererInfo,
            hasMetalLayer,
            firstStep,
            idleFrames,
            themeSwapOk,
            gcDeltaBytes,
            residentBefore,
            options.MaxImageCacheBytes,
            trimOk);
    }

    private static int RunProviderGpuBenchmarkAndGates(
        IDesktopHostProvider provider,
        WindowOptions options,
        SmokeCheckOptions? customSmoke,
        IRaviaScene scene,
        FrameArena arena,
        INativeWindowBackend backend,
        RaviaGpuContext? context,
        IDesktopWindowRendererSession session,
        ViewportMetrics metrics,
        GpuViewportManager? viewportManager,
        VideoManager? videoManager,
        NativeHostManager? nativeHostManager,
        FrameLoopController controller,
        double swapchainInitMs,
        double firstFrameMs,
        FrameStepResult firstStep,
        int idleFrames,
        ulong idleFootprintBytes,
        ulong activeFootprintBytes,
        bool themeSwapOk)
    {
        if (provider.UsesNativeGpuContext && (session.GpuSurface is null || context is null))
        {
            Console.Error.WriteLine("FAIL: native GPU provider smoke check requires a live GpuSurface and RaviaGpuContext.");
            return 1;
        }

        double meanMs = 0.0;
        double p95Ms = 0.0;
        long gcDeltaBytes;
        int liveCycledFrames = LiveSwapchainCycleCount;

        if (provider.UsesNativeGpuContext)
        {
            RaviaGpuSurface surface = session.GpuSurface!;
            RaviaGpuContext gpuContext = context!;

            // Stage 4a: Live swapchain drawable cycling in PresentMode::Immediate.
            using (backend.EnterAutoreleasePool())
            {
                surface.SetPresentMode(RaviaPresentMode.Immediate);
                controller.MarkDirty();
                _ = controller.StepIfDirty();
                if (controller.SurfaceTimeoutCount != 0)
                {
                    return 1;
                }
            }

            int presentedBeforeCycle = controller.TotalPresentedFrames;
            long liveGcBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < LiveSwapchainCycleCount; i++)
            {
                using (backend.EnterAutoreleasePool())
                {
                    controller.MarkDirty();
                    _ = controller.StepIfDirty();
                    if (controller.SurfaceTimeoutCount != 0)
                    {
                        return 1;
                    }
                }
            }

            long liveGcDeltaBytes = GC.GetAllocatedBytesForCurrentThread() - liveGcBefore;
            liveCycledFrames = controller.TotalPresentedFrames - presentedBeforeCycle;

            // Stage 4b: Unthrottled 120-frame Retina GPU throughput via offscreen RaviaHeadlessRenderer.
            using var retinaBench = new RaviaHeadlessRenderer(metrics.PhysicalWidth, metrics.PhysicalHeight);
            retinaBench.SetImageCacheBudget(options.MaxImageCacheBytes);
            retinaBench.SetViewportBudget(options.MaxViewportBytes);
            retinaBench.SetVideoBudget(options.MaxVideoBytes);
            viewportManager?.RebindBackend(retinaBench);
            videoManager?.RebindBackend(retinaBench);
            nativeHostManager?.RebindBackend(null);
            double[] frameMs = new double[BenchmarkFrameCount];
            try
            {
                var benchRenderer = new HeadlessFrameRenderer(gpuContext, retinaBench);
                var benchController = new FrameLoopController(scene, arena, benchRenderer, metrics);
                _ = benchController.SetRenderCapabilities(RenderCapabilities.StandardGpu);

                for (int i = 0; i < WarmupFrameCount; i++)
                {
                    benchController.MarkDirty();
                    _ = benchController.StepIfDirty();
                    if (benchController.SurfaceTimeoutCount != 0)
                    {
                        return 1;
                    }
                }

                long gcBefore = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < BenchmarkFrameCount; i++)
                {
                    long fStart = Stopwatch.GetTimestamp();
                    benchController.MarkDirty();
                    _ = benchController.StepIfDirty();
                    if (benchController.SurfaceTimeoutCount != 0)
                    {
                        return 1;
                    }

                    frameMs[i] = Stopwatch.GetElapsedTime(fStart).TotalMilliseconds;
                }

                gcDeltaBytes = (GC.GetAllocatedBytesForCurrentThread() - gcBefore) + liveGcDeltaBytes;
            }
            finally
            {
                try
                {
                    viewportManager?.RebindBackend(null);
                    videoManager?.RebindBackend(null);
                }
                finally
                {
                    retinaBench.Dispose();
                    viewportManager?.NotifyBackendDisposed(retinaBench);
                }
            }

            ComputeLatencyStats(frameMs, out meanMs, out p95Ms);
        }
        else
        {
            for (int i = 0; i < WarmupFrameCount; i++)
            {
                controller.MarkDirty();
                using (backend.EnterAutoreleasePool())
                {
                    _ = controller.StepIfDirty();
                    if (controller.SurfaceTimeoutCount != 0)
                    {
                        return 1;
                    }
                }
            }

            long gcBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < ProviderManagedOnlyBenchmarkFrames; i++)
            {
                controller.MarkDirty();
                using (backend.EnterAutoreleasePool())
                {
                    _ = controller.StepIfDirty();
                    if (controller.SurfaceTimeoutCount != 0)
                    {
                        return 1;
                    }
                }
            }

            gcDeltaBytes = GC.GetAllocatedBytesForCurrentThread() - gcBefore;
        }

        uint maxDrawCalls = customSmoke?.MaxExpectedDrawCalls ?? 1u;
        double maxIdleMiB = customSmoke?.MaxIdleFootprintMiB ?? MaxIdleFootprintMiB;
        double maxActiveMiB = customSmoke?.MaxActiveFootprintMiB ?? MaxActiveRetinaFootprintMiB;
        double idleMiB = idleFootprintBytes / (1024.0 * 1024.0);
        double activeMiB = activeFootprintBytes / (1024.0 * 1024.0);
        string gpuModeLabel = backend.SurfaceKind == RaviaSurfaceKind.CoreAnimationLayer
            ? "MetalWindow"
            : $"ProviderGpuWindow ({provider.PlatformId})";

        Console.WriteLine($"[Ravia M0 SmokeCheck] Mode={gpuModeLabel}");
        Console.WriteLine($"  GPU Swapchain Init:    {swapchainInitMs:F2} ms (gate < {MaxSwapchainInitMs:F2} ms)");
        Console.WriteLine($"  Engine First Frame:    {firstFrameMs:F2} ms (draw_calls={firstStep.Stats.DrawCalls}, instances={firstStep.Stats.InstanceCount}, glyphs={firstStep.Stats.GlyphCount}, gate < {MaxFirstFrameMs:F2} ms)");
        Console.WriteLine($"  Live Idle Frames:      {idleFrames} (gate == 0)");
        Console.WriteLine($"  O(1) ThemeSwap:        {(themeSwapOk ? "PASS" : "FAIL")}");
        Console.WriteLine($"  Live Drawable Cycle:   {liveCycledFrames}/{LiveSwapchainCycleCount} frames");
        if (provider.UsesNativeGpuContext)
        {
            Console.WriteLine($"  Idle phys_footprint:   {idleMiB:F2} MiB ({idleFootprintBytes} B, gate < {maxIdleMiB:F0} MiB)");
            Console.WriteLine($"  Active phys_footprint: {activeMiB:F2} MiB ({activeFootprintBytes} B, gate < {maxActiveMiB:F0} MiB)");
            Console.WriteLine($"  120 Retina Frames:     mean={meanMs:F3} ms, p95={p95Ms:F3} ms at {metrics.PhysicalWidth}x{metrics.PhysicalHeight} (gate < {MaxWarmFrameMs:F2} ms)");
        }

        Console.WriteLine($"  GC Bytes/Warm:         {gcDeltaBytes} B (gate == 0 B)");

        bool passed = true;

        if (liveCycledFrames != LiveSwapchainCycleCount)
        {
            Console.Error.WriteLine($"FAIL: expected {LiveSwapchainCycleCount} live swapchain frames, observed {liveCycledFrames}");
            passed = false;
        }

        if (firstStep.Stats.DrawCalls == 0 || firstStep.Stats.DrawCalls > maxDrawCalls)
        {
            Console.Error.WriteLine($"FAIL: expected 1..{maxDrawCalls} draw calls, observed {firstStep.Stats.DrawCalls}");
            passed = false;
        }

        if (idleFrames != 0)
        {
            Console.Error.WriteLine($"FAIL: observed {idleFrames} spurious idle frames");
            passed = false;
        }

        if (!themeSwapOk)
        {
            Console.Error.WriteLine("FAIL: O(1) theme swap did not take cached redraw path");
            passed = false;
        }

        if (gcDeltaBytes != 0)
        {
            Console.Error.WriteLine($"FAIL: GC heap allocated {gcDeltaBytes} bytes during warm frames");
            passed = false;
        }

        if (provider.UsesNativeGpuContext)
        {
            bool verifyImageTrim = customSmoke?.VerifyAggressiveImageTrim ?? false;

            if (swapchainInitMs >= MaxSwapchainInitMs)
            {
                Console.Error.WriteLine($"FAIL: GPU swapchain init {swapchainInitMs:F2} ms >= {MaxSwapchainInitMs:F2} ms");
                passed = false;
            }

            if (firstFrameMs >= MaxFirstFrameMs)
            {
                Console.Error.WriteLine($"FAIL: engine first frame {firstFrameMs:F2} ms >= {MaxFirstFrameMs:F2} ms");
                passed = false;
            }

            if (idleFootprintBytes == 0 || idleMiB >= maxIdleMiB)
            {
                Console.Error.WriteLine($"FAIL: live idle phys_footprint {idleMiB:F2} MiB >= {maxIdleMiB:F0} MiB (or unavailable)");
                passed = false;
            }

            if (activeFootprintBytes == 0 || activeMiB >= maxActiveMiB)
            {
                Console.Error.WriteLine($"FAIL: active double-buffered Retina phys_footprint {activeMiB:F2} MiB >= {maxActiveMiB:F0} MiB");
                passed = false;
            }

            if (meanMs >= MaxWarmFrameMs || p95Ms >= MaxWarmFrameMs)
            {
                Console.Error.WriteLine($"FAIL: Retina frame latency mean={meanMs:F3} ms / p95={p95Ms:F3} ms >= {MaxWarmFrameMs:F2} ms");
                passed = false;
            }

            RaviaGpuSurface surface = session.GpuSurface!;
            RaviaGpuContext gpuContext = context!;
            RaviaImageCacheStats imgBefore = surface.GetImageCacheStats();
            if (imgBefore.ResidentBytes > options.MaxImageCacheBytes)
            {
                Console.Error.WriteLine($"FAIL: GPU image cache resident {imgBefore.ResidentBytes} B > budget {options.MaxImageCacheBytes} B");
                passed = false;
            }

            if (verifyImageTrim)
            {
                surface.TrimImageCache(gpuContext, aggressive: true);
                if (surface.GetImageCacheStats().ResidentBytes != 0)
                {
                    Console.Error.WriteLine("FAIL: aggressive image cache trim did not release resident GPU bytes to 0");
                    passed = false;
                }
            }
        }

        return passed ? 0 : 1;
    }

    private static void RunTeardownStep(Action step, ref Exception? firstError)
    {
        try
        {
            step();
        }
        catch (Exception ex)
        {
            firstError ??= ex;
        }
    }
}
