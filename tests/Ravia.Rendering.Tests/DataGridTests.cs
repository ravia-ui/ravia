using System.Text;
using Ravia.Controls;
using Ravia.Host;
using Ravia.Testing;
using Xunit;

namespace Ravia.Rendering.Tests;

public sealed class DataGridTests
{
    private sealed class ScheduleGridHost : RaviaComponent, IDataGridCellTextProvider, IShortcutHandler
    {
        private readonly string[] _cellTexts;
        private readonly byte[][] _cellTextsUtf8;
        private readonly byte[][] _colNamesUtf8;
        private readonly byte[][] _rowNamesUtf8;

        public const uint OuterScrollKey = 0x4F53_4352u;
        public const uint OuterScopeKey = 0x4F53_4350u;
        public const uint OuterSelectionAreaKey = 0x4F53_454Cu;

        public int Rows { get; set; }
        public int Cols { get; set; }
        public float RowHeaderW { get; set; } = 120f;
        public bool ShowColHeaders { get; set; } = true;
        public float HeaderH { get; set; } = 36f;
        public float RowH { get; set; } = 36f;
        public float DefaultColW { get; set; } = 100f;
        public List<float>? ColWidths { get; set; }
        public DataGridSelectionMode Mode { get; set; } = DataGridSelectionMode.CellRange;
        public DataGridCellRange Selection { get; set; } = DataGridCellRange.Empty;
        public bool ShowGrid { get; set; } = true;
        public bool WrapInOuterScrollView { get; set; }
        public bool WrapInOuterShortcutScope { get; set; }
        public float TopSpacerHeight { get; set; }
        public bool MemoizeGrid { get; set; }

        public DataGrid? MountedGrid { get; private set; }
        public int ClickCount { get; private set; }
        public DataGridCellEvent LastClick { get; private set; }
        public int DoubleClickCount { get; private set; }
        public DataGridCellEvent LastDoubleClick { get; private set; }
        public int ContextMenuCount { get; private set; }
        public DataGridContextMenuEvent LastContextMenu { get; private set; }
        public int CopyCount { get; private set; }
        public int OuterCopyCount { get; private set; }
        public DataGridCellRange LastCopiedRange { get; private set; }

        public bool HasMatchingShortcut(
            KeyCode key,
            KeyModifiers modifiers,
            bool isRepeat,
            bool isTextInputFocused,
            KeyModifiers primaryModifier) =>
            !isRepeat && !isTextInputFocused && modifiers == primaryModifier && key == KeyCode.C;

        public bool TryHandleShortcut(
            KeyCode key,
            KeyModifiers modifiers,
            bool isRepeat,
            bool isTextInputFocused,
            KeyModifiers primaryModifier)
        {
            if (HasMatchingShortcut(key, modifiers, isRepeat, isTextInputFocused, primaryModifier))
            {
                OuterCopyCount++;
                return true;
            }

            return false;
        }

        public ScheduleGridHost(int rows, int cols)
        {
            Rows = rows;
            Cols = cols;
            int colLen = Math.Max(1, Math.Min(cols, 256));
            _colNamesUtf8 = new byte[colLen][];
            for (int c = 0; c < colLen; c++)
            {
                _colNamesUtf8[c] = Encoding.UTF8.GetBytes($"D{c + 1}");
            }

            int rowLen = Math.Max(1, Math.Min(rows, 2048));
            _rowNamesUtf8 = new byte[rowLen][];
            for (int r = 0; r < rowLen; r++)
            {
                _rowNamesUtf8[r] = Encoding.UTF8.GetBytes($"S{r + 1}");
            }

            int cap = Math.Min(rows, 100) * Math.Min(cols, 32);
            int cellLen = Math.Max(1, cap);
            _cellTexts = new string[cellLen];
            _cellTextsUtf8 = new byte[cellLen][];
            for (int i = 0; i < cellLen; i++)
            {
                int r = i / Math.Max(1, Math.Min(cols, 32));
                int c = i % Math.Max(1, Math.Min(cols, 32));
                string s = $"R{r}C{c}";
                _cellTexts[i] = s;
                _cellTextsUtf8[i] = Encoding.UTF8.GetBytes(s);
            }
        }

        public void TriggerRerender() => StateHasChanged();

        public string? GetCellText(int rowIndex, int columnIndex)
        {
            if (rowIndex == 0 && columnIndex == 1)
            {
                return "A\tB\nC";
            }

            int stride = Math.Max(1, Math.Min(Cols, 32));
            int idx = (rowIndex * stride) + columnIndex;
            return (uint)idx < (uint)_cellTexts.Length ? _cellTexts[idx] : $"R{rowIndex}C{columnIndex}";
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
            };
            if (WrapInOuterShortcutScope)
            {
                _ = b.BeginShortcutScope(in root, this, active: true, selfId.Value, OuterScopeKey);
                _ = b.BeginSelectionArea(in root, selfId.Value, OuterSelectionAreaKey);
            }
            else if (WrapInOuterScrollView)
            {
                _ = b.OpenScrollView(in root, ScrollDirection.Vertical, showScrollbar: false, selfId.Value, OuterScrollKey, InteractionFlags.Scrollable);
            }
            else
            {
                _ = b.OpenCol(in root, selfId.Value, 1u);
            }

            if (TopSpacerHeight > 0f)
            {
                _ = b.Box(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(TopSpacerHeight), FlexShrink = 0f });
            }

            if (ShowGrid)
            {
                if (!b.TryGetChild(selfId, callSiteId: 10u, stableKey: 1u, out DataGrid? grid, out ComponentId gridId))
                {
                    grid = new DataGrid();
                    gridId = b.MountChild(selfId, callSiteId: 10u, stableKey: 1u, grid);
                }

                MountedGrid = grid;
                grid.RowCount = Rows;
                grid.ColumnCount = Cols;
                grid.RowHeaderWidth = RowHeaderW;
                grid.ShowColumnHeaders = ShowColHeaders;
                grid.HeaderHeight = HeaderH;
                grid.RowHeight = RowH;
                grid.DefaultColumnWidth = DefaultColW;
                grid.ColumnWidths = ColWidths;
                grid.SelectionMode = Mode;
                grid.Selection = Selection;
                grid.SelectionChanged = new RaviaCallback<DataGridCellRange>(this, static (o, range) => ((ScheduleGridHost)o).Selection = range);
                grid.CellTextProvider = this;
                grid.OnCellClick = new RaviaCallback<DataGridCellEvent>(this, static (o, ev) =>
                {
                    var h = (ScheduleGridHost)o;
                    h.ClickCount++;
                    h.LastClick = ev;
                });
                grid.OnCellDoubleClick = new RaviaCallback<DataGridCellEvent>(this, static (o, ev) =>
                {
                    var h = (ScheduleGridHost)o;
                    h.DoubleClickCount++;
                    h.LastDoubleClick = ev;
                });
                grid.OnContextMenu = new RaviaCallback<DataGridContextMenuEvent>(this, static (o, ev) =>
                {
                    var h = (ScheduleGridHost)o;
                    h.ContextMenuCount++;
                    h.LastContextMenu = ev;
                });
                grid.OnCopy = new RaviaCallback<DataGridCellRange>(this, static (o, range) =>
                {
                    var h = (ScheduleGridHost)o;
                    h.CopyCount++;
                    h.LastCopiedRange = range;
                });
                grid.AriaLabel = "Schedule grid";
                grid.TestId = "schedule-grid";
                if (WrapInOuterScrollView || TopSpacerHeight > 0f || MemoizeGrid)
                {
                    Style fixedH = Style.Default with
                    {
                        Height = Dimension.Px(260f),
                        FlexGrow = 0f,
                        FlexShrink = 0f,
                    };
                    grid.Style = new StyleOverride(in fixedH, StyleOverrideMask.Height | StyleOverrideMask.FlexGrow | StyleOverrideMask.FlexShrink);
                }

                grid.CornerTemplate = new RenderFragment<DataGridHeaderContext>(
                    this,
                    selfId,
                    static (object owner, scoped ref FrameBuilder fb, ComponentId ownerId, uint scopeKey, in DataGridHeaderContext ctx) =>
                    {
                        _ = fb.Text(Style.Default with { FontSize = 12f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) }, "Staff"u8);
                    });

                grid.ColumnHeaderTemplate = new RenderFragment<DataGridHeaderContext>(
                    this,
                    selfId,
                    static (object owner, scoped ref FrameBuilder fb, ComponentId ownerId, uint scopeKey, in DataGridHeaderContext ctx) =>
                    {
                        var h = (ScheduleGridHost)owner;
                        ReadOnlySpan<byte> label = ctx.ColumnIndex < h._colNamesUtf8.Length ? h._colNamesUtf8[ctx.ColumnIndex] : "Col"u8;
                        _ = fb.Text(Style.Default with { FontSize = 12f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) }, label);
                    });

                grid.RowHeaderTemplate = new RenderFragment<DataGridHeaderContext>(
                    this,
                    selfId,
                    static (object owner, scoped ref FrameBuilder fb, ComponentId ownerId, uint scopeKey, in DataGridHeaderContext ctx) =>
                    {
                        var h = (ScheduleGridHost)owner;
                        ReadOnlySpan<byte> label = ctx.RowIndex < h._rowNamesUtf8.Length ? h._rowNamesUtf8[ctx.RowIndex] : "Row"u8;
                        _ = fb.Text(Style.Default with { FontSize = 12f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) }, label);
                    });

                grid.CellTemplate = new RenderFragment<DataGridCellContext>(
                    this,
                    selfId,
                    static (object owner, scoped ref FrameBuilder fb, ComponentId ownerId, uint scopeKey, in DataGridCellContext ctx) =>
                    {
                        var h = (ScheduleGridHost)owner;
                        int stride = Math.Max(1, Math.Min(h.Cols, 32));
                        int idx = (ctx.RowIndex * stride) + ctx.ColumnIndex;
                        ReadOnlySpan<byte> text = (uint)idx < (uint)h._cellTextsUtf8.Length ? h._cellTextsUtf8[idx] : "Cell"u8;
                        _ = fb.Text(Style.Default with { FontSize = 12f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) }, text);
                    });

                b.RenderChild(grid, gridId, paramsChanged: !MemoizeGrid);
            }

            if (WrapInOuterShortcutScope)
            {
                b.EndSelectionArea();
                b.EndShortcutScope();
            }
            else if (WrapInOuterScrollView)
            {
                b.CloseScrollView();
            }
            else
            {
                b.CloseCol();
            }
        }

        public override void DispatchEvent(int slotId, in UiEvent e) { }
    }

    private sealed class PhoneEightTabShell : RaviaComponent
    {
        private static readonly AdaptiveDestination[] Destinations =
        [
            new("a", "Explore", RaviaIcon.Home),
            new("b", "Spots", RaviaIcon.MapPin),
            new("c", "Controls", RaviaIcon.Sliders),
            new("d", "DI", RaviaIcon.Settings),
            new("e", "Type", RaviaIcon.Edit),
            new("f", "Studio", RaviaIcon.Star),
            new("g", "Canvas", RaviaIcon.Grid),
            new("h", "Grid", RaviaIcon.Sort),
        ];

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 1u, out AdaptiveScaffold? scaffold, out ComponentId scaffoldId))
            {
                scaffold = new AdaptiveScaffold();
                scaffoldId = b.MountChild(selfId, 1u, 1u, scaffold);
            }

            scaffold.Destinations = Destinations;
            scaffold.Body = new RenderFragment(
                this,
                selfId,
                static (object owner, scoped ref FrameBuilder fb, ComponentId ownerId, uint scopeKey) =>
                {
                    _ = fb.Text(Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) }, "Body"u8);
                });
            b.RenderChild(scaffold, scaffoldId, paramsChanged: false);
        }

        public override void DispatchEvent(int slotId, in UiEvent e) { }
    }

    private static bool PointerDown(
        FrameLoopController controller,
        float x,
        float y,
        KeyModifiers modifiers = KeyModifiers.None,
        byte clickCount = 1,
        PointerButton button = PointerButton.Primary,
        InputModality modality = InputModality.Pointer) =>
        controller.HandlePointerEvent(new PointerInputEvent(
            PointerEventKind.Down,
            x,
            y,
            button: button,
            modifiers: modifiers,
            clickCount: clickCount,
            modality: modality));

    private static bool PointerMove(
        FrameLoopController controller,
        float x,
        float y,
        KeyModifiers modifiers = KeyModifiers.None,
        InputModality modality = InputModality.Pointer) =>
        controller.HandlePointerEvent(new PointerInputEvent(
            PointerEventKind.Move,
            x,
            y,
            modifiers: modifiers,
            modality: modality));

    private static bool PointerUp(
        FrameLoopController controller,
        float x,
        float y,
        KeyModifiers modifiers = KeyModifiers.None,
        PointerButton button = PointerButton.Primary,
        InputModality modality = InputModality.Pointer) =>
        controller.HandlePointerEvent(new PointerInputEvent(
            PointerEventKind.Up,
            x,
            y,
            button: button,
            modifiers: modifiers,
            modality: modality));

    [Fact]
    public void DataGrid_2DVirtualization_NodeCap_StickyHeaders_EmptyGrid_AndPhoneShellVisualLinter()
    {
        // 1. 50 x 14 benchmark grid: O(visible rows * visible cols) nodes and 0 VisualLinter violations.
        var host50 = new ScheduleGridHost(50, 14);
        using (RaviaTestHost<ScheduleGridHost> th = RaviaTestHost.Create(host50, new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 400f }))
        {
            Assert.True(th.Arena.NodeCount < 800u, $"Expected < 800 virtualized nodes, got {th.Arena.NodeCount}");
            VisualLintReport lint = th.RunVisualLint();
            Assert.False(lint.HasViolations, lint.FormatSummary());

            // Scroll 2D to (400, 720) and verify node count stays bounded AND sticky headers stay aligned!
            th.ComponentHost.ScrollStates.SetScrollOffset(host50.MountedGrid!.Id, 0x4447_5343u, 400f, 720f, th.ComponentHost);
            _ = th.Pump();
            Assert.True(th.Arena.NodeCount < 800u);

            // Verify sticky column header strip stays pinned at top (Y ~ 1 pt) while cells shift by -scrollX,
            // and sticky row header gutter stays pinned at left (X ~ 1 pt) while cells shift by -scrollY.
            ReadOnlySpan<ElementNode> nodes = th.Arena.ActiveNodes;
            ReadOnlySpan<LayoutBox> boxes = th.Arena.ActiveLayoutBoxes;
            int colStripIdx = -1;
            int rowGutterIdx = -1;
            for (int i = 0; i < nodes.Length; i++)
            {
                if (nodes[i].StableKey == 0x4447_4348u) colStripIdx = i;
                if (nodes[i].StableKey == 0x4447_5248u) rowGutterIdx = i;
            }

            Assert.True(colStripIdx >= 0 && rowGutterIdx >= 0);
            Assert.InRange(boxes[colStripIdx].Y, 0.5f, 2.5f);
            Assert.InRange(boxes[rowGutterIdx].X, 0.5f, 2.5f);
            // First rendered column cell is col = floor(400/100) - 1 overscan = 3 -> inset left = 300 - 400 = -100 relative to colStrip.
            uint firstColCell = nodes[colStripIdx].FirstChildIndex;
            Assert.NotEqual(ElementNode.NoneIndex, firstColCell);
            Assert.InRange(boxes[(int)firstColCell].X - boxes[colStripIdx].X, -100.5f, -99.5f);
            // First rendered row cell is row = floor(720/36) - 2 overscan = 18 -> inset top = 18*36 - 720 = -72 relative to rowGutter.
            uint firstRowCell = nodes[rowGutterIdx].FirstChildIndex;
            Assert.NotEqual(ElementNode.NoneIndex, firstRowCell);
            Assert.InRange(boxes[(int)firstRowCell].Y - boxes[rowGutterIdx].Y, -72.5f, -71.5f);
        }

        // 2. Massive 2,000 x 200 matrix (400,000 logical cells!) stays well under MaxNodes = 4096.
        var hostHuge = new ScheduleGridHost(2000, 200);
        using (RaviaTestHost<ScheduleGridHost> th = RaviaTestHost.Create(hostHuge, new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 400f }))
        {
            Assert.True(th.Arena.NodeCount < 900u, $"Expected < 900 nodes for 2000x200 grid, got {th.Arena.NodeCount}");
        }

        // 3. Empty grids (0 x 0, 0 x 10, 10 x 0) render safely without crash.
        foreach ((int r, int c) in new[] { (0, 0), (0, 10), (10, 0) })
        {
            var hostEmpty = new ScheduleGridHost(r, c) { RowHeaderW = 0f, ShowColHeaders = false };
            using RaviaTestHost<ScheduleGridHost> th = RaviaTestHost.Create(hostEmpty, new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f });
            hostEmpty.MountedGrid!.SelectAll();
            Assert.True(hostEmpty.MountedGrid.CurrentSelection.IsEmpty);
            Assert.Equal(string.Empty, hostEmpty.MountedGrid.FormatSelectionAsTsv());
        }

        // 4. 8-tab AdaptiveScaffold on 390 x 844 Touch AND Pointer viewports passes VisualLinter with 0 violations!
        foreach (InputModality mod in new[] { InputModality.Touch, InputModality.Pointer })
        {
            using RaviaTestHost<PhoneEightTabShell> phoneHost = RaviaTestHost.Create(
                new PhoneEightTabShell(),
                new RaviaTestHostOptions { LogicalWidth = 390f, LogicalHeight = 844f, InputModality = mod });
            VisualLintReport phoneLint = phoneHost.RunVisualLint();
            Assert.False(phoneLint.HasViolations, $"Modality={mod}: {phoneLint.FormatSummary()}");
        }
    }

    [Fact]
    public void DataGrid_Selection_Headers_Keyboard_TsvCopy_ContextMenu_AndDoubleTapGuards()
    {
        var page = new ScheduleGridHost(50, 14) { RowHeaderW = 120f, HeaderH = 36f, RowH = 36f, DefaultColW = 100f, WrapInOuterShortcutScope = true };
        using RaviaTestHost<ScheduleGridHost> host = RaviaTestHost.Create(
            page,
            new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 400f, PlatformPrimaryModifier = KeyModifiers.Meta });

        // Body starts at (120, 36). Cell (0,0) center is (170, 54); cell (2,2) center is (370, 126).
        // 1. Mouse drag from (0,0) to (2,2) selects 3x3 range and must NOT trigger DoubleTap or Click.
        _ = PointerDown(host.Controller, 170f, 54f);
        _ = host.Pump();
        _ = PointerMove(host.Controller, 370f, 126f);
        _ = host.Pump();
        _ = PointerUp(host.Controller, 370f, 126f);
        _ = host.Pump();

        Assert.Equal(new DataGridCell(0, 0), page.Selection.Anchor);
        Assert.Equal(new DataGridCell(2, 2), page.Selection.Active);
        Assert.Equal(3, page.Selection.RowSpan);
        Assert.Equal(3, page.Selection.ColumnSpan);
        Assert.Equal(0, page.DoubleClickCount);

        // 2. Shift+Click at (3, 1) extends from Anchor (0, 0) -> (3, 1).
        _ = PointerDown(host.Controller, 270f, 162f, KeyModifiers.Shift);
        _ = PointerUp(host.Controller, 270f, 162f, KeyModifiers.Shift);
        _ = host.Pump();
        Assert.Equal(new DataGridCell(0, 0), page.Selection.Anchor);
        Assert.Equal(new DataGridCell(3, 1), page.Selection.Active);

        // 3. Cmd+C copies TSV (with tab/newline sanitized), wins over outer ShortcutScope/SelectionArea, and HasMatchingShortcut returns true!
        Assert.True(host.Controller.HasMatchingShortcut(KeyCode.C, KeyModifiers.Meta, isRepeat: false));
        _ = host.Controller.HandleKeyDown(KeyCode.C, KeyModifiers.Meta);
        _ = host.Pump();
        Assert.Equal(1, page.CopyCount);
        Assert.Equal(0, page.OuterCopyCount);
        string? clip = host.Bridge.Clipboard.GetText();
        Assert.NotNull(clip);
        Assert.StartsWith("R0C0\tA B C\nR1C0\tR1C1", clip, StringComparison.Ordinal);

        // 4. Right-click INSIDE selected range (1, 1) preserves multi-cell selection.
        _ = PointerDown(host.Controller, 270f, 90f, button: PointerButton.Secondary);
        _ = PointerUp(host.Controller, 270f, 90f, button: PointerButton.Secondary);
        _ = host.Pump();
        Assert.Equal(1, page.ContextMenuCount);
        Assert.Equal(DataGridRegion.Body, page.LastContextMenu.Region);
        Assert.Equal(1, page.LastContextMenu.RowIndex);
        Assert.Equal(1, page.LastContextMenu.ColumnIndex);
        Assert.Equal(4, page.LastContextMenu.Selection.RowSpan);

        // 5. Right-click OUTSIDE selected range (0, 4) collapses selection to (0, 4).
        _ = PointerDown(host.Controller, 570f, 54f, button: PointerButton.Secondary);
        _ = PointerUp(host.Controller, 570f, 54f, button: PointerButton.Secondary);
        _ = host.Pump();
        Assert.Equal(2, page.ContextMenuCount);
        Assert.Equal(DataGridCellRange.Single(0, 4), page.Selection);

        // 6. Header left-clicks: column header selects whole column; row header selects whole row; corner selects all.
        _ = PointerDown(host.Controller, 270f, 18f); // Column 1 header
        _ = PointerUp(host.Controller, 270f, 18f);
        _ = host.Pump();
        Assert.Equal(0, page.Selection.MinRow);
        Assert.Equal(49, page.Selection.MaxRow);
        Assert.Equal(1, page.Selection.MinColumn);
        Assert.Equal(1, page.Selection.MaxColumn);

        _ = PointerDown(host.Controller, 60f, 90f); // Row 1 header
        _ = PointerUp(host.Controller, 60f, 90f);
        _ = host.Pump();
        Assert.Equal(1, page.Selection.MinRow);
        Assert.Equal(1, page.Selection.MaxRow);
        Assert.Equal(0, page.Selection.MinColumn);
        Assert.Equal(13, page.Selection.MaxColumn);

        _ = PointerDown(host.Controller, 40f, 18f); // Corner
        _ = PointerUp(host.Controller, 40f, 18f);
        _ = host.Pump();
        Assert.Equal(50, page.Selection.RowSpan);
        Assert.Equal(14, page.Selection.ColumnSpan);

        // 7. Keyboard navigation: Home, ArrowRight, Shift+ArrowDown, PageDown (bypasses RoleScrollArea!), Cmd+A, Enter.
        _ = host.Controller.HandleKeyDown(KeyCode.Home, KeyModifiers.Meta);
        _ = host.Pump();
        Assert.Equal(DataGridCellRange.Single(0, 0), page.Selection);

        _ = host.Controller.HandleKeyDown(KeyCode.Right, KeyModifiers.None);
        _ = host.Controller.HandleKeyDown(KeyCode.Down, KeyModifiers.Shift);
        _ = host.Pump();
        Assert.Equal(new DataGridCell(0, 1), page.Selection.Anchor);
        Assert.Equal(new DataGridCell(1, 1), page.Selection.Active);

        _ = host.Controller.HandleKeyDown(KeyCode.PageDown, KeyModifiers.None);
        _ = host.Pump();
        Assert.True(page.Selection.Active.RowIndex >= 8);

        int clicksBeforeEnter = page.ClickCount;
        _ = host.Controller.HandleKeyDown(KeyCode.Enter, KeyModifiers.None);
        _ = host.Pump();
        Assert.Equal(clicksBeforeEnter + 1, page.ClickCount);

        _ = host.Controller.HandleKeyDown(KeyCode.A, KeyModifiers.Meta);
        _ = host.Pump();
        Assert.Equal(50, page.Selection.RowSpan);
        Assert.Equal(14, page.Selection.ColumnSpan);

        // 8. DoubleTap: rapid click on same cell fires OnCellDoubleClick, while double-click-then-drag does NOT!
        _ = host.Controller.HandleKeyDown(KeyCode.Home, KeyModifiers.Meta);
        _ = host.Pump();
        _ = PointerDown(host.Controller, 170f, 54f, clickCount: 1);
        _ = PointerUp(host.Controller, 170f, 54f);
        _ = host.Pump();
        _ = PointerDown(host.Controller, 170f, 54f, clickCount: 2);
        _ = PointerUp(host.Controller, 170f, 54f);
        _ = host.Pump();
        Assert.Equal(1, page.DoubleClickCount);
        Assert.Equal(0, page.LastDoubleClick.RowIndex);
        Assert.Equal(0, page.LastDoubleClick.ColumnIndex);

        // Double-click-then-drag 150 pt must NOT fire OnCellDoubleClick!
        _ = PointerDown(host.Controller, 170f, 54f, clickCount: 2);
        _ = PointerMove(host.Controller, 320f, 54f);
        _ = PointerUp(host.Controller, 320f, 54f);
        _ = host.Pump();
        Assert.Equal(1, page.DoubleClickCount);

        // Cross-cell rapid clicks near the border between (0,0) and (0,1) must NOT fire OnCellDoubleClick!
        _ = PointerDown(host.Controller, 219f, 54f, clickCount: 1);
        _ = PointerUp(host.Controller, 219f, 54f);
        _ = host.Pump();
        _ = PointerDown(host.Controller, 222f, 54f, clickCount: 2);
        _ = PointerUp(host.Controller, 222f, 54f);
        _ = host.Pump();
        Assert.Equal(1, page.DoubleClickCount);

        // 9. Memoized DataGrid shifted vertically by an inserted sibling still hit-tests exact cells & headers!
        var shiftPage = new ScheduleGridHost(20, 10) { RowHeaderW = 120f, HeaderH = 36f, RowH = 36f, DefaultColW = 100f, MemoizeGrid = true, TopSpacerHeight = 0f };
        using RaviaTestHost<ScheduleGridHost> shiftHost = RaviaTestHost.Create(shiftPage, new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 460f });
        long memoBefore = shiftHost.ComponentHost.MemoizedSubtreeHitCount;
        shiftPage.TopSpacerHeight = 100f;
        shiftPage.TriggerRerender();
        _ = shiftHost.Pump();
        Assert.True(shiftHost.ComponentHost.MemoizedSubtreeHitCount > memoBefore);
        // Click shifted cell (0, 0) at y = 100 + 36 + 18 = 154 -> must select (0, 0)!
        _ = PointerDown(shiftHost.Controller, 170f, 154f);
        _ = PointerUp(shiftHost.Controller, 170f, 154f);
        _ = shiftHost.Pump();
        Assert.Equal(DataGridCellRange.Single(0, 0), shiftPage.Selection);
        // Click shifted column 1 header at y = 100 + 18 = 118 -> must select column 1!
        _ = PointerDown(shiftHost.Controller, 270f, 118f);
        _ = PointerUp(shiftHost.Controller, 270f, 118f);
        _ = shiftHost.Pump();
        Assert.Equal(1, shiftPage.Selection.MinColumn);
        Assert.Equal(1, shiftPage.Selection.MaxColumn);
        Assert.Equal(20, shiftPage.Selection.RowSpan);
    }

    [Fact]
    public void DataGrid_EdgeAutoScroll_StopsCleanlyAtBoundsReleaseInterruptBlurAndUnmount()
    {
        var page = new ScheduleGridHost(50, 14) { RowHeaderW = 120f, HeaderH = 36f, RowH = 36f, DefaultColW = 100f, WrapInOuterShortcutScope = true };
        using RaviaTestHost<ScheduleGridHost> host = RaviaTestHost.Create(page, new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 400f });

        // Start drag at (0, 0), move into bottom-right edge zone (630, 392) -> auto-scroll activates!
        _ = PointerDown(host.Controller, 170f, 54f);
        _ = host.Pump();
        _ = PointerMove(host.Controller, 630f, 392f);
        _ = host.Pump();
        Assert.True(host.Controller.HasActiveAnimations);

        // Advance time: scroll offsets advance and Active cell extends further down/right!
        _ = host.AdvanceTime(0.4f, stepSeconds: 1f / 60f);
        Assert.True(host.ComponentHost.ScrollStates.TryGetMetrics(page.MountedGrid!.Id, 0x4447_5343u, out float sx, out float sy, out _, out _, out _, out _));
        Assert.True(sx > 20f && sy > 20f);
        Assert.True(page.Selection.MaxRow > 8 && page.Selection.MaxColumn > 4);

        // Releasing pointer immediately stops auto-scroll -> 0.0% idle CPU!
        _ = PointerUp(host.Controller, 630f, 392f);
        _ = host.Pump();
        Assert.False(host.Controller.HasActiveAnimations);

        // Re-engage auto-scroll and resign window key -> disarms immediately!
        _ = PointerDown(host.Controller, 170f, 54f);
        _ = PointerMove(host.Controller, 630f, 392f);
        _ = host.Pump();
        Assert.True(host.Controller.HasActiveAnimations);
        host.Controller.HandleWindowResignKey();
        _ = host.Pump();
        Assert.False(host.Controller.HasActiveAnimations);

        // Re-engage auto-scroll and run all the way to bottom-right bounds -> disarms automatically at bounds!
        _ = PointerDown(host.Controller, 170f, 54f);
        _ = PointerMove(host.Controller, 638f, 398f);
        _ = host.Pump();
        Assert.True(host.Controller.HasActiveAnimations);
        _ = host.AdvanceTime(6.0f, stepSeconds: 1f / 60f);
        Assert.False(host.Controller.HasActiveAnimations);
        _ = PointerUp(host.Controller, 638f, 398f);
        _ = host.Pump();

        // Wheel interrupt on a nested ScrollView/DataGrid immediately clears HasActiveAnimations (0.0% idle CPU)!
        var nestedPage = new ScheduleGridHost(50, 14) { RowHeaderW = 120f, HeaderH = 36f, RowH = 36f, DefaultColW = 100f, WrapInOuterScrollView = true };
        using RaviaTestHost<ScheduleGridHost> nestedHost = RaviaTestHost.Create(nestedPage, new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 400f });
        _ = PointerDown(nestedHost.Controller, 170f, 54f);
        _ = PointerMove(nestedHost.Controller, 630f, 252f);
        _ = nestedHost.Pump();
        Assert.True(nestedHost.Controller.HasActiveAnimations);
        _ = nestedHost.Controller.HandlePointerEvent(new PointerInputEvent(
            PointerEventKind.Scroll,
            x: 300f,
            y: 150f,
            scrollDeltaX: 0f,
            scrollDeltaY: 40f,
            scrollPhase: ScrollPhase.None,
            precise: true));
        Assert.False(nestedHost.Controller.HasActiveAnimations);
        _ = PointerUp(nestedHost.Controller, 630f, 252f);
        _ = nestedHost.Pump();

        // Scrollbar thumb-drag interrupt during active auto-scroll immediately disarms animations!
        _ = PointerDown(nestedHost.Controller, 170f, 54f);
        _ = PointerMove(nestedHost.Controller, 630f, 252f);
        _ = nestedHost.Pump();
        Assert.True(nestedHost.Controller.HasActiveAnimations);
        uint thumbKey = 0;
        ReadOnlySpan<ElementNode> activeNodes = nestedHost.Arena.ActiveNodes;
        for (int i = 0; i < activeNodes.Length; i++)
        {
            if (activeNodes[i].ComponentId == nestedPage.MountedGrid!.Id.Value &&
                activeNodes[i].Style.Background == ColorToken.FromTheme(ThemeColorId.ScrollbarThumb))
            {
                thumbKey = activeNodes[i].StableKey;
                break;
            }
        }

        Assert.NotEqual(0u, thumbKey);
        Assert.True(nestedHost.ComponentHost.ScrollStates.TryBeginThumbDrag(nestedPage.MountedGrid!.Id.Value, thumbKey, 632f, 50f));
        Assert.False(nestedHost.Controller.HasActiveAnimations);
        nestedHost.ComponentHost.ScrollStates.EndThumbDrag();
        _ = PointerUp(nestedHost.Controller, 630f, 252f);
        _ = nestedHost.Pump();

        // Unmounting DataGrid during active auto-scroll immediately disarms animations!
        _ = PointerDown(nestedHost.Controller, 170f, 54f);
        _ = PointerMove(nestedHost.Controller, 630f, 252f);
        _ = nestedHost.Pump();
        Assert.True(nestedHost.Controller.HasActiveAnimations);
        nestedPage.ShowGrid = false;
        nestedPage.TriggerRerender();
        _ = nestedHost.Pump();
        Assert.False(nestedHost.Controller.HasActiveAnimations);
    }

    [Fact]
    public void DataGrid_SteadyState_ZeroGc_ScrollDragHeaderAndKeyboardHotPath()
    {
        var widths = new List<float> { 96f, 110f, 100f, 120f, 96f, 100f, 100f, 100f, 100f, 100f, 100f, 100f, 100f, 100f };
        var page = new ScheduleGridHost(50, 14) { ColWidths = widths };
        using RaviaTestHost<ScheduleGridHost> host = RaviaTestHost.Create(page, new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 400f });

        // Warm up initial selection, focus, drag, edge auto-scroll, header clicks, keyboard, ScrollCellIntoView, and scroll paths.
        _ = PointerDown(host.Controller, 170f, 54f);
        _ = PointerMove(host.Controller, 270f, 90f);
        _ = PointerMove(host.Controller, 630f, 392f);
        _ = host.Controller.TickAnimations(1f / 60f);
        _ = host.Controller.StepIfDirty();
        _ = PointerUp(host.Controller, 630f, 392f);
        _ = host.Pump();
        _ = PointerDown(host.Controller, 270f, 18f);
        _ = PointerUp(host.Controller, 270f, 18f);
        _ = PointerDown(host.Controller, 60f, 90f);
        _ = PointerUp(host.Controller, 60f, 90f);
        _ = host.Pump();
        _ = host.Controller.HandleKeyDown(KeyCode.End, KeyModifiers.Meta);
        _ = host.Pump();
        _ = host.Controller.HandleKeyDown(KeyCode.Home, KeyModifiers.Meta);
        _ = host.Pump();
        _ = host.Controller.HandleKeyDown(KeyCode.Right, KeyModifiers.None);
        _ = host.Pump();
        // Warm interior scroll offset (full leading+trailing row & column overscan pool capacity) before resetting to origin.
        host.ComponentHost.ScrollStates.SetScrollOffset(page.MountedGrid!.Id, 0x4447_5343u, 120f, 160f, host.ComponentHost);
        _ = host.Controller.StepIfDirty();
        host.ComponentHost.ScrollStates.SetScrollOffset(page.MountedGrid!.Id, 0x4447_5343u, 12f, 16f, host.ComponentHost);
        _ = host.Controller.StepIfDirty();
        _ = host.Controller.HandleKeyDown(KeyCode.Down, KeyModifiers.Shift);
        _ = host.Controller.StepIfDirty();

        // Measure 0 B steady-state GC across scroll + drag-selection + edge auto-scroll + header clicks + keyboard + ColumnWidths scan!
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 1; i <= 10; i++)
        {
            host.ComponentHost.ScrollStates.SetScrollOffset(page.MountedGrid!.Id, 0x4447_5343u, i * 12f, i * 16f, host.ComponentHost);
            _ = host.Controller.StepIfDirty();
            _ = host.Controller.HandleKeyDown(KeyCode.Down, KeyModifiers.Shift);
            _ = host.Controller.StepIfDirty();
        }

        // Drag-selection pointer moves + edge auto-scroll tick + header clicks inside 0 B GC window.
        _ = PointerDown(host.Controller, 170f, 54f);
        _ = host.Controller.StepIfDirty();
        _ = PointerMove(host.Controller, 270f, 90f);
        _ = host.Controller.StepIfDirty();
        _ = PointerMove(host.Controller, 630f, 392f);
        _ = host.Controller.StepIfDirty();
        _ = host.Controller.TickAnimations(1f / 60f);
        _ = host.Controller.StepIfDirty();
        _ = PointerUp(host.Controller, 630f, 392f);
        _ = host.Controller.StepIfDirty();
        _ = PointerDown(host.Controller, 270f, 18f);
        _ = PointerUp(host.Controller, 270f, 18f);
        _ = host.Controller.StepIfDirty();
        _ = PointerDown(host.Controller, 60f, 90f);
        _ = PointerUp(host.Controller, 60f, 90f);
        _ = host.Controller.StepIfDirty();

        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, after - before);

        // Verify in-place ColumnWidths mutation updates layout cleanly with 0 B GC!
        widths[0] = 160f;
        page.TriggerRerender();
        long beforeMut = GC.GetAllocatedBytesForCurrentThread();
        _ = host.Controller.StepIfDirty();
        long afterMut = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, afterMut - beforeMut);
    }

    [Fact]
    public void DataGrid_TouchModality_SingleTapSelectsWithoutRawDragCapture()
    {
        var page = new ScheduleGridHost(20, 10);
        using RaviaTestHost<ScheduleGridHost> host = RaviaTestHost.Create(
            page,
            new RaviaTestHostOptions { LogicalWidth = 480f, LogicalHeight = 640f, InputModality = InputModality.Touch });

        _ = PointerDown(host.Controller, 170f, 54f, modality: InputModality.Touch);
        Assert.False(host.Controller.HasRawPointerMoveCapture);
        _ = PointerUp(host.Controller, 170f, 54f, modality: InputModality.Touch);
        _ = host.Pump();
        Assert.Equal(DataGridCellRange.Single(0, 0), page.Selection);
    }

    [Fact]
    public void DataGrid_SelectionModes_HeaderContextMenus_KeyboardEdges_AndStructEquality()
    {
        var page = new ScheduleGridHost(20, 10) { RowHeaderW = 120f, HeaderH = 36f, RowH = 36f, DefaultColW = 100f };
        using RaviaTestHost<ScheduleGridHost> host = RaviaTestHost.Create(
            page,
            new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 400f, PlatformPrimaryModifier = KeyModifiers.Meta });

        // Header Shift+Click & right-click context menu across corner, col header, row header.
        _ = PointerDown(host.Controller, 270f, 18f);
        _ = PointerUp(host.Controller, 270f, 18f);
        _ = host.Pump();
        _ = PointerDown(host.Controller, 470f, 18f, KeyModifiers.Shift);
        _ = PointerUp(host.Controller, 470f, 18f, KeyModifiers.Shift);
        _ = host.Pump();
        Assert.Equal(3, page.Selection.ColumnSpan);

        _ = PointerDown(host.Controller, 60f, 90f);
        _ = PointerUp(host.Controller, 60f, 90f);
        _ = host.Pump();
        _ = PointerDown(host.Controller, 60f, 162f, KeyModifiers.Shift);
        _ = PointerUp(host.Controller, 60f, 162f, KeyModifiers.Shift);
        _ = host.Pump();
        Assert.Equal(3, page.Selection.RowSpan);

        _ = PointerDown(host.Controller, 40f, 18f, button: PointerButton.Secondary);
        _ = PointerUp(host.Controller, 40f, 18f, button: PointerButton.Secondary);
        _ = host.Pump();
        Assert.Equal(DataGridRegion.Corner, page.LastContextMenu.Region);

        _ = PointerDown(host.Controller, 270f, 18f, button: PointerButton.Secondary);
        _ = PointerUp(host.Controller, 270f, 18f, button: PointerButton.Secondary);
        _ = host.Pump();
        Assert.Equal(DataGridRegion.ColumnHeader, page.LastContextMenu.Region);

        _ = PointerDown(host.Controller, 60f, 90f, button: PointerButton.Secondary);
        _ = PointerUp(host.Controller, 60f, 90f, button: PointerButton.Secondary);
        _ = host.Pump();
        Assert.Equal(DataGridRegion.RowHeader, page.LastContextMenu.Region);

        // Keyboard End, Cmd+End, Left, Up, PageUp, Space, ClearSelection.
        _ = host.Controller.HandleKeyDown(KeyCode.End, KeyModifiers.Meta);
        _ = host.Pump();
        Assert.Equal(new DataGridCell(19, 9), page.Selection.Active);

        _ = host.Controller.HandleKeyDown(KeyCode.Left, KeyModifiers.None);
        _ = host.Controller.HandleKeyDown(KeyCode.Up, KeyModifiers.None);
        _ = host.Controller.HandleKeyDown(KeyCode.PageUp, KeyModifiers.None);
        _ = host.Controller.HandleKeyDown(KeyCode.Space, KeyModifiers.None);
        _ = host.Pump();
        Assert.True(page.Selection.Active.RowIndex < 18);

        page.MountedGrid!.ClearSelection();
        Assert.True(page.MountedGrid.CurrentSelection.IsEmpty);
        Assert.False(host.Controller.HasMatchingShortcut(KeyCode.C, KeyModifiers.Meta, isRepeat: false));

        // SingleCell & None modes clamp selection cleanly.
        page.Mode = DataGridSelectionMode.SingleCell;
        page.Selection = new DataGridCellRange(new DataGridCell(0, 0), new DataGridCell(3, 3));
        page.TriggerRerender();
        _ = host.Pump();
        Assert.Equal(1, page.MountedGrid.CurrentSelection.RowSpan);
        Assert.Equal(1, page.MountedGrid.CurrentSelection.ColumnSpan);

        page.Mode = DataGridSelectionMode.None;
        page.TriggerRerender();
        _ = host.Pump();
        Assert.True(page.MountedGrid.CurrentSelection.IsEmpty);

        // Struct equality/hash coverage.
        var c1 = new DataGridCell(1, 2);
        var c2 = new DataGridCell(1, 2);
        Assert.Equal(c1.GetHashCode(), c2.GetHashCode());
        Assert.True(c1.Equals((object)c2));
        Assert.False(c1.Equals((object)"nope"));
        var r1 = new DataGridCellRange(c1, new DataGridCell(2, 3));
        var r2 = new DataGridCellRange(c1, new DataGridCell(2, 3));
        Assert.Equal(r1.GetHashCode(), r2.GetHashCode());
        Assert.True(r1.Equals((object)r2));
        Assert.False(r1.Equals((object)"nope"));
        Assert.False(DataGridCellRange.Empty.Contains(0, 0));
        Assert.False(DataGridCellRange.Empty.IntersectsRow(0));
        Assert.False(DataGridCellRange.Empty.IntersectsColumn(0));
    }
}
