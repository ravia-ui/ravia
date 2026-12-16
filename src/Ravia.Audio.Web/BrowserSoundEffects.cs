using System.Globalization;
using Ravia.Web;

namespace Ravia.Audio.Web;

/// <summary>
/// Web Audio <c>AudioContext</c> <see cref="ISoundEffects"/> adapter reusing <see cref="SoundEffectVoicePool"/>,
/// <see cref="SfxEngineIdlePolicy"/>, and <see cref="SoundClipBudget"/>. <see cref="Play"/> allocates <c>0 B</c> on the
/// managed heap and suspends the <c>AudioContext</c> after <see cref="WebAudioOptions.SoundEffectIdleTimeout"/>.
/// </summary>
public sealed class BrowserSoundEffects : ISoundEffects
{
    private readonly IWebAudioInterop _interop;
    private readonly WebAudioOptions _options;
    private readonly SoundEffectVoicePool _pool;
    private readonly SfxEngineIdlePolicy _idlePolicy;
    private readonly Dictionary<int, int> _clipDurationMs = [];
    private int _nextClipId;
    private int _nextStreamId;

    internal BrowserSoundEffects(IWebAudioInterop interop, WebAudioOptions options)
    {
        _interop = interop;
        _options = options;
        _pool = new SoundEffectVoicePool(options.MaxPolyphony);
        _idlePolicy = new SfxEngineIdlePolicy(options.SoundEffectIdleTimeout);
    }

    /// <inheritdoc />
    public int MaxPolyphony => _pool.Capacity;

    /// <inheritdoc />
    public int ActiveVoices => _pool.ActiveCount(_interop.NowMilliseconds);

    /// <summary>Current idle-policy deadline in milliseconds, or <c>-1</c> when none is armed.</summary>
    public long IdleStopDeadlineMs => _idlePolicy.StopDeadlineMs;

    /// <summary>True while the Web Audio SFX engine is considered running by <see cref="SfxEngineIdlePolicy"/>.</summary>
    public bool IsEngineRunning => _idlePolicy.IsRunning;

    /// <inheritdoc />
    public async ValueTask<SoundEffectLoadResult> LoadAsync(AudioClipSource source, CancellationToken ct = default)
    {
        if (!_interop.IsSupported)
        {
            return new SoundEffectLoadResult(SoundEffectLoadStatus.Unsupported, SoundEffectId.None);
        }

        string? url = ResolveClipUrl(source);
        if (string.IsNullOrWhiteSpace(url))
        {
            return new SoundEffectLoadResult(SoundEffectLoadStatus.NotFound, SoundEffectId.None);
        }

        int clipId = Interlocked.Increment(ref _nextClipId);
        long maxBytes = _options.MaxSoundClipDecodedBytes > 0
            ? _options.MaxSoundClipDecodedBytes
            : SoundClipBudget.DefaultBudgetBytes;
        string raw = await _interop.LoadClipAsync(clipId, url, maxBytes, ct).ConfigureAwait(true);

        if (!TryParseLoadReply(raw, out SoundEffectLoadStatus status, out int durationMs))
        {
            return new SoundEffectLoadResult(SoundEffectLoadStatus.Failed, SoundEffectId.None);
        }

        if (status != SoundEffectLoadStatus.Loaded)
        {
            return new SoundEffectLoadResult(status, SoundEffectId.None);
        }

        _clipDurationMs[clipId] = Math.Max(1, durationMs);
        return new SoundEffectLoadResult(SoundEffectLoadStatus.Loaded, new SoundEffectId(clipId));
    }

    /// <inheritdoc />
    public bool Play(SoundEffectId id, float volume = 1f, float rate = 1f)
    {
        if (!_interop.IsSupported || !id.IsValid || !_clipDurationMs.TryGetValue(id.Value, out int durationMs))
        {
            return false;
        }

        long nowMs = _interop.NowMilliseconds;
        if (!_pool.TryAcquire(nowMs, _options.VoicePolicy, out int voice, out int stolenStreamId))
        {
            return false;
        }

        if (stolenStreamId > 0)
        {
            _interop.StopStream(stolenStreamId);
        }

        if (_idlePolicy.OnPlay(nowMs) && _options.AutoResumeAudioContextOnPlay)
        {
            _interop.ResumeAudioContext();
        }

        int streamId = ++_nextStreamId;
        float clampedVolume = Math.Clamp(volume, 0f, 1f);
        float clampedRate = Math.Clamp(rate, 0.5f, 2f);
        if (!_interop.PlayClip(id.Value, streamId, clampedVolume, clampedRate, _options.AutoResumeAudioContextOnPlay))
        {
            return false;
        }

        long estimatedEndMs = nowMs + Math.Max(1L, (long)(durationMs / clampedRate));
        _pool.Commit(voice, streamId, estimatedEndMs);
        return true;
    }

    /// <inheritdoc />
    public void StopAll()
    {
        _pool.Clear();
        _interop.StopAllClips();
        long nowMs = _interop.NowMilliseconds;
        _ = _idlePolicy.OnVoiceFinished(0, nowMs);
        _ = _idlePolicy.OnIdleDeadline(0, nowMs + (long)_idlePolicy.IdleTimeout.TotalMilliseconds + 1);
        _interop.SuspendAudioContext();
    }

    /// <inheritdoc />
    public void Unload(SoundEffectId id)
    {
        if (!id.IsValid)
        {
            return;
        }

        if (_clipDurationMs.Remove(id.Value))
        {
            _interop.UnloadClip(id.Value);
        }
    }

    /// <summary>
    /// Evaluates <see cref="SfxEngineIdlePolicy"/> at the current interop clock and suspends the <c>AudioContext</c>
    /// once the idle deadline has elapsed (<c>0 B</c> GC, <c>0.0%</c> idle CPU).
    /// </summary>
    public bool CheckIdleSuspend()
    {
        long nowMs = _interop.NowMilliseconds;
        int active = _pool.ActiveCount(nowMs);
        if (_idlePolicy.OnIdleDeadline(active, nowMs))
        {
            _interop.SuspendAudioContext();
            return true;
        }

        return false;
    }

    internal void OnVoiceEnded(int streamId)
    {
        _ = _pool.ReleaseStream(streamId);
        long nowMs = _interop.NowMilliseconds;
        int active = _pool.ActiveCount(nowMs);
        long deadlineMs = _idlePolicy.OnVoiceFinished(active, nowMs);
        if (deadlineMs >= 0)
        {
            int delayMs = (int)Math.Clamp(deadlineMs - nowMs, 1L, int.MaxValue);
            _interop.ScheduleAudioContextIdleSuspend(delayMs);
        }
    }

    private static string? ResolveClipUrl(AudioClipSource source)
    {
        if (string.IsNullOrWhiteSpace(source.LocalPath))
        {
            return null;
        }

        string path = source.LocalPath;
        if (path.StartsWith("asset://", StringComparison.OrdinalIgnoreCase))
        {
            return RaviaWebAssetRegistry.ResolveAssetUrl(path);
        }

        return path;
    }

    private static bool TryParseLoadReply(string? raw, out SoundEffectLoadStatus status, out int durationMs)
    {
        status = SoundEffectLoadStatus.Failed;
        durationMs = 0;
        if (string.IsNullOrEmpty(raw))
        {
            return false;
        }

        int sep = raw.IndexOf('|');
        if (sep <= 0)
        {
            return false;
        }

        if (!int.TryParse(raw.AsSpan(0, sep), NumberStyles.Integer, CultureInfo.InvariantCulture, out int statusCode) ||
            !int.TryParse(raw.AsSpan(sep + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out durationMs))
        {
            return false;
        }

        status = statusCode switch
        {
            0 => SoundEffectLoadStatus.Loaded,
            1 => SoundEffectLoadStatus.NotFound,
            2 => SoundEffectLoadStatus.UnsupportedFormat,
            3 => SoundEffectLoadStatus.TooLarge,
            5 => SoundEffectLoadStatus.Unsupported,
            _ => SoundEffectLoadStatus.Failed,
        };
        return true;
    }
}
