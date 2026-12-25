namespace Ravia.Controls;

/// <summary>
/// Adaptive modal bottom-sheet body hosted by <see cref="OverlayHost"/> when <see cref="DateRangePicker"/>
/// opens in <see cref="PickerPresentationMode.Sheet"/> or <see cref="WindowSizeClass.Compact"/> mode.
/// </summary>
internal sealed class DateRangePickerSheetModal : RaviaModalComponent<DateRangePickerSheetResult>
{
    private const uint CalendarCallSiteId = 1u;
    private const uint ClearBtnKey = 0x4452_5343u; // 'DRSC'
    private const ushort ClearSlotId = 1;

    private static readonly RaviaCallbackDelegate<DateOnly?> s_onDayClickedThunk = static (owner, d) =>
        ((DateRangePickerSheetModal)owner).OnDayClicked(d);

    private readonly RaviaCallback<DateOnly?> _dayClickedCallback;
    private ViewportInfo _viewport = ViewportInfo.Create(390f, 844f, 1f, SafeAreaInsets.Zero);
    private DateOnly? _pendingStart;

    public DateRangePickerSheetModal()
    {
        _dayClickedCallback = new RaviaCallback<DateOnly?>(this, s_onDayClickedThunk);
    }

    [Parameter]
    public DateRange? SelectedRange { get; set; }

    [Parameter]
    public DateOnly? MinDate { get; set; }

    [Parameter]
    public DateOnly? MaxDate { get; set; }

    [Parameter]
    public int MaxSpanDays { get; set; }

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

        DateOnly? rangeStart = _pendingStart ?? SelectedRange?.Normalize().Start;
        DateOnly? rangeEnd = _pendingStart ?? SelectedRange?.Normalize().End;

        if (!b.TryGetChild(selfId, CalendarCallSiteId, 0u, out Calendar? cal, out ComponentId calId))
        {
            cal = new Calendar { SuppressGlobalTargetStyle = true };
            calId = b.MountChild(selfId, CalendarCallSiteId, 0u, cal);
        }

        bool changed = false;
        if (cal.Value != rangeStart) { cal.Value = rangeStart; changed = true; }
        if (cal.ValueChanged != _dayClickedCallback) { cal.ValueChanged = _dayClickedCallback; changed = true; }
        if (cal.MinDate != MinDate) { cal.MinDate = MinDate; changed = true; }
        if (cal.MaxDate != MaxDate) { cal.MaxDate = MaxDate; changed = true; }
        if (cal.FirstDayOfWeek != FirstDayOfWeek) { cal.FirstDayOfWeek = FirstDayOfWeek; changed = true; }
        if (cal.Today != Today) { cal.Today = Today; changed = true; }
        if (cal.RangeStart != rangeStart) { cal.RangeStart = rangeStart; changed = true; }
        if (cal.RangeEnd != rangeEnd) { cal.RangeEnd = rangeEnd; changed = true; }
        if (cal.RangeDisableOutsideStart != _pendingStart) { cal.RangeDisableOutsideStart = _pendingStart; changed = true; }
        if (cal.RangeMaxSpanDays != MaxSpanDays) { cal.RangeMaxSpanDays = MaxSpanDays; changed = true; }
        b.RenderChild(cal, calId, paramsChanged: changed);

        if (Clearable && SelectedRange.HasValue)
        {
            float btnH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 36f, ControlMetrics.MinTouchTargetPt);
            bool clearFocused = b.ShouldShowFocusRing(selfId.Value, ClearBtnKey);
            Style clearBtn = global::Ravia.Style.Default with
            {
                Width = Dimension.Percent(100f),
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
    }

    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (e.Kind == UiEventKind.Click && slotId == ClearSlotId)
        {
            Modal?.Close(new DateRangePickerSheetResult(Cleared: true, Value: null));
        }
    }

    private void OnDayClicked(DateOnly? clicked)
    {
        if (!clicked.HasValue)
        {
            return;
        }

        if (!_pendingStart.HasValue)
        {
            _pendingStart = clicked.Value;
            StateHasChanged();
            return;
        }

        DateRange committed = DateRangePicker.ClampRangeToMaxSpan(_pendingStart.Value, clicked.Value, MaxSpanDays);
        _pendingStart = null;
        Modal?.Close(new DateRangePickerSheetResult(Cleared: false, Value: committed));
    }
}
