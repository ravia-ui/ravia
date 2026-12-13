// Ported from three.js r186 (test/unit/src/geometries/PolyhedronGeometry.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): Extending/Instancing (only instantiate; the empty-default constructor is exercised by RaviaEmptyDefaults); "type" in r186 checks BoxGeometry.type (copy-paste in the three.js suite) and is ported as PolyhedronGeometry. "Standard geometry tests" runs the clone checks (the JSON round trip is not
// ported) and also compares Parameters. Ravia additions are prefixed "Ravia".

using Xunit;

namespace Ravia.Three.Tests.Geometries;

public sealed class PolyhedronGeometryTests
{
    private static readonly float[] Vertices = [1, 1, 1, -1, -1, 1, -1, 1, -1, 1, -1, -1];

    private static readonly int[] Indices = [2, 1, 0, 0, 3, 2, 1, 3, 0, 2, 3, 1];

    private static PolyhedronGeometry[] Geometries() =>
        [
            new PolyhedronGeometry(Vertices, Indices),
        ];

    [Fact]
    public void Type()
    {
        var obj = new PolyhedronGeometry();
        Assert.Equal("PolyhedronGeometry", obj.Type);
    }

    [Fact]
    public void StandardGeometryTests()
    {
        PolyhedronGeometry[] geometries = Geometries();
        GeometryTestUtils.RunStdGeometryTests(geometries);
        foreach (PolyhedronGeometry geometry in geometries)
        {
            Assert.Equal(geometry.Parameters, geometry.Clone().Parameters);
        }
    }

    [Fact]
    public void RaviaEmptyDefaults()
    {
        var geometry = new PolyhedronGeometry();

        Assert.Empty(geometry.Parameters.Vertices);
        Assert.Empty(geometry.Parameters.Indices);
        Assert.Equal(0, geometry.GetAttribute("position")!.Count);
        Assert.Null(geometry.Index);
    }

    [Fact]
    public void RaviaSmoothNormalsWithDetail()
    {
        var geometry = new PolyhedronGeometry(Vertices, Indices, 2, 1);
        BufferAttribute position = geometry.GetAttribute("position")!;
        BufferAttribute normal = geometry.GetAttribute("normal")!;

        Assert.Same(Vertices, geometry.Parameters.Vertices);
        Assert.Equal(4 * 4 * 3, position.Count);
        for (int i = 0; i < position.Count; i++)
        {
            Assert.Equal(position.GetX(i) / 2, normal.GetX(i), 5);
            Assert.Equal(position.GetY(i) / 2, normal.GetY(i), 5);
            Assert.Equal(position.GetZ(i) / 2, normal.GetZ(i), 5);
        }
    }
}
