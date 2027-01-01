using Acme.Controls;
using Ravia.Controls;
using Ravia.Gpu;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Lane C Wave 9D (<c>C9c</c> — <c>M16e.2</c> Composite Parts) blocking Must-Fail verification suite
/// (<c>C9c-MF3</c>–<c>C9c-MF5</c> and <c>L7/L9</c>) covering <see cref="NumericField"/> per-part
/// states/IME/safety, <see cref="DataGrid"/> once-per-frame resolution/selection/virtualization,
/// <see cref="TreeView{TItem}"/> LTR/RTL depth indentation &amp; pre-resolved idle parts, and part safety invariants.
/// </summary>
public sealed class LaneCM16CompositePartsTests
{
    private const uint NumericRootKey = 0x4E55_4D52u;
    private const uint NumericInputKey = 0x4E55_4D49u;
    private const uint NumericDecBtnKey = 0x4E55_4D44u;
    private const uint NumericIncBtnKey = 0x4E55_4D50u;
    private const uint GridRootKey = 0x4447_5254u;
    private const uint GridHeaderRowKey = 0x4447_4852u;
    private const uint GridColHeaderBarKey = 0x4447_4348u;
    private const uint GridRowHeaderBarKey = 0x4447_5248u;
    private const uint GridBodyScrollKey = 0x4447_5343u;
    private const uint GridCornerKey = 0x4447_434Eu;
    private const uint GridHeaderCellSalt = 0x4447_4843u;
    private const uint GridBodyRowSalt = 0x4447_4252u;
    private const uint GridBodyCellSalt = 0x4447_4243u;
    private const uint TreeScrollKey = 0x5452_5356u;
    private const uint TreeRowKeySalt = 0x5452_5257u;
    private const uint TreeToggleKeySalt = 0x5452_5447u;

    [Fact]
    public void C9c_MF3_NumericFieldPartsPerPartStatesImeTypographyAndSafety_T5()
    {
        StyleOverride inputPartOverride = StyleOverride.Empty
            .WithFontSize(16f)
            .WithTextColor(ColorToken.FromTheme(ThemeColorId.Accent))
            .WithBorderBottom(2f)
            .WithBackdropBlur(4f);
        StyleOverride decDisabled = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.AppBackground))
            .WithTextColor(ColorToken.FromTheme(ThemeColorId.Danger));
        StyleOverride incHover = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))
            .WithTextColor(ColorToken.FromTheme(ThemeColorId.BadgeText));
        StyleOverride hostileStepper = StyleOverride.Empty
            .WithWidth(Dimension.Px(10f))
            .WithHeight(Dimension.Px(10f))
            .WithBorderWidth(0f)
            .WithBorderBottom(2f);

        StyleRuleEntry[] rules =
        [
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.NumericField, RaviaControlStyleTargets.NumericFieldInput, Variant: M16FakeStyleProviders.PrimaryVariant), in inputPartOverride),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.NumericField, RaviaControlStyleTargets.NumericFieldDecrement, State: StyleConditionBucket.Disabled), in decDisabled),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.NumericField, RaviaControlStyleTargets.NumericFieldIncrement, State: StyleConditionBucket.Hover), in incHover),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.NumericField, RaviaControlStyleTargets.NumericFieldIncrement), in hostileStepper),
        ];
        ImmutableStyleProvider provider = ImmutableStyleProvider.Create(DesignSystemId.FromName("NfParts"), "NfParts", rules: rules);

        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.AttachStyleProvider(provider);
        var scene = new NumericPartsScene();
        ComponentId rootId = host.MountRoot(scene);

        // Initial mount frame to obtain mounted child ComponentIds.
        InteractionSnapshot emptyInit = default;
        RenderHostFrame(arena, host, rootId, 600f, 360f, in emptyInit, InputModality.Pointer);

        // 1. Hover ONLY Increment while Value == Min (0): increment gets hover Accent bg + BadgeText icon tint;
        //    decrement matches disabled: (AppBackground + Danger icon tint); input keeps root typography (17pt) when @part input omits typography!
        var hoverInc = new InteractionSnapshot(hoveredComponentId: scene.NormalId.Value, hoveredStableKey: NumericIncBtnKey);
        RenderHostFrame(arena, host, rootId, 600f, 360f, in hoverInc, InputModality.Pointer);

        int decIdx = FindNodeIndex(arena, scene.NormalId.Value, NumericDecBtnKey);
        int incIdx = FindNodeIndex(arena, scene.NormalId.Value, NumericIncBtnKey);
        int inIdx = FindNodeIndex(arena, scene.NormalId.Value, NumericInputKey);

        Assert.Equal(ColorToken.FromTheme(ThemeColorId.AppBackground), arena.ActiveNodes[decIdx].Style.Background);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Danger), arena.ActiveNodes[(int)arena.ActiveNodes[decIdx].FirstChildIndex].Style.TextColor);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), arena.ActiveNodes[incIdx].Style.Background);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.BadgeText), arena.ActiveNodes[(int)arena.ActiveNodes[incIdx].FirstChildIndex].Style.TextColor);
        Assert.Equal(17f, arena.ActiveNodes[inIdx].Style.FontSize); // Root typography preserved (s_inputVisualDefaults did NOT clobber)!
        Assert.Equal(Dimension.Px(34f), arena.ActiveNodes[incIdx].Style.Height); // Hostile 10px height rejected!

        // Disabled NumericField preserves TextMuted when @part input omits TextColor!
        int disInIdx = FindNodeIndex(arena, scene.DisabledId.Value, NumericInputKey);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.TextMuted), arena.ActiveNodes[disInIdx].Style.TextColor);

        // Primary variant: @part input overrides root typography cleanly (16pt + Accent) AND keeps focus ring + IME working!
        var focusPrimaryInput = new InteractionSnapshot(focusedComponentId: scene.PrimaryId.Value, focusedStableKey: NumericInputKey, isKeyboardFocus: true);
        RenderHostFrame(arena, host, rootId, 600f, 360f, in focusPrimaryInput, InputModality.Pointer);
        int primInIdx = FindNodeIndex(arena, scene.PrimaryId.Value, NumericInputKey);
        Assert.Equal(16f, arena.ActiveNodes[primInIdx].Style.FontSize);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), arena.ActiveNodes[primInIdx].Style.TextColor);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), arena.ActiveNodes[primInIdx].Style.ShadowColor);
        Assert.Equal(2f, arena.ActiveNodes[primInIdx].Style.ShadowSpread);
        Assert.Equal("nf-primary-input", FindTestId(host, (uint)primInIdx));
        Assert.Equal(AccessibilityRole.SpinButton, FindAccessibilityRole(host, (uint)FindNodeIndex(arena, scene.PrimaryId.Value, NumericRootKey)));

        // IME/UTF-8 edit + submit + invalid-input revert on blur.
        Assert.True(host.TextInputStates.SetTextUtf8(scene.PrimaryId, NumericInputKey, "88"u8, host));
        var inputEvt = new UiEvent(UiEventKind.Input, stableKey: NumericInputKey);
        var submitEvt = new UiEvent(UiEventKind.Submit, stableKey: NumericInputKey);
        host.DispatchEvent(scene.PrimaryId, slotId: 1, in inputEvt);
        host.DispatchEvent(scene.PrimaryId, slotId: 1, in submitEvt);
        Assert.Equal(88.0, scene.PrimaryValue, precision: 3);

        // Render frame so parent pushes updated PrimaryValue=88 into NumericField.Value before invalid edit + blur revert.
        RenderHostFrame(arena, host, rootId, 600f, 360f, in focusPrimaryInput, InputModality.Pointer);
        Assert.True(host.TextInputStates.SetTextUtf8(scene.PrimaryId, NumericInputKey, "bad"u8, host));
        var blurEvt = new UiEvent(UiEventKind.Blur, stableKey: NumericInputKey);
        host.DispatchEvent(scene.PrimaryId, slotId: 1, in inputEvt);
        host.DispatchEvent(scene.PrimaryId, slotId: 1, in blurEvt);
        Assert.Equal(88.0, scene.PrimaryValue, precision: 3);
        Assert.True(host.TextInputStates.TryGetTextUtf8(scene.PrimaryId.Value, NumericInputKey, out ReadOnlySpan<byte> revertedUtf8));
        Assert.Equal("88", System.Text.Encoding.UTF8.GetString(revertedUtf8));

        // 2. Focused stepper under hostile border-0 + border-b-2 still enforces 2f FocusRing & clears per-side borders!
        var focusInc = new InteractionSnapshot(focusedComponentId: scene.NormalId.Value, focusedStableKey: NumericIncBtnKey, isKeyboardFocus: true);
        RenderHostFrame(arena, host, rootId, 600f, 360f, in focusInc, InputModality.Pointer);
        int focusedIncIdx = FindNodeIndex(arena, scene.NormalId.Value, NumericIncBtnKey);
        Assert.Equal(2f, arena.ActiveNodes[focusedIncIdx].Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), arena.ActiveNodes[focusedIncIdx].Style.BorderColor);
        Assert.False(arena.TryGetNodeLayoutExt((uint)focusedIncIdx, out NodeLayoutExt incExt) && incExt.HasPerSideBorders);

        // 3. Touch modality enforces 44pt root MinHeight + 44pt stepper width despite hostile 10px rule, preserving locked 42pt inner fit!
        InteractionSnapshot empty = default;
        RenderHostFrame(arena, host, rootId, 600f, 360f, in empty, InputModality.Touch);
        int touchRootIdx = FindNodeIndex(arena, scene.NormalId.Value, NumericRootKey);
        int touchIncIdx = FindNodeIndex(arena, scene.NormalId.Value, NumericIncBtnKey);
        Assert.True(arena.ActiveNodes[touchRootIdx].Style.MinHeight.Value >= 44f);
        Assert.Equal(Dimension.Px(44f), arena.ActiveNodes[touchIncIdx].Style.Width);
        Assert.Equal(Dimension.Px(42f), arena.ActiveNodes[touchIncIdx].Style.Height);

        // 4. Unstyled="true" strips input padding & stepper bg while keeping readable TextPrimary ink & SpinButton semantics.
        int unInIdx = FindNodeIndex(arena, scene.UnstyledId.Value, NumericInputKey);
        int unIncIdx = FindNodeIndex(arena, scene.UnstyledId.Value, NumericIncBtnKey);
        Assert.Equal(Edges.Zero, arena.ActiveNodes[unInIdx].Style.Padding);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.TextPrimary), arena.ActiveNodes[unInIdx].Style.TextColor);
        Assert.Equal(ColorToken.Transparent, arena.ActiveNodes[unIncIdx].Style.Background);
    }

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

    // -------------------------------------------------------------------------
    // Helpers & Test Scenes
    // -------------------------------------------------------------------------

    private static void RenderHostFrame(
        FrameArena arena,
        ComponentHost host,
        ComponentId rootId,
        float width,
        float height,
        in InteractionSnapshot snap,
        InputModality modality)
    {
        host.BeginRenderFrame();
        FrameBuilder fb = arena.BeginFrame(width, height, 1f, in snap, host, modality);
        host.RenderRoot(ref fb, rootId);
        host.PruneUnvisitedChildren();
    }

    private static int FindNodeIndex(FrameArena arena, uint componentId, uint stableKey)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].ComponentId == componentId && nodes[i].StableKey == stableKey)
            {
                return i;
            }
        }

        throw new Xunit.Sdk.XunitException($"Node not found: ComponentId={componentId}, StableKey=0x{stableKey:X8}.");
    }

    private static AccessibilityRole FindAccessibilityRole(ComponentHost host, uint nodeIndex) =>
        host.AccessibilityMetadata.TryGetNodeMetadata(nodeIndex, out NodeMetadataSnapshot snap) && snap.HasRoleOverride
            ? snap.RoleOverride
            : default;

    private static string? FindTestId(ComponentHost host, uint nodeIndex) =>
        host.AccessibilityMetadata.TryGetNodeMetadata(nodeIndex, out NodeMetadataSnapshot snap)
            ? snap.TestId
            : null;

    private sealed class CountingStyleProvider(IStyleProvider inner) : IStyleProvider
    {
        private readonly Dictionary<ulong, int> _partCounts = new();

        public DesignSystemId Id => inner.Id;
        public string Name => inner.Name;
        public uint Version => inner.Version;
        public bool HasTarget(StyleTargetId target) => inner.HasTarget(target);
        public bool HasPublicClass(StyleClassId classId) => inner.HasPublicClass(classId);

        public void ResetCounts() => _partCounts.Clear();

        public int GetPartCalls(StylePartId part) => _partCounts.TryGetValue(part.Value, out int n) ? n : 0;

        public bool TryApplyRule(in StyleRuleLookupKey key, ref StyleOverride target, ref StyleImpact impact)
        {
            if (key.Part.IsValid && key.Scope == StyleScopeId.None && key.Variant == StyleVariantId.None && key.State == StyleConditionBucket.Base && key.Breakpoint == StyleBreakpointBucket.None)
            {
                _partCounts[key.Part.Value] = (_partCounts.TryGetValue(key.Part.Value, out int cur) ? cur : 0) + 1;
            }

            return inner.TryApplyRule(in key, ref target, ref impact);
        }

        public bool TryApplyPublicClass(StyleClassId classId, StyleConditionBucket state, StyleBreakpointBucket breakpoint, ref StyleOverride target, ref StyleImpact impact) =>
            inner.TryApplyPublicClass(classId, state, breakpoint, ref target, ref impact);
    }

    private sealed class NumericPartsScene : RaviaComponent
    {
        private static readonly RaviaCallbackDelegate<double> s_onPrimary = static (o, v) =>
        {
            var self = (NumericPartsScene)o;
            self.PrimaryValue = v;
            self.StateHasChanged();
        };

        private readonly RaviaCallback<double> _onPrimary;
        public double PrimaryValue { get; set; } = 20.0;
        public ComponentId NormalId { get; private set; }
        public ComponentId DisabledId { get; private set; }
        public ComponentId PrimaryId { get; private set; }
        public ComponentId UnstyledId { get; private set; }

        public NumericPartsScene() => _onPrimary = new RaviaCallback<double>(this, s_onPrimary);

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Style.Default with { Width = Dimension.Percent(100f), GapRow = 8f });
            if (!b.TryGetChild(b.OwnerId, 1u, 1u, out NumericField? n1, out ComponentId n1Id))
            {
                n1 = new NumericField { Value = 0.0, Min = 0.0, Max = 100.0, Style = StyleOverride.Empty.WithFontSize(17f) };
                n1Id = b.MountChild(b.OwnerId, 1u, 1u, n1);
            }

            NormalId = n1Id;
            b.RenderChild(n1, n1Id, paramsChanged: true);

            if (!b.TryGetChild(b.OwnerId, 2u, 1u, out NumericField? n2, out ComponentId n2Id))
            {
                n2 = new NumericField { Value = 10.0, Disabled = true };
                n2Id = b.MountChild(b.OwnerId, 2u, 1u, n2);
            }

            DisabledId = n2Id;
            b.RenderChild(n2, n2Id, paramsChanged: true);

            if (!b.TryGetChild(b.OwnerId, 3u, 1u, out NumericField? n3, out ComponentId n3Id))
            {
                n3 = new NumericField
                {
                    StyleVariant = M16FakeStyleProviders.PrimaryVariant,
                    Style = StyleOverride.Empty.WithFontSize(18f),
                    TestId = "nf-primary-input",
                    AriaLabel = "Primary numeric",
                };
                n3Id = b.MountChild(b.OwnerId, 3u, 1u, n3);
            }

            n3.Value = PrimaryValue;
            n3.ValueChanged = _onPrimary;
            PrimaryId = n3Id;
            b.RenderChild(n3, n3Id, paramsChanged: true);

            if (!b.TryGetChild(b.OwnerId, 4u, 1u, out NumericField? n4, out ComponentId n4Id))
            {
                n4 = new NumericField { Value = 12.0, Unstyled = true };
                n4Id = b.MountChild(b.OwnerId, 4u, 1u, n4);
            }

            UnstyledId = n4Id;
            b.RenderChild(n4, n4Id, paramsChanged: true);
            b.CloseCol();
        }
    }

    private sealed class DataGridPartsScene : RaviaComponent
    {
        private static readonly DataGridSortDescriptor[] s_sorts = [new(1, DataGridSortDirection.Ascending)];
        private static readonly RenderFragmentDelegate<DataGridHeaderContext> s_hdr =
            static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _, in DataGridHeaderContext ctx) =>
            {
                _ = fb.Text(Style.Default with { FontSize = 12f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) }, $"H{ctx.ColumnIndex}");
            };
        private static readonly RenderFragmentDelegate<DataGridCellContext> s_cell =
            static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _, in DataGridCellContext ctx) =>
            {
                _ = fb.Text(Style.Default with { FontSize = 12f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) }, $"R{ctx.RowIndex}C{ctx.ColumnIndex}");
            };

        public bool WrapInRtl { get; set; }
        public bool MeasuredMode { get; set; }
        public ComponentId GridId { get; private set; }
        public DataGrid? MountedGrid { get; private set; }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            using (WrapInRtl ? b.PushDirection(TextDirection.Rtl) : default)
            {
                _ = b.OpenCol(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(400f) });
                if (!b.TryGetChild(b.OwnerId, 1u, 1u, out DataGrid? g, out ComponentId gId))
                {
                    g = new DataGrid();
                    gId = b.MountChild(b.OwnerId, 1u, 1u, g);
                }

                g.RowCount = 20;
                g.ColumnCount = 6;
                g.RowHeaderWidth = 48f;
                g.SortMode = DataGridSortMode.Single;
                g.SortDescriptors = s_sorts;
                g.RowHeightMode = MeasuredMode ? DataGridRowHeightMode.Measured : DataGridRowHeightMode.Fixed;
                g.Selection = new DataGridCellRange(new DataGridCell(0, 0), new DataGridCell(0, 0));
                g.ColumnHeaderTemplate = new RenderFragment<DataGridHeaderContext>(this, b.OwnerId, s_hdr, 1u);
                g.CellTemplate = new RenderFragment<DataGridCellContext>(this, b.OwnerId, s_cell, 2u);
                g.Style = StyleOverride.Empty.WithHeight(Dimension.Px(380f));
                GridId = gId;
                MountedGrid = g;
                b.RenderChild(g, gId, paramsChanged: true);
                b.CloseCol();
            }
        }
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
