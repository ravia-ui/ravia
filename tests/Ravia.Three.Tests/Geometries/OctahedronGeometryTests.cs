// Ported from three.js r186 (test/unit/src/geometries/OctahedronGeometry.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): Extending, Instancing. "Standard geometry tests" runs the clone checks (the JSON round trip is not
// ported) and also compares Parameters. Ravia additions are prefixed "Ravia".

using Xunit;

namespace Ravia.Three.Tests.Geometries;

public sealed class OctahedronGeometryTests
{
    private static OctahedronGeometry[] Geometries() =>
        [
            new OctahedronGeometry(),
            new OctahedronGeometry(10),
            new OctahedronGeometry(10, 0),
        ];

    [Fact]
    public void Type()
    {
        var obj = new OctahedronGeometry();
        Assert.Equal("OctahedronGeometry", obj.Type);
    }

    [Fact]
    public void StandardGeometryTests()
    {
        OctahedronGeometry[] geometries = Geometries();
        GeometryTestUtils.RunStdGeometryTests(geometries);
        foreach (OctahedronGeometry geometry in geometries)
        {
            Assert.Equal(geometry.Parameters, geometry.Clone().Parameters);
        }
    }

    [Fact]
    public void RaviaFlatNormalsAtDetailZero()
    {
        var geometry = new OctahedronGeometry(1, 0);
        BufferAttribute normal = geometry.GetAttribute("normal")!;
        float s = 1 / MathF.Sqrt(3);

        // first face (0, 2, 4) is the +X+Y+Z octant: all three vertices share the face normal
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(s, normal.GetX(i), 5);
            Assert.Equal(s, normal.GetY(i), 5);
            Assert.Equal(s, normal.GetZ(i), 5);
        }
    }
}
