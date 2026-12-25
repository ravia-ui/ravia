namespace Ravia.Controls;

/// <summary>
/// Binary toggle switch with GPU-translated spring thumb (<c>0</c> <c>taffy</c> relayouts),
/// smooth <see cref="ThemeColorId"/> track color transition, <see cref="InputModality"/>-aware
/// touch hit sizing, and <see cref="AccessibilityRole.Switch"/> semantics (0 B steady-state GC).
/// </summary>
[RaviaStyleTarget("Switch")]
public sealed class Switch : RaviaComponent
{
    private static readonly StyleOverride s_rootVisualDefaults = StyleOverride.Empty
        .WithPadding(Edges.All(4f))
        .WithBorderRadius(Corners.All(8f));

    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.Switch;

    private const uint RootKey = 0x5357_5443u; // 'SWTC'
    private const uint ThumbSpringKey = 0x5357_5448u; // 'SWTH'
    private const uint TrackColorKey = 0x5357_5443u; // 'SWTC'
    private const ushort ToggleSlotId = 1;

    private static readonly SpringConfig ThumbSpring = new(stiffness: 420f, damping: 32f, mass: 1f, positionEpsilon: 0.005f);

    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);

    /// <summary>Current checked state of the switch.</summary>
    [Parameter]
    public bool Value { get; set; }

    /// <summary>Zero-GC callback invoked when toggled (supports <c>@bind-Value</c>).</summary>
    [Parameter]
    public RaviaCallback<bool> ValueChanged { get; set; }

    /// <summary>Optional visible label rendered beside the toggle track.</summary>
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

    /// <summary>Optional named style variant selector matched against stylesheet <c>Switch.variant</c> rules.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class identifier bound from <c>Class="..."</c> by <c>Ravia.Compiler</c>.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips visual defaults and application stylesheet rules while preserving structure, focus, semantics, and local <see cref="Style"/> overrides.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <summary>Optional active ("on") track background color override (defaults to <see cref="ThemeColorId.Accent"/>).</summary>
    [Parameter]
    public ColorToken? TrackOnColor { get; set; }

    /// <summary>Optional inactive ("off") track background color override (defaults to <see cref="ThemeColorId.BorderStrong"/>).</summary>
    [Parameter]
    public ColorToken? TrackOffColor { get; set; }

    /// <summary>Optional <c>1pt</c> inactive ("off") unfocused track border color for enhanced WCAG non-text contrast.</summary>
    [Parameter]
    public ColorToken? TrackOffBorderColor { get; set; }

    /// <summary>Optional thumb fill color override (defaults to <see cref="ThemeColorId.Surface"/>).</summary>
    [Parameter]
    public ColorToken? ThumbColor { get; set; }

    /// <summary>Track width in logical points (clamped to <c>[TrackHeight, 120]</c>, default <c>44</c>).</summary>
    [Parameter]
    public float TrackWidth { get; set; } = 44f;

    /// <summary>Track height in logical points (clamped to <c>[18, 64]</c>, default <c>24</c>).</summary>
    [Parameter]
    public float TrackHeight { get; set; } = 24f;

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
        float trackH = Math.Clamp(float.IsFinite(TrackHeight) ? TrackHeight : 24f, 18f, 64f);
        float trackW = Math.Clamp(float.IsFinite(TrackWidth) ? TrackWidth : 44f, trackH, 120f);
        float thumbSize = MathF.Max(12f, trackH - 4f);
        float trackRadius = trackH * 0.5f;
        float thumbRadius = thumbSize * 0.5f;
        float travel = MathF.Max(0f, trackW - trackH);

        float minH = MathF.Max(
            ControlMetrics.ResolveMinHeight(_viewport.InputModality, 32f, ControlMetrics.MinTouchTargetPt),
            trackH + 8f);
        InteractionState rootInteraction = Disabled ? default : b.GetInteraction(RootKey);
        bool focused = rootInteraction.ShowFocusRing;
        StyleConditionFlags conditions = StyleConditionFlagsHelper.FromInteraction(in rootInteraction, Disabled);

        Style structuralRow = global::Ravia.Style.Default with
        {
            MinHeight = Dimension.Px(minH),
            Direction = FlexDirection.Row,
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
        ControlRootStyleHelper.EnforceTouchMinSize(ref rowStyle, _viewport.InputModality, enforceMinHeight: true);

        if (Disabled)
        {
            ControlRootStyleHelper.AttachDisabledDim(ref b, ref rowStyle, in resolved);
        }

        InteractionFlags flags = Disabled
            ? InteractionFlags.None
            : InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable;

        uint rootIdx = b.OpenBox(
            in rowStyle,
            selfId.Value,
            RootKey,
            flags,
            Disabled ? ElementNode.NoEventSlot : ToggleSlotId);
        ControlRootStyleHelper.ApplyChannels(ref b, rootIdx, in resolved);
        b.SetAccessibilityRole(rootIdx, selfId.Value, RootKey, AccessibilityRole.Switch);
        b.SetAccessibilityValue(rootIdx, selfId.Value, RootKey, Value ? "On"u8 : "Off"u8);
        AccessibilityStates states = Value ? AccessibilityStates.Checked : AccessibilityStates.None;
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

        float thumbProgress = b.UseSpring(selfId, ThumbSpringKey, Value ? 1f : 0f, in ThumbSpring, out _);
        ColorToken onColor = TrackOnColor ?? ColorToken.FromTheme(ThemeColorId.Accent);
        ColorToken offColor = TrackOffColor ?? ColorToken.FromTheme(ThemeColorId.BorderStrong);
        ColorToken targetTrackColor = Value ? onColor : offColor;
        ColorToken trackBg = b.UseColorTransition(selfId, TrackColorKey, targetTrackColor, 0.16f, EasingCurve.EaseInOut);

        bool showOffBorder = !focused && !Value && TrackOffBorderColor.HasValue;
        float borderW = focused ? 2f : (showOffBorder ? 1f : 0f);
        ColorToken borderColor = focused
            ? ColorToken.FromTheme(ThemeColorId.FocusRing)
            : (showOffBorder ? TrackOffBorderColor!.Value : ColorToken.Transparent);
        float effectivePad = MathF.Max(0f, 2f - borderW);

        Style trackStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(trackW),
            Height = Dimension.Px(trackH),
            BorderRadius = Corners.All(trackRadius),
            Background = trackBg,
            Padding = new Edges(effectivePad, effectivePad, effectivePad, effectivePad),
            AlignItems = AlignItems.Center,
            FlexShrink = 0f,
            BorderWidth = borderW,
            BorderColor = borderColor,
        };
        _ = b.OpenBox(in trackStyle);

        Style thumbStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(thumbSize),
            Height = Dimension.Px(thumbSize),
            BorderRadius = Corners.All(thumbRadius),
            Background = ThumbColor ?? ColorToken.FromTheme(ThemeColorId.Surface),
            ShadowBlur = 4f,
            ShadowOffsetY = 1f,
            ShadowColor = ColorToken.FromTheme(ThemeColorId.Shadow),
        };
        float maxOvershoot = MathF.Min(2f, travel * 0.1f);
        float translateX = Math.Clamp(thumbProgress * travel, -maxOvershoot, travel + maxOvershoot);
        if (MathF.Abs(translateX) > 0.01f)
        {
            var thumbFx = new VisualEffect(translateX, 0f, 1f, 1f, 1f);
            b.AttachVisualEffect(ref thumbStyle, in thumbFx);
        }

        _ = b.Box(in thumbStyle);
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

        ValueChanged.Invoke(!Value);
    }
}
