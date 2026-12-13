// Ported from three.js r186 (test/unit/src/math/Spherical.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// propEqual/notPropEqual are ported as Equals. JS doubles become floats: constants are computed in float.

using Xunit;
using static Ravia.Three.Tests.Math.MathConstants;

namespace Ravia.Three.Tests.Math;

public sealed class SphericalTests
{
    private const float Radius = 10.0f;
    private static readonly float Phi = MathF.Acos(-0.5f);
    private static readonly float Theta = MathF.Sqrt(MathF.PI) * Phi;

    [Fact]
    public void Instancing()
    {
        Spherical a = new();
        Assert.Equal(1.0f, a.Radius);
        Assert.Equal(0, a.Phi);
        Assert.Equal(0, a.Theta);

        a = new Spherical(Radius, Phi, Theta);
        Assert.Equal(Radius, a.Radius);
        Assert.Equal(Phi, a.Phi);
        Assert.Equal(Theta, a.Theta);
    }

    [Fact]
    public void Set()
    {
        Spherical a = new();
        a.Set(Radius, Phi, Theta);
        Assert.Equal(Radius, a.Radius);
        Assert.Equal(Phi, a.Phi);
        Assert.Equal(Theta, a.Theta);
    }

    [Fact]
    public void Clone()
    {
        Spherical a = new(Radius, Phi, Theta);
        Spherical b = a.Clone();
        Assert.Equal(a, b);

        a.Radius = 2.0f;
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void Copy()
    {
        Spherical a = new(Radius, Phi, Theta);
        Spherical b = new();
        b.Copy(a);
        Assert.Equal(a, b);

        a.Radius = 2.0f;
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void MakeSafe()
    {
        const float eps = 0.000001f; // from source
        const float tooLow = 0.0f;
        const float tooHigh = MathF.PI;
        const float justRight = 1.5f;
        Spherical a = new(1, tooLow, 0);

        a.MakeSafe();
        Assert.Equal(eps, a.Phi);

        a.Set(1, tooHigh, 0);
        a.MakeSafe();
        Assert.Equal(MathF.PI - eps, a.Phi);

        a.Set(1, justRight, 0);
        a.MakeSafe();
        Assert.Equal(justRight, a.Phi);
    }

    [Fact]
    public void SetFromVector3()
    {
        Spherical a = new(1, 1, 1);
        Vector3 b = new(0, 0, 0);
        Vector3 c = new(MathF.PI, 1, -MathF.PI);
        Spherical expected = new(4.554032147688322f, 1.3494066171539107f, 2.356194490192345f);

        a.SetFromVector3(b);
        Assert.Equal(0, a.Radius);
        Assert.Equal(0, a.Phi);
        Assert.Equal(0, a.Theta);

        a.SetFromVector3(c);
        Assert.True(MathF.Abs(a.Radius - expected.Radius) <= Eps, "Normal vector: check radius");
        Assert.True(MathF.Abs(a.Phi - expected.Phi) <= Eps, "Normal vector: check phi");
        Assert.True(MathF.Abs(a.Theta - expected.Theta) <= Eps, "Normal vector: check theta");

        // Vector3.SetFromSpherical (wave 2) inverts SetFromVector3.
        Vector3 back = default;
        back.SetFromSpherical(a);
        Assert.True(back.DistanceTo(c) <= Eps, $"SetFromSpherical round trip: {back}");
    }

    [Fact]
    public void SetFromCartesianCoords()
    {
        Spherical a = new(1, 1, 1);
        Spherical expected = new(4.554032147688322f, 1.3494066171539107f, 2.356194490192345f);

        a.SetFromCartesianCoords(0, 0, 0);
        Assert.Equal(0, a.Radius);
        Assert.Equal(0, a.Phi);
        Assert.Equal(0, a.Theta);

        a.SetFromCartesianCoords(MathF.PI, 1, -MathF.PI);
        Assert.True(MathF.Abs(a.Radius - expected.Radius) <= Eps, "Normal vector: check radius");
        Assert.True(MathF.Abs(a.Phi - expected.Phi) <= Eps, "Normal vector: check phi");
        Assert.True(MathF.Abs(a.Theta - expected.Theta) <= Eps, "Normal vector: check theta");
    }
}
