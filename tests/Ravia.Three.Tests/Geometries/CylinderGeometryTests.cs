// Ported from three.js r186 (test/unit/src/geometries/CylinderGeometry.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): Extending, Instancing. "Standard geometry tests" runs the clone checks (the JSON round trip is not
// ported) and also compares Parameters. Ravia additions are prefixed "Ravia".

using Xunit;

namespace Ravia.Three.Tests.Geometries;

public sealed class CylinderGeometryTests
{
    private static CylinderGeometry[] Geometries() =>
        [
            new CylinderGeometry(),
            new CylinderGeometry(10),
            new CylinderGeometry(10, 20),
            new CylinderGeometry(10, 20, 30),
            new CylinderGeometry(10, 20, 30, 20),
            new CylinderGeometry(10, 20, 30, 20, 30),
            new CylinderGeometry(10, 20, 30, 20, 30, true),
            new CylinderGeometry(10, 20, 30, 20, 30, true, 0.1f),
            new CylinderGeometry(10, 20, 30, 20, 30, true, 0.1f, 2.0f),
        ];

    [Fact]
    public void Type()
    {
        var obj = new CylinderGeometry();
        Assert.Equal("CylinderGeometry", obj.Type);
    }

    [Fact]
    public void StandardGeometryTests()
    {
        CylinderGeometry[] geometries = Geometries();
        GeometryTestUtils.RunStdGeometryTests(geometries);
        foreach (CylinderGeometry geometry in geometries)
        {
            Assert.Equal(geometry.Parameters, geometry.Clone().Parameters);
        }
    }

    [Fact]
    public void RaviaTorsoAndCapGroups()
    {
        var closed = new CylinderGeometry(1, 2, 3, 4, 2);
        Assert.Equal(3, closed.Groups.Count);
        Assert.Equal(new GeometryGroup(0, 4 * 2 * 6, 0), closed.Groups[0]);
        Assert.Equal(new GeometryGroup(48, 12, 1), closed.Groups[1]);
        Assert.Equal(new GeometryGroup(60, 12, 2), closed.Groups[2]);

        var open = new CylinderGeometry(1, 2, 3, 4, 2, true);
        Assert.Single(open.Groups);

        // zero bottom radius skips the bottom cap and the degenerate bottom-row triangles
        var pointed = new CylinderGeometry(1, 0, 3, 4, 1);
        Assert.Equal(2, pointed.Groups.Count);
        Assert.Equal(new GeometryGroup(0, 12, 0), pointed.Groups[0]);
        Assert.Equal(1, pointed.Groups[1].MaterialIndex);
    }
}
