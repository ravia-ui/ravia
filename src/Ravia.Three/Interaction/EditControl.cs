using Ravia.Three.Components;

namespace Ravia.Three;

/// <summary>A pointer on the canvas, in normalized device coordinates with positive Y upwards.</summary>
internal readonly record struct EditPointer(Vector2 Ndc, KeyModifiers Modifiers = KeyModifiers.None, bool Touch = false);

/// <summary>
/// A control that changes an object with the pointer. <see cref="PointerDispatcher"/> owns the press: every
/// <see cref="Press"/> that returned true is followed by exactly one <see cref="End"/>.
/// </summary>
internal abstract class EditControl(ThreeState state) : IBackHandler
{
    private Object3D? _held, _parent;
    private Vector3 _position, _scale;
    private Quaternion _quaternion;
    private Euler _rotation;

    internal readonly ThreeState State = state;
    internal RaviaCallback<ObjectEditEvent> OnStart, OnChange, OnEnd;

    /// <summary>Asks the owning component for one render, so that the host learns whether Back is ours now.</summary>
    internal RaviaCallback Dirty;

    internal bool Enabled
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            State.Invalidate();
            if (!value) CancelEdit();
        }
    } = true;

    /// <summary>The object being edited, null between edits.</summary>
    internal Object3D? Held => _held;

    /// <summary>Whether the control wants pointer input.</summary>
    internal abstract bool Active { get; }

    /// <summary>Handles take the press at once; everything else waits for the slop, so that a tap still reaches the mesh.</summary>
    internal virtual bool Handles => false;

    /// <summary>Whether something editable is under the pointer. Remembers it for <see cref="Begin"/>.</summary>
    internal abstract bool Press(in EditPointer pointer);

    /// <summary>Moves the highlight. Returns whether the pointer is over a handle, which hides the meshes behind it.</summary>
    internal virtual bool Hover(in EditPointer pointer, bool inside) => false;

    /// <summary>Puts the handles where the next frame draws them.</summary>
    internal virtual void Place() { }

    /// <summary>Prepares the edit of what <see cref="Press"/> found; null refuses it.</summary>
    protected abstract Object3D? Start();

    /// <summary>Applies the pointer to the object. Returns whether the object changed.</summary>
    protected abstract bool Apply(Object3D target, in EditPointer pointer);

    /// <summary>Forgets what <see cref="Press"/> found.</summary>
    protected abstract void Forget();

    /// <summary>Starts the edit of what <see cref="Press"/> found. False when it cannot be edited.</summary>
    internal bool Begin()
    {
        if (Start() is not { } target) return false;
        _parent = target.Parent;
        _position = target.Position;
        _scale = target.Scale;
        _quaternion = target.Quaternion;
        _rotation = target.Rotation;
        _held = target;
        Dirty.Invoke();
        Raise(OnStart, target, cancelled: false);
        return true;
    }

    internal void Move(in EditPointer pointer)
    {
        if (_held is not { } target) return;
        if (!ReferenceEquals(target.Parent, _parent))
        {
            // The start pose means nothing under another parent.
            CancelEdit();
            return;
        }

        if (!Apply(target, pointer)) return;
        State.Invalidate();
        Raise(OnChange, target, cancelled: false);
    }

    /// <summary>Ends the press. A started edit reports its end; a cancelled one puts the object back first.</summary>
    internal void End(bool cancelled)
    {
        Object3D? target = _held;
        _held = _parent = null;
        Forget();
        if (target == null) return;
        if (cancelled) Restore(target);
        State.Invalidate();
        Dirty.Invoke();
        Raise(OnEnd, target, cancelled);
    }

    /// <summary>Drops the press this control holds, if any, together with the rest of its pointer stream.</summary>
    internal void CancelEdit() => State.CancelEdit(this);

    bool IBackHandler.CanHandleBack => _held != null;
    bool IBackHandler.HandlesEscape => true;

    bool IBackHandler.HandleBack()
    {
        if (_held == null) return false;
        CancelEdit();
        return true;
    }

    /// <summary>The ray through a pointer, in world space, as the last frame showed it.</summary>
    protected static Ray RayAt(in Vector2 ndc, Camera camera, Raycaster picker)
    {
        picker.SetFromCamera(ndc, camera);
        return picker.Ray;
    }

    /// <summary>
    /// The world matrix as the next frame will compute it. Unlike <see cref="Object3D.UpdateWorldMatrix"/> it writes no world
    /// matrix and clears no update flag, so that the frame still updates everything below the object.
    /// </summary>
    protected static Matrix4 WorldOf(Object3D node)
    {
        if (node.MatrixAutoUpdate) node.UpdateMatrix();
        if (!node.MatrixWorldAutoUpdate) return node.MatrixWorld;
        if (node.Parent is not { } parent) return node.Matrix;
        Matrix4 world = WorldOf(parent);
        world.Multiply(node.Matrix);
        return world;
    }

    /// <summary>The inverse of the parent's world matrix; false when the parent flattens its content.</summary>
    protected static bool TryInvertParent(Object3D node, out Matrix4 inverse)
    {
        inverse = new();
        if (node.Parent is not { } parent) return true;
        inverse = WorldOf(parent);
        Vector3 x = Column(inverse, 0), y = Column(inverse, 1), z = Column(inverse, 2);
        float volume = x.Length() * y.Length() * z.Length();
        if (!(MathF.Abs(inverse.DeterminantAffine()) > 1e-6f * volume) || !float.IsFinite(volume)) return false;
        inverse.Invert();
        return true;
    }

    /// <summary>Turns a world-space step into a step of <see cref="Object3D.Position"/> under that parent.</summary>
    protected static Vector3 ToParent(in Matrix4 inverse, in Vector3 step)
    {
        Vector3 result = Column(inverse, 0), y = Column(inverse, 1), z = Column(inverse, 2);
        result.MultiplyScalar(step.X).AddScaledVector(y, step.Y).AddScaledVector(z, step.Z);
        return result;
    }

    protected static Vector3 Column(in Matrix4 matrix, int index)
    {
        Vector3 column = default;
        return column.SetFromMatrixColumn(matrix, index);
    }

    /// <summary>Where a camera with this world matrix looks.</summary>
    protected static Vector3 DirectionOf(in Matrix4 camera) => Column(camera, 2).Negate().Normalize();

    protected static bool IsFinite(in Vector3 v) => float.IsFinite(v.X + v.Y + v.Z);

    private static void Raise(in RaviaCallback<ObjectEditEvent> callback, Object3D target, bool cancelled)
    {
        if (callback.Live) callback.Invoke(new ObjectEditEvent(target, cancelled));
    }

    /// <summary>
    /// Bit-exact, although <see cref="Object3D.Rotation"/> and <see cref="Object3D.Quaternion"/> are derived from each other:
    /// one of the two saved values reproduces the other, namely the one the app wrote last.
    /// </summary>
    private void Restore(Object3D target)
    {
        target.Position = _position;
        target.Scale = _scale;
        target.Quaternion = _quaternion;
        if (target.Rotation.Equals(_rotation)) return;
        target.Rotation = _rotation;
        if (!target.Quaternion.Equals(_quaternion)) target.Quaternion = _quaternion;
    }
}
