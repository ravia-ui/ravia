namespace Ravia.Controls;

/// <summary>
/// iOS/Material-style swipe-to-reveal row: dragging horizontally reveals leading/trailing
/// <see cref="SwipeAction"/> trays behind a GPU-translated foreground (<c>0</c> relayouts while dragging),
/// snaps open/closed past <see cref="OpenThreshold"/>, and optionally dismisses on a full swipe or fling
/// (<see cref="FullSwipeEdges"/>) with a GPU slide-out followed by a single-row height collapse.
/// </summary>
/// <remarks>
/// <para>Arbitration: registered as an <see cref="IHorizontalPanHandler"/> in <c>OnInitialized</c>, so rows
/// inside a <c>&lt;TabView&gt;</c>/<c>&lt;PagerView&gt;</c> (registered earlier) win the swipe (newest-first
/// registry). A disabled row or a row without actions/dismiss edges declines, letting the parent swipe.
/// Mostly-vertical drags fall through to the enclosing <c>&lt;ScrollView&gt;</c>.</para>
/// <para>Closed rows emit no action nodes. All edges are logical and mirror under RTL. 0 B steady-state GC;
/// springs are sampled only while moving (0% idle CPU).</para>
/// </remarks>
[RaviaStyleTarget("SwipeableRow")]
public sealed class SwipeableRow : RaviaComponent, IHorizontalPanHandler
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.SwipeableRow;

    private const uint RowKey = 0x5357_5257u; // 'SWRW'
    private const uint OffsetSpringKey = 0x5357_4F46u; // 'SWOF'
    private const uint HeightSpringKey = 0x5357_4854u; // 'SWHT'
    private const uint ActionKeyBase = 0x5357_4100u; // 'SWA\0' + (edge << 6) + index
    private const ushort RowSlotId = 1;
    private const ushort ActionSlotId = 2;
    private const ushort ForegroundSlotId = 3;
    private const uint ForegroundKey = 0x5357_4647u; // 'SWFG'
    private const int MaxActionsPerEdge = 32;

    private static readonly RaviaCallbackDelegate s_fireDismissed = static o => ((SwipeableRow)o).FireDismissed();

    private readonly SwipeGestureState _swipe = new();
    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private AccessibilityPreferences _a11y = AccessibilityPreferences.Default;
    private bool _lastIsRtl;
    private SwipeRevealState _reportedReveal;
    private bool _dismissedFired;

    /// <summary>Foreground row content.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <summary>Actions revealed at the logical leading edge (swipe toward the end).</summary>
    [Parameter]
    public IReadOnlyList<SwipeAction>? LeadingActions { get; set; }

    /// <summary>Actions revealed at the logical trailing edge (swipe toward the start).</summary>
    [Parameter]
    public IReadOnlyList<SwipeAction>? TrailingActions { get; set; }

    /// <summary>Zero-GC callback invoked when an action button is activated (the row then closes).</summary>
    [Parameter]
    public RaviaCallback<SwipeActionEvent> OnAction { get; set; }

    /// <summary>Edges whose full swipe (or fling) dismisses the row (default <see cref="SwipeDismissEdges.None"/>).</summary>
    [Parameter]
    public SwipeDismissEdges FullSwipeEdges { get; set; }

    /// <summary>Width of each action button in logical points (default <c>80</c>).</summary>
    [Parameter]
    public float ActionWidth { get; set; } = 80f;

    /// <summary>Fraction of the action tray that must be revealed for a release to snap open (default <c>0.5</c>).</summary>
    [Parameter]
    public float OpenThreshold { get; set; } = 0.5f;

    /// <summary>Fraction of the row width past which a release dismisses on a <see cref="FullSwipeEdges"/> edge (default <c>0.6</c>).</summary>
    [Parameter]
    public float FullSwipeThreshold { get; set; } = 0.6f;

    /// <summary>Release velocity (pt/s) that opens, closes, or dismisses regardless of distance (default <c>800</c>).</summary>
    [Parameter]
    public float FlingVelocity { get; set; } = 800f;

    /// <summary>When <c>true</c> (default), a dismissed row collapses its height before <see cref="OnDismissed"/> fires.</summary>
    [Parameter]
    public bool CollapseOnDismiss { get; set; } = true;

    /// <summary>Zero-GC callback invoked once a dismiss finished (after the collapse when <see cref="CollapseOnDismiss"/>).</summary>
    [Parameter]
    public RaviaCallback<SwipeEdge> OnDismissed { get; set; }

    /// <summary>Currently revealed tray (supports <c>@bind-Revealed</c>).</summary>
    [Parameter]
    public SwipeRevealState Revealed { get; set; }

    /// <summary>Zero-GC callback invoked when the revealed tray changes.</summary>
    [Parameter]
    public RaviaCallback<SwipeRevealState> RevealedChanged { get; set; }

    /// <summary>When <c>true</c>, the row ignores swipes and keys (a parent pager/tab view may swipe instead).</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>Optional accessibility label for the row.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Accessibility label of the tap-to-close foreground while a tray rests open (default "Close actions").</summary>
    [Parameter]
    public string CloseActionsLabel { get; set; } = "Close actions";

    /// <summary>Optional explicit <c>TestId</c> lookup key for <c>Ravia.Testing</c> and E2E drivers.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant selector matched against stylesheet <c>SwipeableRow.variant</c> rules.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class identifier bound from <c>Class="..."</c> by <c>Ravia.Compiler</c>.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips visual defaults and application stylesheet rules while preserving structure, focus, semantics, and local <see cref="Style"/> overrides.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <summary>Current logical offset (positive = leading tray revealed). Exposed for diagnostics.</summary>
    public float CurrentOffset => _swipe.Offset;

    /// <summary>True while a dismiss is sliding out or collapsing (or has completed).</summary>
    public bool IsDismissing => _swipe.IsDismissing;

    /// <summary>Current swipe phase (tests/diagnostics).</summary>
    internal SwipePhase Phase => _swipe.Phase;

    /// <summary>Closes any revealed tray.</summary>
    /// <param name="animated">When <c>true</c> (default), springs closed; otherwise snaps.</param>
    public void Close(bool animated = true)
    {
        _swipe.Close(animated);
        PublishReveal(SwipeRevealState.Closed);
        StateHasChanged();
    }

    /// <inheritdoc />
    protected override void OnInitialized() => RegisterHorizontalPanHandler(this);

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (_swipe.Phase is SwipePhase.Idle or SwipePhase.Settling && Revealed != _reportedReveal)
        {
            _reportedReveal = Revealed;
            float target = Revealed switch
            {
                SwipeRevealState.Leading => LeadingTrayWidth,
                SwipeRevealState.Trailing => -TrailingTrayWidth,
                _ => 0f,
            };
            if (MathF.Abs(target - _swipe.Target) > 0.5f)
            {
                _swipe.Release(
                    Revealed == SwipeRevealState.Leading ? SwipeResolution.OpenLeading :
                    Revealed == SwipeRevealState.Trailing ? SwipeResolution.OpenTrailing : SwipeResolution.Close,
                    0f,
                    LeadingTrayWidth,
                    TrailingTrayWidth);
            }
        }
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        UnregisterHorizontalPanHandler(this);
        base.OnUnmount();
    }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        bool changed = false;
        if (b.TryReadCascadingValue(name: null, out ViewportInfo next) && !_viewport.Equals(next))
        {
            _viewport = next;
            changed = true;
        }

        if (b.TryReadCascadingValue(name: null, out AccessibilityPreferences a11y) &&
            a11y.PrefersReducedMotion != _a11y.PrefersReducedMotion)
        {
            _a11y = a11y;
            changed = true;
        }

        return changed;
    }

    private int LeadingCount => Math.Min(LeadingActions?.Count ?? 0, MaxActionsPerEdge);

    private int TrailingCount => Math.Min(TrailingActions?.Count ?? 0, MaxActionsPerEdge);

    private float SafeActionWidth => float.IsFinite(ActionWidth) && ActionWidth >= 44f ? ActionWidth : 80f;

    private float LeadingTrayWidth => LeadingCount * SafeActionWidth;

    private float TrailingTrayWidth => TrailingCount * SafeActionWidth;

    private bool LeadingDismiss => (FullSwipeEdges & SwipeDismissEdges.Leading) != 0;

    private bool TrailingDismiss => (FullSwipeEdges & SwipeDismissEdges.Trailing) != 0;

    private float LeadingLimit => LeadingDismiss ? float.PositiveInfinity : LeadingTrayWidth;

    private float TrailingLimit => TrailingDismiss ? float.PositiveInfinity : TrailingTrayWidth;

    private bool HasAnySwipe => LeadingCount > 0 || TrailingCount > 0 || FullSwipeEdges != SwipeDismissEdges.None;

    /// <inheritdoc />
    public bool CanBeginHorizontalPan(FrameArena arena, float logicalX, float logicalY) =>
        !Disabled &&
        HasAnySwipe &&
        !_swipe.IsDismissing &&
        Id.IsValid &&
        HitTester.IsPointInsideClippedNode(arena, Id.Value, RowKey, logicalX, logicalY);

    /// <inheritdoc />
    public void OnHorizontalPanUpdate(float deltaX, float velocityX)
    {
        _ = velocityX;
        if (Disabled || !float.IsFinite(deltaX))
        {
            return;
        }

        _swipe.UpdateDrag(deltaX, _lastIsRtl, LeadingLimit, TrailingLimit);
        StateHasChanged();
    }

    /// <inheritdoc />
    public void OnHorizontalPanEnd(float deltaX, float velocityX, bool cancelled)
    {
        if (_swipe.Phase != SwipePhase.Dragging)
        {
            return;
        }

        if (cancelled)
        {
            _swipe.CancelDrag();
            StateHasChanged();
            return;
        }

        float logicalV = SwipeGestureState.ToLogical(float.IsFinite(velocityX) ? velocityX : 0f, _lastIsRtl);
        SwipeResolution r = SwipeGestureState.Resolve(
            _swipe.Offset,
            logicalV,
            _swipe.RowWidth,
            LeadingTrayWidth,
            TrailingTrayWidth,
            OpenThreshold,
            FullSwipeThreshold,
            FlingVelocity,
            LeadingDismiss,
            TrailingDismiss);
        ApplyResolution(r, logicalV);
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        _lastIsRtl = b.IsRtl;
        if (TryGetSettledLayoutBox(out LayoutBox settled, RowKey) && settled.Width > 1f)
        {
            _swipe.RowWidth = settled.Width;
            if (_swipe.Phase is not (SwipePhase.Collapsing or SwipePhase.Dismissed) && settled.Height > 0.5f)
            {
                _swipe.RowHeight = settled.Height;
            }
        }

        _swipe.Step(ref b, selfId, OffsetSpringKey, HeightSpringKey, CollapseOnDismiss, _a11y.PrefersReducedMotion, out bool dismissCompleted);
        if (dismissCompleted && !_dismissedFired)
        {
            _dismissedFired = true;
            b.EnqueuePostPruneCallback(new RaviaCallback(this, s_fireDismissed));
        }

        float collapseH = _swipe.CollapseHeight;
        bool collapsing = float.IsFinite(collapseH);
        InteractionState rowInteraction = Disabled || _swipe.IsDismissing ? default : b.GetInteraction(RowKey);
        bool focused = rowInteraction.ShowFocusRing;
        StyleConditionFlags conditions = StyleConditionFlagsHelper.FromInteraction(in rowInteraction, Disabled) & ~StyleConditionFlags.Active;
        Style structuralRow = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
            Overflow = OverflowMode.Clip,
            OverflowY = OverflowAxis.Clip,
            Height = collapsing ? Dimension.Px(collapseH) : Dimension.Auto,
            FlexShrink = 0f,
        };
        StyleOverride localStyle = Style;
        Style rowStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralRow,
            StyleOverride.None,
            in localStyle,
            StyleVariant,
            PublicClass,
            Unstyled,
            conditions,
            suppressGlobalRules: false,
            attachVisualEffect: true,
            out StyleOverride resolved);
        if (collapsing)
        {
            rowStyle.Height = Dimension.Px(collapseH);
            rowStyle.MinHeight = Dimension.Px(0f);
            rowStyle.Padding = new Edges(0f, rowStyle.Padding.Right, 0f, rowStyle.Padding.Left);
            rowStyle.BorderWidth = 0f;
        }

        InteractionFlags rowFlags = Disabled || _swipe.IsDismissing
            ? InteractionFlags.None
            : InteractionFlags.Focusable | InteractionFlags.KeyInput | InteractionFlags.Hoverable;
        uint rowIdx = b.OpenBox(in rowStyle, selfId.Value, RowKey, rowFlags, rowFlags == InteractionFlags.None ? ElementNode.NoEventSlot : RowSlotId);
        ControlRootStyleHelper.ApplyChannels(ref b, rowIdx, in resolved, clearPerSideBorders: collapsing);
        if (_swipe.Phase != SwipePhase.Dismissed)
        {
            b.RegisterLayoutSettleWaiter(selfId, rowIdx, _swipe.RowWidth, collapsing ? collapseH : _swipe.RowHeight, RowKey);
        }

        b.SetTestId(rowIdx, selfId.Value, RowKey, TestId);
        b.SetAccessibilityRole(rowIdx, selfId.Value, RowKey, AccessibilityRole.Group);
        if (!string.IsNullOrEmpty(AriaLabel))
        {
            b.SetAccessibilityLabel(rowIdx, selfId.Value, RowKey, AriaLabel);
        }

        if (_swipe.Phase == SwipePhase.Dismissed && CollapseOnDismiss)
        {
            b.CloseBox();
            return;
        }

        float offset = _swipe.Offset;
        if (_swipe.IsRevealedOrMoving && !_swipe.IsDismissing)
        {
            RenderActionLayer(ref b, selfId, offset);
        }

        Style fgStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
            FlexShrink = 0f,
        };
        if (MathF.Abs(offset) > 0.01f)
        {
            var fx = new VisualEffect(SwipeGestureState.ToPhysical(offset, _lastIsRtl), 0f, 1f, 1f, 1f);
            b.AttachVisualEffect(ref fgStyle, in fx);
        }

        if (MathF.Abs(offset) > 0.5f || _swipe.Phase == SwipePhase.Dragging)
        {
            // Revealed/moving foreground must not steal taps meant to close: children are suppressed and, once the
            // tray rests open, tapping the foreground closes it.
            if (_swipe.Phase == SwipePhase.Dragging)
            {
                _ = b.OpenBox(in fgStyle);
            }
            else
            {
                uint fgIdx = b.OpenBox(in fgStyle, selfId.Value, ForegroundKey, InteractionFlags.Clickable, ForegroundSlotId);
                b.SetAccessibilityRole(fgIdx, selfId.Value, ForegroundKey, AccessibilityRole.Button);
                b.SetAccessibilityLabel(fgIdx, selfId.Value, ForegroundKey, string.IsNullOrEmpty(CloseActionsLabel) ? "Close actions" : CloseActionsLabel);
            }

            using (b.PushSuppressInteraction())
            {
                if (ChildContent.HasValue)
                {
                    ChildContent.Invoke(ref b);
                }
            }

            b.CloseBox();
        }
        else
        {
            _ = b.OpenBox(in fgStyle);
            if (ChildContent.HasValue)
            {
                ChildContent.Invoke(ref b);
            }

            b.CloseBox();
        }

        if (focused)
        {
            ListFocusRing.Render(ref b);
        }

        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (Disabled || _swipe.IsDismissing)
        {
            return;
        }

        if (slotId == ActionSlotId && e.Kind == UiEventKind.Click)
        {
            uint raw = e.StableKey - ActionKeyBase;
            SwipeEdge edge = (raw >> 6) == 0 ? SwipeEdge.Leading : SwipeEdge.Trailing;
            int index = (int)(raw & 0x3Fu);
            IReadOnlyList<SwipeAction>? list = edge == SwipeEdge.Leading ? LeadingActions : TrailingActions;
            if (list is not null && (uint)index < (uint)list.Count)
            {
                OnAction.Invoke(new SwipeActionEvent(list[index].Id, edge));
            }

            _swipe.Close(animated: !_a11y.PrefersReducedMotion);
            PublishReveal(SwipeRevealState.Closed);
            StateHasChanged();
            return;
        }

        if (slotId == ForegroundSlotId && e.Kind == UiEventKind.Click)
        {
            Close(animated: !_a11y.PrefersReducedMotion);
            return;
        }

        if (slotId == RowSlotId && e.Kind == UiEventKind.KeyDown)
        {
            HandleKey((KeyCode)e.KeyCode, e.ModifierFlags);
        }
    }

    private void HandleKey(KeyCode key, KeyModifiers mods)
    {
        bool alt = (mods & KeyModifiers.Alt) != 0;
        if (alt && (key == KeyCode.Right || key == KeyCode.Left))
        {
            bool towardEnd = _lastIsRtl ? key == KeyCode.Left : key == KeyCode.Right;
            SwipeRevealState current = CurrentReveal();
            if (towardEnd)
            {
                // Dragging toward the logical end reveals the leading tray (or closes an open trailing tray).
                ApplyResolution(
                    current == SwipeRevealState.Trailing || LeadingCount == 0 ? SwipeResolution.Close : SwipeResolution.OpenLeading,
                    0f);
            }
            else
            {
                ApplyResolution(
                    current == SwipeRevealState.Leading || TrailingCount == 0 ? SwipeResolution.Close : SwipeResolution.OpenTrailing,
                    0f);
            }

            return;
        }

        if (key == KeyCode.Escape && CurrentReveal() != SwipeRevealState.Closed)
        {
            ApplyResolution(SwipeResolution.Close, 0f);
            return;
        }

        if (key == KeyCode.Delete && FullSwipeEdges != SwipeDismissEdges.None)
        {
            ApplyResolution(TrailingDismiss ? SwipeResolution.DismissTrailing : SwipeResolution.DismissLeading, 0f);
        }
    }

    private SwipeRevealState CurrentReveal()
    {
        float t = _swipe.Target;
        return t > 0.5f ? SwipeRevealState.Leading : t < -0.5f ? SwipeRevealState.Trailing : SwipeRevealState.Closed;
    }

    private void ApplyResolution(SwipeResolution r, float logicalVelocity)
    {
        _swipe.Release(r, logicalVelocity, LeadingTrayWidth, TrailingTrayWidth);
        PublishReveal(r switch
        {
            SwipeResolution.OpenLeading => SwipeRevealState.Leading,
            SwipeResolution.OpenTrailing => SwipeRevealState.Trailing,
            _ => SwipeRevealState.Closed,
        });
        StateHasChanged();
    }

    private void PublishReveal(SwipeRevealState state)
    {
        if (state == _reportedReveal)
        {
            return;
        }

        _reportedReveal = state;
        Revealed = state;
        RevealedChanged.Invoke(state);
    }

    private void FireDismissed()
    {
        if (!IsUnmounted)
        {
            OnDismissed.Invoke(_swipe.DismissEdge);
        }
    }

    private void RenderActionLayer(scoped ref FrameBuilder b, ComponentId selfId, float offset)
    {
        Style layer = global::Ravia.Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(0f, 0f, 0f, 0f),
            Direction = FlexDirection.Row,
            JustifyContent = JustifyContent.SpaceBetween,
            AlignItems = AlignItems.Stretch,
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
        };
        _ = b.OpenBox(in layer);

        // Flex Row mirrors under RTL, so the leading tray (first child) sits at the logical start.
        Style trayStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Stretch,
            FlexShrink = 0f,
        };
        _ = b.OpenBox(in trayStyle);
        if (offset > 0.01f)
        {
            RenderTray(ref b, selfId, LeadingActions, LeadingCount, edgeBit: 0u);
        }

        b.CloseBox();

        _ = b.OpenBox(in trayStyle);
        if (offset < -0.01f)
        {
            RenderTray(ref b, selfId, TrailingActions, TrailingCount, edgeBit: 1u);
        }

        b.CloseBox();
        b.CloseBox();
    }

    private void RenderTray(scoped ref FrameBuilder b, ComponentId selfId, IReadOnlyList<SwipeAction>? actions, int count, uint edgeBit)
    {
        if (actions is null)
        {
            return;
        }

        float w = SafeActionWidth;
        for (int i = 0; i < count; i++)
        {
            SwipeAction action = actions[i];
            uint key = ActionKeyBase + (edgeBit << 6) + (uint)i;
            ResolveToneColors(action.Tone, out ColorToken bg, out ColorToken fg);
            bool focused = b.ShouldShowFocusRing(selfId.Value, key);
            Style btn = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(w),
                MinHeight = Dimension.Px(ControlMetrics.ResolveMinHeight(_viewport.InputModality, 36f, ControlMetrics.MinTouchTargetPt)),
                Direction = FlexDirection.Column,
                JustifyContent = JustifyContent.Center,
                AlignItems = AlignItems.Center,
                GapRow = 2f,
                Background = bg,
                BorderWidth = focused ? 2f : 0f,
                BorderColor = focused ? ColorToken.FromTheme(ThemeColorId.FocusRing) : ColorToken.Transparent,
                Flags = StyleFlags.RoleButton,
            };
            uint idx = b.OpenBox(
                in btn,
                selfId.Value,
                key,
                InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple,
                ActionSlotId);
            b.SetAccessibilityLabel(idx, selfId.Value, key, action.Label);
            if (action.Icon != RaviaIcon.None)
            {
                Style icon = global::Ravia.Style.Default with
                {
                    Width = Dimension.Px(16f),
                    Height = Dimension.Px(16f),
                    TextColor = fg,
                };
                _ = b.Icon(in icon, action.Icon);
            }

            Style label = global::Ravia.Style.Default with
            {
                FontSize = 12f,
                FontWeight = 600,
                TextColor = fg,
                Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
            };
            _ = b.Text(in label, $"{action.Label}");
            b.CloseBox();
        }
    }

    internal static void ResolveToneColors(SwipeActionTone tone, out ColorToken background, out ColorToken foreground)
    {
        switch (tone)
        {
            case SwipeActionTone.Destructive:
                background = ColorToken.FromHexRgba(0xB91C1CFFu);
                foreground = ColorToken.FromHexRgba(0xFFFFFFFFu);
                break;
            case SwipeActionTone.Primary:
                background = ColorToken.FromHexRgba(0x1D4ED8FFu);
                foreground = ColorToken.FromHexRgba(0xFFFFFFFFu);
                break;
            default:
                background = ColorToken.FromTheme(ThemeColorId.BadgeBackground);
                foreground = ColorToken.FromTheme(ThemeColorId.BadgeText);
                break;
        }
    }
}
