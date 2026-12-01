using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace Ravia;

public sealed unsafe partial class GpuViewportManager
{
    private static readonly ConditionalWeakTable<IGpuViewportBackend, SharedBackendPeers> s_sharedBackendPeers = new();

    private const string DeferredWithoutSubscriptionMessage =
        "Backend returned false from TryDestroyViewport without supporting cleanup-ready notifications " +
        "(SubscribeCleanupReady returned false). Implement SubscribeCleanupReady/UnsubscribeCleanupReady " +
        "to defer destruction, or retry explicitly via TryFlushPendingDestroys().";

    private readonly record struct PendingDestroyEntry(
        IGpuViewportBackend Backend,
        GpuViewportHandle Handle,
        bool SupportsCleanupReady);

    private PendingDestroyEntry[] _pendingDestroyEntries = [];
    private int _pendingDestroyCount;
    private int _pendingCleanupRetryFlag;
    private int _pendingSharedCapacityRetryFlag;
    private int _pendingSharedPurgeFlag;
    private int _hasSlotAwaitingCapacityFlag;
    private long _cleanupReadyGeneration;
    private long _sharedCapacityGeneration;
    private bool _backendSupportsCleanupReady;

    /// <summary>True when at least one deferred viewport handle destruction is awaiting retry on its owning backend.</summary>
    public bool HasPendingHandleDestroys => Volatile.Read(ref _pendingDestroyCount) > 0;

    /// <summary>True when a backend signaled readiness via <see cref="NotifyCleanupReady"/> to retry pending handle destruction.</summary>
    public bool HasPendingCleanupRetry => Volatile.Read(ref _pendingCleanupRetryFlag) != 0;

    /// <summary>True when a peer manager sharing the active backend freed capacity while a slot on this manager is awaiting capacity.</summary>
    public bool HasPendingSharedCapacityRetry => Volatile.Read(ref _pendingSharedCapacityRetryFlag) != 0;

    /// <summary>True when a peer manager purged the shared backend and this manager still has an unprocessed purge for mounted viewports.</summary>
    public bool HasPendingSharedPurge =>
        Volatile.Read(ref _pendingSharedPurgeFlag) != 0 &&
        Volatile.Read(ref _slotTable) is { HasAnySlots: true };

    /// <summary>
    /// Thread-safe readiness signal invoked by a backend (or host) when previously deferred handle
    /// destructions can be retried, waking the demand-driven loop without introducing an idle spin.
    /// Safe against races where a backend signals readiness after returning <c>false</c> from
    /// <see cref="IGpuViewportBackend.TryDestroyViewport"/> but before the handle is enqueued.
    /// </summary>
    public void NotifyCleanupReady()
    {
        if (_disposed)
        {
            return;
        }

        Interlocked.Increment(ref _cleanupReadyGeneration);
        if (!HasPendingHandleDestroys)
        {
            return;
        }

        int previous = Interlocked.Exchange(ref _pendingCleanupRetryFlag, 1);
        if (previous == 0)
        {
            Volatile.Read(ref _wakeup)?.Invoke();
        }
    }

    /// <summary>
    /// Informs the manager that an externally owned <paramref name="backend"/> has been disposed
    /// (for example, Android <c>OnSurfaceDestroyed</c> disposing the old <c>RaviaGpuSurface</c> after
    /// <see cref="RebindBackend"/>), releasing any pending destroy entries and cleanup subscription
    /// associated with that disposed backend.
    /// </summary>
    public void NotifyBackendDisposed(IGpuViewportBackend backend)
    {
        ArgumentNullException.ThrowIfNull(backend);
        if (_disposed)
        {
            return;
        }

        ClearPendingDestroysForBackend(backend);
        if (!ReferenceEquals(backend, _backend))
        {
            TryUnsubscribeCleanupReady(backend);
        }
    }

    /// <summary>
    /// Synchronously retries any deferred viewport handle destructions on their owning backends.
    /// When destruction frees capacity on the active backend while a mounted viewport is awaiting
    /// capacity (e.g., previously <c>BudgetExceeded</c>), schedules a redraw so the demand-driven
    /// loop prepares and renders it even if this flush ran before a previously signaled frame.
    /// Returns <c>true</c> when all pending destructions have completed.
    /// </summary>
    public bool TryFlushPendingDestroys()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _ = Interlocked.Exchange(ref _pendingCleanupRetryFlag, 0);
        bool freedCurrentBackend = false;
        try
        {
            _ = DrainPendingDestroys(
                suppressExceptions: false,
                isolateDetachedBackends: false,
                captureErrorForBackend: null,
                capturedError: out _,
                freedCurrentBackend: out freedCurrentBackend);
        }
        finally
        {
            if (freedCurrentBackend && _slotTable is not null && _slotTable.HasSlotAwaitingCapacity())
            {
                RequestRedraw();
            }
        }

        return !HasPendingHandleDestroys;
    }

    internal void DestroyViewportHandle(GpuViewportHandle handle)
    {
        if (!_disposed && handle.IsValid)
        {
            _ = TryDestroyOrDefer(_backend, handle, rethrow: true);
        }
    }

    internal void QueueHandleForDestroy(GpuViewportHandle handle)
    {
        if (!_disposed && _backend is not null && handle.IsValid)
        {
            EnqueuePendingDestroy(_backend, handle, _backendSupportsCleanupReady);
        }
    }

    internal void DrainPendingDestroysForDetach()
    {
        if (_disposed)
        {
            return;
        }

        _ = Interlocked.Exchange(ref _pendingCleanupRetryFlag, 0);
        _ = DrainPendingDestroys(suppressExceptions: false, isolateDetachedBackends: false);
        if (HasPendingHandleDestroys)
        {
            throw new InvalidOperationException(
                "One or more viewport handles could not be destroyed before detaching the manager; retry once the backend is ready.");
        }
    }

    private void DiscardHandleAfterResizeFailure(
        IGpuViewportBackend backend,
        ref GpuViewportSlotTable.ViewportSlot slot,
        FrameArena arena,
        int nodeCount)
    {
        // Always discard the backend handle on a fatal resize exception so custom backends that
        // retain their old backing stay strictly coherent with managed 0-byte accounting.
        // If TryDestroyViewport returns false or throws, enqueue (backend, handle) on the manager
        // so retries survive unmounts and backend handoffs while the original resize error propagates.
        GpuViewportHandle failedHandle = slot.Handle;
        slot.Handle = GpuViewportHandle.None;
        slot.AllocatedWidthPx = 0;
        slot.AllocatedHeightPx = 0;
        slot.TexturePurged = true;
        slot.BudgetExceeded = false;
        slot.NeedsRender = true;
        _ = Interlocked.Exchange(ref _hasSlotAwaitingCapacityFlag, 1);
        if (slot.NodeIndex != ElementNode.NoneIndex && (int)slot.NodeIndex < nodeCount)
        {
            arena.SetViewportHandle(slot.NodeIndex, GpuViewportHandle.None);
        }

        _ = TryDestroyOrDefer(backend, failedHandle, rethrow: false);
    }

    private static GpuViewportHandle CreateViewportLocked(IGpuViewportBackend backend, in GpuViewportOptions options)
    {
        SharedBackendPeers? peers = GetSharedBackendPeers(backend);
        peers?.EnterBackendLock();
        try
        {
            return backend.CreateViewport(in options);
        }
        finally
        {
            peers?.ExitBackendLock();
        }
    }

    private static bool TryResizeViewportLocked(IGpuViewportBackend backend, GpuViewportHandle handle, uint physicalWidth, uint physicalHeight)
    {
        SharedBackendPeers? peers = GetSharedBackendPeers(backend);
        peers?.EnterBackendLock();
        try
        {
            return backend.TryResizeViewport(handle, physicalWidth, physicalHeight);
        }
        finally
        {
            peers?.ExitBackendLock();
        }
    }

    private static bool TryDestroyViewportLocked(IGpuViewportBackend backend, GpuViewportHandle handle)
    {
        SharedBackendPeers? peers = GetSharedBackendPeers(backend);
        peers?.EnterBackendLock();
        try
        {
            return backend.TryDestroyViewport(handle);
        }
        finally
        {
            peers?.ExitBackendLock();
        }
    }

    private static GpuViewportStats GetViewportStatsLocked(IGpuViewportBackend backend)
    {
        SharedBackendPeers? peers = GetSharedBackendPeers(backend);
        peers?.EnterBackendLock();
        try
        {
            return backend.GetViewportStats();
        }
        finally
        {
            peers?.ExitBackendLock();
        }
    }

    internal GpuPipelineHandle CreatePipelineLocked(IGpuViewportBackend backend, in GpuPipelineDescriptor descriptor)
    {
        SharedBackendPeers? peers = GetSharedBackendPeers(backend);
        peers?.EnterBackendLock();
        try
        {
            return backend.CreatePipeline(in descriptor);
        }
        finally
        {
            peers?.ExitBackendLock();
        }
    }

    internal void DestroyPipelineLocked(IGpuViewportBackend backend, GpuPipelineHandle handle)
    {
        SharedBackendPeers? peers = GetSharedBackendPeers(backend);
        peers?.EnterBackendLock();
        try
        {
            backend.DestroyPipeline(handle);
        }
        finally
        {
            peers?.ExitBackendLock();
        }
    }

    internal GpuBufferHandle CreateBufferLocked(IGpuViewportBackend backend, GpuBufferUsage usage, uint sizeBytes, ReadOnlySpan<byte> initialData)
    {
        SharedBackendPeers? peers = GetSharedBackendPeers(backend);
        peers?.EnterBackendLock();
        try
        {
            return backend.CreateBuffer(usage, sizeBytes, initialData);
        }
        finally
        {
            peers?.ExitBackendLock();
        }
    }

    internal void UpdateBufferLocked(IGpuViewportBackend backend, GpuBufferHandle handle, uint offsetBytes, ReadOnlySpan<byte> data)
    {
        SharedBackendPeers? peers = GetSharedBackendPeers(backend);
        peers?.EnterBackendLock();
        try
        {
            backend.UpdateBuffer(handle, offsetBytes, data);
        }
        finally
        {
            peers?.ExitBackendLock();
        }
    }

    internal void DestroyBufferLocked(IGpuViewportBackend backend, GpuBufferHandle handle)
    {
        SharedBackendPeers? peers = GetSharedBackendPeers(backend);
        peers?.EnterBackendLock();
        try
        {
            backend.DestroyBuffer(handle);
        }
        finally
        {
            peers?.ExitBackendLock();
        }
    }

    private bool TryDestroyOrDefer(IGpuViewportBackend? backend, GpuViewportHandle handle, bool rethrow)
    {
        if (backend is null || !handle.IsValid)
        {
            return false;
        }

        bool supportsReadiness = ReferenceEquals(backend, _backend) && _backendSupportsCleanupReady;
        long genBefore = Volatile.Read(ref _cleanupReadyGeneration);
        try
        {
            if (TryDestroyViewportLocked(backend, handle))
            {
                NotifySharedBackendCapacityFreed(backend);
                return true;
            }

            EnqueuePendingDestroyAndRecheckGeneration(backend, handle, supportsReadiness, genBefore);
            if (!supportsReadiness && rethrow)
            {
                throw new InvalidOperationException(DeferredWithoutSubscriptionMessage);
            }

            return false;
        }
        catch
        {
            // Retain handle ownership on every exception (including ObjectDisposedException from an
            // internal dependency) until destruction succeeds or NotifyBackendDisposed confirms release.
            EnqueuePendingDestroyAndRecheckGeneration(backend, handle, supportsReadiness, genBefore);
            if (rethrow)
            {
                throw;
            }

            return false;
        }
    }

    private void EnqueuePendingDestroyAndRecheckGeneration(
        IGpuViewportBackend backend,
        GpuViewportHandle handle,
        bool supportsReadiness,
        long genBefore)
    {
        EnqueuePendingDestroy(backend, handle, supportsReadiness);
        // Full fence via Interlocked.Exchange in EnqueuePendingDestroy paired with Interlocked.Increment
        // in NotifyCleanupReady guarantees any readiness notification fired before enqueue is observed here.
        if (Volatile.Read(ref _cleanupReadyGeneration) != genBefore)
        {
            NotifyCleanupReady();
        }
    }

    private void EnqueuePendingDestroy(IGpuViewportBackend backend, GpuViewportHandle handle, bool supportsReadiness)
    {
        if (!handle.IsValid)
        {
            return;
        }

        int count = _pendingDestroyCount;
        for (int i = 0; i < count; i++)
        {
            if (ReferenceEquals(_pendingDestroyEntries[i].Backend, backend) &&
                _pendingDestroyEntries[i].Handle == handle)
            {
                return;
            }
        }

        if (count == _pendingDestroyEntries.Length)
        {
            int nextCap = _pendingDestroyEntries.Length == 0 ? 4 : _pendingDestroyEntries.Length * 2;
            Array.Resize(ref _pendingDestroyEntries, nextCap);
        }

        _pendingDestroyEntries[count] = new PendingDestroyEntry(backend, handle, supportsReadiness);
        _ = Interlocked.Exchange(ref _pendingDestroyCount, count + 1);
    }

    private static void ThrowCapturedCleanupError(Exception error) =>
        ExceptionDispatchInfo.Capture(error).Throw();

    private bool DrainPendingDestroys(
        bool suppressExceptions = false,
        bool isolateDetachedBackends = false) =>
        DrainPendingDestroys(
            suppressExceptions,
            isolateDetachedBackends,
            captureErrorForBackend: null,
            capturedError: out _,
            freedCurrentBackend: out _);

    private bool DrainPendingDestroys(
        bool suppressExceptions,
        bool isolateDetachedBackends,
        IGpuViewportBackend? captureErrorForBackend,
        out Exception? capturedError) =>
        DrainPendingDestroys(
            suppressExceptions,
            isolateDetachedBackends,
            captureErrorForBackend,
            out capturedError,
            freedCurrentBackend: out _);

    private bool DrainPendingDestroys(
        bool suppressExceptions,
        bool isolateDetachedBackends,
        IGpuViewportBackend? captureErrorForBackend,
        out Exception? capturedError,
        out bool freedCurrentBackend)
    {
        capturedError = null;
        freedCurrentBackend = false;
        int count = _pendingDestroyCount;
        if (count == 0)
        {
            return false;
        }

        bool freedCurrentBackendBudget = false;
        Exception? firstError = null;
        int write = 0;
        for (int read = 0; read < count; read++)
        {
            PendingDestroyEntry entry = _pendingDestroyEntries[read];
            if (!entry.Handle.IsValid)
            {
                continue;
            }

            bool isCurrentBackend = ReferenceEquals(entry.Backend, _backend);
            bool matchesCaptureTarget = captureErrorForBackend is not null &&
                ReferenceEquals(entry.Backend, captureErrorForBackend);
            bool destroyed;
            try
            {
                destroyed = TryDestroyViewportLocked(entry.Backend, entry.Handle);
            }
            catch (Exception ex)
            {
                // Do not treat arbitrary exceptions (including ObjectDisposedException from internal
                // backend dependencies) as confirmed destruction; retain ownership until confirmed
                // via TryDestroyViewport returning true or explicit NotifyBackendDisposed(backend).
                _pendingDestroyEntries[write++] = entry;
                if (matchesCaptureTarget)
                {
                    capturedError ??= ex;
                }

                if (isCurrentBackend || !isolateDetachedBackends)
                {
                    firstError ??= ex;
                }

                continue;
            }

            if (destroyed)
            {
                if (isCurrentBackend)
                {
                    freedCurrentBackendBudget = true;
                }

                DetachSubscriptionIfOrphaned(entry.Backend, write, read + 1, count);
                NotifySharedBackendCapacityFreed(entry.Backend);
            }
            else
            {
                _pendingDestroyEntries[write++] = entry;
                if (!entry.SupportsCleanupReady)
                {
                    if (matchesCaptureTarget)
                    {
                        capturedError ??= new InvalidOperationException(DeferredWithoutSubscriptionMessage);
                    }

                    if (isCurrentBackend || !isolateDetachedBackends)
                    {
                        firstError ??= new InvalidOperationException(DeferredWithoutSubscriptionMessage);
                    }
                }
            }
        }

        Array.Clear(_pendingDestroyEntries, write, count - write);
        _ = Interlocked.Exchange(ref _pendingDestroyCount, write);
        freedCurrentBackend = freedCurrentBackendBudget;

        if (firstError is not null && !suppressExceptions)
        {
            ExceptionDispatchInfo.Capture(firstError).Throw();
        }

        return freedCurrentBackendBudget;
    }

    private void ClearPendingDestroysForBackend(IGpuViewportBackend? backend)
    {
        int count = _pendingDestroyCount;
        if (backend is null || count == 0)
        {
            return;
        }

        int write = 0;
        for (int read = 0; read < count; read++)
        {
            PendingDestroyEntry entry = _pendingDestroyEntries[read];
            if (!ReferenceEquals(entry.Backend, backend))
            {
                _pendingDestroyEntries[write++] = entry;
            }
        }

        Array.Clear(_pendingDestroyEntries, write, count - write);
        _ = Interlocked.Exchange(ref _pendingDestroyCount, write);
    }

    private bool TryGetPendingSupportForBackend(IGpuViewportBackend backend, out bool supportsCleanupReady)
    {
        int count = _pendingDestroyCount;
        for (int i = 0; i < count; i++)
        {
            if (ReferenceEquals(_pendingDestroyEntries[i].Backend, backend))
            {
                supportsCleanupReady = _pendingDestroyEntries[i].SupportsCleanupReady;
                return true;
            }
        }

        supportsCleanupReady = false;
        return false;
    }

    private bool HasPendingEntriesForBackend(IGpuViewportBackend backend) =>
        TryGetPendingSupportForBackend(backend, out _);

    private void DetachSubscriptionIfOrphaned(
        IGpuViewportBackend backend,
        int keptPrefixCount,
        int remainingStart,
        int originalCount)
    {
        if (ReferenceEquals(backend, _backend))
        {
            return;
        }

        for (int i = 0; i < keptPrefixCount; i++)
        {
            if (ReferenceEquals(_pendingDestroyEntries[i].Backend, backend))
            {
                return;
            }
        }

        for (int i = remainingStart; i < originalCount; i++)
        {
            if (ReferenceEquals(_pendingDestroyEntries[i].Backend, backend))
            {
                return;
            }
        }

        TryUnsubscribeCleanupReady(backend);
    }

    private void TryUnsubscribeCleanupReady(IGpuViewportBackend backend)
    {
        try
        {
            backend.UnsubscribeCleanupReady(_notifyCleanupReady);
        }
        catch (ObjectDisposedException)
        {
            // Explicit NotifyBackendDisposed on an already-disposed backend.
        }
    }

    private static Action CreateWeakCleanupReadyCallback(GpuViewportManager manager)
    {
        // Hold only a weak reference inside the delegate stored by backends so abandoned managers
        // remain collectible and their finalizer can free unmanaged slabs while the backend stays alive.
        var weak = new WeakReference<GpuViewportManager>(manager);
        return () =>
        {
            if (weak.TryGetTarget(out GpuViewportManager? target))
            {
                target.NotifyCleanupReady();
            }
        };
    }

    private static SharedBackendPeers? GetSharedBackendPeers(IGpuViewportBackend? backend) =>
        backend is not null && s_sharedBackendPeers.TryGetValue(backend, out SharedBackendPeers? peers) ? peers : null;

    private void RegisterSharedBackendPeer(IGpuViewportBackend? backend)
    {
        if (backend is null)
        {
            return;
        }

        SharedBackendPeers peers = s_sharedBackendPeers.GetOrCreateValue(backend);
        peers.Add(this);
    }

    private void UnregisterSharedBackendPeer(IGpuViewportBackend? backend)
    {
        if (backend is not null && s_sharedBackendPeers.TryGetValue(backend, out SharedBackendPeers? peers))
        {
            peers.Remove(this);
        }
    }

    private void NotifySharedBackendCapacityFreed(IGpuViewportBackend? backend)
    {
        if (backend is not null && s_sharedBackendPeers.TryGetValue(backend, out SharedBackendPeers? peers))
        {
            peers.NotifyOtherManagersCapacityFreed(this);
        }
    }

    private void PublishAwaitingCapacityAndRecheckGeneration(GpuViewportSlotTable slotTable, long capacityGenBefore)
    {
        bool awaitingCapacity = slotTable.HasSlotAwaitingCapacity();
        // Full StoreLoad barrier paired with Interlocked.Increment in OnSharedBackendCapacityFreed
        // guarantees any capacity release that occurred after a denied resize is never missed.
        _ = Interlocked.Exchange(ref _hasSlotAwaitingCapacityFlag, awaitingCapacity ? 1 : 0);
        if (awaitingCapacity && Volatile.Read(ref _sharedCapacityGeneration) != capacityGenBefore)
        {
            if (Interlocked.Exchange(ref _pendingSharedCapacityRetryFlag, 1) == 0)
            {
                Volatile.Read(ref _wakeup)?.Invoke();
            }
        }
    }

    private void OnSharedBackendCapacityFreed()
    {
        if (_disposed)
        {
            return;
        }

        Interlocked.Increment(ref _sharedCapacityGeneration);
        if (Volatile.Read(ref _hasSlotAwaitingCapacityFlag) == 0)
        {
            return;
        }

        if (Interlocked.Exchange(ref _pendingSharedCapacityRetryFlag, 1) == 0)
        {
            Volatile.Read(ref _wakeup)?.Invoke();
        }
    }

    private void MarkSharedBackendPurged()
    {
        if (_disposed)
        {
            return;
        }

        Interlocked.Increment(ref _sharedCapacityGeneration);
        _ = Interlocked.Exchange(ref _pendingSharedPurgeFlag, 1);
    }

    private void WakeAfterSharedBackendPurge()
    {
        if (_disposed)
        {
            return;
        }

        GpuViewportSlotTable? slots = Volatile.Read(ref _slotTable);
        if (slots is { HasAnySlots: true })
        {
            RequestRedraw();
        }
    }

    private sealed class SharedBackendPeers
    {
        private readonly Lock _lock = new();
        private readonly Lock _backendLock = new();
        private WeakReference<GpuViewportManager>[] _peers = [];

        public void EnterBackendLock() => _backendLock.Enter();
        public void ExitBackendLock() => _backendLock.Exit();

        public void Add(GpuViewportManager manager)
        {
            lock (_lock)
            {
                WeakReference<GpuViewportManager>[] current = _peers;
                // Single pass ensures dead weak targets collected mid-copy can never leave null entries.
                var buffer = new WeakReference<GpuViewportManager>[current.Length + 1];
                int write = 0;
                for (int i = 0; i < current.Length; i++)
                {
                    WeakReference<GpuViewportManager> weak = current[i];
                    if (weak.TryGetTarget(out GpuViewportManager? existing))
                    {
                        if (ReferenceEquals(existing, manager))
                        {
                            return;
                        }

                        buffer[write++] = weak;
                    }
                }

                buffer[write++] = new WeakReference<GpuViewportManager>(manager);
                WeakReference<GpuViewportManager>[] next = write == buffer.Length ? buffer : buffer[..write];
                Volatile.Write(ref _peers, next);
            }
        }

        public void Remove(GpuViewportManager manager)
        {
            lock (_lock)
            {
                WeakReference<GpuViewportManager>[] current = _peers;
                if (current.Length == 0)
                {
                    return;
                }

                // Single pass ensures dead weak targets collected mid-copy can never leave null entries.
                var buffer = new WeakReference<GpuViewportManager>[current.Length];
                int write = 0;
                bool changed = false;
                for (int i = 0; i < current.Length; i++)
                {
                    WeakReference<GpuViewportManager> weak = current[i];
                    if (weak.TryGetTarget(out GpuViewportManager? existing))
                    {
                        if (ReferenceEquals(existing, manager))
                        {
                            changed = true;
                            continue;
                        }

                        buffer[write++] = weak;
                    }
                    else
                    {
                        changed = true;
                    }
                }

                if (!changed)
                {
                    return;
                }

                WeakReference<GpuViewportManager>[] next = write == 0
                    ? []
                    : (write == buffer.Length ? buffer : buffer[..write]);
                Volatile.Write(ref _peers, next);
            }
        }

        public void NotifyOtherManagersCapacityFreed(GpuViewportManager source)
        {
            // Lock-free, 0-byte-GC traversal over copy-on-write weak references for any manager count.
            WeakReference<GpuViewportManager>[] snapshot = Volatile.Read(ref _peers);
            for (int i = 0; i < snapshot.Length; i++)
            {
                if (snapshot[i].TryGetTarget(out GpuViewportManager? peer) && !ReferenceEquals(peer, source))
                {
                    peer.OnSharedBackendCapacityFreed();
                }
            }
        }

        public void MarkOtherManagersPurged(GpuViewportManager source)
        {
            // Called inside _purgeLock write lock; performs only atomic flag writes (no user callbacks).
            WeakReference<GpuViewportManager>[] snapshot = Volatile.Read(ref _peers);
            for (int i = 0; i < snapshot.Length; i++)
            {
                if (snapshot[i].TryGetTarget(out GpuViewportManager? peer) && !ReferenceEquals(peer, source))
                {
                    peer.MarkSharedBackendPurged();
                }
            }
        }

        public void WakeOtherManagersAfterPurge(GpuViewportManager source)
        {
            // Called after releasing _purgeLock write lock so host wakeups never execute under lock.
            WeakReference<GpuViewportManager>[] snapshot = Volatile.Read(ref _peers);
            for (int i = 0; i < snapshot.Length; i++)
            {
                if (snapshot[i].TryGetTarget(out GpuViewportManager? peer) && !ReferenceEquals(peer, source))
                {
                    peer.WakeAfterSharedBackendPurge();
                }
            }
        }
    }
}
