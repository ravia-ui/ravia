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
    public AccessibilityMetadataTable AccessibilityMetadata => _accessibilityMetadata;

    /// <inheritdoc />
    public ImageCacheManager? Images => _images;

    /// <summary>Optional host-owned <see cref="GpuViewportManager"/> attached to this host.</summary>
    public GpuViewportManager? Viewports => _viewports;

    /// <inheritdoc />
    public ITextMetricsProvider? TextMetrics => _textMetrics;

    /// <inheritdoc />
    public IRaviaBridge Bridge => _bridge;

    /// <inheritdoc />
    public IClipboard? Clipboard =>
        ReferenceEquals(_bridge.Clipboard, NullClipboard.Instance) ? null : _bridge.Clipboard;

    /// <summary>True while any spring animation or scroll deceleration/rubber-band animation is active.</summary>
    public bool HasActiveControlAnimations => _animations.HasActiveAnimations || _scrollStates.HasActiveAnimations;

    /// <summary>True when at least one <c>&lt;GpuViewport&gt;</c> is mounted or has a deferred handle destruction pending.</summary>
    public bool HasGpuViewports => _viewportSlots.HasAnySlots || (_viewports is { HasPendingHandleDestroys: true });

    /// <summary>True when a mounted <c>&lt;GpuViewport&gt;</c> requested an offscreen redraw, pending cleanup is ready, or a shared backend changed state.</summary>
    public bool HasPendingViewportRedraws =>
        _viewports is { HasPendingRedraws: true } or { HasPendingCleanupRetry: true } or { HasPendingSharedCapacityRetry: true } or { HasPendingSharedPurge: true };

    /// <summary>True when at least one mounted <c>&lt;GpuViewport&gt;</c> has <see cref="IGpuViewport.WantsAnimationTick"/> enabled.</summary>
    public bool HasActiveViewportAnimations => _viewportSlots.HasActiveAnimations;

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
        _ = _images?.DrainEvictionsOnUiThread(this);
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

    /// <summary>
    /// Synchronizes post-layout <see cref="FrameArena.ActiveLayoutBoxes"/> back into <see cref="ScrollStates"/>,
    /// <see cref="VirtualizeStates"/>, <see cref="TextInputStates"/>, and <see cref="ImageSlots"/>,
    /// and drains GPU-evicted image handles with 0 B steady-state GC.
    /// </summary>
    public void SyncPostLayoutMetrics(FrameArena arena)
    {
        ArgumentNullException.ThrowIfNull(arena);
        _scrollStates.SyncFromLayout(arena, this, _currentFrame);
        _virtualizeStates.SyncFromLayout(arena, _scrollStates, this, _currentFrame);
        _textInputStates.SyncFromLayout(arena, _currentFrame, this);
        _imageSlots.SyncFromLayout(arena, this, _currentFrame);
        _ = _images?.DrainEvictionsOnUiThread(this);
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
        _imageSlots.PruneUnvisited(_currentFrame);
        _viewportSlots.PruneUnvisited(_currentFrame);
        _accessibilityMetadata.PruneUnvisited(_currentFrame);
    }

    /// <summary>Advances spring and scroll animations by <paramref name="deltaTimeSeconds"/>.</summary>
    public bool StepControlAnimations(float deltaTimeSeconds)
    {
        bool stepped = _animations.Step(deltaTimeSeconds, this);
        stepped |= _scrollStates.Step(deltaTimeSeconds, this);
        return stepped;
    }

    private void RebaseControlSlotsForComponent(ComponentId ownerId, long nodeDelta)
    {
        _scrollStates.RebaseForComponent(ownerId, nodeDelta, _currentFrame);
        _virtualizeStates.RebaseForComponent(ownerId, nodeDelta, _currentFrame);
        _textInputStates.RebaseForComponent(ownerId, nodeDelta, _currentFrame);
        _imageSlots.RebaseForComponent(ownerId, nodeDelta, _currentFrame);
        _viewportSlots.RebaseForComponent(ownerId, nodeDelta, _currentFrame);
        _accessibilityMetadata.RebaseForComponent(ownerId, nodeDelta, _currentFrame);
    }

    private void ReleaseControlSlotsForComponent(ComponentId ownerId)
    {
        _scrollStates.ReleaseForComponent(ownerId);
        _virtualizeStates.ReleaseForComponent(ownerId);
        _textInputStates.ReleaseForComponent(ownerId);
        _imageSlots.ReleaseForComponent(ownerId);
        _viewportSlots.ReleaseForComponent(ownerId);
        _accessibilityMetadata.ReleaseForComponent(ownerId);
    }

    private void ClearControlStates()
    {
        _scrollStates.Clear();
        _virtualizeStates.Clear();
        _textInputStates.Clear();
        _imageSlots.Clear();
        _viewportSlots.Clear();
        _accessibilityMetadata.Clear();
    }
}
