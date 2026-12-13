namespace Ravia.Audio;

/// <summary>
/// Binds an <see cref="IAudioPlayer"/> to the OS Now Playing surfaces: publishes metadata with the elapsed time and rate on
/// every state change (the OS extrapolates between updates, so no per-tick traffic) and maps remote commands back onto the
/// player. Next/previous are surfaced as events for app-defined queues. Dispose unsubscribes and clears the entry.
/// </summary>
public sealed class NowPlayingBinder : IDisposable
{
    private readonly INowPlaying _nowPlaying;
    private readonly IAudioPlayer _player;
    private readonly Action<RemoteCommandEvent> _onCommand;
    private readonly Action<AudioPlayerState> _onState;
    private readonly double _skipInterval;
    private NowPlayingInfo _info;
    private bool _disposed;

    /// <summary>Creates the binding and publishes <paramref name="info"/> immediately.</summary>
    /// <param name="nowPlaying">The Now Playing service (no-op when unsupported).</param>
    /// <param name="player">The player driven by remote commands.</param>
    /// <param name="info">Static metadata; elapsed time, duration (when <c>0</c>) and rate come from the player.</param>
    /// <param name="commands">Remote commands to enable (default <see cref="RemoteCommands.Transport"/>).</param>
    /// <param name="skipIntervalSeconds">Fallback skip interval when the OS does not supply one.</param>
    public NowPlayingBinder(
        INowPlaying nowPlaying,
        IAudioPlayer player,
        in NowPlayingInfo info,
        RemoteCommands commands = RemoteCommands.Transport,
        double skipIntervalSeconds = 15.0)
    {
        ArgumentNullException.ThrowIfNull(nowPlaying);
        ArgumentNullException.ThrowIfNull(player);
        _nowPlaying = nowPlaying;
        _player = player;
        _info = info;
        _skipInterval = skipIntervalSeconds > 0 ? skipIntervalSeconds : 15.0;
        _onCommand = OnCommand;
        _onState = OnStateChanged;
        _nowPlaying.EnabledCommands = commands;
        _nowPlaying.BindPlayer(_player);
        _nowPlaying.CommandReceived += _onCommand;
        _player.StateChanged += _onState;
        Publish();
    }

    /// <summary>Raised for <see cref="RemoteCommands.NextTrack"/>.</summary>
    public event Action? NextTrackRequested;

    /// <summary>Raised for <see cref="RemoteCommands.PreviousTrack"/>.</summary>
    public event Action? PreviousTrackRequested;

    /// <summary>Static metadata; setting it republishes.</summary>
    public NowPlayingInfo Info
    {
        get => _info;
        set
        {
            _info = value;
            Publish();
        }
    }

    /// <summary>Republishes metadata with the player's current elapsed time and rate.</summary>
    public void Publish()
    {
        if (_disposed)
        {
            return;
        }

        bool playing = _player.State is AudioPlayerState.Playing;
        double duration = _info.DurationSeconds > 0 ? _info.DurationSeconds : _player.DurationSeconds;
        NowPlayingInfo current = _info with
        {
            DurationSeconds = duration,
            ElapsedSeconds = _player.PositionSeconds,
            PlaybackRate = playing ? _player.Rate : 0f,
        };
        _nowPlaying.Update(in current);
    }

    /// <summary>Unsubscribes from the player and the remote commands and clears the Now Playing entry.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _nowPlaying.CommandReceived -= _onCommand;
        _player.StateChanged -= _onState;
        _nowPlaying.EnabledCommands = RemoteCommands.None;
        _nowPlaying.BindPlayer(null);
        _nowPlaying.Clear();
    }

    private void OnStateChanged(AudioPlayerState state)
    {
        _ = state;
        Publish();
    }

    private void OnCommand(RemoteCommandEvent e)
    {
        if (_disposed)
        {
            return;
        }

        switch (e.Command)
        {
            case RemoteCommands.Play:
                _player.Play();
                break;
            case RemoteCommands.Pause:
                _player.Pause();
                break;
            case RemoteCommands.TogglePlayPause:
                if (_player.State is AudioPlayerState.Playing or AudioPlayerState.Buffering)
                {
                    _player.Pause();
                }
                else
                {
                    _player.Play();
                }

                break;
            case RemoteCommands.Stop:
                _player.Stop();
                break;
            case RemoteCommands.ChangePlaybackPosition:
                SeekAndPublish(e.PositionSeconds);
                break;
            case RemoteCommands.SkipForward:
                SeekAndPublish(_player.PositionSeconds + Interval(e));
                break;
            case RemoteCommands.SkipBackward:
                SeekAndPublish(_player.PositionSeconds - Interval(e));
                break;
            case RemoteCommands.NextTrack:
                NextTrackRequested?.Invoke();
                break;
            case RemoteCommands.PreviousTrack:
                PreviousTrackRequested?.Invoke();
                break;
        }
    }

    private double Interval(in RemoteCommandEvent e) => e.IntervalSeconds > 0 ? e.IntervalSeconds : _skipInterval;

    private void SeekAndPublish(double seconds)
    {
        double duration = _player.DurationSeconds;
        double target = Math.Max(0.0, duration > 0 ? Math.Min(seconds, duration) : seconds);
        _player.Seek(target);
        Publish();
    }
}
