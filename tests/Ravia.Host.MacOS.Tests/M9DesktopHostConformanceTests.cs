using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;
using Ravia.Gpu;
using Xunit;

namespace Ravia.Host.MacOS.Tests;

/// <summary>
/// Versioned Shared Host Conformance Suite (<c>Suite Rev 1</c>, <c>HC-01</c>–<c>HC-12</c>) executed across
/// both <c>FakeDesktopHostProvider</c> and extracted <see cref="MacOsDesktopHostProvider"/> (<c>MF6</c>),
/// plus the warmed <c>0 B</c> steady-state GC allocation gate (<c>MF7</c>).
/// </summary>
[Collection("MacOsHostRegistry")]
public sealed class M9DesktopHostConformanceTests
{
    public const int SuiteRevision = 1;

    private static int s_popCount;
    private static nint s_lastPoppedPool;

    private static void RecordPoolPop(nint pool)
    {
        s_lastPoppedPool = pool;
        s_popCount++;
    }

    private sealed class ConformanceRoot : RaviaComponent
    {
        public const uint EditorKey = 80u;
        public const uint IncrementKey = 81u;

        public int Counter { get; private set; }
        public string Note { get; private set; } = string.Empty;

        public void IncrementFromWorker(string note)
        {
            Note = note;
            Counter++;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Style.Default with { Width = Dimension.Px(360f), Height = Dimension.Px(200f) });
            Style inputStyle = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(32f) };
            _ = b.TextInput(in inputStyle, value: null, hasControlledValue: false, componentId: Id.Value, stableKey: EditorKey);
            _ = b.Button("Inc"u8, IncrementKey);
            b.CloseCol();
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind == UiEventKind.Click && e.StableKey == IncrementKey)
            {
                Counter++;
                StateHasChanged();
            }
        }
    }

    private sealed class ZeroGcFakeRenderer : IFrameRenderer, ISurfaceFramePresenter
    {
        public bool InjectTimeoutOnce { get; set; }
        public int PresentCount { get; private set; }
        public RaviaRendererInfo RendererInfo => RaviaRendererInfo.DefaultHardware;
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) => _ = palette;

        public unsafe RaviaRenderStats RenderFrame(FrameArena arena)
        {
            PopulateLayoutBoxes(arena);
            PresentCount++;
            return new RaviaRenderStats(1, 4, 2, 0);
        }

        public RaviaRenderStats RedrawCached() => new(1, 4, 2, 0);

        public unsafe HostSubmission Present(
            FrameArena arena,
            in ThemePalette palette,
            in HostDeadline deadline,
            out long generation,
            out RaviaRenderStats stats)
        {
            _ = palette;
            _ = deadline;
            if (InjectTimeoutOnce)
            {
                InjectTimeoutOnce = false;
                generation = PresentCount;
                stats = default;
                return new HostSubmission(RaviaStatus.SurfaceTimeout, Expired: false);
            }

            PopulateLayoutBoxes(arena);
            PresentCount++;
            generation = PresentCount;
            stats = new RaviaRenderStats(1, 4, 2, 0);
            return new HostSubmission(RaviaStatus.Ok, Expired: false);
        }

        private static unsafe void PopulateLayoutBoxes(FrameArena arena)
        {
            FramePacket packet = arena.BuildPacket();
            if (packet.NodeCount >= 1)
            {
                packet.LayoutBoxesOut[0] = new LayoutBox(0f, 0f, 360f, 200f, 360f, 200f);
            }

            if (packet.NodeCount >= 2)
            {
                packet.LayoutBoxesOut[1] = new LayoutBox(0f, 0f, 200f, 32f, 200f, 32f);
            }

            for (uint i = 2; i < packet.NodeCount; i++)
            {
                packet.LayoutBoxesOut[i] = new LayoutBox(0f, 40f, 120f, 36f, 120f, 36f);
            }
        }

        public HostSubmission PresentCached(long generation, in ThemePalette palette, out RaviaRenderStats stats)
        {
            _ = generation;
            _ = palette;
            stats = new RaviaRenderStats(1, 4, 2, 0);
            return new HostSubmission(RaviaStatus.Ok, Expired: false);
        }
    }

    private sealed class ConformanceFakeBackend : INativeWindowBackend
    {
        private readonly HostWindowLifecycleCoordinator _lifecycle;
        private readonly MacOsWindowBackend.MacOsWindowContextSnapshot _macContext;
        private readonly ConformanceHostContext _hostContext;
        private readonly nint _winHandle;
        private readonly nint _viewHandle;
        private readonly CancellationTokenSource _cts = new();
        private ViewportMetrics _metrics;
        private Action<ViewportMetrics>? _onResize;
        private Action? _onWindowResignKey;
        private bool _closing;
        private int _disposed;

        public ConformanceFakeBackend(WindowOptions opts, nint winHandle, nint viewHandle)
        {
            _winHandle = winHandle;
            _viewHandle = viewHandle;
            _metrics = ViewportMetrics.FromLogical(opts.LogicalWidth, opts.LogicalHeight, 1f);
            _lifecycle = new HostWindowLifecycleCoordinator(MacOsWindowBackend.AllocateNextWindowGeneration());
            _macContext = MacOsWindowBackend.CreateContextSnapshotForTesting(() => _winHandle, () => _viewHandle, _lifecycle);
            _hostContext = new ConformanceHostContext(this);
            _ = _lifecycle.Publish(HostWindowLifecycleEvent.Created);
        }

        public HostWindowLifecycleCoordinator Lifecycle => _lifecycle;
        public int DiscardImeCalls { get; private set; }
        public int ResetPointerButtonCalls { get; private set; }
        public nint NativeSurfaceHandle => _winHandle;
        public RaviaSurfaceKind SurfaceKind => RaviaSurfaceKind.None;
        public IBridgeHostContext? BridgeHostContext => _hostContext;
        public ViewportMetrics CurrentMetrics => _metrics;
        public bool ShouldClose => _closing;

        public void SetCallbacks(Action<ViewportMetrics>? onResize, Action<KeyCode>? onKeyDown) => _onResize = onResize;
        public void SetInputCallbacks(Action<ViewportMetrics>? onResize, Action<KeyCode, KeyModifiers>? onKeyDown, Action<PointerInputEvent>? onPointer, Action? onWindowResignKey = null)
        {
            _onResize = onResize;
            _onWindowResignKey = onWindowResignKey;
        }

        public void SetInteractiveCallbacks(Action<ViewportMetrics>? onResize, Func<KeyCode, KeyModifiers, bool>? onKeyDown, TextInputCallback? onTextInput, Action<PointerInputEvent>? onPointer, Action? onWindowResignKey = null)
        {
            _onResize = onResize;
            _onWindowResignKey = onWindowResignKey;
        }

        public void DiscardImeMarkedText() => DiscardImeCalls++;
        public void ResetPointerButtons() => ResetPointerButtonCalls++;
        public void PostWakeup() { }
        public void WaitAndPumpEvents(double? timeoutSeconds) => _ = timeoutSeconds;
        public void RequestClose() => BeginClosing();
        public void BeginClosing()
        {
            if (_closing)
            {
                return;
            }

            _closing = true;
            if (!_cts.IsCancellationRequested)
            {
                _cts.Cancel();
            }

            _ = _lifecycle.Publish(HostWindowLifecycleEvent.Closing);
        }

        public void TriggerResize(float w, float h, float dpi)
        {
            float prev = _metrics.DpiScale;
            _metrics = ViewportMetrics.FromLogical(w, h, dpi);
            if (MathF.Abs(prev - dpi) > 0.0001f)
            {
                _ = _lifecycle.Publish(HostWindowLifecycleEvent.DpiChanged);
            }

            _onResize?.Invoke(_metrics);
        }

        public void TriggerResignKey() => _onWindowResignKey?.Invoke();
        public AutoreleasePoolScope EnterAutoreleasePool() => default;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            BeginClosing();
            _ = _lifecycle.Publish(HostWindowLifecycleEvent.Closed);
            _lifecycle.Dispose();
            _cts.Dispose();
        }

        private sealed class ConformanceHostContext(ConformanceFakeBackend owner) : IBridgeHostContext
        {
            public nint WindowHandle => owner._macContext.NsWindowHandle;
            public nint ViewHandle => owner._macContext.NsViewHandle;
            public nint ApplicationHandle => 0;
            public string ApplicationTitle => "Conformance";
            public bool IsMainThread => true;
            public CancellationToken ShutdownToken => owner._cts.Token;
            public void PostMainThreadAction(Action action) => _ = TryPostMainThreadAction(action);
            public bool TryPostMainThreadAction(Action action) => !owner._closing && !owner._lifecycle.IsClosed;
            public void RequestClose() => owner.BeginClosing();
            public void GetLogicalContentSize(out float width, out float height)
            {
                width = owner._metrics.LogicalWidth;
                height = owner._metrics.LogicalHeight;
            }

            public bool TryGetHostExtension<TExtension>([MaybeNullWhen(false)] out TExtension extension)
                where TExtension : class
            {
                if (owner._macContext is TExtension mac)
                {
                    extension = mac;
                    return true;
                }

                if (owner._lifecycle is TExtension life)
                {
                    extension = life;
                    return true;
                }

                extension = null;
                return false;
            }
        }
    }

    private sealed class ZeroGcPump : IDesktopEventPump
    {
        public bool IsMainThread => true;
        public void Wake() { }
        public void ClearWakeupLatch() { }
        public void WaitAndPumpEvents(double? timeoutSeconds) => _ = timeoutSeconds;
    }

    private sealed class ConformanceFailureOrderProbe(List<string> orderLog) : IDesktopRendererStartupProbe
    {
        public bool IsSoftwareCompiled => true;
        public int MaxHardwareAttempts => 1;
        public RaviaStartupProbeOutcome TryCreateHardware(int attemptIndex, bool disallowSystemSoftwareAdapter) =>
            RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.HardwareGpu, RaviaRendererFailureStage.SurfaceCreation, RaviaStatus.GpuInitFailed, "HC10 injected");
        public RaviaStartupProbeOutcome TryCreateSystemSoftware() =>
            RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.SystemSoftwareGpu, RaviaRendererFailureStage.AdapterEnumeration, RaviaStatus.Unsupported);
        public RaviaStartupProbeOutcome TryCreateBuiltInCpu(uint physicalWidth, uint physicalHeight, ulong maxImageCacheBytes) =>
            RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.BuiltInCpu, RaviaRendererFailureStage.SoftwareInit, RaviaStatus.Unsupported);
        public RaviaStartupProbeOutcome TryCreateCpuPresenter(uint physicalWidth, uint physicalHeight, float dpiScale) =>
            RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.BuiltInCpu, RaviaRendererFailureStage.PresenterInit, RaviaStatus.Unsupported);
        public IDesktopWindowRendererSession TakeSession(RaviaGpuContext? context, in RaviaRendererSelectionResult selection, float dpiScale) =>
            throw new InvalidOperationException("TakeSession should not be called on failed probe.");
        public void Dispose() => orderLog.Add("probe-dispose");
    }

    private sealed class ConformanceOrderBackend(WindowOptions opts, List<string> orderLog) : INativeWindowBackend
    {
        public nint NativeSurfaceHandle => 0;
        public RaviaSurfaceKind SurfaceKind => RaviaSurfaceKind.None;
        public ViewportMetrics CurrentMetrics { get; } = ViewportMetrics.FromLogical(opts.LogicalWidth, opts.LogicalHeight, 1f);
        public bool ShouldClose => false;
        public void SetCallbacks(Action<ViewportMetrics>? onResize, Action<KeyCode>? onKeyDown) { }
        public void SetInputCallbacks(Action<ViewportMetrics>? onResize, Action<KeyCode, KeyModifiers>? onKeyDown, Action<PointerInputEvent>? onPointer, Action? onWindowResignKey = null) { }
        public void PostWakeup() { }
        public void WaitAndPumpEvents(double? timeoutSeconds) => _ = timeoutSeconds;
        public void RequestClose() { }
        public AutoreleasePoolScope EnterAutoreleasePool() => default;
        public void Dispose() => orderLog.Add("backend-dispose");
    }

    private sealed class ConformanceOrderReporter(List<string> orderLog) : IRendererFailureReporter
    {
        public void ReportTerminalFailure(in RaviaRendererFailureInfo failure, ReadOnlySpan<RaviaRendererAttemptRecord> attempts, bool isInteractiveSession)
        {
            _ = failure;
            _ = attempts;
            _ = isInteractiveSession;
            orderLog.Add("report-failure");
        }
    }

    private sealed class ConformanceFakeProvider(List<string> orderLog) : IDesktopHostProvider
    {
        public string PlatformId => "fake-conformance";
        public string PackageId => "Ravia.Host.FakeConformance";
        public bool UsesNativeGpuContext => false;
        public bool IsGuiSessionAvailable() => true;
        public int RunInteractive(DesktopHostRunContext context) => 0;
        public INativeWindowBackend CreateWindowBackend(WindowOptions options, bool createGpuSurface) =>
            new ConformanceOrderBackend(options, orderLog);
        public IDesktopRendererStartupProbe CreateStartupProbe(INativeWindowBackend backend, WindowOptions options, ViewportMetrics metrics) =>
            new ConformanceFailureOrderProbe(orderLog);
        public IRendererFailureReporter GetDefaultFailureReporter(bool isInteractiveSession) =>
            new ConformanceOrderReporter(orderLog);
        public void WarmupNativeSurface(IRaviaScene? scene, Action<IGpuViewportBackend> warmupSceneViewports) =>
            orderLog.Add("fake-warmup");
    }

    private sealed class ConformanceOverridePlugin(List<string> log) : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context)
        {
            log.Add("plugin");
            context.Bridge.RegisterOrUpdateDefault<IClipboard>(() => new InMemoryClipboard());
        }
    }

    private sealed class OneBufferPresenter : ICpuBitmapPresenter
    {
        public uint PresentedWidth => 64;
        public uint PresentedHeight => 64;
        public float DpiScale => 1f;
        public RaviaCpuPixelFormat PreferredPixelFormat => RaviaCpuPixelFormat.Bgra8Premul;
        public RaviaStatus Present(in RaviaCpuPixelBufferView pixels, float dpiScale) => RaviaStatus.Ok;
        public void Resize(uint physicalWidth, uint physicalHeight, float dpiScale) { }
        public void Invalidate() { }
        public void Clear() { }
        public void Dispose() { }
    }

    [Fact]
    public void MF6_SharedHostConformanceSuite_FakeAndMacOs_Rev1()
    {
        var results = new Dictionary<string, bool>(StringComparer.Ordinal);

        // HC-01: Open & clean close (single-shot Closing/Closed, idempotent double dispose).
        var hc01Events = new List<HostWindowLifecycleEvent>();
        using (var b1 = new ConformanceFakeBackend(new WindowOptions("HC01", 320, 200), (nint)0x10, (nint)0x20))
        {
            _ = b1.Lifecycle.Subscribe(evt => hc01Events.Add(evt));
            b1.BeginClosing();
            b1.Dispose();
            b1.Dispose();
            Assert.True(b1.Lifecycle.IsClosed);
        }

        Assert.Equal([HostWindowLifecycleEvent.Closing, HostWindowLifecycleEvent.Closed], hc01Events);
        results["HC-01"] = true;

        // HC-02..HC-05 & HC-07: Multi-window isolation, IME focus loss, DPI isolation, pointer cancel, surface recovery deadline.
        var renderer1 = new ZeroGcFakeRenderer();
        var renderer2 = new ZeroGcFakeRenderer();
        using var arena1 = new FrameArena();
        using var arena2 = new FrameArena();
        var root1 = new ConformanceRoot();
        var root2 = new ConformanceRoot();
        var scene1 = new ComponentScene<ConformanceRoot>(root1);
        var scene2 = new ComponentScene<ConformanceRoot>(root2);
        using var backend1 = new ConformanceFakeBackend(new WindowOptions("HC-W1", 360, 200), (nint)0x101, (nint)0x201);
        using var backend2 = new ConformanceFakeBackend(new WindowOptions("HC-W2", 360, 200), (nint)0x102, (nint)0x202);
        var ctrl1 = new FrameLoopController(scene1, arena1, renderer1, backend1.CurrentMetrics);
        var ctrl2 = new FrameLoopController(scene2, arena2, renderer2, backend2.CurrentMetrics);
        ctrl1.SetDiscardImeHandler(backend1.DiscardImeMarkedText);
        ctrl1.IsolationChanged += backend1.ResetPointerButtons;
        backend1.SetInteractiveCallbacks(m => _ = ctrl1.HandleResize(m), null, null, null, ctrl1.HandleWindowResignKey);
        backend2.SetInteractiveCallbacks(m => _ = ctrl2.HandleResize(m), null, null, null, ctrl2.HandleWindowResignKey);

        Assert.Equal(FrameStepKind.FullRender, ctrl1.StepIfDirty().Kind);
        Assert.Equal(FrameStepKind.FullRender, ctrl2.StepIfDirty().Kind);
        results["HC-02"] = true;

        // HC-03: IME composition focus loss discards marked text.
        Assert.True(ctrl1.HandleKeyDown(KeyCode.Tab));
        _ = ctrl1.StepIfDirty();
        Assert.True(ctrl1.HandleImeSetMarkedText("kanji"u8, 5, 0, -1, 0));
        backend1.TriggerResignKey();
        Assert.Equal(1, backend1.DiscardImeCalls);
        results["HC-03"] = true;

        // HC-04: Window 2 DPI change never alters Window 1 DPI/metrics.
        int w2DpiChanges = 0;
        _ = backend2.Lifecycle.Subscribe(evt =>
        {
            if (evt == HostWindowLifecycleEvent.DpiChanged)
            {
                w2DpiChanges++;
            }
        });
        backend2.TriggerResize(400f, 220f, 1f);
        Assert.Equal(0, w2DpiChanges);
        backend2.TriggerResize(400f, 220f, 2f);
        Assert.Equal(1, w2DpiChanges);
        Assert.Equal(1f, ctrl1.CurrentMetrics.DpiScale);
        Assert.Equal(2f, ctrl2.CurrentMetrics.DpiScale);
        results["HC-04"] = true;

        // HC-05: Real pointer dispatch onto button, resign-key/cancel suppresses spurious click.
        int beforeClick = root1.Counter;
        _ = ctrl1.DispatchFilteredPointer(new PointerInputEvent(PointerEventKind.Down, 20f, 50f, PointerButton.Primary));
        _ = ctrl1.DispatchFilteredPointer(new PointerInputEvent(PointerEventKind.Up, 20f, 50f, PointerButton.Primary));
        Assert.Equal(beforeClick + 1, root1.Counter);

        _ = ctrl1.DispatchFilteredPointer(new PointerInputEvent(PointerEventKind.Down, 20f, 50f, PointerButton.Primary));
        backend1.TriggerResignKey();
        _ = ctrl1.HandlePointerCancel();
        _ = ctrl1.DispatchFilteredPointer(new PointerInputEvent(PointerEventKind.Up, 20f, 50f, PointerButton.Primary));
        Assert.Equal(beforeClick + 1, root1.Counter);
        results["HC-05"] = true;

        // HC-06: Idle wait = null & production ref-int lost-wakeup fence downgrades to 0.0.
        var idleSummary = new DesktopLoopTickSummary(false, false, false, 0.0, -1f, false, 0);
        Assert.Null(DesktopWindowLoopScheduler.ComputeWaitTimeoutSeconds(in idleSummary));
        int hc06Pending = 1;
        Assert.Equal(0.0, DesktopWindowLoopScheduler.ResolveWaitTimeoutWithFence(new ZeroGcPump(), null, ref hc06Pending, Array.Empty<DesktopWindowSession>()));
        Assert.Equal(0.0, DesktopWindowLoopScheduler.ResolveWaitTimeoutWithFence(new ZeroGcPump(), null, static () => true));
        results["HC-06"] = true;

        // HC-07: Surface timeout enters input isolation (resetting backend pointer buttons & cancelling held press),
        //        arms recovery deadline, and recovers cleanly on scheduled retry.
        ctrl1.Recovery.Bind((_, _) => { }, static () => { }, static () => true);
        _ = ctrl1.DispatchFilteredPointer(new PointerInputEvent(PointerEventKind.Down, 20f, 50f, PointerButton.Primary));
        renderer1.InjectTimeoutOnce = true;
        ctrl1.MarkDirty();
        Assert.Equal(FrameStepKind.SurfaceTimeout, ctrl1.StepIfDirty().Kind);
        Assert.True(backend1.ResetPointerButtonCalls > 0);
        _ = ctrl1.DispatchFilteredPointer(new PointerInputEvent(PointerEventKind.Up, 20f, 50f, PointerButton.Primary));
        Assert.Equal(beforeClick + 1, root1.Counter);
        Assert.NotEqual(0L, ctrl1.Recovery.Ticket);
        var recoverySummary = new DesktopLoopTickSummary(false, false, false, 0.0, -1f, true, ctrl1.Recovery.DelayMilliseconds);
        double? recoveryWait = DesktopWindowLoopScheduler.ComputeWaitTimeoutSeconds(in recoverySummary);
        Assert.NotNull(recoveryWait);
        Assert.True(recoveryWait!.Value >= 0.0);
        Assert.Equal(FrameStepKind.FullRender, ctrl1.StepScheduledFrame(ctrl1.Recovery.Ticket).Kind);
        results["HC-07"] = true;

        // HC-08: Shared provider parity (FakeDesktopHostProvider + MacOsDesktopHostProvider) & app -> plugin -> override precedence.
        var hc08Order = new List<string>();
        var overrideClip = new InMemoryClipboard();
        RaviaAppConfiguration hc08Cfg = RaviaAppBuilder.Create()
            .ConfigureBridge((b, _) =>
            {
                hc08Order.Add("app");
                b.RegisterOrUpdateDefault<IClipboard>(() => new InMemoryClipboard());
            })
            .UsePlugin(new ConformanceOverridePlugin(hc08Order))
            .ReplaceBridgeService<IClipboard>(_ =>
            {
                hc08Order.Add("override");
                return overrideClip;
            }, ownsLifetime: false)
            .BuildConfiguration();
        using var hc08ExtTex = new ExternalTextureHost(backend1.BridgeHostContext!.TryPostMainThreadAction);
        var hc08Bridge = new RaviaBridgeServices();
        var hc08Disposables = new List<IDisposable>();
        _ = hc08Cfg.ApplyToHost(backend1.BridgeHostContext, hc08Bridge, hc08ExtTex, hc08Disposables);
        Assert.True(hc08Bridge.TryGetService<IClipboard>(out IClipboard? resolvedClip));
        Assert.Same(overrideClip, resolvedClip);
        Assert.Equal(["app", "plugin", "override"], hc08Order);
        RaviaApp.DisposePluginsReverse(hc08Disposables);
        hc08Bridge.Dispose();

        // Provider parity across FakeDesktopHostProvider and MacOsDesktopHostProvider.
        var hc10Order = new List<string>();
        IDesktopHostProvider fakeProvider = new ConformanceFakeProvider(hc10Order);
        IDesktopHostProvider[] providers = [fakeProvider, MacOsDesktopHostProvider.Instance];
        for (int p = 0; p < providers.Length; p++)
        {
            Assert.False(string.IsNullOrWhiteSpace(providers[p].PlatformId));
            Assert.False(string.IsNullOrWhiteSpace(providers[p].PackageId));
            Assert.NotNull(providers[p].GetDefaultFailureReporter(isInteractiveSession: false));
            Assert.Equal(0, RaviaApp.WarmupShaderCache(scene1, RaviaRendererMode.SoftwareOnly, providers[p]));
        }

        results["HC-08"] = true;

        // HC-09: Recycled numeric OS handle gets strictly higher WindowGeneration.
        Assert.True(backend2.Lifecycle.WindowGeneration > backend1.Lifecycle.WindowGeneration);
        results["HC-09"] = true;

        // HC-10: Post-open startup failure disposes probe & backend strictly BEFORE calling failure reporter.
        int hc10Rc = RaviaApp.Run(
            RaviaAppBuilder.Create()
                .UseSmokeCheck(enabled: true)
                .UseRendererArgs(["--renderer=hardware"])
                .UseRoot<ConformanceRoot>(),
            fakeProvider);
        Assert.Equal(1, hc10Rc);
        Assert.Equal(["probe-dispose", "backend-dispose", "report-failure"], hc10Order);
        results["HC-10"] = true;

        // HC-11: Cross-OS capability query returns false cleanly without throwing.
        Assert.False(backend1.BridgeHostContext.TryGetHostExtension<IWindowsHostContext>(out IWindowsHostContext? missingWin));
        Assert.Null(missingWin);
        Assert.False(backend1.BridgeHostContext.TryGetHostExtension<ILinuxHostContext>(out ILinuxHostContext? missingLinux));
        Assert.Null(missingLinux);
        results["HC-11"] = true;

        // AutoreleasePoolScope custom callback pop (zero ObjCRuntime in Ravia.Host).
        s_popCount = 0;
        s_lastPoppedPool = 0;
        unsafe
        {
            using (var noop = new AutoreleasePoolScope((nint)0x7777))
            {
                _ = noop;
            }

            Assert.Equal(0, s_popCount);

            using (var active = new AutoreleasePoolScope((nint)0x8888, &RecordPoolPop))
            {
                _ = active;
            }
        }

        Assert.Equal(1, s_popCount);
        Assert.Equal((nint)0x8888, s_lastPoppedPool);

        // CpuFrameRenderer ActiveBufferCount contract: 1 (fake) vs 2 (MacOsCpuBitmapPresenter).
        using var gpuCtx = new RaviaGpuContext();
        var swOpts = new RaviaSoftwareRendererOptions { Width = 64, Height = 64, PreferredFormat = RaviaCpuPixelFormat.Bgra8Premul };
        using var producer = new RaviaSoftwareRenderer(in swOpts);
        using var oneBuf = new OneBufferPresenter();
        using var oneBufRenderer = new CpuFrameRenderer(gpuCtx, producer, oneBuf);
        Assert.Equal(1, oneBufRenderer.ActiveCpuPixelBufferCount);
        if (OperatingSystem.IsMacOS())
        {
            using var macBuf = MacOsCpuBitmapPresenter.CreateDetached(64, 64, dpiScale: 1f);
            using var macBufRenderer = new CpuFrameRenderer(gpuCtx, producer, macBuf);
            Assert.Equal(2, macBufRenderer.ActiveCpuPixelBufferCount);
        }

        // HC-12: Warmed 0 B GC check on production ref-int lost-wakeup fence (full loop measured in MF7).
        var hc12Pump = new ZeroGcPump();
        DesktopWindowSession[] emptyHosts = Array.Empty<DesktopWindowSession>();
        int hc12Flag = 0;
        _ = DesktopWindowLoopScheduler.ResolveWaitTimeoutWithFence(hc12Pump, null, ref hc12Flag, emptyHosts);
        long hc12Before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 32; i++)
        {
            double? w = DesktopWindowLoopScheduler.ResolveWaitTimeoutWithFence(hc12Pump, null, ref hc12Flag, emptyHosts);
            if (w.HasValue)
            {
                throw new InvalidOperationException("Expected indefinite idle timeout.");
            }
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - hc12Before);
        results["HC-12"] = true;
        Assert.Equal(12, results.Count);
        Assert.All(results.Values, Assert.True);
    }

    [Fact]
    public void ManagerDrain_LeavesAppearanceContinuationArmedForNextPump()
    {
        using var coordinator = CreateTestCoordinator(new ZeroGcPump());
        int calls = 0;
        void Continue()
        {
            if (++calls < 3)
            {
                Assert.True(coordinator.TryPostManagerAction(Continue));
            }
        }

        Assert.True(coordinator.TryPostManagerAction(Continue));
        for (int i = 1; i <= 3; i++)
        {
            coordinator.DrainManagerActions();
            Assert.Equal(i, calls);
            Assert.Equal(i < 3, coordinator.HasPendingManagerActions);
        }
    }

    private static DesktopWindowCoordinator CreateTestCoordinator(IDesktopEventPump pump) => new(
        new WindowOptions("GC-Coord", 360, 200),
        appConfig: null,
        new DesktopCoordinatorHostHooks
        {
            EventPump = pump,
            UsesNativeGpuContext = false,
            GetDefaultFailureReporter = static _ => new ConsoleRendererFailureReporter(),
            CreateBackend = static (o, _, _) => new ConformanceFakeBackend(o, 1, 2),
            CreateStartupProbe = static (_, _, _) => throw new NotSupportedException(),
        });

    [Fact]
    public void MF7_ZeroByteSteadyStateGcAllocationGate()
    {
        var renderer1 = new ZeroGcFakeRenderer();
        var renderer2 = new ZeroGcFakeRenderer();
        using var arena1 = new FrameArena();
        using var arena2 = new FrameArena();
        var root1 = new ConformanceRoot();
        var root2 = new ConformanceRoot();
        var scene1 = new ComponentScene<ConformanceRoot>(root1);
        var scene2 = new ComponentScene<ConformanceRoot>(root2);
        using var backend1 = new ConformanceFakeBackend(new WindowOptions("GC-W1", 360, 200), (nint)0x501, (nint)0x601);
        using var backend2 = new ConformanceFakeBackend(new WindowOptions("GC-W2", 360, 200), (nint)0x502, (nint)0x602);
        var ctrl1 = new FrameLoopController(scene1, arena1, renderer1, backend1.CurrentMetrics);
        var ctrl2 = new FrameLoopController(scene2, arena2, renderer2, backend2.CurrentMetrics);

        // Focus the Increment button on Window 1 so steady-state Enter dispatches a real OnEvent + render.
        _ = ctrl1.StepIfDirty();
        _ = ctrl2.StepIfDirty();
        Assert.True(ctrl1.HandleKeyDown(KeyCode.Tab)); // TextInput
        _ = ctrl1.StepIfDirty();
        Assert.True(ctrl1.HandleKeyDown(KeyCode.Tab)); // Button
        _ = ctrl1.StepIfDirty();

        var pump = new ZeroGcPump();
        using var coordinator = CreateTestCoordinator(pump);

        // Optional live MacOsCpuBitmapPresenter zero-GC presentation check on macOS.
        MacOsCpuBitmapPresenter? macPresenter = OperatingSystem.IsMacOS()
            ? MacOsCpuBitmapPresenter.CreateDetached(64u, 64u, dpiScale: 1f)
            : null;
        byte[] pixelBacking = new byte[64 * 64 * 4];
        try
        {
            DesktopWindowSession[] emptyHosts = Array.Empty<DesktopWindowSession>();
            int pendingManagerActions = 0;

            // Warm up all steady-state paths before measuring GC bytes.
            for (int i = 0; i < 8; i++)
            {
                _ = ctrl1.HandleKeyDown(KeyCode.Enter);
                _ = ctrl1.StepIfDirty();
                _ = ctrl1.StepIfDirty();
                _ = ctrl2.StepIfDirty();
                coordinator.DrainManagerActions();
                var warmSummary = new DesktopLoopTickSummary(false, false, false, 0.0, -1f, false, 0);
                double? warmWait = DesktopWindowLoopScheduler.ComputeWaitTimeoutSeconds(in warmSummary);
                _ = DesktopWindowLoopScheduler.ResolveWaitTimeoutWithFence(pump, warmWait, ref pendingManagerActions, emptyHosts);
                if (macPresenter is not null)
                {
                    unsafe
                    {
                        fixed (byte* ptr = pixelBacking)
                        {
                            var view = new RaviaCpuPixelBufferView((nint)ptr, (nuint)pixelBacking.Length, 64u, 64u, 256u, RaviaCpuPixelFormat.Bgra8Premul, RaviaCpuColorSpace.Srgb, (uint)(i + 1));
                            _ = macPresenter.Present(in view, 1f);
                        }
                    }
                }
            }

            IHostWindowLifecycle life1 = backend1.Lifecycle;
            IHostWindowLifecycle life2 = backend2.Lifecycle;
            int countBefore = root1.Counter;

            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 60; i++)
            {
                if (life1.IsClosed || life1.WindowGeneration <= 0 || life2.IsClosed || life2.WindowGeneration <= 0)
                {
                    throw new InvalidOperationException("Invalid lifecycle state during steady-state GC loop.");
                }

                coordinator.DrainManagerActions();
                if (!ctrl1.HandleKeyDown(KeyCode.Enter))
                {
                    throw new InvalidOperationException("Expected Enter key to click Increment.");
                }

                FrameStepResult step1 = ctrl1.StepIfDirty();
                FrameStepResult idle1 = ctrl1.StepIfDirty();
                FrameStepResult idle2 = ctrl2.StepIfDirty();
                if (step1.Kind != FrameStepKind.FullRender || idle1.Kind != FrameStepKind.Idle || idle2.Kind != FrameStepKind.Idle)
                {
                    throw new InvalidOperationException("Unexpected frame step kind in steady-state loop.");
                }

                var summary = new DesktopLoopTickSummary(false, false, false, 0.0, -1f, false, 0);
                double? candidateWait = DesktopWindowLoopScheduler.ComputeWaitTimeoutSeconds(in summary);
                double? wait = DesktopWindowLoopScheduler.ResolveWaitTimeoutWithFence(pump, candidateWait, ref pendingManagerActions, emptyHosts);
                if (wait.HasValue)
                {
                    throw new InvalidOperationException("Expected indefinite wait when idle.");
                }

                if (macPresenter is not null)
                {
                    unsafe
                    {
                        fixed (byte* ptr = pixelBacking)
                        {
                            var view = new RaviaCpuPixelBufferView((nint)ptr, (nuint)pixelBacking.Length, 64u, 64u, 256u, RaviaCpuPixelFormat.Bgra8Premul, RaviaCpuColorSpace.Srgb, (uint)(i + 100));
                            if (macPresenter.Present(in view, 1f) != RaviaStatus.Ok)
                            {
                                throw new InvalidOperationException("MacOsCpuBitmapPresenter.Present failed.");
                            }
                        }
                    }
                }
            }

            long allocDelta = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
            Assert.Equal(0L, allocDelta);
            Assert.Equal(countBefore + 60, root1.Counter);
        }
        finally
        {
            macPresenter?.Dispose();
        }
    }
}
