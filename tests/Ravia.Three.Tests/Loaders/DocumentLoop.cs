using System.Collections.Concurrent;
using Xunit;

namespace Ravia.Three.Tests.Loaders;

internal class DocumentLoop : IDisposable
{
    private readonly ConcurrentQueue<Action> _posts = new();
    private Action<long>? _frame;
    private long _serial;
    private bool _rejectPosts;
    private bool _postElsewhere;
    internal readonly LoadingManager Manager;

    internal DocumentLoop()
    {
        Manager = NewManager();
    }

    internal bool RejectPosts
    {
        get => Volatile.Read(ref _rejectPosts);
        set => Volatile.Write(ref _rejectPosts, value);
    }

    /// <summary>Runs posts on another thread, as a wrong dispatcher does.</summary>
    internal bool PostElsewhere
    {
        get => Volatile.Read(ref _postElsewhere);
        set => Volatile.Write(ref _postElsewhere, value);
    }

    private bool Post(Action action)
    {
        if (RejectPosts) return false;
        if (PostElsewhere) _ = Task.Run(action);
        else _posts.Enqueue(action);
        return true;
    }

    private bool Next(Action<long> frame)
    {
        Assert.Null(_frame);
        _frame = frame;
        return true;
    }

    internal bool Other(Action<long> frame) => Next(frame);
    internal LoadingManager NewManager(CancellationToken shutdown = default) => new(shutdown, Post, Next);

    internal long Advance()
    {
        var frame = _frame!;
        _frame = null;
        long before = GC.GetAllocatedBytesForCurrentThread();
        frame(++_serial);
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    internal bool HasPendingPost => !_posts.IsEmpty;
    internal void WaitForFrame() => Wait(() => _frame is not null, false);

    internal void Wait(Func<bool> done, bool advance = true)
    {
        long until = Environment.TickCount64 + 10000;
        while (!done())
        {
            while (_posts.TryDequeue(out var a)) a();
            if (advance && _frame is { } frame)
            {
                _frame = null;
                frame(++_serial);
            }

            Assert.True(Environment.TickCount64 < until, "Timed out waiting for asset delivery.");
            Thread.Sleep(1);
        }
    }

    public void Dispose() => Manager.Dispose();
}
