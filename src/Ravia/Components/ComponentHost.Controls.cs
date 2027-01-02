using Ravia.Bridge;

namespace Ravia;

public sealed partial class ComponentHost
{
    /// <inheritdoc />
    public ScrollStateTable ScrollStates => _scrollStates;

    /// <inheritdoc />
    public VirtualizeStateTable VirtualizeStates => _virtualizeStates;

    /// <inheritdoc />
    public TextInputStateTable TextInputStates => _textInputStates;

    /// <inheritdoc />
    public ImageSlotTable ImageSlots => _imageSlots;

    /// <inheritdoc />
    public GpuViewportSlotTable ViewportSlots => _viewportSlots;

    /// <inheritdoc />
    public VideoSlotTable VideoSlots => _videoSlots;

    /// <inheritdoc />
    public NativeHostSlotTable NativeHostSlots => _nativeHostSlots;

    /// <inheritdoc />
    public AccessibilityMetadataTable AccessibilityMetadata => _accessibilityMetadata;

    /// <summary>Zero-GC frame-pruned context command binding table for typed <see cref="RenderFragment{TContext}"/> events.</summary>
    public ContextCommandTable ContextCommands => _contextCommands;

    /// <summary>Zero-GC, zero-boxing frame-pruned table for captured-key event lambda arguments.</summary>
    public KeyedEventTable KeyedEvents => _keyedEvents;

    /// <inheritdoc />
    public GestureTargetTable GestureTargets => _gestureTargets;

    /// <inheritdoc />
    public DragSessionManager DragSession => _dragSession;

    /// <inheritdoc />
    public ShortcutScopeTable ShortcutScopes => _shortcutScopes;

    /// <inheritdoc />
    public KeyModifiers HeldModifiers => _heldModifiers;

    /// <inheritdoc />
    public void RegisterModifierObserver(ComponentId ownerId, IModifierObserver observer) =>
        _modifierObservers.Register(ownerId, observer);

    /// <inheritdoc />
    public void UnregisterModifierObserver(ComponentId ownerId, IModifierObserver observer) =>
        _modifierObservers.Unregister(ownerId, observer);

    /// <summary>Updates the host's live held keyboard modifiers and notifies registered <see cref="IModifierObserver"/>s if changed (0 B GC).</summary>
    public bool SetHeldModifiers(KeyModifiers modifiers)
    {
        if (_heldModifiers == modifiers)
        {
            return false;
        }

        _heldModifiers = modifiers;
        _modifierObservers.Notify(modifiers);
        return true;
    }

    /// <inheritdoc />
    public void RegisterBackHandler(ComponentId ownerId, IBackHandler handler) =>
        _backHandlers.Register(ownerId, handler);

    /// <inheritdoc />
    public void UnregisterBackHandler(ComponentId ownerId, IBackHandler handler) =>
        _backHandlers.Unregister(ownerId, handler);

    /// <inheritdoc />
    public void RegisterEdgePanHandler(ComponentId ownerId, IEdgePanHandler handler) =>
        _edgePanHandlers.Register(ownerId, handler);

    /// <inheritdoc />
    public void UnregisterEdgePanHandler(ComponentId ownerId, IEdgePanHandler handler) =>
        _edgePanHandlers.Unregister(ownerId, handler);

    /// <inheritdoc />
    public bool CanHandleBack(bool isEscape = false) => _backHandlers.CanHandle(isEscape, this);

    /// <summary>Dispatches Back or Escape through mounted <see cref="IBackHandler"/>s in LIFO order (0 B GC).</summary>
    public bool TryHandleBack(bool isEscape = false) => _backHandlers.TryHandle(isEscape, this);

    /// <summary>Finds the topmost registered <see cref="IEdgePanHandler"/> accepting (<paramref name="logicalX"/>, <paramref name="logicalY"/>).</summary>
    internal IEdgePanHandler? TryFindEdgePanHandler(float logicalX, float logicalY) =>
        _edgePanHandlers.TryFindAt(logicalX, logicalY, this);

    /// <summary>Returns <c>true</c> if <paramref name="handler"/> is still registered on a live mounted component.</summary>
    internal bool IsEdgePanHandlerRegistered(IEdgePanHandler handler) =>
        _edgePanHandlers.Contains(handler);

    /// <inheritdoc />
    public void RegisterHorizontalPanHandler(ComponentId ownerId, IHorizontalPanHandler handler) =>
        _horizontalPanHandlers.Register(ownerId, handler);

    /// <inheritdoc />
    public void UnregisterHorizontalPanHandler(ComponentId ownerId, IHorizontalPanHandler handler) =>
        _horizontalPanHandlers.Unregister(ownerId, handler);

    /// <summary>Finds the topmost registered <see cref="IHorizontalPanHandler"/> accepting (<paramref name="logicalX"/>, <paramref name="logicalY"/>).</summary>
    internal IHorizontalPanHandler? TryFindHorizontalPanHandler(FrameArena arena, float logicalX, float logicalY) =>
        _horizontalPanHandlers.TryFindAt(arena, logicalX, logicalY, this);

    internal bool IsHorizontalPanHandlerRegistered(IHorizontalPanHandler handler) =>
        _horizontalPanHandlers.Contains(handler);

    /// <inheritdoc />
    public void NotifyViewportSizeRead()
    {
        int slot = _currentRenderingSlot;
        if (slot > 0 && slot <= _allocatedSlots && _entries[slot].IsActive)
        {
            _entries[slot].ReadsViewportSize = true;
        }
    }

    /// <inheritdoc />
    public void NotifyBreakpointRead()
    {
        int slot = _currentRenderingSlot;
        if (slot > 0 && slot <= _allocatedSlots && _entries[slot].IsActive)
        {
            _entries[slot].ReadsBreakpoint = true;
        }
    }

    /// <inheritdoc />
    public CascadingValueScope<T> PushCascadingValue<T>(
        ComponentId ownerId,
        uint callSiteId,
        uint stableKey,
        in T value,
        string? name = null,
        bool isFixed = false)
    {
        CascadingSlotStack<T> stack = _cascadingContext.Push(
            ownerId,
            callSiteId,
            stableKey,
            in value,
            name,
            isFixed,
            _currentFrame);
        return new CascadingValueScope<T>(stack);
    }

    /// <inheritdoc />
    public bool TryReadCascadingValue<T>(string? name, out T value)
    {
        bool found = _cascadingContext.TryRead(name, out value, out int slotKey);
        int slot = _currentRenderingSlot;
        if (slot > 0 && slot <= _allocatedSlots && _entries[slot].IsActive)
        {
            _entries[slot].CascadingMask |= CascadingContextStore.SlotKeyToBit(slotKey);
            if (CascadingTypeSlot<T>.IsLocalization)
            {
                _entries[slot].ReadsLocalization = true;
            }
        }

        return found;
    }

    /// <inheritdoc />
    public void BindKeyedEvent<TArg>(
        ComponentId ownerId,
        uint stableKey,
        ushort slotId,
        UiEventKind kind,
        TArg arg,
        KeyedEventThunk<TArg> thunk) =>
        _keyedEvents.Bind(ownerId, stableKey, slotId, kind, arg, thunk, _currentFrame);

    /// <inheritdoc />
    public bool TryInvokeKeyedEvent(ComponentId ownerId, object ownerInstance, ushort slotId, in UiEvent e) =>
        _keyedEvents.TryInvoke(ownerId, ownerInstance, slotId, in e);

    /// <summary>True when at least one mounted component registered a post-layout size waiter.</summary>
    public bool HasPendingLayoutSettleWaiters => _layoutSettleWaiters.HasAnyWaiters;

    /// <summary>True when at least one mounted layout-settle waiter has not yet received its initial measured box.</summary>
    public bool HasUnsettledLayoutWaiters => _layoutSettleWaiters.HasUnsettledWaiters;

    /// <summary>
    /// Evaluates registered post-layout settle waiters against <paramref name="arena"/>'s fresh
    /// <see cref="LayoutBox"/>es and returns <c>true</c> if any owning component was dirtied (0 B GC).
    /// </summary>
    public bool SyncLayoutSettleWaiters(FrameArena arena)
    {
        ArgumentNullException.ThrowIfNull(arena);
        return _layoutSettleWaiters.Evaluate(arena, this, _currentFrame);
    }

    /// <inheritdoc />
    public void BindContextCommand(
        ComponentId ownerId,
        uint stableKey,
        ushort slotId,
        UiEventKind kind,
        UiCommand command) =>
        _contextCommands.Bind(ownerId, stableKey, slotId, kind, command, _currentFrame);

    /// <inheritdoc />
    public bool TryInvokeContextCommand(ComponentId ownerId, ushort slotId, in UiEvent e)
    {
        if (!_contextCommands.TryResolve(ownerId, e.StableKey, slotId, e.Kind, out UiCommand cmd) || !cmd.IsValid)
        {
            return false;
        }

        return DispatchEvent(cmd.Target, cmd.SlotId, in e);
    }

    /// <inheritdoc />
    public void RegisterLayoutSettleWaiter(
        ComponentId ownerId,
        uint nodeIndex,
        float expectedWidth,
        float expectedHeight,
        uint stableKey = 0u) =>
        _layoutSettleWaiters.Register(ownerId, nodeIndex, expectedWidth, expectedHeight, _currentFrame, stableKey);

    /// <inheritdoc />
    public bool TryGetSettledLayoutSize(ComponentId ownerId, out float width, out float height, uint stableKey = 0u) =>
        _layoutSettleWaiters.TryGetActualSize(ownerId, out width, out height, stableKey);

    /// <inheritdoc />
    public bool TryGetSettledLayoutBox(ComponentId ownerId, out LayoutBox box, uint stableKey = 0u) =>
        _layoutSettleWaiters.TryGetActualBox(ownerId, out box, stableKey);

    /// <summary>Returns <c>true</c> when <paramref name="nodeIndex"/> registered a layout settle waiter in the current frame.</summary>
    public bool HasLayoutSettleWaiterForNode(uint nodeIndex) =>
        _layoutSettleWaiters.HasWaiterForNode(nodeIndex, _currentFrame);

    /// <summary>
    /// Feeds a browser-measured DOM <see cref="LayoutBox"/> into a registered layout settle waiter,
    /// marking <paramref name="ownerId"/> dirty when position or size changed beyond the settle epsilon (0 B GC).
    /// </summary>
    public bool UpdateSettledLayoutBox(ComponentId ownerId, uint stableKey, in LayoutBox box) =>
        _layoutSettleWaiters.UpdateActualBox(ownerId, stableKey, in box, this);

    /// <inheritdoc />
    public ImageCacheManager? Images => _images;

    /// <summary>Optional host-owned <see cref="GpuViewportManager"/> attached to this host.</summary>
    public GpuViewportManager? Viewports => _viewports;

    /// <summary>Optional host-owned <see cref="VideoManager"/> attached to this host.</summary>
    public VideoManager? Videos => _videos;

    /// <summary>Optional host-owned <see cref="NativeHostManager"/> attached to this host.</summary>
    public NativeHostManager? NativeHosts => _nativeHosts;

    /// <inheritdoc />
    public ITextMetricsProvider? TextMetrics => _textMetrics;

    /// <inheritdoc />
    public IRaviaBridge Bridge => _bridge;

    /// <inheritdoc />
    public IClipboard? Clipboard =>
        ReferenceEquals(_bridge.Clipboard, NullClipboard.Instance) ? null : _bridge.Clipboard;

    /// <summary>True while any spring animation, FLIP layout glide, scroll deceleration/rubber-band/auto-scroll animation, or ripple animation is active.</summary>
    public bool HasActiveControlAnimations =>
        _animations.HasActiveAnimations || _flipLayouts.HasActiveAnimations || _scrollStates.HasActiveAnimations || _ripples.HasActiveRipples;

    /// <summary>True when at least one <c>transition-layout</c> FLIP slot is tracked (including stale slots awaiting committed-frame pruning).</summary>
    public bool HasAnyFlipLayoutTargets => _flipLayouts.HasAnyTargets;

    /// <summary>True when at least one <c>transition-layout</c> FLIP target was emitted or rebased on the current frame.</summary>
    public bool HasCurrentFrameFlipLayoutTargets => _flipLayouts.HasCurrentFrameTargets(_currentFrame);

    /// <summary>
    /// Prunes stale FLIP slots once per committed frame and, when <paramref name="hasFreshLayout"/> is
    /// <c>true</c>, composes inverted GPU translates onto <paramref name="arena"/>'s fresh
    /// <see cref="FrameArena.ActiveLayoutBoxes"/> before GPU submission (0 B GC).
    /// Pass <paramref name="snapToLayout"/> = <c>true</c> on viewport/safe-area resize frames so elements
    /// track live window resizing 1:1 without freezing or lagging.
    /// </summary>
    public void ApplyPostLayoutFlip(FrameArena arena, bool hasFreshLayout = true, bool snapToLayout = false)
    {
        ArgumentNullException.ThrowIfNull(arena);
        _flipLayouts.PruneUnvisited(_currentFrame);
        if (hasFreshLayout && _flipLayouts.HasAnyTargets)
        {
            _flipLayouts.EvaluateAndPatch(arena, _currentFrame, snapToLayout);
        }
    }

    /// <summary>True when at least one <c>&lt;GpuViewport&gt;</c> is mounted or has a deferred handle destruction pending.</summary>
    public bool HasGpuViewports => _viewportSlots.HasAnySlots || (_viewports is { HasPendingHandleDestroys: true });

    /// <summary>True when a mounted <c>&lt;GpuViewport&gt;</c> requested an offscreen redraw, pending cleanup is ready, or a shared backend changed state.</summary>
    public bool HasPendingViewportRedraws =>
        _viewports is { HasPendingRedraws: true } or { HasPendingCleanupRetry: true } or { HasPendingSharedCapacityRetry: true } or { HasPendingSharedPurge: true };

    /// <summary>True when at least one mounted <c>&lt;GpuViewport&gt;</c> has <see cref="IGpuViewport.WantsAnimationTick"/> enabled.</summary>
    public bool HasActiveViewportAnimations => _viewportSlots.HasActiveAnimations;

    /// <summary>True when at least one <c>&lt;Video&gt;</c> is mounted or has pending handle cleanup.</summary>
    public bool HasVideos => _videoSlots.HasAnySlots || (_videos is { HasPendingHandleDestroys: true });

    /// <summary>True when a mounted <c>&lt;Video&gt;</c> has a new frame ready for zero-relayout presentation.</summary>
    public bool HasPendingVideoRedraws => (_videos is { HasPendingRedraws: true }) || _videoSlots.HasDirtyFrames;

    /// <summary>True when at least one active non-DRM <c>&lt;Video&gt;</c> slot still requires native handle creation via <see cref="PrepareVideos"/>.</summary>
    public bool HasVideosNeedingPrepare => _videoSlots.HasSlotsMissingNativeHandle;

    /// <summary>True when at least one mounted <c>&lt;Video&gt;</c> is actively playing and requests vsync ticks.</summary>
    public bool HasActiveVideoPlayback => _videoSlots.HasActivePlayback;

    /// <summary>True when at least one <c>&lt;NativeHost&gt;</c> (or DRM <c>&lt;Video&gt;</c>) slot is mounted or pending detach.</summary>
    public bool HasNativeHosts => _nativeHostSlots.HasAnySlots || (_nativeHosts is { HasPendingDetaches: true });

    /// <summary>True when at least one <c>&lt;NativeHost&gt;</c> slot is visible and requires transparent swapchain compositing.</summary>
    public bool HasVisibleNativeHosts => _nativeHostSlots.HasVisibleSlots;

    /// <summary>Attaches a host-owned <see cref="VideoManager"/> (or detaches when <c>null</c>).</summary>
    public void AttachVideoManager(VideoManager? videos)
    {
        if (ReferenceEquals(_videos, videos))
        {
            return;
        }

        VideoManager? previous = _videos;
        previous?.BindSlotTable(null, null);
        _videoSlots.AttachManager(videos);
        previous?.SetWakeup(null);
        _videos = videos;
        _videos?.BindSlotTable(_videoSlots, this);
        _videos?.SetWakeup(_crossThreadWakeup);
        if (videos?.PlayerFactory is not null && _videoSlots.HasSlotsNeedingPlayer)
        {
            _videoSlots.MarkOwnersNeedingPlayerDirty(this);
            videos.RequestVideoRedraw();
        }
    }

    /// <summary>Attaches a host-owned <see cref="NativeHostManager"/> (or detaches when <c>null</c>).</summary>
    public void AttachNativeHostManager(NativeHostManager? nativeHosts)
    {
        if (ReferenceEquals(_nativeHosts, nativeHosts))
        {
            return;
        }

        NativeHostManager? previous = _nativeHosts;
        previous?.BindSlotTable(null);
        _nativeHostSlots.AttachManager(nativeHosts);
        _nativeHosts = nativeHosts;
        _nativeHosts?.BindSlotTable(_nativeHostSlots);
        if (_systemMaterialProvider is not null && _rootId.IsValid)
        {
            MarkComponentDirty(_rootId);
        }
    }

    /// <summary>Advances playing <c>&lt;Video&gt;</c> slots without dirtying UI layout (0 B GC).</summary>
    public bool TickVideos(float deltaTimeSeconds) => _videoSlots.TickAll(deltaTimeSeconds, this);

    /// <summary>Prepares non-DRM <c>&lt;Video&gt;</c> GPU handles and patches <paramref name="arena"/> post-layout.</summary>
    public void PrepareVideos(FrameArena arena) => _videos?.PrepareVideos(arena, _videoSlots, this);

    /// <summary>Submits newly decoded video frames without running <c>.ravia</c> <c>Render()</c> or Flexbox relayout.</summary>
    public bool SubmitDirtyVideosOnly() => _videos is not null && _videos.SubmitDirtyVideosOnly(_videoSlots, this);

    /// <summary>Restores video dirty bits if cached presentation transiently failed or invalidated.</summary>
    public void RestoreVideoDirtyAfterFailedRedraw() => _videos?.RestoreDirtyAfterFailedRedraw(_videoSlots);

    /// <summary>Purges resident video GPU textures and CoreVideo caches on mobile background / critical memory pressure.</summary>
    public void PurgeVideos(bool aggressive) => _videos?.PurgeVideos(aggressive);

    /// <summary>Notifies mounted video players that the underlying GPU device was lost or replaced.</summary>
    public void NotifyVideoDeviceLost() => _videos?.NotifyDeviceLost();

    /// <summary>Synchronizes post-layout <c>&lt;NativeHost&gt;</c> underlay geometry and returns whether transparent swapchain mode is required.</summary>
    public bool SyncNativeHosts(FrameArena arena, bool hostVisible = true) =>
        _nativeHosts is not null && _nativeHosts.SyncFromLayout(arena, _nativeHostSlots, hostVisible);

    /// <summary>Hides all mounted <c>&lt;NativeHost&gt;</c> underlays immediately (mobile background / surface suspend).</summary>
    public void HideNativeHosts() => _nativeHosts?.HideAll(_nativeHostSlots);

    /// <summary>True when background image decodes are waiting to be staged on the UI thread.</summary>
    public bool HasPendingImageCompletions => _images is not null && _images.HasPendingCompletions;

    /// <summary>Attaches a host-owned <see cref="GpuViewportManager"/> (or detaches when <c>null</c>).</summary>
    public void AttachViewportManager(GpuViewportManager? viewports)
    {
        if (ReferenceEquals(_viewports, viewports))
        {
            return;
        }

        GpuViewportManager? previous = _viewports;
        _viewportSlots.AttachManager(viewports);
        previous?.SetWakeup(null);
        _viewports = viewports;
        _viewports?.SetWakeup(_crossThreadWakeup);
    }

    /// <summary>Advances active <c>&lt;GpuViewport&gt;</c> animations without dirtying UI layout.</summary>
    public bool TickGpuViewports(float deltaTimeSeconds) => _viewportSlots.TickAll(deltaTimeSeconds);

    /// <summary>Sizes and executes dirty offscreen <c>&lt;GpuViewport&gt;</c> passes post-layout and patches <paramref name="arena"/> handles.</summary>
    public void PrepareGpuViewports(FrameArena arena) => _viewports?.PrepareViewports(arena, _viewportSlots);

    /// <summary>Executes offscreen passes strictly for dirty viewports at existing physical dimensions (0 relayouts, 0 B GC).</summary>
    public bool RenderDirtyGpuViewportsOnly() => _viewports is not null && _viewports.RenderDirtyViewportsOnly(_viewportSlots);

    /// <summary>Restores dirty viewport bits if cached presentation failed transiently.</summary>
    public void RestoreViewportDirtyAfterFailedRedraw() => _viewports?.RestoreDirtyAfterFailedRedraw(_viewportSlots);

    /// <summary>Purges allocated offscreen viewport textures on mobile background / critical memory pressure.</summary>
    public void PurgeGpuViewports(bool aggressive) => _viewports?.PurgeTextures(aggressive);

    /// <summary>Notifies all mounted viewports that the underlying GPU device was lost or replaced.</summary>
    public void NotifyGpuDeviceLost() => _viewports?.NotifyDeviceLost();

    /// <summary>Attaches a zero-reflection <see cref="IRaviaBridge"/> service container owned by the host.</summary>
    public void AttachBridge(IRaviaBridge? bridge)
    {
        _bridge = bridge ?? RaviaBridgeServices.Empty;
        _hasExplicitBridge = bridge is not null;
    }

    /// <summary>Attaches platform text metrics, clipboard, and optional bounded image cache services.</summary>
    public void AttachPlatformServices(
        ITextMetricsProvider? textMetrics,
        IClipboard? clipboard,
        ImageCacheManager? images = null)
    {
        _textMetrics = textMetrics;
        if (!_hasExplicitBridge)
        {
            _bridge = clipboard is not null
                ? RaviaBridgeServices.WithClipboard(clipboard)
                : RaviaBridgeServices.Empty;
        }

        if (!ReferenceEquals(_images, images))
        {
            if (images is not null && !images.TryAttachHost(this))
            {
                throw new InvalidOperationException(
                    "An ImageCacheManager is already attached to another ComponentHost. " +
                    "Use one ImageCacheManager per ComponentHost and RaviaGpuContext.");
            }

            _images?.DetachHost(this);
            _images = images;
        }

        _images?.SetWakeup(_crossThreadWakeup);
    }

    /// <inheritdoc />
    public void TrimImageCache(bool aggressive = false)
    {
        _images?.TrimGpuCache(aggressive);
        if (_images is not null && _images.DrainEvictionsOnUiThread(this) > 0)
        {
            // G24: Evictions discovered during GPU render/resolve_and_pin dirty subscribers
            // after the frame was presented — wake the demand-driven host loop immediately
            // so re-staging occurs on the next frame instead of waiting for user input.
            _crossThreadWakeup?.Invoke();
        }
        if (aggressive && _rootId.IsValid)
        {
            MarkComponentDirty(_rootId);
        }
    }

    /// <summary>
    /// Drains completed off-thread image decodes on the UI thread, stages them into the native
    /// context, and dispatches <see cref="UiEventKind.ImageLoad"/> / <see cref="UiEventKind.ImageError"/>.
    /// </summary>
    public bool DrainImageCompletions(bool dispatchStatusEvents = true) =>
        _images is not null && _images.DrainCompletionsOnUiThread(this, dispatchStatusEvents);

    private FrameArena? _lastLaidOutArena;

    /// <inheritdoc />
    public bool TryGetActiveLayoutBox(ComponentId ownerId, uint stableKey, ref uint nodeIndexHint, out LayoutBox box)
    {
        box = default;
        if (!ownerId.IsValid || stableKey == 0 || _lastLaidOutArena is not { } arena || arena.IsDisposed)
        {
            return false;
        }

        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        if (nodeIndexHint < (uint)nodes.Length && nodeIndexHint < (uint)boxes.Length)
        {
            ref readonly ElementNode hinted = ref nodes[(int)nodeIndexHint];
            if (hinted.ComponentId == ownerId.Value && hinted.StableKey == stableKey)
            {
                box = boxes[(int)nodeIndexHint];
                return true;
            }
        }

        if (HitTester.TryFindNodeByKey(nodes, arena.RootNodeIndex, ownerId.Value, stableKey, out HitTestMatch match) &&
            match.NodeIndex < (uint)boxes.Length)
        {
            nodeIndexHint = match.NodeIndex;
            box = boxes[(int)match.NodeIndex];
            return true;
        }

        return false;
    }

    /// <summary>
    /// Synchronizes post-layout <see cref="FrameArena.ActiveLayoutBoxes"/> back into <see cref="ScrollStates"/>,
    /// <see cref="VirtualizeStates"/>, <see cref="TextInputStates"/>, and <see cref="ImageSlots"/>,
    /// and drains GPU-evicted image handles with 0 B steady-state GC.
    /// </summary>
    public void SyncPostLayoutMetrics(FrameArena arena)
    {
        ArgumentNullException.ThrowIfNull(arena);
        _lastLaidOutArena = arena;
        _scrollStates.SyncFromLayout(arena, this, _currentFrame);
        _virtualizeStates.SyncFromLayout(arena, _scrollStates, this, _currentFrame);
        _textInputStates.SyncFromLayout(arena, _currentFrame, this);
        _imageSlots.SyncFromLayout(arena, this, _currentFrame);
        _ = _layoutSettleWaiters.Evaluate(arena, this, _currentFrame);
        _dragSession.CancelIfSourceMissing(arena, this);
        if (_images is not null && _images.DrainEvictionsOnUiThread(this) > 0)
        {
            // G24: Evictions discovered during GPU render/resolve_and_pin dirty subscribers
            // after the frame was presented — wake the demand-driven host loop immediately
            // so re-staging occurs on the next frame instead of waiting for user input.
            _crossThreadWakeup?.Invoke();
        }
    }

    private void PruneUnvisitedControlSlots()
    {
        if (_currentFrame == 0)
        {
            return;
        }

        _scrollStates.PruneUnvisited(_currentFrame);
        _virtualizeStates.PruneUnvisited(_currentFrame);
        _textInputStates.PruneUnvisited(_currentFrame);
        _selectionAreas.PruneUnvisited(_currentFrame);
        _imageSlots.PruneUnvisited(_currentFrame);
        _viewportSlots.PruneUnvisited(_currentFrame);
        _videoSlots.PruneUnvisited(_currentFrame);
        _nativeHostSlots.PruneUnvisited(_currentFrame);
        _accessibilityMetadata.PruneUnvisited(_currentFrame);
        _contextCommands.PruneUnvisited(_currentFrame);
        _keyedEvents.PruneUnvisited(_currentFrame);
        _cascadingContext.PruneUnvisited(_currentFrame);
        _layoutSettleWaiters.PruneUnvisited(_currentFrame);
        _gestureTargets.PruneUnvisited(_currentFrame);
        _dragSession.PruneUnvisited(_currentFrame);
        _shortcutScopes.PruneUnvisited(_currentFrame);
        _animations.PruneUnvisited(_currentFrame);
        DropRoutes(prune: true);
    }

    /// <summary>Advances spring, FLIP layout, scroll, and SDF tap-ripple animations by <paramref name="deltaTimeSeconds"/>.</summary>
    public bool StepControlAnimations(float deltaTimeSeconds)
    {
        bool stepped = _animations.Step(deltaTimeSeconds, this);
        stepped |= _flipLayouts.Step(deltaTimeSeconds, this);
        stepped |= _scrollStates.Step(deltaTimeSeconds, this);
        stepped |= _ripples.Step(deltaTimeSeconds, this);
        return stepped;
    }

    private void RebaseControlSlotsForComponent(ComponentId ownerId, long nodeDelta, in HeroRouteContext heroRoute)
    {
        _scrollStates.RebaseForComponent(ownerId, nodeDelta, _currentFrame);
        _virtualizeStates.RebaseForComponent(ownerId, nodeDelta, _currentFrame);
        _textInputStates.RebaseForComponent(ownerId, nodeDelta, _currentFrame);
        _selectionAreas.RebaseForComponent(ownerId, nodeDelta, _currentFrame);
        _imageSlots.RebaseForComponent(ownerId, nodeDelta, _currentFrame);
        _viewportSlots.RebaseForComponent(ownerId, nodeDelta, _currentFrame);
        _videoSlots.RebaseForComponent(ownerId, nodeDelta, _currentFrame);
        _nativeHostSlots.RebaseForComponent(ownerId, nodeDelta, _currentFrame);
        _accessibilityMetadata.RebaseForComponent(ownerId, nodeDelta, _currentFrame);
        _contextCommands.TouchForComponent(ownerId, _currentFrame);
        _keyedEvents.TouchForComponent(ownerId, _currentFrame);
        _cascadingContext.TouchForComponent(ownerId, _currentFrame);
        _layoutSettleWaiters.RebaseForComponent(ownerId, nodeDelta, _currentFrame);
        for (var r = Routes; r != null; r = r.Next)
        {
            if (r.Owner.Value != ownerId.Value) continue;
            r.Node = (uint)(r.Node + nodeDelta);
            r.Frame = CurrentFrame;
        }
        _gestureTargets.RebaseForComponent(ownerId.Value, nodeDelta, _currentFrame);
        _dragSession.TouchForComponent(ownerId.Value, _currentFrame);
        _shortcutScopes.RebaseForComponent(ownerId.Value, nodeDelta, _currentFrame);
        _flipLayouts.RebaseForComponent(ownerId, nodeDelta, _currentFrame);
        _heroFlights.RebaseForComponent(ownerId, nodeDelta, in heroRoute, _currentFrame);
        _animations.TouchForComponent(ownerId, _currentFrame);
    }

    private void ReleaseControlSlotsForComponent(ComponentId ownerId)
    {
        _scrollStates.ReleaseForComponent(ownerId);
        _virtualizeStates.ReleaseForComponent(ownerId);
        _textInputStates.ReleaseForComponent(ownerId);
        _selectionAreas.ReleaseForComponent(ownerId);
        _imageSlots.ReleaseForComponent(ownerId);
        _viewportSlots.ReleaseForComponent(ownerId);
        _videoSlots.ReleaseForComponent(ownerId);
        _nativeHostSlots.ReleaseForComponent(ownerId);
        _accessibilityMetadata.ReleaseForComponent(ownerId);
        _contextCommands.ReleaseForComponent(ownerId);
        _keyedEvents.ReleaseForComponent(ownerId);
        _cascadingContext.ReleaseForComponent(ownerId);
        _layoutSettleWaiters.ReleaseForComponent(ownerId);
        _ripples.RemoveComponent(ownerId);
        _flipLayouts.ReleaseForComponent(ownerId);
        _heroFlights.ReleaseForComponent(ownerId);
        _backHandlers.ReleaseForComponent(ownerId);
        _edgePanHandlers.ReleaseForComponent(ownerId);
        _horizontalPanHandlers.ReleaseForComponent(ownerId);
        _gestureTargets.ReleaseForComponent(ownerId.Value);
        _dragSession.ReleaseForComponent(ownerId.Value, this);
        _shortcutScopes.ReleaseForComponent(ownerId.Value);
        _modifierObservers.ReleaseForComponent(ownerId);
        DropRoutes(ownerId.Value);
    }

    /// <summary>Clears all per-control state tables (used by offscreen/test teardown).</summary>
    public void ClearControlStates()
    {
        _scrollStates.Clear();
        _virtualizeStates.Clear();
        _textInputStates.Clear();
        _selectionAreas.Clear();
        _imageSlots.Clear();
        _viewportSlots.Clear();
        _videoSlots.Clear();
        _nativeHostSlots.Clear();
        _accessibilityMetadata.Clear();
        _contextCommands.Clear();
        _keyedEvents.Clear();
        _cascadingContext.Clear();
        _layoutSettleWaiters.Clear();
        _backHandlers.Clear();
        _edgePanHandlers.Clear();
        _horizontalPanHandlers.Clear();
        _gestureTargets.Clear();
        _dragSession.Clear();
        _shortcutScopes.Clear();
        _modifierObservers.Clear();
        _flipLayouts.Clear();
        _heldModifiers = KeyModifiers.None;
        DropRoutes();
    }
}
