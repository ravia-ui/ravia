namespace Ravia.Audio;

/// <summary>
/// Simulated streaming player implementing the cross-platform state machine. Time moves only through
/// <see cref="InMemoryAudioService.AdvanceTime"/>; position ticks follow <see cref="PlaybackTickGate"/> (only while playing).
/// </summary>
public sealed class InMemoryAudioPlayer : IAudioPlayer
{
    private readonly InMemoryAudioService _owner;
    private readonly PlaybackTickGate _ticks;
    private double _sinceTick;
    private float _volume = 1f;
    private float _rate = 1f;
    private bool _disposed;

    internal InMemoryAudioPlayer(InMemoryAudioService owner, in AudioPlayerOptions options)
    {
        _owner = owner;
        _ticks = new PlaybackTickGate(options.EffectivePositionUpdateInterval);
    }

    /// <inheritdoc />
    public AudioPlayerState State { get; private set; }

    /// <inheritdoc />
    public double PositionSeconds { get; private set; }

    /// <inheritdoc />
    public double DurationSeconds { get; private set; }

    /// <inheritdoc />
    public float Volume
    {
        get => _volume;
        set => _volume = Math.Clamp(value, 0f, 1f);
    }

    /// <inheritdoc />
    public float Rate
    {
        get => _rate;
        set => _rate = Math.Clamp(value, 0.5f, 2f);
    }

    /// <inheritdoc />
    public bool Loop { get; set; }

    /// <inheritdoc />
    public AudioPlayerError? LastError { get; private set; }

    /// <summary>The opened media.</summary>
    public AudioMediaSource? Source { get; private set; }

    /// <summary>Duration reported when media opens (default 180 s; <c>0</c> simulates a live stream).</summary>
    public double SimulatedDurationSeconds { get; set; } = 180;

    /// <summary>Makes the next <see cref="OpenAsync"/> fail.</summary>
    public bool FailNextOpen { get; set; }

    /// <summary>Interruption / route policy applied by <see cref="InMemoryAudioService"/>.</summary>
    public AudioFocusPolicy FocusPolicy { get; } = new();

    /// <summary><c>1</c> while a periodic position source exists (only while playing), else <c>0</c>.</summary>
    public int PendingTickCount => _ticks.IsTicking ? 1 : 0;

    /// <summary><see cref="PositionChanged"/> raises so far.</summary>
    public int TickCount { get; private set; }

    /// <summary><c>true</c> after <see cref="Dispose"/>.</summary>
    public bool IsDisposed => _disposed;

    /// <inheritdoc />
    public event Action<AudioPlayerState>? StateChanged;

    /// <inheritdoc />
    public event Action<double>? PositionChanged;

    /// <inheritdoc />
    public ValueTask<bool> OpenAsync(AudioMediaSource source, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ObjectDisposedException.ThrowIf(_disposed, this);
        ct.ThrowIfCancellationRequested();
        Source = source;
        PositionSeconds = 0;
        LastError = null;
        SetState(AudioPlayerState.Opening);
        if (FailNextOpen)
        {
            FailNextOpen = false;
            LastError = new AudioPlayerError(-1100, "Simulated open failure: " + source.Uri);
            SetState(AudioPlayerState.Failed);
            return ValueTask.FromResult(false);
        }

        DurationSeconds = Math.Max(0, SimulatedDurationSeconds);
        SetState(AudioPlayerState.Ready);
        return ValueTask.FromResult(true);
    }

    /// <inheritdoc />
    public void Play()
    {
        if (_disposed || State is AudioPlayerState.Idle or AudioPlayerState.Opening or AudioPlayerState.Failed or AudioPlayerState.Playing)
        {
            return;
        }

        if (State == AudioPlayerState.Ended)
        {
            PositionSeconds = 0;
        }

        if (_owner.AutoActivateSession && !_owner.Session.IsActive && _owner.Microphone.State != AudioCaptureState.Streaming)
        {
            _ = _owner.Session.ActivateAsync(AudioSessionCategory.Playback);
        }

        SetState(AudioPlayerState.Playing);
    }

    /// <inheritdoc />
    public void Pause()
    {
        FocusPolicy.Reset();
        if (State is AudioPlayerState.Playing or AudioPlayerState.Buffering)
        {
            SetState(AudioPlayerState.Paused);
        }
    }

    /// <inheritdoc />
    public void Stop()
    {
        FocusPolicy.Reset();
        if (State is AudioPlayerState.Idle or AudioPlayerState.Opening or AudioPlayerState.Failed)
        {
            return;
        }

        PositionSeconds = 0;
        SetState(AudioPlayerState.Ready);
    }

    /// <inheritdoc />
    public void Seek(double seconds)
    {
        if (State is AudioPlayerState.Idle or AudioPlayerState.Opening or AudioPlayerState.Failed)
        {
            return;
        }

        PositionSeconds = Math.Max(0, DurationSeconds > 0 ? Math.Min(seconds, DurationSeconds) : seconds);
        _sinceTick = 0;
    }

    /// <summary>Simulates a stall (<see cref="AudioPlayerState.Buffering"/>) or its recovery.</summary>
    public void SimulateBuffering(bool stalled)
    {
        if (stalled && State == AudioPlayerState.Playing)
        {
            SetState(AudioPlayerState.Buffering);
        }
        else if (!stalled && State == AudioPlayerState.Buffering)
        {
            SetState(AudioPlayerState.Playing);
        }
    }

    /// <summary>Simulates a playback error.</summary>
    public void SimulateError(int code, string message)
    {
        LastError = new AudioPlayerError(code, message);
        SetState(AudioPlayerState.Failed);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _ = _ticks.Reset();
        _disposed = true;
        State = AudioPlayerState.Idle;
        StateChanged = null;
        PositionChanged = null;
        _owner.Remove(this);
    }

    internal void AdvanceTime(double seconds)
    {
        if (_disposed || State != AudioPlayerState.Playing)
        {
            return;
        }

        double interval = _ticks.Interval.TotalSeconds;
        double remaining = seconds * _rate;
        while (remaining > 0 && State == AudioPlayerState.Playing)
        {
            double step = Math.Min(remaining, interval - _sinceTick);
            remaining -= step;
            _sinceTick += step;
            PositionSeconds += step;
            if (DurationSeconds > 0 && PositionSeconds >= DurationSeconds)
            {
                if (Loop)
                {
                    PositionSeconds -= DurationSeconds;
                }
                else
                {
                    PositionSeconds = DurationSeconds;
                    SetState(AudioPlayerState.Ended);
                    return;
                }
            }

            if (_sinceTick >= interval - 1e-9)
            {
                _sinceTick = 0;
                if (_ticks.IsTicking)
                {
                    TickCount++;
                    PositionChanged?.Invoke(PositionSeconds);
                }
            }
        }
    }

    private void SetState(AudioPlayerState state)
    {
        if (State == state)
        {
            return;
        }

        State = state;
        if (_ticks.OnStateChanged(state) == PlaybackTickTransition.Start)
        {
            _sinceTick = 0;
        }

        StateChanged?.Invoke(state);
    }
}
