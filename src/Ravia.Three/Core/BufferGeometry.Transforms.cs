// Ported from three.js r186 (src/core/BufferGeometry.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Transforms, bounds, normals, tangents and toNonIndexed. Morph attributes are not ported yet, so the morph
// branches of computeBoundingBox/computeBoundingSphere/toNonIndexed are omitted. lookAt reproduces three.js's
// internal Object3D (at the origin, up = +Y, non-camera) without needing Object3D.

using System.Diagnostics;

namespace Ravia.Three;

public partial class BufferGeometry
{
    /// <summary>
    /// Applies the matrix transform to the geometry: positions are transformed, normals by the normal matrix and
    /// tangents as directions; existing bounds are recomputed.
    /// </summary>
    public BufferGeometry ApplyMatrix4(in Matrix4 matrix)
    {
        if (GetAttribute("position") is { } position)
        {
            position.ApplyMatrix4(matrix);
            position.NeedsUpdate = true;
        }

        if (GetAttribute("normal") is { } normal)
        {
            Matrix3 normalMatrix = new();
            normalMatrix.GetNormalMatrix(matrix);
            normal.ApplyNormalMatrix(normalMatrix);
            normal.NeedsUpdate = true;
        }

        if (GetAttribute("tangent") is { } tangent)
        {
            tangent.TransformDirection(matrix);
            tangent.NeedsUpdate = true;
        }

        if (_hasBoundingBox)
        {
            ComputeBoundingBox();
        }

        if (_hasBoundingSphere)
        {
            ComputeBoundingSphere();
        }

        return this;
    }

    /// <summary>Applies the rotation represented by the quaternion to the geometry.</summary>
    public BufferGeometry ApplyQuaternion(in Quaternion q)
    {
        Matrix4 m = new();
        m.MakeRotationFromQuaternion(q);
        return ApplyMatrix4(m);
    }

    /// <summary>Rotates the geometry about the X axis (radians).</summary>
    public BufferGeometry RotateX(float angle)
    {
        Matrix4 m = new();
        m.MakeRotationX(angle);
        return ApplyMatrix4(m);
    }

    /// <summary>Rotates the geometry about the Y axis (radians).</summary>
    public BufferGeometry RotateY(float angle)
    {
        Matrix4 m = new();
        m.MakeRotationY(angle);
        return ApplyMatrix4(m);
    }

    /// <summary>Rotates the geometry about the Z axis (radians).</summary>
    public BufferGeometry RotateZ(float angle)
    {
        Matrix4 m = new();
        m.MakeRotationZ(angle);
        return ApplyMatrix4(m);
    }

    /// <summary>Translates the geometry.</summary>
    public BufferGeometry Translate(float x, float y, float z)
    {
        Matrix4 m = new();
        m.MakeTranslation(x, y, z);
        return ApplyMatrix4(m);
    }

    /// <summary>Scales the geometry.</summary>
    public BufferGeometry Scale(float x, float y, float z)
    {
        Matrix4 m = new();
        m.MakeScale(x, y, z);
        return ApplyMatrix4(m);
    }

    /// <summary>
    /// Rotates the geometry to face a point in object space (three.js uses an internal <c>Object3D</c> at the origin
    /// with up = +Y; the same rotation is computed here directly).
    /// </summary>
    public BufferGeometry LookAt(in Vector3 vector)
    {
        Vector3 origin = default;
        Vector3 up = new(0, 1, 0);
        Matrix4 m = new();
        m.LookAt(vector, origin, up);
        Quaternion q = new();
        q.SetFromRotationMatrix(m);
        m.MakeRotationFromQuaternion(q);
        return ApplyMatrix4(m);
    }

    /// <summary>Centers the geometry based on its bounding box.</summary>
    public BufferGeometry Center()
    {
        ComputeBoundingBox();
        Vector3 offset = default;
        _boundingBox.GetCenter(ref offset).Negate();
        return Translate(offset.X, offset.Y, offset.Z);
    }

    /// <summary>
    /// Sets the position attribute from the points: creates it when absent (setup-time, allocates), otherwise
    /// overwrites at most <c>position.Count</c> points and marks it for update.
    /// </summary>
    public BufferGeometry SetFromPoints(ReadOnlySpan<Vector3> points)
    {
        BufferAttribute? positionAttribute = GetAttribute("position");
        if (positionAttribute is null)
        {
            var position = new float[points.Length * 3];
            for (int i = 0; i < points.Length; i++)
            {
                position[(i * 3) + 0] = points[i].X;
                position[(i * 3) + 1] = points[i].Y;
                position[(i * 3) + 2] = points[i].Z;
            }

            SetAttribute("position", new Float32BufferAttribute(position, 3));
        }
        else
        {
            int l = System.Math.Min(points.Length, positionAttribute.Count);
            for (int i = 0; i < l; i++)
            {
                positionAttribute.SetXYZ(i, points[i].X, points[i].Y, points[i].Z);
            }

            if (points.Length > positionAttribute.Count)
            {
                Debug.WriteLine("THREE.BufferGeometry: Buffer size too small for points data. Use .dispose() and create a new geometry.");
            }

            positionAttribute.NeedsUpdate = true;
        }

        return this;
    }

    /// <summary>Computes the bounding box from the position attribute (empty without one); reuses the stored box.</summary>
    public void ComputeBoundingBox()
    {
        _boxStamp = _boxStamp.Capture(GetAttribute("position"));
        if (!_hasBoundingBox)
        {
            _boundingBox = new Box3();
            _hasBoundingBox = true;
        }

        if (GetAttribute("position") is { } position)
        {
            _boundingBox.SetFromBufferAttribute(position);
        }
        else
        {
            _boundingBox.MakeEmpty();
        }

        if (float.IsNaN(_boundingBox.Min.X) || float.IsNaN(_boundingBox.Min.Y) || float.IsNaN(_boundingBox.Min.Z))
        {
            Debug.WriteLine("THREE.BufferGeometry.computeBoundingBox(): Computed min/max have NaN values. The \"position\" attribute is likely to have NaN values.");
        }
    }

    /// <summary>
    /// Computes the bounding sphere from the position attribute: center of the bounding box, radius to the farthest
    /// vertex. Reuses the stored sphere (0 B once computed).
    /// </summary>
    public void ComputeBoundingSphere()
    {
        _sphereStamp = _sphereStamp.Capture(GetAttribute("position"));
        if (!_hasBoundingSphere)
        {
            _boundingSphere = new Sphere();
            _hasBoundingSphere = true;
        }

        if (GetAttribute("position") is not { } position)
        {
            _boundingSphere = new Sphere();
            return;
        }

        Box3 box = new();
        box.SetFromBufferAttribute(position);
        box.GetCenter(ref _boundingSphere.Center);

        float maxRadiusSq = 0;
        Vector3 v = default;
        for (int i = 0, il = position.Count; i < il; i++)
        {
            v.FromBufferAttribute(position, i);
            maxRadiusSq = MathF.Max(maxRadiusSq, _boundingSphere.Center.DistanceToSquared(v));
        }

        _boundingSphere.Radius = MathF.Sqrt(maxRadiusSq);

        if (float.IsNaN(_boundingSphere.Radius))
        {
            Debug.WriteLine("THREE.BufferGeometry.computeBoundingSphere(): Computed radius is NaN. The \"position\" attribute is likely to have NaN values.");
        }
    }

    /// <summary>
    /// Computes and adds a 4-component <c>tangent</c> attribute (requires an index and position, normal and uv
    /// attributes; logs and returns otherwise). Setup-time, allocates.
    /// </summary>
    public void ComputeTangents()
    {
        BufferAttribute? index = Index;
        BufferAttribute? positionAttribute = GetAttribute("position");
        BufferAttribute? normalAttribute = GetAttribute("normal");
        BufferAttribute? uvAttribute = GetAttribute("uv");

        if (index is null || positionAttribute is null || normalAttribute is null || uvAttribute is null)
        {
            Debug.WriteLine("THREE.BufferGeometry: .computeTangents() failed. Missing required attributes (index, position, normal or uv)");
            return;
        }

        BufferAttribute? tangentAttribute = GetAttribute("tangent");
        if (tangentAttribute is null || tangentAttribute.Count != positionAttribute.Count)
        {
            tangentAttribute = new Float32BufferAttribute(new float[4 * positionAttribute.Count], 4);
            SetAttribute("tangent", tangentAttribute);
        }

        var tan1 = new Vector3[positionAttribute.Count];
        var tan2 = new Vector3[positionAttribute.Count];

        int groupCount = Groups.Count;
        for (int g = 0, gl = System.Math.Max(groupCount, 1); g < gl; g++)
        {
            (int start, int count) = groupCount == 0 ? (0, index.Count) : (Groups[g].Start, Groups[g].Count);
            for (int j = start, jl = start + count; j < jl; j += 3)
            {
                HandleTangentTriangle(
                    positionAttribute, uvAttribute, tan1, tan2, index.ReadIndex(j), index.ReadIndex(j + 1), index.ReadIndex(j + 2));
            }
        }

        for (int g = 0, gl = System.Math.Max(groupCount, 1); g < gl; g++)
        {
            (int start, int count) = groupCount == 0 ? (0, index.Count) : (Groups[g].Start, Groups[g].Count);
            for (int j = start, jl = start + count; j < jl; j += 3)
            {
                HandleTangentVertex(normalAttribute, tangentAttribute, tan1, tan2, index.ReadIndex(j));
                HandleTangentVertex(normalAttribute, tangentAttribute, tan1, tan2, index.ReadIndex(j + 1));
                HandleTangentVertex(normalAttribute, tangentAttribute, tan1, tan2, index.ReadIndex(j + 2));
            }
        }
    }

    /// <summary>
    /// Computes vertex normals by averaging face normals (indexed) or using the face normal per vertex (non-indexed).
    /// Creates the <c>normal</c> attribute when missing or mismatched (setup-time). A trailing incomplete triangle is
    /// skipped (three.js reads past the end of the array and writes NaN).
    /// </summary>
    public void ComputeVertexNormals()
    {
        BufferAttribute? index = Index;
        if (GetAttribute("position") is not { } positionAttribute)
        {
            return;
        }

        BufferAttribute? normalAttribute = GetAttribute("normal");
        if (normalAttribute is null || normalAttribute.Count != positionAttribute.Count)
        {
            normalAttribute = new Float32BufferAttribute(new float[positionAttribute.Count * 3], 3);
            SetAttribute("normal", normalAttribute);
        }
        else
        {
            for (int i = 0, il = normalAttribute.Count; i < il; i++)
            {
                normalAttribute.SetXYZ(i, 0, 0, 0);
            }
        }

        Vector3 pA = default, pB = default, pC = default;
        Vector3 nA = default, nB = default, nC = default;
        Vector3 cb = default, ab = default;

        if (index is not null)
        {
            for (int i = 0, il = index.Count; i + 2 < il; i += 3)
            {
                int vA = index.ReadIndex(i + 0);
                int vB = index.ReadIndex(i + 1);
                int vC = index.ReadIndex(i + 2);

                pA.FromBufferAttribute(positionAttribute, vA);
                pB.FromBufferAttribute(positionAttribute, vB);
                pC.FromBufferAttribute(positionAttribute, vC);

                cb.SubVectors(pC, pB);
                ab.SubVectors(pA, pB);
                cb.Cross(ab);

                nA.FromBufferAttribute(normalAttribute, vA);
                nB.FromBufferAttribute(normalAttribute, vB);
                nC.FromBufferAttribute(normalAttribute, vC);

                nA.Add(cb);
                nB.Add(cb);
                nC.Add(cb);

                normalAttribute.SetXYZ(vA, nA.X, nA.Y, nA.Z);
                normalAttribute.SetXYZ(vB, nB.X, nB.Y, nB.Z);
                normalAttribute.SetXYZ(vC, nC.X, nC.Y, nC.Z);
            }
        }
        else
        {
            // non-indexed elements (unconnected triangle soup)
            for (int i = 0, il = positionAttribute.Count; i + 2 < il; i += 3)
            {
                pA.FromBufferAttribute(positionAttribute, i + 0);
                pB.FromBufferAttribute(positionAttribute, i + 1);
                pC.FromBufferAttribute(positionAttribute, i + 2);

                cb.SubVectors(pC, pB);
                ab.SubVectors(pA, pB);
                cb.Cross(ab);

                normalAttribute.SetXYZ(i + 0, cb.X, cb.Y, cb.Z);
                normalAttribute.SetXYZ(i + 1, cb.X, cb.Y, cb.Z);
                normalAttribute.SetXYZ(i + 2, cb.X, cb.Y, cb.Z);
            }
        }

        NormalizeNormals();
        normalAttribute.NeedsUpdate = true;
    }

    /// <summary>Normalizes every vector of the <c>normal</c> attribute (no-op without one).</summary>
    public void NormalizeNormals()
    {
        if (GetAttribute("normal") is not { } normals)
        {
            return;
        }

        Vector3 v = default;
        for (int i = 0, il = normals.Count; i < il; i++)
        {
            v.FromBufferAttribute(normals, i).Normalize();
            normals.SetXYZ(i, v.X, v.Y, v.Z);
        }
    }

    /// <summary>
    /// Returns a non-indexed version of an indexed geometry (each triangle gets its own vertices; setup-time,
    /// allocates). Returns this geometry (with a log line) when it is already non-indexed, like three.js.
    /// </summary>
    public BufferGeometry ToNonIndexed()
    {
        if (Index is not { } index)
        {
            Debug.WriteLine("THREE.BufferGeometry.toNonIndexed(): BufferGeometry is already non-indexed.");
            return this;
        }

        var geometry2 = new BufferGeometry();
        int indexCount = index.Count;

        foreach (KeyValuePair<string, BufferAttribute> pair in _attributes)
        {
            BufferAttribute attribute = pair.Value;
            BufferAttribute converted = attribute.CreateLike(indexCount);
            for (int i = 0; i < indexCount; i++)
            {
                converted.CopyAt(i, attribute, index.ReadIndex(i));
            }

            geometry2.SetAttribute(pair.Key, converted);
        }

        foreach (GeometryGroup group in Groups)
        {
            geometry2.AddGroup(group.Start, group.Count, group.MaterialIndex);
        }

        return geometry2;
    }

    private static void HandleTangentTriangle(
        BufferAttribute positionAttribute, BufferAttribute uvAttribute, Vector3[] tan1, Vector3[] tan2, int a, int b, int c)
    {
        Vector3 vA = default, vB = default, vC = default;
        Vector2 uvA = default, uvB = default, uvC = default;
        vA.FromBufferAttribute(positionAttribute, a);
        vB.FromBufferAttribute(positionAttribute, b);
        vC.FromBufferAttribute(positionAttribute, c);

        uvA.FromBufferAttribute(uvAttribute, a);
        uvB.FromBufferAttribute(uvAttribute, b);
        uvC.FromBufferAttribute(uvAttribute, c);

        vB.Sub(vA);
        vC.Sub(vA);

        uvB.Sub(uvA);
        uvC.Sub(uvA);

        float r = 1.0f / ((uvB.X * uvC.Y) - (uvC.X * uvB.Y));

        // silently ignore degenerate uv triangles having coincident or colinear vertices
        if (!float.IsFinite(r))
        {
            return;
        }

        Vector3 sdir = vB;
        sdir.MultiplyScalar(uvC.Y).AddScaledVector(vC, -uvB.Y).MultiplyScalar(r);
        Vector3 tdir = vC;
        tdir.MultiplyScalar(uvB.X).AddScaledVector(vB, -uvC.X).MultiplyScalar(r);

        tan1[a].Add(sdir);
        tan1[b].Add(sdir);
        tan1[c].Add(sdir);

        tan2[a].Add(tdir);
        tan2[b].Add(tdir);
        tan2[c].Add(tdir);
    }

    private static void HandleTangentVertex(
        BufferAttribute normalAttribute, BufferAttribute tangentAttribute, Vector3[] tan1, Vector3[] tan2, int v)
    {
        Vector3 n = default;
        n.FromBufferAttribute(normalAttribute, v);
        Vector3 n2 = n;

        Vector3 t = tan1[v];

        // Gram-Schmidt orthogonalize
        Vector3 tmp = t;
        tmp.Sub(n.MultiplyScalar(n.Dot(t))).Normalize();

        // Calculate handedness
        Vector3 tmp2 = default;
        tmp2.CrossVectors(n2, t);
        float test = tmp2.Dot(tan2[v]);
        float w = test < 0.0f ? -1.0f : 1.0f;

        tangentAttribute.SetXYZW(v, tmp.X, tmp.Y, tmp.Z, w);
    }
}
