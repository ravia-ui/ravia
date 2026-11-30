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
    public AccessibilityMetadataTable AccessibilityMetadata => _accessibilityMetadata;

    /// <inheritdoc />
    public ImageCacheManager? Images => _images;

    /// <inheritdoc />
    public ITextMetricsProvider? TextMetrics => _textMetrics;

    /// <inheritdoc />
    public IRaviaBridge Bridge => _bridge;

    /// <inheritdoc />
    public IClipboard? Clipboard =>
        ReferenceEquals(_bridge.Clipboard, NullClipboard.Instance) ? null : _bridge.Clipboard;

    /// <summary>True while any spring animation or scroll deceleration/rubber-band animation is active.</summary>
    public bool HasActiveControlAnimations => _animations.HasActiveAnimations || _scrollStates.HasActiveAnimations;

    /// <summary>True when background image decodes are waiting to be staged on the UI thread.</summary>
    public bool HasPendingImageCompletions => _images is not null && _images.HasPendingCompletions;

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

        _images = images;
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
        _accessibilityMetadata.RebaseForComponent(ownerId, nodeDelta, _currentFrame);
    }

    private void ReleaseControlSlotsForComponent(ComponentId ownerId)
    {
        _scrollStates.ReleaseForComponent(ownerId);
        _virtualizeStates.ReleaseForComponent(ownerId);
        _textInputStates.ReleaseForComponent(ownerId);
        _imageSlots.ReleaseForComponent(ownerId);
        _accessibilityMetadata.ReleaseForComponent(ownerId);
    }

    private void ClearControlStates()
    {
        _scrollStates.Clear();
        _virtualizeStates.Clear();
        _textInputStates.Clear();
        _imageSlots.Clear();
        _accessibilityMetadata.Clear();
    }
}
