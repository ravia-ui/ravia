namespace Ravia.Video.Web;

/// <summary>
/// Deterministic in-memory test double for <see cref="IWebVideoInterop"/> enabling full headless
/// verification of <c>VideoController</c>, HLS, Picture-in-Picture, <c>MediaSession</c>,
/// demand-frame wakeups, post-prune unmount teardown, and <c>0 B</c> steady-state GC.
/// </summary>
public sealed class InMemoryWebVideoInterop : IWebVideoInterop
{
    /// <summary>Recorded player state synchronized from C# for a mounted <c>&lt;Video&gt;</c>.</summary>
    public sealed class PlayerRecord
    {
        /// <summary>Mounted component identifier.</summary>
        public uint ComponentId { get; init; }

        /// <summary>Stable key of the emitted <c>&lt;video&gt;</c> surface.</summary>
        public uint SurfaceKey { get; set; }

        /// <summary>Current source URL (empty when cleared).</summary>
        public string? SourceUrl { get; set; }

        /// <summary>True when <c>hls.js</c> MSE path was requested instead of native HTML5 <c>src</c>.</summary>
        public bool UseHlsJs { get; set; }

        /// <summary>Configured optional <c>hls.js</c> ES module URL.</summary>
        public string? HlsModuleUrl { get; set; }

        /// <summary>Whether default CDN fallback was permitted.</summary>
        public bool AllowCdnFallback { get; set; }

        /// <summary>Effective playing state.</summary>
        public bool Playing { get; set; }

        /// <summary>Effective muted state.</summary>
        public bool Muted { get; set; }

        /// <summary>Loop attribute.</summary>
        public bool Loop { get; set; }

        /// <summary>Volume gain in <c>[0, 1]</c>.</summary>
        public float Volume { get; set; }

        /// <summary>Playback rate.</summary>
        public float PlaybackRate { get; set; }

        /// <summary>Native browser controls visibility.</summary>
        public bool ShowControls { get; set; }

        /// <summary>Whether <c>navigator.mediaSession</c> is enabled.</summary>
        public bool EnableMediaSession { get; set; }

        /// <summary>Published <c>MediaSession</c> title.</summary>
        public string? Title { get; set; }

        /// <summary>Published <c>MediaSession</c> artist.</summary>
        public string? Artist { get; set; }

        /// <summary>Number of <c>SyncPlayer</c> invocations.</summary>
        public int SyncCount { get; set; }

        /// <summary>Number of <c>Seek</c> invocations.</summary>
        public int SeekCount { get; set; }

        /// <summary>Current simulated telemetry.</summary>
        public WebVideoTelemetry Telemetry { get; set; } = new(VideoPlaybackState.Idle, 0, 0, 0, 0, false);
    }

    private readonly Dictionary<uint, PlayerRecord> _players = new();
    private Action? _onAfterEvent;
    private Action<uint, int, int>? _onStateOrError;
    private Action<uint>? _onTelemetryUpdated;

    /// <inheritdoc />
    public bool IsSupported { get; set; } = true;

    /// <inheritdoc />
    public bool IsNativeHlsSupported { get; set; }

    /// <inheritdoc />
    public bool IsPictureInPictureSupported { get; set; } = true;

    /// <summary>Number of currently mounted browser video sessions (must reach <c>0</c> after unmount).</summary>
    public int ActivePlayerCount => _players.Count;

    /// <summary>Component IDs of currently mounted browser video sessions.</summary>
    public IReadOnlyCollection<uint> ActiveComponentIds => _players.Keys;

    /// <summary>Total number of <see cref="DetachPlayer"/> calls recorded.</summary>
    public int DetachCount { get; private set; }

    /// <summary>Total number of demand-frame after-event wakeups invoked.</summary>
    public int AfterEventWakeupCount { get; private set; }

    /// <summary>Current shared <c>MediaSession</c> owner token (mirrors JS <c>globalThis.__raviaMediaSessionOwner</c>).</summary>
    public string? MediaSessionOwner { get; set; }

    /// <summary>Looks up the recorded player state for <paramref name="componentId"/>.</summary>
    public bool TryGetPlayer(uint componentId, out PlayerRecord? record) =>
        _players.TryGetValue(componentId, out record);

    /// <inheritdoc />
    public void SetAfterEventCallback(Action? onAfterEvent) => _onAfterEvent = onAfterEvent;

    /// <inheritdoc />
    public void RegisterPlayerCallbacks(
        Action<uint, int, int> onStateOrError,
        Action<uint> onTelemetryUpdated)
    {
        ArgumentNullException.ThrowIfNull(onStateOrError);
        ArgumentNullException.ThrowIfNull(onTelemetryUpdated);
        _onStateOrError = onStateOrError;
        _onTelemetryUpdated = onTelemetryUpdated;
    }

    /// <inheritdoc />
    public bool ReadTelemetry(uint componentId, Span<double> destination)
    {
        if (destination.Length < 6 || !_players.TryGetValue(componentId, out PlayerRecord? rec))
        {
            return false;
        }

        WebVideoTelemetry t = rec.Telemetry;
        destination[0] = (double)t.State;
        destination[1] = t.PositionSeconds;
        destination[2] = t.DurationSeconds;
        destination[3] = t.VideoWidth;
        destination[4] = t.VideoHeight;
        destination[5] = t.IsPictureInPicture ? 1.0 : 0.0;
        return true;
    }

    /// <inheritdoc />
    public void SyncPlayer(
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
        string? artist)
    {
        if (!_players.TryGetValue(componentId, out PlayerRecord? rec))
        {
            rec = new PlayerRecord { ComponentId = componentId };
            _players[componentId] = rec;
        }

        rec.SurfaceKey = surfaceKey;
        rec.SourceUrl = sourceUrl;
        rec.UseHlsJs = useHlsJs;
        rec.HlsModuleUrl = hlsModuleUrl;
        rec.AllowCdnFallback = allowCdnFallback;
        rec.Playing = playing;
        rec.Muted = muted;
        rec.Loop = loop;
        rec.Volume = volume;
        rec.PlaybackRate = playbackRate;
        rec.ShowControls = showControls;
        rec.EnableMediaSession = enableMediaSession;
        rec.Title = title;
        rec.Artist = artist;
        rec.SyncCount++;

        if (string.IsNullOrEmpty(sourceUrl))
        {
            rec.Telemetry = rec.Telemetry with { State = VideoPlaybackState.Idle, PositionSeconds = 0, DurationSeconds = 0 };
        }
        else if (enableMediaSession)
        {
            MediaSessionOwner = $"video:{componentId}";
        }
    }

    /// <inheritdoc />
    public void Seek(uint componentId, double positionSeconds)
    {
        if (_players.TryGetValue(componentId, out PlayerRecord? rec))
        {
            rec.SeekCount++;
            double clamped = Math.Max(0.0, rec.Telemetry.DurationSeconds > 0 ? Math.Min(positionSeconds, rec.Telemetry.DurationSeconds) : positionSeconds);
            rec.Telemetry = rec.Telemetry with { PositionSeconds = clamped };
            _onTelemetryUpdated?.Invoke(componentId);
            NotifyAfterEvent();
        }
    }

    /// <inheritdoc />
    public ValueTask<bool> SetPictureInPictureAsync(uint componentId, bool enabled, CancellationToken ct = default)
    {
        if (ct.IsCancellationRequested || !IsPictureInPictureSupported || !_players.TryGetValue(componentId, out PlayerRecord? rec))
        {
            return ValueTask.FromResult(false);
        }

        rec.Telemetry = rec.Telemetry with { IsPictureInPicture = enabled };
        _onStateOrError?.Invoke(componentId, WebVideoEventCodes.PictureInPictureChanged, enabled ? 1 : 0);
        _onTelemetryUpdated?.Invoke(componentId);
        NotifyAfterEvent();
        return ValueTask.FromResult(true);
    }

    /// <inheritdoc />
    public void DetachPlayer(uint componentId)
    {
        if (_players.Remove(componentId))
        {
            DetachCount++;
            if (string.Equals(MediaSessionOwner, $"video:{componentId}", StringComparison.Ordinal))
            {
                MediaSessionOwner = null;
            }
        }
    }

    /// <summary>Simulates a browser <c>&lt;video&gt;</c> metadata/playback telemetry event.</summary>
    public void SimulateTelemetry(uint componentId, in WebVideoTelemetry telemetry, bool emitStateChange = true)
    {
        if (!_players.TryGetValue(componentId, out PlayerRecord? rec))
        {
            return;
        }

        rec.Telemetry = telemetry;
        if (emitStateChange)
        {
            _onStateOrError?.Invoke(componentId, WebVideoEventCodes.StateChanged, (int)telemetry.State | (telemetry.ErrorCode << 8));
        }

        _onTelemetryUpdated?.Invoke(componentId);
        NotifyAfterEvent();
    }

    /// <summary>Simulates a browser <c>&lt;video&gt;</c> <c>ended</c> event.</summary>
    public void SimulateEnded(uint componentId)
    {
        if (!_players.TryGetValue(componentId, out PlayerRecord? rec))
        {
            return;
        }

        rec.Telemetry = rec.Telemetry with { State = VideoPlaybackState.Ended };
        _onStateOrError?.Invoke(componentId, WebVideoEventCodes.Ended, 0);
        _onTelemetryUpdated?.Invoke(componentId);
        NotifyAfterEvent();
    }

    /// <summary>Simulates a browser <c>&lt;video&gt;</c> or <c>hls.js</c> fatal error event.</summary>
    public void SimulateError(uint componentId, int errorCode)
    {
        if (!_players.TryGetValue(componentId, out PlayerRecord? rec))
        {
            return;
        }

        rec.Telemetry = rec.Telemetry with { State = VideoPlaybackState.Error, ErrorCode = errorCode };
        _onStateOrError?.Invoke(componentId, WebVideoEventCodes.Error, errorCode);
        NotifyAfterEvent();
    }

    /// <summary>Simulates a <c>navigator.mediaSession</c> remote transport action (<see cref="WebVideoEventCodes"/>).</summary>
    public void SimulateMediaSessionAction(uint componentId, int eventCode, int arg = 0)
    {
        if (!_players.ContainsKey(componentId))
        {
            return;
        }

        _onStateOrError?.Invoke(componentId, eventCode, arg);
        NotifyAfterEvent();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _players.Clear();
        _onStateOrError = null;
        _onTelemetryUpdated = null;
        _onAfterEvent = null;
    }

    private void NotifyAfterEvent()
    {
        AfterEventWakeupCount++;
        _onAfterEvent?.Invoke();
    }
}
