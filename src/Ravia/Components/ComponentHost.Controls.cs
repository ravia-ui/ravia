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
    public ITextMetricsProvider? TextMetrics => _textMetrics;

    /// <inheritdoc />
    public IClipboard? Clipboard => _clipboard;

    /// <summary>True while any spring animation or scroll deceleration/rubber-band animation is active.</summary>
    public bool HasActiveControlAnimations => _animations.HasActiveAnimations || _scrollStates.HasActiveAnimations;

    /// <summary>Attaches platform text metrics and clipboard providers used by desktop <c>&lt;TextInput&gt;</c>.</summary>
    public void AttachPlatformServices(ITextMetricsProvider? textMetrics, IClipboard? clipboard)
    {
        _textMetrics = textMetrics;
        _clipboard = clipboard;
    }

    /// <summary>
    /// Synchronizes post-layout <see cref="FrameArena.ActiveLayoutBoxes"/> back into <see cref="ScrollStates"/>,
    /// <see cref="VirtualizeStates"/>, and <see cref="TextInputStates"/> with 0 B steady-state GC.
    /// </summary>
    public void SyncPostLayoutMetrics(FrameArena arena)
    {
        ArgumentNullException.ThrowIfNull(arena);
        _scrollStates.SyncFromLayout(arena, this, _currentFrame);
        _virtualizeStates.SyncFromLayout(arena, _scrollStates, this, _currentFrame);
        _textInputStates.SyncFromLayout(arena, _currentFrame);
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
    }

    private void ReleaseControlSlotsForComponent(ComponentId ownerId)
    {
        _scrollStates.ReleaseForComponent(ownerId);
        _virtualizeStates.ReleaseForComponent(ownerId);
        _textInputStates.ReleaseForComponent(ownerId);
    }

    private void ClearControlStates()
    {
        _scrollStates.Clear();
        _virtualizeStates.Clear();
        _textInputStates.Clear();
    }
}
