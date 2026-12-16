using Ravia.Web;

namespace Ravia.Audio.Web;

/// <summary>Configuration options for <c>Ravia.Audio.Web</c>.</summary>
public sealed class WebAudioOptions
{
    /// <summary>Maximum simultaneous sound-effect voices (default <c>8</c>, clamped to <c>1..32</c>).</summary>
    public int MaxPolyphony { get; set; } = 8;

    /// <summary>Policy when every sound-effect voice is busy (default <see cref="SoundEffectVoicePolicy.RejectNew"/>).</summary>
    public SoundEffectVoicePolicy VoicePolicy { get; set; } = SoundEffectVoicePolicy.RejectNew;

    /// <summary>Idle duration after the last sound-effect finishes before suspending <c>AudioContext</c> (default 2 s).</summary>
    public TimeSpan SoundEffectIdleTimeout { get; set; } = SfxEngineIdlePolicy.DefaultIdleTimeout;

    /// <summary>Automatically calls <c>AudioContext.resume()</c> when playing sound effects (default <c>true</c>).</summary>
    public bool AutoResumeAudioContextOnPlay { get; set; } = true;

    /// <summary>Publishes Now Playing metadata and action handlers to <c>navigator.mediaSession</c> (default <c>true</c>).</summary>
    public bool EnableMediaSession { get; set; } = true;

    /// <summary>When <c>true</c>, pauses active streaming players on <c>document.visibilitychange</c> hidden (default <c>false</c>).</summary>
    public bool PauseOnPageHidden { get; set; }

    /// <summary>Optional decoded PCM budget per sound-effect clip in bytes (defaults to <see cref="SoundClipBudget.DefaultBudgetBytes"/>).</summary>
    public long MaxSoundClipDecodedBytes { get; set; } = SoundClipBudget.DefaultBudgetBytes;
}

/// <summary>Helpers for constructing browser-fetchable <see cref="AudioClipSource"/> values without editing <c>Ravia.Audio</c>.</summary>
public static class WebAudioClipSource
{
    /// <summary>
    /// Creates an <see cref="AudioClipSource"/> from a relative URL, <c>asset://</c> URI, <c>https://</c> URL,
    /// or <c>data:audio/...</c> URI for <see cref="ISoundEffects.LoadAsync"/> on Web.
    /// </summary>
    public static AudioClipSource FromUrl(string url)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        string resolved = url.StartsWith("asset://", StringComparison.OrdinalIgnoreCase)
            ? RaviaWebAssetRegistry.ResolveAssetUrl(url)
            : url;
        return AudioClipSource.FromFile(resolved);
    }
}

/// <summary>Helpers for constructing browser-playable <see cref="AudioMediaSource"/> values from relative or <c>asset://</c> URLs.</summary>
public static class WebAudioMediaSource
{
    internal const string SyntheticOriginPrefix = "https://ravia.local";

    /// <summary>
    /// Creates an <see cref="AudioMediaSource"/> from an absolute <c>http(s)://</c> URL, a relative path
    /// (<c>/audio/track.mp3</c>, <c>_content/...</c>), or a Ravia <c>asset://</c> URI.
    /// </summary>
    public static AudioMediaSource FromUrl(string url, string? baseOrigin = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        string resolved = url.StartsWith("asset://", StringComparison.OrdinalIgnoreCase)
            ? RaviaWebAssetRegistry.ResolveAssetUrl(url)
            : url;

        if (Uri.TryCreate(resolved, UriKind.Absolute, out Uri? abs) &&
            (abs.Scheme == Uri.UriSchemeHttps || abs.Scheme == Uri.UriSchemeHttp || abs.IsFile))
        {
            return AudioMediaSource.FromUri(abs);
        }

        string origin = !string.IsNullOrWhiteSpace(baseOrigin)
            ? baseOrigin.TrimEnd('/')
            : SyntheticOriginPrefix;
        string path = resolved.StartsWith('/') ? resolved : "/" + resolved;
        return AudioMediaSource.FromUri(new Uri(origin + path, UriKind.Absolute));
    }

    internal static string ResolveForBrowserElement(AudioMediaSource source)
    {
        string raw = source.Uri.AbsoluteUri;
        if (raw.StartsWith(SyntheticOriginPrefix + "/", StringComparison.OrdinalIgnoreCase))
        {
            return raw.Substring(SyntheticOriginPrefix.Length);
        }

        return source.IsLocalFile ? source.Uri.LocalPath : raw;
    }
}

/// <summary>Player event discriminants emitted by <see cref="IWebAudioInterop"/>.</summary>
public static class WebAudioPlayerEvents
{
    /// <summary>Playback state changed (<c>arg</c> = <see cref="AudioPlayerState"/>).</summary>
    public const int StateChanged = 1;

    /// <summary>Throttled position update while playing.</summary>
    public const int PositionUpdated = 2;

    /// <summary>Media element error (<c>arg</c> = platform error code).</summary>
    public const int Error = 3;
}

/// <summary>Player control command discriminants passed to <see cref="IWebAudioInterop.ControlPlayer"/>.</summary>
public static class WebAudioPlayerCommands
{
    /// <summary>Start/resume playback.</summary>
    public const int Play = 1;

    /// <summary>Pause playback.</summary>
    public const int Pause = 2;

    /// <summary>Stop and rewind.</summary>
    public const int Stop = 3;

    /// <summary>Seek to position seconds.</summary>
    public const int Seek = 4;

    /// <summary>Set volume <c>[0, 1]</c>.</summary>
    public const int SetVolume = 5;

    /// <summary>Set playback rate <c>[0.5, 2]</c>.</summary>
    public const int SetRate = 6;

    /// <summary>Set loop flag (<c>1</c>/<c>0</c>).</summary>
    public const int SetLoop = 7;
}

/// <summary>
/// Pluggable browser interop seam for <c>Ravia.Audio.Web</c>, implemented by
/// <see cref="BrowserWebAudioInterop"/> (<c>[JSImport]</c>) and <see cref="InMemoryWebAudioInterop"/>.
/// </summary>
public interface IWebAudioInterop : IDisposable
{
    /// <summary>True when Web Audio / HTMLAudioElement is supported.</summary>
    bool IsSupported { get; }

    /// <summary>True when <c>navigator.mediaSession</c> is supported.</summary>
    bool IsMediaSessionSupported { get; }

    /// <summary>Monotonic clock in milliseconds (deterministic in tests).</summary>
    long NowMilliseconds { get; }

    /// <summary>Registers demand-frame wakeup callback invoked after async JS audio events.</summary>
    void SetAfterEventCallback(Action? onAfterEvent);

    /// <summary>Registers primary audio callbacks (strictly <c>&lt;= 3</c> arguments each).</summary>
    void RegisterCallbacks(
        Action<int> onSfxVoiceEnded,
        Action<int, int, int> onPlayerEvent,
        Action<int, double> onRemoteCommand);

    /// <summary>Registers visibility/route and microphone PCM ready callbacks (strictly <c>&lt;= 3</c> arguments each).</summary>
    void RegisterSecondaryCallbacks(
        Action<int, int> onVisibilityOrRoute,
        Action<int, int, int> onMicPcmReady);

    /// <summary>Fetches and decodes a sound-effect clip, returning <c>"statusCode|durationMs"</c>.</summary>
    ValueTask<string> LoadClipAsync(int clipId, string url, long maxDecodedBytes, CancellationToken ct = default);

    /// <summary>Plays a decoded clip on <paramref name="streamId"/> (<c>0 B</c> GC).</summary>
    bool PlayClip(int clipId, int streamId, float volume, float rate, bool autoResume);

    /// <summary>Stops an active SFX voice.</summary>
    void StopStream(int streamId);

    /// <summary>Stops all active SFX voices.</summary>
    void StopAllClips();

    /// <summary>Unloads a decoded SFX clip.</summary>
    void UnloadClip(int clipId);

    /// <summary>Suspends the Web Audio <c>AudioContext</c> when idle (<c>0.0%</c> idle CPU).</summary>
    void SuspendAudioContext();

    /// <summary>Arms a single one-shot timer to suspend the Web Audio <c>AudioContext</c> after <paramref name="delayMilliseconds"/> if no voices remain active.</summary>
    void ScheduleAudioContextIdleSuspend(int delayMilliseconds);

    /// <summary>Resumes the Web Audio <c>AudioContext</c>.</summary>
    void ResumeAudioContext();

    /// <summary>Creates a detached <c>HTMLAudioElement</c> for <paramref name="playerId"/>.</summary>
    bool CreatePlayer(int playerId);

    /// <summary>Loads <paramref name="url"/> into <paramref name="playerId"/>.</summary>
    ValueTask<bool> OpenPlayerAsync(int playerId, string url, int positionIntervalMs, CancellationToken ct = default);

    /// <summary>Dispatches a command (<see cref="WebAudioPlayerCommands"/>) onto <paramref name="playerId"/>.</summary>
    void ControlPlayer(int playerId, int command, double numericArg);

    /// <summary>Copies <c>[positionSeconds, durationSeconds]</c> into <paramref name="destination"/> (<c>0 B</c> GC).</summary>
    bool ReadPlayerMetrics(int playerId, Span<double> destination);

    /// <summary>Disposes <paramref name="playerId"/>.</summary>
    void DisposePlayer(int playerId);

    /// <summary>Publishes metadata to <c>navigator.mediaSession</c> using the <c>'audio'</c> owner token.</summary>
    void SetNowPlayingMetadata(string title, string? artist, string? album, string? artworkUrl, double duration, double elapsed, float rate);

    /// <summary>Enables or clears <c>navigator.mediaSession</c> action handlers.</summary>
    void SetNowPlayingCommands(int commandMask);

    /// <summary>Clears <c>navigator.mediaSession</c> only when owned by <c>'audio'</c>.</summary>
    void ClearNowPlaying();

    /// <summary>Starts microphone capture via static <c>ravia-web-audio-worklet.js</c>, returning <c>"status|sampleRate|channels"</c>.</summary>
    ValueTask<string> StartMicCaptureAsync(int sampleRate, int channels, int formatCode, int bufferFrames, CancellationToken ct = default);

    /// <summary>Copies the latest interleaved PCM bytes into <paramref name="destination"/> via <c>MemoryView</c> (<c>0 B</c> GC).</summary>
    int ReadMicPcm(Span<byte> destination);

    /// <summary>Stops microphone capture and releases all <c>MediaStreamTrack</c>s.</summary>
    void StopMicCapture();
}
