using System.Globalization;

namespace Ravia.Controls;

/// <summary>
/// Adaptive <see cref="DateOnly"/> picker displaying a zero-GC formatted date trigger with optional
/// sibling Clear button and opening either an anchored <see cref="StyleFlags.OverlayPortal"/>
/// <see cref="Calendar"/> popover (<see cref="WindowSizeClass.Medium"/>/<see cref="WindowSizeClass.Expanded"/>)
/// or an adaptive modal sheet via cascaded <see cref="IOverlayService"/> on
/// <see cref="WindowSizeClass.Compact"/> (0 B steady-state GC).
/// </summary>
[RaviaStyleTarget("DatePicker")]
public sealed class DatePicker : RaviaComponent
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.DatePicker;

    private const uint TriggerKey = 0x4454_5054u; // 'DTPT'
    private const uint ClearBtnKey = 0x4454_5043u; // 'DTPC'
    private const uint PortalKey = 0x4454_5050u; // 'DTPP'
    private const uint PresenceCallSiteId = 1u;
    private const uint CalendarCallSiteId = 2u;

    private const ushort TriggerSlotId = 1;
    private const ushort ClearSlotId = 2;
    private const ushort CloseSlotId = 3;

    private static readonly RenderFragmentDelegate s_renderPopoverThunk = static (owner, ref b, ownerId, _) =>
        ((DatePicker)owner).RenderPopoverCalendar(ref b, ownerId);

    private static readonly RaviaCallbackDelegate s_onExitCompleteThunk = static owner =>
        ((DatePicker)owner).OnPopoverExitComplete();

    private static readonly RaviaCallbackDelegate<DateOnly?> s_onCalendarPickedThunk = static (owner, date) =>
        ((DatePicker)owner).OnCalendarDateSelected(date);

    private readonly RaviaCallback _exitCallback;
    private readonly RaviaCallback<DateOnly?> _calendarPickedCallback;
    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private IOverlayService? _overlayService;
    private bool _isOpen;
    private bool _portalMounted;
    private bool _sheetOpen;

    /// <summary>Creates a <see cref="DatePicker"/> control.</summary>
    public DatePicker()
    {
        _exitCallback = new RaviaCallback(this, s_onExitCompleteThunk);
        _calendarPickedCallback = new RaviaCallback<DateOnly?>(this, s_onCalendarPickedThunk);
    }

    /// <summary>Currently selected date, or <c>null</c> when unset.</summary>
    [Parameter]
    public DateOnly? Value { get; set; }

    /// <summary>Zero-GC callback invoked when date changes or clears (supports <c>@bind-Value</c>).</summary>
    [Parameter]
    public RaviaCallback<DateOnly?> ValueChanged { get; set; }

    /// <summary>Optional inclusive minimum selectable date.</summary>
    [Parameter]
    public DateOnly? MinDate { get; set; }

    /// <summary>Optional inclusive maximum selectable date.</summary>
    [Parameter]
    public DateOnly? MaxDate { get; set; }

    /// <summary>First day of week column in the calendar grid (default <see cref="DayOfWeek.Monday"/>).</summary>
    [Parameter]
    public DayOfWeek FirstDayOfWeek { get; set; } = DayOfWeek.Monday;

    /// <summary>Optional override for "today" highlighting (useful for deterministic tests).</summary>
    [Parameter]
    public DateOnly? Today { get; set; }

    /// <summary>Placeholder text displayed when <see cref="Value"/> is <c>null</c>.</summary>
    [Parameter]
    public string? Placeholder { get; set; }

    /// <summary><see cref="IUtf8SpanFormattable"/> format string for displaying <see cref="Value"/> (default <c>"yyyy-MM-dd"</c>).</summary>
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

    /// <summary>True when the calendar popover or adaptive sheet is currently open.</summary>
    public bool IsOpen => _isOpen || _sheetOpen;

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
            MinWidth = Dimension.Px(160f),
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
            if (_isOpen)
            {
                _isOpen = false;
            }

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

        Span<byte> dateBuf = stackalloc byte[64];
        int dateLen = Value.HasValue ? FormatDateUtf8(Value.Value, DateFormat, dateBuf) : 0;
        b.SetAccessibilityValue(triggerIdx, selfId.Value, TriggerKey, dateBuf[..dateLen]);

        Style textStyle = global::Ravia.Style.Default with
        {
            FontSize = 14f,
            TextColor = ColorToken.FromTheme(Value.HasValue ? ThemeColorId.TextPrimary : ThemeColorId.TextMuted),
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(0f),
            Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
        };
        if (Value.HasValue && dateLen > 0)
        {
            _ = b.Text(in textStyle, dateBuf[..dateLen]);
        }
        else
        {
            string ph = Placeholder ?? "Select date...";
            _ = b.Text(in textStyle, $"{ph}");
        }

        Style calIconStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(16f),
            Height = Dimension.Px(16f),
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
            FlexShrink = 0f,
        };
        _ = b.Icon(in calIconStyle, RaviaIcon.Calendar);

        if (_portalMounted)
        {
            bool exiting = !_isOpen;
            Style portalStyle = global::Ravia.Style.Default with
            {
                Direction = FlexDirection.Column,
            };
            _ = b.OpenOverlay(
                in portalStyle,
                Placement,
                offsetPx: 6,
                dismissOnOutsideClick: !exiting,
                trapFocus: !exiting,
                occludesPointer: !exiting,
                componentId: selfId.Value,
                stableKey: PortalKey,
                interaction: InteractionFlags.None,
                eventSlotId: exiting ? ElementNode.NoEventSlot : CloseSlotId);

            if (!b.TryGetChild(selfId, PresenceCallSiteId, 0u, out AnimatedPresence? presence, out ComponentId presenceId))
            {
                presence = new AnimatedPresence();
                presenceId = b.MountChild(selfId, PresenceCallSiteId, 0u, presence);
            }

            bool changed = false;
            if (presence.Visible != _isOpen) { presence.Visible = _isOpen; changed = true; }
            if (!presence.Enter.Equals(PresenceTransition.ScaleFade)) { presence.Enter = PresenceTransition.ScaleFade; changed = true; }
            if (!presence.Exit.Equals(PresenceTransition.ScaleFade)) { presence.Exit = PresenceTransition.ScaleFade; changed = true; }
            if (presence.OnExitComplete != _exitCallback) { presence.OnExitComplete = _exitCallback; changed = true; }
            var frag = new RenderFragment(this, selfId, s_renderPopoverThunk);
            if (presence.ChildContent != frag) { presence.ChildContent = frag; changed = true; }

            b.RenderChild(presence, presenceId, paramsChanged: changed, forceRender: true);
            b.CloseOverlay();
        }

        b.CloseBox(); // trigger

        if (showClear)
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
            b.SetAccessibilityLabel(clearIdx, selfId.Value, ClearBtnKey, "Clear date");
            Style xIcon = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(14f),
                Height = Dimension.Px(14f),
                TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
            };
            _ = b.Icon(in xIcon, RaviaIcon.Close);
            b.CloseBox();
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
        _portalMounted = true;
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

        DateOnly? capturedValue = Value;
        DateOnly? capturedMin = MinDate;
        DateOnly? capturedMax = MaxDate;
        DayOfWeek capturedFirstDow = FirstDayOfWeek;
        DateOnly? capturedToday = Today;
        bool capturedClearable = Clearable;
        string title = SheetTitle ?? Placeholder ?? "Select Date";
        IOverlayService service = _overlayService;

        RunAsync(async () =>
        {
            try
            {
                OverlayResult<DatePickerSheetResult> result = await service.ShowSheetAsync<DatePickerSheetResult>(
                    new SheetOptions(title, CompactHeightFraction: 0.65f),
                    () => new DatePickerSheetModal
                    {
                        SelectedDate = capturedValue,
                        MinDate = capturedMin,
                        MaxDate = capturedMax,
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
                    DateOnly? next = result.Value.Cleared ? null : result.Value.Value;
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

    private void OnCalendarDateSelected(DateOnly? date)
    {
        _isOpen = false;
        if (date != Value)
        {
            ValueChanged.Invoke(date);
        }

        StateHasChanged();
    }

    private void OnPopoverExitComplete()
    {
        if (_isOpen)
        {
            return;
        }

        _portalMounted = false;
        StateHasChanged();
    }

    private void RenderPopoverCalendar(scoped ref FrameBuilder b, ComponentId selfId)
    {
        Style shadowWrap = global::Ravia.Style.Default with
        {
            BorderRadius = Corners.All(10f),
            ShadowBlur = 18f,
            ShadowOffsetY = 6f,
            ShadowColor = ColorToken.FromTheme(ThemeColorId.Shadow),
        };
        _ = b.OpenBox(in shadowWrap);

        if (!b.TryGetChild(selfId, CalendarCallSiteId, 0u, out Calendar? cal, out ComponentId calId))
        {
            cal = new Calendar { SuppressGlobalTargetStyle = true };
            calId = b.MountChild(selfId, CalendarCallSiteId, 0u, cal);
        }

        bool changed = false;
        if (cal.Value != Value) { cal.Value = Value; changed = true; }
        if (cal.ValueChanged != _calendarPickedCallback) { cal.ValueChanged = _calendarPickedCallback; changed = true; }
        if (cal.MinDate != MinDate) { cal.MinDate = MinDate; changed = true; }
        if (cal.MaxDate != MaxDate) { cal.MaxDate = MaxDate; changed = true; }
        if (cal.FirstDayOfWeek != FirstDayOfWeek) { cal.FirstDayOfWeek = FirstDayOfWeek; changed = true; }
        if (cal.Today != Today) { cal.Today = Today; changed = true; }
        if (cal.Disabled != Disabled) { cal.Disabled = Disabled; changed = true; }

        b.RenderChild(cal, calId, paramsChanged: changed);
        b.CloseBox();
    }

    internal static int FormatDateUtf8(DateOnly date, string? format, Span<byte> destination)
    {
        ReadOnlySpan<char> fmt = string.IsNullOrEmpty(format) ? "yyyy-MM-dd".AsSpan() : format.AsSpan();
        try
        {
            if (date.TryFormat(destination, out int written, fmt, CultureInfo.InvariantCulture))
            {
                return written;
            }
        }
        catch (FormatException)
        {
            // Fall back cleanly to ISO-8601 on invalid caller DateFormat.
        }

        return date.TryFormat(destination, out int fallback, "yyyy-MM-dd".AsSpan(), CultureInfo.InvariantCulture)
            ? fallback
            : 0;
    }
}
