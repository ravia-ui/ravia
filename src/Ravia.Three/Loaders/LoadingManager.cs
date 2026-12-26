using Ravia.Three.Components;
using Ravia.Three.Loaders;

namespace Ravia.Three;

/// <summary>Opens a caller-owned stream for a package and a normalized, case-sensitive logical path on a worker.</summary>
public delegate Stream? ModelAssetOpen(string packageId, string path);

/// <summary>Stage of an asset request, including its dependencies.</summary>
public enum LoadStage
{
    /// <summary>Started the root.</summary>
    Started,
    /// <summary>Discovered dependencies.</summary>
    Discovered,
    /// <summary>Received bytes.</summary>
    Receiving,
    /// <summary>Finished a resource.</summary>
    ItemCompleted,
    /// <summary>Published the document.</summary>
    Completed,
    /// <summary>Failed before publication.</summary>
    Failed,
    /// <summary>Cancelled before publication.</summary>
    Cancelled,
}

/// <summary>Monotone received byte and resource counters for one request. Total is null while unknown.</summary>
public readonly record struct LoadProgress(long RequestId, int Completed, int Discovered, long Bytes, long? Total, LoadStage Stage);

/// <summary>Owner-thread publication and progress for model loaders. Dispose on the owner before the dispatcher exits.</summary>
public sealed class LoadingManager : IDisposable
{
    private readonly ThreeState? _state;
    private readonly Func<Action, bool> _post;
    private readonly CancellationTokenSource _lifetime;
    private readonly int _owner = Environment.CurrentManagedThreadId;
    private bool _disposed;

    /// <summary>Connects publication to a canvas. In manual mode call Advance to drain completions.</summary>
    public LoadingManager(ThreeState state, CancellationToken shutdown, Func<Action, bool>? tryPost = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ObjectDisposedException.ThrowIf(state.IsDisposed, state);
        _state = state;
        _post = tryPost ?? Capture();
        Pump = AssetPump.For(state);
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(shutdown);
        Lifetime = _lifetime.Token;
        state.AssetShutdown += Dispose;
    }

    /// <summary>Uses a dispatcher and a shared scheduler that requests a future tick with a strictly increasing serial.</summary>
    public LoadingManager(CancellationToken shutdown, Func<Action, bool> tryPost, Func<Action<long>, bool> requestNextFrame)
    {
        ArgumentNullException.ThrowIfNull(tryPost);
        ArgumentNullException.ThrowIfNull(requestNextFrame);
        _post = tryPost;
        Pump = AssetPump.For(requestNextFrame);
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(shutdown);
        Lifetime = _lifetime.Token;
    }

    /// <summary>Coalesced owner-thread progress. Subscriber exceptions are isolated.</summary>
    public event Action<LoadProgress>? Progress;

    internal CancellationToken Lifetime { get; }

    /// <summary>The canvas of this manager; <see langword="null"/> for a standalone scheduler.</summary>
    internal ThreeState? State => _state;

    internal AssetPump Pump { get; }

    internal void CheckOwner()
    {
        if (_owner != Environment.CurrentManagedThreadId) throw new InvalidOperationException("Use the loading manager on its owner thread.");
        Lifetime.ThrowIfCancellationRequested();
    }

    internal bool Post(Action action)
    {
        try
        {
            return !Lifetime.IsCancellationRequested && _post(action);
        }
        catch (Exception)
        {
            return false;
        }
    }

    internal void Cancelled(LoadProgress terminal)
    {
        if (Progress is null) return;
        // Never nest the terminal event inside an observer or a frame. Shutdown may
        // already be signalled but an owner dispatcher can still accept its final post.
        ThreadPool.UnsafeQueueUserWorkItem(static item => item.Manager.PostTerminal(item.Terminal),
            (Manager: this, Terminal: terminal), preferLocal: false);
    }

    private void PostTerminal(LoadProgress terminal)
    {
        try
        {
            _post(() =>
            {
                if (IsOwner) Notify(terminal);
            });
        }
        catch (Exception)
        {
            // A stopped dispatcher cannot receive further notifications.
        }
    }

    internal bool IsOwner => _owner == Environment.CurrentManagedThreadId;

    internal void Notify(LoadProgress progress)
    {
        foreach (Action<LoadProgress> listener in Delegate.EnumerateInvocationList(Progress))
        {
            try
            {
                listener(progress);
            }
            catch (Exception)
            {
                // A failed observer cannot veto publication or prevent other observers from running.
            }
        }
    }

    private static Func<Action, bool> Capture()
    {
        var context = SynchronizationContext.Current ?? throw new InvalidOperationException("Supply an owner dispatcher.");
        return action =>
        {
            context.Post(static state => ((Action)state!).Invoke(), action);
            return true;
        };
    }

    /// <summary>Cancels worker and pending publication work. Idempotent on the owner thread.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_state is not null) _state.AssetShutdown -= Dispose;
        _lifetime.Cancel();
        _lifetime.Dispose();
    }
}
