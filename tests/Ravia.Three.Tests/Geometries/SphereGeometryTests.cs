// Ported from three.js r186 (test/unit/src/geometries/SphereGeometry.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): Extending, Instancing. "Standard geometry tests" runs the clone checks (the JSON round trip is not
// ported) and also compares Parameters. Ravia additions are prefixed "Ravia".

using Xunit;

namespace Ravia.Three.Tests.Geometries;

public sealed class SphereGeometryTests
{
    private static SphereGeometry[] Geometries() =>
        [
            new SphereGeometry(),
            new SphereGeometry(10),
            new SphereGeometry(10, 20),
            new SphereGeometry(10, 20, 30),
            new SphereGeometry(10, 20, 30, 0.5f),
            new SphereGeometry(10, 20, 30, 0.5f, 1.0f),
            new SphereGeometry(10, 20, 30, 0.5f, 1.0f, 0.4f),
            new SphereGeometry(10, 20, 30, 0.5f, 1.0f, 0.4f, 2.0f),
        ];

    [Fact]
    public void Type()
    {
        var obj = new SphereGeometry();
        Assert.Equal("SphereGeometry", obj.Type);
    }

    [Fact]
    public void StandardGeometryTests()
    {
        SphereGeometry[] geometries = Geometries();
        GeometryTestUtils.RunStdGeometryTests(geometries);
        foreach (SphereGeometry geometry in geometries)
        {
            Assert.Equal(geometry.Parameters, geometry.Clone().Parameters);
        }
    }

    [Fact]
    public void RaviaClampsSegmentsAndSkipsPoleTriangles()
    {
        var sphere = new SphereGeometry(1, 1, 1);

        Assert.Equal(1, sphere.Parameters.WidthSegments);
        Assert.Equal((3 + 1) * (2 + 1), sphere.GetAttribute("position")!.Count);

        // full sphere: one triangle per segment in the pole rows
        Assert.Equal(3 * 2 * 3, sphere.Index!.Count);

        // partial sphere keeps both triangles per segment
        var band = new SphereGeometry(1, 3, 2, 0, MathF.PI * 2, 0.5f, 1);
        Assert.Equal(3 * 2 * 6, band.Index!.Count);
    }
}
