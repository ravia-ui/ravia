// Ported from three.js r186 (src/math/Triangle.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// getInterpolatedAttribute has Vector2/Vector3/Vector4 target overloads that read only the components the target
// has (three.js always reads four, which may run into the next vertex). Methods that return `target`
// or `null` in three.js return bool here (target is zeroed on false, like three.js). getInterpolation has
// Vector2/Vector3/Vector4 overloads.

using System.Diagnostics.CodeAnalysis;

namespace Ravia.Three;

/// <summary>A geometric triangle defined by three vectors (three.js <c>Triangle</c>).</summary>
public struct Triangle : IEquatable<Triangle>
{
    /// <summary>The first corner of the triangle.</summary>
    public Vector3 A;

    /// <summary>The second corner of the triangle.</summary>
    public Vector3 B;

    /// <summary>The third corner of the triangle.</summary>
    public Vector3 C;

    /// <summary>Constructs a triangle from three corners.</summary>
    public Triangle(in Vector3 a, in Vector3 b, in Vector3 c)
    {
        A = a;
        B = b;
        C = c;
    }

    /// <summary>Writes the unit normal of the triangle <paramref name="a"/>, <paramref name="b"/>, <paramref name="c"/> into <paramref name="target"/> (zero if degenerate).</summary>
    public static ref Vector3 GetNormal(in Vector3 a, in Vector3 b, in Vector3 c, ref Vector3 target)
    {
        target.SubVectors(c, b);
        Vector3 v0 = default;
        v0.SubVectors(a, b);
        target.Cross(v0);

        float targetLengthSq = target.LengthSq();
        if (targetLengthSq > 0)
        {
            return ref target.MultiplyScalar(1 / MathF.Sqrt(targetLengthSq));
        }

        return ref target.Set(0, 0, 0);
    }

    /// <summary>
    /// Computes the barycentric coordinates of <paramref name="point"/> with respect to the triangle and writes them
    /// into <paramref name="target"/>. Returns false (target zeroed) for a degenerate triangle.
    /// </summary>
    public static bool GetBarycoord(in Vector3 point, in Vector3 a, in Vector3 b, in Vector3 c, ref Vector3 target)
    {
        Vector3 v0 = default, v1 = default, v2 = default;
        v0.SubVectors(c, a);
        v1.SubVectors(b, a);
        v2.SubVectors(point, a);

        float dot00 = v0.Dot(v0);
        float dot01 = v0.Dot(v1);
        float dot02 = v0.Dot(v2);
        float dot11 = v1.Dot(v1);
        float dot12 = v1.Dot(v2);

        float denom = (dot00 * dot11) - (dot01 * dot01);

        // collinear or singular triangle
        if (denom == 0)
        {
            target.Set(0, 0, 0);
            return false;
        }

        float invDenom = 1 / denom;
        float u = ((dot11 * dot02) - (dot01 * dot12)) * invDenom;
        float v = ((dot00 * dot12) - (dot01 * dot02)) * invDenom;

        // barycentric coordinates must always sum to 1
        target.Set(1 - u - v, v, u);
        return true;
    }

    /// <summary>Returns true if the given point, projected onto the triangle's plane, lies within the triangle.</summary>
    public static bool ContainsPoint(in Vector3 point, in Vector3 a, in Vector3 b, in Vector3 c)
    {
        Vector3 v3 = default;

        // if the triangle is degenerate then we can't contain a point
        if (!GetBarycoord(point, a, b, c, ref v3))
        {
            return false;
        }

        return v3.X >= 0 && v3.Y >= 0 && (v3.X + v3.Y) <= 1;
    }

    /// <summary>
    /// Interpolates the attributes <paramref name="v1"/>–<paramref name="v3"/> at <paramref name="point"/> and writes
    /// the result into <paramref name="target"/>. Returns false (target zeroed) for a degenerate triangle.
    /// </summary>
    public static bool GetInterpolation(in Vector3 point, in Vector3 p1, in Vector3 p2, in Vector3 p3, in Vector2 v1, in Vector2 v2, in Vector2 v3, ref Vector2 target)
    {
        Vector3 bary = default;
        if (!GetBarycoord(point, p1, p2, p3, ref bary))
        {
            target.Set(0, 0);
            return false;
        }

        target.SetScalar(0).AddScaledVector(v1, bary.X).AddScaledVector(v2, bary.Y).AddScaledVector(v3, bary.Z);
        return true;
    }

    /// <summary>
    /// Interpolates the attributes <paramref name="v1"/>–<paramref name="v3"/> at <paramref name="point"/> and writes
    /// the result into <paramref name="target"/>. Returns false (target zeroed) for a degenerate triangle.
    /// </summary>
    public static bool GetInterpolation(in Vector3 point, in Vector3 p1, in Vector3 p2, in Vector3 p3, in Vector3 v1, in Vector3 v2, in Vector3 v3, ref Vector3 target)
    {
        Vector3 bary = default;
        if (!GetBarycoord(point, p1, p2, p3, ref bary))
        {
            target.Set(0, 0, 0);
            return false;
        }

        target.SetScalar(0).AddScaledVector(v1, bary.X).AddScaledVector(v2, bary.Y).AddScaledVector(v3, bary.Z);
        return true;
    }

    /// <summary>
    /// Interpolates the attributes <paramref name="v1"/>–<paramref name="v3"/> at <paramref name="point"/> and writes
    /// the result into <paramref name="target"/>. Returns false (target zeroed) for a degenerate triangle.
    /// </summary>
    public static bool GetInterpolation(in Vector3 point, in Vector3 p1, in Vector3 p2, in Vector3 p3, in Vector4 v1, in Vector4 v2, in Vector4 v3, ref Vector4 target)
    {
        Vector3 bary = default;
        if (!GetBarycoord(point, p1, p2, p3, ref bary))
        {
            target.Set(0, 0, 0, 0);
            return false;
        }

        target.SetScalar(0).AddScaledVector(v1, bary.X).AddScaledVector(v2, bary.Y).AddScaledVector(v3, bary.Z);
        return true;
    }

    /// <summary>Returns true if the triangle is oriented towards the given direction.</summary>
    public static bool IsFrontFacing(in Vector3 a, in Vector3 b, in Vector3 c, in Vector3 direction)
    {
        Vector3 v0 = default, v1 = default;
        v0.SubVectors(c, b);
        v1.SubVectors(a, b);

        // strictly front facing
        return v0.Cross(v1).Dot(direction) < 0;
    }

    /// <summary>
    /// Interpolates the attribute items <paramref name="i1"/>, <paramref name="i2"/>, <paramref name="i3"/> with the
    /// given barycentric coordinates and stores the result in <paramref name="target"/>.
    /// </summary>
    public static ref Vector2 GetInterpolatedAttribute(BufferAttribute attr, int i1, int i2, int i3, in Vector3 barycoord, ref Vector2 target)
    {
        Vector2 v0 = default, v1 = default, v2 = default;
        v0.FromBufferAttribute(attr, i1);
        v1.FromBufferAttribute(attr, i2);
        v2.FromBufferAttribute(attr, i3);
        target.SetScalar(0);
        target.AddScaledVector(v0, barycoord.X);
        target.AddScaledVector(v1, barycoord.Y);
        target.AddScaledVector(v2, barycoord.Z);
        return ref target;
    }

    /// <summary>
    /// Interpolates the attribute items <paramref name="i1"/>, <paramref name="i2"/>, <paramref name="i3"/> with the
    /// given barycentric coordinates and stores the result in <paramref name="target"/>.
    /// </summary>
    public static ref Vector3 GetInterpolatedAttribute(BufferAttribute attr, int i1, int i2, int i3, in Vector3 barycoord, ref Vector3 target)
    {
        Vector3 v0 = default, v1 = default, v2 = default;
        v0.FromBufferAttribute(attr, i1);
        v1.FromBufferAttribute(attr, i2);
        v2.FromBufferAttribute(attr, i3);
        target.SetScalar(0);
        target.AddScaledVector(v0, barycoord.X);
        target.AddScaledVector(v1, barycoord.Y);
        target.AddScaledVector(v2, barycoord.Z);
        return ref target;
    }

    /// <summary>
    /// Interpolates the attribute items <paramref name="i1"/>, <paramref name="i2"/>, <paramref name="i3"/> with the
    /// given barycentric coordinates and stores the result in <paramref name="target"/> (reads four components).
    /// </summary>
    public static ref Vector4 GetInterpolatedAttribute(BufferAttribute attr, int i1, int i2, int i3, in Vector3 barycoord, ref Vector4 target)
    {
        Vector4 v0 = default, v1 = default, v2 = default;
        v0.FromBufferAttribute(attr, i1);
        v1.FromBufferAttribute(attr, i2);
        v2.FromBufferAttribute(attr, i3);
        target.SetScalar(0);
        target.AddScaledVector(v0, barycoord.X);
        target.AddScaledVector(v1, barycoord.Y);
        target.AddScaledVector(v2, barycoord.Z);
        return ref target;
    }

    /// <summary>Sets the triangle's corners.</summary>
    [UnscopedRef]
    public ref Triangle Set(in Vector3 a, in Vector3 b, in Vector3 c)
    {
        A = a;
        B = b;
        C = c;
        return ref this;
    }

    /// <summary>Sets the triangle's corners from the given points at the given indices.</summary>
    [UnscopedRef]
    public ref Triangle SetFromPointsAndIndices(ReadOnlySpan<Vector3> points, int i0, int i1, int i2)
    {
        A = points[i0];
        B = points[i1];
        C = points[i2];
        return ref this;
    }

    /// <summary>Sets the triangle's corners from items <paramref name="i0"/>, <paramref name="i1"/>, <paramref name="i2"/> of the given attribute.</summary>
    [UnscopedRef]
    public ref Triangle SetFromAttributeAndIndices(BufferAttribute attribute, int i0, int i1, int i2)
    {
        A.FromBufferAttribute(attribute, i0);
        B.FromBufferAttribute(attribute, i1);
        C.FromBufferAttribute(attribute, i2);
        return ref this;
    }

    /// <summary>Returns a copy of this triangle.</summary>
    public readonly Triangle Clone() => this;

    /// <summary>Copies the given triangle into this instance.</summary>
    [UnscopedRef]
    public ref Triangle Copy(in Triangle triangle)
    {
        A = triangle.A;
        B = triangle.B;
        C = triangle.C;
        return ref this;
    }

    /// <summary>Returns the area of the triangle.</summary>
    public readonly float GetArea()
    {
        Vector3 v0 = default, v1 = default;
        v0.SubVectors(C, B);
        v1.SubVectors(A, B);
        return v0.Cross(v1).Length() * 0.5f;
    }

    /// <summary>Writes the midpoint (centroid) of the triangle into <paramref name="target"/>.</summary>
    public readonly ref Vector3 GetMidpoint(ref Vector3 target)
    {
        target.AddVectors(A, B).Add(C).MultiplyScalar(1f / 3);
        return ref target;
    }

    /// <summary>Writes the unit normal of the triangle into <paramref name="target"/>.</summary>
    public readonly ref Vector3 GetNormal(ref Vector3 target)
    {
        GetNormal(A, B, C, ref target);
        return ref target;
    }

    /// <summary>Writes a plane based on the triangle into <paramref name="target"/>.</summary>
    public readonly ref Plane GetPlane(ref Plane target)
    {
        target.SetFromCoplanarPoints(A, B, C);
        return ref target;
    }

    /// <summary>
    /// Computes the barycentric coordinates of <paramref name="point"/> with respect to this triangle. Returns false
    /// (target zeroed) for a degenerate triangle.
    /// </summary>
    public readonly bool GetBarycoord(in Vector3 point, ref Vector3 target) => GetBarycoord(point, A, B, C, ref target);

    /// <summary>Interpolates the given attributes at <paramref name="point"/> (false for a degenerate triangle).</summary>
    public readonly bool GetInterpolation(in Vector3 point, in Vector2 v1, in Vector2 v2, in Vector2 v3, ref Vector2 target) =>
        GetInterpolation(point, A, B, C, v1, v2, v3, ref target);

    /// <summary>Interpolates the given attributes at <paramref name="point"/> (false for a degenerate triangle).</summary>
    public readonly bool GetInterpolation(in Vector3 point, in Vector3 v1, in Vector3 v2, in Vector3 v3, ref Vector3 target) =>
        GetInterpolation(point, A, B, C, v1, v2, v3, ref target);

    /// <summary>Interpolates the given attributes at <paramref name="point"/> (false for a degenerate triangle).</summary>
    public readonly bool GetInterpolation(in Vector3 point, in Vector4 v1, in Vector4 v2, in Vector4 v3, ref Vector4 target) =>
        GetInterpolation(point, A, B, C, v1, v2, v3, ref target);

    /// <summary>Returns true if the given point, projected onto the triangle's plane, lies within the triangle.</summary>
    public readonly bool ContainsPoint(in Vector3 point) => ContainsPoint(point, A, B, C);

    /// <summary>Returns true if the triangle is oriented towards the given direction.</summary>
    public readonly bool IsFrontFacing(in Vector3 direction) => IsFrontFacing(A, B, C, direction);

    /// <summary>Returns true if this triangle intersects the given box.</summary>
    public readonly bool IntersectsBox(in Box3 box) => box.IntersectsTriangle(this);

    /// <summary>Writes the closest point on the triangle to the given point into <paramref name="target"/>.</summary>
    public readonly ref Vector3 ClosestPointToPoint(in Vector3 p, ref Vector3 target)
    {
        float v, w;

        // algorithm thanks to Real-Time Collision Detection by Christer Ericson,
        // published by Morgan Kaufmann Publishers, (c) 2005 Elsevier Inc.,
        // under the accompanying license; see chapter 5.1.5 for detailed explanation.
        // basically, we're distinguishing which of the voronoi regions of the triangle
        // the point lies in with the minimum amount of redundant computation.
        Vector3 vab = default, vac = default, vap = default;
        vab.SubVectors(B, A);
        vac.SubVectors(C, A);
        vap.SubVectors(p, A);
        float d1 = vab.Dot(vap);
        float d2 = vac.Dot(vap);
        if (d1 <= 0 && d2 <= 0)
        {
            // vertex region of A; barycentric coords (1, 0, 0)
            target.Copy(A);
            return ref target;
        }

        Vector3 vbp = default;
        vbp.SubVectors(p, B);
        float d3 = vab.Dot(vbp);
        float d4 = vac.Dot(vbp);
        if (d3 >= 0 && d4 <= d3)
        {
            // vertex region of B; barycentric coords (0, 1, 0)
            target.Copy(B);
            return ref target;
        }

        float vc = (d1 * d4) - (d3 * d2);
        if (vc <= 0 && d1 >= 0 && d3 <= 0)
        {
            v = d1 / (d1 - d3);

            // edge region of AB; barycentric coords (1-v, v, 0)
            target.Copy(A).AddScaledVector(vab, v);
            return ref target;
        }

        Vector3 vcp = default;
        vcp.SubVectors(p, C);
        float d5 = vab.Dot(vcp);
        float d6 = vac.Dot(vcp);
        if (d6 >= 0 && d5 <= d6)
        {
            // vertex region of C; barycentric coords (0, 0, 1)
            target.Copy(C);
            return ref target;
        }

        float vb = (d5 * d2) - (d1 * d6);
        if (vb <= 0 && d2 >= 0 && d6 <= 0)
        {
            w = d2 / (d2 - d6);

            // edge region of AC; barycentric coords (1-w, 0, w)
            target.Copy(A).AddScaledVector(vac, w);
            return ref target;
        }

        float va = (d3 * d6) - (d5 * d4);
        if (va <= 0 && (d4 - d3) >= 0 && (d5 - d6) >= 0)
        {
            Vector3 vbc = default;
            vbc.SubVectors(C, B);
            w = (d4 - d3) / ((d4 - d3) + (d5 - d6));

            // edge region of BC; barycentric coords (0, 1-w, w)
            target.Copy(B).AddScaledVector(vbc, w);
            return ref target;
        }

        // face region
        float denom = 1 / (va + vb + vc);

        // u = va * denom
        v = vb * denom;
        w = vc * denom;

        target.Copy(A).AddScaledVector(vab, v).AddScaledVector(vac, w);

        return ref target;
    }

    /// <inheritdoc />
    public readonly bool Equals(Triangle other) => other.A.Equals(A) && other.B.Equals(B) && other.C.Equals(C);

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is Triangle other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() => HashCode.Combine(A, B, C);

    /// <inheritdoc />
    public override readonly string ToString() => $"Triangle({A}, {B}, {C})";
}
