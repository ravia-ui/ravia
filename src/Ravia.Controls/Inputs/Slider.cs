using System.Globalization;

namespace Ravia.Controls;

/// <summary>
/// Interactive <see cref="double"/> range slider with GPU-only <see cref="VisualEffect"/> fill scaling and
/// thumb translation (<c>0</c> <c>taffy</c> relayouts during dragging), continuous or stepped snapping,
/// keyboard navigation (<c>Left</c>/<c>Right</c>/<c>Up</c>/<c>Down</c>/<c>PageUp</c>/<c>PageDown</c>/<c>Home</c>/<c>End</c>),
/// and <see cref="AccessibilityRole.Slider"/> semantics (0 B steady-state GC).
/// </summary>
[RaviaStyleTarget("Slider")]
public sealed class Slider : RaviaComponent
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.Slider;

    private const uint TrackKey = 0x534C_4452u; // 'SLDR'
    private const uint ThumbScaleSpringKey = 0x534C_5453u; // 'SLTS'
    private const ushort TrackSlotId = 1;
    private const float ThumbDiameterPt = 20f;
    private const float ThumbHalfPt = ThumbDiameterPt * 0.5f;

    private static readonly SpringConfig ThumbScaleSpring = new(stiffness: 480f, damping: 32f, mass: 1f, positionEpsilon: 0.005f);

    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private float _settledWidth;
    private float _settledHeight;
    private float _trackLeft;
    private bool _dragging;
    private bool _dragChanged;
    private double _dragLastValue;

    /// <summary>Current slider value clamped to [<see cref="Min"/>, <see cref="Max"/>].</summary>
    [Parameter]
    public double Value { get; set; }

    /// <summary>Zero-GC callback invoked whenever the slider value changes (supports <c>@bind-Value</c>).</summary>
    [Parameter]
    public RaviaCallback<double> ValueChanged { get; set; }

    /// <summary>
    /// Optional zero-GC callback invoked once when a user commits a changed value — on <c>PointerUp</c>
    /// after a click-on-track or pointer drag, or immediately on <c>KeyDown</c> step changes.
    /// Never invoked on <c>PointerMove</c> or <c>PointerCancel</c>.
    /// </summary>
    [Parameter]
    public RaviaCallback<double> ValueCommitted { get; set; }

    /// <summary>Minimum allowed value (default <c>0</c>).</summary>
    [Parameter]
    public double Min { get; set; }

    /// <summary>Maximum allowed value (default <c>100</c>).</summary>
    [Parameter]
    public double Max { get; set; } = 100.0;

    /// <summary>Optional quantization step (<c>&lt;= 0</c> = continuous).</summary>
    [Parameter]
    public double Step { get; set; }

    /// <summary>When <c>true</c>, disables pointer and keyboard interaction.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>When <c>true</c>, displays the formatted numeric value beside the track.</summary>
    [Parameter]
    public bool ShowValueLabel { get; set; }

    /// <summary>Optional <see cref="IUtf8SpanFormattable"/> format specifier (default <c>"G4"</c>).</summary>
    [Parameter]
    public string? ValueFormat { get; set; }

    /// <summary>Optional explicit accessibility label.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key for <c>Ravia.Testing</c> and E2E drivers.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant selector matched against stylesheet <c>Slider.variant</c> rules.</summary>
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
        if (TryGetSettledLayoutBox(out LayoutBox settled, TrackKey) && settled.Width > 1f)
        {
            _trackLeft = settled.X;
            _settledWidth = settled.Width;
            _settledHeight = settled.Height;
        }

        ResolveBounds(out double min, out double max);
        double clamped = SanitizeValue(Value, min, max, Step);
        float fraction = max > min ? (float)Math.Clamp((clamped - min) / (max - min), 0.0, 1.0) : 0f;

        float hitH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 32f, ControlMetrics.MinTouchTargetPt);
        InteractionState interaction = Disabled ? default : b.GetInteraction(TrackKey);
        bool focused = interaction.ShowFocusRing;
        bool hovered = interaction.IsHovered;
        StyleConditionFlags conditions = StyleConditionFlagsHelper.FromInteraction(in interaction, Disabled);

        Style structuralOuter = BuildOuterStructuralDefaults();
        StyleOverride localStyle = Style;
        Style outerStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralOuter,
            StyleOverride.None,
            in localStyle,
            StyleVariant,
            PublicClass,
            Unstyled,
            conditions,
            suppressGlobalRules: false,
            attachVisualEffect: !Disabled,
            out StyleOverride resolved);

        if (Disabled || b.IsInteractionSuppressed)
        {
            _dragging = false;
            _dragChanged = false;
        }

        if (Disabled)
        {
            ControlRootStyleHelper.AttachDisabledDim(ref b, ref outerStyle, in resolved);
        }

        uint outerIdx = b.OpenBox(in outerStyle);
        ControlRootStyleHelper.ApplyChannels(ref b, outerIdx, in resolved);

        // Unclipped hit container holding clipped 4pt pill track and unclipped sibling 20pt circular thumb.
        Style hitStyle = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(60f),
            Height = Dimension.Px(hitH),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            Padding = new Edges(0f, ThumbHalfPt, 0f, ThumbHalfPt),
        };

        InteractionFlags flags = Disabled ? InteractionPresets.None : InteractionPresets.Drag;

        uint hitIdx = b.OpenBox(
            in hitStyle,
            selfId.Value,
            TrackKey,
            flags,
            Disabled ? ElementNode.NoEventSlot : ElementNode.SimpleEventSlot);
        b.RegisterLayoutSettleWaiter(selfId, hitIdx, _settledWidth, _settledHeight, TrackKey);
        b.SetAccessibilityRole(hitIdx, selfId.Value, TrackKey, AccessibilityRole.Slider);
        b.SetAccessibilityState(hitIdx, selfId.Value, TrackKey, Disabled ? AccessibilityStates.Disabled : AccessibilityStates.None);
        if (!string.IsNullOrEmpty(AriaLabel))
        {
            b.SetAccessibilityLabel(hitIdx, selfId.Value, TrackKey, AriaLabel);
        }

        b.SetTestId(hitIdx, selfId.Value, TrackKey, TestId);

        Span<byte> formattedBuf = stackalloc byte[64];
        int formattedLen = FormatValueUtf8(clamped, ValueFormat, formattedBuf);
        b.SetAccessibilityValue(hitIdx, selfId.Value, TrackKey, formattedBuf[..formattedLen]);

        // Sibling 1: clipped 4pt pill track with GPU ScaleX active fill (0 taffy relayouts).
        Style trackStyle = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            Height = Dimension.Px(4f),
            BorderRadius = Corners.All(2f),
            Background = ColorToken.FromTheme(ThemeColorId.BorderStrong),
            Overflow = OverflowMode.Clip,
            OverflowY = OverflowAxis.Clip,
        };
        _ = b.OpenBox(in trackStyle);

        Style fillStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            BorderRadius = Corners.All(2f),
            Background = ColorToken.FromTheme(ThemeColorId.Accent),
        };
        var fillFx = new VisualEffect(0f, 0f, fraction, 1f, 1f, 0f, originX: 0f, originY: 0.5f);
        b.AttachVisualEffect(ref fillStyle, in fillFx);
        _ = b.Box(in fillStyle);
        b.CloseBox();

        // Sibling 2: unclipped circular thumb positioned via GPU TranslateX (0 taffy relayouts).
        float usableWidth = MathF.Max(0f, _settledWidth - ThumbDiameterPt);
        float thumbX = fraction * usableWidth;
        float thumbTop = MathF.Max(0f, (hitH - ThumbDiameterPt) * 0.5f);
        float targetScale = _dragging ? 1.15f : (hovered ? 1.06f : 1f);
        float thumbScale = b.UseSpring(selfId, ThumbScaleSpringKey, targetScale, in ThumbScaleSpring, out _);

        Style thumbStyle = global::Ravia.Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(thumbTop, float.NaN, float.NaN, 0f),
            Width = Dimension.Px(ThumbDiameterPt),
            Height = Dimension.Px(ThumbDiameterPt),
            BorderRadius = Corners.All(ThumbHalfPt),
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
            BorderWidth = focused ? 2.5f : 2f,
            BorderColor = ColorToken.FromTheme(focused ? ThemeColorId.FocusRing : ThemeColorId.Accent),
            ShadowBlur = 6f,
            ShadowOffsetY = 2f,
            ShadowColor = ColorToken.FromTheme(ThemeColorId.Shadow),
        };
        var thumbFx = new VisualEffect(thumbX, 0f, thumbScale, thumbScale, 1f);
        b.AttachVisualEffect(ref thumbStyle, in thumbFx);
        _ = b.Box(in thumbStyle);

        b.CloseBox(); // hit container

        if (ShowValueLabel)
        {
            Style valueStyle = global::Ravia.Style.Default with
            {
                FontSize = 13f,
                FontWeight = 500,
                MinWidth = Dimension.Px(36f),
                TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
                Flags = StyleFlags.TextNoWrap,
                FlexShrink = 0f,
            };
            ControlRootStyleHelper.ApplyTextTypography(ref valueStyle, in outerStyle, in resolved);
            uint valIdx = b.Text(in valueStyle, formattedBuf[..formattedLen]);
            ControlRootStyleHelper.ApplyLabelNodeExt(ref b, valIdx, in resolved);
        }

        b.CloseBox();
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        _dragging = false;
        _dragChanged = false;
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId == ElementNode.SimpleEventSlot)
        {
            base.DispatchEvent(slotId, in e);
            return;
        }

        if (Disabled)
        {
            _dragging = false;
            _dragChanged = false;
            return;
        }

        if (slotId == TrackSlotId)
        {
            OnEvent(in e);
        }
    }

    /// <inheritdoc />
    protected override void OnEvent(in UiEvent e)
    {
        if (Disabled)
        {
            _dragging = false;
            _dragChanged = false;
            return;
        }

        if (e.StableKey != TrackKey && e.StableKey != 0u)
        {
            return;
        }

        switch (e.Kind)
        {
            case UiEventKind.PointerDown:
                _dragging = true;
                _dragChanged = false;
                _dragLastValue = Value;
                UpdateFromPointerX(e.PointerX);
                StateHasChanged();
                break;

            case UiEventKind.PointerMove:
                if (_dragging)
                {
                    UpdateFromPointerX(e.PointerX);
                }

                break;

            case UiEventKind.PointerUp:
                if (_dragging)
                {
                    if (!e.IsRepeat)
                    {
                        UpdateFromPointerX(e.PointerX);
                    }

                    bool shouldCommit = _dragChanged;
                    double committedValue = _dragLastValue;
                    _dragging = false;
                    _dragChanged = false;
                    StateHasChanged();
                    if (shouldCommit)
                    {
                        ValueCommitted.Invoke(committedValue);
                    }
                }

                break;

            case UiEventKind.PointerCancel:
                if (_dragging)
                {
                    _dragging = false;
                    _dragChanged = false;
                    StateHasChanged();
                }

                break;

            case UiEventKind.KeyDown:
                HandleKeyDown((KeyCode)e.KeyCode);
                break;
        }
    }

    private static Style BuildOuterStructuralDefaults() =>
        global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            GapColumn = 10f,
            MinWidth = Dimension.Px(80f),
        };

    private void UpdateFromPointerX(float pointerX)
    {
        if (TryGetSettledLayoutBox(out LayoutBox settled, TrackKey) && settled.Width > 1f)
        {
            _trackLeft = settled.X;
            _settledWidth = settled.Width;
            _settledHeight = settled.Height;
        }

        float usableWidth = _settledWidth - ThumbDiameterPt;
        if (usableWidth <= 1f || !float.IsFinite(pointerX))
        {
            return;
        }

        ResolveBounds(out double min, out double max);
        if (max <= min)
        {
            return;
        }

        double fraction = Math.Clamp((pointerX - (_trackLeft + ThumbHalfPt)) / usableWidth, 0.0, 1.0);
        double next = SanitizeValue(min + (fraction * (max - min)), min, max, Step);
        if (CommitIfChanged(next, trackDrag: _dragging))
        {
            _dragChanged = true;
            _dragLastValue = next;
        }
    }

    private void HandleKeyDown(KeyCode key)
    {
        ResolveBounds(out double min, out double max);
        double current = SanitizeValue(Value, min, max, Step);
        double step = double.IsFinite(Step) && Step > 0.0 ? Step : (max - min) / 100.0;
        double pageStep = double.IsFinite(Step) && Step > 0.0 ? step * 10.0 : (max - min) * 0.1;

        double next;
        switch (key)
        {
            case KeyCode.Left:
            case KeyCode.Down:
                next = SanitizeValue(current - step, min, max, Step);
                break;
            case KeyCode.Right:
            case KeyCode.Up:
                next = SanitizeValue(current + step, min, max, Step);
                break;
            case KeyCode.PageDown:
                next = SanitizeValue(current - pageStep, min, max, Step);
                break;
            case KeyCode.PageUp:
                next = SanitizeValue(current + pageStep, min, max, Step);
                break;
            case KeyCode.Home:
                next = min;
                break;
            case KeyCode.End:
                next = max;
                break;
            default:
                return;
        }

        if (CommitIfChanged(next, trackDrag: false))
        {
            ValueCommitted.Invoke(next);
        }
    }

    private bool CommitIfChanged(double next, bool trackDrag)
    {
        double baseline = trackDrag && _dragChanged ? _dragLastValue : Value;
        if (Math.Abs(next - baseline) > 1e-12 || !double.IsFinite(baseline))
        {
            ValueChanged.Invoke(next);
            return true;
        }

        return false;
    }

    private void ResolveBounds(out double min, out double max)
    {
        min = double.IsFinite(Min) ? Min : 0.0;
        max = double.IsFinite(Max) ? Max : min + 100.0;
        if (max < min)
        {
            max = min;
        }
    }

    internal static double SanitizeValue(double raw, double min, double max, double step)
    {
        if (!double.IsFinite(raw))
        {
            return min;
        }

        double clamped = Math.Clamp(raw, min, max);
        if (double.IsFinite(step) && step > 0.0)
        {
            double steps = Math.Round((clamped - min) / step, MidpointRounding.AwayFromZero);
            clamped = Math.Clamp(min + (steps * step), min, max);
            // Eliminate binary floating-point dust on common decimal steps (e.g. 0.1, 0.25, 1).
            clamped = Math.Round(clamped, 10, MidpointRounding.AwayFromZero);
            clamped = Math.Clamp(clamped, min, max);
        }

        return clamped;
    }

    internal static int FormatValueUtf8(double value, string? format, Span<byte> destination)
    {
        ReadOnlySpan<char> fmt = string.IsNullOrEmpty(format) ? "G4".AsSpan() : format.AsSpan();
        try
        {
            if (value.TryFormat(destination, out int written, fmt, CultureInfo.InvariantCulture))
            {
                return written;
            }
        }
        catch (FormatException)
        {
            // Fall through to safe invariant format on invalid caller format specifier.
        }

        return value.TryFormat(destination, out int fallback, "G4".AsSpan(), CultureInfo.InvariantCulture)
            ? fallback
            : 0;
    }
}
