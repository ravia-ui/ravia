// Ported from three.js r186 (test/unit/src/geometries/TetrahedronGeometry.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): Extending, Instancing. "Standard geometry tests" runs the clone checks (the JSON round trip is not
// ported) and also compares Parameters. Ravia additions are prefixed "Ravia".

using Xunit;

namespace Ravia.Three.Tests.Geometries;

public sealed class TetrahedronGeometryTests
{
    private static TetrahedronGeometry[] Geometries() =>
        [
            new TetrahedronGeometry(),
            new TetrahedronGeometry(10),
            new TetrahedronGeometry(10, 0),
        ];

    [Fact]
    public void Type()
    {
        var obj = new TetrahedronGeometry();
        Assert.Equal("TetrahedronGeometry", obj.Type);
    }

    [Fact]
    public void StandardGeometryTests()
    {
        TetrahedronGeometry[] geometries = Geometries();
        GeometryTestUtils.RunStdGeometryTests(geometries);
        foreach (TetrahedronGeometry geometry in geometries)
        {
            Assert.Equal(geometry.Parameters, geometry.Clone().Parameters);
        }
    }

    [Fact]
    public void RaviaFourFlatFaces()
    {
        var geometry = new TetrahedronGeometry(10);
        BufferAttribute position = geometry.GetAttribute("position")!;

        Assert.Equal(12, position.Count);
        Assert.Null(geometry.Index);
        geometry.ComputeBoundingSphere();
        Assert.Equal(10, geometry.BoundingSphere!.Value.Radius, 4);
    }
}
