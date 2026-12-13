using Ravia.Controls;

namespace Ravia.Samples.M4b;

/// <summary>
/// Deterministic NativeAOT post-smoke self-check (v2) verifying <see cref="M8a2bInteractiveListsGridPage"/> stays
/// <c>O(visible)</c> (200-task virtualized <c>ReorderableList&lt;T&gt;</c> + 10,000-row <c>DataGrid</c>) and allocates
/// <c>0 B</c> in steady state while toggling LTR↔RTL, recoloring the <c>ColorPicker</c>, resizing/collapsing the
/// <c>SplitView</c>, toggling the grid sort, zooming the <c>InteractiveViewer</c> and opening/cancelling a cell edit.
/// Invoked strictly after <c>RaviaApp.Run</c> exits so <c>--smoke-check</c> budgets stay untouched.
/// </summary>
public static class M8a2bInteractiveListsGridSelfCheck
{
    /// <summary>Arena node budget for the whole page at 1280×800.</summary>
    public const int NodeBudget = 900;

    /// <summary>Runs the M8a.2b NativeAOT self-check.</summary>
    public static void RunAotSelfCheck()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var page = new M8a2bInteractiveListsGridPage();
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
        if (arena.NodeCount > NodeBudget)
        {
            throw new InvalidOperationException(
                $"M8a.2b AOT check failed: expected O(visible) arena nodes (<= {NodeBudget}) with a 200-task ReorderableList and a 10,000-row DataGrid, found {arena.NodeCount}.");
        }

        page.SetDirectionForCheck(TextDirection.Rtl);
        RenderOnce();
        page.SetDirectionForCheck(TextDirection.Ltr);
        RenderOnce();

        DataGrid grid = page.GridForCheck
            ?? throw new InvalidOperationException("M8a.2b AOT check failed: the DataGrid @ref was not captured.");
        page.SetSortForCheck(M8a2bInteractiveListsGridDemoData.SalaryAscending);
        RenderOnce();
        int first = grid.GetDataRowIndex(0);
        int second = grid.GetDataRowIndex(1);
        M8a2bPeopleTable people = M8a2bInteractiveListsGridDemoData.CreatePeople();
        if (people.Salary(first) > people.Salary(second))
        {
            throw new InvalidOperationException("M8a.2b AOT check failed: Salary ascending sort did not order the display rows.");
        }

        grid.BeginEdit(0, 3);
        RenderOnce();
        if (!grid.IsEditing)
        {
            throw new InvalidOperationException("M8a.2b AOT check failed: BeginEdit did not open the cell editor.");
        }

        grid.CancelEdit();
        RenderOnce();
        if (grid.IsEditing)
        {
            throw new InvalidOperationException("M8a.2b AOT check failed: CancelEdit did not close the cell editor.");
        }

        page.ZoomViewerForCheck(2f);
        RenderOnce();
        if (page.ViewerScaleForCheck != 2f)
        {
            throw new InvalidOperationException("M8a.2b AOT check failed: the InteractiveViewer did not apply ZoomTo(2).");
        }

        int tick = 0;
        void RunSteadyStep()
        {
            tick++;
            if (grid.IsEditing)
            {
                grid.CancelEdit();
            }

            page.SetDirectionForCheck((tick & 2) == 0 ? TextDirection.Ltr : TextDirection.Rtl);
            page.SetColorForCheck((tick & 1) == 0 ? new RgbaColor(0x25, 0x63, 0xEB) : new RgbaColor(0xEF, 0x44, 0x44, 0x80));
            page.SetSplitForCheck((tick & 1) == 0 ? 260f : 320f, collapsed: (tick & 4) != 0);
            page.SetSortForCheck((tick & 1) == 0
                ? M8a2bInteractiveListsGridDemoData.SalaryAscending
                : M8a2bInteractiveListsGridDemoData.SalaryDescending);
            page.ZoomViewerForCheck((tick & 1) == 0 ? 1f : 2f);
            if ((tick & 3) == 1)
            {
                grid.BeginEdit(tick & 7, 3);
            }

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
                $"M8a.2b AOT check failed: steady-state render + RTL toggle + recolor + split resize + sort toggle + viewer zoom + edit open/cancel allocated {deltaBytes} B (expected 0 B).");
        }
    }
}
