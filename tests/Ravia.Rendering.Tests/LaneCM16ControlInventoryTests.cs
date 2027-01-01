using Acme.Controls;
using Ravia.Controls;
using Ravia.Gpu;
using Xunit;
using static Ravia.Tests.LaneCM16ControlInventoryTestsSupport;

namespace Ravia.Rendering.Tests;

/// <summary>
/// Lane C Wave 9A (<c>M16f.1 / C9a</c>) blocking verification suite for <see cref="RaviaControlStyleTargets"/>,
/// <see cref="ControlStyleInventory"/>, and alpha.5-equivalent pre-adoption baselines for all 6 required controls
/// (<c>Button</c>, <c>Text</c>, <see cref="Slider"/>, <see cref="NumericField"/>, <see cref="DataGrid"/>,
/// <see cref="TreeView{TItem}"/>) (<c>C9a-MF1</c>–<c>C9a-MF6</c>, <c>Finding11</c>).
/// Sample showcase tests (<c>C9a-MF7</c>, <c>C9a-MF8</c>) live in <c>Ravia.Samples.M16.Tests</c>.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCM16ControlInventoryTests
{
    private const uint SliderTrackKey = 0x534C_4452u;
    private const uint GridRootKey = 0x4447_5254u;
    private const uint GridHeaderRowKey = 0x4447_4852u;

    [Fact]
    public void C9a_MF3_SliderAlpha5PreAdoptionBaseline()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var scene = new SliderBaselineScene();
        ComponentId rootId = host.MountRoot(scene);
        InteractionSnapshot snap = default;

        // 1. Pointer baseline: 32pt hit container, MinWidth 60, ThumbHalfPt 10 padding, 4pt BorderStrong track, Accent fill, thumb focus ring, AccessibilityRole.Slider.
        RenderHostFrame(arena, host, rootId, 420f, 200f, in snap, InputModality.Pointer);
        int hitIdx = FindNodeIndex(arena, scene.SliderId.Value, SliderTrackKey);
        ref readonly ElementNode hit = ref arena.ActiveNodes[hitIdx];
        Assert.Equal(Dimension.Px(32f), hit.Style.Height);
        Assert.Equal(Dimension.Px(60f), hit.Style.MinWidth);
        Assert.Equal(new Edges(0f, 10f, 0f, 10f), hit.Style.Padding);
        Assert.Equal(AccessibilityRole.Slider, FindAccessibilityRole(host, (uint)hitIdx));

        uint trackIdx = hit.FirstChildIndex;
        Assert.NotEqual(ElementNode.NoneIndex, trackIdx);
        ref readonly ElementNode track = ref arena.ActiveNodes[(int)trackIdx];
        Assert.Equal(Dimension.Px(4f), track.Style.Height);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.BorderStrong), track.Style.Background);

        uint fillIdx = track.FirstChildIndex;
        Assert.NotEqual(ElementNode.NoneIndex, fillIdx);
        ref readonly ElementNode fill = ref arena.ActiveNodes[(int)fillIdx];
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), fill.Style.Background);

        uint thumbIdx = track.NextSiblingIndex;
        Assert.NotEqual(ElementNode.NoneIndex, thumbIdx);
        ref readonly ElementNode thumb = ref arena.ActiveNodes[(int)thumbIdx];
        Assert.Equal(2f, thumb.Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), thumb.Style.BorderColor);

        // Focus ring renders on thumb (2.5f FocusRing).
        var focusedSnap = new InteractionSnapshot(
            focusedComponentId: scene.SliderId.Value,
            focusedStableKey: SliderTrackKey,
            isKeyboardFocus: true);
        RenderHostFrame(arena, host, rootId, 420f, 200f, in focusedSnap, InputModality.Pointer);
        hitIdx = FindNodeIndex(arena, scene.SliderId.Value, SliderTrackKey);
        thumbIdx = arena.ActiveNodes[(int)arena.ActiveNodes[hitIdx].FirstChildIndex].NextSiblingIndex;
        ref readonly ElementNode focusedThumb = ref arena.ActiveNodes[(int)thumbIdx];
        Assert.Equal(2.5f, focusedThumb.Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), focusedThumb.Style.BorderColor);

        // 2. Touch baseline: 44pt hit height.
        RenderHostFrame(arena, host, rootId, 420f, 200f, in snap, InputModality.Touch);
        hitIdx = FindNodeIndex(arena, scene.SliderId.Value, SliderTrackKey);
        Assert.Equal(Dimension.Px(44f), arena.ActiveNodes[hitIdx].Style.Height);

        // 3. Non-vacuous merge: base (p-4 border bg-surface) + local (px-5 border-0 bg-transparent)
        //    -> vertical padding 16pt preserved, horizontal 20pt, border 1->0, bg transparent, role & drag preserved.
        StyleOverride baseCard = StyleOverride.Empty
            .WithPadding(Edges.All(16f))
            .WithBorderWidth(1f)
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle))
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface));
        StyleOverride localPatch = StyleOverride.Merge(
            M16FakeStyleProviders.PaddingX(20f),
            StyleOverride.Empty.WithBorderWidth(0f).WithBackground(ColorToken.Transparent));
        scene.SliderStyle = StyleOverride.Merge(in baseCard, in localPatch);
        scene.MarkDirty();

        using var gpu = new RaviaGpuContext();
        RenderHostFrame(arena, host, rootId, 420f, 200f, in snap, InputModality.Pointer);
        gpu.ComputeLayout(arena);
        host.SyncPostLayoutMetrics(arena);
        RenderHostFrame(arena, host, rootId, 420f, 200f, in snap, InputModality.Pointer);
        gpu.ComputeLayout(arena);

        hitIdx = FindNodeIndex(arena, scene.SliderId.Value, SliderTrackKey);
        int outerIdx = FindParentNodeIndex(arena, (uint)hitIdx);
        ref readonly ElementNode outer = ref arena.ActiveNodes[outerIdx];
        Assert.Equal(new Edges(16f, 20f, 16f, 20f), outer.Style.Padding);
        Assert.Equal(0f, outer.Style.BorderWidth);
        Assert.Equal(ColorToken.Transparent, outer.Style.Background);
        Assert.Equal(AccessibilityRole.Slider, FindAccessibilityRole(host, (uint)hitIdx));

        // Drag interaction updates value and commits on PointerUp.
        LayoutBox hitBox = arena.ActiveLayoutBoxes[hitIdx];
        float startX = hitBox.X + 10f;
        float targetX = hitBox.X + hitBox.Width - 10f;
        float midY = hitBox.Y + (hitBox.Height * 0.5f);
        var down = new UiEvent(UiEventKind.PointerDown, pointerX: startX, pointerY: midY, stableKey: SliderTrackKey);
        var move = new UiEvent(UiEventKind.PointerMove, pointerX: targetX, pointerY: midY, stableKey: SliderTrackKey);
        var up = new UiEvent(UiEventKind.PointerUp, pointerX: targetX, pointerY: midY, stableKey: SliderTrackKey);
        host.DispatchEvent(scene.SliderId, ElementNode.SimpleEventSlot, in down);
        host.DispatchEvent(scene.SliderId, ElementNode.SimpleEventSlot, in move);
        host.DispatchEvent(scene.SliderId, ElementNode.SimpleEventSlot, in up);
        Assert.Equal(100.0, scene.SliderValue, precision: 3);
        Assert.Equal(1, scene.CommitCount);
    }

    [Fact]
    public void C9a_MF5_DataGridAlpha5PreAdoptionBaseline()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var host = new ComponentHost();
        var scene = new DataGridBaselineScene { WrapInRtl = true };
        ComponentId rootId = host.MountRoot(scene);
        InteractionSnapshot snap = default;

        // 1. Default baseline under RTL parent: LTR isolation, Surface bg, 1px BorderSubtle, r=6, Table/TableRow roles, 36pt sticky header/row height.
        RenderHostFrame(arena, host, rootId, 460f, 240f, in snap, InputModality.Pointer);
        gpu.ComputeLayout(arena);
        host.SyncPostLayoutMetrics(arena);
        RenderHostFrame(arena, host, rootId, 460f, 240f, in snap, InputModality.Pointer);
        gpu.ComputeLayout(arena);

        int gridIdx = FindNodeIndex(arena, scene.GridId.Value, GridRootKey);
        ref readonly ElementNode gridRoot = ref arena.ActiveNodes[gridIdx];
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Surface), gridRoot.Style.Background);
        Assert.Equal(1f, gridRoot.Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.BorderSubtle), gridRoot.Style.BorderColor);
        Assert.Equal(Corners.All(6f), gridRoot.Style.BorderRadius);
        Assert.Equal(AccessibilityRole.Table, FindAccessibilityRole(host, (uint)gridIdx));

        int headerRowIdx = FindNodeIndex(arena, scene.GridId.Value, GridHeaderRowKey);
        ref readonly ElementNode headerRow = ref arena.ActiveNodes[headerRowIdx];
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.SurfaceElevated), headerRow.Style.Background);
        Assert.Equal(Dimension.Px(36f), headerRow.Style.Height);
        Assert.Equal(AccessibilityRole.TableRow, FindAccessibilityRole(host, (uint)headerRowIdx));
        Assert.Equal(36f, scene.MountedGrid!.RowHeight);
        Assert.Equal(36f, scene.MountedGrid.HeaderHeight);

        // Verify LTR isolation under RTL parent: column 0 header X < column 1 header X.
        uint colHeaderStripIdx = headerRow.FirstChildIndex;
        uint col0Idx = arena.ActiveNodes[(int)colHeaderStripIdx].FirstChildIndex;
        uint col1Idx = arena.ActiveNodes[(int)col0Idx].NextSiblingIndex;
        LayoutBox col0Box = arena.ActiveLayoutBoxes[(int)col0Idx];
        LayoutBox col1Box = arena.ActiveLayoutBoxes[(int)col1Idx];
        Assert.True(col0Box.X < col1Box.X, $"Expected DataGrid LTR isolation under RTL parent (col0.X={col0Box.X}, col1.X={col1Box.X}).");

        // 2. Keyboard focus ring baseline (1.5px FocusRing) AND locked alpha.5 pre-adoption border-0 focus-border overwrite quirk.
        var focusedGridSnap = new InteractionSnapshot(
            focusedComponentId: scene.GridId.Value,
            focusedStableKey: GridRootKey,
            isKeyboardFocus: true);
        RenderHostFrame(arena, host, rootId, 460f, 240f, in focusedGridSnap, InputModality.Pointer);
        ref readonly ElementNode focusedRoot = ref arena.ActiveNodes[FindNodeIndex(arena, scene.GridId.Value, GridRootKey)];
        Assert.Equal(1.5f, focusedRoot.Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), focusedRoot.Style.BorderColor);

        // Apply border-0 while focused: C9b Safety layer preserves the 1.5f FocusRing border;
        // when unfocused, border-0 cleanly clears the default 1px border to 0f.
        scene.GridStyle = StyleOverride.Empty.WithBorderWidth(0f);
        scene.MarkDirty();
        RenderHostFrame(arena, host, rootId, 460f, 240f, in focusedGridSnap, InputModality.Pointer);
        ref readonly ElementNode focusSafeRoot = ref arena.ActiveNodes[FindNodeIndex(arena, scene.GridId.Value, GridRootKey)];
        Assert.Equal(1.5f, focusSafeRoot.Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), focusSafeRoot.Style.BorderColor);

        RenderHostFrame(arena, host, rootId, 460f, 240f, in snap, InputModality.Pointer);
        ref readonly ElementNode unfocusedClearedRoot = ref arena.ActiveNodes[FindNodeIndex(arena, scene.GridId.Value, GridRootKey)];
        Assert.Equal(0f, unfocusedClearedRoot.Style.BorderWidth);

        // 3. Under px-5, horizontal padding applies cleanly and keyboard selection navigation remains preserved.
        scene.GridStyle = M16FakeStyleProviders.PaddingX(20f);
        scene.MarkDirty();
        RenderHostFrame(arena, host, rootId, 460f, 240f, in focusedGridSnap, InputModality.Pointer);
        ref readonly ElementNode pxRoot = ref arena.ActiveNodes[FindNodeIndex(arena, scene.GridId.Value, GridRootKey)];
        Assert.Equal(new Edges(0f, 20f, 0f, 20f), pxRoot.Style.Padding);

        var rightKey = new UiEvent(UiEventKind.KeyDown, keyCode: (ushort)KeyCode.Right, stableKey: GridRootKey);
        host.DispatchEvent(scene.GridId, slotId: 5, in rightKey);
        Assert.False(scene.Selection.IsEmpty);
        Assert.Equal(new DataGridCell(0, 1), scene.Selection.Active);
    }

    private static int FindParentNodeIndex(FrameArena arena, uint childIndex)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            uint c = nodes[i].FirstChildIndex;
            while (c != ElementNode.NoneIndex)
            {
                if (c == childIndex)
                {
                    return i;
                }

                c = nodes[(int)c].NextSiblingIndex;
            }
        }

        throw new Xunit.Sdk.XunitException($"Parent of node #{childIndex} not found.");
    }

    private sealed class SliderBaselineScene : RaviaComponent
    {
        private static readonly RaviaCallbackDelegate<double> s_onChanged = static (o, v) =>
        {
            var self = (SliderBaselineScene)o;
            self.SliderValue = v;
            self.StateHasChanged();
        };

        private static readonly RaviaCallbackDelegate<double> s_onCommitted = static (o, _) =>
        {
            ((SliderBaselineScene)o).CommitCount++;
        };

        private readonly RaviaCallback<double> _onChanged;
        private readonly RaviaCallback<double> _onCommitted;

        public SliderBaselineScene()
        {
            _onChanged = new RaviaCallback<double>(this, s_onChanged);
            _onCommitted = new RaviaCallback<double>(this, s_onCommitted);
        }

        public double SliderValue { get; set; } = 40.0;
        public int CommitCount { get; private set; }
        public StyleOverride SliderStyle { get; set; } = StyleOverride.None;
        public ComponentId SliderId { get; private set; }
        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(12f),
            };
            _ = b.OpenCol(in root);
            if (!b.TryGetChild(selfId, 1u, 1u, out Slider? sl, out ComponentId slId))
            {
                sl = new Slider();
                slId = b.MountChild(selfId, 1u, 1u, sl);
            }

            SliderId = slId;
            sl.Value = SliderValue;
            sl.Min = 0.0;
            sl.Max = 100.0;
            sl.Step = 5.0;
            sl.ShowValueLabel = true;
            sl.ValueFormat = "F0";
            sl.AriaLabel = "Baseline slider";
            sl.TestId = "sl-baseline";
            sl.ValueChanged = _onChanged;
            sl.ValueCommitted = _onCommitted;
            sl.Style = SliderStyle;
            b.RenderChild(sl, slId, paramsChanged: true);
            b.CloseCol();
        }
    }

    private sealed class DataGridBaselineScene : RaviaComponent
    {
        private static readonly float[] s_colWidths = [120f, 120f, 120f];
        private static readonly string[] s_headers = ["Control", "Entry", "Parts"];

        private static readonly RenderFragmentDelegate<DataGridHeaderContext> s_headerDelegate =
            static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _, in DataGridHeaderContext ctx) =>
            {
                Style s = Style.Default with
                {
                    FontSize = 12f,
                    FontWeight = 600,
                    Padding = new Edges(0f, 8f, 0f, 8f),
                    TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
                };
                string label = (uint)ctx.ColumnIndex < (uint)s_headers.Length ? s_headers[ctx.ColumnIndex] : "Col";
                _ = fb.Text(in s, $"{label}");
            };

        private static readonly RenderFragmentDelegate<DataGridCellContext> s_cellDelegate =
            static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _, in DataGridCellContext ctx) =>
            {
                Style s = Style.Default with
                {
                    FontSize = 12f,
                    Padding = new Edges(0f, 8f, 0f, 8f),
                    TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
                };
                _ = fb.Text(in s, $"R{ctx.RowIndex}C{ctx.ColumnIndex}");
            };

        private static readonly RaviaCallbackDelegate<DataGridCellRange> s_onSelectionChanged = static (o, range) =>
        {
            var self = (DataGridBaselineScene)o;
            self.Selection = range;
            self.StateHasChanged();
        };

        private readonly RaviaCallback<DataGridCellRange> _onSelectionChanged;

        public DataGridBaselineScene() => _onSelectionChanged = new RaviaCallback<DataGridCellRange>(this, s_onSelectionChanged);

        public bool WrapInRtl { get; set; }
        public StyleOverride? GridStyle { get; set; }
        public DataGridCellRange Selection { get; set; } = new(new DataGridCell(0, 0), new DataGridCell(0, 0));
        public ComponentId GridId { get; private set; }
        public DataGrid? MountedGrid { get; private set; }
        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            if (WrapInRtl)
            {
                using (b.PushDirection(TextDirection.Rtl))
                {
                    RenderBody(ref b);
                }
            }
            else
            {
                RenderBody(ref b);
            }
        }

        private void RenderBody(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(8f),
            };
            _ = b.OpenCol(in root);
            if (!b.TryGetChild(selfId, 1u, 1u, out DataGrid? grid, out ComponentId gId))
            {
                grid = new DataGrid();
                gId = b.MountChild(selfId, 1u, 1u, grid);
            }

            GridId = gId;
            MountedGrid = grid;
            grid.RowCount = 4;
            grid.ColumnCount = 3;
            grid.ColumnWidths = s_colWidths;
            grid.Selection = Selection;
            grid.SelectionChanged = _onSelectionChanged;
            grid.ColumnHeaderTemplate = new RenderFragment<DataGridHeaderContext>(this, selfId, s_headerDelegate, 1u);
            grid.CellTemplate = new RenderFragment<DataGridCellContext>(this, selfId, s_cellDelegate, 2u);
            grid.AriaLabel = "Baseline grid";
            grid.TestId = "dg-baseline";
            grid.Style = GridStyle;
            b.RenderChild(grid, gId, paramsChanged: true);
            b.CloseCol();
        }
    }
}
