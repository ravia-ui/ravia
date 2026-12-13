// Ported from three.js r186 (test/unit/src/geometries/CircleGeometry.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): Extending, Instancing. "Standard geometry tests" runs the clone checks (the JSON round trip is not
// ported) and also compares Parameters. Ravia additions are prefixed "Ravia".

using Xunit;

namespace Ravia.Three.Tests.Geometries;

public sealed class CircleGeometryTests
{
    private static CircleGeometry[] Geometries() =>
        [
            new CircleGeometry(),
            new CircleGeometry(10),
            new CircleGeometry(10, 20),
            new CircleGeometry(10, 20, 0.1f),
            new CircleGeometry(10, 20, 0.1f, 0.2f),
        ];

    [Fact]
    public void Type()
    {
        var obj = new CircleGeometry();
        Assert.Equal("CircleGeometry", obj.Type);
    }

    [Fact]
    public void StandardGeometryTests()
    {
        CircleGeometry[] geometries = Geometries();
        GeometryTestUtils.RunStdGeometryTests(geometries);
        foreach (CircleGeometry geometry in geometries)
        {
            Assert.Equal(geometry.Parameters, geometry.Clone().Parameters);
        }
    }

    [Fact]
    public void RaviaClampsSegmentsToThree()
    {
        var circle = new CircleGeometry(1, 1);

        Assert.Equal(1, circle.Parameters.Segments);
        Assert.Equal(1 + 3 + 1, circle.GetAttribute("position")!.Count);
        Assert.Equal(9, circle.Index!.Count);
    }
}
