using System.Diagnostics.CodeAnalysis;
using Android.Content;
using Android.Media;

namespace Ravia.Audio.Android;

/// <summary>
/// <c>SoundPool</c> sound effects (<c>USAGE_ASSISTANCE_SONIFICATION</c>, <c>maxStreams = MaxPolyphony</c>). Loads fail fast
/// with <see cref="SoundEffectLoadStatus.TooLarge"/> when the decoded size estimated by <c>MediaExtractor</c> exceeds the
/// ~1 MiB <c>SoundPool</c> budget (<see cref="SoundClipBudget"/>). <c>SoundPool</c> reports no completion, so voices are
/// tracked by estimated end time in a <see cref="SoundEffectVoicePool"/>. <see cref="Play"/> is 0 B.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed class AndroidSoundEffects : Java.Lang.Object, ISoundEffects, SoundPool.IOnLoadCompleteListener
{
    private readonly AndroidAudioService _owner;
    private readonly SoundEffectVoicePool _voices;
    private readonly Dictionary<int, long> _durationsMs = [];
    private readonly Dictionary<int, TaskCompletionSource<int>> _pendingLoads = [];
    private SoundPool? _pool;

    public AndroidSoundEffects(AndroidAudioService owner, Context context)
    {
        _ = context;
        _owner = owner;
        _voices = new SoundEffectVoicePool(owner.Options.MaxPolyphony);
    }

    public int MaxPolyphony => _voices.Capacity;

    public int ActiveVoices => _voices.ActiveCount(Environment.TickCount64);

    public async ValueTask<SoundEffectLoadResult> LoadAsync(AudioClipSource source, CancellationToken ct = default)
    {
        if (source.Validate() != SoundEffectLoadStatus.Loaded || !source.TryGetLocalPath(out string path))
        {
            return new SoundEffectLoadResult(SoundEffectLoadStatus.NotFound, SoundEffectId.None);
        }

        _owner.MainThread.CaptureCurrentContext();
        (bool hasAudio, long durationUs, int sampleRate, int channels) = await Task.Run(() => Probe(path), ct).ConfigureAwait(true);
        if (!hasAudio)
        {
            return new SoundEffectLoadResult(SoundEffectLoadStatus.UnsupportedFormat, SoundEffectId.None);
        }

        if (!SoundClipBudget.Fits(durationUs, sampleRate, channels, _owner.Options.SoundEffectBudgetBytes))
        {
            return new SoundEffectLoadResult(SoundEffectLoadStatus.TooLarge, SoundEffectId.None);
        }

        SoundPool pool = EnsurePool();
        var tcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        int sampleId = pool.Load(path, 1);
        if (sampleId <= 0)
        {
            return new SoundEffectLoadResult(SoundEffectLoadStatus.Failed, SoundEffectId.None);
        }

        _pendingLoads[sampleId] = tcs;
        int status = await tcs.Task.WaitAsync(ct).ConfigureAwait(true);
        if (status != 0)
        {
            _ = pool.Unload(sampleId);
            return new SoundEffectLoadResult(SoundEffectLoadStatus.UnsupportedFormat, SoundEffectId.None);
        }

        _durationsMs[sampleId] = Math.Max(1, durationUs / 1000);
        return new SoundEffectLoadResult(SoundEffectLoadStatus.Loaded, new SoundEffectId(sampleId));
    }

    public bool Play(SoundEffectId id, float volume = 1f, float rate = 1f)
    {
        SoundPool? pool = _pool;
        long now = Environment.TickCount64;
        if (pool is null ||
            !_durationsMs.TryGetValue(id.Value, out long durationMs) ||
            !_voices.TryAcquire(now, _owner.Options.VoicePolicy, out int voice, out int stolen))
        {
            return false;
        }

        if (stolen != 0)
        {
            pool.Stop(stolen);
        }

        float gain = Math.Clamp(volume, 0f, 1f);
        float r = Math.Clamp(rate, 0.5f, 2f);
        int stream = pool.Play(id.Value, gain, gain, 1, 0, r);
        if (stream == 0)
        {
            return false;
        }

        _voices.Commit(voice, stream, now + Math.Max(1, (long)(durationMs / r)));
        return true;
    }

    public void StopAll()
    {
        SoundPool? pool = _pool;
        if (pool is null)
        {
            return;
        }

        Span<int> streams = stackalloc int[32];
        int count = _voices.CopyActiveStreams(Environment.TickCount64, streams);
        for (int i = 0; i < count; i++)
        {
            pool.Stop(streams[i]);
        }

        _voices.Clear();
    }

    public void Unload(SoundEffectId id)
    {
        if (_pool is not null && _durationsMs.Remove(id.Value))
        {
            _ = _pool.Unload(id.Value);
        }
    }

    public void OnLoadComplete(SoundPool? soundPool, int sampleId, int status)
    {
        if (_pendingLoads.Remove(sampleId, out TaskCompletionSource<int>? tcs))
        {
            _ = tcs.TrySetResult(status);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _pool?.Release();
            _pool?.Dispose();
            _pool = null;
        }

        base.Dispose(disposing);
    }

    private SoundPool EnsurePool()
    {
        if (_pool is not null)
        {
            return _pool;
        }

        using AudioAttributes attributes = new AudioAttributes.Builder()
            .SetUsage(AudioUsageKind.AssistanceSonification)!
            .SetContentType(AudioContentType.Sonification)!
            .Build()!;
        _pool = new SoundPool.Builder()
            .SetMaxStreams(MaxPolyphony)!
            .SetAudioAttributes(attributes)!
            .Build()!;
        _pool.SetOnLoadCompleteListener(this);
        return _pool;
    }

    private static (bool HasAudio, long DurationUs, int SampleRate, int Channels) Probe(string path)
    {
        using var extractor = new MediaExtractor();
        try
        {
            extractor.SetDataSource(path);
            for (int i = 0; i < extractor.TrackCount; i++)
            {
                using MediaFormat format = extractor.GetTrackFormat(i);
                string? mime = format.GetString(MediaFormat.KeyMime);
                if (mime is null || !mime.StartsWith("audio/", StringComparison.Ordinal))
                {
                    continue;
                }

                long duration = format.ContainsKey(MediaFormat.KeyDuration) ? format.GetLong(MediaFormat.KeyDuration) : 0;
                int rate = format.ContainsKey(MediaFormat.KeySampleRate) ? format.GetInteger(MediaFormat.KeySampleRate) : 0;
                int channels = format.ContainsKey(MediaFormat.KeyChannelCount) ? format.GetInteger(MediaFormat.KeyChannelCount) : 0;
                return (true, duration, rate, channels);
            }

            return (false, 0, 0, 0);
        }
        catch (Java.IO.IOException)
        {
            return (false, 0, 0, 0);
        }
        finally
        {
            extractor.Release();
        }
    }
}
