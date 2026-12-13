// Ported from three.js r186 (test/unit/src/geometries/BoxGeometry.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): Extending, Instancing, toJSON: parametric serialization for untransformed geometry, toJSON: attribute serialization after translate(), toJSON: clone of a transformed geometry preserves _transformed (toJSON is not ported). "Standard geometry tests" runs the clone checks (the JSON round trip is not
// ported) and also compares Parameters. Ravia additions are prefixed "Ravia".

using Xunit;

namespace Ravia.Three.Tests.Geometries;

public sealed class BoxGeometryTests
{
    private static BoxGeometry[] Geometries() =>
        [
            new BoxGeometry(),
            new BoxGeometry(10, 20, 30),
            new BoxGeometry(10, 20, 30, 2, 3, 4),
        ];

    [Fact]
    public void Type()
    {
        var obj = new BoxGeometry();
        Assert.Equal("BoxGeometry", obj.Type);
    }

    [Fact]
    public void StandardGeometryTests()
    {
        BoxGeometry[] geometries = Geometries();
        GeometryTestUtils.RunStdGeometryTests(geometries);
        foreach (BoxGeometry geometry in geometries)
        {
            Assert.Equal(geometry.Parameters, geometry.Clone().Parameters);
        }
    }

    [Fact]
    public void RaviaSixGroupsAndSegmentedVertexCount()
    {
        var box = new BoxGeometry(10, 20, 30, 2, 3, 4);

        // (w+1)(h+1) + (w+1)(h+1) for ±X uses depth×height segments, etc.
        int expected = 2 * (((4 + 1) * (3 + 1)) + ((2 + 1) * (4 + 1)) + ((2 + 1) * (3 + 1)));
        Assert.Equal(expected, box.GetAttribute("position")!.Count);
        Assert.Equal(6, box.Groups.Count);
        for (int i = 0; i < 6; i++)
        {
            Assert.Equal(i, box.Groups[i].MaterialIndex);
        }

        Assert.Equal(box.Index!.Count, box.Groups[5].Start + box.Groups[5].Count);
    }

    [Fact]
    public void RaviaCopyFromOtherTypeKeepsParameters()
    {
        var box = new BoxGeometry(2, 3, 4);
        box.Copy(new PlaneGeometry());

        Assert.Equal(new BoxGeometryParameters(2, 3, 4, 1, 1, 1), box.Parameters);
        Assert.Equal(4, box.GetAttribute("position")!.Count);
    }
}
