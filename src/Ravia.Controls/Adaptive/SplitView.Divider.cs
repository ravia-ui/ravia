using System.Globalization;

namespace Ravia.Controls;

/// <summary>
/// Axis-generic two-pane rendering and the user-draggable <see cref="Resizable"/> divider of <see cref="SplitView"/>:
/// pointer/touch drag with clamping and collapse, double-click/double-tap reset, arrow/Home/End/Enter keys,
/// <see cref="AccessibilityRole.Slider"/> semantics and <see cref="CursorStyle.ResizeEw"/>/<see cref="CursorStyle.ResizeNs"/>
/// cursors (0 B steady-state GC; pane resizes relayout on every move by design).
/// </summary>
public sealed partial class SplitView
{
    private const uint DividerKey = 0x5350_4456u; // 'SPDV'
    private const ushort DividerSlotId = 1;
    private const float KeyStepPt = 16f;
    private const float KeyLargeStepPt = 64f;
    private const float PointerGutterPt = 8f;

    private bool _dividerDragging;
    private bool _dividerMoved;
    private float _dragStartPointer;
    private float _dragStartExtent;
    private float _liveExtent = float.NaN;
    private float _initialExtent = float.NaN;
    private bool _lastIsRtlDivider;

    /// <summary>True while the user is dragging the resizable divider.</summary>
    public bool IsResizing => _dividerDragging && _dividerMoved;

    /// <summary>Currently rendered master main-axis extent (logical points) on two-pane resizable layouts.</summary>
    public float CurrentMasterExtent { get; private set; }

    private bool IsVertical => Orientation == SplitOrientation.Vertical;

    private float SafeMin => float.IsFinite(MinMasterWidth) && MinMasterWidth >= 0f ? MinMasterWidth : 200f;

    private float SafeMinDetail => float.IsFinite(MinDetailWidth) && MinDetailWidth >= 0f ? MinDetailWidth : 280f;

    private float HostMainExtent
    {
        get
        {
            if (IsVertical)
            {
                return _hasSettledBox && _cachedHeight > 1f ? _cachedHeight : _lastViewportHeight;
            }

            return _hasSettledBox && _cachedWidth > 1f ? _cachedWidth : _lastViewportWidth;
        }
    }

    private float GutterExtent =>
        Resizable ? ControlMetrics.ResolveMinHeight(_viewport.InputModality, PointerGutterPt, ControlMetrics.MinTouchTargetPt) : 1f;

    /// <summary>Upper clamp: <c>min(MaxMasterWidth, host − gutter − MinDetailWidth)</c>, never below the minimum.</summary>
    internal float ResolveMaxExtent()
    {
        float min = SafeMin;
        float max = float.IsFinite(MaxMasterWidth) && MaxMasterWidth > 0f ? MaxMasterWidth : float.PositiveInfinity;
        float hostLimit = HostMainExtent - GutterExtent - SafeMinDetail;
        max = MathF.Min(max, hostLimit);
        return max < min ? min : max;
    }

    /// <summary>Clamps a requested master extent to <c>[MinMasterWidth, ResolveMaxExtent()]</c>.</summary>
    internal float ClampExtent(float requested)
    {
        float min = SafeMin;
        float value = float.IsFinite(requested) ? requested : min;
        return Math.Clamp(value, min, ResolveMaxExtent());
    }

    private bool IsCollapsedNow => Resizable && Collapsible && IsMasterCollapsed;

    private void RenderAxisTwoPane(scoped ref FrameBuilder b, ComponentId selfId)
    {
        _lastIsRtlDivider = b.IsRtl;
        if (float.IsNaN(_initialExtent))
        {
            _initialExtent = float.IsFinite(MasterWidth) && MasterWidth > 0f ? MasterWidth : 320f;
        }

        float extent;
        if (_dividerDragging && _dividerMoved && float.IsFinite(_liveExtent))
        {
            extent = Math.Clamp(_liveExtent, Collapsible ? 0f : SafeMin, ResolveMaxExtent());
        }
        else if (IsCollapsedNow)
        {
            extent = 0f;
        }
        else
        {
            extent = ClampExtent(MasterWidth);
        }

        CurrentMasterExtent = extent;
        bool vertical = IsVertical;
        bool masterHidden = extent <= 0.5f;

        Style masterStyle = global::Ravia.Style.Default with
        {
            Width = vertical ? Dimension.Percent(100f) : Dimension.Px(extent),
            Height = vertical ? Dimension.Px(extent) : Dimension.Percent(100f),
            FlexShrink = 0f,
            Direction = FlexDirection.Column,
            MinHeight = Dimension.Px(0f),
            MinWidth = Dimension.Px(0f),
            Overflow = OverflowMode.Clip,
            OverflowY = OverflowAxis.Clip,
            Flags = masterHidden ? StyleFlags.DisplayNone : StyleFlags.None,
        };
        _ = b.OpenBox(in masterStyle);
        if (Master.HasValue)
        {
            Master.Invoke(ref b);
        }

        b.CloseBox();

        if (Resizable)
        {
            RenderDivider(ref b, selfId, extent, vertical);
        }
        else
        {
            Style hairline = global::Ravia.Style.Default with
            {
                Width = vertical ? Dimension.Percent(100f) : Dimension.Px(1f),
                Height = vertical ? Dimension.Px(1f) : Dimension.Percent(100f),
                FlexShrink = 0f,
                Background = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            };
            _ = b.Box(in hairline);
        }

        Style detailStyle = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(0f),
            MinHeight = Dimension.Px(0f),
            Width = vertical ? Dimension.Percent(100f) : Dimension.Auto,
            Height = vertical ? Dimension.Auto : Dimension.Percent(100f),
            Direction = FlexDirection.Column,
        };
        _ = b.OpenBox(in detailStyle);
        if (HasDetail && Detail.HasValue)
        {
            Detail.Invoke(ref b);
        }
        else if (EmptyDetail.HasValue)
        {
            EmptyDetail.Invoke(ref b);
        }

        b.CloseBox();
    }

    private void RenderDivider(scoped ref FrameBuilder b, ComponentId selfId, float extent, bool vertical)
    {
        float gutter = GutterExtent;
        bool resizable = Resizable;
        bool hovered = resizable && b.IsHovered(selfId.Value, DividerKey);
        bool focusRing = resizable && b.ShouldShowFocusRing(selfId.Value, DividerKey);
        bool active = (resizable && _dividerDragging) || hovered || focusRing;

        Style gutterStyle = global::Ravia.Style.Default with
        {
            Width = vertical ? Dimension.Percent(100f) : Dimension.Px(gutter),
            Height = vertical ? Dimension.Px(gutter) : Dimension.Percent(100f),
            FlexShrink = 0f,
            Direction = vertical ? FlexDirection.Column : FlexDirection.Row,
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Stretch,
            BorderWidth = focusRing ? 2f : 0f,
            BorderColor = focusRing ? ColorToken.FromTheme(ThemeColorId.FocusRing) : ColorToken.Transparent,
        };
        const InteractionFlags DividerFlags =
            InteractionFlags.PointerCapture |
            InteractionFlags.PointerMove |
            InteractionFlags.Hoverable |
            InteractionFlags.Focusable |
            InteractionFlags.KeyInput;
        uint idx = b.OpenBox(
            in gutterStyle,
            selfId.Value,
            DividerKey,
            resizable ? DividerFlags : InteractionFlags.None,
            resizable ? DividerSlotId : ElementNode.NoEventSlot);
        if (resizable)
        {
            _ = b.TryAttachCursorStyle(idx, vertical ? CursorStyle.ResizeNs : CursorStyle.ResizeEw);
            b.RegisterGestureTarget(selfId.Value, DividerKey, idx, DividerSlotId, GestureCapabilities.DoubleTap);
        }

        b.SetAccessibilityRole(idx, selfId.Value, DividerKey, AccessibilityRole.Slider);
        b.SetAccessibilityLabel(idx, selfId.Value, DividerKey, vertical ? "Resize top pane" : "Resize side pane");
        b.SetAccessibilityState(idx, selfId.Value, DividerKey, resizable ? AccessibilityStates.None : AccessibilityStates.Disabled);

        float host = HostMainExtent;
        int percent = host > 1f ? (int)MathF.Round(Math.Clamp(extent / host, 0f, 1f) * 100f) : 0;
        Span<byte> valueBuf = stackalloc byte[8];
        int len = percent.TryFormat(valueBuf, out int written, default, CultureInfo.InvariantCulture) ? written : 0;
        valueBuf[len++] = (byte)'%';
        b.SetAccessibilityValue(idx, selfId.Value, DividerKey, valueBuf[..len]);

        float line = active ? 2f : 1f;
        Style hairline = global::Ravia.Style.Default with
        {
            Width = vertical ? Dimension.Percent(100f) : Dimension.Px(line),
            Height = vertical ? Dimension.Px(line) : Dimension.Percent(100f),
            FlexShrink = 0f,
            Background = ColorToken.FromTheme(active ? ThemeColorId.Accent : ThemeColorId.BorderSubtle),
        };
        _ = b.Box(in hairline);
        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId != DividerSlotId || !Resizable)
        {
            return;
        }

        bool vertical = IsVertical;
        float pointerMain = vertical ? e.PointerY : e.PointerX;
        switch (e.Kind)
        {
            case UiEventKind.PointerDown:
                _dividerDragging = true;
                _dividerMoved = false;
                _dragStartPointer = pointerMain;
                _dragStartExtent = CurrentMasterExtent;
                _liveExtent = CurrentMasterExtent;
                StateHasChanged();
                break;

            case UiEventKind.PointerMove:
                if (_dividerDragging && float.IsFinite(pointerMain))
                {
                    float delta = pointerMain - _dragStartPointer;
                    if (!vertical && _lastIsRtlDivider)
                    {
                        delta = -delta;
                    }

                    if (!_dividerMoved && MathF.Abs(delta) < 1f)
                    {
                        return;
                    }

                    _dividerMoved = true;
                    _liveExtent = Math.Clamp(_dragStartExtent + delta, 0f, ResolveMaxExtent());
                    float published = ClampExtent(_liveExtent);
                    if (MathF.Abs(published - MasterWidth) > 0.01f && !(Collapsible && _liveExtent < SafeMin))
                    {
                        MasterWidth = published;
                        MasterWidthChanged.Invoke(published);
                    }

                    StateHasChanged();
                }

                break;

            case UiEventKind.PointerUp:
                if (_dividerDragging)
                {
                    FinishDrag(cancelled: false);
                }

                break;

            case UiEventKind.PointerCancel:
            case UiEventKind.Blur:
                if (_dividerDragging)
                {
                    FinishDrag(cancelled: true);
                }

                break;

            case UiEventKind.DoubleTap:
                ResetToInitial();
                break;

            case UiEventKind.KeyDown:
                HandleDividerKey((KeyCode)e.KeyCode, e.ModifierFlags);
                break;
        }
    }

    private void FinishDrag(bool cancelled)
    {
        bool moved = _dividerMoved;
        float live = _liveExtent;
        _dividerDragging = false;
        _dividerMoved = false;
        _liveExtent = float.NaN;
        StateHasChanged();
        if (!moved || cancelled)
        {
            return;
        }

        if (Collapsible && live < SafeMin * 0.5f)
        {
            SetCollapsed(true);
            return;
        }

        if (IsMasterCollapsed)
        {
            SetCollapsed(false);
        }

        float final = ClampExtent(live);
        if (MathF.Abs(final - MasterWidth) > 0.01f)
        {
            MasterWidth = final;
            MasterWidthChanged.Invoke(final);
        }

        OnResizeEnd.Invoke(final);
    }

    private void ResetToInitial()
    {
        float target = ClampExtent(float.IsFinite(_initialExtent) ? _initialExtent : 320f);
        if (IsMasterCollapsed)
        {
            SetCollapsed(false);
        }

        CommitStep(target);
    }

    private void HandleDividerKey(KeyCode key, KeyModifiers mods)
    {
        float step = (mods & KeyModifiers.Shift) != 0 ? KeyLargeStepPt : KeyStepPt;
        bool vertical = IsVertical;
        float current = IsCollapsedNow ? 0f : ClampExtent(MasterWidth);
        float next;
        if (vertical ? key == KeyCode.Down : key == (_lastIsRtlDivider ? KeyCode.Left : KeyCode.Right))
        {
            next = current + step;
        }
        else if (vertical ? key == KeyCode.Up : key == (_lastIsRtlDivider ? KeyCode.Right : KeyCode.Left))
        {
            next = current - step;
        }
        else if (key == KeyCode.Home)
        {
            next = SafeMin;
        }
        else if (key == KeyCode.End)
        {
            next = ResolveMaxExtent();
        }
        else if (key == KeyCode.Enter && Collapsible)
        {
            SetCollapsed(!IsMasterCollapsed);
            StateHasChanged();
            return;
        }
        else
        {
            return;
        }

        if (IsMasterCollapsed)
        {
            SetCollapsed(false);
        }

        CommitStep(ClampExtent(next));
    }

    private void CommitStep(float value)
    {
        if (MathF.Abs(value - MasterWidth) > 0.01f)
        {
            MasterWidth = value;
            MasterWidthChanged.Invoke(value);
        }

        OnResizeEnd.Invoke(value);
        StateHasChanged();
    }

    private void SetCollapsed(bool collapsed)
    {
        if (IsMasterCollapsed == collapsed)
        {
            return;
        }

        IsMasterCollapsed = collapsed;
        IsMasterCollapsedChanged.Invoke(collapsed);
    }
}
