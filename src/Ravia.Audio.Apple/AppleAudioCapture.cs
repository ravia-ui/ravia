using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Bridge;

namespace Ravia.Audio.Apple;

/// <summary>
/// Microphone PCM capture over a dedicated <c>AVAudioEngine</c> input tap (Swift <c>RaviaMicrophoneCapture</c>). The tap
/// thread calls <see cref="OnPcm"/> with a pooled interleaved buffer; dispatch to the sink is 0 B (one <see cref="GCHandle"/>
/// per instance, static <c>[UnmanagedCallersOnly]</c> callbacks, spans over native memory).
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed class AppleAudioCapture : IAudioCapture, IDisposable
{
    private readonly AppleAudioService _owner;
    private readonly Action _onNativeFailure;
    private GCHandle _self;
    private ulong _handle;
    private IAudioCaptureSink? _sink;
    private AudioCaptureOptions _options;
    private int _sampleRate;
    private long _sequence;
    private TaskCompletionSource<bool>? _permission;
    private bool _disposed;
    private int _freeOnPermission;
    private int _micHeld;

    public AppleAudioCapture(AppleAudioService owner)
    {
        _owner = owner;
        _onNativeFailure = OnNativeFailure;
        _self = GCHandle.Alloc(this);
    }

    public event Action<AudioCaptureState>? StateChanged;

    public AudioCaptureState State { get; private set; }

    public AudioLevelMeter Level { get; } = new();

    public async ValueTask<AudioCaptureStatus> StartStreamAsync(AudioCaptureOptions options, IAudioCaptureSink sink, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(sink);
        if (_disposed)
        {
            return AudioCaptureStatus.Unavailable;
        }

        if (State is AudioCaptureState.Streaming or AudioCaptureState.Starting)
        {
            return AudioCaptureStatus.Busy;
        }

        if (Volatile.Read(ref _permission) is not null)
        {
            // A native prompt from an earlier (cancelled) start is still on screen and owns a GCHandle round-trip:
            // never issue a second one until its OnPermission arrives.
            return AudioCaptureStatus.Busy;
        }

        _owner.MainThread.CaptureCurrentContext();
        SetState(AudioCaptureState.Starting);
        bool granted;
        try
        {
            granted = await MicrophonePermissionGate.EnsureAsync(_owner.Permissions, NativePromptAsync, ct).ConfigureAwait(true);
        }
        catch
        {
            // Cancelled or a throwing permission service: never leave the capture wedged in Starting.
            SetState(AudioCaptureState.Idle);
            throw;
        }

        if (!granted || _disposed)
        {
            SetState(AudioCaptureState.Idle);
            return AudioCaptureStatus.PermissionDenied;
        }

        if (!MicrophoneArbiter.Shared.TryAcquire(MicrophoneClient.AudioCapture))
        {
            SetState(AudioCaptureState.Idle);
            return AudioCaptureStatus.Busy;
        }

        _ = Interlocked.Exchange(ref _micHeld, 1);
        _options = options.Normalize();
        _sink = sink;
        _sequence = 0;
        Level.Reset();
        int actual;
        try
        {
            _handle = StartNative(out actual);
        }
        catch
        {
            _sink = null;
            ReleaseMicrophone();
            SetState(AudioCaptureState.Idle);
            throw;
        }

        if (_handle == 0)
        {
            _sink = null;
            ReleaseMicrophone();
            SetState(AudioCaptureState.Idle);
            return AppleAudioNativeMethods.MapCaptureError(actual);
        }

        _sampleRate = actual > 0 ? actual : _options.SampleRate;
        SetState(AudioCaptureState.Streaming);
        return AudioCaptureStatus.Started;
    }

    private unsafe ulong StartNative(out int actual)
    {
        int rate = 0;
        ulong handle = AppleAudioNativeMethods.CaptureStartStream(
            _options.SampleRate,
            _options.Channels,
            (int)_options.Format,
            _options.BufferFrames,
            (nint)(delegate* unmanaged[Cdecl]<nint, void*, int, int, int, int, long, void>)&OnPcm,
            (nint)(delegate* unmanaged[Cdecl]<nint, int, int, void>)&OnState,
            GCHandle.ToIntPtr(_self),
            &rate);
        actual = rate;
        return handle;
    }

    public ValueTask StopAsync(CancellationToken ct = default)
    {
        StopCore(AudioCaptureState.Idle);
        return ValueTask.CompletedTask;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopCore(AudioCaptureState.Idle);

        // Whoever flips _freeOnPermission 1 -> 0 frees the handle: OnPermission when a native prompt is still
        // outstanding (it holds GCHandle.ToIntPtr(_self)), otherwise Dispose itself.
        Volatile.Write(ref _freeOnPermission, 1);
        TaskCompletionSource<bool>? pending = Volatile.Read(ref _permission);
        if (pending is not null)
        {
            _ = pending.TrySetResult(false);
            return;
        }

        if (Interlocked.Exchange(ref _freeOnPermission, 0) != 0 && _self.IsAllocated)
        {
            _self.Free();
        }
    }

    private void StopCore(AudioCaptureState next)
    {
        ulong handle = _handle;
        _handle = 0;
        if (handle != 0)
        {
            AppleAudioNativeMethods.CaptureStop(handle);
        }

        if (State is AudioCaptureState.Streaming or AudioCaptureState.Failed || handle != 0)
        {
            _sink = null;
            ReleaseMicrophone();
            SetState(next);
        }
    }

    // The shared arbiter is keyed by client kind: a second stop after a native failure must never release a
    // microphone another capture instance acquired in between, so only the run that acquired it releases it.
    private void ReleaseMicrophone()
    {
        if (Interlocked.Exchange(ref _micHeld, 0) != 0)
        {
            _ = MicrophoneArbiter.Shared.Release(MicrophoneClient.AudioCapture);
        }
    }

    private unsafe ValueTask<bool> NativePromptAsync(CancellationToken ct)
    {
        AppPermissionStatus status = AppleAudioNativeMethods.MapPermission(AppleAudioNativeMethods.MicPermissionStatus());
        if (status != AppPermissionStatus.Unknown)
        {
            return ValueTask.FromResult(status == AppPermissionStatus.Granted);
        }

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (Interlocked.CompareExchange(ref _permission, tcs, null) is not null)
        {
            // One outstanding native prompt at a time (StartStreamAsync already reports Busy for this case).
            return ValueTask.FromResult(false);
        }
        if (ct.CanBeCanceled)
        {
            _ = ct.Register(static s => ((TaskCompletionSource<bool>)s!).TrySetCanceled(), tcs);
        }

        AppleAudioNativeMethods.MicRequestPermission(
            (nint)(delegate* unmanaged[Cdecl]<nint, int, void>)&OnPermission,
            GCHandle.ToIntPtr(_self));
        return new ValueTask<bool>(tcs.Task);
    }

    private void OnNativeFailure()
    {
        if (State == AudioCaptureState.Streaming)
        {
            StopCore(AudioCaptureState.Failed);
        }
    }

    private void SetState(AudioCaptureState state)
    {
        if (State == state)
        {
            return;
        }

        State = state;
        StateChanged?.Invoke(state);
    }

    private static AppleAudioCapture? From(nint userData) =>
        userData == 0 ? null : GCHandle.FromIntPtr(userData).Target as AppleAudioCapture;

    private static AppleAudioCapture? FromLive(nint userData) =>
        From(userData) is { _disposed: false } self ? self : null;

    /// <summary>Tap thread: 0 B — span over the pooled native buffer, meter update, sink call.</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void OnPcm(nint userData, void* data, int frames, int channels, int sampleRate, int format, long hostTimeNs)
    {
        try
        {
            AppleAudioCapture? self = FromLive(userData);
            IAudioCaptureSink? sink = self?._sink;
            if (self is null || sink is null)
            {
                return;
            }

            _ = AudioCaptureDispatcher.Dispatch(
                sink,
                self.Level,
                data,
                frames,
                channels,
                sampleRate > 0 ? sampleRate : self._sampleRate,
                (AudioSampleFormat)format,
                hostTimeNs,
                ++self._sequence);
        }
        catch
        {
            // Never unwind managed exceptions across the C ABI boundary.
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnState(nint userData, int state, int code)
    {
        _ = code;
        try
        {
            AppleAudioCapture? self = FromLive(userData);
            if (self is not null && state == (int)AudioCaptureState.Failed)
            {
                _ = self._owner.MainThread.Post(self._onNativeFailure);
            }
        }
        catch
        {
            // Never unwind managed exceptions across the C ABI boundary.
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnPermission(nint userData, int granted)
    {
        try
        {
            AppleAudioCapture? self = From(userData);
            if (self is null)
            {
                return;
            }

            TaskCompletionSource<bool>? tcs = Interlocked.Exchange(ref self._permission, null);
            if (Interlocked.Exchange(ref self._freeOnPermission, 0) != 0)
            {
                // Disposed while the prompt was up: this was the last native reference to the handle.
                if (self._self.IsAllocated)
                {
                    self._self.Free();
                }

                return;
            }

            _ = tcs?.TrySetResult(granted != 0);
        }
        catch
        {
            // Never unwind managed exceptions across the C ABI boundary.
        }
    }
}
