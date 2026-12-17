using System.Runtime.CompilerServices;

namespace Ravia;

/// <summary>
/// Zero-GC reactive notification receiver implemented by <see cref="RaviaComponent"/>.
/// </summary>
public interface IRaviaObserver
{
    /// <summary>Invoked when an observed <see cref="IRaviaObservable"/> changes state.</summary>
    void OnObservableChanged();
}

/// <summary>
/// Zero-GC observable state contract for ViewModels and domain stores (no per-frame multicast
/// delegate allocations). Components bind via <see cref="RaviaComponent.Observe(IRaviaObservable)"/>
/// or <see cref="RaviaComponent.Observe{TObservable}(ref TObservable, TObservable)"/>.
/// </summary>
public interface IRaviaObservable
{
    /// <summary>Registers <paramref name="observer"/> to receive change notifications.</summary>
    void Subscribe(IRaviaObserver observer);

    /// <summary>Unregisters <paramref name="observer"/> so it no longer receives change notifications.</summary>
    void Unsubscribe(IRaviaObserver observer);
}

/// <summary>
/// Thread-safe, zero-GC observable base class for Ravia ViewModels and stores.
/// Uses a reusable flat array guarded by <see cref="Lock"/> with iteration-depth-deferred
/// compaction and releases <see cref="Lock"/> before invoking each observer callback so
/// <see cref="NotifyChanged"/> and repeated <see cref="Subscribe"/>/<see cref="Unsubscribe"/> swaps
/// allocate 0 B after warm-up, never deadlock on cross-notifying callbacks, and never invoke
/// observers that were unsubscribed earlier in the same notification pass.
/// </summary>
public abstract class RaviaObservable : IRaviaObservable
{
    private const int InitialCapacity = 4;

    private struct ObserverSlot
    {
        public IRaviaObserver? Observer;
        public ulong SubscribedVersion;
    }

    private readonly Lock _lock = new();
    private ObserverSlot[] _observers = Array.Empty<ObserverSlot>();
    private int _count;
    private int _notifyDepth;
    private ulong _version;
    private bool _needsCompaction;

    /// <summary>Number of currently subscribed live observers.</summary>
    public int ObserverCount
    {
        get
        {
            lock (_lock)
            {
                int live = 0;
                for (int i = 0; i < _count; i++)
                {
                    if (_observers[i].Observer is not null)
                    {
                        live++;
                    }
                }

                return live;
            }
        }
    }

    /// <inheritdoc />
    public void Subscribe(IRaviaObserver observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        lock (_lock)
        {
            int freeSlot = -1;
            for (int i = 0; i < _count; i++)
            {
                IRaviaObserver? existing = _observers[i].Observer;
                if (ReferenceEquals(existing, observer))
                {
                    return;
                }

                // Any vacated slot can be reused immediately; its bumped SubscribedVersion
                // excludes the new observer from all already-in-flight NotifyChanged snapshots.
                if (existing is null && freeSlot < 0)
                {
                    freeSlot = i;
                }
            }

            ulong subscribedVersion = ++_version;
            if (freeSlot >= 0)
            {
                _observers[freeSlot] = new ObserverSlot
                {
                    Observer = observer,
                    SubscribedVersion = subscribedVersion,
                };
                return;
            }

            if (_count == _observers.Length)
            {
                int nextCapacity = _observers.Length == 0 ? InitialCapacity : _observers.Length * 2;
                Array.Resize(ref _observers, nextCapacity);
            }

            _observers[_count++] = new ObserverSlot
            {
                Observer = observer,
                SubscribedVersion = subscribedVersion,
            };
        }
    }

    /// <inheritdoc />
    public void Unsubscribe(IRaviaObserver observer)
    {
        if (observer is null)
        {
            return;
        }

        lock (_lock)
        {
            for (int i = 0; i < _count; i++)
            {
                if (ReferenceEquals(_observers[i].Observer, observer))
                {
                    _observers[i] = default;
                    if (_notifyDepth > 0)
                    {
                        _needsCompaction = true;
                    }
                    else
                    {
                        CompactUnlocked();
                    }

                    return;
                }
            }
        }
    }

    /// <summary>
    /// Updates <paramref name="field"/> when <paramref name="value"/> differs (using
    /// <see cref="EqualityComparer{T}.Default"/> without boxing) and invokes <see cref="NotifyChanged"/> (0 B GC).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected bool SetField<T>(ref T field, T value)
    {
        if (RaviaParameterComparer.ValuesEqual(in field, in value))
        {
            return false;
        }

        field = value;
        NotifyChanged();
        return true;
    }

    /// <summary>
    /// Notifies all currently subscribed observers outside any lock with 0 B GC allocation.
    /// Safe to call from background threads, safe against cross-observable AB-BA deadlocks,
    /// skips observers unsubscribed before their turn, and excludes observers subscribed after
    /// the pass began while keeping slot storage strictly bounded by concurrent live observers.
    /// Like standard .NET events, a callback already dispatched on another thread may run
    /// concurrently with <see cref="Unsubscribe"/> (so <see cref="Unsubscribe"/> never blocks
    /// waiting on arbitrary user callbacks).
    /// </summary>
    protected void NotifyChanged()
    {
        int snapshotCount;
        ulong snapshotVersion;
        lock (_lock)
        {
            snapshotCount = _count;
            if (snapshotCount == 0)
            {
                return;
            }

            snapshotVersion = _version;
            _notifyDepth++;
        }

        try
        {
            for (int i = 0; i < snapshotCount; i++)
            {
                IRaviaObserver? obs;
                lock (_lock)
                {
                    if (i < _count)
                    {
                        ref ObserverSlot slot = ref _observers[i];
                        obs = slot.SubscribedVersion <= snapshotVersion ? slot.Observer : null;
                    }
                    else
                    {
                        obs = null;
                    }
                }

                obs?.OnObservableChanged();
            }
        }
        finally
        {
            lock (_lock)
            {
                _notifyDepth--;
                if (_notifyDepth == 0 && _needsCompaction)
                {
                    _needsCompaction = false;
                    CompactUnlocked();
                }
            }
        }
    }

    private void CompactUnlocked()
    {
        int write = 0;
        for (int read = 0; read < _count; read++)
        {
            ObserverSlot slot = _observers[read];
            if (slot.Observer is not null)
            {
                _observers[write++] = slot;
            }
        }

        if (write < _count)
        {
            Array.Clear(_observers, write, _count - write);
            _count = write;
        }
    }
}
