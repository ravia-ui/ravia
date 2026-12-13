using Ravia.Controls;

namespace Ravia.Learn.Snippets;

/// <summary>
/// Compile-checked Learn snippets for the Lane C3b (<c>M8a.2b</c>) APIs: <see cref="ReorderableList{TItem}"/>,
/// <see cref="SwipeableRow"/>, <see cref="Dismissible"/>, resizable/vertical <see cref="SplitView"/>,
/// <see cref="ColorPicker"/>, <see cref="RgbaColor"/>, <see cref="InteractiveViewer"/> and <see cref="DataGrid"/> v2.
/// </summary>
public static class LaneCW3bSnippets
{
    public sealed record TaskItem(string Id, string Title);

    #region ReorderableListApi
    public static void VerifyReorderableList(List<TaskItem> tasks)
    {
        var list = new ReorderableList<TaskItem>
        {
            Items = tasks,
            KeySelector = static t => t.Id,
            Trigger = ReorderTrigger.Auto,             // grip on pointer, long-press row on touch
            HandlePosition = ReorderHandlePosition.Trailing,
            CanDrag = static (_, index) => index != 0, // pin the first row
            EstimatedItemHeight = 56f,
            AutoScrollEdgePt = 48f,
            AnnounceReorder = true,
            AriaLabel = "Tasks",
        };

        // The list never mutates Items: apply the move in OnReorder.
        var e = new ReorderEvent(OldIndex: 3, NewIndex: 7);
        if (e.IsMove)
        {
            e.ApplyTo(tasks);
        }

        _ = list;
    }
    #endregion

    #region SwipeAndDismissApi
    public static void VerifySwipe()
    {
        var row = new SwipeableRow
        {
            LeadingActions = [new SwipeAction("pin", "Pin", RaviaIcon.Star)],
            TrailingActions =
            [
                new SwipeAction("archive", "Archive", RaviaIcon.Folder, SwipeActionTone.Primary),
                new SwipeAction("delete", "Delete", RaviaIcon.Trash, SwipeActionTone.Destructive),
            ],
            FullSwipeEdges = SwipeDismissEdges.Trailing,
            ActionWidth = 80f,
            OpenThreshold = 0.5f,
            FullSwipeThreshold = 0.6f,
            FlingVelocity = 800f,
            CollapseOnDismiss = true,
            AriaLabel = "Message from Ada",
        };
        row.Close(animated: true);

        var dismissible = new Dismissible
        {
            Direction = DismissDirection.Horizontal,
            DismissThreshold = 0.4f,
            ConfirmDismiss = static edge => edge == SwipeEdge.Trailing,
            CollapseOnDismiss = true,
        };

        _ = (row, dismissible);
    }
    #endregion

    #region ResizableSplitViewApi
    public static void VerifySplitView()
    {
        var split = new SplitView
        {
            Resizable = true,
            Orientation = SplitOrientation.Vertical, // MasterWidth is the top pane height
            MasterWidth = 240f,
            MinMasterWidth = 120f,
            MaxMasterWidth = 480f,
            MinDetailWidth = 200f,
            Collapsible = true,
            IsMasterCollapsed = false,
        };

        _ = split;
    }
    #endregion

    #region ColorPickerApi
    public static void VerifyColorPicker()
    {
        RgbaColor brand = RgbaColor.FromHsv(221f, 0.84f, 0.92f);
        Span<byte> hex = stackalloc byte[9];
        int written = brand.FormatHex(hex, includeAlpha: true); // "#RRGGBBAA" as UTF-8, no allocation
        _ = RgbaColor.TryParseHex("#2563EB".AsSpan(), out RgbaColor parsed);

        var picker = new ColorPicker
        {
            Value = parsed,
            Variant = ColorPickerVariant.Compact,
            ShowAlpha = true,
            ShowHexInput = true,
            ShowRgbInputs = false,
            Swatches = [new RgbaColor(0xEF, 0x44, 0x44), brand],
            AriaLabel = "Accent color",
        };

        _ = (picker, written);
    }
    #endregion

    #region InteractiveViewerApi
    public static void VerifyInteractiveViewer()
    {
        var controller = new InteractiveViewerController();
        var viewer = new InteractiveViewer
        {
            MinScale = 0.5f,
            MaxScale = 4f,
            DoubleTapScale = 2f,
            Constrained = false,       // explicit content size below
            ContentWidth = 1600f,
            ContentHeight = 1200f,
            BoundaryMargin = 24f,
            Controller = controller,
            AriaLabel = "Floor plan",
        };

        controller.ZoomTo(2f);                     // about the viewport center, animated
        controller.PanBy(-120f, 0f, animated: false);
        controller.Reset();
        ViewerTransform current = controller.Current; // Scale, TranslateX, TranslateY
        _ = (viewer, current);
    }
    #endregion

    #region DataGridV2Api
    /// <summary>Zero-GC comparer over DATA row indices (the grid sorts a permutation, never your data).</summary>
    public sealed class PeopleComparer(int[] salaries, string[] names) : IDataGridRowComparer
    {
        public int Compare(int dataRowA, int dataRowB, int dataColumnIndex) => dataColumnIndex switch
        {
            1 => salaries[dataRowA].CompareTo(salaries[dataRowB]),
            _ => string.CompareOrdinal(names[dataRowA], names[dataRowB]),
        };
    }

    /// <summary>Page state that owns the grid callbacks (static thunks + explicit owner: 0 B per invoke).</summary>
    public sealed class PeopleGridState(int[] salaries)
    {
        public int SortVersion { get; private set; }

        public DataGridSortDescriptor[] RetainedSort { get; private set; } = [];

        // Callback views are grid-owned and reused: copy if retained.
        public static void OnSortChanged(object owner, IReadOnlyList<DataGridSortDescriptor> view) =>
            ((PeopleGridState)owner).RetainedSort = [.. view];

        // OnCellEdit carries DATA indices; bump SortVersion so an active sort re-evaluates the edited row.
        public static void OnCellEdit(object owner, DataGridCellEditEvent e)
        {
            var state = (PeopleGridState)owner;
            state.ApplySalary(e.RowIndex, int.Parse(e.NewText, System.Globalization.CultureInfo.InvariantCulture));
            state.SortVersion++;
        }

        private void ApplySalary(int dataRow, int value) => salaries[dataRow] = value;
    }

    public static void VerifyDataGridV2(int[] salaries, string[] names)
    {
        var state = new PeopleGridState(salaries);
        var grid = new DataGrid
        {
            RowCount = names.Length,
            ColumnCount = 2,
            SortMode = DataGridSortMode.Multiple,
            MaxSortColumns = 3,
            RowComparer = new PeopleComparer(salaries, names),
            SortVersion = state.SortVersion,
            SortDescriptors = [new DataGridSortDescriptor(1, DataGridSortDirection.Descending)],
            SortDescriptorsChanged = new RaviaCallback<IReadOnlyList<DataGridSortDescriptor>>(state, PeopleGridState.OnSortChanged),
            CanResizeColumns = true,
            CanReorderColumns = true,
            RowHeightMode = DataGridRowHeightMode.Measured,
            EstimatedRowHeight = 36f,
            EditTriggers = DataGridEditTrigger.Standard, // double-click, F2, Enter
            IsCellEditable = static (_, col) => col == 1,
            ValidateCellEdit = static e => int.TryParse(e.NewText, out _) ? null : "Salary must be a number",
            OnCellEdit = new RaviaCallback<DataGridCellEditEvent>(state, PeopleGridState.OnCellEdit),
        };

        // Convert between data and display indices.
        int dataRowOnTop = grid.GetDataRowIndex(0);
        int displayRow = grid.GetDisplayRowIndex(dataRowOnTop);
        _ = displayRow;
    }
    #endregion
}
