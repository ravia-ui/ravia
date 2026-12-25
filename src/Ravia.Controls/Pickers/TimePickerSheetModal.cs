namespace Ravia.Controls;

/// <summary>
/// Adaptive modal bottom-sheet body hosted by <see cref="OverlayHost"/> when <see cref="TimePicker"/>
/// opens in <see cref="PickerPresentationMode.Sheet"/> or <see cref="WindowSizeClass.Compact"/> mode.
/// </summary>
internal sealed class TimePickerSheetModal : RaviaModalComponent<TimePickerSheetResult>
{
    private const uint SelectorCallSiteId = 1u;
    private const uint DoneBtnKey = 0x5453_4D44u; // 'TSMD'
    private const uint ClearBtnKey = 0x5453_4D43u; // 'TSMC'
    private const ushort DoneSlotId = 1;
    private const ushort ClearSlotId = 2;

    private static readonly RaviaCallbackDelegate<TimeOnly> s_onChangedThunk = static (owner, t) =>
        ((TimePickerSheetModal)owner).OnTimeEdited(t);

    private readonly RaviaCallback<TimeOnly> _changedCallback;
    private ViewportInfo _viewport = ViewportInfo.Create(390f, 844f, 1f, SafeAreaInsets.Zero);
    private TimeOnly _draftTime;
    private bool _draftInitialized;

    public TimePickerSheetModal()
    {
        _changedCallback = new RaviaCallback<TimeOnly>(this, s_onChangedThunk);
    }

    [Parameter]
    public TimeOnly? SelectedTime { get; set; }

    [Parameter]
    public TimeOnly? MinTime { get; set; }

    [Parameter]
    public TimeOnly? MaxTime { get; set; }

    [Parameter]
    public int MinuteStep { get; set; } = 1;

    [Parameter]
    public bool Use24Hour { get; set; } = true;

    [Parameter]
    public bool ShowSeconds { get; set; }

    [Parameter]
    public bool Clearable { get; set; }

    protected override void OnInitialized()
    {
        _draftTime = TimeSelector.ClampTime(SelectedTime ?? new TimeOnly(9, 0), MinTime, MaxTime);
        _draftInitialized = true;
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
        if (!_draftInitialized)
        {
            _draftTime = TimeSelector.ClampTime(SelectedTime ?? new TimeOnly(9, 0), MinTime, MaxTime);
            _draftInitialized = true;
        }

        Style root = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
            GapRow = 12f,
        };
        _ = b.OpenBox(in root);

        if (!b.TryGetChild(selfId, SelectorCallSiteId, 0u, out TimeSelector? sel, out ComponentId selId))
        {
            sel = new TimeSelector { SuppressGlobalTargetStyle = true };
            selId = b.MountChild(selfId, SelectorCallSiteId, 0u, sel);
        }

        bool changed = false;
        if (sel.Value != _draftTime) { sel.Value = _draftTime; changed = true; }
        if (sel.ValueChanged != _changedCallback) { sel.ValueChanged = _changedCallback; changed = true; }
        if (sel.MinTime != MinTime) { sel.MinTime = MinTime; changed = true; }
        if (sel.MaxTime != MaxTime) { sel.MaxTime = MaxTime; changed = true; }
        if (sel.MinuteStep != MinuteStep) { sel.MinuteStep = MinuteStep; changed = true; }
        if (sel.Use24Hour != Use24Hour) { sel.Use24Hour = Use24Hour; changed = true; }
        if (sel.ShowSeconds != ShowSeconds) { sel.ShowSeconds = ShowSeconds; changed = true; }
        b.RenderChild(sel, selId, paramsChanged: changed);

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

        if (Clearable && SelectedTime.HasValue)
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
            Modal?.Close(new TimePickerSheetResult(Cleared: false, Value: _draftTime));
        }
        else if (slotId == ClearSlotId)
        {
            Modal?.Close(new TimePickerSheetResult(Cleared: true, Value: null));
        }
    }

    private void OnTimeEdited(TimeOnly next)
    {
        _draftTime = next;
        StateHasChanged();
    }
}
