namespace Ravia.Controls;

/// <summary>
/// Virtualized hierarchical tree control supporting arbitrary generic models, iterative cycle-guarded
/// flattening (<c>MaxTreeDepth = 64</c>), lazy asynchronous child loading (<see cref="LoadChildrenAsync"/>)
/// with per-node <see cref="Spinner"/> indicators, RTL-mirrored indentation and WAI-ARIA keyboard
/// navigation, and single or key-based multi-selection (0 B steady-state GC, Hot Reload <c>ENC0021</c>-safe).
/// </summary>
/// <typeparam name="TItem">Tree node model type.</typeparam>
[RaviaStyleTarget("TreeView")]
[RaviaStylePart("row")]
[RaviaStylePart("toggle")]
[RaviaStylePart("label")]
public sealed partial class TreeView<TItem> : RaviaComponent
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.TreeView;

    private const int MaxTreeDepth = 64;
    private const uint ScrollKey = 0x5452_5356u; // 'TRSV'
    private const uint VirtualizeKey = 0x5452_5652u; // 'TRVR'
    private const uint RowKeySalt = 0x5452_5257u; // 'TRRW'
    private const uint ToggleKeySalt = 0x5452_5447u; // 'TRTG'
    private const uint SpinnerCallSiteId = 1u;

    private const ushort RowSlotId = 1;
    private const ushort ToggleSlotId = 2;

    private readonly HashSet<string> _expandedSet = new(StringComparer.Ordinal);
    private readonly HashSet<string> _selectedKeySet = new(StringComparer.Ordinal);
    private readonly HashSet<string> _loadingKeys = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<TItem>> _loadedChildren = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CancellationTokenSource> _loadingCts = new(StringComparer.Ordinal);
    private readonly HashSet<string> _flattenVisited = new(StringComparer.Ordinal);

    private FlatTreeRow<TItem>[] _rows = new FlatTreeRow<TItem>[32];
    private int _rowCount;
    private FlattenFrame[] _flattenStack = new FlattenFrame[MaxTreeDepth + 2];
    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);

    private bool _flatDirty = true;
    private int _flatResetKey;
    private IReadOnlyList<TItem>? _lastItemsRef;
    private int _lastItemsCount = -1;
    private Func<TItem, IReadOnlyList<TItem>?>? _lastChildrenSelector;
    private Func<TItem, string>? _lastKeySelector;
    private Func<TItem, bool>? _lastHasChildrenSelector;
    private bool _hadControlledExpandedKeys;
    private bool _hadControlledSelectedKeys;
    private int _highlightedFlatIndex = -1;
    private int _ensureVisibleIndex = -1;
    private int _ensureVisibleKey;
    private long _loadGeneration;
    private bool _lastIsRtl;

    /// <summary>Top-level root items.</summary>
    [Parameter]
    public IReadOnlyList<TItem>? Items { get; set; }

    /// <summary>Extracts synchronous child items for a given node.</summary>
    [Parameter]
    public Func<TItem, IReadOnlyList<TItem>?>? ChildrenSelector { get; set; }

    /// <summary>Extracts a stable unique string key for each node (defaults to <c>item?.ToString()</c>).</summary>
    [Parameter]
    public Func<TItem, string>? KeySelector { get; set; }

    /// <summary>Optional predicate indicating whether a node has children (including lazily loaded children).</summary>
    [Parameter]
    public Func<TItem, bool>? HasChildrenSelector { get; set; }

    /// <summary>Optional asynchronous child loader invoked the first time an unloaded expandable node expands.</summary>
    [Parameter]
    public Func<TItem, CancellationToken, ValueTask<IReadOnlyList<TItem>>>? LoadChildrenAsync { get; set; }

    /// <summary>Extracts the display label for each node (defaults to <c>item?.ToString()</c>).</summary>
    [Parameter]
    public Func<TItem, string>? ItemTextSelector { get; set; }

    /// <summary>Optional icon selector rendered before each node label.</summary>
    [Parameter]
    public Func<TItem, RaviaIcon?>? ItemIconSelector { get; set; }

    /// <summary>Optional custom row content template receiving zero-boxing <see cref="TreeNodeContext{TItem}"/>.</summary>
    [Parameter]
    public RenderFragment<TreeNodeContext<TItem>> ItemTemplate { get; set; }

    /// <summary>Currently expanded node keys (supports <c>@bind-ExpandedKeys</c>).</summary>
    [Parameter]
    public IReadOnlyList<string>? ExpandedKeys { get; set; }

    /// <summary>Zero-GC callback invoked when node expansion changes (supports <c>@bind-ExpandedKeys</c>).</summary>
    [Parameter]
    public RaviaCallback<IReadOnlyList<string>> ExpandedKeysChanged { get; set; }

    /// <summary>Node selection mode (default <see cref="TreeSelectionMode.Single"/>).</summary>
    [Parameter]
    public TreeSelectionMode SelectionMode { get; set; } = TreeSelectionMode.Single;

    /// <summary>Selected node in <see cref="TreeSelectionMode.Single"/> mode (supports <c>@bind-SelectedItem</c>).</summary>
    [Parameter]
    public TItem SelectedItem { get; set; } = default!;

    /// <summary>Zero-GC callback invoked when selection changes in <see cref="TreeSelectionMode.Single"/> mode.</summary>
    [Parameter]
    public RaviaCallback<TItem> SelectedItemChanged { get; set; }

    /// <summary>Selected node keys in <see cref="TreeSelectionMode.Multi"/> mode (supports <c>@bind-SelectedKeys</c>).</summary>
    [Parameter]
    public IReadOnlyList<string>? SelectedKeys { get; set; }

    /// <summary>Zero-GC callback invoked when selected keys change in <see cref="TreeSelectionMode.Multi"/> mode.</summary>
    [Parameter]
    public RaviaCallback<IReadOnlyList<string>> SelectedKeysChanged { get; set; }

    /// <summary>Indentation per nesting depth level in logical points (default <c>20 pt</c>).</summary>
    [Parameter]
    public float IndentPx { get; set; } = 20f;

    /// <summary>Optional explicit accessibility label for the tree container.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key for <c>Ravia.Testing</c> and E2E drivers.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant selector matched against stylesheet <c>TreeView.variant</c> rules.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class identifier bound from <c>Class="..."</c> by <c>Ravia.Compiler</c>.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips visual defaults and application stylesheet rules while preserving structure, focus, semantics, and local <see cref="Style"/> overrides.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <summary>Total number of currently visible flattened rows.</summary>
    public int FlattenedRowCount
    {
        get
        {
            EnsureFlattened();
            return _rowCount;
        }
    }

    /// <summary>Current keyboard-highlighted flattened row index (or <c>-1</c>).</summary>
    public int HighlightedIndex => _highlightedFlatIndex;

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        bool structureChanged = false;
        int itemsCount = Items?.Count ?? 0;
        if (!ReferenceEquals(_lastItemsRef, Items) ||
            _lastItemsCount != itemsCount ||
            !ReferenceEquals(_lastChildrenSelector, ChildrenSelector) ||
            !ReferenceEquals(_lastKeySelector, KeySelector) ||
            !ReferenceEquals(_lastHasChildrenSelector, HasChildrenSelector))
        {
            _lastItemsRef = Items;
            _lastItemsCount = itemsCount;
            _lastChildrenSelector = ChildrenSelector;
            _lastKeySelector = KeySelector;
            _lastHasChildrenSelector = HasChildrenSelector;
            structureChanged = true;
        }

        if (ExpandedKeys is not null)
        {
            _hadControlledExpandedKeys = true;
            if (SyncSetFromListChanged(_expandedSet, ExpandedKeys, _flattenVisited))
            {
                structureChanged = true;
            }
        }
        else if (_hadControlledExpandedKeys)
        {
            _hadControlledExpandedKeys = false;
            if (_expandedSet.Count > 0)
            {
                _expandedSet.Clear();
                structureChanged = true;
            }
        }

        if (SelectedKeys is not null)
        {
            _hadControlledSelectedKeys = true;
            _ = SyncSetFromListChanged(_selectedKeySet, SelectedKeys, _flattenVisited);
        }
        else if (_hadControlledSelectedKeys)
        {
            _hadControlledSelectedKeys = false;
            _selectedKeySet.Clear();
        }

        if (structureChanged)
        {
            _flatDirty = true;
        }
    }

    private static bool SyncSetFromListChanged(HashSet<string> set, IReadOnlyList<string> source, HashSet<string> scratch)
    {
        scratch.Clear();
        for (int i = 0; i < source.Count; i++)
        {
            string? s = source[i];
            if (!string.IsNullOrEmpty(s))
            {
                scratch.Add(s);
            }
        }

        bool changed = scratch.Count != set.Count;
        if (!changed)
        {
            foreach (string s in scratch)
            {
                if (!set.Contains(s))
                {
                    changed = true;
                    break;
                }
            }
        }

        if (!changed)
        {
            scratch.Clear();
            return false;
        }

        set.Clear();
        foreach (string s in scratch)
        {
            set.Add(s);
        }

        scratch.Clear();
        return true;
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        CancelAllLazyLoads();
        Array.Clear(_rows, 0, _rowCount);
        _rowCount = 0;
        Array.Clear(_flattenStack, 0, _flattenStack.Length);
        _expandedSet.Clear();
        _selectedKeySet.Clear();
        _loadingKeys.Clear();
        _loadedChildren.Clear();
        _flattenVisited.Clear();
        base.OnUnmount();
    }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        if (b.TryReadCascadingValue(name: null, out ViewportInfo next) && !_viewport.Equals(next))
        {
            _viewport = next;
            return true;
        }

        return false;
    }

    private void EnsureFlattened()
    {
        IReadOnlyList<TItem>? roots = Items;
        int rootsCount = roots?.Count ?? 0;
        if (!_flatDirty && ReferenceEquals(_lastItemsRef, roots) && _lastItemsCount == rootsCount)
        {
            return;
        }

        _lastItemsRef = roots;
        _lastItemsCount = rootsCount;
        _flatDirty = false;

        int prevCount = _rowCount;
        _rowCount = 0;
        _flattenVisited.Clear();

        if (roots is not null && rootsCount > 0)
        {
            int sp = 0;
            _flattenStack[sp++] = new FlattenFrame
            {
                List = roots,
                NextIndex = 0,
                Depth = 0,
                ParentFlatIndex = -1,
                ParentKey = null,
            };

            while (sp > 0)
            {
                ref FlattenFrame top = ref _flattenStack[sp - 1];
                if (top.List is null || top.NextIndex >= top.List.Count)
                {
                    if (top.ParentKey is not null)
                    {
                        _flattenVisited.Remove(top.ParentKey);
                    }

                    top = default;
                    sp--;
                    continue;
                }

                TItem item = top.List[top.NextIndex++];
                int depth = top.Depth;
                int parentFlatIdx = top.ParentFlatIndex;
                string key = GetItemKey(item, _rowCount);

                // Guard against cyclic graphs via active ancestor key tracking + MaxTreeDepth cap.
                if (!_flattenVisited.Add(key))
                {
                    continue;
                }

                IReadOnlyList<TItem>? children = ResolveChildren(item, key);
                bool hasChildren = (children is { Count: > 0 }) ||
                    (HasChildrenSelector is { } hasSel && hasSel(item));
                bool isLoading = _loadingKeys.Contains(key);
                bool isExpanded = hasChildren && _expandedSet.Contains(key);

                int flatIdx = _rowCount;
                AppendFlatRow(new FlatTreeRow<TItem>
                {
                    Item = item,
                    Key = key,
                    Depth = depth,
                    ParentFlatIndex = parentFlatIdx,
                    HasChildren = hasChildren,
                    IsExpanded = isExpanded,
                    IsLoading = isLoading,
                });

                if (isExpanded && children is { Count: > 0 } && depth + 1 < MaxTreeDepth && sp < _flattenStack.Length)
                {
                    _flattenStack[sp++] = new FlattenFrame
                    {
                        List = children,
                        NextIndex = 0,
                        Depth = depth + 1,
                        ParentFlatIndex = flatIdx,
                        ParentKey = key,
                    };
                }
                else
                {
                    _flattenVisited.Remove(key);
                }
            }
        }

        if (_rowCount < prevCount)
        {
            Array.Clear(_rows, _rowCount, prevCount - _rowCount);
        }

        _flattenVisited.Clear();
        _flatResetKey++;
        if (_highlightedFlatIndex >= _rowCount)
        {
            _highlightedFlatIndex = _rowCount - 1;
        }
    }

    private void AppendFlatRow(in FlatTreeRow<TItem> row)
    {
        if (_rowCount == _rows.Length)
        {
            int nextCap = _rows.Length == 0 ? 32 : _rows.Length * 2;
            Array.Resize(ref _rows, nextCap);
        }

        _rows[_rowCount++] = row;
    }

    private IReadOnlyList<TItem>? ResolveChildren(TItem item, string key)
    {
        if (_loadedChildren.TryGetValue(key, out IReadOnlyList<TItem>? loaded))
        {
            return loaded;
        }

        return ChildrenSelector is { } selector ? selector(item) : null;
    }

    private void ToggleExpand(int flatIndex)
    {
        EnsureFlattened();
        if ((uint)flatIndex >= (uint)_rowCount)
        {
            return;
        }

        FlatTreeRow<TItem> row = _rows[flatIndex];
        if (!row.HasChildren)
        {
            return;
        }

        if (_expandedSet.Remove(row.Key))
        {
            CancelLazyLoad(row.Key);
            PublishExpandedKeys();
            _flatDirty = true;
            StateHasChanged();
            return;
        }

        _expandedSet.Add(row.Key);
        PublishExpandedKeys();
        _flatDirty = true;

        IReadOnlyList<TItem>? existing = ResolveChildren(row.Item, row.Key);
        if ((existing is null || existing.Count == 0) && LoadChildrenAsync is not null && !_loadingKeys.Contains(row.Key))
        {
            StartLazyLoad(row.Item, row.Key);
        }

        StateHasChanged();
    }

    private void StartLazyLoad(TItem item, string key)
    {
        Func<TItem, CancellationToken, ValueTask<IReadOnlyList<TItem>>>? loader = LoadChildrenAsync;
        if (loader is null)
        {
            return;
        }

        CancelLazyLoad(key);
        long gen = ++_loadGeneration;
        var cts = new CancellationTokenSource();
        _loadingCts[key] = cts;
        _loadingKeys.Add(key);
        CancellationToken ct = cts.Token;

        RunAsync(async () =>
        {
            try
            {
                IReadOnlyList<TItem> loaded = await loader(item, ct).ConfigureAwait(true);
                if (IsUnmounted || ct.IsCancellationRequested)
                {
                    return;
                }

                if (_loadingCts.TryGetValue(key, out CancellationTokenSource? currentCts) && ReferenceEquals(currentCts, cts))
                {
                    _ = gen;
                    _loadedChildren[key] = loaded ?? Array.Empty<TItem>();
                    _loadingKeys.Remove(key);
                    _flatDirty = true;
                    StateHasChanged();
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch
            {
                // Faulted lazy-load must clear spinner & re-flatten so idle CPU returns to 0%.
            }
            finally
            {
                bool stoppedActive = false;
                if (_loadingCts.TryGetValue(key, out CancellationTokenSource? activeCts) && ReferenceEquals(activeCts, cts))
                {
                    _loadingCts.Remove(key);
                    if (_loadingKeys.Remove(key))
                    {
                        stoppedActive = true;
                    }
                }

                cts.Dispose();
                if (stoppedActive && !IsUnmounted)
                {
                    _flatDirty = true;
                    StateHasChanged();
                }
            }
        });
    }

    private void CancelLazyLoad(string key)
    {
        _loadingKeys.Remove(key);
        if (_loadingCts.TryGetValue(key, out CancellationTokenSource? cts))
        {
            _loadingCts.Remove(key);
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    private void CancelAllLazyLoads()
    {
        _loadGeneration++;
        foreach (KeyValuePair<string, CancellationTokenSource> kv in _loadingCts)
        {
            try
            {
                kv.Value.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        _loadingCts.Clear();
        _loadingKeys.Clear();
    }

    private void SelectRow(int flatIndex)
    {
        EnsureFlattened();
        if (SelectionMode == TreeSelectionMode.None || (uint)flatIndex >= (uint)_rowCount)
        {
            return;
        }

        FlatTreeRow<TItem> row = _rows[flatIndex];
        _highlightedFlatIndex = flatIndex;

        if (SelectionMode == TreeSelectionMode.Single)
        {
            SelectedItem = row.Item;
            SelectedItemChanged.Invoke(row.Item);
            StateHasChanged();
            return;
        }

        if (!_selectedKeySet.Remove(row.Key))
        {
            _selectedKeySet.Add(row.Key);
        }

        string[] snapshot = SnapshotSet(_selectedKeySet);
        SelectedKeys = snapshot;
        SelectedKeysChanged.Invoke(snapshot);
        StateHasChanged();
    }

    private void PublishExpandedKeys()
    {
        string[] snapshot = SnapshotSet(_expandedSet);
        ExpandedKeys = snapshot;
        ExpandedKeysChanged.Invoke(snapshot);
    }

    private string GetItemKey(TItem item, int fallbackIndex)
    {
        if (KeySelector is { } sel)
        {
            string? k = sel(item);
            if (!string.IsNullOrEmpty(k))
            {
                return k;
            }
        }

        string? s = item?.ToString();
        return !string.IsNullOrEmpty(s) ? s : fallbackIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private string GetItemText(TItem item) =>
        ItemTextSelector is { } sel ? (sel(item) ?? string.Empty) : (item?.ToString() ?? string.Empty);

    private static string[] SnapshotSet(HashSet<string> set)
    {
        if (set.Count == 0)
        {
            return Array.Empty<string>();
        }

        string[] arr = new string[set.Count];
        int i = 0;
        foreach (string val in set)
        {
            arr[i++] = val;
        }

        return arr;
    }

    private struct FlattenFrame
    {
        public IReadOnlyList<TItem>? List;
        public int NextIndex;
        public int Depth;
        public int ParentFlatIndex;
        public string? ParentKey;
    }
}
