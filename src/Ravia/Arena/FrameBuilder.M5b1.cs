namespace Ravia;

public unsafe ref partial struct FrameBuilder
{
    /// <summary>Number of 2D <see cref="CanvasCommand"/> entries emitted so far in this frame.</summary>
    public readonly uint CanvasCommandCount => _state.CanvasCommandCount;

    /// <summary>Number of 2D <see cref="CanvasPoint"/> polyline vertices emitted so far in this frame.</summary>
    public readonly uint CanvasPointCount => _state.CanvasPointCount;

    /// <summary>
    /// Remaining live <see cref="FrameArena"/> 2D drawing capacity across commands, points, gradients,
    /// and UTF-8 bytes after earlier siblings (returns <c>default</c> all-zero budget when inactive or stale).
    /// </summary>
    public readonly CanvasBudget RemainingCanvasBudget => _state.RemainingCanvasBudget;

    /// <summary>Attaches a desktop <see cref="CursorStyle"/> to <paramref name="nodeIndex"/> without triggering relayout (0 B GC).</summary>
    public bool TryAttachCursorStyle(uint nodeIndex, CursorStyle cursor) =>
        _state.TryAttachCursorStyle(nodeIndex, cursor);

    /// <summary>
    /// Opens an <see cref="ElementKind.Canvas"/> container node, resolves settled layout dimensions
    /// (registering a layout-settle waiter for offscreen and initial live layout parity), and returns
    /// a zero-GC <see cref="CanvasDrawContext"/> ready for drawing.
    /// </summary>
    public CanvasDrawContext BeginCanvas(
        in Style style,
        out uint nodeIndex,
        out float settledWidth,
        out float settledHeight,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot) =>
        _state.BeginCanvas(
            in style,
            out nodeIndex,
            out settledWidth,
            out settledHeight,
            componentId,
            stableKey,
            interaction,
            eventSlotId);

    /// <summary>
    /// Commits <paramref name="ctx"/>'s draw commands onto <paramref name="canvasNodeIndex"/>
    /// (auto-balancing any unclosed clips) while keeping the canvas container open for optional
    /// <c>.ravia</c> overlay children.
    /// </summary>
    public void CommitCanvasCommands(uint canvasNodeIndex, scoped CanvasDrawContext ctx) =>
        _state.CommitCanvasCommands(canvasNodeIndex, ctx);

    /// <summary>Closes the current <c>&lt;Canvas&gt;</c> container opened by <see cref="BeginCanvas"/>.</summary>
    public void EndCanvas() => _state.EndCanvas();

    /// <summary>
    /// Registers gesture capabilities (<c>OnPinch</c>, <c>OnPan</c>, <c>OnDoubleTap</c>,
    /// <c>OnLongPress</c>, <c>GestureEager</c>, drag/drop) for an emitted node on the active host (0 B GC).
    /// </summary>
    public void RegisterGestureTarget(
        uint componentId,
        uint stableKey,
        uint nodeIndex,
        ushort eventSlotId,
        GestureCapabilities capabilities,
        DragTrigger dragTrigger = DragTrigger.PointerMove,
        int payloadChannelId = 0)
    {
        _state.EnsureActive();
        if (nodeIndex == ElementNode.NoneIndex ||
            componentId == 0 ||
            stableKey == 0 ||
            capabilities == GestureCapabilities.None ||
            _state.IsInteractionSuppressed)
        {
            return;
        }

        if (_state.ComponentHost is { GestureTargets: { } targets } host)
        {
            GestureCapabilities caps = capabilities;
            if (dragTrigger == DragTrigger.LongPress && (caps & GestureCapabilities.Draggable) != 0)
            {
                caps |= GestureCapabilities.DraggableLongPress;
            }

            targets.Register(
                componentId,
                stableKey,
                nodeIndex,
                eventSlotId,
                caps,
                payloadChannelId,
                host.CurrentFrame);
        }
    }

    /// <summary>
    /// Opens an in-app <c>&lt;Draggable&gt;</c> container, stages its unboxed <typeparamref name="TPayload"/>
    /// on the host's per-type channel, and registers drag recognition capabilities (0 B steady-state GC).
    /// </summary>
    public uint BeginDraggable<TPayload>(
        in Style style,
        in TPayload payload,
        DragTrigger trigger = DragTrigger.PointerMove,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot)
    {
        Style effectiveStyle = style;
        bool isActiveSource = componentId != 0 &&
            stableKey != 0 &&
            !_state.IsInteractionSuppressed &&
            _state.ComponentHost?.DragSession is { } activeDrag &&
            activeDrag.IsActiveDragSource(componentId, stableKey);
        if (isActiveSource && effectiveStyle.VisualEffectIndex == 0)
        {
            VisualEffect placeholderFx = VisualEffect.Identity with { Opacity = 0.4f };
            AttachVisualEffect(ref effectiveStyle, in placeholderFx);
        }

        uint nodeIdx = OpenBox(in effectiveStyle, componentId, stableKey, interaction, eventSlotId);
        if (nodeIdx != ElementNode.NoneIndex &&
            componentId != 0 &&
            stableKey != 0 &&
            !_state.IsInteractionSuppressed &&
            _state.ComponentHost is { DragSession: { } drag, GestureTargets: { } targets } host)
        {
            int channelId = drag.StagePayload(componentId, stableKey, in payload, host.CurrentFrame);
            GestureCapabilities caps = GestureCapabilities.Draggable;
            if (trigger == DragTrigger.LongPress)
            {
                caps |= GestureCapabilities.DraggableLongPress;
            }

            targets.Register(
                componentId,
                stableKey,
                nodeIdx,
                eventSlotId,
                caps,
                channelId,
                host.CurrentFrame);
        }

        return nodeIdx;
    }

    /// <summary>Returns <c>true</c> when (<paramref name="componentId"/>, <paramref name="stableKey"/>) is the currently active drag source.</summary>
    public readonly bool IsActiveDragSource(uint componentId, uint stableKey) =>
        _state.ComponentHost?.DragSession?.IsActiveDragSource(componentId, stableKey) ?? false;

    /// <summary>
    /// Opens a non-occluding Pass-2 <see cref="StyleFlags.OverlayPortal"/> positioned at the active
    /// drag pointer minus grab offset for rendering a custom <c>&lt;Draggable&gt;</c> <c>&lt;Feedback&gt;</c> subtree.
    /// </summary>
    public uint BeginDragFeedbackOverlay(uint componentId = 0, uint stableKey = 0)
    {
        float x = 0f;
        float y = 0f;
        if (_state.ComponentHost?.DragSession is { IsDragging: true } drag)
        {
            x = MathF.Max(0f, drag.FeedbackX);
            y = MathF.Max(0f, drag.FeedbackY);
        }

        Style overlayStyle = Style.Default with
        {
            Inset = new Edges(y, float.NaN, float.NaN, x),
        };
        return _state.OpenOverlay(
            in overlayStyle,
            OverlayPlacement.ViewportPoint,
            offsetPx: 0,
            dismissOnOutsideClick: false,
            trapFocus: false,
            occludesPointer: false,
            componentId: componentId,
            stableKey: stableKey,
            interaction: InteractionFlags.None,
            eventSlotId: ElementNode.NoEventSlot);
    }

    /// <summary>
    /// Opens a non-occluding Pass-2 <see cref="StyleFlags.OverlayPortal"/> that renders a lifted,
    /// translucent copy of the dragged <c>&lt;Draggable&gt;</c> item using its exact measured dimensions
    /// so the pointer remains anchored to the grabbed spot across the full item width and height.
    /// </summary>
    public uint BeginDragFeedbackOverlay(in Style sourceStyle, uint componentId = 0, uint stableKey = 0)
    {
        float x = 0f;
        float y = 0f;
        float srcW = 0f;
        float srcH = 0f;
        if (_state.ComponentHost?.DragSession is { IsDragging: true } drag)
        {
            srcW = drag.SourceWidth;
            srcH = drag.SourceHeight;
            float vpW = _state.ViewportWidth;
            float vpH = _state.ViewportHeight;
            float maxX = vpW > srcW ? vpW - srcW : 0f;
            float maxY = vpH > srcH ? vpH - srcH : 0f;
            x = srcW > 0f && vpW > 0f ? Math.Clamp(drag.FeedbackX, 0f, maxX) : MathF.Max(0f, drag.FeedbackX);
            y = srcH > 0f && vpH > 0f ? Math.Clamp(drag.FeedbackY, 0f, maxY) : MathF.Max(0f, drag.FeedbackY);
        }

        Style overlayStyle = sourceStyle with
        {
            Position = PositionMode.Relative,
            Margin = Edges.Zero,
            Inset = new Edges(y, float.NaN, float.NaN, x),
            Width = srcW > 0f ? Dimension.Px(srcW) : sourceStyle.Width,
            Height = srcH > 0f ? Dimension.Px(srcH) : sourceStyle.Height,
            FlexGrow = 0f,
            FlexShrink = 0f,
            FlexBasis = Dimension.Auto,
            ShadowOffsetX = sourceStyle.ShadowBlur > 0f ? sourceStyle.ShadowOffsetX : 0f,
            ShadowOffsetY = sourceStyle.ShadowBlur > 0f ? sourceStyle.ShadowOffsetY : 10f,
            ShadowBlur = sourceStyle.ShadowBlur > 0f ? sourceStyle.ShadowBlur : 24f,
            ShadowColor = sourceStyle.ShadowBlur > 0f ? sourceStyle.ShadowColor : ColorToken.FromTheme(ThemeColorId.Shadow),
        };
        VisualEffect ghostFx = VisualEffect.Identity with
        {
            ScaleX = 1.02f,
            ScaleY = 1.02f,
            Opacity = 0.82f,
        };
        AttachVisualEffect(ref overlayStyle, in ghostFx);
        return _state.OpenOverlay(
            in overlayStyle,
            OverlayPlacement.ViewportPoint,
            offsetPx: 0,
            dismissOnOutsideClick: false,
            trapFocus: false,
            occludesPointer: false,
            componentId: componentId,
            stableKey: stableKey,
            interaction: InteractionFlags.None,
            eventSlotId: ElementNode.NoEventSlot);
    }

    /// <summary>Closes a drag feedback overlay opened by <see cref="BeginDragFeedbackOverlay(uint, uint)"/>.</summary>
    public void EndDragFeedbackOverlay() => _state.CloseOverlay();

    /// <summary>Closes a <c>&lt;Draggable&gt;</c> container opened by <see cref="BeginDraggable{TPayload}"/>.</summary>
    public void EndDraggable() => _state.CloseContainer();

    /// <summary>
    /// Opens an in-app <c>&lt;DropTarget&gt;</c> container accepting unboxed <typeparamref name="TPayload"/>
    /// drags (0 B steady-state GC).
    /// </summary>
    public uint BeginDropTarget<TPayload>(
        in Style style,
        bool hasCanAccept = false,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot)
    {
        uint nodeIdx = OpenBox(in style, componentId, stableKey, interaction, eventSlotId);
        if (nodeIdx != ElementNode.NoneIndex &&
            componentId != 0 &&
            stableKey != 0 &&
            !_state.IsInteractionSuppressed &&
            _state.ComponentHost is { GestureTargets: { } targets } host)
        {
            GestureCapabilities caps = GestureCapabilities.DropTarget;
            if (hasCanAccept)
            {
                caps |= GestureCapabilities.DropHasCanAccept;
            }

            targets.Register(
                componentId,
                stableKey,
                nodeIdx,
                eventSlotId,
                caps,
                DragChannelKey<TPayload>.Id,
                host.CurrentFrame);
        }

        return nodeIdx;
    }

    /// <summary>Closes a <c>&lt;DropTarget&gt;</c> container opened by <see cref="BeginDropTarget{TPayload}"/>.</summary>
    public void EndDropTarget() => _state.CloseContainer();

    /// <summary>
    /// Opens a <c>&lt;ShortcutScope&gt;</c> container and registers its <see cref="IShortcutHandler"/>
    /// (such as a <see cref="ShortcutMap"/>) for LIFO window/route-scoped shortcut dispatch (0 B GC).
    /// </summary>
    public uint BeginShortcutScope(
        in Style style,
        IShortcutHandler? handler,
        bool active = true,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot)
    {
        uint nodeIdx = OpenBox(in style, componentId, stableKey, interaction, eventSlotId);
        if (active &&
            handler is not null &&
            nodeIdx != ElementNode.NoneIndex &&
            componentId != 0 &&
            stableKey != 0 &&
            !_state.IsInteractionSuppressed &&
            _state.ComponentHost is { ShortcutScopes: { } scopes } host)
        {
            scopes.Register(
                componentId,
                stableKey,
                nodeIdx,
                handler,
                host.CurrentFrame);
        }

        return nodeIdx;
    }

    /// <summary>Closes a <c>&lt;ShortcutScope&gt;</c> container opened by <see cref="BeginShortcutScope"/>.</summary>
    public void EndShortcutScope() => _state.CloseContainer();
}
