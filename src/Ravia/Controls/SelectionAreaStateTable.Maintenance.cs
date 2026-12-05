namespace Ravia;

public sealed partial class SelectionAreaStateTable
{
    /// <summary>
    /// Returns <c>true</c> when <paramref name="targetNodeIndex"/> lies inside <paramref name="areaIndex"/>'s
    /// active DOM subtree without crossing an opted-out subtree, nested <c>&lt;SelectionArea&gt;</c>, or
    /// <c>&lt;OverlayPortal&gt;</c> (0 B GC).
    /// </summary>
    internal bool IsNodeInAreaSubtree(FrameArena arena, int areaIndex, uint targetNodeIndex)
    {
        if ((uint)areaIndex >= (uint)_areaCount || _walkEpoch == 0)
        {
            return false;
        }

        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        uint rootNodeIndex = _areas[areaIndex].RootNodeIndex;
        if (rootNodeIndex >= (uint)nodes.Length || targetNodeIndex >= (uint)nodes.Length)
        {
            return false;
        }

        if (_optOutStamp[rootNodeIndex] == _walkEpoch)
        {
            return false;
        }

        int sp = 0;
        _dfsStack[sp++] = rootNodeIndex;
        uint epoch = _walkEpoch;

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
            if (nodeIdx != rootNodeIndex && (node.Style.Flags & StyleFlags.OverlayPortal) != 0)
            {
                continue;
            }

            if (nodeIdx == targetNodeIndex)
            {
                return true;
            }

            uint child = node.FirstChildIndex;
            while (child != ElementNode.NoneIndex && child < (uint)nodes.Length && sp < _dfsStack.Length)
            {
                _dfsStack[sp++] = child;
                child = nodes[(int)child].NextSiblingIndex;
            }
        }

        return false;
    }

    internal void PruneUnvisited(uint currentFrame)
    {
        int oldAreaCount = _areaCount;
        Span<int> areaRemap = oldAreaCount <= 64 ? stackalloc int[oldAreaCount] : new int[oldAreaCount];
        int writeArea = 0;
        int remappedActive = -1;
        for (int i = 0; i < oldAreaCount; i++)
        {
            if (_areas[i].VisitedFrame == currentFrame)
            {
                areaRemap[i] = writeArea;
                if (i == _activeAreaIndex)
                {
                    remappedActive = writeArea;
                }

                if (writeArea != i)
                {
                    _areas[writeArea] = _areas[i];
                }

                writeArea++;
            }
            else
            {
                areaRemap[i] = -1;
            }
        }

        _areaCount = writeArea;
        _activeAreaIndex = remappedActive;
        if (writeArea != oldAreaCount)
        {
            CompactEntriesAfterAreaRemoval(oldAreaCount, areaRemap);
        }

        int writeOpt = 0;
        for (int i = 0; i < _optOutCount; i++)
        {
            if (_optOuts[i].VisitedFrame == currentFrame)
            {
                if (writeOpt != i)
                {
                    _optOuts[writeOpt] = _optOuts[i];
                }

                writeOpt++;
            }
        }

        _optOutCount = writeOpt;
    }

    internal void ReleaseForComponent(ComponentId ownerId)
    {
        uint id = ownerId.Value;
        int oldAreaCount = _areaCount;
        Span<int> areaRemap = oldAreaCount <= 64 ? stackalloc int[oldAreaCount] : new int[oldAreaCount];
        int writeArea = 0;
        int remappedActive = -1;
        for (int i = 0; i < oldAreaCount; i++)
        {
            if (_areas[i].ComponentId != id)
            {
                areaRemap[i] = writeArea;
                if (i == _activeAreaIndex)
                {
                    remappedActive = writeArea;
                }

                if (writeArea != i)
                {
                    _areas[writeArea] = _areas[i];
                }

                writeArea++;
            }
            else
            {
                areaRemap[i] = -1;
            }
        }

        _areaCount = writeArea;
        _activeAreaIndex = remappedActive;
        if (writeArea != oldAreaCount)
        {
            CompactEntriesAfterAreaRemoval(oldAreaCount, areaRemap);
        }

        int writeOpt = 0;
        for (int i = 0; i < _optOutCount; i++)
        {
            if (_optOuts[i].ComponentId != id)
            {
                if (writeOpt != i)
                {
                    _optOuts[writeOpt] = _optOuts[i];
                }

                writeOpt++;
            }
        }

        _optOutCount = writeOpt;
    }

    private void CompactEntriesAfterAreaRemoval(int oldAreaCount, ReadOnlySpan<int> areaRemap)
    {
        for (int a = 0; a < _areaCount; a++)
        {
            _areas[a].FirstEntryIndex = 0;
            _areas[a].EntryCount = 0;
        }

        int writeEntry = 0;
        for (int i = 0; i < _entryCount; i++)
        {
            SelectableTextEntry entry = _entries[i];
            int newArea = (uint)entry.AreaIndex < (uint)oldAreaCount ? areaRemap[entry.AreaIndex] : -1;
            if (newArea < 0)
            {
                continue;
            }

            ref AreaScope area = ref _areas[newArea];
            if (area.EntryCount == 0)
            {
                area.FirstEntryIndex = writeEntry;
            }

            area.EntryCount++;
            if (area.HasSelection)
            {
                // writeEntry <= i always holds, so updated indices cannot alias any later iteration i.
                if (area.AnchorEntryIndex == i)
                {
                    area.AnchorEntryIndex = writeEntry;
                }

                if (area.FocusEntryIndex == i)
                {
                    area.FocusEntryIndex = writeEntry;
                }
            }

            _entries[writeEntry++] = new SelectableTextEntry(
                newArea,
                entry.NodeIndex,
                entry.ComponentId,
                entry.StableKey,
                entry.Ordinal,
                entry.TextUtf8Offset,
                entry.TextUtf8Length,
                entry.Kind);
        }

        _entryCount = writeEntry;
        for (int a = 0; a < _areaCount; a++)
        {
            ref AreaScope area = ref _areas[a];
            if (area.HasSelection &&
                (area.EntryCount == 0 ||
                 (uint)area.AnchorEntryIndex >= (uint)_entryCount ||
                 (uint)area.FocusEntryIndex >= (uint)_entryCount ||
                 _entries[area.AnchorEntryIndex].AreaIndex != a ||
                 _entries[area.FocusEntryIndex].AreaIndex != a))
            {
                ClearAreaSelection(ref area);
            }
        }
    }
}
