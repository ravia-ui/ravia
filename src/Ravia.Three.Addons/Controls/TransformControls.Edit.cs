// Move, turn and resize formulas from three.js r186 (examples/jsm/controls/TransformControls.js, pointerDown and pointerMove),
// MIT License, Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Ravia differences: steps in the world go through the full inverse of the parent's matrix, so nested and sheared parents are
// exact; everything is measured from the pose at the press; results that make no sense are ignored; mirrored objects and
// parents turn with the pointer, not against it.
namespace Ravia.Three.Addons.Controls;

internal sealed partial class TransformControls
{
    private const float ShearTolerance = 1e-4f, PivotTolerance = 1e-3f, FaceOnTolerance = 1e-3f;

    private Vector2 _down;
    private Settings _settings;
    private Pose _pose;
    private Plane _plane;

    /// <summary>The first point on the drag plane, relative to the object's origin.</summary>
    private Vector3 _from;
    private Matrix4 _parentInverse;
    private Quaternion _parentRotation, _quaternion;
    private Vector3 _position, _scale;
    private bool _parentMirrored;

    protected override Object3D? Start()
    {
        Object3D target = Object!;

        // The mode the pressed handle was drawn with; the parameter may have changed since.
        Settings settings = SettingsFor(Gizmo.Mode);
        if (!CanEdit(target) || !TryPose(target, settings, State.Camera.MatrixWorld, out _pose)) return null;
        if (!TryInvertParent(target, out _parentInverse))
        {
            Refuse("has a parent that is flattened to zero size");
            return null;
        }

        if (settings.Mode != TransformMode.Translate && IsSheared(_pose.World))
        {
            Refuse("is sheared by its parents, which rotation and scale cannot express");
            return null;
        }

        _plane.SetFromNormalAndCoplanarPoint(PlaneNormal(settings.Mode), _pose.Gizmo.Position);
        if (!TryPoint(_down, out _from)) return null;
        Matrix4 above = target.Parent is { } parent ? WorldOf(parent) : new();
        _parentRotation = RotationOf(above);
        _parentMirrored = above.DeterminantAffine() < 0;
        _position = target.Position;
        _quaternion = target.Quaternion;
        _scale = target.Scale;
        _settings = settings;
        Gizmo.Highlight = _axis;
        return target;
    }

    protected override void Forget() => _axis = TransformAxis.None;

    protected override bool Apply(Object3D target, in EditPointer pointer)
    {
        if (!TryPoint(pointer.Ndc, out Vector3 to)) return false;
        switch (_settings.Mode)
        {
            case TransformMode.Translate:
                Vector3 position = Moved(to);
                if (!IsFinite(position) || position.Equals(target.Position)) return false;
                target.Position = position;
                return true;
            case TransformMode.Scale:
                if (!TryScale(to, out Vector3 scale) || scale.Equals(target.Scale)) return false;
                target.Scale = scale;
                return true;
            default:
                Quaternion quaternion = Turned(to);
                if (!float.IsFinite(quaternion.X + quaternion.Y + quaternion.Z + quaternion.W) || quaternion.Equals(target.Quaternion)) return false;
                target.Quaternion = quaternion;
                return true;
        }
    }

    /// <summary>Handles that belong to the screen ignore the object's own axes.</summary>
    private bool AlongObject => _settings.Local && (_axis is not TransformAxis.XYZ || _settings.Mode == TransformMode.Scale) && (_axis & TransformAxis.E) == 0;

    private Vector3 Moved(in Vector3 to)
    {
        Vector3 step = to;
        step.Sub(_from);
        Quaternion axes = _pose.Gizmo.Axes, back = axes;
        back.Invert();
        if (AlongObject) step.ApplyQuaternion(back);
        step.Multiply(TransformGizmo.UnitOf(_axis));
        if (AlongObject) step.ApplyQuaternion(axes);

        if (!(_settings.Snaps.X > 0) || !float.IsFinite(_settings.Snaps.X)) return ToParent(_parentInverse, step).Add(_position);
        if (AlongObject)
        {
            // The grid follows the object's rotation under its parent.
            Vector3 local = ToParent(_parentInverse, step).Add(_position);
            Quaternion inverse = _quaternion;
            inverse.Invert();
            return SnapTo(local.ApplyQuaternion(inverse), _settings.Snaps.X).ApplyQuaternion(_quaternion);
        }

        Vector3 world = _pose.Gizmo.Position;
        Vector3 snapped = SnapTo(world.Add(step), _settings.Snaps.X);
        return ToParent(_parentInverse, snapped.Sub(_pose.Gizmo.Position)).Add(_position);
    }

    private bool TryScale(in Vector3 to, out Vector3 scale)
    {
        scale = _scale;
        Vector3 factor = new(1, 1, 1);
        if (_axis == TransformAxis.XYZ)
        {
            float start = _from.Length();
            if (!(start > PivotTolerance * _pose.Gizmo.Size)) return false;
            factor.SetScalar(MathF.CopySign(to.Length() / start, to.Dot(_from)));
        }
        else
        {
            Quaternion back = _pose.Gizmo.Axes;
            back.Invert();
            Vector3 a = _from, b = to;
            a.ApplyQuaternion(back);
            b.ApplyQuaternion(back);
            for (int i = 0; i < 3; i++)
            {
                if (!Has(i)) continue;
                if (!(MathF.Abs(a.GetComponent(i)) > PivotTolerance * _pose.Gizmo.Size)) return false;
                factor.SetComponent(i, b.GetComponent(i) / a.GetComponent(i));
            }
        }

        scale.Multiply(factor);
        float snap = _settings.Snaps.Z;
        if (snap > 0 && float.IsFinite(snap))
        {
            for (int i = 0; i < 3; i++)
            {
                if (!Has(i)) continue;
                float rounded = Round(scale.GetComponent(i), snap);
                scale.SetComponent(i, rounded == 0 ? snap : rounded);
            }
        }

        return IsFinite(scale) && scale.X != 0 && scale.Y != 0 && scale.Z != 0;
    }

    private Quaternion Turned(in Vector3 to)
    {
        Vector3 offset = to, eye = _pose.Gizmo.Eye, axis = eye;
        offset.Sub(_from);
        float speed = 20 / _pose.Distance, angle;
        if (_axis == TransformAxis.XYZE)
        {
            Vector3 tangent = default;
            axis.CrossVectors(offset, eye).Normalize();
            angle = offset.Dot(tangent.CrossVectors(axis, eye)) * speed;
        }
        else if (_axis == TransformAxis.E)
        {
            angle = AngleAround(eye, to);
        }
        else
        {
            axis = TransformGizmo.UnitOf(_axis);
            Vector3 world = axis;
            if (AlongObject) world = Unmirrored(world.ApplyQuaternion(_quaternion)).ApplyQuaternion(_parentRotation);
            Vector3 tangent = default;
            tangent.CrossVectors(world, eye);

            // A ring seen face-on has no direction to drag along: follow the pointer around it instead.
            angle = tangent.Length() < FaceOnTolerance
                ? MathF.CopySign(1, world.Dot(eye)) * AngleAround(eye, to)
                : offset.Dot(tangent.Normalize()) * speed;
        }

        float snap = _settings.Snaps.Y;
        if (snap > 0 && float.IsFinite(snap)) angle = Round(angle, snap);
        if (_parentMirrored) angle = -angle;
        Quaternion turn = default, result = _quaternion;
        if (AlongObject) return result.Multiply(turn.SetFromAxisAngle(axis, angle)).Normalize();
        Quaternion parent = _parentRotation;
        axis = Unmirrored(axis.ApplyQuaternion(parent.Invert()));
        return result.Premultiply(turn.SetFromAxisAngle(axis, angle)).Normalize();
    }

    /// <summary>
    /// Passes a direction through the mirror in the parent, if it has one. <see cref="Matrix4.Decompose"/> always puts it into X.
    /// A turn seen through a mirror runs the other way.
    /// </summary>
    private Vector3 Unmirrored(Vector3 direction)
    {
        if (_parentMirrored) direction.X = -direction.X;
        return direction;
    }

    private float AngleAround(in Vector3 eye, in Vector3 to)
    {
        Vector3 cross = default;
        cross.CrossVectors(_from, to);
        return MathF.Atan2(cross.Dot(eye), _from.Dot(to));
    }

    /// <summary>One axis: the plane through it that faces the viewer most. Two axes: their plane. Otherwise the screen.</summary>
    private Vector3 PlaneNormal(TransformMode mode)
    {
        Vector3 unit = TransformGizmo.UnitOf(_axis);
        int axes = System.Numerics.BitOperations.PopCount((uint)_axis);
        if (mode == TransformMode.Rotate || axes == 3) return _pose.View;
        if (axes == 2) return new Vector3(1 - unit.X, 1 - unit.Y, 1 - unit.Z).ApplyQuaternion(_pose.Gizmo.Axes);
        unit.ApplyQuaternion(_pose.Gizmo.Axes);
        Vector3 side = default, normal = default;
        side.CrossVectors(_pose.Gizmo.Eye, unit);
        return normal.CrossVectors(unit, side).Normalize();
    }

    private bool TryPoint(in Vector2 ndc, out Vector3 point)
    {
        point = default;
        if (!RayAt(ndc, State.Camera, _picker).IntersectPlane(_plane, ref point)) return false;
        point.Sub(_pose.Gizmo.Position);
        return IsFinite(point);
    }

    private bool Has(int component) => ((int)_axis & (1 << component)) != 0;

    private Vector3 SnapTo(Vector3 value, float snap)
    {
        for (int i = 0; i < 3; i++)
            if (Has(i)) value.SetComponent(i, Round(value.GetComponent(i), snap));
        return value;
    }

    /// <summary>JavaScript's rounding, half up, as r186.</summary>
    private static float Round(float value, float snap) => MathF.Floor((value / snap) + .5f) * snap;

    private static bool IsSheared(in Matrix4 world)
    {
        Vector3 position = default, scale = default;
        Quaternion rotation = new();
        Matrix4 copy = world, again = new();
        copy.Decompose(ref position, ref rotation, ref scale);
        again.Compose(position, rotation.Normalize(), scale);
        float error = 0, size = 0;
        for (int i = 0; i < 3; i++)
        {
            Vector3 a = Column(world, i), b = Column(again, i);
            size = MathF.Max(size, a.Length());
            error = MathF.Max(error, a.DistanceTo(b));
        }

        return !(error <= ShearTolerance * size);
    }
}
