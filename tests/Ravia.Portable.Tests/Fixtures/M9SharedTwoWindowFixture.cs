using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;

namespace Ravia.Portable.Tests.Fixtures;

internal sealed class TwoWindowFixtureRoot : RaviaComponent
{
    public const uint EditorKey = 99u;
    public const uint OpenSecondWindowKey = 100u;
    public const uint IncrementKey = 101u;

    public int Counter { get; private set; }
    public int OpenRequests { get; private set; }
    public int UnmountCount { get; private set; }
    public string EditorText { get; private set; } = "initial";

    public void ApplyWorkerUpdate(string text, int delta)
    {
        EditorText = text;
        Counter += delta;
        StateHasChanged();
    }

    public override void Render(scoped ref FrameBuilder b)
    {
        _ = b.OpenCol(Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(240f) });
        _ = b.Text(Style.Default, $"Editor:{EditorText} Count:{Counter}");
        Style editorStyle = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(32f) };
        _ = b.TextInput(in editorStyle, value: null, hasControlledValue: false, componentId: Id.Value, stableKey: EditorKey);
        _ = b.Button("Open Window"u8, OpenSecondWindowKey);
        _ = b.Button("Increment"u8, IncrementKey);
        b.CloseCol();
    }

    protected override void OnEvent(in UiEvent e)
    {
        if (e.Kind != UiEventKind.Click)
        {
            return;
        }

        if (e.StableKey == OpenSecondWindowKey)
        {
            OpenRequests++;
            StateHasChanged();
        }
        else if (e.StableKey == IncrementKey)
        {
            Counter++;
            StateHasChanged();
        }
    }

    public override void OnUnmount() => UnmountCount++;
}

internal sealed class FakeFrameRenderer : IFrameRenderer
{
    private ThemePalette _palette;

    public int RenderCount { get; private set; }
    public int CachedRedrawCount { get; private set; }
    public uint DrawCallsPerFrame { get; set; } = 1u;
    public RaviaRendererInfo RendererInfo { get; set; } = RaviaRendererInfo.DefaultHardware;

    public void Resize(uint physicalWidth, uint physicalHeight)
    {
        _ = physicalWidth;
        _ = physicalHeight;
    }

    public void SetTheme(in ThemePalette palette) => _palette = palette;

    public RaviaRenderStats RenderFrame(FrameArena arena)
    {
        _ = arena;
        RenderCount++;
        return new RaviaRenderStats(DrawCallsPerFrame, 4, 2, 0);
    }

    public RaviaRenderStats RenderFrame(FrameArena arena, out long cachedFrameGeneration)
    {
        cachedFrameGeneration = RenderCount + 1;
        return RenderFrame(arena);
    }

    public RaviaRenderStats RenderFrame(FrameArena arena, in ThemePalette palette, out long cachedFrameGeneration)
    {
        _palette = palette;
        return RenderFrame(arena, out cachedFrameGeneration);
    }

    public unsafe bool ComputeLayoutOnly(FrameArena arena)
    {
        FramePacket packet = arena.BuildPacket();
        for (uint i = 0; i < packet.NodeCount; i++)
        {
            packet.LayoutBoxesOut[i] = new LayoutBox(0f, 0f, 200f, 100f, 200f, 100f);
        }

        return true;
    }

    public RaviaRenderStats RedrawCached()
    {
        CachedRedrawCount++;
        _ = _palette;
        return new RaviaRenderStats(DrawCallsPerFrame, 4, 2, 0);
    }

    public bool TryRedrawCached(out RaviaRenderStats stats)
    {
        if (RendererInfo.ActiveBackend == RaviaRendererBackendKind.BuiltInCpu)
        {
            stats = default;
            return false;
        }

        stats = RedrawCached();
        return true;
    }
}

internal sealed class FakeCpuBitmapPresenter : ICpuBitmapPresenter
{
    private readonly int _bufferCount;
    private readonly bool _useDefaultBufferCount;

    public FakeCpuBitmapPresenter(int bufferCount = 1, bool useDefaultBufferCount = false)
    {
        _bufferCount = bufferCount;
        _useDefaultBufferCount = useDefaultBufferCount;
    }

    public uint PresentedWidth { get; private set; }
    public uint PresentedHeight { get; private set; }
    public float DpiScale { get; private set; } = 1f;
    public RaviaCpuPixelFormat PreferredPixelFormat => RaviaCpuPixelFormat.Bgra8Premul;
    public int PresentCount { get; private set; }

    int ICpuBitmapPresenter.ActiveBufferCount => _useDefaultBufferCount ? 1 : _bufferCount;

    public RaviaStatus Present(in RaviaCpuPixelBufferView pixels, float dpiScale)
    {
        PresentedWidth = pixels.Width;
        PresentedHeight = pixels.Height;
        DpiScale = dpiScale;
        PresentCount++;
        return RaviaStatus.Ok;
    }

    public void Resize(uint physicalWidth, uint physicalHeight, float dpiScale)
    {
        PresentedWidth = physicalWidth;
        PresentedHeight = physicalHeight;
        DpiScale = dpiScale;
    }

    public void Invalidate() { }
    public void Clear() { }
    public void Dispose() { }
}

internal sealed class DefaultBufferFakePresenter : ICpuBitmapPresenter
{
    public uint PresentedWidth => 0;
    public uint PresentedHeight => 0;
    public float DpiScale => 1f;
    public RaviaCpuPixelFormat PreferredPixelFormat => RaviaCpuPixelFormat.Bgra8Premul;
    public RaviaStatus Present(in RaviaCpuPixelBufferView pixels, float dpiScale) => RaviaStatus.Ok;
    public void Resize(uint physicalWidth, uint physicalHeight, float dpiScale) { }
    public void Invalidate() { }
    public void Clear() { }
    public void Dispose() { }
}

internal sealed class FakeWindowBackend : INativeWindowBackend
{
    private readonly nint _primaryHandle;
    private readonly nint _secondaryHandle;
    private readonly RaviaSurfaceKind _kind;
    private readonly IBridgeHostContext? _bridgeHostContext;

    public FakeWindowBackend(
        ViewportMetrics metrics,
        RaviaSurfaceKind kind = RaviaSurfaceKind.None,
        nint primaryHandle = 0,
        nint secondaryHandle = 0,
        IBridgeHostContext? bridgeHostContext = null)
    {
        CurrentMetrics = metrics;
        _kind = kind;
        _primaryHandle = primaryHandle;
        _secondaryHandle = secondaryHandle;
        _bridgeHostContext = bridgeHostContext;
    }

    public int WakeupCount { get; private set; }
    public bool Disposed { get; private set; }
    public int ExternalTextureAttachCount { get; private set; }
    public int ExternalTextureDetachCount { get; private set; }
    public IExternalTextureHost? AttachedExternalTextureHost { get; private set; }

    public nint NativeSurfaceHandle => _primaryHandle;
    public RaviaSurfaceKind SurfaceKind => _kind;
    public RaviaNativeSurfaceHandle NativeSurfaceHandles => new(_kind, _primaryHandle, _secondaryHandle);
    public IBridgeHostContext? BridgeHostContext => _bridgeHostContext;
    public ViewportMetrics CurrentMetrics { get; private set; }
    public bool ShouldClose { get; private set; }

    public void AttachExternalTextureHost(IExternalTextureHost? host)
    {
        AttachedExternalTextureHost = host;
        if (host is not null)
        {
            ExternalTextureAttachCount++;
        }
        else
        {
            ExternalTextureDetachCount++;
        }
    }

    public void SetCallbacks(Action<ViewportMetrics>? onResize, Action<KeyCode>? onKeyDown) { }
    public void SetInputCallbacks(
        Action<ViewportMetrics>? onResize,
        Action<KeyCode, KeyModifiers>? onKeyDown,
        Action<PointerInputEvent>? onPointer,
        Action? onWindowResignKey = null)
    {
    }

    public void PostWakeup() => WakeupCount++;
    public void WaitAndPumpEvents(double? timeoutSeconds) => _ = timeoutSeconds;
    public void RequestClose() => ShouldClose = true;
    public AutoreleasePoolScope EnterAutoreleasePool() => new(0);
    public void Dispose() => Disposed = true;
}

internal sealed class FakeRendererSession : IDesktopWindowRendererSession
{
    public FakeRendererSession(FakeFrameRenderer renderer, bool isBuiltInCpu = false)
    {
        IsBuiltInCpu = isBuiltInCpu;
        RendererInfo = new RaviaRendererInfo(
            RequestedMode: RaviaRendererMode.Auto,
            ActiveBackend: isBuiltInCpu ? RaviaRendererBackendKind.BuiltInCpu : RaviaRendererBackendKind.HardwareGpu,
            ActiveCapabilities: isBuiltInCpu ? RenderCapabilities.None : RenderCapabilities.AllGpu,
            SoftwareCompiled: true,
            WgpuInitialized: !isBuiltInCpu,
            AdapterName: isBuiltInCpu ? "FakeCPU" : "FakeRenderer");
        renderer.RendererInfo = RendererInfo;
        FrameRenderer = renderer;
    }

    public bool IsBuiltInCpu { get; }
    public IFrameRenderer FrameRenderer { get; }
    public RaviaGpuSurface? GpuSurface => null;
    public CpuFrameRenderer? CpuRenderer => null;
    public RaviaRendererInfo RendererInfo { get; }
    public bool Disposed { get; private set; }
    public void Dispose() => Disposed = true;
}

internal sealed class FakeStartupProbe : IDesktopRendererStartupProbe
{
    private readonly bool _failSelection;
    private readonly FakeFrameRenderer _renderer;

    public FakeStartupProbe(FakeFrameRenderer renderer, bool failSelection = false)
    {
        _renderer = renderer;
        _failSelection = failSelection;
    }

    public bool IsSoftwareCompiled => true;
    public int MaxHardwareAttempts => 1;

    public RaviaStartupProbeOutcome TryCreateHardware(int attemptIndex, bool disallowSystemSoftwareAdapter) =>
        _failSelection
            ? RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.HardwareGpu, RaviaRendererFailureStage.DeviceCreation, RaviaStatus.GpuInitFailed, "Fake hardware failure")
            : RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.HardwareGpu, "FakeGPU");

    public RaviaStartupProbeOutcome TryCreateSystemSoftware() =>
        RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.SystemSoftwareGpu, RaviaRendererFailureStage.AdapterEnumeration, RaviaStatus.Unsupported);

    public RaviaStartupProbeOutcome TryCreateBuiltInCpu(uint physicalWidth, uint physicalHeight, ulong maxImageCacheBytes) =>
        _failSelection
            ? RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.BuiltInCpu, RaviaRendererFailureStage.SoftwareInit, RaviaStatus.RenderFailed)
            : RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu, "FakeCPU");

    public RaviaStartupProbeOutcome TryCreateCpuPresenter(uint physicalWidth, uint physicalHeight, float dpiScale) =>
        RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu, "FakePresenter");

    public IDesktopWindowRendererSession TakeSession(
        RaviaGpuContext? context,
        in RaviaRendererSelectionResult selection,
        float dpiScale)
    {
        _ = context;
        _ = dpiScale;
        var session = new FakeRendererSession(_renderer, selection.RendererInfo.ActiveBackend == RaviaRendererBackendKind.BuiltInCpu);
        LastSession = session;
        return session;
    }

    public FakeRendererSession? LastSession { get; private set; }

    public void Dispose() { }
}

internal sealed class RecordingFailureReporter : IRendererFailureReporter
{
    public int CallCount { get; private set; }
    public RaviaRendererFailureInfo? LastFailure { get; private set; }

    public void ReportTerminalFailure(
        in RaviaRendererFailureInfo failure,
        ReadOnlySpan<RaviaRendererAttemptRecord> attempts,
        bool isInteractiveSession)
    {
        _ = attempts;
        _ = isInteractiveSession;
        CallCount++;
        LastFailure = failure;
    }
}

internal sealed class FakeDesktopHostProvider : IDesktopHostProvider
{
    private readonly int _interactiveExitCode;
    private readonly bool _guiAvailable;
    private readonly bool _failProbe;
    private readonly uint _drawCallsPerFrame;
    private readonly IBridgeHostContext? _bridgeHostContext;
    private readonly RaviaSurfaceKind _surfaceKind;
    private readonly nint _primaryHandle;

    public FakeDesktopHostProvider(
        string platformId = "fake",
        string packageId = "Ravia.Host.Fake",
        int interactiveExitCode = 0,
        bool guiAvailable = true,
        bool failProbe = false,
        IBridgeHostContext? bridgeHostContext = null,
        uint drawCallsPerFrame = 1u,
        RaviaSurfaceKind surfaceKind = RaviaSurfaceKind.None,
        nint primaryHandle = 0)
    {
        PlatformId = platformId;
        PackageId = packageId;
        _interactiveExitCode = interactiveExitCode;
        _guiAvailable = guiAvailable;
        _failProbe = failProbe;
        _bridgeHostContext = bridgeHostContext;
        _drawCallsPerFrame = drawCallsPerFrame;
        _surfaceKind = surfaceKind;
        _primaryHandle = primaryHandle;
    }

    public string PlatformId { get; }
    public string PackageId { get; }
    public bool UsesNativeGpuContext => false;

    public int InteractiveCallCount { get; private set; }
    public int WarmupCallCount { get; private set; }
    public DesktopHostRunContext? LastRunContext { get; private set; }
    public RecordingFailureReporter FailureReporter { get; } = new();
    public FakeFrameRenderer LastFrameRenderer { get; } = new();
    public FakeWindowBackend? LastCreatedBackend { get; private set; }
    public FakeStartupProbe? LastCreatedProbe { get; private set; }

    public bool IsGuiSessionAvailable() => _guiAvailable;

    public int RunInteractive(DesktopHostRunContext context)
    {
        InteractiveCallCount++;
        LastRunContext = context;
        return _interactiveExitCode;
    }

    public INativeWindowBackend CreateWindowBackend(WindowOptions options, bool createGpuSurface)
    {
        _ = createGpuSurface;
        var backend = new FakeWindowBackend(
            ViewportMetrics.FromLogical(options.LogicalWidth, options.LogicalHeight, 1f),
            kind: _surfaceKind,
            primaryHandle: _primaryHandle,
            bridgeHostContext: _bridgeHostContext);
        LastCreatedBackend = backend;
        return backend;
    }

    public IDesktopRendererStartupProbe CreateStartupProbe(
        INativeWindowBackend backend,
        WindowOptions options,
        ViewportMetrics metrics)
    {
        _ = backend;
        _ = options;
        _ = metrics;
        var renderer = new FakeFrameRenderer { DrawCallsPerFrame = _drawCallsPerFrame };
        var probe = new FakeStartupProbe(renderer, _failProbe);
        LastCreatedProbe = probe;
        return probe;
    }

    public IDesktopRendererStartupProbe CreateSharedRendererProbe()
    {
        var probe = new FakeStartupProbe(LastFrameRenderer, _failProbe);
        LastCreatedProbe = probe;
        return probe;
    }

    public IRendererFailureReporter GetDefaultFailureReporter(bool isInteractiveSession)
    {
        _ = isInteractiveSession;
        return FailureReporter;
    }

    public void WarmupNativeSurface(IRaviaScene? scene, Action<IGpuViewportBackend> warmupSceneViewports)
    {
        _ = scene;
        _ = warmupSceneViewports;
        WarmupCallCount++;
    }
}

internal sealed class RecordingNativeHostBackend : INativeHostBackend
{
    public bool UnderlayModeActive { get; private set; }
    public int SetUnderlayModeCallCount { get; private set; }
    public int AttachUnderlayCount { get; private set; }
    public int DetachUnderlayCount { get; private set; }

    public void SetUnderlayModeActive(bool active)
    {
        UnderlayModeActive = active;
        SetUnderlayModeCallCount++;
    }

    public void AttachUnderlay(uint slotKey, INativeHostSurface surface) => AttachUnderlayCount++;
    public void UpdateUnderlay(uint slotKey, INativeHostSurface surface, in NativeHostPlacement placement) { }
    public void DetachUnderlay(uint slotKey, INativeHostSurface surface) => DetachUnderlayCount++;
}

internal sealed class TrackingSmokePlugin(
    string name,
    List<string> events,
    bool throwOnDispose = false,
    INativeHostBackend? nativeHostBackend = null) : IRaviaPlugin, IDisposable
{
    public IExternalTextureHost? ObservedExternalTextures { get; private set; }

    public void Register(RaviaPluginContext context)
    {
        events.Add($"register:{name}");
        if (context.HostContext.TryGetHostExtension<IExternalTextureHost>(out IExternalTextureHost? ext))
        {
            ObservedExternalTextures = ext;
        }

        if (nativeHostBackend is not null)
        {
            context.SetNativeHostBackend(nativeHostBackend);
        }
    }

    public void Dispose()
    {
        events.Add($"dispose:{name}");
        if (throwOnDispose)
        {
            throw new InvalidOperationException($"Plugin {name} failed on dispose.");
        }
    }
}

internal sealed class TrackingBridgeService : IDisposable
{
    public bool Disposed { get; private set; }
    public void Dispose() => Disposed = true;
}

internal sealed class NativeHostSmokeRoot : RaviaComponent
{
    private sealed class DummySurface : INativeHostSurface
    {
        public nint NativeHandle => (nint)0x42;
        public void SetPlacement(in NativeHostPlacement placement) { }
        public void Hide() { }
        public void Dispose() { }
    }

    private readonly DummySurface _surface = new();

    public override void Render(scoped ref FrameBuilder b)
    {
        _ = b.OpenCol(Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(100f) });
        Style hostStyle = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(50f) };
        _ = b.OpenNativeHost(in hostStyle, _surface, Id.Value, stableKey: 7u);
        b.CloseNativeHost();
        b.CloseCol();
    }
}

internal sealed record FakeMacOsWindowContext(nint NsWindowHandle, nint NsViewHandle, long WindowGeneration) : IMacOsWindowContext;
internal sealed record FakeWindowsHostContext(nint Hwnd, nint HInstance, long WindowGeneration) : IWindowsHostContext;
internal sealed record FakeLinuxHostContext(
    LinuxDisplayBackend Backend,
    nint PrimaryHandle,
    nint DisplayHandle,
    long WindowGeneration,
    bool SupportsNativeViewEmbedding) : ILinuxHostContext;

internal sealed class SimulatedWindowHostContext : IBridgeHostContext, IDisposable
{
    private readonly Lock _stateLock = new();
    private readonly CancellationTokenSource _shutdownCts = new();
    private readonly ConcurrentQueue<Action> _posted = new();
    private readonly int _mainThreadId = Environment.CurrentManagedThreadId;
    private readonly object? _osContext;
    private bool _closingOrClosed;

    public SimulatedWindowHostContext(string title, long windowGeneration, object? osContext)
    {
        ApplicationTitle = title;
        Lifecycle = new HostWindowLifecycleCoordinator(windowGeneration);
        _osContext = osContext;
    }

    public HostWindowLifecycleCoordinator Lifecycle { get; }
    public nint WindowHandle => 0;
    public nint ViewHandle => 0;
    public nint ApplicationHandle => 0;
    public string ApplicationTitle { get; }
    public bool IsMainThread => Environment.CurrentManagedThreadId == _mainThreadId;
    public CancellationToken ShutdownToken => _shutdownCts.Token;
    public int QueuedActionCount => _posted.Count;

    public void PostMainThreadAction(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        _ = TryPostMainThreadAction(action);
    }

    public bool TryPostMainThreadAction(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        lock (_stateLock)
        {
            if (_closingOrClosed || _shutdownCts.IsCancellationRequested || Lifecycle.IsClosed)
            {
                return false;
            }

            _posted.Enqueue(action);
            return true;
        }
    }

    public int DrainPostedActions()
    {
        int executed = 0;
        while (_posted.TryDequeue(out Action? next))
        {
            if (!Volatile.Read(ref _closingOrClosed) && !_shutdownCts.IsCancellationRequested && !Lifecycle.IsClosed)
            {
                next();
                executed++;
            }
        }

        return executed;
    }

    public void RequestClose()
    {
        lock (_stateLock)
        {
            if (_closingOrClosed)
            {
                return;
            }

            _closingOrClosed = true;
        }

        if (!_shutdownCts.IsCancellationRequested)
        {
            _shutdownCts.Cancel();
        }

        while (_posted.TryDequeue(out Action? dropped))
        {
            _ = dropped;
        }

        _ = Lifecycle.Publish(HostWindowLifecycleEvent.Closing);
        _ = Lifecycle.Publish(HostWindowLifecycleEvent.Closed);
    }

    public void GetLogicalContentSize(out float width, out float height)
    {
        width = 800f;
        height = 600f;
    }

    public bool TryGetHostExtension<TExtension>([MaybeNullWhen(false)] out TExtension extension)
        where TExtension : class
    {
        if (Lifecycle is TExtension lc)
        {
            extension = lc;
            return true;
        }

        if (_osContext is TExtension typed)
        {
            extension = typed;
            return true;
        }

        extension = null;
        return false;
    }

    public void Dispose()
    {
        RequestClose();
        Lifecycle.Dispose();
        _shutdownCts.Dispose();
    }
}
