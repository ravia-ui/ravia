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
[RaviaStyleTarget("Chip")]
public sealed class Chip : RaviaComponent
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.Chip;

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

    /// <summary>Optional named style variant selector matched against stylesheet <c>Chip.variant</c> rules (distinct from domain <see cref="Variant"/>).</summary>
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
        float minH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 30f, ControlMetrics.MinTouchTargetPt);
        bool clickableBody = !Disabled && OnClick.HasValue;
        InteractionState bodyInteraction = clickableBody ? b.GetInteraction(BodyKey) : default;
        bool bodyHover = bodyInteraction.IsHovered;
        bool bodyFocus = bodyInteraction.ShowFocusRing;
        StyleConditionFlags conditions = StyleConditionFlagsHelper.FromInteraction(in bodyInteraction, Disabled);

        ResolveColors(bodyHover, out ThemeColorId bg, out ThemeColorId fg, out ThemeColorId border, out float borderW);

        Style structuralOuter = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            MinHeight = Dimension.Px(minH),
            FlexShrink = 0f,
            GapColumn = 2f,
        };
        StyleOverride visualDefaults = StyleOverride.Empty
            .WithBorderRadius(Corners.All(999f))
            .WithBackground(ColorToken.FromTheme(bg))
            .WithBorderWidth(borderW)
            .WithBorderColor(ColorToken.FromTheme(border))
            .WithPaddingLeft(12f)
            .WithPaddingRight(Removable ? 4f : 12f);

        StyleOverride localStyle = Style;
        Style outerStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralOuter,
            in visualDefaults,
            in localStyle,
            StyleVariant,
            PublicClass,
            Unstyled,
            conditions,
            suppressGlobalRules: false,
            attachVisualEffect: !Disabled,
            out StyleOverride resolved);
        ControlRootStyleHelper.EnforceTouchMinSize(ref outerStyle, _viewport.InputModality, enforceMinHeight: true);
        if (bodyFocus)
        {
            ControlRootStyleHelper.ApplyFocusRingBorder(ref outerStyle, minWidth: 1.5f);
        }

        if (Disabled)
        {
            ControlRootStyleHelper.AttachDisabledDim(ref b, ref outerStyle, in resolved);
        }

        float bodyPadLeft = outerStyle.Padding.Left;
        float bodyPadRight = Removable
            ? (Unstyled ? 0f : 6f)
            : outerStyle.Padding.Right;
        outerStyle.Padding = new Edges(
            outerStyle.Padding.Top,
            Removable ? outerStyle.Padding.Right : 0f,
            outerStyle.Padding.Bottom,
            0f);

        uint outerIdx = b.OpenBox(in outerStyle);
        ControlRootStyleHelper.ApplyChannels(ref b, outerIdx, in resolved, clearPerSideBorders: bodyFocus);

        float bodyPadTop = Unstyled || (resolved.Mask & StyleOverrideMask.PaddingTop) != 0 ? 0f : 4f;
        float bodyPadBottom = Unstyled || (resolved.Mask & StyleOverrideMask.PaddingBottom) != 0 ? 0f : 4f;

        Style bodyStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            MinHeight = Dimension.Px(minH),
            Padding = new Edges(bodyPadTop, bodyPadRight, bodyPadBottom, bodyPadLeft),
            GapColumn = 6f,
            BorderRadius = outerStyle.BorderRadius,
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

        ColorToken effectiveFg = (resolved.Mask & StyleOverrideMask.TextColor) != 0
            ? outerStyle.TextColor
            : ColorToken.FromTheme(fg);

        if (Icon.HasValue)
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
        ControlRootStyleHelper.ApplyTextTypography(ref lblStyle, in outerStyle, in resolved);
        uint lblIdx = b.Text(in lblStyle, $"{labelText}");
        ControlRootStyleHelper.ApplyLabelNodeExt(ref b, lblIdx, in resolved);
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
                TextColor = effectiveFg,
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
