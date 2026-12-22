using System.Collections.Concurrent;
using Ravia.Bridge;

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

    // Recording results arrive on capture/writer threads; one coalesced post through the host UI
    // SynchronizationContext guarantees the demand-driven loop steps even when the result lands on the UI thread.
    private static readonly SendOrPostCallback s_wakeCompleted = static state => Volatile.Write(ref ((CameraView)state!)._wakePosted, 0);

    private readonly ConcurrentQueue<BarcodeDetection> _pendingBarcodes = new();
    private readonly ConcurrentQueue<CameraRecordingResult> _pendingRecordings = new();
    private readonly Action<CameraState> _onStateChangedHandler;
    private readonly Action<BarcodeDetection> _onBarcodeDetectedHandler;
    private readonly Action<CameraRecordingResult> _onRecordingCompletedHandler;
    private SynchronizationContext? _uiContext;
    private int _wakePosted;
    private bool _recordingSubscribed;
    private int _switchFailed;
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
        _onRecordingCompletedHandler = HandleSessionRecordingCompleted;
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

    /// <summary>
    /// Logical device from <see cref="ICameraService.GetAvailableDevices"/> (<c>null</c> = first device for
    /// <see cref="Facing"/>). Changing only this parameter calls <see cref="ICameraSession.SwitchDeviceAsync"/> when the
    /// session reports <see cref="CameraCapabilities.LensSwitching"/>; otherwise the session is recreated.
    /// </summary>
    [Parameter]
    public string? DeviceId { get; set; }

    /// <summary>Capture outputs configured with the preview (default <see cref="CameraCaptureModes.Preview"/>); a change recreates the session.</summary>
    [Parameter]
    public CameraCaptureModes CaptureModes { get; set; }

    /// <summary>Zero-GC callback raised on the UI thread when a recording finishes (stop, limit, interruption or error).</summary>
    [Parameter]
    public RaviaCallback<CameraRecordingResult> OnRecordingCompleted { get; set; }

    /// <summary>Latest lifecycle state reported by the active camera session.</summary>
    public CameraState CurrentState => _session?.State ?? CameraState.Idle;

    /// <summary>The active session (for advanced use), or <c>null</c> before the first render.</summary>
    public ICameraSession? Session => _session;

    /// <summary><c>true</c> while the active session is recording.</summary>
    public bool IsRecording => _session?.IsRecording ?? false;

    /// <summary>
    /// Captures a still photo. A <c>null</c> <see cref="CameraPhotoOptions.OutputPath"/> writes to
    /// <c>IAppDirectories.CacheDirectory/ravia-camera/</c>.
    /// </summary>
    public ValueTask<CameraPhotoResult> CapturePhotoAsync(CameraPhotoOptions options = default, CancellationToken cancellationToken = default)
    {
        ICameraSession? session = _session;
        if (session is null)
        {
            return new(new CameraPhotoResult(CameraCaptureStatus.NotRunning, null, 0, 0, default));
        }

        if ((session.Capabilities & CameraCapabilities.Photo) != 0 && options.OutputPath is null && !session.UsesVirtualCapturePaths)
        {
            options = options with
            {
                OutputPath = CameraCapturePaths.Resolve(null, CacheDirectory(), CameraCapturePaths.PhotoExtension(options.Format)),
            };
        }

        return session.CapturePhotoAsync(options, cancellationToken);
    }

    /// <summary>
    /// Starts recording. A <c>null</c> <see cref="CameraRecordingOptions.OutputPath"/> writes to
    /// <c>IAppDirectories.CacheDirectory/ravia-camera/</c>; the result arrives via <see cref="OnRecordingCompleted"/>.
    /// </summary>
    public ValueTask<CameraCaptureStatus> StartRecordingAsync(CameraRecordingOptions options, CancellationToken cancellationToken = default)
    {
        ICameraSession? session = _session;
        if (session is null)
        {
            return new(CameraCaptureStatus.NotRunning);
        }

        if ((session.Capabilities & CameraCapabilities.Video) != 0 && options.OutputPath is null && !session.IsRecording && !session.UsesVirtualCapturePaths)
        {
            options = options with
            {
                OutputPath = CameraCapturePaths.Resolve(null, CacheDirectory(), CameraCapturePaths.VideoExtension),
            };
        }

        return session.StartRecordingAsync(options, cancellationToken);
    }

    /// <summary>Stops the active recording.</summary>
    public ValueTask<CameraRecordingResult> StopRecordingAsync(CancellationToken cancellationToken = default) =>
        _session?.StopRecordingAsync(cancellationToken) ??
        new(new CameraRecordingResult(CameraCaptureStatus.NotRunning, null, default, CameraRecordingStopReason.None));

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId id = b.OwnerId;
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
            Torch)
        {
            DeviceId = DeviceId,
            CaptureModes = CaptureModes,
        };

        bool needsRecreate = _session is null ||
            !ReferenceEquals(_boundService, service) ||
            !_hasActiveOptions ||
            Interlocked.Exchange(ref _switchFailed, 0) != 0 ||
            _activeOptions.Facing != desired.Facing ||
            _activeOptions.PreviewMode != desired.PreviewMode ||
            _activeOptions.BarcodeFormats != desired.BarcodeFormats ||
            _activeOptions.TargetWidth != desired.TargetWidth ||
            _activeOptions.TargetHeight != desired.TargetHeight ||
            _activeOptions.CaptureModes != desired.CaptureModes;

        if (!needsRecreate && !string.Equals(_activeOptions.DeviceId, desired.DeviceId, StringComparison.Ordinal))
        {
            // A faulted session cannot switch in place: recreate it on the requested device instead.
            needsRecreate = _session!.State is CameraState.Faulted or CameraState.Unavailable ||
                !TrySwitchDevice(_session!, desired.DeviceId);
            _activeOptions = _activeOptions with { DeviceId = desired.DeviceId };
        }

        if (needsRecreate)
        {
            DisposeSession();
            _ = Bridge.TryGetService<IExternalTextureHost>(out IExternalTextureHost? externalTextures);
            _boundService = service;
            _activeOptions = desired;
            _hasActiveOptions = true;
            _lastTorch = desired.EnableTorch;

            _uiContext = SynchronizationContext.Current;
            ICameraSession created = service.CreateSession(desired, externalTextures);
            created.StateChanged += _onStateChangedHandler;
            created.BarcodeDetected += _onBarcodeDetectedHandler;

            // The default RecordingCompleted DIM is a no-op add, so only subscribe when the session can record.
            _recordingSubscribed = (created.Capabilities & CameraCapabilities.Video) != 0;
            if (_recordingSubscribed)
            {
                created.RecordingCompleted += _onRecordingCompletedHandler;
            }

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

        while (_pendingRecordings.TryDequeue(out CameraRecordingResult? recording))
        {
            OnRecordingCompleted.Invoke(recording);
        }
    }

    private bool TrySwitchDevice(ICameraSession session, string? deviceId)
    {
        if (deviceId is null || (session.Capabilities & CameraCapabilities.LensSwitching) == 0)
        {
            return false;
        }

        ValueTask<bool> switchTask = session.SwitchDeviceAsync(deviceId);
        if (switchTask.IsCompletedSuccessfully)
        {
            return switchTask.Result;
        }

        _ = ObserveSwitchAsync(switchTask);
        return true;
    }

    private async Task ObserveSwitchAsync(ValueTask<bool> switchTask)
    {
        bool switched;
        try
        {
            switched = await switchTask.ConfigureAwait(false);
        }
        catch
        {
            switched = false;
        }

        if (!switched)
        {
            // Fall back to recreating the session on the next render.
            Volatile.Write(ref _switchFailed, 1);
            StateHasChanged();
        }
    }

    private void HandleSessionRecordingCompleted(CameraRecordingResult result)
    {
        _pendingRecordings.Enqueue(result);
        StateHasChanged();
        RequestHostFrame();
    }

    private void RequestHostFrame()
    {
        SynchronizationContext? context = _uiContext;
        if (context is not null && Interlocked.Exchange(ref _wakePosted, 1) == 0)
        {
            context.Post(s_wakeCompleted, this);
        }
    }

    private string? CacheDirectory()
    {
        IAppDirectories directories = Bridge.AppDirectories;
        return directories.IsSupported ? directories.CacheDirectory : null;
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
        if (_recordingSubscribed)
        {
            session.RecordingCompleted -= _onRecordingCompletedHandler;
            _recordingSubscribed = false;
        }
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
