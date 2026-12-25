using System.Globalization;

namespace Ravia.Controls;

/// <summary>
/// Month calendar built on <c>taffy</c> 7-column CSS Grid (<see cref="Style.GridColumns"/> = <c>7</c>)
/// with a 3-column 12-month quick-picker view, <see cref="DateOnly"/> min/max clamping, configurable
/// <see cref="FirstDayOfWeek"/>, full keyboard navigation (<c>Left</c>/<c>Right</c>/<c>Up</c>/<c>Down</c>/
/// <c>PageUp</c>/<c>PageDown</c>/<c>Home</c>/<c>End</c>/<c>Enter</c>/<c>Space</c>), and static UTF-8 tables
/// (0 B steady-state GC).
/// </summary>
[RaviaStyleTarget("Calendar")]
public sealed partial class Calendar : RaviaComponent
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.Calendar;

    private const uint RootKey = 0x4341_4C52u; // 'CALR'
    private const uint PrevBtnKey = 0x4341_4C50u; // 'CALP'
    private const uint NextBtnKey = 0x4341_4C4Eu; // 'CALN'
    private const uint ModeBtnKey = 0x4341_4C4Du; // 'CALM'
    private const uint DayKeySalt = 0x434C_4459u; // 'CLDY'
    private const uint MonthKeySalt = 0x434C_4D4Eu; // 'CLMN'
    private const uint WeekdayRowKey = 0x4341_4C57u; // 'CALW'
    private const uint DayGridKey = 0x4341_4C47u; // 'CALG'
    private const uint WeekdayCellSalt = 0x434C_5744u; // 'CLWD'

    private const ushort PrevSlotId = 1;
    private const ushort NextSlotId = 2;
    private const ushort ModeToggleSlotId = 3;
    private const ushort DaySlotId = 4;
    private const ushort MonthSlotId = 5;

    private static readonly byte[][] MonthNamesUtf8 =
    [
        "January"u8.ToArray(), "February"u8.ToArray(), "March"u8.ToArray(), "April"u8.ToArray(),
        "May"u8.ToArray(), "June"u8.ToArray(), "July"u8.ToArray(), "August"u8.ToArray(),
        "September"u8.ToArray(), "October"u8.ToArray(), "November"u8.ToArray(), "December"u8.ToArray(),
    ];

    private static readonly byte[][] ShortMonthNamesUtf8 =
    [
        "Jan"u8.ToArray(), "Feb"u8.ToArray(), "Mar"u8.ToArray(), "Apr"u8.ToArray(),
        "May"u8.ToArray(), "Jun"u8.ToArray(), "Jul"u8.ToArray(), "Aug"u8.ToArray(),
        "Sep"u8.ToArray(), "Oct"u8.ToArray(), "Nov"u8.ToArray(), "Dec"u8.ToArray(),
    ];

    private static readonly byte[][] WeekdayShortUtf8 =
    [
        "Su"u8.ToArray(), "Mo"u8.ToArray(), "Tu"u8.ToArray(), "We"u8.ToArray(),
        "Th"u8.ToArray(), "Fr"u8.ToArray(), "Sa"u8.ToArray(),
    ];

    private static readonly string[] WeekdayFullLabels =
    [
        "Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday",
    ];

    private static readonly string[] DayLabels =
    [
        "1", "2", "3", "4", "5", "6", "7", "8", "9", "10",
        "11", "12", "13", "14", "15", "16", "17", "18", "19", "20",
        "21", "22", "23", "24", "25", "26", "27", "28", "29", "30",
        "31",
    ];

    private static readonly byte[][] DayNumbersUtf8 =
    [
        "1"u8.ToArray(), "2"u8.ToArray(), "3"u8.ToArray(), "4"u8.ToArray(), "5"u8.ToArray(),
        "6"u8.ToArray(), "7"u8.ToArray(), "8"u8.ToArray(), "9"u8.ToArray(), "10"u8.ToArray(),
        "11"u8.ToArray(), "12"u8.ToArray(), "13"u8.ToArray(), "14"u8.ToArray(), "15"u8.ToArray(),
        "16"u8.ToArray(), "17"u8.ToArray(), "18"u8.ToArray(), "19"u8.ToArray(), "20"u8.ToArray(),
        "21"u8.ToArray(), "22"u8.ToArray(), "23"u8.ToArray(), "24"u8.ToArray(), "25"u8.ToArray(),
        "26"u8.ToArray(), "27"u8.ToArray(), "28"u8.ToArray(), "29"u8.ToArray(), "30"u8.ToArray(),
        "31"u8.ToArray(),
    ];

    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private DateOnly _cachedDefaultToday;
    private int _visibleYear;
    private int _visibleMonth;
    private DateOnly? _lastExternalValue;
    private DateOnly _focusedDate;
    private bool _showingMonths;
    private bool _initialized;

    /// <summary>Currently selected date, or <c>null</c> when unset.</summary>
    [Parameter]
    public DateOnly? Value { get; set; }

    /// <summary>Zero-GC callback invoked when a date is selected (supports <c>@bind-Value</c>).</summary>
    [Parameter]
    public RaviaCallback<DateOnly?> ValueChanged { get; set; }

    /// <summary>Optional controlled visible month (day component is ignored).</summary>
    [Parameter]
    public DateOnly? DisplayMonth { get; set; }

    /// <summary>Zero-GC callback invoked when the visible month changes (first day of the new month).</summary>
    [Parameter]
    public RaviaCallback<DateOnly> DisplayMonthChanged { get; set; }

    /// <summary>Optional inclusive minimum selectable date.</summary>
    [Parameter]
    public DateOnly? MinDate { get; set; }

    /// <summary>Optional inclusive maximum selectable date.</summary>
    [Parameter]
    public DateOnly? MaxDate { get; set; }

    /// <summary>First day of week column (default <see cref="DayOfWeek.Monday"/>).</summary>
    [Parameter]
    public DayOfWeek FirstDayOfWeek { get; set; } = DayOfWeek.Monday;

    /// <summary>Optional override for "today" highlighting (useful for deterministic tests).</summary>
    [Parameter]
    public DateOnly? Today { get; set; }

    /// <summary>When <c>true</c>, disables date selection and navigation.</summary>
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

    /// <summary>Optional named style variant for global component stylesheets.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class applied after target and variant rules.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips default visual chrome and global target stylesheet rules.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    internal bool SuppressGlobalTargetStyle { get; set; }

    /// <summary>Currently displayed calendar year (<c>1..9999</c>).</summary>
    public int VisibleYear => _visibleYear;

    /// <summary>Currently displayed calendar month (<c>1..12</c>).</summary>
    public int VisibleMonth => _visibleMonth;

    /// <summary>True when showing the 12-month quick-picker grid instead of the 7-column day grid.</summary>
    public bool IsShowingMonths => _showingMonths;

    /// <summary>Current keyboard-focused date inside the calendar grid.</summary>
    public DateOnly FocusedDate => _focusedDate;

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        _cachedDefaultToday = DateOnly.FromDateTime(DateTime.Today);
        SyncVisibleMonth(isInit: true);
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        SyncVisibleMonth(isInit: !_initialized);
    }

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
        if (!_initialized)
        {
            _cachedDefaultToday = DateOnly.FromDateTime(DateTime.Today);
            SyncVisibleMonth(isInit: true);
        }

        DateOnly today = ResolveToday();
        float cellSize = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 34f, ControlMetrics.MinTouchTargetPt);

        Style structuralBase = global::Ravia.Style.Default with
        {
            MinWidth = Dimension.Px(264f),
            Direction = FlexDirection.Column,
            GapRow = 8f,
        };
        StyleOverride visualDefaults = StyleOverride.Empty
            .WithPadding(new Edges(12f, 12f, 12f, 12f))
            .WithBorderRadius(Corners.All(10f))
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
            .WithBorderWidth(1f)
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle));
        Style rootStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralBase,
            in visualDefaults,
            Style,
            StyleVariant,
            PublicClass,
            Unstyled,
            Disabled ? StyleConditionFlags.Disabled : StyleConditionFlags.None,
            suppressGlobalRules: SuppressGlobalTargetStyle,
            attachVisualEffect: !Disabled,
            out StyleOverride resolvedRoot);

        if (Disabled)
        {
            ControlRootStyleHelper.AttachDisabledDim(ref b, ref rootStyle, in resolvedRoot);
        }

        uint rootIdx = b.OpenBox(in rootStyle, selfId.Value, RootKey);
        ControlRootStyleHelper.ApplyChannels(ref b, rootIdx, in resolvedRoot);
        if (!string.IsNullOrEmpty(AriaLabel))
        {
            b.SetAccessibilityLabel(rootIdx, selfId.Value, RootKey, AriaLabel);
        }

        b.SetTestId(rootIdx, selfId.Value, RootKey, TestId);

        RenderHeader(ref b, selfId);

        if (_showingMonths)
        {
            RenderMonthGrid(ref b, selfId, cellSize);
        }
        else
        {
            RenderWeekdayHeaders(ref b, selfId);
            RenderDayGrid(ref b, selfId, today, cellSize);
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

        if (slotId == PrevSlotId && e.Kind == UiEventKind.Click)
        {
            if (_showingMonths)
            {
                ShiftMonth(-12);
            }
            else
            {
                ShiftMonth(-1);
            }

            return;
        }

        if (slotId == NextSlotId && e.Kind == UiEventKind.Click)
        {
            if (_showingMonths)
            {
                ShiftMonth(+12);
            }
            else
            {
                ShiftMonth(+1);
            }

            return;
        }

        if (slotId == ModeToggleSlotId && e.Kind == UiEventKind.Click)
        {
            _showingMonths = !_showingMonths;
            StateHasChanged();
            return;
        }

        if (slotId == MonthSlotId && e.Kind == UiEventKind.Click)
        {
            int month = (int)(e.StableKey ^ MonthKeySalt);
            if (month is >= 1 and <= 12)
            {
                SetVisibleMonth(_visibleYear, month);
                _showingMonths = false;
                StateHasChanged();
            }

            return;
        }

        if (slotId == DaySlotId)
        {
            HandleDayCellEvent(in e);
        }
    }

    private void RenderHeader(scoped ref FrameBuilder b, ComponentId selfId)
    {
        float navBtnSize = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 30f, ControlMetrics.MinTouchTargetPt);
        bool canPrev = !Disabled && (_showingMonths ? _visibleYear > 1 : (_visibleYear > 1 || _visibleMonth > 1));
        bool canNext = !Disabled && (_showingMonths ? _visibleYear < 9999 : (_visibleYear < 9999 || _visibleMonth < 12));

        Style headerRow = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.SpaceBetween,
            GapColumn = 6f,
        };
        _ = b.OpenBox(in headerRow);

        RenderNavIconButton(ref b, selfId, PrevBtnKey, PrevSlotId, RaviaIcon.ChevronLeft, _showingMonths ? "Previous year" : "Previous month", canPrev, navBtnSize);

        bool titleHover = !Disabled && b.IsHovered(selfId.Value, ModeBtnKey);
        bool titleFocus = !Disabled && b.ShouldShowFocusRing(selfId.Value, ModeBtnKey);
        Style titleBtn = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            MinHeight = Dimension.Px(navBtnSize),
            BorderRadius = Corners.All(6f),
            Background = ColorToken.FromTheme(titleHover ? ThemeColorId.SurfaceHover : ThemeColorId.Transparent),
            BorderWidth = titleFocus ? 1.5f : 0f,
            BorderColor = titleFocus ? ColorToken.FromTheme(ThemeColorId.FocusRing) : ColorToken.Transparent,
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            Flags = StyleFlags.RoleButton,
        };
        InteractionFlags titleFlags = Disabled
            ? InteractionFlags.None
            : InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple;
        uint titleIdx = b.OpenBox(in titleBtn, selfId.Value, ModeBtnKey, titleFlags, Disabled ? ElementNode.NoEventSlot : ModeToggleSlotId);
        b.SetAccessibilityLabel(titleIdx, selfId.Value, ModeBtnKey, _showingMonths ? "Switch to day view" : "Switch to month and year view");

        Style titleTxt = global::Ravia.Style.Default with
        {
            FontSize = 14f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            Flags = StyleFlags.TextNoWrap,
        };
        if (_showingMonths)
        {
            _ = b.Text(in titleTxt, $"{_visibleYear}");
        }
        else
        {
            ReadOnlySpan<byte> monthUtf8 = MonthNamesUtf8[Math.Clamp(_visibleMonth - 1, 0, 11)];
            _ = b.Text(in titleTxt, $"{monthUtf8} {_visibleYear}");
        }

        b.CloseBox();

        RenderNavIconButton(ref b, selfId, NextBtnKey, NextSlotId, RaviaIcon.ChevronRight, _showingMonths ? "Next year" : "Next month", canNext, navBtnSize);
        b.CloseBox();
    }

    private void RenderWeekdayHeaders(scoped ref FrameBuilder b, ComponentId selfId)
    {
        Style grid = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            GapColumn = 2f,
        };
        grid.GridColumns = 7;
        uint headerIdx = b.OpenBox(in grid, selfId.Value, WeekdayRowKey);
        b.SetAccessibilityRole(headerIdx, selfId.Value, WeekdayRowKey, AccessibilityRole.Group);
        b.SetAccessibilityLabel(headerIdx, selfId.Value, WeekdayRowKey, "Weekdays");

        int firstDow = NormalizeFirstDayOfWeek(FirstDayOfWeek);
        for (int col = 0; col < 7; col++)
        {
            int dow = (firstDow + col) % 7;
            Style cell = global::Ravia.Style.Default with
            {
                Height = Dimension.Px(22f),
                JustifyContent = JustifyContent.Center,
                AlignItems = AlignItems.Center,
            };
            _ = b.OpenBox(in cell);
            Style txt = global::Ravia.Style.Default with
            {
                FontSize = 11f,
                FontWeight = 600,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
                Flags = StyleFlags.TextNoWrap,
            };
            uint weekdayKey = WeekdayCellSalt ^ (uint)col;
            uint txtIdx = b.Text(in txt, WeekdayShortUtf8[dow], selfId.Value, weekdayKey);
            b.SetAccessibilityLabel(txtIdx, selfId.Value, weekdayKey, WeekdayFullLabels[dow]);
            b.CloseBox();
        }

        b.CloseBox();
    }

    private void RenderDayGrid(scoped ref FrameBuilder b, ComponentId selfId, DateOnly today, float cellSize)
    {
        Style grid = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            GapRow = 2f,
            GapColumn = 2f,
        };
        grid.GridColumns = 7;
        uint gridIdx = b.OpenBox(in grid, selfId.Value, DayGridKey);
        b.SetAccessibilityRole(gridIdx, selfId.Value, DayGridKey, AccessibilityRole.Group);
        b.SetAccessibilityLabel(gridIdx, selfId.Value, DayGridKey, "Calendar days");

        var firstOfMonth = new DateOnly(_visibleYear, _visibleMonth, 1);
        int leadDays = ((int)firstOfMonth.DayOfWeek - NormalizeFirstDayOfWeek(FirstDayOfWeek) + 7) % 7;
        int minDayNumber = DateOnly.MinValue.DayNumber;
        int maxDayNumber = DateOnly.MaxValue.DayNumber;
        int startDayNumber = firstOfMonth.DayNumber - leadDays;
        bool anyDayCellFocused = false;
        if (!Disabled)
        {
            for (int c = 0; c < 42; c++)
            {
                if (b.ShouldShowFocusRing(selfId.Value, PackDayKey(c)))
                {
                    anyDayCellFocused = true;
                    break;
                }
            }
        }

        Span<byte> isoBuf = stackalloc byte[16];

        for (int cell = 0; cell < 42; cell++)
        {
            int dayNum = startDayNumber + cell;
            if (dayNum < minDayNumber || dayNum > maxDayNumber)
            {
                Style emptyCell = global::Ravia.Style.Default with { Height = Dimension.Px(cellSize) };
                _ = b.Box(in emptyCell);
                continue;
            }

            DateOnly date = DateOnly.FromDayNumber(dayNum);
            bool inMonth = date.Year == _visibleYear && date.Month == _visibleMonth;
            bool isSelected = Value.HasValue && Value.Value == date;
            bool isToday = date == today;
            bool isAllowed = !Disabled && IsDateInRange(date) && IsAllowedByRangeSpan(date);
            uint cellKey = PackDayKey(cell);
            bool hovered = isAllowed && b.IsHovered(selfId.Value, cellKey);
            bool focused = isAllowed && anyDayCellFocused && date == _focusedDate;

            ResolveDayCellVisuals(
                date,
                isSelected,
                isToday,
                isAllowed,
                inMonth,
                hovered,
                focused,
                out ThemeColorId bg,
                out ThemeColorId fg,
                out float borderW,
                out ColorToken borderColor,
                out bool emphasizeWeight);

            Style dayStyle = global::Ravia.Style.Default with
            {
                MinHeight = Dimension.Px(cellSize),
                BorderRadius = Corners.All(8f),
                Background = ColorToken.FromTheme(bg),
                BorderWidth = borderW,
                BorderColor = borderColor,
                JustifyContent = JustifyContent.Center,
                AlignItems = AlignItems.Center,
                Flags = StyleFlags.RoleButton,
            };

            InteractionFlags flags = isAllowed
                ? InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.KeyInput | InteractionFlags.Ripple
                : InteractionFlags.None;

            uint dayIdx = b.OpenBox(in dayStyle, selfId.Value, cellKey, flags, isAllowed ? DaySlotId : ElementNode.NoEventSlot);
            b.SetAccessibilityLabel(dayIdx, selfId.Value, cellKey, DayLabels[Math.Clamp(date.Day - 1, 0, 30)]);
            if (date.TryFormat(isoBuf, out int isoLen, "yyyy-MM-dd".AsSpan(), CultureInfo.InvariantCulture))
            {
                b.SetAccessibilityValue(dayIdx, selfId.Value, cellKey, isoBuf[..isoLen]);
            }

            AccessibilityStates dayStates = AccessibilityStates.None;
            if (isSelected)
            {
                dayStates |= AccessibilityStates.Selected;
            }

            if (!isAllowed)
            {
                dayStates |= AccessibilityStates.Disabled;
            }

            b.SetAccessibilityState(dayIdx, selfId.Value, cellKey, dayStates);

            Style numTxt = global::Ravia.Style.Default with
            {
                FontSize = 13f,
                FontWeight = emphasizeWeight ? (ushort)600 : (ushort)400,
                TextColor = ColorToken.FromTheme(fg),
                Flags = StyleFlags.TextNoWrap,
            };
            _ = b.Text(in numTxt, DayNumbersUtf8[Math.Clamp(date.Day - 1, 0, 30)]);
            b.CloseBox();
        }

        b.CloseBox();
    }

    private void RenderMonthGrid(scoped ref FrameBuilder b, ComponentId selfId, float cellSize)
    {
        Style grid = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            GapRow = 6f,
            GapColumn = 6f,
        };
        grid.GridColumns = 3;
        _ = b.OpenBox(in grid);

        for (int m = 1; m <= 12; m++)
        {
            uint key = MonthKeySalt ^ (uint)m;
            bool isCurrent = m == _visibleMonth;
            bool hovered = !Disabled && b.IsHovered(selfId.Value, key);
            bool focused = !Disabled && b.ShouldShowFocusRing(selfId.Value, key);

            Style mStyle = global::Ravia.Style.Default with
            {
                MinHeight = Dimension.Px(MathF.Max(cellSize, 40f)),
                BorderRadius = Corners.All(8f),
                Background = ColorToken.FromTheme(isCurrent ? ThemeColorId.Accent : (hovered ? ThemeColorId.SurfaceHover : ThemeColorId.SurfaceElevated)),
                BorderWidth = focused ? 2f : 0f,
                BorderColor = focused ? ColorToken.FromTheme(ThemeColorId.FocusRing) : ColorToken.Transparent,
                JustifyContent = JustifyContent.Center,
                AlignItems = AlignItems.Center,
                Flags = StyleFlags.RoleButton,
            };

            InteractionFlags flags = Disabled
                ? InteractionFlags.None
                : InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple;

            _ = b.OpenBox(in mStyle, selfId.Value, key, flags, Disabled ? ElementNode.NoEventSlot : MonthSlotId);
            Style txt = global::Ravia.Style.Default with
            {
                FontSize = 13f,
                FontWeight = isCurrent ? (ushort)600 : (ushort)500,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
                Flags = StyleFlags.TextNoWrap,
            };
            _ = b.Text(in txt, ShortMonthNamesUtf8[m - 1]);
            b.CloseBox();
        }

        b.CloseBox();
    }

    private void RenderNavIconButton(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        uint key,
        ushort slotId,
        RaviaIcon icon,
        string ariaLabel,
        bool enabled,
        float size)
    {
        bool hovered = enabled && b.IsHovered(selfId.Value, key);
        bool focused = enabled && b.ShouldShowFocusRing(selfId.Value, key);
        Style btnStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(size),
            Height = Dimension.Px(size),
            BorderRadius = Corners.All(6f),
            Background = ColorToken.FromTheme(hovered ? ThemeColorId.SurfaceHover : ThemeColorId.Transparent),
            BorderWidth = focused ? 1.5f : 0f,
            BorderColor = focused ? ColorToken.FromTheme(ThemeColorId.FocusRing) : ColorToken.Transparent,
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            FlexShrink = 0f,
            Flags = StyleFlags.RoleButton,
        };
        InteractionFlags flags = enabled
            ? InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple
            : InteractionFlags.None;

        uint btnIdx = b.OpenBox(in btnStyle, selfId.Value, key, flags, enabled ? slotId : ElementNode.NoEventSlot);
        b.SetAccessibilityLabel(btnIdx, selfId.Value, key, ariaLabel);
        Style ic = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(16f),
            Height = Dimension.Px(16f),
            TextColor = ColorToken.FromTheme(enabled ? ThemeColorId.TextPrimary : ThemeColorId.TextMuted),
        };
        _ = b.Icon(in ic, icon);
        b.CloseBox();
    }

    private void HandleDayCellEvent(in UiEvent e)
    {
        if (e.Kind == UiEventKind.PointerEnter)
        {
            if (DayHovered.HasValue && TryResolveCellDate(e.StableKey, out DateOnly hoverDate) &&
                IsDateInRange(hoverDate) && IsAllowedByRangeSpan(hoverDate))
            {
                DayHovered.Invoke(hoverDate);
            }

            return;
        }

        if (e.Kind == UiEventKind.PointerLeave)
        {
            if (DayHovered.HasValue)
            {
                DayHovered.Invoke(null);
            }

            return;
        }

        if (e.Kind == UiEventKind.Focus)
        {
            if (TryResolveCellDate(e.StableKey, out DateOnly cellDate))
            {
                _focusedDate = cellDate;
                StateHasChanged();
            }

            return;
        }

        if (e.Kind == UiEventKind.KeyDown)
        {
            KeyCode key = (KeyCode)e.KeyCode;
            bool shift = (e.ModifierFlags & KeyModifiers.Shift) != 0;
            DateOnly baseDate = _focusedDate.Year > 0 ? _focusedDate : new DateOnly(_visibleYear, _visibleMonth, 1);

            switch (key)
            {
                case KeyCode.Left:
                    MoveFocusByDays(baseDate, -1);
                    break;
                case KeyCode.Right:
                    MoveFocusByDays(baseDate, +1);
                    break;
                case KeyCode.Up:
                    MoveFocusByDays(baseDate, -7);
                    break;
                case KeyCode.Down:
                    MoveFocusByDays(baseDate, +7);
                    break;
                case KeyCode.PageUp:
                    MoveFocusByMonths(baseDate, shift ? -12 : -1);
                    break;
                case KeyCode.PageDown:
                    MoveFocusByMonths(baseDate, shift ? +12 : +1);
                    break;
                case KeyCode.Home:
                    _focusedDate = new DateOnly(_visibleYear, _visibleMonth, 1);
                    StateHasChanged();
                    break;
                case KeyCode.End:
                    _focusedDate = new DateOnly(_visibleYear, _visibleMonth, DateTime.DaysInMonth(_visibleYear, _visibleMonth));
                    StateHasChanged();
                    break;
            }

            return;
        }

        if (e.Kind == UiEventKind.Click)
        {
            DateOnly chosen;
            if ((e.KeyCode is (ushort)KeyCode.Enter or (ushort)KeyCode.Space) && _focusedDate.Year > 0)
            {
                chosen = _focusedDate;
            }
            else if (!TryResolveCellDate(e.StableKey, out chosen))
            {
                return;
            }

            if (IsDateInRange(chosen) && IsAllowedByRangeSpan(chosen))
            {
                _focusedDate = chosen;
                SetVisibleMonth(chosen.Year, chosen.Month);
                if (Value != chosen || RangeStart.HasValue || RangeDisableOutsideStart.HasValue)
                {
                    ValueChanged.Invoke(chosen);
                }

                StateHasChanged();
            }
        }
    }

    private bool TryResolveCellDate(uint stableKey, out DateOnly date)
    {
        int cell = (int)(stableKey ^ DayKeySalt) - 1;
        if ((uint)cell >= 42u)
        {
            date = default;
            return false;
        }

        var firstOfMonth = new DateOnly(_visibleYear, _visibleMonth, 1);
        int leadDays = ((int)firstOfMonth.DayOfWeek - NormalizeFirstDayOfWeek(FirstDayOfWeek) + 7) % 7;
        int dayNum = firstOfMonth.DayNumber - leadDays + cell;
        if (dayNum < DateOnly.MinValue.DayNumber || dayNum > DateOnly.MaxValue.DayNumber)
        {
            date = default;
            return false;
        }

        date = DateOnly.FromDayNumber(dayNum);
        return true;
    }

    private void MoveFocusByDays(DateOnly from, int deltaDays)
    {
        long targetNum = (long)from.DayNumber + deltaDays;
        int clampedNum = (int)Math.Clamp(targetNum, DateOnly.MinValue.DayNumber, DateOnly.MaxValue.DayNumber);
        DateOnly next = DateOnly.FromDayNumber(clampedNum);
        _focusedDate = next;
        SetVisibleMonth(next.Year, next.Month);
        StateHasChanged();
    }

    private void MoveFocusByMonths(DateOnly from, int deltaMonths)
    {
        int totalMonths = ((from.Year - 1) * 12) + (from.Month - 1) + deltaMonths;
        int maxTotal = (9998 * 12) + 11;
        int clamped = Math.Clamp(totalMonths, 0, maxTotal);
        int year = (clamped / 12) + 1;
        int month = (clamped % 12) + 1;
        int day = Math.Min(from.Day, DateTime.DaysInMonth(year, month));
        _focusedDate = new DateOnly(year, month, day);
        SetVisibleMonth(year, month);
        StateHasChanged();
    }

    private void ShiftMonth(int deltaMonths)
    {
        int totalMonths = ((_visibleYear - 1) * 12) + (_visibleMonth - 1) + deltaMonths;
        int maxTotal = (9998 * 12) + 11;
        int clamped = Math.Clamp(totalMonths, 0, maxTotal);
        int year = (clamped / 12) + 1;
        int month = (clamped % 12) + 1;
        SetVisibleMonth(year, month);
        StateHasChanged();
    }

    private void SetVisibleMonth(int year, int month)
    {
        year = Math.Clamp(year, 1, 9999);
        month = Math.Clamp(month, 1, 12);
        if (_visibleYear == year && _visibleMonth == month)
        {
            return;
        }

        _visibleYear = year;
        _visibleMonth = month;
        if (DisplayMonthChanged.HasValue)
        {
            DisplayMonthChanged.Invoke(new DateOnly(year, month, 1));
        }
    }

    private void SyncVisibleMonth(bool isInit)
    {
        if (DisplayMonth.HasValue)
        {
            _visibleYear = DisplayMonth.Value.Year;
            _visibleMonth = DisplayMonth.Value.Month;
            if (isInit)
            {
                _focusedDate = Value ?? new DateOnly(_visibleYear, _visibleMonth, 1);
            }
        }
        else if (isInit || Value != _lastExternalValue)
        {
            DateOnly anchor = Value ?? ResolveToday();
            _visibleYear = anchor.Year;
            _visibleMonth = anchor.Month;
            _focusedDate = anchor;
        }

        _lastExternalValue = Value;
        _initialized = true;
    }

    private DateOnly ResolveToday() => Today ?? _cachedDefaultToday;

    private bool IsDateInRange(DateOnly date)
    {
        if (MinDate.HasValue && date < MinDate.Value) return false;
        if (MaxDate.HasValue && date > MaxDate.Value) return false;
        return true;
    }

    private static int NormalizeFirstDayOfWeek(DayOfWeek firstDayOfWeek) =>
        (uint)firstDayOfWeek <= 6u ? (int)firstDayOfWeek : (int)DayOfWeek.Monday;

    private static uint PackDayKey(int cellIndex) => DayKeySalt ^ (uint)(cellIndex + 1);
}
