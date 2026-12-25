namespace Ravia.Controls;

/// <summary>
/// Row-grouped 2D virtualized grid backed by <see cref="VirtualizeStateTable"/>'s <c>O(log R)</c> Fenwick tree.
/// Supports fixed <see cref="Columns"/> or responsive <see cref="MinColumnWidth"/>, fixed <see cref="RowHeight"/>
/// or variable measured rows, item-level <see cref="EnsureVisibleIndex"/> mapped to row
/// <c>EnsureVisibleIndex / effectiveColumns</c>, exact-width trailing empty cells on incomplete final rows,
/// and seamless operation both inside <see cref="CustomScrollView"/> and standalone inside
/// <c>&lt;ScrollView&gt;</c> (0 B steady-state GC).
/// </summary>
/// <typeparam name="TItem">Item element type.</typeparam>
[RaviaStyleTarget("VirtualizeGrid")]
public sealed class VirtualizeGrid<TItem> : RaviaComponent
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.VirtualizeGrid;

    private const uint GridContainerKey = 0x5647_5244u; // 'VGRD'
    private const uint VirtualizeSlotKey = 0x5647_5654u; // 'VGVT'

    private SliverScrollCoordinator? _coordinator;
    private float _settledWidth;
    private float _settledHeight;
    private int _resolvedColumns = 1;

    /// <summary>Collection of items to render in a 2D virtualized grid.</summary>
    [Parameter]
    public IReadOnlyList<TItem>? Items { get; set; }

    /// <summary>Templated tile builder invoked for each visible item by <c>in</c> reference (0 B GC).</summary>
    [Parameter]
    public RenderFragment<TItem> ItemTemplate { get; set; }

    /// <summary>Optional content rendered when <see cref="Items"/> is <c>null</c> or empty.</summary>
    [Parameter]
    public RenderFragment EmptyContent { get; set; }

    /// <summary>Fixed column count when <see cref="MinColumnWidth"/> is <c>&lt;= 0</c> (default <c>2</c>).</summary>
    [Parameter]
    public int Columns { get; set; } = 2;

    /// <summary>
    /// Optional responsive minimum tile width in logical points. When <c>&gt; 0</c>, overrides <see cref="Columns"/>
    /// dynamically from settled container width: <c>max(1, floor((width + ColumnGap) / (MinColumnWidth + ColumnGap)))</c>.
    /// </summary>
    [Parameter]
    public float MinColumnWidth { get; set; }

    /// <summary>Optional uniform row height in logical points (<c>&lt;= 0</c> uses variable measured heights seeded from <see cref="EstimatedRowHeight"/>).</summary>
    [Parameter]
    public float RowHeight { get; set; }

    /// <summary>Estimated logical row height used before layout settles when <see cref="RowHeight"/> is <c>&lt;= 0</c> (default <c>120 pt</c>).</summary>
    [Parameter]
    public float EstimatedRowHeight { get; set; } = 120f;

    /// <summary>Vertical spacing between grid rows in logical points (default <c>8 pt</c>).</summary>
    [Parameter]
    public float RowGap { get; set; } = 8f;

    /// <summary>Horizontal spacing between grid columns in logical points (default <c>8 pt</c>).</summary>
    [Parameter]
    public float ColumnGap { get; set; } = 8f;

    /// <summary>Number of extra grid rows materialized before and after the visible viewport (default <c>2</c>).</summary>
    [Parameter]
    public int OverscanRows { get; set; } = 2;

    /// <summary>Monotonic key whose change resets measured Fenwick row heights.</summary>
    [Parameter]
    public int ResetKey { get; set; }

    /// <summary>Zero-based <b>item</b> index to scroll into view (<c>&lt; 0</c> = inactive); mapped internally to row <c>EnsureVisibleIndex / effectiveColumns</c>.</summary>
    [Parameter]
    public int EnsureVisibleIndex { get; set; } = -1;

    /// <summary>Extra padding margin in logical points around the target row.</summary>
    [Parameter]
    public float EnsureVisibleMargin { get; set; }

    /// <summary>Optional counter incremented to re-trigger <see cref="EnsureVisibleIndex"/> for the same item index.</summary>
    [Parameter]
    public int EnsureVisibleKey { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key for <c>Ravia.Testing</c> and E2E drivers.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant for global component stylesheets.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class applied after target and variant rules.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips default visual chrome and global target stylesheet rules.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <summary>Most recently resolved column count used during rendering.</summary>
    public int EffectiveColumns => _resolvedColumns;

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        if (b.TryReadCascadingValue(name: null, out SliverScrollCoordinator? next) && !ReferenceEquals(_coordinator, next))
        {
            _coordinator = next;
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        if (TryGetSettledLayoutBox(out LayoutBox settled, GridContainerKey) && settled.Width > 1f)
        {
            _settledWidth = settled.Width;
            _settledHeight = settled.Height;
        }

        float safeRowGap = float.IsFinite(RowGap) && RowGap > 0f ? RowGap : 0f;
        float safeColGap = float.IsFinite(ColumnGap) && ColumnGap > 0f ? ColumnGap : 0f;

        Style structuralBase = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
            GapRow = safeRowGap,
            FlexShrink = 0f,
        };
        StyleOverride visualDefaults = StyleOverride.None;
        Style containerStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralBase,
            in visualDefaults,
            Style,
            StyleVariant,
            PublicClass,
            Unstyled,
            StyleConditionFlags.None,
            suppressGlobalRules: false,
            attachVisualEffect: true,
            out StyleOverride resolvedRoot);

        uint containerIdx = b.OpenBox(in containerStyle, selfId.Value, GridContainerKey);
        ControlRootStyleHelper.ApplyChannels(ref b, containerIdx, in resolvedRoot);
        b.RegisterLayoutSettleWaiter(selfId, containerIdx, _settledWidth, _settledHeight, GridContainerKey);
        b.SetAccessibilityRole(containerIdx, selfId.Value, GridContainerKey, AccessibilityRole.Group);
        b.SetFocusScope(containerIdx, selfId.Value, GridContainerKey, FocusScopeMode.Directional2D);
        b.SetTestId(containerIdx, selfId.Value, GridContainerKey, TestId);

        IReadOnlyList<TItem>? items = Items;
        int itemCount = CountItems(items);
        if (itemCount == 0)
        {
            _resolvedColumns = ResolveColumns(in b, containerStyle.Padding, safeColGap);
            if (EmptyContent.HasValue)
            {
                EmptyContent.Invoke(ref b);
            }

            b.CloseBox();
            return;
        }

        int columns = ResolveColumns(in b, containerStyle.Padding, safeColGap);
        _resolvedColumns = columns;

        int rowCount = (itemCount + columns - 1) / columns;
        bool hasFixedRowH = float.IsFinite(RowHeight) && RowHeight > 0f;
        float rowEstimate = hasFixedRowH
            ? RowHeight
            : (float.IsFinite(EstimatedRowHeight) && EstimatedRowHeight > 1f ? EstimatedRowHeight : 120f);

        // Combine column count into effective reset key so responsive column changes cleanly reset Fenwick heights.
        int effectiveResetKey = unchecked((ResetKey * 397) ^ columns);
        int targetRow = EnsureVisibleIndex >= 0 && EnsureVisibleIndex < itemCount
            ? EnsureVisibleIndex / columns
            : -1;

        float estimatedStart = _coordinator?.EstimatedCursorY ?? 0f;

        VirtualizeWindow window = b.BeginSliverVirtualize(
            selfId.Value,
            VirtualizeSlotKey,
            rowCount,
            rowEstimate,
            OverscanRows,
            effectiveResetKey,
            estimatedStart,
            containerIdx,
            Orientation.Vertical,
            targetRow,
            EnsureVisibleMargin,
            EnsureVisibleKey,
            out float totalExtent);

        _ = _coordinator?.AdvanceEstimatedCursor(totalExtent);

        Style rowStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = hasFixedRowH ? Dimension.Px(RowHeight) : Dimension.Auto,
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Stretch,
            GapColumn = safeColGap,
            FlexShrink = 0f,
        };

        Style cellStyle = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            FlexShrink = 1f,
            FlexBasis = Dimension.Px(0f),
            MinWidth = Dimension.Px(0f),
            Height = hasFixedRowH ? Dimension.Percent(100f) : Dimension.Auto,
            Direction = FlexDirection.Column,
        };

        if (ItemTemplate.HasValue && items is not null)
        {
            TItem[]? arr = items as TItem[];
            List<TItem>? list = arr is null ? items as List<TItem> : null;

            for (int r = window.StartIndex; r < window.EndIndex; r++)
            {
                _ = b.BeginVirtualizeItem(window.SlotIndex, r, Orientation.Vertical);
                _ = b.OpenBox(in rowStyle);

                int baseIndex = r * columns;
                for (int c = 0; c < columns; c++)
                {
                    int itemIdx = baseIndex + c;
                    if (itemIdx < itemCount)
                    {
                        _ = b.OpenBox(in cellStyle);
                        if (arr is not null)
                        {
                            ItemTemplate.Invoke(ref b, in arr[itemIdx], itemKey: (uint)(itemIdx + 1));
                        }
                        else if (list is not null)
                        {
                            TItem item = list[itemIdx];
                            ItemTemplate.Invoke(ref b, in item, itemKey: (uint)(itemIdx + 1));
                        }
                        else
                        {
                            TItem item = items[itemIdx];
                            ItemTemplate.Invoke(ref b, in item, itemKey: (uint)(itemIdx + 1));
                        }

                        b.CloseBox();
                    }
                    else
                    {
                        // Trailing empty spacer cell preserves exact column widths on incomplete final rows.
                        _ = b.Box(in cellStyle);
                    }
                }

                b.CloseBox(); // rowStyle
                b.EndVirtualizeItem();
            }
        }

        b.EndVirtualize(in window);
        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
    }

    private int ResolveColumns(in FrameBuilder b, in Edges padding, float colGap)
    {
        if (float.IsFinite(MinColumnWidth) && MinColumnWidth > 1f)
        {
            float availW = _settledWidth > 1f
                ? _settledWidth
                : (b.TryGetEnclosingScrollMetrics(out _, out _, out _, out _, out float vpW, out _) && vpW > 1f
                    ? vpW
                    : 320f);
            float padH = (float.IsFinite(padding.Left) && padding.Left > 0f ? padding.Left : 0f) +
                         (float.IsFinite(padding.Right) && padding.Right > 0f ? padding.Right : 0f);
            float innerW = MathF.Max(1f, availW - padH);
            int responsive = (int)MathF.Floor((innerW + colGap) / (MinColumnWidth + colGap));
            return Math.Max(1, responsive);
        }

        return Math.Max(1, Columns);
    }

    private static int CountItems(IReadOnlyList<TItem>? items) => items switch
    {
        null => 0,
        TItem[] arr => RaviaVirtualize.Count(arr),
        List<TItem> list => RaviaVirtualize.Count(list),
        _ => RaviaVirtualize.Count(items),
    };
}
