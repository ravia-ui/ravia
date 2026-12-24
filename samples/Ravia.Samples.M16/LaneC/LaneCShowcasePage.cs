using Acme.Controls;
using Ravia.Controls;

namespace Ravia.Samples.M16.LaneC;

/// <summary>
/// Lane C <c>C9a</c> Pre-Adoption Baselines showcase budgeted for <c>M16ShowcaseShell</c>'s
/// <c>904 × 470</c> content rect, exercising all 6 baseline controls (<c>Button</c>, <c>Text</c>,
/// <see cref="Slider"/>, <see cref="NumericField"/>, <see cref="DataGrid"/>, <see cref="TreeView{TItem}"/>)
/// with live <c>px-5</c> and <c>border-0</c> local override toggles and <c>0 B</c> steady-state GC.
/// </summary>
public sealed class LaneCShowcasePage : RaviaComponent
{
    /// <summary>Stable key for the <c>px-5</c> local override toggle button.</summary>
    public const uint TogglePx5Key = 1001u;

    /// <summary>Stable key for the <c>border-0</c> local override toggle button.</summary>
    public const uint ToggleBorder0Key = 1002u;

    private const uint HelperButtonKey = 1010u;
    private const uint PrimitiveButtonKey = 1011u;

    private static readonly StyleOverride s_px5 = M16FakeStyleProviders.PaddingX(20f);
    private static readonly StyleOverride s_border0 = StyleOverride.Empty.WithBorderWidth(0f);
    private static readonly StyleOverride s_both = StyleOverride.Merge(in s_px5, in s_border0);

    private static readonly StyleOverride s_gridHeight = StyleOverride.Empty.WithHeight(Dimension.Px(168f));
    private static readonly StyleOverride s_gridPx5 = StyleOverride.Merge(in s_gridHeight, in s_px5);
    private static readonly StyleOverride s_gridBorder0 = StyleOverride.Merge(in s_gridHeight, in s_border0);
    private static readonly StyleOverride s_gridBoth = StyleOverride.Merge(in s_gridHeight, in s_both);

    private static readonly StyleOverride s_treeHeight = StyleOverride.Empty.WithHeight(Dimension.Px(150f));
    private static readonly StyleOverride s_treePx5 = StyleOverride.Merge(in s_treeHeight, in s_px5);
    private static readonly StyleOverride s_treeBorder0 = StyleOverride.Merge(in s_treeHeight, in s_border0);
    private static readonly StyleOverride s_treeBoth = StyleOverride.Merge(in s_treeHeight, in s_both);

    private static readonly StyleOverride s_primVisualBase = StyleOverride.Empty
        .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
        .WithBorderWidth(1f)
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle))
        .WithBorderRadius(Corners.All(8f))
        .WithBackdropFallbackColor(ColorToken.FromTheme(ThemeColorId.Surface), true);

    private static readonly float[] s_gridColWidths = [126f, 114f, 136f];
    private static readonly string[] s_gridHeaders = ["Control", "Entry", "Parts"];
    private static readonly string[,] s_gridRows =
    {
        { "Slider", "Style", "track|fill|thumb" },
        { "Numeric", "Style", "input|dec|inc" },
        { "DataGrid", "Style?", "header|row|cell" },
        { "TreeView", "Style", "row|toggle|label" },
    };

    private static readonly string[] s_treeRoots = ["Primitives", "Controls"];
    private static readonly string[] s_treePrimitives = ["Button", "Text"];
    private static readonly string[] s_treeControls = ["Slider", "NumericField", "DataGrid"];
    private static readonly string[] s_treeExpanded = ["Primitives"];

    private static readonly Func<string, string> s_identity = static s => s;
    private static readonly Func<string, IReadOnlyList<string>?> s_treeChildren = static s =>
        s == "Primitives" ? s_treePrimitives
        : s == "Controls" ? s_treeControls
        : null;

    private static readonly RaviaCallbackDelegate<double> s_onSliderChanged = static (o, v) =>
    {
        var self = (LaneCShowcasePage)o;
        self._sliderValue = v;
        self.StateHasChanged();
    };

    private static readonly RaviaCallbackDelegate<double> s_onNumericChanged = static (o, v) =>
    {
        var self = (LaneCShowcasePage)o;
        self._numericValue = v;
        self.StateHasChanged();
    };

    private static readonly RaviaCallbackDelegate<DataGridCellRange> s_onSelectionChanged = static (o, r) =>
    {
        var self = (LaneCShowcasePage)o;
        self._gridSelection = r;
        self.StateHasChanged();
    };

    private static readonly RaviaCallbackDelegate<IReadOnlyList<string>> s_onTreeExpandedChanged = static (o, keys) =>
    {
        var self = (LaneCShowcasePage)o;
        self._treeExpandedKeys = keys;
        self.StateHasChanged();
    };

    private static readonly RaviaCallbackDelegate<string> s_onTreeSelectedChanged = static (o, item) =>
    {
        var self = (LaneCShowcasePage)o;
        self._treeSelectedItem = item;
        self.StateHasChanged();
    };

    private static readonly RenderFragmentDelegate<DataGridHeaderContext> s_headerDelegate =
        static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _, in DataGridHeaderContext ctx) =>
        {
            Style s = Ravia.Style.Default with
            {
                FontSize = 12f,
                FontWeight = 600,
                Padding = new Edges(0f, 8f, 0f, 8f),
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
                Flags = StyleFlags.TextNoWrap,
            };
            string text = (uint)ctx.ColumnIndex < (uint)s_gridHeaders.Length ? s_gridHeaders[ctx.ColumnIndex] : "Col";
            _ = fb.Text(in s, $"{text}");
        };

    private static readonly RenderFragmentDelegate<DataGridCellContext> s_cellDelegate =
        static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _, in DataGridCellContext ctx) =>
        {
            Style s = Ravia.Style.Default with
            {
                FontSize = 12f,
                Padding = new Edges(0f, 8f, 0f, 8f),
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
                Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
            };
            string text = (uint)ctx.RowIndex < (uint)s_gridRows.GetLength(0) &&
                (uint)ctx.ColumnIndex < (uint)s_gridRows.GetLength(1)
                ? s_gridRows[ctx.RowIndex, ctx.ColumnIndex]
                : "-";
            _ = fb.Text(in s, $"{text}");
        };

    private readonly RaviaCallback<double> _onSliderChanged;
    private readonly RaviaCallback<double> _onNumericChanged;
    private readonly RaviaCallback<DataGridCellRange> _onSelectionChanged;
    private readonly RaviaCallback<IReadOnlyList<string>> _onTreeExpandedChanged;
    private readonly RaviaCallback<string> _onTreeSelectedChanged;

    private RenderFragment<DataGridHeaderContext> _headerFragment;
    private RenderFragment<DataGridCellContext> _cellFragment;
    private ComponentId _cachedFragmentOwner;

    private double _sliderValue = 60.0;
    private double _numericValue = 36.0;
    private int _buttonClicks;
    private bool _applyPx5;
    private bool _applyBorder0;
    private DataGridCellRange _gridSelection = new(new DataGridCell(0, 0), new DataGridCell(0, 0));
    private IReadOnlyList<string> _treeExpandedKeys = s_treeExpanded;
    private string _treeSelectedItem = "Button";

    /// <summary>Creates the <c>C9a</c> Pre-Adoption Baselines showcase page.</summary>
    public LaneCShowcasePage()
    {
        _onSliderChanged = new RaviaCallback<double>(this, s_onSliderChanged);
        _onNumericChanged = new RaviaCallback<double>(this, s_onNumericChanged);
        _onSelectionChanged = new RaviaCallback<DataGridCellRange>(this, s_onSelectionChanged);
        _onTreeExpandedChanged = new RaviaCallback<IReadOnlyList<string>>(this, s_onTreeExpandedChanged);
        _onTreeSelectedChanged = new RaviaCallback<string>(this, s_onTreeSelectedChanged);
    }

    /// <summary>True when the <c>px-5</c> local horizontal padding toggle is active.</summary>
    public bool ApplyPx5 => _applyPx5;

    /// <summary>True when the <c>border-0</c> local border-clear toggle is active.</summary>
    public bool ApplyBorder0 => _applyBorder0;

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        if (_cachedFragmentOwner != selfId)
        {
            _cachedFragmentOwner = selfId;
            _headerFragment = new RenderFragment<DataGridHeaderContext>(this, selfId, s_headerDelegate, scopeKey: 1u);
            _cellFragment = new RenderFragment<DataGridCellContext>(this, selfId, s_cellDelegate, scopeKey: 2u);
        }

        StyleOverride localOverride = ResolveLocalOverride();
        Style rootStyle = Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            Width = Dimension.Percent(100f),
            FlexGrow = 1f,
            GapRow = 8f,
            MinHeight = Dimension.Px(0f),
            MinWidth = Dimension.Px(0f),
        };
        _ = b.OpenCol(in rootStyle, selfId.Value, stableKey: 1u);

        RenderToolbar(ref b, selfId);

        Style colsRow = Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            Width = Dimension.Percent(100f),
            FlexGrow = 1f,
            GapColumn = 10f,
            MinHeight = Dimension.Px(0f),
            MinWidth = Dimension.Px(0f),
        };
        _ = b.OpenRow(in colsRow, stableKey: 2u);

        RenderLeftColumn(ref b, selfId, in localOverride);
        RenderRightColumn(ref b, selfId);

        b.CloseRow();
        b.CloseCol();
    }

    /// <inheritdoc />
    protected override void OnEvent(in UiEvent e)
    {
        if (e.Kind != UiEventKind.Click)
        {
            return;
        }

        if (e.StableKey == TogglePx5Key)
        {
            _applyPx5 = !_applyPx5;
            StateHasChanged();
        }
        else if (e.StableKey == ToggleBorder0Key)
        {
            _applyBorder0 = !_applyBorder0;
            StateHasChanged();
        }
        else if (e.StableKey == HelperButtonKey || e.StableKey == PrimitiveButtonKey)
        {
            _buttonClicks++;
            StateHasChanged();
        }
    }

    private void RenderToolbar(scoped ref FrameBuilder b, ComponentId selfId)
    {
        Style barStyle = Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            Width = Dimension.Percent(100f),
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.SpaceBetween,
            GapColumn = 8f,
            FlexShrink = 0f,
        };
        _ = b.OpenRow(in barStyle, stableKey: 10u);

        Style titleStyle = Ravia.Style.Default with
        {
            FontSize = 14f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            Flags = StyleFlags.TextNoWrap,
        };
        _ = b.Text(in titleStyle, "C9a Pre-Adoption Baselines — 55 Controls + 2 Primitives"u8, stableKey: 11u);

        Style togglesRow = Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            GapColumn = 6f,
            FlexShrink = 0f,
        };
        _ = b.OpenRow(in togglesRow, stableKey: 12u);

        RenderToggleButton(ref b, selfId, TogglePx5Key, _applyPx5 ? "px-5: ON"u8 : "px-5: OFF"u8, _applyPx5);
        RenderToggleButton(ref b, selfId, ToggleBorder0Key, _applyBorder0 ? "border-0: ON"u8 : "border-0: OFF"u8, _applyBorder0);

        b.CloseRow();
        b.CloseRow();
    }

    private static void RenderToggleButton(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        uint key,
        ReadOnlySpan<byte> labelUtf8,
        bool active)
    {
        Style btnStyle = FrameBuilder.ButtonDefaultStyle with
        {
            MinHeight = Dimension.Px(28f),
            Padding = Edges.Symmetric(4f, 10f),
            BorderRadius = Corners.All(6f),
            BorderWidth = active ? 2f : 1f,
            BorderColor = ColorToken.FromTheme(active ? ThemeColorId.Accent : ThemeColorId.BorderSubtle),
            Background = ColorToken.FromTheme(active ? ThemeColorId.BadgeBackground : ThemeColorId.SurfaceElevated),
            FlexShrink = 0f,
        };
        _ = b.OpenButton(
            in btnStyle,
            selfId.Value,
            key,
            InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.Hoverable,
            ElementNode.SimpleEventSlot);

        Style lblStyle = Ravia.Style.Default with
        {
            FontSize = 12f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(active ? ThemeColorId.BadgeText : ThemeColorId.TextPrimary),
            Flags = StyleFlags.TextNoWrap,
        };
        _ = b.Text(in lblStyle, labelUtf8, stableKey: key + 50u);
        b.CloseButton();
    }

    private void RenderLeftColumn(scoped ref FrameBuilder b, ComponentId selfId, in StyleOverride localOverride)
    {
        Style colStyle = Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            FlexGrow = 1f,
            FlexBasis = Dimension.Px(0f),
            MinWidth = Dimension.Px(0f),
            GapRow = 8f,
        };
        _ = b.OpenCol(in colStyle, stableKey: 20u);

        // Card 1: Button + Text oracle
        OpenCard(ref b, 21u, "1. Button & Text Oracle"u8);
        ComponentStyleContext txtCtx = b.GetComponentStyle(RaviaControlStyleTargets.Text);
        Style txtStyle = b.BuildStyle(Ravia.Style.Default, txtCtx.ResolveRoot(StyleOverride.None, StyleOverride.None));
        _ = b.Text(in txtStyle, $"Text oracle ({txtStyle.FontSize:F0}pt) · Clicks: {_buttonClicks}", stableKey: 22u);

        Style btnRow = Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            GapColumn = 8f,
        };
        _ = b.OpenRow(in btnRow, stableKey: 23u);
        _ = b.Button("Helper Btn"u8, key: HelperButtonKey);

        ComponentStyleContext btnCtx = b.GetComponentStyle(RaviaControlStyleTargets.Button);
        StyleOverride resolvedPrim = btnCtx.ResolveRoot(in s_primVisualBase, in localOverride);
        Style primStyle = b.BuildStyle(FrameBuilder.ButtonDefaultStyle, in resolvedPrim);
        uint primIdx = b.OpenButton(
            in primStyle,
            selfId.Value,
            PrimitiveButtonKey,
            InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.Hoverable,
            ElementNode.SimpleEventSlot);
        b.ApplyStyleChannels(primIdx, in resolvedPrim);
        Style primLabel = Ravia.Style.Default with
        {
            FontSize = 13f,
            FontWeight = 600,
            TextColor = primStyle.TextColor,
            Flags = StyleFlags.TextNoWrap,
        };
        _ = b.Text(in primLabel, "Primitive Btn"u8, stableKey: 24u);
        b.CloseButton();
        b.CloseRow();
        b.CloseCol();

        // Card 2: Slider
        OpenCard(ref b, 30u, "2. Slider (32/44pt, track|fill|thumb)"u8);
        if (!b.TryGetChild(selfId, 31u, 1u, out Slider? slider, out ComponentId sliderId))
        {
            slider = new Slider();
            sliderId = b.MountChild(selfId, 31u, 1u, slider);
        }

        slider.Value = _sliderValue;
        slider.Min = 0.0;
        slider.Max = 100.0;
        slider.Step = 5.0;
        slider.ShowValueLabel = true;
        slider.ValueFormat = "F0";
        slider.AriaLabel = "Baseline slider";
        slider.ValueChanged = _onSliderChanged;
        slider.Style = localOverride;
        b.RenderChild(slider, sliderId, paramsChanged: true);
        b.CloseCol();

        // Card 3: NumericField
        OpenCard(ref b, 40u, "3. NumericField (36/44pt, input|dec|inc)"u8);
        if (!b.TryGetChild(selfId, 41u, 1u, out NumericField? numeric, out ComponentId numericId))
        {
            numeric = new NumericField();
            numericId = b.MountChild(selfId, 41u, 1u, numeric);
        }

        numeric.Value = _numericValue;
        numeric.Min = 0.0;
        numeric.Max = 200.0;
        numeric.Step = 4.0;
        numeric.ShowSteppers = true;
        numeric.AriaLabel = "Baseline numeric";
        numeric.ValueChanged = _onNumericChanged;
        numeric.Style = localOverride;
        b.RenderChild(numeric, numericId, paramsChanged: true);
        b.CloseCol();

        b.CloseCol();
    }

    private void RenderRightColumn(scoped ref FrameBuilder b, ComponentId selfId)
    {
        Style colStyle = Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            FlexGrow = 1f,
            FlexBasis = Dimension.Px(0f),
            MinWidth = Dimension.Px(0f),
            GapRow = 8f,
        };
        _ = b.OpenCol(in colStyle, stableKey: 50u);

        // Card 4: DataGrid
        OpenCard(ref b, 51u, "4. DataGrid (LTR, 36pt rows, header|row|cell)"u8);
        if (!b.TryGetChild(selfId, 52u, 1u, out DataGrid? grid, out ComponentId gridId))
        {
            grid = new DataGrid();
            gridId = b.MountChild(selfId, 52u, 1u, grid);
        }

        grid.RowCount = 4;
        grid.ColumnCount = 3;
        grid.ColumnWidths = s_gridColWidths;
        grid.Selection = _gridSelection;
        grid.SelectionChanged = _onSelectionChanged;
        grid.ColumnHeaderTemplate = _headerFragment;
        grid.CellTemplate = _cellFragment;
        grid.AriaLabel = "Baseline grid";
        grid.Style = ResolveGridOverride();
        b.RenderChild(grid, gridId, paramsChanged: true);
        b.CloseCol();

        // Card 5: TreeView<string>
        OpenCard(ref b, 60u, "5. TreeView<T> (GapRow=0, row|toggle|label)"u8);
        if (!b.TryGetChild(selfId, 61u, 1u, out TreeView<string>? tree, out ComponentId treeId))
        {
            tree = new TreeView<string>();
            treeId = b.MountChild(selfId, 61u, 1u, tree);
        }

        tree.Items = s_treeRoots;
        tree.KeySelector = s_identity;
        tree.ItemTextSelector = s_identity;
        tree.ChildrenSelector = s_treeChildren;
        tree.ExpandedKeys = _treeExpandedKeys;
        tree.ExpandedKeysChanged = _onTreeExpandedChanged;
        tree.SelectedItem = _treeSelectedItem;
        tree.SelectedItemChanged = _onTreeSelectedChanged;
        tree.AriaLabel = "Baseline tree";
        tree.Style = ResolveTreeOverride();
        b.RenderChild(tree, treeId, paramsChanged: true);
        b.CloseCol();

        b.CloseCol();
    }

    private static void OpenCard(scoped ref FrameBuilder b, uint key, ReadOnlySpan<byte> headingUtf8)
    {
        Style cardStyle = Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            Width = Dimension.Percent(100f),
            Padding = Edges.All(8f),
            GapRow = 6f,
            BorderRadius = Corners.All(8f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
        };
        _ = b.OpenCol(in cardStyle, stableKey: key);

        Style headingStyle = Ravia.Style.Default with
        {
            FontSize = 12f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            Flags = StyleFlags.TextNoWrap,
        };
        _ = b.Text(in headingStyle, headingUtf8, stableKey: key + 100u);
    }

    private StyleOverride ResolveLocalOverride() => (_applyPx5, _applyBorder0) switch
    {
        (true, true) => s_both,
        (true, false) => s_px5,
        (false, true) => s_border0,
        _ => StyleOverride.None,
    };

    private StyleOverride ResolveGridOverride() => (_applyPx5, _applyBorder0) switch
    {
        (true, true) => s_gridBoth,
        (true, false) => s_gridPx5,
        (false, true) => s_gridBorder0,
        _ => s_gridHeight,
    };

    private StyleOverride ResolveTreeOverride() => (_applyPx5, _applyBorder0) switch
    {
        (true, true) => s_treeBoth,
        (true, false) => s_treePx5,
        (false, true) => s_treeBorder0,
        _ => s_treeHeight,
    };
}
