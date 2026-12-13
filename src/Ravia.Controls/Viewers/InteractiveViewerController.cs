namespace Ravia.Controls;

/// <summary>
/// Imperative handle for an <see cref="InteractiveViewer"/> (<c>Controller="@_viewer"</c>): reads the current
/// <see cref="ViewerTransform"/> and queues <see cref="Reset"/>, <see cref="ZoomTo"/> and <see cref="PanBy"/> commands.
/// Commands are fixed-size structs consumed by the viewer on its next render (0 B GC; a full queue drops the oldest).
/// </summary>
public sealed class InteractiveViewerController
{
    private const int Capacity = 8;

    private readonly ViewerCommand[] _queue = new ViewerCommand[Capacity];
    private int _head;
    private int _count;
    private InteractiveViewer? _viewer;

    /// <summary>Transform rendered by the attached viewer in its latest frame (identity before the first render).</summary>
    public ViewerTransform Current { get; internal set; } = ViewerTransform.Identity;

    /// <summary>True while the attached viewer is animating (inertia or an animated zoom/pan).</summary>
    public bool IsAnimating { get; internal set; }

    /// <summary>Number of queued commands not yet consumed by the viewer.</summary>
    public int PendingCommandCount => _count;

    /// <summary>Returns the view to <c>Scale = 1</c> (clamped to the viewer's scale range), centered or clamped.</summary>
    public void Reset(bool animated = true) =>
        Enqueue(new ViewerCommand(ViewerCommandKind.Reset, 1f, 0f, 0f, animated));

    /// <summary>
    /// Zooms to <paramref name="scale"/> keeping the viewport-local point (<paramref name="focalX"/>, <paramref name="focalY"/>)
    /// fixed; pass <see cref="float.NaN"/> for either coordinate to zoom about the viewport center.
    /// </summary>
    public void ZoomTo(float scale, float focalX = float.NaN, float focalY = float.NaN, bool animated = true) =>
        Enqueue(new ViewerCommand(ViewerCommandKind.ZoomTo, scale, focalX, focalY, animated));

    /// <summary>Pans the content by (<paramref name="deltaX"/>, <paramref name="deltaY"/>) logical points (clamped to bounds).</summary>
    public void PanBy(float deltaX, float deltaY, bool animated = true) =>
        Enqueue(new ViewerCommand(ViewerCommandKind.PanBy, 1f, deltaX, deltaY, animated));

    internal void Attach(InteractiveViewer viewer) => _viewer = viewer;

    internal void Detach(InteractiveViewer viewer)
    {
        if (ReferenceEquals(_viewer, viewer))
        {
            _viewer = null;
        }
    }

    internal bool TryDequeue(out ViewerCommand command)
    {
        if (_count == 0)
        {
            command = default;
            return false;
        }

        command = _queue[_head];
        _head = (_head + 1) % Capacity;
        _count--;
        return true;
    }

    private void Enqueue(in ViewerCommand command)
    {
        if (_count == Capacity)
        {
            _head = (_head + 1) % Capacity;
            _count--;
        }

        _queue[(_head + _count) % Capacity] = command;
        _count++;
        _viewer?.RequestRender();
    }
}

/// <summary>Kind of a queued <see cref="InteractiveViewerController"/> command.</summary>
internal enum ViewerCommandKind : byte
{
    None = 0,
    Reset = 1,
    ZoomTo = 2,
    PanBy = 3,
}

/// <summary>Blittable queued viewer command (no managed references).</summary>
internal readonly record struct ViewerCommand(ViewerCommandKind Kind, float Scale, float A, float B, bool Animated);
