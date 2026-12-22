using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Host.MacOS;
using Xunit;

namespace Ravia.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneDW2AccessibilityV2AndPredictiveBackTests
{
    [Fact]
    public void AccessibilityV2_LeafVsContainerProjection_States_DisabledBlocking_RoleMap_AndAnnouncer()
    {
        // 1. InMemoryAccessibilityAnnouncer records Polite & Assertive and ignores whitespace.
        using var bridge = new InMemoryRaviaBridge();
        bridge.AccessibilityAnnouncer.Announce("   ");
        bridge.AccessibilityAnnouncer.Announce(string.Empty, AccessibilityAnnouncementPriority.Assertive);
        bridge.AccessibilityAnnouncer.Announce("Saved document", AccessibilityAnnouncementPriority.Polite);
        bridge.AccessibilityAnnouncer.Announce("Network offline", AccessibilityAnnouncementPriority.Assertive);

        Assert.Equal(2, bridge.AccessibilityAnnouncer.Announcements.Count);
        Assert.Equal("Saved document", bridge.AccessibilityAnnouncer.Announcements[0].Message);
        Assert.Equal(AccessibilityAnnouncementPriority.Polite, bridge.AccessibilityAnnouncer.Announcements[0].Priority);
        Assert.Equal("Network offline", bridge.AccessibilityAnnouncer.Announcements[1].Message);
        Assert.Equal(AccessibilityAnnouncementPriority.Assertive, bridge.AccessibilityAnnouncer.Announcements[1].Priority);

        // 2. MacOsAccessibilityRoleMap covers every v2 role cleanly.
        Assert.Equal("AXHeading", MacOsAccessibilityRoleMap.MapAxRole(AccessibilityRole.Heading));
        Assert.Equal("AXLink", MacOsAccessibilityRoleMap.MapAxRole(AccessibilityRole.Link));
        Assert.Equal("AXTable", MacOsAccessibilityRoleMap.MapAxRole(AccessibilityRole.Table));
        Assert.Equal("AXRow", MacOsAccessibilityRoleMap.MapAxRole(AccessibilityRole.TableRow));
        Assert.Equal("AXCell", MacOsAccessibilityRoleMap.MapAxRole(AccessibilityRole.TableCell));
        Assert.Equal("AXSheet", MacOsAccessibilityRoleMap.MapAxRole(AccessibilityRole.Dialog));
        Assert.Equal("AXDialog", MacOsAccessibilityRoleMap.MapAxSubrole(AccessibilityRole.Dialog));

        // 3. AccessibilityTreeBuilder leaf vs container projection + AccessibilityStates + Disabled blocking.
        var root = new A11yV2Component();
        var scene = new ComponentScene<A11yV2Component>(root, ThemePalettes.Dark);
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var controller = new FrameLoopController(scene, arena, new TestLayoutRenderer(gpu), ViewportMetrics.FromLogical(640f, 480f, 1f));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

        AccessibilityTree tree = controller.BuildAccessibilityTree();
        Assert.True(tree.Count > 1);

        // Heading is a leaf node (ChildIndices.Length == 0) with HeadingLevel == 2 and text derived from descendant.
        AccessibilityNode heading = FindByRole(tree, AccessibilityRole.Heading);
        Assert.Equal((byte)2, heading.HeadingLevel);
        Assert.Equal("Section Overview", heading.Label);
        Assert.Empty(heading.ChildIndices);

        // Clickable Link is a leaf node with Press action and explicit label overriding descendant text.
        AccessibilityNode link = FindByRole(tree, AccessibilityRole.Link);
        Assert.Equal("Docs Home", link.Label);
        Assert.Empty(link.ChildIndices);
        Assert.True((link.Actions & AccessibilityActions.Press) != 0);
        Assert.True(controller.PerformAccessibilityPress(link.ComponentId, link.StableKey, link.EventSlotId));
        Assert.Equal(1, root.LinkClicks);

        // Table / TableRow / TableCell remain containers with row/col metadata preserved.
        AccessibilityNode table = FindByRole(tree, AccessibilityRole.Table);
        Assert.NotEmpty(table.ChildIndices);
        Assert.Equal(2, table.TableCellInfo.RowCount);
        Assert.Equal(2, table.TableCellInfo.ColumnCount);

        AccessibilityNode row = FindByRole(tree, AccessibilityRole.TableRow);
        Assert.NotEmpty(row.ChildIndices);

        AccessibilityNode headerCell = FindHeaderCell(tree);
        Assert.Equal(0, headerCell.TableCellInfo.RowIndex);
        Assert.Equal(0, headerCell.TableCellInfo.ColumnIndex);
        Assert.NotEmpty(headerCell.ChildIndices);

        // Dialog remains a container with Modal + Expanded states.
        AccessibilityNode dialog = FindByRole(tree, AccessibilityRole.Dialog);
        Assert.NotEmpty(dialog.ChildIndices);
        Assert.True((dialog.States & AccessibilityStates.Modal) != 0);
        Assert.True((dialog.States & AccessibilityStates.Expanded) != 0);

        // States (Collapsed, Selected, Invalid) project cleanly onto nodes.
        AccessibilityNode statefulButton = FindByLabel(tree, "Stateful Control");
        Assert.True((statefulButton.States & (AccessibilityStates.Collapsed | AccessibilityStates.Selected | AccessibilityStates.Invalid)) ==
            (AccessibilityStates.Collapsed | AccessibilityStates.Selected | AccessibilityStates.Invalid));

        // Disabled button strips interactive actions AND blocks TryPerformAccessibilityPress / Focus.
        AccessibilityNode disabledBtn = FindByLabel(tree, "Disabled Action");
        Assert.True((disabledBtn.States & AccessibilityStates.Disabled) != 0);
        Assert.Equal(AccessibilityActions.None, disabledBtn.Actions);
        Assert.False(controller.PerformAccessibilityPress(disabledBtn.ComponentId, disabledBtn.StableKey, disabledBtn.EventSlotId));
        Assert.False(controller.PerformAccessibilityFocus(disabledBtn.ComponentId, disabledBtn.StableKey));
        Assert.Equal(0, root.DisabledClicks);
    }

    [Fact]
    public void FocusScope_2DDirectionalNavigation_Filtering_Wrapping_TextInputExclusion_AndInlineTabTrap()
    {
        var root = new FocusGridAndTrapComponent();
        var scene = new ComponentScene<FocusGridAndTrapComponent>(root, ThemePalettes.Dark);
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var controller = new FrameLoopController(scene, arena, new TestLayoutRenderer(gpu), ViewportMetrics.FromLogical(640f, 480f, 1f));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

        // Focus top-left tile (key 101) by clicking it.
        Click(controller, 40f, 30f);
        Assert.Equal(101u, scene.Interaction.FocusedStableKey);

        // Right -> 102 -> skips Disabled 103 / ZeroSize 104 / DisplayNone 106 / Opacity=0 105 -> moves right to 203 -> wraps deterministically to same-row leftmost 201!
        SendKey(controller, KeyCode.Right);
        Assert.Equal(102u, scene.Interaction.FocusedStableKey);
        SendKey(controller, KeyCode.Right);
        Assert.Equal(203u, scene.Interaction.FocusedStableKey);
        SendKey(controller, KeyCode.Right);
        Assert.Equal(201u, scene.Interaction.FocusedStableKey);

        // Re-focus 101 and verify orthogonal Down prefers column-aligned 201.
        Click(controller, 40f, 30f);
        Assert.Equal(101u, scene.Interaction.FocusedStableKey);
        SendKey(controller, KeyCode.Down);
        Assert.Equal(201u, scene.Interaction.FocusedStableKey);

        // Right from 201 -> 202 -> 203.
        SendKey(controller, KeyCode.Right);
        Assert.Equal(202u, scene.Interaction.FocusedStableKey);
        SendKey(controller, KeyCode.Right);
        Assert.Equal(203u, scene.Interaction.FocusedStableKey);

        // Up from 203 (above is Disabled 103, so chooses nearest valid candidate in row above: 102).
        SendKey(controller, KeyCode.Up);
        Assert.Equal(102u, scene.Interaction.FocusedStableKey);

        // Modified shortcuts (Cmd+Right / Ctrl+Right) must NOT move directional focus.
        SendKey(controller, KeyCode.Right, KeyModifiers.Meta);
        Assert.Equal(102u, scene.Interaction.FocusedStableKey);

        // Arrows inside focused <TextInput> (y=130) must NEVER be stolen by <FocusScope>.
        Click(controller, 60f, 130f);
        Assert.Equal(301u, scene.Interaction.FocusedStableKey);
        SendKey(controller, KeyCode.Left);
        Assert.Equal(301u, scene.Interaction.FocusedStableKey);

        // Inline <FocusScope Trap="true"> (y=148..188, buttons 401 & 402): Tab / Shift+Tab stays strictly inside [401, 402].
        Click(controller, 40f, 165f);
        Assert.Equal(401u, scene.Interaction.FocusedStableKey);
        SendKey(controller, KeyCode.Tab);
        Assert.Equal(402u, scene.Interaction.FocusedStableKey);
        SendKey(controller, KeyCode.Tab);
        Assert.Equal(401u, scene.Interaction.FocusedStableKey);
        SendKey(controller, KeyCode.Tab, KeyModifiers.Shift);
        Assert.Equal(402u, scene.Interaction.FocusedStableKey);

        // Topmost OverlayFocusTrap supersedes inline FocusScope Trap="true".
        root.ShowOverlay = true;
        root.ForceDirty();
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        SendKey(controller, KeyCode.Tab);
        Assert.Equal(501u, scene.Interaction.FocusedStableKey);
    }

    [Fact]
    public void FocusScope_AndSemanticBox_RealComponents_HeadingLevels1To6_AndPreOrderEuclideanTieBreak()
    {
        // 1. Mount real <FocusScope> and <SemanticBox> RaviaComponents, testing all heading levels 1..6
        //    and deterministic Euclidean tie-breaking by pre-order nodeIdx.
        var root = new RealComponentFocusAndHeadingProbe();
        var scene = new ComponentScene<RealComponentFocusAndHeadingProbe>(root, ThemePalettes.Dark);
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var controller = new FrameLoopController(scene, arena, new TestLayoutRenderer(gpu), ViewportMetrics.FromLogical(600f, 500f, 1f));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

        // Verify all 6 heading levels (1..6) project cleanly as leaf AccessibilityRole.Heading nodes.
        AccessibilityTree tree = controller.BuildAccessibilityTree();
        for (byte level = 1; level <= 6; level++)
        {
            AccessibilityNode h = FindByLabel(tree, $"Heading L{level}");
            Assert.Equal(AccessibilityRole.Heading, h.Role);
            Assert.Equal(level, h.HeadingLevel);
            Assert.Empty(h.ChildIndices);
        }

        // Euclidean tie-break inside mounted <FocusScope Directional2D="true">:
        // Top center button (key 701, x=110..190, y=10..50) has two equidistant buttons below it:
        // Left-below (key 702, x=10..90, y=70..110) and Right-below (key 703, x=210..290, y=70..110).
        // Both have identical dx=100, dy=60 and neither overlaps horizontally -> pre-order nodeIdx picks 702!
        Click(controller, 150f, 30f);
        Assert.Equal(701u, scene.Interaction.FocusedStableKey);
        SendKey(controller, KeyCode.Down);
        Assert.Equal(702u, scene.Interaction.FocusedStableKey);
    }

    [Fact]
    public void PredictiveBack_CanHandleBack_MemoizedSurvival_Lifecycle_ZOrderGating_AndUnmountCleanup()
    {
        var root = new PredictiveBackProbeComponent();
        var scene = new ComponentScene<PredictiveBackProbeComponent>(root, ThemePalettes.Dark);
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var controller = new FrameLoopController(scene, arena, new TestLayoutRenderer(gpu), ViewportMetrics.FromLogical(400f, 600f, 2f));

        // 1. Mounting ONLY an IPredictiveBackHandler flips CanHandleBack == true immediately.
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.True(scene.CanHandleBack(arena));
        Assert.True(controller.CanHandleBack);

        // 2. Survives subsequent clean/memoized frames (PruneUnvisited must NOT clear IPredictiveBackHandler!).
        root.BumpCounter();
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.True(scene.CanHandleBack(arena));

        // 3. Started -> Progressed -> Cancelled updates progress without committing.
        var started = new PredictiveBackEvent(PredictiveBackPhase.Started, 0f, 12f, 240f, PredictiveBackEdge.Left);
        var progressed = new PredictiveBackEvent(PredictiveBackPhase.Progressed, 0.45f, 110f, 242f, PredictiveBackEdge.Left);
        var cancelled = new PredictiveBackEvent(PredictiveBackPhase.Cancelled, 0f);
        Assert.True(controller.HandlePredictiveBack(in started));
        Assert.True(controller.HandlePredictiveBack(in progressed));
        Assert.Equal(0.45f, root.LastProgress, 3);
        Assert.Equal(PredictiveBackEdge.Left, root.LastEdge);
        Assert.True(controller.HandlePredictiveBack(in cancelled));
        Assert.Equal(1, root.CancelCount);
        Assert.Equal(0, root.CommitCount);

        // 4. Committed invokes OnPredictiveBackCommitted() exactly once.
        var committed = new PredictiveBackEvent(PredictiveBackPhase.Committed, 1f);
        Assert.True(controller.HandlePredictiveBack(in committed));
        Assert.Equal(1, root.CommitCount);

        // 5. Discrete HandleBack() fallback (Android API 28-33) invokes commit once with zero double-pop.
        Assert.True(controller.HandleBack());
        Assert.Equal(2, root.CommitCount);

        // 6. Open OverlayPortal suppresses background predictive-back animation and dismisses overlay on commit.
        root.ShowOverlay = true;
        root.ForceDirty();
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        int eventsBeforeOverlay = root.ProgressEventCount;
        Assert.False(controller.HandlePredictiveBack(in started));
        Assert.False(controller.HandlePredictiveBack(in progressed));
        Assert.Equal(eventsBeforeOverlay, root.ProgressEventCount);
        Assert.True(controller.HandlePredictiveBack(in committed));
        Assert.Equal(2, root.CommitCount); // Background handler NOT popped while overlay consumed back!
        Assert.Equal(1, root.OverlayDismissCount);

        // 6b. Non-dismissible toast OverlayPortal must NOT cause Committed to fail (background handler commits cleanly).
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        root.ShowToastOverlay = true;
        root.ForceDirty();
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.True(controller.HandlePredictiveBack(in started));
        Assert.True(controller.HandlePredictiveBack(in committed));
        Assert.Equal(3, root.CommitCount);
        root.ShowToastOverlay = false;
        root.ForceDirty();
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

        // 6c. Active IME preedit suppresses predictive-back Started/Progressed and discards preedit on Committed without popping handler.
        Click(controller, 80f, 70f);
        Assert.Equal(60u, scene.Interaction.FocusedStableKey);
        _ = controller.HandleImeSetMarkedText("ni"u8, 2, 0, -1, 0);
        int progressBeforeIme = root.ProgressEventCount;
        Assert.False(controller.HandlePredictiveBack(in started));
        Assert.False(controller.HandlePredictiveBack(in progressed));
        Assert.Equal(progressBeforeIme, root.ProgressEventCount);
        Assert.True(controller.HandlePredictiveBack(in committed));
        Assert.Equal(3, root.CommitCount); // Background handler NOT popped while IME preedit was active!

        // 7. Actual child component unmount (ReleaseForComponent) auto-cleans IPredictiveBackHandler WITHOUT manual Dispose!
        root.UnregisterHandler();
        root.MountPredictiveChild = true;
        root.ForceDirty();
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.True(scene.CanHandleBack(arena));
        Assert.True(controller.CanHandleBack);

        // Unmount child by toggling MountPredictiveChild = false (never calling Dispose on the registration!).
        root.MountPredictiveChild = false;
        root.ForceDirty();
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        controller.SyncCanHandleBack();
        Assert.False(scene.CanHandleBack(arena));
        Assert.False(controller.CanHandleBack);
    }

    [Fact]
    public void ZeroGcGate_SteadyState_FocusScope_SemanticBox_PredictiveBack_AndCoreBridges_AllocateZeroBytes()
    {
        var root = new ZeroGcLaneD2Component();
        var scene = new ComponentScene<ZeroGcLaneD2Component>(root, ThemePalettes.Dark);
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var controller = new FrameLoopController(scene, arena, new TestLayoutRenderer(gpu), ViewportMetrics.FromLogical(640f, 480f, 1f));
        using var bridge = new InMemoryRaviaBridge();
        var syncAllowGuard = new DelegateWindowCloseGuard(static () => true);
        const int iterations = 16;
        var closeableWindows = new InMemoryRaviaWindow[iterations + 4];
        for (int i = 0; i < closeableWindows.Length; i++)
        {
            closeableWindows[i] = bridge.Windows.CreateMainWindow(new WindowCreateOptions(
                Title: "ZeroGC",
                CloseGuard: syncAllowGuard));
        }

        bridge.Wakelock.Acquire();

        // Warm up JIT, real <FocusScope>/<SemanticBox> child mounts, >256-byte SemanticBox.Value, arenas, and InMemoryWindowManager sync close path.
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Click(controller, 40f, 30f);
        Assert.Equal(101u, scene.Interaction.FocusedStableKey);
        var tickEvent = new PredictiveBackEvent(PredictiveBackPhase.Progressed, 0.5f, 60f, 100f, PredictiveBackEdge.Left);
        for (int i = 0; i < 4; i++)
        {
            root.ForceDirty();
            _ = controller.StepIfDirty();
            _ = controller.HandleKeyDown(KeyCode.Right, KeyModifiers.None);
            _ = controller.HandleKeyDown(KeyCode.Left, KeyModifiers.None);
            _ = controller.HandlePredictiveBack(in tickEvent);
            _ = bridge.Wakelock.IsActive;
            _ = bridge.Connectivity.CurrentState;
            ValueTask<bool> warmClose = closeableWindows[i].CloseAsync();
            Assert.True(warmClose.IsCompletedSuccessfully && closeableWindows[i].IsClosed);
        }

        // Steady-state 0 B GC gate across ALL Lane D2 hot paths including real <FocusScope>/<SemanticBox>
        // (with >256-byte Value), 2D nav + trapped Tab, PredictiveBack Progressed, Wakelock/Connectivity,
        // and InMemoryWindowManager + InMemoryRaviaWindow sync CloseAsync() fast path!
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < iterations; i++)
        {
            root.ForceDirty();
            _ = controller.StepIfDirty();
            _ = controller.HandleKeyDown(KeyCode.Right, KeyModifiers.None);
            _ = controller.HandleKeyDown(KeyCode.Tab, KeyModifiers.None);
            _ = controller.HandleKeyDown(KeyCode.Left, KeyModifiers.None);
            _ = controller.HandlePredictiveBack(in tickEvent);
            bool active = bridge.Wakelock.IsActive;
            ConnectivityState conn = bridge.Connectivity.CurrentState;
            ValueTask<bool> syncClose = closeableWindows[i + 4].CloseAsync();
            if (!active || conn.Access == NetworkAccess.Unknown || !syncClose.IsCompletedSuccessfully || !closeableWindows[i + 4].IsClosed)
            {
                throw new InvalidOperationException("Unexpected bridge or sync close-guard state.");
            }
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
    }

    private static AccessibilityNode FindByRole(AccessibilityTree tree, AccessibilityRole role)
    {
        for (int i = 0; i < tree.Count; i++)
        {
            if (tree.Nodes[i].Role == role)
            {
                return tree.Nodes[i];
            }
        }

        throw new InvalidOperationException($"AccessibilityRole.{role} not found in projected tree.");
    }

    private static AccessibilityNode FindByLabel(AccessibilityTree tree, string label)
    {
        for (int i = 0; i < tree.Count; i++)
        {
            if (string.Equals(tree.Nodes[i].Label, label, StringComparison.Ordinal))
            {
                return tree.Nodes[i];
            }
        }

        throw new InvalidOperationException($"AccessibilityNode with label '{label}' not found.");
    }

    private static AccessibilityNode FindHeaderCell(AccessibilityTree tree)
    {
        for (int i = 0; i < tree.Count; i++)
        {
            if (tree.Nodes[i].Role == AccessibilityRole.TableCell && tree.Nodes[i].TableCellInfo.IsHeader)
            {
                return tree.Nodes[i];
            }
        }

        throw new InvalidOperationException("Header TableCell not found.");
    }

    private static void Click(FrameLoopController controller, float x, float y)
    {
        var down = new PointerInputEvent(PointerEventKind.Down, x, y, PointerButton.Primary);
        var up = new PointerInputEvent(PointerEventKind.Up, x, y, PointerButton.Primary);
        _ = controller.HandlePointerEvent(in down);
        _ = controller.HandlePointerEvent(in up);
    }

    private static void SendKey(FrameLoopController controller, KeyCode key, KeyModifiers modifiers = KeyModifiers.None) =>
        _ = controller.HandleKeyDown(key, modifiers);

    private sealed class TestLayoutRenderer(RaviaGpuContext gpu) : IFrameRenderer
    {
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }
        public bool ComputeLayoutOnly(FrameArena arena) { gpu.ComputeLayout(arena); return true; }

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            gpu.ComputeLayout(arena);
            return new RaviaRenderStats(1, arena.NodeCount, 1, 64);
        }

        public RaviaRenderStats RedrawCached() => new(1, 1, 1, 64);
    }

    private sealed class A11yV2Component : RaviaComponent
    {
        public int LinkClicks { get; private set; }
        public int DisabledClicks { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default with { Width = Dimension.Px(600f), Height = Dimension.Px(460f), GapRow = 8f }, selfId.Value, 1);

            uint headingIdx = b.OpenBox(Style.Default with { Height = Dimension.Px(28f) }, selfId.Value, 10);
            b.SetAccessibilityRole(headingIdx, selfId.Value, 10, AccessibilityRole.Heading);
            b.SetAccessibilityState(headingIdx, selfId.Value, 10, AccessibilityStates.None, headingLevel: 2);
            b.Text(Style.Default with { FontSize = 18f }, "Section Overview"u8, selfId.Value, 11);
            b.CloseBox();

            uint linkIdx = b.OpenBox(
                Style.Default with { Width = Dimension.Px(140f), Height = Dimension.Px(28f) },
                selfId.Value,
                20,
                InteractionFlags.Clickable | InteractionFlags.Focusable,
                eventSlotId: 1);
            b.SetAccessibilityRole(linkIdx, selfId.Value, 20, AccessibilityRole.Link);
            b.SetAccessibilityLabel(linkIdx, selfId.Value, 20, "Docs Home");
            b.Text(Style.Default with { FontSize = 14f }, "https://ravia-ui.dev"u8, selfId.Value, 21);
            b.CloseBox();

            uint tableIdx = b.OpenCol(Style.Default with { Width = Dimension.Px(300f), Height = Dimension.Px(80f) }, selfId.Value, 30);
            b.SetAccessibilityRole(tableIdx, selfId.Value, 30, AccessibilityRole.Table);
            b.SetAccessibilityLabel(tableIdx, selfId.Value, 30, "Metrics Table");
            var tableInfo = new AccessibilityTableCellInfo(RowCount: 2, ColumnCount: 2);
            b.SetAccessibilityTableInfo(tableIdx, selfId.Value, 30, in tableInfo);

            uint rowIdx = b.OpenRow(Style.Default with { Height = Dimension.Px(30f) }, selfId.Value, 31);
            b.SetAccessibilityRole(rowIdx, selfId.Value, 31, AccessibilityRole.TableRow);

            uint cellIdx = b.OpenBox(Style.Default with { Width = Dimension.Px(140f), Height = Dimension.Px(30f) }, selfId.Value, 32);
            b.SetAccessibilityRole(cellIdx, selfId.Value, 32, AccessibilityRole.TableCell);
            var cellInfo = new AccessibilityTableCellInfo(RowIndex: 0, ColumnIndex: 0, IsHeader: true);
            b.SetAccessibilityTableInfo(cellIdx, selfId.Value, 32, in cellInfo);
            b.Text(Style.Default with { FontSize = 12f }, "Metric"u8, selfId.Value, 33);
            b.CloseBox();

            b.CloseRow();
            b.CloseCol();

            uint dialogIdx = b.OpenCol(Style.Default with { Width = Dimension.Px(220f), Height = Dimension.Px(60f) }, selfId.Value, 40);
            b.SetAccessibilityRole(dialogIdx, selfId.Value, 40, AccessibilityRole.Dialog);
            b.SetAccessibilityLabel(dialogIdx, selfId.Value, 40, "Confirm Export");
            b.SetAccessibilityState(dialogIdx, selfId.Value, 40, AccessibilityStates.Modal | AccessibilityStates.Expanded);
            b.Text(Style.Default with { FontSize = 12f }, "Proceed?"u8, selfId.Value, 41);
            b.CloseCol();

            uint statefulIdx = b.OpenButton(
                FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Px(140f), Height = Dimension.Px(32f) },
                selfId.Value,
                50,
                InteractionFlags.Clickable | InteractionFlags.Focusable,
                eventSlotId: 2);
            b.SetAccessibilityLabel(statefulIdx, selfId.Value, 50, "Stateful Control");
            b.SetAccessibilityState(statefulIdx, selfId.Value, 50, AccessibilityStates.Collapsed | AccessibilityStates.Selected | AccessibilityStates.Invalid);
            b.CloseButton();

            uint disabledIdx = b.OpenButton(
                FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Px(140f), Height = Dimension.Px(32f) },
                selfId.Value,
                60,
                InteractionFlags.Clickable | InteractionFlags.Focusable,
                eventSlotId: 3);
            b.SetAccessibilityLabel(disabledIdx, selfId.Value, 60, "Disabled Action");
            b.SetAccessibilityState(disabledIdx, selfId.Value, 60, AccessibilityStates.Disabled);
            b.CloseButton();

            b.CloseCol();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (e.Kind != UiEventKind.Click)
            {
                return;
            }

            if (slotId == 1)
            {
                LinkClicks++;
            }
            else if (slotId == 3)
            {
                DisabledClicks++;
            }
        }
    }

    private sealed class FocusGridAndTrapComponent : RaviaComponent
    {
        public bool ShowOverlay { get; set; }

        public void ForceDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default with { Width = Dimension.Px(600f), Height = Dimension.Px(460f), Padding = Edges.All(10f), GapRow = 10f }, selfId.Value, 1);

            // 2D directional focus scope with wrapping.
            uint gridScope = b.OpenCol(Style.Default with { GapRow = 8f }, selfId.Value, 100);
            b.SetFocusScope(gridScope, selfId.Value, 100, FocusScopeMode.Directional2D | FocusScopeMode.Wrap);

            b.OpenRow(Style.Default with { GapColumn = 10f }, selfId.Value, 110);
            EmitTile(ref b, selfId, 101);
            EmitTile(ref b, selfId, 102);
            // Disabled tile (must be skipped by directional navigation).
            uint disabledTile = EmitTile(ref b, selfId, 103);
            b.SetAccessibilityState(disabledTile, selfId.Value, 103, AccessibilityStates.Disabled);
            // Zero-size tile, DisplayNone tile, & invisible VisualEffect tile (must be skipped).
            b.OpenButton(Style.Default with { Width = Dimension.Px(0f), Height = Dimension.Px(0f) }, selfId.Value, 104, InteractionFlags.Focusable);
            b.CloseButton();
            b.OpenButton(Style.Default with { Width = Dimension.Px(80f), Height = Dimension.Px(40f), Flags = StyleFlags.DisplayNone }, selfId.Value, 106, InteractionFlags.Focusable);
            b.CloseButton();
            Style invisibleStyle = FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Px(80f), Height = Dimension.Px(40f) };
            var hiddenFx = VisualEffect.Identity with { Opacity = 0f };
            b.AttachVisualEffect(ref invisibleStyle, in hiddenFx);
            b.OpenButton(invisibleStyle, selfId.Value, 105, InteractionFlags.Clickable | InteractionFlags.Focusable, eventSlotId: 0);
            b.CloseButton();
            b.CloseRow();

            b.OpenRow(Style.Default with { GapColumn = 10f }, selfId.Value, 210);
            EmitTile(ref b, selfId, 201);
            EmitTile(ref b, selfId, 202);
            EmitTile(ref b, selfId, 203);
            b.CloseRow();

            // TextInput inside scope (arrows must NOT be stolen while focused).
            b.TextInput(
                Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(32f) },
                value: "abc",
                hasControlledValue: true,
                placeholderUtf8: default,
                isPassword: false,
                isReadOnly: false,
                componentId: selfId.Value,
                stableKey: 301,
                eventSlotId: 1);

            b.CloseCol();

            // Inline trapped FocusScope (buttons 401 and 402).
            uint trapScope = b.OpenRow(Style.Default with { GapColumn = 10f }, selfId.Value, 400);
            b.SetFocusScope(trapScope, selfId.Value, 400, FocusScopeMode.Trap);
            EmitTile(ref b, selfId, 401);
            EmitTile(ref b, selfId, 402);
            b.CloseRow();

            if (ShowOverlay)
            {
                b.OpenOverlay(
                    Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(80f) },
                    OverlayPlacement.ViewportCenter,
                    offsetPx: 0,
                    dismissOnOutsideClick: true,
                    trapFocus: true,
                    occludesPointer: true,
                    componentId: selfId.Value,
                    stableKey: 500,
                    eventSlotId: 2);
                EmitTile(ref b, selfId, 501);
                b.CloseOverlay();
            }

            b.CloseCol();
        }

        private static uint EmitTile(ref FrameBuilder b, ComponentId selfId, uint key)
        {
            uint idx = b.OpenButton(
                FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Px(80f), Height = Dimension.Px(40f) },
                selfId.Value,
                key,
                InteractionFlags.Clickable | InteractionFlags.Focusable,
                eventSlotId: 0);
            b.CloseButton();
            return idx;
        }
    }

    private sealed class PredictiveBackProbeComponent : RaviaComponent, IDisposable
    {
        private IDisposable? _reg;
        private int _counter;

        public float LastProgress { get; private set; }
        public PredictiveBackEdge LastEdge { get; private set; }
        public int ProgressEventCount { get; private set; }
        public int CancelCount { get; private set; }
        public int CommitCount { get; private set; }
        public int OverlayDismissCount { get; private set; }
        public bool ShowOverlay { get; set; }
        public bool ShowToastOverlay { get; set; }
        public bool MountPredictiveChild { get; set; }

        protected override void OnInitialized()
        {
            _reg = RaviaPredictiveBack.Register(this, new Handler(this));
        }

        public void BumpCounter()
        {
            _counter++;
            StateHasChanged();
        }

        public void ForceDirty() => StateHasChanged();

        public void UnregisterHandler()
        {
            _reg?.Dispose();
            _reg = null;
        }

        public void Dispose() => UnregisterHandler();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(600f), Padding = Edges.All(10f), GapRow = 10f }, selfId.Value, 1);
            b.Text(Style.Default with { FontSize = 14f, Height = Dimension.Px(30f) }, _counter == 0 ? "Root 0"u8 : "Root 1"u8, selfId.Value, 2);

            b.TextInput(
                Style.Default with { Width = Dimension.Px(240f), Height = Dimension.Px(36f) },
                value: string.Empty,
                hasControlledValue: false,
                placeholderUtf8: default,
                isPassword: false,
                isReadOnly: false,
                componentId: selfId.Value,
                stableKey: 60,
                eventSlotId: 2);

            if (MountPredictiveChild)
            {
                if (!b.TryGetChild(selfId, 70u, 0u, out AutoCleanupPredictiveChild? child, out ComponentId childId))
                {
                    child = new AutoCleanupPredictiveChild();
                    childId = b.MountChild(selfId, 70u, 0u, child);
                }

                b.RenderChild(child, childId, paramsChanged: false);
            }

            if (ShowToastOverlay)
            {
                b.OpenOverlay(
                    Style.Default with { Width = Dimension.Px(180f), Height = Dimension.Px(40f) },
                    OverlayPlacement.ViewportCenter,
                    offsetPx: 0,
                    dismissOnOutsideClick: false,
                    trapFocus: false,
                    occludesPointer: false,
                    componentId: selfId.Value,
                    stableKey: 55,
                    eventSlotId: 0);
                b.Text(Style.Default with { FontSize = 12f }, "Non-modal toast"u8, selfId.Value, 56);
                b.CloseOverlay();
            }

            if (ShowOverlay)
            {
                b.OpenOverlay(
                    Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(120f) },
                    OverlayPlacement.ViewportCenter,
                    offsetPx: 0,
                    dismissOnOutsideClick: true,
                    trapFocus: true,
                    occludesPointer: true,
                    componentId: selfId.Value,
                    stableKey: 50,
                    eventSlotId: 1);
                b.Text(Style.Default with { FontSize = 14f }, "Modal"u8, selfId.Value, 51);
                b.CloseOverlay();
            }

            b.CloseCol();
        }

        private sealed class AutoCleanupPredictiveChild : RaviaComponent
        {
            protected override void OnInitialized()
            {
                // Intentionally discard IDisposable to verify ComponentHost.ReleaseForComponent auto-cleanup on unmount!
                _ = RaviaPredictiveBack.Register(this, new PassiveChildHandler());
            }

            public override void Render(scoped ref FrameBuilder b)
            {
                ComponentId selfId = b.OwnerId;
                b.OpenBox(Style.Default with { Height = Dimension.Px(20f) }, selfId.Value, 1);
                b.CloseBox();
            }

            private sealed class PassiveChildHandler : IPredictiveBackHandler
            {
                public bool CanHandlePredictiveBack => true;
                public void OnPredictiveBackStarted(in PredictiveBackEvent e) { }
                public void OnPredictiveBackProgressed(in PredictiveBackEvent e) { }
                public void OnPredictiveBackCancelled() { }
                public bool OnPredictiveBackCommitted() => true;
            }
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.Close)
            {
                ShowOverlay = false;
                OverlayDismissCount++;
                StateHasChanged();
            }
        }

        private sealed class Handler(PredictiveBackProbeComponent owner) : IPredictiveBackHandler
        {
            public bool CanHandlePredictiveBack => true;

            public void OnPredictiveBackStarted(in PredictiveBackEvent e)
            {
                owner.LastProgress = e.Progress;
                owner.LastEdge = e.Edge;
            }

            public void OnPredictiveBackProgressed(in PredictiveBackEvent e)
            {
                owner.ProgressEventCount++;
                owner.LastProgress = e.Progress;
                owner.LastEdge = e.Edge;
            }

            public void OnPredictiveBackCancelled() => owner.CancelCount++;

            public bool OnPredictiveBackCommitted()
            {
                owner.CommitCount++;
                return true;
            }
        }
    }

    private sealed class RealComponentFocusAndHeadingProbe : RaviaComponent
    {
        private static readonly string[] s_headingLabels =
        [
            "Heading L1",
            "Heading L2",
            "Heading L3",
            "Heading L4",
            "Heading L5",
            "Heading L6",
        ];

        private static readonly RenderFragmentDelegate s_renderHeadingText = static (object owner, ref FrameBuilder b, ComponentId ownerId, uint scopeKey) =>
        {
            _ = owner;
            b.Text(Style.Default with { FontSize = 14f, Width = Dimension.Px(160f), Height = Dimension.Px(20f) }, "Heading Text"u8, ownerId.Value, 800u + scopeKey);
        };

        private static readonly RenderFragmentDelegate s_renderGrid = static (object owner, ref FrameBuilder b, ComponentId ownerId, uint scopeKey) =>
        {
            _ = scopeKey;
            ((RealComponentFocusAndHeadingProbe)owner).RenderTieBreakGrid(ref b, ownerId);
        };

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default with { Width = Dimension.Px(600f), Height = Dimension.Px(500f), Padding = Edges.All(10f), GapRow = 8f }, selfId.Value, 1);

            if (!b.TryGetChild(selfId, 10u, 0u, out FocusScope? scope, out ComponentId scopeId))
            {
                scope = new FocusScope();
                scopeId = b.MountChild(selfId, 10u, 0u, scope);
            }

            scope.Directional2D = true;
            scope.Wrap = false;
            scope.ChildContent = new RenderFragment(this, selfId, s_renderGrid);
            b.RenderChild(scope, scopeId, paramsChanged: true);

            for (byte level = 1; level <= 6; level++)
            {
                uint key = (uint)(20 + level);
                if (!b.TryGetChild(selfId, key, 0u, out SemanticBox? heading, out ComponentId headingId))
                {
                    heading = new SemanticBox();
                    headingId = b.MountChild(selfId, key, 0u, heading);
                }

                heading.Role = AccessibilityRole.Heading;
                heading.HeadingLevel = level;
                heading.AriaLabel = s_headingLabels[level - 1];
                heading.ChildContent = new RenderFragment(this, selfId, s_renderHeadingText, scopeKey: level);
                b.RenderChild(heading, headingId, paramsChanged: true);
            }

            b.CloseCol();
        }

        private void RenderTieBreakGrid(ref FrameBuilder b, ComponentId ownerId)
        {
            uint cid = ownerId.Value;
            b.OpenCol(Style.Default with { Width = Dimension.Px(300f), Height = Dimension.Px(120f), GapRow = 20f }, cid, 700);
            b.OpenRow(Style.Default with { Padding = new Edges(0f, 0f, 0f, 100f) }, cid, 710);
            b.OpenButton(FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Px(80f), Height = Dimension.Px(40f) }, cid, 701, InteractionFlags.Clickable | InteractionFlags.Focusable);
            b.CloseButton();
            b.CloseRow();
            b.OpenRow(Style.Default with { GapColumn = 120f }, cid, 720);
            b.OpenButton(FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Px(80f), Height = Dimension.Px(40f) }, cid, 702, InteractionFlags.Clickable | InteractionFlags.Focusable);
            b.CloseButton();
            b.OpenButton(FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Px(80f), Height = Dimension.Px(40f) }, cid, 703, InteractionFlags.Clickable | InteractionFlags.Focusable);
            b.CloseButton();
            b.CloseRow();
            b.CloseCol();
        }
    }

    private sealed class ZeroGcLaneD2Component : RaviaComponent, IDisposable
    {
        private static readonly string s_longSemanticValue = new('V', 400);
        private static readonly RenderFragmentDelegate s_renderButtons = static (object owner, ref FrameBuilder b, ComponentId ownerId, uint scopeKey) =>
        {
            _ = scopeKey;
            ((ZeroGcLaneD2Component)owner).RenderScopeButtons(ref b, ownerId);
        };

        private readonly AccessibilityTableCellInfo _tableInfo = new(RowCount: 1, ColumnCount: 2);
        private readonly AccessibilityTableCellInfo _cellInfo = new(RowIndex: 0, ColumnIndex: 0, IsHeader: true);
        private IDisposable? _reg;

        protected override void OnInitialized()
        {
            _reg = RaviaPredictiveBack.Register(this, new ZeroGcPredictiveHandler());
        }

        public void ForceDirty() => StateHasChanged();

        public void Dispose()
        {
            _reg?.Dispose();
            _reg = null;
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default with { Width = Dimension.Px(600f), Height = Dimension.Px(400f), Padding = Edges.All(8f), GapRow = 8f }, selfId.Value, 1);

            if (!b.TryGetChild(selfId, 2u, 0u, out FocusScope? scope, out ComponentId scopeId))
            {
                scope = new FocusScope();
                scopeId = b.MountChild(selfId, 2u, 0u, scope);
            }

            scope.Directional2D = true;
            scope.Trap = true;
            scope.Wrap = true;
            scope.ChildContent = new RenderFragment(this, selfId, s_renderButtons);
            b.RenderChild(scope, scopeId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 3u, 0u, out SemanticBox? heading, out ComponentId headingId))
            {
                heading = new SemanticBox();
                headingId = b.MountChild(selfId, 3u, 0u, heading);
            }

            heading.Role = AccessibilityRole.Heading;
            heading.HeadingLevel = 1;
            heading.States = AccessibilityStates.Expanded;
            heading.AriaLabel = "ZeroGC Heading";
            heading.Value = s_longSemanticValue; // >256 UTF-8 bytes must still allocate 0 B GC!
            b.RenderChild(heading, headingId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 4u, 0u, out SemanticBox? tableBox, out ComponentId tableBoxId))
            {
                tableBox = new SemanticBox();
                tableBoxId = b.MountChild(selfId, 4u, 0u, tableBox);
            }

            tableBox.Role = AccessibilityRole.Table;
            tableBox.HasTableCellInfo = true;
            tableBox.TableCellInfo = _tableInfo;
            b.RenderChild(tableBox, tableBoxId, paramsChanged: true);

            uint cellIdx = b.OpenBox(Style.Default with { Height = Dimension.Px(24f) }, selfId.Value, 211);
            b.SetAccessibilityRole(cellIdx, selfId.Value, 211, AccessibilityRole.TableCell);
            b.SetAccessibilityTableInfo(cellIdx, selfId.Value, 211, in _cellInfo);
            b.CloseBox();

            b.CloseCol();
        }

        private void RenderScopeButtons(ref FrameBuilder b, ComponentId ownerId)
        {
            uint cid = ownerId.Value;
            b.OpenRow(Style.Default with { GapColumn = 8f }, cid, 10);
            b.OpenButton(FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Px(80f), Height = Dimension.Px(40f) }, cid, 101, InteractionFlags.Clickable | InteractionFlags.Focusable);
            b.CloseButton();
            b.OpenButton(FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Px(80f), Height = Dimension.Px(40f) }, cid, 102, InteractionFlags.Clickable | InteractionFlags.Focusable);
            b.CloseButton();
            b.CloseRow();
        }

        private sealed class ZeroGcPredictiveHandler : IPredictiveBackHandler
        {
            private float _lastProgress;
            public bool CanHandlePredictiveBack => true;
            public void OnPredictiveBackStarted(in PredictiveBackEvent e) => _lastProgress = e.Progress;
            public void OnPredictiveBackProgressed(in PredictiveBackEvent e) => _lastProgress = e.Progress;
            public void OnPredictiveBackCancelled() => _lastProgress = 0f;
            public bool OnPredictiveBackCommitted() => _lastProgress >= 0f;
        }
    }
}
