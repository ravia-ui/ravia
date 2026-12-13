// Ported from three.js r186 (test/unit/src/geometries/TorusGeometry.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): Extending, Instancing. "Standard geometry tests" runs the clone checks (the JSON round trip is not
// ported) and also compares Parameters. Ravia additions are prefixed "Ravia".

using Xunit;

namespace Ravia.Three.Tests.Geometries;

public sealed class TorusGeometryTests
{
    private static TorusGeometry[] Geometries() =>
        [
            new TorusGeometry(),
            new TorusGeometry(10),
            new TorusGeometry(10, 20),
            new TorusGeometry(10, 20, 30),
            new TorusGeometry(10, 20, 30, 10),
            new TorusGeometry(10, 20, 30, 10, 2.0f),
            new TorusGeometry(10, 20, 30, 10, 2.0f, MathF.PI * 0.5f),
            new TorusGeometry(10, 20, 30, 10, 2.0f, MathF.PI * 0.5f, MathF.PI),
        ];

    [Fact]
    public void Type()
    {
        var obj = new TorusGeometry();
        Assert.Equal("TorusGeometry", obj.Type);
    }

    [Fact]
    public void StandardGeometryTests()
    {
        TorusGeometry[] geometries = Geometries();
        GeometryTestUtils.RunStdGeometryTests(geometries);
        foreach (TorusGeometry geometry in geometries)
        {
            Assert.Equal(geometry.Parameters, geometry.Clone().Parameters);
        }
    }

    [Fact]
    public void RaviaVertexAndIndexCounts()
    {
        var torus = new TorusGeometry(10, 2, 4, 10);

        Assert.Equal(5 * 11, torus.GetAttribute("position")!.Count);
        Assert.Equal(4 * 10 * 6, torus.Index!.Count);
        torus.ComputeBoundingBox();
        Assert.Equal(12, torus.BoundingBox!.Value.Max.X, 4);
        Assert.Equal(2, torus.BoundingBox!.Value.Max.Z, 4);
    }
}
