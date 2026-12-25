namespace Ravia.Controls;

/// <summary>
/// Adaptive modal bottom-sheet body hosted by <see cref="OverlayHost"/> when <see cref="DatePicker"/>
/// opens in <see cref="PickerPresentationMode.Sheet"/> or <see cref="WindowSizeClass.Compact"/> mode.
/// </summary>
internal sealed class DatePickerSheetModal : RaviaModalComponent<DatePickerSheetResult>
{
    private const uint CalendarCallSiteId = 1u;
    private const uint TodayBtnKey = 0x4453_4D54u; // 'DSMT'
    private const uint ClearBtnKey = 0x4453_4D43u; // 'DSMC'
    private const ushort TodaySlotId = 1;
    private const ushort ClearSlotId = 2;

    private static readonly RaviaCallbackDelegate<DateOnly?> s_onPickedThunk = static (owner, date) =>
        ((DatePickerSheetModal)owner).OnDatePicked(date);

    private readonly RaviaCallback<DateOnly?> _pickedCallback;
    private ViewportInfo _viewport = ViewportInfo.Create(390f, 844f, 1f, SafeAreaInsets.Zero);

    public DatePickerSheetModal()
    {
        _pickedCallback = new RaviaCallback<DateOnly?>(this, s_onPickedThunk);
    }

    [Parameter]
    public DateOnly? SelectedDate { get; set; }

    [Parameter]
    public DateOnly? MinDate { get; set; }

    [Parameter]
    public DateOnly? MaxDate { get; set; }

    [Parameter]
    public DayOfWeek FirstDayOfWeek { get; set; } = DayOfWeek.Monday;

    [Parameter]
    public DateOnly? Today { get; set; }

    [Parameter]
    public bool Clearable { get; set; }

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
        Style root = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
            GapRow = 12f,
        };
        _ = b.OpenBox(in root);

        if (!b.TryGetChild(selfId, CalendarCallSiteId, 0u, out Calendar? cal, out ComponentId calId))
        {
            cal = new Calendar { SuppressGlobalTargetStyle = true };
            calId = b.MountChild(selfId, CalendarCallSiteId, 0u, cal);
        }

        bool changed = false;
        if (cal.Value != SelectedDate) { cal.Value = SelectedDate; changed = true; }
        if (cal.ValueChanged != _pickedCallback) { cal.ValueChanged = _pickedCallback; changed = true; }
        if (cal.MinDate != MinDate) { cal.MinDate = MinDate; changed = true; }
        if (cal.MaxDate != MaxDate) { cal.MaxDate = MaxDate; changed = true; }
        if (cal.FirstDayOfWeek != FirstDayOfWeek) { cal.FirstDayOfWeek = FirstDayOfWeek; changed = true; }
        if (cal.Today != Today) { cal.Today = Today; changed = true; }
        b.RenderChild(cal, calId, paramsChanged: changed);

        float btnH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 36f, ControlMetrics.MinTouchTargetPt);
        Style footer = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Direction = FlexDirection.Row,
            JustifyContent = JustifyContent.SpaceBetween,
            GapColumn = 8f,
        };
        _ = b.OpenBox(in footer);

        DateOnly today = Today ?? DateOnly.FromDateTime(DateTime.Today);
        bool todayAllowed = (!MinDate.HasValue || today >= MinDate.Value) && (!MaxDate.HasValue || today <= MaxDate.Value);
        bool todayFocused = todayAllowed && b.ShouldShowFocusRing(selfId.Value, TodayBtnKey);

        Style todayBtn = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            MinHeight = Dimension.Px(btnH),
            BorderRadius = Corners.All(8f),
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            BorderWidth = todayFocused ? 2f : 0f,
            BorderColor = todayFocused ? ColorToken.FromTheme(ThemeColorId.FocusRing) : ColorToken.Transparent,
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            Flags = StyleFlags.RoleButton,
        };
        if (!todayAllowed)
        {
            var dimFx = new VisualEffect(0f, 0f, 1f, 1f, 0.55f);
            b.AttachVisualEffect(ref todayBtn, in dimFx);
        }

        InteractionFlags todayFlags = todayAllowed
            ? InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple
            : InteractionFlags.None;
        _ = b.OpenBox(in todayBtn, selfId.Value, TodayBtnKey, todayFlags, todayAllowed ? TodaySlotId : ElementNode.NoEventSlot);
        Style todayTxt = global::Ravia.Style.Default with
        {
            FontSize = 14f,
            FontWeight = 500,
            TextColor = ColorToken.FromTheme(todayAllowed ? ThemeColorId.BadgeText : ThemeColorId.TextMuted),
        };
        _ = b.Text(in todayTxt, "Today"u8);
        b.CloseBox();

        if (Clearable && SelectedDate.HasValue)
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

        if (slotId == TodaySlotId)
        {
            DateOnly today = Today ?? DateOnly.FromDateTime(DateTime.Today);
            if ((!MinDate.HasValue || today >= MinDate.Value) && (!MaxDate.HasValue || today <= MaxDate.Value))
            {
                Modal?.Close(new DatePickerSheetResult(Cleared: false, Value: today));
            }
        }
        else if (slotId == ClearSlotId)
        {
            Modal?.Close(new DatePickerSheetResult(Cleared: true, Value: null));
        }
    }

    private void OnDatePicked(DateOnly? date)
    {
        Modal?.Close(new DatePickerSheetResult(Cleared: !date.HasValue, Value: date));
    }
}
