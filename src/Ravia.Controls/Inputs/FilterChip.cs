namespace Ravia.Controls;

/// <summary>
/// Toggleable filter chip control emitting <see cref="AccessibilityRole.CheckBox"/> with
/// <see cref="AccessibilityStates.Checked"/> and <see cref="AccessibilityStates.Selected"/>
/// plus a leading <see cref="RaviaIcon.Check"/> indicator when selected (0 B steady-state GC).
/// </summary>
public sealed class FilterChip : RaviaComponent
{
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
        bool hovered = !Disabled && b.IsHovered(selfId.Value, RootKey);
        bool focused = !Disabled && b.ShouldShowFocusRing(selfId.Value, RootKey);

        ThemeColorId bg = Selected
            ? ThemeColorId.AccentMuted
            : (hovered ? ThemeColorId.SurfaceHover : ThemeColorId.Surface);
        ThemeColorId fg = Selected ? ThemeColorId.BadgeText : ThemeColorId.TextPrimary;
        ThemeColorId border = focused
            ? ThemeColorId.FocusRing
            : (Selected ? ThemeColorId.Accent : ThemeColorId.BorderSubtle);

        Style chipStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            MinHeight = Dimension.Px(minH),
            Padding = new Edges(4f, 12f, 4f, 12f),
            GapColumn = 6f,
            BorderRadius = Corners.All(999f),
            Background = ColorToken.FromTheme(bg),
            BorderWidth = focused ? 1.5f : 1f,
            BorderColor = ColorToken.FromTheme(border),
            FlexShrink = 0f,
            Flags = StyleFlags.RoleButton,
        };
        Style.ApplyTo(ref chipStyle);

        if (Disabled)
        {
            var dimFx = new VisualEffect(0f, 0f, 1f, 1f, 0.55f);
            b.AttachVisualEffect(ref chipStyle, in dimFx);
        }

        InteractionFlags flags = Disabled
            ? InteractionFlags.None
            : InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple;

        uint nodeIdx = b.OpenBox(in chipStyle, selfId.Value, RootKey, flags, Disabled ? ElementNode.NoEventSlot : ToggleSlotId);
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

        if (Selected)
        {
            Style chkStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(14f),
                Height = Dimension.Px(14f),
                TextColor = ColorToken.FromTheme(fg),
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
                TextColor = ColorToken.FromTheme(fg),
                FlexShrink = 0f,
            };
            _ = b.Icon(in icStyle, Icon.Value);
        }

        Style lblStyle = global::Ravia.Style.Default with
        {
            FontSize = 13f,
            FontWeight = Selected ? (ushort)600 : (ushort)500,
            TextColor = ColorToken.FromTheme(fg),
            Flags = StyleFlags.TextNoWrap,
        };
        _ = b.Text(in lblStyle, $"{labelText}");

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
