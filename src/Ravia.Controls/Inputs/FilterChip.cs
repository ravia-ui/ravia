namespace Ravia.Controls;

/// <summary>
/// Toggleable filter chip control emitting <see cref="AccessibilityRole.CheckBox"/> with
/// <see cref="AccessibilityStates.Checked"/> and <see cref="AccessibilityStates.Selected"/>
/// plus a leading <see cref="RaviaIcon.Check"/> indicator when selected (0 B steady-state GC).
/// </summary>
[RaviaStyleTarget("FilterChip")]
public sealed class FilterChip : RaviaComponent
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.FilterChip;

    private const uint RootKey = 0x4643_4850u; // 'FCHP'
    private const ushort ToggleSlotId = 1;

    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);

    /// <summary>Visible filter chip label.</summary>
    [Parameter]
    public string? Label { get; set; }

    /// <summary>Optional leading icon displayed when unselected (replaced by <see cref="RaviaIcon.Check"/> when selected).</summary>
    [Parameter]
    public RaviaIcon? Icon { get; set; }

    /// <summary>Whether this filter chip is currently active/checked (supports <c>@bind-Selected</c>).</summary>
    [Parameter]
    public bool Selected { get; set; }

    /// <summary>Zero-GC callback invoked when the filter chip toggles (supports <c>@bind-Selected</c>).</summary>
    [Parameter]
    public RaviaCallback<bool> SelectedChanged { get; set; }

    /// <summary>When <c>true</c>, disables toggling and dims the filter chip.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>Optional explicit accessibility label for the filter chip.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key for <c>Ravia.Testing</c> and E2E drivers.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant selector matched against stylesheet <c>FilterChip.variant</c> rules.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class identifier bound from <c>Class="..."</c> by <c>Ravia.Compiler</c>.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips visual defaults and application stylesheet rules while preserving structure, focus, semantics, and local <see cref="Style"/> overrides.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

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
        float minH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 32f, ControlMetrics.MinTouchTargetPt);
        InteractionState rootInteraction = Disabled ? default : b.GetInteraction(RootKey);
        bool hovered = rootInteraction.IsHovered;
        bool focused = rootInteraction.ShowFocusRing;
        StyleConditionFlags conditions = StyleConditionFlagsHelper.FromInteraction(in rootInteraction, Disabled);

        ThemeColorId bg = Selected
            ? ThemeColorId.AccentMuted
            : (hovered ? ThemeColorId.SurfaceHover : ThemeColorId.Surface);
        ThemeColorId fg = Selected ? ThemeColorId.BadgeText : ThemeColorId.TextPrimary;
        ThemeColorId border = Selected ? ThemeColorId.Accent : ThemeColorId.BorderSubtle;

        Style structuralChip = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            MinHeight = Dimension.Px(minH),
            GapColumn = 6f,
            FlexShrink = 0f,
            Flags = StyleFlags.RoleButton,
        };
        StyleOverride visualDefaults = StyleOverride.Empty
            .WithPadding(new Edges(4f, 12f, 4f, 12f))
            .WithBorderRadius(Corners.All(999f))
            .WithBackground(ColorToken.FromTheme(bg))
            .WithBorderWidth(1f)
            .WithBorderColor(ColorToken.FromTheme(border));

        StyleOverride localStyle = Style;
        Style chipStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralChip,
            in visualDefaults,
            in localStyle,
            StyleVariant,
            PublicClass,
            Unstyled,
            conditions,
            suppressGlobalRules: false,
            attachVisualEffect: !Disabled,
            out StyleOverride resolved);
        ControlRootStyleHelper.EnforceTouchMinSize(ref chipStyle, _viewport.InputModality, enforceMinHeight: true);
        if (focused)
        {
            ControlRootStyleHelper.ApplyFocusRingBorder(ref chipStyle, minWidth: 1.5f);
        }

        if (Disabled)
        {
            ControlRootStyleHelper.AttachDisabledDim(ref b, ref chipStyle, in resolved);
        }

        InteractionFlags flags = Disabled
            ? InteractionFlags.None
            : InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple;

        uint nodeIdx = b.OpenBox(in chipStyle, selfId.Value, RootKey, flags, Disabled ? ElementNode.NoEventSlot : ToggleSlotId);
        ControlRootStyleHelper.ApplyChannels(ref b, nodeIdx, in resolved, clearPerSideBorders: focused);
        b.SetAccessibilityRole(nodeIdx, selfId.Value, RootKey, AccessibilityRole.CheckBox);
        string labelText = Label ?? string.Empty;
        b.SetAccessibilityLabel(nodeIdx, selfId.Value, RootKey, !string.IsNullOrEmpty(AriaLabel) ? AriaLabel : labelText);

        AccessibilityStates states = AccessibilityStates.None;
        if (Disabled)
        {
            states |= AccessibilityStates.Disabled;
        }

        if (Selected)
        {
            states |= AccessibilityStates.Checked | AccessibilityStates.Selected;
        }

        b.SetAccessibilityState(nodeIdx, selfId.Value, RootKey, states);
        b.SetTestId(nodeIdx, selfId.Value, RootKey, TestId);

        ColorToken effectiveFg = (resolved.Mask & StyleOverrideMask.TextColor) != 0
            ? chipStyle.TextColor
            : ColorToken.FromTheme(fg);

        if (Selected)
        {
            Style chkStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(14f),
                Height = Dimension.Px(14f),
                TextColor = effectiveFg,
                FlexShrink = 0f,
            };
            _ = b.Icon(in chkStyle, RaviaIcon.Check);
        }
        else if (Icon.HasValue)
        {
            Style icStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(14f),
                Height = Dimension.Px(14f),
                TextColor = effectiveFg,
                FlexShrink = 0f,
            };
            _ = b.Icon(in icStyle, Icon.Value);
        }

        Style lblStyle = global::Ravia.Style.Default with
        {
            FontSize = 13f,
            FontWeight = Selected ? (ushort)600 : (ushort)500,
            TextColor = effectiveFg,
            Flags = StyleFlags.TextNoWrap,
        };
        ControlRootStyleHelper.ApplyTextTypography(ref lblStyle, in chipStyle, in resolved);
        uint lblIdx = b.Text(in lblStyle, $"{labelText}");
        ControlRootStyleHelper.ApplyLabelNodeExt(ref b, lblIdx, in resolved);

        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (Disabled || slotId != ToggleSlotId || e.Kind != UiEventKind.Click)
        {
            return;
        }

        bool next = !Selected;
        Selected = next;
        SelectedChanged.Invoke(next);
        StateHasChanged();
    }
}
