// Zero-GC guard (plan m10a test #8 row, AGENTS.md invariant 1) for wave 5: primitive geometries are built at setup
// time, but the steady-state reuse paths on them — animating positions, recomputing bounds and re-normalizing
// normals on a TorusKnotGeometry, reading Parameters — must not allocate.

using Ravia.Testing;
using Xunit;

namespace Ravia.Three.Tests.Geometries;

public sealed class ZeroAllocationPrimitiveTests
{
    private static float _sink;

    [Fact]
    public void PrimitiveGeometryReusePathsAllocateNothing()
    {
        var knot = new TorusKnotGeometry();
        var box = new BoxGeometry(1, 2, 3, 2, 2, 2);
        BufferAttribute position = knot.GetAttribute("position")!;
        knot.ComputeBoundingSphere();
        knot.ComputeBoundingBox();
        box.ComputeBoundingSphere();

        ZeroGcAssert.AssertZeroAllocations(
            () =>
            {
                for (int i = 0; i < position.Count; i++)
                {
                    position.SetY(i, position.GetY(i) * 1.0001f);
                }

                position.NeedsUpdate = true;
                knot.ComputeBoundingSphere();
                knot.ComputeBoundingBox();
                knot.NormalizeNormals();
                box.ComputeBoundingSphere();
                _sink += knot.BoundingSphere!.Value.Radius + knot.BoundingBox!.Value.Max.Z + box.BoundingSphere!.Value.Radius;
                _sink += knot.Parameters.Radius + box.Parameters.Depth + knot.Groups.Count;
            },
            label: "TorusKnotGeometry/BoxGeometry bounds recompute + attribute writes");

        Assert.True(float.IsFinite(_sink));
    }
}
