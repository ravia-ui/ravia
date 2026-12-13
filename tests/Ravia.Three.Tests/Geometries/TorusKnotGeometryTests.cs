// Ported from three.js r186 (test/unit/src/geometries/TorusKnotGeometry.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): Extending, Instancing. "Standard geometry tests" runs the clone checks (the JSON round trip is not
// ported) and also compares Parameters. Ravia additions are prefixed "Ravia".

using Xunit;

namespace Ravia.Three.Tests.Geometries;

public sealed class TorusKnotGeometryTests
{
    private static TorusKnotGeometry[] Geometries() =>
        [
            new TorusKnotGeometry(),
            new TorusKnotGeometry(10),
            new TorusKnotGeometry(10, 20),
            new TorusKnotGeometry(10, 20, 30),
            new TorusKnotGeometry(10, 20, 30, 10),
            new TorusKnotGeometry(10, 20, 30, 10, 3, 2),
        ];

    [Fact]
    public void Type()
    {
        var obj = new TorusKnotGeometry();
        Assert.Equal("TorusKnotGeometry", obj.Type);
    }

    [Fact]
    public void StandardGeometryTests()
    {
        TorusKnotGeometry[] geometries = Geometries();
        GeometryTestUtils.RunStdGeometryTests(geometries);
        foreach (TorusKnotGeometry geometry in geometries)
        {
            Assert.Equal(geometry.Parameters, geometry.Clone().Parameters);
        }
    }

    [Fact]
    public void RaviaNormalsAreUnitAndCountsMatch()
    {
        var knot = new TorusKnotGeometry(10, 2, 30, 10, 3, 2);
        BufferAttribute normal = knot.GetAttribute("normal")!;

        Assert.Equal(31 * 11, normal.Count);
        Assert.Equal(30 * 10 * 6, knot.Index!.Count);
        Vector3 v = default;
        for (int i = 0; i < normal.Count; i++)
        {
            Assert.Equal(1, v.FromBufferAttribute(normal, i).Length(), 5);
        }
    }
}
