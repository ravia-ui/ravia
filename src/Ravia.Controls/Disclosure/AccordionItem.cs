namespace Ravia.Controls;

/// <summary>
/// Disclosure section hosted inside an <see cref="Accordion"/> (or standalone), lifecycle-registered
/// with <see cref="AccordionCoordinator"/> across memoized frames and unregistered in
/// <see cref="OnUnmount"/> (0 B steady-state GC).
/// </summary>
[RaviaStyleTarget("AccordionItem")]
public sealed class AccordionItem : RaviaComponent
{
    private static readonly StyleOverride s_collapsedVisualDefaults = StyleOverride.Empty
        .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
        .WithBorderWidth(1f)
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle))
        .WithBorderRadius(Corners.All(8f));

    private static readonly StyleOverride s_expandedVisualDefaults = StyleOverride.Empty
        .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
        .WithBorderWidth(1f)
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderStrong))
        .WithBorderRadius(Corners.All(8f));

    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.AccordionItem;

    private const uint HeaderKey = 0x4149_4844u; // 'AIHD'
    private const uint ChevronSpringKey = 0x4149_4348u; // 'AICH'
    private const uint BodySpringKey = 0x4149_4244u; // 'AIBD'
    private const uint BodyContentKey = 0x4149_4243u; // 'AIBC'
    private const ushort HeaderSlotId = 1;

    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private AccordionScope _scope;
    private AccordionCoordinator? _registeredCoordinator;
    private bool _standaloneExpanded;
    private float _measuredBodyHeight;

    /// <summary>Unique section key coordinated with the parent <see cref="Accordion"/>.</summary>
    [Parameter]
    public string Key { get; set; } = string.Empty;

    /// <summary>Plain text header title used when <see cref="HeaderContent"/> is unset.</summary>
    [Parameter]
    public string? Header { get; set; }

    /// <summary>Optional custom header content replacing <see cref="Header"/>.</summary>
    [Parameter]
    public RenderFragment HeaderContent { get; set; }

    /// <summary>Section body content rendered while expanded.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <summary>When <c>true</c>, keeps <see cref="ChildContent"/> mounted while collapsed via <see cref="StyleFlags.DisplayNone"/>.</summary>
    [Parameter]
    public bool KeepContentAlive { get; set; }

    /// <summary>When <c>true</c>, disables this section header.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>Optional explicit accessibility label for the header button.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key for <c>Ravia.Testing</c> and E2E drivers.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override for the outer item card bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant selector matched against stylesheet <c>AccordionItem.variant</c> rules.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class identifier bound from <c>Class="..."</c> by <c>Ravia.Compiler</c>.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips visual defaults and application stylesheet rules while preserving structure, focus, semantics, and local <see cref="Style"/> overrides.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <summary>Optional style override applied to the clickable header button (padding, background, border, radius, min-height).</summary>
    [Parameter]
    public StyleOverride HeaderStyle { get; set; }

    /// <summary>Optional style override applied to the collapsible body container (padding, background, border, gap).</summary>
    [Parameter]
    public StyleOverride BodyStyle { get; set; }

    /// <summary>
    /// Optional expand/collapse animation duration in milliseconds overriding the parent
    /// <see cref="Accordion.TransitionDurationMs"/>. Set to <c>0</c> for instant snap; leave
    /// <c>null</c> to inherit from the parent <see cref="Accordion"/> (or default spring physics).
    /// </summary>
    [Parameter]
    public float? TransitionDurationMs { get; set; }

    /// <summary>
    /// Optional spring physics override used when effective <see cref="TransitionDurationMs"/> is <c>null</c>.
    /// </summary>
    [Parameter]
    public SpringConfig? TransitionSpring { get; set; }

    /// <summary>
    /// Optional override controlling whether the rotating chevron indicator is rendered.
    /// Leave <c>null</c> to inherit <see cref="Accordion.ShowChevron"/> (defaults to <c>true</c> standalone).
    /// </summary>
    [Parameter]
    public bool? ShowChevron { get; set; }

    /// <summary>Zero-GC callback invoked when the enabled section header is clicked or activated via keyboard.</summary>
    [Parameter]
    public RaviaCallback OnHeaderClick { get; set; }

    /// <summary>Zero-GC callback invoked with the section's new expanded state whenever clicking/activating this header toggles it.</summary>
    [Parameter]
    public RaviaCallback<bool> OnToggle { get; set; }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        _registeredCoordinator?.Remove(Id);
        _registeredCoordinator = null;
        base.OnUnmount();
    }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        bool changed = false;
        if (b.TryReadCascadingValue(name: null, out ViewportInfo nextVp) && !_viewport.Equals(nextVp))
        {
            _viewport = nextVp;
            changed = true;
        }

        if (b.TryReadCascadingValue(name: null, out AccordionScope nextScope) && !_scope.Equals(nextScope))
        {
            if (!ReferenceEquals(_registeredCoordinator, nextScope.Coordinator))
            {
                _registeredCoordinator?.Remove(Id);
                _registeredCoordinator = nextScope.Coordinator;
            }

            _scope = nextScope;
            changed = true;
        }

        return changed;
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        AccordionCoordinator? coord = _scope.Coordinator;
        bool effectiveDisabled = Disabled || _scope.GroupDisabled;
        bool isExpanded = coord is not null ? coord.IsExpanded(Key) : _standaloneExpanded;
        bool isActiveHeader = coord is not null && string.Equals(coord.ActiveHeaderKey, Key, StringComparison.Ordinal);

        float minH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 40f, ControlMetrics.MinTouchTargetPt);
        InteractionState headerInteraction = effectiveDisabled ? default : b.GetInteraction(HeaderKey);
        bool hovered = headerInteraction.IsHovered;
        bool focused = headerInteraction.ShowFocusRing;
        StyleConditionFlags conditions = StyleConditionFlagsHelper.FromInteraction(in headerInteraction, effectiveDisabled);

        Style structuralCard = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
            Overflow = OverflowMode.Clip,
            OverflowY = OverflowAxis.Clip,
        };
        ref readonly StyleOverride visualDefaults = ref (isExpanded ? ref s_expandedVisualDefaults : ref s_collapsedVisualDefaults);
        StyleOverride effectiveLocal = coord is not null && coord.ItemStyle.HasAny
            ? StyleOverride.Merge(coord.ItemStyle, Style)
            : Style;

        Style cardStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralCard,
            in visualDefaults,
            in effectiveLocal,
            StyleVariant,
            PublicClass,
            Unstyled,
            conditions,
            suppressGlobalRules: false,
            attachVisualEffect: !effectiveDisabled,
            out StyleOverride resolved);

        if (effectiveDisabled)
        {
            ControlRootStyleHelper.AttachDisabledDim(ref b, ref cardStyle, in resolved);
        }

        uint cardIdx = b.OpenBox(in cardStyle);
        ControlRootStyleHelper.ApplyChannels(ref b, cardIdx, in resolved);
        coord?.Upsert(selfId, Key, effectiveDisabled, cardIdx);

        Style headerStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            MinHeight = Dimension.Px(minH),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.SpaceBetween,
            GapColumn = 8f,
            Padding = new Edges(8f, 12f, 8f, 12f),
            Background = ColorToken.FromTheme(hovered || isActiveHeader ? ThemeColorId.SurfaceHover : ThemeColorId.Transparent),
            BorderWidth = focused ? 1.5f : 0f,
            BorderColor = focused ? ColorToken.FromTheme(ThemeColorId.FocusRing) : ColorToken.Transparent,
            Flags = StyleFlags.RoleButton,
        };
        if (coord is not null)
        {
            coord.HeaderStyle.ApplyTo(ref headerStyle);
        }

        HeaderStyle.ApplyTo(ref headerStyle);

        InteractionFlags headerFlags = effectiveDisabled
            ? InteractionFlags.None
            : InteractionFlags.Clickable |
              InteractionFlags.Hoverable |
              InteractionFlags.Focusable |
              InteractionFlags.Ripple;

        uint headerIdx = b.OpenBox(
            in headerStyle,
            selfId.Value,
            HeaderKey,
            headerFlags,
            effectiveDisabled ? ElementNode.NoEventSlot : HeaderSlotId);
        b.SetAccessibilityRole(headerIdx, selfId.Value, HeaderKey, AccessibilityRole.Button);
        b.SetAccessibilityState(
            headerIdx,
            selfId.Value,
            HeaderKey,
            (effectiveDisabled ? AccessibilityStates.Disabled : AccessibilityStates.None) |
            (isExpanded ? AccessibilityStates.Expanded : AccessibilityStates.Collapsed));
        string label = !string.IsNullOrEmpty(AriaLabel) ? AriaLabel : (Header ?? Key);
        b.SetAccessibilityLabel(headerIdx, selfId.Value, HeaderKey, label);
        b.SetTestId(headerIdx, selfId.Value, HeaderKey, TestId);

        Style titleWrap = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(0f),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
        };
        _ = b.OpenBox(in titleWrap);
        if (HeaderContent.HasValue)
        {
            HeaderContent.Invoke(ref b);
        }
        else
        {
            Style lblStyle = global::Ravia.Style.Default with
            {
                FontSize = 14f,
                FontWeight = 600,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
                Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
            };
            _ = b.Text(in lblStyle, $"{Header ?? Key}");
        }

        b.CloseBox();

        float? effectiveDurationMs = TransitionDurationMs ?? coord?.TransitionDurationMs;
        SpringConfig? effectiveSpring = TransitionSpring ?? coord?.TransitionSpring;
        bool effectiveShowChevron = ShowChevron ?? (coord is null || coord.ShowChevron);

        if (effectiveShowChevron)
        {
            float angle = PickerThunks.ResolveDisclosureAnimationValue(
                ref b,
                selfId,
                ChevronSpringKey,
                isExpanded ? MathF.PI : 0f,
                effectiveDurationMs,
                in PickerThunks.ChevronSpring,
                effectiveSpring,
                out _);
            Style chevStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(16f),
                Height = Dimension.Px(16f),
                TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
                FlexShrink = 0f,
            };
            if (MathF.Abs(angle) > 0.005f)
            {
                var fx = new VisualEffect(0f, 0f, 1f, 1f, 1f, angle, 0.5f, 0.5f);
                b.AttachVisualEffect(ref chevStyle, in fx);
            }

            _ = b.Icon(in chevStyle, RaviaIcon.ChevronDown);
        }

        b.CloseBox(); // header

        if (TryGetSettledLayoutBox(out LayoutBox settledBody, BodyContentKey) && settledBody.Height > 0.5f)
        {
            _measuredBodyHeight = settledBody.Height;
        }

        StyleOverride groupBodyStyle = coord is not null ? coord.BodyStyle : default;
        StyleOverride itemBodyStyle = BodyStyle;
        RenderFragment bodyContent = ChildContent;
        PickerThunks.RenderAnimatedDisclosureBody(
            ref b,
            selfId,
            BodySpringKey,
            BodyContentKey,
            isExpanded,
            KeepContentAlive,
            effectiveDurationMs,
            effectiveSpring,
            in groupBodyStyle,
            in itemBodyStyle,
            ref _measuredBodyHeight,
            in bodyContent);

        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId != HeaderSlotId || Disabled || _scope.GroupDisabled)
        {
            return;
        }

        AccordionCoordinator? coord = _scope.Coordinator;
        if (e.Kind == UiEventKind.Focus)
        {
            coord?.SetFocusedHeader(Id, Key, focused: true);
            return;
        }

        if (e.Kind == UiEventKind.Blur)
        {
            coord?.SetFocusedHeader(Id, Key, focused: false);
            return;
        }

        if (e.Kind == UiEventKind.Click)
        {
            OnHeaderClick.Invoke();
            if (coord is not null)
            {
                bool isKeyboardActivate = e.KeyCode is (ushort)KeyCode.Enter or (ushort)KeyCode.Space;
                string targetKey = isKeyboardActivate && !string.IsNullOrEmpty(coord.ActiveHeaderKey)
                    ? coord.ActiveHeaderKey
                    : Key;
                bool wasExpanded = coord.IsExpanded(Key);
                coord.Toggle(targetKey);
                bool isNowExpanded = coord.IsExpanded(Key);
                if (isNowExpanded != wasExpanded)
                {
                    OnToggle.Invoke(isNowExpanded);
                }
            }
            else
            {
                _standaloneExpanded = !_standaloneExpanded;
                OnToggle.Invoke(_standaloneExpanded);
                StateHasChanged();
            }
        }
    }
}
