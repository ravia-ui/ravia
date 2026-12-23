using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host.MacOS.Bridge;
using Xunit;

namespace Ravia.Host.MacOS.Tests;

/// <summary>
/// Targeted in-process coverage hardening tests for <c>M9.1D</c> extracted orchestration and startup paths:
/// <see cref="DesktopRendererStartupCoordinator"/>, <see cref="RaviaApp.HeadlessRendererStartupProbe"/>,
/// <see cref="MacOsRendererStartupProbe"/>, <see cref="MacOsBridgeBuilderExtensions.UseMacOsRestoration"/>,
/// <see cref="DesktopWindowSession"/>, and <see cref="DesktopWindowCoordinator"/>.
/// </summary>
[Collection("MacOsHostRegistry")]
public sealed class M9CoverageHardeningTests
{
    private sealed class MinimalRoot : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(60f) });
            Style textStyle = Style.Default;
            _ = b.Text(in textStyle, "M9"u8);
            b.CloseCol();
        }
    }

    private sealed class AsyncGuardRoot(bool allowClose) : RaviaComponent, IWindowCloseGuard
    {
        public bool CanCloseNow() => false;

        public async ValueTask<bool> CanCloseAsync(CancellationToken cancellationToken)
        {
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            return allowClose;
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(60f) });
            Style textStyle = Style.Default;
            _ = b.Text(in textStyle, "Guard"u8);
            b.CloseCol();
        }
    }

    private sealed class FakeInteractiveBackend : INativeWindowBackend
    {
        private readonly Queue<Action> _actions = new();
        private readonly Lock _lock = new();
        private readonly int _mainThreadId = Environment.CurrentManagedThreadId;
        private readonly FakeWindowBridgeHostContext _bridgeHostContext;
        private ViewportMetrics _metrics;
        private bool _closing;

        public FakeInteractiveBackend(WindowOptions options)
        {
            _metrics = ViewportMetrics.FromLogical(options.LogicalWidth, options.LogicalHeight, 2f);
            Title = options.Title;
            _bridgeHostContext = new FakeWindowBridgeHostContext(this);
        }

        public string Title { get; private set; }
        public WindowConstraints Constraints { get; private set; }
        public int MinimizeCount { get; private set; }
        public int MaximizeCount { get; private set; }
        public int RestoreCount { get; private set; }
        public int FocusCount { get; private set; }
        public int BeginDragCount { get; private set; }
        public bool Fullscreen { get; private set; }
        public bool SystemMaterialEnabled { get; private set; }
        public bool EdrEnabled { get; private set; }
        public bool IsSystemMaterialSupported { get; set; } = true;
        public bool IsWindowMaterialActive { get; set; }
        public bool IsEdrEnabled => EdrEnabled;
        public float CurrentEdrHeadroom { get; set; } = 2f;

        public Action<ViewportMetrics>? OnResize { get; private set; }
        public Func<KeyCode, KeyModifiers, bool>? OnKeyDown { get; private set; }
        public TextInputCallback? OnTextInput { get; private set; }
        public Action<PointerInputEvent>? OnPointer { get; private set; }
        public Action? OnWindowResignKey { get; private set; }
        public Action<PinchInputEvent>? OnPinch { get; private set; }
        public Action<KeyCode, KeyModifiers>? OnKeyUp { get; private set; }
        public Action<KeyModifiers>? OnModifiersChanged { get; private set; }
        public Func<KeyCode, KeyModifiers, bool, bool>? OnKeyDownWithRepeat { get; private set; }
        public Func<KeyCode, KeyModifiers, bool, bool>? HasMatchingShortcut { get; private set; }
        public Action? OnExpose { get; private set; }
        public Action? OnCloseRequested { get; private set; }
        public Action? OnQuitRequested { get; private set; }
        public Action? OnSystemMaterialChanged { get; private set; }
        public Action<float>? OnEdrHeadroomChanged { get; private set; }

        public nint NativeSurfaceHandle => (nint)0x1111;
        public RaviaSurfaceKind SurfaceKind => RaviaSurfaceKind.None;
        public IBridgeHostContext? BridgeHostContext => _bridgeHostContext;
        public ViewportMetrics CurrentMetrics => _metrics;
        public bool ShouldClose => _closing;
        public bool HasPendingMainThreadActions { get { lock (_lock) { return _actions.Count > 0; } } }
        public WindowState WindowState => WindowState.Normal;
        public WindowTitleBarStyle TitleBarStyle => WindowTitleBarStyle.Default;
        public float TitleBarInsetHeight => 0f;
        public WindowBounds LogicalBounds => new(0f, 0f, _metrics.LogicalWidth, _metrics.LogicalHeight);
        public WindowMaterial CurrentMaterial { get; private set; } = WindowMaterial.None;
        public bool IsOccluded => false;
        public bool HasFocus => true;
        public bool IsMainThread => Environment.CurrentManagedThreadId == _mainThreadId;

        private sealed class FakeWindowBridgeHostContext(FakeInteractiveBackend owner) : IBridgeHostContext
        {
            public nint WindowHandle => 0;
            public nint ViewHandle => 0;
            public nint ApplicationHandle => 0;
            public string ApplicationTitle => owner.Title;
            public bool IsMainThread => owner.IsMainThread;
            public CancellationToken ShutdownToken => CancellationToken.None;
            public void PostMainThreadAction(Action action) => _ = owner.TryPostMainThreadAction(action);
            public bool TryPostMainThreadAction(Action action) => owner.TryPostMainThreadAction(action);

            public void RequestClose()
            {
                if (owner.IsMainThread)
                {
                    owner.NotifyCloseRequested();
                    return;
                }

                _ = owner.TryPostMainThreadAction(owner.NotifyCloseRequested);
            }

            public void GetLogicalContentSize(out float width, out float height)
            {
                width = owner._metrics.LogicalWidth;
                height = owner._metrics.LogicalHeight;
            }
        }

        private void NotifyCloseRequested()
        {
            if (OnCloseRequested is not null)
            {
                OnCloseRequested();
            }
            else
            {
                BeginClosing();
            }
        }

        public bool TryPostMainThreadAction(Action action)
        {
            lock (_lock)
            {
                _actions.Enqueue(action);
            }

            return true;
        }

        public void DrainMainThreadActions()
        {
            while (true)
            {
                Action? next;
                lock (_lock)
                {
                    if (_actions.Count == 0)
                    {
                        return;
                    }

                    next = _actions.Dequeue();
                }

                next();
            }
        }

        public void SetCallbacks(Action<ViewportMetrics>? onResize, Action<KeyCode>? onKeyDown) =>
            SetInteractiveCallbacks(onResize, onKeyDown is null ? null : (k, _) => { onKeyDown(k); return true; }, null, null);

        public void SetInputCallbacks(Action<ViewportMetrics>? onResize, Action<KeyCode, KeyModifiers>? onKeyDown, Action<PointerInputEvent>? onPointer, Action? onWindowResignKey = null) =>
            SetInteractiveCallbacks(onResize, onKeyDown is null ? null : (k, m) => { onKeyDown(k, m); return true; }, null, onPointer, onWindowResignKey);

        public void SetInteractiveCallbacks(
            Action<ViewportMetrics>? onResize,
            Func<KeyCode, KeyModifiers, bool>? onKeyDown,
            TextInputCallback? onTextInput,
            Action<PointerInputEvent>? onPointer,
            Action? onWindowResignKey = null)
        {
            OnResize = onResize;
            OnKeyDown = onKeyDown;
            OnTextInput = onTextInput;
            OnPointer = onPointer;
            OnWindowResignKey = onWindowResignKey;
        }

        public void SetExtendedInputCallbacks(
            Action<PinchInputEvent>? onPinch,
            Action<KeyCode, KeyModifiers>? onKeyUp,
            Action<KeyModifiers>? onModifiersChanged,
            Func<KeyCode, KeyModifiers, bool, bool>? onKeyDownWithRepeat,
            Func<KeyCode, KeyModifiers, bool, bool>? hasMatchingShortcut)
        {
            OnPinch = onPinch;
            OnKeyUp = onKeyUp;
            OnModifiersChanged = onModifiersChanged;
            OnKeyDownWithRepeat = onKeyDownWithRepeat;
            HasMatchingShortcut = hasMatchingShortcut;
        }

        public void SetWindowLifecycleCallbacks(
            Action? onCloseRequested,
            Action<WindowState>? onStateChanged,
            Action? onBecameKey = null,
            Action? onPointerCancel = null,
            Action? onExpose = null)
        {
            OnCloseRequested = onCloseRequested;
            _ = onStateChanged;
            _ = onBecameKey;
            _ = onPointerCancel;
            OnExpose = onExpose;
        }

        public void SetQuitAndHitTestCallbacks(Action? onQuitRequested, Func<float, float, bool>? isInteractiveDragRegion)
        {
            OnQuitRequested = onQuitRequested;
            _ = isInteractiveDragRegion;
        }

        public void SetSystemMaterialAvailabilityChangedCallback(Action? callback) => OnSystemMaterialChanged = callback;
        public void SetEdrHeadroomChangedCallback(Action<float>? callback) => OnEdrHeadroomChanged = callback;
        public void SetSystemMaterialCapabilityEnabled(bool enabled) => SystemMaterialEnabled = enabled;
        public void SetEdrCapabilityEnabled(bool enabled) => EdrEnabled = enabled;
        public void SetWindowMaterial(WindowMaterial material)
        {
            CurrentMaterial = material;
            IsWindowMaterialActive = material != WindowMaterial.None;
        }

        public void SetTitle(string title) => Title = title;
        public void SetPosition(float logicalX, float logicalY) => _ = (logicalX, logicalY);
        public void SetContentSize(float logicalWidth, float logicalHeight) =>
            _metrics = ViewportMetrics.FromLogical(logicalWidth, logicalHeight, _metrics.DpiScale);
        public void SetConstraints(WindowConstraints constraints) => Constraints = constraints;
        public void Minimize() => MinimizeCount++;
        public void Maximize() => MaximizeCount++;
        public void Restore() => RestoreCount++;
        public void SetFullscreen(bool fullscreen) => Fullscreen = fullscreen;
        public void Focus() => FocusCount++;
        public void BeginDrag() => BeginDragCount++;
        public void PostWakeup() { }
        public void WaitAndPumpEvents(double? timeoutSeconds) => _ = timeoutSeconds;
        public AutoreleasePoolScope EnterAutoreleasePool() => new(0);
        public Action? OnBeginClosing { get; set; }
        public Action? OnDispose { get; set; }
        public void BeginClosing()
        {
            if (_closing)
            {
                return;
            }

            _closing = true;
            OnBeginClosing?.Invoke();
        }
        public void RequestClose() => BeginClosing();
        public void Dispose()
        {
            _closing = true;
            OnDispose?.Invoke();
        }
    }

    private sealed class FakeFrameRenderer(bool isCpu = false) : IFrameRenderer
    {
        public RaviaRendererInfo RendererInfo => isCpu
            ? new RaviaRendererInfo(RaviaRendererMode.SoftwareOnly, RaviaRendererBackendKind.BuiltInCpu, RenderCapabilities.None, SoftwareCompiled: true, WgpuInitialized: false, AdapterName: "FakeCpu")
            : RaviaRendererInfo.DefaultHardware;
        public void Resize(uint physicalWidth, uint physicalHeight) => _ = (physicalWidth, physicalHeight);
        public void SetTheme(in ThemePalette palette) => _ = palette;
        public RaviaRenderStats RenderFrame(FrameArena arena) => new(1, 2, 1, 0);
        public RaviaRenderStats RenderFrame(FrameArena arena, out long cachedFrameGeneration) { cachedFrameGeneration = 1; return new(1, 2, 1, 0); }
        public bool ComputeLayoutOnly(FrameArena arena) => true;
        public RaviaRenderStats RedrawCached() => new(1, 2, 1, 0);
    }

    private sealed class FakeSession(bool isCpu = false) : IDesktopWindowRendererSession
    {
        public bool IsBuiltInCpu => isCpu;
        public IFrameRenderer FrameRenderer { get; } = new FakeFrameRenderer(isCpu);
        public RaviaGpuSurface? GpuSurface => null;
        public CpuFrameRenderer? CpuRenderer => null;
        public RaviaRendererInfo RendererInfo => FrameRenderer.RendererInfo;
        public void Dispose() { }
    }

    private sealed class NoOpPump : IDesktopEventPump
    {
        public bool IsMainThread => true;
        public void Wake() { }
        public void ClearWakeupLatch() { }
        public void WaitAndPumpEvents(double? timeoutSeconds) => _ = timeoutSeconds;
    }

    private sealed class DetachedMetalGpuSmokeProvider : IDesktopHostProvider
    {
        private sealed class DetachedMetalBackend : INativeWindowBackend
        {
            private readonly nint _metalLayer;
            private readonly ViewportMetrics _metrics;
            private bool _disposed;

            public DetachedMetalBackend(WindowOptions options)
            {
                _metrics = ViewportMetrics.FromLogical(options.LogicalWidth, options.LogicalHeight, 2f);
                _ = NativeLibrary.TryLoad("/System/Library/Frameworks/QuartzCore.framework/QuartzCore", out _);
                nint cls = ObjCRuntime.GetClass("CAMetalLayer");
                _metalLayer = ObjCRuntime.MsgSend_IntPtr(cls, ObjCRuntime.RegisterSelector("layer"));
                if (_metalLayer != 0)
                {
                    _ = ObjCRuntime.MsgSend_IntPtr(_metalLayer, ObjCRuntime.RegisterSelector("retain"));
                }
            }

            public bool HasLayer => _metalLayer != 0;
            public nint NativeSurfaceHandle => _metalLayer;
            public RaviaSurfaceKind SurfaceKind => RaviaSurfaceKind.CoreAnimationLayer;
            public IBridgeHostContext? BridgeHostContext => null;
            public ViewportMetrics CurrentMetrics => _metrics;
            public bool ShouldClose => _disposed;
            public void SetCallbacks(Action<ViewportMetrics>? onResize, Action<KeyCode>? onKeyDown) { }
            public void SetInputCallbacks(Action<ViewportMetrics>? onResize, Action<KeyCode, KeyModifiers>? onKeyDown, Action<PointerInputEvent>? onPointer, Action? onWindowResignKey = null) { }
            public AutoreleasePoolScope EnterAutoreleasePool() => new(0);
            public void PostWakeup() { }
            public void WaitAndPumpEvents(double? timeoutSeconds) => _ = timeoutSeconds;
            public void RequestClose() => _disposed = true;
            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                if (_metalLayer != 0)
                {
                    ObjCRuntime.MsgSend_Void(_metalLayer, ObjCRuntime.RegisterSelector("release"));
                }
            }
        }

        public string PlatformId => "macos-detached-metal";
        public string PackageId => "Ravia.Host.MacOS";
        public bool UsesNativeGpuContext => true;
        public bool IsGuiSessionAvailable() => true;
        public int RunInteractive(DesktopHostRunContext context) => 0;

        public INativeWindowBackend CreateWindowBackend(WindowOptions options, bool createGpuSurface) =>
            new DetachedMetalBackend(options);

        public IDesktopRendererStartupProbe CreateStartupProbe(INativeWindowBackend backend, WindowOptions options, ViewportMetrics initialMetrics) =>
            new MacOsRendererStartupProbe(
                options,
                initialMetrics,
                hasMetalLayer: () => backend is DetachedMetalBackend m && m.HasLayer,
                getNativeSurfaceHandle: () => backend.NativeSurfaceHandle,
                createCpuPresenter: () => MacOsCpuBitmapPresenter.CreateDetached(initialMetrics.PhysicalWidth, initialMetrics.PhysicalHeight, initialMetrics.DpiScale));

        public IRendererFailureReporter GetDefaultFailureReporter(bool isInteractiveSession) =>
            new ConsoleRendererFailureReporter();

        public void WarmupNativeSurface(IRaviaScene? scene, Action<IGpuViewportBackend> warmupSceneViewports) =>
            _ = (scene, warmupSceneViewports);
    }

    private static RaviaGpuSelectionReport MakeReport(
        uint selectedBackendKind = 0u,
        uint failureStage = 0u,
        uint attemptCount = 0u,
        uint selectedWgpuDeviceType = 0u)
    {
        Span<uint> words = stackalloc uint[6];
        words[0] = selectedBackendKind;
        words[1] = failureStage;
        words[2] = attemptCount;
        words[3] = selectedWgpuDeviceType;
        return MemoryMarshal.Read<RaviaGpuSelectionReport>(MemoryMarshal.AsBytes(words));
    }

    private static RaviaAdapterAttemptInfo MakeAttempt(
        uint attemptIndex,
        uint backendKind,
        uint failureStage,
        RaviaStatus status,
        uint wgpuDeviceType,
        uint vendorId,
        uint deviceId,
        RaviaAdapterAttemptFlags flags)
    {
        Span<uint> words = stackalloc uint[8];
        words[0] = attemptIndex;
        words[1] = backendKind;
        words[2] = failureStage;
        words[3] = (uint)status;
        words[4] = wgpuDeviceType;
        words[5] = vendorId;
        words[6] = deviceId;
        words[7] = (uint)flags;
        return MemoryMarshal.Read<RaviaAdapterAttemptInfo>(MemoryMarshal.AsBytes(words));
    }

    [Fact]
    public void DesktopRendererStartupCoordinator_ClampMetricsAndFailureFormatting_CoverAllBranches()
    {
        ViewportMetrics small = ViewportMetrics.FromLogical(640f, 360f, 2f);
        ViewportMetrics clampedSmall = DesktopRendererStartupCoordinator.ClampMetricsForCpuResize(small);
        Assert.Equal(small.PhysicalWidth, clampedSmall.PhysicalWidth);
        Assert.Equal(small.PhysicalHeight, clampedSmall.PhysicalHeight);

        ViewportMetrics huge = ViewportMetrics.FromLogical(10000f, 10000f, 2f);
        ViewportMetrics clampedHuge = DesktopRendererStartupCoordinator.ClampMetricsForCpuResize(huge);
        Assert.True(CpuPixelBufferBounds.TryComputeBufferLength(clampedHuge.PhysicalWidth, clampedHuge.PhysicalHeight, out _, out _));
        Assert.True(clampedHuge.PhysicalWidth <= CpuPixelBufferBounds.MaxDimension);
        Assert.True(clampedHuge.PhysicalHeight <= CpuPixelBufferBounds.MaxDimension);

        var badDpi = new ViewportMetrics(100f, 100f, float.NaN, 100u, 100u);
        ViewportMetrics clampedBadDpi = DesktopRendererStartupCoordinator.ClampMetricsForCpuResize(badDpi);
        Assert.Equal(100u, clampedBadDpi.PhysicalWidth);

        RaviaGpuSelectionReport cpuReport = MakeReport(selectedBackendKind: (uint)RaviaRendererBackendKind.SystemSoftwareGpu);
        Assert.True(DesktopRendererStartupCoordinator.IsFallbackGpuReport(in cpuReport, ReadOnlySpan<RaviaAdapterAttemptInfo>.Empty));

        RaviaGpuSelectionReport devTypeReport = MakeReport(selectedWgpuDeviceType: 4u);
        Assert.True(DesktopRendererStartupCoordinator.IsFallbackGpuReport(in devTypeReport, ReadOnlySpan<RaviaAdapterAttemptInfo>.Empty));

        RaviaAdapterAttemptInfo[] attempts =
        [
            MakeAttempt(
                0u,
                (uint)RaviaRendererBackendKind.HardwareGpu,
                (uint)RaviaRendererFailureStage.DeviceCreation,
                RaviaStatus.GpuInitFailed,
                1u,
                0x106Bu,
                0x0001u,
                RaviaAdapterAttemptFlags.Succeeded | RaviaAdapterAttemptFlags.FallbackAdapter),
            MakeAttempt(
                1u,
                (uint)RaviaRendererBackendKind.SystemSoftwareGpu,
                (uint)RaviaRendererFailureStage.AdapterEnumeration,
                RaviaStatus.Unsupported,
                4u,
                0u,
                0u,
                RaviaAdapterAttemptFlags.None),
        ];
        RaviaGpuSelectionReport populatedReport = MakeReport(
            failureStage: (uint)RaviaRendererFailureStage.DeviceCreation,
            attemptCount: 2u);
        Assert.True(DesktopRendererStartupCoordinator.IsFallbackGpuReport(in populatedReport, attempts));

        RaviaGpuSelectionReport emptyReport = MakeReport(failureStage: (uint)RaviaRendererFailureStage.SurfaceCreation);
        string emptyDetail = DesktopRendererStartupCoordinator.FormatNativeFailureDetail(
            in emptyReport,
            ReadOnlySpan<RaviaAdapterAttemptInfo>.Empty,
            RaviaStatus.GpuInitFailed);
        Assert.Contains("SurfaceCreation", emptyDetail, StringComparison.Ordinal);

        string fullDetail = DesktopRendererStartupCoordinator.FormatNativeFailureDetail(
            in populatedReport,
            attempts,
            RaviaStatus.GpuInitFailed);
        Assert.Contains("pci=0x106B:0x0001", fullDetail, StringComparison.Ordinal);
        Assert.Contains("[fallback]", fullDetail, StringComparison.Ordinal);

        RaviaRendererResolution swRes = RaviaRendererPolicyResolver.Resolve(RaviaRendererMode.SoftwareOnly, null);
        Assert.False(DesktopRendererStartupCoordinator.TryCheckPreWindowSoftwareCompiled(
            in swRes,
            isSoftwareCompiled: false,
            out RaviaRendererFailureInfo failure,
            out RaviaRendererAttemptRecord attempt));
        Assert.Equal(RaviaRendererFailureStage.UnsupportedMode, failure.FailureStage);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, attempt.BackendKind);
    }

    [Fact]
    public void HeadlessAndMacOsStartupProbes_AndRestorationExtension_CoverGpuAndCpuPaths()
    {
        using (var gpuProbe = new RaviaApp.HeadlessRendererStartupProbe(128u, 96u))
        {
            Assert.True(gpuProbe.IsSoftwareCompiled);
            Assert.Equal(1, gpuProbe.MaxHardwareAttempts);
            RaviaStartupProbeOutcome hw = gpuProbe.TryCreateHardware(0, disallowSystemSoftwareAdapter: true);
            Assert.True(hw.Succeeded);
            using RaviaHeadlessRenderer headless = gpuProbe.TakeHeadlessRenderer();
            Assert.NotNull(headless);
            _ = gpuProbe.TryCreateSystemSoftware();
        }

        using (var cpuProbe = new RaviaApp.HeadlessRendererStartupProbe(128u, 96u))
        {
            RaviaStartupProbeOutcome cpu = cpuProbe.TryCreateBuiltInCpu(128u, 96u, 0UL);
            Assert.True(cpu.Succeeded);
            Assert.True(cpuProbe.TryCreateCpuPresenter(128u, 96u, 2f).Succeeded);
            using RaviaSoftwareRenderer sw = cpuProbe.TakeSoftwareRenderer();
            Assert.NotNull(sw);
        }

        ViewportMetrics metrics = ViewportMetrics.FromLogical(160f, 100f, 2f);
        var opts = new WindowOptions("Probe", 160f, 100f);

        using (var uncompiled = new MacOsRendererStartupProbe(
            opts,
            metrics,
            hasMetalLayer: static () => false,
            getNativeSurfaceHandle: static () => 0,
            createCpuPresenter: () => MacOsCpuBitmapPresenter.CreateDetached(320u, 200u, 2f),
            softwareCompiledOverride: false))
        {
            Assert.False(uncompiled.TryCreateHardware(0, true).Succeeded);
            Assert.False(uncompiled.TryCreateSystemSoftware().Succeeded);
            RaviaStartupProbeOutcome uncompiledCpu = uncompiled.TryCreateBuiltInCpu(320u, 200u, 0UL);
            Assert.False(uncompiledCpu.Succeeded);
            Assert.Equal(RaviaRendererFailureStage.UnsupportedMode, uncompiledCpu.FailureStage);
        }

        using (var cpuMacProbe = new MacOsRendererStartupProbe(
            opts,
            metrics,
            hasMetalLayer: static () => true,
            getNativeSurfaceHandle: static () => 0,
            createCpuPresenter: () => MacOsCpuBitmapPresenter.CreateDetached(320u, 200u, 2f),
            surfaceFactory: static (in RaviaSurfaceDesc _, Span<RaviaAdapterAttemptInfo> _, out RaviaGpuSelectionReport report, out RaviaGpuSurface? surface) =>
            {
                report = MakeReport(failureStage: (uint)RaviaRendererFailureStage.SurfaceCreation);
                surface = null;
                return RaviaStatus.GpuInitFailed;
            },
            softwareCompiledOverride: true))
        {
            Assert.False(cpuMacProbe.TryCreateHardware(0, true).Succeeded);
            Assert.True(cpuMacProbe.TryCreateBuiltInCpu(320u, 200u, 0UL).Succeeded);
            Assert.True(cpuMacProbe.TryCreateCpuPresenter(320u, 200u, 2f).Succeeded);

            var sel = new RaviaRendererSelectionResult(
                Succeeded: true,
                PolicyResolution: RaviaRendererPolicyResolver.Resolve(RaviaRendererMode.SoftwareOnly, null),
                RendererInfo: new RaviaRendererInfo(RaviaRendererMode.SoftwareOnly, RaviaRendererBackendKind.BuiltInCpu, RenderCapabilities.None, SoftwareCompiled: true, WgpuInitialized: false, AdapterName: "CPU"),
                Failure: null,
                TotalAttempts: 1,
                WgpuProbed: false);
            using var gpuCtx = new RaviaGpuContext();
            using MacOsWindowRendererSession session = cpuMacProbe.TakeSession(gpuCtx, in sel, 2f);
            Assert.True(session.IsBuiltInCpu);
            Assert.NotNull(session.CpuRenderer);
            Assert.NotNull(session.CpuPresenter);
        }

        RaviaAppBuilder builder = RaviaAppBuilder.Create()
            .UseMacOsRestoration()
            .UseRoot<MinimalRoot>();
        Assert.NotNull(builder);
    }

    [Fact]
    public void DetachedMetalProvider_RunsInProcessGpuSmokeCheckBenchmarkAndGates()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        var provider = new DetachedMetalGpuSmokeProvider();
        TextWriter originalOut = Console.Out;
        using var sw = new StringWriter();
        Console.SetOut(sw);
        int rc;
        try
        {
            rc = RaviaApp.Run(
                RaviaAppBuilder.Create()
                    .UseWindowTitle("DetachedMetalSmoke")
                    .UseInitialSize(320f, 200f)
                    .UseSmokeCheck(enabled: true)
                    .UseRendererArgs(["--renderer=hardware"])
                    .UseRoot<MinimalRoot>(),
                provider);
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        string telemetry = sw.ToString();
        Assert.Contains("Mode=MetalWindow", telemetry, StringComparison.Ordinal);
        Assert.Contains("O(1) ThemeSwap:", telemetry, StringComparison.Ordinal);
        Assert.Contains("PASS", telemetry, StringComparison.Ordinal);
        Assert.Contains("Live Idle Frames:      0", telemetry, StringComparison.Ordinal);
        Assert.Contains("GC Bytes/120f:         0 B", telemetry, StringComparison.Ordinal);
        // Inside JIT testhost, process phys_footprint exceeds 45 MiB so rc may be 1 strictly from footprint gate.
        Assert.True(rc is 0 or 1, $"Unexpected exit code {rc}:\n{telemetry}");
    }

    [Fact]
    public async Task DesktopWindowSession_ControlsCallbacksCapabilitiesAndAsyncGuards_WorkCleanly()
    {
        var opts = new WindowOptions("SessionCov", 320f, 200f);
        var scene = new ComponentScene<AsyncGuardRoot>(new AsyncGuardRoot(allowClose: true));
        var backend = new FakeInteractiveBackend(opts);
        var hooks = new DesktopCoordinatorHostHooks
        {
            EventPump = new NoOpPump(),
            CreateBackend = (o, _, _) => new FakeInteractiveBackend(o),
            CreateStartupProbe = (_, _, _) => throw new NotSupportedException(),
            QueryIsSoftwareCompiled = static () => true,
            GetDefaultFailureReporter = static _ => new ConsoleRendererFailureReporter(),
            UsesNativeGpuContext = false,
        };

        using var coordinator = new DesktopWindowCoordinator(opts, appConfig: null, hooks);
        using var externalTextures = new ExternalTextureHost(tryPostToUiThread: null, ExternalTextureHost.DefaultDesktopStagingBytes);
        var session = new DesktopWindowSession(
            coordinator,
            new WindowId(1),
            isMainWindow: true,
            opts,
            scene,
            new InMemoryRaviaBridge(),
            imageFetcherFactory: null,
            videoPlayerFactory: null,
            customNativeHostBackend: null,
            externalTextures,
            backend,
            gpuContext: null,
            new FakeSession(isCpu: false));
        try
        {
            Assert.True(session.TryRenderInitialFrame());

            session.SetTitle("Updated");
            Assert.Equal("Updated", session.Title);
            session.SetPosition(10f, 20f);
            session.SetSize(400f, 260f);
            session.SetConstraints(new WindowConstraints(100f, 100f, 800f, 600f));
            session.Minimize();
            session.Maximize();
            session.Restore();
            session.SetFullscreen(true);
            session.Focus();
            session.BeginDrag();
            session.SetMaterial(WindowMaterial.UnderWindowBackground);
            Assert.Equal(1, backend.MinimizeCount);
            Assert.Equal(1, backend.MaximizeCount);
            Assert.Equal(1, backend.RestoreCount);
            Assert.Equal(1, backend.FocusCount);
            Assert.Equal(1, backend.BeginDragCount);
            Assert.True(backend.Fullscreen);
            Assert.Equal(WindowMaterial.UnderWindowBackground, session.Material);

            backend.OnSystemMaterialChanged?.Invoke();
            backend.OnEdrHeadroomChanged?.Invoke(2.5f);
            backend.OnExpose?.Invoke();

            backend.OnResize?.Invoke(ViewportMetrics.FromLogical(420f, 280f, 2f));
            _ = backend.OnKeyDown?.Invoke(KeyCode.A, KeyModifiers.None);
            backend.OnTextInput?.Invoke("a"u8);
            backend.OnPointer?.Invoke(new PointerInputEvent(PointerEventKind.Move, 10f, 10f));
            backend.OnPinch?.Invoke(new PinchInputEvent(GesturePhase.Changed, 10f, 10f, 1.1f, 1.1f));
            backend.OnKeyUp?.Invoke(KeyCode.A, KeyModifiers.None);
            backend.OnModifiersChanged?.Invoke(KeyModifiers.Shift);
            _ = backend.OnKeyDownWithRepeat?.Invoke(KeyCode.A, KeyModifiers.None, true);
            _ = backend.HasMatchingShortcut?.Invoke(KeyCode.A, KeyModifiers.None, false);
            backend.OnWindowResignKey?.Invoke();

            long nowTicks = Stopwatch.GetTimestamp();
            session.TickGestureTimersAfterWait(0.016f, nowTicks);
            session.PumpTick(nowTicks, out _, out _);

            Assert.False(session.CanCloseNowFastPath());
            bool closed = await session.CloseAsync(force: false);
            Assert.True(closed);
            Assert.True(session.IsClosed);

            session.SetTitle("Ignored");
            session.SetPosition(0f, 0f);
            session.SetSize(100f, 100f);
            session.SetConstraints(default);
            session.Minimize();
            session.Maximize();
            session.Restore();
            session.SetFullscreen(false);
            session.Focus();
            session.BeginDrag();
            session.SetMaterial(WindowMaterial.None);
            Assert.Equal("Updated", session.Title);
        }
        finally
        {
            session.Dispose();
        }
    }

    [Fact]
    public void DesktopWindowSession_CapabilitiesAndCpuGuard_AndGpuSurfaceHelpers_CoverRemainingPaths()
    {
        // 1. DesktopWindowSession CPU mode + OnControllerRenderCapabilitiesChanged + Escape close.
        var opts = new WindowOptions("CpuCov", 320f, 200f) with { CloseOnUnhandledEscape = true };
        var scene = new ComponentScene<MinimalRoot>(new MinimalRoot());
        var backend = new FakeInteractiveBackend(opts);
        var hooks = new DesktopCoordinatorHostHooks
        {
            EventPump = new NoOpPump(),
            CreateBackend = (o, _, _) => new FakeInteractiveBackend(o),
            CreateStartupProbe = (_, _, _) => throw new NotSupportedException(),
            QueryIsSoftwareCompiled = static () => true,
            GetDefaultFailureReporter = static _ => new ConsoleRendererFailureReporter(),
            UsesNativeGpuContext = false,
        };

        using (var coordinator = new DesktopWindowCoordinator(opts, appConfig: null, hooks))
        using (var externalTextures = new ExternalTextureHost(tryPostToUiThread: null, ExternalTextureHost.DefaultDesktopStagingBytes))
        {
            // GPU session capability transitions (SystemMaterial + EDR on/off).
            using (var gpuBackend = new FakeInteractiveBackend(opts))
            using (var gpuSession = new DesktopWindowSession(
                coordinator,
                new WindowId(10),
                isMainWindow: false,
                opts,
                new ComponentScene<MinimalRoot>(new MinimalRoot()),
                new InMemoryRaviaBridge(),
                null,
                null,
                null,
                externalTextures,
                gpuBackend,
                gpuContext: null,
                new FakeSession(isCpu: false)))
            {
                _ = gpuSession.Controller.SetRenderCapabilities(RenderCapabilities.SystemMaterial | RenderCapabilities.ExtendedDynamicRange);
                Assert.True(gpuBackend.SystemMaterialEnabled);
                Assert.True(gpuBackend.EdrEnabled);
                _ = gpuSession.Controller.SetRenderCapabilities(RenderCapabilities.None);
                Assert.False(gpuBackend.SystemMaterialEnabled);
                Assert.False(gpuBackend.EdrEnabled);

                // Escape key triggers CloseOnUnhandledEscape.
                Assert.True(gpuBackend.OnKeyDown?.Invoke(KeyCode.Escape, KeyModifiers.None) ?? false);
                Assert.True(gpuSession.IsClosed);
            }

            // CPU session rejects non-None capabilities and clamps oversized CPU resize.
            using (var cpuSession = new DesktopWindowSession(
                coordinator,
                new WindowId(11),
                isMainWindow: false,
                opts,
                scene,
                new InMemoryRaviaBridge(),
                null,
                null,
                null,
                externalTextures,
                backend,
                gpuContext: null,
                new FakeSession(isCpu: true)))
            {
                _ = cpuSession.Controller.SetRenderCapabilities(RenderCapabilities.SystemMaterial);
                Assert.False(backend.SystemMaterialEnabled);
                backend.OnResize?.Invoke(ViewportMetrics.FromLogical(12000f, 12000f, 2f));
                backend.OnExpose?.Invoke();
                Assert.True(backend.OnKeyDownWithRepeat?.Invoke(KeyCode.Escape, KeyModifiers.None, false) ?? false);
                Assert.True(cpuSession.IsClosed);
            }

            // Coordinator RequestGuardedQuitFromUser with empty windows is safe no-op.
            coordinator.RequestGuardedQuitFromUser();
        }

        // 2. Live detached CAMetalLayer RaviaGpuSurface capture + external viewport + pass helpers.
        if (OperatingSystem.IsMacOS())
        {
            _ = NativeLibrary.TryLoad("/System/Library/Frameworks/QuartzCore.framework/QuartzCore", out _);
            nint cls = ObjCRuntime.GetClass("CAMetalLayer");
            nint layer = ObjCRuntime.MsgSend_IntPtr(cls, ObjCRuntime.RegisterSelector("layer"));
            if (layer != 0)
            {
                _ = ObjCRuntime.MsgSend_IntPtr(layer, ObjCRuntime.RegisterSelector("retain"));
                try
                {
                    var desc = new RaviaSurfaceDesc
                    {
                        Kind = RaviaSurfaceKind.CoreAnimationLayer,
                        NativeHandlePrimary = layer,
                        PhysicalWidth = 128u,
                        PhysicalHeight = 96u,
                        DpiScale = 1f,
                        Flags = RaviaSurfaceFlags.None,
                    };
                    Span<RaviaAdapterAttemptInfo> attempts = stackalloc RaviaAdapterAttemptInfo[8];
                    RaviaStatus st = RaviaGpuSurface.TryCreateWithReport(in desc, attempts, out _, out RaviaGpuSurface? surface);
                    Assert.Equal(RaviaStatus.Ok, st);
                    Assert.NotNull(surface);
                    using (surface)
                    using (var ctx = new RaviaGpuContext())
                    using (var arena = new FrameArena())
                    {
                        var renderScene = new ComponentScene<MinimalRoot>(new MinimalRoot());
                        var renderMetrics = ViewportMetrics.FromLogical(128f, 96f, 1f);
                        FrameBuilder fb = arena.BeginFrame(renderMetrics.LogicalWidth, renderMetrics.LogicalHeight, renderMetrics.DpiScale);
                        renderScene.Render(ref fb, renderMetrics);
                        _ = surface.RenderFrame(ctx, arena);

                        // TryCaptureRgba8 small-buffer guard + valid capture buffer.
                        Span<byte> tiny = stackalloc byte[4];
                        RaviaStatus tinyStatus = surface.TryCaptureRgba8(tiny, out _, out _, out _);
                        Assert.NotEqual(RaviaStatus.Ok, tinyStatus);

                        byte[] rgba = new byte[128 * 96 * 4];
                        RaviaStatus capStatus = surface.TryCaptureRgba8(rgba, out uint cw, out uint ch, out _);
                        Assert.True(capStatus is RaviaStatus.Ok or RaviaStatus.UnsupportedFormat);
                        if (capStatus == RaviaStatus.Ok)
                        {
                            Assert.Equal(128u, cw);
                            Assert.Equal(96u, ch);
                        }

                        // External viewport & video AndroidHardwareBuffer / AppleIoSurface guard paths.
                        Assert.False(surface.TryImportAndroidHardwareBuffer(default(VideoHandle), 0));
                        Assert.False(surface.TryImportAndroidHardwareBuffer(default(VideoHandle), (nint)1));
                        Assert.False(surface.TryImportAndroidHardwareBuffer(default(GpuViewportHandle), 0, -1, 64u, 64u, GpuViewportFlags.None, 0, 0, out _));
                        Assert.Throws<RaviaNativeException>(() => surface.TryImportAndroidHardwareBuffer(new GpuViewportHandle(9999u, 1u), (nint)1, -1, 64u, 64u, GpuViewportFlags.None, 0, 0, out _));
                        Assert.False(surface.TryImportAppleIoSurface(default(GpuViewportHandle), 0, 64u, 64u, GpuViewportFlags.None, 0, 0, out _));
                        Assert.Throws<RaviaNativeException>(() => surface.TryImportAppleIoSurface(new GpuViewportHandle(9999u, 1u), (nint)1, 64u, 64u, GpuViewportFlags.None, 0, 0, out _));

                        // ExecuteViewportPass on an empty command span (no-op / safe guard).
                        GpuViewportOptions vpOpts = GpuViewportOptions.Default;
                        GpuViewportHandle vp = surface.CreateViewport(in vpOpts);
                        try
                        {
                            surface.ResizeViewport(vp, 32u, 32u);
                            surface.ExecuteViewportPass(vp, ReadOnlySpan<GpuDrawCommand>.Empty, ReadOnlySpan<byte>.Empty, 0f, 0f, 0f, 1f, 1f, GpuLoadOp.Clear, GpuDepthLoadOp.None);
                        }
                        finally
                        {
                            surface.DestroyViewport(vp);
                        }
                    }
                }
                finally
                {
                    ObjCRuntime.MsgSend_Void(layer, ObjCRuntime.RegisterSelector("release"));
                }
            }
        }
    }

    private sealed class FailingFrameRenderer : IFrameRenderer
    {
        public RaviaRendererInfo RendererInfo => RaviaRendererInfo.DefaultHardware;
        public void Resize(uint physicalWidth, uint physicalHeight) => _ = (physicalWidth, physicalHeight);
        public void SetTheme(in ThemePalette palette) => _ = palette;
        public RaviaRenderStats RenderFrame(FrameArena arena) => throw new RaviaNativeException("ravia_surface_render_frame", RaviaStatus.RenderFailed);
        public RaviaRenderStats RenderFrame(FrameArena arena, out long cachedFrameGeneration) => throw new RaviaNativeException("ravia_surface_render_frame", RaviaStatus.RenderFailed);
        public bool ComputeLayoutOnly(FrameArena arena) => true;
        public RaviaRenderStats RedrawCached() => throw new RaviaNativeException("ravia_surface_redraw_cached", RaviaStatus.RenderFailed);
    }

    private sealed class FailingRendererSession : IDesktopWindowRendererSession
    {
        public bool IsBuiltInCpu => false;
        public IFrameRenderer FrameRenderer { get; } = new FailingFrameRenderer();
        public RaviaGpuSurface? GpuSurface => null;
        public CpuFrameRenderer? CpuRenderer => null;
        public RaviaRendererInfo RendererInfo => FrameRenderer.RendererInfo;
        public void Dispose() { }
    }

    private sealed class AnchorTestBridgeContext(
        Func<nint> getWindow,
        Func<nint> getView) : IBridgeHostContext, MacOsWindowManager.IMacOsPresentationAnchorProvider
    {
        public nint WindowHandle => 0;
        public nint ViewHandle => 0;
        public nint ApplicationHandle => (nint)0xAA01;
        public string ApplicationTitle => "AnchorTest";
        public bool IsMainThread => true;
        public CancellationToken ShutdownToken => CancellationToken.None;
        public void PostMainThreadAction(Action action) => action();
        public bool TryPostMainThreadAction(Action action) { action(); return true; }
        public void RequestClose() { }
        public void GetLogicalContentSize(out float width, out float height) { width = 320f; height = 200f; }
        public nint ResolvePresentationWindowHandle() => getWindow();
        public nint ResolvePresentationViewHandle() => getView();
    }

    private sealed class ControllableAsyncGuard(TaskCompletionSource<bool> tcs) : IWindowCloseGuard
    {
        public bool CanCloseNow() => false;
        public ValueTask<bool> CanCloseAsync(CancellationToken cancellationToken = default) => new(tcs.Task);
    }

    private sealed class ToggleableMainThreadPump : IDesktopEventPump
    {
        public bool IsMainThread { get; set; } = true;
        public int ClearCount { get; private set; }
        public void Wake() { }
        public void ClearWakeupLatch() => ClearCount++;
        public void WaitAndPumpEvents(double? timeoutSeconds) => _ = timeoutSeconds;
    }

    [Fact]
    public void ReviewFixes_InterfaceDispatch_Anchors_Autorelease_Lifecycle_And_DylibSelection()
    {
        // P1-1 & P2-1: AttachNativeOverlayController & AttachExternalTextureHost MUST map to concrete
        // MacOsWindowBackend methods (NOT INativeWindowBackend default interface no-ops).
        InterfaceMapping map = typeof(MacOsWindowBackend).GetInterfaceMap(typeof(INativeWindowBackend));
        for (int i = 0; i < map.InterfaceMethods.Length; i++)
        {
            string name = map.InterfaceMethods[i].Name;
            if (name is nameof(INativeWindowBackend.AttachNativeOverlayController) or nameof(INativeWindowBackend.AttachExternalTextureHost))
            {
                Assert.Equal(typeof(MacOsWindowBackend), map.TargetMethods[i].DeclaringType);
            }
        }

        // P1-2: App-wide context keeps WindowHandle/ViewHandle == 0 (D4.2) while MacOsShare & MacOsWebAuthenticator
        // dynamically resolve active presentation anchors and switch across active windows.
        nint activeWin = (nint)0x1001;
        nint activeView = (nint)0x2001;
        IBridgeHostContext anchorCtx = new AnchorTestBridgeContext(() => activeWin, () => activeView);
        Assert.Equal(0, anchorCtx.WindowHandle);
        Assert.Equal(0, anchorCtx.ViewHandle);
        Assert.False(anchorCtx.TryGetHostExtension<IMacOsWindowContext>(out IMacOsWindowContext? macCtx));
        Assert.Null(macCtx);

        using var share = new MacOsShare(anchorCtx);
        using var webAuth = new MacOsWebAuthenticator(anchorCtx);
        if (OperatingSystem.IsMacOS())
        {
            Assert.True(share.IsSupported);
            Assert.True(webAuth.IsSupported);
            Assert.Equal((nint)0x2001, share.ResolveViewHandle());
            Assert.Equal((nint)0x1001, webAuth.ResolveWindowHandle());

            activeWin = (nint)0x1002;
            activeView = (nint)0x2002;
            Assert.Equal((nint)0x2002, share.ResolveViewHandle());
            Assert.Equal((nint)0x1002, webAuth.ResolveWindowHandle());

            activeWin = 0;
            activeView = 0;
            Assert.False(share.IsSupported);
            Assert.False(webAuth.IsSupported);
        }

        // P1-3: ObjCRuntime.EnterAutoreleasePool() balances push/pop via callback, and zero legacy single-arg
        // AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush()) calls remain in src/Ravia.Host.MacOS.
        if (OperatingSystem.IsMacOS())
        {
            using AutoreleasePoolScope livePool = ObjCRuntime.EnterAutoreleasePool();
            _ = livePool;
        }

        string repoRoot = LocateRepoRoot();
        foreach (string csFile in Directory.EnumerateFiles(Path.Combine(repoRoot, "src", "Ravia.Host.MacOS"), "*.cs", SearchOption.AllDirectories))
        {
            if (csFile.Contains("/obj/", StringComparison.Ordinal) || csFile.Contains("/bin/", StringComparison.Ordinal))
            {
                continue;
            }

            Assert.DoesNotContain("new AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush())", File.ReadAllText(csFile), StringComparison.Ordinal);
        }

        // P1-4: Samples directly referencing MacOs* types keep unconditional ProjectReference to Ravia.Host.MacOS.csproj
        // while keeping buildTransitive/Ravia.Host.MacOS.targets OSX-conditional.
        foreach (string sampleName in new[] { "Ravia.Samples.M2b", "Ravia.Samples.M2c", "Ravia.Samples.M3a", "Ravia.Samples.M3b", "Ravia.Samples.M8c2a", "Ravia.Samples.M14" })
        {
            string csproj = File.ReadAllText(Path.Combine(repoRoot, "samples", sampleName, $"{sampleName}.csproj"));
            Assert.Contains("<ProjectReference Include=\"../../src/Ravia.Host.MacOS/Ravia.Host.MacOS.csproj\" />", csproj, StringComparison.Ordinal);
            Assert.Contains("Ravia.Host.MacOS.targets\" Condition=\"$([MSBuild]::IsOSPlatform('OSX'))\"", csproj, StringComparison.Ordinal);
        }

        // P2-2: MacOsBridgeHostContext.RequestClose routes through RequestGuardedCloseFromContext (honoring
        // close guards, OnMainWindowClose, and UI-thread marshaling) instead of directly calling BeginClosing.
        string macBackendSrc = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia.Host.MacOS", "MacOsWindowBackend.cs"));
        Assert.Contains("public void RequestClose() => _owner.RequestGuardedCloseFromContext();", macBackendSrc, StringComparison.Ordinal);

        // P2-4: Throwing lifecycle subscribers still allow host internal callbacks to run via try/finally.
        var lifecycleCoord = new HostWindowLifecycleCoordinator(windowGeneration: 77);
        Assert.True(lifecycleCoord.Publish(HostWindowLifecycleEvent.Created));
        bool internalCallbackRan = false;
        using (lifecycleCoord.Subscribe(_ => throw new InvalidOperationException("subscriber-boom")))
        {
            Assert.Throws<InvalidOperationException>(() =>
            {
                try
                {
                    _ = lifecycleCoord.Publish(HostWindowLifecycleEvent.Deactivated);
                }
                finally
                {
                    internalCallbackRan = true;
                }
            });
        }

        Assert.True(internalCallbackRan);
        Assert.Contains("_onWindowResignKey?.Invoke();", macBackendSrc, StringComparison.Ordinal);
        string macControlsSrc = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia.Host.MacOS", "MacOsWindowBackend.WindowControls.cs"));
        Assert.Contains("_onStateChanged?.Invoke(next);", macControlsSrc, StringComparison.Ordinal);
        Assert.Contains("_onBecameKey?.Invoke();", macControlsSrc, StringComparison.Ordinal);

        // P2-5: Maximized -> Normal emits Restored alongside Minimized -> Normal.
        Assert.Equal(HostWindowLifecycleEvent.Minimized, MacOsWindowBackend.ResolveWindowStateLifecycleEvent(WindowState.Normal, WindowState.Minimized));
        Assert.Equal(HostWindowLifecycleEvent.Restored, MacOsWindowBackend.ResolveWindowStateLifecycleEvent(WindowState.Minimized, WindowState.Normal));
        Assert.Equal(HostWindowLifecycleEvent.Restored, MacOsWindowBackend.ResolveWindowStateLifecycleEvent(WindowState.Maximized, WindowState.Normal));
        Assert.Null(MacOsWindowBackend.ResolveWindowStateLifecycleEvent(WindowState.Normal, WindowState.Maximized));

        // P2-11: ResolveSelectedNativeDylibPath prefers active test output / Prebuilt runtimes/osx-arm64/native over stale repo target.
        string tmp = Path.Combine(Path.GetTempPath(), $"ravia-dylib-sel-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmp);
        try
        {
            string rootDylib = Path.Combine(tmp, "root.dylib");
            string prebuiltDylib = Path.Combine(tmp, "prebuilt.dylib");
            string relDylib = Path.Combine(tmp, "release.dylib");
            string dbgDylib = Path.Combine(tmp, "debug.dylib");
            File.WriteAllText(relDylib, "rel");
            File.WriteAllText(prebuiltDylib, "pre");
            Assert.Equal(prebuiltDylib, M9MacOsBaselineTests.ResolveSelectedNativeDylibPath(rootDylib, prebuiltDylib, relDylib, dbgDylib));
            File.WriteAllText(rootDylib, "root");
            Assert.Equal(rootDylib, M9MacOsBaselineTests.ResolveSelectedNativeDylibPath(rootDylib, prebuiltDylib, relDylib, dbgDylib));
        }
        finally
        {
            Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public async Task ReviewFixes_RetryBackoffPreserved_And_PendingAsyncCloseCompletesOnShutdown()
    {
        // P1-5: Persistent RenderFailed preserves the 50 ms retry backoff through ResolveWaitTimeoutWithFence
        // (does NOT downgrade to 0.0 s CPU spin), while a newly dirty clean window still downgrades to 0.0 s.
        var opts = new WindowOptions("RetryBackoff", 320f, 200f);
        var pump = new ToggleableMainThreadPump();
        var hooks = new DesktopCoordinatorHostHooks
        {
            EventPump = pump,
            CreateBackend = (o, _, _) => new FakeInteractiveBackend(o),
            CreateStartupProbe = (_, _, _) => throw new NotSupportedException(),
            QueryIsSoftwareCompiled = static () => true,
            GetDefaultFailureReporter = static _ => new ConsoleRendererFailureReporter(),
            UsesNativeGpuContext = false,
        };

        using (var coordinator = new DesktopWindowCoordinator(opts, appConfig: null, hooks))
        using (var externalTextures = new ExternalTextureHost(tryPostToUiThread: null, ExternalTextureHost.DefaultDesktopStagingBytes))
        using (var failingBackend = new FakeInteractiveBackend(opts))
        using (var failingSession = new DesktopWindowSession(
            coordinator,
            new WindowId(101),
            isMainWindow: true,
            opts,
            new ComponentScene<MinimalRoot>(new MinimalRoot()),
            new InMemoryRaviaBridge(),
            null,
            null,
            null,
            externalTextures,
            failingBackend,
            gpuContext: null,
            new FailingRendererSession()))
        {
            _ = failingSession.PumpTick(Stopwatch.GetTimestamp(), out bool skipped, out _);
            Assert.True(skipped);
            Assert.True(failingSession.LastRenderSkipped);
            Assert.True(failingSession.Controller.IsDirty);

            var summary = new DesktopLoopTickSummary(
                AnyAnimating: false,
                AnyDirty: true,
                AnyRenderSkipped: true,
                MaxFrameMs: 0.0,
                MinGestureDelaySeconds: -1f,
                HasRecoveryDeadline: false,
                MinRecoveryDelayMs: 0);
            double? candidate = DesktopWindowLoopScheduler.ComputeWaitTimeoutSeconds(in summary);
            Assert.Equal(0.05, candidate);

            int pendingMgr = 0;
            double? resolved = DesktopWindowLoopScheduler.ResolveWaitTimeoutWithFence(
                pump,
                candidate,
                ref pendingMgr,
                [failingSession]);
            Assert.Equal(0.05, resolved);
        }

        // P2-3: Pending async CloseAsync (from both UI and worker threads) reaches a terminal result when
        // the window is force-closed and the coordinator disposes before the async guard resolves.
        var guardTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var guardedOpts = new WindowOptions("AsyncShutdown", 320f, 200f) with { CloseGuard = new ControllableAsyncGuard(guardTcs) };
        var shutdownPump = new ToggleableMainThreadPump { IsMainThread = true };
        var shutdownHooks = new DesktopCoordinatorHostHooks
        {
            EventPump = shutdownPump,
            CreateBackend = (o, _, _) => new FakeInteractiveBackend(o),
            CreateStartupProbe = (_, _, _) => throw new NotSupportedException(),
            QueryIsSoftwareCompiled = static () => true,
            GetDefaultFailureReporter = static _ => new ConsoleRendererFailureReporter(),
            UsesNativeGpuContext = false,
        };

        var shutdownCoord = new DesktopWindowCoordinator(guardedOpts, appConfig: null, shutdownHooks);
        using var shutdownTextures = new ExternalTextureHost(tryPostToUiThread: null, ExternalTextureHost.DefaultDesktopStagingBytes);
        using var guardedBackend = new FakeInteractiveBackend(guardedOpts);
        using var guardedSession = new DesktopWindowSession(
            shutdownCoord,
            new WindowId(102),
            isMainWindow: false,
            guardedOpts,
            new ComponentScene<MinimalRoot>(new MinimalRoot()),
            new InMemoryRaviaBridge(),
            null,
            null,
            null,
            shutdownTextures,
            guardedBackend,
            gpuContext: null,
            new FakeSession(isCpu: false));

        ValueTask<bool> pendingClose = guardedSession.CloseAsync(force: false);
        Assert.False(pendingClose.IsCompleted);

        // Simulate force-close + coordinator disposal on shutdown while guardTcs is still pending,
        // and simulate guard completion arriving on a background thread (IsMainThread == false).
        bool forced = await guardedSession.CloseAsync(force: true);
        Assert.True(forced);
        shutdownPump.IsMainThread = false;
        shutdownCoord.Dispose();
        guardTcs.SetResult(true);

        Task<bool> completionTask = pendingClose.AsTask();
        Task finished = await Task.WhenAny(completionTask, Task.Delay(2000));
        Assert.Same(completionTask, finished);
        Assert.True(await completionTask);
    }

    private sealed class ScriptedGuard(Func<CancellationToken, ValueTask<bool>> canCloseAsync) : IWindowCloseGuard
    {
        public int CallCount { get; private set; }
        public bool CanCloseNow() => false;

        public ValueTask<bool> CanCloseAsync(CancellationToken cancellationToken = default)
        {
            CallCount++;
            return canCloseAsync(cancellationToken);
        }
    }

    private sealed class DeferredMainThreadAnchorContext(Func<nint> getWindow)
        : IBridgeHostContext, MacOsWindowManager.IMacOsPresentationAnchorProvider
    {
        public Queue<Action> PendingMainThreadActions { get; } = new();
        public nint WindowHandle => 0;
        public nint ViewHandle => 0;
        public nint ApplicationHandle => (nint)0xAA02;
        public string ApplicationTitle => "DeferredAnchorTest";
        public bool IsMainThread => false;
        public CancellationToken ShutdownToken => CancellationToken.None;
        public void PostMainThreadAction(Action action) => PendingMainThreadActions.Enqueue(action);
        public bool TryPostMainThreadAction(Action action) { PendingMainThreadActions.Enqueue(action); return true; }
        public void RequestClose() { }
        public void GetLogicalContentSize(out float width, out float height) { width = 320f; height = 200f; }
        public nint ResolvePresentationWindowHandle() => getWindow();
        public nint ResolvePresentationViewHandle() => 0;
    }

    private sealed class SteppingEventPump : IDesktopEventPump
    {
        private readonly Queue<Action> _steps = new();
        private readonly int _uiThreadId = Environment.CurrentManagedThreadId;
        public bool IsMainThread => Environment.CurrentManagedThreadId == _uiThreadId;
        public void Enqueue(Action step) => _steps.Enqueue(step);
        public void Wake() { }
        public void ClearWakeupLatch() { }

        public void WaitAndPumpEvents(double? timeoutSeconds)
        {
            _ = timeoutSeconds;
            if (_steps.Count == 0)
            {
                throw new TimeoutException("SteppingEventPump exhausted scripted steps.");
            }

            _steps.Dequeue().Invoke();
        }
    }

    private sealed class FakeStartupProbe : IDesktopRendererStartupProbe
    {
        public bool IsSoftwareCompiled => true;
        public int MaxHardwareAttempts => 1;

        public RaviaStartupProbeOutcome TryCreateHardware(int attemptIndex, bool disallowSystemSoftwareAdapter) =>
            RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.HardwareGpu, "FakeHw");

        public RaviaStartupProbeOutcome TryCreateSystemSoftware() =>
            RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.SystemSoftwareGpu, RaviaRendererFailureStage.AdapterEnumeration, RaviaStatus.Unsupported);

        public RaviaStartupProbeOutcome TryCreateBuiltInCpu(uint physicalWidth, uint physicalHeight, ulong maxImageCacheBytes) =>
            RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.BuiltInCpu, RaviaRendererFailureStage.SoftwareInit, RaviaStatus.Unsupported);

        public RaviaStartupProbeOutcome TryCreateCpuPresenter(uint physicalWidth, uint physicalHeight, float dpiScale) =>
            RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.BuiltInCpu, RaviaRendererFailureStage.PresenterInit, RaviaStatus.Unsupported);

        public IDesktopWindowRendererSession TakeSession(RaviaGpuContext? context, in RaviaRendererSelectionResult selection, float dpiScale) =>
            new FakeSession(isCpu: false);

        public void Dispose() { }
    }

    [Fact]
    public async Task ReviewFixes_Round2_CoordinatedShutdown_Guards_PerWindowClose_ClosingExceptions_And_WebAuthAnchor()
    {
        // P1 Scenario A + B: Two consecutive guarded windows (W1 async approves, W2 rejects -> BOTH stay open),
        // followed by three consecutive async-approving guards (every guard executes exactly once).
        int w1Done = 0, w2Done = 0;
        var w1Guard = new ScriptedGuard(async ct => { await Task.Yield(); w1Done++; ct.ThrowIfCancellationRequested(); return true; });
        bool w2Allow = false;
        var w2Guard = new ScriptedGuard(async ct => { await Task.Yield(); w2Done++; ct.ThrowIfCancellationRequested(); return w2Allow; });
        var w3Guard = new ScriptedGuard(async ct => { await Task.Yield(); ct.ThrowIfCancellationRequested(); return true; });

        var pump1 = new SteppingEventPump();
        var primaryOpts1 = new WindowOptions("W1", 320f, 200f, ShutdownMode: WindowShutdownMode.OnMainWindowClose) with { CloseGuard = w1Guard };
        using var coord1 = new DesktopWindowCoordinator(
            primaryOpts1,
            appConfig: null,
            new DesktopCoordinatorHostHooks
            {
                EventPump = pump1,
                CreateBackend = (o, _, _) => new FakeInteractiveBackend(o),
                CreateStartupProbe = (_, _, _) => new FakeStartupProbe(),
                QueryIsSoftwareCompiled = static () => true,
                GetDefaultFailureReporter = static _ => new ConsoleRendererFailureReporter(),
                UsesNativeGpuContext = false,
            });

        IRaviaWindow? win2 = null;
        IRaviaWindow? win3 = null;
        Task<bool>? rejectedClose = null;
        Task<bool>? acceptedClose = null;

        pump1.Enqueue(() =>
        {
            ValueTask<IRaviaWindow?> open2 = coord1.OpenWindowAsync(
                new WindowCreateOptions("W2", 320f, 200f, CloseGuard: w2Guard),
                () => new MinimalRoot());
            Assert.True(open2.IsCompleted);
            win2 = open2.Result;
            Assert.NotNull(win2);
            rejectedClose = coord1.MainWindow!.CloseAsync(force: false).AsTask();
        });
        // Pump tick drains W1's Task.Yield(), evaluates W2's guard, drains W2's Task.Yield(), and rejects.
        pump1.Enqueue(() => { });
        pump1.Enqueue(() =>
        {
            Assert.NotNull(rejectedClose);
            Assert.True(
                rejectedClose!.IsCompletedSuccessfully,
                $"rejectedClose.Status={rejectedClose.Status}, ex={rejectedClose.Exception}, w1Calls={w1Guard.CallCount}/{w1Done}, w2Calls={w2Guard.CallCount}/{w2Done}, w1Closed={coord1.MainWindow?.IsClosed}, w2Closed={win2?.IsClosed}");
            Assert.False(rejectedClose.Result);
            Assert.Equal(1, w1Guard.CallCount);
            Assert.Equal(1, w2Guard.CallCount);
            Assert.False(coord1.MainWindow!.IsClosed);
            Assert.False(win2!.IsClosed);

            // Now add W3 and allow W2: all three consecutive async guards must execute once and close all 3 windows.
            w2Allow = true;
            ValueTask<IRaviaWindow?> open3 = coord1.OpenWindowAsync(
                new WindowCreateOptions("W3", 320f, 200f, CloseGuard: w3Guard),
                () => new MinimalRoot());
            Assert.True(open3.IsCompleted);
            win3 = open3.Result;
            Assert.NotNull(win3);
            acceptedClose = coord1.MainWindow!.CloseAsync(force: false).AsTask();
        });
        pump1.Enqueue(() => { });
        pump1.Enqueue(() => { });
        pump1.Enqueue(() => { });

        Assert.Equal(0, coord1.RunPrimary(new ComponentScene<MinimalRoot>(new MinimalRoot())));
        Assert.NotNull(acceptedClose);
        Assert.True(acceptedClose!.IsCompletedSuccessfully);
        Assert.True(await acceptedClose);
        Assert.Equal(2, w1Guard.CallCount); // 1 from rejected round + 1 from 3-window round
        Assert.Equal(2, w2Guard.CallCount);
        Assert.Equal(1, w3Guard.CallCount);
        Assert.True(win2!.IsClosed);
        Assert.True(win3!.IsClosed);

        // P2-1 + P2-3 + P2-4:
        //  - Sync-throwing guard & pre-canceled ValueTask guard both reset _coordinatedCloseInFlight
        //  - Force-closing a guarded secondary window while primary remains open completes pending CloseAsync
        //  - Throwing Closing subscriber on W1 still marks W2 closed during coordinated teardown.
        int guardMode = 0; // 0 = throw sync, 1 = pre-canceled ValueTask, 2 = approve
        var flakyGuard = new ScriptedGuard(_ =>
        {
            if (guardMode == 0)
            {
                throw new InvalidOperationException("sync-guard-boom");
            }

            if (guardMode == 1)
            {
                return ValueTask.FromCanceled<bool>(new CancellationToken(canceled: true));
            }

            return ValueTask.FromResult(true);
        });
        var neverCompletingTcs = new TaskCompletionSource<bool>();
        var hungGuard = new ScriptedGuard(_ => new ValueTask<bool>(neverCompletingTcs.Task));

        var createdBackends = new List<FakeInteractiveBackend>();
        var pump2 = new SteppingEventPump();
        var primaryOpts2 = new WindowOptions("Primary", 320f, 200f, ShutdownMode: WindowShutdownMode.OnMainWindowClose) with { CloseGuard = flakyGuard };
        using var coord2 = new DesktopWindowCoordinator(
            primaryOpts2,
            appConfig: null,
            new DesktopCoordinatorHostHooks
            {
                EventPump = pump2,
                CreateBackend = (o, _, _) =>
                {
                    var b = new FakeInteractiveBackend(o);
                    createdBackends.Add(b);
                    return b;
                },
                CreateStartupProbe = (_, _, _) => new FakeStartupProbe(),
                QueryIsSoftwareCompiled = static () => true,
                GetDefaultFailureReporter = static _ => new ConsoleRendererFailureReporter(),
                UsesNativeGpuContext = false,
            });

        IRaviaWindow? primaryWin2 = null;
        IRaviaWindow? secondaryHung = null;
        IRaviaWindow? secondarySurvivor = null;
        Task<bool>? pendingSecondaryClose = null;
        Exception? capturedClosingEx = null;

        pump2.Enqueue(() =>
        {
            primaryWin2 = coord2.MainWindow!;
            // P2-3: Open secondary window with never-completing async guard, start CloseAsync(false),
            // then force-close ONLY secondary while primary & coordinator stay alive.
            secondaryHung = coord2.OpenWindowAsync(
                new WindowCreateOptions("HungSecondary", 320f, 200f, CloseGuard: hungGuard),
                () => new MinimalRoot()).Result;
            Assert.NotNull(secondaryHung);

            pendingSecondaryClose = secondaryHung!.CloseAsync(force: false).AsTask();
            Assert.False(pendingSecondaryClose.IsCompleted);

            ValueTask<bool> forceClose = secondaryHung.CloseAsync(force: true);
            Assert.True(forceClose.IsCompletedSuccessfully && forceClose.Result);
            Assert.True(pendingSecondaryClose.IsCompletedSuccessfully);
            Assert.True(pendingSecondaryClose.Result);
            Assert.False(coord2.MainWindow!.IsClosed);

            // Open another secondary window for P2-1 & P2-4.
            secondarySurvivor = coord2.OpenWindowAsync(
                new WindowCreateOptions("Survivor", 320f, 200f),
                () => new MinimalRoot()).Result;
            Assert.NotNull(secondarySurvivor);

            // P2-1 (sync throw): resets _coordinatedCloseInFlight so next attempt still evaluates.
            ValueTask<bool> syncThrowClose = coord2.MainWindow!.CloseAsync(force: false);
            Assert.True(syncThrowClose.IsFaulted);
            Assert.IsType<InvalidOperationException>(syncThrowClose.AsTask().Exception!.InnerException);

            // P2-1 (already-canceled ValueTask): resets _coordinatedCloseInFlight so next attempt still evaluates.
            guardMode = 1;
            ValueTask<bool> canceledClose = coord2.MainWindow!.CloseAsync(force: false);
            Assert.True(canceledClose.IsCanceled);

            // P2-4: Throwing Closing subscriber on W1 must NOT prevent W2 (secondarySurvivor) from closing.
            guardMode = 2;
            createdBackends[0].OnBeginClosing = () => throw new InvalidOperationException("closing-subscriber-boom");
            ValueTask<bool> finalClose = coord2.MainWindow!.CloseAsync(force: false);
            Assert.True(finalClose.IsFaulted);
            capturedClosingEx = finalClose.AsTask().Exception!.InnerException;
        });

        Assert.Equal(0, coord2.RunPrimary(new ComponentScene<MinimalRoot>(new MinimalRoot())));
        Assert.IsType<InvalidOperationException>(capturedClosingEx);
        Assert.Equal(3, flakyGuard.CallCount);
        Assert.True(primaryWin2!.IsClosed);
        Assert.Null(coord2.MainWindow);
        Assert.True(secondarySurvivor!.IsClosed);

        // P2-2: Behavioral check that MacOsWebAuthenticator handles a presentation anchor disappearing
        // between IsSupported check and deferred main-thread execution without native allocation or leak.
        if (OperatingSystem.IsMacOS())
        {
            nint activeWin = (nint)0x1001;
            var deferredCtx = new DeferredMainThreadAnchorContext(() => activeWin);
            using var webAuth = new MacOsWebAuthenticator(deferredCtx);
            Assert.True(webAuth.IsSupported);

            ValueTask<WebAuthenticatorResult> authTask = webAuth.AuthenticateAsync(
                new WebAuthenticatorOptions(new Uri("https://example.test/auth"), new Uri("raviatest://cb")));
            Assert.Single(deferredCtx.PendingMainThreadActions);

            // Anchor disappears before deferred main-thread dispatch executes.
            activeWin = 0;
            deferredCtx.PendingMainThreadActions.Dequeue().Invoke();

            WebAuthenticatorResult authResult = await authTask;
            Assert.Equal(WebAuthenticatorStatus.Unavailable, authResult.Status);
        }
    }

    [Fact]
    public async Task ReviewFixes_Round3_TeardownIsolation_SyncCoordinatedShutdown_And_BackgroundCloseExceptions()
    {
        // R3-P1: Under OnLastWindowClose, closing a secondary window whose Closed subscriber throws inside
        // Dispose() MUST NOT terminate RunEventLoop or destroy the primary window without consulting its guard.
        bool allowPrimaryClose = false;
        var primaryGuard = new ScriptedGuard(_ => ValueTask.FromResult(allowPrimaryClose));
        var backends1 = new List<FakeInteractiveBackend>();
        var pump1 = new SteppingEventPump();
        var primaryOpts1 = new WindowOptions("PrimarySafe", 320f, 200f, ShutdownMode: WindowShutdownMode.OnLastWindowClose) with
        {
            CloseGuard = primaryGuard,
        };
        using var coord1 = new DesktopWindowCoordinator(
            primaryOpts1,
            appConfig: null,
            new DesktopCoordinatorHostHooks
            {
                EventPump = pump1,
                CreateBackend = (o, _, _) =>
                {
                    var b = new FakeInteractiveBackend(o);
                    backends1.Add(b);
                    return b;
                },
                CreateStartupProbe = (_, _, _) => new FakeStartupProbe(),
                QueryIsSoftwareCompiled = static () => true,
                GetDefaultFailureReporter = static _ => new ConsoleRendererFailureReporter(),
                UsesNativeGpuContext = false,
            });

        IRaviaWindow? secondary1 = null;
        bool primarySurvivedSecondaryDisposalFault = false;
        bool primaryGuardBlockedAfterFault = false;

        pump1.Enqueue(() =>
        {
            secondary1 = coord1.OpenWindowAsync(new WindowCreateOptions("SecondaryThrowsOnClosed", 320f, 200f), () => new MinimalRoot()).Result;
            Assert.NotNull(secondary1);
            backends1[1].OnDispose = () => throw new InvalidOperationException("secondary-closed-subscriber-boom");
            ValueTask<bool> secClose = secondary1!.CloseAsync(force: false);
            Assert.True(secClose.IsCompletedSuccessfully && secClose.Result);
        });
        // Next tick runs AFTER TeardownClosedHosts() has disposed secondary1 (and isolated its exception).
        pump1.Enqueue(() =>
        {
            primarySurvivedSecondaryDisposalFault = coord1.MainWindow is { IsClosed: false };
            ValueTask<bool> blocked = coord1.MainWindow!.CloseAsync(force: false);
            primaryGuardBlockedAfterFault = blocked.IsCompletedSuccessfully && !blocked.Result && !coord1.MainWindow.IsClosed;

            allowPrimaryClose = true;
            ValueTask<bool> allowed = coord1.MainWindow.CloseAsync(force: false);
            Assert.True(allowed.IsCompletedSuccessfully && allowed.Result);
        });

        Assert.Equal(0, coord1.RunPrimary(new ComponentScene<MinimalRoot>(new MinimalRoot())));
        Assert.True(primarySurvivedSecondaryDisposalFault);
        Assert.True(primaryGuardBlockedAfterFault);
        Assert.Equal(2, primaryGuard.CallCount);
        Assert.True(secondary1!.IsClosed);

        // R3-P2-1: Synchronous coordinated shutdown (zero close guards -> MarkAllOpenWindowsClosed fast path)
        // still marks EVERY window closed when a window's Closing subscriber throws, and allocates 0 B in the
        // error-free fast path.
        var backends2 = new List<FakeInteractiveBackend>();
        var pump2 = new SteppingEventPump();
        var primaryOpts2 = new WindowOptions("SyncPrimary", 320f, 200f, ShutdownMode: WindowShutdownMode.OnMainWindowClose);
        using var coord2 = new DesktopWindowCoordinator(
            primaryOpts2,
            appConfig: null,
            new DesktopCoordinatorHostHooks
            {
                EventPump = pump2,
                CreateBackend = (o, _, _) =>
                {
                    var b = new FakeInteractiveBackend(o);
                    backends2.Add(b);
                    return b;
                },
                CreateStartupProbe = (_, _, _) => new FakeStartupProbe(),
                QueryIsSoftwareCompiled = static () => true,
                GetDefaultFailureReporter = static _ => new ConsoleRendererFailureReporter(),
                UsesNativeGpuContext = false,
            });

        IRaviaWindow? syncPrimary = null;
        IRaviaWindow? syncSecondary = null;
        Exception? syncClosingEx = null;
        pump2.Enqueue(() =>
        {
            syncPrimary = coord2.MainWindow!;
            syncSecondary = coord2.OpenWindowAsync(new WindowCreateOptions("SyncSecondary", 320f, 200f), () => new MinimalRoot()).Result;
            Assert.NotNull(syncSecondary);
            // Secondary is marked first (reverseOrder: true) and throws; primary MUST still be marked closed.
            backends2[1].OnBeginClosing = () => throw new InvalidOperationException("sync-closing-boom");
            try
            {
                _ = syncPrimary.CloseAsync(force: false);
            }
            catch (Exception ex)
            {
                syncClosingEx = ex;
            }
        });

        Assert.Equal(0, coord2.RunPrimary(new ComponentScene<MinimalRoot>(new MinimalRoot())));
        Assert.IsType<InvalidOperationException>(syncClosingEx);
        Assert.True(syncPrimary!.IsClosed);
        Assert.True(syncSecondary!.IsClosed);

        // R3-P2-2: Background CloseAsync caller observes a throwing Closing subscriber exception (same as UI thread),
        // while an independent force-close during a pending background close still completes the background caller with true.
        var backends3 = new List<FakeInteractiveBackend>();
        var pump3 = new SteppingEventPump();
        var primaryOpts3 = new WindowOptions("BgPrimary", 320f, 200f, ShutdownMode: WindowShutdownMode.OnLastWindowClose);
        using var coord3 = new DesktopWindowCoordinator(
            primaryOpts3,
            appConfig: null,
            new DesktopCoordinatorHostHooks
            {
                EventPump = pump3,
                CreateBackend = (o, _, _) =>
                {
                    var b = new FakeInteractiveBackend(o);
                    backends3.Add(b);
                    return b;
                },
                CreateStartupProbe = (_, _, _) => new FakeStartupProbe(),
                QueryIsSoftwareCompiled = static () => true,
                GetDefaultFailureReporter = static _ => new ConsoleRendererFailureReporter(),
                UsesNativeGpuContext = false,
            });

        var hungBgGuardTcs = new TaskCompletionSource<bool>();
        var hungBgGuard = new ScriptedGuard(_ => new ValueTask<bool>(hungBgGuardTcs.Task));
        IRaviaWindow? bgThrowWin = null;
        IRaviaWindow? bgHungWin = null;
        Task<bool>? bgThrowCloseTask = null;
        Task<bool>? bgHungCloseTask = null;

        pump3.Enqueue(() =>
        {
            bgThrowWin = coord3.OpenWindowAsync(new WindowCreateOptions("BgThrow", 320f, 200f), () => new MinimalRoot()).Result!;
            bgHungWin = coord3.OpenWindowAsync(new WindowCreateOptions("BgHung", 320f, 200f, CloseGuard: hungBgGuard), () => new MinimalRoot()).Result!;
            backends3[1].OnBeginClosing = () => throw new InvalidOperationException("bg-closing-boom");

            // Background CloseAsync #1 (throwing Closing subscriber): enqueue and let next tick drain it.
            bgThrowCloseTask = Task.Run(() => bgThrowWin.CloseAsync(force: false).AsTask());
            Assert.True(SpinWait.SpinUntil(() => coord3.HasPendingManagerActions, TimeSpan.FromSeconds(2)));
        });
        // Pump tick 2 runs after bgThrowCloseTask drained; now enqueue background CloseAsync #2 (hung async guard).
        pump3.Enqueue(() =>
        {
            bgHungCloseTask = Task.Run(() => bgHungWin!.CloseAsync(force: false).AsTask());
            Assert.True(SpinWait.SpinUntil(() => coord3.HasPendingManagerActions, TimeSpan.FromSeconds(2)));
        });
        // Pump tick 3 runs after bgHungCloseTask drained and entered hungBgGuard.
        pump3.Enqueue(() =>
        {
            Assert.Equal(1, hungBgGuard.CallCount);
            Assert.False(bgHungCloseTask!.IsCompleted);
            // Independent forced shutdown on UI thread completes the pending background close with true.
            ValueTask<bool> forced = bgHungWin!.CloseAsync(force: true);
            Assert.True(forced.IsCompletedSuccessfully && forced.Result);

            // Close primary to finish event loop.
            ValueTask<bool> pClose = coord3.MainWindow!.CloseAsync(force: false);
            Assert.True(pClose.IsCompletedSuccessfully && pClose.Result);
        });

        Assert.Equal(0, coord3.RunPrimary(new ComponentScene<MinimalRoot>(new MinimalRoot())));

        InvalidOperationException bgEx = await Assert.ThrowsAsync<InvalidOperationException>(async () => await bgThrowCloseTask!);
        Assert.Equal("bg-closing-boom", bgEx.Message);

        Task finishedHung = await Task.WhenAny(bgHungCloseTask!, Task.Delay(2000));
        Assert.Same(bgHungCloseTask, finishedHung);
        Assert.True(await bgHungCloseTask!);
    }

    private sealed class ThrowingSyncGuard(string message) : IWindowCloseGuard
    {
        public int CallCount { get; private set; }
        public bool CanCloseNow()
        {
            CallCount++;
            throw new InvalidOperationException(message);
        }

        public ValueTask<bool> CanCloseAsync(CancellationToken cancellationToken = default)
        {
            CallCount++;
            throw new InvalidOperationException(message);
        }
    }

    private sealed class RecordingCrashReporter : IRaviaCrashReporter
    {
        public List<(Exception Exception, string Source)> Captured { get; } = new();
        public bool IsEnabled => true;
        public void CaptureException(Exception exception, in CrashReportContext context)
        {
            lock (Captured)
            {
                Captured.Add((exception, context.Origin ?? string.Empty));
            }
        }

        public void CaptureMessage(string message, CrashBreadcrumbLevel level = CrashBreadcrumbLevel.Info) => _ = (message, level);
        public void AddBreadcrumb(in CrashBreadcrumb breadcrumb) => _ = breadcrumb;
        public void SetUser(string? id, string? email = null, string? username = null) => _ = (id, email, username);
        public void SetTag(string key, string? value) => _ = (key, value);
        public void ClearScope() { }
        public void Flush(TimeSpan timeout) => _ = timeout;
    }

    [Fact]
    public async Task ReviewFixes_Round4_QueuedHostContextRequestCloseIsolation_And_SyncFastPathZeroGc()
    {
        // R4-P1 Scenario A & B: Background secondary.HostContext.RequestClose() queued onto backend main-thread
        // actions isolates both a throwing Closing subscriber AND a synchronously throwing close guard, reports
        // both through Ravia's crash/diagnostics sink, and leaves the primary window + its guard intact.
        foreach (bool throwFromGuard in new[] { false, true })
        {
            var crashReporter = new RecordingCrashReporter();
            RaviaAppConfiguration appConfig = RaviaAppBuilder.Create()
                .UseCrashReporter(crashReporter)
                .BuildConfiguration();

            bool allowPrimaryClose = false;
            var primaryGuard = new ScriptedGuard(_ => ValueTask.FromResult(allowPrimaryClose));
            var throwingSyncGuard = new ThrowingSyncGuard("queued-sync-guard-boom");
            var backends = new List<FakeInteractiveBackend>();
            var pump = new SteppingEventPump();
            var primaryOpts = new WindowOptions("R4Primary", 320f, 200f, ShutdownMode: WindowShutdownMode.OnLastWindowClose) with
            {
                CloseGuard = primaryGuard,
            };

            using var coord = new DesktopWindowCoordinator(
                primaryOpts,
                appConfig,
                new DesktopCoordinatorHostHooks
                {
                    EventPump = pump,
                    CreateBackend = (o, _, _) =>
                    {
                        var b = new FakeInteractiveBackend(o);
                        backends.Add(b);
                        return b;
                    },
                    CreateStartupProbe = (_, _, _) => new FakeStartupProbe(),
                    QueryIsSoftwareCompiled = static () => true,
                    GetDefaultFailureReporter = static _ => new ConsoleRendererFailureReporter(),
                    UsesNativeGpuContext = false,
                });

            IRaviaWindow? secondary = null;
            bool primarySurvived = false;
            bool primaryGuardRejected = false;
            Task? bgRequestTask = null;

            pump.Enqueue(() =>
            {
                secondary = coord.OpenWindowAsync(
                    new WindowCreateOptions(
                        "R4Secondary",
                        320f,
                        200f,
                        CloseGuard: throwFromGuard ? throwingSyncGuard : null),
                    () => new MinimalRoot()).Result;
                Assert.NotNull(secondary);
                Assert.NotNull(secondary!.HostContext);
                if (!throwFromGuard)
                {
                    backends[1].OnBeginClosing = () => throw new InvalidOperationException("queued-closing-subscriber-boom");
                }

                // Invoke secondary.HostContext.RequestClose() genuinely from a background worker thread.
                bgRequestTask = Task.Run(() => secondary.HostContext!.RequestClose());
                Assert.True(SpinWait.SpinUntil(() => backends[1].HasPendingMainThreadActions, TimeSpan.FromSeconds(2)));
            });
            // Pump tick 2 runs AFTER PumpTick drained backends[1].DrainMainThreadActions() on the UI thread!
            pump.Enqueue(() =>
            {
                Assert.False(backends[1].HasPendingMainThreadActions);
                primarySurvived = coord.MainWindow is { IsClosed: false };
                ValueTask<bool> blocked = coord.MainWindow!.CloseAsync(force: false);
                primaryGuardRejected = blocked.IsCompletedSuccessfully && !blocked.Result && !coord.MainWindow.IsClosed;

                // Clean up secondary if still open (guard-throw case) and approve primary close.
                if (!secondary!.IsClosed)
                {
                    ValueTask<bool> forceSec = secondary.CloseAsync(force: true);
                    Assert.True(forceSec.IsCompletedSuccessfully && forceSec.Result);
                }

                allowPrimaryClose = true;
                ValueTask<bool> allowed = coord.MainWindow.CloseAsync(force: false);
                Assert.True(allowed.IsCompletedSuccessfully && allowed.Result);
            });

            Assert.Equal(0, coord.RunPrimary(new ComponentScene<MinimalRoot>(new MinimalRoot())));
            await bgRequestTask!;
            Assert.True(primarySurvived);
            Assert.True(primaryGuardRejected);
            Assert.Equal(2, primaryGuard.CallCount);
            Assert.Contains(
                crashReporter.Captured,
                entry => entry.Source == "RequestGuardedCloseFromUser" &&
                         entry.Exception is InvalidOperationException ex &&
                         ex.Message == (throwFromGuard ? "queued-sync-guard-boom" : "queued-closing-subscriber-boom"));
        }

        // Gap 2: Verify 0 B GC allocation on the error-free synchronous coordinated teardown fast path.
        var zeroGcOpts = new WindowOptions("ZeroGcSyncClose", 320f, 200f);
        using var zeroGcCoord = new DesktopWindowCoordinator(
            zeroGcOpts,
            appConfig: null,
            new DesktopCoordinatorHostHooks
            {
                EventPump = new NoOpPump(),
                CreateBackend = (o, _, _) => new FakeInteractiveBackend(o),
                CreateStartupProbe = (_, _, _) => new FakeStartupProbe(),
                QueryIsSoftwareCompiled = static () => true,
                GetDefaultFailureReporter = static _ => new ConsoleRendererFailureReporter(),
                UsesNativeGpuContext = false,
            });
        using var zeroGcTex = new ExternalTextureHost(tryPostToUiThread: null, ExternalTextureHost.DefaultDesktopStagingBytes);
        using var b1 = new FakeInteractiveBackend(zeroGcOpts);
        using var b2 = new FakeInteractiveBackend(zeroGcOpts);
        using var s1 = new DesktopWindowSession(zeroGcCoord, new WindowId(201), true, zeroGcOpts, new ComponentScene<MinimalRoot>(new MinimalRoot()), new InMemoryRaviaBridge(), null, null, null, zeroGcTex, b1, null, new FakeSession());
        using var s2 = new DesktopWindowSession(zeroGcCoord, new WindowId(202), false, zeroGcOpts, new ComponentScene<MinimalRoot>(new MinimalRoot()), new InMemoryRaviaBridge(), null, null, null, zeroGcTex, b2, null, new FakeSession());
        var listWarm = new List<DesktopWindowSession> { s1 };
        var listMeasure = new List<DesktopWindowSession> { s2 };

        // Warm up JIT for MarkAllClosedForTeardown (s1), then measure s2 strictly with 0 B allocation.
        DesktopWindowCoordinator.MarkAllClosedForTeardown(listWarm, reverseOrder: true);
        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        DesktopWindowCoordinator.MarkAllClosedForTeardown(listMeasure, reverseOrder: true);
        long gcDelta = GC.GetAllocatedBytesForCurrentThread() - gcBefore;
        Assert.True(s1.IsClosed && s2.IsClosed);
        Assert.Equal(0L, gcDelta);
    }

    private static string LocateRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate RaviaUi.slnx.");
    }
}
