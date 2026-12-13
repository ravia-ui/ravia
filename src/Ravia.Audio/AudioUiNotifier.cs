namespace Ravia.Audio;

/// <summary>
/// Coalescing audio-thread → UI-thread notifier. <see cref="Signal"/> may be called from any thread at any rate; it posts at
/// most one pending <c>onUi(owner)</c> call, and never more often than every <see cref="MinIntervalMilliseconds"/> (~30 Hz).
/// </summary>
/// <remarks>
/// Steady state is 0 B: the posted <see cref="Action"/> is cached at construction and <see cref="Signal"/> only touches
/// <see cref="Interlocked"/> flags. Signals arriving while a post is pending, or inside the rate window after a post, are
/// coalesced away; continuous sources (microphone buffers every ~10–40 ms) therefore refresh the UI at ≤ 30 Hz with no
/// timers. Audio threads must use this instead of <c>StateHasChanged</c>, which takes the host's pending-dirty lock.
/// </remarks>
public sealed class AudioUiNotifier : IDisposable
{
    /// <summary>Minimum spacing between two posts (33 ms ≈ 30 posts per second).</summary>
    public const long MinIntervalMilliseconds = 33;

    private readonly object _owner;
    private readonly Action<object> _onUi;
    private readonly Func<Action, bool> _poster;
    private readonly Func<long> _clock;
    private readonly Action _cachedRun;
    private int _pending;
    private int _disposed;
    private long _lastPostMs = long.MinValue / 2;
    private long _postCount;

    /// <summary>Creates a notifier.</summary>
    /// <param name="owner">State object passed to <paramref name="onUi"/> (typically the component).</param>
    /// <param name="onUi">UI-thread callback; pass a <c>static</c> lambda to avoid captures.</param>
    /// <param name="poster">Posts an action to the UI thread and wakes the frame loop; returns <c>false</c> when the host is gone.</param>
    /// <param name="clock">Monotonic milliseconds (default <see cref="Environment.TickCount64"/>).</param>
    public AudioUiNotifier(object owner, Action<object> onUi, Func<Action, bool> poster, Func<long>? clock = null)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(onUi);
        ArgumentNullException.ThrowIfNull(poster);
        _owner = owner;
        _onUi = onUi;
        _poster = poster;
        _clock = clock ?? DefaultClock;
        _cachedRun = Run;
    }

    /// <summary><c>true</c> while a post is queued and not yet drained by the UI thread.</summary>
    public bool IsPending => Volatile.Read(ref _pending) != 0;

    /// <summary>Number of posts issued (diagnostics/tests).</summary>
    public long PostCount => Interlocked.Read(ref _postCount);

    /// <summary>
    /// Requests a UI refresh. Thread-safe, lock-free and 0 B. Returns <c>true</c> when this call issued the post.
    /// </summary>
    public bool Signal()
    {
        if (Volatile.Read(ref _disposed) != 0 || Volatile.Read(ref _pending) != 0)
        {
            return false;
        }

        long now = _clock();
        if (now - Volatile.Read(ref _lastPostMs) < MinIntervalMilliseconds)
        {
            return false;
        }

        if (Interlocked.CompareExchange(ref _pending, 1, 0) != 0)
        {
            return false;
        }

        long previous = Volatile.Read(ref _lastPostMs);
        Volatile.Write(ref _lastPostMs, now);
        if (!_poster(_cachedRun))
        {
            // A refused post (host closing) must not consume the rate window.
            Volatile.Write(ref _lastPostMs, previous);
            Volatile.Write(ref _pending, 0);
            return false;
        }

        _ = Interlocked.Increment(ref _postCount);
        return true;
    }

    /// <summary>Stops future posts; a post already queued runs as a no-op.</summary>
    public void Dispose() => Volatile.Write(ref _disposed, 1);

    private static long DefaultClock() => Environment.TickCount64;

    private void Run()
    {
        Volatile.Write(ref _pending, 0);
        if (Volatile.Read(ref _disposed) == 0)
        {
            _onUi(_owner);
        }
    }
}
