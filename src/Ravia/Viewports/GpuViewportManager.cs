using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ravia;

/// <summary>
/// Host-owned, zero-GC coordinator managing unmanaged command/uniform staging slabs,
/// post-layout offscreen texture sizing, custom WGSL pass execution, mobile background purges,
/// and multi-device / Android <c>SurfaceDestroyed</c> recovery for <c>&lt;GpuViewport&gt;</c>.
/// </summary>
public sealed unsafe partial class GpuViewportManager : IGpuViewportInvalidationHost, IDisposable
{
    /// <summary>Initial unmanaged draw command slab capacity (256 commands).</summary>
    public const int InitialCommandCapacity = 256;

    /// <summary>Maximum bounded unmanaged draw command slab capacity (4,096 commands).</summary>
    public const int MaxCommandCapacity = 4096;

    /// <summary>Initial unmanaged inline uniform staging slab capacity (64 KiB).</summary>
    public const int InitialUniformCapacityBytes = 64 * 1024;

    /// <summary>Maximum bounded unmanaged inline uniform staging slab capacity (1 MiB).</summary>
    public const int MaxUniformCapacityBytes = 1024 * 1024;

    private readonly Action _notifyCleanupReady;
    private IGpuViewportBackend? _backend;
    private GpuViewportSlotTable? _slotTable;
    private Action? _wakeup;
    private uint _deviceEpoch = 1;
    private int _pendingRedrawFlag;
    private bool _disposed;

    private GpuDrawCommand* _commandSlab;
    private int _commandCapacity;
    private int _commandCount;

    private byte* _uniformSlab;
    private int _uniformCapacity;
    private int _uniformLength;

    /// <summary>Creates a <see cref="GpuViewportManager"/> bound to an optional <paramref name="backend"/>.</summary>
    public GpuViewportManager(IGpuViewportBackend? backend = null)
    {
        _notifyCleanupReady = CreateWeakCleanupReadyCallback(this);
        _backend = backend;
        _backendSupportsCleanupReady = _backend is not null && _backend.SubscribeCleanupReady(_notifyCleanupReady);
        RegisterSharedBackendPeer(_backend);
        _commandCapacity = InitialCommandCapacity;
        _commandSlab = (GpuDrawCommand*)NativeMemory.Alloc((nuint)_commandCapacity, (nuint)sizeof(GpuDrawCommand));
        _uniformCapacity = InitialUniformCapacityBytes;
        _uniformSlab = (byte*)NativeMemory.Alloc((nuint)_uniformCapacity);
    }

    /// <summary>Finalizer safety net preventing unmanaged slab leaks if a caller forgets <see cref="Dispose"/>.</summary>
    ~GpuViewportManager()
    {
        FreeSlabs();
    }

    /// <summary>Current monotonic GPU device epoch incremented on every <see cref="RebindBackend"/> or <see cref="NotifyDeviceLost"/>.</summary>
    public uint DeviceEpoch => _deviceEpoch;

    /// <summary>Active GPU viewport backend, or <c>null</c> when detached.</summary>
    public IGpuViewportBackend? Backend => _backend;

    /// <summary>True when at least one mounted viewport requested a redraw via <see cref="RequestRedraw()"/>.</summary>
    public bool HasPendingRedraws => Volatile.Read(ref _pendingRedrawFlag) != 0 || HasPendingTargetedRedraws;

    internal int RecordedCommandCount => _commandCount;

    /// <summary>Binds or clears the host wakeup callback invoked when a viewport requests a redraw.</summary>
    public void SetWakeup(Action? wakeup) => Volatile.Write(ref _wakeup, wakeup);

    internal void BindSlotTable(GpuViewportSlotTable? slotTable)
    {
        Volatile.Write(ref _slotTable, slotTable);
        _ = Interlocked.Exchange(
            ref _hasSlotAwaitingCapacityFlag,
            slotTable is not null && slotTable.HasSlotAwaitingCapacity() ? 1 : 0);
    }

    /// <inheritdoc />
    public void RequestRedraw()
    {
        int previous = Interlocked.Exchange(ref _pendingRedrawFlag, 1);
        if (previous == 0)
        {
            Volatile.Read(ref _wakeup)?.Invoke();
        }
    }

    /// <inheritdoc />
    public void RequestWake() => Volatile.Read(ref _wakeup)?.Invoke();

    /// <summary>
    /// Replaces the active <see cref="IGpuViewportBackend"/> (e.g., Android <c>OnSurfaceDestroyed</c>/<c>OnSurfaceCreated</c>
    /// or <c>--smoke-check</c> Stage 4b <c>retinaBench</c> handoff), destroying old handles when detaching,
    /// bumping <see cref="DeviceEpoch"/>, and notifying all mounted viewports via <see cref="IGpuViewport.OnGpuDeviceLost"/>.
    /// </summary>
    public void RebindBackend(IGpuViewportBackend? newBackend)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (ReferenceEquals(_backend, newBackend))
        {
            return;
        }

        Exception? oldBackendCleanupError = null;
        IGpuViewportBackend? oldBackend = _backend;
        if (oldBackend is not null)
        {
            UnregisterSharedBackendPeer(oldBackend);
            _slotTable?.MoveAllHandlesToPendingDestroy(this);
            _ = DrainPendingDestroys(
                suppressExceptions: true,
                isolateDetachedBackends: true,
                captureErrorForBackend: oldBackend,
                capturedError: out oldBackendCleanupError);
            if (!HasPendingEntriesForBackend(oldBackend))
            {
                TryUnsubscribeCleanupReady(oldBackend);
            }
        }

        _backend = newBackend;
        if (newBackend is null)
        {
            _backendSupportsCleanupReady = false;
        }
        else if (TryGetPendingSupportForBackend(newBackend, out bool existingSupport))
        {
            _backendSupportsCleanupReady = existingSupport;
        }
        else
        {
            _backendSupportsCleanupReady = newBackend.SubscribeCleanupReady(_notifyCleanupReady);
        }

        RegisterSharedBackendPeer(newBackend);
        _ = Interlocked.Exchange(ref _pendingSharedPurgeFlag, 0);
        NotifyDeviceLostCore();

        if (oldBackendCleanupError is not null)
        {
            ThrowCapturedCleanupError(oldBackendCleanupError);
        }
    }

    /// <summary>
    /// Increments <see cref="DeviceEpoch"/> and notifies all mounted <see cref="IGpuViewport"/> instances
    /// that GPU pipelines and buffers must be lazily recreated on the next render, while preserving
    /// pending handle cleanup ownership until destruction or <see cref="NotifyBackendDisposed"/> is confirmed.
    /// </summary>
    public void NotifyDeviceLost()
    {
        if (_disposed)
        {
            return;
        }

        if (_backend is not null)
        {
            _slotTable?.MoveAllHandlesToPendingDestroy(this);
        }

        NotifyDeviceLostCore();
    }

    /// <summary>
    /// Purges all allocated offscreen viewport textures on the active backend (mobile background /
    /// critical memory pressure hook), preserving logical handles so resume reallocates cleanly.
    /// </summary>
    public void PurgeTextures(bool aggressive)
    {
        if (_disposed)
        {
            return;
        }

        IGpuViewportBackend? backend = _backend;
        SharedBackendPeers? peers = GetSharedBackendPeers(backend);
        peers?.EnterBackendLock();
        try
        {
            backend?.PurgeViewports(aggressive);
            _slotTable?.MarkAllTexturesPurged();
            _ = Interlocked.Exchange(
                ref _hasSlotAwaitingCapacityFlag,
                _slotTable is not null && _slotTable.HasSlotAwaitingCapacity() ? 1 : 0);
            peers?.MarkOtherManagersPurged(this);
        }
        finally
        {
            peers?.ExitBackendLock();
        }

        peers?.WakeOtherManagersAfterPurge(this);
    }

    /// <summary>Returns current offscreen viewport VRAM and resource telemetry from the active backend.</summary>
    public GpuViewportStats GetStats()
    {
        IGpuViewportBackend? backend = _backend;
        return backend is null ? default : GetViewportStatsLocked(backend);
    }

    /// <summary>
    /// Runs post-layout sizing, lazy handle creation, <see cref="FrameArena.SetViewportHandle"/> patching,
    /// and offscreen WGSL pass submission for all active <c>&lt;GpuViewport&gt;</c> nodes in <paramref name="arena"/>.
    /// </summary>
    public void PrepareViewports(FrameArena arena, GpuViewportSlotTable slotTable)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(slotTable);

        // Always drain deferred handle destructions (including handles from unmounted viewports or
        // previously bound backends) before checking active slots or sizing new viewports.
        // Old-backend cleanup faults are isolated so they never block rendering on the active backend.
        _ = Interlocked.Exchange(ref _pendingCleanupRetryFlag, 0);
        _ = Interlocked.Exchange(ref _pendingSharedCapacityRetryFlag, 0);
        long capacityGenBefore = Volatile.Read(ref _sharedCapacityGeneration);
        if (Interlocked.Exchange(ref _pendingSharedPurgeFlag, 0) != 0)
        {
            slotTable.MarkAllTexturesPurged();
        }

        bool anyFreedBudget = DrainPendingDestroys(suppressExceptions: false, isolateDetachedBackends: true);
        IGpuViewportBackend? backend = _backend;
        if (backend is null || !slotTable.HasAnySlots)
        {
            _ = Interlocked.Exchange(ref _hasSlotAwaitingCapacityFlag, 0);
            return;
        }

        if (Interlocked.Exchange(ref _pendingRedrawFlag, 0) != 0)
        {
            slotTable.MarkAllActiveDirty();
        }

        DrainTargetedRedraws(slotTable);

        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        float dpiScale = arena.DpiScale;
        uint maxDim = backend.MaxTextureDimension2D;
        if (maxDim == 0)
        {
            maxDim = 8192;
        }

        Span<GpuViewportSlotTable.ViewportSlot> slots = slotTable.SlotsSpan;
        bool anyBudgetExceeded = false;

        // Stage A: Apply options changes, metrics/DPI dirtying, zero-size collapses, and resizes.
        for (int i = 0; i < slots.Length; i++)
        {
            ref GpuViewportSlotTable.ViewportSlot slot = ref slots[i];
            if (!slot.Active || slot.Viewport is null)
            {
                continue;
            }

            if (slot.NodeIndex == ElementNode.NoneIndex || (int)slot.NodeIndex >= nodes.Length || (int)slot.NodeIndex >= boxes.Length)
            {
                continue;
            }

            ref readonly ElementNode node = ref nodes[(int)slot.NodeIndex];
            if (node.Kind != ElementKind.GpuViewport)
            {
                continue;
            }

            // Detect runtime Options changes cleanly without requiring a new IGpuViewport instance.
            GpuViewportOptions currentOptions = slot.Viewport.Options;
            if (slot.Options != currentOptions)
            {
                GpuViewportHandle oldHandle = slot.Handle;
                if (oldHandle.IsValid && slot.AllocatedWidthPx > 0 && slot.AllocatedHeightPx > 0 && !slot.TexturePurged)
                {
                    anyFreedBudget = true;
                }

                slot.Handle = GpuViewportHandle.None;
                slot.Options = currentOptions;
                slot.AllocatedWidthPx = 0;
                slot.AllocatedHeightPx = 0;
                slot.DesiredWidthPx = 0;
                slot.DesiredHeightPx = 0;
                slot.NeedsRender = true;
                slot.TexturePurged = false;
                slot.BudgetExceeded = false;
                if (oldHandle.IsValid)
                {
                    arena.SetViewportHandle(slot.NodeIndex, GpuViewportHandle.None);
                    _ = TryDestroyOrDefer(backend, oldHandle, rethrow: true);
                }
            }

            ComputePhysicalContentDimensions(
                in node.Style,
                in boxes[(int)slot.NodeIndex],
                dpiScale,
                maxDim,
                out uint physW,
                out uint physH,
                out float contentLogicalW,
                out float contentLogicalH);

            if (physW == 0 || physH == 0)
            {
                GpuViewportHandle oldHandle = slot.Handle;
                if (oldHandle.IsValid && slot.AllocatedWidthPx > 0 && slot.AllocatedHeightPx > 0 && !slot.TexturePurged)
                {
                    anyFreedBudget = true;
                }

                slot.Handle = GpuViewportHandle.None;
                slot.AllocatedWidthPx = 0;
                slot.AllocatedHeightPx = 0;
                slot.DesiredWidthPx = 0;
                slot.DesiredHeightPx = 0;
                slot.LastLogicalWidth = 0f;
                slot.LastLogicalHeight = 0f;
                slot.LastDpiScale = dpiScale;
                slot.IsZeroSized = true;
                slot.NeedsRender = false;
                slot.TexturePurged = false;
                slot.BudgetExceeded = false;
                arena.SetViewportHandle(slot.NodeIndex, GpuViewportHandle.None);
                if (oldHandle.IsValid)
                {
                    _ = TryDestroyOrDefer(backend, oldHandle, rethrow: true);
                }

                continue;
            }

            slot.IsZeroSized = false;
            slot.DesiredWidthPx = physW;
            slot.DesiredHeightPx = physH;

            // Mark dirty when logical dimensions or DPI scale change even if snapped physical pixels stayed identical.
            if (MathF.Abs(slot.LastLogicalWidth - contentLogicalW) > 0.001f ||
                MathF.Abs(slot.LastLogicalHeight - contentLogicalH) > 0.001f ||
                MathF.Abs(slot.LastDpiScale - dpiScale) > 0.0001f)
            {
                slot.NeedsRender = true;
            }

            slot.LastLogicalWidth = contentLogicalW;
            slot.LastLogicalHeight = contentLogicalH;
            slot.LastDpiScale = dpiScale;

            if (!slot.Handle.IsValid)
            {
                slot.Handle = CreateViewportLocked(backend, in slot.Options);
                slot.AllocatedWidthPx = 0;
                slot.AllocatedHeightPx = 0;
                slot.TexturePurged = false;
                slot.BudgetExceeded = false;
                slot.NeedsRender = true;
            }

            // Always patch active half-arena so memoized subtrees and Android ResumeSurface carry live handles.
            arena.SetViewportHandle(slot.NodeIndex, slot.Handle);

            bool sizeChanged = slot.AllocatedWidthPx != physW || slot.AllocatedHeightPx != physH || slot.TexturePurged;
            if (sizeChanged)
            {
                ulong oldBytes = (slot.TexturePurged || slot.AllocatedWidthPx == 0 || slot.AllocatedHeightPx == 0)
                    ? 0UL
                    : EstimateSlotBytes(slot.AllocatedWidthPx, slot.AllocatedHeightPx, in slot.Options);

                bool resized;
                try
                {
                    resized = TryResizeViewportLocked(backend, slot.Handle, physW, physH);
                }
                catch
                {
                    DiscardHandleAfterResizeFailure(backend, ref slot, arena, nodes.Length);
                    throw;
                }

                if (!resized)
                {
                    slot.BudgetExceeded = true;
                    anyBudgetExceeded = true;
                    if (slot.AllocatedWidthPx == 0 || slot.AllocatedHeightPx == 0 || slot.TexturePurged)
                    {
                        // No resident backing exists yet; omit cleanly from compositing without crashing the host.
                        arena.SetViewportHandle(slot.NodeIndex, GpuViewportHandle.None);
                    }

                    // Preserve slot.NeedsRender so a valid retained smaller backing still renders pending updates in Stage C.
                    continue;
                }

                ulong newBytes = EstimateSlotBytes(physW, physH, in slot.Options);
                if (newBytes < oldBytes)
                {
                    anyFreedBudget = true;
                    NotifySharedBackendCapacityFreed(backend);
                }

                slot.AllocatedWidthPx = physW;
                slot.AllocatedHeightPx = physH;
                slot.TexturePurged = false;
                slot.BudgetExceeded = false;
                slot.NeedsRender = true;
            }
            else
            {
                // Existing resident backing already matches the desired size; clear any stale over-budget flag.
                slot.BudgetExceeded = false;
            }
        }

        // Stage B: If any viewport freed budget later in the same pass, retry budget-exceeded slots
        // while retries continue to free additional capacity (bounded by slot count).
        bool retryPassNeeded = anyBudgetExceeded && anyFreedBudget;
        for (int pass = 0; retryPassNeeded && pass < slots.Length; pass++)
        {
            bool freedInPass = false;
            bool stillExceeded = false;

            for (int i = 0; i < slots.Length; i++)
            {
                ref GpuViewportSlotTable.ViewportSlot slot = ref slots[i];
                if (!slot.Active || !slot.BudgetExceeded || slot.IsZeroSized || !slot.Handle.IsValid ||
                    slot.DesiredWidthPx == 0 || slot.DesiredHeightPx == 0)
                {
                    continue;
                }

                ulong oldBytes = (slot.TexturePurged || slot.AllocatedWidthPx == 0 || slot.AllocatedHeightPx == 0)
                    ? 0UL
                    : EstimateSlotBytes(slot.AllocatedWidthPx, slot.AllocatedHeightPx, in slot.Options);

                bool retried;
                try
                {
                    retried = TryResizeViewportLocked(backend, slot.Handle, slot.DesiredWidthPx, slot.DesiredHeightPx);
                }
                catch
                {
                    DiscardHandleAfterResizeFailure(backend, ref slot, arena, nodes.Length);
                    throw;
                }

                if (retried)
                {
                    ulong newBytes = EstimateSlotBytes(slot.DesiredWidthPx, slot.DesiredHeightPx, in slot.Options);
                    if (newBytes < oldBytes)
                    {
                        freedInPass = true;
                        NotifySharedBackendCapacityFreed(backend);
                    }

                    slot.AllocatedWidthPx = slot.DesiredWidthPx;
                    slot.AllocatedHeightPx = slot.DesiredHeightPx;
                    slot.TexturePurged = false;
                    slot.BudgetExceeded = false;
                    slot.NeedsRender = true;
                    if (slot.NodeIndex != ElementNode.NoneIndex && (int)slot.NodeIndex < nodes.Length)
                    {
                        arena.SetViewportHandle(slot.NodeIndex, slot.Handle);
                    }
                }
                else
                {
                    stillExceeded = true;
                }
            }

            retryPassNeeded = freedInPass && stillExceeded;
        }

        // Stage C: Execute dirty offscreen render passes once per viewport (including valid retained backings).
        for (int i = 0; i < slots.Length; i++)
        {
            ref GpuViewportSlotTable.ViewportSlot slot = ref slots[i];
            if (!slot.Active || !slot.NeedsRender || slot.IsZeroSized || slot.Viewport is null)
            {
                continue;
            }

            if (!slot.Handle.IsValid || slot.AllocatedWidthPx == 0 || slot.AllocatedHeightPx == 0 || slot.TexturePurged)
            {
                slot.NeedsRender = false;
                continue;
            }

            if (ExecuteSingleViewport(backend, ref slot))
            {
                slot.NeedsRender = false;
            }
            else if (slot.NodeIndex != ElementNode.NoneIndex && (int)slot.NodeIndex < nodes.Length)
            {
                // Backend was purged mid-frame before submission; omit purged handle on this frame
                // while the already-scheduled redraw reallocates on the next frame.
                arena.SetViewportHandle(slot.NodeIndex, GpuViewportHandle.None);
            }
        }

        PublishAwaitingCapacityAndRecheckGeneration(slotTable, capacityGenBefore);
    }

    /// <summary>
    /// Executes offscreen render passes strictly for dirty viewports at their existing physical size
    /// (zero <c>.ravia</c> <c>Render()</c> calls, zero Taffy relayout, 0 bytes managed GC).
    /// </summary>
    /// <returns>
    /// <c>true</c> when all dirty viewports were satisfied via cached offscreen rendering (no full relayout required);
    /// <c>false</c> when at least one dirty viewport requires a full <see cref="PrepareViewports"/> pass
    /// (e.g., missing/purged backing or changed <see cref="GpuViewportOptions"/>).
    /// </returns>
    public bool RenderDirtyViewportsOnly(GpuViewportSlotTable slotTable)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(slotTable);

        bool hadCleanupRetry = Interlocked.Exchange(ref _pendingCleanupRetryFlag, 0) != 0;
        bool hadSharedCapacityRetry = Interlocked.Exchange(ref _pendingSharedCapacityRetryFlag, 0) != 0;
        bool hadSharedPurge = Interlocked.Exchange(ref _pendingSharedPurgeFlag, 0) != 0;
        if (hadSharedPurge)
        {
            slotTable.MarkAllTexturesPurged();
        }

        if (HasPendingHandleDestroys)
        {
            bool freedAny = DrainPendingDestroys(suppressExceptions: false, isolateDetachedBackends: true);
            if (!slotTable.HasAnySlots)
            {
                _ = Interlocked.Exchange(ref _pendingRedrawFlag, 0);
                ClearPendingTargetedRedraws();
                _ = Interlocked.Exchange(ref _hasSlotAwaitingCapacityFlag, 0);
                return true;
            }

            if (freedAny)
            {
                // Freed capacity may unblock BudgetExceeded or unallocated active viewports in PrepareViewports.
                return false;
            }

            if (hadCleanupRetry && !hadSharedCapacityRetry && !hadSharedPurge && !HasPendingRedraws)
            {
                // Cleanup retry ran once with no active redraw pending; return to idle without relayouting.
                return true;
            }
        }

        IGpuViewportBackend? backend = _backend;
        if (backend is null || !slotTable.HasAnySlots)
        {
            _ = Interlocked.Exchange(ref _pendingRedrawFlag, 0);
            ClearPendingTargetedRedraws();
            _ = Interlocked.Exchange(ref _hasSlotAwaitingCapacityFlag, 0);
            return false;
        }

        if (Interlocked.Exchange(ref _pendingRedrawFlag, 0) != 0)
        {
            slotTable.MarkAllActiveDirty();
        }

        DrainTargetedRedraws(slotTable);

        bool needsFullPrepare = false;
        bool hasStats = false;
        GpuViewportStats cachedStats = default;
        Span<GpuViewportSlotTable.ViewportSlot> slots = slotTable.SlotsSpan;
        if (hadSharedCapacityRetry)
        {
            for (int i = 0; i < slots.Length; i++)
            {
                ref GpuViewportSlotTable.ViewportSlot slot = ref slots[i];
                if (!slot.Active || slot.IsZeroSized || slot.Viewport is null)
                {
                    continue;
                }

                if (slot.BudgetExceeded)
                {
                    if (!hasStats)
                    {
                        cachedStats = GetViewportStatsLocked(backend);
                        hasStats = true;
                    }

                    if (CanFitDesiredResize(in cachedStats, in slot))
                    {
                        return false;
                    }
                }
                else if (!slot.Handle.IsValid || slot.AllocatedWidthPx == 0 || slot.AllocatedHeightPx == 0 || slot.TexturePurged)
                {
                    return false;
                }
            }
        }
        for (int i = 0; i < slots.Length; i++)
        {
            ref GpuViewportSlotTable.ViewportSlot slot = ref slots[i];
            slot.DirtyInLastCachedRedraw = false;
            if (!slot.Active || !slot.NeedsRender || slot.Viewport is null)
            {
                continue;
            }

            bool optionsChanged = slot.Options != slot.Viewport.Options;
            if (slot.IsZeroSized && !optionsChanged)
            {
                // Collapsed 0x0 viewports skip offscreen rendering cleanly without forcing sibling relayouts.
                slot.NeedsRender = false;
                continue;
            }

            if (slot.BudgetExceeded && !optionsChanged)
            {
                if (!hasStats)
                {
                    cachedStats = GetViewportStatsLocked(backend);
                    hasStats = true;
                }

                if (CanFitDesiredResize(in cachedStats, in slot))
                {
                    // Budget capacity is now available (e.g., budget raised or sibling freed); upgrade to full prepare once.
                    slot.DirtyInLastCachedRedraw = true;
                    needsFullPrepare = true;
                    continue;
                }

                if (slot.AllocatedWidthPx == 0 || slot.AllocatedHeightPx == 0 || slot.TexturePurged)
                {
                    // Still over budget with no resident backing; remain omitted without an idle/relayout retry loop.
                    slot.NeedsRender = false;
                    continue;
                }

                // Still over budget for the larger desired size, but has a valid retained smaller backing:
                // fall through and render the pending update into the retained backing.
            }

            if (!slot.Handle.IsValid ||
                slot.AllocatedWidthPx == 0 ||
                slot.AllocatedHeightPx == 0 ||
                slot.TexturePurged ||
                optionsChanged)
            {
                // Requires full layout + PrepareViewports pass to allocate/recreate handle and re-patch FrameArena.
                slot.DirtyInLastCachedRedraw = true;
                needsFullPrepare = true;
                continue;
            }

            if (!ExecuteSingleViewport(backend, ref slot))
            {
                // Shared backend was purged mid-frame before pass submission; upgrade to full prepare immediately.
                slot.DirtyInLastCachedRedraw = true;
                return false;
            }

            slot.NeedsRender = false;
            slot.DirtyInLastCachedRedraw = true;
        }

        return !needsFullPrepare;
    }

    /// <summary>
    /// Restores dirty flags for viewports rendered in the most recent <see cref="RenderDirtyViewportsOnly"/>
    /// when cached presentation failed transiently (e.g., occluded swapchain <c>RenderFailed</c>).
    /// </summary>
    public void RestoreDirtyAfterFailedRedraw(GpuViewportSlotTable slotTable)
    {
        ArgumentNullException.ThrowIfNull(slotTable);
        Span<GpuViewportSlotTable.ViewportSlot> slots = slotTable.SlotsSpan;
        for (int i = 0; i < slots.Length; i++)
        {
            ref GpuViewportSlotTable.ViewportSlot slot = ref slots[i];
            if (slot.Active && slot.DirtyInLastCachedRedraw)
            {
                slot.NeedsRender = true;
                slot.DirtyInLastCachedRedraw = false;
                if (slot.Viewport is not null)
                {
                    RestoreTargetedRedrawNoWake(slot.Viewport);
                }
            }
        }
    }

    internal void AppendDrawCommand(in GpuDrawCommand command)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_commandCount >= _commandCapacity)
        {
            int nextCap = _commandCapacity * 2;
            if (nextCap > MaxCommandCapacity)
            {
                throw new InvalidOperationException(
                    $"GpuViewportRenderContext exceeded maximum bounded draw command slab capacity ({MaxCommandCapacity}).");
            }

            _commandSlab = (GpuDrawCommand*)NativeMemory.Realloc(
                _commandSlab,
                (nuint)(nextCap * sizeof(GpuDrawCommand)));
            _commandCapacity = nextCap;
        }

        _commandSlab[_commandCount++] = command;
    }

    internal uint AppendInlineUniformBytes(ReadOnlySpan<byte> bytes)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (bytes.IsEmpty)
        {
            return 0;
        }

        // Align each staged slice to 4 bytes inside the unmanaged slab.
        int offset = (_uniformLength + 3) & ~3;
        int needed = offset + bytes.Length;
        if (needed > MaxUniformCapacityBytes)
        {
            throw new InvalidOperationException(
                $"GpuViewportRenderContext exceeded maximum bounded inline uniform slab capacity ({MaxUniformCapacityBytes} bytes).");
        }

        if (needed > _uniformCapacity)
        {
            int nextCap = _uniformCapacity;
            while (nextCap < needed)
            {
                nextCap *= 2;
            }

            if (nextCap > MaxUniformCapacityBytes)
            {
                nextCap = MaxUniformCapacityBytes;
            }

            _uniformSlab = (byte*)NativeMemory.Realloc(_uniformSlab, (nuint)nextCap);
            _uniformCapacity = nextCap;
        }

        bytes.CopyTo(new Span<byte>(_uniformSlab + offset, bytes.Length));
        _uniformLength = needed;
        return (uint)offset;
    }

    private bool ExecuteSingleViewport(
        IGpuViewportBackend backend,
        ref GpuViewportSlotTable.ViewportSlot slot)
    {
        _commandCount = 0;
        _uniformLength = 0;

        bool hasDepth = slot.Options.DepthFormat == GpuViewportDepthFormat.Depth24Plus;
        var ctx = new GpuViewportRenderContext(
            this,
            backend,
            slot.Handle,
            slot.AllocatedWidthPx,
            slot.AllocatedHeightPx,
            slot.LastLogicalWidth,
            slot.LastLogicalHeight,
            slot.LastDpiScale > 0f ? slot.LastDpiScale : 1f,
            _deviceEpoch,
            hasDepth);

        slot.Viewport!.Render(ref ctx);

        if (!ctx.HasRecordedPassWork)
        {
            if (Volatile.Read(ref _pendingSharedPurgeFlag) != 0)
            {
                // Keep the slot invalidated even when Render() recorded no pass work so the
                // purged handle is omitted and the unprocessed purge schedules reallocation.
                slot.AllocatedWidthPx = 0;
                slot.AllocatedHeightPx = 0;
                slot.TexturePurged = true;
                slot.NeedsRender = true;
                return false;
            }

            return true;
        }

        var commands = new ReadOnlySpan<GpuDrawCommand>(_commandSlab, _commandCount);
        var uniforms = new ReadOnlySpan<byte>(_uniformSlab, _uniformLength);
        SharedBackendPeers? peers = GetSharedBackendPeers(backend);
        peers?.EnterBackendLock();
        try
        {
            if (Volatile.Read(ref _pendingSharedPurgeFlag) != 0)
            {
                // A peer purged the shared backend after this frame started; skip submitting into the
                // purged texture so we never fail with InvalidArgument.
                slot.AllocatedWidthPx = 0;
                slot.AllocatedHeightPx = 0;
                slot.TexturePurged = true;
                slot.NeedsRender = true;
                return false;
            }

            backend.ExecuteViewportPass(
                slot.Handle,
                commands,
                uniforms,
                ctx.ClearR,
                ctx.ClearG,
                ctx.ClearB,
                ctx.ClearA,
                ctx.ClearDepthValue,
                ctx.LoadOp,
                ctx.DepthLoadOp);
            return true;
        }
        finally
        {
            peers?.ExitBackendLock();
        }
    }

    private void NotifyDeviceLostCore()
    {
        unchecked
        {
            _deviceEpoch++;
            if (_deviceEpoch == 0)
            {
                _deviceEpoch = 1;
            }
        }

        _slotTable?.NotifyDeviceLost();
        if (_backend is not null && _slotTable is { HasAnySlots: true })
        {
            // Wake the demand-driven loop so invalidated mounted viewports recreate handles automatically.
            RequestRedraw();
        }
    }

    private static void ComputePhysicalContentDimensions(
        in Style style,
        in LayoutBox layoutBox,
        float dpiScale,
        uint maxTextureDim,
        out uint physWidth,
        out uint physHeight,
        out float contentLogicalWidth,
        out float contentLogicalHeight)
    {
        float borderLogical = FiniteNonNeg(style.BorderWidth);
        float padLeft = FiniteNonNeg(style.Padding.Left) + borderLogical;
        float padRight = FiniteNonNeg(style.Padding.Right) + borderLogical;
        float padTop = FiniteNonNeg(style.Padding.Top) + borderLogical;
        float padBottom = FiniteNonNeg(style.Padding.Bottom) + borderLogical;

        contentLogicalWidth = layoutBox.Width - (padLeft + padRight);
        contentLogicalHeight = layoutBox.Height - (padTop + padBottom);
        if (contentLogicalWidth <= 0f || contentLogicalHeight <= 0f || !float.IsFinite(dpiScale) || dpiScale <= 0f)
        {
            physWidth = 0;
            physHeight = 0;
            return;
        }

        var contentBox = new LayoutBox(
            layoutBox.X + padLeft,
            layoutBox.Y + padTop,
            contentLogicalWidth,
            contentLogicalHeight,
            layoutBox.ContentWidth,
            layoutBox.ContentHeight);

        bool noSnap = (style.Flags & StyleFlags.ActiveMotionNoSnap) != 0;
        PhysicalRect snapped = HiDpiSnap.SnapRect(contentBox, dpiScale, noSnap);
        float roundedW = MathF.Round(snapped.Width, MidpointRounding.AwayFromZero);
        float roundedH = MathF.Round(snapped.Height, MidpointRounding.AwayFromZero);
        if (!float.IsFinite(roundedW) || !float.IsFinite(roundedH) || roundedW < 1f || roundedH < 1f)
        {
            physWidth = 0;
            physHeight = 0;
            return;
        }

        physWidth = (uint)Math.Clamp((long)roundedW, 1L, maxTextureDim);
        physHeight = (uint)Math.Clamp((long)roundedH, 1L, maxTextureDim);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float FiniteNonNeg(float v) => float.IsFinite(v) && v > 0f ? v : 0f;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong EstimateSlotBytes(uint widthPx, uint heightPx, in GpuViewportOptions options)
    {
        if ((options.Flags & GpuViewportFlags.ExternalBacking) != 0)
        {
            return 0UL;
        }

        ulong colorBytes = (ulong)widthPx * heightPx * 4UL;
        return options.DepthFormat == GpuViewportDepthFormat.Depth24Plus ? colorBytes * 2UL : colorBytes;
    }

    private static bool CanFitDesiredResize(
        in GpuViewportStats stats,
        in GpuViewportSlotTable.ViewportSlot slot)
    {
        if (slot.DesiredWidthPx == 0 || slot.DesiredHeightPx == 0)
        {
            return false;
        }

        ulong currentBytes = (slot.TexturePurged || slot.AllocatedWidthPx == 0 || slot.AllocatedHeightPx == 0)
            ? 0UL
            : EstimateSlotBytes(slot.AllocatedWidthPx, slot.AllocatedHeightPx, in slot.Options);
        ulong desiredBytes = EstimateSlotBytes(slot.DesiredWidthPx, slot.DesiredHeightPx, in slot.Options);
        ulong otherBytes = stats.ResidentBytes > currentBytes ? stats.ResidentBytes - currentBytes : 0UL;
        return desiredBytes <= stats.BudgetBytes && otherBytes <= stats.BudgetBytes - desiredBytes;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        if (_backend is not null)
        {
            _slotTable?.MoveAllHandlesToPendingDestroy(this);
        }

        _ = Interlocked.Exchange(ref _pendingCleanupRetryFlag, 0);
        _ = DrainPendingDestroys(suppressExceptions: false, isolateDetachedBackends: false);
        if (HasPendingHandleDestroys)
        {
            throw new InvalidOperationException(
                "One or more viewport handles could not be destroyed on the backend; retry Dispose() once the backend is ready.");
        }

        if (_backend is not null)
        {
            UnregisterSharedBackendPeer(_backend);
            TryUnsubscribeCleanupReady(_backend);
        }

        _slotTable?.AttachManager(null);
        _backend = null;
        _backendSupportsCleanupReady = false;
        _wakeup = null;
        _disposed = true;
        FreeSlabs();
        GC.SuppressFinalize(this);
    }

    private void FreeSlabs()
    {
        if (_commandSlab is not null)
        {
            NativeMemory.Free(_commandSlab);
            _commandSlab = null;
        }

        if (_uniformSlab is not null)
        {
            NativeMemory.Free(_uniformSlab);
            _uniformSlab = null;
        }
    }
}
