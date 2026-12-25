namespace Ravia.Controls;

/// <summary>
/// Section-offset-aware 1D virtualized list designed for <see cref="CustomScrollView"/> and
/// <see cref="SliverSection"/> (and equally compatible inside standalone <c>&lt;ScrollView&gt;</c>).
/// Emits <c>O(visible)</c> item nodes via <see cref="VirtualizeStateTable"/>'s delta-encoded Fenwick tree
/// and collapses completely off-screen sections to a single <c>O(1)</c> placeholder spacer (0 B steady-state GC).
/// </summary>
/// <typeparam name="TItem">Item element type.</typeparam>
[RaviaStyleTarget("SliverList")]
public sealed class SliverList<TItem> : RaviaComponent
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.SliverList;

    private const uint ListContainerKey = 0x534C_4C54u; // 'SLLT'
    private const uint VirtualizeSlotKey = 0x534C_5654u; // 'SLVT'

    private SliverScrollCoordinator? _coordinator;

    /// <summary>Collection of items to virtualize (fast-paths arrays and <see cref="List{T}"/> with zero boxing).</summary>
    [Parameter]
    public IReadOnlyList<TItem>? Items { get; set; }

    /// <summary>Templated row builder invoked for each visible item by <c>in</c> reference (0 B GC).</summary>
    [Parameter]
    public RenderFragment<TItem> ItemTemplate { get; set; }

    /// <summary>Optional content rendered when <see cref="Items"/> is <c>null</c> or empty.</summary>
    [Parameter]
    public RenderFragment EmptyContent { get; set; }

    /// <summary>Estimated logical height of a single item row in points (default <c>48 pt</c>).</summary>
    [Parameter]
    public float EstimatedItemHeight { get; set; } = 48f;

    /// <summary>Vertical spacing between adjacent rows in logical points (default <c>0</c>).</summary>
    [Parameter]
    public float Gap { get; set; }

    /// <summary>Number of extra rows materialized before and after the visible viewport (default <c>3</c>).</summary>
    [Parameter]
    public int Overscan { get; set; } = 3;

    /// <summary>Monotonic key whose change resets measured Fenwick item heights (e.g. after filtering/sorting).</summary>
    [Parameter]
    public int ResetKey { get; set; }

    /// <summary>Zero-based item index to scroll into view (<c>&lt; 0</c> = inactive).</summary>
    [Parameter]
    public int EnsureVisibleIndex { get; set; } = -1;

    /// <summary>Extra padding margin in logical points around <see cref="EnsureVisibleIndex"/>.</summary>
    [Parameter]
    public float EnsureVisibleMargin { get; set; }

    /// <summary>Optional counter incremented to re-trigger <see cref="EnsureVisibleIndex"/> for the same index.</summary>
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
        IReadOnlyList<TItem>? items = Items;
        int count = CountItems(items);
        float safeGap = float.IsFinite(Gap) && Gap > 0f ? Gap : 0f;

        Style structuralBase = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
            GapRow = safeGap,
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

        uint containerIdx = b.OpenBox(in containerStyle, selfId.Value, ListContainerKey);
        ControlRootStyleHelper.ApplyChannels(ref b, containerIdx, in resolvedRoot);
        b.SetTestId(containerIdx, selfId.Value, ListContainerKey, TestId);

        if (count == 0)
        {
            if (EmptyContent.HasValue)
            {
                EmptyContent.Invoke(ref b);
            }

            b.CloseBox();
            return;
        }

        float estimatedStart = _coordinator?.EstimatedCursorY ?? 0f;

        VirtualizeWindow window = b.BeginSliverVirtualize(
            selfId.Value,
            VirtualizeSlotKey,
            count,
            EstimatedItemHeight,
            Overscan,
            ResetKey,
            estimatedStart,
            containerIdx,
            Orientation.Vertical,
            EnsureVisibleIndex,
            EnsureVisibleMargin,
            EnsureVisibleKey,
            out float totalExtent);

        _ = _coordinator?.AdvanceEstimatedCursor(totalExtent);

        if (ItemTemplate.HasValue && items is not null)
        {
            if (items is TItem[] arr)
            {
                for (int i = window.StartIndex; i < window.EndIndex; i++)
                {
                    _ = b.BeginVirtualizeItem(window.SlotIndex, i, Orientation.Vertical);
                    ItemTemplate.Invoke(ref b, in arr[i], itemKey: (uint)(i + 1));
                    b.EndVirtualizeItem();
                }
            }
            else if (items is List<TItem> list)
            {
                for (int i = window.StartIndex; i < window.EndIndex; i++)
                {
                    _ = b.BeginVirtualizeItem(window.SlotIndex, i, Orientation.Vertical);
                    TItem item = list[i];
                    ItemTemplate.Invoke(ref b, in item, itemKey: (uint)(i + 1));
                    b.EndVirtualizeItem();
                }
            }
            else
            {
                for (int i = window.StartIndex; i < window.EndIndex; i++)
                {
                    _ = b.BeginVirtualizeItem(window.SlotIndex, i, Orientation.Vertical);
                    TItem item = items[i];
                    ItemTemplate.Invoke(ref b, in item, itemKey: (uint)(i + 1));
                    b.EndVirtualizeItem();
                }
            }
        }

        b.EndVirtualize(in window);
        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
    }

    private static int CountItems(IReadOnlyList<TItem>? items) => items switch
    {
        null => 0,
        TItem[] arr => RaviaVirtualize.Count(arr),
        List<TItem> list => RaviaVirtualize.Count(list),
        _ => RaviaVirtualize.Count(items),
    };
}
