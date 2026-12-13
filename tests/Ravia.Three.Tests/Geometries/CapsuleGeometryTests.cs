// Ported from three.js r186 (test/unit/src/geometries/CapsuleGeometry.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): Extending, Instancing. "Standard geometry tests" runs the clone checks (the JSON round trip is not
// ported) and also compares Parameters. Ravia additions are prefixed "Ravia".

using Xunit;

namespace Ravia.Three.Tests.Geometries;

public sealed class CapsuleGeometryTests
{
    private static CapsuleGeometry[] Geometries() =>
        [
            new CapsuleGeometry(),
            new CapsuleGeometry(2),
            new CapsuleGeometry(2, 2),
            new CapsuleGeometry(2, 2, 20),
            new CapsuleGeometry(2, 2, 20, 20),
            new CapsuleGeometry(2, 2, 20, 20, 1),
        ];

    [Fact]
    public void Type()
    {
        var obj = new CapsuleGeometry();
        Assert.Equal("CapsuleGeometry", obj.Type);
    }

    [Fact]
    public void StandardGeometryTests()
    {
        CapsuleGeometry[] geometries = Geometries();
        GeometryTestUtils.RunStdGeometryTests(geometries);
        foreach (CapsuleGeometry geometry in geometries)
        {
            Assert.Equal(geometry.Parameters, geometry.Clone().Parameters);
        }
    }

    [Fact]
    public void RaviaClampsHeightAndSegments()
    {
        var capsule = new CapsuleGeometry(1, -5, 0, 1, 0);

        // height clamps to 0, capSegments to 1, radialSegments to 3, heightSegments to 1 (parameters keep the inputs)
        Assert.Equal(new CapsuleGeometryParameters(1, -5, 0, 1, 0), capsule.Parameters);
        Assert.Equal((((1 * 2) + 1) + 1) * (3 + 1), capsule.GetAttribute("position")!.Count);
        capsule.ComputeBoundingBox();
        Assert.Equal(1, capsule.BoundingBox!.Value.Max.Y, 5); // zero-height capsule is a sphere of radius 1
    }
}
