namespace Ravia;

/// <summary>
/// Flat generational table managing mounted <c>&lt;Video&gt;</c> element slots per
/// <c>(ComponentId, StableKey)</c>, reconciling declarative props, throttling <c>OnTimeUpdated</c>
/// to <c>4 Hz</c> (0 B GC), preserving active players across Hot Reload, and tracking DRM underlay switches.
/// </summary>
public sealed class VideoSlotTable
{
    private const int InitialCapacity = 4;
    internal const double TimeUpdateIntervalSeconds = 0.25;

    internal struct VideoSlot
    {
        public bool Active;
        public ComponentId OwnerId;
        public uint StableKey;
        public uint NodeIndex;
        public ushort EventSlotId;
        public uint LastVisitedFrame;
        public VideoHandle NativeHandle;
        public bool HandleDirty;
        public bool DrmProtected;
        public string? Source;
        public IVideoController? Controller;
        public IVideoPlayer? Player;
        public VideoPlaybackState LastReportedState;
        public double LastReportedTimeSeconds;
        public int LastReportedErrorCode;
        public uint LastReportedWidth;
        public uint LastReportedHeight;
        public bool DirtyFrame;
        public bool SubmissionRejected;
        public bool SubmittedThisCycle;
    }

    private VideoSlot[] _slots = new VideoSlot[InitialCapacity];
    private int _slotCount;
    private int _activeCount;
    private VideoManager? _manager;

    /// <summary>True when at least one <c>&lt;Video&gt;</c> slot is mounted.</summary>
    public bool HasAnySlots => _activeCount > 0;

    /// <summary>True when at least one mounted <c>&lt;Video&gt;</c> is actively playing and requests vsync ticks.</summary>
    public bool HasActivePlayback
    {
        get
        {
            for (int i = 0; i < _slotCount; i++)
            {
                if (_slots[i].Active && _slots[i].Player is { WantsTick: true })
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>True when at least one active non-DRM <c>&lt;Video&gt;</c> slot with a live player has a dirty frame or pending seek awaiting GPU submission.</summary>
    public bool HasDirtyFrames
    {
        get
        {
            if (_manager is { Backend: null })
            {
                return false;
            }

            for (int i = 0; i < _slotCount; i++)
            {
                ref readonly VideoSlot slot = ref _slots[i];
                if (!slot.Active || slot.Player is null)
                {
                    continue;
                }

                if (slot.Controller is { HasPendingSeek: true })
                {
                    return true;
                }

                if (!slot.DrmProtected && (slot.DirtyFrame || (!slot.SubmissionRejected && slot.Player.HasNewFrame)))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>True when at least one active non-DRM <c>&lt;Video&gt;</c> slot needs a full render to allocate its native handle or instantiate a newly available player.</summary>
    public bool HasSlotsMissingNativeHandle
    {
        get
        {
            bool hasFactory = _manager?.PlayerFactory is not null;
            bool hasBackend = _manager?.Backend is not null;
            for (int i = 0; i < _slotCount; i++)
            {
                ref readonly VideoSlot slot = ref _slots[i];
                if (!slot.Active)
                {
                    continue;
                }

                if (slot.Player is null)
                {
                    if (hasFactory && !string.IsNullOrWhiteSpace(slot.Source))
                    {
                        return true;
                    }

                    continue;
                }

                if (hasBackend && !slot.DrmProtected && !slot.NativeHandle.IsValid)
                {
                    return true;
                }
            }

            return false;
        }
    }

    internal bool HasSlotsNeedingPlayer
    {
        get
        {
            for (int i = 0; i < _slotCount; i++)
            {
                ref readonly VideoSlot slot = ref _slots[i];
                if (slot.Active && slot.Player is null && !string.IsNullOrWhiteSpace(slot.Source))
                {
                    return true;
                }
            }

            return false;
        }
    }

    internal void MarkOwnersNeedingPlayerDirty(ComponentHost host)
    {
        for (int i = 0; i < _slotCount; i++)
        {
            ref readonly VideoSlot slot = ref _slots[i];
            if (slot.Active && slot.Player is null && !string.IsNullOrWhiteSpace(slot.Source) && slot.OwnerId.IsValid)
            {
                host.MarkComponentDirty(slot.OwnerId);
            }
        }
    }

    internal Span<VideoSlot> SlotsSpan => _slots.AsSpan(0, _slotCount);

    internal void AttachManager(VideoManager? manager)
    {
        if (ReferenceEquals(_manager, manager))
        {
            return;
        }

        if (_manager is not null)
        {
            MoveAllHandlesToPendingDestroy(_manager);
            for (int i = 0; i < _slotCount; i++)
            {
                if (_slots[i].Active)
                {
                    _slots[i].Controller?.AttachSeekWakeup(null);
                    _slots[i].Player?.AttachInvalidationHost(null);
                    if (manager is null)
                    {
                        // Host shutdown / detachment: dispose active OS decoders so AVPlayer/MediaPlayer
                        // never continue decoding in the background (e.g., Android Activity recreation).
                        _slots[i].Player?.Dispose();
                        _slots[i].Player = null;
                    }
                }
            }
        }

        _manager = manager;
        if (manager is not null)
        {
            Action seekWakeup = manager.SeekWakeupAction;
            for (int i = 0; i < _slotCount; i++)
            {
                if (_slots[i].Active)
                {
                    _slots[i].Player?.AttachInvalidationHost(manager);
                    _slots[i].Controller?.AttachSeekWakeup(seekWakeup);
                }
            }
        }
    }

    /// <summary>
    /// Acquires or updates the <c>&lt;Video&gt;</c> slot for <paramref name="ownerId"/> +
    /// <paramref name="stableKey"/> during <see cref="FrameBuilder.OpenVideo"/> (0 B steady-state GC).
    /// </summary>
    internal int AcquireForRender(
        ComponentId ownerId,
        uint stableKey,
        uint nodeIndex,
        ushort eventSlotId,
        in VideoProps props,
        uint currentFrame,
        out VideoHandle existingHandle,
        out INativeHostSurface? drmUnderlaySurface)
    {
        int slotIdx = FindSlot(ownerId, stableKey);
        if (slotIdx < 0)
        {
            slotIdx = AllocateSlot();
            ref VideoSlot created = ref _slots[slotIdx];
            created = default;
            created.Active = true;
            created.OwnerId = ownerId;
            created.StableKey = stableKey;
            created.LastReportedTimeSeconds = double.NegativeInfinity;
            _activeCount++;
        }

        ref VideoSlot slot = ref _slots[slotIdx];
        slot.NodeIndex = nodeIndex;
        slot.EventSlotId = eventSlotId;
        slot.LastVisitedFrame = currentFrame;
        if (!ReferenceEquals(slot.Controller, props.Controller))
        {
            IVideoController? previousController = slot.Controller;
            slot.Controller = props.Controller;
            if (previousController is not null && !HasAnyActiveSlotWithController(previousController))
            {
                previousController.AttachSeekWakeup(null);
            }

            if (slot.Controller is not null && _manager is not null)
            {
                slot.Controller.AttachSeekWakeup(_manager.SeekWakeupAction);
            }
        }

        bool sourceChanged = !string.Equals(slot.Source, props.Source, StringComparison.Ordinal);
        bool drmChanged = slot.DrmProtected != props.DrmProtected;
        if (slot.Player is null || sourceChanged || drmChanged)
        {
            if (drmChanged && props.DrmProtected && slot.NativeHandle.IsValid && _manager is not null)
            {
                _manager.EnqueuePendingDestroy(slot.NativeHandle);
                slot.NativeHandle = VideoHandle.None;
            }

            ReplacePlayer(ref slot, props.Source, props.DrmProtected);
            slot.Source = props.Source;
            slot.DrmProtected = props.DrmProtected;
            slot.DirtyFrame = slot.Player is not null && !props.DrmProtected;
            slot.SubmissionRejected = false;
            slot.LastReportedState = VideoPlaybackState.Idle;
            slot.LastReportedTimeSeconds = double.NegativeInfinity;
            slot.LastReportedErrorCode = 0;
            slot.LastReportedWidth = 0;
            slot.LastReportedHeight = 0;
        }

        if (slot.Player is not null)
        {
            slot.Player.ApplyProps(in props);
            if (props.Controller is not null && props.Controller.TryConsumePendingSeek(out double seekSec))
            {
                slot.Player.Seek(seekSec);
                slot.DirtyFrame = true;
                slot.SubmissionRejected = false;
            }

            props.Controller?.UpdateTelemetry(
                slot.Player.State,
                slot.Player.PositionSeconds,
                slot.Player.DurationSeconds,
                slot.Player.VideoWidth,
                slot.Player.VideoHeight);
        }

        if (props.DrmProtected)
        {
            existingHandle = VideoHandle.None;
            drmUnderlaySurface = slot.Player?.DrmUnderlaySurface;
        }
        else
        {
            existingHandle = slot.NativeHandle;
            drmUnderlaySurface = null;
        }

        return slotIdx;
    }

    internal bool TickAll(float deltaTimeSeconds, ComponentHost? host)
    {
        bool anyNewFrame = false;
        for (int i = 0; i < _slotCount; i++)
        {
            ref VideoSlot slot = ref _slots[i];
            if (!slot.Active || slot.Player is null)
            {
                continue;
            }

            if (slot.Controller is not null && slot.Controller.TryConsumePendingSeek(out double seekSec))
            {
                slot.Player.Seek(seekSec);
                slot.DirtyFrame = true;
                slot.SubmissionRejected = false;
                anyNewFrame = true;
            }

            if (slot.Player.WantsTick && slot.Player.Tick(deltaTimeSeconds))
            {
                if (!slot.DrmProtected)
                {
                    slot.DirtyFrame = true;
                    slot.SubmissionRejected = false;
                    anyNewFrame = true;
                }
            }

            SyncTelemetryAndEvents(ref slot, host);
        }

        if (anyNewFrame)
        {
            _manager?.RequestVideoRedraw();
        }

        return anyNewFrame;
    }

    internal void MarkAllActiveDirty()
    {
        for (int i = 0; i < _slotCount; i++)
        {
            if (_slots[i].Active && !_slots[i].DrmProtected && _slots[i].Player is not null)
            {
                _slots[i].DirtyFrame = true;
                _slots[i].SubmissionRejected = false;
            }
        }
    }

    internal void MarkAllTexturesPurged()
    {
        for (int i = 0; i < _slotCount; i++)
        {
            if (_slots[i].Active)
            {
                _slots[i].Player?.NotifySurfacePurged();
                if (!_slots[i].DrmProtected && _slots[i].Player is not null)
                {
                    _slots[i].DirtyFrame = true;
                    _slots[i].SubmissionRejected = false;
                }
            }
        }
    }

    internal void MoveAllHandlesToPendingDestroy(VideoManager manager)
    {
        for (int i = 0; i < _slotCount; i++)
        {
            ref VideoSlot slot = ref _slots[i];
            if (!slot.Active)
            {
                continue;
            }

            if (slot.NativeHandle.IsValid)
            {
                manager.EnqueuePendingDestroy(slot.NativeHandle);
                slot.NativeHandle = VideoHandle.None;
            }

            slot.Player?.NotifySurfacePurged();
            if (!slot.DrmProtected && slot.Player is not null)
            {
                slot.DirtyFrame = true;
                slot.SubmissionRejected = false;
            }
        }
    }

    internal void RebaseForComponent(ComponentId ownerId, long nodeDelta, uint currentFrame)
    {
        for (int i = 0; i < _slotCount; i++)
        {
            ref VideoSlot slot = ref _slots[i];
            if (!slot.Active || slot.OwnerId != ownerId)
            {
                continue;
            }

            slot.NodeIndex = (uint)((long)slot.NodeIndex + nodeDelta);
            slot.LastVisitedFrame = currentFrame;
        }
    }

    internal void ReleaseForComponent(ComponentId ownerId)
    {
        for (int i = 0; i < _slotCount; i++)
        {
            if (_slots[i].Active && _slots[i].OwnerId == ownerId)
            {
                DeactivateSlot(ref _slots[i]);
            }
        }
    }

    internal void PruneUnvisited(uint currentFrame)
    {
        for (int i = 0; i < _slotCount; i++)
        {
            if (_slots[i].Active && _slots[i].LastVisitedFrame != currentFrame)
            {
                DeactivateSlot(ref _slots[i]);
            }
        }
    }

    internal void RollbackNodesFrom(uint minNodeIndex, uint currentFrame)
    {
        if (_activeCount == 0 || currentFrame == 0)
        {
            return;
        }

        for (int i = 0; i < _slotCount; i++)
        {
            if (_slots[i].Active &&
                _slots[i].LastVisitedFrame == currentFrame &&
                _slots[i].NodeIndex != ElementNode.NoneIndex &&
                _slots[i].NodeIndex >= minNodeIndex)
            {
                DeactivateSlot(ref _slots[i]);
            }
        }
    }

    internal void Clear()
    {
        for (int i = 0; i < _slotCount; i++)
        {
            if (_slots[i].Active)
            {
                DeactivateSlot(ref _slots[i]);
            }
        }

        _slotCount = 0;
        _activeCount = 0;
    }

    internal void DispatchSlotEvents(ComponentHost? host)
    {
        for (int i = 0; i < _slotCount; i++)
        {
            ref VideoSlot slot = ref _slots[i];
            if (slot.Active && slot.Player is not null)
            {
                SyncTelemetryAndEvents(ref slot, host);
            }
        }
    }

    private void SyncTelemetryAndEvents(ref VideoSlot slot, ComponentHost? host)
    {
        IVideoPlayer player = slot.Player!;
        VideoPlaybackState state = player.State;
        double pos = player.PositionSeconds;
        double dur = player.DurationSeconds;
        int err = player.LastErrorCode;
        uint width = player.VideoWidth;
        uint height = player.VideoHeight;

        slot.Controller?.UpdateTelemetry(state, pos, dur, width, height);

        if (slot.EventSlotId == ElementNode.NoEventSlot)
        {
            slot.LastReportedState = state;
            slot.LastReportedErrorCode = err;
            slot.LastReportedWidth = width;
            slot.LastReportedHeight = height;
            return;
        }

        if (host is null)
        {
            return;
        }

        bool dimensionsChanged = width != 0 && height != 0 &&
            (width != slot.LastReportedWidth || height != slot.LastReportedHeight);
        if (state != slot.LastReportedState || dimensionsChanged)
        {
            VideoPlaybackState prev = slot.LastReportedState;
            slot.LastReportedState = state;
            slot.LastReportedWidth = width;
            slot.LastReportedHeight = height;
            var stateEvt = new UiEvent(
                UiEventKind.VideoStateChanged,
                nodeIndex: slot.NodeIndex,
                stableKey: slot.StableKey,
                mediaPositionSeconds: pos,
                mediaDurationSeconds: dur,
                mediaState: state,
                mediaErrorCode: err);
            _ = host.DispatchEvent(slot.OwnerId, slot.EventSlotId, in stateEvt);

            if (state == VideoPlaybackState.Ended && prev != VideoPlaybackState.Ended)
            {
                var endedEvt = new UiEvent(
                    UiEventKind.VideoEnded,
                    nodeIndex: slot.NodeIndex,
                    stableKey: slot.StableKey,
                    mediaPositionSeconds: pos,
                    mediaDurationSeconds: dur,
                    mediaState: state);
                _ = host.DispatchEvent(slot.OwnerId, slot.EventSlotId, in endedEvt);
            }
        }

        if (err != 0 && err != slot.LastReportedErrorCode)
        {
            slot.LastReportedErrorCode = err;
            var errEvt = new UiEvent(
                UiEventKind.VideoError,
                nodeIndex: slot.NodeIndex,
                stableKey: slot.StableKey,
                mediaPositionSeconds: pos,
                mediaDurationSeconds: dur,
                mediaState: state,
                mediaErrorCode: err);
            _ = host.DispatchEvent(slot.OwnerId, slot.EventSlotId, in errEvt);
        }

        // Throttle OnTimeUpdated to 4 Hz (>= 0.25 s delta) so HUD timestamps never force 60-120 Hz relayouts.
        if (double.IsFinite(pos) &&
            (double.IsNegativeInfinity(slot.LastReportedTimeSeconds) ||
             Math.Abs(pos - slot.LastReportedTimeSeconds) >= TimeUpdateIntervalSeconds))
        {
            slot.LastReportedTimeSeconds = pos;
            var timeEvt = new UiEvent(
                UiEventKind.VideoTimeUpdated,
                nodeIndex: slot.NodeIndex,
                stableKey: slot.StableKey,
                mediaPositionSeconds: pos,
                mediaDurationSeconds: dur,
                mediaState: state);
            _ = host.DispatchEvent(slot.OwnerId, slot.EventSlotId, in timeEvt);
        }
    }

    private void ReplacePlayer(ref VideoSlot slot, string? source, bool drmProtected)
    {
        if (slot.Player is not null)
        {
            slot.Player.AttachInvalidationHost(null);
            slot.Player.Dispose();
            slot.Player = null;
        }

        if (string.IsNullOrWhiteSpace(source) || _manager?.PlayerFactory is null)
        {
            return;
        }

        IVideoPlayer created = _manager.PlayerFactory.CreatePlayer(source, drmProtected);
        created.AttachInvalidationHost(_manager);
        slot.Player = created;
    }

    private void DeactivateSlot(ref VideoSlot slot)
    {
        if (slot.NativeHandle.IsValid && _manager is not null)
        {
            _manager.EnqueuePendingDestroy(slot.NativeHandle);
        }

        IVideoController? previousController = slot.Controller;

        if (slot.Player is not null)
        {
            slot.Player.AttachInvalidationHost(null);
            slot.Player.Dispose();
        }

        slot = default;
        _activeCount--;

        if (previousController is not null && !HasAnyActiveSlotWithController(previousController))
        {
            previousController.AttachSeekWakeup(null);
        }
    }

    private bool HasAnyActiveSlotWithController(IVideoController controller)
    {
        for (int i = 0; i < _slotCount; i++)
        {
            if (_slots[i].Active && ReferenceEquals(_slots[i].Controller, controller))
            {
                return true;
            }
        }

        return false;
    }

    private int FindSlot(ComponentId ownerId, uint stableKey)
    {
        for (int i = 0; i < _slotCount; i++)
        {
            if (_slots[i].Active && _slots[i].OwnerId == ownerId && _slots[i].StableKey == stableKey)
            {
                return i;
            }
        }

        return -1;
    }

    private int AllocateSlot()
    {
        for (int i = 0; i < _slotCount; i++)
        {
            if (!_slots[i].Active)
            {
                return i;
            }
        }

        if (_slotCount == _slots.Length)
        {
            Array.Resize(ref _slots, _slots.Length * 2);
        }

        return _slotCount++;
    }
}
