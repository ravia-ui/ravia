namespace Ravia.Audio;

/// <summary>
/// Simulated <see cref="ISoundEffects"/>: real polyphony rules (<see cref="SoundEffectVoicePool"/>), the Apple lazy-start /
/// idle-stop engine rule (<see cref="SfxEngineIdlePolicy"/>) and an optional Android decoded-size budget. <see cref="Play"/> is 0 B.
/// </summary>
public sealed class InMemorySoundEffects : ISoundEffects
{
    private static readonly string[] s_extensions = [".wav", ".caf", ".aif", ".aiff", ".mp3", ".m4a", ".aac", ".ogg"];

    private readonly InMemoryAudioService _owner;
    private readonly SoundEffectVoicePool _voices;
    private readonly Dictionary<int, long> _clipDurationsMs = [];
    private int _nextClip;
    private int _nextStream;
    private long _lastVoiceEndMs;

    internal InMemorySoundEffects(InMemoryAudioService owner, int maxPolyphony)
    {
        _owner = owner;
        _voices = new SoundEffectVoicePool(maxPolyphony);
    }

    /// <inheritdoc />
    public int MaxPolyphony => _voices.Capacity;

    /// <inheritdoc />
    public int ActiveVoices => _voices.ActiveCount(_owner.NowMs);

    /// <summary>What happens when every voice is busy (default <see cref="SoundEffectVoicePolicy.RejectNew"/>).</summary>
    public SoundEffectVoicePolicy VoicePolicy { get; set; }

    /// <summary>The simulated engine idle rule.</summary>
    public SfxEngineIdlePolicy IdlePolicy { get; } = new();

    /// <summary><c>true</c> while the simulated engine runs.</summary>
    public bool IsEngineRunning => IdlePolicy.IsRunning;

    /// <summary>Engine starts so far.</summary>
    public int EngineStartCount { get; private set; }

    /// <summary>Engine idle stops so far.</summary>
    public int EngineStopCount { get; private set; }

    /// <summary>Successful plays so far.</summary>
    public int PlayCount { get; private set; }

    /// <summary>Platform stream ids stopped by voice stealing.</summary>
    public int StolenCount { get; private set; }

    /// <summary>Clip duration used when <see cref="FormatProbe"/> is not set (default 200 ms).</summary>
    public TimeSpan DefaultClipDuration { get; set; } = TimeSpan.FromMilliseconds(200);

    /// <summary>Optional probe returning (duration µs, sample rate, channels) for a path, like Android's <c>MediaExtractor</c>.</summary>
    public Func<string, (long DurationMicroseconds, int SampleRate, int Channels)>? FormatProbe { get; set; }

    /// <summary>Decoded-size budget enforced with <see cref="FormatProbe"/> (default 0 = unlimited; Android uses <see cref="SoundClipBudget.DefaultBudgetBytes"/>).</summary>
    public long DecodedBudgetBytes { get; set; }

    /// <inheritdoc />
    public ValueTask<SoundEffectLoadResult> LoadAsync(AudioClipSource source, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (source.Validate() != SoundEffectLoadStatus.Loaded || !source.TryGetLocalPath(out string path))
        {
            return Result(SoundEffectLoadStatus.NotFound);
        }

        if (Array.IndexOf(s_extensions, Path.GetExtension(path).ToLowerInvariant()) < 0)
        {
            return Result(SoundEffectLoadStatus.UnsupportedFormat);
        }

        long durationMs = (long)DefaultClipDuration.TotalMilliseconds;
        if (FormatProbe is { } probe)
        {
            (long us, int rate, int channels) = probe(path);
            if (DecodedBudgetBytes > 0 && !SoundClipBudget.Fits(us, rate, channels, DecodedBudgetBytes))
            {
                return Result(SoundEffectLoadStatus.TooLarge);
            }

            durationMs = Math.Max(1, us / 1000);
        }

        int id = ++_nextClip;
        _clipDurationsMs[id] = durationMs;
        return ValueTask.FromResult(new SoundEffectLoadResult(SoundEffectLoadStatus.Loaded, new SoundEffectId(id)));
    }

    /// <inheritdoc />
    public bool Play(SoundEffectId id, float volume = 1f, float rate = 1f)
    {
        long now = _owner.NowMs;
        if (!_clipDurationsMs.TryGetValue(id.Value, out long durationMs) ||
            !_voices.TryAcquire(now, VoicePolicy, out int voice, out int stolen))
        {
            return false;
        }

        if (stolen != 0)
        {
            StolenCount++;
        }

        if (IdlePolicy.OnPlay(now))
        {
            EngineStartCount++;
        }

        float r = Math.Clamp(rate, 0.5f, 2f);
        long end = now + Math.Max(1, (long)(durationMs / r));
        _voices.Commit(voice, ++_nextStream, end);
        _lastVoiceEndMs = Math.Max(_lastVoiceEndMs, end);
        PlayCount++;
        return true;
    }

    /// <inheritdoc />
    public void StopAll()
    {
        _voices.Clear();
        _lastVoiceEndMs = _owner.NowMs;
        _ = IdlePolicy.OnVoiceFinished(0, _owner.NowMs);
    }

    /// <inheritdoc />
    public void Unload(SoundEffectId id) => _ = _clipDurationsMs.Remove(id.Value);

    /// <summary>Simulates the OS stopping the engine for a configuration change; returns <c>true</c> when it restarted.</summary>
    public bool SimulateConfigurationChange()
    {
        bool restarted = IdlePolicy.OnConfigurationChange(IdlePolicy.IsRunning);
        if (restarted)
        {
            EngineStartCount++;
        }

        return restarted;
    }

    internal void OnClockAdvanced(long nowMs)
    {
        if (!IdlePolicy.IsRunning || _voices.ActiveCount(nowMs) > 0)
        {
            return;
        }

        if (IdlePolicy.StopDeadlineMs < 0)
        {
            // The last voice ended at _lastVoiceEndMs: arm the one-shot stop relative to that moment.
            _ = IdlePolicy.OnVoiceFinished(0, Math.Min(_lastVoiceEndMs, nowMs));
        }

        if (IdlePolicy.OnIdleDeadline(0, nowMs))
        {
            EngineStopCount++;
        }
    }

    private static ValueTask<SoundEffectLoadResult> Result(SoundEffectLoadStatus status) =>
        ValueTask.FromResult(new SoundEffectLoadResult(status, SoundEffectId.None));
}
