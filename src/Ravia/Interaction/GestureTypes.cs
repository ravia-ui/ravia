namespace Ravia;

/// <summary>Lifecycle phase for continuous multi-touch/trackpad gestures (pinch, rotate, pan).</summary>
public enum GesturePhase : byte
{
    /// <summary>No active gesture.</summary>
    None = 0,

    /// <summary>Gesture started.</summary>
    Began = 1,

    /// <summary>Gesture updated.</summary>
    Changed = 2,

    /// <summary>Gesture completed normally.</summary>
    Ended = 3,

    /// <summary>Gesture cancelled by OS interruption, window blur, or takeover.</summary>
    Cancelled = 4,
}

/// <summary>Trigger mode for starting an in-app <c>&lt;Draggable&gt;</c> drag session.</summary>
public enum DragTrigger : byte
{
    /// <summary>Start dragging as soon as primary pointer/touch moves past drag slop (8 pt).</summary>
    PointerMove = 0,

    /// <summary>Start dragging after a sustained long-press hold (~500 ms).</summary>
    LongPress = 1,
}

/// <summary>Bitflags describing gesture and drag-and-drop capabilities registered on a scene node.</summary>
[Flags]
public enum GestureCapabilities : ushort
{
    /// <summary>No gesture capabilities.</summary>
    None = 0,

    /// <summary>Receives <see cref="UiEventKind.DoubleTap"/>.</summary>
    DoubleTap = 1 << 0,

    /// <summary>Receives <see cref="UiEventKind.LongPress"/> after sustained hold.</summary>
    LongPress = 1 << 1,

    /// <summary>Receives 2D <see cref="UiEventKind.PanStart"/>/<c>PanUpdate</c>/<c>PanEnd</c>.</summary>
    Pan = 1 << 2,

    /// <summary>Wins 2D pan eagerly over enclosing <c>&lt;ScrollView&gt;</c> ancestors.</summary>
    PanEager = 1 << 3,

    /// <summary>Receives <see cref="UiEventKind.PinchStart"/>/<c>PinchUpdate</c>/<c>PinchEnd</c>.</summary>
    Pinch = 1 << 4,

    /// <summary>Acts as an in-app <c>&lt;Draggable&gt;</c> source.</summary>
    Draggable = 1 << 5,

    /// <summary>Draggable triggers on <see cref="DragTrigger.LongPress"/> rather than immediate pointer move.</summary>
    DraggableLongPress = 1 << 6,

    /// <summary>Acts as an in-app <c>&lt;DropTarget&gt;</c> receiver.</summary>
    DropTarget = 1 << 7,

    /// <summary><c>&lt;DropTarget&gt;</c> provides a custom <c>CanAccept</c> predicate via <see cref="UiEventKind.DragCanAccept"/>.</summary>
    DropHasCanAccept = 1 << 8,

    /// <summary>Receives secondary-button (right-click or macOS Control+drag) <see cref="UiEventKind.SecondaryPanStart"/>/<c>SecondaryPanUpdate</c>/<c>SecondaryPanEnd</c> drag deltas (e.g., 3D map tilt/rotate).</summary>
    SecondaryPan = 1 << 9,

    /// <summary>
    /// Modifier for <see cref="DoubleTap"/>: the double-tap is recognized only when the topmost
    /// <see cref="InteractionFlags.Clickable"/> node under the pointer is the target itself (or not inside it),
    /// so double-tapping a child button inside a zoomable viewer does not also zoom.
    /// </summary>
    DoubleTapBackgroundOnly = 1 << 10,
}

/// <summary>
/// Zero-GC payload delivered to <c>&lt;DropTarget&gt;</c> event handlers with both viewport-global
/// and inverse-transformed target-local coordinates (<see cref="HitTester.TryGlobalToLocal"/>).
/// </summary>
public readonly struct DropEventArgs
{
    /// <summary>Logical X coordinate in viewport space.</summary>
    public readonly float GlobalX;

    /// <summary>Logical Y coordinate in viewport space.</summary>
    public readonly float GlobalY;

    /// <summary>Inverse-transformed logical X coordinate relative to the <c>&lt;DropTarget&gt;</c> top-left.</summary>
    public readonly float LocalX;

    /// <summary>Inverse-transformed logical Y coordinate relative to the <c>&lt;DropTarget&gt;</c> top-left.</summary>
    public readonly float LocalY;

    /// <summary>Hit <see cref="ElementNode"/> index of the <c>&lt;DropTarget&gt;</c>.</summary>
    public readonly uint TargetNodeIndex;

    /// <summary><see cref="ElementNode.StableKey"/> of the <c>&lt;DropTarget&gt;</c> (disambiguates <c>@foreach</c> rows).</summary>
    public readonly uint TargetStableKey;

    /// <summary>Active keyboard modifier bitflags during the drag/drop event.</summary>
    public readonly KeyModifiers Modifiers;

    /// <summary>Creates a <see cref="DropEventArgs"/>.</summary>
    public DropEventArgs(
        float globalX,
        float globalY,
        float localX,
        float localY,
        uint targetNodeIndex,
        uint targetStableKey,
        KeyModifiers modifiers)
    {
        GlobalX = globalX;
        GlobalY = globalY;
        LocalX = localX;
        LocalY = localY;
        TargetNodeIndex = targetNodeIndex;
        TargetStableKey = targetStableKey;
        Modifiers = modifiers;
    }
}

/// <summary>
/// Frame-pruned, memoization-aware flat slot table tracking gesture, draggable, and drop-target
/// registrations per <c>(ComponentId, StableKey)</c> with 0 B steady-state GC.
/// </summary>
public sealed class GestureTargetTable
{
    internal struct Entry
    {
        public bool InUse;
        public uint ComponentId;
        public uint StableKey;
        public uint NodeIndex;
        public ushort EventSlotId;
        public GestureCapabilities Capabilities;
        public int PayloadChannelId;
        public uint LastVisitedFrame;
    }

    private Entry[] _entries = new Entry[32];
    private int _activeCount;

    /// <summary>Number of currently registered gesture/drag targets.</summary>
    public int Count => _activeCount;

    /// <summary>Registers or updates a gesture/drag target for the current render frame (0 B GC in steady state).</summary>
    public void Register(
        uint componentId,
        uint stableKey,
        uint nodeIndex,
        ushort eventSlotId,
        GestureCapabilities capabilities,
        int payloadChannelId,
        uint currentFrame)
    {
        if (componentId == 0 || stableKey == 0 || capabilities == GestureCapabilities.None)
        {
            return;
        }

        int freeIdx = -1;
        for (int i = 0; i < _entries.Length; i++)
        {
            ref Entry e = ref _entries[i];
            if (e.InUse)
            {
                if (e.ComponentId == componentId && e.StableKey == stableKey)
                {
                    e.NodeIndex = nodeIndex;
                    e.EventSlotId = eventSlotId;
                    e.Capabilities = capabilities;
                    e.PayloadChannelId = payloadChannelId;
                    e.LastVisitedFrame = currentFrame;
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
            freeIdx = _entries.Length;
            Array.Resize(ref _entries, _entries.Length * 2);
        }

        _entries[freeIdx] = new Entry
        {
            InUse = true,
            ComponentId = componentId,
            StableKey = stableKey,
            NodeIndex = nodeIndex,
            EventSlotId = eventSlotId,
            Capabilities = capabilities,
            PayloadChannelId = payloadChannelId,
            LastVisitedFrame = currentFrame,
        };
        _activeCount++;
    }

    /// <summary>Looks up a registered target matching <paramref name="nodeIndex"/> and any flag in <paramref name="required"/>.</summary>
    internal bool TryFindByNode(uint nodeIndex, GestureCapabilities required, out Entry match)
    {
        if (_activeCount > 0 && nodeIndex != ElementNode.NoneIndex)
        {
            for (int i = 0; i < _entries.Length; i++)
            {
                ref readonly Entry e = ref _entries[i];
                if (e.InUse && e.NodeIndex == nodeIndex && (e.Capabilities & required) != 0)
                {
                    match = e;
                    return true;
                }
            }
        }

        match = default;
        return false;
    }

    /// <summary>Looks up a registered target by <c>(componentId, stableKey)</c>.</summary>
    internal bool TryFindByKey(uint componentId, uint stableKey, out Entry match)
    {
        if (_activeCount > 0 && componentId != 0 && stableKey != 0)
        {
            for (int i = 0; i < _entries.Length; i++)
            {
                ref readonly Entry e = ref _entries[i];
                if (e.InUse && e.ComponentId == componentId && e.StableKey == stableKey)
                {
                    match = e;
                    return true;
                }
            }
        }

        match = default;
        return false;
    }

    /// <summary>Rebases node indices and refreshes frame stamps for a clean memoized component.</summary>
    public void RebaseForComponent(uint componentId, long nodeDelta, uint currentFrame)
    {
        if (_activeCount == 0 || componentId == 0)
        {
            return;
        }

        for (int i = 0; i < _entries.Length; i++)
        {
            ref Entry e = ref _entries[i];
            if (!e.InUse || e.ComponentId != componentId)
            {
                continue;
            }

            if (e.NodeIndex != ElementNode.NoneIndex)
            {
                long rebased = (long)e.NodeIndex + nodeDelta;
                e.NodeIndex = rebased >= 0 ? (uint)rebased : ElementNode.NoneIndex;
            }

            e.LastVisitedFrame = currentFrame;
        }
    }

    /// <summary>Prunes entries not visited during <paramref name="currentFrame"/>.</summary>
    public void PruneUnvisited(uint currentFrame)
    {
        if (_activeCount == 0)
        {
            return;
        }

        for (int i = 0; i < _entries.Length; i++)
        {
            ref Entry e = ref _entries[i];
            if (e.InUse && e.LastVisitedFrame != currentFrame)
            {
                e = default;
                _activeCount--;
            }
        }
    }

    /// <summary>Releases all entries owned by an unmounted component.</summary>
    public void ReleaseForComponent(uint componentId)
    {
        if (_activeCount == 0 || componentId == 0)
        {
            return;
        }

        for (int i = 0; i < _entries.Length; i++)
        {
            ref Entry e = ref _entries[i];
            if (e.InUse && e.ComponentId == componentId)
            {
                e = default;
                _activeCount--;
            }
        }
    }

    internal void RollbackNodesFrom(uint minNodeIndex, uint currentFrame, DragSessionManager? dragSession = null)
    {
        if (_activeCount == 0 || currentFrame == 0)
        {
            return;
        }

        for (int i = 0; i < _entries.Length; i++)
        {
            ref Entry e = ref _entries[i];
            if (e.InUse &&
                e.LastVisitedFrame == currentFrame &&
                e.NodeIndex != ElementNode.NoneIndex &&
                e.NodeIndex >= minNodeIndex)
            {
                if ((e.Capabilities & GestureCapabilities.Draggable) != 0)
                {
                    dragSession?.ClearStaged(e.ComponentId, e.StableKey);
                }

                e = default;
                _activeCount--;
            }
        }
    }

    /// <summary>Clears all entries.</summary>
    public void Clear()
    {
        Array.Clear(_entries);
        _activeCount = 0;
    }
}
