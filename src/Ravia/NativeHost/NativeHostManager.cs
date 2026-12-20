using Ravia.Bridge;

namespace Ravia;

// Staged recovery must qualify the desired set before any native views are attached.
internal interface IUnderlayPlacementPolicy
{
    bool SupportsUnderlay(INativeHostSurface surface);
}

/// <summary>
/// Host-owned, zero-GC coordinator managing sibling OS underlay surfaces (<c>&lt;NativeHost&gt;</c>
/// and <c>&lt;Video DrmProtected="true"&gt;</c>), hierarchical clip-rect synchronization, and dynamic
/// transparent-swapchain activation.
/// </summary>
public sealed class NativeHostManager : IDisposable
{
    private readonly struct PendingDetach(uint hostId, INativeHostSurface surface)
    {
        public readonly uint HostId = hostId;
        public readonly INativeHostSurface Surface = surface;
    }

    private INativeHostBackend? _backend;
    private NativeHostSlotTable? _slotTable;
    // A throwing backend may already have changed mode. Force the next request through.
    private bool? _underlayModeActive = false;
    private bool _disposed;

    private PendingDetach[] _pendingDetaches = new PendingDetach[4];
    private int _pendingDetachCount;

    /// <summary>Creates a <see cref="NativeHostManager"/> bound to an optional platform <paramref name="backend"/>.</summary>
    public NativeHostManager(INativeHostBackend? backend = null)
    {
        _backend = backend;
    }

    /// <summary>Active platform underlay backend, or <c>null</c> in headless mode.</summary>
    public INativeHostBackend? Backend => _backend;

    /// <summary>True when at least one underlay slot is currently visible and swapchain transparency should be enabled.</summary>
    public bool HasVisibleUnderlays => _slotTable is { HasVisibleSlots: true };

    internal bool Staging { get; set; }
    internal bool HasOverlaySink { get; set; }
    internal int DesiredUnderlays { get; private set; }

    /// <summary>True when unmounted or replaced underlay surfaces await detachment from the platform backend.</summary>
    public bool HasPendingDetaches => _pendingDetachCount > 0;

    internal void BindSlotTable(NativeHostSlotTable? slotTable) => _slotTable = slotTable;

    internal void EnqueuePendingDetach(uint hostId, INativeHostSurface surface)
    {
        if (_pendingDetachCount == _pendingDetaches.Length)
        {
            Array.Resize(ref _pendingDetaches, _pendingDetaches.Length * 2);
        }

        _pendingDetaches[_pendingDetachCount++] = new PendingDetach(hostId, surface);
    }

    /// <summary>
    /// Attaches or detaches the platform <see cref="INativeHostBackend"/> (e.g., Stage 4b headless rebind
    /// or Android <c>OnSurfaceDestroyed</c>), detaching any mounted underlays cleanly before swapping.
    /// </summary>
    public void RebindBackend(INativeHostBackend? newBackend)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (ReferenceEquals(_backend, newBackend))
        {
            return;
        }

        if (_backend is not null)
        {
            _slotTable?.DetachAllFromBackend(this);
            DrainPendingDetaches(_backend);
            if (_underlayModeActive != false)
            {
                _backend.SetUnderlayModeActive(false);
                _underlayModeActive = false;
            }
        }

        _backend = newBackend;
        _slotTable?.BumpBackendEpoch();
    }

    /// <summary>
    /// Synchronizes post-layout <see cref="FrameArena"/> bounds and hierarchical ancestor clip rects
    /// into all mounted <c>&lt;NativeHost&gt;</c> underlays with 0 B steady-state GC.
    /// Returns <c>true</c> when at least one underlay is visible (requiring transparent swapchain mode).
    /// </summary>
    public bool SyncFromLayout(
        FrameArena arena,
        NativeHostSlotTable slotTable,
        bool hostVisible = true)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(slotTable);

        INativeHostBackend? backend = _backend;
        if (backend is not null)
        {
            DrainPendingDetaches(backend);
        }

        DesiredUnderlays = 0;
        if (!slotTable.HasAnySlots)
        {
            if (Staging) return false;
            slotTable.SetHasVisibleSlots(false);
            UpdateBackendUnderlayMode(backend, active: false);
            return false;
        }

        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        ReadOnlySpan<VisualEffect> effects = arena.ActiveVisualEffects;
        ReadOnlySpan<uint> parents = slotTable.BuildParentIndices(nodes);
        float vpW = MathF.Max(0f, arena.LogicalWidth);
        float vpH = MathF.Max(0f, arena.LogicalHeight);
        float dpiScale = arena.DpiScale;

        bool anyVisible = false;
        bool rejectedUnderlay = false;
        Span<NativeHostSlotTable.NativeHostSlot> slots = slotTable.SlotsSpan;
        for (int i = 0; i < slots.Length; i++)
        {
            ref NativeHostSlotTable.NativeHostSlot slot = ref slots[i];
            if (!slot.Active || slot.Surface is null)
            {
                continue;
            }

            if (slot.NodeIndex >= (uint)nodes.Length || slot.NodeIndex >= (uint)boxes.Length ||
                nodes[(int)slot.NodeIndex].Kind != ElementKind.NativeHost)
            {
                continue;
            }

            ref readonly ElementNode node = ref nodes[(int)slot.NodeIndex];
            ref readonly LayoutBox box = ref boxes[(int)slot.NodeIndex];

            float border = float.IsFinite(node.Style.BorderWidth) && node.Style.BorderWidth > 0f ? node.Style.BorderWidth : 0f;
            float padL = NonNeg(node.Style.Padding.Left) + border;
            float padR = NonNeg(node.Style.Padding.Right) + border;
            float padT = NonNeg(node.Style.Padding.Top) + border;
            float padB = NonNeg(node.Style.Padding.Bottom) + border;

            float x = box.X + padL;
            float y = box.Y + padT;
            float w = MathF.Max(0f, box.Width - (padL + padR));
            float h = MathF.Max(0f, box.Height - (padT + padB));

            bool ancestorVisible = ComputeHierarchicalTransformAndClip(
                nodes,
                boxes,
                effects,
                parents,
                slot.NodeIndex,
                vpW,
                vpH,
                out Transform2D nodeTransform,
                out float clipMinX,
                out float clipMinY,
                out float clipMaxX,
                out float clipMaxY);

            if (!nodeTransform.IsGeometricIdentity)
            {
                // OS underlays are axis-aligned; match the GPU hole-punch unrotated box centered at the transformed origin.
                nodeTransform.TransformUnrotatedBox(x, y, w, h, out x, out y, out w, out h);
            }

            clipMinX = MathF.Max(clipMinX, x);
            clipMinY = MathF.Max(clipMinY, y);
            clipMaxX = MathF.Min(clipMaxX, x + w);
            clipMaxY = MathF.Min(clipMaxY, y + h);

            float clipW = MathF.Max(0f, clipMaxX - clipMinX);
            float clipH = MathF.Max(0f, clipMaxY - clipMinY);
            bool visible = hostVisible &&
                ancestorVisible &&
                !nodeTransform.IsInvisible &&
                !nodeTransform.IsCollapsed &&
                w > 0.5f &&
                h > 0.5f &&
                clipW > 0.5f &&
                clipH > 0.5f;
            if (visible)
            {
                anyVisible = true;
            }

            bool overlay = slot.Surface is INativeHostLayerSurface { Layer: NativeHostLayer.InteractiveOverlay };
            if (visible && !overlay && backend is IUnderlayPlacementPolicy policy && !policy.SupportsUnderlay(slot.Surface))
                rejectedUnderlay = true;

            if (Staging)
            {
                if (visible && (!HasOverlaySink || !overlay)) DesiredUnderlays++;
                continue;
            }

            float radiusScale = MathF.Min(nodeTransform.ScaleX, nodeTransform.ScaleY);
            var radii = new Corners(
                MathF.Max(0f, NonNeg(node.Style.BorderRadius.TopLeft) - border) * radiusScale,
                MathF.Max(0f, NonNeg(node.Style.BorderRadius.TopRight) - border) * radiusScale,
                MathF.Max(0f, NonNeg(node.Style.BorderRadius.BottomRight) - border) * radiusScale,
                MathF.Max(0f, NonNeg(node.Style.BorderRadius.BottomLeft) - border) * radiusScale);

            var placement = new NativeHostPlacement(
                slot.HostId,
                visible,
                x,
                y,
                w,
                h,
                clipMinX,
                clipMinY,
                clipW,
                clipH,
                dpiScale,
                radii);

            if (backend is not null && !slot.AttachedToBackend)
            {
                // OnAttached can throw after the backend has already mounted the surface.
                slot.HasLastPlacement = false;
                try { backend.AttachUnderlay(slot.HostId, slot.Surface); }
                catch
                {
                    try { backend.DetachUnderlay(slot.HostId, slot.Surface); }
                    catch { /* Preserve the original attachment error. */ }
                    throw;
                }
                slot.AttachedToBackend = true;
            }

            if (!slot.HasLastPlacement || !slot.LastPlacement.Matches(in placement))
            {
                // Either callback may reveal a layer before throwing. HideAll must visit that slot.
                slot.HasLastPlacement = false;
                backend?.UpdateUnderlay(slot.HostId, slot.Surface, in placement);
                slot.Surface.OnPlacementUpdated(in placement);
                slot.LastPlacement = placement;
                slot.HasLastPlacement = true;
            }
        }

        if (Staging)
        {
            if (rejectedUnderlay) DesiredUnderlays = 0;
            return anyVisible && !rejectedUnderlay;
        }

        anyVisible &= !rejectedUnderlay;
        slotTable.SetHasVisibleSlots(anyVisible);
        UpdateBackendUnderlayMode(backend, anyVisible);
        return anyVisible;
    }

    /// <summary>Hides all mounted underlays immediately (e.g., mobile background / Android <c>SurfaceDestroyed</c>).</summary>
    public void HideAll(NativeHostSlotTable slotTable)
    {
        if (_disposed)
        {
            return;
        }

        Exception? first = null;
        INativeHostBackend? backend = _backend;
        Span<NativeHostSlotTable.NativeHostSlot> slots = slotTable.SlotsSpan;
        for (int i = 0; i < slots.Length; i++)
        {
            ref NativeHostSlotTable.NativeHostSlot slot = ref slots[i];
            if (!slot.Active || slot.Surface is null)
            {
                continue;
            }

            var hidden = new NativeHostPlacement(slot.HostId, false, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 1f, default);
            if (!slot.HasLastPlacement || slot.LastPlacement.IsVisible)
            {
                // Keep cleaning up other surfaces even if a backend or application callback fails.
                slot.HasLastPlacement = false;
                bool applied = true;
                if (backend is not null && slot.AttachedToBackend)
                {
                    try { backend.UpdateUnderlay(slot.HostId, slot.Surface, in hidden); }
                    catch (Exception ex) { first ??= ex; applied = false; }
                }

                try { slot.Surface.OnPlacementUpdated(in hidden); }
                catch (Exception ex) { first ??= ex; applied = false; }
                slot.LastPlacement = hidden;
                slot.HasLastPlacement = applied;
            }
        }

        slotTable.SetHasVisibleSlots(false);
        try { UpdateBackendUnderlayMode(backend, active: false); }
        catch (Exception ex) { first ??= ex; }
        if (first is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_backend is not null)
        {
            _slotTable?.DetachAllFromBackend(this);
            DrainPendingDetaches(_backend);
            if (_underlayModeActive != false)
            {
                _backend.SetUnderlayModeActive(false);
                _underlayModeActive = false;
            }
        }

        _backend = null;
        _slotTable = null;
    }

    private void UpdateBackendUnderlayMode(INativeHostBackend? backend, bool active)
    {
        if (backend is not null && _underlayModeActive != active)
        {
            _underlayModeActive = null;
            backend.SetUnderlayModeActive(active);
            _underlayModeActive = active;
        }
    }

    private void DrainPendingDetaches(INativeHostBackend backend)
    {
        for (int i = 0; i < _pendingDetachCount; i++)
        {
            PendingDetach item = _pendingDetaches[i];
            backend.DetachUnderlay(item.HostId, item.Surface);
            _pendingDetaches[i] = default;
        }

        _pendingDetachCount = 0;
    }

    private static bool ComputeHierarchicalTransformAndClip(
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<LayoutBox> boxes,
        ReadOnlySpan<VisualEffect> effects,
        ReadOnlySpan<uint> parents,
        uint nodeIndex,
        float vpW,
        float vpH,
        out Transform2D nodeTransform,
        out float minX,
        out float minY,
        out float maxX,
        out float maxY)
    {
        minX = 0f;
        minY = 0f;
        maxX = vpW;
        maxY = vpH;
        nodeTransform = Transform2D.Identity;

        Span<uint> chain = stackalloc uint[FrameBuilder.MaxDepth + 2];
        int count = 0;
        uint cursor = nodeIndex;
        while (cursor != ElementNode.NoneIndex && cursor < (uint)nodes.Length && count < chain.Length)
        {
            chain[count++] = cursor;
            cursor = cursor < (uint)parents.Length ? parents[(int)cursor] : ElementNode.NoneIndex;
        }

        Transform2D transform = Transform2D.Identity;
        bool hasEffects = !effects.IsEmpty;
        for (int i = count - 1; i >= 0; i--)
        {
            uint idx = chain[i];
            ref readonly ElementNode cur = ref nodes[(int)idx];
            if ((cur.Style.Flags & StyleFlags.DisplayNone) != 0)
            {
                return false;
            }

            ref readonly LayoutBox curBox = ref boxes[(int)idx];
            bool isOverlay = (cur.Style.Flags & StyleFlags.OverlayPortal) != 0;
            if (isOverlay && i < count - 1)
            {
                // Pass-2 overlay resets transform and clip to viewport while respecting ancestor visibility checked above.
                transform = Transform2D.Identity;
                minX = 0f;
                minY = 0f;
                maxX = vpW;
                maxY = vpH;
            }

            if (hasEffects)
            {
                transform = transform.ComposeNode(in cur, in curBox, effects);
                if (transform.IsInvisible || transform.IsCollapsed)
                {
                    nodeTransform = transform;
                    return false;
                }
            }

            // Apply ancestor overflow clips (skip the leaf NativeHost itself).
            if (i > 0)
            {
                float ancBorder = NonNeg(cur.Style.BorderWidth);
                bool clipX = cur.Style.Overflow is OverflowMode.Clip or OverflowMode.Scroll;
                bool clipY = cur.Style.OverflowY switch
                {
                    OverflowAxis.Visible => false,
                    OverflowAxis.Clip or OverflowAxis.Scroll => true,
                    _ => clipX,
                };

                if (clipX || clipY)
                {
                    float bx = curBox.X;
                    float by = curBox.Y;
                    float bw = curBox.Width;
                    float bh = curBox.Height;
                    float scaledBorder = ancBorder;
                    if (!transform.IsGeometricIdentity)
                    {
                        transform.TransformRect(bx, by, bw, bh, out bx, out by, out bw, out bh);
                        scaledBorder = ancBorder * MathF.Min(transform.ScaleX, transform.ScaleY);
                    }

                    if (clipX)
                    {
                        minX = MathF.Max(minX, bx + scaledBorder);
                        maxX = MathF.Min(maxX, bx + bw - scaledBorder);
                    }

                    if (clipY)
                    {
                        minY = MathF.Max(minY, by + scaledBorder);
                        maxY = MathF.Min(maxY, by + bh - scaledBorder);
                    }
                }
            }
        }

        nodeTransform = transform;
        return true;
    }

    private static float NonNeg(float v) => float.IsFinite(v) && v > 0f ? v : 0f;
}
