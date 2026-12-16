namespace Ravia.Video.Web;

/// <summary>Configuration options for <c>Ravia.Video.Web</c> HTML5 <c>&lt;video&gt;</c> playback.</summary>
public sealed record WebVideoOptions
{
    /// <summary>Default browser video options.</summary>
    public static readonly WebVideoOptions Default = new();

    /// <summary>Publishes track metadata and transport handlers to <c>navigator.mediaSession</c> when supported (default <c>true</c>).</summary>
    public bool EnableMediaSession { get; init; } = true;

    /// <summary>Enables Picture-in-Picture requests via <see cref="IWebVideoControllerService"/> (default <c>true</c>).</summary>
    public bool EnablePictureInPicture { get; init; } = true;

    /// <summary>Enables HLS (<c>.m3u8</c>) playback using native Safari HLS or optional lazy <c>hls.js</c> (default <c>true</c>).</summary>
    public bool EnableHls { get; init; } = true;

    /// <summary>
    /// Optional self-hosted or pinned ES module URL for <c>hls.js</c> loaded lazily only when playing an HLS stream
    /// on a browser without native HLS. When <c>null</c>, uses <c>globalThis.Hls</c> if preloaded and never fetches
    /// third-party CDNs unless <see cref="AllowDefaultCdnFallback"/> is explicitly enabled.
    /// </summary>
    public string? HlsModuleUrl { get; init; }

    /// <summary>When <c>true</c>, permits loading pinned <c>hls.js</c> from jsDelivr when <see cref="HlsModuleUrl"/> is null (default <c>false</c> for strict CSP/offline safety).</summary>
    public bool AllowDefaultCdnFallback { get; init; }

    /// <summary>Default artist metadata published to <c>navigator.mediaSession</c>.</summary>
    public string DefaultMediaSessionArtist { get; init; } = string.Empty;
}

/// <summary>Browser video event discriminants delivered through <see cref="IWebVideoInterop.RegisterPlayerCallbacks"/>.</summary>
public static class WebVideoEventCodes
{
    /// <summary>Playback state transition (<c>arg &amp; 0xFF</c> = <see cref="VideoPlaybackState"/>).</summary>
    public const int StateChanged = 1;

    /// <summary>Playback reached end of stream.</summary>
    public const int Ended = 2;

    /// <summary>Media element or HLS decoder reported an error (<c>arg</c> = platform error code).</summary>
    public const int Error = 3;

    /// <summary><c>navigator.mediaSession</c> requested play.</summary>
    public const int MediaSessionPlay = 4;

    /// <summary><c>navigator.mediaSession</c> requested pause.</summary>
    public const int MediaSessionPause = 5;

    /// <summary><c>navigator.mediaSession</c> requested relative seek (<c>arg</c> = signed delta in milliseconds).</summary>
    public const int MediaSessionSeekDeltaMs = 6;

    /// <summary><c>navigator.mediaSession</c> requested absolute seek (<c>arg</c> = target position in milliseconds).</summary>
    public const int MediaSessionSeekToMs = 7;

    /// <summary>Picture-in-Picture active state changed (<c>arg == 1</c> entered, <c>0</c> exited).</summary>
    public const int PictureInPictureChanged = 8;
}

/// <summary>Snapshot of browser HTML5 <c>&lt;video&gt;</c> telemetry.</summary>
/// <param name="State">Current playback state.</param>
/// <param name="PositionSeconds">Current playback position in seconds.</param>
/// <param name="DurationSeconds">Total duration in seconds (<c>0</c> when live or unknown).</param>
/// <param name="VideoWidth">Natural pixel width.</param>
/// <param name="VideoHeight">Natural pixel height.</param>
/// <param name="IsPictureInPicture">True while Picture-in-Picture is active.</param>
/// <param name="ErrorCode">Last platform error code (<c>0</c> when none).</param>
public readonly record struct WebVideoTelemetry(
    VideoPlaybackState State,
    double PositionSeconds,
    double DurationSeconds,
    uint VideoWidth,
    uint VideoHeight,
    bool IsPictureInPicture,
    int ErrorCode = 0);

/// <summary>
/// Browser-specific controller extensions (Picture-in-Picture) resolved from <c>IRaviaBridge</c>
/// when <c>UseWebVideo()</c> is registered.
/// </summary>
public interface IWebVideoControllerService
{
    /// <summary>True when browser Picture-in-Picture is supported and enabled.</summary>
    bool IsPictureInPictureSupported { get; }

    /// <summary>True when <paramref name="controller"/> is currently presenting in Picture-in-Picture.</summary>
    bool IsInPictureInPicture(IVideoController controller);

    /// <summary>Requests entering Picture-in-Picture for the <c>&lt;Video&gt;</c> bound to <paramref name="controller"/>.</summary>
    ValueTask<bool> TryEnterPictureInPictureAsync(IVideoController controller, CancellationToken ct = default);

    /// <summary>Requests exiting Picture-in-Picture for the <c>&lt;Video&gt;</c> bound to <paramref name="controller"/>.</summary>
    ValueTask<bool> TryExitPictureInPictureAsync(IVideoController controller, CancellationToken ct = default);
}

/// <summary>
/// Pluggable browser interop seam for <c>Ravia.Video.Web</c>, implemented by <see cref="BrowserWebVideoInterop"/>
/// (<c>[JSImport]</c>) and <see cref="InMemoryWebVideoInterop"/> for deterministic headless tests.
/// </summary>
public interface IWebVideoInterop : IDisposable
{
    /// <summary>True when backed by a live browser runtime or test fake.</summary>
    bool IsSupported { get; }

    /// <summary>True when the host browser supports native HLS (<c>application/vnd.apple.mpegurl</c>).</summary>
    bool IsNativeHlsSupported { get; }

    /// <summary>True when browser Picture-in-Picture is available.</summary>
    bool IsPictureInPictureSupported { get; }

    /// <summary>Registers the demand-frame wakeup callback invoked after async JS media events mutate C# state.</summary>
    void SetAfterEventCallback(Action? onAfterEvent);

    /// <summary>Registers zero-allocation event callbacks (all strictly <c>&lt;= 3</c> arguments).</summary>
    void RegisterPlayerCallbacks(
        Action<uint, int, int> onStateOrError,
        Action<uint> onTelemetryUpdated);

    /// <summary>
    /// Copies the latest telemetry for <paramref name="componentId"/> into <paramref name="destination"/>
    /// (<c>[state, positionSeconds, durationSeconds, videoWidth, videoHeight, isPip]</c>) with 0 B GC.
    /// </summary>
    bool ReadTelemetry(uint componentId, Span<double> destination);

    /// <summary>Synchronizes declarative and imperative player state onto the mounted <c>&lt;video&gt;</c> DOM element.</summary>
    void SyncPlayer(
        uint componentId,
        uint surfaceKey,
        string? sourceUrl,
        bool useHlsJs,
        string? hlsModuleUrl,
        bool allowCdnFallback,
        bool playing,
        bool muted,
        bool loop,
        float volume,
        float playbackRate,
        bool showControls,
        bool enableMediaSession,
        string? title,
        string? artist);

    /// <summary>Seeks the mounted <c>&lt;video&gt;</c> element to <paramref name="positionSeconds"/>.</summary>
    void Seek(uint componentId, double positionSeconds);

    /// <summary>Requests entering or exiting Picture-in-Picture on the mounted <c>&lt;video&gt;</c> element.</summary>
    ValueTask<bool> SetPictureInPictureAsync(uint componentId, bool enabled, CancellationToken ct = default);

    /// <summary>Detaches DOM listeners, destroys any active <c>hls.js</c> instance, and releases <c>MediaSession</c> if owned.</summary>
    void DetachPlayer(uint componentId);
}
