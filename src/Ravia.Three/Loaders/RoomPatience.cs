namespace Ravia.Three.Loaders;

/// <summary>
/// The patience of one waiter for <see cref="DecodeScheduler.HasRoom"/>. Pixels that nobody draws would keep the room for
/// good, so a while after <see cref="Start"/> they are dropped (<see cref="DecodeScheduler.MakeRoom"/>). It runs once: the
/// waiter starts it again when something changed and there is still no room, so nothing polls.
/// </summary>
/// <param name="manager">The manager that posts to the owner thread, or null if there is none now. Called on any thread.</param>
/// <param name="retry">Runs on the owner thread when the drop made room.</param>
/// <param name="lost">Runs on any thread when the owner thread of this manager could not be reached; the next change starts it again.</param>
internal sealed class RoomPatience(Func<LoadingManager?> manager, Action retry, Action<LoadingManager?>? lost = null)
{
    private System.Threading.Timer? _timer;
    private long _bytes;

    /// <summary>How long undrawn pixels may keep a waiter: long enough for every visible one to be drawn.</summary>
    internal static int Milliseconds { get; set; } = 1000;

    /// <summary>Owner thread. Does nothing while it runs.</summary>
    internal void Start(long bytes)
    {
        _bytes = bytes;
        if (Volatile.Read(ref _timer) is not null) return;
        var timer = new System.Threading.Timer(Elapsed); // Its state is the timer itself.
        Volatile.Write(ref _timer, timer);
        _ = timer.Change(Milliseconds, Timeout.Infinite);
    }

    internal void Stop() => Interlocked.Exchange(ref _timer, null)?.Dispose();

    /// <summary>Ends <paramref name="timer"/>, or returns false if it was stopped before. A newer one keeps running.</summary>
    private bool Stop(System.Threading.Timer timer)
    {
        if (!ReferenceEquals(Interlocked.CompareExchange(ref _timer, null, timer), timer)) return false;
        timer.Dispose();
        return true;
    }

    private void Elapsed(object? state)
    {
        var timer = (System.Threading.Timer)state!;
        LoadingManager? owner = manager();
        if (owner?.Post(() => Drop(timer, owner)) != true && Stop(timer)) lost?.Invoke(owner);
    }

    private void Drop(System.Threading.Timer timer, LoadingManager owner)
    {
        if (!Stop(timer)) return;
        if (!owner.IsOwner)
        {
            lost?.Invoke(owner); // The dispatcher runs posts on another thread.
            return;
        }

        DecodeScheduler.MakeRoom(_bytes);
        if (DecodeScheduler.HasRoom(_bytes)) retry(); // Otherwise the next change does.
    }
}
