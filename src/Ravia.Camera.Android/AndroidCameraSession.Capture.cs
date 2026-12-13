using Android;
using Android.Content.PM;
using Android.OS;
using Android.Runtime;
using Android.Views;
using Ravia.Bridge;
using Ravia.Host.Android;

namespace Ravia.Camera.Android;

public sealed partial class AndroidCameraService
{
    private CameraDeviceInfo[]? _lastDevices;

    internal CameraDeviceInfo[]? LastDevices => Volatile.Read(ref _lastDevices);

    /// <summary>Reads the Kotlin <c>RaviaCameraDevices.listDevices</c> table; <c>null</c> when the <c>.aar</c> is missing.</summary>
    private static CameraDeviceInfo[]? ReadDeviceTable(Activity activity)
    {
        global::Java.Interop.JniObjectReference cls;
        try
        {
            cls = global::Java.Interop.JniEnvironment.Types.FindClass(AndroidCameraJni.DevicesClass);
        }
        catch (Java.Lang.Throwable)
        {
            return null;
        }

        try
        {
            nint method = JNIEnv.GetStaticMethodID(cls.Handle, AndroidCameraJni.ListDevices.Name, AndroidCameraJni.ListDevices.Signature);
            if (method == 0)
            {
                return null;
            }

            nint table = JNIEnv.CallStaticObjectMethod(cls.Handle, method, new JValue(activity));
            return CameraDeviceTable.Parse(JNIEnv.GetString(table, JniHandleOwnership.TransferLocalRef));
        }
        catch (Java.Lang.Throwable)
        {
            return null;
        }
        finally
        {
            global::Java.Interop.JniObjectReference.Dispose(ref cls);
        }
    }
}

/// <summary>
/// Camera2 stills (<c>ImageReader(JPEG)</c>), per-recording <c>MediaRecorder</c> (D17), lens switching (D18) and the
/// D26 microphone arbitration for <see cref="AndroidCameraSession"/>. Results arrive as <c>MSG_PHOTO_RESULT</c> /
/// <c>MSG_RECORDING_RESULT</c> rows on the camera <c>HandlerThread</c>.
/// </summary>
internal sealed partial class AndroidCameraSession
{
    private readonly AndroidCameraService? _service;
    private readonly Lock _captureLock = new();
    private TaskCompletionSource<CameraPhotoResult>? _pendingPhoto;
    private TaskCompletionSource<CameraRecordingResult>? _pendingStop;
    private long _captureSessionId;
    private string? _activeDeviceId;
    private bool _recording;
    private bool _micHeld;
    private int _startingRecording;

    public event Action<CameraRecordingResult>? RecordingCompleted;

    public CameraCapabilities Capabilities
    {
        get
        {
            // Camera2 drops the barcode analyzer whenever a capture mode is on (CameraStreamPlan), so
            // BarcodeWithCapture is never reported on Android.
            CameraCapabilities caps = CameraCapabilities.LensSwitching;
            if ((_options.CaptureModes & CameraCaptureModes.Photo) != 0)
            {
                caps |= CameraCapabilities.Photo;
                if (ActiveDeviceHasFlash())
                {
                    caps |= CameraCapabilities.Flash;
                }
            }

            if ((_options.CaptureModes & CameraCaptureModes.Video) != 0)
            {
                caps |= CameraCapabilities.Video | CameraCapabilities.VideoWithAudio;
            }

            return caps;
        }
    }

    public string? ActiveDeviceId => Volatile.Read(ref _activeDeviceId) ?? _options.DeviceId;

    public bool IsRecording => Volatile.Read(ref _recording);

    public ValueTask<CameraPhotoResult> CapturePhotoAsync(CameraPhotoOptions options = default, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if ((Capabilities & CameraCapabilities.Photo) == 0)
        {
            return new(new CameraPhotoResult(CameraCaptureStatus.Unsupported, null, 0, 0, default));
        }

        long sessionId = Volatile.Read(ref _nativeSessionId);
        if (Volatile.Read(ref _disposed) != 0 || sessionId == 0 || State != CameraState.Running)
        {
            return new(new CameraPhotoResult(CameraCaptureStatus.NotRunning, null, 0, 0, default));
        }

        // Android stills are always JPEG (HEIF requests fall back), so a pre-resolved .heic/.heif path (CameraView resolves
        // by the requested format) is rewritten to .jpg; the result reports the path actually written.
        string path = CameraCapturePaths.Resolve(options.OutputPath, null, CameraCapturePaths.PhotoExtension(CameraPhotoFormat.Jpeg));
        if (path.EndsWith(".heic", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".heif", StringComparison.OrdinalIgnoreCase))
        {
            path = Path.ChangeExtension(path, ".jpg");
        }
        var tcs = new TaskCompletionSource<CameraPhotoResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_captureLock)
        {
            if (_pendingPhoto is not null)
            {
                return new(new CameraPhotoResult(CameraCaptureStatus.Busy, null, 0, 0, default));
            }

            _pendingPhoto = tcs;
        }

        int quality = options.Quality > 0f && options.Quality <= 1f ? (int)MathF.Round(options.Quality * 100f) : 90;
        bool accepted = CallCaptureBoolean(
            AndroidCameraJni.CapturePhoto,
            new JValue(sessionId),
            path,
            new JValue(quality),
            new JValue((int)options.Flash));
        if (!accepted)
        {
            lock (_captureLock)
            {
                _pendingPhoto = null;
            }

            return new(new CameraPhotoResult(CameraCaptureStatus.Failed, null, 0, 0, default, "Camera2 rejected the still request."));
        }

        if (cancellationToken.CanBeCanceled)
        {
            _ = cancellationToken.Register(CancelPendingPhoto);
        }

        return new(tcs.Task);
    }

    public async ValueTask<CameraCaptureStatus> StartRecordingAsync(CameraRecordingOptions options, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if ((Capabilities & CameraCapabilities.Video) == 0)
        {
            return CameraCaptureStatus.Unsupported;
        }

        if (Volatile.Read(ref _disposed) != 0 || Volatile.Read(ref _nativeSessionId) == 0 || State != CameraState.Running)
        {
            return CameraCaptureStatus.NotRunning;
        }

        // One start in flight per session: a double-tap must not race two starts across the permission await.
        if (IsRecording || Interlocked.CompareExchange(ref _startingRecording, 1, 0) != 0)
        {
            return CameraCaptureStatus.Busy;
        }

        try
        {
            return await StartRecordingCoreAsync(options, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // Cancelled permission prompt or a JNI failure: release only what this call acquired.
            ReleaseMicrophone();
            throw;
        }
        finally
        {
            Volatile.Write(ref _startingRecording, 0);
        }
    }

    private async ValueTask<CameraCaptureStatus> StartRecordingCoreAsync(CameraRecordingOptions options, CancellationToken cancellationToken)
    {
        // D26: first owner wins; recording without audio never acquires the microphone.
        if (options.IncludeAudio)
        {
            if (!MicrophoneArbiter.Shared.TryAcquire(MicrophoneClient.CameraRecording))
            {
                return CameraCaptureStatus.MicrophoneBusy;
            }

            Volatile.Write(ref _micHeld, true);
            if (!await EnsureRecordAudioPermissionAsync(cancellationToken).ConfigureAwait(false))
            {
                ReleaseMicrophone();
                return CameraCaptureStatus.PermissionDenied;
            }
        }

        long sessionId = Volatile.Read(ref _nativeSessionId);
        if (sessionId == 0 || Volatile.Read(ref _disposed) != 0)
        {
            ReleaseMicrophone();
            return CameraCaptureStatus.NotRunning;
        }

        string path = CameraCapturePaths.Resolve(options.OutputPath, null, CameraCapturePaths.VideoExtension);
        int maxMs = options.MaxDuration > TimeSpan.Zero ? (int)Math.Min(int.MaxValue, options.MaxDuration.TotalMilliseconds) : 0;
        int status = CallStartRecording(sessionId, path, options.IncludeAudio, maxMs, Math.Max(0L, options.MaxFileSizeBytes), (int)options.Quality);
        if (status == 0)
        {
            Volatile.Write(ref _recording, true);
            return CameraCaptureStatus.Succeeded;
        }

        ReleaseMicrophone();
        return CameraCaptureMessages.MapStatus(status);
    }

    public ValueTask<CameraRecordingResult> StopRecordingAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        long sessionId = Volatile.Read(ref _captureSessionId);
        if (!IsRecording || sessionId == 0)
        {
            return new(new CameraRecordingResult(CameraCaptureStatus.NotRunning, null, default, CameraRecordingStopReason.None));
        }

        TaskCompletionSource<CameraRecordingResult> tcs;
        lock (_captureLock)
        {
            tcs = _pendingStop ??= new TaskCompletionSource<CameraRecordingResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        // false = already finishing (limit reached); the result still arrives as MSG_RECORDING_RESULT.
        _ = CallCaptureBoolean(AndroidCameraJni.StopRecording, new JValue(sessionId), null, default, default);
        return new(tcs.Task);
    }

    public ValueTask<bool> SwitchDeviceAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrEmpty(deviceId) || Volatile.Read(ref _disposed) != 0 || IsRecording)
        {
            return new(false);
        }

        long sessionId = Volatile.Read(ref _nativeSessionId);
        if (sessionId == 0)
        {
            // Not streaming: the device is applied by the next startSessionEx.
            Volatile.Write(ref _activeDeviceId, deviceId);
            return new(true);
        }

        bool switched = CallCaptureBoolean(AndroidCameraJni.SwitchCamera, new JValue(sessionId), deviceId, default, default);
        if (switched)
        {
            Volatile.Write(ref _activeDeviceId, deviceId);
        }

        return new(switched);
    }

    private long CallStartSessionEx(nint facadeClass, nint method, Activity activity, Surface targetSurface)
    {
        string? deviceId = ActiveDeviceId;
        nint jDeviceId = deviceId is null ? 0 : JNIEnv.NewString(deviceId);
        try
        {
            return JNIEnv.CallStaticLongMethod(
                facadeClass,
                method,
                new JValue(activity),
                new JValue(targetSurface),
                new JValue(jDeviceId),
                new JValue((int)_options.Facing),
                new JValue((int)_options.BarcodeFormats),
                new JValue((int)_options.TargetWidth),
                new JValue((int)_options.TargetHeight),
                new JValue((int)_options.CaptureModes),
                new JValue(_nativeCallback));
        }
        finally
        {
            if (jDeviceId != 0)
            {
                JNIEnv.DeleteLocalRef(jDeviceId);
            }
        }
    }

    private bool ActiveDeviceHasFlash()
    {
        CameraDeviceInfo[]? devices = _service?.LastDevices;
        string? id = ActiveDeviceId;
        if (devices is null)
        {
            return false;
        }

        foreach (CameraDeviceInfo device in devices)
        {
            if (id is null ? device.Facing == _options.Facing : string.Equals(device.DeviceId, id, StringComparison.Ordinal))
            {
                return device.HasTorch;
            }
        }

        return false;
    }

    private async Task<bool> EnsureRecordAudioPermissionAsync(CancellationToken cancellationToken)
    {
        Activity? activity = _hostHooks?.CurrentActivity;
        if (_hostHooks is null || activity is null)
        {
            return false;
        }

        if (activity.CheckSelfPermission(Manifest.Permission.RecordAudio) == Permission.Granted)
        {
            return true;
        }

        AndroidPermissionResult result = await _hostHooks
            .RequestPermissionsAsync([Manifest.Permission.RecordAudio], cancellationToken)
            .ConfigureAwait(false);
        return result.AllGranted;
    }

    private static bool CallCaptureBoolean(JniMethod target, JValue sessionId, string? text, JValue a, JValue b)
    {
        global::Java.Interop.JniObjectReference cls = TryFindClass(target.ClassName);
        if (!cls.IsValid)
        {
            return false;
        }

        nint jText = text is null ? 0 : JNIEnv.NewString(text);
        try
        {
            nint method = JNIEnv.GetStaticMethodID(cls.Handle, target.Name, target.Signature);
            if (method == 0)
            {
                return false;
            }

            return target.Signature switch
            {
                "(J)Z" => JNIEnv.CallStaticBooleanMethod(cls.Handle, method, sessionId),
                "(JLjava/lang/String;)Z" => JNIEnv.CallStaticBooleanMethod(cls.Handle, method, sessionId, new JValue(jText)),
                _ => JNIEnv.CallStaticBooleanMethod(cls.Handle, method, sessionId, new JValue(jText), a, b),
            };
        }
        catch (Java.Lang.Throwable)
        {
            return false;
        }
        finally
        {
            if (jText != 0)
            {
                JNIEnv.DeleteLocalRef(jText);
            }

            global::Java.Interop.JniObjectReference.Dispose(ref cls);
        }
    }

    private static int CallStartRecording(long sessionId, string path, bool includeAudio, int maxMs, long maxBytes, int quality)
    {
        global::Java.Interop.JniObjectReference cls = TryFindClass(AndroidCameraJni.StartRecording.ClassName);
        if (!cls.IsValid)
        {
            return (int)CameraCaptureStatus.Unsupported;
        }

        nint jPath = JNIEnv.NewString(path);
        try
        {
            nint method = JNIEnv.GetStaticMethodID(cls.Handle, AndroidCameraJni.StartRecording.Name, AndroidCameraJni.StartRecording.Signature);
            return method == 0
                ? (int)CameraCaptureStatus.Unsupported
                : JNIEnv.CallStaticIntMethod(
                    cls.Handle,
                    method,
                    new JValue(sessionId),
                    new JValue(jPath),
                    new JValue(includeAudio),
                    new JValue(maxMs),
                    new JValue(maxBytes),
                    new JValue(quality));
        }
        catch (Java.Lang.Throwable)
        {
            return (int)CameraCaptureStatus.Failed;
        }
        finally
        {
            JNIEnv.DeleteLocalRef(jPath);
            global::Java.Interop.JniObjectReference.Dispose(ref cls);
        }
    }

    private void HandleCaptureMessage(Message msg)
    {
        long sessionId = Volatile.Read(ref _captureSessionId);
        if (sessionId == 0 || msg.Arg2 != unchecked((int)sessionId))
        {
            return;
        }

        string? row = msg.Obj?.ToString();
        if (msg.What == AndroidCameraJni.MsgPhotoResult)
        {
            _ = CameraCaptureMessages.TryParsePhoto(row, out CameraPhotoResult photo);
            TaskCompletionSource<CameraPhotoResult>? tcs;
            lock (_captureLock)
            {
                tcs = _pendingPhoto;
                _pendingPhoto = null;
            }

            _ = tcs?.TrySetResult(photo);
            return;
        }

        _ = CameraCaptureMessages.TryParseRecording(row, out CameraRecordingResult done);
        Volatile.Write(ref _recording, false);
        ReleaseMicrophone();
        TaskCompletionSource<CameraRecordingResult>? stop;
        lock (_captureLock)
        {
            stop = _pendingStop;
            _pendingStop = null;
        }

        _ = stop?.TrySetResult(done);
        RaiseRecordingCompleted(done);
    }

    private void RaiseRecordingCompleted(CameraRecordingResult done)
    {
        try
        {
            RecordingCompleted?.Invoke(done);
        }
        catch
        {
            // Raised from a Java Handler callback: an unhandled managed exception there aborts the process, so a
            // throwing app handler is swallowed (same contract as the Apple adapter's RaiseRecordingCompleted).
        }
    }

    private void CancelPendingPhoto()
    {
        TaskCompletionSource<CameraPhotoResult>? tcs;
        lock (_captureLock)
        {
            tcs = _pendingPhoto;
            _pendingPhoto = null;
        }

        _ = tcs?.TrySetResult(new CameraPhotoResult(CameraCaptureStatus.Cancelled, null, 0, 0, default));
    }

    private void ReleaseMicrophone()
    {
        if (Interlocked.Exchange(ref _micHeld, false))
        {
            _ = MicrophoneArbiter.Shared.Release(MicrophoneClient.CameraRecording);
        }
    }

    private void CompletePendingCapturesOnDispose()
    {
        CancelPendingPhoto();
        TaskCompletionSource<CameraRecordingResult>? stop;
        lock (_captureLock)
        {
            stop = _pendingStop;
            _pendingStop = null;
        }

        Volatile.Write(ref _recording, false);
        ReleaseMicrophone();
        _ = stop?.TrySetResult(new CameraRecordingResult(
            CameraCaptureStatus.Cancelled,
            null,
            default,
            CameraRecordingStopReason.Interrupted,
            0,
            "Session disposed before the recorder finished."));
    }
}
