namespace Ravia.Controls;

/// <summary>Visual styling variant for <see cref="Chip"/>.</summary>
public enum ChipVariant : byte
{
    /// <summary>Solid high-emphasis accent pill.</summary>
    Filled = 0,

    /// <summary>Transparent surface pill with subtle border.</summary>
    Outlined = 1,

    /// <summary>Soft tinted accent-muted surface pill (default).</summary>
    Tonal = 2,
}

/// <summary>
/// Interactive compact pill control supporting <see cref="ChipVariant"/> styling, optional leading
/// <see cref="RaviaIcon"/>, selection state, and an independently focusable/clickable trailing remove
/// (<c>×</c>) button meeting <see cref="ControlMetrics.MinTouchTargetPt"/> (0 B steady-state GC).
/// </summary>
public sealed class Chip : RaviaComponent
{
    private const uint BodyKey = 0x4348_5042u; // 'CHPB'
    private const uint RemoveKey = 0x4348_5052u; // 'CHPR'

    private const ushort BodySlotId = 1;
    private const ushort RemoveSlotId = 2;

    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);

    /// <summary>Visible pill label.</summary>
    [Parameter]
    public string? Label { get; set; }

    /// <summary>Optional leading monochrome icon.</summary>
    [Parameter]
    public RaviaIcon? Icon { get; set; }

    /// <summary>Visual styling variant (default <see cref="ChipVariant.Tonal"/>).</summary>
    [Parameter]
    public ChipVariant Variant { get; set; } = ChipVariant.Tonal;

    /// <summary>When <c>true</c>, renders in selected emphasis state.</summary>
    [Parameter]
    public bool Selected { get; set; }

    /// <summary>When <c>true</c>, disables click and remove interactions and dims the chip.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>When <c>true</c>, renders a trailing remove (<c>×</c>) button invoking <see cref="OnRemove"/>.</summary>
    [Parameter]
    public bool Removable { get; set; }

    /// <summary>Zero-GC callback invoked when the chip body is clicked or activated.</summary>
    [Parameter]
    public RaviaCallback OnClick { get; set; }

    /// <summary>Zero-GC callback invoked when the trailing remove (<c>×</c>) button is clicked.</summary>
    [Parameter]
    public RaviaCallback OnRemove { get; set; }

    /// <summary>Optional explicit accessibility label for the chip.</summary>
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
        float minH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 30f, ControlMetrics.MinTouchTargetPt);
        bool clickableBody = !Disabled && OnClick.HasValue;
        bool bodyHover = clickableBody && b.IsHovered(selfId.Value, BodyKey);
        bool bodyFocus = clickableBody && b.ShouldShowFocusRing(selfId.Value, BodyKey);

        ResolveColors(bodyHover, out ThemeColorId bg, out ThemeColorId fg, out ThemeColorId border, out float borderW);

        Style outerStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            MinHeight = Dimension.Px(minH),
            BorderRadius = Corners.All(999f),
            Background = ColorToken.FromTheme(bg),
            BorderWidth = bodyFocus ? 1.5f : borderW,
            BorderColor = ColorToken.FromTheme(bodyFocus ? ThemeColorId.FocusRing : border),
            FlexShrink = 0f,
            GapColumn = 2f,
            Padding = Removable ? new Edges(0f, 4f, 0f, 0f) : Edges.Zero,
        };
        Style.ApplyTo(ref outerStyle);

        if (Disabled)
        {
            var dimFx = new VisualEffect(0f, 0f, 1f, 1f, 0.55f);
            b.AttachVisualEffect(ref outerStyle, in dimFx);
        }

        uint outerIdx = b.OpenBox(in outerStyle);
        if (!Removable)
        {
            _ = outerIdx;
        }

        Style bodyStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            MinHeight = Dimension.Px(minH),
            Padding = Removable ? new Edges(4f, 6f, 4f, 12f) : new Edges(4f, 12f, 4f, 12f),
            GapColumn = 6f,
            BorderRadius = Corners.All(999f),
            Flags = clickableBody ? StyleFlags.RoleButton : StyleFlags.None,
        };

        InteractionFlags bodyFlags = clickableBody
            ? InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple
            : InteractionFlags.None;

        uint bodyIdx = b.OpenBox(
            in bodyStyle,
            selfId.Value,
            BodyKey,
            bodyFlags,
            clickableBody ? BodySlotId : ElementNode.NoEventSlot);

        string labelText = Label ?? string.Empty;
        b.SetAccessibilityLabel(bodyIdx, selfId.Value, BodyKey, !string.IsNullOrEmpty(AriaLabel) ? AriaLabel : labelText);
        AccessibilityStates states = AccessibilityStates.None;
        if (Disabled)
        {
            states |= AccessibilityStates.Disabled;
        }

        if (Selected)
        {
            states |= AccessibilityStates.Selected;
        }

        if (states != AccessibilityStates.None)
        {
            b.SetAccessibilityState(bodyIdx, selfId.Value, BodyKey, states);
        }

        b.SetTestId(bodyIdx, selfId.Value, BodyKey, TestId);

        if (Icon.HasValue)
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
        b.CloseBox(); // body

        if (Removable)
        {
            float removeSize = ControlMetrics.ResolveMinWidth(_viewport.InputModality, 24f, ControlMetrics.MinTouchTargetPt);
            bool rmHover = !Disabled && b.IsHovered(selfId.Value, RemoveKey);
            bool rmFocus = !Disabled && b.ShouldShowFocusRing(selfId.Value, RemoveKey);
            Style rmStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(removeSize),
                Height = Dimension.Px(removeSize),
                BorderRadius = Corners.All(removeSize * 0.5f),
                Background = ColorToken.FromTheme(rmHover ? ThemeColorId.SurfaceHover : ThemeColorId.Transparent),
                BorderWidth = rmFocus ? 1.5f : 0f,
                BorderColor = rmFocus ? ColorToken.FromTheme(ThemeColorId.FocusRing) : ColorToken.Transparent,
                JustifyContent = JustifyContent.Center,
                AlignItems = AlignItems.Center,
                FlexShrink = 0f,
                Flags = StyleFlags.RoleButton,
            };

            InteractionFlags rmFlags = Disabled
                ? InteractionFlags.None
                : InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple;

            uint rmIdx = b.OpenBox(in rmStyle, selfId.Value, RemoveKey, rmFlags, Disabled ? ElementNode.NoEventSlot : RemoveSlotId);
            b.SetAccessibilityLabel(rmIdx, selfId.Value, RemoveKey, "Remove chip");
            b.SetAccessibilityState(rmIdx, selfId.Value, RemoveKey, Disabled ? AccessibilityStates.Disabled : AccessibilityStates.None);

            Style xStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(12f),
                Height = Dimension.Px(12f),
                TextColor = ColorToken.FromTheme(fg),
            };
            _ = b.Icon(in xStyle, RaviaIcon.Close);
            b.CloseBox();
        }

        b.CloseBox(); // outer
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (Disabled || e.Kind != UiEventKind.Click)
        {
            return;
        }

        if (slotId == BodySlotId)
        {
            OnClick.Invoke();
        }
        else if (slotId == RemoveSlotId)
        {
            OnRemove.Invoke();
        }
    }

    private void ResolveColors(
        bool hovered,
        out ThemeColorId bg,
        out ThemeColorId fg,
        out ThemeColorId border,
        out float borderWidth)
    {
        if (Variant == ChipVariant.Filled || Selected)
        {
            bg = hovered ? ThemeColorId.SurfaceHover : ThemeColorId.BadgeBackground;
            fg = ThemeColorId.BadgeText;
            border = ThemeColorId.BadgeBorder;
            borderWidth = 1f;
            return;
        }

        if (Variant == ChipVariant.Outlined)
        {
            bg = hovered ? ThemeColorId.SurfaceHover : ThemeColorId.Surface;
            fg = ThemeColorId.TextPrimary;
            border = ThemeColorId.BorderStrong;
            borderWidth = 1f;
            return;
        }

        bg = hovered ? ThemeColorId.SurfaceHover : ThemeColorId.AccentMuted;
        fg = ThemeColorId.BadgeText;
        border = ThemeColorId.Transparent;
        borderWidth = 0f;
    }
}
