using Xunit;
using static Ravia.Tests.LaneCM16CompositePartsTestsSupport;

namespace Ravia.Controls.Tests;

/// <summary>
/// Lane C Wave 9D (<c>C9c</c> — <c>M16e.2</c> Composite Parts) blocking Must-Fail verification suite
/// (<c>C9c-MF3</c>–<c>C9c-MF5</c> and <c>L7/L9</c>) covering <see cref="NumericField"/> per-part
/// states/IME/safety, <see cref="DataGrid"/> once-per-frame resolution/selection/virtualization,
/// <see cref="TreeView{TItem}"/> LTR/RTL depth indentation &amp; pre-resolved idle parts, and part safety invariants.
/// </summary>
public sealed class LaneCM16CompositePartsTests
{
    private const uint TreeScrollKey = 0x5452_5356u;
    private const uint TreeRowKeySalt = 0x5452_5257u;
    private const uint TreeToggleKeySalt = 0x5452_5447u;

    [Fact]
    public void C9c_MF5_TreeViewPartsIndentationContrastPreResolvedAndSafety_T5()
    {
        StyleOverride rowBase = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
            .WithPadding(Edges.Symmetric(6f, 10f))
            .WithBorderRadius(Corners.All(8f));
        StyleOverride toggleBase = StyleOverride.Empty
            .WithBorderRadius(Corners.All(6f))
            .WithTextColor(ColorToken.FromTheme(ThemeColorId.Accent));
        StyleOverride labelBase = StyleOverride.Empty
            .WithFontSize(15f)
            .WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary));
        StyleOverride rowHoverRule = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.BadgeBackground));

        StyleRuleEntry[] baseOnlyRules =
        [
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.TreeView, RaviaControlStyleTargets.TreeViewRow), in rowBase),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.TreeView, RaviaControlStyleTargets.TreeViewToggle), in toggleBase),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.TreeView, RaviaControlStyleTargets.TreeViewLabel), in labelBase),
        ];
        var baseOnlyInner = ImmutableStyleProvider.Create(DesignSystemId.FromName("TreeBase"), "TreeBase", rules: baseOnlyRules);
        var counting = new CountingStyleProvider(baseOnlyInner);

        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.AttachStyleProvider(counting);
        var scene = new TreePartsScene();
        ComponentId rootId = host.MountRoot(scene);

        // 1. Pre-resolved idle parts: with 8 visible rows (1 selected, 0 hovered), idle rows reuse baseRowResolved/baseToggleResolved/baseLabelResolved!
        InteractionSnapshot empty = default;
        RenderHostFrame(arena, host, rootId, 480f, 380f, in empty, InputModality.Pointer);
        counting.ResetCounts();
        RenderHostFrame(arena, host, rootId, 480f, 380f, in empty, InputModality.Pointer);

        // 1 pre-resolve + 1 selected row = 2 row calls (NOT 8!), 1 toggle call (NOT N!), 1 label call (NOT 8!).
        Assert.True(counting.GetPartCalls(RaviaControlStyleTargets.TreeViewRow) <= 2, $"Expected <= 2 row lookups, got {counting.GetPartCalls(RaviaControlStyleTargets.TreeViewRow)}.");
        Assert.Equal(1, counting.GetPartCalls(RaviaControlStyleTargets.TreeViewToggle));
        Assert.Equal(1, counting.GetPartCalls(RaviaControlStyleTargets.TreeViewLabel));

        // 2. LTR depth indentation preserved post-resolve: depth=0 has Padding.Left=10, depth=1 has 10 + 20 = 30!
        uint rootRowKey = TreeRowKeySalt ^ 1u; // depth 0 ("RootA", selected)
        uint childRowKey = TreeRowKeySalt ^ 2u; // depth 1 ("ChildA1", unselected)
        int rootRowIdx = FindNodeIndex(arena, scene.TreeId.Value, rootRowKey);
        int childRowIdx = FindNodeIndex(arena, scene.TreeId.Value, childRowKey);
        Assert.Equal(10f, arena.ActiveNodes[rootRowIdx].Style.Padding.Left);
        Assert.Equal(30f, arena.ActiveNodes[childRowIdx].Style.Padding.Left);

        // Toggle chevron inherits explicit @part toggle text-color (Accent) & label receives 15pt @part label!
        uint rootToggleKey = TreeToggleKeySalt ^ 1u;
        int rootToggleIdx = FindNodeIndex(arena, scene.TreeId.Value, rootToggleKey);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), arena.ActiveNodes[(int)arena.ActiveNodes[rootToggleIdx].FirstChildIndex].Style.TextColor);
        uint childLabelIdx = arena.ActiveNodes[(int)arena.ActiveNodes[childRowIdx].FirstChildIndex].NextSiblingIndex;
        Assert.Equal(15f, arena.ActiveNodes[(int)childLabelIdx].Style.FontSize);

        // 3. Hovering a SELECTED row under base-only @part row fill MUST preserve ThemeColorId.AccentMuted!
        var hoverSelected = new InteractionSnapshot(hoveredComponentId: scene.TreeId.Value, hoveredStableKey: rootRowKey);
        RenderHostFrame(arena, host, rootId, 480f, 380f, in hoverSelected, InputModality.Pointer);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.AccentMuted), arena.ActiveNodes[FindNodeIndex(arena, scene.TreeId.Value, rootRowKey)].Style.Background);

        // When an explicit hover: rule IS present, hovering the selected row applies the explicit hover: background!
        var withHover = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("TreeHover"),
            "TreeHover",
            rules: [.. baseOnlyRules, new StyleRuleEntry(new StyleRuleLookupKey(RaviaControlStyleTargets.TreeView, RaviaControlStyleTargets.TreeViewRow, State: StyleConditionBucket.Hover), in rowHoverRule)]);
        host.AttachStyleProvider(withHover);
        RenderHostFrame(arena, host, rootId, 480f, 380f, in hoverSelected, InputModality.Pointer);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.BadgeBackground), arena.ActiveNodes[FindNodeIndex(arena, scene.TreeId.Value, rootRowKey)].Style.Background);

        // Null provider preserves alpha.5 SurfaceHover on hovered unselected row & SurfaceElevated on hovered toggle!
        host.AttachStyleProvider(null);
        var hoverChild = new InteractionSnapshot(hoveredComponentId: scene.TreeId.Value, hoveredStableKey: childRowKey);
        RenderHostFrame(arena, host, rootId, 480f, 380f, in hoverChild, InputModality.Pointer);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.SurfaceHover), arena.ActiveNodes[FindNodeIndex(arena, scene.TreeId.Value, childRowKey)].Style.Background);
        var hoverToggle = new InteractionSnapshot(hoveredComponentId: scene.TreeId.Value, hoveredStableKey: rootToggleKey);
        RenderHostFrame(arena, host, rootId, 480f, 380f, in hoverToggle, InputModality.Pointer);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.SurfaceElevated), arena.ActiveNodes[FindNodeIndex(arena, scene.TreeId.Value, rootToggleKey)].Style.Background);

        // 4. RTL depth indentation adds IndentPx onto Padding.Right!
        host.AttachStyleProvider(baseOnlyInner);
        scene.IsRtl = true;
        scene.MarkDirty();
        RenderHostFrame(arena, host, rootId, 480f, 380f, in empty, InputModality.Pointer);
        Assert.Equal(30f, arena.ActiveNodes[FindNodeIndex(arena, scene.TreeId.Value, childRowKey)].Style.Padding.Right);
        Assert.Equal(10f, arena.ActiveNodes[FindNodeIndex(arena, scene.TreeId.Value, childRowKey)].Style.Padding.Left);

        // 5. Focus ring (1f FocusRing), Touch 44pt row & toggle minima, GapRow == 0f, and Unstyled TextPrimary legibility!
        var focusRootRow = new InteractionSnapshot(focusedComponentId: scene.TreeId.Value, focusedStableKey: rootRowKey, isKeyboardFocus: true);
        RenderHostFrame(arena, host, rootId, 480f, 380f, in focusRootRow, InputModality.Touch);
        int touchRowIdx = FindNodeIndex(arena, scene.TreeId.Value, rootRowKey);
        int touchToggleIdx = FindNodeIndex(arena, scene.TreeId.Value, rootToggleKey);
        Assert.Equal(1f, arena.ActiveNodes[touchRowIdx].Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), arena.ActiveNodes[touchRowIdx].Style.BorderColor);
        Assert.True(arena.ActiveNodes[touchRowIdx].Style.MinHeight.Value >= 44f);
        Assert.True(arena.ActiveNodes[touchToggleIdx].Style.Width.Value >= 44f);
        Assert.True(arena.ActiveNodes[touchToggleIdx].Style.Height.Value >= 44f);
        int scrollIdx = FindNodeIndex(arena, scene.TreeId.Value, TreeScrollKey);
        Assert.Equal(0f, arena.ActiveNodes[(int)arena.ActiveNodes[scrollIdx].FirstChildIndex].Style.GapRow);

        scene.UnstyledTree = true;
        scene.MarkDirty();
        RenderHostFrame(arena, host, rootId, 480f, 380f, in empty, InputModality.Pointer);
        int unSelectedRowIdx = FindNodeIndex(arena, scene.TreeId.Value, rootRowKey);
        uint unSelectedLabelIdx = arena.ActiveNodes[(int)arena.ActiveNodes[unSelectedRowIdx].FirstChildIndex].NextSiblingIndex;
        Assert.Equal(ColorToken.Transparent, arena.ActiveNodes[unSelectedRowIdx].Style.Background);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.TextPrimary), arena.ActiveNodes[(int)unSelectedLabelIdx].Style.TextColor);

        // 6. Custom ItemTemplate bypasses @part label while keeping @part row styled.
        scene.UnstyledTree = false;
        scene.UseCustomTemplate = true;
        scene.MarkDirty();
        RenderHostFrame(arena, host, rootId, 480f, 380f, in empty, InputModality.Pointer);
        int tplRowIdx = FindNodeIndex(arena, scene.TreeId.Value, childRowKey);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Surface), arena.ActiveNodes[tplRowIdx].Style.Background);
        uint tplContentIdx = arena.ActiveNodes[(int)arena.ActiveNodes[tplRowIdx].FirstChildIndex].NextSiblingIndex;
        Assert.Equal(11f, arena.ActiveNodes[(int)tplContentIdx].Style.FontSize); // Template's 11pt NOT overwritten by @part label 15pt!
    }

    private sealed class TreePartsScene : RaviaComponent
    {
        private static readonly string[] s_roots = ["RootA", "RootB"];
        private static readonly string[] s_childrenA = ["ChildA1", "ChildA2", "ChildA3"];
        private static readonly string[] s_childrenB = ["ChildB1", "ChildB2", "ChildB3"];
        private static readonly string[] s_expanded = ["RootA", "RootB"];
        private static readonly Func<string, string> s_id = static s => s;
        private static readonly Func<string, IReadOnlyList<string>?> s_children = static s =>
            s == "RootA" ? s_childrenA : s == "RootB" ? s_childrenB : null;
        private static readonly RenderFragmentDelegate<TreeNodeContext<string>> s_tpl =
            static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _, in TreeNodeContext<string> ctx) =>
            {
                _ = fb.Text(Style.Default with { FontSize = 11f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) }, $"{ctx.Item}");
            };

        public bool IsRtl { get; set; }
        public bool UnstyledTree { get; set; }
        public bool UseCustomTemplate { get; set; }
        public ComponentId TreeId { get; private set; }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            using (IsRtl ? b.PushDirection(TextDirection.Rtl) : default)
            {
                _ = b.OpenCol(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(360f) });
                if (!b.TryGetChild(b.OwnerId, 1u, 1u, out TreeView<string>? tree, out ComponentId tId))
                {
                    tree = new TreeView<string>();
                    tId = b.MountChild(b.OwnerId, 1u, 1u, tree);
                }

                tree.Items = s_roots;
                tree.KeySelector = s_id;
                tree.ItemTextSelector = s_id;
                tree.ChildrenSelector = s_children;
                tree.ExpandedKeys = s_expanded;
                tree.SelectedItem = "RootA";
                tree.Unstyled = UnstyledTree;
                tree.ItemTemplate = UseCustomTemplate
                    ? new RenderFragment<TreeNodeContext<string>>(this, b.OwnerId, s_tpl, 1u)
                    : default;
                tree.Style = StyleOverride.Empty.WithHeight(Dimension.Px(340f));
                TreeId = tId;
                b.RenderChild(tree, tId, paramsChanged: true);
                b.CloseCol();
            }
        }
    }

    [Fact]
    public void L7_L9_SliderThumbAndDataGridTreeViewPartSafetyInvariants()
    {
        GradientSpec opaqueGrad = GradientSpec.Linear(
            90f,
            ColorToken.FromHexRgba(0xFF0000FFu),
            ColorToken.FromHexRgba(0x00FF00FFu));

        ImmutableStyleProvider provider = ImmutableStyleProvider.Create(
            DesignSystemId.Default,
            "Default",
            1u,
            rules:
            [
                // L9: Slider thumb tries to set min/max/margin -> must be neutralized!
                new StyleRuleEntry(
                    new StyleRuleLookupKey(RaviaControlStyleTargets.Slider, RaviaControlStyleTargets.SliderThumb),
                    StyleOverride.Empty
                        .WithWidth(Dimension.Px(20f))
                        .WithHeight(Dimension.Px(20f))
                        .WithMinWidth(Dimension.Px(80f))
                        .WithMaxWidth(Dimension.Px(10f))
                        .WithMargin(Edges.All(12f))),
                // L9: DataGrid row sets uniform border + per-side left/bottom borders -> left/right neutralized, bottom preserved!
                new StyleRuleEntry(
                    new StyleRuleLookupKey(RaviaControlStyleTargets.DataGrid, RaviaControlStyleTargets.DataGridRow),
                    StyleOverride.Empty.WithBorderWidth(4f).WithBorderLeft(3f).WithBorderBottom(2f)),
                // L7: DataGrid header/cell & TreeView row set opaque gradient -> cleared on selected/highlighted nodes!
                new StyleRuleEntry(
                    new StyleRuleLookupKey(RaviaControlStyleTargets.DataGrid, RaviaControlStyleTargets.DataGridHeader),
                    StyleOverride.Empty.WithGradient(in opaqueGrad)),
                new StyleRuleEntry(
                    new StyleRuleLookupKey(RaviaControlStyleTargets.DataGrid, RaviaControlStyleTargets.DataGridCell),
                    StyleOverride.Empty.WithGradient(in opaqueGrad)),
                new StyleRuleEntry(
                    new StyleRuleLookupKey(RaviaControlStyleTargets.TreeView, RaviaControlStyleTargets.TreeViewRow),
                    StyleOverride.Empty.WithGradient(in opaqueGrad)),
            ]);

        // 1. Slider thumb min/max/margin neutralized.
        using (var arena = new FrameArena())
        {
            var host = new ComponentHost();
            host.AttachStyleProvider(provider);
            var slider = new Slider { Min = 0.0, Max = 100.0, Value = 50.0 };
            ComponentId rid = host.MountRoot(slider);
            InteractionSnapshot snap = default;
            RenderHostFrame(arena, host, rid, 300f, 80f, in snap, InputModality.Pointer);

            bool foundThumb = false;
            ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
            for (int i = 0; i < nodes.Length; i++)
            {
                if (nodes[i].Style.Position == PositionMode.Absolute &&
                    nodes[i].Style.Width.Unit == DimensionUnit.Pixels &&
                    nodes[i].Style.Width.Value == 20f)
                {
                    foundThumb = true;
                    Assert.Equal(DimensionUnit.Auto, nodes[i].Style.MinWidth.Unit);
                    Assert.Equal(DimensionUnit.Auto, nodes[i].Style.MaxWidth.Unit);
                    Assert.Equal(Edges.Zero, nodes[i].Style.Margin);
                }
            }

            Assert.True(foundThumb);
        }

        // 2. DataGrid row clears horizontal borders (preserving bottom border) & selected cell / highlighted header clear part gradient.
        using (var arena = new FrameArena())
        {
            var host = new ComponentHost();
            host.AttachStyleProvider(provider);
            var scene = new DataGridPartsScene();
            ComponentId rid = host.MountRoot(scene);
            InteractionSnapshot snap = default;
            RenderHostFrame(arena, host, rid, 640f, 420f, in snap, InputModality.Pointer);

            int rowIdx = FindNodeIndex(arena, scene.GridId.Value, RaviaKeys.Combine(GridBodyRowSalt, 1u));
            Assert.Equal(0f, arena.ActiveNodes[rowIdx].Style.BorderWidth);
            arena.ResolveNodeDirectionAndBorders((uint)rowIdx, out _, out _, out float top, out float right, out float bottom, out float left);
            Assert.Equal(4f, top);
            Assert.Equal(0f, left);
            Assert.Equal(0f, right);
            Assert.Equal(2f, bottom);

            // L17: Uniform-only `@part row { @apply border-2; }` converts to top/bottom borders while keeping left/right 0.
            var uniformRowBorderProvider = ImmutableStyleProvider.Create(
                DesignSystemId.FromName("UniformRowBorder"),
                "UniformRowBorder",
                1u,
                rules:
                [
                    new StyleRuleEntry(
                        new StyleRuleLookupKey(RaviaControlStyleTargets.DataGrid, RaviaControlStyleTargets.DataGridRow),
                        StyleOverride.Empty.WithBorderWidth(2f)),
                ]);
            host.AttachStyleProvider(uniformRowBorderProvider);
            RenderHostFrame(arena, host, rid, 640f, 420f, in snap, InputModality.Pointer);
            int uniRowIdx = FindNodeIndex(arena, scene.GridId.Value, RaviaKeys.Combine(GridBodyRowSalt, 1u));
            Assert.Equal(0f, arena.ActiveNodes[uniRowIdx].Style.BorderWidth);
            arena.ResolveNodeDirectionAndBorders((uint)uniRowIdx, out _, out _, out float uniTop, out float uniRight, out float uniBottom, out float uniLeft);
            Assert.Equal(2f, uniTop);
            Assert.Equal(2f, uniBottom);
            Assert.Equal(0f, uniLeft);
            Assert.Equal(0f, uniRight);

            // Restore original provider for header/cell gradient assertions.
            host.AttachStyleProvider(provider);
            RenderHostFrame(arena, host, rid, 640f, 420f, in snap, InputModality.Pointer);

            // Highlighted col 0 header (intersects Selection (0,0)) clears gradient; non-highlighted col 1 header keeps it.
            int col0HdrIdx = FindNodeIndex(arena, scene.GridId.Value, RaviaKeys.Combine(GridHeaderCellSalt, 1u));
            int col1HdrIdx = FindNodeIndex(arena, scene.GridId.Value, RaviaKeys.Combine(GridHeaderCellSalt, 2u));
            Assert.Equal(ColorToken.FromTheme(ThemeColorId.AccentMuted), arena.ActiveNodes[col0HdrIdx].Style.Background);
            Assert.False(arena.TryGetGradient((uint)col0HdrIdx, out _));
            Assert.True(arena.TryGetGradient((uint)col1HdrIdx, out _));

            // Selected cell (0,0) clears gradient; unselected cell (0,1) keeps it.
            int selCellIdx = FindNodeIndex(arena, scene.GridId.Value, RaviaKeys.Combine(GridBodyCellSalt, 1u));
            int unselCellIdx = FindNodeIndex(arena, scene.GridId.Value, RaviaKeys.Combine(GridBodyCellSalt, 2u));
            Assert.Equal(ColorToken.FromTheme(ThemeColorId.Selection), arena.ActiveNodes[selCellIdx].Style.Background);
            Assert.False(arena.TryGetGradient((uint)selCellIdx, out _));
            Assert.True(arena.TryGetGradient((uint)unselCellIdx, out _));
        }

        // 3. TreeView selected row clears part gradient while unselected row keeps it.
        using (var arena = new FrameArena())
        {
            var host = new ComponentHost();
            host.AttachStyleProvider(provider);
            var scene = new TreePartsScene();
            ComponentId rid = host.MountRoot(scene);
            InteractionSnapshot snap = default;
            RenderHostFrame(arena, host, rid, 480f, 380f, in snap, InputModality.Pointer);

            int selectedRowIdx = FindNodeIndex(arena, scene.TreeId.Value, TreeRowKeySalt ^ 1u);
            int unselectedRowIdx = FindNodeIndex(arena, scene.TreeId.Value, TreeRowKeySalt ^ 2u);
            Assert.Equal(ColorToken.FromTheme(ThemeColorId.AccentMuted), arena.ActiveNodes[selectedRowIdx].Style.Background);
            Assert.False(arena.TryGetGradient((uint)selectedRowIdx, out _));
            Assert.True(arena.TryGetGradient((uint)unselectedRowIdx, out _));
        }
    }
}
