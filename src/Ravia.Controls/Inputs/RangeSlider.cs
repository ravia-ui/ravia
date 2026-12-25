namespace Ravia.Controls;

/// <summary>
/// Immutable numeric range committed by <see cref="RangeSlider"/>.
/// </summary>
/// <param name="Start">Lower bound value.</param>
/// <param name="End">Upper bound value (<c>&gt;= Start</c>).</param>
public readonly record struct DoubleRange(double Start, double End);

/// <summary>
/// Dual-thumb interactive range slider with a single focusable <see cref="AccessibilityRole.Slider"/> track,
/// GPU-only <see cref="VisualEffect"/> active fill (<c>TranslateX</c> + <c>ScaleX</c>, <c>originX = 0</c>)
/// and visual circular thumbs (<c>0</c> <c>taffy</c> relayouts during drag, <c>0</c> interactive overlap),
/// <see cref="MinSpan"/> enforcement, deferred <c>Start == End</c> directional thumb lock (eliminating drag
/// deadlock), keyboard active-thumb switching (<c>Space</c>/<c>Enter</c>), and exact RTL mirroring
/// (0 B steady-state GC).
/// </summary>
[RaviaStyleTarget("RangeSlider")]
public sealed class RangeSlider : RaviaComponent
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.RangeSlider;

    private const uint TrackKey = 0x5247_534Cu; // 'RGSL'
    private const uint StartThumbSpringKey = 0x5247_5354u; // 'RGST'
    private const uint EndThumbSpringKey = 0x5247_4554u; // 'RGET'
    private const ushort TrackSlotId = 1;
    private const float ThumbDiameterPt = 20f;
    private const float ThumbHalfPt = ThumbDiameterPt * 0.5f;

    private static readonly SpringConfig ThumbScaleSpring = new(stiffness: 480f, damping: 32f, mass: 1f, positionEpsilon: 0.005f);

    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private float _settledWidth;
    private float _settledHeight;
    private float _trackLeft;
    private bool _lastIsRtl;
    private bool _dragging;
    private bool _dragChanged;
    private bool _pendingThumbLock;
    private float _pendingDownPointerX;
    private ActiveThumb _activeThumb = ActiveThumb.Start;
    private double _dragLastStart;
    private double _dragLastEnd;

    private enum ActiveThumb : byte
    {
        Start = 0,
        End = 1,
    }

    /// <summary>Lower range value clamped to [<see cref="Min"/>, <see cref="End"/> - <see cref="MinSpan"/>].</summary>
    [Parameter]
    public double Start { get; set; }

    /// <summary>Zero-GC callback invoked whenever <see cref="Start"/> changes (supports <c>@bind-Start</c>).</summary>
    [Parameter]
    public RaviaCallback<double> StartChanged { get; set; }

    /// <summary>Upper range value clamped to [<see cref="Start"/> + <see cref="MinSpan"/>, <see cref="Max"/>].</summary>
    [Parameter]
    public double End { get; set; } = 100.0;

    /// <summary>Zero-GC callback invoked whenever <see cref="End"/> changes (supports <c>@bind-End</c>).</summary>
    [Parameter]
    public RaviaCallback<double> EndChanged { get; set; }

    /// <summary>
    /// Optional zero-GC callback invoked once when a changed range is committed — on <c>PointerUp</c>
    /// after dragging or on <c>KeyDown</c> step changes. Never invoked on <c>PointerMove</c> or <c>PointerCancel</c>.
    /// </summary>
    [Parameter]
    public RaviaCallback<DoubleRange> RangeCommitted { get; set; }

    /// <summary>Minimum allowed value (default <c>0</c>).</summary>
    [Parameter]
    public double Min { get; set; }

    /// <summary>Maximum allowed value (default <c>100</c>).</summary>
    [Parameter]
    public double Max { get; set; } = 100.0;

    /// <summary>Optional quantization step (<c>&lt;= 0</c> = continuous).</summary>
    [Parameter]
    public double Step { get; set; }

    /// <summary>Minimum allowed separation between <see cref="Start"/> and <see cref="End"/> (default <c>0</c>).</summary>
    [Parameter]
    public double MinSpan { get; set; }

    /// <summary>When <c>true</c>, disables pointer and keyboard interaction.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>When <c>true</c>, displays the formatted <c>"{start} – {end}"</c> label beside the track.</summary>
    [Parameter]
    public bool ShowValueLabels { get; set; }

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

    /// <summary>Optional named style variant selector matched against stylesheet <c>RangeSlider.variant</c> rules.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class identifier bound from <c>Class="..."</c> by <c>Ravia.Compiler</c>.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips visual defaults and application stylesheet rules while preserving structure, focus, semantics, and local <see cref="Style"/> overrides.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <summary>True when keyboard focus/steps currently target the upper (<see cref="End"/>) thumb.</summary>
    public bool IsEndThumbActive => _activeThumb == ActiveThumb.End;

    /// <summary>Latest computed GPU fill <c>TranslateX</c> offset (for verification and diagnostics).</summary>
    public float LastFillTranslateX { get; private set; }

    /// <summary>Latest computed GPU fill <c>ScaleX</c> factor (for verification and diagnostics).</summary>
    public float LastFillScaleX { get; private set; }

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
        _lastIsRtl = b.IsRtl;
        if (TryGetSettledLayoutBox(out LayoutBox settled, TrackKey) && settled.Width > 1f)
        {
            _trackLeft = settled.X;
            _settledWidth = settled.Width;
            _settledHeight = settled.Height;
        }

        ResolveNormalizedRange(out double min, out double max, out double minSpan, out double clampedStart, out double clampedEnd);
        _ = minSpan;
        float fStart = max > min ? (float)Math.Clamp((clampedStart - min) / (max - min), 0.0, 1.0) : 0f;
        float fEnd = max > min ? (float)Math.Clamp((clampedEnd - min) / (max - min), 0.0, 1.0) : 0f;
        float spanFrac = MathF.Max(0f, fEnd - fStart);

        float hitH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 32f, ControlMetrics.MinTouchTargetPt);
        InteractionState trackInteraction = Disabled ? default : b.GetInteraction(TrackKey);
        bool focused = trackInteraction.ShowFocusRing;
        bool hovered = trackInteraction.IsHovered;
        StyleConditionFlags conditions = StyleConditionFlagsHelper.FromInteraction(in trackInteraction, Disabled);

        Style structuralOuter = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            GapColumn = 10f,
            MinWidth = Dimension.Px(120f),
        };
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

        if (Disabled)
        {
            ControlRootStyleHelper.AttachDisabledDim(ref b, ref outerStyle, in resolved);
        }

        uint outerIdx = b.OpenBox(in outerStyle);
        ControlRootStyleHelper.ApplyChannels(ref b, outerIdx, in resolved);

        Style hitStyle = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(80f),
            Height = Dimension.Px(hitH),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            Padding = new Edges(0f, ThumbHalfPt, 0f, ThumbHalfPt),
        };

        InteractionFlags flags = Disabled
            ? InteractionFlags.None
            : InteractionFlags.PointerCapture |
              InteractionFlags.PointerMove |
              InteractionFlags.Focusable |
              InteractionFlags.KeyInput |
              InteractionFlags.Hoverable;

        uint hitIdx = b.OpenBox(
            in hitStyle,
            selfId.Value,
            TrackKey,
            flags,
            Disabled ? ElementNode.NoEventSlot : TrackSlotId);
        b.RegisterLayoutSettleWaiter(selfId, hitIdx, _settledWidth, _settledHeight, TrackKey);
        b.SetAccessibilityRole(hitIdx, selfId.Value, TrackKey, AccessibilityRole.Slider);
        b.SetAccessibilityState(hitIdx, selfId.Value, TrackKey, Disabled ? AccessibilityStates.Disabled : AccessibilityStates.None);
        if (!string.IsNullOrEmpty(AriaLabel))
        {
            b.SetAccessibilityLabel(hitIdx, selfId.Value, TrackKey, AriaLabel);
        }

        b.SetTestId(hitIdx, selfId.Value, TrackKey, TestId);

        Span<byte> formattedBuf = stackalloc byte[96];
        int formattedLen = FormatRangeUtf8(clampedStart, clampedEnd, ValueFormat, formattedBuf);
        b.SetAccessibilityValue(hitIdx, selfId.Value, TrackKey, formattedBuf[..formattedLen]);

        float usableWidth = MathF.Max(0f, _settledWidth - ThumbDiameterPt);
        float fillTranslateX = _lastIsRtl
            ? (1f - fEnd) * usableWidth
            : fStart * usableWidth;
        float startThumbX = _lastIsRtl
            ? (1f - fStart) * usableWidth
            : fStart * usableWidth;
        float endThumbX = _lastIsRtl
            ? (1f - fEnd) * usableWidth
            : fEnd * usableWidth;

        LastFillTranslateX = fillTranslateX;
        LastFillScaleX = spanFrac;

        // Sibling 1: clipped 4pt track with GPU TranslateX + ScaleX (originX: 0f) active fill (0 taffy relayouts).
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
        var fillFx = new VisualEffect(fillTranslateX, 0f, spanFrac, 1f, 1f, 0f, originX: 0f, originY: 0.5f);
        b.AttachVisualEffect(ref fillStyle, in fillFx);
        _ = b.Box(in fillStyle);
        b.CloseBox(); // track

        // Siblings 2 & 3: visual-only circular thumbs positioned via GPU TranslateX (InteractionFlags.None -> 0 overlap).
        float thumbTop = MathF.Max(0f, (hitH - ThumbDiameterPt) * 0.5f);
        bool startActive = _activeThumb == ActiveThumb.Start;
        bool endActive = _activeThumb == ActiveThumb.End;

        float startTargetScale = (_dragging && !_pendingThumbLock && startActive) ? 1.15f : (hovered ? 1.06f : 1f);
        float endTargetScale = (_dragging && !_pendingThumbLock && endActive) ? 1.15f : (hovered ? 1.06f : 1f);
        float startScale = b.UseSpring(selfId, StartThumbSpringKey, startTargetScale, in ThumbScaleSpring, out _);
        float endScale = b.UseSpring(selfId, EndThumbSpringKey, endTargetScale, in ThumbScaleSpring, out _);

        EmitVisualThumb(ref b, thumbTop, startThumbX, startScale, focused && startActive);
        EmitVisualThumb(ref b, thumbTop, endThumbX, endScale, focused && endActive);

        b.CloseBox(); // hit container

        if (ShowValueLabels)
        {
            Style valueStyle = global::Ravia.Style.Default with
            {
                FontSize = 13f,
                FontWeight = 500,
                MinWidth = Dimension.Px(68f),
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
        _pendingThumbLock = false;
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (Disabled || slotId != TrackSlotId)
        {
            if (Disabled)
            {
                _dragging = false;
                _dragChanged = false;
                _pendingThumbLock = false;
            }

            return;
        }

        switch (e.Kind)
        {
            case UiEventKind.PointerDown:
                HandlePointerDown(e.PointerX);
                break;

            case UiEventKind.PointerMove:
                if (_dragging)
                {
                    HandlePointerMove(e.PointerX);
                }

                break;

            case UiEventKind.PointerUp:
                if (_dragging)
                {
                    if (!_pendingThumbLock)
                    {
                        UpdateLockedThumbFromPointer(e.PointerX);
                    }

                    bool shouldCommit = _dragChanged;
                    var committed = new DoubleRange(_dragLastStart, _dragLastEnd);
                    _dragging = false;
                    _dragChanged = false;
                    _pendingThumbLock = false;
                    StateHasChanged();
                    if (shouldCommit)
                    {
                        RangeCommitted.Invoke(committed);
                    }
                }

                break;

            case UiEventKind.PointerCancel:
                if (_dragging)
                {
                    _dragging = false;
                    _dragChanged = false;
                    _pendingThumbLock = false;
                    StateHasChanged();
                }

                break;

            case UiEventKind.KeyDown:
                HandleKeyDown((KeyCode)e.KeyCode, (e.ModifierFlags & KeyModifiers.Shift) != 0);
                break;
        }
    }

    private void HandlePointerDown(float pointerX)
    {
        RefreshSettledTrack();
        ResolveNormalizedRange(out double min, out double max, out _, out double curStart, out double curEnd);

        _dragging = true;
        _dragChanged = false;
        _dragLastStart = curStart;
        _dragLastEnd = curEnd;
        _pendingThumbLock = false;

        if (!TryPointerXToValue(pointerX, min, max, out double pointerVal))
        {
            StateHasChanged();
            return;
        }

        if (Math.Abs(curEnd - curStart) <= 1e-9)
        {
            // Collapsed thumbs (Start == End, MinSpan == 0): choose directionally if pointer is clearly
            // to one side, otherwise defer locking until first non-zero PointerMove delta (zero deadlock).
            double epsilon = (max - min) * 0.005;
            if (pointerVal < curStart - epsilon && curStart > min)
            {
                _activeThumb = ActiveThumb.Start;
                UpdateLockedThumbFromPointer(pointerX);
            }
            else if (pointerVal > curEnd + epsilon && curEnd < max)
            {
                _activeThumb = ActiveThumb.End;
                UpdateLockedThumbFromPointer(pointerX);
            }
            else
            {
                _pendingThumbLock = true;
                _pendingDownPointerX = pointerX;
            }
        }
        else
        {
            double distStart = Math.Abs(pointerVal - curStart);
            double distEnd = Math.Abs(pointerVal - curEnd);
            _activeThumb = distStart <= distEnd ? ActiveThumb.Start : ActiveThumb.End;
            UpdateLockedThumbFromPointer(pointerX);
        }

        StateHasChanged();
    }

    private void HandlePointerMove(float pointerX)
    {
        if (!float.IsFinite(pointerX))
        {
            return;
        }

        if (_pendingThumbLock)
        {
            float dx = pointerX - _pendingDownPointerX;
            if (MathF.Abs(dx) < 0.5f)
            {
                return;
            }

            ResolveNormalizedRange(out double min, out double max, out _, out double curStart, out double curEnd);
            bool movingLower = _lastIsRtl ? dx > 0f : dx < 0f;
            if (movingLower)
            {
                _activeThumb = curStart > min ? ActiveThumb.Start : ActiveThumb.End;
            }
            else
            {
                _activeThumb = curEnd < max ? ActiveThumb.End : ActiveThumb.Start;
            }

            _pendingThumbLock = false;
        }

        UpdateLockedThumbFromPointer(pointerX);
    }

    private void UpdateLockedThumbFromPointer(float pointerX)
    {
        RefreshSettledTrack();
        ResolveNormalizedRange(out double min, out double max, out double minSpan, out double curStart, out double curEnd);
        if (!TryPointerXToValue(pointerX, min, max, out double pointerVal))
        {
            return;
        }

        double baseStart = _dragChanged ? _dragLastStart : curStart;
        double baseEnd = _dragChanged ? _dragLastEnd : curEnd;

        if (_activeThumb == ActiveThumb.Start)
        {
            double upperLimit = Math.Max(min, baseEnd - minSpan);
            double nextStart = QuantizeWithin(pointerVal, min, max, Step, min, upperLimit);

            if (Math.Abs(nextStart - baseStart) > 1e-12)
            {
                _dragLastStart = nextStart;
                _dragLastEnd = baseEnd;
                _dragChanged = true;
                StartChanged.Invoke(nextStart);
            }
        }
        else
        {
            double lowerLimit = Math.Min(max, baseStart + minSpan);
            double nextEnd = QuantizeWithin(pointerVal, min, max, Step, lowerLimit, max);

            if (Math.Abs(nextEnd - baseEnd) > 1e-12)
            {
                _dragLastStart = baseStart;
                _dragLastEnd = nextEnd;
                _dragChanged = true;
                EndChanged.Invoke(nextEnd);
            }
        }
    }

    private void HandleKeyDown(KeyCode key, bool shift)
    {
        if (key is KeyCode.Space or KeyCode.Enter)
        {
            _activeThumb = _activeThumb == ActiveThumb.Start ? ActiveThumb.End : ActiveThumb.Start;
            StateHasChanged();
            return;
        }

        ResolveNormalizedRange(out double min, out double max, out double minSpan, out double curStart, out double curEnd);
        double baseStep = double.IsFinite(Step) && Step > 0.0 ? Step : (max - min) / 100.0;
        double step = shift ? baseStep * 10.0 : baseStep;
        double pageStep = double.IsFinite(Step) && Step > 0.0 ? baseStep * 10.0 : (max - min) * 0.1;

        double current = _activeThumb == ActiveThumb.Start ? curStart : curEnd;
        double lower = _activeThumb == ActiveThumb.Start ? min : Math.Min(max, curStart + minSpan);
        double upper = _activeThumb == ActiveThumb.Start ? Math.Max(min, curEnd - minSpan) : max;

        int rightSign = _lastIsRtl ? -1 : +1;
        double rawNext;
        switch (key)
        {
            case KeyCode.Right:
                rawNext = current + (rightSign * step);
                break;
            case KeyCode.Left:
                rawNext = current - (rightSign * step);
                break;
            case KeyCode.Up:
                rawNext = current + step;
                break;
            case KeyCode.Down:
                rawNext = current - step;
                break;
            case KeyCode.PageUp:
                rawNext = current + pageStep;
                break;
            case KeyCode.PageDown:
                rawNext = current - pageStep;
                break;
            case KeyCode.Home:
                rawNext = lower;
                break;
            case KeyCode.End:
                rawNext = upper;
                break;
            default:
                return;
        }

        double clamped = QuantizeWithin(rawNext, min, max, Step, lower, upper);

        if (_activeThumb == ActiveThumb.Start)
        {
            if (Math.Abs(clamped - curStart) > 1e-12)
            {
                StartChanged.Invoke(clamped);
                RangeCommitted.Invoke(new DoubleRange(clamped, curEnd));
            }
        }
        else
        {
            if (Math.Abs(clamped - curEnd) > 1e-12)
            {
                EndChanged.Invoke(clamped);
                RangeCommitted.Invoke(new DoubleRange(curStart, clamped));
            }
        }
    }

    /// <summary>
    /// Snaps <paramref name="value"/> to the <c>(min, max, step)</c> grid (shared by pointer drag and keyboard), then
    /// enforces <c>[lower, upper]</c> by stepping inward to the nearest in-bounds grid step, clamping only when no
    /// grid step fits (e.g. <c>MinSpan</c> not a multiple of <c>Step</c>).
    /// </summary>
    public static double QuantizeWithin(double value, double min, double max, double step, double lower, double upper)
    {
        if (upper < lower)
        {
            upper = lower;
        }

        double clampedRaw = Math.Clamp(double.IsFinite(value) ? value : lower, lower, upper);
        double snapped = Slider.SanitizeValue(clampedRaw, min, max, step);
        if (!double.IsFinite(step) || step <= 0.0)
        {
            return Math.Clamp(snapped, lower, upper);
        }

        const double Epsilon = 1e-9;
        if (snapped < lower - Epsilon)
        {
            double up = min + (Math.Ceiling(((lower - min) / step) - Epsilon) * step);
            snapped = up <= upper + Epsilon ? up : lower;
        }
        else if (snapped > upper + Epsilon)
        {
            double down = min + (Math.Floor(((upper - min) / step) + Epsilon) * step);
            snapped = down >= lower - Epsilon ? down : upper;
        }

        return Math.Clamp(snapped, lower, upper);
    }

    private void RefreshSettledTrack()
    {
        if (TryGetSettledLayoutBox(out LayoutBox settled, TrackKey) && settled.Width > 1f)
        {
            _trackLeft = settled.X;
            _settledWidth = settled.Width;
            _settledHeight = settled.Height;
        }
    }

    private bool TryPointerXToValue(float pointerX, double min, double max, out double value)
    {
        float usableWidth = _settledWidth - ThumbDiameterPt;
        if (usableWidth <= 1f || !float.IsFinite(pointerX) || max <= min)
        {
            value = min;
            return false;
        }

        double rawFrac = Math.Clamp((pointerX - (_trackLeft + ThumbHalfPt)) / usableWidth, 0.0, 1.0);
        double logicalFrac = _lastIsRtl ? 1.0 - rawFrac : rawFrac;
        value = min + (logicalFrac * (max - min));
        return true;
    }

    private void ResolveNormalizedRange(
        out double min,
        out double max,
        out double minSpan,
        out double clampedStart,
        out double clampedEnd)
    {
        min = double.IsFinite(Min) ? Min : 0.0;
        max = double.IsFinite(Max) ? Max : min + 100.0;
        if (max < min)
        {
            max = min;
        }

        minSpan = double.IsFinite(MinSpan) && MinSpan > 0.0
            ? Math.Min(MinSpan, max - min)
            : 0.0;

        clampedStart = Slider.SanitizeValue(Start, min, max, Step);
        clampedEnd = Slider.SanitizeValue(End, min, max, Step);
        if (clampedEnd < clampedStart + minSpan)
        {
            clampedEnd = Math.Min(max, clampedStart + minSpan);
            if (clampedEnd - clampedStart < minSpan)
            {
                clampedStart = Math.Max(min, clampedEnd - minSpan);
            }
        }
    }

    private static void EmitVisualThumb(
        scoped ref FrameBuilder b,
        float thumbTop,
        float thumbX,
        float thumbScale,
        bool showFocusRing)
    {
        Style thumbStyle = global::Ravia.Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(thumbTop, float.NaN, float.NaN, 0f),
            Width = Dimension.Px(ThumbDiameterPt),
            Height = Dimension.Px(ThumbDiameterPt),
            BorderRadius = Corners.All(ThumbHalfPt),
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
            BorderWidth = showFocusRing ? 2.5f : 2f,
            BorderColor = ColorToken.FromTheme(showFocusRing ? ThemeColorId.FocusRing : ThemeColorId.Accent),
            ShadowBlur = 6f,
            ShadowOffsetY = 2f,
            ShadowColor = ColorToken.FromTheme(ThemeColorId.Shadow),
        };
        var thumbFx = new VisualEffect(thumbX, 0f, thumbScale, thumbScale, 1f);
        b.AttachVisualEffect(ref thumbStyle, in thumbFx);
        _ = b.Box(in thumbStyle);
    }

    private static int FormatRangeUtf8(double start, double end, string? format, Span<byte> destination)
    {
        int len = Slider.FormatValueUtf8(start, format, destination);
        ReadOnlySpan<byte> sep = " – "u8;
        if (len + sep.Length < destination.Length)
        {
            sep.CopyTo(destination[len..]);
            len += sep.Length;
            len += Slider.FormatValueUtf8(end, format, destination[len..]);
        }

        return len;
    }
}
