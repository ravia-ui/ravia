// Ported from three.js r186 (test/unit/src/core/InterleavedBuffer.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): Instancing without arguments, isInterleavedBuffer, onUpload. Ravia additions at the end.

using Xunit;

namespace Ravia.Three.Tests.Core;

public sealed class InterleavedBufferTests
{
    private static void CheckInstanceAgainstCopy(InterleavedBuffer instance, InterleavedBuffer copiedInstance)
    {
        for (int i = 0; i < instance.Array.Length; i++)
        {
            Assert.Equal(instance.Array[i], copiedInstance.Array[i]);
        }

        Assert.Equal(instance.Stride, copiedInstance.Stride);
        Assert.Equal(BufferUsage.DynamicDraw, copiedInstance.Usage);
    }

    [Fact]
    public void NeedsUpdate()
    {
        var a = new InterleavedBuffer([1, 2, 3, 4], 2);
        a.NeedsUpdate = true;

        Assert.Equal(1, a.Version);
    }

    [Fact]
    public void SetUsage()
    {
        var instance = new InterleavedBuffer([], 1);
        instance.SetUsage(BufferUsage.DynamicDraw);

        Assert.Equal(BufferUsage.DynamicDraw, instance.Usage);
    }

    [Fact]
    public void Copy()
    {
        var instance = new InterleavedBuffer([1, 2, 3, 7, 8, 9], 3);
        instance.SetUsage(BufferUsage.DynamicDraw);

        CheckInstanceAgainstCopy(instance, instance.Copy(instance));
        CheckInstanceAgainstCopy(instance, new InterleavedBuffer([], 1).Copy(instance));
    }

    [Fact]
    public void CopyAt()
    {
        var a = new InterleavedBuffer([1, 2, 3, 4, 5, 6, 7, 8, 9], 3);
        var b = new InterleavedBuffer(new float[9], 3);
        float[] expected = [4, 5, 6, 7, 8, 9, 1, 2, 3];

        b.CopyAt(1, a, 2);
        b.CopyAt(0, a, 1);
        b.CopyAt(2, a, 0);

        Assert.Equal(expected, b.Array);
    }

    [Fact]
    public void Set()
    {
        var instance = new InterleavedBuffer([1, 2, 3, 7, 8, 9], 3);
        instance.Set([0, -1]);

        Assert.True(instance.Array[0] == 0 && instance.Array[1] == -1, "replace at first by default");
    }

    [Fact]
    public void Count()
    {
        var instance = new InterleavedBuffer([1, 2, 3, 7, 8, 9], 3);
        Assert.Equal(2, instance.Count);
    }

    // ---- Ravia additions ----------------------------------------------------------------------------------------

    [Fact]
    public void CloneCopiesArrayStrideAndUsage()
    {
        float[] data = [1, 2, 3, 4];
        var instance = new InterleavedBuffer(data, 2).SetUsage(BufferUsage.DynamicDraw);
        Assert.Same(data, instance.Array);

        InterleavedBuffer clone = instance.Clone();
        Assert.NotSame(instance.Array, clone.Array);
        CheckInstanceAgainstCopy(instance, clone);
    }

    [Fact]
    public void UuidIsLazyAndStable()
    {
        var instance = new InterleavedBuffer([1], 1);
        string uuid = instance.Uuid;
        Assert.Equal(36, uuid.Length);
        Assert.Same(uuid, instance.Uuid);
        instance.Uuid = "custom";
        Assert.Equal("custom", instance.Uuid);
    }

    [Fact]
    public void UpdateRanges()
    {
        var instance = new InterleavedBuffer(new float[8], 4);
        instance.AddUpdateRange(0, 4);
        Assert.Single(instance.UpdateRanges);
        instance.ClearUpdateRanges();
        Assert.Empty(instance.UpdateRanges);
    }
}
