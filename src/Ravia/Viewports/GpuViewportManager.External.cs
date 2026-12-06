namespace Ravia;

public sealed unsafe partial class GpuViewportManager
{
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
