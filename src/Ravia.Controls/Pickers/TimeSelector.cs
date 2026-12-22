namespace Ravia.Controls;

/// <summary>
/// Reusable zero-GC <see cref="TimeOnly"/> selector with hour, minute, and optional second stepper columns,
/// optional 12-hour <c>AM</c>/<c>PM</c> toggle (<c>00:xx -&gt; 12:xx AM</c>, <c>12:xx -&gt; 12:xx PM</c>),
/// non-multiple <see cref="MinuteStep"/> up/down snapping with hour carry/borrow, <see cref="MinTime"/> /
/// <see cref="MaxTime"/> clamping, <see cref="AccessibilityRole.SpinButton"/> keyboard stepping
/// (<c>Up</c>/<c>Down</c>/<c>PageUp</c>/<c>PageDown</c>), and Touch-sized <c>&gt;= 44×44 pt</c> targets.
/// </summary>
public sealed class TimeSelector : RaviaComponent
{
    private const uint RootKey = 0x544D_534Cu; // 'TMSL'
    private const uint HourUpKey = 0x544D_4855u; // 'TMHU'
    private const uint HourDownKey = 0x544D_4844u; // 'TMHD'
    private const uint HourSpinKey = 0x544D_4853u; // 'TMHS'
    private const uint MinUpKey = 0x544D_4D55u; // 'TMMU'
    private const uint MinDownKey = 0x544D_4D44u; // 'TMMD'
    private const uint MinSpinKey = 0x544D_4D53u; // 'TMMS'
    private const uint SecUpKey = 0x544D_5355u; // 'TMSU'
    private const uint SecDownKey = 0x544D_5344u; // 'TMSD'
    private const uint SecSpinKey = 0x544D_5353u; // 'TMSS'
    private const uint PeriodKey = 0x544D_5044u; // 'TMPD'

    private const ushort HourUpSlotId = 1;
    private const ushort HourDownSlotId = 2;
    private const ushort HourSpinSlotId = 3;
    private const ushort MinUpSlotId = 4;
    private const ushort MinDownSlotId = 5;
    private const ushort MinSpinSlotId = 6;
    private const ushort SecUpSlotId = 7;
    private const ushort SecDownSlotId = 8;
    private const ushort SecSpinSlotId = 9;
    private const ushort PeriodSlotId = 10;
    private const float CaptionHeightPt = 16f;
    private const float ColumnGapRowPt = 4f;

    private static readonly byte[][] TwoDigitUtf8 = BuildTwoDigitTable();
    private static readonly byte[][] SingleDigitPendingUtf8 = BuildSingleDigitPendingTable();

    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private ushort _editingSlotId;
    private sbyte _editDigitCount;
    private byte _editAccumValue;

    /// <summary>Currently selected time of day.</summary>
    [Parameter]
    public TimeOnly Value { get; set; }

    /// <summary>Zero-GC callback invoked when time changes (supports <c>@bind-Value</c>).</summary>
    [Parameter]
    public RaviaCallback<TimeOnly> ValueChanged { get; set; }

    /// <summary>Optional inclusive minimum selectable time.</summary>
    [Parameter]
    public TimeOnly? MinTime { get; set; }

    /// <summary>Optional inclusive maximum selectable time.</summary>
    [Parameter]
    public TimeOnly? MaxTime { get; set; }

    /// <summary>Minute increment/decrement step (<c>1..60</c>, default <c>1</c>). Non-multiples snap up on <c>+</c> and down on <c>-</c>.</summary>
    [Parameter]
    public int MinuteStep { get; set; } = 1;

    /// <summary>When <c>true</c> (default), renders 24-hour (<c>00..23</c>) hours; when <c>false</c>, renders 12-hour (<c>01..12</c>) + <c>AM</c>/<c>PM</c> toggle.</summary>
    [Parameter]
    public bool Use24Hour { get; set; } = true;

    /// <summary>When <c>true</c>, displays a seconds stepper column.</summary>
    [Parameter]
    public bool ShowSeconds { get; set; }

    /// <summary>When <c>true</c>, disables all interactive controls.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>Optional explicit accessibility label.</summary>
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
        TimeOnly current = ClampTime(Value, MinTime, MaxTime);
        float stepBtnH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 30f, ControlMetrics.MinTouchTargetPt);
        float valBoxH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 36f, ControlMetrics.MinTouchTargetPt);
        float colW = ControlMetrics.ResolveMinWidth(_viewport.InputModality, 52f, ControlMetrics.MinTouchTargetPt);
        float valueRowTopOffset = CaptionHeightPt + ColumnGapRowPt + stepBtnH + ColumnGapRowPt;

        Style rootStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.FlexStart,
            JustifyContent = JustifyContent.Center,
            GapColumn = 8f,
            Padding = new Edges(12f, 12f, 12f, 12f),
            BorderRadius = Corners.All(10f),
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
        };
        Style.ApplyTo(ref rootStyle);

        if (Disabled)
        {
            var dimFx = new VisualEffect(0f, 0f, 1f, 1f, 0.55f);
            b.AttachVisualEffect(ref rootStyle, in dimFx);
        }

        uint rootIdx = b.OpenBox(in rootStyle, selfId.Value, RootKey);
        if (!string.IsNullOrEmpty(AriaLabel))
        {
            b.SetAccessibilityLabel(rootIdx, selfId.Value, RootKey, AriaLabel);
        }

        b.SetTestId(rootIdx, selfId.Value, RootKey, TestId);

        int displayHour = Use24Hour ? current.Hour : Format12Hour(current.Hour);
        RenderSpinColumn(
            ref b,
            selfId,
            "Hour"u8,
            ResolveDisplayedSpinUtf8(HourSpinSlotId, displayHour),
            TwoDigitUtf8[Math.Clamp(displayHour, 0, 59)],
            HourUpKey,
            HourUpSlotId,
            HourSpinKey,
            HourSpinSlotId,
            HourDownKey,
            HourDownSlotId,
            "Increment hour",
            "Decrement hour",
            "Hour",
            colW,
            stepBtnH,
            valBoxH);

        EmitColonSeparator(ref b, valueRowTopOffset, valBoxH);

        RenderSpinColumn(
            ref b,
            selfId,
            "Min"u8,
            ResolveDisplayedSpinUtf8(MinSpinSlotId, current.Minute),
            TwoDigitUtf8[Math.Clamp(current.Minute, 0, 59)],
            MinUpKey,
            MinUpSlotId,
            MinSpinKey,
            MinSpinSlotId,
            MinDownKey,
            MinDownSlotId,
            "Increment minute",
            "Decrement minute",
            "Minute",
            colW,
            stepBtnH,
            valBoxH);

        if (ShowSeconds)
        {
            EmitColonSeparator(ref b, valueRowTopOffset, valBoxH);
            RenderSpinColumn(
                ref b,
                selfId,
                "Sec"u8,
                ResolveDisplayedSpinUtf8(SecSpinSlotId, current.Second),
                TwoDigitUtf8[Math.Clamp(current.Second, 0, 59)],
                SecUpKey,
                SecUpSlotId,
                SecSpinKey,
                SecSpinSlotId,
                SecDownKey,
                SecDownSlotId,
                "Increment second",
                "Decrement second",
                "Second",
                colW,
                stepBtnH,
                valBoxH);
        }

        if (!Use24Hour)
        {
            bool isPm = current.Hour >= 12;
            bool pHover = !Disabled && b.IsHovered(selfId.Value, PeriodKey);
            bool pFocus = !Disabled && b.ShouldShowFocusRing(selfId.Value, PeriodKey);

            Style periodColStyle = global::Ravia.Style.Default with
            {
                Direction = FlexDirection.Column,
                AlignItems = AlignItems.Center,
                Padding = new Edges(valueRowTopOffset, 0f, 0f, 0f),
                FlexShrink = 0f,
            };
            _ = b.OpenBox(in periodColStyle);

            Style periodStyle = global::Ravia.Style.Default with
            {
                MinWidth = Dimension.Px(colW),
                Height = Dimension.Px(valBoxH),
                Padding = new Edges(0f, 10f, 0f, 10f),
                BorderRadius = Corners.All(8f),
                Background = ColorToken.FromTheme(pHover ? ThemeColorId.SurfaceHover : ThemeColorId.BadgeBackground),
                BorderWidth = pFocus ? 2f : 1f,
                BorderColor = ColorToken.FromTheme(pFocus ? ThemeColorId.FocusRing : ThemeColorId.BadgeBorder),
                JustifyContent = JustifyContent.Center,
                AlignItems = AlignItems.Center,
                FlexShrink = 0f,
                Flags = StyleFlags.RoleButton,
            };
            InteractionFlags pFlags = Disabled
                ? InteractionFlags.None
                : InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple;

            uint periodIdx = b.OpenBox(in periodStyle, selfId.Value, PeriodKey, pFlags, Disabled ? ElementNode.NoEventSlot : PeriodSlotId);
            b.SetAccessibilityLabel(periodIdx, selfId.Value, PeriodKey, "Toggle AM or PM");
            b.SetAccessibilityValue(periodIdx, selfId.Value, PeriodKey, isPm ? "PM"u8 : "AM"u8);
            b.SetAccessibilityState(periodIdx, selfId.Value, PeriodKey, Disabled ? AccessibilityStates.Disabled : AccessibilityStates.None);
            Style pTxt = global::Ravia.Style.Default with
            {
                FontSize = 14f,
                FontWeight = 700,
                TextColor = ColorToken.FromTheme(ThemeColorId.BadgeText),
                Flags = StyleFlags.TextNoWrap,
            };
            _ = b.Text(in pTxt, isPm ? "PM"u8 : "AM"u8);
            b.CloseBox();
            b.CloseBox();
        }

        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (Disabled)
        {
            return;
        }

        // Step from the displayed (Min/MaxTime-clamped) value so the first press is always visible.
        TimeOnly current = ClampTime(Value, MinTime, MaxTime);

        if (e.Kind == UiEventKind.DoubleTap)
        {
            if (slotId is HourSpinSlotId or MinSpinSlotId or SecSpinSlotId)
            {
                BeginManualEdit((ushort)slotId);
            }

            return;
        }

        if (e.Kind == UiEventKind.Blur)
        {
            if (_editingSlotId != 0 && _editingSlotId == (ushort)slotId)
            {
                CommitPendingManualEdit(current);
            }

            return;
        }

        if (e.Kind == UiEventKind.Click)
        {
            switch (slotId)
            {
                case HourUpSlotId:
                    ClearManualEdit(requestRender: false);
                    ApplyTime(StepHour(current, +1, MinTime, MaxTime, ShowSeconds));
                    break;
                case HourDownSlotId:
                    ClearManualEdit(requestRender: false);
                    ApplyTime(StepHour(current, -1, MinTime, MaxTime, ShowSeconds));
                    break;
                case MinUpSlotId:
                    ClearManualEdit(requestRender: false);
                    ApplyTime(StepMinute(current, +1, MinuteStep, MinTime, MaxTime, ShowSeconds));
                    break;
                case MinDownSlotId:
                    ClearManualEdit(requestRender: false);
                    ApplyTime(StepMinute(current, -1, MinuteStep, MinTime, MaxTime, ShowSeconds));
                    break;
                case SecUpSlotId:
                    ClearManualEdit(requestRender: false);
                    ApplyTime(StepSecond(current, +1, MinTime, MaxTime));
                    break;
                case SecDownSlotId:
                    ClearManualEdit(requestRender: false);
                    ApplyTime(StepSecond(current, -1, MinTime, MaxTime));
                    break;
                case PeriodSlotId:
                    ClearManualEdit(requestRender: false);
                    ApplyTime(ToggleAmPm(current, MinTime, MaxTime, ShowSeconds));
                    break;
                case HourSpinSlotId:
                case MinSpinSlotId:
                case SecSpinSlotId:
                    // Clicking a spin box focuses it; switching away from a different editing slot commits it.
                    if (e.KeyCode == 0 && _editingSlotId != 0 && _editingSlotId != (ushort)slotId)
                    {
                        CommitPendingManualEdit(current);
                    }

                    break;
            }

            return;
        }

        if (e.Kind == UiEventKind.KeyDown)
        {
            KeyCode key = (KeyCode)e.KeyCode;
            if (slotId is HourSpinSlotId or MinSpinSlotId or SecSpinSlotId)
            {
                if (TryHandleManualKeyDown((ushort)slotId, key, current))
                {
                    return;
                }
            }

            int stepCount = key switch
            {
                KeyCode.Up => +1,
                KeyCode.Down => -1,
                KeyCode.PageUp => +5,
                KeyCode.PageDown => -5,
                _ => 0,
            };
            if (stepCount == 0)
            {
                return;
            }

            ClearManualEdit(requestRender: false);
            switch (slotId)
            {
                case HourSpinSlotId:
                    ApplyTime(StepHour(current, stepCount, MinTime, MaxTime, ShowSeconds));
                    break;
                case MinSpinSlotId:
                    ApplyTime(StepMinute(current, stepCount, MinuteStep, MinTime, MaxTime, ShowSeconds));
                    break;
                case SecSpinSlotId:
                    ApplyTime(StepSecond(current, stepCount, MinTime, MaxTime));
                    break;
            }
        }
    }

    /// <summary>Converts 24-hour <paramref name="hour24"/> to 12-hour clock display (<c>0 -&gt; 12</c>, <c>12 -&gt; 12</c>, <c>13 -&gt; 1</c>).</summary>
    public static int Format12Hour(int hour24)
    {
        int h = ((hour24 % 12) + 12) % 12;
        return h == 0 ? 12 : h;
    }

    /// <summary>Toggles <c>AM</c>/<c>PM</c> (<c>(hour + 12) % 24</c>) and clamps strictly to [<paramref name="min"/>, <paramref name="max"/>].</summary>
    public static TimeOnly ToggleAmPm(TimeOnly current, TimeOnly? min, TimeOnly? max, bool preserveSeconds = false)
    {
        int toggledHour = (current.Hour + 12) % 24;
        var candidate = new TimeOnly(toggledHour, current.Minute, preserveSeconds ? current.Second : 0);
        return ClampTime(candidate, min, max);
    }

    /// <summary>Steps hours by <paramref name="delta"/> and clamps to [<paramref name="min"/>, <paramref name="max"/>].</summary>
    public static TimeOnly StepHour(TimeOnly current, int delta, TimeOnly? min, TimeOnly? max, bool preserveSeconds = false)
    {
        int sec = preserveSeconds ? current.Second : 0;
        if (min.HasValue || max.HasValue)
        {
            int nextH = Math.Clamp(current.Hour + delta, 0, 23);
            return ClampTime(new TimeOnly(nextH, current.Minute, sec), min, max);
        }

        int wrappedH = (((current.Hour + delta) % 24) + 24) % 24;
        return new TimeOnly(wrappedH, current.Minute, sec);
    }

    /// <summary>
    /// Steps minutes by <paramref name="stepClicks"/> multiples of <paramref name="minuteStep"/> with explicit
    /// non-multiple snapping (<c>+</c> snaps up to the next multiple, <c>-</c> snaps down to the previous multiple),
    /// hour carry/borrow, and strict [<paramref name="min"/>, <paramref name="max"/>] clamping.
    /// </summary>
    public static TimeOnly StepMinute(
        TimeOnly current,
        int stepClicks,
        int minuteStep,
        TimeOnly? min,
        TimeOnly? max,
        bool preserveSeconds = false)
    {
        if (stepClicks == 0)
        {
            return ClampTime(current, min, max);
        }

        int step = Math.Clamp(minuteStep, 1, 60);
        int totalMinutes = (current.Hour * 60) + current.Minute;
        int rem = current.Minute % step;
        int absClicks = Math.Abs(stepClicks);

        if (stepClicks > 0)
        {
            int firstDelta = rem != 0 ? (step - rem) : step;
            totalMinutes += firstDelta + ((absClicks - 1) * step);
        }
        else
        {
            int firstDelta = rem != 0 ? rem : step;
            totalMinutes -= firstDelta + ((absClicks - 1) * step);
        }

        int sec = preserveSeconds ? current.Second : 0;
        if (min.HasValue || max.HasValue)
        {
            int clampedMin = Math.Clamp(totalMinutes, 0, (23 * 60) + 59);
            return ClampTime(new TimeOnly(clampedMin / 60, clampedMin % 60, sec), min, max);
        }

        int wrapped = ((totalMinutes % 1440) + 1440) % 1440;
        return new TimeOnly(wrapped / 60, wrapped % 60, sec);
    }

    /// <summary>Steps seconds by <paramref name="delta"/> with minute/hour carry/borrow and [<paramref name="min"/>, <paramref name="max"/>] clamping.</summary>
    public static TimeOnly StepSecond(TimeOnly current, int delta, TimeOnly? min, TimeOnly? max)
    {
        int totalSec = (current.Hour * 3600) + (current.Minute * 60) + current.Second + delta;
        if (min.HasValue || max.HasValue)
        {
            int clamped = Math.Clamp(totalSec, 0, 86399);
            return ClampTime(new TimeOnly(clamped / 3600, (clamped / 60) % 60, clamped % 60), min, max);
        }

        int wrapped = ((totalSec % 86400) + 86400) % 86400;
        return new TimeOnly(wrapped / 3600, (wrapped / 60) % 60, wrapped % 60);
    }

    /// <summary>Clamps <paramref name="value"/> inclusively to [<paramref name="min"/>, <paramref name="max"/>].</summary>
    public static TimeOnly ClampTime(TimeOnly value, TimeOnly? min, TimeOnly? max)
    {
        if (min.HasValue && value < min.Value)
        {
            value = min.Value;
        }

        if (max.HasValue && value > max.Value)
        {
            value = max.Value;
        }

        return value;
    }

    /// <summary>True when a spin field (Hour, Minute, or Second) is currently in direct manual numeric entry mode.</summary>
    public bool IsEditingManually => _editingSlotId != 0;

    private ReadOnlySpan<byte> ResolveDisplayedSpinUtf8(ushort spinSlotId, int numericValue)
    {
        if (_editingSlotId == spinSlotId)
        {
            if (_editDigitCount == 0)
            {
                return "__"u8;
            }

            if (_editDigitCount == 1 && _editAccumValue < 10)
            {
                return SingleDigitPendingUtf8[_editAccumValue];
            }
        }

        return TwoDigitUtf8[Math.Clamp(numericValue, 0, 59)];
    }

    private void BeginManualEdit(ushort slotId)
    {
        _editingSlotId = slotId;
        _editDigitCount = 0;
        _editAccumValue = 0;
        StateHasChanged();
    }

    private void ClearManualEdit(bool requestRender)
    {
        if (_editingSlotId != 0 || _editDigitCount != 0 || _editAccumValue != 0)
        {
            _editingSlotId = 0;
            _editDigitCount = 0;
            _editAccumValue = 0;
            if (requestRender)
            {
                StateHasChanged();
            }
        }
    }

    private void CommitPendingManualEdit(TimeOnly current)
    {
        ushort slotId = _editingSlotId;
        sbyte digits = _editDigitCount;
        int entered = _editAccumValue;
        _editingSlotId = 0;
        _editDigitCount = 0;
        _editAccumValue = 0;

        if (digits > 0)
        {
            ApplyManualFieldValue(slotId, entered, current);
        }
        else
        {
            StateHasChanged();
        }
    }

    private bool TryHandleManualKeyDown(ushort slotId, KeyCode key, TimeOnly current)
    {
        if (key is >= KeyCode.Digit0 and <= KeyCode.Digit9)
        {
            int digit = (int)(key - KeyCode.Digit0);
            if (_editingSlotId != slotId)
            {
                _editingSlotId = slotId;
                _editDigitCount = 0;
                _editAccumValue = 0;
            }

            if (_editDigitCount == 0)
            {
                bool autoCommitSingleDigit = slotId switch
                {
                    HourSpinSlotId => Use24Hour ? digit >= 3 : digit >= 2,
                    _ => digit >= 6,
                };
                if (autoCommitSingleDigit)
                {
                    _editingSlotId = 0;
                    _editDigitCount = 0;
                    _editAccumValue = 0;
                    ApplyManualFieldValue(slotId, digit, current);
                }
                else
                {
                    _editAccumValue = (byte)digit;
                    _editDigitCount = 1;
                    StateHasChanged();
                }

                return true;
            }

            int combined = (_editAccumValue * 10) + digit;
            _editingSlotId = 0;
            _editDigitCount = 0;
            _editAccumValue = 0;
            ApplyManualFieldValue(slotId, combined, current);
            return true;
        }

        if (key == KeyCode.Backspace)
        {
            if (_editingSlotId != slotId || _editDigitCount > 0)
            {
                _editingSlotId = slotId;
                _editDigitCount = 0;
                _editAccumValue = 0;
                StateHasChanged();
            }

            return true;
        }

        if (key == KeyCode.Enter)
        {
            if (_editingSlotId == slotId)
            {
                CommitPendingManualEdit(current);
                return true;
            }

            return false;
        }

        if (key == KeyCode.Escape && _editingSlotId == slotId)
        {
            ClearManualEdit(requestRender: true);
            return true;
        }

        if (!Use24Hour && key == KeyCode.A)
        {
            ClearManualEdit(requestRender: false);
            if (current.Hour >= 12)
            {
                ApplyTime(ToggleAmPm(current, MinTime, MaxTime, ShowSeconds));
            }

            return true;
        }

        if (!Use24Hour && key == KeyCode.P)
        {
            ClearManualEdit(requestRender: false);
            if (current.Hour < 12)
            {
                ApplyTime(ToggleAmPm(current, MinTime, MaxTime, ShowSeconds));
            }

            return true;
        }

        return false;
    }

    private void ApplyManualFieldValue(ushort slotId, int entered, TimeOnly current)
    {
        int sec = ShowSeconds ? current.Second : 0;
        TimeOnly candidate = current;
        switch (slotId)
        {
            case HourSpinSlotId:
                int hour24;
                if (Use24Hour)
                {
                    hour24 = Math.Clamp(entered, 0, 23);
                }
                else
                {
                    int h12 = Math.Clamp(entered, 1, 12);
                    bool isPm = current.Hour >= 12;
                    hour24 = h12 == 12
                        ? (isPm ? 12 : 0)
                        : (isPm ? h12 + 12 : h12);
                }

                candidate = new TimeOnly(hour24, current.Minute, sec);
                break;

            case MinSpinSlotId:
                candidate = new TimeOnly(current.Hour, Math.Clamp(entered, 0, 59), sec);
                break;

            case SecSpinSlotId:
                candidate = new TimeOnly(current.Hour, current.Minute, Math.Clamp(entered, 0, 59));
                break;
        }

        ApplyTime(ClampTime(candidate, MinTime, MaxTime));
    }

    private void ApplyTime(TimeOnly next)
    {
        if (next != Value)
        {
            ValueChanged.Invoke(next);
        }

        StateHasChanged();
    }

    private void RenderSpinColumn(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        ReadOnlySpan<byte> captionUtf8,
        ReadOnlySpan<byte> displayUtf8,
        ReadOnlySpan<byte> a11yValueUtf8,
        uint upKey,
        ushort upSlotId,
        uint spinKey,
        ushort spinSlotId,
        uint downKey,
        ushort downSlotId,
        string incLabel,
        string decLabel,
        string spinLabel,
        float colW,
        float stepBtnH,
        float valBoxH)
    {
        Style colStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            AlignItems = AlignItems.Center,
            GapRow = ColumnGapRowPt,
            MinWidth = Dimension.Px(colW),
        };
        _ = b.OpenBox(in colStyle);

        Style capBoxStyle = global::Ravia.Style.Default with
        {
            Height = Dimension.Px(CaptionHeightPt),
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            FlexShrink = 0f,
        };
        _ = b.OpenBox(in capBoxStyle);
        Style capStyle = global::Ravia.Style.Default with
        {
            FontSize = 11f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
            Flags = StyleFlags.TextNoWrap,
        };
        _ = b.Text(in capStyle, captionUtf8);
        b.CloseBox();

        RenderStepButton(ref b, selfId, upKey, upSlotId, RaviaIcon.ChevronUp, incLabel, colW, stepBtnH);

        bool editing = !Disabled && _editingSlotId == spinSlotId;
        bool hovered = !Disabled && b.IsHovered(selfId.Value, spinKey);
        bool focused = !Disabled && b.ShouldShowFocusRing(selfId.Value, spinKey);
        Style spinStyle = global::Ravia.Style.Default with
        {
            MinWidth = Dimension.Px(colW),
            Height = Dimension.Px(valBoxH),
            BorderRadius = Corners.All(8f),
            Background = ColorToken.FromTheme(editing
                ? ThemeColorId.AccentMuted
                : hovered
                    ? ThemeColorId.SurfaceHover
                    : ThemeColorId.SurfaceElevated),
            BorderWidth = (editing || focused) ? 2f : 1f,
            BorderColor = ColorToken.FromTheme(editing
                ? ThemeColorId.Accent
                : focused
                    ? ThemeColorId.FocusRing
                    : ThemeColorId.BorderSubtle),
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            FlexShrink = 0f,
        };
        InteractionFlags spinFlags = Disabled
            ? InteractionFlags.None
            : InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.KeyInput;
        uint spinIdx = b.OpenBox(in spinStyle, selfId.Value, spinKey, spinFlags, Disabled ? ElementNode.NoEventSlot : spinSlotId);
        if (!Disabled)
        {
            b.RegisterGestureTarget(selfId.Value, spinKey, spinIdx, spinSlotId, GestureCapabilities.DoubleTap);
        }

        b.SetAccessibilityRole(spinIdx, selfId.Value, spinKey, AccessibilityRole.SpinButton);
        b.SetAccessibilityLabel(spinIdx, selfId.Value, spinKey, spinLabel);
        b.SetAccessibilityValue(spinIdx, selfId.Value, spinKey, a11yValueUtf8);
        b.SetAccessibilityState(spinIdx, selfId.Value, spinKey, Disabled ? AccessibilityStates.Disabled : AccessibilityStates.None);

        Style valTxt = global::Ravia.Style.Default with
        {
            FontSize = 18f,
            FontWeight = 700,
            TextColor = ColorToken.FromTheme(editing ? ThemeColorId.BadgeText : ThemeColorId.TextPrimary),
            Flags = StyleFlags.TextNoWrap,
        };
        _ = b.Text(in valTxt, displayUtf8);
        b.CloseBox();

        RenderStepButton(ref b, selfId, downKey, downSlotId, RaviaIcon.ChevronDown, decLabel, colW, stepBtnH);

        b.CloseBox();
    }

    private void RenderStepButton(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        uint key,
        ushort slotId,
        RaviaIcon icon,
        string ariaLabel,
        float w,
        float h)
    {
        bool hovered = !Disabled && b.IsHovered(selfId.Value, key);
        bool focused = !Disabled && b.ShouldShowFocusRing(selfId.Value, key);
        Style btnStyle = global::Ravia.Style.Default with
        {
            MinWidth = Dimension.Px(w),
            Height = Dimension.Px(h),
            BorderRadius = Corners.All(8f),
            Background = ColorToken.FromTheme(hovered ? ThemeColorId.SurfaceHover : ThemeColorId.Transparent),
            BorderWidth = focused ? 1.5f : 0f,
            BorderColor = focused ? ColorToken.FromTheme(ThemeColorId.FocusRing) : ColorToken.Transparent,
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            FlexShrink = 0f,
            Flags = StyleFlags.RoleButton,
        };
        InteractionFlags flags = Disabled
            ? InteractionFlags.None
            : InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple;

        uint idx = b.OpenBox(in btnStyle, selfId.Value, key, flags, Disabled ? ElementNode.NoEventSlot : slotId);
        b.SetAccessibilityLabel(idx, selfId.Value, key, ariaLabel);
        b.SetAccessibilityState(idx, selfId.Value, key, Disabled ? AccessibilityStates.Disabled : AccessibilityStates.None);
        Style ic = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(16f),
            Height = Dimension.Px(16f),
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };
        _ = b.Icon(in ic, icon);
        b.CloseBox();
    }

    private static void EmitColonSeparator(scoped ref FrameBuilder b, float topOffsetPt, float valueBoxHeightPt)
    {
        Style colStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            AlignItems = AlignItems.Center,
            Padding = new Edges(topOffsetPt, 0f, 0f, 0f),
            FlexShrink = 0f,
        };
        _ = b.OpenBox(in colStyle);

        Style sepBox = global::Ravia.Style.Default with
        {
            Height = Dimension.Px(valueBoxHeightPt),
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            FlexShrink = 0f,
        };
        _ = b.OpenBox(in sepBox);

        Style sep = global::Ravia.Style.Default with
        {
            FontSize = 18f,
            FontWeight = 700,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
            Flags = StyleFlags.TextNoWrap,
        };
        _ = b.Text(in sep, ":"u8);

        b.CloseBox();
        b.CloseBox();
    }

    private static byte[][] BuildTwoDigitTable()
    {
        byte[][] table = new byte[60][];
        for (int i = 0; i < 60; i++)
        {
            table[i] = [(byte)('0' + (i / 10)), (byte)('0' + (i % 10))];
        }

        return table;
    }

    private static byte[][] BuildSingleDigitPendingTable()
    {
        byte[][] table = new byte[10][];
        for (int i = 0; i < 10; i++)
        {
            table[i] = [(byte)('0' + i), (byte)'_'];
        }

        return table;
    }
}
