namespace Ravia.Controls;

/// <summary>
/// Immutable segment descriptor rendered inside <see cref="SegmentedControl"/>.
/// </summary>
/// <param name="Value">Stable string value synchronized with <see cref="SegmentedControl.SelectedValue"/>.</param>
/// <param name="Label">Visible segment label.</param>
/// <param name="Icon">Optional leading monochrome icon.</param>
/// <param name="IsDisabled">When <c>true</c>, segment cannot be selected.</param>
public readonly record struct SegmentOption(
    string Value,
    string Label,
    RaviaIcon? Icon = null,
    bool IsDisabled = false);

/// <summary>
/// Sliding segmented control with a GPU-translated spring pill indicator (<c>0</c> <c>taffy</c> relayouts),
/// two-way index (<c>@bind-SelectedIndex</c>) and string-value (<c>@bind-SelectedValue</c>) bindings,
/// keyboard <c>Left</c>/<c>Right</c>/<c>Home</c>/<c>End</c> navigation, and <see cref="AccessibilityRole.TabList"/> /
/// <see cref="AccessibilityRole.Tab"/> semantics (0 B steady-state GC).
/// </summary>
[RaviaStyleTarget("SegmentedControl")]
public sealed class SegmentedControl : RaviaComponent
{
    private static readonly StyleOverride s_rootVisualDefaults = StyleOverride.Empty
        .WithPadding(Edges.All(TrackPadPt))
        .WithBorderRadius(Corners.All(10f))
        .WithBackground(ColorToken.FromTheme(ThemeColorId.SurfaceElevated))
        .WithBorderWidth(1f)
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle));

    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.SegmentedControl;

    private const uint TrackKey = 0x5345_4754u; // 'SEGT'
    private const uint PillSpringKey = 0x5345_4750u; // 'SEGP'
    private const uint SegmentKeySalt = 0x5345_4749u; // 'SEGI'
    private const ushort SegmentSlotId = 1;
    private const float TrackPadPt = 3f;

    private static readonly SpringConfig PillSpring = new(stiffness: 380f, damping: 32f, mass: 1f, positionEpsilon: 0.004f);

    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private float _settledTrackX;
    private float _settledWidth;
    private float _settledHeight;
    private float _settledActiveSegWidth;
    private float _settledActiveSegHeight;
    private bool _springInitialized;

    /// <summary>Ordered segment options.</summary>
    [Parameter]
    public IReadOnlyList<SegmentOption>? Options { get; set; }

    /// <summary>Active zero-based segment index.</summary>
    [Parameter]
    public int SelectedIndex { get; set; }

    /// <summary>Zero-GC callback invoked with the newly selected index (supports <c>@bind-SelectedIndex</c>).</summary>
    [Parameter]
    public RaviaCallback<int> SelectedIndexChanged { get; set; }

    /// <summary>Optional active string value matched against <see cref="SegmentOption.Value"/>.</summary>
    [Parameter]
    public string? SelectedValue { get; set; }

    /// <summary>Zero-GC callback invoked with the newly selected string value (supports <c>@bind-SelectedValue</c>).</summary>
    [Parameter]
    public RaviaCallback<string?> SelectedValueChanged { get; set; }

    /// <summary>When <c>true</c> (default), stretches to fill available horizontal width with equal segments.</summary>
    [Parameter]
    public bool FullWidth { get; set; } = true;

    /// <summary>When <c>true</c>, disables all segments.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>Optional explicit accessibility label for the tab list.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key for <c>Ravia.Testing</c> and E2E drivers.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant selector matched against stylesheet <c>SegmentedControl.variant</c> rules.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class identifier bound from <c>Class="..."</c> by <c>Ravia.Compiler</c>.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips visual defaults and application stylesheet rules while preserving structure, focus, semantics, and local <see cref="Style"/> overrides.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <summary>Optional sliding active pill background color override (defaults to <see cref="ThemeColorId.Surface"/>).</summary>
    [Parameter]
    public ColorToken? ThumbColor { get; set; }

    /// <summary>Optional active segment text/icon color override (defaults to <see cref="ThemeColorId.TextPrimary"/>).</summary>
    [Parameter]
    public ColorToken? ActiveTextColor { get; set; }

    /// <summary>Optional inactive segment text/icon color override (defaults to <see cref="ThemeColorId.TextSecondary"/>).</summary>
    [Parameter]
    public ColorToken? InactiveTextColor { get; set; }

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
        if (TryGetSettledLayoutBox(out LayoutBox settled, TrackKey) && settled.Width > 1f)
        {
            _settledTrackX = settled.X;
            _settledWidth = settled.Width;
            _settledHeight = settled.Height;
        }

        IReadOnlyList<SegmentOption>? options = Options;
        int count = options?.Count ?? 0;
        int activeIndex = ResolveSelectedIndex(options);

        float minH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 36f, ControlMetrics.MinTouchTargetPt);
        Style structuralTrack = global::Ravia.Style.Default with
        {
            Width = FullWidth ? Dimension.Percent(100f) : Dimension.Auto,
            MinHeight = Dimension.Auto,
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Stretch,
        };
        StyleOverride localStyle = Style;
        Style trackStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralTrack,
            in s_rootVisualDefaults,
            in localStyle,
            StyleVariant,
            PublicClass,
            Unstyled,
            Disabled ? StyleConditionFlags.Disabled : StyleConditionFlags.None,
            suppressGlobalRules: false,
            attachVisualEffect: !Disabled,
            out StyleOverride resolved);

        float explicitTrackH = trackStyle.Height.Unit == DimensionUnit.Pixels && float.IsFinite(trackStyle.Height.Value) && trackStyle.Height.Value > 0f
            ? trackStyle.Height.Value
            : 0f;
        if (trackStyle.MinHeight.Unit == DimensionUnit.Auto)
        {
            trackStyle.MinHeight = Dimension.Px(explicitTrackH > 0f ? explicitTrackH : minH);
        }

        ControlRootStyleHelper.EnforceTouchMinSize(ref trackStyle, _viewport.InputModality, enforceMinHeight: true);

        float trackBorder = float.IsFinite(trackStyle.BorderWidth) && trackStyle.BorderWidth > 0f ? trackStyle.BorderWidth : 0f;
        float padTop = float.IsFinite(trackStyle.Padding.Top) && trackStyle.Padding.Top >= 0f ? trackStyle.Padding.Top : TrackPadPt;
        float padRight = float.IsFinite(trackStyle.Padding.Right) && trackStyle.Padding.Right >= 0f ? trackStyle.Padding.Right : TrackPadPt;
        float padBottom = float.IsFinite(trackStyle.Padding.Bottom) && trackStyle.Padding.Bottom >= 0f ? trackStyle.Padding.Bottom : TrackPadPt;
        float padLeft = float.IsFinite(trackStyle.Padding.Left) && trackStyle.Padding.Left >= 0f ? trackStyle.Padding.Left : TrackPadPt;
        float trackRadius = float.IsFinite(trackStyle.BorderRadius.TopLeft) && trackStyle.BorderRadius.TopLeft >= 0f
            ? trackStyle.BorderRadius.TopLeft
            : 10f;
        float pillRadius = trackRadius >= 999f ? 999f : MathF.Max(0f, trackRadius - MathF.Min(padLeft, padTop));

        float autoSegX = 0f;
        float autoSegW = 0f;
        if (!FullWidth && activeIndex >= 0 && count > 0 &&
            TryGetSettledLayoutBox(out LayoutBox activeBox, PackSegmentKey(activeIndex)) &&
            activeBox.Width > 1f)
        {
            _settledActiveSegWidth = activeBox.Width;
            _settledActiveSegHeight = activeBox.Height;
            autoSegW = activeBox.Width;
            autoSegX = MathF.Max(0f, activeBox.X - _settledTrackX - padLeft - trackBorder);
        }

        if (Disabled)
        {
            ControlRootStyleHelper.AttachDisabledDim(ref b, ref trackStyle, in resolved);
        }

        uint trackIdx = b.OpenBox(in trackStyle, selfId.Value, TrackKey);
        ControlRootStyleHelper.ApplyChannels(ref b, trackIdx, in resolved, glassFallbackColor: ThemeColorId.SurfaceElevated);
        b.RegisterLayoutSettleWaiter(selfId, trackIdx, _settledWidth, _settledHeight, TrackKey);
        b.SetAccessibilityRole(trackIdx, selfId.Value, TrackKey, AccessibilityRole.TabList);
        b.SetAccessibilityState(trackIdx, selfId.Value, TrackKey, Disabled ? AccessibilityStates.Disabled : AccessibilityStates.None);
        if (!string.IsNullOrEmpty(AriaLabel))
        {
            b.SetAccessibilityLabel(trackIdx, selfId.Value, TrackKey, AriaLabel);
        }

        b.SetTestId(trackIdx, selfId.Value, TrackKey, TestId);

        float segPadV = explicitTrackH is > 0f and < 32f ? 0f : 4f;

        if (count > 0 && options is not null)
        {
            float innerW = MathF.Max(0f, _settledWidth - padLeft - padRight - (trackBorder * 2f));
            float segW = FullWidth ? (innerW / count) : autoSegW;
            float resolvedTrackH = explicitTrackH > 0f
                ? explicitTrackH
                : (_settledHeight > 1f ? _settledHeight : minH);
            float pillH = MathF.Max(0f, resolvedTrackH - padTop - padBottom - (trackBorder * 2f));

            if (activeIndex >= 0 && segW > 1f && pillH > 1f)
            {
                float targetSpringVal = FullWidth ? activeIndex : autoSegX;
                if (!_springInitialized)
                {
                    b.SetSpringValue(selfId, PillSpringKey, targetSpringVal, in PillSpring);
                    _springInitialized = true;
                }

                float animatedVal = b.UseSpring(selfId, PillSpringKey, targetSpringVal, in PillSpring, out _);
                float translateX = FullWidth ? (animatedVal * segW) : animatedVal;

                Style pillStyle = global::Ravia.Style.Default with
                {
                    Position = PositionMode.Absolute,
                    Inset = new Edges(padTop, float.NaN, padBottom, padLeft),
                    Width = Dimension.Px(segW),
                    BorderRadius = Corners.All(pillRadius),
                    Background = ThumbColor ?? ColorToken.FromTheme(ThemeColorId.Surface),
                    ShadowBlur = 6f,
                    ShadowOffsetY = 1f,
                    ShadowColor = ColorToken.FromTheme(ThemeColorId.Shadow),
                };
                if (MathF.Abs(translateX) > 0.01f)
                {
                    var pillFx = new VisualEffect(translateX, 0f, 1f, 1f, 1f);
                    b.AttachVisualEffect(ref pillStyle, in pillFx);
                }

                _ = b.Box(in pillStyle);
            }

            for (int i = 0; i < count; i++)
            {
                SegmentOption opt = options[i];
                uint segKey = PackSegmentKey(i);
                bool isSelected = i == activeIndex;
                bool segDisabled = Disabled || opt.IsDisabled;
                bool focused = !segDisabled && b.ShouldShowFocusRing(selfId.Value, segKey);
                bool hovered = !segDisabled && !isSelected && b.IsHovered(selfId.Value, segKey);

                Style segStyle = global::Ravia.Style.Default with
                {
                    FlexGrow = FullWidth ? 1f : 0f,
                    FlexShrink = FullWidth ? 1f : 0f,
                    FlexBasis = FullWidth ? Dimension.Px(0f) : Dimension.Auto,
                    MinWidth = FullWidth ? Dimension.Px(0f) : Dimension.Auto,
                    Direction = FlexDirection.Row,
                    JustifyContent = JustifyContent.Center,
                    AlignItems = AlignItems.Center,
                    GapColumn = 6f,
                    Padding = new Edges(segPadV, 10f, segPadV, 10f),
                    BorderRadius = Corners.All(pillRadius),
                    Background = ColorToken.FromTheme(hovered ? ThemeColorId.SurfaceHover : ThemeColorId.Transparent),
                    BorderWidth = focused ? 1.5f : 0f,
                    BorderColor = focused ? ColorToken.FromTheme(ThemeColorId.FocusRing) : ColorToken.Transparent,
                };

                InteractionFlags flags = segDisabled
                    ? InteractionFlags.None
                    : InteractionFlags.Clickable |
                      InteractionFlags.Hoverable |
                      InteractionFlags.Focusable |
                      InteractionFlags.KeyInput |
                      InteractionFlags.Ripple;

                uint segIdx = b.OpenBox(
                    in segStyle,
                    selfId.Value,
                    segKey,
                    flags,
                    segDisabled ? ElementNode.NoEventSlot : SegmentSlotId);
                if (!FullWidth && isSelected)
                {
                    b.RegisterLayoutSettleWaiter(selfId, segIdx, _settledActiveSegWidth, _settledActiveSegHeight, segKey);
                }
                b.SetAccessibilityRole(segIdx, selfId.Value, segKey, AccessibilityRole.Tab);
                b.SetAccessibilityValue(segIdx, selfId.Value, segKey, isSelected ? "Selected"u8 : ReadOnlySpan<byte>.Empty);
                AccessibilityStates segStates = isSelected ? AccessibilityStates.Selected : AccessibilityStates.None;
                if (segDisabled)
                {
                    segStates |= AccessibilityStates.Disabled;
                }

                b.SetAccessibilityState(segIdx, selfId.Value, segKey, segStates);

                ColorToken fg = segDisabled
                    ? ColorToken.FromTheme(ThemeColorId.TextMuted)
                    : isSelected
                        ? (ActiveTextColor ?? ColorToken.FromTheme(ThemeColorId.TextPrimary))
                        : (InactiveTextColor ?? ColorToken.FromTheme(ThemeColorId.TextSecondary));

                if (opt.Icon.HasValue)
                {
                    Style iconStyle = global::Ravia.Style.Default with
                    {
                        Width = Dimension.Px(14f),
                        Height = Dimension.Px(14f),
                        TextColor = fg,
                        FlexShrink = 0f,
                    };
                    _ = b.Icon(in iconStyle, opt.Icon.Value);
                }

                Style labelStyle = global::Ravia.Style.Default with
                {
                    FontSize = 13f,
                    FontWeight = isSelected ? (ushort)600 : (ushort)500,
                    TextColor = fg,
                    Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
                };
                _ = b.Text(in labelStyle, $"{opt.Label}");
                b.CloseBox();
            }
        }

        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (Disabled || slotId != SegmentSlotId)
        {
            return;
        }

        IReadOnlyList<SegmentOption>? options = Options;
        if (options is null || options.Count == 0)
        {
            return;
        }

        if (e.Kind == UiEventKind.Click)
        {
            int idx = UnpackSegmentIndex(e.StableKey);
            if ((uint)idx < (uint)options.Count && !options[idx].IsDisabled)
            {
                SelectIndex(options, idx);
            }

            return;
        }

        if (e.Kind == UiEventKind.KeyDown)
        {
            int cur = ResolveSelectedIndex(options);
            KeyCode key = (KeyCode)e.KeyCode;
            if (key == KeyCode.Right)
            {
                SelectNextEnabled(options, cur, +1);
            }
            else if (key == KeyCode.Left)
            {
                SelectNextEnabled(options, cur, -1);
            }
            else if (key == KeyCode.Home)
            {
                SelectFirstEnabled(options);
            }
            else if (key == KeyCode.End)
            {
                SelectLastEnabled(options);
            }
        }
    }

    private int ResolveSelectedIndex(IReadOnlyList<SegmentOption>? options)
    {
        if (options is null || options.Count == 0)
        {
            return -1;
        }

        if (SelectedValue is not null || SelectedValueChanged.HasValue)
        {
            for (int i = 0; i < options.Count; i++)
            {
                if (string.Equals(options[i].Value, SelectedValue, StringComparison.Ordinal))
                {
                    return i;
                }
            }
        }

        return Math.Clamp(SelectedIndex, 0, options.Count - 1);
    }

    private void SelectIndex(IReadOnlyList<SegmentOption> options, int index)
    {
        int prev = ResolveSelectedIndex(options);
        if (index == prev && string.Equals(SelectedValue, options[index].Value, StringComparison.Ordinal))
        {
            return;
        }

        if (SelectedIndexChanged.HasValue && index != SelectedIndex)
        {
            SelectedIndexChanged.Invoke(index);
        }

        if (SelectedValueChanged.HasValue)
        {
            SelectedValueChanged.Invoke(options[index].Value);
        }
    }

    private void SelectNextEnabled(IReadOnlyList<SegmentOption> options, int start, int delta)
    {
        int count = options.Count;
        int cursor = start;
        for (int step = 0; step < count; step++)
        {
            cursor = (cursor + delta + count) % count;
            if (!options[cursor].IsDisabled)
            {
                SelectIndex(options, cursor);
                return;
            }
        }
    }

    private void SelectFirstEnabled(IReadOnlyList<SegmentOption> options)
    {
        for (int i = 0; i < options.Count; i++)
        {
            if (!options[i].IsDisabled)
            {
                SelectIndex(options, i);
                return;
            }
        }
    }

    private void SelectLastEnabled(IReadOnlyList<SegmentOption> options)
    {
        for (int i = options.Count - 1; i >= 0; i--)
        {
            if (!options[i].IsDisabled)
            {
                SelectIndex(options, i);
                return;
            }
        }
    }

    private static uint PackSegmentKey(int index) => SegmentKeySalt ^ (uint)(index + 1);

    private static int UnpackSegmentIndex(uint stableKey) => (int)(stableKey ^ SegmentKeySalt) - 1;
}
