// Ported from three.js r186 (test/unit/src/core/BufferAttribute.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): "Instancing" with a plain JS array (C# arrays are typed), isBufferAttribute, onUpload, toJSON,
// and the Extending/Instancing instanceof checks of every subclass. Not ported (types not provided):
// Int8/Uint8/Uint8Clamped/Int16/Int32/Float16 attributes. three.js `new BufferAttribute(...)` maps to
// Float32BufferAttribute (BufferAttribute is abstract). Ravia additions at the end cover wrap-not-copy, normalized
// integer semantics, update ranges and the matrix helpers.

using Xunit;

namespace Ravia.Three.Tests.Core;

public sealed class BufferAttributeTests
{
    [Fact]
    public void SetUsage()
    {
        var attr = new Float32BufferAttribute([], 1);
        attr.SetUsage(BufferUsage.DynamicDraw);

        Assert.Equal(BufferUsage.DynamicDraw, attr.Usage);
    }

    [Fact]
    public void Copy()
    {
        var attr = new Float32BufferAttribute([1, 2, 3, 4, 5, 6], 3);
        attr.SetUsage(BufferUsage.DynamicDraw);
        attr.NeedsUpdate = true;

        var attrCopy = new Float32BufferAttribute([], 1).Copy(attr);

        Assert.Equal(attr.Count, attrCopy.Count);
        Assert.Equal(attr.ItemSize, attrCopy.ItemSize);
        Assert.Equal(attr.Usage, attrCopy.Usage);
        Assert.Equal(attr.Array.Length, attrCopy.Array.Length);
        Assert.True(attr.Version == 1 && attrCopy.Version == 0, "version is not copied which is good");
    }

    [Fact]
    public void CopyAt()
    {
        var attr = new Float32BufferAttribute([1, 2, 3, 4, 5, 6, 7, 8, 9], 3);
        var attr2 = new Float32BufferAttribute(new float[9], 3);

        attr2.CopyAt(1, attr, 2);
        attr2.CopyAt(0, attr, 1);
        attr2.CopyAt(2, attr, 0);

        float[] i = attr.Array;
        float[] i2 = attr2.Array; // should be [4, 5, 6, 7, 8, 9, 1, 2, 3]

        Assert.True(i2[0] == i[3] && i2[1] == i[4] && i2[2] == i[5], "chunk copied to correct place");
        Assert.True(i2[3] == i[6] && i2[4] == i[7] && i2[5] == i[8], "chunk copied to correct place");
        Assert.True(i2[6] == i[0] && i2[7] == i[1] && i2[8] == i[2], "chunk copied to correct place");
    }

    [Fact]
    public void CopyArray()
    {
        float[] f32a = [5, 6, 7, 8];
        var a = new Float32BufferAttribute([1, 2, 3, 4], 2, false);

        a.CopyArray(f32a);

        Assert.Equal(f32a, a.Array);
    }

    [Fact]
    public void Set()
    {
        float[] f32a = [1, 2, 3, 4];
        var a = new Float32BufferAttribute(f32a, 2, false);
        float[] expected = [9, 2, 8, 4];

        a.Set([9]);
        a.Set([8], 2);

        Assert.Equal(expected, a.Array);
    }

    [Fact]
    public void SetXYZWGetXYZW()
    {
        float[] f32a = [1, 2, 3, 4, 5, 6, 7, 8];
        var a = new Float32BufferAttribute(f32a, 4, false);
        float[] expected = [1, 2, -3, -4, -5, -6, 7, 8];

        a.SetX(1, a.GetX(1) * -1);
        a.SetY(1, a.GetY(1) * -1);
        a.SetZ(0, a.GetZ(0) * -1);
        a.SetW(0, a.GetW(0) * -1);

        Assert.Equal(expected, a.Array);
    }

    [Fact]
    public void SetXY()
    {
        var a = new Float32BufferAttribute([1, 2, 3, 4], 2, false);
        float[] expected = [-1, -2, 3, 4];

        a.SetXY(0, -1, -2);

        Assert.Equal(expected, a.Array);
    }

    [Fact]
    public void SetXYZ()
    {
        var a = new Float32BufferAttribute([1, 2, 3, 4, 5, 6], 3, false);
        float[] expected = [1, 2, 3, -4, -5, -6];

        a.SetXYZ(1, -4, -5, -6);

        Assert.Equal(expected, a.Array);
    }

    [Fact]
    public void SetXYZW()
    {
        var a = new Float32BufferAttribute([1, 2, 3, 4], 4, false);
        float[] expected = [-1, -2, -3, -4];

        a.SetXYZW(0, -1, -2, -3, -4);

        Assert.Equal(expected, a.Array);
    }

    [Fact]
    public void Clone()
    {
        var attr = new Float32BufferAttribute([1, 2, 3, 4, 0.12f, -12], 2);
        Float32BufferAttribute attrCopy = attr.Clone();

        Assert.Equal(attr.Array.Length, attrCopy.Array.Length);
        Assert.Equal(attr.Array, attrCopy.Array);
        Assert.NotSame(attr.Array, attrCopy.Array);
    }

    [Fact]
    public void Count()
    {
        Assert.Equal(2, new Float32BufferAttribute([1, 2, 3, 4, 5, 6], 3).Count);
    }

    // ---- Ravia additions ----------------------------------------------------------------------------------------

    [Fact]
    public void ConstructorWrapsCallerArrayWithoutCopying()
    {
        float[] data = [1, 2, 3];
        var attr = new Float32BufferAttribute(data, 3);
        Assert.Same(data, attr.Array);
        attr.SetX(0, 9);
        Assert.Equal(9, data[0]);

        var allocated = new Uint16BufferAttribute(4, 2);
        Assert.Equal(8, allocated.Array.Length);
        Assert.Equal(4, allocated.Count);
        Assert.Throws<ArgumentOutOfRangeException>(() => new Float32BufferAttribute([], 0));
    }

    [Fact]
    public void IdsIncreaseAndNameDefaultsToEmpty()
    {
        var a = new Float32BufferAttribute([], 1);
        var b = new Uint32BufferAttribute([], 1);
        Assert.True(b.Id > a.Id);
        Assert.Equal(string.Empty, a.Name);
        Assert.Equal(BufferUsage.StaticDraw, a.Usage);
        Assert.Equal(0, a.Version);
    }

    [Fact]
    public void NeedsUpdateFalseDoesNotBumpVersion()
    {
        var attr = new Float32BufferAttribute([1], 1);
        attr.NeedsUpdate = false;
        Assert.Equal(0, attr.Version);
        attr.NeedsUpdate = true;
        attr.NeedsUpdate = true;
        Assert.Equal(2, attr.Version);
    }

    [Fact]
    public void UpdateRanges()
    {
        var attr = new Float32BufferAttribute(new float[12], 3);
        Assert.Empty(attr.UpdateRanges);
        attr.AddUpdateRange(1, 2);
        attr.AddUpdateRange(6, 3);
        Assert.Equal([(1, 2), (6, 3)], attr.UpdateRanges);
        attr.ClearUpdateRanges();
        Assert.Empty(attr.UpdateRanges);
    }

    [Fact]
    public void GetSetComponent()
    {
        var attr = new Float32BufferAttribute([1, 2, 3, 4, 5, 6], 3);
        Assert.Equal(5, attr.GetComponent(1, 1));
        attr.SetComponent(1, 2, 60);
        Assert.Equal(60, attr.Array[5]);
    }

    [Fact]
    public void NormalizedUint16RoundTripsLikeThreeJs()
    {
        var attr = new Uint16BufferAttribute(new ushort[4], 2, normalized: true);
        attr.SetXY(0, 1, 0.5f);
        attr.SetXY(1, 0, 0.25f);

        // normalize(): Math.round(v * 65535)
        Assert.Equal(65535, attr.Array[0]);
        Assert.Equal(32768, attr.Array[1]);
        Assert.Equal(16384, attr.Array[3]);

        // denormalize(): v / 65535
        Assert.Equal(1f, attr.GetX(0));
        Assert.Equal(32768f / 65535f, attr.GetY(0), 1e-6f);
    }

    [Fact]
    public void NormalizedUint32RoundTripsLikeThreeJs()
    {
        var attr = new Uint32BufferAttribute(new uint[2], 1, normalized: true);
        attr.SetX(0, 1);
        attr.SetX(1, 0.5f);
        Assert.Equal(4294967295u, attr.Array[0]);
        Assert.Equal(2147483648u, attr.Array[1]);
        Assert.Equal(1f, attr.GetX(0));
        Assert.Equal(0.5f, attr.GetX(1), 1e-6f);
    }

    [Fact]
    public void IntegerStoresFollowJavaScriptTypedArrayConversion()
    {
        var u16 = new Uint16BufferAttribute(new ushort[4], 1);
        u16.SetX(0, 1.7f);
        u16.SetX(1, -1);
        u16.SetX(2, 65537);
        u16.SetX(3, float.NaN);
        Assert.Equal([1, 65535, 1, 0], u16.Array);

        var u32 = new Uint32BufferAttribute(new uint[2], 1);
        u32.SetX(0, -1);
        u32.SetX(1, float.PositiveInfinity);
        Assert.Equal([uint.MaxValue, 0u], u32.Array);
    }

    [Fact]
    public void IntegerIndexAccessors()
    {
        var u16 = new Uint16BufferAttribute([0, 1, 2], 1);
        u16.SetIndex(1, 7);
        Assert.Equal(7, u16.GetIndex(1));

        var u32 = new Uint32BufferAttribute([0, 70000], 1);
        Assert.Equal(70000, u32.GetIndex(1));
        u32.SetIndex(0, 123456);
        Assert.Equal(123456u, u32.Array[0]);
    }

    [Fact]
    public void TypedSetCopyArrayCopyAndClone()
    {
        var u16 = new Uint16BufferAttribute([1, 2, 3, 4], 2) { Name = "idx" };
        u16.Set([9], 1).CopyArray([5]);
        Assert.Equal([5, 9, 3, 4], u16.Array);
        Uint16BufferAttribute u16Clone = u16.Clone();
        Assert.Equal(u16.Array, u16Clone.Array);
        Assert.NotSame(u16.Array, u16Clone.Array);
        Assert.Equal("idx", u16Clone.Name);
        Assert.Equal(2, u16Clone.ItemSize);

        var u32 = new Uint32BufferAttribute([1, 2], 1);
        u32.Set([7], 1).CopyArray([6]);
        Assert.Equal([6u, 7u], u32.Array);
        Uint32BufferAttribute u32Clone = u32.Clone();
        Assert.Equal(u32.Array, u32Clone.Array);
        Assert.Equal(u32.Array, new Uint32BufferAttribute([], 1).Copy(u32).Array);

        var f32 = new Float32BufferAttribute(2, 3);
        Assert.Equal(6, f32.Array.Length);
    }

    [Fact]
    public void ApplyMatrix3OnItemSize2And3()
    {
        Matrix3 m = new();
        m.Set(2, 0, 1, 0, 3, 0, 0, 0, 1);

        var a2 = new Float32BufferAttribute([1, 1], 2);
        a2.ApplyMatrix3(m);
        Assert.Equal([3, 3], a2.Array);

        var a3 = new Float32BufferAttribute([1, 1, 1], 3);
        a3.ApplyMatrix3(m);
        Assert.Equal([3, 3, 1], a3.Array);

        var a4 = new Float32BufferAttribute([1, 1, 1, 1], 4);
        a4.ApplyMatrix3(m);
        Assert.Equal([1, 1, 1, 1], a4.Array);
    }

    [Fact]
    public void ApplyMatrix4NormalMatrixAndTransformDirection()
    {
        Matrix4 m = new();
        m.MakeTranslation(1, 2, 3);
        var points = new Float32BufferAttribute([0, 0, 0, 1, 1, 1], 3);
        points.ApplyMatrix4(m);
        Assert.Equal([1, 2, 3, 2, 3, 4], points.Array);

        Matrix4 scale = new();
        scale.MakeScale(2, 1, 1);
        var dirs = new Float32BufferAttribute([3, 0, 0], 3);
        dirs.TransformDirection(scale);
        Assert.Equal([1, 0, 0], dirs.Array);

        Matrix3 normalMatrix = new();
        normalMatrix.GetNormalMatrix(scale);
        var normals = new Float32BufferAttribute([0, 4, 0], 3);
        normals.ApplyNormalMatrix(normalMatrix);
        Assert.Equal([0, 1, 0], normals.Array);
    }
}
