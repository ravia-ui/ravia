using Ravia.Controls;
using Ravia.Gpu;
using Xunit;
using static Ravia.Tests.LaneCM16CompositePartsTestsSupport;

namespace Ravia.Rendering.Tests;

/// <summary>
/// Lane C Wave 9D (<c>C9c</c> — <c>M16e.2</c> Composite Parts) blocking Must-Fail verification suite
/// (<c>C9c-MF3</c>–<c>C9c-MF5</c> and <c>L7/L9</c>) covering <see cref="NumericField"/> per-part
/// states/IME/safety, <see cref="DataGrid"/> once-per-frame resolution/selection/virtualization,
/// <see cref="TreeView{TItem}"/> LTR/RTL depth indentation &amp; pre-resolved idle parts, and part safety invariants.
/// </summary>
public sealed class LaneCM16CompositePartsTests
{
    private const uint GridRootKey = 0x4447_5254u;
    private const uint GridHeaderRowKey = 0x4447_4852u;
    private const uint GridColHeaderBarKey = 0x4447_4348u;
    private const uint GridRowHeaderBarKey = 0x4447_5248u;
    private const uint GridBodyScrollKey = 0x4447_5343u;
    private const uint GridCornerKey = 0x4447_434Eu;

    [Fact]
    public void C9c_MF4_DataGridPartsOncePerFrameSelectionVirtualizationAndSafety_T5()
    {
        StyleOverride glassHeader = StyleOverride.Empty
            .WithBackground(ColorToken.FromHexRgba(0xFFFFFF20u))
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.Accent))
            .WithBorderWidth(1f)
            .WithPadding(Edges.Symmetric(0f, 4f))
            .WithMargin(Edges.All(9f));
        StyleOverride rowTint = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.SurfaceHover))
            .WithPadding(Edges.All(12f))
            .WithMargin(Edges.All(6f))
            .WithGap(14f);
        StyleOverride cellOverride = StyleOverride.Empty
            .WithPadding(Edges.Symmetric(0f, 6f))
            .WithMargin(Edges.All(5f))
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderStrong));
        StyleOverride focusPoison = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Danger));

        StyleRuleEntry[] rules =
        [
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.DataGrid, RaviaControlStyleTargets.DataGridHeader), in glassHeader),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.DataGrid, RaviaControlStyleTargets.DataGridRow), in rowTint),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.DataGrid, RaviaControlStyleTargets.DataGridCell), in cellOverride),
            // Must NEVER fire when GridRootKey is focused (DataGrid resolves parts strictly with StyleConditionFlags.None)!
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.DataGrid, RaviaControlStyleTargets.DataGridCell, State: StyleConditionBucket.Focus), in focusPoison),
        ];
        var innerProvider = ImmutableStyleProvider.Create(DesignSystemId.FromName("GridParts"), "GridParts", rules: rules);
        var counting = new CountingStyleProvider(innerProvider);

        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var host = new ComponentHost();
        host.AttachStyleProvider(counting);
        var scene = new DataGridPartsScene { WrapInRtl = true };
        ComponentId rootId = host.MountRoot(scene);

        // Initial mount & layout settle to obtain GridId, then focus GridRootKey and render with 60+ visible cells!
        InteractionSnapshot initSnap = default;
        RenderHostFrame(arena, host, rootId, 640f, 420f, in initSnap, InputModality.Pointer);
        gpu.ComputeLayout(arena);
        host.SyncPostLayoutMetrics(arena);

        var focusedGrid = new InteractionSnapshot(focusedComponentId: scene.GridId.Value, focusedStableKey: GridRootKey, isKeyboardFocus: true);
        counting.ResetCounts();
        RenderHostFrame(arena, host, rootId, 640f, 420f, in focusedGrid, InputModality.Pointer);
        gpu.ComputeLayout(arena);

        // 1. O(1) once-per-frame resolution: exact 1 lookup per part regardless of 60+ visible cells!
        Assert.Equal(1, counting.GetPartCalls(RaviaControlStyleTargets.DataGridHeader));
        Assert.Equal(1, counting.GetPartCalls(RaviaControlStyleTargets.DataGridRow));
        Assert.Equal(1, counting.GetPartCalls(RaviaControlStyleTargets.DataGridCell));

        // 2. Non-stacking translucent header strips (HeaderRowKey / ColHeaderBarKey / RowHeaderBarKey stripped to Transparent) + corner & header cells styled!
        Assert.Equal(ColorToken.Transparent, arena.ActiveNodes[FindNodeIndex(arena, scene.GridId.Value, GridHeaderRowKey)].Style.Background);
        Assert.Equal(ColorToken.Transparent, arena.ActiveNodes[FindNodeIndex(arena, scene.GridId.Value, GridColHeaderBarKey)].Style.Background);
        Assert.Equal(ColorToken.Transparent, arena.ActiveNodes[FindNodeIndex(arena, scene.GridId.Value, GridRowHeaderBarKey)].Style.Background);
        Assert.Equal(ColorToken.FromHexRgba(0xFFFFFF20u), arena.ActiveNodes[FindNodeIndex(arena, scene.GridId.Value, GridCornerKey)].Style.Background);

        // Highlighted column 0 header preserves AccentMuted; non-highlighted column 1 header receives @part header fill + sort right padding >= 22f!
        int col0HdrIdx = FindNodeIndex(arena, scene.GridId.Value, RaviaKeys.Combine(GridHeaderCellSalt, 1u));
        int col1HdrIdx = FindNodeIndex(arena, scene.GridId.Value, RaviaKeys.Combine(GridHeaderCellSalt, 2u));
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.AccentMuted), arena.ActiveNodes[col0HdrIdx].Style.Background);
        Assert.Equal(ColorToken.FromHexRgba(0xFFFFFF20u), arena.ActiveNodes[col1HdrIdx].Style.Background);
        Assert.True(arena.ActiveNodes[col1HdrIdx].Style.Padding.Right >= 22f, "Sorted column header must preserve SortIndicatorWidthPt right padding.");

        // LTR isolation under RTL parent preserved!
        Assert.True(arena.ActiveLayoutBoxes[col0HdrIdx].X < arena.ActiveLayoutBoxes[col1HdrIdx].X);

        // 3. @part row fill strips BodyScrollKey and default unselected cells to Transparent so row fill shows through; selected cell preserves ThemeColorId.Selection; root Focus does NOT poison cells!
        Assert.Equal(ColorToken.Transparent, arena.ActiveNodes[FindNodeIndex(arena, scene.GridId.Value, GridBodyScrollKey)].Style.Background);
        int firstRowIdx = FindNodeIndex(arena, scene.GridId.Value, RaviaKeys.Combine(GridBodyRowSalt, 1u));
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.SurfaceHover), arena.ActiveNodes[firstRowIdx].Style.Background);

        int selCellIdx = FindNodeIndex(arena, scene.GridId.Value, RaviaKeys.Combine(GridBodyCellSalt, 1u)); // (0,0) selected
        int unselCellIdx = FindNodeIndex(arena, scene.GridId.Value, RaviaKeys.Combine(GridBodyCellSalt, 2u)); // (0,1) unselected
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Selection), arena.ActiveNodes[selCellIdx].Style.Background);
        Assert.Equal(ColorToken.Transparent, arena.ActiveNodes[unselCellIdx].Style.Background);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.BorderStrong), arena.ActiveNodes[unselCellIdx].Style.BorderColor);
        Assert.NotEqual(ColorToken.FromTheme(ThemeColorId.Danger), arena.ActiveNodes[unselCellIdx].Style.Background);

        // Hostile @part row padding/margin/gap and @part cell/@part header margins are stripped so columns stay aligned with headers!
        Assert.Equal(Edges.Zero, arena.ActiveNodes[firstRowIdx].Style.Padding);
        Assert.Equal(Edges.Zero, arena.ActiveNodes[firstRowIdx].Style.Margin);
        Assert.Equal(0f, arena.ActiveNodes[firstRowIdx].Style.GapColumn);
        Assert.Equal(Edges.Zero, arena.ActiveNodes[unselCellIdx].Style.Margin);
        Assert.Equal(Edges.Zero, arena.ActiveNodes[col1HdrIdx].Style.Margin);
        Assert.Equal(arena.ActiveLayoutBoxes[col1HdrIdx].X, arena.ActiveLayoutBoxes[unselCellIdx].X, precision: 2);

        // Root 1.5f FocusRing preserved!
        ref readonly ElementNode gridRoot = ref arena.ActiveNodes[FindNodeIndex(arena, scene.GridId.Value, GridRootKey)];
        Assert.Equal(1.5f, gridRoot.Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), gridRoot.Style.BorderColor);

        // 4. BackdropBlur-only @part header & @part row strip opaque container strips so blur is never occluded,
        //    while clear-only FxPatch does NOT misclassify as a fill!
        ImmutableStyleProvider blurProvider = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("GridBlur"),
            "GridBlur",
            rules:
            [
                new(new StyleRuleLookupKey(RaviaControlStyleTargets.DataGrid, RaviaControlStyleTargets.DataGridHeader), StyleOverride.Empty.WithBackdropBlur(8f)),
                new(new StyleRuleLookupKey(RaviaControlStyleTargets.DataGrid, RaviaControlStyleTargets.DataGridRow), StyleOverride.Empty.WithBackdropBlur(8f)),
            ]);
        host.AttachStyleProvider(blurProvider);
        RenderHostFrame(arena, host, rootId, 640f, 420f, in focusedGrid, InputModality.Pointer);
        Assert.Equal(ColorToken.Transparent, arena.ActiveNodes[FindNodeIndex(arena, scene.GridId.Value, GridHeaderRowKey)].Style.Background);
        Assert.Equal(ColorToken.Transparent, arena.ActiveNodes[FindNodeIndex(arena, scene.GridId.Value, GridBodyScrollKey)].Style.Background);
        Assert.Equal(ColorToken.Transparent, arena.ActiveNodes[FindNodeIndex(arena, scene.GridId.Value, RaviaKeys.Combine(GridBodyCellSalt, 2u))].Style.Background);

        // 5. Measured row height mode keeps cellStyle.Height == Auto, and inline editing works cleanly!
        host.AttachStyleProvider(counting);
        scene.MeasuredMode = true;
        scene.MarkDirty();
        RenderHostFrame(arena, host, rootId, 640f, 420f, in focusedGrid, InputModality.Pointer);
        int measuredCellIdx = FindNodeIndex(arena, scene.GridId.Value, RaviaKeys.Combine(GridBodyCellSalt, 2u));
        Assert.Equal(Dimension.Auto, arena.ActiveNodes[measuredCellIdx].Style.Height);

        Assert.True(scene.MountedGrid!.BeginEdit(0, 1));
        Assert.True(scene.MountedGrid.IsEditing);
        Assert.True(scene.MountedGrid.CommitEdit("Edited"));
        Assert.False(scene.MountedGrid.IsEditing);
    }
}
