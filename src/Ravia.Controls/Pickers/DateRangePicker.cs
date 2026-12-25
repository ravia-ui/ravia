namespace Ravia.Controls;

/// <summary>
/// Adaptive <see cref="DateRange"/> picker supporting two-click range selection, reverse-click auto-swap
/// normalization, inclusive <see cref="MaxSpanDays"/> out-of-span date disabling and clamping, live hover
/// range preview, <c>Escape</c>/outside-click <c>_pendingStart</c> reset, zero-GC UTF-8 trigger formatting,
/// <see cref="StyleFlags.DisplayNone"/> kept-alive popover on <see cref="WindowSizeClass.Medium"/> /
/// <see cref="WindowSizeClass.Expanded"/> (0 B steady-state GC across repeated open/select/close/re-open),
/// and adaptive modal bottom sheets on <see cref="WindowSizeClass.Compact"/>.
/// </summary>
[RaviaStyleTarget("DateRangePicker")]
public sealed class DateRangePicker : RaviaComponent
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.DateRangePicker;

    private const uint TriggerKey = 0x4452_5054u; // 'DRPT'
    private const uint ClearBtnKey = 0x4452_5043u; // 'DRPC'
    private const uint PortalKey = 0x4452_5050u; // 'DRPP'
    private const uint PopoverSpringKey = 0x4452_5053u; // 'DRPS'
    private const uint CalendarCallSiteId = 1u;

    private const ushort TriggerSlotId = 1;
    private const ushort ClearSlotId = 2;
    private const ushort CloseSlotId = 3;

    private static readonly SpringConfig PopoverSpring = new(stiffness: 420f, damping: 34f, mass: 1f, positionEpsilon: 0.01f);

    private static readonly RaviaCallbackDelegate<DateOnly?> s_onDayClickedThunk = static (owner, date) =>
        ((DateRangePicker)owner).OnCalendarDayClicked(date);

    private static readonly RaviaCallbackDelegate<DateOnly?> s_onDayHoveredThunk = static (owner, date) =>
        ((DateRangePicker)owner).OnCalendarDayHovered(date);

    private readonly RaviaCallback<DateOnly?> _dayClickedCallback;
    private readonly RaviaCallback<DateOnly?> _dayHoveredCallback;
    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private IOverlayService? _overlayService;
    private DateOnly? _pendingStart;
    private DateOnly? _hoveredDate;
    private bool _isOpen;
    private bool _hasOpenedPopover;
    private bool _springInitialized;
    private bool _sheetOpen;

    /// <summary>Creates a <see cref="DateRangePicker"/> control.</summary>
    public DateRangePicker()
    {
        _dayClickedCallback = new RaviaCallback<DateOnly?>(this, s_onDayClickedThunk);
        _dayHoveredCallback = new RaviaCallback<DateOnly?>(this, s_onDayHoveredThunk);
    }

    /// <summary>Currently selected inclusive date range, or <c>null</c> when unset.</summary>
    [Parameter]
    public DateRange? Value { get; set; }

    /// <summary>Zero-GC callback invoked when a complete range is committed or cleared (supports <c>@bind-Value</c>).</summary>
    [Parameter]
    public RaviaCallback<DateRange?> ValueChanged { get; set; }

    /// <summary>Optional inclusive minimum selectable date.</summary>
    [Parameter]
    public DateOnly? MinDate { get; set; }

    /// <summary>Optional inclusive maximum selectable date.</summary>
    [Parameter]
    public DateOnly? MaxDate { get; set; }

    /// <summary>Optional inclusive maximum span in days (<c>&lt;= 0</c> = unlimited; same-day range counts as <c>1</c>).</summary>
    [Parameter]
    public int MaxSpanDays { get; set; }

    /// <summary>First day of week column in the calendar grid (default <see cref="DayOfWeek.Monday"/>).</summary>
    [Parameter]
    public DayOfWeek FirstDayOfWeek { get; set; } = DayOfWeek.Monday;

    /// <summary>Optional override for "today" highlighting (useful for deterministic tests).</summary>
    [Parameter]
    public DateOnly? Today { get; set; }

    /// <summary>Placeholder text displayed when <see cref="Value"/> is <c>null</c>.</summary>
    [Parameter]
    public string? Placeholder { get; set; }

    /// <summary><see cref="IUtf8SpanFormattable"/> format string for start and end dates (default <c>"yyyy-MM-dd"</c>).</summary>
    [Parameter]
    public string DateFormat { get; set; } = "yyyy-MM-dd";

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

    /// <summary>True when the range popover or adaptive sheet is currently open.</summary>
    public bool IsOpen => _isOpen || _sheetOpen;

    /// <summary>Active Click-1 pending anchor date awaiting Click 2 (<c>null</c> when idle or dismissed).</summary>
    public DateOnly? PendingStart => _pendingStart;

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
            MinWidth = Dimension.Px(220f),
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
            _pendingStart = null;
            _hoveredDate = null;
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

        Span<byte> rangeBuf = stackalloc byte[96];
        int rangeLen = Value.HasValue ? FormatRangeUtf8(Value.Value.Normalize(), DateFormat, rangeBuf) : 0;
        b.SetAccessibilityValue(triggerIdx, selfId.Value, TriggerKey, rangeBuf[..rangeLen]);

        Style textStyle = global::Ravia.Style.Default with
        {
            FontSize = 14f,
            TextColor = ColorToken.FromTheme(Value.HasValue ? ThemeColorId.TextPrimary : ThemeColorId.TextMuted),
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(0f),
            Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
        };
        if (Value.HasValue && rangeLen > 0)
        {
            _ = b.Text(in textStyle, rangeBuf[..rangeLen]);
        }
        else
        {
            string ph = Placeholder ?? "Select date range...";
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
            if (_isOpen || _pendingStart.HasValue)
            {
                _isOpen = false;
                _pendingStart = null;
                _hoveredDate = null;
                StateHasChanged();
            }

            return;
        }

        if (Disabled)
        {
            return;
        }

        if (slotId == ClearSlotId && e.Kind == UiEventKind.Click)
        {
            _isOpen = false;
            _pendingStart = null;
            _hoveredDate = null;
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
                    _pendingStart = null;
                    _hoveredDate = null;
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
            RenderCalendarChild(ref b, selfId);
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
            BorderRadius = Corners.All(10f),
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
        RenderCalendarChild(ref b, selfId);
        b.CloseBox();
        b.CloseOverlay();
    }

    private void RenderCalendarChild(scoped ref FrameBuilder b, ComponentId selfId)
    {
        if (!b.TryGetChild(selfId, CalendarCallSiteId, 0u, out Calendar? cal, out ComponentId calId))
        {
            cal = new Calendar { SuppressGlobalTargetStyle = true };
            calId = b.MountChild(selfId, CalendarCallSiteId, 0u, cal);
        }

        DateOnly? rangeStart;
        DateOnly? rangeEnd;
        if (_pendingStart.HasValue)
        {
            rangeStart = _pendingStart.Value;
            rangeEnd = _hoveredDate ?? _pendingStart.Value;
        }
        else if (Value.HasValue)
        {
            DateRange norm = Value.Value.Normalize();
            rangeStart = norm.Start;
            rangeEnd = norm.End;
        }
        else
        {
            rangeStart = null;
            rangeEnd = null;
        }

        bool changed = false;
        if (cal.Value != rangeStart) { cal.Value = rangeStart; changed = true; }
        if (cal.ValueChanged != _dayClickedCallback) { cal.ValueChanged = _dayClickedCallback; changed = true; }
        if (cal.DayHovered != _dayHoveredCallback) { cal.DayHovered = _dayHoveredCallback; changed = true; }
        if (cal.MinDate != MinDate) { cal.MinDate = MinDate; changed = true; }
        if (cal.MaxDate != MaxDate) { cal.MaxDate = MaxDate; changed = true; }
        if (cal.FirstDayOfWeek != FirstDayOfWeek) { cal.FirstDayOfWeek = FirstDayOfWeek; changed = true; }
        if (cal.Today != Today) { cal.Today = Today; changed = true; }
        if (cal.Disabled != Disabled) { cal.Disabled = Disabled; changed = true; }
        if (cal.RangeStart != rangeStart) { cal.RangeStart = rangeStart; changed = true; }
        if (cal.RangeEnd != rangeEnd) { cal.RangeEnd = rangeEnd; changed = true; }
        if (cal.RangeDisableOutsideStart != _pendingStart) { cal.RangeDisableOutsideStart = _pendingStart; changed = true; }
        if (cal.RangeMaxSpanDays != MaxSpanDays) { cal.RangeMaxSpanDays = MaxSpanDays; changed = true; }

        b.RenderChild(cal, calId, paramsChanged: changed);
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
        b.SetAccessibilityLabel(clearIdx, selfId.Value, ClearBtnKey, "Clear date range");
        Style xIcon = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(14f),
            Height = Dimension.Px(14f),
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
        };
        _ = b.Icon(in xIcon, RaviaIcon.Close);
        b.CloseBox();
    }

    private void OnCalendarDayClicked(DateOnly? clicked)
    {
        if (!clicked.HasValue)
        {
            return;
        }

        if (!_pendingStart.HasValue)
        {
            _pendingStart = clicked.Value;
            _hoveredDate = clicked.Value;
            StateHasChanged();
            return;
        }

        DateRange committed = ClampRangeToMaxSpan(_pendingStart.Value, clicked.Value, MaxSpanDays);
        _pendingStart = null;
        _hoveredDate = null;
        _isOpen = false;
        if (Value != committed)
        {
            ValueChanged.Invoke(committed);
        }

        StateHasChanged();
    }

    private void OnCalendarDayHovered(DateOnly? hovered)
    {
        if (!_pendingStart.HasValue)
        {
            return;
        }

        if (_hoveredDate != hovered)
        {
            _hoveredDate = hovered;
            StateHasChanged();
        }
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

        DateRange? capturedValue = Value;
        DateOnly? capturedMin = MinDate;
        DateOnly? capturedMax = MaxDate;
        int capturedMaxSpan = MaxSpanDays;
        DayOfWeek capturedFirstDow = FirstDayOfWeek;
        DateOnly? capturedToday = Today;
        bool capturedClearable = Clearable;
        string title = SheetTitle ?? Placeholder ?? "Select Date Range";
        IOverlayService service = _overlayService;

        RunAsync(async () =>
        {
            try
            {
                OverlayResult<DateRangePickerSheetResult> result = await service.ShowSheetAsync<DateRangePickerSheetResult>(
                    new SheetOptions(title, CompactHeightFraction: 0.68f),
                    () => new DateRangePickerSheetModal
                    {
                        SelectedRange = capturedValue,
                        MinDate = capturedMin,
                        MaxDate = capturedMax,
                        MaxSpanDays = capturedMaxSpan,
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
                    DateRange? next = result.Value.Cleared ? null : result.Value.Value;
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

    internal static DateRange ClampRangeToMaxSpan(DateOnly anchor, DateOnly second, int maxSpanDays)
    {
        if (maxSpanDays > 0)
        {
            int maxDelta = maxSpanDays - 1;
            int delta = second.DayNumber - anchor.DayNumber;
            if (delta > maxDelta)
            {
                second = anchor.AddDays(maxDelta);
            }
            else if (delta < -maxDelta)
            {
                second = anchor.AddDays(-maxDelta);
            }
        }

        return new DateRange(anchor, second).Normalize();
    }

    internal static int FormatRangeUtf8(DateRange range, string? format, Span<byte> destination)
    {
        int len = DatePicker.FormatDateUtf8(range.Start, format, destination);
        ReadOnlySpan<byte> sep = " – "u8;
        if (len + sep.Length < destination.Length)
        {
            sep.CopyTo(destination[len..]);
            len += sep.Length;
            len += DatePicker.FormatDateUtf8(range.End, format, destination[len..]);
        }

        return len;
    }
}
