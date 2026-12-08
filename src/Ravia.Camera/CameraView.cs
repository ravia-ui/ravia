using System.Collections.Concurrent;

namespace Ravia.Camera;

/// <summary>
/// Declarative live camera preview and QR/barcode scanner component supporting both zero-copy
/// <see cref="CameraPreviewMode.GpuViewport"/> compositing (default) and optional
/// <see cref="CameraPreviewMode.NativeUnderlay"/> hosting with 0 B steady-state GC and 0.0% idle CPU
/// when paused or unmounted.
/// </summary>
public sealed class CameraView : RaviaComponent
{
    private static readonly Style DefaultSurfaceStyle = Ravia.Style.Default with
    {
        Width = Dimension.Percent(100f),
        Height = Dimension.Px(240f),
        Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
        Overflow = OverflowMode.Clip,
    };

    private readonly ConcurrentQueue<BarcodeDetection> _pendingBarcodes = new();
    private readonly Action<CameraState> _onStateChangedHandler;
    private readonly Action<BarcodeDetection> _onBarcodeDetectedHandler;
    private ICameraService? _boundService;
    private ICameraSession? _session;
    private CameraOptions _activeOptions;
    private bool _hasActiveOptions;
    private bool _sessionStarted;
    private bool _lastTorch;
    private int _pendingState = -1;

    /// <summary>Creates a <see cref="CameraView"/>.</summary>
    public CameraView()
    {
        _onStateChangedHandler = HandleSessionStateChanged;
        _onBarcodeDetectedHandler = HandleSessionBarcodeDetected;
    }

    /// <summary>Optional compile-time <c>Class="..."</c> or programmatic style overrides (<c>RAV026</c> compliant).</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Physical camera lens facing (default <see cref="CameraFacing.Back"/>).</summary>
    [Parameter]
    public CameraFacing Facing { get; set; } = CameraFacing.Back;

    /// <summary>Preview rendering mode (default <see cref="CameraPreviewMode.GpuViewport"/>).</summary>
    [Parameter]
    public CameraPreviewMode PreviewMode { get; set; } = CameraPreviewMode.GpuViewport;

    /// <summary>Enabled QR/barcode symbologies (default <see cref="BarcodeFormat.None"/>).</summary>
    [Parameter]
    public BarcodeFormat BarcodeFormats { get; set; } = BarcodeFormat.None;

    /// <summary>Requested capture width in physical pixels (default <c>1280</c>).</summary>
    [Parameter]
    public uint TargetWidth { get; set; } = 1280;

    /// <summary>Requested capture height in physical pixels (default <c>720</c>).</summary>
    [Parameter]
    public uint TargetHeight { get; set; } = 720;

    /// <summary>When <c>true</c>, captures frames; setting <c>false</c> pauses capture immediately (0.0% idle CPU).</summary>
    [Parameter]
    public bool Active { get; set; } = true;

    /// <summary>Requests enabling or disabling the camera torch/flash.</summary>
    [Parameter]
    public bool Torch { get; set; }

    /// <summary>Zero-GC callback raised on the UI thread when a barcode is detected.</summary>
    [Parameter]
    public RaviaCallback<BarcodeDetection> OnBarcodeDetected { get; set; }

    /// <summary>Zero-GC callback raised on the UI thread when <see cref="CurrentState"/> changes.</summary>
    [Parameter]
    public RaviaCallback<CameraState> OnStateChanged { get; set; }

    /// <summary>Latest lifecycle state reported by the active camera session.</summary>
    public CameraState CurrentState => _session?.State ?? CameraState.Idle;

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b, ComponentId id)
    {
        DrainPendingCallbacks();
        ReconcileSession();

        Style resolved = DefaultSurfaceStyle;
        Style.ApplyTo(ref resolved);
        ICameraSession? session = _session;
        if (session is not null)
        {
            if (session.ActivePreviewMode == CameraPreviewMode.NativeUnderlay &&
                session.UnderlaySurface is not null)
            {
                _ = b.OpenNativeHost(in resolved, session.UnderlaySurface, id.Value, 1u);
                b.CloseNativeHost();
                return;
            }

            if (session.PreviewViewport is not null)
            {
                _ = b.OpenGpuViewport(in resolved, session.PreviewViewport, id.Value, 1u);
                b.CloseGpuViewport();
                return;
            }
        }

        _ = b.Box(in resolved, id.Value, 1u);
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        DisposeSession();
        base.OnUnmount();
    }

    private void ReconcileSession()
    {
        _ = Bridge.TryGetService<ICameraService>(out ICameraService? service);
        service ??= UnsupportedCameraService.Instance;

        var desired = new CameraOptions(
            Facing,
            PreviewMode,
            BarcodeFormats,
            TargetWidth > 0 ? TargetWidth : 1280u,
            TargetHeight > 0 ? TargetHeight : 720u,
            Torch);

        bool needsRecreate = _session is null ||
            !ReferenceEquals(_boundService, service) ||
            !_hasActiveOptions ||
            _activeOptions.Facing != desired.Facing ||
            _activeOptions.PreviewMode != desired.PreviewMode ||
            _activeOptions.BarcodeFormats != desired.BarcodeFormats ||
            _activeOptions.TargetWidth != desired.TargetWidth ||
            _activeOptions.TargetHeight != desired.TargetHeight;

        if (needsRecreate)
        {
            DisposeSession();
            _ = Bridge.TryGetService<IExternalTextureHost>(out IExternalTextureHost? externalTextures);
            _boundService = service;
            _activeOptions = desired;
            _hasActiveOptions = true;
            _lastTorch = desired.EnableTorch;

            ICameraSession created = service.CreateSession(desired, externalTextures);
            created.StateChanged += _onStateChangedHandler;
            created.BarcodeDetected += _onBarcodeDetectedHandler;
            _session = created;
            _sessionStarted = false;
        }

        ICameraSession? current = _session;
        if (current is null)
        {
            return;
        }

        if (_lastTorch != Torch)
        {
            _lastTorch = Torch;
            _ = current.TrySetTorch(Torch);
        }

        if (Active && !_sessionStarted)
        {
            _sessionStarted = true;
            ValueTask startTask = current.StartAsync();
            if (!startTask.IsCompletedSuccessfully)
            {
                _ = ObserveAsyncFault(startTask);
            }
        }
        else if (!Active && _sessionStarted)
        {
            _sessionStarted = false;
            ValueTask stopTask = current.StopAsync();
            if (!stopTask.IsCompletedSuccessfully)
            {
                _ = ObserveAsyncFault(stopTask);
            }
        }
    }

    private void DrainPendingCallbacks()
    {
        int pendingState = Interlocked.Exchange(ref _pendingState, -1);
        if (pendingState >= 0)
        {
            OnStateChanged.Invoke((CameraState)pendingState);
        }

        while (_pendingBarcodes.TryDequeue(out BarcodeDetection detection))
        {
            OnBarcodeDetected.Invoke(detection);
        }
    }

    private void HandleSessionStateChanged(CameraState state)
    {
        Volatile.Write(ref _pendingState, (int)state);
        StateHasChanged();
    }

    private void HandleSessionBarcodeDetected(BarcodeDetection detection)
    {
        _pendingBarcodes.Enqueue(detection);
        StateHasChanged();
    }

    private void DisposeSession()
    {
        ICameraSession? session = _session;
        _session = null;
        _boundService = null;
        _hasActiveOptions = false;
        _sessionStarted = false;

        if (session is null)
        {
            return;
        }

        session.StateChanged -= _onStateChangedHandler;
        session.BarcodeDetected -= _onBarcodeDetectedHandler;
        try
        {
            ValueTask stopTask = session.StopAsync();
            if (!stopTask.IsCompletedSuccessfully)
            {
                _ = ObserveAsyncFault(stopTask);
            }
        }
        finally
        {
            session.Dispose();
        }
    }

    private static async Task ObserveAsyncFault(ValueTask task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch
        {
            // Session surfaces hardware/permission errors through StateChanged.
        }
    }
}
