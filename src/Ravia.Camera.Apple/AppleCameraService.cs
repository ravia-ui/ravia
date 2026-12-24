using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Bridge;

namespace Ravia.Camera.Apple;

/// <summary>
/// Apple (macOS &amp; iOS) federated <see cref="ICameraService"/> bridging Swift <c>AVCaptureSession</c>,
/// zero-copy <c>IOSurfaceRef</c> frames, <c>VNDetectBarcodesRequest</c>, and optional
/// <c>AVCaptureVideoPreviewLayer</c> underlays via <c>RaviaCameraApple.xcframework</c>.
/// </summary>
[ExcludeFromCodeCoverage]
public sealed partial class AppleCameraService : ICameraService
{
    private static readonly CameraDeviceInfo[] DefaultDevices =
    [
        new CameraDeviceInfo("apple-back", "Apple Back Camera", CameraFacing.Back, HasTorch: true),
        new CameraDeviceInfo("apple-front", "Apple Front Camera", CameraFacing.Front, HasTorch: false),
    ];

    /// <summary>Initializes <see cref="AppleCameraService"/> and registers the native framework resolver.</summary>
    public AppleCameraService()
    {
        AppleCameraNativeMethods.EnsureResolverRegistered();
    }

    /// <inheritdoc />
    public bool IsSupported => OperatingSystem.IsMacOS() || OperatingSystem.IsIOS();

    /// <inheritdoc />
    /// <remarks>
    /// Enumerates logical <c>AVCaptureDevice.DiscoverySession</c> devices (works before camera permission). Falls back
    /// to two placeholder devices when the native framework is not deployed.
    /// </remarks>
    public IReadOnlyList<CameraDeviceInfo> GetAvailableDevices()
    {
        if (!IsSupported)
        {
            return Array.Empty<CameraDeviceInfo>();
        }

        try
        {
            return AppleCameraNativeMethods.ReadDeviceTable();
        }
        catch (DllNotFoundException)
        {
            return DefaultDevices;
        }
        catch (EntryPointNotFoundException)
        {
            return DefaultDevices;
        }
    }

    /// <inheritdoc />
    public ICameraSession CreateSession(CameraOptions options, IExternalTextureHost? externalTextures = null) =>
        new AppleCameraSession(options, externalTextures);
}

[ExcludeFromCodeCoverage]
internal sealed unsafe partial class AppleCameraSession : ICameraSession
{
    private readonly CameraOptions _options;
    private readonly IExternalTextureHost? _externalTextures;
    private readonly ExternalTextureId _textureId;
    private readonly IGpuViewport? _viewport;
    private readonly ApplePreviewLayerSurface? _underlay;
    private GCHandle _selfHandle;
    private ulong _nativeHandle;
    private int _disposed;

    public AppleCameraSession(CameraOptions options, IExternalTextureHost? externalTextures)
    {
        _options = options;
        _externalTextures = externalTextures;
        ActivePreviewMode = options.PreviewMode;
        FrameOrientation = CameraFrameOrientation.Upright;

        if (options.PreviewMode == CameraPreviewMode.GpuViewport && externalTextures is not null)
        {
            _textureId = externalTextures.RegisterTexture(
                new GpuViewportOptions(flags: GpuViewportFlags.PremultipliedAlpha | GpuViewportFlags.ExternalBacking));
            _ = externalTextures.TryGetViewport(_textureId, out _viewport);
        }
        else if (options.PreviewMode == CameraPreviewMode.NativeUnderlay)
        {
            _underlay = new ApplePreviewLayerSurface();
        }
    }

    public CameraState State { get; private set; } = CameraState.Idle;
    public CameraPreviewMode ActivePreviewMode { get; }
    public CameraFrameOrientation FrameOrientation { get; private set; }
    public IGpuViewport? PreviewViewport => _viewport;
    public INativeHostSurface? UnderlaySurface => _underlay;

    public event Action<CameraState>? StateChanged;
    public event Action<BarcodeDetection>? BarcodeDetected;

    public ValueTask StartAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Volatile.Read(ref _disposed) != 0)
        {
            return ValueTask.CompletedTask;
        }

        try
        {
            EnsureNativeCreated();
            if (_nativeHandle == 0)
            {
                TransitionTo(CameraState.Unavailable);
                return ValueTask.CompletedTask;
            }

            TransitionTo(CameraState.Starting);
            int status = AppleCameraNativeMethods.Start(_nativeHandle);
            if (status == 0)
            {
                if (_underlay is not null)
                {
                    _underlay.SetLayerHandle(AppleCameraNativeMethods.GetPreviewLayer(_nativeHandle));
                }

                RefreshNativeCapabilities();
                TransitionTo(CameraState.Running);
            }
            else if (status == 2)
            {
                TransitionTo(CameraState.PermissionDenied);
            }
            else
            {
                TransitionTo(CameraState.Faulted);
            }
        }
        catch (DllNotFoundException)
        {
            TransitionTo(CameraState.Unavailable);
        }
        catch (EntryPointNotFoundException)
        {
            TransitionTo(CameraState.Unavailable);
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask StopAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Volatile.Read(ref _disposed) != 0 || _nativeHandle == 0)
        {
            return ValueTask.CompletedTask;
        }

        _ = AppleCameraNativeMethods.Stop(_nativeHandle);
        TransitionTo(CameraState.Paused);
        return ValueTask.CompletedTask;
    }

    public bool TrySetTorch(bool enabled) =>
        Volatile.Read(ref _disposed) == 0 &&
        _nativeHandle != 0 &&
        AppleCameraNativeMethods.SetTorch(_nativeHandle, enabled);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        ulong handle = _nativeHandle;
        _nativeHandle = 0;
        if (handle != 0)
        {
            // Synchronously stops AVCaptureSession and drains capture/Vision dispatch queues
            // before freeing `_selfHandle` (zero callback UAF).
            AppleCameraNativeMethods.Destroy(handle);
        }

        CompletePendingCapturesOnDispose();

        if (_selfHandle.IsAllocated)
        {
            _selfHandle.Free();
        }

        if (_externalTextures is not null && _textureId.IsValid)
        {
            _ = _externalTextures.UnregisterTexture(_textureId);
        }
    }

    private void EnsureNativeCreated()
    {
        if (_nativeHandle != 0)
        {
            return;
        }

        if (!_selfHandle.IsAllocated)
        {
            _selfHandle = GCHandle.Alloc(this, GCHandleType.Normal);
        }

        nint frameCb = (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, uint, int, void>)&OnNativeFrame;
        nint barcodeCb = (nint)(delegate* unmanaged[Cdecl]<nint, byte*, nuint, uint, long, void>)&OnNativeBarcode;
        nint stateCb = (nint)(delegate* unmanaged[Cdecl]<nint, uint, void>)&OnNativeState;
        try
        {
            _nativeHandle = CreateNativeSession(frameCb, barcodeCb, stateCb, GCHandle.ToIntPtr(_selfHandle));
        }
        catch
        {
            if (_selfHandle.IsAllocated)
            {
                _selfHandle.Free();
            }

            throw;
        }

        if (_nativeHandle == 0 && _selfHandle.IsAllocated)
        {
            _selfHandle.Free();
        }
    }

    private void HandleNativeFrame(nint ioSurfaceRef, uint width, uint height, int orientationDegrees)
    {
        FrameOrientation = AppleCameraNativeMethods.MapOrientation(orientationDegrees);
        nint releaseCb = (nint)(delegate* unmanaged[Cdecl]<nint, void>)&AppleCameraNativeMethods.ReleaseRetainedIoSurfaceCallback;
        if (_externalTextures is null || !_textureId.IsValid)
        {
            AppleCameraNativeMethods.ReleaseIoSurface(ioSurfaceRef);
            return;
        }

        _ = _externalTextures.PublishAppleIoSurface(
            _textureId,
            ioSurfaceRef,
            width,
            height,
            GpuViewportFlags.PremultipliedAlpha,
            releaseCb,
            ioSurfaceRef);
    }

    private void HandleNativeBarcode(byte* utf8Ptr, nuint utf8Len, uint formatMask, long timestampUnixMs)
    {
        if (utf8Ptr == null || utf8Len == 0 || utf8Len > 16384)
        {
            return;
        }

        BarcodeDetection detection = AppleCameraNativeMethods.DecodeBarcodePayload(
            new ReadOnlySpan<byte>(utf8Ptr, (int)utf8Len),
            formatMask,
            timestampUnixMs);
        BarcodeDetected?.Invoke(detection);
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

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnNativeFrame(nint userData, nint ioSurfaceRef, uint width, uint height, int orientationDegrees)
    {
        if (ioSurfaceRef == 0)
        {
            return;
        }

        bool dispatched = false;
        try
        {
            if (userData != 0 && GCHandle.FromIntPtr(userData).Target is AppleCameraSession session)
            {
                dispatched = true;
                session.HandleNativeFrame(ioSurfaceRef, width, height, orientationDegrees);
            }
        }
        catch
        {
            // Never unwind managed exceptions across the C ABI boundary.
        }
        finally
        {
            if (!dispatched)
            {
                AppleCameraNativeMethods.ReleaseIoSurface(ioSurfaceRef);
            }
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnNativeBarcode(nint userData, byte* utf8Ptr, nuint utf8Len, uint formatMask, long timestampUnixMs)
    {
        try
        {
            if (userData != 0 && GCHandle.FromIntPtr(userData).Target is AppleCameraSession session)
            {
                session.HandleNativeBarcode(utf8Ptr, utf8Len, formatMask, timestampUnixMs);
            }
        }
        catch
        {
            // Never unwind managed exceptions across the C ABI boundary.
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnNativeState(nint userData, uint stateCode)
    {
        try
        {
            if (userData != 0 && GCHandle.FromIntPtr(userData).Target is AppleCameraSession session)
            {
                session.TransitionTo((CameraState)stateCode);
            }
        }
        catch
        {
            // Never unwind managed exceptions across the C ABI boundary.
        }
    }

    private sealed class ApplePreviewLayerSurface : INativeHostSurface
    {
        private nint _layerHandle;

        public nint NativeLayerHandle => Volatile.Read(ref _layerHandle);

        public void SetLayerHandle(nint handle) => Volatile.Write(ref _layerHandle, handle);
    }
}

/// <summary>
/// Public parameterless-constructible <see cref="IRaviaPlugin"/> entrypoint for the
/// <c>Ravia.Camera.Apple</c> adapter (matching <c>ravia/ravia.plugin.json</c> <c>entryPoint</c>).
/// </summary>
[ExcludeFromCodeCoverage]
public sealed class AppleCameraPlugin : IRaviaPlugin
{
    /// <summary>Initializes a new <see cref="AppleCameraPlugin"/> instance.</summary>
    public AppleCameraPlugin()
    {
    }

    /// <inheritdoc />
    public void Register(RaviaPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Bridge.RegisterOrUpdateDefault<ICameraService>(static () => new AppleCameraService(), ownsLifetime: false);
    }
}

/// <summary>Fluent <see cref="RaviaAppBuilder"/> extension registering <see cref="AppleCameraService"/>.</summary>
public static class AppleCameraPluginExtensions
{
    /// <summary>Registers the Apple Swift <c>.xcframework</c> camera adapter on <paramref name="builder"/>.</summary>
    public static RaviaAppBuilder UseAppleCamera(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UsePlugin(new AppleCameraPlugin());
    }

    /// <summary>
    /// Registers <see cref="AppleCameraService"/> directly on a host-composed bridge (<c>BridgeFactory</c> heads), as a
    /// lazy factory so the framework loads on the first <c>&lt;CameraView&gt;</c>.
    /// </summary>
    public static RaviaBridgeServices RegisterAppleCamera(this RaviaBridgeServices bridge)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        bridge.RegisterOrUpdateDefault<ICameraService>(static () => new AppleCameraService(), ownsLifetime: false);
        return bridge;
    }
}
