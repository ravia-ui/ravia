namespace Ravia.Audio;

/// <summary>Opaque handle of a sound effect loaded through <see cref="ISoundEffects.LoadAsync"/> (a blittable value, never boxed).</summary>
/// <param name="Value">Adapter-assigned positive clip id; <c>0</c> is <see cref="None"/>.</param>
public readonly record struct SoundEffectId(int Value)
{
    /// <summary>The empty id returned by failed loads; <see cref="ISoundEffects.Play"/> returns <c>false</c> for it.</summary>
    public static SoundEffectId None => default;

    /// <summary><c>true</c> when this id refers to a loaded clip slot (<see cref="Value"/> &gt; 0).</summary>
    public bool IsValid => Value > 0;
}

/// <summary>Outcome of <see cref="ISoundEffects.LoadAsync"/>.</summary>
public enum SoundEffectLoadStatus : byte
{
    /// <summary>The clip was decoded and is ready for <see cref="ISoundEffects.Play"/>.</summary>
    Loaded = 0,

    /// <summary>The file does not exist (or the source is not a local file).</summary>
    NotFound = 1,

    /// <summary>The platform decoder rejected the file format.</summary>
    UnsupportedFormat = 2,

    /// <summary>The decoded clip exceeds the platform budget (Android <c>SoundPool</c>: ~1 MiB decoded PCM).</summary>
    TooLarge = 3,

    /// <summary>Loading failed for another reason.</summary>
    Failed = 4,

    /// <summary>Sound effects are not available on this host.</summary>
    Unsupported = 5,
}

/// <summary>Result of <see cref="ISoundEffects.LoadAsync"/>.</summary>
/// <param name="Status">Load outcome.</param>
/// <param name="Id">Clip handle; <see cref="SoundEffectId.None"/> unless <see cref="Status"/> is <see cref="SoundEffectLoadStatus.Loaded"/>.</param>
public readonly record struct SoundEffectLoadResult(SoundEffectLoadStatus Status, SoundEffectId Id)
{
    /// <summary><c>true</c> when the clip is loaded.</summary>
    public bool Succeeded => Status == SoundEffectLoadStatus.Loaded && Id.IsValid;
}

/// <summary>What <see cref="ISoundEffects.Play"/> does when every voice is busy.</summary>
public enum SoundEffectVoicePolicy : byte
{
    /// <summary>Refuse the new sound (<see cref="ISoundEffects.Play"/> returns <c>false</c>). The default.</summary>
    RejectNew = 0,

    /// <summary>Stop the oldest playing voice and reuse it.</summary>
    StealOldest = 1,
}

/// <summary>Streaming player state (values are mirrored by the Swift and Android adapters).</summary>
public enum AudioPlayerState : byte
{
    /// <summary>No media is open.</summary>
    Idle = 0,

    /// <summary><see cref="IAudioPlayer.OpenAsync"/> is preparing the media.</summary>
    Opening = 1,

    /// <summary>Media is prepared and paused at the start (or after <see cref="IAudioPlayer.Stop"/>).</summary>
    Ready = 2,

    /// <summary>Audio is playing.</summary>
    Playing = 3,

    /// <summary>Playback is requested but stalled waiting for data.</summary>
    Buffering = 4,

    /// <summary>Playback is paused.</summary>
    Paused = 5,

    /// <summary>Playback reached the end (never raised while <see cref="IAudioPlayer.Loop"/> is set).</summary>
    Ended = 6,

    /// <summary>Opening or playback failed; see <see cref="IAudioPlayer.LastError"/>.</summary>
    Failed = 7,
}

/// <summary>Error reported by a streaming player.</summary>
/// <param name="Code">Platform error code (<c>AVPlayerItem.error.code</c> / <c>MediaPlayer</c> <c>what</c>/<c>extra</c>).</param>
/// <param name="Message">Human-readable description.</param>
public readonly record struct AudioPlayerError(int Code, string Message);

/// <summary>Options for <see cref="IAudioService.CreatePlayer"/>.</summary>
/// <param name="PositionUpdateInterval">
/// <see cref="IAudioPlayer.PositionChanged"/> period while playing (default/zero: 250 ms; clamped to 50 ms–5 s).
/// Ticks never run unless the player is <see cref="AudioPlayerState.Playing"/>.
/// </param>
public readonly record struct AudioPlayerOptions(TimeSpan PositionUpdateInterval = default)
{
    /// <summary>Default position tick period.</summary>
    public static readonly TimeSpan DefaultPositionUpdateInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>Effective tick period after defaulting and clamping.</summary>
    public TimeSpan EffectivePositionUpdateInterval =>
        PositionUpdateInterval <= TimeSpan.Zero
            ? DefaultPositionUpdateInterval
            : TimeSpan.FromMilliseconds(Math.Clamp(PositionUpdateInterval.TotalMilliseconds, 50.0, 5000.0));
}

/// <summary>Platform audio session category (iOS <c>AVAudioSession</c>; Android maps to an audio-focus gain type).</summary>
public enum AudioSessionCategory : byte
{
    /// <summary>Mixes with other audio and respects the silent switch (iOS default for apps is <see cref="SoloAmbient"/>).</summary>
    Ambient = 0,

    /// <summary>Silences other audio and respects the silent switch.</summary>
    SoloAmbient = 1,

    /// <summary>Media playback: ignores the silent switch, allows background audio with <c>UIBackgroundModes=audio</c>.</summary>
    Playback = 2,

    /// <summary>Recording only.</summary>
    Record = 3,

    /// <summary>Simultaneous playback and recording.</summary>
    PlayAndRecord = 4,
}

/// <summary>Category options passed to <see cref="IAudioSession.ActivateAsync"/>.</summary>
[Flags]
public enum AudioSessionOptions : byte
{
    /// <summary>No options.</summary>
    None = 0,

    /// <summary>Mix with other apps' audio.</summary>
    MixWithOthers = 1,

    /// <summary>Lower other apps' audio while active (Android: transient-may-duck focus).</summary>
    DuckOthers = 2,

    /// <summary>Allow Bluetooth hands-free routes (record categories).</summary>
    AllowBluetooth = 4,

    /// <summary>Route to the loudspeaker instead of the receiver (<see cref="AudioSessionCategory.PlayAndRecord"/>).</summary>
    DefaultToSpeaker = 8,
}

/// <summary>Current audio output route.</summary>
public enum AudioOutputPort : byte
{
    /// <summary>Unknown or not reported.</summary>
    Unknown = 0,

    /// <summary>Built-in loudspeaker.</summary>
    BuiltInSpeaker = 1,

    /// <summary>Built-in earpiece receiver.</summary>
    BuiltInReceiver = 2,

    /// <summary>Wired headphones or headset.</summary>
    Headphones = 3,

    /// <summary>Bluetooth A2DP/LE/HFP.</summary>
    Bluetooth = 4,

    /// <summary>AirPlay.</summary>
    AirPlay = 5,

    /// <summary>HDMI / DisplayPort.</summary>
    Hdmi = 6,

    /// <summary>USB audio.</summary>
    Usb = 7,

    /// <summary>CarPlay / car audio.</summary>
    CarAudio = 8,
}

/// <summary>Phase of an audio interruption (phone call, Siri, another app taking audio focus).</summary>
public enum AudioInterruptionKind : byte
{
    /// <summary>The interruption began; playback should pause.</summary>
    Began = 0,

    /// <summary>The interruption ended; resume only when <see cref="AudioInterruption.ShouldResume"/> is set.</summary>
    Ended = 1,

    /// <summary>Another app asked to lower our volume temporarily (Android transient-can-duck).</summary>
    Duck = 2,
}

/// <summary>An audio interruption raised by <see cref="IAudioSession.Interrupted"/>.</summary>
/// <param name="Kind">Began / ended / duck.</param>
/// <param name="ShouldResume">For <see cref="AudioInterruptionKind.Ended"/>: the OS suggests resuming.</param>
/// <param name="WasSuspended">iOS: the "began" notification was for an app suspension, not a real interruption (ignored).</param>
public readonly record struct AudioInterruption(AudioInterruptionKind Kind, bool ShouldResume = false, bool WasSuspended = false);

/// <summary>Why the audio route changed.</summary>
public enum AudioRouteChangeReason : byte
{
    /// <summary>Unknown reason.</summary>
    Unknown = 0,

    /// <summary>A new output (headphones, Bluetooth) became available.</summary>
    NewDeviceAvailable = 1,

    /// <summary>The previous output went away (headphones unplugged; Android <c>ACTION_AUDIO_BECOMING_NOISY</c>). Playback pauses.</summary>
    OldDeviceUnavailable = 2,

    /// <summary>The session category changed.</summary>
    CategoryChange = 3,

    /// <summary>The route was overridden.</summary>
    Override = 4,

    /// <summary>The hardware configuration changed (sample rate, channel count).</summary>
    ConfigurationChange = 5,
}

/// <summary>An audio route change raised by <see cref="IAudioSession.RouteChanged"/>.</summary>
/// <param name="Reason">Why the route changed.</param>
/// <param name="NewOutput">The output after the change.</param>
public readonly record struct AudioRouteChange(AudioRouteChangeReason Reason, AudioOutputPort NewOutput = AudioOutputPort.Unknown);

/// <summary>Lock-screen / Control Center / media-key commands (flags; a single flag identifies one command).</summary>
[Flags]
public enum RemoteCommands : ushort
{
    /// <summary>No commands.</summary>
    None = 0,

    /// <summary>Play.</summary>
    Play = 1,

    /// <summary>Pause.</summary>
    Pause = 2,

    /// <summary>Toggle play/pause (headset button, media key).</summary>
    TogglePlayPause = 4,

    /// <summary>Stop.</summary>
    Stop = 8,

    /// <summary>Next track.</summary>
    NextTrack = 16,

    /// <summary>Previous track.</summary>
    PreviousTrack = 32,

    /// <summary>Skip forward by <see cref="RemoteCommandEvent.IntervalSeconds"/>.</summary>
    SkipForward = 64,

    /// <summary>Skip backward by <see cref="RemoteCommandEvent.IntervalSeconds"/>.</summary>
    SkipBackward = 128,

    /// <summary>Scrub to <see cref="RemoteCommandEvent.PositionSeconds"/>.</summary>
    ChangePlaybackPosition = 256,

    /// <summary>The transport set used by <see cref="NowPlayingBinder"/> by default.</summary>
    Transport = Play | Pause | TogglePlayPause | Stop | ChangePlaybackPosition | SkipForward | SkipBackward,
}

/// <summary>A remote command raised by <see cref="INowPlaying.CommandReceived"/> on the UI thread.</summary>
/// <param name="Command">The single command flag.</param>
/// <param name="PositionSeconds">Target position for <see cref="RemoteCommands.ChangePlaybackPosition"/>.</param>
/// <param name="IntervalSeconds">Skip interval for <see cref="RemoteCommands.SkipForward"/>/<see cref="RemoteCommands.SkipBackward"/>.</param>
public readonly record struct RemoteCommandEvent(RemoteCommands Command, double PositionSeconds = 0, double IntervalSeconds = 0);

/// <summary>Metadata shown by the OS Now Playing surfaces (iOS lock screen / Control Center, macOS menu bar).</summary>
/// <param name="Title">Track title.</param>
/// <param name="Artist">Optional artist.</param>
/// <param name="Album">Optional album.</param>
/// <param name="DurationSeconds">Track duration (<c>0</c> for live streams).</param>
/// <param name="ElapsedSeconds">Elapsed playback time at <see cref="PlaybackRate"/>.</param>
/// <param name="PlaybackRate">Current rate (<c>0</c> = paused, <c>1</c> = playing).</param>
/// <param name="ArtworkPath">Optional local image file for artwork.</param>
public readonly record struct NowPlayingInfo(
    string Title,
    string? Artist = null,
    string? Album = null,
    double DurationSeconds = 0,
    double ElapsedSeconds = 0,
    float PlaybackRate = 0f,
    string? ArtworkPath = null);

/// <summary>PCM sample encoding for microphone capture.</summary>
public enum AudioSampleFormat : byte
{
    /// <summary>Signed 16-bit little-endian integers (the default).</summary>
    Int16 = 0,

    /// <summary>32-bit IEEE float in [-1, 1].</summary>
    Float32 = 1,
}

/// <summary>Microphone capture options (zero values select the defaults).</summary>
/// <param name="SampleRate">Requested sample rate in Hz (default 48,000; the adapter reports the actual rate per buffer).</param>
/// <param name="Channels">1 (mono, default) or 2.</param>
/// <param name="Format">Sample encoding (default <see cref="AudioSampleFormat.Int16"/>).</param>
/// <param name="BufferFrames">Frames per delivered buffer (default 1,024; clamped to 128–8,192).</param>
public readonly record struct AudioCaptureOptions(
    int SampleRate = 48000,
    int Channels = 1,
    AudioSampleFormat Format = AudioSampleFormat.Int16,
    int BufferFrames = 1024)
{
    /// <summary>Returns a copy with defaults applied and values clamped to the supported ranges.</summary>
    public AudioCaptureOptions Normalize() => new(
        SampleRate <= 0 ? 48000 : Math.Clamp(SampleRate, 8000, 192000),
        Channels == 2 ? 2 : 1,
        Format == AudioSampleFormat.Float32 ? AudioSampleFormat.Float32 : AudioSampleFormat.Int16,
        BufferFrames <= 0 ? 1024 : Math.Clamp(BufferFrames, 128, 8192));

    /// <summary>Bytes per sample of <paramref name="format"/>.</summary>
    public static int BytesPerSample(AudioSampleFormat format) => format == AudioSampleFormat.Float32 ? 4 : 2;
}

/// <summary>Microphone capture state.</summary>
public enum AudioCaptureState : byte
{
    /// <summary>Not capturing.</summary>
    Idle = 0,

    /// <summary>Permission/arbitration/engine start in progress.</summary>
    Starting = 1,

    /// <summary>PCM buffers are being delivered to the sink.</summary>
    Streaming = 2,

    /// <summary>The capture engine failed or was interrupted.</summary>
    Failed = 3,
}

/// <summary>Result of <see cref="IAudioCapture.StartStreamAsync"/>.</summary>
public enum AudioCaptureStatus : byte
{
    /// <summary>Streaming started.</summary>
    Started = 0,

    /// <summary>The user or policy denied microphone access.</summary>
    PermissionDenied = 1,

    /// <summary>No microphone (or capture is unsupported on this host).</summary>
    Unavailable = 2,

    /// <summary>Another Ravia client owns the microphone (camera recording with audio, or a capture already running).</summary>
    Busy = 3,

    /// <summary>The engine failed to start.</summary>
    Failed = 4,
}

/// <summary>Describes one PCM buffer delivered to <see cref="IAudioCaptureSink.OnBuffer"/>.</summary>
/// <param name="FrameCount">Frames in the buffer.</param>
/// <param name="Channels">Interleaved channel count.</param>
/// <param name="SampleRate">Actual sample rate in Hz.</param>
/// <param name="Format">Sample encoding.</param>
/// <param name="TimestampNanoseconds">Host-clock capture timestamp in nanoseconds (<c>0</c> when unknown).</param>
/// <param name="Sequence">Monotonic buffer counter for this stream (gaps reveal drops).</param>
public readonly record struct AudioBufferInfo(
    int FrameCount,
    int Channels,
    int SampleRate,
    AudioSampleFormat Format,
    long TimestampNanoseconds,
    long Sequence)
{
    /// <summary>Total bytes = frames × channels × bytes-per-sample.</summary>
    public int ByteCount => FrameCount * Channels * AudioCaptureOptions.BytesPerSample(Format);
}
