namespace Ravia;

public sealed unsafe partial class GpuViewportManager
{
    private const int TargetedRedrawCapacity = 16;

    private readonly Lock _targetedRedrawLock = new();
    private readonly IGpuViewport?[] _pendingTargetedRedraws = new IGpuViewport?[TargetedRedrawCapacity];
    private int _pendingTargetedRedrawCount;
    private int _pendingTargetedRedrawOverflowFlag;
    private int _hasPendingTargetedRedrawFlag;

    internal bool HasPendingTargetedRedraws => Volatile.Read(ref _hasPendingTargetedRedrawFlag) != 0;

    /// <inheritdoc />
    public void RequestRedraw(IGpuViewport viewport)
    {
        ArgumentNullException.ThrowIfNull(viewport);

        bool shouldWake;
        lock (_targetedRedrawLock)
        {
            bool alreadyQueued = false;
            for (int i = 0; i < _pendingTargetedRedrawCount; i++)
            {
                if (ReferenceEquals(_pendingTargetedRedraws[i], viewport))
                {
                    alreadyQueued = true;
                    break;
                }
            }

            if (!alreadyQueued)
            {
                if (_pendingTargetedRedrawCount < TargetedRedrawCapacity)
                {
                    _pendingTargetedRedraws[_pendingTargetedRedrawCount++] = viewport;
                }
                else
                {
                    _pendingTargetedRedrawOverflowFlag = 1;
                }
            }

            shouldWake = Interlocked.Exchange(ref _hasPendingTargetedRedrawFlag, 1) == 0;
        }

        if (shouldWake)
        {
            Volatile.Read(ref _wakeup)?.Invoke();
        }
    }

    private void RestoreTargetedRedrawNoWake(IGpuViewport viewport)
    {
        lock (_targetedRedrawLock)
        {
            for (int i = 0; i < _pendingTargetedRedrawCount; i++)
            {
                if (ReferenceEquals(_pendingTargetedRedraws[i], viewport))
                {
                    Volatile.Write(ref _hasPendingTargetedRedrawFlag, 1);
                    return;
                }
            }

            if (_pendingTargetedRedrawCount < TargetedRedrawCapacity)
            {
                _pendingTargetedRedraws[_pendingTargetedRedrawCount++] = viewport;
            }
            else
            {
                _pendingTargetedRedrawOverflowFlag = 1;
            }

            Volatile.Write(ref _hasPendingTargetedRedrawFlag, 1);
        }
    }

    private void ClearPendingTargetedRedraws()
    {
        if (Volatile.Read(ref _hasPendingTargetedRedrawFlag) == 0)
        {
            return;
        }

        lock (_targetedRedrawLock)
        {
            for (int i = 0; i < _pendingTargetedRedrawCount; i++)
            {
                _pendingTargetedRedraws[i] = null;
            }

            _pendingTargetedRedrawCount = 0;
            _pendingTargetedRedrawOverflowFlag = 0;
            Volatile.Write(ref _hasPendingTargetedRedrawFlag, 0);
        }
    }

    private void DrainTargetedRedraws(GpuViewportSlotTable slotTable)
    {
        if (Volatile.Read(ref _hasPendingTargetedRedrawFlag) == 0)
        {
            return;
        }

        Span<GpuViewportSlotTable.ViewportSlot> slots = slotTable.SlotsSpan;
        lock (_targetedRedrawLock)
        {
            bool overflow = _pendingTargetedRedrawOverflowFlag != 0;
            if (overflow)
            {
                slotTable.MarkAllActiveDirty();
            }
            else
            {
                for (int t = 0; t < _pendingTargetedRedrawCount; t++)
                {
                    IGpuViewport? target = _pendingTargetedRedraws[t];
                    if (target is null)
                    {
                        continue;
                    }

                    for (int s = 0; s < slots.Length; s++)
                    {
                        ref GpuViewportSlotTable.ViewportSlot slot = ref slots[s];
                        if (slot.Active && ReferenceEquals(slot.Viewport, target))
                        {
                            slot.NeedsRender = true;
                        }
                    }
                }
            }

            for (int i = 0; i < _pendingTargetedRedrawCount; i++)
            {
                _pendingTargetedRedraws[i] = null;
            }

            _pendingTargetedRedrawCount = 0;
            _pendingTargetedRedrawOverflowFlag = 0;
            Volatile.Write(ref _hasPendingTargetedRedrawFlag, 0);
        }
    }

    /// <inheritdoc />
    public void PollExternalRetirements()
    {
        if (_disposed)
        {
            return;
        }

        IGpuViewportBackend? backend = _backend;
        if (backend is not null)
        {
            PollExternalViewportRetirementsLocked(backend);
        }
    }

    /// <inheritdoc />
    public void ClearExternalBacking(GpuViewportHandle handle)
    {
        if (_disposed || !handle.IsValid)
        {
            return;
        }

        IGpuViewportBackend? backend = _backend;
        if (backend is not null)
        {
            ClearExternalViewportBackingLocked(backend, handle);
        }
    }

    internal bool TryImportAppleIoSurfaceLocked(
        IGpuViewportBackend backend,
        GpuViewportHandle handle,
        nint ioSurfaceRef,
        uint expectedWidth,
        uint expectedHeight,
        GpuViewportFlags flags,
        nint releaseCallback,
        nint releaseContext)
    {
        if (!handle.IsValid || ioSurfaceRef == 0)
        {
            return false;
        }

        bool imported;
        bool budgetExceeded = false;
        SharedBackendPeers? peers = GetSharedBackendPeers(backend);
        peers?.EnterBackendLock();
        try
        {
            if (Volatile.Read(ref _pendingSharedPurgeFlag) != 0)
            {
                return false;
            }

            imported = backend.TryImportAppleIoSurface(
                handle,
                ioSurfaceRef,
                expectedWidth,
                expectedHeight,
                flags,
                releaseCallback,
                releaseContext,
                out budgetExceeded);
        }
        finally
        {
            peers?.ExitBackendLock();
        }

        UpdateSlotExternalBackingState(handle, imported, budgetExceeded);
        return imported;
    }

    internal bool TryImportAndroidHardwareBufferLocked(
        IGpuViewportBackend backend,
        GpuViewportHandle handle,
        nint hardwareBufferPtr,
        int fenceFd,
        uint expectedWidth,
        uint expectedHeight,
        GpuViewportFlags flags,
        nint releaseCallback,
        nint releaseContext,
        out bool budgetExceeded)
    {
        budgetExceeded = false;
        if (!handle.IsValid || hardwareBufferPtr == 0)
        {
            return false;
        }

        bool imported;
        SharedBackendPeers? peers = GetSharedBackendPeers(backend);
        peers?.EnterBackendLock();
        try
        {
            if (Volatile.Read(ref _pendingSharedPurgeFlag) != 0)
            {
                // Transient background purge skip: do not permanently latch AHB fallback.
                budgetExceeded = true;
                return false;
            }

            imported = backend.TryImportAndroidHardwareBuffer(
                handle,
                hardwareBufferPtr,
                fenceFd,
                expectedWidth,
                expectedHeight,
                flags,
                releaseCallback,
                releaseContext,
                out budgetExceeded);
        }
        finally
        {
            peers?.ExitBackendLock();
        }

        UpdateSlotExternalBackingState(handle, imported, budgetExceeded);
        return imported;
    }

    internal bool TryUploadViewportRgba8Locked(
        IGpuViewportBackend backend,
        GpuViewportHandle handle,
        ReadOnlySpan<byte> rgba8,
        uint width,
        uint height,
        uint strideBytes,
        GpuViewportFlags flags)
    {
        if (!handle.IsValid || rgba8.IsEmpty || width == 0 || height == 0)
        {
            return false;
        }

        bool uploaded;
        SharedBackendPeers? peers = GetSharedBackendPeers(backend);
        peers?.EnterBackendLock();
        try
        {
            if (Volatile.Read(ref _pendingSharedPurgeFlag) != 0)
            {
                return false;
            }

            uploaded = backend.TryUploadViewportRgba8(handle, rgba8, width, height, strideBytes, flags);
        }
        finally
        {
            peers?.ExitBackendLock();
        }

        UpdateSlotExternalBackingState(handle, uploaded, budgetExceeded: !uploaded);
        return uploaded;
    }

    internal void ClearExternalViewportBackingLocked(IGpuViewportBackend backend, GpuViewportHandle handle)
    {
        if (!handle.IsValid)
        {
            return;
        }

        bool hadBacking = ClearSlotExternalBackingState(handle);
        SharedBackendPeers? peers = GetSharedBackendPeers(backend);
        peers?.EnterBackendLock();
        try
        {
            backend.ClearExternalViewportBacking(handle);
        }
        finally
        {
            peers?.ExitBackendLock();
        }

        if (hadBacking)
        {
            NotifySharedBackendCapacityFreed(backend);
        }
    }

    internal void PollExternalViewportRetirementsLocked(IGpuViewportBackend backend)
    {
        SharedBackendPeers? peers = GetSharedBackendPeers(backend);
        peers?.EnterBackendLock();
        try
        {
            backend.PollExternalViewportRetirements();
        }
        finally
        {
            peers?.ExitBackendLock();
        }
    }

    private void UpdateSlotExternalBackingState(GpuViewportHandle handle, bool succeeded, bool budgetExceeded)
    {
        GpuViewportSlotTable? slotTable = _slotTable;
        if (slotTable is null)
        {
            return;
        }

        Span<GpuViewportSlotTable.ViewportSlot> slots = slotTable.SlotsSpan;
        for (int i = 0; i < slots.Length; i++)
        {
            ref GpuViewportSlotTable.ViewportSlot slot = ref slots[i];
            if (slot.Active && slot.Handle == handle)
            {
                if (succeeded)
                {
                    slot.HasExternalBacking = true;
                    slot.BudgetExceeded = false;
                }
                else if (budgetExceeded)
                {
                    slot.BudgetExceeded = true;
                    _ = Interlocked.Exchange(ref _hasSlotAwaitingCapacityFlag, 1);
                }

                break;
            }
        }
    }

    private bool ClearSlotExternalBackingState(GpuViewportHandle handle)
    {
        GpuViewportSlotTable? slotTable = _slotTable;
        if (slotTable is null)
        {
            return false;
        }

        Span<GpuViewportSlotTable.ViewportSlot> slots = slotTable.SlotsSpan;
        for (int i = 0; i < slots.Length; i++)
        {
            ref GpuViewportSlotTable.ViewportSlot slot = ref slots[i];
            if (slot.Active && slot.Handle == handle)
            {
                bool hadBacking = slot.HasExternalBacking;
                slot.HasExternalBacking = false;
                return hadBacking;
            }
        }

        return false;
    }
}
