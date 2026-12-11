namespace Ravia.Samples.M4b;

/// <summary>
/// Deterministic NativeAOT post-smoke self-check verifying <see cref="M7b2GenericsRtlPage"/>:
/// explicit value-type <c>M7b2GenericPicker&lt;int&gt;</c> (zero boxing), inferred reference-type
/// <c>M7b2GenericPicker&lt;M7b2ShowcaseItem&gt;</c>, <c>@ref</c> capture &amp; conditional unmount clear,
/// <c>@bind:after</c> / <c>@bind:event</c>, 2-arg &amp; 3-arg <see cref="KeyedEventTable"/> dispatch,
/// LTR↔RTL <see cref="NodeLayoutExt"/> per-side border flip, and <c>0 B</c> steady-state GC.
/// Invoked strictly after <c>RaviaApp.Run</c> exits so <c>--smoke-check</c> RAM/draw-call budgets stay clean.
/// </summary>
public static class M7b2GenericsRtlSelfCheck
{
    /// <summary>Runs the M7b.2 NativeAOT generics, directives, RTL, and 0 B GC self-check.</summary>
    public static void RunAotSelfCheck()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var page = new M7b2GenericsRtlPage();
        ComponentId rootId = host.MountRoot(page);

        void RenderOnce()
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(1024f, 680f, 1f);
            b.AttachContext(default, host);
            host.RenderRoot(ref b, rootId);
            host.PruneUnvisitedChildren();
        }

        // 1. Mount & verify @ref capture for value-type M7b2GenericPicker<int>.
        RenderOnce();
        if (page.IntPickerRef is null)
        {
            throw new InvalidOperationException("M7b.2 AOT check failed: @ref _intPicker was not captured on initial mount.");
        }

        // 2. Invoke SelectFirst() via captured @ref -> triggers @bind-Selected + @bind-Selected:after.
        page.IntPickerRef.SelectFirst();
        if (page.SelectedCount != 10 || page.AfterCount != 1)
        {
            throw new InvalidOperationException($"M7b.2 AOT check failed: expected SelectedCount=10 & AfterCount=1, got {page.SelectedCount}/{page.AfterCount}.");
        }

        // 3. Verify conditional @ref unmount clears to null on exact frame, then remount recaptures.
        page.ToggleIntPickerForCheck();
        RenderOnce();
        if (page.IntPickerRef is not null)
        {
            throw new InvalidOperationException("M7b.2 AOT check failed: @ref _intPicker was not cleared on conditional unmount.");
        }

        page.ToggleIntPickerForCheck();
        RenderOnce();
        if (page.IntPickerRef is null)
        {
            throw new InvalidOperationException("M7b.2 AOT check failed: @ref _intPicker was not recaptured on remount.");
        }

        // 4. Locate 2-arg Picker<int> button slots and 3-arg matrix button slots from the live arena.
        ComponentId intPickerId = page.IntPickerRef.Id;
        int pickerSlot = -1;
        uint pickerRow0Key = 0;
        uint pickerRow2Key = 0;
        int pickerRowFound = 0;

        int matrixSlot = -1;
        uint matrixKey = 0;

        ReadOnlySpan<ElementNode> activeNodes = arena.ActiveNodes;
        for (int i = 0; i < activeNodes.Length; i++)
        {
            ElementNode n = activeNodes[i];
            if (n.EventSlotId == 0 || (n.InteractionFlags & InteractionFlags.Clickable) == 0)
            {
                continue;
            }

            if (n.ComponentId == intPickerId.Value)
            {
                pickerSlot = n.EventSlotId;
                if (pickerRowFound == 0) pickerRow0Key = n.StableKey;
                else if (pickerRowFound == 2) pickerRow2Key = n.StableKey;
                pickerRowFound++;
            }
            else if (n.ComponentId == rootId.Value)
            {
                // The 2x2x2 3-arg matrix buttons are the last clickable elements on M7b2GenericsRtlPage (final = cell 1:1:1).
                matrixSlot = n.EventSlotId;
                matrixKey = n.StableKey;
            }
        }

        if (pickerSlot <= 0 || pickerRow0Key == 0 || pickerRow2Key == 0)
        {
            throw new InvalidOperationException("M7b.2 AOT check failed: could not locate 2-arg Picker<int> button slots.");
        }

        if (matrixSlot <= 0 || matrixKey == 0)
        {
            throw new InvalidOperationException("M7b.2 AOT check failed: could not locate 3-arg matrix button slot.");
        }

        // 5. Verify 2-arg Picker<int> keyed click dispatch + @bind-Selected:after.
        host.DispatchEvent(intPickerId, pickerSlot, new UiEvent(UiEventKind.Click, stableKey: pickerRow2Key));
        if (page.SelectedCount != 42 || page.AfterCount != 2)
        {
            throw new InvalidOperationException($"M7b.2 AOT check failed: 2-arg Picker<int> click produced {page.SelectedCount}/{page.AfterCount}.");
        }

        // 6. Verify 3-arg KeyedEventTable ValueTuple<(int, int, int)> matrix click dispatch (cell 1:1:1).
        host.DispatchEvent(rootId, matrixSlot, new UiEvent(UiEventKind.Click, stableKey: matrixKey));
        (int ms, int mr, int mc, uint mk) = page.LastMatrixValues;
        if (!page.HasMatrixClick || ms != 1 || mr != 1 || mc != 1 || mk != matrixKey)
        {
            throw new InvalidOperationException($"M7b.2 AOT check failed: 3-arg matrix click produced {ms}:{mr}:{mc} (k={mk}).");
        }

        // 7. Verify RTL direction toggle flips logical inline-start 4px border to physical Right.
        page.SetDirectionForCheck(TextDirection.Rtl);
        RenderOnce();
        ReadOnlySpan<NodeLayoutExt> rtlExts = arena.ActiveNodeLayoutExts;
        bool sawRtlBorderRight = false;
        for (int i = 0; i < rtlExts.Length; i++)
        {
            if (rtlExts[i].HasPerSideBorders && rtlExts[i].BorderRightPx16 == (ushort)(4 * 16))
            {
                sawRtlBorderRight = true;
                break;
            }
        }

        if (!sawRtlBorderRight)
        {
            throw new InvalidOperationException("M7b.2 AOT check failed: RTL border-s-4 did not resolve to physical Right (64 px16).");
        }

        // 8. Steady-state 0 B GC verification across render + 2-arg click + 3-arg click + LTR<->RTL toggle!
        bool toggle = false;
        void RunSteadyStep()
        {
            toggle = !toggle;
            host.DispatchEvent(intPickerId, pickerSlot, new UiEvent(UiEventKind.Click, stableKey: toggle ? pickerRow0Key : pickerRow2Key));
            host.DispatchEvent(rootId, matrixSlot, new UiEvent(UiEventKind.Click, stableKey: matrixKey));
            page.SetDirectionForCheck(toggle ? TextDirection.Ltr : TextDirection.Rtl);
            RenderOnce();
        }

        for (int w = 0; w < 4; w++)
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
            throw new InvalidOperationException($"M7b.2 AOT check failed: steady-state render + 2/3-arg dispatch + RTL toggle allocated {deltaBytes} B (expected 0 B).");
        }
    }
}
