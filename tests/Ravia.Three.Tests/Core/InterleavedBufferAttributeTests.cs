// Ported from three.js r186 (test/unit/src/core/InterleavedBufferAttribute.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): Instancing without arguments, isInterleavedBufferAttribute. Ravia additions at the end.

using Xunit;

namespace Ravia.Three.Tests.Core;

public sealed class InterleavedBufferAttributeTests
{
    [Fact]
    public void Count()
    {
        var buffer = new InterleavedBuffer([1, 2, 3, 7, 8, 9], 3);
        var instance = new InterleavedBufferAttribute(buffer, 2, 0);

        Assert.Equal(2, instance.Count);
    }

    // setY, setZ and setW are calculated in the same way (three.js only tests setX; Ravia adds the rest below).
    [Fact]
    public void SetX()
    {
        var buffer = new InterleavedBuffer([1, 2, 3, 7, 8, 9], 3);
        var instance = new InterleavedBufferAttribute(buffer, 2, 0);

        instance.SetX(0, 123);
        instance.SetX(1, 321);

        Assert.True(instance.Data.Array[0] == 123 && instance.Data.Array[3] == 321, "x was calculated correct based on index and default offset");

        buffer = new InterleavedBuffer([1, 2, 3, 7, 8, 9], 3);
        instance = new InterleavedBufferAttribute(buffer, 2, 1);

        instance.SetX(0, 123);
        instance.SetX(1, 321);

        // the offset was defined as 1, so go one step further in the array
        Assert.True(instance.Data.Array[1] == 123 && instance.Data.Array[4] == 321, "x was calculated correct based on index and default offset");
    }

    // ---- Ravia additions ----------------------------------------------------------------------------------------

    private static (InterleavedBuffer Buffer, InterleavedBufferAttribute Position, InterleavedBufferAttribute Uv) MakeInterleaved()
    {
        // stride 5: x y z u v
        var buffer = new InterleavedBuffer([0, 0, 0, 0, 0, 1, 2, 3, 0.5f, 1, 4, 5, 6, 1, 0], 5);
        return (buffer, new InterleavedBufferAttribute(buffer, 3, 0), new InterleavedBufferAttribute(buffer, 2, 3));
    }

    [Fact]
    public void AccessorsHonourStrideAndOffset()
    {
        (InterleavedBuffer buffer, InterleavedBufferAttribute position, InterleavedBufferAttribute uv) = MakeInterleaved();
        Assert.Same(buffer.Array, position.Array);
        Assert.Equal(3, position.Count);
        Assert.Equal(1, position.GetX(1));
        Assert.Equal(new Vector3(4, 5, 6), new Vector3().FromBufferAttribute(position, 2));
        Assert.Equal(new Vector2(0.5f, 1), new Vector2().FromBufferAttribute(uv, 1));

        position.SetXYZ(0, 7, 8, 9);
        uv.SetXY(0, 0.25f, 0.75f);
        Assert.Equal([7, 8, 9, 0.25f, 0.75f], buffer.Array.AsSpan(0, 5).ToArray());

        position.SetY(1, -2).SetZ(1, -3);
        Assert.Equal(-2, position.GetY(1));
        Assert.Equal(-3, position.GetZ(1));

        position.SetComponent(2, 1, 50);
        Assert.Equal(50, position.GetComponent(2, 1));
        Assert.Equal(50, buffer.Array[11]);

        var four = new InterleavedBufferAttribute(new InterleavedBuffer(new float[8], 4), 4, 0);
        four.SetXYZW(1, 1, 2, 3, 4);
        four.SetW(0, 9);
        Assert.Equal(4, four.GetW(1));
        Assert.Equal(9, four.GetW(0));
    }

    [Fact]
    public void VersionUsageAndRangesForwardToTheBuffer()
    {
        (InterleavedBuffer buffer, InterleavedBufferAttribute position, InterleavedBufferAttribute uv) = MakeInterleaved();
        position.NeedsUpdate = true;
        Assert.Equal(1, buffer.Version);
        Assert.Equal(1, uv.Version);

        uv.SetUsage(BufferUsage.DynamicDraw);
        Assert.Equal(BufferUsage.DynamicDraw, buffer.Usage);
        Assert.Equal(BufferUsage.DynamicDraw, position.Usage);

        position.AddUpdateRange(0, 5);
        Assert.Same(buffer.UpdateRanges, uv.UpdateRanges);
        Assert.Single(uv.UpdateRanges);
    }

    [Fact]
    public void CloneWithoutDataDeinterleaves()
    {
        (_, _, InterleavedBufferAttribute uv) = MakeInterleaved();
        Float32BufferAttribute clone = uv.Clone();
        Assert.Equal(2, clone.ItemSize);
        Assert.Equal([0, 0, 0.5f, 1, 1, 0], clone.Array);
    }

    [Fact]
    public void CloneWithDataKeepsBuffersShared()
    {
        (InterleavedBuffer buffer, InterleavedBufferAttribute position, InterleavedBufferAttribute uv) = MakeInterleaved();
        Dictionary<InterleavedBuffer, InterleavedBuffer> data = [];
        InterleavedBufferAttribute p2 = position.Clone(data);
        InterleavedBufferAttribute uv2 = uv.Clone(data);
        Assert.Same(p2.Data, uv2.Data);
        Assert.NotSame(buffer, p2.Data);
        Assert.Equal(buffer.Array, p2.Data.Array);
        Assert.Equal(3, uv2.Offset);
    }

    [Fact]
    public void ApplyMatrix4AndTransformDirection()
    {
        (InterleavedBuffer buffer, InterleavedBufferAttribute position, _) = MakeInterleaved();
        Matrix4 m = new();
        m.MakeTranslation(1, 1, 1);
        position.ApplyMatrix4(m);
        Assert.Equal([1, 1, 1, 0, 0, 2, 3, 4, 0.5f, 1, 5, 6, 7, 1, 0], buffer.Array);

        var normals = new InterleavedBufferAttribute(new InterleavedBuffer([0, 2, 0, 9], 4), 3, 0);
        Matrix4 identity = new();
        normals.TransformDirection(identity);
        Assert.Equal([0, 1, 0, 9], normals.Array);

        Matrix3 normalMatrix = new();
        normals.SetXYZ(0, 3, 0, 0).ApplyNormalMatrix(normalMatrix);
        Assert.Equal([1, 0, 0, 9], normals.Array);
    }
}
