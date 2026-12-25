namespace Ravia.Controls;

/// <summary>
/// Interactive tri-state checkbox supporting checked, unchecked, and <see cref="Indeterminate"/> states,
/// animated checkmark/minus icon scale-in, SDF tap-ripple, <see cref="InputModality"/>-aware touch target
/// sizing, and <see cref="AccessibilityRole.CheckBox"/> semantics (0 B steady-state GC).
/// </summary>
[RaviaStyleTarget("Checkbox")]
public sealed class Checkbox : RaviaComponent
{
    private static readonly StyleOverride s_rootVisualDefaults = StyleOverride.Empty
        .WithPadding(new Edges(4f, 6f, 4f, 4f))
        .WithBorderRadius(Corners.All(8f));

    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.Checkbox;

    private const uint RootKey = 0x4348_4B42u; // 'CHKB'
    private const uint GlyphSpringKey = 0x4348_474Cu; // 'CHGL'
    private const uint BoxColorKey = 0x4348_4243u; // 'CHBC'
    private const ushort ToggleSlotId = 1;

    private static readonly SpringConfig GlyphSpring = new(stiffness: 460f, damping: 30f, mass: 1f, positionEpsilon: 0.01f);

    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private AccessibilityPreferences _a11y = AccessibilityPreferences.Default;

    /// <summary>Current checked state.</summary>
    [Parameter]
    public bool Value { get; set; }

    /// <summary>Zero-GC callback invoked when checked state changes (supports <c>@bind-Value</c>).</summary>
    [Parameter]
    public RaviaCallback<bool> ValueChanged { get; set; }

    /// <summary>When <c>true</c>, renders a mixed/indeterminate dash instead of a checkmark.</summary>
    [Parameter]
    public bool Indeterminate { get; set; }

    /// <summary>Zero-GC callback invoked when toggling clears <see cref="Indeterminate"/> (supports <c>@bind-Indeterminate</c>).</summary>
    [Parameter]
    public RaviaCallback<bool> IndeterminateChanged { get; set; }

    /// <summary>Optional visible label rendered beside the checkbox.</summary>
    [Parameter]
    public string? Label { get; set; }

    /// <summary>When <c>true</c>, disables interaction and dims visuals.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>Optional explicit accessibility label (falls back to <see cref="Label"/>).</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key for <c>Ravia.Testing</c> and E2E drivers.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant selector matched against stylesheet <c>Checkbox.variant</c> rules.</summary>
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
        bool changed = false;
        if (b.TryReadCascadingValue(name: null, out ViewportInfo next) && !_viewport.Equals(next))
        {
            _viewport = next;
            changed = true;
        }

        if (ControlAccessibilityStyle.UpdatePreferences(ref b, ref _a11y))
        {
            changed = true;
        }

        return changed;
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        float minH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 32f, ControlMetrics.MinTouchTargetPt);
        bool standaloneTouch = string.IsNullOrEmpty(Label) && _viewport.InputModality == InputModality.Touch;
        InteractionState rootInteraction = Disabled ? default : b.GetInteraction(RootKey);
        bool focused = rootInteraction.ShowFocusRing;
        bool filled = Value || Indeterminate;
        StyleConditionFlags conditions = StyleConditionFlagsHelper.FromInteraction(in rootInteraction, Disabled);

        Style structuralRow = global::Ravia.Style.Default with
        {
            MinWidth = standaloneTouch ? Dimension.Px(ControlMetrics.MinTouchTargetPt) : Dimension.Auto,
            MinHeight = Dimension.Px(minH),
            Direction = FlexDirection.Row,
            JustifyContent = standaloneTouch ? JustifyContent.Center : JustifyContent.FlexStart,
            AlignItems = AlignItems.Center,
            GapColumn = 10f,
        };
        StyleOverride localStyle = Style;
        Style rowStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralRow,
            in s_rootVisualDefaults,
            in localStyle,
            StyleVariant,
            PublicClass,
            Unstyled,
            conditions,
            suppressGlobalRules: false,
            attachVisualEffect: !Disabled,
            out StyleOverride resolved);
        ControlRootStyleHelper.EnforceTouchMinSize(
            ref rowStyle,
            _viewport.InputModality,
            enforceMinHeight: true,
            enforceMinWidth: standaloneTouch);

        if (Disabled)
        {
            ControlRootStyleHelper.AttachDisabledDim(ref b, ref rowStyle, in resolved);
        }

        InteractionFlags flags = Disabled
            ? InteractionFlags.None
            : InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple;

        uint rootIdx = b.OpenBox(
            in rowStyle,
            selfId.Value,
            RootKey,
            flags,
            Disabled ? ElementNode.NoEventSlot : ToggleSlotId);
        ControlRootStyleHelper.ApplyChannels(ref b, rootIdx, in resolved);
        b.SetAccessibilityRole(rootIdx, selfId.Value, RootKey, AccessibilityRole.CheckBox);
        ReadOnlySpan<byte> a11yValue = Indeterminate ? "Mixed"u8 : (Value ? "Checked"u8 : "Unchecked"u8);
        b.SetAccessibilityValue(rootIdx, selfId.Value, RootKey, a11yValue);
        AccessibilityStates states = Indeterminate
            ? AccessibilityStates.Mixed
            : (Value ? AccessibilityStates.Checked : AccessibilityStates.None);
        if (Disabled)
        {
            states |= AccessibilityStates.Disabled;
        }

        b.SetAccessibilityState(rootIdx, selfId.Value, RootKey, states);
        if (!string.IsNullOrEmpty(AriaLabel))
        {
            b.SetAccessibilityLabel(rootIdx, selfId.Value, RootKey, AriaLabel);
        }

        b.SetTestId(rootIdx, selfId.Value, RootKey, TestId);

        ColorToken targetBg = ColorToken.FromTheme(filled ? ThemeColorId.Accent : ThemeColorId.Surface);
        ColorToken boxBg = b.UseColorTransition(selfId, BoxColorKey, targetBg, 0.14f, EasingCurve.EaseInOut);
        float glyphScale = b.UseSpring(selfId, GlyphSpringKey, filled ? 1f : 0f, in GlyphSpring, out _);

        Style boxStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(18f),
            Height = Dimension.Px(18f),
            BorderRadius = Corners.All(4f),
            Background = boxBg,
            BorderWidth = focused ? 2f : (filled ? 0f : 1.5f),
            BorderColor = ColorToken.FromTheme(focused ? ThemeColorId.FocusRing : ThemeColorId.BorderStrong),
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            FlexShrink = 0f,
        };
        if (!focused)
        {
            ControlAccessibilityStyle.ApplyHighContrastBorder(ref boxStyle, in _a11y, baseWidth: 1.5f);
        }

        _ = b.OpenBox(in boxStyle);

        if (glyphScale > 0.02f)
        {
            float clampedScale = Math.Clamp(glyphScale, 0f, 1.15f);
            Style iconStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(12f),
                Height = Dimension.Px(12f),
                TextColor = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            var iconFx = new VisualEffect(0f, 0f, clampedScale, clampedScale, Math.Clamp(glyphScale, 0f, 1f));
            b.AttachVisualEffect(ref iconStyle, in iconFx);
            _ = b.Icon(in iconStyle, Indeterminate ? RaviaIcon.Minus : RaviaIcon.Check, strokeWidth: 2.5f);
        }

        b.CloseBox();

        if (!string.IsNullOrEmpty(Label))
        {
            Style labelStyle = global::Ravia.Style.Default with
            {
                FontSize = 14f,
                TextColor = ColorToken.FromTheme(Disabled ? ThemeColorId.TextMuted : ThemeColorId.TextPrimary),
                Flags = StyleFlags.TextNoWrap,
            };
            ControlRootStyleHelper.ApplyTextTypography(ref labelStyle, in rowStyle, in resolved);
            uint lblIdx = b.Text(in labelStyle, $"{Label}");
            ControlRootStyleHelper.ApplyLabelNodeExt(ref b, lblIdx, in resolved);
        }

        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (Disabled || slotId != ToggleSlotId || e.Kind != UiEventKind.Click)
        {
            return;
        }

        if (Indeterminate)
        {
            IndeterminateChanged.Invoke(false);
            ValueChanged.Invoke(true);
        }
        else
        {
            ValueChanged.Invoke(!Value);
        }
    }
}
