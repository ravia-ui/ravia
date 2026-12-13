// Ported from three.js r186 (test/unit/src/geometries/RingGeometry.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): Extending, Instancing. "Standard geometry tests" runs the clone checks (the JSON round trip is not
// ported) and also compares Parameters. Ravia additions are prefixed "Ravia".

using Xunit;

namespace Ravia.Three.Tests.Geometries;

public sealed class RingGeometryTests
{
    private static RingGeometry[] Geometries() =>
        [
            new RingGeometry(),
            new RingGeometry(10),
            new RingGeometry(10, 60),
            new RingGeometry(10, 60, 12),
            new RingGeometry(10, 60, 12, 14),
            new RingGeometry(10, 60, 12, 14, 0.1f),
            new RingGeometry(10, 60, 12, 14, 0.1f, 2.0f),
        ];

    [Fact]
    public void Type()
    {
        var obj = new RingGeometry();
        Assert.Equal("RingGeometry", obj.Type);
    }

    [Fact]
    public void StandardGeometryTests()
    {
        RingGeometry[] geometries = Geometries();
        GeometryTestUtils.RunStdGeometryTests(geometries);
        foreach (RingGeometry geometry in geometries)
        {
            Assert.Equal(geometry.Parameters, geometry.Clone().Parameters);
        }
    }

    [Fact]
    public void RaviaClampsSegments()
    {
        var ring = new RingGeometry(0.5f, 1, 1, 0);

        Assert.Equal(new RingGeometryParameters(0.5f, 1, 1, 0, 0, MathF.PI * 2), ring.Parameters);
        Assert.Equal((3 + 1) * (1 + 1), ring.GetAttribute("position")!.Count);
        Assert.Equal(3 * 6, ring.Index!.Count);
    }
}
