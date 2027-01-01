using Ravia.Gpu;
using Xunit;
using static Ravia.Tests.M4b2bEngineHooksTestsSupport;

namespace Ravia.Host.MacOS.Tests;

public sealed class M4b2bEngineHooksTests
{
    private sealed class SemanticA11yProbe : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(400f), Direction = FlexDirection.Column };
            _ = b.OpenBox(in root);

            Style sw = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(32f) };
            uint swIdx = b.OpenBox(in sw, selfId.Value, 1u, InteractionFlags.Clickable | InteractionFlags.Focusable);
            b.SetAccessibilityRole(swIdx, selfId.Value, 1u, AccessibilityRole.Switch);
            b.SetAccessibilityValue(swIdx, selfId.Value, 1u, "On"u8);
            _ = b.Text(Style.Default, "Notifications"u8);
            b.CloseBox();

            Style tabList = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(36f), Direction = FlexDirection.Row };
            uint tlIdx = b.OpenBox(in tabList, selfId.Value, 2u);
            b.SetAccessibilityRole(tlIdx, selfId.Value, 2u, AccessibilityRole.TabList);
            b.SetAccessibilityLabel(tlIdx, selfId.Value, 2u, "Tier");

            Style tab = Style.Default with { Width = Dimension.Px(90f), Height = Dimension.Px(32f) };
            uint t0 = b.OpenBox(in tab, selfId.Value, 3u, InteractionFlags.Clickable | InteractionFlags.Focusable);
            b.SetAccessibilityRole(t0, selfId.Value, 3u, AccessibilityRole.Tab);
            b.SetAccessibilityValue(t0, selfId.Value, 3u, "Selected"u8);
            _ = b.Text(Style.Default, "Pro"u8);
            b.CloseBox();
            b.CloseBox();

            Style spin = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(36f), Direction = FlexDirection.Row };
            uint spinIdx = b.OpenBox(in spin, selfId.Value, 4u);
            b.SetAccessibilityRole(spinIdx, selfId.Value, 4u, AccessibilityRole.SpinButton);
            b.SetAccessibilityLabel(spinIdx, selfId.Value, 4u, "Seats");
            b.SetAccessibilityValue(spinIdx, selfId.Value, 4u, "5"u8);
            uint decIdx = b.OpenBox(Style.Default with { Width = Dimension.Px(32f), Height = Dimension.Px(32f), Flags = StyleFlags.RoleButton }, selfId.Value, 5u, InteractionFlags.Clickable);
            b.SetAccessibilityLabel(decIdx, selfId.Value, 5u, "Decrease");
            b.CloseBox();
            b.CloseBox();

            Style status = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(20f) };
            uint stIdx = b.OpenBox(in status, selfId.Value, 6u);
            b.SetAccessibilityRole(stIdx, selfId.Value, 6u, AccessibilityRole.Status);
            _ = b.Text(Style.Default, "Field required"u8);
            b.CloseBox();

            b.CloseBox();
        }
    }

    [Fact]
    public void SemanticAccessibility_RolesValuesContainerDescent_AndMacOsRoleMap()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new SemanticA11yProbe();
        var scene = new ComponentScene<SemanticA11yProbe>(root);
        var renderer = new LayoutMockRenderer(ctx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(400f, 400f, 1f));
        _ = controller.StepIfDirty();

        AccessibilityTree tree = AccessibilityTreeBuilder.Build(arena, scene.Host, scene.Interaction);
        AccessibilityNode[] nodes = tree.Nodes.ToArray();

        AccessibilityNode swNode = Assert.Single(nodes, n => n.Role == AccessibilityRole.Switch);
        Assert.Equal("Notifications", swNode.Label);
        Assert.Equal("On", swNode.Value);

        AccessibilityNode tabListNode = Assert.Single(nodes, n => n.Role == AccessibilityRole.TabList);
        Assert.Equal("Tier", tabListNode.Label);
        AccessibilityNode tabNode = Assert.Single(nodes, n => n.Role == AccessibilityRole.Tab);
        Assert.Equal("Pro", tabNode.Label);
        Assert.Equal("Selected", tabNode.Value);

        AccessibilityNode spinNode = Assert.Single(nodes, n => n.Role == AccessibilityRole.SpinButton);
        Assert.Equal("Seats", spinNode.Label);
        Assert.Equal("5", spinNode.Value);
        Assert.Contains(nodes, n => n.Role == AccessibilityRole.Button && n.Label == "Decrease");

        AccessibilityNode statusNode = Assert.Single(nodes, n => n.Role == AccessibilityRole.Status);
        Assert.Equal("Field required", statusNode.Label);

        Assert.Equal("AXCheckBox", MacOsAccessibilityRoleMap.MapAxRole(AccessibilityRole.CheckBox));
        Assert.Equal("AXCheckBox", MacOsAccessibilityRoleMap.MapAxRole(AccessibilityRole.Switch));
        Assert.Equal("AXSwitch", MacOsAccessibilityRoleMap.MapAxSubrole(AccessibilityRole.Switch));
        Assert.Equal("AXSlider", MacOsAccessibilityRoleMap.MapAxRole(AccessibilityRole.Slider));
        Assert.Equal("AXProgressIndicator", MacOsAccessibilityRoleMap.MapAxRole(AccessibilityRole.ProgressBar));
        Assert.Equal("AXPopUpButton", MacOsAccessibilityRoleMap.MapAxRole(AccessibilityRole.ComboBox));
        Assert.Equal("AXTabGroup", MacOsAccessibilityRoleMap.MapAxRole(AccessibilityRole.TabList));
        Assert.Equal("AXRadioButton", MacOsAccessibilityRoleMap.MapAxRole(AccessibilityRole.Tab));
        Assert.Equal("AXIncrementor", MacOsAccessibilityRoleMap.MapAxRole(AccessibilityRole.SpinButton));
        Assert.Equal("AXStaticText", MacOsAccessibilityRoleMap.MapAxRole(AccessibilityRole.Status));
        Assert.True(MacOsAccessibilityRoleMap.UsesTitleAttribute(AccessibilityRole.Switch));
        Assert.True(MacOsAccessibilityRoleMap.SuppressesLabelAttribute(AccessibilityRole.Status, value: null));
        Assert.False(MacOsAccessibilityRoleMap.SuppressesLabelAttribute(AccessibilityRole.Status, value: "Loading"));
    }
}
