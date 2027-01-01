using Ravia.Controls;
using Ravia.Testing;
using Xunit;
using static Ravia.Rendering.Tests.LaneCW2SliverScrollTests;
using static Ravia.Rendering.Tests.LaneCW2TabsRadioSliderTests;

namespace Ravia.Rendering.Tests;

/// <summary>Regression tests for Lane C2 (M8a.1) Round-1 dual-model review findings.</summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCW2ReviewRegressionTests
{
    // rev-c2-neon #1: an in-render EnsureVisibleIndex jump inside <CustomScrollView> must never be clobbered back to the
    // stale pre-jump offset, and must dirty the scroll owner even without a scrollbar auto-fade timer.
    [Fact]
    public async Task CustomScrollView_EnsureVisibleIndexJump_FromTop_WithScrollbarNever_ReconcilesHeaderStickyAndContentOffset()
    {
        using RaviaTestHost<SliverShowcaseHost> host = RaviaTestHost.Create(
            new SliverShowcaseHost(500, 600) { ScrollbarVisibility = ScrollbarVisibility.Never },
            new RaviaTestHostOptions { LogicalWidth = 800f, LogicalHeight = 600f });
        _ = host.PumpAndSettle();

        CustomScrollView csv = host.Root.ScrollViewRef!;
        Assert.Equal(0f, host.Root.Controller.OffsetY);
        Assert.InRange(csv.CurrentHeaderMetrics.CurrentHeight, 179.5f, 180.5f);
        int slot = csv.CurrentScrollContext.ScrollSlotIndex;
        Assert.True(slot >= 0);

        host.Root.EnsureListIndex = 25;
        host.Root.EnsureListKey++;
        host.Root.NotifyChanged();

        // Jump frame: the scroll slot moved mid-render; contentNode.ScrollOffsetY must already reflect the LIVE offset.
        _ = host.Pump();
        Assert.True(host.ComponentHost.ScrollStates.TryGetMetrics(slot, out _, out float jumpRawY, out _, out _, out _, out _));
        Assert.True(jumpRawY > 500f, $"EnsureVisibleIndex jump did not move the slot (raw={jumpRawY}).");
        Assert.True(host.ComponentHost.ScrollStates.TryGetSlotLayoutInfo(slot, out _, out uint contentIdx, out _, out _, out _));
        float jumpFrameApplied = host.Arena.ActiveNodes[(int)contentIdx].ScrollOffsetY;
        Assert.True(jumpFrameApplied > 300f, $"contentNode.ScrollOffsetY was clobbered to the stale pre-jump value ({jumpFrameApplied}).");

        // Follow-up frames (owner dirtied by NotifyScrollOffsetMutated) collapse the header and pin Section 1 cleanly.
        _ = host.PumpAndSettle();
        SliverHeaderMetrics m = csv.CurrentHeaderMetrics;
        Assert.InRange(m.CurrentHeight, 55.5f, 56.5f);
        Assert.InRange(m.CollapseProgress, 0.999f, 1.001f);
        Assert.NotEqual(0u, csv.ActivePinnedSectionKey);
        Assert.InRange(csv.ActiveStickyHeight, 39.5f, 40.5f);

        Assert.True(host.ComponentHost.ScrollStates.TryGetMetrics(slot, out _, out float settledRawY, out _, out _, out _, out _));
        float expectedApplied = MathF.Max(0f, settledRawY - (180f - 56f)) + csv.ActiveStickyHeight;
        Assert.True(host.ComponentHost.ScrollStates.TryGetSlotLayoutInfo(slot, out _, out uint settledContentIdx, out _, out _, out _));
        Assert.InRange(host.Arena.ActiveNodes[(int)settledContentIdx].ScrollOffsetY, expectedApplied - 0.5f, expectedApplied + 0.5f);

        UiElementRef? row25 = await host.FindByKeyAsync("ev-row-25");
        Assert.NotNull(row25);
        float pinnedTop = 56f + csv.ActiveStickyHeight - 1f;
        Assert.True(row25.Bounds.Y >= pinnedTop, $"Row 25 Y={row25.Bounds.Y} occluded behind pinnedTop={pinnedTop}");
        Assert.True(row25.Bounds.Y + row25.Bounds.Height <= 601f);
        host.AssertIdleZeroRenders(idleChecks: 3);
    }

    // rev-c2-opus MED #2: re-rendering the host with Value unchanged keeps clean buttons memoized and the coordinator intact.
    [Fact]
    public async Task RadioGroup_MemoizedRerender_WithUnchangedValue_KeepsCoordinatorAndArrowNavigation()
    {
        using RaviaTestHost<RadioGroupHost> host = RaviaTestHost.Create(
            new RadioGroupHost(),
            new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 400f });
        _ = host.PumpAndSettle();
        await host.TapAsync(UiTarget.ByKey("rb-starter"));
        await host.MovePointerAsync(590f, 390f);
        _ = host.PumpAndSettle();

        long memoBefore = host.ComponentHost.MemoizedSubtreeHitCount;
        host.Root.NotifyChanged();
        _ = host.PumpAndSettle();
        Assert.True(host.ComponentHost.MemoizedSubtreeHitCount >= memoBefore + 4, "Clean RadioButtons must hit subtree memoization.");
        Assert.Equal(4, host.Root.GroupRef!.RegisteredCount);

        await host.SendKeyAsync(KeyCode.Down);
        _ = host.PumpAndSettle();
        Assert.Equal(BillingTier.Pro, host.Root.Selected);
    }

    // rev-c2-neon #3 / rev-c2-opus MED #1: upstream insertions + a single hovered (re-rendered) button must not reorder
    // arrow/Home/End navigation against stale absolute node indices of memoized siblings.
    [Fact]
    public async Task RadioGroup_UpstreamInsertion_ThenSingleHoverRerender_KeepsStrictOptionOrder()
    {
        using RaviaTestHost<RadioGroupHost> host = RaviaTestHost.Create(
            new RadioGroupHost(),
            new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 400f });
        _ = host.PumpAndSettle();
        await host.TapAsync(UiTarget.ByKey("rb-starter"));
        await host.MovePointerAsync(590f, 390f);
        _ = host.PumpAndSettle();

        // Shift every absolute FrameArena index by 40 nodes while all four RadioButtons stay memoized.
        long memoBefore = host.ComponentHost.MemoizedSubtreeHitCount;
        host.Root.UpstreamBoxes = 40;
        host.Root.NotifyChanged();
        _ = host.PumpAndSettle();
        Assert.True(host.ComponentHost.MemoizedSubtreeHitCount >= memoBefore + 4);

        // Hover ONLY "Pro" so it alone re-renders with a fresh (shifted) node index.
        UiElementRef? rbPro = await host.FindByKeyAsync("rb-pro");
        Assert.NotNull(rbPro);
        await host.MovePointerAsync(rbPro.Bounds.X + 10f, rbPro.Bounds.Y + 10f);
        _ = host.PumpAndSettle();

        await host.SendKeyAsync(KeyCode.Down);
        _ = host.PumpAndSettle();
        Assert.Equal(BillingTier.Pro, host.Root.Selected);

        await host.SendKeyAsync(KeyCode.Down);
        _ = host.PumpAndSettle();
        Assert.Equal(BillingTier.Enterprise, host.Root.Selected); // Skips disabled Team.

        await host.SendKeyAsync(KeyCode.Home);
        _ = host.PumpAndSettle();
        Assert.Equal(BillingTier.Starter, host.Root.Selected);

        await host.SendKeyAsync(KeyCode.End);
        _ = host.PumpAndSettle();
        Assert.Equal(BillingTier.Enterprise, host.Root.Selected);
    }

    // rev-c2-neon #2: pointer drag must quantize against (Min, Max, Step) even when MinSpan is not a multiple of Step.
    [Fact]
    public async Task RangeSlider_NonMultipleMinSpan_DragAndHome_SnapToStepGrid()
    {
        Assert.Equal(40.0, RangeSlider.QuantizeWithin(37.0, 0.0, 100.0, 10.0, 35.0, 100.0));
        Assert.Equal(40.0, RangeSlider.QuantizeWithin(12.0, 0.0, 100.0, 10.0, 35.0, 100.0));
        Assert.Equal(60.0, RangeSlider.QuantizeWithin(68.0, 0.0, 100.0, 10.0, 0.0, 65.0));
        Assert.Equal(60.0, RangeSlider.QuantizeWithin(57.0, 0.0, 100.0, 10.0, 0.0, 65.0));
        Assert.Equal(38.0, RangeSlider.QuantizeWithin(36.0, 0.0, 100.0, 10.0, 35.0, 38.0)); // No grid step fits: clamp.

        using RaviaTestHost<RangeSliderHost> host = RaviaTestHost.Create(
            new RangeSliderHost { Start = 20.0, End = 80.0, Step = 10.0, MinSpan = 15.0 },
            new RaviaTestHostOptions { LogicalWidth = 500f, LogicalHeight = 120f });
        _ = host.PumpAndSettle();

        UiElementRef? track = await host.FindByKeyAsync("range-slider");
        Assert.NotNull(track);
        float usableW = track.Bounds.Width - 20f;
        float originX = track.Bounds.X + 10f;
        float y = track.Bounds.Y + (track.Bounds.Height * 0.5f);

        // Drag End thumb from 80 toward 37 -> snaps to the 40 grid step (NOT the off-grid 35 = Start + MinSpan).
        await host.DragAsync(new UiPoint(originX + (0.80f * usableW), y), new UiPoint(originX + (0.37f * usableW), y), steps: 6);
        _ = host.PumpAndSettle();
        Assert.Equal(20.0, host.Root.Start);
        Assert.Equal(40.0, host.Root.End);

        // Dragging far left stops at the first in-bounds grid step (40), never at 35.
        await host.DragAsync(new UiPoint(originX + (0.40f * usableW), y), new UiPoint(originX + (0.02f * usableW), y), steps: 6);
        _ = host.PumpAndSettle();
        Assert.Equal(40.0, host.Root.End);

        // Keyboard Home on the End thumb also lands on the grid (40), matching pointer quantization.
        // Press exactly on the End thumb (value 80) so it gains focus/activation without moving either thumb.
        host.Root.End = 80.0;
        host.Root.NotifyChanged();
        _ = host.PumpAndSettle();
        float endX = originX + (0.80f * usableW);
        _ = host.Controller.HandlePointerEvent(new Ravia.Host.PointerInputEvent(Ravia.Host.PointerEventKind.Down, endX, y, Ravia.Host.PointerButton.Primary));
        _ = host.Controller.HandlePointerEvent(new Ravia.Host.PointerInputEvent(Ravia.Host.PointerEventKind.Up, endX, y, Ravia.Host.PointerButton.Primary));
        _ = host.PumpAndSettle();
        Assert.Equal(20.0, host.Root.Start);
        Assert.Equal(80.0, host.Root.End);
        if (!host.Root.SliderRef!.IsEndThumbActive)
        {
            await host.SendKeyAsync(KeyCode.Space);
        }

        await host.SendKeyAsync(KeyCode.Home);
        _ = host.PumpAndSettle();
        Assert.Equal(40.0, host.Root.End);
    }

    private sealed class TimeSelectorHost : RaviaComponent
    {
        private static readonly RaviaCallbackDelegate<TimeOnly> s_onValue = static (o, v) =>
        {
            var h = (TimeSelectorHost)o;
            h.Value = v;
            h.NotifyChanged();
        };

        public TimeOnly Value { get; set; } = new(7, 0);

        public void NotifyChanged() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 0u, out TimeSelector? ts, out ComponentId tsId))
            {
                ts = new TimeSelector();
                tsId = b.MountChild(selfId, 1u, 0u, ts);
            }

            ts.Value = Value;
            ts.ValueChanged = new RaviaCallback<TimeOnly>(this, s_onValue);
            ts.MinTime = new TimeOnly(8, 0);
            ts.MaxTime = new TimeOnly(18, 0);
            ts.MinuteStep = 15;
            ts.Use24Hour = true;
            b.RenderChild(ts, tsId, paramsChanged: true);
        }
    }

    // rev-c2-opus LOW: stepping must start from the displayed (clamped) value so the first press moves visibly.
    [Fact]
    public async Task TimeSelector_OutOfRangeValue_FirstStepMovesFromClampedDisplay()
    {
        using RaviaTestHost<TimeSelectorHost> host = RaviaTestHost.Create(
            new TimeSelectorHost { Value = new TimeOnly(7, 0) },
            new RaviaTestHostOptions { LogicalWidth = 420f, LogicalHeight = 240f });
        _ = host.PumpAndSettle();

        await host.TapAsync(UiTarget.ByAriaLabel("Increment hour"));
        _ = host.PumpAndSettle();
        Assert.Equal(new TimeOnly(9, 0), host.Root.Value); // 07:00 displays as 08:00 -> +1h = 09:00.

        host.Root.Value = new TimeOnly(19, 30);
        host.Root.NotifyChanged();
        _ = host.PumpAndSettle();
        await host.TapAsync(UiTarget.ByAriaLabel("Decrement minute"));
        _ = host.PumpAndSettle();
        Assert.Equal(new TimeOnly(17, 45), host.Root.Value); // 19:30 displays as 18:00 -> -15m = 17:45.
    }
}
