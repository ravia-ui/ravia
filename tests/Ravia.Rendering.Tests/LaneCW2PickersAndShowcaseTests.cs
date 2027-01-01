using Ravia.Controls;
using Ravia.Testing;
using Xunit;

namespace Ravia.Rendering.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCW2PickersAndShowcaseTests
{
    internal sealed class PickersHost : RaviaComponent
    {
        private static readonly RenderFragmentDelegate s_body =
            static (owner, ref b, ownerId, _) => ((PickersHost)owner).RenderPickers(ref b, ownerId);

        private static readonly RaviaCallbackDelegate<TimeOnly?> s_onTime = static (o, v) => ((PickersHost)o).SelectedTime = v;
        private static readonly RaviaCallbackDelegate<DateTime?> s_onDt = static (o, v) => ((PickersHost)o).SelectedDateTime = v;
        private static readonly RaviaCallbackDelegate<DateRange?> s_onRange = static (o, v) => ((PickersHost)o).SelectedRange = v;

        public OverlayController Overlays { get; } = new();
        public TimeOnly? SelectedTime { get; set; } = new(9, 10);
        public TimeOnly? MinTime { get; set; }
        public TimeOnly? MaxTime { get; set; }
        public int TimeMinuteStep { get; set; } = 15;
        public bool Use24Hour { get; set; } = false;
        public DateTime? SelectedDateTime { get; set; }
        public DateTime? MinDateTime { get; set; }
        public DateTime? MaxDateTime { get; set; }
        public DateRange? SelectedRange { get; set; }
        public int MaxSpanDays { get; set; } = 7;
        public DateOnly FixedToday { get; set; } = new(2026, 6, 15);
        public TimePicker? TimePickerRef { get; private set; }
        public DateTimePicker? DateTimePickerRef { get; private set; }
        public DateRangePicker? DateRangePickerRef { get; private set; }

        public void NotifyChanged() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 0u, out OverlayHost? ov, out ComponentId ovId))
            {
                ov = new OverlayHost();
                ovId = b.MountChild(selfId, 1u, 0u, ov);
            }

            ov.Controller = Overlays;
            ov.ChildContent = new RenderFragment(this, selfId, s_body);
            b.RenderChild(ov, ovId, paramsChanged: true, forceRender: true);
        }

        private void RenderPickers(scoped ref FrameBuilder b, ComponentId selfId)
        {
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(16f),
                GapRow = 12f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root);

            if (!b.TryGetChild(selfId, 2u, 0u, out TimePicker? tp, out ComponentId tpId))
            {
                tp = new TimePicker();
                tpId = b.MountChild(selfId, 2u, 0u, tp);
            }

            TimePickerRef = tp;
            tp.Value = SelectedTime;
            tp.ValueChanged = new RaviaCallback<TimeOnly?>(this, s_onTime);
            tp.MinTime = MinTime;
            tp.MaxTime = MaxTime;
            tp.MinuteStep = TimeMinuteStep;
            tp.Use24Hour = Use24Hour;
            tp.Clearable = true;
            tp.TestId = "tp-trigger";
            b.RenderChild(tp, tpId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 3u, 0u, out DateTimePicker? dtp, out ComponentId dtpId))
            {
                dtp = new DateTimePicker();
                dtpId = b.MountChild(selfId, 3u, 0u, dtp);
            }

            DateTimePickerRef = dtp;
            dtp.Value = SelectedDateTime;
            dtp.ValueChanged = new RaviaCallback<DateTime?>(this, s_onDt);
            dtp.MinDateTime = MinDateTime;
            dtp.MaxDateTime = MaxDateTime;
            dtp.Today = FixedToday;
            dtp.MinuteStep = 15;
            dtp.Clearable = true;
            dtp.TestId = "dtp-trigger";
            b.RenderChild(dtp, dtpId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 4u, 0u, out DateRangePicker? drp, out ComponentId drpId))
            {
                drp = new DateRangePicker();
                drpId = b.MountChild(selfId, 4u, 0u, drp);
            }

            DateRangePickerRef = drp;
            drp.Value = SelectedRange;
            drp.ValueChanged = new RaviaCallback<DateRange?>(this, s_onRange);
            drp.Today = FixedToday;
            drp.MaxSpanDays = MaxSpanDays;
            drp.Clearable = true;
            drp.TestId = "drp-trigger";
            b.RenderChild(drp, drpId, paramsChanged: true);

            b.CloseBox();
        }
    }

    // Must-Fail #6
    [Fact]
    public async Task Pickers_Time_DateTime_DateRange_EdgeContracts_AndAdaptiveSheet()
    {
        // Unit verification of TimeSelector 12h wrap, AM/PM clamp, and non-multiple MinuteStep up/down snapping.
        Assert.Equal(12, TimeSelector.Format12Hour(0));
        Assert.Equal(12, TimeSelector.Format12Hour(12));
        Assert.Equal(1, TimeSelector.Format12Hour(13));
        Assert.Equal(new TimeOnly(18, 0), TimeSelector.ToggleAmPm(new TimeOnly(9, 0), new TimeOnly(8, 0), new TimeOnly(18, 0)));
        Assert.Equal(new TimeOnly(9, 15), TimeSelector.StepMinute(new TimeOnly(9, 10), +1, 15, null, null));
        Assert.Equal(new TimeOnly(9, 0), TimeSelector.StepMinute(new TimeOnly(9, 10), -1, 15, null, null));
        Assert.Equal(new TimeOnly(10, 0), TimeSelector.StepMinute(new TimeOnly(9, 50), +1, 15, null, null));
        Assert.Equal(new TimeOnly(23, 45), TimeSelector.StepMinute(new TimeOnly(0, 0), -1, 15, null, null));

        // Inclusive DateRange.DaysCount & Contains & Normalize.
        var sameDay = new DateRange(new DateOnly(2026, 6, 15), new DateOnly(2026, 6, 15));
        Assert.Equal(1, sameDay.DaysCount);
        var reversed = new DateRange(new DateOnly(2026, 6, 20), new DateOnly(2026, 6, 15));
        Assert.Equal(6, reversed.DaysCount);
        Assert.True(reversed.Contains(new DateOnly(2026, 6, 18)));
        Assert.Equal(new DateOnly(2026, 6, 15), reversed.Normalize().Start);

        // Expanded (1024x768): popovers stay kept-alive under DisplayNone when closed.
        using RaviaTestHost<PickersHost> host = RaviaTestHost.Create(
            new PickersHost(),
            new RaviaTestHostOptions { LogicalWidth = 1024f, LogicalHeight = 768f });
        _ = host.PumpAndSettle();

        // 1. TimePicker: open popover, step minute + (09:10 -> 09:15), toggle AM/PM (09:15 -> 21:15), close via Done.
        await host.TapAsync(UiTarget.ByKey("tp-trigger"));
        _ = host.PumpAndSettle();
        Assert.True(host.Root.TimePickerRef!.IsOpen);
        UiElementRef? spinUp = await host.FindByAriaLabelAsync("Increment minute");
        Assert.NotNull(spinUp);
        ElementNode spinNode = host.Arena.ActiveNodes[(int)spinUp.NodeIndex];
        Assert.Equal(2, LaneCW2TabsRadioSliderTests.FindNodeVisibility(host.Arena.ActiveNodes, 0u, spinNode.ComponentId, spinNode.StableKey));

        await host.TapAsync(UiTarget.ByAriaLabel("Increment minute"));
        _ = host.PumpAndSettle();
        Assert.Equal(new TimeOnly(9, 15), host.Root.SelectedTime);

        await host.TapAsync(UiTarget.ByAriaLabel("Toggle AM or PM"));
        _ = host.PumpAndSettle();
        Assert.Equal(new TimeOnly(21, 15), host.Root.SelectedTime);

        await host.TapAsync(UiTarget.ByText("Done"));
        _ = host.PumpAndSettle();
        Assert.False(host.Root.TimePickerRef.IsOpen);
        Assert.False(host.Arena.HasOverlays);

        // Closed popover keeps the TimeSelector mounted under a StyleFlags.DisplayNone wrapper (kept-alive, 0 B re-open).
        Assert.Equal(1, LaneCW2TabsRadioSliderTests.FindNodeVisibility(host.Arena.ActiveNodes, 0u, spinNode.ComponentId, spinNode.StableKey));

        // Outside-click light dismiss closes the popover without changing the value.
        await host.TapAsync(UiTarget.ByKey("tp-trigger"));
        _ = host.PumpAndSettle();
        Assert.True(host.Root.TimePickerRef.IsOpen);
        _ = host.Controller.HandlePointerEvent(new Ravia.Host.PointerInputEvent(Ravia.Host.PointerEventKind.Down, 980f, 740f, Ravia.Host.PointerButton.Primary));
        _ = host.Controller.HandlePointerEvent(new Ravia.Host.PointerInputEvent(Ravia.Host.PointerEventKind.Up, 980f, 740f, Ravia.Host.PointerButton.Primary));
        _ = host.PumpAndSettle();
        Assert.False(host.Root.TimePickerRef.IsOpen);
        Assert.False(host.Arena.HasOverlays);
        Assert.Equal(new TimeOnly(21, 15), host.Root.SelectedTime);

        // 2. DateTimePicker: Value is null -> stepping TimeSelector first seeds deterministically from FixedToday at 00:00!
        host.Root.MinDateTime = new DateTime(2026, 6, 10, 8, 0, 0);
        host.Root.MaxDateTime = new DateTime(2026, 6, 25, 20, 0, 0);
        host.Root.NotifyChanged();
        _ = host.PumpAndSettle();

        await host.TapAsync(UiTarget.ByKey("dtp-trigger"));
        _ = host.PumpAndSettle();
        Assert.True(host.Root.DateTimePickerRef!.IsOpen);

        await host.TapAsync(UiTarget.ByAriaLabel("Increment hour"));
        _ = host.PumpAndSettle();
        Assert.Equal(new DateTime(2026, 6, 15, 1, 0, 0), host.Root.SelectedDateTime);

        // Picking a new date (June 18) preserves time (01:00).
        await host.TapAsync(UiTarget.ByText("18"));
        _ = host.PumpAndSettle();
        Assert.Equal(new DateTime(2026, 6, 18, 1, 0, 0), host.Root.SelectedDateTime);

        // MaxDateTime clamp: on the max day the TimeSelector displays 01:00 clamped to 00:30, so Decrement minute
        // (MinuteStep 15) yields 00:15.
        host.Root.MaxDateTime = new DateTime(2026, 6, 18, 0, 30, 0);
        host.Root.NotifyChanged();
        _ = host.PumpAndSettle();
        await host.TapAsync(UiTarget.ByAriaLabel("Decrement minute"));
        _ = host.PumpAndSettle();
        Assert.Equal(new DateTime(2026, 6, 18, 0, 15, 0), host.Root.SelectedDateTime);

        // MinDateTime clamp: picking the min day with preserved 00:15 clamps up to the 06:00 minimum.
        host.Root.MinDateTime = new DateTime(2026, 6, 15, 6, 0, 0);
        host.Root.NotifyChanged();
        _ = host.PumpAndSettle();
        await host.TapAsync(UiTarget.ByText("15"));
        _ = host.PumpAndSettle();
        Assert.Equal(new DateTime(2026, 6, 15, 6, 0, 0), host.Root.SelectedDateTime);

        await host.TapAsync(UiTarget.ByText("Done"));
        _ = host.PumpAndSettle();
        Assert.False(host.Root.DateTimePickerRef.IsOpen);

        // 3. DateRangePicker: Click 1 sets PendingStart, disables dates outside inclusive MaxSpanDays=7,
        // Escape resets PendingStart, and reverse Click 2 auto-swaps!
        await host.TapAsync(UiTarget.ByKey("drp-trigger"));
        _ = host.PumpAndSettle();
        Assert.True(host.Root.DateRangePickerRef!.IsOpen);

        await host.TapAsync(UiTarget.ByText("18"));
        _ = host.PumpAndSettle();
        Assert.Equal(new DateOnly(2026, 6, 18), host.Root.DateRangePickerRef.PendingStart);

        // June 26 is 9 inclusive days from June 18 (> MaxSpanDays=7), so clicking it must be ignored (disabled)!
        await host.TapAsync(UiTarget.ByText("26"));
        _ = host.PumpAndSettle();
        Assert.Null(host.Root.SelectedRange);
        Assert.Equal(new DateOnly(2026, 6, 18), host.Root.DateRangePickerRef.PendingStart);

        // Escape dismisses popover and resets PendingStart to null!
        await host.SendKeyAsync(KeyCode.Escape);
        _ = host.PumpAndSettle();
        Assert.False(host.Root.DateRangePickerRef.IsOpen);
        Assert.Null(host.Root.DateRangePickerRef.PendingStart);

        // Re-open, click 18 then reverse-click 14 (5 inclusive days <= 7) -> auto-swaps to 14..18 and closes!
        await host.TapAsync(UiTarget.ByKey("drp-trigger"));
        _ = host.PumpAndSettle();
        await host.TapAsync(UiTarget.ByText("18"));
        _ = host.PumpAndSettle();
        await host.TapAsync(UiTarget.ByText("14"));
        _ = host.PumpAndSettle();
        Assert.False(host.Root.DateRangePickerRef.IsOpen);
        Assert.Equal(new DateRange(new DateOnly(2026, 6, 14), new DateOnly(2026, 6, 18)), host.Root.SelectedRange);

        // Clearable button clears range cleanly.
        await host.TapAsync(UiTarget.ByAriaLabel("Clear date range"));
        _ = host.PumpAndSettle();
        Assert.Null(host.Root.SelectedRange);

        // 4. Compact (390x844): opens OverlayHost adaptive modal sheet!
        await host.SetViewportAsync(390f, 844f, modality: InputModality.Touch);
        _ = host.PumpAndSettle();
        await host.TapAsync(UiTarget.ByKey("tp-trigger"));
        _ = host.PumpAndSettle();
        Assert.True(host.Root.Overlays.HasOpenModal);
        host.Root.Overlays.DismissTopModal(force: true);
        _ = host.PumpAndSettle();
    }

    [Fact]
    public async Task TimeSelector_SecondsAndKeyboardSpinButtons_AndCompactSheets_WorkCleanly()
    {
        Assert.Equal(new TimeOnly(0, 1, 0), TimeSelector.StepSecond(new TimeOnly(0, 0, 59), +1, null, null));
        Assert.Equal(new TimeOnly(23, 59, 59), TimeSelector.StepSecond(new TimeOnly(0, 0, 0), -1, null, null));
        Assert.Equal(new TimeOnly(8, 0, 0), TimeSelector.StepSecond(new TimeOnly(8, 0, 0), -1, new TimeOnly(8, 0, 0), new TimeOnly(18, 0, 0)));
        Assert.Equal(new TimeOnly(10, 0), TimeSelector.StepHour(new TimeOnly(9, 0), +1, null, null));
        Assert.Equal(new TimeOnly(23, 0), TimeSelector.StepHour(new TimeOnly(0, 0), -1, null, null));

        // Compact sheets for DateTimePicker and DateRangePicker.
        using RaviaTestHost<PickersHost> host = RaviaTestHost.Create(
            new PickersHost
            {
                SelectedTime = new TimeOnly(10, 0),
                SelectedDateTime = new DateTime(2026, 6, 15, 10, 0, 0),
                SelectedRange = new DateRange(new DateOnly(2026, 6, 15), new DateOnly(2026, 6, 18)),
            },
            new RaviaTestHostOptions { LogicalWidth = 390f, LogicalHeight = 844f, InputModality = InputModality.Touch });
        _ = host.PumpAndSettle();

        await host.TapAsync(UiTarget.ByKey("dtp-trigger"));
        _ = host.PumpAndSettle();
        Assert.True(host.Root.Overlays.HasOpenModal);
        await host.TapAsync(UiTarget.ByText("Done"));
        _ = host.PumpAndSettle();
        Assert.False(host.Root.Overlays.HasOpenModal);

        await host.TapAsync(UiTarget.ByKey("drp-trigger"));
        _ = host.PumpAndSettle();
        Assert.True(host.Root.Overlays.HasOpenModal);
        await host.TapAsync(UiTarget.ByText("Clear"));
        _ = host.PumpAndSettle();
        Assert.Null(host.Root.SelectedRange);
    }
}
