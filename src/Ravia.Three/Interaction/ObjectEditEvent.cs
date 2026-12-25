namespace Ravia.Three;

/// <summary>What <c>&lt;TransformControls&gt;</c> and <c>&lt;DragControls&gt;</c> report when an edit starts, changes the object or ends.</summary>
public readonly struct ObjectEditEvent
{
    internal ObjectEditEvent(Object3D target, bool cancelled)
    {
        Object = target;
        Cancelled = cancelled;
    }

    /// <summary>The object being edited.</summary>
    public Object3D Object { get; }

    /// <summary>
    /// True when the edit was abandoned (Escape, Back, a second finger, a lost window or an unmounted control). The object is
    /// already back where it was when the edit started.
    /// </summary>
    public bool Cancelled { get; }
}
