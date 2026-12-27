namespace Ravia.Host;

public sealed partial class HostAppearanceCoordinator
{
    // UI-thread only. Embedded dispatchers can execute a post synchronously on the UI thread.
    private bool _postingContinuation;
    private bool _inlineContinuation;

    /// <summary>
    /// Flushes all coalesced pending appearance updates across live windows on the UI thread (0 B GC).
    /// </summary>
    public void FlushPendingNotifications()
    {
        // Lock-free fast path when completely clean and no latch is armed.
        if (Volatile.Read(ref _hasPendingFlush) == 0 && !Volatile.Read(ref _flushPosted))
        {
            return;
        }

        if (!IsOnUiThread())
        {
            bool shouldPost = false;
            lock (_gate)
            {
                if (!_disposed && HasAnyDirtyWindowLocked())
                {
                    shouldPost = RequestFlushLocked();
                }
            }

            if (shouldPost)
            {
                PostFlushOutsideLock();
            }

            return;
        }

        lock (_gate)
        {
            if (_flushing)
            {
                if (_flushingImmediate)
                {
                    _flushSuppressedDuringImmediate = true;
                }

                return;
            }

            if (_disposed)
            {
                _flushPosted = false;
                Volatile.Write(ref _hasPendingFlush, 0);
                return;
            }

            _flushing = true;
        }

        bool stateFinalized = false;
        bool exceededMaxPasses = false;
        bool shouldRepostAfterFault = false;
        bool shouldContinue = false;
        try
        {
            for (int pass = 0; pass < MaxDrainPasses; pass++)
            {
                int count;
                lock (_gate)
                {
                    if (_disposed)
                    {
                        _flushing = false;
                        _flushPosted = false;
                        Volatile.Write(ref _hasPendingFlush, 0);
                        stateFinalized = true;
                        return;
                    }

                    count = SnapshotDirtyWindowsLocked(immediateOnly: false);
                    if (count == 0)
                    {
                        // Lost-wakeup barrier: release _flushing & _flushPosted atomically under _gate so a
                        // concurrent worker cannot have its newly-armed _flushPosted clobbered in finally.
                        _flushing = false;
                        _flushPosted = false;
                        Volatile.Write(ref _hasPendingFlush, HasAnyDirtyWindowLocked() ? 1 : 0);
                        stateFinalized = true;
                        return;
                    }
                }

                try
                {
                    for (int i = 0; i < count; i++)
                    {
                        WindowAppearanceHandle handle = _flushScratch[i];
                        handle.FlushSingleOnUiThread(refreshCoordinatorFlag: false);
                    }
                }
                finally
                {
                    Array.Clear(_flushScratch, 0, count);
                }
            }

            lock (_gate)
            {
                exceededMaxPasses = HasEligibleUiMutationLocked(immediateOnly: false, out bool workerPending);
                _flushing = false;
                _flushPosted = false;
                Volatile.Write(ref _hasPendingFlush, HasAnyDirtyWindowLocked() ? 1 : 0);
                stateFinalized = true;
                // A producer can outrun a bounded drain without any callback being reentrant.
                // Re-arm the latch under the same lock, then post a single continuation outside.
                if (!exceededMaxPasses && workerPending)
                {
                    shouldContinue = RequestFlushLocked();
                }
            }
        }
        finally
        {
            if (!stateFinalized)
            {
                lock (_gate)
                {
                    _flushing = false;
                    // Abnormal exit: never leave _flushPosted wedged if dirty windows remain.
                    _flushPosted = false;
                    bool hasRemaining = HasAnyDirtyWindowLocked();
                    Volatile.Write(ref _hasPendingFlush, hasRemaining ? 1 : 0);
                    if (!_disposed && hasRemaining)
                    {
                        shouldRepostAfterFault = RequestFlushLocked();
                    }
                }

                if (shouldRepostAfterFault)
                {
                    try
                    {
                        PostFlushOutsideLock();
                    }
                    catch
                    {
                        // Never mask the original callback fault if best-effort repost throws.
                    }
                }
            }
        }

        if (shouldContinue)
        {
            PostWorkerContinuation();
        }

        if (exceededMaxPasses)
        {
            throw new InvalidOperationException(
                $"Reentrant appearance flush exceeded the maximum convergence limit ({MaxDrainPasses} passes).");
        }
    }

    private void FlushImmediateWindowsOnUiThread()
    {
        lock (_gate)
        {
            if (_flushing || _disposed)
            {
                return;
            }

            _flushing = true;
            _flushingImmediate = true;
        }

        bool normalExit = false;
        bool earlyExit = false;
        bool exceededMaxPasses = false;
        bool drainSuppressedFullFlush = false;
        try
        {
            for (int pass = 0; pass < MaxDrainPasses; pass++)
            {
                int count;
                lock (_gate)
                {
                    if (_disposed)
                    {
                        earlyExit = true;
                        normalExit = true;
                        break;
                    }

                    count = SnapshotDirtyWindowsLocked(immediateOnly: true);
                    if (count == 0)
                    {
                        earlyExit = true;
                        normalExit = true;
                        break;
                    }
                }

                try
                {
                    for (int i = 0; i < count; i++)
                    {
                        WindowAppearanceHandle handle = _flushScratch[i];
                        handle.FlushSingleOnUiThread(refreshCoordinatorFlag: false);
                    }
                }
                finally
                {
                    Array.Clear(_flushScratch, 0, count);
                }
            }

            if (!earlyExit)
            {
                lock (_gate)
                {
                    exceededMaxPasses = HasEligibleUiMutationLocked(immediateOnly: true, out _);
                }
            }

            normalExit = true;
        }
        finally
        {
            bool shouldRepostSuppressed = false;
            lock (_gate)
            {
                _flushingImmediate = false;
                _flushing = false;
                bool suppressed = _flushSuppressedDuringImmediate;
                _flushSuppressedDuringImmediate = false;
                RefreshPendingFlushFlagLocked();
                if (suppressed)
                {
                    _flushPosted = false;
                    if (!_disposed && HasAnyDirtyWindowLocked())
                    {
                        if (normalExit && !exceededMaxPasses)
                        {
                            drainSuppressedFullFlush = true;
                        }
                        else
                        {
                            shouldRepostSuppressed = RequestFlushLocked();
                        }
                    }
                }
            }

            if (shouldRepostSuppressed)
            {
                try
                {
                    PostFlushOutsideLock();
                }
                catch
                {
                    // Preserve convergence exception.
                }
            }
        }

        if (exceededMaxPasses)
        {
            throw new InvalidOperationException(
                $"Reentrant appearance flush exceeded the maximum convergence limit ({MaxDrainPasses} passes).");
        }

        if (drainSuppressedFullFlush)
        {
            FlushPendingNotifications();
        }
    }

    internal bool RequestWorkerContinuationLocked() => !_flushing && RequestFlushLocked();

    internal void PostWorkerContinuation()
    {
        _postingContinuation = true;
        try
        {
            _inlineContinuation = false;
            PostFlushOutsideLock();
        }
        finally
        {
            _postingContinuation = false;
        }

        // An inline dispatcher cannot yield the current UI turn by posting from that turn.
        // Relay just the post from a worker. All publishing still occurs on the UI thread.
        if (_inlineContinuation && !ThreadPool.UnsafeQueueUserWorkItem(_workerPost, preferLocal: false))
        {
            lock (_gate)
            {
                _flushPosted = false;
            }
        }
    }

    private void OnPostedFlush()
    {
        if (_postingContinuation && IsOnUiThread())
        {
            _inlineContinuation = true;
            return;
        }

        FlushPendingNotifications();
    }

    private sealed class WorkerPost(HostAppearanceCoordinator owner) : IThreadPoolWorkItem
    {
        public void Execute()
        {
            lock (owner._gate)
            {
                if (owner._disposed || !owner._flushPosted)
                {
                    return;
                }
            }

            try
            {
                owner.PostFlushOutsideLock();
            }
            catch
            {
                // A dispatcher shutting down can reject or throw. PostFlushOutsideLock releases
                // the latch in either case, keeping pending work available for a manual flush.
            }
        }
    }

    internal bool RequestFlushLocked()
    {
        if (_disposed)
        {
            return false;
        }

        Volatile.Write(ref _hasPendingFlush, 1);
        if (_postToUiThread is null || _flushPosted)
        {
            return false;
        }

        _flushPosted = true;
        return true;
    }

    internal void PostFlushOutsideLock()
    {
        Func<Action, bool>? post = _postToUiThread;
        if (post is null)
        {
            return;
        }

        bool posted = false;
        try
        {
            posted = post(_cachedFlushAction);
        }
        finally
        {
            if (!posted)
            {
                lock (_gate)
                {
                    _flushPosted = false;
                }
            }
        }
    }

    internal void RefreshPendingFlushFlagLocked()
    {
        Volatile.Write(ref _hasPendingFlush, HasAnyDirtyWindowLocked() ? 1 : 0);
    }

    private void ReevaluateAllWindowsLocked(out bool anyCoalescedNeedsFlush, out bool anyImmediateFlush)
    {
        anyCoalescedNeedsFlush = false;
        anyImmediateFlush = false;
        bool onUiThread = IsOnUiThread();

        for (int i = 0; i < _windows.Count; i++)
        {
            WindowAppearanceHandle handle = _windows[i];
            handle.RecomputePendingLocked(onUiThread, out bool needsFlush, out bool immediateFlush);
            if (immediateFlush)
            {
                anyImmediateFlush = true;
            }
            else if (needsFlush)
            {
                anyCoalescedNeedsFlush = true;
            }
        }

        if (!anyCoalescedNeedsFlush && !anyImmediateFlush)
        {
            RefreshPendingFlushFlagLocked();
        }
    }

    private bool HasAnyDirtyWindowLocked()
    {
        for (int i = 0; i < _windows.Count; i++)
        {
            if (_windows[i].NeedsFlushLocked)
            {
                return true;
            }
        }

        return false;
    }

    private bool HasEligibleUiMutationLocked(bool immediateOnly, out bool workerPending)
    {
        workerPending = false;
        for (int i = 0; i < _windows.Count; i++)
        {
            WindowAppearanceHandle handle = _windows[i];
            if (handle.NeedsFlushLocked &&
                !handle.IsFlushingSingleLocked &&
                !handle.IsControllerStepping &&
                (!immediateOnly || !handle.CoalesceNotifications))
            {
                if (handle.HasPendingUiMutationLocked)
                {
                    return true;
                }

                workerPending = true;
            }
        }

        return false;
    }

    private int SnapshotDirtyWindowsLocked(bool immediateOnly)
    {
        int total = _windows.Count;
        if (total == 0)
        {
            return 0;
        }

        if (total > _flushScratch.Length)
        {
            int nextSize = _flushScratch.Length * 2;
            while (nextSize < total)
            {
                nextSize *= 2;
            }

            _flushScratch = new WindowAppearanceHandle[nextSize];
        }

        int count = 0;
        for (int i = 0; i < total; i++)
        {
            WindowAppearanceHandle handle = _windows[i];
            if (handle.NeedsFlushLocked &&
                !handle.IsFlushingSingleLocked &&
                !handle.IsControllerStepping &&
                (!immediateOnly || !handle.CoalesceNotifications))
            {
                _flushScratch[count++] = handle;
            }
        }

        return count;
    }
}
