using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host.Diagnostics;

namespace Ravia.Host;

public static partial class RaviaApp
{
    private const int CpuWarmupFrameCount = 3;
    private const int CpuBenchmarkFrameCount = 24;
    private const double CpuGuiIdleObserveMs = 500.0;
    private const double CpuInformationalFrameGoalMs = 33.3;

    internal static bool QueryIsSoftwareCompiledSafe()
    {
        try
        {
            return RaviaSoftwareRenderer.QueryNativeCapabilities().IsSoftwareCompiled;
        }
        catch
        {
            return false;
        }
    }

    internal sealed class HeadlessRendererStartupProbe : IRendererStartupProbe, ISoftwareRendererPolicySource, IDisposable
    {
        private readonly uint _width;
        private readonly uint _height;
        private readonly bool _isSoftwareCompiled;
        private readonly RaviaSoftwareRendererPolicyState _softwarePolicy;
        private RaviaHeadlessRenderer? _headless;
        private RaviaSoftwareRenderer? _software;
        private bool _disposed;

        public HeadlessRendererStartupProbe(
            uint width,
            uint height,
            bool? softwareCompiledOverride = null,
            RaviaSoftwareRendererPolicyState? softwarePolicyOverride = null)
        {
            _width = Math.Max(1u, width);
            _height = Math.Max(1u, height);
            _isSoftwareCompiled = softwareCompiledOverride ?? QueryIsSoftwareCompiledSafe();
            _softwarePolicy = softwarePolicyOverride ?? RaviaSoftwareRendererPolicy.Current;
        }

        public bool IsSoftwareCompiled => _isSoftwareCompiled;

        public RaviaSoftwareRendererPolicyState SoftwarePolicy => _softwarePolicy;

        public int MaxHardwareAttempts => 1;

        public RaviaStartupProbeOutcome TryCreateHardware(int attemptIndex, bool disallowSystemSoftwareAdapter)
        {
            _ = attemptIndex;
            RaviaSurfaceFlags flags = disallowSystemSoftwareAdapter
                ? RaviaSurfaceFlags.DisallowSystemSoftwareAdapter
                : RaviaSurfaceFlags.None;
            return TryCreateHeadlessGpu(flags, isSystemSoftwareProbe: false);
        }

        public RaviaStartupProbeOutcome TryCreateSystemSoftware() =>
            TryCreateHeadlessGpu(RaviaSurfaceFlags.ForceSystemSoftwareAdapter, isSystemSoftwareProbe: true);

        public RaviaStartupProbeOutcome TryCreateBuiltInCpu(
            uint physicalWidth,
            uint physicalHeight,
            ulong maxImageCacheBytes)
        {
            DisposeUnclaimedHeadless();
            DisposeUnclaimedSoftware();

            if (!_isSoftwareCompiled)
            {
                return RaviaStartupProbeOutcome.Fail(
                    RaviaRendererBackendKind.BuiltInCpu,
                    RaviaRendererFailureStage.UnsupportedMode,
                    RaviaStatus.Unsupported,
                    "Built-in CPU software renderer is not compiled into this build.");
            }

            if (!_softwarePolicy.IsDirectCreationAllowed)
            {
                return RaviaStartupProbeOutcome.Fail(
                    RaviaRendererBackendKind.BuiltInCpu,
                    RaviaRendererFailureStage.UnsupportedMode,
                    RaviaStatus.Unsupported,
                    RaviaSoftwareRendererPolicy.FormatDisabledDetail(_softwarePolicy, forHostAutomaticFallback: false));
            }

            var opts = new RaviaSoftwareRendererOptions
            {
                Width = physicalWidth,
                Height = physicalHeight,
                PreferredFormat = RaviaCpuPixelFormat.Rgba8Premul,
                Flags = 0u,
                MaxImageCacheBytes = maxImageCacheBytes > 0UL
                    ? maxImageCacheBytes
                    : CpuPixelBufferBounds.DefaultImageCacheBytes,
            };

            RaviaStatus status = RaviaSoftwareRenderer.TryCreate(in opts, out RaviaSoftwareRenderer? software);
            if (status != RaviaStatus.Ok || software is null)
            {
                RaviaRendererFailureStage stage = status == RaviaStatus.Unsupported
                    ? RaviaRendererFailureStage.UnsupportedMode
                    : RaviaRendererFailureStage.SoftwareInit;
                string detail = status == RaviaStatus.Unsupported && !RaviaSoftwareRendererPolicy.IsAllowed
                    ? RaviaSoftwareRendererPolicy.FormatDisabledDetail(RaviaSoftwareRendererPolicy.Current, forHostAutomaticFallback: false)
                    : $"ravia_software_create failed ({status}).";
                return RaviaStartupProbeOutcome.Fail(
                    RaviaRendererBackendKind.BuiltInCpu,
                    stage,
                    status,
                    detail);
            }

            _software = software;
            return RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu);
        }

        public RaviaStartupProbeOutcome TryCreateCpuPresenter(uint physicalWidth, uint physicalHeight, float dpiScale)
        {
            _ = physicalWidth;
            _ = physicalHeight;
            _ = dpiScale;
            return RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu);
        }

        public RaviaHeadlessRenderer TakeHeadlessRenderer()
        {
            RaviaHeadlessRenderer headless = _headless
                ?? throw new InvalidOperationException("Headless GPU renderer was not initialized.");
            _headless = null;
            DisposeUnclaimedSoftware();
            return headless;
        }

        public RaviaSoftwareRenderer TakeSoftwareRenderer()
        {
            RaviaSoftwareRenderer software = _software
                ?? throw new InvalidOperationException("Built-in CPU software renderer was not initialized.");
            _software = null;
            DisposeUnclaimedHeadless();
            return software;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            DisposeUnclaimedSoftware();
            DisposeUnclaimedHeadless();
        }

        private RaviaStartupProbeOutcome TryCreateHeadlessGpu(RaviaSurfaceFlags flags, bool isSystemSoftwareProbe)
        {
            Span<RaviaAdapterAttemptInfo> nativeAttempts = stackalloc RaviaAdapterAttemptInfo[RaviaRendererSelector.MaxTotalAttempts];
            RaviaStatus status = RaviaHeadlessRenderer.TryCreateWithReport(
                _width,
                _height,
                flags,
                nativeAttempts,
                out RaviaGpuSelectionReport report,
                out RaviaHeadlessRenderer? headless);

            if (status == RaviaStatus.Ok && headless is not null)
            {
                DisposeUnclaimedHeadless();
                _headless = headless;
                bool isFallback = isSystemSoftwareProbe ||
                    DesktopRendererStartupCoordinator.IsFallbackGpuReport(in report, nativeAttempts);
                return RaviaStartupProbeOutcome.Ok(
                    isFallback ? RaviaRendererBackendKind.SystemSoftwareGpu : RaviaRendererBackendKind.HardwareGpu,
                    adapterName: isFallback ? "System Software GPU" : "Headless GPU",
                    isFallbackAdapter: isFallback);
            }

            headless?.Dispose();
            RaviaRendererFailureStage stage = report.TerminalFailureStage != RaviaRendererFailureStage.None
                ? report.TerminalFailureStage
                : RaviaRendererFailureStage.DeviceCreation;
            string detail = DesktopRendererStartupCoordinator.FormatNativeFailureDetail(in report, nativeAttempts, status);
            return RaviaStartupProbeOutcome.Fail(
                isSystemSoftwareProbe ? RaviaRendererBackendKind.SystemSoftwareGpu : RaviaRendererBackendKind.HardwareGpu,
                stage,
                status,
                detail,
                isFallbackAdapter: isSystemSoftwareProbe);
        }

        private void DisposeUnclaimedHeadless()
        {
            if (_headless is not null)
            {
                _headless.Dispose();
                _headless = null;
            }
        }

        private void DisposeUnclaimedSoftware()
        {
            if (_software is not null)
            {
                _software.Dispose();
                _software = null;
            }
        }
    }

    private sealed class HeadlessCpuBitmapPresenter : ICpuBitmapPresenter
    {
        private uint _width;
        private uint _height;
        private float _dpiScale;

        public HeadlessCpuBitmapPresenter(uint width, uint height, float dpiScale)
        {
            _width = Math.Max(1u, width);
            _height = Math.Max(1u, height);
            _dpiScale = dpiScale > 0f ? dpiScale : 1f;
        }

        public uint PresentedWidth => _width;
        public uint PresentedHeight => _height;
        public float DpiScale => _dpiScale;
        public RaviaCpuPixelFormat PreferredPixelFormat => RaviaCpuPixelFormat.Rgba8Premul;

        public RaviaStatus Present(in RaviaCpuPixelBufferView pixels, float dpiScale)
        {
            if (!pixels.IsValid)
            {
                return RaviaStatus.InvalidArgument;
            }

            _width = pixels.Width;
            _height = pixels.Height;
            _dpiScale = dpiScale;
            return RaviaStatus.Ok;
        }

        public void Resize(uint physicalWidth, uint physicalHeight, float dpiScale)
        {
            _width = Math.Max(1u, physicalWidth);
            _height = Math.Max(1u, physicalHeight);
            _dpiScale = dpiScale > 0f ? dpiScale : _dpiScale;
        }

        public void Invalidate() { }
        public void Clear() { }
        public void Dispose() { }
    }

    [ExcludeFromCodeCoverage]
    private static int RunCpuHeadlessSmokeCheck(
        WindowOptions options,
        IRaviaScene scene,
        RaviaAppConfiguration? appConfig,
        FrameArena arena,
        RaviaGpuContext context,
        RaviaSoftwareRenderer software,
        in RaviaRendererSelectionResult selection,
        ViewportMetrics metrics,
        long startTicks)
    {
        using var viewportManager = new GpuViewportManager(backend: null);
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
                    hostVideoPlayerFactory: null);
                imageFetcherFactory = pluginContext.ImageFetcherFactory ?? imageFetcherFactory;
                nativeHostBackend = pluginContext.NativeHostBackend;
            }
            else
            {
                bridgeServices?.RegisterOrUpdateDefault<IExternalTextureHost>(externalTextures, ownsLifetime: false);
            }

            using var videoManager = new VideoManager(backend: null, playerFactory: null);
            using var nativeHostManager = new NativeHostManager(nativeHostBackend);
            using var presenter = new HeadlessCpuBitmapPresenter(metrics.PhysicalWidth, metrics.PhysicalHeight, metrics.DpiScale);
            using var renderer = new CpuFrameRenderer(
                context,
                software,
                presenter,
                selection.RendererInfo,
                metrics.DpiScale,
                ownsProducer: false,
                ownsPresenter: false);
            double initMs = Stopwatch.GetElapsedTime(startTicks).TotalMilliseconds;

            using var imageManager = new ImageCacheManager(
                context,
                remoteFetcherFactory: imageFetcherFactory);
            imageManager.SetTrimGpuCacheHandler(aggressive => software.TrimImageCache(context, aggressive));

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
            _ = controller.SetRenderCapabilities(RenderCapabilities.None);
            FrameStepResult firstStep = controller.StepIfDirty();
            double firstFrameMs = Stopwatch.GetElapsedTime(startTicks).TotalMilliseconds;

            SmokeCheckOptions? customSmoke = options.SmokeCheckOptions;
            if (customSmoke is { AwaitInitialImages: true })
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

            for (int i = 0; i < CpuWarmupFrameCount; i++)
            {
                controller.MarkDirty();
                _ = controller.StepIfDirty();
            }

            double[] frameMs = new double[CpuBenchmarkFrameCount];
            long gcBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < CpuBenchmarkFrameCount; i++)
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
            ComputeLatencyStats(frameMs, out double meanMs, out double p95Ms);
            ulong footprintBytes = ProcessMetrics.GetPhysicalFootprintBytes();
            double footprintMiB = footprintBytes / (1024.0 * 1024.0);

            ulong effectiveBudget = ResolveEffectiveCpuImageCacheBudget(options.MaxImageCacheBytes);
            bool hasImgStats = software.TryGetImageCacheStats(out RaviaImageCacheStats imgStatsBeforeTrim);
            bool verifyTrim = customSmoke is { VerifyAggressiveImageTrim: true };
            bool hasPostTrimStats = false;
            ulong postTrimResidentBytes = 0UL;
            if (verifyTrim)
            {
                software.TrimImageCache(context, aggressive: true);
                hasPostTrimStats = software.TryGetImageCacheStats(out RaviaImageCacheStats afterTrim);
                postTrimResidentBytes = hasPostTrimStats ? afterTrim.ResidentBytes : ulong.MaxValue;
            }

            bool trimOk = EvaluateAggressiveImageTrim(verifyTrim, hasImgStats, hasPostTrimStats, postTrimResidentBytes);

            RaviaRendererInfo info = controller.RendererInfo;
            Console.WriteLine("[Ravia M14 SmokeCheck] Mode=HeadlessCpu");
            Console.WriteLine($"  Active Backend:        {info.ActiveBackend} (WgpuInitialized={info.WgpuInitialized}, ActiveCapabilities={info.ActiveCapabilities})");
            Console.WriteLine($"  CPU Init:              {initMs:F2} ms");
            Console.WriteLine($"  First Frame:           {firstFrameMs:F2} ms (kind={firstStep.Kind}, draw_calls={firstStep.Stats.DrawCalls}, instances={firstStep.Stats.InstanceCount}, glyphs={firstStep.Stats.GlyphCount})");
            Console.WriteLine($"  {CpuBenchmarkFrameCount} Warm CPU Frames:   mean={meanMs:F3} ms, p95={p95Ms:F3} ms (SW3 informational goal <= {CpuInformationalFrameGoalMs:F1} ms @ 1x)");
            Console.WriteLine($"  GC Bytes/{CpuBenchmarkFrameCount}f:          {gcDeltaBytes} B (gate == 0 B)");
            Console.WriteLine($"  SW2 ThemeSwap:         {(themeSwapOk ? "PASS" : "FAIL")} (FullRender)");
            Console.WriteLine($"  Idle Frames:           {idleFrames} over 500 ms (gate == 0)");
            Console.WriteLine($"  phys_footprint:        {footprintMiB:F2} MiB ({footprintBytes} B, informational)");

            return EvaluateCpuSmokeGates(
                info,
                hasMetalLayer: false,
                firstStep,
                idleFrames,
                themeSwapOk,
                gcDeltaBytes,
                hasImgStats ? imgStatsBeforeTrim.ResidentBytes : 0UL,
                effectiveBudget,
                trimOk);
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

    internal static ulong ResolveEffectiveCpuImageCacheBudget(ulong configuredMaxBytes) =>
        configuredMaxBytes > 0UL ? configuredMaxBytes : CpuPixelBufferBounds.DefaultImageCacheBytes;

    internal static bool EvaluateAggressiveImageTrim(
        bool verifyAggressiveTrim,
        bool hasInitialStats,
        bool hasPostTrimStats,
        ulong postTrimResidentBytes) =>
        !verifyAggressiveTrim || (hasInitialStats && hasPostTrimStats && postTrimResidentBytes == 0UL);

    internal static int EvaluateCpuSmokeGates(
        RaviaRendererInfo info,
        bool hasMetalLayer,
        FrameStepResult firstStep,
        int idleFrames,
        bool themeSwapOk,
        long gcDeltaBytes,
        ulong residentImageBytes,
        ulong maxImageCacheBytes,
        bool trimOk)
    {
        ulong effectiveBudget = ResolveEffectiveCpuImageCacheBudget(maxImageCacheBytes);
        bool passed = true;
        if (info.ActiveBackend != RaviaRendererBackendKind.BuiltInCpu)
        {
            Console.Error.WriteLine($"FAIL: expected BuiltInCpu backend, observed {info.ActiveBackend}");
            passed = false;
        }

        if (info.WgpuInitialized)
        {
            Console.Error.WriteLine("FAIL: expected WgpuInitialized == false in BuiltInCpu mode");
            passed = false;
        }

        if (hasMetalLayer)
        {
            Console.Error.WriteLine("FAIL: expected HasMetalLayer == false in BuiltInCpu GUI mode");
            passed = false;
        }

        if (firstStep.Kind != FrameStepKind.FullRender || firstStep.Stats.DrawCalls == 0)
        {
            Console.Error.WriteLine($"FAIL: expected FullRender with DrawCalls > 0, observed kind={firstStep.Kind}, drawCalls={firstStep.Stats.DrawCalls}");
            passed = false;
        }

        if (idleFrames != 0)
        {
            Console.Error.WriteLine($"FAIL: observed {idleFrames} spurious idle frames");
            passed = false;
        }

        if (!themeSwapOk)
        {
            Console.Error.WriteLine("FAIL: SW2 CPU theme swap did not take FullRender path");
            passed = false;
        }

        if (gcDeltaBytes != 0)
        {
            Console.Error.WriteLine($"FAIL: GC heap allocated {gcDeltaBytes} bytes during warm CPU frames");
            passed = false;
        }

        if (residentImageBytes > effectiveBudget || !trimOk)
        {
            Console.Error.WriteLine($"FAIL: CPU image cache budget/trim check failed (resident={residentImageBytes}, budget={effectiveBudget}, trimOk={trimOk})");
            passed = false;
        }

        return passed ? 0 : 1;
    }

    private static void ComputeLatencyStats(double[] frameMs, out double meanMs, out double p95Ms)
    {
        Array.Sort(frameMs);
        double sum = 0.0;
        for (int i = 0; i < frameMs.Length; i++)
        {
            sum += frameMs[i];
        }

        meanMs = sum / frameMs.Length;
        p95Ms = frameMs[(int)(frameMs.Length * 0.95)];
    }
}
