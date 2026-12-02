namespace Ravia.Video;

/// <summary>
/// Zero-GC imperative playback controller.
/// When bound to the built-in <c>&lt;Video Controller="@_ctrl" /&gt;</c> control, supports
/// <see cref="Seek"/>, live telemetry, and imperative playback/mute commands (<see cref="Play"/>,
/// <see cref="Pause"/>, <see cref="TogglePlay"/>, <see cref="SetMuted"/>, <see cref="ToggleMute"/>).
/// When bound directly to the low-level <c>&lt;VideoSurface Controller="@_ctrl" /&gt;</c> primitive,
/// only <see cref="Seek"/> and telemetry are consumed (<c>Playing</c> and <c>Muted</c> remain
/// declaratively owned by the caller on <c>&lt;VideoSurface&gt;</c>).
/// </summary>
public sealed class VideoController : IVideoController
{
    private readonly Lock _lock = new();
    private VideoControlCommand _pendingPlayCommand;
    private VideoControlCommand _pendingMuteCommand;

    private bool _hasPendingSeek;
    private double _pendingSeekSeconds;
    private Action? _seekWakeup;
    private Action? _commandWakeup;

    private VideoPlaybackState _state;
    private double _positionSeconds;
    private double _durationSeconds;
    private uint _videoWidth;
    private uint _videoHeight;

    /// <inheritdoc />
    public VideoPlaybackState State => _state;

    /// <inheritdoc />
    public double PositionSeconds => _positionSeconds;

    /// <inheritdoc />
    public double DurationSeconds => _durationSeconds;

    /// <inheritdoc />
    public float Progress =>
        _durationSeconds > 0.001
            ? Math.Clamp((float)(_positionSeconds / _durationSeconds), 0f, 1f)
            : 0f;

    /// <inheritdoc />
    public uint VideoWidth => _videoWidth;

    /// <inheritdoc />
    public uint VideoHeight => _videoHeight;

    /// <inheritdoc />
    public bool HasPendingSeek
    {
        get
        {
            lock (_lock)
            {
                return _hasPendingSeek;
            }
        }
    }

    /// <inheritdoc />
    public void AttachSeekWakeup(Action? wakeup) => Volatile.Write(ref _seekWakeup, wakeup);

    /// <inheritdoc />
    public void AttachCommandWakeup(Action? wakeup) => Volatile.Write(ref _commandWakeup, wakeup);

    /// <inheritdoc />
    public void DetachCommandWakeup(Action expected) => Interlocked.CompareExchange(ref _commandWakeup, null, expected);

    /// <inheritdoc />
    public void Play() => ComposePlayCommand(VideoControlCommand.Play);

    /// <inheritdoc />
    public void Pause() => ComposePlayCommand(VideoControlCommand.Pause);

    /// <inheritdoc />
    public void TogglePlay() => ComposePlayCommand(VideoControlCommand.TogglePlay);

    /// <inheritdoc />
    public void SetMuted(bool muted) => ComposeMuteCommand(muted ? VideoControlCommand.Mute : VideoControlCommand.Unmute);

    /// <inheritdoc />
    public void ToggleMute() => ComposeMuteCommand(VideoControlCommand.ToggleMute);

    /// <inheritdoc />
    public bool TryConsumePendingCommand(out VideoControlCommand command)
    {
        lock (_lock)
        {
            if (_pendingPlayCommand != VideoControlCommand.None)
            {
                command = _pendingPlayCommand;
                _pendingPlayCommand = VideoControlCommand.None;
                return true;
            }

            if (_pendingMuteCommand != VideoControlCommand.None)
            {
                command = _pendingMuteCommand;
                _pendingMuteCommand = VideoControlCommand.None;
                return true;
            }

            command = VideoControlCommand.None;
            return false;
        }
    }

    /// <inheritdoc />
    public void Seek(double positionSeconds)
    {
        if (!double.IsFinite(positionSeconds))
        {
            return;
        }

        double clamped = Math.Max(0.0, positionSeconds);
        if (_durationSeconds > 0.0)
        {
            clamped = Math.Min(clamped, _durationSeconds);
        }

        lock (_lock)
        {
            _pendingSeekSeconds = clamped;
            _hasPendingSeek = true;
        }

        Volatile.Read(ref _seekWakeup)?.Invoke();
    }

    /// <summary>Seeks by normalized fraction in <c>[0, 1]</c> relative to <see cref="DurationSeconds"/>.</summary>
    public void SeekFraction(float fraction)
    {
        if (!float.IsFinite(fraction) || _durationSeconds <= 0.0)
        {
            return;
        }

        Seek(Math.Clamp(fraction, 0f, 1f) * _durationSeconds);
    }

    /// <inheritdoc />
    public bool TryConsumePendingSeek(out double positionSeconds)
    {
        lock (_lock)
        {
            if (!_hasPendingSeek)
            {
                positionSeconds = 0.0;
                return false;
            }

            _hasPendingSeek = false;
            positionSeconds = _pendingSeekSeconds;
            return true;
        }
    }

    /// <inheritdoc />
    public void UpdateTelemetry(
        VideoPlaybackState state,
        double positionSeconds,
        double durationSeconds,
        uint videoWidth,
        uint videoHeight)
    {
        _state = state;
        _positionSeconds = double.IsFinite(positionSeconds) ? Math.Max(0.0, positionSeconds) : 0.0;
        _durationSeconds = double.IsFinite(durationSeconds) ? Math.Max(0.0, durationSeconds) : 0.0;
        _videoWidth = videoWidth;
        _videoHeight = videoHeight;
    }

    private void ComposePlayCommand(VideoControlCommand next)
    {
        lock (_lock)
        {
            _pendingPlayCommand = next == VideoControlCommand.TogglePlay
                ? _pendingPlayCommand switch
                {
                    VideoControlCommand.Play => VideoControlCommand.Pause,
                    VideoControlCommand.Pause => VideoControlCommand.Play,
                    VideoControlCommand.TogglePlay => VideoControlCommand.None,
                    _ => VideoControlCommand.TogglePlay,
                }
                : next;
        }

        Volatile.Read(ref _commandWakeup)?.Invoke();
    }

    private void ComposeMuteCommand(VideoControlCommand next)
    {
        lock (_lock)
        {
            _pendingMuteCommand = next == VideoControlCommand.ToggleMute
                ? _pendingMuteCommand switch
                {
                    VideoControlCommand.Mute => VideoControlCommand.Unmute,
                    VideoControlCommand.Unmute => VideoControlCommand.Mute,
                    VideoControlCommand.ToggleMute => VideoControlCommand.None,
                    _ => VideoControlCommand.ToggleMute,
                }
                : next;
        }

        Volatile.Read(ref _commandWakeup)?.Invoke();
    }
}
