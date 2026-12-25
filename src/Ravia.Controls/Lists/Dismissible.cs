namespace Ravia.Controls;

/// <summary>
/// Flutter-style swipe-to-dismiss wrapper: dragging the child horizontally in an allowed
/// <see cref="Direction"/> reveals <see cref="Background"/> (or <see cref="SecondaryBackground"/>), and releasing
/// past <see cref="DismissThreshold"/> of the width (or flinging faster than <see cref="FlingVelocity"/>) slides
/// the child out on the GPU, optionally collapses its height, and raises <see cref="OnDismissed"/>.
/// </summary>
/// <remarks>
/// <see cref="ConfirmDismiss"/> can veto a dismiss synchronously (the child springs back). Directions are logical
/// and mirror under RTL. Arbitration matches <see cref="SwipeableRow"/> (innermost handler wins). Keyboard / assistive
/// technology: the wrapper is focusable and <c>Delete</c> / <c>Backspace</c> dismisses toward the allowed edge
/// (end-to-start preferred), honoring <see cref="ConfirmDismiss"/>. 0 B steady-state GC.
/// </remarks>
[RaviaStyleTarget("Dismissible")]
public sealed class Dismissible : RaviaComponent, IHorizontalPanHandler
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.Dismissible;

    private const uint RowKey = 0x4453_5257u; // 'DSRW'
    private const uint OffsetSpringKey = 0x4453_4F46u; // 'DSOF'
    private const uint HeightSpringKey = 0x4453_4854u; // 'DSHT'
    private const ushort RowSlotId = 1;
    private const string DefaultAriaLabel = "Dismissible item";

    private static readonly RaviaCallbackDelegate s_fireDismissed = static o => ((Dismissible)o).FireDismissed();

    private readonly SwipeGestureState _swipe = new();
    private AccessibilityPreferences _a11y = AccessibilityPreferences.Default;
    private bool _lastIsRtl;
    private bool _dismissedFired;
    private bool _keyboardFocused;

    /// <summary>Content that is swiped away.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <summary>Background revealed behind the child while swiping (start-to-end, or both directions when <see cref="SecondaryBackground"/> is unset).</summary>
    [Parameter]
    public RenderFragment Background { get; set; }

    /// <summary>Optional background revealed while swiping end-to-start.</summary>
    [Parameter]
    public RenderFragment SecondaryBackground { get; set; }

    /// <summary>Allowed swipe directions (default <see cref="DismissDirection.EndToStart"/>).</summary>
    [Parameter]
    public DismissDirection Direction { get; set; } = DismissDirection.EndToStart;

    /// <summary>Fraction of the width past which a release dismisses (default <c>0.4</c>).</summary>
    [Parameter]
    public float DismissThreshold { get; set; } = 0.4f;

    /// <summary>Release velocity (pt/s) that dismisses regardless of distance (default <c>700</c>).</summary>
    [Parameter]
    public float FlingVelocity { get; set; } = 700f;

    /// <summary>Optional synchronous veto: return <c>false</c> to spring the child back instead of dismissing.</summary>
    [Parameter]
    public Func<SwipeEdge, bool>? ConfirmDismiss { get; set; }

    /// <summary>When <c>true</c> (default), the height collapses after the slide-out before <see cref="OnDismissed"/> fires.</summary>
    [Parameter]
    public bool CollapseOnDismiss { get; set; } = true;

    /// <summary>
    /// Zero-GC callback invoked once dismissed. The edge is the side that was revealed
    /// (<see cref="SwipeEdge.Leading"/> for start-to-end, <see cref="SwipeEdge.Trailing"/> for end-to-start).
    /// </summary>
    [Parameter]
    public RaviaCallback<SwipeEdge> OnDismissed { get; set; }

    /// <summary>
    /// Accessibility label for the dismissible item (announce the dismiss action, e.g. "Message, press Delete to remove");
    /// defaults to "Dismissible item".
    /// </summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key for <c>Ravia.Testing</c> and E2E drivers.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant selector matched against stylesheet <c>Dismissible.variant</c> rules.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class identifier bound from <c>Class="..."</c> by <c>Ravia.Compiler</c>.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips visual defaults and application stylesheet rules while preserving structure, focus, semantics, and local <see cref="Style"/> overrides.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <summary>Current logical offset (positive = start-to-end). Exposed for diagnostics.</summary>
    public float CurrentOffset => _swipe.Offset;

    /// <summary>True while a dismiss is sliding out or collapsing (or has completed).</summary>
    public bool IsDismissing => _swipe.IsDismissing;

    private bool AllowsStartToEnd => (Direction & DismissDirection.StartToEnd) != 0;

    private bool AllowsEndToStart => (Direction & DismissDirection.EndToStart) != 0;

    /// <inheritdoc />
    protected override void OnInitialized() => RegisterHorizontalPanHandler(this);

    /// <inheritdoc />
    public override void OnUnmount()
    {
        UnregisterHorizontalPanHandler(this);
        base.OnUnmount();
    }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        if (b.TryReadCascadingValue(name: null, out AccessibilityPreferences a11y) &&
            a11y.PrefersReducedMotion != _a11y.PrefersReducedMotion)
        {
            _a11y = a11y;
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public bool CanBeginHorizontalPan(FrameArena arena, float logicalX, float logicalY) =>
        (AllowsStartToEnd || AllowsEndToStart) &&
        !_swipe.IsDismissing &&
        Id.IsValid &&
        HitTester.IsPointInsideClippedNode(arena, Id.Value, RowKey, logicalX, logicalY);

    /// <inheritdoc />
    public void OnHorizontalPanUpdate(float deltaX, float velocityX)
    {
        _ = velocityX;
        if (!float.IsFinite(deltaX))
        {
            return;
        }

        _swipe.UpdateDrag(
            deltaX,
            _lastIsRtl,
            AllowsStartToEnd ? float.PositiveInfinity : 0f,
            AllowsEndToStart ? float.PositiveInfinity : 0f);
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
            leadingTray: 0f,
            trailingTray: 0f,
            openThreshold: 1f,
            fullSwipeThreshold: DismissThreshold,
            flingVelocity: FlingVelocity,
            leadingDismiss: AllowsStartToEnd,
            trailingDismiss: AllowsEndToStart);

        ReleaseConfirmed(r, logicalV);
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId != RowSlotId || e.Kind != UiEventKind.KeyDown || _swipe.IsDismissing || _swipe.Phase == SwipePhase.Dragging)
        {
            return;
        }

        // Only an unmodified Delete while keyboard focus (focus-visible) rests on the row: a click on non-clickable
        // content focuses the row too, and a stray Backspace / chord there must not destroy the item.
        if ((KeyCode)e.KeyCode == KeyCode.Delete &&
            e.ModifierFlags == KeyModifiers.None &&
            _keyboardFocused &&
            (AllowsEndToStart || AllowsStartToEnd))
        {
            ReleaseConfirmed(AllowsEndToStart ? SwipeResolution.DismissTrailing : SwipeResolution.DismissLeading, 0f);
        }
    }

    private void ReleaseConfirmed(SwipeResolution r, float logicalV)
    {
        if (r is SwipeResolution.DismissLeading or SwipeResolution.DismissTrailing &&
            ConfirmDismiss is { } confirm &&
            !confirm(r == SwipeResolution.DismissLeading ? SwipeEdge.Leading : SwipeEdge.Trailing))
        {
            r = SwipeResolution.Close;
        }

        _swipe.Release(r, logicalV, 0f, 0f);
        StateHasChanged();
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
        bool interactive = !_swipe.IsDismissing && (AllowsStartToEnd || AllowsEndToStart);
        InteractionState rowInteraction = interactive ? b.GetInteraction(RowKey) : default;
        StyleConditionFlags conditions = StyleConditionFlagsHelper.FromInteraction(in rowInteraction) & ~StyleConditionFlags.Active;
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

        uint rowIdx = b.OpenBox(
            in rowStyle,
            selfId.Value,
            RowKey,
            interactive ? InteractionFlags.Focusable | InteractionFlags.KeyInput | InteractionFlags.Hoverable : InteractionFlags.None,
            interactive ? RowSlotId : ElementNode.NoEventSlot);
        ControlRootStyleHelper.ApplyChannels(ref b, rowIdx, in resolved, clearPerSideBorders: collapsing);
        if (_swipe.Phase != SwipePhase.Dismissed)
        {
            b.RegisterLayoutSettleWaiter(selfId, rowIdx, _swipe.RowWidth, collapsing ? collapseH : _swipe.RowHeight, RowKey);
        }

        _keyboardFocused = interactive && b.Interaction.IsKeyboardFocus && b.IsFocused(selfId.Value, RowKey);
        b.SetTestId(rowIdx, selfId.Value, RowKey, TestId);
        b.SetAccessibilityRole(rowIdx, selfId.Value, RowKey, AccessibilityRole.Group);
        b.SetAccessibilityLabel(rowIdx, selfId.Value, RowKey, string.IsNullOrEmpty(AriaLabel) ? DefaultAriaLabel : AriaLabel);

        if (_swipe.Phase == SwipePhase.Dismissed && CollapseOnDismiss)
        {
            b.CloseBox();
            return;
        }

        float offset = _swipe.Offset;
        if (MathF.Abs(offset) > 0.01f && (_swipe.Phase != SwipePhase.Dismissed))
        {
            RenderFragment bg = offset < 0f && SecondaryBackground.HasValue ? SecondaryBackground : Background;
            if (bg.HasValue)
            {
                Style bgStyle = global::Ravia.Style.Default with
                {
                    Position = PositionMode.Absolute,
                    Inset = new Edges(0f, 0f, 0f, 0f),
                    Direction = FlexDirection.Column,
                };
                using InteractionSuppressionScope suppress = b.PushSuppressInteraction();
                _ = b.OpenBox(in bgStyle);
                bg.Invoke(ref b);
                b.CloseBox();
            }
        }

        Style fgStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
            FlexShrink = 0f,
        };
        if (MathF.Abs(offset) > 0.01f)
        {
            var fx = new VisualEffect(SwipeGestureState.ToPhysical(offset, _lastIsRtl), 0f, 1f, 1f, 1f);
            b.AttachVisualEffect(ref fgStyle, in fx);
        }

        _ = b.OpenBox(in fgStyle);
        if (ChildContent.HasValue)
        {
            ChildContent.Invoke(ref b);
        }

        b.CloseBox();
        if (interactive && b.ShouldShowFocusRing(selfId.Value, RowKey))
        {
            ListFocusRing.Render(ref b);
        }

        b.CloseBox();
    }

    private void FireDismissed()
    {
        if (!IsUnmounted)
        {
            OnDismissed.Invoke(_swipe.DismissEdge);
        }
    }
}
