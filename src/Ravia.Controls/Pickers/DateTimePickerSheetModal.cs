namespace Ravia.Controls;

/// <summary>
/// Adaptive modal bottom-sheet body hosted by <see cref="OverlayHost"/> when <see cref="DateTimePicker"/>
/// opens in <see cref="PickerPresentationMode.Sheet"/> or <see cref="WindowSizeClass.Compact"/> mode.
/// </summary>
internal sealed class DateTimePickerSheetModal : RaviaModalComponent<DateTimePickerSheetResult>
{
    private const uint CalendarCallSiteId = 1u;
    private const uint TimeCallSiteId = 2u;
    private const uint DoneBtnKey = 0x4454_5344u; // 'DTSD'
    private const uint ClearBtnKey = 0x4454_5343u; // 'DTSC'
    private const ushort DoneSlotId = 1;
    private const ushort ClearSlotId = 2;

    private static readonly RaviaCallbackDelegate<DateOnly?> s_onDateThunk = static (owner, d) =>
        ((DateTimePickerSheetModal)owner).OnDateEdited(d);

    private static readonly RaviaCallbackDelegate<TimeOnly> s_onTimeThunk = static (owner, t) =>
        ((DateTimePickerSheetModal)owner).OnTimeEdited(t);

    private readonly RaviaCallback<DateOnly?> _dateCallback;
    private readonly RaviaCallback<TimeOnly> _timeCallback;
    private ViewportInfo _viewport = ViewportInfo.Create(390f, 844f, 1f, SafeAreaInsets.Zero);
    private DateTime _draft;
    private bool _initialized;

    public DateTimePickerSheetModal()
    {
        _dateCallback = new RaviaCallback<DateOnly?>(this, s_onDateThunk);
        _timeCallback = new RaviaCallback<TimeOnly>(this, s_onTimeThunk);
    }

    [Parameter]
    public DateTime? SelectedDateTime { get; set; }

    [Parameter]
    public DateTime? MinDateTime { get; set; }

    [Parameter]
    public DateTime? MaxDateTime { get; set; }

    [Parameter]
    public int MinuteStep { get; set; } = 1;

    [Parameter]
    public bool Use24Hour { get; set; } = true;

    [Parameter]
    public bool ShowSeconds { get; set; }

    [Parameter]
    public DayOfWeek FirstDayOfWeek { get; set; } = DayOfWeek.Monday;

    [Parameter]
    public DateOnly? Today { get; set; }

    [Parameter]
    public bool Clearable { get; set; }

    protected override void OnInitialized()
    {
        EnsureDraft();
    }

    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        bool changed = base.ApplyCascadingParameters(ref b);
        if (b.TryReadCascadingValue(name: null, out ViewportInfo next) && !_viewport.Equals(next))
        {
            _viewport = next;
            changed = true;
        }

        return changed;
    }

    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        EnsureDraft();

        Style root = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
            GapRow = 10f,
        };
        _ = b.OpenBox(in root);

        DateOnly draftDate = DateOnly.FromDateTime(_draft);
        TimeOnly draftTime = TimeOnly.FromDateTime(_draft);
        DateOnly? minDate = MinDateTime.HasValue ? DateOnly.FromDateTime(MinDateTime.Value) : null;
        DateOnly? maxDate = MaxDateTime.HasValue ? DateOnly.FromDateTime(MaxDateTime.Value) : null;

        if (!b.TryGetChild(selfId, CalendarCallSiteId, 0u, out Calendar? cal, out ComponentId calId))
        {
            cal = new Calendar { SuppressGlobalTargetStyle = true };
            calId = b.MountChild(selfId, CalendarCallSiteId, 0u, cal);
        }

        bool calChanged = false;
        if (cal.Value != draftDate) { cal.Value = draftDate; calChanged = true; }
        if (cal.ValueChanged != _dateCallback) { cal.ValueChanged = _dateCallback; calChanged = true; }
        if (cal.MinDate != minDate) { cal.MinDate = minDate; calChanged = true; }
        if (cal.MaxDate != maxDate) { cal.MaxDate = maxDate; calChanged = true; }
        if (cal.FirstDayOfWeek != FirstDayOfWeek) { cal.FirstDayOfWeek = FirstDayOfWeek; calChanged = true; }
        if (cal.Today != Today) { cal.Today = Today; calChanged = true; }
        b.RenderChild(cal, calId, paramsChanged: calChanged);

        TimeOnly? minTime = minDate.HasValue && draftDate == minDate.Value ? TimeOnly.FromDateTime(MinDateTime!.Value) : null;
        TimeOnly? maxTime = maxDate.HasValue && draftDate == maxDate.Value ? TimeOnly.FromDateTime(MaxDateTime!.Value) : null;

        if (!b.TryGetChild(selfId, TimeCallSiteId, 0u, out TimeSelector? sel, out ComponentId selId))
        {
            sel = new TimeSelector { SuppressGlobalTargetStyle = true };
            selId = b.MountChild(selfId, TimeCallSiteId, 0u, sel);
        }

        bool selChanged = false;
        if (sel.Value != draftTime) { sel.Value = draftTime; selChanged = true; }
        if (sel.ValueChanged != _timeCallback) { sel.ValueChanged = _timeCallback; selChanged = true; }
        if (sel.MinTime != minTime) { sel.MinTime = minTime; selChanged = true; }
        if (sel.MaxTime != maxTime) { sel.MaxTime = maxTime; selChanged = true; }
        if (sel.MinuteStep != MinuteStep) { sel.MinuteStep = MinuteStep; selChanged = true; }
        if (sel.Use24Hour != Use24Hour) { sel.Use24Hour = Use24Hour; selChanged = true; }
        if (sel.ShowSeconds != ShowSeconds) { sel.ShowSeconds = ShowSeconds; selChanged = true; }
        b.RenderChild(sel, selId, paramsChanged: selChanged);

        float btnH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 36f, ControlMetrics.MinTouchTargetPt);
        Style footer = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Direction = FlexDirection.Row,
            GapColumn = 8f,
        };
        _ = b.OpenBox(in footer);

        bool doneFocused = b.ShouldShowFocusRing(selfId.Value, DoneBtnKey);
        Style doneBtn = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            MinHeight = Dimension.Px(btnH),
            BorderRadius = Corners.All(8f),
            Background = ColorToken.FromTheme(ThemeColorId.BadgeBackground),
            BorderWidth = doneFocused ? 2f : 1f,
            BorderColor = ColorToken.FromTheme(doneFocused ? ThemeColorId.FocusRing : ThemeColorId.BadgeBorder),
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            Flags = StyleFlags.RoleButton,
        };
        _ = b.OpenBox(in doneBtn, selfId.Value, DoneBtnKey, InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple, DoneSlotId);
        Style doneTxt = global::Ravia.Style.Default with
        {
            FontSize = 14f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.BadgeText),
        };
        _ = b.Text(in doneTxt, "Done"u8);
        b.CloseBox();

        if (Clearable && SelectedDateTime.HasValue)
        {
            bool clearFocused = b.ShouldShowFocusRing(selfId.Value, ClearBtnKey);
            Style clearBtn = global::Ravia.Style.Default with
            {
                FlexGrow = 1f,
                MinHeight = Dimension.Px(btnH),
                BorderRadius = Corners.All(8f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                BorderWidth = clearFocused ? 2f : 1f,
                BorderColor = ColorToken.FromTheme(clearFocused ? ThemeColorId.FocusRing : ThemeColorId.BorderSubtle),
                JustifyContent = JustifyContent.Center,
                AlignItems = AlignItems.Center,
                Flags = StyleFlags.RoleButton,
            };
            _ = b.OpenBox(in clearBtn, selfId.Value, ClearBtnKey, InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple, ClearSlotId);
            Style clearTxt = global::Ravia.Style.Default with
            {
                FontSize = 14f,
                FontWeight = 500,
                TextColor = ColorToken.FromTheme(ThemeColorId.Danger),
            };
            _ = b.Text(in clearTxt, "Clear"u8);
            b.CloseBox();
        }

        b.CloseBox();
        b.CloseBox();
    }

    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (e.Kind != UiEventKind.Click)
        {
            return;
        }

        if (slotId == DoneSlotId)
        {
            Modal?.Close(new DateTimePickerSheetResult(Cleared: false, Value: _draft));
        }
        else if (slotId == ClearSlotId)
        {
            Modal?.Close(new DateTimePickerSheetResult(Cleared: true, Value: null));
        }
    }

    private void EnsureDraft()
    {
        if (_initialized)
        {
            return;
        }

        DateTime seed = SelectedDateTime ?? (Today ?? DateOnly.FromDateTime(DateTime.Today)).ToDateTime(new TimeOnly(0, 0));
        _draft = DateTimePicker.ClampDateTime(seed, MinDateTime, MaxDateTime);
        _initialized = true;
    }

    private void OnDateEdited(DateOnly? date)
    {
        if (!date.HasValue)
        {
            return;
        }

        _draft = DateTimePicker.ClampDateTime(date.Value.ToDateTime(TimeOnly.FromDateTime(_draft)), MinDateTime, MaxDateTime);
        StateHasChanged();
    }

    private void OnTimeEdited(TimeOnly time)
    {
        _draft = DateTimePicker.ClampDateTime(DateOnly.FromDateTime(_draft).ToDateTime(time), MinDateTime, MaxDateTime);
        StateHasChanged();
    }
}
