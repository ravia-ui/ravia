// Ported from three.js r186 (test/unit/utils/qunit-utils.js: runStdGeometryTests / checkGeometryClone), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): checkGeometryJsonRoundtrip (toJSON/ObjectLoader are not ported). getDifferingProp compares
// every own property; here the observable state (type, name, index, attributes, groups, draw range, bounds) is
// compared, and each test checks Parameters on the clone.

using Xunit;

namespace Ravia.Three.Tests.Geometries;

internal static class GeometryTestUtils
{
    /// <summary>Runs the standard geometry tests (clone) over <paramref name="geometries"/>.</summary>
    public static void RunStdGeometryTests(params ReadOnlySpan<BufferGeometry> geometries)
    {
        foreach (BufferGeometry geometry in geometries)
        {
            CheckGeometryClone(geometry);
        }
    }

    public static void CheckGeometryClone(BufferGeometry geom)
    {
        BufferGeometry copy = geom.Clone();
        Assert.NotEqual(geom.Uuid, copy.Uuid);
        Assert.NotEqual(geom.Id, copy.Id);
        Assert.Equal(geom.GetType(), copy.GetType());

        AssertSameState(geom, copy);
        AssertSameState(copy, geom);
    }

    private static void AssertSameState(BufferGeometry a, BufferGeometry b)
    {
        Assert.Equal(a.Type, b.Type);
        Assert.Equal(a.Name, b.Name);
        Assert.Equal(a.DrawRange, b.DrawRange);
        Assert.Equal(a.BoundingBox, b.BoundingBox);
        Assert.Equal(a.BoundingSphere, b.BoundingSphere);
        Assert.Equal(a.Groups, b.Groups);

        if (a.Index is null)
        {
            Assert.Null(b.Index);
        }
        else
        {
            Assert.NotNull(b.Index);
            Assert.NotSame(a.Index, b.Index);
            AssertSameAttribute(a.Index, b.Index);
        }

        Assert.Equal(a.Attributes.Count, b.Attributes.Count);
        for (int i = 0; i < a.Attributes.Count; i++)
        {
            KeyValuePair<string, BufferAttribute> pair = a.Attributes[i];
            BufferAttribute? other = b.GetAttribute(pair.Key);
            Assert.NotNull(other);
            Assert.NotSame(pair.Value, other);
            AssertSameAttribute(pair.Value, other);
        }
    }

    private static void AssertSameAttribute(BufferAttribute a, BufferAttribute b)
    {
        Assert.Equal(a.GetType(), b.GetType());
        Assert.Equal(a.ItemSize, b.ItemSize);
        Assert.Equal(a.Count, b.Count);
        Assert.Equal(a.Normalized, b.Normalized);
        for (int i = 0; i < a.Count; i++)
        {
            for (int c = 0; c < a.ItemSize; c++)
            {
                Assert.Equal(a.GetComponent(i, c), b.GetComponent(i, c));
            }
        }
    }
}
