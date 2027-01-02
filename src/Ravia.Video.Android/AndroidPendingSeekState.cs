namespace Ravia.Host.Android;

/// <summary>
/// Zero-GC seek deferral state for <c>AndroidMediaVideoPlayer</c> that needs no Android types,
/// so <c>Ravia.Video.Tests</c> can unit-test pre-prepare seek preservation, clamping, overwrite,
/// source-replacement discard, and disposal rules directly.
/// </summary>
internal struct AndroidPendingSeekState
{
    private const double MaxSeekMilliseconds = 9_007_199_254_740_992.0; // 2^53 ms (~285k years), exact in double and safe in long

    private bool _hasPending;
    private double _pendingSeconds;

    /// <summary>True when a seek was requested before <c>MediaPlayer</c> finished preparing.</summary>
    public readonly bool HasPending => _hasPending;

    /// <summary>
    /// Handles a seek request. Returns <c>true</c> when the player is prepared and the caller should
    /// invoke <c>MediaPlayer.SeekTo</c> immediately; returns <c>false</c> when the request was ignored
    /// (disposed, no player, or non-finite) or deferred until <c>OnPrepared</c>.
    /// </summary>
    public bool TryPrepareSeek(
        bool disposed,
        bool hasMediaPlayer,
        bool prepared,
        double positionSeconds,
        double durationSeconds,
        out double clampedSeconds,
        out long seekMilliseconds)
    {
        clampedSeconds = 0.0;
        seekMilliseconds = 0L;
        if (disposed || !hasMediaPlayer || !double.IsFinite(positionSeconds))
        {
            return false;
        }

        if (!prepared)
        {
            _hasPending = true;
            _pendingSeconds = Math.Max(0.0, positionSeconds);
            return false;
        }

        _hasPending = false;
        clampedSeconds = ClampSeekSeconds(positionSeconds, durationSeconds);
        seekMilliseconds = ToSeekMilliseconds(clampedSeconds);
        return true;
    }

    /// <summary>
    /// Consumes a deferred pre-prepare seek once <c>OnPrepared</c> fires and <paramref name="durationSeconds"/>
    /// is known. Returns <c>false</c> when no seek was queued.
    /// </summary>
    public bool TryConsumeOnPrepared(
        double durationSeconds,
        out double clampedSeconds,
        out long seekMilliseconds)
    {
        if (!_hasPending)
        {
            clampedSeconds = 0.0;
            seekMilliseconds = 0L;
            return false;
        }

        _hasPending = false;
        clampedSeconds = ClampSeekSeconds(_pendingSeconds, durationSeconds);
        seekMilliseconds = ToSeekMilliseconds(clampedSeconds);
        return true;
    }

    /// <summary>Discards any deferred pre-prepare seek (on source replacement, error, or disposal).</summary>
    public void Clear()
    {
        _hasPending = false;
        _pendingSeconds = 0.0;
    }

    internal static double ClampSeekSeconds(double positionSeconds, double durationSeconds)
    {
        double nonNegative = Math.Max(0.0, positionSeconds);
        return durationSeconds > 0.0 && double.IsFinite(durationSeconds)
            ? Math.Min(nonNegative, durationSeconds)
            : nonNegative;
    }

    internal static long ToSeekMilliseconds(double clampedSeconds)
    {
        double millis = Math.Clamp(clampedSeconds * 1000.0, 0.0, MaxSeekMilliseconds);
        return (long)Math.Round(millis);
    }
}
