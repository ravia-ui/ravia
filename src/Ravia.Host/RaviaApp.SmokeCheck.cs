using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host.Diagnostics;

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

        return RunHeadlessSmokeCheck(options, scene, appConfig, in resolution, failureReporter);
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
        IRaviaBridge bridge;
        RaviaBridgeServices? bridgeServices = null;
        if (appConfig is not null)
        {
            bridgeServices = RaviaAppConfiguration.ResolveBridgeServices(options.BridgeFactory, headlessHostContext);
            bridgeServices.RegisterDefaultIfMissing<IClipboard>(static () => new InMemoryClipboard());
            bridge = bridgeServices;
        }
        else if (options.BridgeFactory is not null)
        {
            bridge = options.BridgeFactory(headlessHostContext);
            bridgeServices = bridge as RaviaBridgeServices;
            bridgeServices?.RegisterDefaultIfMissing<IClipboard>(static () => new InMemoryClipboard());
        }
        else
        {
            bridgeServices = RaviaBridgeServices.WithClipboard(new InMemoryClipboard());
            bridge = bridgeServices;
        }

        Func<IImageFetcher>? imageFetcherFactory = options.ImageFetcherFactory;
        Func<IVideoPlayerFactory>? videoPlayerFactory = options.VideoPlayerFactory;
        INativeHostBackend? nativeHostBackend = null;
        AppearanceHostWiring? appearanceWiring = null;

        try
        {
            if (appConfig is not null)
            {
                if (appConfig.HasAppearanceConfiguration)
                {
                    appearanceWiring = AppearanceHostWiring.AttachForSingleWindow(
                        appConfig,
                        bridgeServices!,
                        scene,
                        AccessibilityPreferences.Default.SystemColorScheme,
                        postToUiThread: null,
                        isUiThread: () => headlessHostContext.IsMainThread,
                        preserveSceneInitialPalette: AppearanceHostWiring.ShouldPreservePrimaryScenePalette(appConfig));
                }

                RaviaPluginContext pluginContext = appConfig.ApplyToHost(
                    headlessHostContext,
                    bridgeServices!,
                    externalTextures,
                    pluginDisposables,
                    imageFetcherFactory,
                    videoPlayerFactory);
                imageFetcherFactory = pluginContext.ImageFetcherFactory ?? imageFetcherFactory;
                videoPlayerFactory = pluginContext.VideoPlayerFactory ?? videoPlayerFactory;
                nativeHostBackend = pluginContext.NativeHostBackend;
            }
            else
            {
                bridgeServices?.RegisterOrUpdateDefault<IExternalTextureHost>(externalTextures, ownsLifetime: false);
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
            if (appearanceWiring is null)
            {
                scene.AttachBridge(bridge);
            }

            scene.AttachPlatformServices(context, clipboard: null, imageManager);
            scene.AttachViewportManager(viewportManager);
            scene.AttachVideoManager(videoManager);
            scene.AttachNativeHostManager(nativeHostManager);
            ComponentSceneFactory.MountDeferredRootIfPending(scene);
            var controller = new FrameLoopController(scene, arena, renderer, metrics);
            appearanceWiring?.BindController(controller);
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
            appearanceWiring?.Dispose();
            scene.UnmountScene();
            scene.AttachNativeHostManager(null);
            scene.AttachVideoManager(null);
            scene.AttachViewportManager(null);
            scene.AttachBridge(null);
            DisposePluginsReverse(pluginDisposables);
            (bridge as IDisposable)?.Dispose();
            headlessHostContext.AttachExternalTextureHost(null);
        }
    }
}
