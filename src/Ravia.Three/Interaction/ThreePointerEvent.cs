namespace Ravia.Three;

internal enum PointerAction { Click, DoubleClick, ContextMenu, PointerDown, PointerUp, PointerMove, PointerOver, PointerOut, PointerEnter, PointerLeave, PointerCancel, Wheel }

internal readonly record struct PointerHandlers(RaviaCallback<ThreePointerEvent> Click,
    RaviaCallback<ThreePointerEvent> DoubleClick,
    RaviaCallback<ThreePointerEvent> ContextMenu,
    RaviaCallback<ThreePointerEvent> PointerDown,
    RaviaCallback<ThreePointerEvent> PointerUp,
    RaviaCallback<ThreePointerEvent> PointerMove,
    RaviaCallback<ThreePointerEvent> PointerOver,
    RaviaCallback<ThreePointerEvent> PointerOut,
    RaviaCallback<ThreePointerEvent> PointerEnter,
    RaviaCallback<ThreePointerEvent> PointerLeave,
    RaviaCallback<ThreePointerEvent> PointerCancel,
    RaviaCallback<ThreePointerEvent> Wheel)
{
    internal bool Any => Click.HasValue ||
        DoubleClick.HasValue ||
        ContextMenu.HasValue ||
        PointerDown.HasValue ||
        PointerUp.HasValue ||
        PointerMove.HasValue ||
        PointerOver.HasValue ||
        PointerOut.HasValue ||
        PointerEnter.HasValue ||
        PointerLeave.HasValue ||
        PointerCancel.HasValue ||
        Wheel.HasValue;
    internal RaviaCallback<ThreePointerEvent> Get(PointerAction kind) => kind switch
    {
        PointerAction.Click => Click,
        PointerAction.DoubleClick => DoubleClick,
        PointerAction.ContextMenu => ContextMenu,
        PointerAction.PointerDown => PointerDown,
        PointerAction.PointerUp => PointerUp,
        PointerAction.PointerMove => PointerMove,
        PointerAction.PointerOver => PointerOver,
        PointerAction.PointerOut => PointerOut,
        PointerAction.PointerEnter => PointerEnter,
        PointerAction.PointerLeave => PointerLeave,
        PointerAction.PointerCancel => PointerCancel,
        PointerAction.Wheel => Wheel,
        _ => default
    };
}

/// <summary>Value snapshot. Dispatch methods are valid only inside this callback.</summary>
public readonly struct ThreePointerEvent
{
    private readonly PointerDispatcher _dispatcher;
    private readonly long _epoch;
    private readonly ViewInput _input;
    private readonly Intersection _hit;

    internal ThreePointerEvent(PointerDispatcher dispatcher, long epoch, in ViewInput input,
        in Intersection hit, Object3D recipient, bool current, bool keyboard = false)
    {
        _dispatcher = dispatcher;
        _epoch = epoch;
        _input = input;
        _hit = hit;
        EventObject = recipient;
        HasIntersection = current;
        IsKeyboard = keyboard;
    }

    /// <summary>Object at dispatch time.</summary>
    public Object3D Object => _hit.Object;
    /// <summary>EventObject at dispatch time.</summary>
    public Object3D EventObject { get; }
    /// <summary>Point at dispatch time.</summary>
    public Vector3 Point => _hit.Point;
    /// <summary>Distance at dispatch time.</summary>
    public float Distance => _hit.Distance;
    /// <summary>Face at dispatch time.</summary>
    public TriangleFace Face => _hit.Face;
    /// <summary>Uv at dispatch time.</summary>
    public Vector2? Uv => _hit.Uv;
    /// <summary>HasIntersection at dispatch time.</summary>
    public bool HasIntersection { get; }
    /// <summary>1 for the mouse or the first touch, 0 when <see cref="IsKeyboard"/> is set.</summary>
    public int PointerId => IsKeyboard ? 0 : 1;
    /// <summary>X at dispatch time.</summary>
    public float X => _input.X;
    /// <summary>Y at dispatch time.</summary>
    public float Y => _input.Y;
    /// <summary>DeltaX at dispatch time.</summary>
    public float DeltaX => _input.Dx;
    /// <summary>DeltaY at dispatch time.</summary>
    public float DeltaY => _input.Dy;
    /// <summary>Modifiers at dispatch time.</summary>
    public KeyModifiers Modifiers => _input.Modifiers;
    /// <summary>
    /// True for a click from Enter, Space or a screen reader on an object with an <c>AccessibilityLabel</c>. Such a click has
    /// no position: <see cref="HasIntersection"/> is false and point, face and UV are empty.
    /// </summary>
    public bool IsKeyboard { get; }
    /// <summary>Blocks remaining recipients and camera handling.</summary>
    public void StopPropagation() => _dispatcher?.Stop(_epoch);
    /// <summary>Appends this recipient to subsequent deliveries.</summary>
    public void SetPointerCapture() => _dispatcher?.Capture(_epoch, true);
    /// <summary>Releases capture held by this recipient.</summary>
    public void ReleasePointerCapture() => _dispatcher?.Capture(_epoch, false);
}
