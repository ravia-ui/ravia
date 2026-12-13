using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Ravia.Bridge;

namespace Ravia.Camera.Apple;

/// <summary>
/// Photo capture (<c>AVCapturePhotoOutput</c>), <c>AVAssetWriter</c> recording (D16), lens switching (D18) and the
/// D26 microphone arbitration for <see cref="AppleCameraSession"/>. Native results arrive on the capture queue through
/// <see cref="OnNativeCapture"/> and complete <see cref="TaskCompletionSource{TResult}"/>s that resume asynchronously.
/// </summary>
/// <remarks>Excluded from coverage via the primary declaration (<c>[ExcludeFromCodeCoverage]</c>).</remarks>
internal sealed unsafe partial class AppleCameraSession
{
    private const int StatusPending = 100;

    private readonly Lock _captureLock = new();
    private readonly Dictionary<long, TaskCompletionSource<CameraPhotoResult>> _pendingPhotos = [];
    private TaskCompletionSource<CameraCaptureStatus>? _pendingStart;
    private TaskCompletionSource<CameraRecordingResult>? _pendingStop;
    private long _nextRequestId;
    private string? _activeDeviceId;
    private CameraCapabilities _nativeCapabilities;
    private bool _nativeCapabilitiesKnown;
    private bool _recording;
    private bool _micHeld;

    public event Action<CameraRecordingResult>? RecordingCompleted;

    public CameraCapabilities Capabilities =>
        Volatile.Read(ref _nativeCapabilitiesKnown) ? _nativeCapabilities : ModeCapabilities(in _options);

    public string? ActiveDeviceId => Volatile.Read(ref _activeDeviceId) ?? _options.DeviceId;

    public bool IsRecording => Volatile.Read(ref _recording);

    /// <summary>Capabilities implied by the configured capture modes before the native session reports its own.</summary>
    internal static CameraCapabilities ModeCapabilities(in CameraOptions options)
    {
        CameraCapabilities caps = CameraCapabilities.LensSwitching;
        if ((options.CaptureModes & CameraCaptureModes.Photo) != 0)
        {
            caps |= CameraCapabilities.Photo;
        }

        if ((options.CaptureModes & CameraCaptureModes.Video) != 0)
        {
            caps |= CameraCapabilities.Video | CameraCapabilities.VideoWithAudio;
        }

        if (options.BarcodeFormats != BarcodeFormat.None && options.CaptureModes != CameraCaptureModes.Preview)
        {
            caps |= CameraCapabilities.BarcodeWithCapture;
        }

        return caps;
    }

    public ValueTask<CameraPhotoResult> CapturePhotoAsync(CameraPhotoOptions options = default, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if ((Capabilities & CameraCapabilities.Photo) == 0)
        {
            return new(new CameraPhotoResult(CameraCaptureStatus.Unsupported, null, 0, 0, default));
        }

        if (Volatile.Read(ref _disposed) != 0 || _nativeHandle == 0 || State != CameraState.Running)
        {
            return new(new CameraPhotoResult(CameraCaptureStatus.NotRunning, null, 0, 0, default));
        }

        string path = CameraCapturePaths.Resolve(options.OutputPath, null, CameraCapturePaths.PhotoExtension(options.Format));
        long requestId = Interlocked.Increment(ref _nextRequestId);
        var tcs = new TaskCompletionSource<CameraPhotoResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_captureLock)
        {
            _pendingPhotos[requestId] = tcs;
        }

        byte[] utf8 = Encoding.UTF8.GetBytes(path);
        int status;
        fixed (byte* p = utf8)
        {
            status = AppleCameraNativeMethods.CapturePhoto(
                _nativeHandle,
                p,
                utf8.Length,
                (uint)options.Format,
                options.Quality,
                (uint)options.Flash,
                requestId);
        }

        if (status != 0)
        {
            lock (_captureLock)
            {
                _ = _pendingPhotos.Remove(requestId);
            }

            return new(new CameraPhotoResult(CameraCaptureMessages.MapStatus(status), null, 0, 0, default));
        }

        if (cancellationToken.CanBeCanceled)
        {
            _ = cancellationToken.Register(() => CancelPhoto(requestId));
        }

        return new(tcs.Task);
    }

    public ValueTask<CameraCaptureStatus> StartRecordingAsync(CameraRecordingOptions options, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        CameraCapabilities caps = Capabilities;
        if ((caps & CameraCapabilities.Video) == 0 ||
            (options.IncludeAudio && (caps & CameraCapabilities.VideoWithAudio) == 0))
        {
            return new(CameraCaptureStatus.Unsupported);
        }

        if (Volatile.Read(ref _disposed) != 0 || _nativeHandle == 0 || State != CameraState.Running)
        {
            return new(CameraCaptureStatus.NotRunning);
        }

        // One start in flight per session (atomic claim): a racing second start never touches the arbiter.
        var pending = new TaskCompletionSource<CameraCaptureStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (IsRecording || Interlocked.CompareExchange(ref _pendingStart, pending, null) is not null)
        {
            return new(CameraCaptureStatus.Busy);
        }

        // D26: first owner wins; recording without audio never acquires the microphone.
        if (options.IncludeAudio)
        {
            if (!MicrophoneArbiter.Shared.TryAcquire(MicrophoneClient.CameraRecording))
            {
                _ = Interlocked.CompareExchange(ref _pendingStart, null, pending);
                return new(CameraCaptureStatus.MicrophoneBusy);
            }

            Volatile.Write(ref _micHeld, true);
        }

        int status;
        try
        {
            string path = CameraCapturePaths.Resolve(options.OutputPath, null, CameraCapturePaths.VideoExtension);
            byte[] utf8 = Encoding.UTF8.GetBytes(path);
            fixed (byte* p = utf8)
            {
                status = AppleCameraNativeMethods.StartRecording(
                    _nativeHandle,
                    p,
                    utf8.Length,
                    options.IncludeAudio,
                    options.MaxDuration > TimeSpan.Zero ? options.MaxDuration.TotalSeconds : 0d,
                    Math.Max(0L, options.MaxFileSizeBytes),
                    (uint)options.Quality);
            }
        }
        catch
        {
            _ = Interlocked.CompareExchange(ref _pendingStart, null, pending);
            ReleaseMicrophone();
            throw;
        }

        if (status == StatusPending)
        {
            // Waiting for the microphone prompt; OnNativeCapture(kind 2) resolves it.
            return new(pending.Task);
        }

        _ = Interlocked.CompareExchange(ref _pendingStart, null, pending);
        if (status == 0)
        {
            Volatile.Write(ref _recording, true);
            return new(CameraCaptureStatus.Succeeded);
        }

        ReleaseMicrophone();
        return new(CameraCaptureMessages.MapStatus(status));
    }

    public ValueTask<CameraRecordingResult> StopRecordingAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsRecording || _nativeHandle == 0)
        {
            return new(new CameraRecordingResult(CameraCaptureStatus.NotRunning, null, default, CameraRecordingStopReason.None));
        }

        TaskCompletionSource<CameraRecordingResult> tcs;
        lock (_captureLock)
        {
            tcs = _pendingStop ??= new TaskCompletionSource<CameraRecordingResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        // A non-zero status means the writer is already finishing (limit reached); the result still arrives via kind 3.
        _ = AppleCameraNativeMethods.StopRecording(_nativeHandle);
        return new(tcs.Task);
    }

    public ValueTask<bool> SwitchDeviceAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrEmpty(deviceId) || Volatile.Read(ref _disposed) != 0 || IsRecording)
        {
            return new(false);
        }

        if (_nativeHandle == 0)
        {
            // Not started yet: the device is applied when the native session is created.
            Volatile.Write(ref _activeDeviceId, deviceId);
            return new(true);
        }

        byte[] utf8 = Encoding.UTF8.GetBytes(deviceId);
        int status;
        fixed (byte* p = utf8)
        {
            status = AppleCameraNativeMethods.SwitchDevice(_nativeHandle, p, utf8.Length);
        }

        if (status != 0)
        {
            return new(false);
        }

        Volatile.Write(ref _activeDeviceId, deviceId);
        RefreshNativeCapabilities();
        return new(true);
    }

    private ulong CreateNativeSession(nint frameCb, nint barcodeCb, nint stateCb, nint userData)
    {
        nint captureCb = (nint)(delegate* unmanaged[Cdecl]<nint, int, long, byte*, nuint, void>)&OnNativeCapture;
        string? deviceId = ActiveDeviceId;
        byte[]? idUtf8 = deviceId is null ? null : Encoding.UTF8.GetBytes(deviceId);
        fixed (byte* idPtr = idUtf8)
        {
            return AppleCameraNativeMethods.CreateEx(
                (uint)_options.Facing,
                (uint)_options.PreviewMode,
                (uint)_options.BarcodeFormats,
                _options.TargetWidth,
                _options.TargetHeight,
                idPtr,
                idUtf8?.Length ?? 0,
                (uint)_options.CaptureModes,
                frameCb,
                barcodeCb,
                stateCb,
                captureCb,
                userData);
        }
    }

    private void RefreshNativeCapabilities()
    {
        if (_nativeHandle == 0)
        {
            return;
        }

        _nativeCapabilities = (CameraCapabilities)AppleCameraNativeMethods.GetCapabilities(_nativeHandle);
        Volatile.Write(ref _nativeCapabilitiesKnown, true);
    }

    private void CancelPhoto(long requestId)
    {
        TaskCompletionSource<CameraPhotoResult>? tcs;
        lock (_captureLock)
        {
            _ = _pendingPhotos.Remove(requestId, out tcs);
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

    private void HandleNativeCapture(int kind, long requestId, ReadOnlySpan<byte> row)
    {
        switch (kind)
        {
            case CameraCaptureMessages.KindPhoto:
                {
                    _ = CameraCaptureMessages.TryParsePhoto(row, out CameraPhotoResult photo);
                    TaskCompletionSource<CameraPhotoResult>? tcs;
                    lock (_captureLock)
                    {
                        _ = _pendingPhotos.Remove(requestId, out tcs);
                    }

                    _ = tcs?.TrySetResult(photo);
                    break;
                }

            case CameraCaptureMessages.KindRecordingStarted:
                {
                    _ = CameraCaptureMessages.TryParseRecording(row, out CameraRecordingResult started);
                    if (started.Status == CameraCaptureStatus.Succeeded)
                    {
                        Volatile.Write(ref _recording, true);
                    }
                    else
                    {
                        ReleaseMicrophone();
                    }

                    _ = Interlocked.Exchange(ref _pendingStart, null)?.TrySetResult(started.Status);
                    break;
                }

            case CameraCaptureMessages.KindRecordingDone:
                {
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

                    // Never raise app code on the AVFoundation capture queue: a handler calling back into the session
                    // (StartRecordingAsync, SwitchDeviceAsync…) would captureQueue.sync onto itself and trap.
                    if (RecordingCompleted is not null)
                    {
                        _ = ThreadPool.UnsafeQueueUserWorkItem(
                            static state => state.Session.RaiseRecordingCompleted(state.Done),
                            (Session: this, Done: done),
                            preferLocal: false);
                    }

                    break;
                }
        }
    }

    private void RaiseRecordingCompleted(CameraRecordingResult done)
    {
        try
        {
            RecordingCompleted?.Invoke(done);
        }
        catch
        {
            // Matches the previous capture-callback contract: a throwing app handler never takes the process down.
        }
    }

    private void CompletePendingCapturesOnDispose()
    {
        TaskCompletionSource<CameraPhotoResult>[] photos;
        TaskCompletionSource<CameraRecordingResult>? stop;
        lock (_captureLock)
        {
            photos = [.. _pendingPhotos.Values];
            _pendingPhotos.Clear();
            stop = _pendingStop;
            _pendingStop = null;
        }

        foreach (TaskCompletionSource<CameraPhotoResult> photo in photos)
        {
            _ = photo.TrySetResult(new CameraPhotoResult(CameraCaptureStatus.Cancelled, null, 0, 0, default));
        }

        _ = Interlocked.Exchange(ref _pendingStart, null)?.TrySetResult(CameraCaptureStatus.Cancelled);
        bool wasRecording = Interlocked.Exchange(ref _recording, false);
        ReleaseMicrophone();
        if (wasRecording || stop is not null)
        {
            _ = stop?.TrySetResult(new CameraRecordingResult(
                CameraCaptureStatus.Cancelled,
                null,
                default,
                CameraRecordingStopReason.Interrupted,
                0,
                "Session disposed before the writer finished."));
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnNativeCapture(nint userData, int kind, long requestId, byte* row, nuint rowLength)
    {
        try
        {
            if (userData != 0 &&
                rowLength <= 65536 &&
                GCHandle.FromIntPtr(userData).Target is AppleCameraSession session)
            {
                ReadOnlySpan<byte> span = row == null ? default : new ReadOnlySpan<byte>(row, (int)rowLength);
                session.HandleNativeCapture(kind, requestId, span);
            }
        }
        catch
        {
            // Never unwind managed exceptions across the C ABI boundary.
        }
    }
}
