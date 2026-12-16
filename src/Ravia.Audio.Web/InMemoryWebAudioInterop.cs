using System.Globalization;

namespace Ravia.Audio.Web;

/// <summary>
/// Headless, deterministic <see cref="IWebAudioInterop"/> test double simulating Web Audio <c>AudioContext</c> SFX
/// playback, <c>HTMLAudioElement</c> streaming, <c>navigator.mediaSession</c> (including shared ownership coordination),
/// and <c>0 B</c> GC microphone PCM delivery.
/// </summary>
public sealed class InMemoryWebAudioInterop : IWebAudioInterop
{
    private readonly Dictionary<int, ClipRecord> _clips = [];
    private readonly Dictionary<int, VoiceRecord> _activeVoices = [];
    private readonly Dictionary<int, PlayerRecord> _players = [];
    private readonly List<string> _missingUrls = [];
    private readonly Dictionary<string, long> _clipDecodedBytesByUrl = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _clipDurationMsByUrl = new(StringComparer.OrdinalIgnoreCase);

    private Action? _onAfterEvent;
    private Action<int>? _onSfxVoiceEnded;
    private Action<int, int, int>? _onPlayerEvent;
    private Action<int, double>? _onRemoteCommand;
    private Action<int, int>? _onVisibilityOrRoute;
    private Action<int, int, int>? _onMicPcmReady;

    private long _nowMs = 1_000;
    private long _scheduledIdleSuspendMs = -1;
    private byte[] _latestMicBytes = [];
    private int _latestMicByteCount;
    private bool _disposed;

    /// <inheritdoc />
    public bool IsSupported { get; set; } = true;

    /// <inheritdoc />
    public bool IsMediaSessionSupported { get; set; } = true;

    /// <inheritdoc />
    public long NowMilliseconds => _nowMs;

    /// <summary>True when the simulated <c>AudioContext</c> is currently suspended.</summary>
    public bool IsAudioContextSuspended { get; private set; } = true;

    /// <summary>Number of times <see cref="SuspendAudioContext"/> was called.</summary>
    public int SuspendCount { get; private set; }

    /// <summary>Number of times <see cref="ResumeAudioContext"/> or auto-resume ran.</summary>
    public int ResumeCount { get; private set; }

    /// <summary>Number of active SFX voices currently playing.</summary>
    public int ActiveVoiceCount => _activeVoices.Count;

    /// <summary>Number of active streaming players.</summary>
    public int ActivePlayerCount => _players.Count;

    /// <summary>True when microphone capture is currently active.</summary>
    public bool IsMicCapturing { get; private set; }

    /// <summary>Status code returned by <see cref="StartMicCaptureAsync"/> (default <c>0</c> = <see cref="AudioCaptureStatus.Started"/>).</summary>
    public AudioCaptureStatus NextMicStartStatus { get; set; } = AudioCaptureStatus.Started;

    /// <summary>Shared simulated <c>globalThis.__raviaMediaSessionOwner</c> owner token.</summary>
    public string? MediaSessionOwner { get; set; }

    /// <summary>Most recently published Now Playing title.</summary>
    public string? LastNowPlayingTitle { get; private set; }

    /// <summary>Most recently published Now Playing artist.</summary>
    public string? LastNowPlayingArtist { get; private set; }

    /// <summary>Most recently published Now Playing command mask.</summary>
    public int LastNowPlayingCommandMask { get; private set; }

    /// <summary>Number of times <see cref="ClearNowPlaying"/> actually cleared the session.</summary>
    public int ClearNowPlayingCount { get; private set; }

    /// <summary>Configures a URL to return <see cref="SoundEffectLoadStatus.NotFound"/>.</summary>
    public void MarkUrlNotFound(string url)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        _missingUrls.Add(url);
    }

    /// <summary>Configures simulated decoded byte size and duration for a sound-effect URL.</summary>
    public void ConfigureClip(string url, long decodedBytes, int durationMs = 250)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        _clipDecodedBytesByUrl[url] = decodedBytes;
        _clipDurationMsByUrl[url] = Math.Max(1, durationMs);
    }

    /// <summary>Advances the simulated monotonic clock by <paramref name="deltaMs"/> and finishes elapsed SFX voices.</summary>
    public void AdvanceMilliseconds(long deltaMs)
    {
        if (deltaMs <= 0)
        {
            return;
        }

        _nowMs += deltaMs;

        // Collect finished voices without allocating when none finished.
        int finishedCount = 0;
        Span<int> finished = stackalloc int[32];
        foreach (KeyValuePair<int, VoiceRecord> kv in _activeVoices)
        {
            if (kv.Value.EndMs <= _nowMs && finishedCount < finished.Length)
            {
                finished[finishedCount++] = kv.Key;
            }
        }

        for (int i = 0; i < finishedCount; i++)
        {
            int streamId = finished[i];
            _ = _activeVoices.Remove(streamId);
            _onSfxVoiceEnded?.Invoke(streamId);
            _onAfterEvent?.Invoke();
        }

        if (_scheduledIdleSuspendMs >= 0 && _activeVoices.Count == 0 && _nowMs >= _scheduledIdleSuspendMs)
        {
            _scheduledIdleSuspendMs = -1;
            SuspendAudioContext();
        }
    }

    /// <summary>Simulates a player position tick and updates the simulated element clock.</summary>
    public void SimulatePlayerPosition(int playerId, double positionSeconds, double durationSeconds = 120.0)
    {
        if (!_players.TryGetValue(playerId, out PlayerRecord? rec))
        {
            return;
        }

        rec.Position = Math.Max(0, positionSeconds);
        rec.Duration = Math.Max(0, durationSeconds);
        _onPlayerEvent?.Invoke(playerId, WebAudioPlayerEvents.PositionUpdated, 0);
        _onAfterEvent?.Invoke();
    }

    /// <summary>Simulates a player reaching the end of media.</summary>
    public void SimulatePlayerEnded(int playerId)
    {
        if (!_players.TryGetValue(playerId, out PlayerRecord? rec))
        {
            return;
        }

        if (rec.Loop)
        {
            rec.Position = 0;
            return;
        }

        rec.State = AudioPlayerState.Ended;
        _onPlayerEvent?.Invoke(playerId, WebAudioPlayerEvents.StateChanged, (int)AudioPlayerState.Ended);
        _onAfterEvent?.Invoke();
    }

    /// <summary>Simulates a player error.</summary>
    public void SimulatePlayerError(int playerId, int code)
    {
        if (!_players.TryGetValue(playerId, out PlayerRecord? rec))
        {
            return;
        }

        rec.State = AudioPlayerState.Failed;
        _onPlayerEvent?.Invoke(playerId, WebAudioPlayerEvents.Error, code);
        _onAfterEvent?.Invoke();
    }

    /// <summary>Simulates a remote MediaSession command.</summary>
    public void SimulateRemoteCommand(RemoteCommands command, double numericArg = 0)
    {
        _onRemoteCommand?.Invoke((int)command, numericArg);
        _onAfterEvent?.Invoke();
    }

    /// <summary>Simulates a browser <c>visibilitychange</c> event.</summary>
    public void SimulateVisibilityChange(bool hidden)
    {
        _onVisibilityOrRoute?.Invoke(hidden ? 1 : 0, 0);
        _onAfterEvent?.Invoke();
    }

    /// <summary>
    /// Simulates an incoming AudioWorklet PCM chunk (<c>0 B</c> steady-state GC once buffer is sized).
    /// </summary>
    public void SimulateMicPcm(ReadOnlySpan<byte> pcmBytes, int frameCount, int sampleRate, int channels)
    {
        if (!IsMicCapturing || pcmBytes.IsEmpty)
        {
            return;
        }

        if (_latestMicBytes.Length < pcmBytes.Length)
        {
            _latestMicBytes = new byte[pcmBytes.Length];
        }

        pcmBytes.CopyTo(_latestMicBytes);
        _latestMicByteCount = pcmBytes.Length;
        _onMicPcmReady?.Invoke(frameCount, sampleRate, channels);
        _onAfterEvent?.Invoke();
    }

    /// <summary>Returns the last URL opened on <paramref name="playerId"/>, or <c>null</c>.</summary>
    public string? GetPlayerUrl(int playerId) => _players.TryGetValue(playerId, out PlayerRecord? rec) ? rec.Url : null;

    /// <inheritdoc />
    public void SetAfterEventCallback(Action? onAfterEvent) => _onAfterEvent = onAfterEvent;

    /// <inheritdoc />
    public void RegisterCallbacks(
        Action<int> onSfxVoiceEnded,
        Action<int, int, int> onPlayerEvent,
        Action<int, double> onRemoteCommand)
    {
        _onSfxVoiceEnded = onSfxVoiceEnded;
        _onPlayerEvent = onPlayerEvent;
        _onRemoteCommand = onRemoteCommand;
    }

    /// <inheritdoc />
    public void RegisterSecondaryCallbacks(
        Action<int, int> onVisibilityOrRoute,
        Action<int, int, int> onMicPcmReady)
    {
        _onVisibilityOrRoute = onVisibilityOrRoute;
        _onMicPcmReady = onMicPcmReady;
    }

    /// <inheritdoc />
    public ValueTask<string> LoadClipAsync(int clipId, string url, long maxDecodedBytes, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!IsSupported)
        {
            return ValueTask.FromResult("5|0");
        }

        for (int i = 0; i < _missingUrls.Count; i++)
        {
            if (string.Equals(_missingUrls[i], url, StringComparison.OrdinalIgnoreCase))
            {
                return ValueTask.FromResult("1|0");
            }
        }

        long decodedBytes = _clipDecodedBytesByUrl.TryGetValue(url, out long configured) ? configured : 16_384;
        if (maxDecodedBytes > 0 && decodedBytes > maxDecodedBytes)
        {
            return ValueTask.FromResult("3|0");
        }

        int durationMs = _clipDurationMsByUrl.TryGetValue(url, out int dur) ? dur : 250;
        _clips[clipId] = new ClipRecord(url, durationMs);
        return ValueTask.FromResult(string.Create(CultureInfo.InvariantCulture, $"0|{durationMs}"));
    }

    /// <inheritdoc />
    public bool PlayClip(int clipId, int streamId, float volume, float rate, bool autoResume)
    {
        if (!IsSupported || !_clips.TryGetValue(clipId, out ClipRecord clip))
        {
            return false;
        }

        _scheduledIdleSuspendMs = -1;

        if (autoResume && IsAudioContextSuspended)
        {
            IsAudioContextSuspended = false;
            ResumeCount++;
        }

        float clampedRate = Math.Clamp(rate, 0.5f, 2f);
        long scaledDurMs = Math.Max(1, (long)(clip.DurationMs / clampedRate));
        _activeVoices[streamId] = new VoiceRecord(clipId, _nowMs + scaledDurMs, Math.Clamp(volume, 0f, 1f), clampedRate);
        return true;
    }

    /// <inheritdoc />
    public void StopStream(int streamId) => _ = _activeVoices.Remove(streamId);

    /// <inheritdoc />
    public void StopAllClips() => _activeVoices.Clear();

    /// <inheritdoc />
    public void UnloadClip(int clipId) => _ = _clips.Remove(clipId);

    /// <inheritdoc />
    public void SuspendAudioContext()
    {
        _scheduledIdleSuspendMs = -1;
        if (!IsAudioContextSuspended)
        {
            IsAudioContextSuspended = true;
            SuspendCount++;
        }
    }

    /// <inheritdoc />
    public void ScheduleAudioContextIdleSuspend(int delayMilliseconds)
    {
        if (_activeVoices.Count == 0 && !IsAudioContextSuspended)
        {
            _scheduledIdleSuspendMs = _nowMs + Math.Max(1, delayMilliseconds);
        }
    }

    /// <inheritdoc />
    public void ResumeAudioContext()
    {
        if (IsAudioContextSuspended)
        {
            IsAudioContextSuspended = false;
            ResumeCount++;
        }
    }

    /// <inheritdoc />
    public bool CreatePlayer(int playerId)
    {
        if (!IsSupported)
        {
            return false;
        }

        _players[playerId] = new PlayerRecord();
        return true;
    }

    /// <inheritdoc />
    public ValueTask<bool> OpenPlayerAsync(int playerId, string url, int positionIntervalMs, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!_players.TryGetValue(playerId, out PlayerRecord? rec))
        {
            return ValueTask.FromResult(false);
        }

        for (int i = 0; i < _missingUrls.Count; i++)
        {
            if (string.Equals(_missingUrls[i], url, StringComparison.OrdinalIgnoreCase))
            {
                rec.State = AudioPlayerState.Failed;
                _onPlayerEvent?.Invoke(playerId, WebAudioPlayerEvents.Error, 4);
                _onAfterEvent?.Invoke();
                return ValueTask.FromResult(false);
            }
        }

        rec.Url = url;
        rec.Duration = 120.0;
        rec.Position = 0.0;
        rec.State = AudioPlayerState.Ready;
        _onPlayerEvent?.Invoke(playerId, WebAudioPlayerEvents.StateChanged, (int)AudioPlayerState.Ready);
        _onAfterEvent?.Invoke();
        return ValueTask.FromResult(true);
    }

    /// <inheritdoc />
    public void ControlPlayer(int playerId, int command, double numericArg)
    {
        if (!_players.TryGetValue(playerId, out PlayerRecord? rec))
        {
            return;
        }

        switch (command)
        {
            case WebAudioPlayerCommands.Play:
                rec.State = AudioPlayerState.Playing;
                _onPlayerEvent?.Invoke(playerId, WebAudioPlayerEvents.StateChanged, (int)AudioPlayerState.Playing);
                _onAfterEvent?.Invoke();
                break;
            case WebAudioPlayerCommands.Pause:
                rec.State = AudioPlayerState.Paused;
                _onPlayerEvent?.Invoke(playerId, WebAudioPlayerEvents.StateChanged, (int)AudioPlayerState.Paused);
                _onAfterEvent?.Invoke();
                break;
            case WebAudioPlayerCommands.Stop:
                rec.Position = 0.0;
                rec.State = AudioPlayerState.Ready;
                _onPlayerEvent?.Invoke(playerId, WebAudioPlayerEvents.StateChanged, (int)AudioPlayerState.Ready);
                _onAfterEvent?.Invoke();
                break;
            case WebAudioPlayerCommands.Seek:
                rec.Position = Math.Max(0.0, numericArg);
                break;
            case WebAudioPlayerCommands.SetVolume:
                rec.Volume = (float)Math.Clamp(numericArg, 0.0, 1.0);
                break;
            case WebAudioPlayerCommands.SetRate:
                rec.Rate = (float)Math.Clamp(numericArg, 0.5, 2.0);
                break;
            case WebAudioPlayerCommands.SetLoop:
                rec.Loop = numericArg != 0.0;
                break;
        }
    }

    /// <inheritdoc />
    public bool ReadPlayerMetrics(int playerId, Span<double> destination)
    {
        if (destination.Length < 2 || !_players.TryGetValue(playerId, out PlayerRecord? rec))
        {
            return false;
        }

        destination[0] = rec.Position;
        destination[1] = rec.Duration;
        return true;
    }

    /// <inheritdoc />
    public void DisposePlayer(int playerId) => _ = _players.Remove(playerId);

    /// <inheritdoc />
    public void SetNowPlayingMetadata(
        string title,
        string? artist,
        string? album,
        string? artworkUrl,
        double duration,
        double elapsed,
        float rate)
    {
        if (!IsMediaSessionSupported)
        {
            return;
        }

        MediaSessionOwner = "audio";
        LastNowPlayingTitle = title;
        LastNowPlayingArtist = artist;
        _ = album;
        _ = artworkUrl;
        _ = duration;
        _ = elapsed;
        _ = rate;
    }

    /// <inheritdoc />
    public void SetNowPlayingCommands(int commandMask)
    {
        if (!IsMediaSessionSupported)
        {
            return;
        }

        MediaSessionOwner = "audio";
        LastNowPlayingCommandMask = commandMask;
    }

    /// <inheritdoc />
    public void ClearNowPlaying()
    {
        if (!string.Equals(MediaSessionOwner, "audio", StringComparison.Ordinal))
        {
            return;
        }

        MediaSessionOwner = null;
        LastNowPlayingTitle = null;
        LastNowPlayingArtist = null;
        LastNowPlayingCommandMask = 0;
        ClearNowPlayingCount++;
    }

    /// <inheritdoc />
    public ValueTask<string> StartMicCaptureAsync(
        int sampleRate,
        int channels,
        int formatCode,
        int bufferFrames,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _ = formatCode;
        _ = bufferFrames;
        if (!IsSupported)
        {
            return ValueTask.FromResult("2|0|0");
        }

        if (NextMicStartStatus != AudioCaptureStatus.Started)
        {
            return ValueTask.FromResult(string.Create(CultureInfo.InvariantCulture, $"{(int)NextMicStartStatus}|0|0"));
        }

        IsMicCapturing = true;
        int sr = sampleRate > 0 ? sampleRate : 48000;
        int ch = channels == 2 ? 2 : 1;
        return ValueTask.FromResult(string.Create(CultureInfo.InvariantCulture, $"0|{sr}|{ch}"));
    }

    /// <inheritdoc />
    public int ReadMicPcm(Span<byte> destination)
    {
        if (_latestMicByteCount <= 0 || destination.IsEmpty)
        {
            return 0;
        }

        int count = Math.Min(_latestMicByteCount, destination.Length);
        _latestMicBytes.AsSpan(0, count).CopyTo(destination);
        return count;
    }

    /// <inheritdoc />
    public void StopMicCapture()
    {
        IsMicCapturing = false;
        _latestMicByteCount = 0;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _activeVoices.Clear();
        _clips.Clear();
        _players.Clear();
        StopMicCapture();
        _onAfterEvent = null;
    }

    private readonly record struct ClipRecord(string Url, int DurationMs);

    private readonly record struct VoiceRecord(int ClipId, long EndMs, float Volume, float Rate);

    private sealed class PlayerRecord
    {
        public string? Url;
        public AudioPlayerState State;
        public double Position;
        public double Duration;
        public float Volume = 1f;
        public float Rate = 1f;
        public bool Loop;
    }
}
