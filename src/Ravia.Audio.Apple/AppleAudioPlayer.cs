using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace Ravia.Audio.Apple;

/// <summary>
/// <c>AVPlayer</c> streaming player (Swift <c>RaviaStreamingPlayer</c>). Native events arrive on the main queue; they update
/// state, raise the events and request one coalesced frame wake. The periodic time observer exists only while playing
/// (<see cref="PlaybackTickGate"/>).
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed unsafe class AppleAudioPlayer : IAudioPlayer
{
    private readonly AppleAudioService _owner;
    private readonly PlaybackTickGate _ticks;
    private GCHandle _self;
    private ulong _handle;
    private TaskCompletionSource<bool>? _opening;
    private float _volume = 1f;
    private float _rate = 1f;
    private bool _loop;

    public AppleAudioPlayer(AppleAudioService owner, in AudioPlayerOptions options)
    {
        _owner = owner;
        _ticks = new PlaybackTickGate(options.EffectivePositionUpdateInterval);
        _self = GCHandle.Alloc(this);
        _handle = AppleAudioNativeMethods.PlayerCreate(
            (nint)(delegate* unmanaged[Cdecl]<nint, int, double, double, int, byte*, int, void>)&OnEvent,
            GCHandle.ToIntPtr(_self));
    }

    public event Action<AudioPlayerState>? StateChanged;

    public event Action<double>? PositionChanged;

    public AudioPlayerState State { get; private set; }

    public double PositionSeconds { get; private set; }

    public double DurationSeconds { get; private set; }

    public AudioPlayerError? LastError { get; private set; }

    public AudioFocusPolicy FocusPolicy { get; } = new();

    public float Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0f, 1f);
            if (_handle != 0)
            {
                AppleAudioNativeMethods.PlayerSetVolume(_handle, _volume);
            }
        }
    }

    public float Rate
    {
        get => _rate;
        set
        {
            _rate = Math.Clamp(value, 0.5f, 2f);
            if (_handle != 0)
            {
                AppleAudioNativeMethods.PlayerSetRate(_handle, _rate);
            }
        }
    }

    public bool Loop
    {
        get => _loop;
        set
        {
            _loop = value;
            if (_handle != 0)
            {
                AppleAudioNativeMethods.PlayerSetLoop(_handle, value ? 1 : 0);
            }
        }
    }

    public ValueTask<bool> OpenAsync(AudioMediaSource source, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ObjectDisposedException.ThrowIf(_handle == 0, this);
        _opening?.TrySetResult(false);
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _opening = tcs;
        LastError = null;
        PositionSeconds = 0;
        DurationSeconds = 0;
        string text = source.IsLocalFile ? source.Uri.LocalPath : source.Uri.AbsoluteUri;
        byte[] utf8 = Encoding.UTF8.GetBytes(text);
        int ok;
        fixed (byte* p = utf8)
        {
            ok = AppleAudioNativeMethods.PlayerOpen(_handle, p, utf8.Length, source.IsLocalFile ? 1 : 0);
        }

        if (ok == 0)
        {
            _opening = null;
            LastError = new AudioPlayerError(-1, "Invalid media URI: " + text);
            SetState(AudioPlayerState.Failed);
            return ValueTask.FromResult(false);
        }

        if (ct.CanBeCanceled)
        {
            _ = ct.Register(static s => ((TaskCompletionSource<bool>)s!).TrySetCanceled(), tcs);
        }

        return new ValueTask<bool>(tcs.Task);
    }

    public void Play()
    {
        if (_handle == 0)
        {
            return;
        }

        _owner.EnsurePlaybackSession();
        AppleAudioNativeMethods.PlayerPlay(_handle);
    }

    public void Pause()
    {
        FocusPolicy.Reset();
        if (_handle != 0)
        {
            AppleAudioNativeMethods.PlayerPause(_handle);
        }
    }

    public void Stop()
    {
        FocusPolicy.Reset();
        if (_handle != 0)
        {
            AppleAudioNativeMethods.PlayerStop(_handle);
            PositionSeconds = 0;
        }
    }

    public void Seek(double seconds)
    {
        if (_handle != 0)
        {
            AppleAudioNativeMethods.PlayerSeek(_handle, Math.Max(0, seconds));
            PositionSeconds = Math.Max(0, seconds);
        }
    }

    public void Dispose()
    {
        ulong handle = _handle;
        if (handle == 0)
        {
            return;
        }

        _handle = 0;
        _ = _ticks.Reset();
        AppleAudioNativeMethods.PlayerDestroy(handle);
        _opening?.TrySetResult(false);
        _opening = null;
        StateChanged = null;
        PositionChanged = null;
        if (_self.IsAllocated)
        {
            _self.Free();
        }

        _owner.Remove(this);
    }

    private static AppleAudioPlayer? From(nint userData)
    {
        if (userData == 0)
        {
            return null;
        }

        GCHandle handle = GCHandle.FromIntPtr(userData);
        return handle.IsAllocated ? handle.Target as AppleAudioPlayer : null;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnEvent(nint userData, int kind, double a, double b, int code, byte* utf8, int length)
    {
        try
        {
            AppleAudioPlayer? self = From(userData);
            if (self is null || self._handle == 0)
            {
                return;
            }

            switch (kind)
            {
                case 0:
                    self.SetState((AudioPlayerState)code);
                    break;
                case 1:
                    self.PositionSeconds = a;
                    if (b > 0)
                    {
                        self.DurationSeconds = b;
                    }

                    if (self._ticks.IsTicking && self.State == AudioPlayerState.Playing)
                    {
                        self.PositionChanged?.Invoke(a);
                    }

                    break;
                case 2:
                    self.DurationSeconds = a;
                    break;
                case 3:
                    string message = utf8 == null || length <= 0 ? "playback failed" : Encoding.UTF8.GetString(utf8, length);
                    self.LastError = new AudioPlayerError(code, message);
                    break;
            }

            self._owner.MainThread.RequestFrame();
        }
        catch
        {
            // Never unwind managed exceptions across the C ABI boundary (app handlers run inside this callback).
        }
    }

    private void SetState(AudioPlayerState state)
    {
        if (State == state)
        {
            return;
        }

        State = state;
        FocusPolicy.ObserveState(state);
        switch (_ticks.OnStateChanged(state))
        {
            case PlaybackTickTransition.Start:
                AppleAudioNativeMethods.PlayerSetTickInterval(_handle, _ticks.IntervalMilliseconds);
                break;
            case PlaybackTickTransition.Stop:
                AppleAudioNativeMethods.PlayerSetTickInterval(_handle, 0);
                break;
        }

        if (state is AudioPlayerState.Ready or AudioPlayerState.Failed && _opening is { } opening)
        {
            _opening = null;
            _ = opening.TrySetResult(state == AudioPlayerState.Ready);
        }

        StateChanged?.Invoke(state);
    }
}
