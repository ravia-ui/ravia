namespace Ravia.Audio;

/// <summary>
/// Entry point of <c>Ravia.Audio</c>, registered on the bridge by <c>UseAudio()</c> plus a platform adapter
/// (<c>UseAppleAudio()</c> / <c>UseAndroidAudio()</c>) and resolved with <see cref="RaviaAudioPluginExtensions.GetAudio"/>.
/// </summary>
/// <remarks>
/// Threading: every member is called from the UI thread unless stated otherwise. All events are raised on the UI thread
/// and wake the demand-driven frame loop. Only <see cref="IAudioCaptureSink.OnBuffer"/> runs on an audio thread; it must use
/// <see cref="AudioUiNotifier.Signal"/> (never <c>StateHasChanged</c>) to refresh UI.
/// </remarks>
public interface IAudioService
{
    /// <summary><c>true</c> when a platform audio adapter is available.</summary>
    bool IsSupported { get; }

    /// <summary>Audio session / audio focus (iOS <c>AVAudioSession</c>, Android <c>AudioFocusRequest</c>, macOS no-op).</summary>
    IAudioSession Session { get; }

    /// <summary>Short, pre-decoded UI sound effects with bounded polyphony.</summary>
    ISoundEffects SoundEffects { get; }

    /// <summary>OS Now Playing surfaces and remote commands (iOS/macOS <c>MPNowPlayingInfoCenter</c> and Android <c>MediaSession</c> foreground service).</summary>
    INowPlaying NowPlaying { get; }

    /// <summary>Microphone PCM capture.</summary>
    IAudioCapture Microphone { get; }

    /// <summary>Creates a streaming player (HLS / progressive MP3/AAC/OGG/WAV, local files). Dispose it when done.</summary>
    IAudioPlayer CreatePlayer(in AudioPlayerOptions options = default);

    /// <summary>
    /// Creates a coalescing audio-thread → UI notifier: <see cref="AudioUiNotifier.Signal"/> posts at most one pending
    /// <paramref name="onUiThread"/>(<paramref name="owner"/>) call, at most ~30 times per second. Pass a <c>static</c> lambda.
    /// </summary>
    AudioUiNotifier CreateUiNotifier(object owner, Action<object> onUiThread);
}

/// <summary>Short UI sound effects (taps, ticks, confirmations) decoded once and played with bounded polyphony.</summary>
public interface ISoundEffects
{
    /// <summary>Maximum simultaneous voices.</summary>
    int MaxPolyphony { get; }

    /// <summary>Voices currently playing (Android estimates from clip durations).</summary>
    int ActiveVoices { get; }

    /// <summary>Decodes a local clip (<see cref="AudioClipSource.FromFile"/> / <c>file://</c>). Call off the hot path.</summary>
    ValueTask<SoundEffectLoadResult> LoadAsync(AudioClipSource source, CancellationToken ct = default);

    /// <summary>
    /// Plays a loaded clip (0 B, non-blocking). Returns <c>false</c> when <paramref name="id"/> is not loaded or every voice is
    /// busy under <see cref="SoundEffectVoicePolicy.RejectNew"/>. <paramref name="volume"/> is 0–1; <paramref name="rate"/> 0.5–2.
    /// </summary>
    bool Play(SoundEffectId id, float volume = 1f, float rate = 1f);

    /// <summary>Stops every playing voice.</summary>
    void StopAll();

    /// <summary>Releases a loaded clip.</summary>
    void Unload(SoundEffectId id);
}

/// <summary>A streaming audio player. Events are raised on the UI thread.</summary>
public interface IAudioPlayer : IDisposable
{
    /// <summary>Current state.</summary>
    AudioPlayerState State { get; }

    /// <summary>Current position in seconds.</summary>
    double PositionSeconds { get; }

    /// <summary>Duration in seconds (<c>0</c> while unknown or for live streams).</summary>
    double DurationSeconds { get; }

    /// <summary>Volume 0–1.</summary>
    float Volume { get; set; }

    /// <summary>Playback rate (0.5–2).</summary>
    float Rate { get; set; }

    /// <summary>Restart at the end instead of entering <see cref="AudioPlayerState.Ended"/>.</summary>
    bool Loop { get; set; }

    /// <summary>The last error, or <c>null</c>.</summary>
    AudioPlayerError? LastError { get; }

    /// <summary>Opens <paramref name="source"/>; completes with <c>true</c> once <see cref="AudioPlayerState.Ready"/>.</summary>
    ValueTask<bool> OpenAsync(AudioMediaSource source, CancellationToken ct = default);

    /// <summary>Starts or resumes playback (iOS activates the session first unless the app already did).</summary>
    void Play();

    /// <summary>Pauses playback.</summary>
    void Pause();

    /// <summary>Stops playback and rewinds to the start (<see cref="AudioPlayerState.Ready"/>).</summary>
    void Stop();

    /// <summary>Seeks to <paramref name="seconds"/>.</summary>
    void Seek(double seconds);

    /// <summary>Raised on the UI thread when <see cref="State"/> changes.</summary>
    event Action<AudioPlayerState>? StateChanged;

    /// <summary>Raised on the UI thread every <see cref="AudioPlayerOptions.EffectivePositionUpdateInterval"/>, only while playing.</summary>
    event Action<double>? PositionChanged;
}

/// <summary>Audio session (iOS <c>AVAudioSession</c>) or audio focus (Android). macOS has a no-op session.</summary>
public interface IAudioSession
{
    /// <summary>The category last activated through this API.</summary>
    AudioSessionCategory Category { get; }

    /// <summary><c>true</c> after a successful <see cref="ActivateAsync"/> (until <see cref="Deactivate"/>).</summary>
    bool IsActive { get; }

    /// <summary>Current output route.</summary>
    AudioOutputPort CurrentOutput { get; }

    /// <summary>Sets the category and activates the session (Android: requests audio focus).</summary>
    ValueTask<bool> ActivateAsync(AudioSessionCategory category, AudioSessionOptions options = AudioSessionOptions.None, CancellationToken ct = default);

    /// <summary>Deactivates the session (Android: abandons audio focus).</summary>
    void Deactivate();

    /// <summary>Raised on the UI thread for interruptions and audio-focus changes.</summary>
    event Action<AudioInterruption>? Interrupted;

    /// <summary>Raised on the UI thread when the output route changes.</summary>
    event Action<AudioRouteChange>? RouteChanged;
}

/// <summary>OS Now Playing metadata and remote commands (lock screen, Control Center, Android MediaSession, media keys).</summary>
public interface INowPlaying
{
    /// <summary><c>true</c> on iOS, macOS, and Android hosts with an active audio service; <c>false</c> on unsupported hosts.</summary>
    bool IsSupported { get; }

    /// <summary>Remote commands the OS should offer.</summary>
    RemoteCommands EnabledCommands { get; set; }

    /// <summary>
    /// Associates or clears the primary <see cref="IAudioPlayer"/> managed by this Now Playing session
    /// so platform background policies keep only the bound player active in the background while unbound
    /// players still honor <c>PauseOnBackground</c>.
    /// </summary>
    void BindPlayer(IAudioPlayer? player)
    {
        _ = player;
    }

    /// <summary>Publishes metadata.</summary>
    void Update(in NowPlayingInfo info);

    /// <summary>Clears the Now Playing entry.</summary>
    void Clear();

    /// <summary>Raised on the UI thread for enabled remote commands.</summary>
    event Action<RemoteCommandEvent>? CommandReceived;
}

/// <summary>Microphone PCM capture (no record-to-file in this release).</summary>
public interface IAudioCapture
{
    /// <summary>Current state.</summary>
    AudioCaptureState State { get; }

    /// <summary>Peak/RMS level of the latest buffer (lock-free reads from any thread).</summary>
    AudioLevelMeter Level { get; }

    /// <summary>
    /// Requests permission, acquires the shared microphone (<c>MicrophoneArbiter</c>) and starts streaming PCM to
    /// <paramref name="sink"/> on an audio thread.
    /// </summary>
    ValueTask<AudioCaptureStatus> StartStreamAsync(AudioCaptureOptions options, IAudioCaptureSink sink, CancellationToken ct = default);

    /// <summary>Stops streaming and releases the microphone.</summary>
    ValueTask StopAsync(CancellationToken ct = default);

    /// <summary>Raised on the UI thread when <see cref="State"/> changes.</summary>
    event Action<AudioCaptureState>? StateChanged;
}

/// <summary>Receives microphone PCM on the audio thread.</summary>
public interface IAudioCaptureSink
{
    /// <summary>
    /// Called on the audio thread with interleaved PCM over native memory that is only valid during the call.
    /// Must not allocate, block, or call <c>StateHasChanged</c>; use <see cref="AudioUiNotifier.Signal"/> for UI refreshes.
    /// Exceptions are swallowed by <see cref="AudioCaptureDispatcher"/>.
    /// </summary>
    void OnBuffer(ReadOnlySpan<byte> interleavedPcm, in AudioBufferInfo info);
}
