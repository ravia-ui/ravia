namespace Ravia;

/// <summary>
/// Host-owned, zero-GC coordinator managing native <see cref="IVideoSurfaceBackend"/> handles,
/// <see cref="IVideoPlayerFactory"/> creation, zero-relayout frame submission, VRAM budgeting,
/// mobile background purges, and multi-device / Android <c>SurfaceDestroyed</c> handoff for <c>&lt;Video&gt;</c>.
/// </summary>
public sealed class VideoManager : IVideoInvalidationHost, IDisposable
{
    private readonly Action _seekWakeupAction;
    private IVideoSurfaceBackend? _backend;
    private IVideoPlayerFactory? _playerFactory;
    private VideoSlotTable? _slotTable;
    private ComponentHost? _host;
    private Action? _wakeup;
    private int _pendingRedrawFlag;
    private int _syncSeekThreadId;
    private bool _disposed;

    private VideoHandle[] _pendingDestroys = new VideoHandle[8];
    private int _pendingDestroyCount;

    /// <summary>Creates a <see cref="VideoManager"/> bound to optional GPU backend and player factory.</summary>
    public VideoManager(IVideoSurfaceBackend? backend = null, IVideoPlayerFactory? playerFactory = null)
    {
        _seekWakeupAction = RequestVideoRedraw;
        _backend = backend;
        _playerFactory = playerFactory;
    }

    internal Action SeekWakeupAction => _seekWakeupAction;

    /// <summary>Active GPU video surface backend, or <c>null</c> when detached.</summary>
    public IVideoSurfaceBackend? Backend => _backend;

    /// <summary>Active media player factory used to instantiate decoders for mounted <c>&lt;Video&gt;</c> elements.</summary>
    public IVideoPlayerFactory? PlayerFactory => _playerFactory;

    /// <summary>True when at least one video player requested a zero-relayout redraw via <see cref="RequestVideoRedraw"/>.</summary>
    public bool HasPendingRedraws => Volatile.Read(ref _pendingRedrawFlag) != 0;

    /// <summary>True when unmounted or replaced native video handles await destruction on the active backend.</summary>
    public bool HasPendingHandleDestroys => _pendingDestroyCount > 0;

    /// <summary>Binds or clears the host wakeup callback invoked when a video frame arrives.</summary>
    public void SetWakeup(Action? wakeup) => Volatile.Write(ref _wakeup, wakeup);

    /// <summary>Replaces the active <see cref="IVideoPlayerFactory"/> and wakes any mounted slots waiting for a player.</summary>
    public void SetPlayerFactory(IVideoPlayerFactory? factory)
    {
        _playerFactory = factory;
        if (factory is not null && _slotTable is { HasSlotsNeedingPlayer: true } slotTable)
        {
            if (_host is { } host)
            {
                slotTable.MarkOwnersNeedingPlayerDirty(host);
            }

            RequestVideoRedraw();
        }
    }

    internal void BindSlotTable(VideoSlotTable? slotTable, ComponentHost? host = null)
    {
        _slotTable = slotTable;
        _host = host;
    }

    internal void EnqueuePendingDestroy(VideoHandle handle)
    {
        if (!handle.IsValid)
        {
            return;
        }

        if (_pendingDestroyCount == _pendingDestroys.Length)
        {
            Array.Resize(ref _pendingDestroys, _pendingDestroys.Length * 2);
        }

        _pendingDestroys[_pendingDestroyCount++] = handle;
    }

    /// <inheritdoc />
    public void RequestVideoRedraw()
    {
        if (Volatile.Read(ref _syncSeekThreadId) == Environment.CurrentManagedThreadId)
        {
            return;
        }

        int previous = Interlocked.Exchange(ref _pendingRedrawFlag, 1);
        if (previous == 0)
        {
            Volatile.Read(ref _wakeup)?.Invoke();
        }
    }

    /// <summary>
    /// Replaces the active <see cref="IVideoSurfaceBackend"/> (e.g., Android <c>OnSurfaceDestroyed</c>/<c>OnSurfaceCreated</c>
    /// or <c>--smoke-check</c> Stage 4b <c>retinaBench</c> handoff), destroying old handles cleanly before swapping.
    /// </summary>
    public void RebindBackend(IVideoSurfaceBackend? newBackend)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (ReferenceEquals(_backend, newBackend))
        {
            return;
        }

        IVideoSurfaceBackend? oldBackend = _backend;
        int previousThreadId = Volatile.Read(ref _syncSeekThreadId);
        Volatile.Write(ref _syncSeekThreadId, Environment.CurrentManagedThreadId);
        try
        {
            if (oldBackend is not null)
            {
                _slotTable?.MoveAllHandlesToPendingDestroy(this);
                DrainPendingDestroys(oldBackend);
            }

            _backend = newBackend;

            if (oldBackend is null)
            {
                _slotTable?.MarkAllTexturesPurged();
            }
        }
        finally
        {
            Volatile.Write(ref _syncSeekThreadId, previousThreadId);
            if (newBackend is null)
            {
                _ = Interlocked.Exchange(ref _pendingRedrawFlag, 0);
            }
        }

        if (newBackend is not null && _slotTable is { HasAnySlots: true })
        {
            RequestVideoRedraw();
        }
    }

    /// <summary>Purges resident video GPU textures and CoreVideo caches on background / critical memory pressure.</summary>
    public void PurgeVideos(bool aggressive)
    {
        if (_disposed)
        {
            return;
        }

        _backend?.PurgeVideos(aggressive);
        _slotTable?.MarkAllTexturesPurged();
    }

    /// <summary>Notifies all mounted video players that the underlying GPU device was lost or replaced.</summary>
    public void NotifyDeviceLost()
    {
        if (_disposed)
        {
            return;
        }

        if (_backend is not null)
        {
            _slotTable?.MoveAllHandlesToPendingDestroy(this);
            DrainPendingDestroys(_backend);
        }

        _slotTable?.MarkAllTexturesPurged();
    }

    /// <summary>Returns current video VRAM and zero-copy import telemetry from the active backend.</summary>
    public VideoGpuStats GetStats() => _backend is null ? default : _backend.GetVideoStats();

    /// <summary>
    /// Runs post-layout lazy handle creation, <see cref="FrameArena.SetVideoHandle"/> patching (for
    /// both fresh and memoized subtrees), and dirty frame submission for all non-DRM <c>&lt;Video&gt;</c> slots.
    /// </summary>
    public void PrepareVideos(FrameArena arena, VideoSlotTable slotTable, ComponentHost? host = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(slotTable);

        IVideoSurfaceBackend? backend = _backend;
        if (backend is not null)
        {
            DrainPendingDestroys(backend);
        }

        if (backend is null || !slotTable.HasAnySlots)
        {
            _ = Interlocked.Exchange(ref _pendingRedrawFlag, 0);
            return;
        }

        if (Interlocked.Exchange(ref _pendingRedrawFlag, 0) != 0)
        {
            slotTable.MarkAllActiveDirty();
        }

        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        Span<VideoSlotTable.VideoSlot> slots = slotTable.SlotsSpan;
        for (int i = 0; i < slots.Length; i++)
        {
            ref VideoSlotTable.VideoSlot slot = ref slots[i];
            if (!slot.Active || slot.DrmProtected)
            {
                continue;
            }

            if (slot.NodeIndex >= (uint)nodes.Length || nodes[(int)slot.NodeIndex].Kind != ElementKind.Video)
            {
                continue;
            }

            if (slot.Player is null)
            {
                slot.DirtyFrame = false;
                slot.SubmissionRejected = false;
                continue;
            }

            if (!slot.NativeHandle.IsValid)
            {
                slot.NativeHandle = backend.CreateVideo();
                slot.DirtyFrame = true;
                slot.SubmissionRejected = false;
            }

            arena.SetVideoHandle(slot.NodeIndex, slot.NativeHandle);

            if (slot.Controller is not null && slot.Controller.TryConsumePendingSeek(out double seekSec))
            {
                SeekSuppressed(slot.Player, seekSec);
                slot.DirtyFrame = true;
                slot.SubmissionRejected = false;
            }

            if (slot.DirtyFrame || slot.Player.HasNewFrame)
            {
                bool submitted = slot.Player.SubmitLatestFrame(backend, slot.NativeHandle);
                slot.DirtyFrame = false;
                slot.SubmissionRejected = !submitted && slot.Player.HasNewFrame;
            }
        }

        slotTable.DispatchSlotEvents(host);
    }

    /// <summary>
    /// Submits newly decoded frames for mounted non-DRM <c>&lt;Video&gt;</c> slots without running
    /// <c>.ravia</c> <c>Render()</c> or Flexbox relayout (0 B GC).
    /// Returns <c>true</c> if at least one video frame was submitted for cached GPU redraw.
    /// </summary>
    public bool SubmitDirtyVideosOnly(VideoSlotTable slotTable, ComponentHost? host = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(slotTable);

        IVideoSurfaceBackend? backend = _backend;
        if (backend is not null)
        {
            DrainPendingDestroys(backend);
        }

        if (backend is null || !slotTable.HasAnySlots)
        {
            _ = Interlocked.Exchange(ref _pendingRedrawFlag, 0);
            return false;
        }

        bool redrawRequested = Interlocked.Exchange(ref _pendingRedrawFlag, 0) != 0;
        if (redrawRequested)
        {
            slotTable.MarkAllActiveDirty();
        }

        bool submittedAny = false;
        bool mustReport = false;
        Span<VideoSlotTable.VideoSlot> slots = slotTable.SlotsSpan;
        for (int i = 0; i < slots.Length; i++)
        {
            ref VideoSlotTable.VideoSlot slot = ref slots[i];
            slot.SubmittedThisCycle = false;
            if (!slot.Active || slot.Player is null)
            {
                slot.DirtyFrame = false;
                slot.SubmissionRejected = false;
                continue;
            }

            if (slot.Controller is not null && slot.Controller.TryConsumePendingSeek(out double seekSec))
            {
                SeekSuppressed(slot.Player, seekSec);
                slot.DirtyFrame = !slot.DrmProtected;
                slot.SubmissionRejected = false;
                mustReport = true;
            }

            if (slot.DrmProtected)
            {
                slot.DirtyFrame = false;
                slot.SubmissionRejected = false;
                if (redrawRequested && HasTelemetryChanged(in slot))
                {
                    mustReport = true;
                }

                continue;
            }

            if (!slot.NativeHandle.IsValid)
            {
                slot.DirtyFrame = false;
                slot.SubmissionRejected = false;
                continue;
            }

            if (slot.DirtyFrame || (!slot.SubmissionRejected && slot.Player.HasNewFrame))
            {
                slot.DirtyFrame = false;
                if (slot.Player.SubmitLatestFrame(backend, slot.NativeHandle))
                {
                    slot.SubmissionRejected = false;
                    slot.SubmittedThisCycle = true;
                    submittedAny = true;
                }
                else
                {
                    slot.SubmissionRejected = slot.Player.HasNewFrame;
                }

                // A paused or failed player gets no further ticks, so report state, position, or dimension arrivals here.
                mustReport |= HasTelemetryChanged(in slot);
            }
        }

        if (mustReport)
        {
            slotTable.DispatchSlotEvents(host);
        }

        return submittedAny;
    }

    private static bool HasTelemetryChanged(in VideoSlotTable.VideoSlot slot)
    {
        IVideoPlayer player = slot.Player!;
        if (player.State != slot.LastReportedState ||
            player.LastErrorCode != slot.LastReportedErrorCode ||
            (player.VideoWidth != 0 && player.VideoHeight != 0 &&
             (player.VideoWidth != slot.LastReportedWidth || player.VideoHeight != slot.LastReportedHeight)))
        {
            return true;
        }

        double pos = player.PositionSeconds;
        if (slot.EventSlotId != ElementNode.NoEventSlot &&
            double.IsFinite(pos) &&
            (double.IsNegativeInfinity(slot.LastReportedTimeSeconds) ||
             Math.Abs(pos - slot.LastReportedTimeSeconds) >= VideoSlotTable.TimeUpdateIntervalSeconds))
        {
            return true;
        }

        IVideoController? controller = slot.Controller;
        if (controller is null)
        {
            return false;
        }

        double normalizedPos = double.IsFinite(pos) ? Math.Max(0.0, pos) : 0.0;
        double normalizedDur = double.IsFinite(player.DurationSeconds) ? Math.Max(0.0, player.DurationSeconds) : 0.0;
        return player.State != controller.State ||
            normalizedPos != controller.PositionSeconds ||
            normalizedDur != controller.DurationSeconds ||
            player.VideoWidth != controller.VideoWidth ||
            player.VideoHeight != controller.VideoHeight;
    }

    /// <summary>Restores dirty bits if cached GPU presentation transiently failed or invalidated.</summary>
    public void RestoreDirtyAfterFailedRedraw(VideoSlotTable slotTable)
    {
        if (_disposed)
        {
            return;
        }

        Span<VideoSlotTable.VideoSlot> slots = slotTable.SlotsSpan;
        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i].Active && slots[i].SubmittedThisCycle)
            {
                slots[i].DirtyFrame = true;
                slots[i].SubmissionRejected = false;
                slots[i].SubmittedThisCycle = false;
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_backend is not null)
        {
            _slotTable?.MoveAllHandlesToPendingDestroy(this);
            DrainPendingDestroys(_backend);
        }

        _backend = null;
        _slotTable = null;
        _host = null;
        _wakeup = null;
    }

    private void SeekSuppressed(IVideoPlayer player, double positionSeconds)
    {
        Volatile.Write(ref _syncSeekThreadId, Environment.CurrentManagedThreadId);
        try
        {
            player.Seek(positionSeconds);
        }
        finally
        {
            Volatile.Write(ref _syncSeekThreadId, 0);
        }
    }

    private void DrainPendingDestroys(IVideoSurfaceBackend backend)
    {
        for (int i = 0; i < _pendingDestroyCount; i++)
        {
            VideoHandle handle = _pendingDestroys[i];
            if (handle.IsValid)
            {
                backend.DestroyVideo(handle);
            }
        }

        _pendingDestroyCount = 0;
    }
}
