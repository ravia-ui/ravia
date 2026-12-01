namespace Ravia.Video;

/// <summary>
/// Zero-GC imperative playback controller bound to <c>&lt;Video Controller="@_ctrl" /&gt;</c>
/// for seeking, scrubbing, and reading live playback telemetry without per-frame allocations.
/// </summary>
public sealed class VideoController : IVideoController
{
    private readonly Lock _seekLock = new();
    private bool _hasPendingSeek;
    private double _pendingSeekSeconds;
    private Action? _seekWakeup;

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
            lock (_seekLock)
            {
                return _hasPendingSeek;
            }
        }
    }

    /// <inheritdoc />
    public void AttachSeekWakeup(Action? wakeup) => Volatile.Write(ref _seekWakeup, wakeup);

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

        lock (_seekLock)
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
        lock (_seekLock)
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
}
