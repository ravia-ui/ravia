// Ported from three.js r186 (src/math/Spherical.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

using System.Diagnostics.CodeAnalysis;

namespace Ravia.Three;

/// <summary>
/// Spherical coordinates (three.js <c>Spherical</c>): the polar angle <see cref="Phi"/> is measured from the
/// positive y-axis and the azimuthal angle <see cref="Theta"/> from the positive z-axis. <c>new Spherical()</c> is
/// (radius 1, phi 0, theta 0); <c>default(Spherical)</c> is all zero.
/// </summary>
public struct Spherical : IEquatable<Spherical>
{
    /// <summary>The radius, or the Euclidean distance from the point to the origin.</summary>
    public float Radius;

    /// <summary>The polar angle in radians from the y (up) axis.</summary>
    public float Phi;

    /// <summary>The equator/azimuthal angle in radians around the y (up) axis.</summary>
    public float Theta;

    /// <summary>Constructs radius 1, phi 0, theta 0.</summary>
    public Spherical()
    {
        Radius = 1;
    }

    /// <summary>Constructs new spherical coordinates.</summary>
    public Spherical(float radius, float phi, float theta)
    {
        Radius = radius;
        Phi = phi;
        Theta = theta;
    }

    /// <summary>Sets the spherical components.</summary>
    [UnscopedRef]
    public ref Spherical Set(float radius, float phi, float theta)
    {
        Radius = radius;
        Phi = phi;
        Theta = theta;
        return ref this;
    }

    /// <summary>Copies the values of the given spherical coordinates to this instance.</summary>
    [UnscopedRef]
    public ref Spherical Copy(in Spherical other)
    {
        Radius = other.Radius;
        Phi = other.Phi;
        Theta = other.Theta;
        return ref this;
    }

    /// <summary>Restricts the polar angle <see cref="Phi"/> to be between 0.000001 and π − 0.000001.</summary>
    [UnscopedRef]
    public ref Spherical MakeSafe()
    {
        const float eps = 0.000001f;
        Phi = MathUtils.Clamp(Phi, eps, MathF.PI - eps);
        return ref this;
    }

    /// <summary>Sets the spherical components from the given vector.</summary>
    [UnscopedRef]
    public ref Spherical SetFromVector3(in Vector3 v) => ref SetFromCartesianCoords(v.X, v.Y, v.Z);

    /// <summary>Sets the spherical components from the given Cartesian coordinates.</summary>
    [UnscopedRef]
    public ref Spherical SetFromCartesianCoords(float x, float y, float z)
    {
        Radius = MathF.Sqrt((x * x) + (y * y) + (z * z));

        if (Radius == 0)
        {
            Theta = 0;
            Phi = 0;
        }
        else
        {
            Theta = MathF.Atan2(x, z);
            Phi = MathF.Acos(MathUtils.Clamp(y / Radius, -1, 1));
        }

        return ref this;
    }

    /// <summary>Returns a copy of these spherical coordinates.</summary>
    public readonly Spherical Clone() => this;

    /// <inheritdoc />
    public readonly bool Equals(Spherical other) => other.Radius == Radius && other.Phi == Phi && other.Theta == Theta;

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is Spherical other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() => HashCode.Combine(Radius, Phi, Theta);

    /// <inheritdoc />
    public override readonly string ToString() => $"Spherical({Radius}, {Phi}, {Theta})";
}
