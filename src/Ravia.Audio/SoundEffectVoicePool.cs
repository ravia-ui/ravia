namespace Ravia.Audio;

/// <summary>
/// Fixed-capacity, allocation-free voice table implementing the <see cref="SoundEffectVoicePolicy"/> rules for adapters that
/// track voices themselves (Android <c>SoundPool</c>, which reports no completion, and the InMemory fake). A voice is busy
/// until its estimated end time; the oldest busy voice is the one with the smallest start sequence.
/// </summary>
public sealed class SoundEffectVoicePool
{
    private const long Free = long.MinValue;

    private readonly int[] _streams;
    private readonly long[] _ends;
    private readonly long[] _starts;
    private long _sequence;

    /// <summary>Creates a pool with <paramref name="capacity"/> voices (1–32).</summary>
    public SoundEffectVoicePool(int capacity)
    {
        Capacity = Math.Clamp(capacity, 1, 32);
        _streams = new int[Capacity];
        _ends = new long[Capacity];
        _starts = new long[Capacity];
        Clear();
    }

    /// <summary>Maximum simultaneous voices.</summary>
    public int Capacity { get; }

    /// <summary>Counts voices still playing at <paramref name="nowMs"/>.</summary>
    public int ActiveCount(long nowMs)
    {
        int active = 0;
        for (int i = 0; i < _ends.Length; i++)
        {
            if (_ends[i] > nowMs)
            {
                active++;
            }
        }

        return active;
    }

    /// <summary>
    /// Picks a voice for a new sound: a free (or finished) slot first; otherwise the oldest busy slot under
    /// <see cref="SoundEffectVoicePolicy.StealOldest"/> (its platform stream id is returned in <paramref name="stolenStreamId"/>
    /// so the adapter can stop it). Returns <c>false</c> under <see cref="SoundEffectVoicePolicy.RejectNew"/> when all are busy.
    /// </summary>
    public bool TryAcquire(long nowMs, SoundEffectVoicePolicy policy, out int voice, out int stolenStreamId)
    {
        stolenStreamId = 0;
        int oldest = -1;
        for (int i = 0; i < _ends.Length; i++)
        {
            if (_ends[i] <= nowMs)
            {
                voice = i;
                return true;
            }

            if (oldest < 0 || _starts[i] < _starts[oldest])
            {
                oldest = i;
            }
        }

        if (policy != SoundEffectVoicePolicy.StealOldest)
        {
            voice = -1;
            return false;
        }

        voice = oldest;
        stolenStreamId = _streams[oldest];
        return true;
    }

    /// <summary>Marks <paramref name="voice"/> busy with a platform stream until <paramref name="endMs"/>.</summary>
    public void Commit(int voice, int streamId, long endMs)
    {
        _streams[voice] = streamId;
        _ends[voice] = endMs;
        _starts[voice] = ++_sequence;
    }

    /// <summary>Frees the voice playing <paramref name="streamId"/> (completion callbacks). Returns <c>false</c> when unknown.</summary>
    public bool ReleaseStream(int streamId)
    {
        for (int i = 0; i < _streams.Length; i++)
        {
            if (_streams[i] == streamId && _ends[i] != Free)
            {
                _ends[i] = Free;
                return true;
            }
        }

        return false;
    }

    /// <summary>Platform stream id of every busy voice at <paramref name="nowMs"/>, written to <paramref name="destination"/>.</summary>
    public int CopyActiveStreams(long nowMs, Span<int> destination)
    {
        int count = 0;
        for (int i = 0; i < _ends.Length && count < destination.Length; i++)
        {
            if (_ends[i] > nowMs)
            {
                destination[count++] = _streams[i];
            }
        }

        return count;
    }

    /// <summary>Frees every voice.</summary>
    public void Clear()
    {
        Array.Fill(_ends, Free);
        Array.Clear(_streams);
        Array.Clear(_starts);
    }
}
