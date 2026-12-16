using System.Globalization;

namespace Ravia.Audio.Web;

/// <summary>
/// Streaming <see cref="IAudioPlayer"/> backed by a detached browser <c>HTMLAudioElement</c>, reusing
/// <see cref="PlaybackTickGate"/> (zero polling when paused/idle) and <see cref="AudioFocusPolicy"/>.
/// </summary>
public sealed class BrowserAudioPlayer : IAudioPlayer
{
    private readonly BrowserAudioService _service;
    private readonly IWebAudioInterop _interop;
    private readonly PlaybackTickGate _tickGate;
    private readonly AudioFocusPolicy _focusPolicy = new();
    private readonly double[] _metricsScratch = new double[2];
    private readonly int _playerId;

    private AudioPlayerState _state = AudioPlayerState.Idle;
    private double _positionSeconds;
    private double _durationSeconds;
    private float _volume = 1f;
    private float _rate = 1f;
    private bool _loop;
    private AudioPlayerError? _lastError;
    private bool _disposed;

    internal BrowserAudioPlayer(BrowserAudioService service, IWebAudioInterop interop, int playerId, in AudioPlayerOptions options)
    {
        _service = service;
        _interop = interop;
        _playerId = playerId;
        _tickGate = new PlaybackTickGate(options.EffectivePositionUpdateInterval);
        _ = _interop.CreatePlayer(playerId);
    }

    /// <summary>Assigned browser player handle identifier.</summary>
    public int PlayerId => _playerId;

    /// <summary>True when <see cref="PlaybackTickGate"/> is currently active (only while <see cref="AudioPlayerState.Playing"/>).</summary>
    public bool IsPositionTicking => _tickGate.IsTicking;

    /// <inheritdoc />
    public AudioPlayerState State => _state;

    /// <inheritdoc />
    public double PositionSeconds => _positionSeconds;

    /// <inheritdoc />
    public double DurationSeconds => _durationSeconds;

    /// <inheritdoc />
    public float Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0f, 1f);
            if (!_disposed)
            {
                _interop.ControlPlayer(_playerId, WebAudioPlayerCommands.SetVolume, _volume);
            }
        }
    }

    /// <inheritdoc />
    public float Rate
    {
        get => _rate;
        set
        {
            _rate = Math.Clamp(value, 0.5f, 2f);
            if (!_disposed)
            {
                _interop.ControlPlayer(_playerId, WebAudioPlayerCommands.SetRate, _rate);
            }
        }
    }

    /// <inheritdoc />
    public bool Loop
    {
        get => _loop;
        set
        {
            _loop = value;
            if (!_disposed)
            {
                _interop.ControlPlayer(_playerId, WebAudioPlayerCommands.SetLoop, value ? 1.0 : 0.0);
            }
        }
    }

    /// <inheritdoc />
    public AudioPlayerError? LastError => _lastError;

    /// <inheritdoc />
    public event Action<AudioPlayerState>? StateChanged;

    /// <inheritdoc />
    public event Action<double>? PositionChanged;

    /// <inheritdoc />
    public async ValueTask<bool> OpenAsync(AudioMediaSource source, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _service.MainThread.CaptureCurrentContext();
        _lastError = null;
        _focusPolicy.Reset();
        SetState(AudioPlayerState.Opening);

        string url = WebAudioMediaSource.ResolveForBrowserElement(source);
        bool ok = await _interop.OpenPlayerAsync(_playerId, url, _tickGate.IntervalMilliseconds, ct).ConfigureAwait(true);
        if (_disposed)
        {
            return false;
        }

        if (ok)
        {
            RefreshMetrics();
            if (_state == AudioPlayerState.Opening)
            {
                SetState(AudioPlayerState.Ready);
            }
        }
        else if (_state != AudioPlayerState.Failed)
        {
            _lastError ??= new AudioPlayerError(-1, "Failed to open web audio stream.");
            SetState(AudioPlayerState.Failed);
        }

        return ok;
    }

    /// <inheritdoc />
    public void Play()
    {
        if (_disposed)
        {
            return;
        }

        _service.MainThread.CaptureCurrentContext();
        _interop.ControlPlayer(_playerId, WebAudioPlayerCommands.Play, 0);
    }

    /// <inheritdoc />
    public void Pause()
    {
        if (_disposed)
        {
            return;
        }

        _focusPolicy.Reset();
        _interop.ControlPlayer(_playerId, WebAudioPlayerCommands.Pause, 0);
    }

    /// <inheritdoc />
    public void Stop()
    {
        if (_disposed)
        {
            return;
        }

        _focusPolicy.Reset();
        _positionSeconds = 0;
        _interop.ControlPlayer(_playerId, WebAudioPlayerCommands.Stop, 0);
    }

    /// <inheritdoc />
    public void Seek(double seconds)
    {
        if (_disposed)
        {
            return;
        }

        double clamped = double.IsFinite(seconds) ? Math.Max(0.0, seconds) : 0.0;
        _positionSeconds = clamped;
        _interop.ControlPlayer(_playerId, WebAudioPlayerCommands.Seek, clamped);
    }

    internal void ApplyInterruption(in AudioInterruption interruption)
    {
        if (_disposed)
        {
            return;
        }

        bool isPlaying = _state is AudioPlayerState.Playing or AudioPlayerState.Buffering;
        AudioFocusAction action = _focusPolicy.OnInterruption(in interruption, isPlaying);
        _focusPolicy.Apply(this, action);
    }

    internal void ApplyRouteChange(in AudioRouteChange change)
    {
        if (_disposed)
        {
            return;
        }

        bool isPlaying = _state is AudioPlayerState.Playing or AudioPlayerState.Buffering;
        AudioFocusAction action = _focusPolicy.OnRouteChange(in change, isPlaying);
        _focusPolicy.Apply(this, action);
    }

    internal void OnInteropEvent(int eventKind, int arg)
    {
        if (_disposed)
        {
            return;
        }

        switch (eventKind)
        {
            case WebAudioPlayerEvents.StateChanged:
                RefreshMetrics();
                if (arg >= (int)AudioPlayerState.Idle && arg <= (int)AudioPlayerState.Failed)
                {
                    AudioPlayerState next = (AudioPlayerState)arg;
                    _focusPolicy.ObserveState(next);
                    SetState(next);
                }
                break;

            case WebAudioPlayerEvents.PositionUpdated:
                if (_tickGate.IsTicking)
                {
                    RefreshMetrics();
                    PositionChanged?.Invoke(_positionSeconds);
                }
                break;

            case WebAudioPlayerEvents.Error:
                _lastError = new AudioPlayerError(arg, string.Create(CultureInfo.InvariantCulture, $"HTMLAudioElement media error {arg}."));
                _focusPolicy.ObserveState(AudioPlayerState.Failed);
                SetState(AudioPlayerState.Failed);
                break;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _ = _tickGate.Reset();
        _focusPolicy.Reset();
        _interop.DisposePlayer(_playerId);
        _service.UnregisterPlayer(_playerId);
    }

    private void RefreshMetrics()
    {
        if (_interop.ReadPlayerMetrics(_playerId, _metricsScratch))
        {
            _positionSeconds = _metricsScratch[0];
            _durationSeconds = _metricsScratch[1];
        }
    }

    private void SetState(AudioPlayerState next)
    {
        if (_state == next)
        {
            return;
        }

        _state = next;
        _ = _tickGate.OnStateChanged(next);
        StateChanged?.Invoke(next);
    }
}
