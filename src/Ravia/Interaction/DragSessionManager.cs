namespace Ravia;

internal static class DragChannelKeyCounter
{
    private static int _nextId;
    public static int Allocate() => Interlocked.Increment(ref _nextId);
}

/// <summary>Monotonic per-payload-type channel identifier avoiding boxing and reflection under NativeAOT.</summary>
public static class DragChannelKey<TPayload>
{
    /// <summary>Process-unique positive identifier for <typeparamref name="TPayload"/>.</summary>
    public static readonly int Id = DragChannelKeyCounter.Allocate();
}

/// <summary>
/// Per-host, zero-GC, zero-boxing in-app drag-and-drop coordinator storing typed payloads unboxed
/// in reusable per-type channels isolated per <see cref="ComponentHost"/>.
/// </summary>
public sealed class DragSessionManager
{
    private interface IDragPayloadChannel
    {
        int ChannelId { get; }
        void ClearActive();
        void ClearStaged(uint componentId, uint stableKey);
        void TouchForComponent(uint componentId, uint currentFrame);
        void PruneUnvisited(uint currentFrame);
        void ReleaseForComponent(uint componentId);
        void ClearAll();
        bool ActivateStaged(uint componentId, uint stableKey);
    }

    private sealed class DragPayloadChannel<TPayload> : IDragPayloadChannel
    {
        private struct StagedSlot
        {
            public bool InUse;
            public uint ComponentId;
            public uint StableKey;
            public uint LastVisitedFrame;
            public TPayload Value;
        }

        private StagedSlot[] _staged = new StagedSlot[8];
        private int _stagedCount;
        private bool _hasActive;
        private TPayload _activeValue = default!;

        public int ChannelId => DragChannelKey<TPayload>.Id;

        public void Stage(uint componentId, uint stableKey, in TPayload payload, uint currentFrame)
        {
            int freeIdx = -1;
            for (int i = 0; i < _staged.Length; i++)
            {
                ref StagedSlot s = ref _staged[i];
                if (s.InUse)
                {
                    if (s.ComponentId == componentId && s.StableKey == stableKey)
                    {
                        s.Value = payload;
                        s.LastVisitedFrame = currentFrame;
                        return;
                    }
                }
                else if (freeIdx < 0)
                {
                    freeIdx = i;
                }
            }

            if (freeIdx < 0)
            {
                freeIdx = _staged.Length;
                Array.Resize(ref _staged, _staged.Length * 2);
            }

            _staged[freeIdx] = new StagedSlot
            {
                InUse = true,
                ComponentId = componentId,
                StableKey = stableKey,
                LastVisitedFrame = currentFrame,
                Value = payload,
            };
            _stagedCount++;
        }

        public bool ActivateStaged(uint componentId, uint stableKey)
        {
            for (int i = 0; i < _staged.Length; i++)
            {
                ref readonly StagedSlot s = ref _staged[i];
                if (s.InUse && s.ComponentId == componentId && s.StableKey == stableKey)
                {
                    _activeValue = s.Value;
                    _hasActive = true;
                    return true;
                }
            }

            _activeValue = default!;
            _hasActive = false;
            return false;
        }

        public bool TryGetActive(out TPayload payload)
        {
            if (_hasActive)
            {
                payload = _activeValue;
                return true;
            }

            payload = default!;
            return false;
        }

        public void ClearActive()
        {
            _hasActive = false;
            _activeValue = default!;
        }

        public void ClearStaged(uint componentId, uint stableKey)
        {
            for (int i = 0; i < _staged.Length; i++)
            {
                ref StagedSlot s = ref _staged[i];
                if (s.InUse && s.ComponentId == componentId && s.StableKey == stableKey)
                {
                    s = default;
                    _stagedCount--;
                    return;
                }
            }
        }

        public void TouchForComponent(uint componentId, uint currentFrame)
        {
            if (_stagedCount == 0)
            {
                return;
            }

            for (int i = 0; i < _staged.Length; i++)
            {
                ref StagedSlot s = ref _staged[i];
                if (s.InUse && s.ComponentId == componentId)
                {
                    s.LastVisitedFrame = currentFrame;
                }
            }
        }

        public void PruneUnvisited(uint currentFrame)
        {
            if (_stagedCount == 0)
            {
                return;
            }

            for (int i = 0; i < _staged.Length; i++)
            {
                ref StagedSlot s = ref _staged[i];
                if (s.InUse && s.LastVisitedFrame != currentFrame)
                {
                    s = default;
                    _stagedCount--;
                }
            }
        }

        public void ReleaseForComponent(uint componentId)
        {
            if (_stagedCount == 0)
            {
                return;
            }

            for (int i = 0; i < _staged.Length; i++)
            {
                ref StagedSlot s = ref _staged[i];
                if (s.InUse && s.ComponentId == componentId)
                {
                    s = default;
                    _stagedCount--;
                }
            }
        }

        public void ClearAll()
        {
            Array.Clear(_staged);
            _stagedCount = 0;
            _hasActive = false;
            _activeValue = default!;
        }
    }

    private IDragPayloadChannel?[] _channels = new IDragPayloadChannel?[4];
    private int _channelCount;

    private bool _isDragging;
    private int _activeChannelId;
    private uint _sourceComponentId;
    private uint _sourceStableKey;
    private ushort _sourceEventSlotId;
    private float _grabOffsetX;
    private float _grabOffsetY;
    private float _sourceWidth;
    private float _sourceHeight;
    private float _pointerX;
    private float _pointerY;
    private uint _hoveredTargetComponentId;
    private uint _hoveredTargetStableKey;
    private ushort _hoveredTargetEventSlotId;
    private bool _hoveredTargetAccepted;
    private bool _canAcceptQueryResult;
    private DropEventArgs _currentDropArgs;

    /// <summary>True while an in-app <c>&lt;Draggable&gt;</c> drag session is active.</summary>
    public bool IsDragging => _isDragging;

    /// <summary>Active payload channel ID (<c>0</c> when idle).</summary>
    public int ActiveChannelId => _isDragging ? _activeChannelId : 0;

    /// <summary>Owning component ID of the active drag source (<c>0</c> when idle).</summary>
    public uint SourceComponentId => _sourceComponentId;

    /// <summary>Stable key of the active drag source (<c>0</c> when idle).</summary>
    public uint SourceStableKey => _sourceStableKey;

    /// <summary>Logical viewport X coordinate of the lifted drag feedback top-left.</summary>
    public float FeedbackX => _pointerX - _grabOffsetX;

    /// <summary>Logical viewport Y coordinate of the lifted drag feedback top-left.</summary>
    public float FeedbackY => _pointerY - _grabOffsetY;

    /// <summary>Logical width of the dragged <c>&lt;Draggable&gt;</c> source box when drag began (<c>0</c> when idle).</summary>
    public float SourceWidth => _isDragging ? _sourceWidth : 0f;

    /// <summary>Logical height of the dragged <c>&lt;Draggable&gt;</c> source box when drag began (<c>0</c> when idle).</summary>
    public float SourceHeight => _isDragging ? _sourceHeight : 0f;

    /// <summary>True when hovering a <c>&lt;DropTarget&gt;</c> that rejected the active drag payload.</summary>
    public bool IsHoveredTargetRejected =>
        _isDragging && _hoveredTargetComponentId != 0 && !_hoveredTargetAccepted;

    /// <summary>Current <see cref="DropEventArgs"/> populated during <c>DragEnter</c>/<c>DragOver</c>/<c>Drop</c> dispatch.</summary>
    public DropEventArgs CurrentDropArgs => _currentDropArgs;

    /// <summary>Returns <c>true</c> when (<paramref name="componentId"/>, <paramref name="stableKey"/>) is the active drag source.</summary>
    public bool IsActiveDragSource(uint componentId, uint stableKey) =>
        _isDragging && _sourceComponentId == componentId && _sourceStableKey == stableKey;

    /// <summary>Stages an unboxed payload <typeparamref name="TPayload"/> for a rendered <c>&lt;Draggable&gt;</c> (0 B GC in steady state).</summary>
    public int StagePayload<TPayload>(uint componentId, uint stableKey, in TPayload payload, uint currentFrame)
    {
        DragPayloadChannel<TPayload> ch = GetOrCreateChannel<TPayload>();
        ch.Stage(componentId, stableKey, in payload, currentFrame);
        return ch.ChannelId;
    }

    /// <summary>Reads the active drag's unboxed <typeparamref name="TPayload"/> (returns <c>false</c> when idle or mismatched type).</summary>
    public bool TryGetActivePayload<TPayload>(out TPayload payload)
    {
        if (_isDragging && _activeChannelId == DragChannelKey<TPayload>.Id)
        {
            for (int i = 0; i < _channelCount; i++)
            {
                if (_channels[i] is DragPayloadChannel<TPayload> ch)
                {
                    return ch.TryGetActive(out payload);
                }
            }
        }

        payload = default!;
        return false;
    }

    /// <summary>Records the boolean result of a lowered <see cref="UiEventKind.DragCanAccept"/> query.</summary>
    public void SetCanAcceptResult(bool accepted) => _canAcceptQueryResult = accepted;

    /// <summary>Starts a drag session from a registered <c>&lt;Draggable&gt;</c> entry.</summary>
    internal bool BeginDrag(
        FrameArena arena,
        ComponentHost host,
        in GestureTargetTable.Entry source,
        float startX,
        float startY,
        float pointerX,
        float pointerY,
        KeyModifiers modifiers)
    {
        IDragPayloadChannel? channel = FindChannel(source.PayloadChannelId);
        if (channel is null || !channel.ActivateStaged(source.ComponentId, source.StableKey))
        {
            return false;
        }

        float srcW = 0f;
        float srcH = 0f;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        if (source.NodeIndex < (uint)boxes.Length)
        {
            LayoutBox srcBox = boxes[(int)source.NodeIndex];
            if (float.IsFinite(srcBox.Width) && srcBox.Width > 0f)
            {
                srcW = srcBox.Width;
            }

            if (float.IsFinite(srcBox.Height) && srcBox.Height > 0f)
            {
                srcH = srcBox.Height;
            }
        }

        float grabX = 0f;
        float grabY = 0f;
        if (HitTester.TryGlobalToLocal(arena, source.NodeIndex, startX, startY, out float lx, out float ly))
        {
            grabX = srcW > 0f ? Math.Clamp(lx, 0f, srcW) : lx;
            grabY = srcH > 0f ? Math.Clamp(ly, 0f, srcH) : ly;
        }

        _isDragging = true;
        _activeChannelId = source.PayloadChannelId;
        _sourceComponentId = source.ComponentId;
        _sourceStableKey = source.StableKey;
        _sourceEventSlotId = source.EventSlotId;
        _grabOffsetX = grabX;
        _grabOffsetY = grabY;
        _sourceWidth = srcW;
        _sourceHeight = srcH;
        _pointerX = pointerX;
        _pointerY = pointerY;
        _hoveredTargetComponentId = 0;
        _hoveredTargetStableKey = 0;
        _hoveredTargetEventSlotId = 0;
        _hoveredTargetAccepted = false;

        host.MarkComponentDirty(new ComponentId(_sourceComponentId));
        if (_sourceEventSlotId != ElementNode.NoEventSlot)
        {
            _ = host.DispatchEvent(
                new ComponentId(_sourceComponentId),
                _sourceEventSlotId,
                new UiEvent(
                    UiEventKind.DragStart,
                    pointerX: pointerX,
                    pointerY: pointerY,
                    modifiers: (byte)modifiers,
                    nodeIndex: source.NodeIndex,
                    stableKey: source.StableKey));
        }

        UpdateDrag(arena, host, pointerX, pointerY, modifiers);
        return true;
    }

    /// <summary>Updates pointer coordinates and dispatches <c>DragEnter</c>/<c>DragOver</c>/<c>DragLeave</c> against matching drop targets.</summary>
    internal void UpdateDrag(
        FrameArena arena,
        ComponentHost host,
        float pointerX,
        float pointerY,
        KeyModifiers modifiers)
    {
        if (!_isDragging)
        {
            return;
        }

        _pointerX = pointerX;
        _pointerY = pointerY;
        host.MarkComponentDirty(new ComponentId(_sourceComponentId));

        bool foundTarget = TryFindDropTargetAt(
            arena,
            host,
            pointerX,
            pointerY,
            out GestureTargetTable.Entry target,
            out float localX,
            out float localY);

        uint nextComp = foundTarget ? target.ComponentId : 0u;
        uint nextKey = foundTarget ? target.StableKey : 0u;

        if (nextComp != _hoveredTargetComponentId || nextKey != _hoveredTargetStableKey)
        {
            if (_hoveredTargetComponentId != 0 && _hoveredTargetAccepted && _hoveredTargetEventSlotId != ElementNode.NoEventSlot)
            {
                _ = host.DispatchEvent(
                    new ComponentId(_hoveredTargetComponentId),
                    _hoveredTargetEventSlotId,
                    new UiEvent(
                        UiEventKind.DragLeave,
                        pointerX: pointerX,
                        pointerY: pointerY,
                        modifiers: (byte)modifiers,
                        stableKey: _hoveredTargetStableKey));
            }

            _hoveredTargetComponentId = nextComp;
            _hoveredTargetStableKey = nextKey;
            _hoveredTargetEventSlotId = foundTarget ? target.EventSlotId : ElementNode.NoEventSlot;
            _hoveredTargetAccepted = false;

            if (foundTarget)
            {
                bool payloadMatches = target.PayloadChannelId == _activeChannelId;
                bool accepted = payloadMatches;
                _currentDropArgs = new DropEventArgs(
                    pointerX,
                    pointerY,
                    localX,
                    localY,
                    target.NodeIndex,
                    target.StableKey,
                    modifiers);
                if (accepted && (target.Capabilities & GestureCapabilities.DropHasCanAccept) != 0 && target.EventSlotId != ElementNode.NoEventSlot)
                {
                    _canAcceptQueryResult = false;
                    _ = host.DispatchEvent(
                        new ComponentId(target.ComponentId),
                        target.EventSlotId,
                        new UiEvent(
                            UiEventKind.DragCanAccept,
                            pointerX: pointerX,
                            pointerY: pointerY,
                            modifiers: (byte)modifiers,
                            nodeIndex: target.NodeIndex,
                            stableKey: target.StableKey));
                    accepted = _canAcceptQueryResult;
                }

                _hoveredTargetAccepted = accepted;
                if (accepted && target.EventSlotId != ElementNode.NoEventSlot)
                {
                    _ = host.DispatchEvent(
                        new ComponentId(target.ComponentId),
                        target.EventSlotId,
                        new UiEvent(
                            UiEventKind.DragEnter,
                            pointerX: pointerX,
                            pointerY: pointerY,
                            modifiers: (byte)modifiers,
                            nodeIndex: target.NodeIndex,
                            stableKey: target.StableKey));
                }
            }
        }
        else if (foundTarget && _hoveredTargetAccepted && target.EventSlotId != ElementNode.NoEventSlot)
        {
            _currentDropArgs = new DropEventArgs(
                pointerX,
                pointerY,
                localX,
                localY,
                target.NodeIndex,
                target.StableKey,
                modifiers);
            _ = host.DispatchEvent(
                new ComponentId(target.ComponentId),
                target.EventSlotId,
                new UiEvent(
                    UiEventKind.DragOver,
                    pointerX: pointerX,
                    pointerY: pointerY,
                    modifiers: (byte)modifiers,
                    nodeIndex: target.NodeIndex,
                    stableKey: target.StableKey));
        }
    }

    /// <summary>Completes an active drag, firing <c>Drop</c> if over an accepting target, then <c>DragEnd</c>.</summary>
    internal bool CompleteDrag(
        FrameArena? arena,
        ComponentHost host,
        float pointerX,
        float pointerY,
        KeyModifiers modifiers,
        bool cancelled)
    {
        if (!_isDragging)
        {
            return false;
        }

        if (!cancelled && arena is not null)
        {
            UpdateDrag(arena, host, pointerX, pointerY, modifiers);
        }

        uint srcComp = _sourceComponentId;
        uint srcKey = _sourceStableKey;
        ushort srcSlot = _sourceEventSlotId;
        uint tgtComp = _hoveredTargetComponentId;
        uint tgtKey = _hoveredTargetStableKey;
        ushort tgtSlot = _hoveredTargetEventSlotId;
        bool accepted = _hoveredTargetAccepted;

        if (!cancelled && tgtComp != 0 && accepted && tgtSlot != ElementNode.NoEventSlot)
        {
            _ = host.DispatchEvent(
                new ComponentId(tgtComp),
                tgtSlot,
                new UiEvent(
                    UiEventKind.Drop,
                    pointerX: pointerX,
                    pointerY: pointerY,
                    modifiers: (byte)modifiers,
                    nodeIndex: _currentDropArgs.TargetNodeIndex,
                    stableKey: tgtKey));
        }
        else if (cancelled && tgtComp != 0 && accepted && tgtSlot != ElementNode.NoEventSlot)
        {
            _ = host.DispatchEvent(
                new ComponentId(tgtComp),
                tgtSlot,
                new UiEvent(
                    UiEventKind.DragLeave,
                    pointerX: pointerX,
                    pointerY: pointerY,
                    modifiers: (byte)modifiers,
                    stableKey: tgtKey));
        }

        FindChannel(_activeChannelId)?.ClearActive();
        _isDragging = false;
        _activeChannelId = 0;
        _sourceComponentId = 0;
        _sourceStableKey = 0;
        _sourceEventSlotId = 0;
        _sourceWidth = 0f;
        _sourceHeight = 0f;
        _hoveredTargetComponentId = 0;
        _hoveredTargetStableKey = 0;
        _hoveredTargetEventSlotId = 0;
        _hoveredTargetAccepted = false;

        if (srcComp != 0)
        {
            host.MarkComponentDirty(new ComponentId(srcComp));
            if (srcSlot != ElementNode.NoEventSlot)
            {
                _ = host.DispatchEvent(
                    new ComponentId(srcComp),
                    srcSlot,
                    new UiEvent(
                        UiEventKind.DragEnd,
                        pointerX: pointerX,
                        pointerY: pointerY,
                        modifiers: (byte)modifiers,
                        stableKey: srcKey,
                        isRepeat: cancelled));
            }
        }

        return true;
    }

    /// <summary>Auto-cancels an active drag cleanly if its source <c>&lt;Draggable&gt;</c> unmounted or virtualized out.</summary>
    internal void CancelIfSourceMissing(FrameArena arena, ComponentHost host)
    {
        if (!_isDragging)
        {
            return;
        }

        if (!host.GestureTargets.TryFindByKey(_sourceComponentId, _sourceStableKey, out _))
        {
            _ = CompleteDrag(arena, host, _pointerX, _pointerY, KeyModifiers.None, cancelled: true);
        }
    }

    internal void TouchForComponent(uint componentId, uint currentFrame)
    {
        for (int i = 0; i < _channelCount; i++)
        {
            _channels[i]?.TouchForComponent(componentId, currentFrame);
        }
    }

    internal void PruneUnvisited(uint currentFrame)
    {
        for (int i = 0; i < _channelCount; i++)
        {
            _channels[i]?.PruneUnvisited(currentFrame);
        }
    }

    internal void ReleaseForComponent(uint componentId, ComponentHost host)
    {
        if (_isDragging && _sourceComponentId == componentId)
        {
            // Source component unmounted: cancel active drag cleanly without touching its disposed slot.
            uint tgtComp = _hoveredTargetComponentId;
            uint tgtKey = _hoveredTargetStableKey;
            ushort tgtSlot = _hoveredTargetEventSlotId;
            bool accepted = _hoveredTargetAccepted;
            FindChannel(_activeChannelId)?.ClearActive();
            _isDragging = false;
            _activeChannelId = 0;
            _sourceComponentId = 0;
            _sourceStableKey = 0;
            _sourceEventSlotId = 0;
            _hoveredTargetComponentId = 0;
            _hoveredTargetStableKey = 0;
            _hoveredTargetEventSlotId = 0;
            _hoveredTargetAccepted = false;
            if (tgtComp != 0 && accepted && tgtSlot != ElementNode.NoEventSlot)
            {
                _ = host.DispatchEvent(
                    new ComponentId(tgtComp),
                    tgtSlot,
                    new UiEvent(UiEventKind.DragLeave, pointerX: _pointerX, pointerY: _pointerY, stableKey: tgtKey));
            }
        }

        for (int i = 0; i < _channelCount; i++)
        {
            _channels[i]?.ReleaseForComponent(componentId);
        }
    }

    internal void ClearStaged(uint componentId, uint stableKey)
    {
        for (int i = 0; i < _channelCount; i++)
        {
            _channels[i]?.ClearStaged(componentId, stableKey);
        }
    }

    internal void Clear()
    {
        for (int i = 0; i < _channelCount; i++)
        {
            _channels[i]?.ClearAll();
        }

        _isDragging = false;
        _activeChannelId = 0;
        _sourceComponentId = 0;
        _sourceStableKey = 0;
        _sourceEventSlotId = 0;
        _sourceWidth = 0f;
        _sourceHeight = 0f;
        _hoveredTargetComponentId = 0;
        _hoveredTargetStableKey = 0;
        _hoveredTargetEventSlotId = 0;
        _hoveredTargetAccepted = false;
    }

    private DragPayloadChannel<TPayload> GetOrCreateChannel<TPayload>()
    {
        for (int i = 0; i < _channelCount; i++)
        {
            if (_channels[i] is DragPayloadChannel<TPayload> existing)
            {
                return existing;
            }
        }

        if (_channelCount == _channels.Length)
        {
            Array.Resize(ref _channels, _channels.Length * 2);
        }

        var created = new DragPayloadChannel<TPayload>();
        _channels[_channelCount++] = created;
        return created;
    }

    private IDragPayloadChannel? FindChannel(int channelId)
    {
        for (int i = 0; i < _channelCount; i++)
        {
            IDragPayloadChannel? ch = _channels[i];
            if (ch is not null && ch.ChannelId == channelId)
            {
                return ch;
            }
        }

        return null;
    }

    private static bool TryFindDropTargetAt(
        FrameArena arena,
        ComponentHost host,
        float x,
        float y,
        out GestureTargetTable.Entry target,
        out float localX,
        out float localY)
    {
        Span<uint> chain = stackalloc uint[32];
        int count = HitTester.HitTestNodeChain(arena, x, y, chain);
        for (int i = 0; i < count; i++)
        {
            uint nodeIdx = chain[i];
            if (host.GestureTargets.TryFindByNode(nodeIdx, GestureCapabilities.DropTarget, out GestureTargetTable.Entry entry) &&
                !host.IsComponentInteractionSuppressed(new ComponentId(entry.ComponentId)))
            {
                _ = HitTester.TryGlobalToLocal(arena, nodeIdx, x, y, out localX, out localY);
                target = entry;
                return true;
            }
        }

        target = default;
        localX = 0f;
        localY = 0f;
        return false;
    }
}
