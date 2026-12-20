namespace Ravia.Host;

// UI thread only. A ticket is never reused, including across attachment changes.
internal sealed class SurfaceRecoveryPump
{
    private Action<long, long>? _post;
    private Action? _cancel;
    private Func<bool>? _eligible;
    private long _sequence;
    private long _epoch;
    private long _postedEpoch;

    internal long Epoch => _epoch;
    internal long Ticket { get; private set; }
    internal long Due { get; private set; }
    internal TimeProvider Clock { get; private set; } = TimeProvider.System;
    internal bool Eligible => _eligible?.Invoke() ?? true;
    internal int DelayMilliseconds => (int)Math.Clamp(
        Math.Ceiling(Clock.GetElapsedTime(Clock.GetTimestamp(), Due).TotalMilliseconds), 0, 1000);

    internal void Bind(Action<long, long> post, Action cancel, Func<bool> eligible, TimeProvider? clock = null)
    {
        Cancel();
        _post = post;
        _cancel = cancel;
        _eligible = eligible;
        Clock = clock ?? TimeProvider.System;
    }

    internal void Cancel()
    {
        _epoch++;
        Ticket = 0;
        Due = 0;
        _cancel?.Invoke();
    }

    internal bool Request(long due)
    {
        if (_post is null || !Eligible || Ticket != 0) return false;
        _postedEpoch = _epoch;
        Due = due;
        Ticket = ++_sequence;
        _post(Ticket, due);
        return true;
    }

    internal bool Consume(long ticket)
    {
        if (ticket == 0 || ticket != Ticket || _postedEpoch != _epoch || !Eligible ||
            Clock.GetTimestamp() < Due) return false;
        Ticket = 0;
        Due = 0;
        return true;
    }
}
