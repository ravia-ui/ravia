// Ported from three.js r186 (test/unit/src/geometries/ConeGeometry.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): Extending, Instancing. "Standard geometry tests" runs the clone checks (the JSON round trip is not
// ported) and also compares Parameters. Ravia additions are prefixed "Ravia".

using Xunit;

namespace Ravia.Three.Tests.Geometries;

public sealed class ConeGeometryTests
{
    private static ConeGeometry[] Geometries() =>
        [
            new ConeGeometry(),
        ];

    [Fact]
    public void Type()
    {
        var obj = new ConeGeometry();
        Assert.Equal("ConeGeometry", obj.Type);
    }

    [Fact]
    public void StandardGeometryTests()
    {
        ConeGeometry[] geometries = Geometries();
        GeometryTestUtils.RunStdGeometryTests(geometries);
        foreach (ConeGeometry geometry in geometries)
        {
            Assert.Equal(geometry.Parameters, geometry.Clone().Parameters);
        }
    }

    [Fact]
    public void RaviaIsACylinderWithZeroTopRadius()
    {
        var cone = new ConeGeometry(2, 3, 5, 1, false, 0.5f, 4);
        CylinderGeometry asCylinder = cone;

        Assert.Equal(new ConeGeometryParameters(2, 3, 5, 1, false, 0.5f, 4), cone.Parameters);
        Assert.Equal(new CylinderGeometryParameters(0, 2, 3, 5, 1, false, 0.5f, 4), asCylinder.Parameters);

        // no top cap: torso (material 0) + bottom cap (material 2)
        Assert.Equal(2, cone.Groups.Count);
        Assert.Equal(0, cone.Groups[0].MaterialIndex);
        Assert.Equal(2, cone.Groups[1].MaterialIndex);
        Assert.Equal(5 * 3, cone.Groups[0].Count);

        ConeGeometry clone = cone.Clone();
        Assert.Equal(((CylinderGeometry)cone).Parameters, ((CylinderGeometry)clone).Parameters);
    }
}
