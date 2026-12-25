namespace Ravia.Controls;

/// <summary>Rendering of <see cref="ReorderableList{TItem}"/>: viewport, virtualized rows, grip handles, placeholder, keep-alive source and drag proxy.</summary>
public sealed partial class ReorderableList<TItem>
{
    private const float GripDotPt = 3f;
    private const float GripGapPt = 4f;

    private static readonly StyleOverride s_rootVisualDefaults = StyleOverride.Empty
        .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
        .WithBorderWidth(1f)
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle))
        .WithBorderRadius(Corners.All(8f));

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        int count = Count;

        Style structuralOuter = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            MinHeight = Dimension.Px(120f),
            FlexGrow = 1f,
            FlexShrink = 1f,
            Direction = FlexDirection.Column,
            Overflow = OverflowMode.Clip,
            OverflowY = OverflowAxis.Clip,
        };
        StyleOverride localStyle = Style;
        Style outer = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralOuter,
            in s_rootVisualDefaults,
            in localStyle,
            StyleVariant,
            PublicClass,
            Unstyled,
            Disabled ? StyleConditionFlags.Disabled : StyleConditionFlags.None,
            suppressGlobalRules: false,
            attachVisualEffect: true,
            out StyleOverride resolved);
        outer.Padding = Edges.Zero;
        uint outerIdx = b.BeginDropTarget<ReorderDragToken>(in outer, hasCanAccept: true, selfId.Value, DropKey, InteractionFlags.None, DropSlotId);
        ControlRootStyleHelper.ApplyChannels(ref b, outerIdx, in resolved);
        b.SetTestId(outerIdx, selfId.Value, DropKey, TestId);

        Style scrollStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinHeight = Dimension.Px(0f),
            Direction = FlexDirection.Column,
        };
        uint scrollIdx = b.OpenScrollView(in scrollStyle, ScrollDirection.Vertical, showScrollbar: true, selfId.Value, ScrollKey);
        b.SetAccessibilityRole(scrollIdx, selfId.Value, ScrollKey, AccessibilityRole.ScrollArea);
        if (!string.IsNullOrEmpty(AriaLabel))
        {
            b.SetAccessibilityLabel(scrollIdx, selfId.Value, ScrollKey, AriaLabel);
        }

        bool tracking = _dragging || _settling || _settlePending;
        if (tracking)
        {
            b.RegisterLayoutSettleWaiter(selfId, scrollIdx, _vpWidth, ViewportHeightHint(), ScrollKey);
        }

        Style content = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
            GapRow = 0f,
            FlexShrink = 0f,
        };
        _ = b.OpenBox(in content, selfId.Value, ContentKey);

        bool fromInWindow = false;
        if (count > 0)
        {
            int ensureIndex = _ensureVisibleIndex;
            _ensureVisibleIndex = -1;
            VirtualizeWindow window = b.BeginVirtualize(
                selfId.Value,
                VirtualizeKey,
                itemCount: count,
                estimatedItemSize: SafeEstimate,
                overscan: Math.Clamp(Overscan, 0, 64),
                resetKey: ResetKey,
                orientation: Orientation.Vertical,
                ensureVisibleIndex: ensureIndex,
                ensureVisibleMargin: 8f,
                ensureVisibleKey: _ensureVisibleKey);

            if (_dragging && TryGetScrollMetrics(ScrollKey, out _, out float scrollY, out _, out float viewportH, out _, out _))
            {
                ResolveTarget(in window, scrollY);
                float v = ComputeAutoScrollVelocity(viewportH);
                if (v != 0f || _autoScrollV != 0f)
                {
                    _autoScrollV = v;
                    SetScrollAutoVelocity(ScrollKey, 0f, v);
                }
            }

            int start = window.StartIndex;
            int end = Math.Min(window.EndIndex, count);
            if (_settlePending)
            {
                BeginSettle(ref b, selfId, start, end);
            }

            RecordWindow(start, Math.Max(0, end - start));
            float minH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 40f, ControlMetrics.MinTouchTargetPt);
            bool anyAnimating = false;
            for (int i = start; i < end; i++)
            {
                uint kh = KeyHash(i);
                _windowWrapKeys[i - start] = WrapKey(kh);
                _ = b.BeginVirtualizeItem(window.SlotIndex, i, Orientation.Vertical);
                if (_dragging && i == _from)
                {
                    fromInWindow = true;
                    RenderPlaceholder(ref b, selfId, i, kh);
                }
                else
                {
                    float displacement = 0f;
                    if (_dragging || _settling)
                    {
                        displacement = b.UseSpring(selfId, DisplaceKey(kh), DisplacementTarget(i), in DisplaceSpring, out bool animating);
                        anyAnimating |= animating;
                    }

                    RenderRow(ref b, selfId, i, kh, minH, displacement);
                }

                b.EndVirtualizeItem();
            }

            b.EndVirtualize(in window);

            if (_settling)
            {
                ApplyAnchorCorrection();
                if (!anyAnimating && _anchorFramesLeft <= 0)
                {
                    _settling = false;
                }
                else if (!anyAnimating)
                {
                    // Keep rendering until anchor correction frames finish (bounded, then idle).
                    StateHasChanged();
                }
            }
        }

        b.CloseBox();
        b.CloseScrollView();

        if (_dragging && count > 0)
        {
            if (!fromInWindow)
            {
                RenderKeepAlive(ref b, selfId);
            }

            RenderProxy(ref b, selfId);
        }

        b.EndDropTarget();
    }

    private float ViewportHeightHint() =>
        TryGetSettledLayoutBox(out LayoutBox vp, ScrollKey) ? vp.Height : 0f;

    private void RenderRow(scoped ref FrameBuilder b, ComponentId selfId, int index, uint kh, float minH, float displacement)
    {
        TItem item = Items![index];
        bool canDrag = RowCanDrag(index);
        bool grabbed = _kbGrabbed && index == _kbIndex;
        uint wrapKey = WrapKey(kh);
        bool focus = b.ShouldShowFocusRing(selfId.Value, wrapKey);
        bool touch = _viewport.InputModality == InputModality.Touch;
        ReorderTrigger trigger = Trigger;
        bool wholeRow = trigger is ReorderTrigger.LongPress or ReorderTrigger.Immediate ||
            (trigger == ReorderTrigger.Auto && touch);
        bool showGrip = trigger is ReorderTrigger.Auto or ReorderTrigger.Handle;
        DragTrigger dragTrigger = wholeRow && trigger != ReorderTrigger.Immediate ? DragTrigger.LongPress : DragTrigger.PointerMove;

        Style wrap = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            MinHeight = Dimension.Px(minH),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            FlexShrink = 0f,
            Background = grabbed ? ColorToken.FromTheme(ThemeColorId.Selection) : ColorToken.FromTheme(ThemeColorId.Surface),
        };
        if (MathF.Abs(displacement) > 0.01f)
        {
            var fx = new VisualEffect(0f, displacement, 1f, 1f, 1f);
            b.AttachVisualEffect(ref wrap, in fx);
        }

        InteractionFlags wrapFlags = Disabled ? InteractionFlags.None : InteractionFlags.Focusable | InteractionFlags.KeyInput;
        uint wrapIdx = b.OpenBox(in wrap, selfId.Value, wrapKey, wrapFlags, Disabled ? ElementNode.NoEventSlot : RowSlotId);
        if (_dragging || _settling || _settlePending)
        {
            float expected = TryGetSettledLayoutBox(out LayoutBox prev, wrapKey) ? prev.Height : 0f;
            b.RegisterLayoutSettleWaiter(selfId, wrapIdx, _vpWidth, expected, wrapKey);
        }

        b.SetAccessibilityRole(wrapIdx, selfId.Value, wrapKey, AccessibilityRole.Group);
        AccessibilityStates rowStates = AccessibilityStates.None;
        if (grabbed)
        {
            rowStates |= AccessibilityStates.Selected;
        }

        if (Disabled)
        {
            rowStates |= AccessibilityStates.Disabled;
        }

        b.SetAccessibilityState(wrapIdx, selfId.Value, wrapKey, rowStates);

        var ctx = new ReorderableItemContext<TItem>(item, index, IsDragging: false, IsGrabbed: grabbed);
        bool gripLeading = HandlePosition == ReorderHandlePosition.Leading;
        if (showGrip && gripLeading)
        {
            RenderGrip(ref b, selfId, index, kh, canDrag && !wholeRow, dragTrigger, touch);
        }

        Style body = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(0f),
            Direction = FlexDirection.Column,
        };
        if (wholeRow && canDrag)
        {
            var token = new ReorderDragToken(selfId.Value, index);
            _ = b.BeginDraggable(in body, in token, dragTrigger, selfId.Value, DragKey(kh), InteractionFlags.None, DragSlotId);
            InvokeTemplate(ref b, in ctx, kh);
            b.EndDraggable();
        }
        else
        {
            _ = b.OpenBox(in body);
            InvokeTemplate(ref b, in ctx, kh);
            b.CloseBox();
        }

        if (showGrip && !gripLeading)
        {
            RenderGrip(ref b, selfId, index, kh, canDrag && !wholeRow, dragTrigger, touch);
        }

        if (focus || grabbed)
        {
            ListFocusRing.Render(ref b);
        }

        b.CloseBox();
    }

    private void InvokeTemplate(scoped ref FrameBuilder b, in ReorderableItemContext<TItem> ctx, uint kh)
    {
        if (ItemTemplate.HasValue)
        {
            ItemTemplate.Invoke(ref b, in ctx, itemKey: kh);
        }
    }

    private void RenderGrip(scoped ref FrameBuilder b, ComponentId selfId, int index, uint kh, bool draggable, DragTrigger dragTrigger, bool touch)
    {
        float hit = touch ? ControlMetrics.MinTouchTargetPt : 28f;
        Style box = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(hit),
            Height = Dimension.Px(hit),
            FlexShrink = 0f,
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
        };
        if (draggable)
        {
            var token = new ReorderDragToken(selfId.Value, index);
            uint gripIdx = b.BeginDraggable(in box, in token, dragTrigger, selfId.Value, DragKey(kh), InteractionFlags.Hoverable, DragSlotId);
            _ = b.TryAttachCursorStyle(gripIdx, CursorStyle.Grab);
        }
        else
        {
            uint handleKey = RaviaKeys.Combine(HandleSalt, kh);
            _ = b.OpenBox(in box, selfId.Value, handleKey);
        }

        // 2×3 dot grip (6 rounded boxes, 3 pt dots with 4 pt gaps).
        Style grid = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            GapRow = GripGapPt,
        };
        _ = b.OpenBox(in grid);
        Style dotRow = global::Ravia.Style.Default with { Direction = FlexDirection.Row, GapColumn = GripGapPt };
        Style dot = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(GripDotPt),
            Height = Dimension.Px(GripDotPt),
            BorderRadius = Corners.All(GripDotPt * 0.5f),
            Background = ColorToken.FromTheme(ThemeColorId.TextSecondary),
        };
        for (int r = 0; r < 3; r++)
        {
            _ = b.OpenBox(in dotRow);
            _ = b.Box(in dot);
            _ = b.Box(in dot);
            b.CloseBox();
        }

        b.CloseBox();
        if (draggable)
        {
            b.EndDraggable();
        }
        else
        {
            b.CloseBox();
        }
    }

    private void RenderPlaceholder(scoped ref FrameBuilder b, ComponentId selfId, int index, uint kh)
    {
        uint wrapKey = WrapKey(kh);
        Style wrap = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(_dragHeight),
            FlexShrink = 0f,
            Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
        };
        _ = b.OpenBox(in wrap, selfId.Value, wrapKey);
        Style fill = global::Ravia.Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
        var token = new ReorderDragToken(selfId.Value, index);
        _ = b.BeginDraggable(in fill, in token, DragTrigger.PointerMove, selfId.Value, DragKey(kh), InteractionFlags.None, DragSlotId);
        b.EndDraggable();
        b.CloseBox();
    }

    private void RenderKeepAlive(scoped ref FrameBuilder b, ComponentId selfId)
    {
        // The source row virtualized out: keep its drag source registered (zero-size, absolutely positioned).
        Style keep = global::Ravia.Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(0f, float.NaN, float.NaN, 0f),
            Width = Dimension.Px(0f),
            Height = Dimension.Px(0f),
        };
        var token = new ReorderDragToken(selfId.Value, _from);
        _ = b.BeginDraggable(in keep, in token, DragTrigger.PointerMove, selfId.Value, DragKey(_dragKeyHash), InteractionFlags.None, DragSlotId);
        b.EndDraggable();
    }

    private void RenderProxy(scoped ref FrameBuilder b, ComponentId selfId)
    {
        if (Items is not { } items || (uint)_from >= (uint)items.Count)
        {
            return;
        }

        float vpH = ViewportHeightHint();
        float translate = _pointerY - _grabOffsetY - _vpTop;
        if (vpH > 1f)
        {
            translate = Math.Clamp(translate, -_dragHeight * 0.5f, vpH - (_dragHeight * 0.5f));
        }

        using InteractionSuppressionScope suppress = b.PushSuppressInteraction();
        Style portal = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            Inset = new Edges(top: _vpTop, right: float.NaN, bottom: float.NaN, left: _vpLeft),
        };

        // GPU-only follow: the whole portal translates (no per-move layout), so the card never overflows its portal box.
        var fx = new VisualEffect(0f, translate, 1f, 1f, 1f);
        b.AttachVisualEffect(ref portal, in fx);
        _ = b.OpenOverlay(
            in portal,
            OverlayPlacement.ViewportPoint,
            offsetPx: 0,
            dismissOnOutsideClick: false,
            trapFocus: false,
            occludesPointer: false,
            componentId: selfId.Value,
            stableKey: ProxyKey);
        Style card = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(MathF.Max(1f, _vpWidth)),
            Height = Dimension.Px(_dragHeight),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            BorderRadius = Corners.All(8f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.Accent),
            ShadowBlur = 16f,
            ShadowOffsetY = 6f,
            ShadowColor = ColorToken.FromTheme(ThemeColorId.Shadow),
        };
        _ = b.OpenBox(in card);
        Style body = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(0f),
            Direction = FlexDirection.Column,
        };
        _ = b.OpenBox(in body);
        var ctx = new ReorderableItemContext<TItem>(items[_from], _from, IsDragging: true, IsGrabbed: false);
        InvokeTemplate(ref b, in ctx, _dragKeyHash);
        b.CloseBox();
        b.CloseBox();
        b.CloseOverlay();
    }
}
