// Zero-GC guard (plan m10a test #8 row, AGENTS.md invariant 1) for wave 3: material property writes, attribute
// accessors + NeedsUpdate, bounding-sphere recompute, Clock.GetDelta and Timer.Update must not allocate.

using Ravia.Testing;
using Xunit;

namespace Ravia.Three.Tests.Core;

public sealed class ZeroAllocationGeometryTests
{
    private static float _sink;
    private static double _dsink;

    [Fact]
    public void GeometryMaterialAndClockHotPathsAllocateNothing()
    {
        var material = new MeshBasicMaterial();
        var position = new Float32BufferAttribute(new float[300], 3);
        var index = new Uint16BufferAttribute(new ushort[30], 1);
        var geometry = new BufferGeometry();
        geometry.SetAttribute("position", position);
        geometry.SetIndex(index);
        geometry.ComputeBoundingSphere();
        geometry.ComputeBoundingBox();
        var clock = new Clock();
        clock.GetDelta();
        var timer = new Timer();

        ZeroGcAssert.AssertZeroAllocations(
            () =>
            {
                material.Color = 0xff0000;
                material.Color.SetHex(0x00ff00);
                material.Opacity = 0.5f;
                material.Side = Side.Double;
                material.Side = Side.Front;

                for (int i = 0; i < position.Count; i++)
                {
                    position.SetXYZ(i, i, position.GetY(i) + 1, position.GetZ(i));
                    _sink += position.GetX(i);
                }

                index.SetIndex(0, 3);
                _sink += index.GetIndex(0);
                position.NeedsUpdate = true;

                geometry.ComputeBoundingSphere();
                geometry.ComputeBoundingBox();
                _sink += geometry.BoundingSphere!.Value.Radius + geometry.BoundingBox!.Value.Max.Y;

                _dsink += clock.GetDelta();
                timer.Update();
                timer.Update(1000);
                _dsink += timer.GetDelta() + timer.GetElapsed();
            },
            label: "Material/BufferAttribute/BufferGeometry.ComputeBounding*/Clock/Timer");

        Assert.True(float.IsFinite(_sink) && double.IsFinite(_dsink));
    }
}
