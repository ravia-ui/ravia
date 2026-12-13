// Ravia-specific Object3D behaviour (plan A4–A7): ChildCollection, overloads, tags, pivot, ids, ref properties and
// the process-wide static defaults (ported from the DEFAULT_UP / DEFAULT_MATRIX_AUTO_UPDATE tests of three.js r186
// test/unit/src/core/Object3D.tests.js, MIT License, Copyright © 2010-2026 three.js authors; see
// src/Ravia.Three/THIRD-PARTY-NOTICES.md).

using Xunit;

namespace Ravia.Three.Tests.Core;

public sealed class Object3DRaviaTests
{
    [Fact]
    public void AddSelfAndNullAreIgnored()
    {
        var a = new Object3D();
        a.Add(a);
        a.Add((Object3D)null!);
        Assert.Equal(0, a.Children.Count);
        Assert.Null(a.Parent);
    }

    [Fact]
    public void AddSpanOverloadAddsInOrderAndReparents()
    {
        var a = new Object3D();
        var b = new Object3D();
        var c1 = new Object3D();
        var c2 = new Object3D();
        var c3 = new Object3D();

        b.Add(c2);
        a.Add(c1, c2, c3);

        Assert.Equal(3, a.Children.Count);
        Assert.Same(c1, a.Children[0]);
        Assert.Same(c2, a.Children[1]);
        Assert.Same(c3, a.Children[2]);
        Assert.Equal(0, b.Children.Count);
        Assert.Same(a, c2.Parent);

        a.Remove(c1, c2, c3);
        Assert.Equal(0, a.Children.Count);
        Assert.Null(c3.Parent);

        // Removing a non-child is a no-op.
        a.Remove(c1);
        Assert.Equal(0, a.Children.Count);
    }

    [Fact]
    public void ChildCollectionIsReadOnlyView()
    {
        var a = new Object3D();
        var c1 = new Object3D();
        var c2 = new Object3D();
        a.Add(c1, c2);

        Assert.True(a.Children.Contains(c1));
        Assert.False(a.Children.Contains(a));
        Assert.Equal(1, a.Children.IndexOf(c2));
        Assert.Equal(new[] { c1, c2 }, a.Children.ToArray());

        int count = 0;
        foreach (Object3D child in a.Children)
        {
            Assert.Same(a, child.Parent);
            count++;
        }

        Assert.Equal(2, count);
        Assert.Throws<ArgumentOutOfRangeException>(() => a.Children[2]);
    }

    [Fact]
    public void IdsAreUniqueAndUuidIsLazyAndStable()
    {
        var a = new Object3D();
        var b = new Object3D();
        Assert.NotEqual(a.Id, b.Id);

        string uuid = a.Uuid;
        Assert.Equal(36, uuid.Length);
        Assert.Same(uuid, a.Uuid);
        a.Uuid = "custom";
        Assert.Equal("custom", a.Uuid);
    }

    [Fact]
    public void TagsHoldOneReferenceTypedValue()
    {
        var a = new Object3D();
        Assert.False(a.TryGetTag<string>(out _));

        a.SetTag("hello");
        Assert.True(a.TryGetTag(out string? text));
        Assert.Equal("hello", text);
        Assert.False(a.TryGetTag<List<int>>(out _));

        var list = new List<int>();
        a.SetTag(list);
        Assert.False(a.TryGetTag<string>(out _));
        Assert.True(a.TryGetTag(out List<int>? got));
        Assert.Same(list, got);

        Object3D clone = a.Clone();
        Assert.True(clone.TryGetTag(out List<int>? cloned));
        Assert.Same(list, cloned);

        a.SetTag<string>(null);
        Assert.False(a.TryGetTag<List<int>>(out _));
    }

    [Fact]
    public void RefPropertiesWriteThrough()
    {
        var a = new Object3D();
        a.Position = (0, 0, 5);
        a.Position.X += 1;
        a.Scale.Set(2, 2, 2);
        a.Up = (0, 0, 1);
        a.Layers.Enable(3);

        Assert.Equal(new Vector3(1, 0, 5), a.Position);
        Assert.Equal(new Vector3(2, 2, 2), a.Scale);
        Assert.Equal(new Vector3(0, 0, 1), a.Up);
        Assert.True(a.Layers.IsEnabled(3));
        Assert.Equal(new Matrix3(), a.NormalMatrix);
        Assert.Equal(new Matrix4(), a.ModelViewMatrix);
    }

    [Fact]
    public void PivotOffsetsRotationAndScale()
    {
        var a = new Object3D();
        Assert.Null(a.Pivot);

        a.Pivot = new Vector3(1, 0, 0);
        a.Rotation.Z = MathF.PI / 2;
        a.UpdateMatrix();

        // Rotating 90° about z around (1, 0, 0) maps the origin to (1, -1, 0).
        Vector3 origin = default;
        origin.ApplyMatrix4(a.Matrix);
        Assert.Equal(1, origin.X, 5);
        Assert.Equal(-1, origin.Y, 5);
        Assert.Equal(0, origin.Z, 5);

        // The pivot itself stays fixed.
        Vector3 pivot = new(1, 0, 0);
        pivot.ApplyMatrix4(a.Matrix);
        Assert.Equal(1, pivot.X, 5);
        Assert.Equal(0, pivot.Y, 5);

        Object3D copy = new Object3D().Copy(a);
        Assert.Equal(a.Pivot, copy.Pivot);
        a.Pivot = null;
        Assert.Null(a.Pivot);
    }

    [Fact]
    public void ToStringNamesTypeAndId()
    {
        var a = new Object3D();
        Assert.Equal($"Object3D#{a.Id}", a.ToString());
        a.Name = "box";
        Assert.Equal($"Object3D#{a.Id} 'box'", a.ToString());
    }

    [Fact]
    public void AddAndAttachRejectCycles()
    {
        var a = new Object3D();
        var b = new Object3D();
        var c = new Object3D();
        a.Add(b);
        b.Add(c);

        c.Add(a);
        Assert.Null(a.Parent);
        Assert.Equal(0, c.Children.Count);

        c.Attach(a);
        Assert.Null(a.Parent);
        a.Attach(a);
        Assert.Null(a.Parent);
        Assert.Same(a, b.Parent);

        a.UpdateMatrixWorld();
        int count = 0;
        a.Traverse(_ => count++);
        Assert.Equal(3, count);
    }
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class Object3DStaticDefaultsCollection
{
    public const string Name = "Object3D static defaults";
}

[Collection(Object3DStaticDefaultsCollection.Name)]
public sealed class Object3DStaticDefaultsTests
{
    [Fact]
    public void DefaultUp()
    {
        Vector3 currentDefaultUp = Object3D.DefaultUp;
        try
        {
            Assert.Equal(new Vector3(0, 1, 0), Object3D.DefaultUp);
            Assert.Equal(new Vector3(0, 1, 0), new Object3D().Up);

            Object3D.DefaultUp.Set(0, 0, 1);
            Assert.Equal(new Vector3(0, 0, 1), new Object3D().Up);
        }
        finally
        {
            Object3D.DefaultUp = currentDefaultUp;
        }
    }

    [Fact]
    public void DefaultMatrixAutoUpdate()
    {
        bool current = Object3D.DefaultMatrixAutoUpdate;
        try
        {
            Assert.True(current);
            Assert.True(new Object3D().MatrixAutoUpdate);

            Object3D.DefaultMatrixAutoUpdate = false;
            Assert.False(new Object3D().MatrixAutoUpdate);
        }
        finally
        {
            Object3D.DefaultMatrixAutoUpdate = current;
        }
    }

    [Fact]
    public void DefaultMatrixWorldAutoUpdate()
    {
        bool current = Object3D.DefaultMatrixWorldAutoUpdate;
        try
        {
            Assert.True(current);
            Assert.True(new Object3D().MatrixWorldAutoUpdate);

            Object3D.DefaultMatrixWorldAutoUpdate = false;
            Assert.False(new Object3D().MatrixWorldAutoUpdate);
        }
        finally
        {
            Object3D.DefaultMatrixWorldAutoUpdate = current;
        }
    }
}
