using Ravia.Bridge;
using Ravia.Gpu;
using Xunit;
using static Ravia.Tests.LaneDW2AccessibilityV2AndPredictiveBackTestsSupport;

namespace Ravia.Host.MacOS.Tests;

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
}
