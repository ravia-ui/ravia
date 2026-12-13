namespace Ravia.Audio;

/// <summary>
/// Allocation-free fallback returned by <see cref="RaviaAudioPluginExtensions.GetAudio"/> when no audio adapter is
/// registered (desktop Windows/Linux, Web, or apps that never called <c>UseAudio()</c>). Every operation is a safe no-op.
/// </summary>
public sealed class UnsupportedAudioService : IAudioService
{
    private UnsupportedAudioService()
    {
    }

    /// <summary>Shared instance.</summary>
    public static UnsupportedAudioService Instance { get; } = new();

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public IAudioSession Session => UnsupportedAudioSession.Instance;

    /// <inheritdoc />
    public ISoundEffects SoundEffects => UnsupportedSoundEffects.Instance;

    /// <inheritdoc />
    public INowPlaying NowPlaying => UnsupportedNowPlaying.Instance;

    /// <inheritdoc />
    public IAudioCapture Microphone => UnsupportedAudioCapture.Instance;

    /// <inheritdoc />
    public IAudioPlayer CreatePlayer(in AudioPlayerOptions options = default) => new UnsupportedAudioPlayer();

    /// <inheritdoc />
    public AudioUiNotifier CreateUiNotifier(object owner, Action<object> onUiThread) =>
        new(owner, onUiThread, new AudioMainThread().Post);
}

/// <summary>No-op <see cref="IAudioSession"/>.</summary>
public sealed class UnsupportedAudioSession : IAudioSession
{
    private UnsupportedAudioSession()
    {
    }

    /// <summary>Shared instance.</summary>
    public static UnsupportedAudioSession Instance { get; } = new();

    /// <inheritdoc />
    public AudioSessionCategory Category => AudioSessionCategory.SoloAmbient;

    /// <inheritdoc />
    public bool IsActive => false;

    /// <inheritdoc />
    public AudioOutputPort CurrentOutput => AudioOutputPort.Unknown;

    /// <inheritdoc />
    public event Action<AudioInterruption>? Interrupted
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public event Action<AudioRouteChange>? RouteChanged
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public ValueTask<bool> ActivateAsync(AudioSessionCategory category, AudioSessionOptions options = AudioSessionOptions.None, CancellationToken ct = default) =>
        ValueTask.FromResult(false);

    /// <inheritdoc />
    public void Deactivate()
    {
    }
}

/// <summary>No-op <see cref="ISoundEffects"/>: loads report <see cref="SoundEffectLoadStatus.Unsupported"/>, plays return <c>false</c>.</summary>
public sealed class UnsupportedSoundEffects : ISoundEffects
{
    private UnsupportedSoundEffects()
    {
    }

    /// <summary>Shared instance.</summary>
    public static UnsupportedSoundEffects Instance { get; } = new();

    /// <inheritdoc />
    public int MaxPolyphony => 0;

    /// <inheritdoc />
    public int ActiveVoices => 0;

    /// <inheritdoc />
    public ValueTask<SoundEffectLoadResult> LoadAsync(AudioClipSource source, CancellationToken ct = default) =>
        ValueTask.FromResult(new SoundEffectLoadResult(SoundEffectLoadStatus.Unsupported, SoundEffectId.None));

    /// <inheritdoc />
    public bool Play(SoundEffectId id, float volume = 1f, float rate = 1f) => false;

    /// <inheritdoc />
    public void StopAll()
    {
    }

    /// <inheritdoc />
    public void Unload(SoundEffectId id)
    {
    }
}

/// <summary>No-op <see cref="INowPlaying"/> (<see cref="IsSupported"/> is <c>false</c>).</summary>
public sealed class UnsupportedNowPlaying : INowPlaying
{
    private UnsupportedNowPlaying()
    {
    }

    /// <summary>Shared instance.</summary>
    public static UnsupportedNowPlaying Instance { get; } = new();

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public RemoteCommands EnabledCommands
    {
        get => RemoteCommands.None;
        set { }
    }

    /// <inheritdoc />
    public event Action<RemoteCommandEvent>? CommandReceived
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public void Update(in NowPlayingInfo info)
    {
    }

    /// <inheritdoc />
    public void Clear()
    {
    }
}

/// <summary>No-op <see cref="IAudioCapture"/>: <see cref="StartStreamAsync"/> returns <see cref="AudioCaptureStatus.Unavailable"/>.</summary>
public sealed class UnsupportedAudioCapture : IAudioCapture
{
    private UnsupportedAudioCapture()
    {
    }

    /// <summary>Shared instance.</summary>
    public static UnsupportedAudioCapture Instance { get; } = new();

    /// <inheritdoc />
    public AudioCaptureState State => AudioCaptureState.Idle;

    /// <inheritdoc />
    public AudioLevelMeter Level { get; } = new();

    /// <inheritdoc />
    public event Action<AudioCaptureState>? StateChanged
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public ValueTask<AudioCaptureStatus> StartStreamAsync(AudioCaptureOptions options, IAudioCaptureSink sink, CancellationToken ct = default) =>
        ValueTask.FromResult(AudioCaptureStatus.Unavailable);

    /// <inheritdoc />
    public ValueTask StopAsync(CancellationToken ct = default) => ValueTask.CompletedTask;
}

/// <summary>No-op <see cref="IAudioPlayer"/>: opening fails and the player stays <see cref="AudioPlayerState.Idle"/>.</summary>
public sealed class UnsupportedAudioPlayer : IAudioPlayer
{
    /// <inheritdoc />
    public AudioPlayerState State => AudioPlayerState.Idle;

    /// <inheritdoc />
    public double PositionSeconds => 0;

    /// <inheritdoc />
    public double DurationSeconds => 0;

    /// <inheritdoc />
    public float Volume { get; set; } = 1f;

    /// <inheritdoc />
    public float Rate { get; set; } = 1f;

    /// <inheritdoc />
    public bool Loop { get; set; }

    /// <inheritdoc />
    public AudioPlayerError? LastError => new AudioPlayerError(-1, "Audio playback is not supported on this host.");

    /// <inheritdoc />
    public event Action<AudioPlayerState>? StateChanged
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public event Action<double>? PositionChanged
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public ValueTask<bool> OpenAsync(AudioMediaSource source, CancellationToken ct = default) => ValueTask.FromResult(false);

    /// <inheritdoc />
    public void Play()
    {
    }

    /// <inheritdoc />
    public void Pause()
    {
    }

    /// <inheritdoc />
    public void Stop()
    {
    }

    /// <inheritdoc />
    public void Seek(double seconds)
    {
    }

    /// <inheritdoc />
    public void Dispose()
    {
    }
}
