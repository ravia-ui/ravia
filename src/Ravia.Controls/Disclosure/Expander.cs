namespace Ravia.Controls;

/// <summary>
/// Single collapsible disclosure container featuring a spring-rotated <see cref="RaviaIcon.ChevronDown"/>
/// indicator, <see cref="AccessibilityStates.Expanded"/>/<see cref="AccessibilityStates.Collapsed"/> semantics,
/// and optional <see cref="KeepContentAlive"/> via <see cref="StyleFlags.DisplayNone"/> (0 B steady-state GC).
/// </summary>
[RaviaStyleTarget("Expander")]
public sealed class Expander : RaviaComponent
{
    private static readonly StyleOverride s_rootVisualDefaults = StyleOverride.Empty
        .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
        .WithBorderWidth(1f)
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle))
        .WithBorderRadius(Corners.All(8f));

    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.Expander;

    private const uint HeaderKey = 0x4558_5048u; // 'EXPH'
    private const uint ChevronSpringKey = 0x4558_5043u; // 'EXPC'
    private const uint BodySpringKey = 0x4558_5042u; // 'EXPB'
    private const uint BodyContentKey = 0x4558_504du; // 'EXPM'
    private const ushort ToggleSlotId = 1;

    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private float _measuredBodyHeight;

    /// <summary>Plain text header label used when <see cref="HeaderContent"/> is unset.</summary>
    [Parameter]
    public string? Header { get; set; }

    /// <summary>Optional custom header template replacing <see cref="Header"/>.</summary>
    [Parameter]
    public RenderFragment HeaderContent { get; set; }

    /// <summary>Collapsible body content rendered when <see cref="IsExpanded"/> is <c>true</c> (or hidden via <see cref="StyleFlags.DisplayNone"/> when <see cref="KeepContentAlive"/> is <c>true</c>).</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <summary>Controls whether the disclosure body is expanded (supports <c>@bind-IsExpanded</c>).</summary>
    [Parameter]
    public bool IsExpanded { get; set; }

    /// <summary>Zero-GC callback invoked when the header toggles expansion (supports <c>@bind-IsExpanded</c>).</summary>
    [Parameter]
    public RaviaCallback<bool> IsExpandedChanged { get; set; }

    /// <summary>When <c>true</c>, keeps <see cref="ChildContent"/> mounted while collapsed using <see cref="StyleFlags.DisplayNone"/>.</summary>
    [Parameter]
    public bool KeepContentAlive { get; set; }

    /// <summary>When <c>true</c>, disables header interaction and dims the expander.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>Optional explicit accessibility label for the disclosure header.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key for <c>Ravia.Testing</c> and E2E drivers.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override for the outer container bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant selector matched against stylesheet <c>Expander.variant</c> rules.</summary>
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
    /// Optional expand/collapse animation duration in milliseconds. Set to <c>0</c> for instant snap;
    /// leave <c>null</c> to use spring physics (<see cref="TransitionSpring"/> or the default critically-damped spring).
    /// </summary>
    [Parameter]
    public float? TransitionDurationMs { get; set; }

    /// <summary>Optional spring physics configuration used when <see cref="TransitionDurationMs"/> is <c>null</c>.</summary>
    [Parameter]
    public SpringConfig? TransitionSpring { get; set; }

    /// <summary>When <c>true</c> (default), displays the rotating chevron indicator on the header.</summary>
    [Parameter]
    public bool ShowChevron { get; set; } = true;

    /// <summary>Zero-GC callback invoked when the enabled header is clicked or activated via keyboard.</summary>
    [Parameter]
    public RaviaCallback OnHeaderClick { get; set; }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        if (b.TryReadCascadingValue(name: null, out ViewportInfo next) && !_viewport.Equals(next))
        {
            _viewport = next;
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        float minH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 40f, ControlMetrics.MinTouchTargetPt);
        InteractionState headerInteraction = Disabled ? default : b.GetInteraction(HeaderKey);
        bool hovered = headerInteraction.IsHovered;
        bool focused = headerInteraction.ShowFocusRing;
        StyleConditionFlags conditions = StyleConditionFlagsHelper.FromInteraction(in headerInteraction, Disabled);

        Style structuralRoot = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
            Overflow = OverflowMode.Clip,
            OverflowY = OverflowAxis.Clip,
        };
        StyleOverride localStyle = Style;
        Style rootStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralRoot,
            in s_rootVisualDefaults,
            in localStyle,
            StyleVariant,
            PublicClass,
            Unstyled,
            conditions,
            suppressGlobalRules: false,
            attachVisualEffect: !Disabled,
            out StyleOverride resolved);

        if (Disabled)
        {
            ControlRootStyleHelper.AttachDisabledDim(ref b, ref rootStyle, in resolved);
        }

        uint rootIdx = b.OpenBox(in rootStyle);
        ControlRootStyleHelper.ApplyChannels(ref b, rootIdx, in resolved);

        Style headerStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            MinHeight = Dimension.Px(minH),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.SpaceBetween,
            GapColumn = 8f,
            Padding = new Edges(8f, 12f, 8f, 12f),
            Background = ColorToken.FromTheme(hovered ? ThemeColorId.SurfaceHover : ThemeColorId.Transparent),
            BorderWidth = focused ? 1.5f : 0f,
            BorderColor = focused ? ColorToken.FromTheme(ThemeColorId.FocusRing) : ColorToken.Transparent,
            Flags = StyleFlags.RoleButton,
        };
        HeaderStyle.ApplyTo(ref headerStyle);

        InteractionFlags headerFlags = Disabled
            ? InteractionFlags.None
            : InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple;

        uint headerIdx = b.OpenBox(
            in headerStyle,
            selfId.Value,
            HeaderKey,
            headerFlags,
            Disabled ? ElementNode.NoEventSlot : ToggleSlotId);
        b.SetAccessibilityRole(headerIdx, selfId.Value, HeaderKey, AccessibilityRole.Button);
        b.SetAccessibilityState(
            headerIdx,
            selfId.Value,
            HeaderKey,
            (Disabled ? AccessibilityStates.Disabled : AccessibilityStates.None) |
            (IsExpanded ? AccessibilityStates.Expanded : AccessibilityStates.Collapsed));
        string label = !string.IsNullOrEmpty(AriaLabel) ? AriaLabel : (Header ?? "Section");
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
            _ = b.Text(in lblStyle, $"{Header ?? string.Empty}");
        }

        b.CloseBox();

        if (ShowChevron)
        {
            float angle = PickerThunks.ResolveDisclosureAnimationValue(
                ref b,
                selfId,
                ChevronSpringKey,
                IsExpanded ? MathF.PI : 0f,
                TransitionDurationMs,
                in PickerThunks.ChevronSpring,
                TransitionSpring,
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

        StyleOverride groupBodyStyle = default;
        StyleOverride itemBodyStyle = BodyStyle;
        RenderFragment bodyContent = ChildContent;
        PickerThunks.RenderAnimatedDisclosureBody(
            ref b,
            selfId,
            BodySpringKey,
            BodyContentKey,
            IsExpanded,
            KeepContentAlive,
            TransitionDurationMs,
            TransitionSpring,
            in groupBodyStyle,
            in itemBodyStyle,
            ref _measuredBodyHeight,
            in bodyContent);

        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (Disabled || slotId != ToggleSlotId || e.Kind != UiEventKind.Click)
        {
            return;
        }

        OnHeaderClick.Invoke();
        bool next = !IsExpanded;
        IsExpanded = next;
        IsExpandedChanged.Invoke(next);
        StateHasChanged();
    }
}
