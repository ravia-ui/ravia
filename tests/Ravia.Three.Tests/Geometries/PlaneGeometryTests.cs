// Ported from three.js r186 (test/unit/src/geometries/PlaneGeometry.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): Extending, Instancing. "Standard geometry tests" runs the clone checks (the JSON round trip is not
// ported) and also compares Parameters. Ravia additions are prefixed "Ravia".

using Xunit;

namespace Ravia.Three.Tests.Geometries;

public sealed class PlaneGeometryTests
{
    private static PlaneGeometry[] Geometries() =>
        [
            new PlaneGeometry(),
            new PlaneGeometry(10),
            new PlaneGeometry(10, 30),
            new PlaneGeometry(10, 30, 3),
            new PlaneGeometry(10, 30, 3, 5),
        ];

    [Fact]
    public void Type()
    {
        var obj = new PlaneGeometry();
        Assert.Equal("PlaneGeometry", obj.Type);
    }

    [Fact]
    public void StandardGeometryTests()
    {
        PlaneGeometry[] geometries = Geometries();
        GeometryTestUtils.RunStdGeometryTests(geometries);
        foreach (PlaneGeometry geometry in geometries)
        {
            Assert.Equal(geometry.Parameters, geometry.Clone().Parameters);
        }
    }

    [Fact]
    public void RaviaGridLayout()
    {
        var plane = new PlaneGeometry(10, 30, 3, 5);
        BufferAttribute position = plane.GetAttribute("position")!;

        Assert.Equal(4 * 6, position.Count);
        Assert.Equal(3 * 5 * 6, plane.Index!.Count);
        Assert.Empty(plane.Groups);

        // first vertex is the top-left corner, facing +Z
        Assert.Equal(-5, position.GetX(0));
        Assert.Equal(15, position.GetY(0));
        Assert.Equal(1, plane.GetAttribute("normal")!.GetZ(0));
    }
}
