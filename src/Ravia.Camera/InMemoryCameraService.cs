namespace Ravia.Camera;

/// <summary>
/// Deterministic, headless-testable <see cref="ICameraService"/> fake for <c>Ravia.Testing</c>
/// supporting both <see cref="CameraPreviewMode.GpuViewport"/> (via <see cref="IExternalTextureHost"/>)
/// and <see cref="CameraPreviewMode.NativeUnderlay"/>, synthetic RGBA8 frame injection, and barcode emission.
/// </summary>
public sealed partial class InMemoryCameraService : ICameraService
{
    private readonly List<InMemoryCameraSession> _sessions = [];
    private readonly CameraDeviceInfo[] _devices;

    /// <summary>Creates an <see cref="InMemoryCameraService"/> with default virtual front &amp; back cameras.</summary>
    public InMemoryCameraService(
        CameraDeviceInfo[]? devices = null,
        bool supportNativeUnderlay = true)
    {
        _devices = devices ??
        [
            new CameraDeviceInfo("back-0", "Virtual Back Camera", CameraFacing.Back, HasTorch: true),
            new CameraDeviceInfo("front-0", "Virtual Front Camera", CameraFacing.Front, HasTorch: false),
        ];
        SupportNativeUnderlay = supportNativeUnderlay;
    }

    /// <summary>When <c>false</c>, sessions requesting <see cref="CameraPreviewMode.NativeUnderlay"/> gracefully degrade to <see cref="CameraPreviewMode.GpuViewport"/>.</summary>
    public bool SupportNativeUnderlay { get; set; }

    /// <summary>When <c>true</c>, <see cref="InMemoryCameraSession.StartAsync"/> transitions to <see cref="CameraState.PermissionDenied"/>.</summary>
    public bool DenyPermission { get; set; }

    /// <summary>All sessions created by this service (newest last).</summary>
    public IReadOnlyList<InMemoryCameraSession> Sessions => _sessions;

    /// <summary>Most recently created session, or <c>null</c>.</summary>
    public InMemoryCameraSession? LatestSession => _sessions.Count > 0 ? _sessions[^1] : null;

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public IReadOnlyList<CameraDeviceInfo> GetAvailableDevices() => _devices;

    /// <inheritdoc />
    public ICameraSession CreateSession(CameraOptions options, IExternalTextureHost? externalTextures = null)
    {
        bool useUnderlay = options.PreviewMode == CameraPreviewMode.NativeUnderlay && SupportNativeUnderlay;
        var session = new InMemoryCameraSession(this, options, externalTextures, useUnderlay);
        _sessions.Add(session);
        return session;
    }
}

/// <summary>Deterministic test session created by <see cref="InMemoryCameraService"/>.</summary>
public sealed partial class InMemoryCameraSession : ICameraSession
{
    private readonly InMemoryCameraService _owner;
    private readonly IExternalTextureHost? _externalTextures;
    private readonly ExternalTextureId _textureId;
    private readonly IGpuViewport? _viewport;
    private readonly InMemoryCameraUnderlaySurface? _underlay;
    private bool _disposed;

    internal InMemoryCameraSession(
        InMemoryCameraService owner,
        CameraOptions options,
        IExternalTextureHost? externalTextures,
        bool useUnderlay)
    {
        _owner = owner;
        Options = options;
        _externalTextures = externalTextures;
        ActivePreviewMode = useUnderlay ? CameraPreviewMode.NativeUnderlay : CameraPreviewMode.GpuViewport;
        FrameOrientation = CameraFrameOrientation.Upright;
        TorchEnabled = options.EnableTorch;
        _activeDeviceId = ResolveInitialDevice(owner, options);

        if (useUnderlay)
        {
            _underlay = new InMemoryCameraUnderlaySurface();
        }
        else if (externalTextures is not null)
        {
            _textureId = externalTextures.RegisterTexture(
                new GpuViewportOptions(flags: GpuViewportFlags.PremultipliedAlpha | GpuViewportFlags.ExternalBacking));
            _ = externalTextures.TryGetViewport(_textureId, out _viewport);
        }
    }

    /// <summary>Options supplied when this session was created.</summary>
    public CameraOptions Options { get; }

    /// <summary>Current torch state.</summary>
    public bool TorchEnabled { get; private set; }

    /// <summary>Number of <see cref="StartAsync"/> calls executed.</summary>
    public int StartCount { get; private set; }

    /// <summary>Number of <see cref="StopAsync"/> calls executed.</summary>
    public int StopCount { get; private set; }

    /// <summary>True when <see cref="Dispose"/> has been called.</summary>
    public bool IsDisposed => _disposed;

    /// <summary>Underlying test underlay surface when running in <see cref="CameraPreviewMode.NativeUnderlay"/> mode.</summary>
    public InMemoryCameraUnderlaySurface? TestUnderlay => _underlay;

    /// <inheritdoc />
    public CameraState State { get; private set; } = CameraState.Idle;

    /// <inheritdoc />
    public CameraPreviewMode ActivePreviewMode { get; }

    /// <inheritdoc />
    public CameraFrameOrientation FrameOrientation { get; set; }

    /// <inheritdoc />
    public IGpuViewport? PreviewViewport => _viewport;

    /// <inheritdoc />
    public INativeHostSurface? UnderlaySurface => _underlay;

    /// <inheritdoc />
    public event Action<CameraState>? StateChanged;

    /// <inheritdoc />
    public event Action<BarcodeDetection>? BarcodeDetected;

    /// <inheritdoc />
    public ValueTask StartAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_disposed)
        {
            return ValueTask.CompletedTask;
        }

        StartCount++;
        TransitionTo(_owner.DenyPermission ? CameraState.PermissionDenied : CameraState.Running);
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask StopAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_disposed)
        {
            return ValueTask.CompletedTask;
        }

        StopCount++;
        InterruptRecording();
        if (State == CameraState.Running || State == CameraState.Starting)
        {
            TransitionTo(CameraState.Paused);
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public bool TrySetTorch(bool enabled)
    {
        if (_disposed || Options.Facing == CameraFacing.Front)
        {
            return false;
        }

        TorchEnabled = enabled;
        return true;
    }

    /// <summary>Publishes a synthetic premultiplied <c>RGBA8</c> frame into this session's <see cref="IExternalTextureHost"/> slot (0 B GC).</summary>
    public bool PushTestRgba8Frame(ReadOnlySpan<byte> rgba8, uint width, uint height, uint strideBytes = 0)
    {
        if (_disposed || _externalTextures is null || !_textureId.IsValid)
        {
            return false;
        }

        uint stride = strideBytes == 0 ? width * 4u : strideBytes;
        return _externalTextures.PublishRgba8(_textureId, rgba8, width, height, stride, GpuViewportFlags.PremultipliedAlpha);
    }

    /// <summary>Emits a synthetic barcode detection if <paramref name="format"/> is enabled on <see cref="Options"/>.</summary>
    public bool EmitBarcode(string rawValue, BarcodeFormat format = BarcodeFormat.QrCode, long timestampUnixMs = 0)
    {
        if (_disposed || State != CameraState.Running || (Options.BarcodeFormats & format) == 0)
        {
            return false;
        }

        BarcodeDetected?.Invoke(new BarcodeDetection(rawValue, format, timestampUnixMs));
        return true;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        InterruptRecording();
        _disposed = true;
        if (State == CameraState.Running)
        {
            TransitionTo(CameraState.Idle);
        }

        if (_externalTextures is not null && _textureId.IsValid)
        {
            _ = _externalTextures.UnregisterTexture(_textureId);
        }
    }

    private void TransitionTo(CameraState next)
    {
        if (State == next)
        {
            return;
        }

        State = next;
        StateChanged?.Invoke(next);
    }
}

/// <summary>Lightweight <see cref="INativeHostSurface"/> spy used by <see cref="InMemoryCameraSession"/>.</summary>
public sealed class InMemoryCameraUnderlaySurface : INativeHostSurface
{
    /// <summary>True while attached to a platform or test <c>&lt;NativeHost&gt;</c> backend.</summary>
    public bool IsAttached { get; private set; }

    /// <summary>Latest placement rectangle pushed by <c>NativeHostManager</c>.</summary>
    public NativeHostPlacement LastPlacement { get; private set; }

    /// <inheritdoc />
    public void OnAttached(nint parentContainerHandle) => IsAttached = true;

    /// <inheritdoc />
    public void OnPlacementUpdated(in NativeHostPlacement placement) => LastPlacement = placement;

    /// <inheritdoc />
    public void OnDetached() => IsAttached = false;
}

/// <summary>Allocation-free unsupported fallback singleton for platforms without a camera adapter.</summary>
public sealed class UnsupportedCameraService : ICameraService
{
    /// <summary>Shared singleton instance.</summary>
    public static readonly UnsupportedCameraService Instance = new();

    private UnsupportedCameraService()
    {
    }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public IReadOnlyList<CameraDeviceInfo> GetAvailableDevices() => Array.Empty<CameraDeviceInfo>();

    /// <inheritdoc />
    public ICameraSession CreateSession(CameraOptions options, IExternalTextureHost? externalTextures = null) =>
        new UnsupportedCameraSession(options);

    private sealed class UnsupportedCameraSession(CameraOptions options) : ICameraSession
    {
        public CameraState State => CameraState.Unavailable;
        public CameraPreviewMode ActivePreviewMode => options.PreviewMode;
        public CameraFrameOrientation FrameOrientation => CameraFrameOrientation.Upright;
        public IGpuViewport? PreviewViewport => null;
        public INativeHostSurface? UnderlaySurface => null;
        public event Action<CameraState>? StateChanged { add { } remove { } }
        public event Action<BarcodeDetection>? BarcodeDetected { add { } remove { } }
        public ValueTask StartAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask StopAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public bool TrySetTorch(bool enabled) => false;
        public void Dispose() { }
    }
}
