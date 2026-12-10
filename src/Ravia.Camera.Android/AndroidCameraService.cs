using System.Diagnostics.CodeAnalysis;
using Android;
using Android.Content.PM;
using Android.OS;
using Android.Runtime;
using Android.Views;
using Ravia.Host.Android;

namespace Ravia.Camera.Android;

/// <summary>
/// Bare-<c>Activity</c> Android SDK <c>Camera2</c> federated <see cref="ICameraService"/>
/// wired to <see cref="IAndroidHostHooks"/> (permissions &amp; lifecycle),
/// <see cref="AndroidExternalTextureSurface"/> (<c>&lt;GpuViewport&gt;</c> default), optional
/// <see cref="IAndroidNativeHostSurface"/> (<c>SurfaceView</c> underlay), and the Kotlin
/// <c>@JvmStatic</c> <c>RaviaCameraFacade</c> <c>.aar</c> (zero <c>CameraX</c>, zero <c>AndroidX</c>).
/// </summary>
[ExcludeFromCodeCoverage]
public sealed class AndroidCameraService : ICameraService
{
    private static readonly CameraDeviceInfo[] DefaultDevices =
    [
        new CameraDeviceInfo("android-back", "Android Back Camera", CameraFacing.Back, HasTorch: true),
        new CameraDeviceInfo("android-front", "Android Front Camera", CameraFacing.Front, HasTorch: false),
    ];

    private readonly IAndroidHostHooks? _hostHooks;
    private readonly bool _allowNativeUnderlay;

    /// <summary>Creates an <see cref="AndroidCameraService"/> bound to <paramref name="hostHooks"/>.</summary>
    public AndroidCameraService(IAndroidHostHooks? hostHooks = null, bool allowNativeUnderlay = false)
    {
        _hostHooks = hostHooks;
        _allowNativeUnderlay = allowNativeUnderlay;
    }

    /// <inheritdoc />
    public bool IsSupported => _hostHooks?.CurrentActivity is not null;

    /// <inheritdoc />
    public IReadOnlyList<CameraDeviceInfo> GetAvailableDevices() =>
        IsSupported ? DefaultDevices : Array.Empty<CameraDeviceInfo>();

    /// <inheritdoc />
    public ICameraSession CreateSession(CameraOptions options, IExternalTextureHost? externalTextures = null) =>
        new AndroidCameraSession(_hostHooks, options, externalTextures, _allowNativeUnderlay);
}

[ExcludeFromCodeCoverage]
internal sealed class AndroidCameraSession : ICameraSession, IAndroidLifecycleObserver
{
    private const string FacadeClassName = "dev/raviaui/camera/RaviaCameraFacade";
    private const int MsgConfigured = 1;
    private const int MsgDisconnected = 2;
    private const int MsgError = 3;
    private const int MsgBarcode = 4;

    private readonly IAndroidHostHooks? _hostHooks;
    private readonly CameraOptions _options;
    private readonly AndroidExternalTextureSurface? _textureSurface;
    private readonly CameraSurfaceViewUnderlay? _underlay;
    private readonly IGpuViewport? _viewport;
    private readonly CameraStateCallback _nativeCallback;
    private readonly object _sessionLock = new();
    private IDisposable? _lifecycleSub;
    private long _nativeSessionId;
    private bool _wasRunningBeforePause;
    private int _disposed;

    public AndroidCameraSession(
        IAndroidHostHooks? hostHooks,
        CameraOptions options,
        IExternalTextureHost? externalTextures,
        bool allowNativeUnderlay = false)
    {
        _hostHooks = hostHooks;
        _options = options;
        _nativeCallback = new CameraStateCallback(this);
        FrameOrientation = CameraFrameOrientation.Upright;

        Activity? activity = hostHooks?.CurrentActivity;
        bool useUnderlay = allowNativeUnderlay &&
            options.PreviewMode == CameraPreviewMode.NativeUnderlay &&
            activity is not null;
        if (useUnderlay)
        {
            ActivePreviewMode = CameraPreviewMode.NativeUnderlay;
            _underlay = new CameraSurfaceViewUnderlay(activity!, OnUnderlaySurfaceReady, OnUnderlaySurfaceDestroyed);
        }
        else
        {
            ActivePreviewMode = CameraPreviewMode.GpuViewport;
            if (externalTextures is not null)
            {
                _textureSurface = AndroidExternalTextureSurface.Create(
                    externalTextures,
                    options.TargetWidth > 0 ? options.TargetWidth : 1280u,
                    options.TargetHeight > 0 ? options.TargetHeight : 720u,
                    maxImages: 4);
                _ = _textureSurface.TryGetViewport(out _viewport);
            }
        }

        _lifecycleSub = hostHooks?.RegisterLifecycleObserver(this);
    }

    public CameraState State { get; private set; } = CameraState.Idle;
    public CameraPreviewMode ActivePreviewMode { get; }
    public CameraFrameOrientation FrameOrientation { get; private set; }
    public IGpuViewport? PreviewViewport => _viewport;
    public INativeHostSurface? UnderlaySurface => _underlay;

    public event Action<CameraState>? StateChanged;
    public event Action<BarcodeDetection>? BarcodeDetected;

    public async ValueTask StartAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        Activity? activity = _hostHooks?.CurrentActivity;
        if (_hostHooks is null || activity is null)
        {
            TransitionTo(CameraState.Unavailable);
            return;
        }

        TransitionTo(CameraState.Starting);
        if (activity.CheckSelfPermission(Manifest.Permission.Camera) != Permission.Granted)
        {
            AndroidPermissionResult perm = await _hostHooks
                .RequestPermissionsAsync([Manifest.Permission.Camera], cancellationToken)
                .ConfigureAwait(false);
            if (!perm.AllGranted)
            {
                TransitionTo(CameraState.PermissionDenied);
                return;
            }
        }

        Surface? targetSurface = _textureSurface?.InputSurface ?? _underlay?.ActiveSurface;
        if (targetSurface is null)
        {
            TransitionTo(_underlay is not null ? CameraState.Starting : CameraState.Unavailable);
            return;
        }

        StartNativeCamera2(activity, targetSurface);
    }

    public ValueTask StopAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StopNativeCamera2();
        if (State == CameraState.Running || State == CameraState.Starting)
        {
            TransitionTo(CameraState.Paused);
        }

        return ValueTask.CompletedTask;
    }

    public bool TrySetTorch(bool enabled)
    {
        if (Volatile.Read(ref _disposed) != 0 || _nativeSessionId == 0)
        {
            return false;
        }

        global::Java.Interop.JniObjectReference cls = TryFindClass(FacadeClassName);
        if (!cls.IsValid)
        {
            return false;
        }

        try
        {
            nint method = JNIEnv.GetStaticMethodID(cls.Handle, "setTorch", "(JZ)Z");
            return method != 0 &&
                JNIEnv.CallStaticBooleanMethod(cls.Handle, method, new JValue(_nativeSessionId), new JValue(enabled));
        }
        finally
        {
            global::Java.Interop.JniObjectReference.Dispose(ref cls);
        }
    }

    public void OnPause(Activity activity)
    {
        _wasRunningBeforePause = State == CameraState.Running || State == CameraState.Starting;
        if (_wasRunningBeforePause)
        {
            StopNativeCamera2();
            TransitionTo(CameraState.Paused);
        }
    }

    public void OnResume(Activity activity)
    {
        if (_wasRunningBeforePause && Volatile.Read(ref _disposed) == 0)
        {
            _wasRunningBeforePause = false;
            Surface? targetSurface = _textureSurface?.InputSurface ?? _underlay?.ActiveSurface;
            if (targetSurface is not null)
            {
                TransitionTo(CameraState.Starting);
                StartNativeCamera2(activity, targetSurface);
            }
            else if (_underlay is not null)
            {
                // SurfaceView underlay is still recreating; OnUnderlaySurfaceReady will start Camera2.
                TransitionTo(CameraState.Starting);
            }
        }
    }

    public void OnDestroy(Activity activity) => Dispose();

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        StopNativeCamera2();
        _lifecycleSub?.Dispose();
        _lifecycleSub = null;
        _textureSurface?.Dispose();
        _underlay?.Dispose();
        _nativeCallback.Dispose();
    }

    internal void NotifyBarcode(string rawValue, uint formatMask, long timestampUnixMs)
    {
        if (Volatile.Read(ref _disposed) == 0 && !string.IsNullOrEmpty(rawValue))
        {
            BarcodeDetected?.Invoke(new BarcodeDetection(rawValue, (BarcodeFormat)formatMask, timestampUnixMs));
        }
    }

    private void OnUnderlaySurfaceReady(Surface surface)
    {
        if (Volatile.Read(ref _disposed) == 0 &&
            State == CameraState.Starting &&
            _hostHooks?.CurrentActivity is Activity activity)
        {
            StartNativeCamera2(activity, surface);
        }
    }

    private void OnUnderlaySurfaceDestroyed()
    {
        bool wasActive = State == CameraState.Running || State == CameraState.Starting;
        StopNativeCamera2();
        if (wasActive && Volatile.Read(ref _disposed) == 0)
        {
            // Move back to Starting so OnUnderlaySurfaceReady restarts preview when SurfaceView recreates.
            TransitionTo(CameraState.Starting);
        }
    }

    private void StartNativeCamera2(Activity activity, Surface targetSurface)
    {
        global::Java.Interop.JniObjectReference cls = TryFindClass(FacadeClassName);
        if (!cls.IsValid)
        {
            TransitionTo(CameraState.Unavailable);
            return;
        }

        CameraState? immediateFailure = null;
        try
        {
            nint method = JNIEnv.GetStaticMethodID(
                cls.Handle,
                "startSession",
                "(Landroid/content/Context;Landroid/view/Surface;IIIILandroid/os/Handler$Callback;)J");
            if (method == 0)
            {
                immediateFailure = CameraState.Unavailable;
            }
            else
            {
                // Hold _sessionLock across startSession + _nativeSessionId publication so fast
                // background Camera2 callbacks cannot race ahead of _nativeSessionId storage.
                lock (_sessionLock)
                {
                    if (Volatile.Read(ref _disposed) != 0)
                    {
                        return;
                    }

                    long sessionId = JNIEnv.CallStaticLongMethod(
                        cls.Handle,
                        method,
                        new JValue(activity),
                        new JValue(targetSurface),
                        new JValue((int)_options.Facing),
                        new JValue((int)_options.BarcodeFormats),
                        new JValue((int)_options.TargetWidth),
                        new JValue((int)_options.TargetHeight),
                        new JValue(_nativeCallback));
                    if (sessionId <= 0)
                    {
                        immediateFailure = CameraState.Faulted;
                    }
                    else
                    {
                        // Remain in CameraState.Starting until Camera2 invokes onConfigured +
                        // setRepeatingRequest (MSG_CONFIGURED), or transition to Faulted/Unavailable on error.
                        _nativeSessionId = sessionId;
                    }
                }
            }
        }
        finally
        {
            global::Java.Interop.JniObjectReference.Dispose(ref cls);
        }

        if (immediateFailure is CameraState failureState)
        {
            TransitionTo(failureState);
        }
    }

    private bool HandleNativeCallbackMessage(Message msg)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return true;
        }

        CameraState? nextState = null;
        string? barcodeRaw = null;
        uint barcodeFormatMask = 0;

        lock (_sessionLock)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return true;
            }

            long activeSession = _nativeSessionId;
            switch (msg.What)
            {
                case MsgConfigured:
                    if (MatchesActiveSession(msg.Obj, activeSession))
                    {
                        FrameOrientation = MapSensorOrientation(msg.Arg1);
                        nextState = CameraState.Running;
                    }

                    break;

                case MsgDisconnected:
                    if (MatchesActiveSession(msg.Obj, activeSession))
                    {
                        _nativeSessionId = 0;
                        nextState = CameraState.Unavailable;
                    }

                    break;

                case MsgError:
                    if (MatchesActiveSession(msg.Obj, activeSession))
                    {
                        _nativeSessionId = 0;
                        nextState = CameraState.Faulted;
                    }

                    break;

                case MsgBarcode:
                    if (activeSession != 0 &&
                        msg.Arg2 == unchecked((int)activeSession) &&
                        msg.Obj is not null)
                    {
                        string? raw = msg.Obj.ToString();
                        if (!string.IsNullOrEmpty(raw))
                        {
                            barcodeRaw = raw;
                            barcodeFormatMask = (uint)msg.Arg1;
                        }
                    }

                    break;

                default:
                    return false;
            }
        }

        if (nextState is CameraState state)
        {
            TransitionTo(state);
        }

        if (barcodeRaw is not null)
        {
            NotifyBarcode(barcodeRaw, barcodeFormatMask, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        }

        return true;
    }

    private static bool MatchesActiveSession(Java.Lang.Object? sessionObj, long activeSession)
    {
        if (activeSession == 0)
        {
            return false;
        }

        if (sessionObj is Java.Lang.Long javaLong)
        {
            return javaLong.LongValue() == activeSession;
        }

        return true;
    }

    private static CameraFrameOrientation MapSensorOrientation(int degrees) => (((degrees % 360) + 360) % 360) switch
    {
        90 => CameraFrameOrientation.Rotate90,
        180 => CameraFrameOrientation.Rotate180,
        270 => CameraFrameOrientation.Rotate270,
        _ => CameraFrameOrientation.Upright,
    };

    private sealed class CameraStateCallback(AndroidCameraSession owner)
        : Java.Lang.Object, Handler.ICallback
    {
        public bool HandleMessage(Message msg) => owner.HandleNativeCallbackMessage(msg);
    }

    private void StopNativeCamera2()
    {
        long id;
        lock (_sessionLock)
        {
            id = _nativeSessionId;
            _nativeSessionId = 0;
        }

        if (id == 0)
        {
            return;
        }

        global::Java.Interop.JniObjectReference cls = TryFindClass(FacadeClassName);
        if (!cls.IsValid)
        {
            return;
        }

        try
        {
            nint method = JNIEnv.GetStaticMethodID(cls.Handle, "stopSession", "(J)V");
            if (method != 0)
            {
                JNIEnv.CallStaticVoidMethod(cls.Handle, method, new JValue(id));
            }
        }
        finally
        {
            global::Java.Interop.JniObjectReference.Dispose(ref cls);
        }
    }

    private static global::Java.Interop.JniObjectReference TryFindClass(string className)
    {
        try
        {
            return global::Java.Interop.JniEnvironment.Types.FindClass(className);
        }
        catch (Java.Lang.Throwable)
        {
            return default;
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

    private sealed class CameraSurfaceViewUnderlay : Java.Lang.Object, IAndroidNativeHostSurface, ISurfaceHolderCallback, IDisposable
    {
        private readonly SurfaceView _surfaceView;
        private readonly Action<Surface> _onReady;
        private readonly Action _onDestroyed;
        private Surface? _activeSurface;

        public CameraSurfaceViewUnderlay(Activity activity, Action<Surface> onReady, Action onDestroyed)
        {
            _onReady = onReady;
            _onDestroyed = onDestroyed;
            _surfaceView = new SurfaceView(activity);
            _surfaceView.Holder?.AddCallback(this);
        }

        public View? NativeView => _surfaceView;
        public Surface? ActiveSurface => _activeSurface;

        public void SurfaceCreated(ISurfaceHolder holder)
        {
            _activeSurface = holder.Surface;
            if (_activeSurface is not null)
            {
                _onReady(_activeSurface);
            }
        }

        public void SurfaceChanged(ISurfaceHolder holder, global::Android.Graphics.Format format, int width, int height)
        {
            _activeSurface = holder.Surface;
        }

        public void SurfaceDestroyed(ISurfaceHolder holder)
        {
            _activeSurface = null;
            _onDestroyed();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _surfaceView.Holder?.RemoveCallback(this);
                _surfaceView.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}

/// <summary>Fluent <see cref="RaviaAppBuilder"/> extension registering <see cref="AndroidCameraService"/>.</summary>
public static class AndroidCameraPluginExtensions
{
    /// <summary>Registers the bare-Activity Android SDK <c>Camera2</c> adapter wired to <see cref="IAndroidHostHooks"/>.</summary>
    public static RaviaAppBuilder UseAndroidCamera(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UsePlugin(new AndroidCameraPlugin());
    }

    private sealed class AndroidCameraPlugin : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context)
        {
            _ = context.HostContext.TryGetHostExtension<IAndroidHostHooks>(out IAndroidHostHooks? hooks);
            bool allowNativeUnderlay = context.Configuration.EnableNativeHostUnderlay ||
                context.NativeHostBackend is not null;
            context.Bridge.RegisterOrUpdateDefault<ICameraService>(
                new AndroidCameraService(hooks, allowNativeUnderlay),
                ownsLifetime: false);
        }
    }
}
