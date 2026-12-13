// Ported from three.js r186 (src/core/Object3D.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Rotation ↔ Quaternion sync (plan A5). three.js updates the other representation from onChange callbacks. A C# ref
// getter cannot observe the write that follows it, so Ravia keeps a snapshot of both representations as of the last
// sync. Every getter and every internal reader (UpdateMatrix, LookAt, Rotate*, …) first reconciles: whichever
// representation differs from its snapshot is the newer one and the other is re-derived from it; if both changed
// (two refs written between syncs), the one whose getter ran last wins. Internal quaternion writers update the Euler
// eagerly, like three.js onChange. Reads never change values, and when only one representation is written the order of
// getters inside one expression does not matter (`obj.Quaternion.SetFromEuler(new Euler(obj.Rotation.X + d, 0, 0))`
// works) and the last write wins.
// Remaining deviation (documented): writing both representations through refs between two syncs keeps only the one
// exposed last. Methods use stack temporaries instead of three.js module-level scratch objects (thread-safe, 0 B).

namespace Ravia.Three;

public partial class Object3D
{
    private Euler _rotationSnapshot = new();
    private Quaternion _quaternionSnapshot = new();
    private bool _rotationExposedLast;

    /// <summary>
    /// The local rotation as Euler angles in radians. Returned by reference (<c>obj.Rotation.Y += 0.1f</c>); kept in
    /// sync with <see cref="Quaternion"/> (whichever was written last wins).
    /// </summary>
    public ref Euler Rotation
    {
        get
        {
            SyncRotation();
            _rotationExposedLast = true;
            return ref _rotation;
        }
    }

    /// <summary>
    /// The local rotation as a quaternion. Returned by reference (<c>obj.Quaternion.SetFromAxisAngle(…)</c>); kept in
    /// sync with <see cref="Rotation"/> (whichever was written last wins).
    /// </summary>
    public ref Quaternion Quaternion
    {
        get
        {
            SyncRotation();
            _rotationExposedLast = false;
            return ref _quaternion;
        }
    }

    /// <summary>Applies the matrix transform to the object and updates its position, rotation and scale.</summary>
    public void ApplyMatrix4(in Matrix4 matrix)
    {
        if (MatrixAutoUpdate)
        {
            UpdateMatrix();
        }

        _matrix.Premultiply(matrix);
        _matrix.Decompose(ref _position, ref _quaternion, ref _scale);
        MarkQuaternionWritten();
    }

    /// <summary>Applies the rotation represented by the quaternion to the object.</summary>
    public Object3D ApplyQuaternion(in Quaternion q)
    {
        EnsureQuaternion();
        _quaternion.Premultiply(q);
        MarkQuaternionWritten();
        return this;
    }

    /// <summary>Sets the rotation from an axis (assumed normalized) and an angle in radians.</summary>
    public void SetRotationFromAxisAngle(in Vector3 axis, float angle)
    {
        _quaternion.SetFromAxisAngle(axis, angle);
        MarkQuaternionWritten();
    }

    /// <summary>Sets the rotation from the Euler angles.</summary>
    public void SetRotationFromEuler(in Euler euler)
    {
        _quaternion.SetFromEuler(euler);
        MarkQuaternionWritten();
    }

    /// <summary>Sets the rotation from the rotation matrix (the upper 3x3 must be a pure, unscaled rotation).</summary>
    public void SetRotationFromMatrix(in Matrix4 m)
    {
        _quaternion.SetFromRotationMatrix(m);
        MarkQuaternionWritten();
    }

    /// <summary>Sets the rotation from the quaternion (assumed normalized).</summary>
    public void SetRotationFromQuaternion(in Quaternion q)
    {
        _quaternion = q;
        MarkQuaternionWritten();
    }

    /// <summary>Rotates the object around an axis (assumed normalized) in object space.</summary>
    public Object3D RotateOnAxis(in Vector3 axis, float angle)
    {
        Quaternion q1 = new();
        q1.SetFromAxisAngle(axis, angle);
        EnsureQuaternion();
        _quaternion.Multiply(q1);
        MarkQuaternionWritten();
        return this;
    }

    /// <summary>Rotates the object around an axis (assumed normalized) in world space (assumes no rotated parent).</summary>
    public Object3D RotateOnWorldAxis(in Vector3 axis, float angle)
    {
        Quaternion q1 = new();
        q1.SetFromAxisAngle(axis, angle);
        EnsureQuaternion();
        _quaternion.Premultiply(q1);
        MarkQuaternionWritten();
        return this;
    }

    /// <summary>Rotates the object around its local x axis.</summary>
    public Object3D RotateX(float angle) => RotateOnAxis(new Vector3(1, 0, 0), angle);

    /// <summary>Rotates the object around its local y axis.</summary>
    public Object3D RotateY(float angle) => RotateOnAxis(new Vector3(0, 1, 0), angle);

    /// <summary>Rotates the object around its local z axis.</summary>
    public Object3D RotateZ(float angle) => RotateOnAxis(new Vector3(0, 0, 1), angle);

    /// <summary>Translates the object by a distance along an axis (assumed normalized) in object space.</summary>
    public Object3D TranslateOnAxis(in Vector3 axis, float distance)
    {
        EnsureQuaternion();
        Vector3 v1 = axis;
        v1.ApplyQuaternion(_quaternion);
        _position.Add(v1.MultiplyScalar(distance));
        return this;
    }

    /// <summary>Translates the object along its local x axis.</summary>
    public Object3D TranslateX(float distance) => TranslateOnAxis(new Vector3(1, 0, 0), distance);

    /// <summary>Translates the object along its local y axis.</summary>
    public Object3D TranslateY(float distance) => TranslateOnAxis(new Vector3(0, 1, 0), distance);

    /// <summary>Translates the object along its local z axis.</summary>
    public Object3D TranslateZ(float distance) => TranslateOnAxis(new Vector3(0, 0, 1), distance);

    /// <summary>Converts the vector from this object's local space to world space (updates the world matrices of this object and its ancestors).</summary>
    public ref Vector3 LocalToWorld(ref Vector3 vector)
    {
        UpdateWorldMatrix(true, false);
        return ref vector.ApplyMatrix4(_matrixWorld);
    }

    /// <summary>Converts the vector from world space to this object's local space (updates the world matrices of this object and its ancestors).</summary>
    public ref Vector3 WorldToLocal(ref Vector3 vector)
    {
        UpdateWorldMatrix(true, false);
        Matrix4 inverse = _matrixWorld;
        inverse.Invert();
        vector.ApplyMatrix4(inverse);
        return ref vector;
    }

    /// <summary>
    /// Rotates the object to face the world-space point. Cameras (and lights) point their local −Z axis at it,
    /// other objects their +Z axis. Does not support parents with non-uniform scale.
    /// </summary>
    public void LookAt(in Vector3 target)
    {
        Vector3 t = target;
        UpdateWorldMatrix(true, false);
        Vector3 position = default;
        position.SetFromMatrixPosition(_matrixWorld);
        Matrix4 m1 = new();
        if (IsLookAtInverted)
        {
            m1.LookAt(position, t, _up);
        }
        else
        {
            m1.LookAt(t, position, _up);
        }

        _quaternion.SetFromRotationMatrix(m1);
        Object3D? parent = Parent;
        if (parent is not null)
        {
            m1.ExtractRotation(parent._matrixWorld);
            Quaternion q1 = new();
            q1.SetFromRotationMatrix(m1);
            _quaternion.Premultiply(q1.Invert());
        }

        MarkQuaternionWritten();
    }

    /// <summary>Rotates the object to face the world-space point (<paramref name="x"/>, <paramref name="y"/>, <paramref name="z"/>).</summary>
    public void LookAt(float x, float y, float z) => LookAt(new Vector3(x, y, z));

    /// <summary>Writes the world-space position of the object into <paramref name="target"/> (updates world matrices first).</summary>
    public ref Vector3 GetWorldPosition(ref Vector3 target)
    {
        UpdateWorldMatrix(true, false);
        return ref target.SetFromMatrixPosition(_matrixWorld);
    }

    /// <summary>Writes the world-space rotation of the object into <paramref name="target"/> (updates world matrices first).</summary>
    public ref Quaternion GetWorldQuaternion(ref Quaternion target)
    {
        UpdateWorldMatrix(true, false);
        Vector3 position = default;
        Vector3 scale = default;
        _matrixWorld.Decompose(ref position, ref target, ref scale);
        return ref target;
    }

    /// <summary>Writes the world-space scale of the object into <paramref name="target"/> (updates world matrices first).</summary>
    public ref Vector3 GetWorldScale(ref Vector3 target)
    {
        UpdateWorldMatrix(true, false);
        Vector3 position = default;
        Quaternion quaternion = new();
        _matrixWorld.Decompose(ref position, ref quaternion, ref target);
        return ref target;
    }

    /// <summary>Writes the world-space direction of the object's positive z axis into <paramref name="target"/> (cameras: negative z).</summary>
    public virtual ref Vector3 GetWorldDirection(ref Vector3 target)
    {
        UpdateWorldMatrix(true, false);
        ReadOnlySpan<float> e = _matrixWorld.Elements;
        return ref target.Set(e[8], e[9], e[10]).Normalize();
    }

    /// <summary>Recomputes the local matrix from position, quaternion, scale and pivot, and flags the world matrix for update.</summary>
    public void UpdateMatrix()
    {
        EnsureQuaternion();
        _matrix.Compose(_position, _quaternion, _scale);
        if (_hasPivot)
        {
            float px = _pivot.X, py = _pivot.Y, pz = _pivot.Z;
            Span<float> te = _matrix.Elements;
            te[12] += px - (te[0] * px) - (te[4] * py) - (te[8] * pz);
            te[13] += py - (te[1] * px) - (te[5] * py) - (te[9] * pz);
            te[14] += pz - (te[2] * px) - (te[6] * py) - (te[10] * pz);
        }

        MatrixWorldNeedsUpdate = true;
    }

    /// <summary>
    /// Updates the world matrix of the object and its descendants (local matrices first when
    /// <see cref="MatrixAutoUpdate"/> is set). <paramref name="force"/> recomputes world matrices even when unflagged.
    /// </summary>
    public virtual void UpdateMatrixWorld(bool force = false)
    {
        if (MatrixAutoUpdate)
        {
            UpdateMatrix();
        }

        if (MatrixWorldNeedsUpdate || force)
        {
            ComputeWorldMatrix();
            MatrixWorldNeedsUpdate = false;
            force = true;
        }

        List<Object3D> children = _children.Items;
        for (int i = 0, l = children.Count; i < l; i++)
        {
            children[i].UpdateMatrixWorld(force);
        }
    }

    /// <summary>
    /// Updates the world matrix of the object, optionally of its ancestors first (<paramref name="updateParents"/>)
    /// and of its descendants after (<paramref name="updateChildren"/>).
    /// </summary>
    public virtual void UpdateWorldMatrix(bool updateParents, bool updateChildren, bool force = false)
    {
        Object3D? parent = Parent;
        if (updateParents && parent is not null)
        {
            parent.UpdateWorldMatrix(true, false);
        }

        if (MatrixAutoUpdate)
        {
            UpdateMatrix();
        }

        if (MatrixWorldNeedsUpdate || force)
        {
            ComputeWorldMatrix();
            MatrixWorldNeedsUpdate = false;
            force = true;
        }

        if (updateChildren)
        {
            List<Object3D> children = _children.Items;
            for (int i = 0, l = children.Count; i < l; i++)
            {
                children[i].UpdateWorldMatrix(false, true, force);
            }
        }
    }

    /// <summary>Makes the quaternion current: applies a pending change made through the <see cref="Rotation"/> ref.</summary>
    internal void EnsureQuaternion() => SyncRotation();

    /// <summary>
    /// Reconciles <see cref="Rotation"/> and <see cref="Quaternion"/>: re-derives the representation that did not
    /// change since the last sync from the one that did (both changed: the one exposed last wins).
    /// </summary>
    private void SyncRotation()
    {
        bool rotationChanged = !_rotation.Equals(_rotationSnapshot);
        bool quaternionChanged = !_quaternion.Equals(_quaternionSnapshot);
        if (rotationChanged && (!quaternionChanged || _rotationExposedLast))
        {
            _quaternion.SetFromEuler(_rotation);
        }
        else if (quaternionChanged)
        {
            _rotation.SetFromQuaternion(_quaternion, _rotation.Order);
        }
        else
        {
            return;
        }

        _rotationSnapshot = _rotation;
        _quaternionSnapshot = _quaternion;
    }

    /// <summary>Called after an internal quaternion write: updates the Euler eagerly (three.js onChange).</summary>
    private void MarkQuaternionWritten()
    {
        _rotation.SetFromQuaternion(_quaternion, _rotation.Order);
        _rotationSnapshot = _rotation;
        _quaternionSnapshot = _quaternion;
    }

    private void ComputeWorldMatrix()
    {
        if (MatrixWorldAutoUpdate)
        {
            if (Parent is null)
            {
                _matrixWorld = _matrix;
            }
            else
            {
                _matrixWorld.MultiplyMatrices(Parent._matrixWorld, _matrix);
            }
        }
    }
}
