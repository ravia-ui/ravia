// Ported from three.js r186 (test/unit/src/geometries/DodecahedronGeometry.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): Extending, Instancing. "Standard geometry tests" runs the clone checks (the JSON round trip is not
// ported) and also compares Parameters. Ravia additions are prefixed "Ravia".

using Xunit;

namespace Ravia.Three.Tests.Geometries;

public sealed class DodecahedronGeometryTests
{
    private static DodecahedronGeometry[] Geometries() =>
        [
            new DodecahedronGeometry(),
            new DodecahedronGeometry(10),
            new DodecahedronGeometry(10, 0),
        ];

    [Fact]
    public void Type()
    {
        var obj = new DodecahedronGeometry();
        Assert.Equal("DodecahedronGeometry", obj.Type);
    }

    [Fact]
    public void StandardGeometryTests()
    {
        DodecahedronGeometry[] geometries = Geometries();
        GeometryTestUtils.RunStdGeometryTests(geometries);
        foreach (DodecahedronGeometry geometry in geometries)
        {
            Assert.Equal(geometry.Parameters, geometry.Clone().Parameters);
        }
    }

    [Fact]
    public void RaviaHidesPolyhedronParameters()
    {
        var geometry = new DodecahedronGeometry(2, 1);
        PolyhedronGeometry asPolyhedron = geometry;

        Assert.Equal(new DodecahedronGeometryParameters(2, 1), geometry.Parameters);
        Assert.Equal(60, asPolyhedron.Parameters.Vertices.Length);
        Assert.Equal(108, asPolyhedron.Parameters.Indices.Length);
        Assert.Equal(2, asPolyhedron.Parameters.Radius);
    }
}
