namespace Ravia.Web;

public sealed partial class RaviaWebHost
{
    private const float ScrollSyncDeadbandPx = 0.5f;

    /// <summary>
    /// Dispatches a DOM event (click, wheel, contextmenu, pointer, focus, blur, keydown, keyup, etc.)
    /// directly into the owning <see cref="RaviaComponent"/> (<c>0 B</c> steady-state GC).
    /// Returns <c>true</c> strictly when a matching handler consumed the event.
    /// </summary>
    public bool DispatchWebEvent(in WebInputEvent e)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (e.EventSlotId == 0)
        {
            return false;
        }

        if (!IsEventAcceptedByTargetMask(in e))
        {
            return false;
        }

        var uiEvent = new UiEvent(
            kind: e.Kind,
            pointerX: e.PointerX,
            pointerY: e.PointerY,
            scrollDeltaX: e.ScrollDeltaX,
            scrollDeltaY: e.ScrollDeltaY,
            keyCode: e.KeyCode,
            modifiers: e.Modifiers,
            stableKey: e.StableKey,
            deltaX: e.DeltaX,
            deltaY: e.DeltaY,
            isRepeat: e.IsRepeat);
        bool handled = _componentHost.DispatchEvent(new ComponentId(e.ComponentId), e.EventSlotId, in uiEvent);
        SyncBeforeUnloadGuard();
        if (NeedsFrame)
        {
            NotifyWakeup();
        }

        return handled;
    }

    /// <summary>
    /// Routes printable character / IME UTF-8 input from non-<c>&lt;input&gt;</c> custom editable surfaces
    /// (such as <c>&lt;RichTextEditor&gt;</c>) into <see cref="RaviaComponent.HandleTextInput"/> (<c>0 B</c> steady-state GC).
    /// </summary>
    public bool DispatchCustomTextInput(uint componentId, uint stableKey, ReadOnlySpan<byte> utf8)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (componentId == 0 || stableKey == 0 || utf8.IsEmpty)
        {
            return false;
        }

        if (!_componentHost.TryGetComponent(new ComponentId(componentId), out RaviaComponent? comp) ||
            !comp.AcceptsTextInput(stableKey))
        {
            return false;
        }

        bool handled = comp.HandleTextInput(stableKey, utf8);
        SyncBeforeUnloadGuard();
        if (NeedsFrame)
        {
            NotifyWakeup();
        }

        return handled;
    }

    /// <summary>
    /// Synchronizes browser DOM scroll container offsets and measured viewport/content bounds into
    /// <see cref="ComponentHost.ScrollStates"/> so <c>&lt;Virtualize&gt;</c> windowing, <c>OnEndReached</c>,
    /// and <see cref="RaviaScrollController"/> operate with native parity (<c>0 B</c> steady-state GC).
    /// </summary>
    /// <returns><c>true</c> when the scroll sync dirtied state requiring a render frame.</returns>
    public unsafe bool DispatchScrollSync(
        uint componentId,
        uint stableKey,
        float offsetX,
        float offsetY,
        float viewportWidth,
        float viewportHeight,
        float contentWidth,
        float contentHeight)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        float safeOffsetX = float.IsFinite(offsetX) && offsetX > 0f ? offsetX : 0f;
        float safeOffsetY = float.IsFinite(offsetY) && offsetY > 0f ? offsetY : 0f;
        float safeVpW = float.IsFinite(viewportWidth) && viewportWidth > 0f ? viewportWidth : 0f;
        float safeVpH = float.IsFinite(viewportHeight) && viewportHeight > 0f ? viewportHeight : 0f;
        float safeContentW = float.IsFinite(contentWidth) && contentWidth > 0f ? MathF.Max(safeVpW, contentWidth) : safeVpW;
        float safeContentH = float.IsFinite(contentHeight) && contentHeight > 0f ? MathF.Max(safeVpH, contentHeight) : safeVpH;

        int recIdx = FindWebScrollSlotIndex(componentId, stableKey);
        if (recIdx < 0)
        {
            return false;
        }

        ref WebScrollSlotRecord rec = ref _webScrollSlots[recIdx];
        bool dimsChanged =
            !rec.HasDomMeasurement ||
            MathF.Abs(rec.ViewportWidth - safeVpW) > ScrollSyncDeadbandPx ||
            MathF.Abs(rec.ViewportHeight - safeVpH) > ScrollSyncDeadbandPx ||
            MathF.Abs(rec.ContentWidth - safeContentW) > ScrollSyncDeadbandPx ||
            MathF.Abs(rec.ContentHeight - safeContentH) > ScrollSyncDeadbandPx;
        bool offsetChanged =
            !rec.HasDomMeasurement ||
            MathF.Abs(rec.OffsetX - safeOffsetX) > ScrollSyncDeadbandPx ||
            MathF.Abs(rec.OffsetY - safeOffsetY) > ScrollSyncDeadbandPx;

        if (!dimsChanged && !offsetChanged)
        {
            return false;
        }

        rec.ViewportWidth = safeVpW;
        rec.ViewportHeight = safeVpH;
        rec.ContentWidth = safeContentW;
        rec.ContentHeight = safeContentH;
        rec.OffsetX = safeOffsetX;
        rec.OffsetY = safeOffsetY;
        rec.HasDomMeasurement = true;

        uint nodeCount = _scratchArena.NodeCount;
        if (nodeCount > 0)
        {
            LayoutBox* boxes = _scratchArena.GetActiveLayoutBoxesPointer();
            if (rec.ViewportNodeIndex < nodeCount)
            {
                boxes[rec.ViewportNodeIndex] = new LayoutBox(0f, 0f, safeVpW, safeVpH, safeVpW, safeVpH);
            }

            if (rec.ContentNodeIndex < nodeCount)
            {
                boxes[rec.ContentNodeIndex] = new LayoutBox(0f, 0f, safeContentW, safeContentH, safeContentW, safeContentH);
            }
        }

        _componentHost.ScrollStates.SyncFromLayout(_scratchArena, _componentHost, _componentHost.CurrentFrame);
        _componentHost.ScrollStates.SetScrollOffset(new ComponentId(componentId), stableKey, safeOffsetX, safeOffsetY, _componentHost);

        if (dimsChanged && rec.ScrollSlotIndex >= 0)
        {
            _componentHost.VirtualizeStates.MarkScrollSlotDirty(rec.ScrollSlotIndex, _componentHost);
        }

        SyncBeforeUnloadGuard();
        if (NeedsFrame)
        {
            NotifyWakeup();
            return true;
        }

        return false;
    }

    /// <summary>
    /// Feeds a browser-measured DOM bounding box (in root-relative CSS pixels) into the owning component's
    /// layout settle waiter so translated <c>Ravia.Controls</c> (<c>Slider</c>, <c>TabBar</c>, <c>RangeSlider</c>,
    /// <c>ProgressBar</c>, etc.) render thumbs, indicators, and pointer-drag geometry accurately (<c>0 B</c> GC).
    /// </summary>
    public bool DispatchLayoutMeasure(
        uint componentId,
        uint stableKey,
        float x,
        float y,
        float width,
        float height)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (componentId == 0u)
        {
            return false;
        }

        float safeX = float.IsFinite(x) ? x : 0f;
        float safeY = float.IsFinite(y) ? y : 0f;
        float safeW = float.IsFinite(width) && width > 0f ? width : 0f;
        float safeH = float.IsFinite(height) && height > 0f ? height : 0f;
        var box = new LayoutBox(safeX, safeY, safeW, safeH, safeW, safeH);
        bool dirtied = _componentHost.UpdateSettledLayoutBox(new ComponentId(componentId), stableKey, in box);
        if (dirtied && NeedsFrame)
        {
            NotifyWakeup();
        }

        return dirtied;
    }

    /// <summary>
    /// Dispatches a Top-Layer overlay dismissal notification (<c>popover</c> light-dismiss, <c>&lt;dialog&gt;</c>
    /// <c>cancel</c>/backdrop click, or <c>Escape</c>) into the owning component's <c>OnClose</c> handler
    /// (<see cref="UiEventKind.Close"/>), falling back to <see cref="ComponentHost.TryHandleBack(bool)"/> when
    /// <paramref name="eventSlotId"/> is <c>0</c>.
    /// </summary>
    public bool DispatchOverlayClose(uint componentId, uint stableKey, ushort eventSlotId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        bool handled;
        if (eventSlotId != 0 && componentId != 0)
        {
            var uiEvent = new UiEvent(kind: UiEventKind.Close, stableKey: stableKey);
            handled = _componentHost.DispatchEvent(new ComponentId(componentId), eventSlotId, in uiEvent);
        }
        else
        {
            handled = _componentHost.TryHandleBack(isEscape: true);
        }

        SyncBeforeUnloadGuard();
        if (NeedsFrame)
        {
            NotifyWakeup();
        }

        return handled;
    }

    /// <summary>
    /// Routes HTML5 drag-and-drop lifecycle events (<c>dragstart</c>, <c>dragover</c>, <c>dragleave</c>,
    /// <c>drop</c>, <c>dragend</c>, cancel) through Ravia's zero-boxing <see cref="DragSessionManager"/>
    /// and <see cref="GestureTargetTable"/>, maintaining cached target <see cref="LayoutBox"/>es across
    /// mid-drag <see cref="FrameArena"/> half flips (<c>0 B</c> steady-state GC).
    /// </summary>
    /// <returns>
    /// For <see cref="WebDragEventKind.DragOver"/>, <c>true</c> strictly when the hovered <c>&lt;DropTarget&gt;</c>
    /// accepts the active payload (signaling JS to call <c>e.preventDefault()</c>); otherwise <c>true</c> when handled.
    /// </returns>
    public unsafe bool DispatchDragEvent(
        WebDragEventKind dragKind,
        uint componentId,
        uint stableKey,
        float pointerX = 0f,
        float pointerY = 0f,
        float targetRectX = 0f,
        float targetRectY = 0f,
        float targetRectWidth = 0f,
        float targetRectHeight = 0f,
        byte modifiers = 0)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        float safeX = float.IsFinite(pointerX) ? pointerX : 0f;
        float safeY = float.IsFinite(pointerY) ? pointerY : 0f;
        KeyModifiers mods = (KeyModifiers)modifiers;
        uint nodeCount = _scratchArena.NodeCount;
        bool result = false;

        switch (dragKind)
        {
            case WebDragEventKind.DragStart:
                {
                    if (!_componentHost.GestureTargets.TryFindByKey(componentId, stableKey, out GestureTargetTable.Entry source) ||
                        (source.Capabilities & GestureCapabilities.Draggable) == 0)
                    {
                        return false;
                    }

                    LayoutBox srcBox = BuildDragBox(safeX, safeY, targetRectX, targetRectY, targetRectWidth, targetRectHeight);
                    _activeWebDragSource = new ActiveWebDragBox
                    {
                        Active = true,
                        ComponentId = componentId,
                        StableKey = stableKey,
                        X = srcBox.X,
                        Y = srcBox.Y,
                        Width = srcBox.Width,
                        Height = srcBox.Height,
                    };
                    _activeWebDropTarget = default;

                    if (nodeCount > 0 && source.NodeIndex < nodeCount)
                    {
                        _scratchArena.GetActiveLayoutBoxesPointer()[source.NodeIndex] = srcBox;
                    }

                    result = _componentHost.DragSession.BeginDrag(
                        _scratchArena,
                        _componentHost,
                        in source,
                        safeX,
                        safeY,
                        safeX,
                        safeY,
                        mods);
                    break;
                }

            case WebDragEventKind.DragOver:
                {
                    if (!_componentHost.DragSession.IsDragging)
                    {
                        return false;
                    }

                    ClearActiveDropTargetBoxIfDifferent(componentId, stableKey);
                    bool foundValidTarget = false;
                    if (componentId != 0 &&
                        stableKey != 0 &&
                        _componentHost.GestureTargets.TryFindByKey(componentId, stableKey, out GestureTargetTable.Entry target) &&
                        (target.Capabilities & GestureCapabilities.DropTarget) != 0)
                    {
                        LayoutBox targetBox = BuildDragBox(safeX, safeY, targetRectX, targetRectY, targetRectWidth, targetRectHeight);
                        _activeWebDropTarget = new ActiveWebDragBox
                        {
                            Active = true,
                            ComponentId = componentId,
                            StableKey = stableKey,
                            X = targetBox.X,
                            Y = targetBox.Y,
                            Width = targetBox.Width,
                            Height = targetBox.Height,
                        };
                        if (nodeCount > 0 && target.NodeIndex < nodeCount)
                        {
                            _scratchArena.GetActiveLayoutBoxesPointer()[target.NodeIndex] = targetBox;
                            foundValidTarget = true;
                        }
                    }

                    _componentHost.DragSession.UpdateDrag(_scratchArena, _componentHost, safeX, safeY, mods);
                    result = foundValidTarget &&
                        _componentHost.DragSession.IsDragging &&
                        !_componentHost.DragSession.IsHoveredTargetRejected &&
                        _componentHost.DragSession.CurrentDropArgs.TargetStableKey == stableKey;
                    break;
                }

            case WebDragEventKind.DragLeave:
                {
                    if (!_componentHost.DragSession.IsDragging)
                    {
                        return false;
                    }

                    ClearActiveDropTargetBox();
                    _componentHost.DragSession.UpdateDrag(_scratchArena, _componentHost, safeX, safeY, mods);
                    result = true;
                    break;
                }

            case WebDragEventKind.Drop:
                {
                    if (!_componentHost.DragSession.IsDragging)
                    {
                        return false;
                    }

                    if (componentId != 0 &&
                        stableKey != 0 &&
                        _componentHost.GestureTargets.TryFindByKey(componentId, stableKey, out GestureTargetTable.Entry target) &&
                        (target.Capabilities & GestureCapabilities.DropTarget) != 0 &&
                        nodeCount > 0 &&
                        target.NodeIndex < nodeCount)
                    {
                        LayoutBox targetBox = BuildDragBox(safeX, safeY, targetRectX, targetRectY, targetRectWidth, targetRectHeight);
                        ClearActiveDropTargetBoxIfDifferent(componentId, stableKey);
                        _activeWebDropTarget = new ActiveWebDragBox
                        {
                            Active = true,
                            ComponentId = componentId,
                            StableKey = stableKey,
                            X = targetBox.X,
                            Y = targetBox.Y,
                            Width = targetBox.Width,
                            Height = targetBox.Height,
                        };
                        _scratchArena.GetActiveLayoutBoxesPointer()[target.NodeIndex] = targetBox;
                    }

                    result = _componentHost.DragSession.CompleteDrag(_scratchArena, _componentHost, safeX, safeY, mods, cancelled: false);
                    ClearActiveDropTargetBox();
                    _activeWebDragSource = default;
                    break;
                }

            case WebDragEventKind.DragEnd:
            case WebDragEventKind.DragCancel:
                {
                    if (_componentHost.DragSession.IsDragging)
                    {
                        result = _componentHost.DragSession.CompleteDrag(_scratchArena, _componentHost, safeX, safeY, mods, cancelled: true);
                    }

                    ClearActiveDropTargetBox();
                    _activeWebDragSource = default;
                    break;
                }
        }

        SyncBeforeUnloadGuard();
        if (NeedsFrame)
        {
            NotifyWakeup();
        }

        return result;
    }

    internal ref WebScrollSlotRecord GetOrCreateWebScrollSlot(uint componentId, uint stableKey, out bool created)
    {
        for (int i = 0; i < _webScrollSlotCount; i++)
        {
            if (_webScrollSlots[i].Active &&
                _webScrollSlots[i].ComponentId == componentId &&
                _webScrollSlots[i].StableKey == stableKey)
            {
                created = false;
                return ref _webScrollSlots[i];
            }
        }

        int freeIdx = -1;
        for (int i = 0; i < _webScrollSlotCount; i++)
        {
            if (!_webScrollSlots[i].Active)
            {
                freeIdx = i;
                break;
            }
        }

        if (freeIdx < 0)
        {
            if (_webScrollSlotCount == _webScrollSlots.Length)
            {
                Array.Resize(ref _webScrollSlots, _webScrollSlots.Length * 2);
            }

            freeIdx = _webScrollSlotCount++;
        }

        _webScrollSlots[freeIdx] = new WebScrollSlotRecord
        {
            Active = true,
            ComponentId = componentId,
            StableKey = stableKey,
            ScrollSlotIndex = -1,
            ViewportNodeIndex = ElementNode.NoneIndex,
            ContentNodeIndex = ElementNode.NoneIndex,
            WebNodeIndex = WebNode.NoneIndex,
        };
        created = true;
        return ref _webScrollSlots[freeIdx];
    }

    internal bool TryGetWebScrollSlot(uint componentId, uint stableKey, out WebScrollSlotRecord record)
    {
        int idx = FindWebScrollSlotIndex(componentId, stableKey);
        if (idx >= 0)
        {
            record = _webScrollSlots[idx];
            return true;
        }

        record = default;
        return false;
    }

    private int FindWebScrollSlotIndex(uint componentId, uint stableKey)
    {
        for (int i = 0; i < _webScrollSlotCount; i++)
        {
            if (_webScrollSlots[i].Active &&
                _webScrollSlots[i].ComponentId == componentId &&
                _webScrollSlots[i].StableKey == stableKey)
            {
                return i;
            }
        }

        return -1;
    }

    private unsafe void SeedScratchArenaLayoutBoxes(in LayoutBox viewport)
    {
        uint nodeCount = _scratchArena.NodeCount;
        if (nodeCount == 0)
        {
            return;
        }

        LayoutBox* boxes = _scratchArena.GetActiveLayoutBoxesPointer();
        new Span<LayoutBox>(boxes, (int)nodeCount).Clear();
        boxes[0] = viewport;

        uint currentFrame = _componentHost.CurrentFrame;
        for (int i = 0; i < _webScrollSlotCount; i++)
        {
            ref WebScrollSlotRecord rec = ref _webScrollSlots[i];
            if (!rec.Active)
            {
                continue;
            }

            if (rec.VisitedFrame != currentFrame)
            {
                rec = default;
                continue;
            }

            if (rec.ViewportNodeIndex < nodeCount && rec.ViewportWidth > 0f && rec.ViewportHeight > 0f)
            {
                boxes[rec.ViewportNodeIndex] = new LayoutBox(0f, 0f, rec.ViewportWidth, rec.ViewportHeight, rec.ViewportWidth, rec.ViewportHeight);
            }

            if (rec.ContentNodeIndex < nodeCount && rec.ContentWidth > 0f && rec.ContentHeight > 0f)
            {
                boxes[rec.ContentNodeIndex] = new LayoutBox(0f, 0f, rec.ContentWidth, rec.ContentHeight, rec.ContentWidth, rec.ContentHeight);
            }
        }

        if (_activeWebDragSource.Active &&
            _componentHost.GestureTargets.TryFindByKey(_activeWebDragSource.ComponentId, _activeWebDragSource.StableKey, out GestureTargetTable.Entry srcEntry) &&
            srcEntry.NodeIndex < nodeCount)
        {
            boxes[srcEntry.NodeIndex] = new LayoutBox(
                _activeWebDragSource.X,
                _activeWebDragSource.Y,
                _activeWebDragSource.Width,
                _activeWebDragSource.Height,
                _activeWebDragSource.Width,
                _activeWebDragSource.Height);
        }

        if (_activeWebDropTarget.Active &&
            _componentHost.GestureTargets.TryFindByKey(_activeWebDropTarget.ComponentId, _activeWebDropTarget.StableKey, out GestureTargetTable.Entry dropEntry) &&
            dropEntry.NodeIndex < nodeCount)
        {
            boxes[dropEntry.NodeIndex] = new LayoutBox(
                _activeWebDropTarget.X,
                _activeWebDropTarget.Y,
                _activeWebDropTarget.Width,
                _activeWebDropTarget.Height,
                _activeWebDropTarget.Width,
                _activeWebDropTarget.Height);
        }
    }

    private void ApplyPostRenderScrollSettleIfNeeded()
    {
        if (_webScrollSlotCount == 0 || !_componentHost.ScrollStates.HasPendingPostLayoutSettle)
        {
            return;
        }

        _componentHost.ScrollStates.SyncFromLayout(_scratchArena, _componentHost, _componentHost.CurrentFrame);
        uint currentFrame = _componentHost.CurrentFrame;
        for (int i = 0; i < _webScrollSlotCount; i++)
        {
            ref WebScrollSlotRecord rec = ref _webScrollSlots[i];
            if (!rec.Active || rec.VisitedFrame != currentFrame || rec.ScrollSlotIndex < 0)
            {
                continue;
            }

            if (_componentHost.ScrollStates.TryGetMetrics(
                rec.ScrollSlotIndex,
                out float offX,
                out float offY,
                out _,
                out _,
                out _,
                out _))
            {
                if (MathF.Abs(offX - rec.OffsetX) > 0.5f || MathF.Abs(offY - rec.OffsetY) > 0.5f)
                {
                    rec.OffsetX = offX;
                    rec.OffsetY = offY;
                    if ((uint)rec.WebNodeIndex < (uint)_currentTree.NodeCount)
                    {
                        ref WebNode scrollNode = ref _currentTree.GetNodeRef(rec.WebNodeIndex);
                        scrollNode.HasProgrammaticScroll = true;
                        scrollNode.ProgrammaticScrollX = offX;
                        scrollNode.ProgrammaticScrollY = offY;
                    }
                }
            }
        }
    }

    private bool IsEventAcceptedByTargetMask(in WebInputEvent e)
    {
        WebEventMask required = e.Kind switch
        {
            UiEventKind.Wheel => WebEventMask.Wheel,
            UiEventKind.ContextMenu => WebEventMask.ContextMenu,
            _ => WebEventMask.None,
        };
        if (required == WebEventMask.None)
        {
            return true;
        }

        ReadOnlySpan<WebNode> nodes = _previousTree.Nodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            ref readonly WebNode n = ref nodes[i];
            if (n.ComponentId == e.ComponentId && n.StableKey == e.StableKey)
            {
                return n.EventMask == WebEventMask.None || (n.EventMask & required) != 0;
            }
        }

        return true;
    }

    private unsafe void ClearActiveDropTargetBox()
    {
        if (!_activeWebDropTarget.Active)
        {
            return;
        }

        uint nodeCount = _scratchArena.NodeCount;
        if (nodeCount > 0 &&
            _componentHost.GestureTargets.TryFindByKey(_activeWebDropTarget.ComponentId, _activeWebDropTarget.StableKey, out GestureTargetTable.Entry prev) &&
            prev.NodeIndex < nodeCount)
        {
            _scratchArena.GetActiveLayoutBoxesPointer()[prev.NodeIndex] = default;
        }

        _activeWebDropTarget = default;
    }

    private void ClearActiveDropTargetBoxIfDifferent(uint componentId, uint stableKey)
    {
        if (_activeWebDropTarget.Active &&
            (_activeWebDropTarget.ComponentId != componentId || _activeWebDropTarget.StableKey != stableKey))
        {
            ClearActiveDropTargetBox();
        }
    }

    private static LayoutBox BuildDragBox(
        float pointerX,
        float pointerY,
        float rectX,
        float rectY,
        float rectWidth,
        float rectHeight)
    {
        if (float.IsFinite(rectWidth) && rectWidth > 0f && float.IsFinite(rectHeight) && rectHeight > 0f)
        {
            float rx = float.IsFinite(rectX) ? rectX : 0f;
            float ry = float.IsFinite(rectY) ? rectY : 0f;
            return new LayoutBox(rx, ry, rectWidth, rectHeight, rectWidth, rectHeight);
        }

        float bx = MathF.Max(0f, pointerX - 1f);
        float by = MathF.Max(0f, pointerY - 1f);
        return new LayoutBox(bx, by, 4f, 4f, 4f, 4f);
    }
}
