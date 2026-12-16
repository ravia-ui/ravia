namespace Ravia.Audio.Web;

/// <summary>
/// Browser <see cref="IAudioSession"/> coordinating page visibility interruptions and route changes.
/// </summary>
public sealed class BrowserAudioSession : IAudioSession
{
    private readonly WebAudioOptions _options;
    private readonly Action<AudioInterruption> _dispatchInterruption;

    internal BrowserAudioSession(WebAudioOptions options, Action<AudioInterruption> dispatchInterruption)
    {
        _options = options;
        _dispatchInterruption = dispatchInterruption;
    }

    /// <inheritdoc />
    public AudioSessionCategory Category { get; private set; } = AudioSessionCategory.SoloAmbient;

    /// <inheritdoc />
    public bool IsActive { get; private set; }

    /// <inheritdoc />
    public AudioOutputPort CurrentOutput { get; private set; } = AudioOutputPort.BuiltInSpeaker;

    /// <inheritdoc />
    public event Action<AudioInterruption>? Interrupted;

    /// <inheritdoc />
    public event Action<AudioRouteChange>? RouteChanged;

    /// <inheritdoc />
    public ValueTask<bool> ActivateAsync(
        AudioSessionCategory category,
        AudioSessionOptions options = AudioSessionOptions.None,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _ = options;
        Category = category;
        IsActive = true;
        return ValueTask.FromResult(true);
    }

    /// <inheritdoc />
    public void Deactivate() => IsActive = false;

    internal void OnVisibilityOrRoute(int eventKind, int detail)
    {
        _ = detail;
        if (eventKind == 1)
        {
            if (_options.PauseOnPageHidden)
            {
                var began = new AudioInterruption(AudioInterruptionKind.Began);
                _dispatchInterruption(began);
                Interrupted?.Invoke(began);
            }
        }
        else if (eventKind == 0)
        {
            if (_options.PauseOnPageHidden)
            {
                var ended = new AudioInterruption(AudioInterruptionKind.Ended, ShouldResume: true);
                _dispatchInterruption(ended);
                Interrupted?.Invoke(ended);
            }
        }
        else if (eventKind == 2)
        {
            var route = new AudioRouteChange(AudioRouteChangeReason.OldDeviceUnavailable, CurrentOutput);
            RouteChanged?.Invoke(route);
        }
    }
}

/// <summary>
/// Browser <see cref="INowPlaying"/> adapter over <c>navigator.mediaSession</c>, coordinated via the shared
/// <c>__raviaMediaSessionOwner</c> token and compatible with <see cref="NowPlayingBinder"/>.
/// </summary>
public sealed class BrowserNowPlaying : INowPlaying
{
    private readonly IWebAudioInterop _interop;
    private readonly WebAudioOptions _options;
    private RemoteCommands _enabledCommands;
    private IAudioPlayer? _boundPlayer;

    internal BrowserNowPlaying(IWebAudioInterop interop, WebAudioOptions options)
    {
        _interop = interop;
        _options = options;
    }

    /// <inheritdoc />
    public bool IsSupported => _options.EnableMediaSession && _interop.IsMediaSessionSupported;

    /// <inheritdoc />
    public RemoteCommands EnabledCommands
    {
        get => _enabledCommands;
        set
        {
            _enabledCommands = value;
            if (IsSupported)
            {
                _interop.SetNowPlayingCommands((int)value);
            }
        }
    }

    /// <summary>The primary player currently bound via <see cref="BindPlayer"/>, or <c>null</c>.</summary>
    public IAudioPlayer? BoundPlayer => _boundPlayer;

    /// <inheritdoc />
    public event Action<RemoteCommandEvent>? CommandReceived;

    /// <inheritdoc />
    public void BindPlayer(IAudioPlayer? player) => _boundPlayer = player;

    /// <inheritdoc />
    public void Update(in NowPlayingInfo info)
    {
        if (!IsSupported)
        {
            return;
        }

        _interop.SetNowPlayingMetadata(
            info.Title ?? string.Empty,
            info.Artist,
            info.Album,
            info.ArtworkPath,
            info.DurationSeconds,
            info.ElapsedSeconds,
            info.PlaybackRate);
    }

    /// <inheritdoc />
    public void Clear()
    {
        if (!IsSupported)
        {
            return;
        }

        _interop.ClearNowPlaying();
    }

    internal void OnRemoteCommand(int commandBits, double numericArg)
    {
        RemoteCommands cmd = (RemoteCommands)commandBits;
        if ((_enabledCommands & cmd) == 0)
        {
            // Map Play/Pause to TogglePlayPause when caller enabled TogglePlayPause only.
            if ((cmd is RemoteCommands.Play or RemoteCommands.Pause) &&
                (_enabledCommands & RemoteCommands.TogglePlayPause) != 0)
            {
                cmd = RemoteCommands.TogglePlayPause;
            }
            else
            {
                return;
            }
        }

        RemoteCommandEvent ev = cmd switch
        {
            RemoteCommands.ChangePlaybackPosition => new RemoteCommandEvent(cmd, PositionSeconds: Math.Max(0.0, numericArg)),
            RemoteCommands.SkipForward or RemoteCommands.SkipBackward => new RemoteCommandEvent(cmd, IntervalSeconds: numericArg),
            _ => new RemoteCommandEvent(cmd),
        };
        CommandReceived?.Invoke(ev);
    }
}
