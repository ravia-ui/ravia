namespace Ravia;

public sealed partial class AccessibilityMetadataTable
{
    private const int InitialV2Capacity = 16;

    internal struct SemanticV2Slot
    {
        public bool Active;
        public bool IsExplicitKey;
        public ComponentId OwnerId;
        public uint StableKey;
        public uint NodeIndex;
        public AccessibilityStates States;
        public byte HeadingLevel;
        public bool HasTableInfo;
        public AccessibilityTableCellInfo TableInfo;
        public uint VisitedFrame;
    }

    internal struct FocusScopeSlot
    {
        public bool Active;
        public bool IsExplicitKey;
        public ComponentId OwnerId;
        public uint StableKey;
        public uint NodeIndex;
        public FocusScopeMode Mode;
        public uint VisitedFrame;
    }

    internal struct PredictiveBackEntry
    {
        public ComponentId OwnerId;
        public IPredictiveBackHandler Handler;
        public int RegistrationId;
    }

    private SemanticV2Slot[] _v2Slots = Array.Empty<SemanticV2Slot>();
    private int _v2Count;
    private FocusScopeSlot[] _scopeSlots = Array.Empty<FocusScopeSlot>();
    private int _scopeCount;
    private PredictiveBackEntry[] _predictiveBack = Array.Empty<PredictiveBackEntry>();
    private int _predictiveBackCount;
    private int _nextPredictiveBackId;

    internal int FocusScopeCount => _scopeCount;
    internal int PredictiveBackCount => _predictiveBackCount;

    /// <summary>
    /// Records accessibility v2 states and optional heading level for <paramref name="nodeIndex"/> (0 B steady-state GC).
    /// </summary>
    internal void SetStateAndHeadingLevel(
        ComponentId ownerId,
        uint stableKey,
        uint nodeIndex,
        AccessibilityStates states,
        byte headingLevel,
        uint currentFrame)
    {
        if (nodeIndex == ElementNode.NoneIndex)
        {
            return;
        }

        ResolveKey(ownerId, stableKey, nodeIndex, out bool isExplicitKey, out uint effectiveKey);
        if (states == AccessibilityStates.None && headingLevel == 0)
        {
            if (_v2Count == 0)
            {
                return;
            }

            int existing = FindV2Existing(ownerId, isExplicitKey, effectiveKey);
            if (existing >= 0)
            {
                _v2Slots[existing].States = AccessibilityStates.None;
                _v2Slots[existing].HeadingLevel = 0;
                _v2Slots[existing].NodeIndex = nodeIndex;
                _v2Slots[existing].VisitedFrame = currentFrame;
            }

            return;
        }

        int idx = FindOrAllocateV2(ownerId, isExplicitKey, effectiveKey);
        ref SemanticV2Slot slot = ref _v2Slots[idx];
        slot.NodeIndex = nodeIndex;
        slot.States = states;
        slot.HeadingLevel = headingLevel <= 6 ? headingLevel : (byte)6;
        slot.VisitedFrame = currentFrame;
    }

    /// <summary>
    /// Records table/cell coordinate metadata for <paramref name="nodeIndex"/> (0 B steady-state GC).
    /// </summary>
    internal void SetTableInfo(
        ComponentId ownerId,
        uint stableKey,
        uint nodeIndex,
        in AccessibilityTableCellInfo tableInfo,
        uint currentFrame)
    {
        if (nodeIndex == ElementNode.NoneIndex)
        {
            return;
        }

        ResolveKey(ownerId, stableKey, nodeIndex, out bool isExplicitKey, out uint effectiveKey);
        int idx = FindOrAllocateV2(ownerId, isExplicitKey, effectiveKey);
        ref SemanticV2Slot slot = ref _v2Slots[idx];
        slot.NodeIndex = nodeIndex;
        slot.HasTableInfo = true;
        slot.TableInfo = tableInfo;
        slot.VisitedFrame = currentFrame;
    }

    /// <summary>
    /// Records a <see cref="FocusScope"/> container on <paramref name="nodeIndex"/> (0 B steady-state GC).
    /// </summary>
    internal void SetFocusScope(
        ComponentId ownerId,
        uint stableKey,
        uint nodeIndex,
        FocusScopeMode mode,
        uint currentFrame)
    {
        if (nodeIndex == ElementNode.NoneIndex || mode == FocusScopeMode.None)
        {
            return;
        }

        ResolveKey(ownerId, stableKey, nodeIndex, out bool isExplicitKey, out uint effectiveKey);
        int idx = FindOrAllocateScope(ownerId, isExplicitKey, effectiveKey);
        ref FocusScopeSlot slot = ref _scopeSlots[idx];
        slot.NodeIndex = nodeIndex;
        slot.Mode = mode;
        slot.VisitedFrame = currentFrame;
    }

    /// <summary>Returns <c>true</c> when <paramref name="nodeIndex"/> carries <see cref="AccessibilityStates.Disabled"/> (0 B GC).</summary>
    public bool IsNodeDisabled(uint nodeIndex)
    {
        if (_v2Count == 0 || nodeIndex == ElementNode.NoneIndex)
        {
            return false;
        }

        for (int i = 0; i < _v2Slots.Length; i++)
        {
            ref readonly SemanticV2Slot slot = ref _v2Slots[i];
            if (slot.Active && slot.NodeIndex == nodeIndex)
            {
                return (slot.States & AccessibilityStates.Disabled) != 0;
            }
        }

        return false;
    }

    /// <summary>Looks up v2 accessibility states, heading level, and table metadata for <paramref name="nodeIndex"/> (0 B GC).</summary>
    internal bool TryGetV2MetadataForNode(
        uint nodeIndex,
        out AccessibilityStates states,
        out byte headingLevel,
        out bool hasTableInfo,
        out AccessibilityTableCellInfo tableInfo)
    {
        if (_v2Count == 0 || nodeIndex == ElementNode.NoneIndex)
        {
            states = AccessibilityStates.None;
            headingLevel = 0;
            hasTableInfo = false;
            tableInfo = default;
            return false;
        }

        for (int i = 0; i < _v2Slots.Length; i++)
        {
            ref readonly SemanticV2Slot slot = ref _v2Slots[i];
            if (slot.Active && slot.NodeIndex == nodeIndex)
            {
                states = slot.States;
                headingLevel = slot.HeadingLevel;
                hasTableInfo = slot.HasTableInfo;
                tableInfo = slot.TableInfo;
                return states != AccessibilityStates.None || headingLevel != 0 || hasTableInfo;
            }
        }

        states = AccessibilityStates.None;
        headingLevel = 0;
        hasTableInfo = false;
        tableInfo = default;
        return false;
    }

    /// <summary>Looks up the <see cref="FocusScopeMode"/> attached to <paramref name="nodeIndex"/> (0 B GC).</summary>
    internal bool TryGetFocusScopeForNode(uint nodeIndex, out FocusScopeMode mode)
    {
        if (_scopeCount == 0 || nodeIndex == ElementNode.NoneIndex)
        {
            mode = FocusScopeMode.None;
            return false;
        }

        for (int i = 0; i < _scopeSlots.Length; i++)
        {
            ref readonly FocusScopeSlot slot = ref _scopeSlots[i];
            if (slot.Active && slot.NodeIndex == nodeIndex)
            {
                mode = slot.Mode;
                return true;
            }
        }

        mode = FocusScopeMode.None;
        return false;
    }

    /// <summary>
    /// Registers an <see cref="IPredictiveBackHandler"/> in LIFO stack order owned by <paramref name="ownerId"/>.
    /// Registrations persist across clean/memoized frames (never pruned by <see cref="PruneUnvisited"/>) and are
    /// removed strictly on explicit dispose, <see cref="ReleaseForComponent"/>, or <see cref="Clear"/>.
    /// </summary>
    internal int RegisterPredictiveBack(ComponentId ownerId, IPredictiveBackHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        if (_predictiveBackCount == _predictiveBack.Length)
        {
            int nextCap = _predictiveBack.Length == 0 ? 4 : _predictiveBack.Length * 2;
            Array.Resize(ref _predictiveBack, nextCap);
        }

        int regId = ++_nextPredictiveBackId;
        _predictiveBack[_predictiveBackCount++] = new PredictiveBackEntry
        {
            OwnerId = ownerId,
            Handler = handler,
            RegistrationId = regId,
        };
        return regId;
    }

    internal void UnregisterPredictiveBack(int registrationId)
    {
        if (registrationId <= 0 || _predictiveBackCount == 0)
        {
            return;
        }

        for (int i = _predictiveBackCount - 1; i >= 0; i--)
        {
            if (_predictiveBack[i].RegistrationId == registrationId)
            {
                RemovePredictiveBackAt(i);
                return;
            }
        }
    }

    internal bool HasActivePredictiveBackHandler()
    {
        for (int i = _predictiveBackCount - 1; i >= 0; i--)
        {
            if (_predictiveBack[i].Handler.CanHandlePredictiveBack)
            {
                return true;
            }
        }

        return false;
    }

    internal bool TryGetTopPredictiveBackHandler(out ComponentId ownerId, out IPredictiveBackHandler? handler)
    {
        for (int i = _predictiveBackCount - 1; i >= 0; i--)
        {
            IPredictiveBackHandler candidate = _predictiveBack[i].Handler;
            if (candidate.CanHandlePredictiveBack)
            {
                ownerId = _predictiveBack[i].OwnerId;
                handler = candidate;
                return true;
            }
        }

        ownerId = ComponentId.None;
        handler = null;
        return false;
    }

    private void RemovePredictiveBackAt(int index)
    {
        int last = --_predictiveBackCount;
        for (int j = index; j < last; j++)
        {
            _predictiveBack[j] = _predictiveBack[j + 1];
        }

        _predictiveBack[last] = default;
    }

    partial void RebaseM8c1ForComponent(ComponentId ownerId, long nodeDelta, uint currentFrame)
    {
        if (_v2Count > 0)
        {
            for (int i = 0; i < _v2Slots.Length; i++)
            {
                ref SemanticV2Slot slot = ref _v2Slots[i];
                if (!slot.Active || slot.OwnerId != ownerId)
                {
                    continue;
                }

                slot.VisitedFrame = currentFrame;
                if (slot.NodeIndex != ElementNode.NoneIndex)
                {
                    long next = slot.NodeIndex + nodeDelta;
                    slot.NodeIndex = next >= 0 && next < FrameArena.MaxNodes ? (uint)next : ElementNode.NoneIndex;
                }
            }
        }

        if (_scopeCount > 0)
        {
            for (int i = 0; i < _scopeSlots.Length; i++)
            {
                ref FocusScopeSlot slot = ref _scopeSlots[i];
                if (!slot.Active || slot.OwnerId != ownerId)
                {
                    continue;
                }

                slot.VisitedFrame = currentFrame;
                if (slot.NodeIndex != ElementNode.NoneIndex)
                {
                    long next = slot.NodeIndex + nodeDelta;
                    slot.NodeIndex = next >= 0 && next < FrameArena.MaxNodes ? (uint)next : ElementNode.NoneIndex;
                }
            }
        }
    }

    partial void PruneM8c1Unvisited(uint currentFrame)
    {
        if (currentFrame == 0)
        {
            return;
        }

        if (_v2Count > 0)
        {
            for (int i = 0; i < _v2Slots.Length; i++)
            {
                if (_v2Slots[i].Active && _v2Slots[i].VisitedFrame != currentFrame)
                {
                    _v2Slots[i] = default;
                    _v2Count--;
                }
            }
        }

        if (_scopeCount > 0)
        {
            for (int i = 0; i < _scopeSlots.Length; i++)
            {
                if (_scopeSlots[i].Active && _scopeSlots[i].VisitedFrame != currentFrame)
                {
                    _scopeSlots[i] = default;
                    _scopeCount--;
                }
            }
        }

        // NOTE: _predictiveBack is intentionally NEVER pruned here so memoized/clean components
        // retain their IPredictiveBackHandler across unchanged frames; cleanup happens on
        // ReleaseM8c1ForComponent(ownerId), explicit Dispose(), and ClearM8c1().
    }

    partial void ReleaseM8c1ForComponent(ComponentId ownerId)
    {
        if (_v2Count > 0)
        {
            for (int i = 0; i < _v2Slots.Length; i++)
            {
                if (_v2Slots[i].Active && _v2Slots[i].OwnerId == ownerId)
                {
                    _v2Slots[i] = default;
                    _v2Count--;
                }
            }
        }

        if (_scopeCount > 0)
        {
            for (int i = 0; i < _scopeSlots.Length; i++)
            {
                if (_scopeSlots[i].Active && _scopeSlots[i].OwnerId == ownerId)
                {
                    _scopeSlots[i] = default;
                    _scopeCount--;
                }
            }
        }

        if (_predictiveBackCount > 0)
        {
            for (int i = _predictiveBackCount - 1; i >= 0; i--)
            {
                if (_predictiveBack[i].OwnerId == ownerId)
                {
                    RemovePredictiveBackAt(i);
                }
            }
        }
    }

    partial void RollbackM8c1NodesFrom(uint minNodeIndex, uint currentFrame)
    {
        if (currentFrame == 0)
        {
            return;
        }

        if (_v2Count > 0)
        {
            for (int i = 0; i < _v2Slots.Length; i++)
            {
                if (_v2Slots[i].Active &&
                    _v2Slots[i].VisitedFrame == currentFrame &&
                    _v2Slots[i].NodeIndex != ElementNode.NoneIndex &&
                    _v2Slots[i].NodeIndex >= minNodeIndex)
                {
                    _v2Slots[i] = default;
                    _v2Count--;
                }
            }
        }

        if (_scopeCount > 0)
        {
            for (int i = 0; i < _scopeSlots.Length; i++)
            {
                if (_scopeSlots[i].Active &&
                    _scopeSlots[i].VisitedFrame == currentFrame &&
                    _scopeSlots[i].NodeIndex != ElementNode.NoneIndex &&
                    _scopeSlots[i].NodeIndex >= minNodeIndex)
                {
                    _scopeSlots[i] = default;
                    _scopeCount--;
                }
            }
        }
    }

    partial void ClearM8c1()
    {
        Array.Clear(_v2Slots);
        _v2Count = 0;
        Array.Clear(_scopeSlots);
        _scopeCount = 0;
        Array.Clear(_predictiveBack);
        _predictiveBackCount = 0;
    }

    private int FindV2Existing(ComponentId ownerId, bool isExplicitKey, uint stableKey)
    {
        for (int i = 0; i < _v2Slots.Length; i++)
        {
            if (_v2Slots[i].Active &&
                _v2Slots[i].IsExplicitKey == isExplicitKey &&
                _v2Slots[i].OwnerId == ownerId &&
                _v2Slots[i].StableKey == stableKey)
            {
                return i;
            }
        }

        return -1;
    }

    private int FindOrAllocateV2(ComponentId ownerId, bool isExplicitKey, uint stableKey)
    {
        int freeIdx = -1;
        for (int i = 0; i < _v2Slots.Length; i++)
        {
            if (_v2Slots[i].Active)
            {
                if (_v2Slots[i].IsExplicitKey == isExplicitKey &&
                    _v2Slots[i].OwnerId == ownerId &&
                    _v2Slots[i].StableKey == stableKey)
                {
                    return i;
                }
            }
            else if (freeIdx < 0)
            {
                freeIdx = i;
            }
        }

        if (freeIdx < 0)
        {
            freeIdx = _v2Slots.Length;
            int nextCap = _v2Slots.Length == 0 ? InitialV2Capacity : _v2Slots.Length * 2;
            Array.Resize(ref _v2Slots, nextCap);
        }

        _v2Slots[freeIdx] = new SemanticV2Slot
        {
            Active = true,
            IsExplicitKey = isExplicitKey,
            OwnerId = ownerId,
            StableKey = stableKey,
            NodeIndex = ElementNode.NoneIndex,
        };
        _v2Count++;
        return freeIdx;
    }

    private int FindOrAllocateScope(ComponentId ownerId, bool isExplicitKey, uint stableKey)
    {
        int freeIdx = -1;
        for (int i = 0; i < _scopeSlots.Length; i++)
        {
            if (_scopeSlots[i].Active)
            {
                if (_scopeSlots[i].IsExplicitKey == isExplicitKey &&
                    _scopeSlots[i].OwnerId == ownerId &&
                    _scopeSlots[i].StableKey == stableKey)
                {
                    return i;
                }
            }
            else if (freeIdx < 0)
            {
                freeIdx = i;
            }
        }

        if (freeIdx < 0)
        {
            freeIdx = _scopeSlots.Length;
            int nextCap = _scopeSlots.Length == 0 ? InitialV2Capacity : _scopeSlots.Length * 2;
            Array.Resize(ref _scopeSlots, nextCap);
        }

        _scopeSlots[freeIdx] = new FocusScopeSlot
        {
            Active = true,
            IsExplicitKey = isExplicitKey,
            OwnerId = ownerId,
            StableKey = stableKey,
            NodeIndex = ElementNode.NoneIndex,
        };
        _scopeCount++;
        return freeIdx;
    }
}
