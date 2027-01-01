using Ravia.Controls;

namespace Ravia.Samples.M4b;

/// <summary>
/// Deterministic NativeAOT post-smoke self-check verifying <see cref="M8a1SliversAndControlsPage"/> render tree
/// (single-slot <see cref="CustomScrollView"/> and <c>O(visible)</c> node budget across <see cref="SliverList{TItem}"/>
/// and <see cref="VirtualizeGrid{TItem}"/>), <see cref="Tabs"/> switching, LTR↔RTL direction toggling,
/// <see cref="RangeSlider"/>/<see cref="TimeSelector"/>/<see cref="DateRange"/> pure-logic invariants, and
/// <c>0 B</c> steady-state render GC allocation. Layout, scroll physics, and pointer/keyboard interactions are
/// verified end-to-end in <c>tests/Ravia.Rendering.Tests/LaneCW2*.cs</c>.
/// Invoked strictly after <c>RaviaApp.Run</c> exits so <c>--smoke-check</c> budgets stay untouched.
/// </summary>
public static class M8a1SliversAndControlsSelfCheck
{
    /// <summary>Runs the M8a.1 NativeAOT slivers, controls, RTL, and 0 B GC self-check.</summary>
    public static void RunAotSelfCheck()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var page = new M8a1SliversAndControlsPage();
        ComponentId rootId = host.MountRoot(page);

        void RenderOnce()
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(1280f, 800f, 1f);
            b.AttachContext(default, host);
            host.RenderRoot(ref b, rootId);
            host.PruneUnvisitedChildren();
        }

        // 1. Initial mount + verify single ScrollStateTable slot and O(visible) arena node budget.
        RenderOnce();
        if (host.ScrollStates.ActiveSlotCount != 1)
        {
            throw new InvalidOperationException(
                $"M8a.1 AOT check failed: expected 1 ScrollStateTable slot, found {host.ScrollStates.ActiveSlotCount}.");
        }

        if (arena.NodeCount > 320)
        {
            throw new InvalidOperationException(
                $"M8a.1 AOT check failed: expected O(visible) arena nodes (<= 320), found {arena.NodeCount}.");
        }

        // 2. Verify tab switching across Inputs -> Pickers -> Notes and LTR <-> RTL toggle.
        page.SetTabIndexForCheck(1);
        RenderOnce();
        page.SetTabIndexForCheck(3);
        RenderOnce();
        page.SetTabIndexForCheck(0);
        RenderOnce();

        page.SetDirectionForCheck(TextDirection.Rtl);
        RenderOnce();
        page.SetDirectionForCheck(TextDirection.Ltr);
        RenderOnce();

        // 3. Verify RangeSlider grid snapping, TimeSelector 12h/MinuteStep, and DateRange normalization in NativeAOT.
        if (Math.Abs(RangeSlider.QuantizeWithin(37.0, 0.0, 100.0, 10.0, 35.0, 100.0) - 40.0) > 1e-9)
        {
            throw new InvalidOperationException("M8a.1 AOT check failed: RangeSlider.QuantizeWithin grid snap invariant broken.");
        }

        if (TimeSelector.Format12Hour(0) != 12 || TimeSelector.Format12Hour(12) != 12)
        {
            throw new InvalidOperationException("M8a.1 AOT check failed: TimeSelector 12h wrap invariant broken.");
        }

        TimeOnly snapped = TimeSelector.StepMinute(new TimeOnly(9, 10), +1, 15, null, null);
        if (snapped != new TimeOnly(9, 15))
        {
            throw new InvalidOperationException($"M8a.1 AOT check failed: expected 09:15, got {snapped}.");
        }

        DateRange range = new DateRange(new DateOnly(2026, 6, 20), new DateOnly(2026, 6, 15)).Normalize();
        if (range.DaysCount != 6 || range.Start != new DateOnly(2026, 6, 15))
        {
            throw new InvalidOperationException($"M8a.1 AOT check failed: DateRange normalization failed ({range}).");
        }

        // 4. Steady-state 0 B GC verification across tab switch + LTR/RTL toggle + render!
        int tick = 0;
        void RunSteadyStep()
        {
            tick++;
            page.SetTabIndexForCheck((tick & 1) == 0 ? 0 : 1);
            page.SetDirectionForCheck((tick & 2) == 0 ? TextDirection.Ltr : TextDirection.Rtl);
            RenderOnce();
        }

        for (int w = 0; w < 6; w++)
        {
            RunSteadyStep();
        }

        long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        for (int m = 0; m < 10; m++)
        {
            RunSteadyStep();
        }

        long deltaBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
        if (deltaBytes != 0)
        {
            throw new InvalidOperationException(
                $"M8a.1 AOT check failed: steady-state render + tab switch + RTL toggle allocated {deltaBytes} B (expected 0 B).");
        }
    }
}
