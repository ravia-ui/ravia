// Ported from three.js r186 (test/unit/src/geometries/IcosahedronGeometry.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): Extending, Instancing. "Standard geometry tests" runs the clone checks (the JSON round trip is not
// ported) and also compares Parameters. Ravia additions are prefixed "Ravia".

using Xunit;

namespace Ravia.Three.Tests.Geometries;

public sealed class IcosahedronGeometryTests
{
    private static IcosahedronGeometry[] Geometries() =>
        [
            new IcosahedronGeometry(),
            new IcosahedronGeometry(10),
            new IcosahedronGeometry(10, 0),
        ];

    [Fact]
    public void Type()
    {
        var obj = new IcosahedronGeometry();
        Assert.Equal("IcosahedronGeometry", obj.Type);
    }

    [Fact]
    public void StandardGeometryTests()
    {
        IcosahedronGeometry[] geometries = Geometries();
        GeometryTestUtils.RunStdGeometryTests(geometries);
        foreach (IcosahedronGeometry geometry in geometries)
        {
            Assert.Equal(geometry.Parameters, geometry.Clone().Parameters);
        }
    }

    [Fact]
    public void RaviaSubdivisionVertexCount()
    {
        // 20 faces × (detail + 1)² triangles × 3 vertices, all at the given radius
        var geometry = new IcosahedronGeometry(3, 2);
        BufferAttribute position = geometry.GetAttribute("position")!;
        Assert.Equal(20 * 9 * 3, position.Count);
        Vector3 v = default;
        for (int i = 0; i < position.Count; i++)
        {
            Assert.Equal(3, v.FromBufferAttribute(position, i).Length(), 5);
        }
    }
}
