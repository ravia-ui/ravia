// Handle size, drag planes and picking order from three.js r186 (examples/jsm/controls/TransformControls.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
using System.Diagnostics;
using Ravia.Three.Components;

namespace Ravia.Three.Addons.Controls;

/// <summary>Move, turn and resize handles for one object.</summary>
internal sealed partial class TransformControls : EditControl, IDisposable
{
    private readonly Raycaster _picker = new();
    private TransformMode _mode;
    private TransformSpace _space;
    private float _size = 1;
    private Vector3 _snaps;
    private TransformAxis _axis;
    private bool _warned;

    internal TransformControls(ThreeState state)
        : base(state)
    {
        _picker.Layers.EnableAll();
        state.Helpers.Add(Gizmo.Root);
    }

    internal TransformGizmo Gizmo { get; } = new();

    /// <summary>The object the handles stand on. A change puts a held object back first.</summary>
    internal Object3D? Object
    {
        get;
        set
        {
            if (ReferenceEquals(field, value)) return;
            try { CancelEdit(); }
            finally
            {
                field = value;
                _warned = false;
                Gizmo.Highlight = TransformAxis.None;
                State.Invalidate();
            }
        }
    }

    internal override bool Active => Enabled && Object != null;

    internal override bool Handles => true;

    /// <summary>Applies the settings. An edit that is under way keeps the ones it started with.</summary>
    /// <param name="mode">What the handles do.</param>
    /// <param name="space">Whose axes they follow.</param>
    /// <param name="size">Handle size; 1 is the default.</param>
    /// <param name="snaps">Steps for moving, turning and resizing; anything but a positive finite number means none.</param>
    internal void Configure(TransformMode mode, TransformSpace space, float size, in Vector3 snaps)
    {
        if ((uint)mode > (uint)TransformMode.Scale) throw new ArgumentOutOfRangeException(nameof(mode));
        _snaps = snaps;
        if (_mode == mode && _space == space && _size.Equals(size)) return;
        _mode = mode;
        _space = space;
        _size = size;
        State.Invalidate();
    }

    internal override bool Press(in EditPointer pointer) => Press(PickAt(pointer), pointer);

    internal bool Press(TransformAxis axis, in EditPointer pointer)
    {
        _axis = axis;
        _down = pointer.Ndc;
        return axis != TransformAxis.None;
    }

    internal override bool Hover(in EditPointer pointer, bool inside)
    {
        TransformAxis axis = inside ? PickAt(pointer) : TransformAxis.None;
        if (Gizmo.Highlight != axis)
        {
            Gizmo.Highlight = axis;
            State.Invalidate();
        }

        return axis != TransformAxis.None;
    }

    internal override void Place()
    {
        if (!Active || !CanEdit(Object!) || !TryPose(Object!, Held != null ? _settings : SettingsFor(_mode), WorldOf(State.Camera), out Pose pose))
        {
            Gizmo.Root.Visible = false;
            return;
        }

        Gizmo.Place(Held != null ? _settings.Mode : _mode, pose.Gizmo);
    }

    public void Dispose() => Gizmo.Dispose();

    private Settings SettingsFor(TransformMode mode) => new(mode, mode == TransformMode.Scale || _space == TransformSpace.Local, _snaps);

    private TransformAxis PickAt(in EditPointer pointer)
    {
        if (!Gizmo.Root.Visible) return TransformAxis.None;
        _picker.SetFromCamera(pointer.Ndc, State.Camera);
        return Gizmo.Pick(_picker);
    }

    private bool CanEdit(Object3D target)
    {
        if (!target.MatrixAutoUpdate) return Refuse("needs MatrixAutoUpdate, because it writes position, rotation and scale");
        for (Object3D at = target; ; at = at.Parent)
        {
            if (ReferenceEquals(at, State.Scene)) break;
            if (at.Parent == null) return Refuse("is not in the scene of this canvas");
        }

        return OverlayRegistry.IsVisibleInScene(target, State.Scene);
    }

    /// <summary>Says once per object why it cannot be edited.</summary>
    private bool Refuse(string reason)
    {
        if (!_warned) Debug.WriteLine($"THREE.TransformControls: the object '{Object?.Name}' {reason}.");
        _warned = true;
        return false;
    }

    private readonly record struct Settings(TransformMode Mode, bool Local, Vector3 Snaps);

    private readonly record struct Pose(Matrix4 World, GizmoPose Gizmo, Vector3 View, float Distance);

    /// <summary>Reads where the object is and how it is seen; false for a pose no handle can stand on.</summary>
    /// <param name="target">The object to edit.</param>
    /// <param name="settings">Whose axes to use.</param>
    /// <param name="view">The camera's world matrix: the next frame's for drawing, the last frame's for a press.</param>
    /// <param name="pose">The pose.</param>
    private bool TryPose(Object3D target, in Settings settings, in Matrix4 view, out Pose pose)
    {
        Matrix4 world = WorldOf(target);
        Vector3 position = Column(world, 3), look = DirectionOf(view), eye = Column(view, 3);
        eye.Sub(position);
        float distance = eye.Length(), factor = State.Camera switch
        {
            OrthographicCamera o => (o.Top - o.Bottom) / o.Zoom,
            PerspectiveCamera p => distance * MathF.Min(1.9f * MathF.Tan(p.Fov * MathF.PI / 360) / p.Zoom, 7),
            _ => 0
        };
        if (State.Camera is OrthographicCamera) eye = look.Clone().Negate();
        eye.Normalize();
        Quaternion axes = new();
        if (settings.Local) axes = RotationOf(world);
        float size = MathF.Abs(factor * _size / 4);
        pose = new(world, new(position, axes, eye, size), look, distance);
        return size > 0 && float.IsFinite(size) && IsFinite(position) && eye.LengthSq() > .5f &&
            float.IsFinite(axes.X + axes.Y + axes.Z + axes.W);
    }

    private static Quaternion RotationOf(in Matrix4 matrix)
    {
        Vector3 position = default, scale = default;
        Quaternion rotation = new();
        Matrix4 copy = matrix;
        copy.Decompose(ref position, ref rotation, ref scale);
        return rotation.Normalize();
    }
}
