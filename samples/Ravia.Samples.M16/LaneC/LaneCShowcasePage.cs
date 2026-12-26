using Acme.Controls;
using Ravia.Controls;

namespace Ravia.Samples.M16.LaneC;

/// <summary>
/// Lane C <c>C9c</c> Composite Parts showcase budgeted for <c>M16ShowcaseShell</c>'s
/// <c>902 × 470</c> content rect, exercising all 12 published composite <c>@part</c>s across
/// <see cref="Slider"/>, <see cref="NumericField"/>, <see cref="DataGrid"/>, and <see cref="TreeView{TItem}"/>
/// alongside custom <see cref="CustomKnob"/> (<c>LaneC/Knob</c>), packaged <see cref="Meter"/> (<c>Acme/Meter</c>),
/// preserved <see cref="Chip.Variant"/>, live <c>@scope editor</c>, <c>Unstyled</c>, and incremental local resets
/// (<c>px-5</c>, <c>border-0</c>, <c>backdrop-glass-none</c>, <c>shadow-inner-none</c>) at <c>0 B</c> steady-state GC.
/// </summary>
public sealed class LaneCShowcasePage : RaviaComponent
{
    /// <summary>Stable key for the <c>px-5</c> local override toggle button.</summary>
    public const uint TogglePx5Key = 1001u;

    /// <summary>Stable key for the <c>border-0</c> local override toggle button.</summary>
    public const uint ToggleBorder0Key = 1002u;

    /// <summary>Stable key for the <c>backdrop-glass-none</c> local effect-clear toggle button.</summary>
    public const uint ToggleGlassNoneKey = 1003u;

    /// <summary>Stable key for the <c>Unstyled</c> mode toggle button.</summary>
    public const uint ToggleUnstyledKey = 1004u;

    /// <summary>Stable key for the <c>shadow-inner-none</c> local effect-clear toggle button.</summary>
    public const uint ToggleShadowInnerNoneKey = 1005u;

    /// <summary>Stable key for the <c>@scope editor</c> placement scope toggle button.</summary>
    public const uint ToggleEditorScopeKey = 1006u;

    private static readonly StyleOverride s_px5 = M16FakeStyleProviders.PaddingX(20f);
    private static readonly StyleOverride s_border0 = StyleOverride.Empty.WithBorderWidth(0f);
    private static readonly StyleOverride s_glassNone = StyleOverride.Empty.ClearBackdropGlass();
    private static readonly StyleOverride s_shadowInnerNone = StyleOverride.Empty.ClearInnerShadow();

    private static readonly StyleOverride s_gridHeight = StyleOverride.Empty.WithHeight(Dimension.Px(158f));
    private static readonly StyleOverride s_treeHeight = StyleOverride.Empty.WithHeight(Dimension.Px(148f));

    private static readonly StyleOverride[] s_localLut = BuildOverrideLut(StyleOverride.None);
    private static readonly StyleOverride[] s_gridLut = BuildOverrideLut(s_gridHeight);
    private static readonly StyleOverride[] s_treeLut = BuildOverrideLut(s_treeHeight);

    private static readonly float[] s_gridColWidths = [120f, 108f, 148f];
    private static readonly string[] s_gridHeaders = ["Control", "Target", "Parts"];
    private static readonly string[,] s_gridRows =
    {
        { "Slider", "Ravia.Controls", "track|fill|thumb" },
        { "Numeric", "Ravia.Controls", "input|dec|inc" },
        { "DataGrid", "Ravia.Controls", "header|row|cell" },
        { "TreeView", "Ravia.Controls", "row|toggle|label" },
    };

    // Preserved verbatim for C9a_MF8 TreeView expand/collapse row-count contract (4 -> 7 -> 5).
    private static readonly string[] s_treeRoots = ["Primitives", "Controls"];
    private static readonly string[] s_treePrimitives = ["Button", "Text"];
    private static readonly string[] s_treeControls = ["Slider", "NumericField", "DataGrid"];
    private static readonly string[] s_treeExpanded = ["Primitives"];

    private static readonly Func<string, string> s_identity = static s => s;
    private static readonly Func<string, IReadOnlyList<string>?> s_treeChildren = static s =>
        s == "Primitives" ? s_treePrimitives
        : s == "Controls" ? s_treeControls
        : null;

    private static readonly RaviaCallbackDelegate s_onChipVariantCycle = static o =>
    {
        var self = (LaneCShowcasePage)o;
        self._activeChipVariant = self._activeChipVariant switch
        {
            ChipVariant.Filled => ChipVariant.Tonal,
            ChipVariant.Tonal => ChipVariant.Outlined,
            _ => ChipVariant.Filled,
        };
        self.StateHasChanged();
    };

    private static readonly RaviaCallbackDelegate<bool> s_onSwitchChanged = static (o, v) =>
    {
        var self = (LaneCShowcasePage)o;
        self._switchChecked = v;
        self.StateHasChanged();
    };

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

    private static readonly RaviaCallbackDelegate<double> s_onKnobChanged = static (o, v) =>
    {
        var self = (LaneCShowcasePage)o;
        self._knobValue = v;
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
                FontSize = 13f,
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
                FontSize = 13f,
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

    private readonly RaviaCallback _onChipVariantCycle;
    private readonly RaviaCallback<bool> _onSwitchChanged;
    private readonly RaviaCallback<double> _onSliderChanged;
    private readonly RaviaCallback<double> _onNumericChanged;
    private readonly RaviaCallback<double> _onKnobChanged;
    private readonly RaviaCallback<DataGridCellRange> _onSelectionChanged;
    private readonly RaviaCallback<IReadOnlyList<string>> _onTreeExpandedChanged;
    private readonly RaviaCallback<string> _onTreeSelectedChanged;

    private RenderFragment<DataGridHeaderContext> _headerFragment;
    private RenderFragment<DataGridCellContext> _cellFragment;
    private ComponentId _cachedFragmentOwner;

    private ChipVariant _activeChipVariant = ChipVariant.Filled;
    private bool _switchChecked = true;
    private double _sliderValue = 60.0;
    private double _numericValue = 36.0;
    private double _knobValue = 65.0;
    private bool _applyPx5;
    private bool _applyBorder0;
    private bool _applyGlassNone;
    private bool _applyShadowInnerNone;
    private bool _applyEditorScope;
    private bool _applyUnstyled;
    private DataGridCellRange _gridSelection = new(new DataGridCell(0, 0), new DataGridCell(0, 0));
    private IReadOnlyList<string> _treeExpandedKeys = s_treeExpanded;
    private string _treeSelectedItem = "Button";

    /// <summary>Creates the <c>C9c</c> Composite Parts showcase page.</summary>
    public LaneCShowcasePage()
    {
        _onChipVariantCycle = new RaviaCallback(this, s_onChipVariantCycle);
        _onSwitchChanged = new RaviaCallback<bool>(this, s_onSwitchChanged);
        _onSliderChanged = new RaviaCallback<double>(this, s_onSliderChanged);
        _onNumericChanged = new RaviaCallback<double>(this, s_onNumericChanged);
        _onKnobChanged = new RaviaCallback<double>(this, s_onKnobChanged);
        _onSelectionChanged = new RaviaCallback<DataGridCellRange>(this, s_onSelectionChanged);
        _onTreeExpandedChanged = new RaviaCallback<IReadOnlyList<string>>(this, s_onTreeExpandedChanged);
        _onTreeSelectedChanged = new RaviaCallback<string>(this, s_onTreeSelectedChanged);
    }

    /// <summary>True when the <c>px-5</c> local horizontal padding toggle is active.</summary>
    public bool ApplyPx5 => _applyPx5;

    /// <summary>True when the <c>border-0</c> local border-clear toggle is active.</summary>
    public bool ApplyBorder0 => _applyBorder0;

    /// <summary>True when the <c>backdrop-glass-none</c> local effect-clear toggle is active.</summary>
    public bool ApplyGlassNone => _applyGlassNone;

    /// <summary>True when the <c>shadow-inner-none</c> local effect-clear toggle is active.</summary>
    public bool ApplyShadowInnerNone => _applyShadowInnerNone;

    /// <summary>True when the <c>@scope editor</c> placement scope toggle is active.</summary>
    public bool ApplyEditorScope => _applyEditorScope;

    /// <summary>True when the <c>Unstyled</c> mode toggle is active.</summary>
    public bool ApplyUnstyled => _applyUnstyled;

    /// <summary>Current domain <see cref="ChipVariant"/> on the interactive variant-cycle chip.</summary>
    public ChipVariant ActiveChipVariant => _activeChipVariant;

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

        int lutIdx = ResolveOverrideLutIndex();
        StyleOverride localOverride = s_localLut[lutIdx];
        StyleClassId publicClass = _applyUnstyled ? StyleClassId.None : M16FakeStyleProviders.SurfaceClass;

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

        RenderLeftColumn(ref b, selfId, in localOverride, publicClass);
        RenderRightColumn(ref b, selfId, lutIdx, publicClass);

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
        else if (e.StableKey == ToggleGlassNoneKey)
        {
            _applyGlassNone = !_applyGlassNone;
            StateHasChanged();
        }
        else if (e.StableKey == ToggleShadowInnerNoneKey)
        {
            _applyShadowInnerNone = !_applyShadowInnerNone;
            StateHasChanged();
        }
        else if (e.StableKey == ToggleEditorScopeKey)
        {
            _applyEditorScope = !_applyEditorScope;
            StateHasChanged();
        }
        else if (e.StableKey == ToggleUnstyledKey)
        {
            _applyUnstyled = !_applyUnstyled;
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

        string sysName = b.ActiveStyleProvider?.Name ?? "None";
        Style titleStyle = Ravia.Style.Default with
        {
            FontSize = 14f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            Flags = StyleFlags.TextNoWrap,
        };
        _ = b.Text(in titleStyle, $"C9c Parts · {sysName}", stableKey: 11u);

        // 6 compact toggle pills sized to stay well inside M16ShowcaseShell's 902 pt usable width.
        Style togglesRow = Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            GapColumn = 4f,
            FlexShrink = 0f,
        };
        _ = b.OpenRow(in togglesRow, stableKey: 12u);

        RenderToggleButton(ref b, selfId, TogglePx5Key, "px-5"u8, "Toggle px-5", _applyPx5);
        RenderToggleButton(ref b, selfId, ToggleBorder0Key, "b-0"u8, "Toggle border-0", _applyBorder0);
        RenderToggleButton(ref b, selfId, ToggleGlassNoneKey, "glass-0"u8, "Toggle backdrop-glass-none", _applyGlassNone);
        RenderToggleButton(ref b, selfId, ToggleShadowInnerNoneKey, "inner-0"u8, "Toggle shadow-inner-none", _applyShadowInnerNone);
        RenderToggleButton(ref b, selfId, ToggleEditorScopeKey, "scope"u8, "Toggle @scope editor", _applyEditorScope);
        RenderToggleButton(ref b, selfId, ToggleUnstyledKey, "unstyled"u8, "Toggle Unstyled", _applyUnstyled);

        b.CloseRow();
        b.CloseRow();
    }

    private static void RenderToggleButton(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        uint key,
        ReadOnlySpan<byte> labelUtf8,
        string ariaLabel,
        bool active)
    {
        Style btnStyle = FrameBuilder.ButtonDefaultStyle with
        {
            MinHeight = Dimension.Px(26f),
            Padding = Edges.Symmetric(3f, 7f),
            BorderRadius = Corners.All(6f),
            BorderWidth = active ? 2f : 1f,
            BorderColor = ColorToken.FromTheme(active ? ThemeColorId.Accent : ThemeColorId.BorderSubtle),
            Background = ColorToken.FromTheme(active ? ThemeColorId.BadgeBackground : ThemeColorId.SurfaceElevated),
            FlexShrink = 0f,
        };
        uint btnIdx = b.OpenButton(
            in btnStyle,
            selfId.Value,
            key,
            InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.Hoverable,
            ElementNode.SimpleEventSlot);
        b.SetAccessibilityLabel(btnIdx, selfId.Value, key, ariaLabel);

        Style lblStyle = Ravia.Style.Default with
        {
            FontSize = 12.5f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(active ? ThemeColorId.BadgeText : ThemeColorId.TextPrimary),
            Flags = StyleFlags.TextNoWrap,
        };
        _ = b.Text(in lblStyle, labelUtf8, stableKey: key + 50u);
        b.CloseButton();
    }

    private void RenderLeftColumn(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        in StyleOverride localOverride,
        StyleClassId publicClass)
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

        // Card 1: Slider (@part track/fill/thumb) + packaged Acme/Meter (@part fill) inside optional @scope editor
        OpenCard(ref b, 30u, "1. Slider (@part track/fill/thumb) & Acme/Meter"u8);
        using (StyleScopeHandle scopeHandle = _applyEditorScope ? b.PushStyleScope(M16FakeStyleProviders.EditorScope) : default)
        {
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
            slider.AriaLabel = "Adopted slider";
            slider.ValueChanged = _onSliderChanged;
            slider.Style = localOverride;
            slider.PublicClass = publicClass;
            slider.Unstyled = _applyUnstyled;
            b.RenderChild(slider, sliderId, paramsChanged: true);

            Style meterRow = Ravia.Style.Default with
            {
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                GapColumn = 8f,
            };
            _ = b.OpenRow(in meterRow, stableKey: 32u);
            Style meterLbl = Ravia.Style.Default with
            {
                FontSize = 13f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
                Flags = StyleFlags.TextNoWrap,
            };
            _ = b.Text(in meterLbl, "Acme/Meter:"u8, stableKey: 33u);

            if (!b.TryGetChild(selfId, 34u, 1u, out Meter? meter, out ComponentId meterId))
            {
                meter = new Meter();
                meterId = b.MountChild(selfId, 34u, 1u, meter);
            }

            meter.Value = (float)(_sliderValue / 100.0);
            meter.Unstyled = _applyUnstyled;
            meter.Style = localOverride;
            b.RenderChild(meter, meterId, paramsChanged: true);
            b.CloseRow();
        }

        b.CloseCol();

        // Card 2: NumericField (@part input/decrement/increment)
        OpenCard(ref b, 40u, "2. NumericField (@part input/decrement/increment)"u8);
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
        numeric.AriaLabel = "Adopted numeric";
        numeric.ValueChanged = _onNumericChanged;
        numeric.Style = localOverride;
        numeric.PublicClass = publicClass;
        numeric.Unstyled = _applyUnstyled;
        b.RenderChild(numeric, numericId, paramsChanged: true);
        b.CloseCol();

        // Card 3: Custom LaneC/Knob (@part dial/indicator) + Chip.Variant preserved + Switch
        OpenCard(ref b, 21u, "3. Custom Knob (@part dial/ind), Chip & Switch"u8);
        Style stripRow = Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            GapColumn = 8f,
        };
        _ = b.OpenRow(in stripRow, stableKey: 22u);

        using (StyleScopeHandle knobScope = _applyEditorScope ? b.PushStyleScope(M16FakeStyleProviders.EditorScope) : default)
        {
            if (!b.TryGetChild(selfId, 26u, 1u, out CustomKnob? knob, out ComponentId knobId))
            {
                knob = new CustomKnob();
                knobId = b.MountChild(selfId, 26u, 1u, knob);
            }

            knob.Value = _knobValue;
            knob.Step = 5.0;
            knob.AriaLabel = "Custom knob";
            knob.ValueChanged = _onKnobChanged;
            knob.Style = localOverride;
            knob.PublicClass = publicClass;
            knob.Unstyled = _applyUnstyled;
            b.RenderChild(knob, knobId, paramsChanged: true);
        }

        if (!b.TryGetChild(selfId, 23u, 1u, out Chip? primaryChip, out ComponentId primaryChipId))
        {
            primaryChip = new Chip();
            primaryChipId = b.MountChild(selfId, 23u, 1u, primaryChip);
        }

        primaryChip.Label = _activeChipVariant switch
        {
            ChipVariant.Filled => "Filled",
            ChipVariant.Tonal => "Tonal",
            _ => "Outlined",
        };
        primaryChip.Variant = _activeChipVariant;
        primaryChip.Selected = _activeChipVariant == ChipVariant.Filled;
        primaryChip.OnClick = _onChipVariantCycle;
        primaryChip.AriaLabel = "Cycle chip variant";
        primaryChip.Style = localOverride;
        primaryChip.PublicClass = publicClass;
        primaryChip.Unstyled = _applyUnstyled;
        b.RenderChild(primaryChip, primaryChipId, paramsChanged: true);

        if (!b.TryGetChild(selfId, 25u, 1u, out Switch? sw, out ComponentId swId))
        {
            sw = new Switch();
            swId = b.MountChild(selfId, 25u, 1u, sw);
        }

        sw.Value = _switchChecked;
        sw.ValueChanged = _onSwitchChanged;
        sw.Label = "Active";
        sw.AriaLabel = "Active toggle";
        sw.Style = localOverride;
        sw.PublicClass = publicClass;
        sw.Unstyled = _applyUnstyled;
        b.RenderChild(sw, swId, paramsChanged: true);

        b.CloseRow();
        b.CloseCol();

        b.CloseCol();
    }

    private void RenderRightColumn(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        int lutIdx,
        StyleClassId publicClass)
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

        // Card 4: DataGrid (@part header/row/cell)
        OpenCard(ref b, 51u, "4. DataGrid (@part header/row/cell, LTR)"u8);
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
        grid.AriaLabel = "Adopted grid";
        grid.Style = s_gridLut[lutIdx];
        grid.PublicClass = publicClass;
        grid.Unstyled = _applyUnstyled;
        b.RenderChild(grid, gridId, paramsChanged: true);
        b.CloseCol();

        // Card 5: TreeView<string> (@part row/toggle/label; preserves s_treeRoots/s_treePrimitives/s_treeControls for C9a_MF8 parity)
        OpenCard(ref b, 60u, "5. TreeView<T> (@part row/toggle/label)"u8);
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
        tree.AriaLabel = "Adopted tree";
        tree.Style = s_treeLut[lutIdx];
        tree.PublicClass = publicClass;
        tree.Unstyled = _applyUnstyled;
        b.RenderChild(tree, treeId, paramsChanged: true);
        b.CloseCol();

        b.CloseCol();
    }

    private static void OpenCard(scoped ref FrameBuilder b, uint key, ReadOnlySpan<byte> headingUtf8)
    {
        bool isGlass = b.ActiveStyleProvider?.Id == LaneCControlStyleProviders.GlassId &&
            Shared.M16ShowcaseShell.IsGlassVisuallyEnabled(ref b);
        Style cardStyle = Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            Width = Dimension.Percent(100f),
            Padding = Edges.All(8f),
            GapRow = 6f,
            BorderRadius = Corners.All(8f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            Background = isGlass
                ? ColorToken.FromThemeOpacity(ThemeColorId.SurfaceElevated, 42)
                : ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
        };
        _ = b.OpenCol(in cardStyle, stableKey: key);

        Style headingStyle = Ravia.Style.Default with
        {
            FontSize = 13f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            Flags = StyleFlags.TextNoWrap,
        };
        _ = b.Text(in headingStyle, headingUtf8, stableKey: key + 100u);
    }

    private int ResolveOverrideLutIndex() =>
        (_applyPx5 ? 1 : 0) |
        (_applyBorder0 ? 2 : 0) |
        (_applyGlassNone ? 4 : 0) |
        (_applyShadowInnerNone ? 8 : 0);

    private static StyleOverride[] BuildOverrideLut(StyleOverride baseOverride)
    {
        var lut = new StyleOverride[16];
        for (int mask = 0; mask < 16; mask++)
        {
            StyleOverride acc = baseOverride;
            if ((mask & 1) != 0)
            {
                acc = StyleOverride.Merge(in acc, in s_px5);
            }

            if ((mask & 2) != 0)
            {
                acc = StyleOverride.Merge(in acc, in s_border0);
            }

            if ((mask & 4) != 0)
            {
                acc = StyleOverride.Merge(in acc, in s_glassNone);
            }

            if ((mask & 8) != 0)
            {
                acc = StyleOverride.Merge(in acc, in s_shadowInnerNone);
            }

            lut[mask] = acc;
        }

        return lut;
    }
}
