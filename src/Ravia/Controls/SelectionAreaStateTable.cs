namespace Ravia;

/// <summary>
/// Flat pre-allocated zero-GC state table tracking mounted <c>&lt;SelectionArea&gt;</c> scopes,
/// <c>&lt;SelectionOptOut&gt;</c>/<c>Selectable="false"</c> subtrees, post-build selectable text
/// entries (including memoized child subtrees), active multi-node selection ranges, and a reusable
/// growable UTF-8 clipboard extraction buffer.
/// </summary>
public sealed partial class SelectionAreaStateTable
{
    /// <summary>Default translucent selection highlight color (<c>#3B82F6</c> @ ~35% alpha).</summary>
    public static readonly ColorToken DefaultHighlightColor = ColorToken.FromRgba(59, 130, 246, 92);

    private const int InitialAreaCapacity = 8;
    private const int InitialOptOutCapacity = 16;
    private const int InitialEntryCapacity = 128;
    private const int InitialClipboardScratchBytes = 4096;

    /// <summary>Flat per-frame record of a selectable <c>&lt;Text&gt;</c> or <c>&lt;RichText&gt;</c> node.</summary>
    public readonly struct SelectableTextEntry
    {
        internal SelectableTextEntry(
            int areaIndex,
            uint nodeIndex,
            uint componentId,
            uint stableKey,
            uint ordinal,
            uint textUtf8Offset,
            uint textUtf8Length,
            ElementKind kind)
        {
            AreaIndex = areaIndex;
            NodeIndex = nodeIndex;
            ComponentId = componentId;
            StableKey = stableKey;
            Ordinal = ordinal;
            TextUtf8Offset = textUtf8Offset;
            TextUtf8Length = textUtf8Length;
            Kind = kind;
        }

        /// <summary>Index into the owning <c>&lt;SelectionArea&gt;</c> table.</summary>
        public int AreaIndex { get; }

        /// <summary>Active <see cref="FrameArena"/> node index.</summary>
        public uint NodeIndex { get; }

        /// <summary>Owning component identifier.</summary>
        public uint ComponentId { get; }

        /// <summary>Stable key of the text node.</summary>
        public uint StableKey { get; }

        /// <summary>Zero-based disambiguating occurrence index for repeated <c>(ComponentId, StableKey)</c> pairs within the same area.</summary>
        public uint Ordinal { get; }

        /// <summary>UTF-8 byte offset within the active half-arena slab.</summary>
        public uint TextUtf8Offset { get; }

        /// <summary>UTF-8 byte length within the active half-arena slab.</summary>
        public uint TextUtf8Length { get; }

        /// <summary><see cref="ElementKind.Text"/> or <see cref="ElementKind.RichText"/>.</summary>
        public ElementKind Kind { get; }
    }

    internal struct AreaScope
    {
        public uint ComponentId;
        public uint StableKey;
        public uint RootNodeIndex;
        public uint VisitedFrame;
        public ColorToken HighlightColor;

        public bool HasSelection;
        public uint AnchorComponentId;
        public uint AnchorStableKey;
        public uint AnchorOrdinal;
        public int AnchorEntryIndex;
        public int AnchorByteOffset;

        public uint FocusComponentId;
        public uint FocusStableKey;
        public uint FocusOrdinal;
        public int FocusEntryIndex;
        public int FocusByteOffset;

        public int FirstEntryIndex;
        public int EntryCount;
    }

    private struct OptOutScope
    {
        public uint ComponentId;
        public uint NodeIndex;
        public uint VisitedFrame;
    }

    private AreaScope[] _areas = new AreaScope[InitialAreaCapacity];
    private int _areaCount;

    private OptOutScope[] _optOuts = new OptOutScope[InitialOptOutCapacity];
    private int _optOutCount;

    private SelectableTextEntry[] _entries = new SelectableTextEntry[InitialEntryCapacity];
    private int _entryCount;

    private readonly uint[] _optOutStamp = new uint[FrameArena.MaxNodes];
    private readonly uint[] _areaRootStamp = new uint[FrameArena.MaxNodes];
    private readonly uint[] _dfsStack = new uint[FrameArena.MaxNodes];
    private uint _walkEpoch;

    private byte[] _clipboardScratch = new byte[InitialClipboardScratchBytes];
    private int _activeAreaIndex = -1;

    /// <summary>Number of active <c>&lt;SelectionArea&gt;</c> scopes currently registered.</summary>
    public int AreaCount => _areaCount;

    /// <summary>Number of selectable text entries captured on the most recent frame.</summary>
    public int SelectableEntryCount => _entryCount;

    /// <summary>Index of the most recently interacted <c>&lt;SelectionArea&gt;</c>, or <c>-1</c> if none.</summary>
    public int ActiveAreaIndex => _activeAreaIndex;

    /// <summary>Read-only span of selectable text entries captured on the most recent frame.</summary>
    public ReadOnlySpan<SelectableTextEntry> Entries => _entries.AsSpan(0, _entryCount);

    /// <summary>True when any mounted <c>&lt;SelectionArea&gt;</c> currently holds a non-empty text selection.</summary>
    public bool HasAnySelection
    {
        get
        {
            for (int i = 0; i < _areaCount; i++)
            {
                if (_areas[i].HasSelection && HasNonEmptySelection(in _areas[i]))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>Records or refreshes a <c>&lt;SelectionArea&gt;</c> container node for the current frame (0 B steady-state GC).</summary>
    internal void RecordAreaScope(
        uint componentId,
        uint stableKey,
        uint rootNodeIndex,
        ColorToken highlightColor,
        uint currentFrame)
    {
        ColorToken effectiveColor = highlightColor.IsVisible ? highlightColor : DefaultHighlightColor;
        for (int i = 0; i < _areaCount; i++)
        {
            if (_areas[i].ComponentId == componentId && _areas[i].StableKey == stableKey)
            {
                _areas[i].RootNodeIndex = rootNodeIndex;
                _areas[i].VisitedFrame = currentFrame;
                _areas[i].HighlightColor = effectiveColor;
                return;
            }
        }

        if (_areaCount >= _areas.Length)
        {
            Array.Resize(ref _areas, _areas.Length * 2);
        }

        _areas[_areaCount++] = new AreaScope
        {
            ComponentId = componentId,
            StableKey = stableKey,
            RootNodeIndex = rootNodeIndex,
            VisitedFrame = currentFrame,
            HighlightColor = effectiveColor,
            AnchorEntryIndex = -1,
            FocusEntryIndex = -1,
            FirstEntryIndex = 0,
            EntryCount = 0,
        };
    }

    /// <summary>Records a <c>&lt;SelectionOptOut&gt;</c> or <c>Selectable="false"</c> node root for the current frame (0 B steady-state GC).</summary>
    internal void RecordOptOutScope(uint componentId, uint nodeIndex, uint currentFrame)
    {
        for (int i = 0; i < _optOutCount; i++)
        {
            if (_optOuts[i].ComponentId == componentId &&
                _optOuts[i].NodeIndex == nodeIndex &&
                _optOuts[i].VisitedFrame == currentFrame)
            {
                return;
            }
        }

        if (_optOutCount >= _optOuts.Length)
        {
            Array.Resize(ref _optOuts, _optOuts.Length * 2);
        }

        _optOuts[_optOutCount++] = new OptOutScope
        {
            ComponentId = componentId,
            NodeIndex = nodeIndex,
            VisitedFrame = currentFrame,
        };
    }

    /// <summary>
    /// Walks <see cref="FrameArena.ActiveNodes"/> post-build to populate <see cref="Entries"/> across all
    /// live <c>&lt;SelectionArea&gt;</c> scopes (including memoized child subtrees), re-resolves active
    /// selections, and emits native <see cref="SelectionHighlight"/> quads into <paramref name="arena"/> (0 B GC).
    /// </summary>
    public void FinalizeFrameAndEmitHighlights(FrameArena arena, uint currentFrame)
    {
        ArgumentNullException.ThrowIfNull(arena);
        _entryCount = 0;

        uint nodeCount = arena.NodeCount;
        if (_areaCount == 0 || nodeCount == 0 || arena.RootNodeIndex == ElementNode.NoneIndex)
        {
            arena.ClearAreaSelectionHighlights();
            return;
        }

        uint epoch = ++_walkEpoch;
        if (epoch == 0)
        {
            Array.Clear(_optOutStamp);
            Array.Clear(_areaRootStamp);
            epoch = ++_walkEpoch;
        }

        for (int i = 0; i < _optOutCount; i++)
        {
            if (_optOuts[i].VisitedFrame == currentFrame && _optOuts[i].NodeIndex < nodeCount)
            {
                _optOutStamp[_optOuts[i].NodeIndex] = epoch;
            }
        }

        for (int i = 0; i < _areaCount; i++)
        {
            _areas[i].FirstEntryIndex = 0;
            _areas[i].EntryCount = 0;
            if (_areas[i].VisitedFrame == currentFrame && _areas[i].RootNodeIndex < nodeCount)
            {
                _areaRootStamp[_areas[i].RootNodeIndex] = epoch;
            }
        }

        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int a = 0; a < _areaCount; a++)
        {
            ref AreaScope area = ref _areas[a];
            if (area.VisitedFrame != currentFrame || area.RootNodeIndex >= nodeCount)
            {
                continue;
            }

            if (_optOutStamp[area.RootNodeIndex] == epoch)
            {
                continue;
            }

            int startEntry = _entryCount;
            CollectSelectableEntriesDfs(a, area.RootNodeIndex, nodes, epoch);
            area.FirstEntryIndex = startEntry;
            area.EntryCount = _entryCount - startEntry;

            ReconcileAreaSelection(ref area);
        }

        EmitHighlightsToArena(arena);
    }

    /// <summary>
    /// Writes active <see cref="SelectionHighlight"/> entries into <paramref name="arena"/> in-place
    /// without rebuilding the scene tree or triggering <c>taffy</c> relayout (0 B GC).
    /// </summary>
    public void EmitHighlightsToArena(FrameArena arena)
    {
        ArgumentNullException.ThrowIfNull(arena);
        arena.ClearAreaSelectionHighlights();
        if (_areaCount == 0 || _entryCount == 0)
        {
            return;
        }

        ReadOnlySpan<byte> utf8Slab = arena.ActiveUtf8Bytes;
        for (int a = 0; a < _areaCount; a++)
        {
            ref readonly AreaScope area = ref _areas[a];
            if (!area.HasSelection || area.EntryCount <= 0)
            {
                continue;
            }

            if (!TryGetNormalizedRange(in area, out int startIdx, out int startByte, out int endIdx, out int endByte))
            {
                continue;
            }

            for (int eIdx = startIdx; eIdx <= endIdx; eIdx++)
            {
                if ((uint)eIdx >= (uint)_entryCount)
                {
                    break;
                }

                ref readonly SelectableTextEntry entry = ref _entries[eIdx];
                if (entry.AreaIndex != a || entry.TextUtf8Length == 0)
                {
                    continue;
                }

                int nodeStart = eIdx == startIdx ? startByte : 0;
                int nodeEnd = eIdx == endIdx ? endByte : (int)entry.TextUtf8Length;
                int maxLen = (int)entry.TextUtf8Length;
                nodeStart = Math.Clamp(nodeStart, 0, maxLen);
                nodeEnd = Math.Clamp(nodeEnd, 0, maxLen);

                if (nodeEnd > nodeStart &&
                    (ulong)entry.TextUtf8Offset + entry.TextUtf8Length <= (ulong)utf8Slab.Length)
                {
                    ReadOnlySpan<byte> text = utf8Slab.Slice((int)entry.TextUtf8Offset, maxLen);
                    nodeStart = ClampToUtf8Boundary(text, nodeStart);
                    nodeEnd = ClampToUtf8Boundary(text, nodeEnd);
                    if (nodeEnd > nodeStart)
                    {
                        _ = arena.TryAddSelectionHighlight(entry.NodeIndex, (uint)nodeStart, (uint)nodeEnd, area.HighlightColor);
                    }
                }
            }
        }
    }

    /// <summary>Sets the anchor and focus selection range on <paramref name="areaIndex"/> (0 B GC).</summary>
    internal bool SetSelection(
        int areaIndex,
        int anchorEntryIndex,
        int anchorByteOffset,
        int focusEntryIndex,
        int focusByteOffset,
        ComponentHost? host = null)
    {
        if ((uint)areaIndex >= (uint)_areaCount ||
            (uint)anchorEntryIndex >= (uint)_entryCount ||
            (uint)focusEntryIndex >= (uint)_entryCount)
        {
            return false;
        }

        ref readonly SelectableTextEntry anchor = ref _entries[anchorEntryIndex];
        ref readonly SelectableTextEntry focus = ref _entries[focusEntryIndex];
        if (anchor.AreaIndex != areaIndex || focus.AreaIndex != areaIndex)
        {
            return false;
        }

        // Clear any other area's selection so only one SelectionArea holds an active selection at a time.
        bool clearedOther = false;
        for (int i = 0; i < _areaCount; i++)
        {
            if (i != areaIndex && _areas[i].HasSelection)
            {
                ClearAreaSelection(ref _areas[i]);
                clearedOther = true;
            }
        }

        ref AreaScope area = ref _areas[areaIndex];
        int clampedAnchorByte = Math.Clamp(anchorByteOffset, 0, (int)anchor.TextUtf8Length);
        int clampedFocusByte = Math.Clamp(focusByteOffset, 0, (int)focus.TextUtf8Length);

        bool changed = !area.HasSelection ||
            area.AnchorEntryIndex != anchorEntryIndex ||
            area.AnchorByteOffset != clampedAnchorByte ||
            area.FocusEntryIndex != focusEntryIndex ||
            area.FocusByteOffset != clampedFocusByte;

        area.HasSelection = true;
        area.AnchorEntryIndex = anchorEntryIndex;
        area.AnchorComponentId = anchor.ComponentId;
        area.AnchorStableKey = anchor.StableKey;
        area.AnchorOrdinal = anchor.Ordinal;
        area.AnchorByteOffset = clampedAnchorByte;

        area.FocusEntryIndex = focusEntryIndex;
        area.FocusComponentId = focus.ComponentId;
        area.FocusStableKey = focus.StableKey;
        area.FocusOrdinal = focus.Ordinal;
        area.FocusByteOffset = clampedFocusByte;

        _activeAreaIndex = areaIndex;
        if ((changed || clearedOther) && host is not null)
        {
            host.MarkSelectionRedrawNeeded();
        }

        return changed;
    }

    /// <summary>Updates only the focus endpoint of an active selection drag (0 B GC).</summary>
    internal bool UpdateFocus(int areaIndex, int focusEntryIndex, int focusByteOffset, ComponentHost? host = null)
    {
        if ((uint)areaIndex >= (uint)_areaCount || (uint)focusEntryIndex >= (uint)_entryCount)
        {
            return false;
        }

        ref AreaScope area = ref _areas[areaIndex];
        if (!area.HasSelection)
        {
            return false;
        }

        ref readonly SelectableTextEntry focus = ref _entries[focusEntryIndex];
        if (focus.AreaIndex != areaIndex)
        {
            return false;
        }

        int clampedFocusByte = Math.Clamp(focusByteOffset, 0, (int)focus.TextUtf8Length);
        bool changed = area.FocusEntryIndex != focusEntryIndex || area.FocusByteOffset != clampedFocusByte;
        area.FocusEntryIndex = focusEntryIndex;
        area.FocusComponentId = focus.ComponentId;
        area.FocusStableKey = focus.StableKey;
        area.FocusOrdinal = focus.Ordinal;
        area.FocusByteOffset = clampedFocusByte;
        if (changed && host is not null)
        {
            host.MarkSelectionRedrawNeeded();
        }

        return changed;
    }

    /// <summary>Selects all selectable text entries inside the active (or specified) <c>&lt;SelectionArea&gt;</c> (0 B GC).</summary>
    public bool SelectAll(int areaIndex = -1) => SelectAllCore(host: null, areaIndex);

    /// <summary>Selects all selectable text entries and marks the affected <c>&lt;SelectionArea&gt;</c> owner dirty (0 B GC).</summary>
    internal bool SelectAll(ComponentHost host, int areaIndex = -1) => SelectAllCore(host, areaIndex);

    private bool SelectAllCore(ComponentHost? host, int areaIndex)
    {
        int target = areaIndex >= 0 ? areaIndex : ResolveTargetAreaForSelectAll();
        if ((uint)target >= (uint)_areaCount)
        {
            return false;
        }

        ref readonly AreaScope area = ref _areas[target];
        if (area.EntryCount <= 0)
        {
            return false;
        }

        int firstIdx = area.FirstEntryIndex;
        int lastIdx = area.FirstEntryIndex + area.EntryCount - 1;
        int lastLen = (int)_entries[lastIdx].TextUtf8Length;
        return SetSelection(target, firstIdx, 0, lastIdx, lastLen, host);
    }

    /// <summary>Marks <paramref name="areaIndex"/> as the active area for subsequent <c>Cmd/Ctrl+A</c> shortcuts.</summary>
    internal void SetActiveArea(int areaIndex)
    {
        if ((uint)areaIndex < (uint)_areaCount)
        {
            _activeAreaIndex = areaIndex;
        }
    }

    /// <summary>Clears any active selection across all mounted <c>&lt;SelectionArea&gt;</c> scopes (0 B GC).</summary>
    public bool ClearAllSelections() => ClearAllSelectionsCore(host: null);

    /// <summary>Clears any active selection across all mounted <c>&lt;SelectionArea&gt;</c> scopes and marks affected owners dirty (0 B GC).</summary>
    internal bool ClearAllSelections(ComponentHost host) => ClearAllSelectionsCore(host);

    private bool ClearAllSelectionsCore(ComponentHost? host)
    {
        bool cleared = false;
        for (int i = 0; i < _areaCount; i++)
        {
            if (_areas[i].HasSelection)
            {
                ClearAreaSelection(ref _areas[i]);
                cleared = true;
            }
        }

        if (cleared && host is not null)
        {
            host.MarkSelectionRedrawNeeded();
        }

        return cleared;
    }

    /// <summary>Returns the owning <see cref="ComponentId"/> of <paramref name="areaIndex"/> if valid.</summary>
    internal ComponentId GetAreaOwner(int areaIndex) =>
        (uint)areaIndex < (uint)_areaCount ? new ComponentId(_areas[areaIndex].ComponentId) : ComponentId.None;

    /// <summary>Returns the area index whose <see cref="AreaScope.RootNodeIndex"/> matches <paramref name="rootNodeIndex"/>, or <c>-1</c>.</summary>
    internal int FindAreaByRootNode(uint rootNodeIndex)
    {
        for (int i = 0; i < _areaCount; i++)
        {
            if (_areas[i].RootNodeIndex == rootNodeIndex)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Returns the <see cref="SelectableTextEntry"/> index matching <paramref name="nodeIndex"/>, or <c>-1</c>.</summary>
    internal int FindEntryByNodeIndex(uint nodeIndex)
    {
        for (int i = 0; i < _entryCount; i++)
        {
            if (_entries[i].NodeIndex == nodeIndex)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Gets the slice bounds of entries belonging to <paramref name="areaIndex"/>.</summary>
    internal void GetAreaEntryRange(int areaIndex, out int firstIndex, out int count)
    {
        if ((uint)areaIndex < (uint)_areaCount)
        {
            firstIndex = _areas[areaIndex].FirstEntryIndex;
            count = _areas[areaIndex].EntryCount;
        }
        else
        {
            firstIndex = 0;
            count = 0;
        }
    }

    internal void RebaseForComponent(ComponentId ownerId, long nodeDelta, uint currentFrame)
    {
        uint id = ownerId.Value;
        for (int i = 0; i < _areaCount; i++)
        {
            if (_areas[i].ComponentId == id)
            {
                long rebased = _areas[i].RootNodeIndex + nodeDelta;
                if (rebased >= 0 && rebased < FrameArena.MaxNodes)
                {
                    _areas[i].RootNodeIndex = (uint)rebased;
                    _areas[i].VisitedFrame = currentFrame;
                }
            }
        }

        for (int i = 0; i < _optOutCount; i++)
        {
            if (_optOuts[i].ComponentId == id)
            {
                long rebased = _optOuts[i].NodeIndex + nodeDelta;
                if (rebased >= 0 && rebased < FrameArena.MaxNodes)
                {
                    _optOuts[i].NodeIndex = (uint)rebased;
                    _optOuts[i].VisitedFrame = currentFrame;
                }
            }
        }
    }

    internal void Clear()
    {
        _areaCount = 0;
        _optOutCount = 0;
        _entryCount = 0;
        _activeAreaIndex = -1;
    }

    private void CollectSelectableEntriesDfs(
        int areaIndex,
        uint rootNodeIndex,
        ReadOnlySpan<ElementNode> nodes,
        uint epoch)
    {
        int sp = 0;
        _dfsStack[sp++] = rootNodeIndex;
        int areaStart = _entryCount;

        while (sp > 0)
        {
            uint nodeIdx = _dfsStack[--sp];
            if (nodeIdx >= (uint)nodes.Length)
            {
                continue;
            }

            if (_optOutStamp[nodeIdx] == epoch)
            {
                continue;
            }

            if (nodeIdx != rootNodeIndex && _areaRootStamp[nodeIdx] == epoch)
            {
                continue;
            }

            ref readonly ElementNode node = ref nodes[(int)nodeIdx];
            if (node.Kind is ElementKind.Text or ElementKind.RichText && node.TextUtf8Length > 0)
            {
                uint ordinal = CountExistingOrdinal(areaStart, _entryCount, node.ComponentId, node.StableKey);
                if (_entryCount >= _entries.Length)
                {
                    Array.Resize(ref _entries, _entries.Length * 2);
                }

                _entries[_entryCount++] = new SelectableTextEntry(
                    areaIndex,
                    nodeIdx,
                    node.ComponentId,
                    node.StableKey,
                    ordinal,
                    node.TextUtf8Offset,
                    node.TextUtf8Length,
                    node.Kind);
            }

            // Push children in reverse sibling order so iterative LIFO stack visits in exact forward DFS order.
            uint child = node.FirstChildIndex;
            if (child != ElementNode.NoneIndex)
            {
                int firstPushed = sp;
                while (child != ElementNode.NoneIndex && child < (uint)nodes.Length && sp < _dfsStack.Length)
                {
                    _dfsStack[sp++] = child;
                    child = nodes[(int)child].NextSiblingIndex;
                }

                // Reverse the pushed sibling slice in-place.
                int lo = firstPushed;
                int hi = sp - 1;
                while (lo < hi)
                {
                    (_dfsStack[lo], _dfsStack[hi]) = (_dfsStack[hi], _dfsStack[lo]);
                    lo++;
                    hi--;
                }
            }
        }
    }

    private uint CountExistingOrdinal(int areaStart, int areaEnd, uint componentId, uint stableKey)
    {
        uint count = 0;
        for (int i = areaStart; i < areaEnd; i++)
        {
            if (_entries[i].ComponentId == componentId && _entries[i].StableKey == stableKey)
            {
                count++;
            }
        }

        return count;
    }

    private void ReconcileAreaSelection(ref AreaScope area)
    {
        if (!area.HasSelection)
        {
            return;
        }

        int anchorIdx = FindAreaEntry(in area, area.AnchorComponentId, area.AnchorStableKey, area.AnchorOrdinal);
        int focusIdx = FindAreaEntry(in area, area.FocusComponentId, area.FocusStableKey, area.FocusOrdinal);
        if (anchorIdx < 0 || focusIdx < 0)
        {
            ClearAreaSelection(ref area);
            return;
        }

        area.AnchorEntryIndex = anchorIdx;
        area.FocusEntryIndex = focusIdx;
        area.AnchorByteOffset = Math.Clamp(area.AnchorByteOffset, 0, (int)_entries[anchorIdx].TextUtf8Length);
        area.FocusByteOffset = Math.Clamp(area.FocusByteOffset, 0, (int)_entries[focusIdx].TextUtf8Length);
    }

    private int FindAreaEntry(in AreaScope area, uint componentId, uint stableKey, uint ordinal)
    {
        int end = area.FirstEntryIndex + area.EntryCount;
        for (int i = area.FirstEntryIndex; i < end; i++)
        {
            ref readonly SelectableTextEntry e = ref _entries[i];
            if (e.ComponentId == componentId && e.StableKey == stableKey && e.Ordinal == ordinal)
            {
                return i;
            }
        }

        return -1;
    }

    private int ResolveTargetAreaForSelectAll()
    {
        if ((uint)_activeAreaIndex < (uint)_areaCount && _areas[_activeAreaIndex].EntryCount > 0)
        {
            return _activeAreaIndex;
        }

        if (_areaCount == 1 && _areas[0].EntryCount > 0)
        {
            return 0;
        }

        return -1;
    }

    private int ResolveAreaWithSelection()
    {
        if ((uint)_activeAreaIndex < (uint)_areaCount &&
            _areas[_activeAreaIndex].HasSelection &&
            HasNonEmptySelection(in _areas[_activeAreaIndex]))
        {
            return _activeAreaIndex;
        }

        for (int i = 0; i < _areaCount; i++)
        {
            if (_areas[i].HasSelection && HasNonEmptySelection(in _areas[i]))
            {
                return i;
            }
        }

        return -1;
    }

    private static bool HasNonEmptySelection(in AreaScope area) =>
        area.HasSelection &&
        area.AnchorEntryIndex >= 0 &&
        area.FocusEntryIndex >= 0 &&
        (area.AnchorEntryIndex != area.FocusEntryIndex || area.AnchorByteOffset != area.FocusByteOffset);

    private static bool TryGetNormalizedRange(
        in AreaScope area,
        out int startEntry,
        out int startByte,
        out int endEntry,
        out int endByte)
    {
        if (!HasNonEmptySelection(in area))
        {
            startEntry = 0;
            startByte = 0;
            endEntry = 0;
            endByte = 0;
            return false;
        }

        if (area.AnchorEntryIndex < area.FocusEntryIndex ||
            (area.AnchorEntryIndex == area.FocusEntryIndex && area.AnchorByteOffset <= area.FocusByteOffset))
        {
            startEntry = area.AnchorEntryIndex;
            startByte = area.AnchorByteOffset;
            endEntry = area.FocusEntryIndex;
            endByte = area.FocusByteOffset;
        }
        else
        {
            startEntry = area.FocusEntryIndex;
            startByte = area.FocusByteOffset;
            endEntry = area.AnchorEntryIndex;
            endByte = area.AnchorByteOffset;
        }

        return true;
    }

    private static void ClearAreaSelection(ref AreaScope area)
    {
        area.HasSelection = false;
        area.AnchorEntryIndex = -1;
        area.FocusEntryIndex = -1;
        area.AnchorByteOffset = 0;
        area.FocusByteOffset = 0;
    }
}
