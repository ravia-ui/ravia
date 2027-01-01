using Ravia.Controls;
using Ravia.Host;
using Ravia.Testing;
using Xunit;
using static Ravia.Rendering.Tests.LaneCW2PickersAndShowcaseTests;
using static Ravia.Rendering.Tests.LaneCW2TabsRadioSliderTests;
using static Ravia.Tests.LaneCW2PickersAndShowcaseTests;

namespace Ravia.Rendering.Tests;

/// <summary>
/// Lane C2 (M8a.1) Must-Fail #7: every steady-state interactive path (a)-(e) from plan §9 row 7 is measured
/// separately with <see cref="ZeroGcAssert"/> so a regression in any single path fails with a precise label.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCW2ZeroGcTests
{
    // Must-Fail #7
    [Fact]
    public async Task LaneCW2_SteadyState_ZeroGcAllocations()
    {
        AssertSliverScrollAcrossStickyHandoffAndGrid();
        await AssertTabsSwipeAndProgrammaticSwitchAsync();
        await AssertRadioGroupKeyboardNavigationAsync();
        await AssertRangeSliderDragAndKeyboardAsync();
        await AssertAllPickersFullCycleAsync();
    }

    // (a) Sliver wheel scroll back and forth across the real Section 1 -> Section 2 sticky handoff + VirtualizeGrid rows.
    private static void AssertSliverScrollAcrossStickyHandoffAndGrid()
    {
        using RaviaTestHost<FullShowcaseScene> host = RaviaTestHost.Create(
            new FullShowcaseScene(),
            new RaviaTestHostOptions { LogicalWidth = 1280f, LogicalHeight = 800f });
        _ = host.PumpAndSettle();
        CustomScrollView csv = host.Root.ScrollViewRef!;

        host.Root.Controller.ScrollTo(y: 900f);
        _ = host.PumpAndSettle();
        uint section1Key = csv.ActivePinnedSectionKey;
        Assert.NotEqual(0u, section1Key);

        float maxY = host.Root.Controller.MaxOffsetY;
        host.Root.Controller.ScrollTo(y: maxY);
        _ = host.PumpAndSettle();
        uint section2Key = csv.ActivePinnedSectionKey;
        Assert.NotEqual(0u, section2Key);
        Assert.NotEqual(section1Key, section2Key);

        // Binary-search the exact raw offset where the pinned sticky header hands off from Section 1 to Section 2.
        float lo = 900f;
        float hi = maxY;
        while (hi - lo > 2f)
        {
            float mid = (lo + hi) * 0.5f;
            host.Root.Controller.ScrollTo(y: mid);
            _ = host.PumpAndSettle();
            if (csv.ActivePinnedSectionKey == section2Key)
            {
                hi = mid;
            }
            else
            {
                lo = mid;
            }
        }

        const float Delta = 640f;
        host.Root.Controller.ScrollTo(y: hi - (Delta * 0.5f));
        _ = host.PumpAndSettle();
        Assert.Equal(section1Key, csv.ActivePinnedSectionKey);

        bool sawSection1 = false;
        bool sawSection2 = false;
        int step = 0;
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            // Negative scrollDeltaY scrolls DOWN (increases OffsetY: Section 1 -> Section 2); positive scrolls UP.
            float dy = (step++ & 1) == 0 ? -Delta : Delta;
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(
                PointerEventKind.Scroll, 640f, 600f, scrollDeltaY: dy, scrollPhase: ScrollPhase.None, precise: true));
            _ = host.PumpAndSettle();
            uint key = csv.ActivePinnedSectionKey;
            sawSection1 |= key == section1Key;
            sawSection2 |= key == section2Key;
        }, warmupIterations: 4, measuredIterations: 12, label: "LaneCW2_SliverStickyHandoffWheel");

        Assert.True(sawSection1 && sawSection2, "Wheel loop must cross the Section 1 -> Section 2 sticky handoff in both directions.");

        // Deep inside VirtualizeGrid: rows virtualize in/out on every step.
        host.Root.Controller.ScrollTo(y: hi + 900f);
        _ = host.PumpAndSettle();
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            float dy = (step++ & 1) == 0 ? 360f : -360f;
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(
                PointerEventKind.Scroll, 640f, 600f, scrollDeltaY: dy, scrollPhase: ScrollPhase.None, precise: true));
            _ = host.PumpAndSettle();
        }, warmupIterations: 4, measuredIterations: 12, label: "LaneCW2_VirtualizeGridRowsWheel");
    }

    // (b) <Tabs> finger swipe (TabView UpdatePan/EndPan + spring ticks) in both directions + programmatic switch.
    private static async Task AssertTabsSwipeAndProgrammaticSwitchAsync()
    {
        using RaviaTestHost<TabsIntegrationHost> host = RaviaTestHost.Create(
            new TabsIntegrationHost(),
            new RaviaTestHostOptions { LogicalWidth = 520f, LogicalHeight = 600f });
        _ = host.PumpAndSettle();

        UiElementRef? pane0 = await host.FindByTextAsync("Pane: General");
        Assert.NotNull(pane0);
        float cy = pane0.Bounds.Y + 40f;

        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            Swipe(host, 360f, 100f, cy);
            _ = host.PumpAndSettle();
            Swipe(host, 100f, 360f, cy);
            _ = host.PumpAndSettle();

            host.Root.SelectedIndex = 3;
            host.Root.NotifyChanged();
            _ = host.PumpAndSettle();
            host.Root.SelectedIndex = 0;
            host.Root.NotifyChanged();
            _ = host.PumpAndSettle();
        }, warmupIterations: 3, measuredIterations: 8, label: "LaneCW2_TabsSwipeAndProgrammatic");

        Assert.Equal(0, host.Root.SelectedIndex);
        Assert.False(host.ComponentHost.HasActiveControlAnimations);

        // Sanity: the same swipe really advances the tab (the measured loop is not a no-op).
        Swipe(host, 360f, 100f, cy);
        _ = host.PumpAndSettle();
        Assert.Equal(1, host.Root.SelectedIndex);
    }

    // (c) <RadioGroup<enum>> keyboard navigation + selection (Down/Up/Home/End) on a focused option.
    private static async Task AssertRadioGroupKeyboardNavigationAsync()
    {
        using RaviaTestHost<RadioGroupHost> host = RaviaTestHost.Create(
            new RadioGroupHost(),
            new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 400f });
        _ = host.PumpAndSettle();
        await host.TapAsync(UiTarget.ByKey("rb-starter"));
        _ = host.PumpAndSettle();

        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            _ = host.Controller.HandleKeyDown(KeyCode.Down, KeyModifiers.None);
            _ = host.PumpAndSettle();
            _ = host.Controller.HandleKeyDown(KeyCode.Up, KeyModifiers.None);
            _ = host.PumpAndSettle();
            _ = host.Controller.HandleKeyDown(KeyCode.End, KeyModifiers.None);
            _ = host.PumpAndSettle();
            _ = host.Controller.HandleKeyDown(KeyCode.Home, KeyModifiers.None);
            _ = host.PumpAndSettle();
        }, warmupIterations: 3, measuredIterations: 10, label: "LaneCW2_RadioGroupKeyboard");

        Assert.Equal(BillingTier.Starter, host.Root.Selected);
    }

    // (d) <RangeSlider> pointer drag (Down/Move/Up) of the Start thumb + keyboard Right/Left steps.
    private static async Task AssertRangeSliderDragAndKeyboardAsync()
    {
        using RaviaTestHost<RangeSliderHost> host = RaviaTestHost.Create(
            new RangeSliderHost { Start = 20.0, End = 80.0, Step = 5.0, MinSpan = 20.0 },
            new RaviaTestHostOptions { LogicalWidth = 500f, LogicalHeight = 120f });
        _ = host.PumpAndSettle();

        UiElementRef? track = await host.FindByKeyAsync("range-slider");
        Assert.NotNull(track);
        float usableW = track.Bounds.Width - 20f;
        float originX = track.Bounds.X + 10f;
        float y = track.Bounds.Y + (track.Bounds.Height * 0.5f);
        float x20 = originX + (0.20f * usableW);
        float x40 = originX + (0.40f * usableW);

        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            Drag(host, x20, x40, y);
            _ = host.PumpAndSettle();
            Drag(host, x40, x20, y);
            _ = host.PumpAndSettle();
            _ = host.Controller.HandleKeyDown(KeyCode.Right, KeyModifiers.None);
            _ = host.PumpAndSettle();
            _ = host.Controller.HandleKeyDown(KeyCode.Left, KeyModifiers.None);
            _ = host.PumpAndSettle();
        }, warmupIterations: 3, measuredIterations: 10, label: "LaneCW2_RangeSliderDragAndKeys");

        Assert.Equal(20.0, host.Root.Start);
        Assert.Equal(80.0, host.Root.End);

        // Sanity: the measured drag really moves the Start thumb.
        Drag(host, x20, x40, y);
        _ = host.PumpAndSettle();
        Assert.Equal(40.0, host.Root.Start);
    }

    // (e) TimePicker, DateTimePicker & DateRangePicker: open -> step/hover/select -> close -> re-open cycles.
    private static async Task AssertAllPickersFullCycleAsync()
    {
        using RaviaTestHost<PickersHost> host = RaviaTestHost.Create(
            new PickersHost { SelectedDateTime = new DateTime(2026, 6, 15, 9, 0, 0) },
            new RaviaTestHostOptions { LogicalWidth = 1024f, LogicalHeight = 768f });
        _ = host.PumpAndSettle();

        // Resolve every interaction point while each kept-alive popover is open (positions stay stable across cycles).
        UiPoint tpTrigger = await CenterOfKeyAsync(host, "tp-trigger");
        await host.TapAsync(UiTarget.ByKey("tp-trigger"));
        _ = host.PumpAndSettle();
        UiPoint tpMinUp = await CenterOfAriaAsync(host, "Increment minute");
        UiPoint tpMinDown = await CenterOfAriaAsync(host, "Decrement minute");
        UiPoint tpDone = await CenterOfTextAsync(host, "Done");
        await host.TapAsync(UiTarget.ByText("Done"));
        _ = host.PumpAndSettle();
        Assert.False(host.Root.TimePickerRef!.IsOpen);

        UiPoint dtpTrigger = await CenterOfKeyAsync(host, "dtp-trigger");
        await host.TapAsync(UiTarget.ByKey("dtp-trigger"));
        _ = host.PumpAndSettle();
        UiPoint dtpDay18 = await CenterOfTextAsync(host, "18");
        UiPoint dtpDay15 = await CenterOfTextAsync(host, "15");
        UiPoint dtpHourUp = await CenterOfAriaAsync(host, "Increment hour");
        UiPoint dtpHourDown = await CenterOfAriaAsync(host, "Decrement hour");
        UiPoint dtpDone = await CenterOfTextAsync(host, "Done");
        await host.TapAsync(UiTarget.ByText("Done"));
        _ = host.PumpAndSettle();
        Assert.False(host.Root.DateTimePickerRef!.IsOpen);

        UiPoint drpTrigger = await CenterOfKeyAsync(host, "drp-trigger");
        await host.TapAsync(UiTarget.ByKey("drp-trigger"));
        _ = host.PumpAndSettle();
        UiPoint drpDay14 = await CenterOfTextAsync(host, "14");
        UiPoint drpDay16 = await CenterOfTextAsync(host, "16");
        UiPoint drpDay17 = await CenterOfTextAsync(host, "17");
        UiPoint drpDay18 = await CenterOfTextAsync(host, "18");
        await host.SendKeyAsync(KeyCode.Escape);
        _ = host.PumpAndSettle();
        Assert.False(host.Root.DateRangePickerRef!.IsOpen);

        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            Tap(host, tpTrigger);
            Tap(host, tpMinUp);
            Tap(host, tpMinDown);
            Tap(host, tpDone);
        }, warmupIterations: 3, measuredIterations: 8, label: "LaneCW2_TimePickerOpenStepClose");

        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            Tap(host, dtpTrigger);
            Tap(host, dtpDay18);
            Tap(host, dtpHourUp);
            Tap(host, dtpHourDown);
            Tap(host, dtpDay15);
            Tap(host, dtpDone);
        }, warmupIterations: 3, measuredIterations: 8, label: "LaneCW2_DateTimePickerOpenSelectStepClose");

        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            Tap(host, drpTrigger);
            Hover(host, drpDay17);
            Tap(host, drpDay14);
            Hover(host, drpDay16);
            Tap(host, drpDay18);
        }, warmupIterations: 3, measuredIterations: 8, label: "LaneCW2_DateRangePickerOpenHoverSelectClose");

        // Sanity: the measured cycles really drove the pickers (MinuteStep=15: 09:10 -> 09:15 -> 09:00 steady state,
        // DateTime 18th -> +1h -> -1h -> 15th, range 14..18) and every popover closed.
        Assert.Equal(new TimeOnly(9, 0), host.Root.SelectedTime);
        Assert.Equal(new DateTime(2026, 6, 15, 9, 0, 0), host.Root.SelectedDateTime);
        Assert.Equal(new DateRange(new DateOnly(2026, 6, 14), new DateOnly(2026, 6, 18)), host.Root.SelectedRange);
        Assert.False(host.Root.TimePickerRef.IsOpen);
        Assert.False(host.Root.DateTimePickerRef.IsOpen);
        Assert.False(host.Root.DateRangePickerRef.IsOpen);
    }

    private static void Tap(RaviaTestHost host, UiPoint p)
    {
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, p.X, p.Y, PointerButton.Primary));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, p.X, p.Y, PointerButton.Primary));
        _ = host.PumpAndSettle();
    }

    private static void Hover(RaviaTestHost host, UiPoint p)
    {
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, p.X, p.Y));
        _ = host.PumpAndSettle();
    }

    private static void Swipe(RaviaTestHost host, float fromX, float toX, float y) => Drag(host, fromX, toX, y);

    private static void Drag(RaviaTestHost host, float fromX, float toX, float y)
    {
        const int Steps = 8;
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, fromX, y, PointerButton.Primary));
        _ = host.Pump();
        for (int i = 1; i <= Steps; i++)
        {
            float x = fromX + ((toX - fromX) * i / Steps);
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, x, y, PointerButton.Primary));
            _ = host.Pump();
        }

        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, toX, y, PointerButton.Primary));
    }

    private static async Task<UiPoint> CenterOfKeyAsync(RaviaTestHost host, string testId)
    {
        UiElementRef? el = await host.FindByKeyAsync(testId);
        Assert.NotNull(el);
        return new UiPoint(el.Bounds.X + (el.Bounds.Width * 0.5f), el.Bounds.Y + (el.Bounds.Height * 0.5f));
    }

    private static async Task<UiPoint> CenterOfTextAsync(RaviaTestHost host, string text)
    {
        UiElementRef? el = await host.FindByTextAsync(text);
        Assert.NotNull(el);
        return new UiPoint(el.Bounds.X + (el.Bounds.Width * 0.5f), el.Bounds.Y + (el.Bounds.Height * 0.5f));
    }

    private static async Task<UiPoint> CenterOfAriaAsync(RaviaTestHost host, string ariaLabel)
    {
        UiElementRef? el = await host.FindByAriaLabelAsync(ariaLabel);
        Assert.NotNull(el);
        return new UiPoint(el.Bounds.X + (el.Bounds.Width * 0.5f), el.Bounds.Y + (el.Bounds.Height * 0.5f));
    }
}
