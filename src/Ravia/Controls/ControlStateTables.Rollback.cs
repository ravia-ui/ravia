namespace Ravia;

public sealed partial class ScrollStateTable
{
    internal void RollbackNodesFrom(uint minNodeIndex, uint currentFrame)
    {
        if (currentFrame == 0)
        {
            return;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            ref ScrollSlot slot = ref _slots[i];
            if (!slot.InUse || slot.VisitedFrame != currentFrame)
            {
                continue;
            }

            if (slot.ViewportNodeIndex == ElementNode.NoneIndex ||
                slot.ViewportNodeIndex >= minNodeIndex ||
                (slot.ContentNodeIndex != ElementNode.NoneIndex && slot.ContentNodeIndex >= minNodeIndex))
            {
                if (_draggingSlotIndex == i)
                {
                    _draggingSlotIndex = -1;
                }

                DetachController(ref slot);
                SetAnimating(ref slot, false);
                SetScrollbarAnimating(ref slot, false);
                slot = default;
            }
        }
    }
}

public sealed partial class TextInputStateTable
{
    internal void RollbackNodesFrom(uint minNodeIndex, uint currentFrame)
    {
        if (currentFrame == 0)
        {
            return;
        }

        bool hadMarked = false;
        for (int i = 0; i < _slots.Length; i++)
        {
            TextInputSlot? slot = _slots[i];
            if (slot is null || !slot.InUse || slot.VisitedFrame != currentFrame)
            {
                continue;
            }

            if (slot.ContainerNodeIndex == ElementNode.NoneIndex || slot.ContainerNodeIndex >= minNodeIndex)
            {
                if (slot.Buffer.HasMarkedText)
                {
                    hadMarked = true;
                }

                slot.InUse = false;
                _slots[i] = null;
            }
        }

        if (hadMarked)
        {
            _onExternalImeReset?.Invoke();
        }
    }
}

public sealed partial class SelectionAreaStateTable
{
    internal void RollbackNodesFrom(uint minNodeIndex, uint currentFrame)
    {
        if (currentFrame == 0)
        {
            return;
        }

        int oldAreaCount = _areaCount;
        if (oldAreaCount > 0)
        {
            Span<int> areaRemap = oldAreaCount <= 64 ? stackalloc int[oldAreaCount] : new int[oldAreaCount];
            int writeArea = 0;
            int remappedActive = -1;
            for (int i = 0; i < oldAreaCount; i++)
            {
                bool shouldRollback = _areas[i].VisitedFrame == currentFrame &&
                    (_areas[i].RootNodeIndex == ElementNode.NoneIndex || _areas[i].RootNodeIndex >= minNodeIndex);
                if (!shouldRollback)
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
        }

        int writeOpt = 0;
        for (int i = 0; i < _optOutCount; i++)
        {
            bool shouldRollbackOpt = _optOuts[i].VisitedFrame == currentFrame &&
                (_optOuts[i].NodeIndex == ElementNode.NoneIndex || _optOuts[i].NodeIndex >= minNodeIndex);
            if (!shouldRollbackOpt)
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
}
