namespace Ravia;

public sealed partial class ComponentHost
{
    /// <summary>
    /// Monotonic counter incremented on the UI thread whenever <see cref="InvalidateForHotReload"/>
    /// marks one or more mounted components dirty. Reading this property allocates 0 bytes.
    /// </summary>
    public long HotReloadGeneration { get; private set; }

    /// <inheritdoc />
    public void MarkComponentDirty(ComponentId id)
    {
        if (!id.IsValid)
        {
            return;
        }

        if (Environment.CurrentManagedThreadId != Volatile.Read(ref _uiThreadId))
        {
            Action? wakeup;
            lock (_pendingLock)
            {
                _pendingCrossThreadDirtyIds ??= new List<ComponentId>(4);
                _pendingCrossThreadDirtyIds.Add(id);
                Volatile.Write(ref _hasPendingCrossThreadDirty, true);
                wakeup = _crossThreadWakeup;
            }

            wakeup?.Invoke();
            return;
        }

        MarkComponentDirtyOnUiThread(id);
    }

    /// <summary>
    /// Thread-safely queues a Hot Reload invalidation notification for <paramref name="updatedTypes"/>
    /// (<c>null</c> invalidates all mounted components) and wakes the host loop if registered.
    /// </summary>
    /// <returns><c>true</c> if this call invoked the host's cross-thread wakeup callback (or was an empty no-op); otherwise <c>false</c>.</returns>
    public bool EnqueueHotReload(Type[]? updatedTypes)
    {
        if (updatedTypes is not null)
        {
            bool anyNonNull = false;
            for (int i = 0; i < updatedTypes.Length; i++)
            {
                if (updatedTypes[i] is not null)
                {
                    anyNonNull = true;
                    break;
                }
            }

            if (!anyNonNull)
            {
                return true;
            }
        }

        Action? wakeup;
        lock (_pendingLock)
        {
            if (updatedTypes is null)
            {
                _pendingFullHotReload = true;
                _pendingHotReloadTypes?.Clear();
            }
            else if (!_pendingFullHotReload)
            {
                _pendingHotReloadTypes ??= new List<Type>(updatedTypes.Length);
                for (int i = 0; i < updatedTypes.Length; i++)
                {
                    Type? t = updatedTypes[i];
                    if (t is not null && !_pendingHotReloadTypes.Contains(t))
                    {
                        _pendingHotReloadTypes.Add(t);
                    }
                }
            }

            Volatile.Write(ref _hasPendingHotReload, true);
            wakeup = _crossThreadWakeup;
        }

        if (wakeup is not null)
        {
            wakeup.Invoke();
            return true;
        }

        return false;
    }

    /// <summary>
    /// Drains any pending Hot Reload invalidation on the UI thread using a zero-GC
    /// <c>Volatile.Read</c> fast path.
    /// </summary>
    /// <returns><c>true</c> if any Hot Reload notification was processed; otherwise <c>false</c>.</returns>
    public bool DrainPendingHotReload()
    {
        if (!Volatile.Read(ref _hasPendingHotReload))
        {
            return false;
        }

        bool full;
        Type[]? types = null;
        lock (_pendingLock)
        {
            if (!_hasPendingHotReload)
            {
                return false;
            }

            full = _pendingFullHotReload;
            if (!full && _pendingHotReloadTypes is { Count: > 0 })
            {
                types = _pendingHotReloadTypes.ToArray();
                _pendingHotReloadTypes.Clear();
            }

            _pendingFullHotReload = false;
            Volatile.Write(ref _hasPendingHotReload, false);
        }

        if (full || types is not null)
        {
            _ = InvalidateForHotReload(full ? null : types);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Drains both pending Hot Reload notifications and cross-thread <see cref="MarkComponentDirty"/>
    /// requests on the UI thread with 0 B GC when none are pending.
    /// </summary>
    public bool DrainPendingUpdates()
    {
        bool any = DrainPendingHotReload();
        if (DrainPendingLocalizationDirty())
        {
            any = true;
        }

        if (!Volatile.Read(ref _hasPendingCrossThreadDirty))
        {
            return any;
        }

        ComponentId[]? ids = null;
        lock (_pendingLock)
        {
            if (_hasPendingCrossThreadDirty)
            {
                if (_pendingCrossThreadDirtyIds is { Count: > 0 })
                {
                    ids = _pendingCrossThreadDirtyIds.ToArray();
                    _pendingCrossThreadDirtyIds.Clear();
                }

                Volatile.Write(ref _hasPendingCrossThreadDirty, false);
            }
        }

        if (ids is not null)
        {
            for (int i = 0; i < ids.Length; i++)
            {
                MarkComponentDirtyOnUiThread(ids[i]);
            }

            any = true;
        }

        return any;
    }

    /// <summary>
    /// Synchronously invalidates mounted components affected by <paramref name="updatedTypes"/> on the UI thread,
    /// clearing their cached memoization slices while preserving live component state.
    /// </summary>
    /// <returns>Number of mounted components marked dirty.</returns>
    public int InvalidateForHotReload(Type[]? updatedTypes)
    {
        bool invalidateAll = updatedTypes is null;
        if (!invalidateAll && updatedTypes is not null)
        {
            for (int i = 0; i < updatedTypes.Length; i++)
            {
                Type? t = updatedTypes[i];
                if (t is not null && !typeof(RaviaComponent).IsAssignableFrom(t))
                {
                    // Updated non-component helper/style class may affect any mounted component.
                    invalidateAll = true;
                    break;
                }
            }
        }

        int count = 0;
        for (int slot = 1; slot <= _allocatedSlots; slot++)
        {
            if (!_entries[slot].IsActive || _entries[slot].Instance is null)
            {
                continue;
            }

            bool match = invalidateAll;
            if (!match && updatedTypes is not null)
            {
                Type instanceType = _entries[slot].Instance!.GetType();
                for (int i = 0; i < updatedTypes.Length; i++)
                {
                    Type? updated = updatedTypes[i];
                    if (updated is not null && updated.IsAssignableFrom(instanceType))
                    {
                        match = true;
                        break;
                    }
                }
            }

            if (match)
            {
                MarkSlotDirty(slot);
                count++;
            }
        }

        if (count > 0)
        {
            HotReloadGeneration++;
            Exception? failure = null;
            for (var r = Routes; r != null; r = r.Next)
            {
                try { r.Reset(); }
                catch (Exception ex) { failure ??= ex; }
            }
            if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
        }

        return count;
    }
}
