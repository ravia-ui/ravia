namespace Ravia.Samples.M4b;

/// <summary>
/// Deterministic NativeAOT post-smoke self-check verifying <see cref="M8a2aPickersTreesMenusPage"/>
/// <c>O(visible)</c> node budget across 10,000-option <c>Select</c> and 5,000-node <c>TreeView&lt;T&gt;</c>,
/// LTR↔RTL toggling, accordion switching, and <c>0 B</c> steady-state render GC allocation.
/// Invoked strictly after <c>RaviaApp.Run</c> exits so <c>--smoke-check</c> budgets stay untouched.
/// </summary>
public static class M8a2aPickersTreesMenusSelfCheck
{
    /// <summary>Runs the M8a.2a NativeAOT self-check.</summary>
    public static void RunAotSelfCheck()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var page = new M8a2aPickersTreesMenusPage();
        ComponentId rootId = host.MountRoot(page);

        void RenderOnce()
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(1280f, 800f, 1f);
            b.AttachContext(default, host);
            host.RenderRoot(ref b, rootId);
            host.PruneUnvisitedChildren();
        }

        RenderOnce();
        if (arena.NodeCount > 500)
        {
            throw new InvalidOperationException(
                $"M8a.2a AOT check failed: expected O(visible) arena nodes (<= 500) with 10k Select + 5k TreeView, found {arena.NodeCount}.");
        }

        page.SetDirectionForCheck(TextDirection.Rtl);
        RenderOnce();
        page.SetDirectionForCheck(TextDirection.Ltr);
        RenderOnce();

        int tick = 0;
        void RunSteadyStep()
        {
            tick++;
            page.SetAccordionKeyForCheck((tick & 1) == 0 ? "general" : "perf");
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
                $"M8a.2a AOT check failed: steady-state render + accordion + RTL toggle allocated {deltaBytes} B (expected 0 B).");
        }
    }
}
