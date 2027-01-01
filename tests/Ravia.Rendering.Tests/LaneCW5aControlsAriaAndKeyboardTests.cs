using Ravia.Controls;
using Ravia.Host;
using Ravia.Testing;
using Xunit;

namespace Ravia.Rendering.Tests;

/// <summary>
/// Wave 5B Slice C5a (<c>M12c.1</c>) Accessibility v2 and keyboard contract tests across
/// <c>Ravia.Controls</c> v1+v2 (Must-Fail Matrix Rows #1, #2, #3, #4).
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCW5aControlsAriaAndKeyboardTests
{
    private static AccessibilityNode[] BuildA11yNodes<T>(RaviaTestHost<T> host) where T : RaviaComponent
    {
        InteractionSnapshot snap = default;
        return AccessibilityTreeBuilder.Build(host.Arena, host.ComponentHost, in snap).Nodes.ToArray();
    }

    private static void ClickAt<T>(RaviaTestHost<T> host, float x, float y) where T : RaviaComponent
    {
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, x, y, PointerButton.None));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, x, y, PointerButton.Primary));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, x, y, PointerButton.Primary));
        _ = host.PumpAndSettle();
    }

    // ───────────────────────────── Must-Fail Matrix Row #1 ─────────────────────────────
    [Fact]
    public void DataGrid_TableRowHeadersCornerAndCells_And_ContinuousScrollZeroGc()
    {
        // 1. Fixed-height (!measured) mode with sticky row header gutter, corner cell, SortMode = None AND Single.
        var fixedScene = new DataGridAriaScene(rowCount: 80, colCount: 4, rowHeaderW: 60f, measured: false, sortMode: DataGridSortMode.None);
        using (RaviaTestHost<DataGridAriaScene> host = RaviaTestHost.Create(
                   fixedScene,
                   new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 360f }))
        {
            _ = host.PumpAndSettle();
            _ = host.PumpAndSettle();

            AccessibilityNode[] nodes = BuildA11yNodes(host);

            // Root Table with RowCount = 80 + 1 header row, ColumnCount = 4 + 1 row-header column.
            AccessibilityNode table = Assert.Single(nodes, n => n.Role == AccessibilityRole.Table);
            Assert.Equal("Metrics grid", table.Label);
            Assert.Equal(81, table.TableCellInfo.RowCount);
            Assert.Equal(5, table.TableCellInfo.ColumnCount);

            // Clickable surface containers MUST be Group (not leaf Button swallowing descendants).
            Assert.DoesNotContain(nodes, n => n.Role == AccessibilityRole.Button && n.ChildIndices.Length == 0 && n.Bounds.Width > 300f);

            // Header TableRow + fixed-height body TableRows with valid non-zero bounds.
            AccessibilityNode[] tableRows = nodes.Where(n => n.Role == AccessibilityRole.TableRow).ToArray();
            Assert.True(tableRows.Length >= 5, $"Expected header + body TableRows in fixed mode, got {tableRows.Length}.");
            Assert.All(tableRows, r =>
            {
                Assert.True(r.Bounds.Width > 10f, $"TableRow {r.TableCellInfo.RowIndex} had zero/collapsed width {r.Bounds.Width}.");
                Assert.True(r.Bounds.Height > 10f, $"TableRow {r.TableCellInfo.RowIndex} had zero/collapsed height {r.Bounds.Height}.");
            });

            // Corner TableCell(0, 0, IsHeader: true).
            Assert.Contains(nodes, n =>
                n.Role == AccessibilityRole.TableCell &&
                n.TableCellInfo.IsHeader &&
                n.TableCellInfo.RowIndex == 0 &&
                n.TableCellInfo.ColumnIndex == 0);

            // Column headers emitted unconditionally even when SortMode == None, shifted by colOffset = 1.
            Assert.Contains(nodes, n =>
                n.Role == AccessibilityRole.TableCell &&
                n.TableCellInfo.IsHeader &&
                n.TableCellInfo.RowIndex == 0 &&
                n.TableCellInfo.ColumnIndex == 1);

            // Sticky row headers directly under RowHeaderBarKey Group: ColumnIndex == 0, RowIndex >= 1, IsHeader == true.
            Assert.Contains(nodes, n =>
                n.Role == AccessibilityRole.TableCell &&
                n.TableCellInfo.IsHeader &&
                n.TableCellInfo.ColumnIndex == 0 &&
                n.TableCellInfo.RowIndex == 1);

            // Realized body cells: IsHeader == false, ColumnIndex >= 1, Selected on (0,0) -> (RowIndex 1, ColIndex 1), zero ValueUtf8.
            AccessibilityNode[] bodyCells = nodes
                .Where(n => n.Role == AccessibilityRole.TableCell && !n.TableCellInfo.IsHeader)
                .ToArray();
            Assert.NotEmpty(bodyCells);
            Assert.Contains(bodyCells, c =>
                c.TableCellInfo.RowIndex == 1 &&
                c.TableCellInfo.ColumnIndex == 1 &&
                (c.States & AccessibilityStates.Selected) != 0);
            Assert.Contains(bodyCells, c =>
                c.TableCellInfo.RowIndex == 2 &&
                c.TableCellInfo.ColumnIndex == 2 &&
                (c.States & AccessibilityStates.Selected) == 0);
            Assert.All(bodyCells, c => Assert.Null(c.Value));

            // Continuous multi-page vertical scrolling allocates 0 B GC (bounded viewport pool-slot keys!).
            int scrollRow = 0;
            ZeroGcAssert.AssertZeroAllocations(
                () =>
                {
                    scrollRow += 6;
                    if (scrollRow >= 75)
                    {
                        scrollRow = 0;
                    }

                    fixedScene.Grid!.ScrollCellIntoView(scrollRow, 0);
                    _ = host.StepFrame();
                },
                warmupIterations: 6,
                measuredIterations: 24,
                label: "DataGrid.ContinuousMultiPageScroll");
        }

        // 2. Measured mode + SortMode = Single preserves header sort Value alongside TableCell(IsHeader: true) + body TableRows.
        var measuredScene = new DataGridAriaScene(rowCount: 30, colCount: 3, rowHeaderW: 0f, measured: true, sortMode: DataGridSortMode.Single);
        using (RaviaTestHost<DataGridAriaScene> host = RaviaTestHost.Create(
                   measuredScene,
                   new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 360f }))
        {
            _ = host.PumpAndSettle();
            _ = host.PumpAndSettle();
            // Click column header 0 to activate ascending sort so FormatSortValue populates non-empty sort metadata.
            ClickAt(host, 50f, 18f);
            AccessibilityNode[] nodes = BuildA11yNodes(host);

            AccessibilityNode table = Assert.Single(nodes, n => n.Role == AccessibilityRole.Table);
            Assert.Equal(31, table.TableCellInfo.RowCount);
            Assert.Equal(3, table.TableCellInfo.ColumnCount);
            Assert.True(nodes.Count(n => n.Role == AccessibilityRole.TableRow) >= 4);
            Assert.Contains(nodes, n =>
                n.Role == AccessibilityRole.TableCell &&
                n.TableCellInfo.IsHeader &&
                n.TableCellInfo.RowIndex == 0 &&
                n.TableCellInfo.ColumnIndex == 0 &&
                n.Value is { Length: > 0 } v &&
                v.StartsWith("sorted ascending", StringComparison.Ordinal));

            // Dynamically switching SortMode to None MUST clear stale header sort AccessibilityValue.
            measuredScene.Grid!.SortMode = DataGridSortMode.None;
            measuredScene.TriggerRender();
            _ = host.PumpAndSettle();
            AccessibilityNode[] unsortedNodes = BuildA11yNodes(host);
            AccessibilityNode[] colHeadersAfterDisable = unsortedNodes
                .Where(n => n.Role == AccessibilityRole.TableCell && n.TableCellInfo.IsHeader && n.TableCellInfo.RowIndex == 0)
                .ToArray();
            Assert.NotEmpty(colHeadersAfterDisable);
            Assert.All(colHeadersAfterDisable, h => Assert.Null(h.Value));
        }
    }

    // ───────────────────────────── Must-Fail Matrix Row #2 ─────────────────────────────
    [Fact]
    public void Calendar_DayCellsPreserveButtonPressAndLabel_WithSelectedDisabledStates()
    {
        var scene = new CalendarAriaScene();
        using RaviaTestHost<CalendarAriaScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 420f, LogicalHeight = 460f });
        _ = host.PumpAndSettle();

        AccessibilityNode[] nodes = BuildA11yNodes(host);

        // Zero orphaned TableCells outside any Table.
        Assert.DoesNotContain(nodes, n => n.Role == AccessibilityRole.TableCell);

        // Weekday header group ("Weekdays") with full weekday names + day grid group ("Calendar days").
        Assert.Contains(nodes, n => n.Role == AccessibilityRole.Group && n.Label == "Weekdays");
        Assert.Contains(nodes, n => n.Role == AccessibilityRole.StaticText && n.Label == "Monday");
        Assert.Contains(nodes, n => n.Role == AccessibilityRole.StaticText && n.Label == "Sunday");
        Assert.Contains(nodes, n => n.Role == AccessibilityRole.Group && n.Label == "Calendar days");

        // Selected day (2026-06-15): Button with Press action intact, explicit Label "15", ISO Value, and Selected state.
        AccessibilityNode selectedDay = Assert.Single(nodes, n => n.Role == AccessibilityRole.Button && n.Value == "2026-06-15");
        Assert.Equal("15", selectedDay.Label);
        Assert.True((selectedDay.Actions & AccessibilityActions.Press) != 0);
        Assert.True((selectedDay.States & AccessibilityStates.Selected) != 0);
        Assert.True((selectedDay.States & AccessibilityStates.Disabled) == 0);

        // Disabled out-of-range day (2026-06-05 < MinDate 2026-06-10): Button with Disabled state & Actions stripped.
        AccessibilityNode disabledDay = Assert.Single(nodes, n => n.Role == AccessibilityRole.Button && n.Value == "2026-06-05");
        Assert.Equal("5", disabledDay.Label);
        Assert.True((disabledDay.States & AccessibilityStates.Disabled) != 0);
        Assert.Equal(AccessibilityActions.None, disabledDay.Actions);
    }

    // ───────────────────────────── Must-Fail Matrix Row #3 ─────────────────────────────
    [Fact]
    public async Task AdaptiveScaffold_NavigationDrawer_Carousel_FocusScope_And_ControlContracts()
    {
        // 1. AdaptiveScaffold (Expanded + Compact Drawer hamburger): TabList + FocusScope + Tab/Selected + arrow focus & Enter activation.
        var scaffoldScene = new AdaptiveScaffoldAriaScene();
        using (RaviaTestHost<AdaptiveScaffoldAriaScene> host = RaviaTestHost.Create(
                   scaffoldScene,
                   new RaviaTestHostOptions { LogicalWidth = 1024f, LogicalHeight = 640f }))
        {
            _ = host.PumpAndSettle();
            AccessibilityNode[] nodes = BuildA11yNodes(host);

            Assert.Contains(nodes, n => n.Role == AccessibilityRole.TabList && n.Label == "Workspace nav");
            AccessibilityNode homeTab = Assert.Single(nodes, n => n.Role == AccessibilityRole.Tab && n.Label == "Home");
            AccessibilityNode filesTab = Assert.Single(nodes, n => n.Role == AccessibilityRole.Tab && n.Label == "Files");
            Assert.True((homeTab.States & AccessibilityStates.Selected) != 0);
            Assert.True((filesTab.States & AccessibilityStates.Selected) == 0);

            // Focus first tab, arrow Down via FocusScope(Directional2D | Wrap) -> focus moves cleanly to Files, Enter activates it!
            ClickAt(host, homeTab.Bounds.X + 8f, homeTab.Bounds.Y + 8f);
            await host.SendKeyAsync(KeyCode.Down);
            _ = host.PumpAndSettle();
            await host.SendKeyAsync(KeyCode.Enter);
            _ = host.PumpAndSettle();
            Assert.Equal(1, scaffoldScene.SelectedIndex);
        }

        // Compact drawer mode: hamburger trigger exposes Collapsed -> Expanded, NavigationDrawer exposes TabList + Tab.
        var drawerScene = new AdaptiveScaffoldAriaScene { CompactDrawerMode = true };
        using (RaviaTestHost<AdaptiveScaffoldAriaScene> host = RaviaTestHost.Create(
                   drawerScene,
                   new RaviaTestHostOptions { LogicalWidth = 390f, LogicalHeight = 760f }))
        {
            _ = host.PumpAndSettle();
            AccessibilityNode[] closedNodes = BuildA11yNodes(host);
            AccessibilityNode hamburgerClosed = Assert.Single(closedNodes, n => n.Label == "Open navigation menu");
            Assert.True((hamburgerClosed.States & AccessibilityStates.Collapsed) != 0);

            ClickAt(host, hamburgerClosed.Bounds.X + 8f, hamburgerClosed.Bounds.Y + 8f);
            AccessibilityNode[] openNodes = BuildA11yNodes(host);
            // Modal NavigationDrawer isolates the AccessibilityTree to the modal Dialog + TabList + Tabs,
            // while the underlying hamburger button carries Expanded in the arena metadata table.
            Assert.Contains(openNodes, n => n.Role == AccessibilityRole.Dialog && (n.States & AccessibilityStates.Modal) != 0);
            Assert.Contains(openNodes, n => n.Role == AccessibilityRole.TabList);
            Assert.Contains(openNodes, n => n.Role == AccessibilityRole.Tab && n.Label == "Home" && (n.States & AccessibilityStates.Selected) != 0);
            Assert.True(
                host.ComponentHost.AccessibilityMetadata.TryGetV2MetadataForNode(
                    hamburgerClosed.ArenaNodeIndex,
                    out AccessibilityStates hamburgerOpenStates,
                    out _,
                    out _,
                    out _) &&
                (hamburgerOpenStates & AccessibilityStates.Expanded) != 0);
        }

        // 2. Carousel: Group root + TabList dot strip + FocusScope + Tab/Selected + Right/Enter activates slide 1!
        var carouselScene = new CarouselAriaScene();
        using (RaviaTestHost<CarouselAriaScene> host = RaviaTestHost.Create(
                   carouselScene,
                   new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 320f }))
        {
            _ = host.PumpAndSettle();
            AccessibilityNode[] nodes = BuildA11yNodes(host);

            Assert.Contains(nodes, n => n.Role == AccessibilityRole.Group && n.Label == "Featured carousel");
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.TabList && n.Label == "Slides");
            AccessibilityNode[] dots = nodes.Where(n => n.Role == AccessibilityRole.Tab).ToArray();
            Assert.Equal(3, dots.Length);
            Assert.True((dots[0].States & AccessibilityStates.Selected) != 0);

            ClickAt(host, dots[0].Bounds.X + (dots[0].Bounds.Width * 0.5f), dots[0].Bounds.Y + (dots[0].Bounds.Height * 0.5f));
            await host.SendKeyAsync(KeyCode.Right);
            _ = host.PumpAndSettle();
            await host.SendKeyAsync(KeyCode.Enter);
            _ = host.PumpAndSettle();
            Assert.Equal(1, carouselScene.ActiveIndex);
        }

        // 3. SplitView: Resizable=true exposes Slider + focus/resize, and Resizable=false removes focus/resize cursor cleanly!
        var splitScene = new SplitViewFixedAriaScene { Resizable = true };
        using (RaviaTestHost<SplitViewFixedAriaScene> host = RaviaTestHost.Create(
                   splitScene,
                   new RaviaTestHostOptions { LogicalWidth = 1024f, LogicalHeight = 640f }))
        {
            _ = host.PumpAndSettle();
            AccessibilityNode[] resizableNodes = BuildA11yNodes(host);
            AccessibilityNode divider = Assert.Single(resizableNodes, n => n.Role == AccessibilityRole.Slider);
            Assert.True((divider.States & AccessibilityStates.Disabled) == 0);
            ref readonly ElementNode arenaResizable = ref host.Arena.ActiveNodes[(int)divider.ArenaNodeIndex];
            Assert.True((arenaResizable.InteractionFlags & InteractionFlags.Focusable) != 0);

            splitScene.Resizable = false;
            splitScene.MarkDirty();
            _ = host.PumpAndSettle();
            AccessibilityNode[] fixedNodes = BuildA11yNodes(host);
            Assert.DoesNotContain(fixedNodes, n => n.Role == AccessibilityRole.Slider && (n.States & AccessibilityStates.Disabled) == 0);
            foreach (ElementNode node in host.Arena.ActiveNodes)
            {
                Assert.Equal(InteractionFlags.None, node.InteractionFlags & (InteractionFlags.Focusable | InteractionFlags.PointerCapture));
            }
        }

        // 4. BottomSheet: Dialog + AriaLabel + "Detent 1 of 3" Value + HandleKey Up/Down + Escape (UiEventKind.Close) dismiss.
        var sheetScene = new BottomSheetAriaScene();
        using (RaviaTestHost<BottomSheetAriaScene> host = RaviaTestHost.Create(
                   sheetScene,
                   new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 700f }))
        {
            _ = host.PumpAndSettle();
            AccessibilityNode[] nodes = BuildA11yNodes(host);
            AccessibilityNode dialog = Assert.Single(nodes, n => n.Role == AccessibilityRole.Dialog && n.Label == "Filters sheet");
            Assert.Equal("Detent 1 of 3", dialog.Value);

            AccessibilityNode handle = Assert.Single(nodes, n => n.Label == "Sheet drag handle");
            ClickAt(host, handle.Bounds.X + 8f, handle.Bounds.Y + 4f);
            await host.SendKeyAsync(KeyCode.Up);
            _ = host.PumpAndSettle();
            Assert.Equal(1, sheetScene.DetentIndex);

            AccessibilityNode dialog2 = Assert.Single(BuildA11yNodes(host), n => n.Role == AccessibilityRole.Dialog && n.Label == "Filters sheet");
            Assert.Equal("Detent 2 of 3", dialog2.Value);

            await host.SendKeyAsync(KeyCode.Down);
            _ = host.PumpAndSettle();
            Assert.Equal(0, sheetScene.DetentIndex);

            await host.SendKeyAsync(KeyCode.Escape);
            _ = host.PumpAndSettle();
            Assert.False(sheetScene.IsVisible);
        }

        // 5. Stacked OverlayHost modals: distinct keys per entry.Id, Heading(level: 2) with non-empty Label, and Modal omitted when closing.
        var overlays = new OverlayController();
        var overlayScene = new OverlayHostAriaScene(overlays);
        using (RaviaTestHost<OverlayHostAriaScene> host = RaviaTestHost.Create(
                   overlayScene,
                   new RaviaTestHostOptions { LogicalWidth = 900f, LogicalHeight = 640f }))
        {
            _ = host.PumpAndSettle();
            _ = overlays.ShowConfirmAsync(new ConfirmDialogOptions("First Modal", "Body 1"));
            _ = overlays.ShowConfirmAsync(new ConfirmDialogOptions("Second Modal", "Body 2"));
            _ = host.PumpAndSettle();

            // Both modals are mounted in the arena with distinct entry.Id-keyed PanelKeySalt/TitleKeySalt nodes;
            // AccessibilityTreeBuilder isolates to the topmost focus-trapped modal ("Second Modal").
            AccessibilityNode[] stackedNodes = BuildA11yNodes(host);
            AccessibilityNode topDialog = Assert.Single(stackedNodes, n => n.Role == AccessibilityRole.Dialog);
            Assert.Equal("Second Modal", topDialog.Label);
            Assert.True((topDialog.States & AccessibilityStates.Modal) != 0);
            Assert.Contains(stackedNodes, n => n.Role == AccessibilityRole.Heading && n.HeadingLevel == 2 && n.Label == "Second Modal");
            Assert.Contains(stackedNodes, n => n.Role == AccessibilityRole.Group && n.Label == "Second Modal");

            // Verify both stacked modal panels have distinct StableKeys in the arena (zero key collision).
            HashSet<uint> modalPanelKeys = [];
            ReadOnlySpan<ElementNode> arenaNodes = host.Arena.ActiveNodes;
            for (int i = 0; i < arenaNodes.Length; i++)
            {
                if (host.ComponentHost.AccessibilityMetadata.TryGetNodeMetadata((uint)i, out NodeMetadataSnapshot meta) &&
                    meta.HasRoleOverride &&
                    meta.RoleOverride == AccessibilityRole.Dialog)
                {
                    modalPanelKeys.Add(arenaNodes[i].StableKey);
                }
            }

            Assert.Equal(2, modalPanelKeys.Count);

            // Dismiss top modal -> while exiting (isClosing == true), Modal flag MUST be omitted on the closing dialog,
            // while "First Modal" remains intact underneath with Dialog + Modal + Heading(level: 2)!
            Assert.True(overlays.DismissTopModal());
            _ = host.StepFrame();
            bool sawClosingNonModal = false;
            bool sawFirstStillModal = false;
            ReadOnlySpan<ElementNode> closingArenaNodes = host.Arena.ActiveNodes;
            for (int i = 0; i < closingArenaNodes.Length; i++)
            {
                if (host.ComponentHost.AccessibilityMetadata.TryGetNodeMetadata((uint)i, out NodeMetadataSnapshot meta) &&
                    meta.HasRoleOverride &&
                    meta.RoleOverride == AccessibilityRole.Dialog)
                {
                    _ = host.ComponentHost.AccessibilityMetadata.TryGetV2MetadataForNode(
                        (uint)i,
                        out AccessibilityStates st,
                        out _,
                        out _,
                        out _);
                    if (meta.Label == "Second Modal" && (st & AccessibilityStates.Modal) == 0)
                    {
                        sawClosingNonModal = true;
                    }
                    else if (meta.Label == "First Modal" && (st & AccessibilityStates.Modal) != 0)
                    {
                        sawFirstStillModal = true;
                    }
                }
            }

            Assert.True(sawClosingNonModal, "Expected closing 'Second Modal' dialog to omit AccessibilityStates.Modal.");
            Assert.True(sawFirstStillModal, "Expected underlying 'First Modal' dialog to retain AccessibilityStates.Modal.");

            // After exit settles, "First Modal" is the sole active Dialog with Heading(level: 2) and non-empty Label.
            _ = host.PumpAndSettle();
            AccessibilityNode[] settledNodes = BuildA11yNodes(host);
            AccessibilityNode firstDialog = Assert.Single(settledNodes, n => n.Role == AccessibilityRole.Dialog);
            Assert.Equal("First Modal", firstDialog.Label);
            Assert.True((firstDialog.States & AccessibilityStates.Modal) != 0);
            Assert.Contains(settledNodes, n => n.Role == AccessibilityRole.Heading && n.HeadingLevel == 2 && n.Label == "First Modal");
        }
    }

    // ───────────────────────────── Must-Fail Matrix Row #4 ─────────────────────────────
    [Fact]
    public void AllV1V2Controls_AccessibilityV2States_And_CompositeZeroGcRender()
    {
        var overlays = new OverlayController();
        var scene = new CompositeControlsAriaScene(overlays);
        using (RaviaTestHost<CompositeControlsAriaScene> host = RaviaTestHost.Create(
                   scene,
                   new RaviaTestHostOptions { LogicalWidth = 1200f, LogicalHeight = 2400f }))
        {
            for (int f = 0; f < 4; f++) _ = host.StepFrame();
            _ = overlays.ShowSnackbar(new SnackbarOptions("Saved draft", ActionLabel: "Undo", Severity: SnackbarSeverity.Info, Duration: TimeSpan.Zero));
            _ = overlays.ShowSnackbar(new SnackbarOptions("Sync failed", Severity: SnackbarSeverity.Error, Duration: TimeSpan.Zero));
            for (int f = 0; f < 4; f++) _ = host.StepFrame();

            AccessibilityNode[] nodes = BuildA11yNodes(host);

            // Checkbox (Mixed, Checked+Disabled)
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.CheckBox && n.Label == "Mixed check" && n.Value == "Mixed" && (n.States & AccessibilityStates.Mixed) != 0);
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.CheckBox && n.Label == "Disabled check" && n.Value == "Checked" && (n.States & (AccessibilityStates.Checked | AccessibilityStates.Disabled)) == (AccessibilityStates.Checked | AccessibilityStates.Disabled));

            // Switch
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.Switch && n.Label == "Auto save" && n.Value == "On" && (n.States & AccessibilityStates.Checked) != 0);
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.Switch && n.Label == "Locked switch" && (n.States & AccessibilityStates.Disabled) != 0);

            // RadioGroup + RadioButton
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.Group && n.Label == "Plan tier" && (n.States & AccessibilityStates.Disabled) != 0);
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.CheckBox && n.Label == "Pro tier" && n.Value == "Selected" && (n.States & (AccessibilityStates.Checked | AccessibilityStates.Selected | AccessibilityStates.Disabled)) == (AccessibilityStates.Checked | AccessibilityStates.Selected | AccessibilityStates.Disabled));

            // Slider & RangeSlider
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.Slider && n.Label == "Disabled slider" && (n.States & AccessibilityStates.Disabled) != 0);
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.Slider && n.Label == "Disabled range" && (n.States & AccessibilityStates.Disabled) != 0);

            // SegmentedControl
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.TabList && n.Label == "View mode" && (n.States & AccessibilityStates.Disabled) != 0);
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.Tab && n.Value == "Selected" && (n.States & (AccessibilityStates.Selected | AccessibilityStates.Disabled)) == (AccessibilityStates.Selected | AccessibilityStates.Disabled));

            // NumericField (Disabled + bounded steppers)
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.SpinButton && n.Label == "Quantity" && (n.States & AccessibilityStates.Disabled) != 0);
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.Button && n.Label == "Decrease value" && (n.States & AccessibilityStates.Disabled) != 0);

            // TagInput + Chip
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.Group && n.Label == "Labels input" && (n.States & AccessibilityStates.Disabled) != 0);
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.Button && n.Label == "Remove chip" && (n.States & AccessibilityStates.Disabled) != 0);

            // TabBar + TabView
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.Tab && n.Label == "Overview" && (n.States & AccessibilityStates.Selected) != 0);
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.Tab && n.Label == "Locked tab" && (n.States & AccessibilityStates.Disabled) != 0);
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.Group && n.Label == "Inspector panel");

            // ProgressBar & Spinner
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.ProgressBar && n.Label == "Uploading" && (n.States & AccessibilityStates.Busy) != 0);
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.Status && n.Label == "Loading spinner" && (n.States & (AccessibilityStates.Busy | AccessibilityStates.LivePolite)) == (AccessibilityStates.Busy | AccessibilityStates.LivePolite));

            // Form & ValidationMessage
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.Group && n.Label == "Profile form");
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.Status && (n.States & (AccessibilityStates.LiveAssertive | AccessibilityStates.Invalid)) == (AccessibilityStates.LiveAssertive | AccessibilityStates.Invalid));

            // SnackbarPresenter (Info -> LivePolite, Error -> LiveAssertive, Action/Dismiss buttons preserved)
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.Status && n.Label == "Saved draft" && (n.States & AccessibilityStates.LivePolite) != 0);
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.Status && n.Label == "Sync failed" && (n.States & AccessibilityStates.LiveAssertive) != 0);
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.Button && n.Label == "Undo");

            // Menu & Menu.Submenu verified when opened below (since Menu uses trapFocus: true).

            // DatePicker, TimePicker, DateTimePicker, DateRangePicker
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.ComboBox && n.Label == "Start date" && (n.States & (AccessibilityStates.Collapsed | AccessibilityStates.Disabled)) == (AccessibilityStates.Collapsed | AccessibilityStates.Disabled));
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.ComboBox && n.Label == "Alarm time" && (n.States & AccessibilityStates.Collapsed) != 0);
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.ComboBox && n.Label == "Meeting slot" && (n.States & AccessibilityStates.Collapsed) != 0);
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.ComboBox && n.Label == "Trip dates" && (n.States & AccessibilityStates.Collapsed) != 0);

            // SearchBar & TimeSelector (Disabled)
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.TextInput && n.Label == "Global search" && (n.States & AccessibilityStates.Disabled) != 0);
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.SpinButton && n.Label == "Hour" && (n.States & AccessibilityStates.Disabled) != 0);
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.Button && n.Label == "Toggle AM or PM" && (n.States & AccessibilityStates.Disabled) != 0);

            // Select.Popover disabled option & Autocomplete.Popup desktop Selected row (verified via dedicated open popups below).
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.ComboBox && n.Label == "Pick option" && (n.States & AccessibilityStates.Collapsed) != 0);
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.ComboBox && n.Label == "Language");

            // ReorderableList disabled row
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.Group && (n.States & AccessibilityStates.Disabled) != 0);

            // SliverAppBar (Heading level 1 + non-empty Label), SliverHeader (Heading level 2 + non-empty Label + preserved Trailing button!), VirtualizeGrid (Group)
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.Heading && n.HeadingLevel == 1 && n.Label == "Dashboard");
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.Heading && n.HeadingLevel == 2 && n.Label == "Recent Items");
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.Button && n.Label == "Filter items");

            // PagerView ("Page 2 of 3") & ColorPicker.Popover (ComboBox + Collapsed + Disabled)
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.Group && n.Label == "Story pager" && n.Value == "Page 2 of 3");
            Assert.Contains(nodes, n => n.Role == AccessibilityRole.ComboBox && n.Label == "Accent swatch" && (n.States & (AccessibilityStates.Collapsed | AccessibilityStates.Disabled)) == (AccessibilityStates.Collapsed | AccessibilityStates.Disabled));

            // Composite 0 B steady-state GC render verification!
            ZeroGcAssert.AssertZeroAllocations(
                () =>
                {
                    scene.MarkDirty();
                    _ = host.StepFrame();
                },
                warmupIterations: 4,
                measuredIterations: 12,
                label: "CompositeControlsAriaScene.SteadyStateRender");

            // Open Select popover and verify disabled option carries Disabled state.
            AccessibilityNode selectTrigger = Assert.Single(nodes, n => n.Role == AccessibilityRole.ComboBox && n.Label == "Pick option");
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, selectTrigger.Bounds.X + 12f, selectTrigger.Bounds.Y + 12f, PointerButton.Primary));
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, selectTrigger.Bounds.X + 12f, selectTrigger.Bounds.Y + 12f, PointerButton.Primary));
            for (int f = 0; f < 4; f++) _ = host.StepFrame();
            AccessibilityNode[] selectOpenNodes = BuildA11yNodes(host);
            Assert.Contains(selectOpenNodes, n => n.Role == AccessibilityRole.Button && n.Label == "Unavailable option" && (n.States & AccessibilityStates.Disabled) != 0);
            Assert.Contains(selectOpenNodes, n => n.Role == AccessibilityRole.Button && n.Label == "Enabled option" && (n.States & AccessibilityStates.Selected) != 0);

            // Dismiss Select popover (Escape), then open desktop Autocomplete inline popup and verify Selected state on active row.
            _ = host.Controller.HandleKeyDown(KeyCode.Escape);
            _ = host.Controller.HandleKeyUp(KeyCode.Escape);
            for (int f = 0; f < 4; f++) _ = host.StepFrame();

            AccessibilityNode acTrigger = Assert.Single(nodes, n => n.Role == AccessibilityRole.ComboBox && n.Label == "Language");
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, acTrigger.Bounds.X + 12f, acTrigger.Bounds.Y + 12f, PointerButton.Primary));
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, acTrigger.Bounds.X + 12f, acTrigger.Bounds.Y + 12f, PointerButton.Primary));
            for (int f = 0; f < 4; f++) _ = host.StepFrame();
            AccessibilityNode[] acOpenNodes = BuildA11yNodes(host);
            Assert.Contains(acOpenNodes, n => n.Role == AccessibilityRole.Button && n.Label == "Rust" && (n.States & AccessibilityStates.Selected) != 0);

            // Open Menu overlay and verify Popover + Disabled item + Collapsed submenu item.
            scene.MenuOpen = true;
            scene.MarkDirty();
            for (int f = 0; f < 4; f++) _ = host.StepFrame();
            AccessibilityNode[] menuOpenNodes = BuildA11yNodes(host);
            Assert.Contains(menuOpenNodes, n => n.Role == AccessibilityRole.Popover);
            Assert.Contains(menuOpenNodes, n => n.Role == AccessibilityRole.Button && n.Label == "Disabled action" && (n.States & AccessibilityStates.Disabled) != 0);
            Assert.Contains(menuOpenNodes, n => n.Role == AccessibilityRole.Button && n.Label == "More tools" && (n.States & AccessibilityStates.Collapsed) != 0);
        }

        // Also verify AutocompleteSheetModal compact path emits Selected on matching item!
        var compactOverlays = new OverlayController();
        var compactAcScene = new CompactAutocompleteAriaScene(compactOverlays);
        using (RaviaTestHost<CompactAutocompleteAriaScene> compactHost = RaviaTestHost.Create(
                   compactAcScene,
                   new RaviaTestHostOptions { LogicalWidth = 390f, LogicalHeight = 760f }))
        {
            _ = compactHost.PumpAndSettle();
            AccessibilityNode trigger = Assert.Single(BuildA11yNodes(compactHost), n => n.Role == AccessibilityRole.ComboBox);
            ClickAt(compactHost, trigger.Bounds.X + 20f, trigger.Bounds.Y + 14f);
            _ = compactHost.PumpAndSettle();
            AccessibilityNode[] sheetNodes = BuildA11yNodes(compactHost);
            Assert.Contains(sheetNodes, n => n.Role == AccessibilityRole.Button && n.Label == "Beta" && (n.States & AccessibilityStates.Selected) != 0);
        }
    }

    // ───────────────────────────── Helper Scenes ─────────────────────────────

    private sealed class DataGridAriaScene(int rowCount, int colCount, float rowHeaderW, bool measured, DataGridSortMode sortMode) : RaviaComponent
    {
        private static readonly RenderFragmentDelegate<DataGridHeaderContext> s_colHdr = static (object _, scoped ref FrameBuilder b, ComponentId _, uint _, in DataGridHeaderContext ctx) =>
            b.Text(Style.Default, $"Col {ctx.ColumnIndex}", 0u, 0u);

        private static readonly RenderFragmentDelegate<DataGridHeaderContext> s_rowHdr = static (object _, scoped ref FrameBuilder b, ComponentId _, uint _, in DataGridHeaderContext ctx) =>
            b.Text(Style.Default, $"R{ctx.RowIndex}", 0u, 0u);

        private static readonly RenderFragmentDelegate<DataGridHeaderContext> s_corner = static (object _, scoped ref FrameBuilder b, ComponentId _, uint _, in DataGridHeaderContext _) =>
            b.Text(Style.Default, "#"u8);

        private static readonly RenderFragmentDelegate<DataGridCellContext> s_cell = static (object _, scoped ref FrameBuilder b, ComponentId _, uint _, in DataGridCellContext ctx) =>
            b.Text(Style.Default, $"{ctx.RowIndex},{ctx.ColumnIndex}", 0u, 0u);

        private sealed class SimpleComparer : IDataGridRowComparer
        {
            public int Compare(int rowA, int rowB, int columnIndex) =>
                columnIndex == 0 ? rowA.CompareTo(rowB) : rowB.CompareTo(rowA);
        }

        private static readonly SimpleComparer s_comparer = new();

        public DataGrid? Grid { get; private set; }

        public void TriggerRender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 0u, out DataGrid? grid, out ComponentId gid))
            {
                grid = new DataGrid
                {
                    RowCount = rowCount,
                    ColumnCount = colCount,
                    RowHeaderWidth = rowHeaderW,
                    RowHeightMode = measured ? DataGridRowHeightMode.Measured : DataGridRowHeightMode.Fixed,
                    SortMode = sortMode,
                    RowComparer = s_comparer,
                    AriaLabel = "Metrics grid",
                    Selection = DataGridCellRange.Single(0, 0),
                    ColumnHeaderTemplate = new RenderFragment<DataGridHeaderContext>(this, selfId, s_colHdr),
                    RowHeaderTemplate = new RenderFragment<DataGridHeaderContext>(this, selfId, s_rowHdr),
                    CornerTemplate = new RenderFragment<DataGridHeaderContext>(this, selfId, s_corner),
                    CellTemplate = new RenderFragment<DataGridCellContext>(this, selfId, s_cell),
                    Style = StyleOverride.Empty.WithWidth(Dimension.Percent(100f)).WithHeight(Dimension.Px(340f)),
                };
                gid = b.MountChild(selfId, 1u, 0u, grid);
                Grid = grid;
            }

            b.RenderChild(grid, gid, paramsChanged: false, forceRender: true);
        }
    }

    private sealed class CalendarAriaScene : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 0u, out Calendar? cal, out ComponentId cid))
            {
                cal = new Calendar
                {
                    Value = new DateOnly(2026, 6, 15),
                    Today = new DateOnly(2026, 6, 15),
                    MinDate = new DateOnly(2026, 6, 10),
                    MaxDate = new DateOnly(2026, 6, 25),
                    FirstDayOfWeek = DayOfWeek.Monday,
                    AriaLabel = "Schedule calendar",
                };
                cid = b.MountChild(selfId, 1u, 0u, cal);
            }

            b.RenderChild(cal, cid, paramsChanged: false, forceRender: true);
        }
    }

    private sealed class AdaptiveScaffoldAriaScene : RaviaComponent
    {
        private static readonly AdaptiveDestination[] s_destinations =
        [
            new("home", "Home", RaviaIcon.Home),
            new("files", "Files", RaviaIcon.Folder),
            new("settings", "Settings", RaviaIcon.Settings),
        ];

        private static readonly RaviaCallbackDelegate<int> s_onSelect = static (owner, idx) =>
        {
            var self = (AdaptiveScaffoldAriaScene)owner;
            self.SelectedIndex = idx;
            self.StateHasChanged();
        };

        private static readonly RenderFragmentDelegate s_body = static (_, ref b, _, _) =>
            b.Text(Style.Default, "Body"u8);

        public int SelectedIndex { get; set; }
        public bool CompactDrawerMode { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            ViewportInfo vp = ViewportInfo.Create(b.ViewportWidth, b.ViewportHeight, 1f, SafeAreaInsets.Zero);
            using (b.PushCascadingValue(selfId, 90u, 0u, in vp, name: null, isFixed: false))
            {
                if (!b.TryGetChild(selfId, 1u, 0u, out AdaptiveScaffold? scaffold, out ComponentId sid))
                {
                    scaffold = new AdaptiveScaffold
                    {
                        Destinations = s_destinations,
                        AriaLabel = "Workspace nav",
                        CompactNavigationMode = CompactDrawerMode ? CompactNavigationMode.Drawer : CompactNavigationMode.BottomBar,
                        SelectedIndexChanged = new RaviaCallback<int>(this, s_onSelect),
                        Body = new RenderFragment(this, selfId, s_body),
                    };
                    sid = b.MountChild(selfId, 1u, 0u, scaffold);
                }

                bool changed = scaffold.SelectedIndex != SelectedIndex;
                scaffold.SelectedIndex = SelectedIndex;
                b.RenderChild(scaffold, sid, paramsChanged: changed, forceRender: true);
            }
        }
    }

    private sealed class CarouselAriaScene : RaviaComponent
    {
        private static readonly RenderFragmentDelegate<int> s_slide = static (object _, scoped ref FrameBuilder b, ComponentId _, uint _, in int i) =>
            b.Text(Style.Default, $"Slide {i + 1}", 0u, 0u);

        private static readonly RaviaCallbackDelegate<int> s_onChanged = static (owner, idx) =>
        {
            var self = (CarouselAriaScene)owner;
            self.ActiveIndex = idx;
            self.StateHasChanged();
        };

        public int ActiveIndex { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 0u, out Carousel? car, out ComponentId cid))
            {
                car = new Carousel
                {
                    ItemCount = 3,
                    AriaLabel = "Featured carousel",
                    ItemTemplate = new RenderFragment<int>(this, selfId, s_slide),
                    ActiveIndexChanged = new RaviaCallback<int>(this, s_onChanged),
                };
                cid = b.MountChild(selfId, 1u, 0u, car);
            }

            bool changed = car.ActiveIndex != ActiveIndex;
            car.ActiveIndex = ActiveIndex;
            b.RenderChild(car, cid, paramsChanged: changed, forceRender: true);
        }
    }

    private sealed class SplitViewFixedAriaScene : RaviaComponent
    {
        private static readonly RenderFragmentDelegate s_pane = static (_, ref b, _, _) =>
            b.Text(Style.Default, "Pane"u8);

        public bool Resizable { get; set; }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 0u, out SplitView? split, out ComponentId sid))
            {
                split = new SplitView
                {
                    Orientation = SplitOrientation.Vertical,
                    Resizable = Resizable,
                    MasterWidth = 220f,
                    Master = new RenderFragment(this, selfId, s_pane),
                    Detail = new RenderFragment(this, selfId, s_pane),
                };
                sid = b.MountChild(selfId, 1u, 0u, split);
            }

            bool changed = split.Resizable != Resizable;
            split.Resizable = Resizable;
            b.RenderChild(split, sid, paramsChanged: changed, forceRender: true);
        }
    }

    private sealed class BottomSheetAriaScene : RaviaComponent
    {
        private static readonly RenderFragmentDelegate s_body = static (_, ref b, _, _) =>
            b.Text(Style.Default, "Sheet body"u8);

        private static readonly RaviaCallbackDelegate<int> s_onDetent = static (owner, idx) =>
        {
            var self = (BottomSheetAriaScene)owner;
            self.DetentIndex = idx;
            self.StateHasChanged();
        };

        private static readonly RaviaCallbackDelegate<bool> s_onVisible = static (owner, visible) =>
        {
            var self = (BottomSheetAriaScene)owner;
            self.IsVisible = visible;
            self.StateHasChanged();
        };

        public int DetentIndex { get; set; }
        public bool IsVisible { get; set; } = true;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
            };
            _ = b.OpenBox(in root);
            if (!b.TryGetChild(selfId, 1u, 0u, out BottomSheet? sheet, out ComponentId sid))
            {
                sheet = new BottomSheet
                {
                    Dismissible = true,
                    AriaLabel = "Filters sheet",
                    DetentIndexChanged = new RaviaCallback<int>(this, s_onDetent),
                    IsVisibleChanged = new RaviaCallback<bool>(this, s_onVisible),
                    ChildContent = new RenderFragment(this, selfId, s_body),
                };
                sid = b.MountChild(selfId, 1u, 0u, sheet);
            }

            bool changed = sheet.DetentIndex != DetentIndex || sheet.IsVisible != IsVisible;
            sheet.DetentIndex = DetentIndex;
            sheet.IsVisible = IsVisible;
            b.RenderChild(sheet, sid, paramsChanged: changed, forceRender: true);
            b.CloseBox();
        }
    }

    private sealed class OverlayHostAriaScene(OverlayController overlays) : RaviaComponent
    {
        private static readonly RenderFragmentDelegate s_bg = static (_, ref b, _, _) =>
            b.Text(Style.Default, "Background"u8);

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 0u, out OverlayHost? host, out ComponentId hid))
            {
                host = new OverlayHost
                {
                    Controller = overlays,
                    ChildContent = new RenderFragment(this, selfId, s_bg),
                };
                hid = b.MountChild(selfId, 1u, 0u, host);
            }

            b.RenderChild(host, hid, paramsChanged: false, forceRender: true);
        }
    }

    private sealed class CompactAutocompleteAriaScene(OverlayController overlays) : RaviaComponent
    {
        private static readonly string[] s_items = ["Alpha", "Beta", "Gamma"];
        private static readonly RenderFragmentDelegate s_body = static (owner, ref b, selfId, _) =>
        {
            if (!b.TryGetChild(selfId, 2u, 0u, out Autocomplete<string>? ac, out ComponentId aid))
            {
                ac = new Autocomplete<string>
                {
                    Items = s_items,
                    Value = "Beta",
                    AriaLabel = "Pick greek",
                };
                aid = b.MountChild(selfId, 2u, 0u, ac);
            }

            b.RenderChild(ac, aid, paramsChanged: false, forceRender: true);
        };

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            ViewportInfo vp = ViewportInfo.Create(390f, 760f, 1f, SafeAreaInsets.Zero);
            using (b.PushCascadingValue(selfId, 90u, 0u, in vp, name: null, isFixed: false))
            {
                if (!b.TryGetChild(selfId, 1u, 0u, out OverlayHost? host, out ComponentId hid))
                {
                    host = new OverlayHost
                    {
                        Controller = overlays,
                        ChildContent = new RenderFragment(this, selfId, s_body),
                    };
                    hid = b.MountChild(selfId, 1u, 0u, host);
                }

                b.RenderChild(host, hid, paramsChanged: false, forceRender: true);
            }
        }
    }

    private sealed class CompositeControlsAriaScene : RaviaComponent
    {
        private static readonly SegmentOption[] s_segments = [new("a", "List"), new("b", "Board")];
        private static readonly TabItem[] s_tabs = [new("ov", "Overview"), new("lk", "Locked tab", IsDisabled: true)];
        private static readonly string[] s_tags = ["beta"];
        private static readonly SelectOption[] s_selectOptions = [new("ok", "Enabled option"), new("no", "Unavailable option", IsDisabled: true)];
        private static readonly string[] s_acItems = ["C#", "Rust", "Zig"];
        private static readonly RaviaMenuItem[] s_menuItems =
        [
            new("act1", "Disabled action", IsDisabled: true),
            new("sub", "More tools") { SubItems = [new("s1", "Inspect")] },
        ];
        private static readonly string[] s_reorderItems = ["First", "Second"];
        private static readonly string[] s_gridItems = ["A", "B", "C", "D"];

        private static readonly RenderFragmentDelegate s_radioChildren = static (owner, ref b, selfId, _) =>
        {
            if (!b.TryGetChild(selfId, 101u, 0u, out RadioButton<string>? rb, out ComponentId rbid))
            {
                rb = new RadioButton<string> { Value = "pro", Label = "Pro", AriaLabel = "Pro tier" };
                rbid = b.MountChild(selfId, 101u, 0u, rb);
            }

            b.RenderChild(rb, rbid, paramsChanged: false, forceRender: true);
        };

        private static readonly RenderFragmentDelegate s_formChildren = static (owner, ref b, selfId, _) =>
        {
            if (!b.TryGetChild(selfId, 102u, 0u, out ValidationMessage? vm, out ComponentId vmid))
            {
                vm = new ValidationMessage { Field = "email", OnlyWhenTouchedOrSubmitted = false };
                vmid = b.MountChild(selfId, 102u, 0u, vm);
            }

            b.RenderChild(vm, vmid, paramsChanged: false, forceRender: true);
        };

        private static readonly RenderFragmentDelegate<int> s_pageTpl = static (object _, scoped ref FrameBuilder b, ComponentId _, uint _, in int i) =>
            b.Text(Style.Default, $"PageBody {i}", 0u, 0u);

        private static readonly RenderFragmentDelegate<ReorderableItemContext<string>> s_reorderTpl = static (object _, scoped ref FrameBuilder b, ComponentId _, uint _, in ReorderableItemContext<string> ctx) =>
            b.Text(Style.Default, $"{ctx.Item}", 0u, 0u);

        private static readonly RenderFragmentDelegate<string> s_gridItemTpl = static (object _, scoped ref FrameBuilder b, ComponentId _, uint _, in string item) =>
            b.Text(Style.Default, $"{item}", 0u, 0u);

        private static readonly RenderFragmentDelegate s_trailingBtn = static (_, ref b, selfId, _) =>
        {
            Style s = Style.Default with { Flags = StyleFlags.RoleButton, MinWidth = Dimension.Px(40f), MinHeight = Dimension.Px(28f) };
            uint idx = b.OpenBox(in s, selfId.Value, 0x7777_0001u, InteractionFlags.Clickable | InteractionFlags.Focusable, 1);
            b.SetAccessibilityLabel(idx, selfId.Value, 0x7777_0001u, "Filter items");
            b.Text(Style.Default, "Filter"u8);
            b.CloseBox();
        };

        private static readonly RenderFragmentDelegate s_overlayChild = static (owner, ref b, selfId, _) =>
            ((CompositeControlsAriaScene)owner).RenderAllControls(ref b, selfId);

        private readonly OverlayController _overlays;
        private readonly FormContext _formContext = new();

        public bool MenuOpen { get; set; }

        public CompositeControlsAriaScene(OverlayController overlays)
        {
            _overlays = overlays;
            _formContext.SetError("email", "Email is required");
            _formContext.MarkTouched("email");
        }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 0u, out OverlayHost? host, out ComponentId hid))
            {
                host = new OverlayHost
                {
                    Controller = _overlays,
                    ChildContent = new RenderFragment(this, selfId, s_overlayChild),
                };
                hid = b.MountChild(selfId, 1u, 0u, host);
            }

            b.RenderChild(host, hid, paramsChanged: false, forceRender: true);
        }

        private void RenderAllControls(scoped ref FrameBuilder b, ComponentId selfId)
        {
            Style col = Style.Default with { Width = Dimension.Percent(100f), Direction = FlexDirection.Column, GapRow = 4f };
            _ = b.OpenBox(in col);

            RenderChild(ref b, selfId, 10u, static () => new Checkbox { Indeterminate = true, AriaLabel = "Mixed check" });
            RenderChild(ref b, selfId, 11u, static () => new Checkbox { Value = true, Disabled = true, AriaLabel = "Disabled check" });
            RenderChild(ref b, selfId, 12u, static () => new Switch { Value = true, AriaLabel = "Auto save" });
            RenderChild(ref b, selfId, 13u, static () => new Switch { Disabled = true, AriaLabel = "Locked switch" });
            if (!b.TryGetChild(selfId, 14u, 0u, out RadioGroup<string>? rg, out ComponentId rgid))
            {
                rg = new RadioGroup<string> { Value = "pro", Disabled = true, AriaLabel = "Plan tier", ChildContent = new RenderFragment(this, selfId, s_radioChildren) };
                rgid = b.MountChild(selfId, 14u, 0u, rg);
            }

            b.RenderChild(rg, rgid, paramsChanged: false, forceRender: true);
            RenderChild(ref b, selfId, 15u, static () => new Slider { Value = 50, Disabled = true, AriaLabel = "Disabled slider" });
            RenderChild(ref b, selfId, 16u, static () => new RangeSlider { Start = 10, End = 80, Disabled = true, AriaLabel = "Disabled range" });
            RenderChild(ref b, selfId, 17u, static () => new SegmentedControl { Options = s_segments, SelectedValue = "a", Disabled = true, AriaLabel = "View mode" });
            RenderChild(ref b, selfId, 18u, static () => new NumericField { Value = 0, Min = 0, Max = 10, Disabled = true, AriaLabel = "Quantity" });
            RenderChild(ref b, selfId, 19u, static () => new TagInput { Tags = s_tags, Disabled = true, AriaLabel = "Labels input" });
            RenderChild(ref b, selfId, 20u, static () => new Chip { Label = "Tag", Removable = true, Disabled = true });
            RenderChild(ref b, selfId, 21u, static () => new TabBar { Items = s_tabs, SelectedIndex = 0, AriaLabel = "Main tabs" });
            if (!b.TryGetChild(selfId, 22u, 0u, out TabView? tv, out ComponentId tvid))
            {
                tv = new TabView { PageCount = 2, SelectedIndex = 0, AriaLabel = "Inspector panel", PageTemplate = new RenderFragment<int>(this, selfId, s_pageTpl) };
                tvid = b.MountChild(selfId, 22u, 0u, tv);
            }

            b.RenderChild(tv, tvid, paramsChanged: false, forceRender: true);
            RenderChild(ref b, selfId, 23u, static () => new ProgressBar { Indeterminate = true, AriaLabel = "Uploading" });
            RenderChild(ref b, selfId, 24u, static () => new Spinner { Active = true, AriaLabel = "Loading spinner" });
            if (!b.TryGetChild(selfId, 25u, 0u, out Form? form, out ComponentId fid))
            {
                form = new Form { Context = _formContext, AriaLabel = "Profile form", ChildContent = new RenderFragment(this, selfId, s_formChildren) };
                fid = b.MountChild(selfId, 25u, 0u, form);
            }

            b.RenderChild(form, fid, paramsChanged: false, forceRender: true);
            if (!b.TryGetChild(selfId, 26u, 0u, out Menu? menu, out ComponentId mid))
            {
                menu = new Menu { IsOpen = MenuOpen, Items = s_menuItems, AnchorX = 40f, AnchorY = 40f };
                mid = b.MountChild(selfId, 26u, 0u, menu);
            }

            bool menuChanged = menu.IsOpen != MenuOpen;
            menu.IsOpen = MenuOpen;
            b.RenderChild(menu, mid, paramsChanged: menuChanged, forceRender: true);
            RenderChild(ref b, selfId, 27u, static () => new DatePicker { Disabled = true, AriaLabel = "Start date" });
            RenderChild(ref b, selfId, 28u, static () => new TimePicker { AriaLabel = "Alarm time" });
            RenderChild(ref b, selfId, 29u, static () => new DateTimePicker { AriaLabel = "Meeting slot" });
            RenderChild(ref b, selfId, 30u, static () => new DateRangePicker { AriaLabel = "Trip dates" });
            RenderChild(ref b, selfId, 31u, static () => new Select { Options = s_selectOptions, Value = "ok", AriaLabel = "Pick option" });
            RenderChild(ref b, selfId, 32u, static () => new Autocomplete<string> { Items = s_acItems, Value = "Rust", AriaLabel = "Language" });
            RenderChild(ref b, selfId, 33u, static () => new SearchBar { Disabled = true, AriaLabel = "Global search" });
            RenderChild(ref b, selfId, 34u, static () => new TimeSelector { Disabled = true, Use24Hour = false });
            if (!b.TryGetChild(selfId, 35u, 0u, out ReorderableList<string>? rl, out ComponentId rlid))
            {
                rl = new ReorderableList<string> { Items = s_reorderItems, Disabled = true, ItemTemplate = new RenderFragment<ReorderableItemContext<string>>(this, selfId, s_reorderTpl) };
                rlid = b.MountChild(selfId, 35u, 0u, rl);
            }

            b.RenderChild(rl, rlid, paramsChanged: false, forceRender: true);
            RenderChild(ref b, selfId, 36u, static () => new SliverAppBar { Title = "Dashboard" });
            if (!b.TryGetChild(selfId, 37u, 0u, out SliverHeader? sh, out ComponentId shid))
            {
                sh = new SliverHeader { Title = "Recent Items", Badge = "4", Trailing = new RenderFragment(this, selfId, s_trailingBtn) };
                shid = b.MountChild(selfId, 37u, 0u, sh);
            }

            b.RenderChild(sh, shid, paramsChanged: false, forceRender: true);
            if (!b.TryGetChild(selfId, 38u, 0u, out VirtualizeGrid<string>? vg, out ComponentId vgid))
            {
                vg = new VirtualizeGrid<string> { Items = s_gridItems, Columns = 2, ItemTemplate = new RenderFragment<string>(this, selfId, s_gridItemTpl) };
                vgid = b.MountChild(selfId, 38u, 0u, vg);
            }

            b.RenderChild(vg, vgid, paramsChanged: false, forceRender: true);
            if (!b.TryGetChild(selfId, 39u, 0u, out PagerView? pv, out ComponentId pvid))
            {
                pv = new PagerView { PageCount = 3, PageIndex = 1, AriaLabel = "Story pager", PageTemplate = new RenderFragment<int>(this, selfId, s_pageTpl) };
                pvid = b.MountChild(selfId, 39u, 0u, pv);
            }

            b.RenderChild(pv, pvid, paramsChanged: false, forceRender: true);
            RenderChild(ref b, selfId, 40u, static () => new ColorPicker { Variant = ColorPickerVariant.Compact, Disabled = true, AriaLabel = "Accent swatch" });

            b.CloseBox();
        }

        private static void RenderChild<TChild>(
            scoped ref FrameBuilder b,
            ComponentId selfId,
            uint callSite,
            Func<TChild> factory)
            where TChild : RaviaComponent
        {
            if (!b.TryGetChild(selfId, callSite, 0u, out TChild? child, out ComponentId cid))
            {
                child = factory();
                cid = b.MountChild(selfId, callSite, 0u, child);
            }

            b.RenderChild(child, cid, paramsChanged: false, forceRender: true);
        }
    }
}
