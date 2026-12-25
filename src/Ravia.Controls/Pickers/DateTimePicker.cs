using System.Globalization;

namespace Ravia.Controls;

/// <summary>
/// Adaptive <see cref="DateTime"/> picker composing <see cref="Calendar"/> and <see cref="TimeSelector"/>
/// inside a <see cref="StyleFlags.DisplayNone"/> kept-alive <see cref="StyleFlags.OverlayPortal"/> popover
/// (<see cref="WindowSizeClass.Medium"/>/<see cref="WindowSizeClass.Expanded"/>, 0 B steady-state GC across
/// repeated open/step/select/close/re-open cycles) or an adaptive modal sheet on
/// <see cref="WindowSizeClass.Compact"/>.
/// </summary>
[RaviaStyleTarget("DateTimePicker")]
public sealed class DateTimePicker : RaviaComponent
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.DateTimePicker;

    private const uint TriggerKey = 0x4454_4D54u; // 'DTMT'
    private const uint ClearBtnKey = 0x4454_4D43u; // 'DTMC'
    private const uint PortalKey = 0x4454_4D50u; // 'DTMP'
    private const uint DoneBtnKey = 0x4454_4D44u; // 'DTMD'
    private const uint PopoverSpringKey = 0x4454_4D53u; // 'DTMS'
    private const uint CalendarCallSiteId = 1u;
    private const uint TimeCallSiteId = 2u;

    private const ushort TriggerSlotId = 1;
    private const ushort ClearSlotId = 2;
    private const ushort CloseSlotId = 3;
    private const ushort DoneSlotId = 4;

    private static readonly SpringConfig PopoverSpring = new(stiffness: 420f, damping: 34f, mass: 1f, positionEpsilon: 0.01f);

    private static readonly RaviaCallbackDelegate<DateOnly?> s_onDatePickedThunk = static (owner, date) =>
        ((DateTimePicker)owner).OnCalendarDatePicked(date);

    private static readonly RaviaCallbackDelegate<TimeOnly> s_onTimeChangedThunk = static (owner, time) =>
        ((DateTimePicker)owner).OnTimeStepped(time);

    private readonly RaviaCallback<DateOnly?> _datePickedCallback;
    private readonly RaviaCallback<TimeOnly> _timeChangedCallback;
    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private IOverlayService? _overlayService;
    private DateOnly _cachedToday;
    private bool _isOpen;
    private bool _hasOpenedPopover;
    private bool _springInitialized;
    private bool _sheetOpen;

    /// <summary>Creates a <see cref="DateTimePicker"/> control.</summary>
    public DateTimePicker()
    {
        _datePickedCallback = new RaviaCallback<DateOnly?>(this, s_onDatePickedThunk);
        _timeChangedCallback = new RaviaCallback<TimeOnly>(this, s_onTimeChangedThunk);
    }

    /// <summary>Currently selected date and time, or <c>null</c> when unset.</summary>
    [Parameter]
    public DateTime? Value { get; set; }

    /// <summary>Zero-GC callback invoked when value changes or clears (supports <c>@bind-Value</c>).</summary>
    [Parameter]
    public RaviaCallback<DateTime?> ValueChanged { get; set; }

    /// <summary>Optional inclusive minimum selectable <see cref="DateTime"/>.</summary>
    [Parameter]
    public DateTime? MinDateTime { get; set; }

    /// <summary>Optional inclusive maximum selectable <see cref="DateTime"/>.</summary>
    [Parameter]
    public DateTime? MaxDateTime { get; set; }

    /// <summary>Minute increment/decrement step (<c>1..60</c>, default <c>1</c>).</summary>
    [Parameter]
    public int MinuteStep { get; set; } = 1;

    /// <summary>When <c>true</c> (default), displays 24-hour time; when <c>false</c>, uses 12-hour <c>AM</c>/<c>PM</c>.</summary>
    [Parameter]
    public bool Use24Hour { get; set; } = true;

    /// <summary>When <c>true</c>, includes seconds in display formatting and stepper columns.</summary>
    [Parameter]
    public bool ShowSeconds { get; set; }

    /// <summary>First day of week column in the embedded <see cref="Calendar"/> (default <see cref="DayOfWeek.Monday"/>).</summary>
    [Parameter]
    public DayOfWeek FirstDayOfWeek { get; set; } = DayOfWeek.Monday;

    /// <summary>Optional deterministic override for "today" used both by <see cref="Calendar"/> and null-value time-stepping seed.</summary>
    [Parameter]
    public DateOnly? Today { get; set; }

    /// <summary>Placeholder text displayed when <see cref="Value"/> is <c>null</c>.</summary>
    [Parameter]
    public string? Placeholder { get; set; }

    /// <summary>Optional <see cref="IUtf8SpanFormattable"/> format string (default <c>"yyyy-MM-dd HH:mm"</c>).</summary>
    [Parameter]
    public string? DateTimeFormat { get; set; }

    /// <summary>When <c>true</c>, renders a sibling clear (<c>×</c>) button whenever <see cref="Value"/> is set.</summary>
    [Parameter]
    public bool Clearable { get; set; }

    /// <summary>When <c>true</c>, disables interaction.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>Preferred popover anchor placement (default <see cref="OverlayPlacement.BottomStart"/>).</summary>
    [Parameter]
    public OverlayPlacement Placement { get; set; } = OverlayPlacement.BottomStart;

    /// <summary>Adaptive presentation mode (default <see cref="PickerPresentationMode.Auto"/>).</summary>
    [Parameter]
    public PickerPresentationMode Presentation { get; set; } = PickerPresentationMode.Auto;

    /// <summary>Optional sheet title when opened in adaptive sheet mode.</summary>
    [Parameter]
    public string? SheetTitle { get; set; }

    /// <summary>Optional explicit accessibility label for the picker trigger.</summary>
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

    /// <summary>True when the popover or adaptive sheet is currently open.</summary>
    public bool IsOpen => _isOpen || _sheetOpen;

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        _cachedToday = DateOnly.FromDateTime(DateTime.Today);
    }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        bool changed = false;
        if (b.TryReadCascadingValue(name: null, out ViewportInfo nextVp) && !_viewport.Equals(nextVp))
        {
            _viewport = nextVp;
            changed = true;
        }

        if (b.TryReadCascadingValue(name: null, out IOverlayService? nextOv) && !ReferenceEquals(_overlayService, nextOv))
        {
            _overlayService = nextOv;
            changed = true;
        }

        return changed;
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        if (_cachedToday == default)
        {
            _cachedToday = DateOnly.FromDateTime(DateTime.Today);
        }

        float minH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 36f, ControlMetrics.MinTouchTargetPt);
        bool showClear = Clearable && !Disabled && Value.HasValue;

        InteractionState trigInteraction = Disabled ? default : b.GetInteraction(TriggerKey);
        bool hovered = trigInteraction.IsHovered;
        bool focused = trigInteraction.ShowFocusRing;
        StyleConditionFlags conditions = StyleConditionFlagsHelper.FromInteraction(in trigInteraction, Disabled);

        Style structuralOuter = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            GapColumn = 4f,
            MinWidth = Dimension.Px(190f),
        };
        StyleOverride visualOuter = StyleOverride.None;
        Style outerStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralOuter,
            in visualOuter,
            Style,
            StyleVariant,
            PublicClass,
            Unstyled,
            conditions,
            suppressGlobalRules: false,
            attachVisualEffect: !Disabled,
            out StyleOverride resolvedOuter);

        if (Disabled)
        {
            _isOpen = false;
            ControlRootStyleHelper.AttachDisabledDim(ref b, ref outerStyle, in resolvedOuter);
        }

        uint outerIdx = b.OpenBox(in outerStyle);
        ControlRootStyleHelper.ApplyChannels(ref b, outerIdx, in resolvedOuter);

        Style triggerStyle = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(0f),
            MinHeight = Dimension.Px(minH),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.SpaceBetween,
            GapColumn = 8f,
            Padding = new Edges(6f, 12f, 6f, 12f),
            BorderRadius = Corners.All(8f),
            Background = ColorToken.FromTheme(hovered ? ThemeColorId.SurfaceHover : ThemeColorId.Surface),
            BorderWidth = focused || IsOpen ? 1.5f : 1f,
            BorderColor = ColorToken.FromTheme(focused || IsOpen ? ThemeColorId.FocusRing : ThemeColorId.BorderSubtle),
        };
        ControlRootStyleHelper.StripUnstyledTriggerChrome(ref triggerStyle, Unstyled, focused || IsOpen);

        InteractionFlags triggerFlags = Disabled
            ? InteractionFlags.None
            : InteractionFlags.Clickable |
              InteractionFlags.Hoverable |
              InteractionFlags.Focusable |
              InteractionFlags.KeyInput |
              InteractionFlags.Ripple;

        uint triggerIdx = b.OpenBox(
            in triggerStyle,
            selfId.Value,
            TriggerKey,
            triggerFlags,
            Disabled ? ElementNode.NoEventSlot : TriggerSlotId);
        b.SetAccessibilityRole(triggerIdx, selfId.Value, TriggerKey, AccessibilityRole.ComboBox);
        AccessibilityStates triggerStates = IsOpen ? AccessibilityStates.Expanded : AccessibilityStates.Collapsed;
        if (Disabled)
        {
            triggerStates |= AccessibilityStates.Disabled;
        }

        b.SetAccessibilityState(triggerIdx, selfId.Value, TriggerKey, triggerStates);
        if (!string.IsNullOrEmpty(AriaLabel))
        {
            b.SetAccessibilityLabel(triggerIdx, selfId.Value, TriggerKey, AriaLabel);
        }

        b.SetTestId(triggerIdx, selfId.Value, TriggerKey, TestId);

        Span<byte> dtBuf = stackalloc byte[80];
        int dtLen = Value.HasValue ? FormatDateTimeUtf8(Value.Value, DateTimeFormat, Use24Hour, ShowSeconds, dtBuf) : 0;
        b.SetAccessibilityValue(triggerIdx, selfId.Value, TriggerKey, dtBuf[..dtLen]);

        Style textStyle = global::Ravia.Style.Default with
        {
            FontSize = 14f,
            TextColor = ColorToken.FromTheme(Value.HasValue ? ThemeColorId.TextPrimary : ThemeColorId.TextMuted),
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(0f),
            Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
        };
        if (Value.HasValue && dtLen > 0)
        {
            _ = b.Text(in textStyle, dtBuf[..dtLen]);
        }
        else
        {
            string ph = Placeholder ?? "Select date & time...";
            _ = b.Text(in textStyle, $"{ph}");
        }

        Style iconStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(16f),
            Height = Dimension.Px(16f),
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
            FlexShrink = 0f,
        };
        _ = b.Icon(in iconStyle, RaviaIcon.Calendar);

        if (_hasOpenedPopover)
        {
            RenderKeptAlivePopover(ref b, selfId);
        }

        b.CloseBox(); // trigger

        if (showClear)
        {
            RenderClearButton(ref b, selfId, minH);
        }

        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId == CloseSlotId && e.Kind == UiEventKind.Close)
        {
            if (_isOpen)
            {
                _isOpen = false;
                StateHasChanged();
            }

            return;
        }

        if (Disabled)
        {
            return;
        }

        if (slotId == DoneSlotId && e.Kind == UiEventKind.Click)
        {
            _isOpen = false;
            StateHasChanged();
            return;
        }

        if (slotId == ClearSlotId && e.Kind == UiEventKind.Click)
        {
            _isOpen = false;
            ValueChanged.Invoke(null);
            StateHasChanged();
            return;
        }

        if (slotId == TriggerSlotId)
        {
            if (e.Kind == UiEventKind.Click)
            {
                if (_isOpen)
                {
                    _isOpen = false;
                    StateHasChanged();
                }
                else
                {
                    OpenPicker();
                }
            }
            else if (e.Kind == UiEventKind.KeyDown && (KeyCode)e.KeyCode == KeyCode.Down && !IsOpen)
            {
                OpenPicker();
            }
        }
    }

    private void RenderKeptAlivePopover(scoped ref FrameBuilder b, ComponentId selfId)
    {
        if (!_springInitialized)
        {
            b.SetSpringValue(selfId, PopoverSpringKey, _isOpen ? 1f : 0f, in PopoverSpring);
            _springInitialized = true;
        }

        float openT = b.UseSpring(selfId, PopoverSpringKey, _isOpen ? 1f : 0f, in PopoverSpring, out bool isAnimating);
        bool visible = _isOpen || isAnimating || openT > 0.01f;

        if (!visible)
        {
            Style hidden = global::Ravia.Style.Default with { Flags = StyleFlags.DisplayNone };
            _ = b.OpenBox(in hidden);
            RenderCalendarAndTimeChildren(ref b, selfId, horizontal: true);
            b.CloseBox();
            return;
        }

        bool interactive = _isOpen;
        Style portalStyle = global::Ravia.Style.Default with { Direction = FlexDirection.Column };
        _ = b.OpenOverlay(
            in portalStyle,
            Placement,
            offsetPx: 6,
            dismissOnOutsideClick: interactive,
            trapFocus: interactive,
            occludesPointer: interactive,
            componentId: selfId.Value,
            stableKey: PortalKey,
            interaction: InteractionFlags.None,
            eventSlotId: interactive ? CloseSlotId : ElementNode.NoEventSlot);

        float clampedT = Math.Clamp(openT, 0f, 1f);
        float scale = 0.94f + (0.06f * clampedT);
        Style cardStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            GapRow = 10f,
            Padding = new Edges(10f, 10f, 10f, 10f),
            BorderRadius = Corners.All(10f),
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            ShadowBlur = 18f,
            ShadowOffsetY = 6f,
            ShadowColor = ColorToken.FromTheme(ThemeColorId.Shadow),
        };
        if (clampedT < 0.999f)
        {
            var fx = new VisualEffect(0f, 0f, scale, scale, clampedT);
            b.AttachVisualEffect(ref cardStyle, in fx);
        }

        _ = b.OpenBox(in cardStyle);
        RenderCalendarAndTimeChildren(ref b, selfId, horizontal: _viewport.SizeClass != WindowSizeClass.Compact);

        float doneH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 32f, ControlMetrics.MinTouchTargetPt);
        Style doneStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            MinHeight = Dimension.Px(doneH),
            BorderRadius = Corners.All(8f),
            Background = ColorToken.FromTheme(ThemeColorId.BadgeBackground),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BadgeBorder),
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            Flags = StyleFlags.RoleButton,
        };
        _ = b.OpenBox(
            in doneStyle,
            selfId.Value,
            DoneBtnKey,
            InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple,
            DoneSlotId);
        Style doneTxt = global::Ravia.Style.Default with
        {
            FontSize = 13f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.BadgeText),
            Flags = StyleFlags.TextNoWrap,
        };
        _ = b.Text(in doneTxt, "Done"u8);
        b.CloseBox();

        b.CloseBox(); // card
        b.CloseOverlay();
    }

    private void RenderCalendarAndTimeChildren(scoped ref FrameBuilder b, ComponentId selfId, bool horizontal)
    {
        Style splitStyle = global::Ravia.Style.Default with
        {
            Direction = horizontal ? FlexDirection.Row : FlexDirection.Column,
            AlignItems = horizontal ? AlignItems.Center : AlignItems.Stretch,
            GapRow = 10f,
            GapColumn = 10f,
        };
        _ = b.OpenBox(in splitStyle);

        DateOnly? currentDate = Value.HasValue ? DateOnly.FromDateTime(Value.Value) : null;
        DateOnly? minDate = MinDateTime.HasValue ? DateOnly.FromDateTime(MinDateTime.Value) : null;
        DateOnly? maxDate = MaxDateTime.HasValue ? DateOnly.FromDateTime(MaxDateTime.Value) : null;

        if (!b.TryGetChild(selfId, CalendarCallSiteId, 0u, out Calendar? cal, out ComponentId calId))
        {
            cal = new Calendar { SuppressGlobalTargetStyle = true };
            calId = b.MountChild(selfId, CalendarCallSiteId, 0u, cal);
        }

        bool calChanged = false;
        if (cal.Value != currentDate) { cal.Value = currentDate; calChanged = true; }
        if (cal.ValueChanged != _datePickedCallback) { cal.ValueChanged = _datePickedCallback; calChanged = true; }
        if (cal.MinDate != minDate) { cal.MinDate = minDate; calChanged = true; }
        if (cal.MaxDate != maxDate) { cal.MaxDate = maxDate; calChanged = true; }
        if (cal.FirstDayOfWeek != FirstDayOfWeek) { cal.FirstDayOfWeek = FirstDayOfWeek; calChanged = true; }
        if (cal.Today != Today) { cal.Today = Today; calChanged = true; }
        if (cal.Disabled != Disabled) { cal.Disabled = Disabled; calChanged = true; }
        b.RenderChild(cal, calId, paramsChanged: calChanged);

        DateOnly effectiveDate = currentDate ?? (Today ?? _cachedToday);
        TimeOnly currentTime = Value.HasValue ? TimeOnly.FromDateTime(Value.Value) : new TimeOnly(0, 0);
        TimeOnly? minTime = minDate.HasValue && effectiveDate == minDate.Value
            ? TimeOnly.FromDateTime(MinDateTime!.Value)
            : null;
        TimeOnly? maxTime = maxDate.HasValue && effectiveDate == maxDate.Value
            ? TimeOnly.FromDateTime(MaxDateTime!.Value)
            : null;

        if (!b.TryGetChild(selfId, TimeCallSiteId, 0u, out TimeSelector? sel, out ComponentId selId))
        {
            sel = new TimeSelector { SuppressGlobalTargetStyle = true };
            selId = b.MountChild(selfId, TimeCallSiteId, 0u, sel);
        }

        bool selChanged = false;
        if (sel.Value != currentTime) { sel.Value = currentTime; selChanged = true; }
        if (sel.ValueChanged != _timeChangedCallback) { sel.ValueChanged = _timeChangedCallback; selChanged = true; }
        if (sel.MinTime != minTime) { sel.MinTime = minTime; selChanged = true; }
        if (sel.MaxTime != maxTime) { sel.MaxTime = maxTime; selChanged = true; }
        if (sel.MinuteStep != MinuteStep) { sel.MinuteStep = MinuteStep; selChanged = true; }
        if (sel.Use24Hour != Use24Hour) { sel.Use24Hour = Use24Hour; selChanged = true; }
        if (sel.ShowSeconds != ShowSeconds) { sel.ShowSeconds = ShowSeconds; selChanged = true; }
        if (sel.Disabled != Disabled) { sel.Disabled = Disabled; selChanged = true; }
        b.RenderChild(sel, selId, paramsChanged: selChanged);

        b.CloseBox();
    }

    private void RenderClearButton(scoped ref FrameBuilder b, ComponentId selfId, float minH)
    {
        float clearSize = ControlMetrics.ResolveMinWidth(_viewport.InputModality, 32f, ControlMetrics.MinTouchTargetPt);
        bool clearHover = b.IsHovered(selfId.Value, ClearBtnKey);
        bool clearFocus = b.ShouldShowFocusRing(selfId.Value, ClearBtnKey);
        Style clearStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(clearSize),
            Height = Dimension.Px(minH),
            BorderRadius = Corners.All(8f),
            Background = ColorToken.FromTheme(clearHover ? ThemeColorId.SurfaceHover : ThemeColorId.Surface),
            BorderWidth = clearFocus ? 1.5f : 1f,
            BorderColor = ColorToken.FromTheme(clearFocus ? ThemeColorId.FocusRing : ThemeColorId.BorderSubtle),
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            FlexShrink = 0f,
            Flags = StyleFlags.RoleButton,
        };
        uint clearIdx = b.OpenBox(
            in clearStyle,
            selfId.Value,
            ClearBtnKey,
            InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple,
            ClearSlotId);
        b.SetAccessibilityLabel(clearIdx, selfId.Value, ClearBtnKey, "Clear date and time");
        Style xIcon = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(14f),
            Height = Dimension.Px(14f),
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
        };
        _ = b.Icon(in xIcon, RaviaIcon.Close);
        b.CloseBox();
    }

    private void OnCalendarDatePicked(DateOnly? date)
    {
        if (!date.HasValue)
        {
            return;
        }

        TimeOnly preservedTime = Value.HasValue ? TimeOnly.FromDateTime(Value.Value) : new TimeOnly(0, 0);
        DateTime next = ClampDateTime(date.Value.ToDateTime(preservedTime), MinDateTime, MaxDateTime);
        if (Value != next)
        {
            ValueChanged.Invoke(next);
        }

        StateHasChanged();
    }

    private void OnTimeStepped(TimeOnly time)
    {
        DateOnly seedDate = Value.HasValue
            ? DateOnly.FromDateTime(Value.Value)
            : (Today ?? (_cachedToday != default ? _cachedToday : DateOnly.FromDateTime(DateTime.Today)));
        DateTime next = ClampDateTime(seedDate.ToDateTime(time), MinDateTime, MaxDateTime);
        if (Value != next)
        {
            ValueChanged.Invoke(next);
        }

        StateHasChanged();
    }

    private void OpenPicker()
    {
        bool useSheet = _overlayService is not null &&
            (Presentation == PickerPresentationMode.Sheet ||
             (Presentation == PickerPresentationMode.Auto && _viewport.SizeClass == WindowSizeClass.Compact));

        if (useSheet)
        {
            OpenAdaptiveSheet();
            return;
        }

        _isOpen = true;
        _hasOpenedPopover = true;
        StateHasChanged();
    }

    private void OpenAdaptiveSheet()
    {
        if (_sheetOpen || _overlayService is null)
        {
            return;
        }

        _sheetOpen = true;
        StateHasChanged();

        DateTime? capturedValue = Value;
        DateTime? capturedMin = MinDateTime;
        DateTime? capturedMax = MaxDateTime;
        int capturedStep = MinuteStep;
        bool captured24h = Use24Hour;
        bool capturedSec = ShowSeconds;
        DayOfWeek capturedFirstDow = FirstDayOfWeek;
        DateOnly? capturedToday = Today ?? _cachedToday;
        bool capturedClearable = Clearable;
        string title = SheetTitle ?? Placeholder ?? "Select Date & Time";
        IOverlayService service = _overlayService;

        RunAsync(async () =>
        {
            try
            {
                OverlayResult<DateTimePickerSheetResult> result = await service.ShowSheetAsync<DateTimePickerSheetResult>(
                    new SheetOptions(title, CompactHeightFraction: 0.78f),
                    () => new DateTimePickerSheetModal
                    {
                        SelectedDateTime = capturedValue,
                        MinDateTime = capturedMin,
                        MaxDateTime = capturedMax,
                        MinuteStep = capturedStep,
                        Use24Hour = captured24h,
                        ShowSeconds = capturedSec,
                        FirstDayOfWeek = capturedFirstDow,
                        Today = capturedToday,
                        Clearable = capturedClearable,
                    }).ConfigureAwait(true);

                if (IsUnmounted)
                {
                    return;
                }

                if (result.IsConfirmed)
                {
                    DateTime? next = result.Value.Cleared ? null : result.Value.Value;
                    if (next != Value)
                    {
                        ValueChanged.Invoke(next);
                    }
                }
            }
            finally
            {
                _sheetOpen = false;
                if (!IsUnmounted)
                {
                    StateHasChanged();
                }
            }
        });
    }

    internal static DateTime ClampDateTime(DateTime value, DateTime? min, DateTime? max)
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

    internal static int FormatDateTimeUtf8(
        DateTime value,
        string? format,
        bool use24Hour,
        bool showSeconds,
        Span<byte> destination)
    {
        ReadOnlySpan<char> fmt = !string.IsNullOrEmpty(format)
            ? format.AsSpan()
            : use24Hour
                ? (showSeconds ? "yyyy-MM-dd HH:mm:ss".AsSpan() : "yyyy-MM-dd HH:mm".AsSpan())
                : (showSeconds ? "yyyy-MM-dd hh:mm:ss tt".AsSpan() : "yyyy-MM-dd hh:mm tt".AsSpan());
        try
        {
            if (value.TryFormat(destination, out int written, fmt, CultureInfo.InvariantCulture))
            {
                return written;
            }
        }
        catch (FormatException)
        {
        }

        return value.TryFormat(destination, out int fallback, "yyyy-MM-dd HH:mm".AsSpan(), CultureInfo.InvariantCulture)
            ? fallback
            : 0;
    }
}
