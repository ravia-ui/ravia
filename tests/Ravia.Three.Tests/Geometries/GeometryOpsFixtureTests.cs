// Data-driven checks of the `ops` section of Fixtures/three-r186/geometries.json (plan m10a, non-blocking
// BufferGeometry row): ToNonIndexed on BoxGeometry(1, 2, 3, 2, 1, 1), ComputeVertexNormals after deleting the normal
// attribute of the same box, and SphereGeometry(1, 6, 4).Translate(1, 2, 3).Center() positions, within 1e-5.

using System.Text.Json;
using Xunit;
using static Ravia.Three.Tests.Fixtures.FixtureLoader;

namespace Ravia.Three.Tests.Geometries;

public sealed class GeometryOpsFixtureTests
{
    private const float Tolerance = 1e-5f;

    private static JsonElement Ops => Load("geometries").GetProperty("ops");

    [Fact]
    public void ToNonIndexedPositionMatchesThreeJs()
    {
        var box = new BoxGeometry(1, 2, 3, 2, 1, 1);
        BufferGeometry nonIndexed = box.ToNonIndexed();

        Assert.Null(nonIndexed.Index);
        AssertValues(Ops.GetProperty("toNonIndexedPosition"), nonIndexed.GetAttribute("position")!, "toNonIndexedPosition");
    }

    [Fact]
    public void ComputeVertexNormalsMatchesThreeJs()
    {
        var recomputed = new BoxGeometry(1, 2, 3, 2, 1, 1);
        recomputed.DeleteAttribute("normal");
        recomputed.ComputeVertexNormals();

        AssertValues(Ops.GetProperty("computeVertexNormals"), recomputed.GetAttribute("normal")!, "computeVertexNormals");
    }

    [Fact]
    public void CenteredPositionMatchesThreeJs()
    {
        BufferGeometry centered = new SphereGeometry(1, 6, 4).Translate(1, 2, 3).Center();

        AssertValues(Ops.GetProperty("centeredPosition"), centered.GetAttribute("position")!, "centeredPosition");
    }

    private static void AssertValues(JsonElement expected, BufferAttribute actual, string context)
    {
        Assert.True(expected.GetArrayLength() == actual.Count * actual.ItemSize, $"{context} length: expected {expected.GetArrayLength()}, got {actual.Count * actual.ItemSize}");
        int i = 0;
        foreach (JsonElement item in expected.EnumerateArray())
        {
            double value = item.GetDouble();
            float got = actual.GetComponent(i / actual.ItemSize, i % actual.ItemSize);
            Assert.True(System.Math.Abs(value - got) <= Tolerance, $"{context}[{i}]: expected {Format(value)}, got {Format(got)}");
            i++;
        }
    }
}
