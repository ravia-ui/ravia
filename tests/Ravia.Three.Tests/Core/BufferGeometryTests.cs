// Ported from three.js r186 (test/unit/src/core/BufferGeometry.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): Extending (EventDispatcher), Instancing, isBufferGeometry, toJSON, dispose without assertions
// (ported as IsDisposed), setIndex with a string. Not ported (no Float16BufferAttribute): computeBoundingBox/Sphere -
// Float16. The `ops` section of Fixtures/three-r186/geometries.json (toNonIndexedPosition, computeVertexNormals,
// centeredPosition) is checked by Geometries/GeometryOpsFixtureTests.
// Ravia additions at the end (attribute map, StructureVersion, tangents, interleaved copy, bounds reuse).

using Xunit;

namespace Ravia.Three.Tests.Core;

public sealed class BufferGeometryTests
{
    private const float DegToRad = MathF.PI / 180;

    private static bool BufferAttributeEquals(BufferAttribute a, BufferAttribute b, float tolerance = 0.0001f)
    {
        if (a.Count != b.Count || a.ItemSize != b.ItemSize)
        {
            return false;
        }

        for (int i = 0; i < a.Count; i++)
        {
            for (int c = 0; c < a.ItemSize; c++)
            {
                if (MathF.Abs(a.GetComponent(i, c) - b.GetComponent(i, c)) > tolerance)
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static Box3 GetBBForVertices(float[] vertices)
    {
        var geometry = new BufferGeometry();
        geometry.SetAttribute("position", new Float32BufferAttribute(vertices, 3));
        geometry.ComputeBoundingBox();
        return geometry.BoundingBox!.Value;
    }

    private static Sphere GetBSForVertices(float[] vertices)
    {
        var geometry = new BufferGeometry();
        geometry.SetAttribute("position", new Float32BufferAttribute(vertices, 3));
        geometry.ComputeBoundingSphere();
        return geometry.BoundingSphere!.Value;
    }

    private static float[] GetNormalsForVertices(float[] vertices)
    {
        var geometry = new BufferGeometry();
        geometry.SetAttribute("position", new Float32BufferAttribute(vertices, 3));
        geometry.ComputeVertexNormals();
        Assert.NotNull(geometry.GetAttribute("normal"));
        return ((Float32BufferAttribute)geometry.GetAttribute("normal")!).Array;
    }

    private static float[] Positions(BufferGeometry geometry) => ((Float32BufferAttribute)geometry.GetAttribute("position")!).Array;

    [Fact]
    public void Type()
    {
        Assert.Equal("BufferGeometry", new BufferGeometry().Type);
    }

    [Fact]
    public void SetIndexGetIndex()
    {
        var a = new BufferGeometry();
        int[] uint16 = [1, 2, 3];
        int[] uint32 = [65535, 65536, 65537];

        a.SetIndex(uint16);
        Assert.IsType<Uint16BufferAttribute>(a.GetIndex());
        Assert.Equal(new ushort[] { 1, 2, 3 }, ((Uint16BufferAttribute)a.GetIndex()!).Array);

        a.SetIndex(uint32);
        Assert.IsType<Uint32BufferAttribute>(a.GetIndex());
        Assert.Equal(new uint[] { 65535, 65536, 65537 }, ((Uint32BufferAttribute)a.GetIndex()!).Array);
    }

    [Fact]
    public void SetDeleteAttribute()
    {
        var geometry = new BufferGeometry();
        const string attributeName = "position";

        Assert.Null(geometry.Attributes[attributeName]);

        geometry.SetAttribute(attributeName, new Float32BufferAttribute([1, 2, 3], 1));
        Assert.NotNull(geometry.Attributes[attributeName]);

        geometry.DeleteAttribute(attributeName);
        Assert.Null(geometry.Attributes[attributeName]);
    }

    [Fact]
    public void AddGroup()
    {
        var a = new BufferGeometry();
        GeometryGroup[] expected = [new(0, 1, 0), new(1, 2, 2)];

        a.AddGroup(0, 1, 0);
        a.AddGroup(1, 2, 2);

        Assert.Equal(expected, a.Groups);

        a.ClearGroups();
        Assert.Empty(a.Groups);
    }

    [Fact]
    public void SetDrawRange()
    {
        var a = new BufferGeometry();
        a.SetDrawRange(1, 7);
        Assert.Equal(new GeometryDrawRange(1, 7), a.DrawRange);
    }

    [Fact]
    public void ApplyMatrix4()
    {
        var geometry = new BufferGeometry();
        geometry.SetAttribute("position", new Float32BufferAttribute(new float[6], 3));

        Matrix4 matrix = new();
        matrix.Set(
            1, 0, 0, 1.5f,
            0, 1, 0, -2,
            0, 0, 1, 3,
            0, 0, 0, 1);
        geometry.ApplyMatrix4(matrix);

        float[] position = Positions(geometry);
        Span<float> m = matrix.Elements;
        Assert.True(position[0] == m[12] && position[1] == m[13] && position[2] == m[14], "position was extracted from matrix");
        Assert.True(position[3] == m[12] && position[4] == m[13] && position[5] == m[14], "position was extracted from matrix twice");
        Assert.Equal(1, geometry.GetAttribute("position")!.Version);
    }

    [Fact]
    public void ApplyQuaternion()
    {
        var geometry = new BufferGeometry();
        geometry.SetAttribute("position", new Float32BufferAttribute([1, 2, 3, 4, 5, 6], 3));

        Quaternion q = new(0.5f, 0.5f, 0.5f, 0.5f);
        geometry.ApplyQuaternion(q);

        // geometry was rotated around the (1, 1, 1) axis.
        Assert.Equal([3, 1, 2, 6, 4, 5], Positions(geometry));
    }

    // three.js compares with ===; the float32 sin(π) residue needs a tolerance here.
    [Fact]
    public void RotateXYZ()
    {
        var geometry = new BufferGeometry();
        geometry.SetAttribute("position", new Float32BufferAttribute([1, 2, 3, 4, 5, 6], 3));
        float[] pos = Positions(geometry);

        geometry.RotateX(180 * DegToRad);
        AssertArray([1, -2, -3, 4, -5, -6], pos, 1e-5f);

        geometry.RotateY(180 * DegToRad);
        AssertArray([-1, -2, 3, -4, -5, 6], pos, 1e-5f);

        geometry.RotateZ(180 * DegToRad);
        AssertArray([1, 2, 3, 4, 5, 6], pos, 1e-5f);
    }

    [Fact]
    public void Translate()
    {
        var geometry = new BufferGeometry();
        geometry.SetAttribute("position", new Float32BufferAttribute([1, 2, 3, 4, 5, 6], 3));

        geometry.Translate(10, 20, 30);

        Assert.Equal([11, 22, 33, 14, 25, 36], Positions(geometry));
    }

    [Fact]
    public void Scale()
    {
        var geometry = new BufferGeometry();
        geometry.SetAttribute("position", new Float32BufferAttribute([-1, -1, -1, 2, 2, 2], 3));

        geometry.Scale(1, 2, 3);

        Assert.Equal([-1, -2, -3, 2, 4, 6], Positions(geometry));
    }

    [Fact]
    public void LookAt()
    {
        var a = new BufferGeometry();
        float[] vertices =
        [
            -1.0f, -1.0f, 1.0f,
            1.0f, -1.0f, 1.0f,
            1.0f, 1.0f, 1.0f,
            1.0f, 1.0f, 1.0f,
            -1.0f, 1.0f, 1.0f,
            -1.0f, -1.0f, 1.0f,
        ];
        a.SetAttribute("position", new Float32BufferAttribute(vertices, 3));

        float sqrt = MathF.Sqrt(2);
        var expected = new Float32BufferAttribute(
            [
                1, 0, -sqrt,
                -1, 0, -sqrt,
                -1, sqrt, 0,
                -1, sqrt, 0,
                1, sqrt, 0,
                1, 0, -sqrt,
            ],
            3);

        a.LookAt(new Vector3(0, 1, -1));

        Assert.True(BufferAttributeEquals(a.GetAttribute("position")!, expected), "Rotation is correct");
    }

    [Fact]
    public void Center()
    {
        var geometry = new BufferGeometry();
        geometry.SetAttribute("position", new Float32BufferAttribute([-1, -1, -1, 1, 1, 1, 4, 4, 4], 3));

        geometry.Center();

        // the boundingBox should go from (-1, -1, -1) to (4, 4, 4) so it has a size of (5, 5, 5)
        // after centering it the vertices should be placed between (-2.5, -2.5, -2.5) and (2.5, 2.5, 2.5)
        Assert.Equal([-2.5f, -2.5f, -2.5f, -0.5f, -0.5f, -0.5f, 2.5f, 2.5f, 2.5f], Positions(geometry));
    }

    [Fact]
    public void ComputeBoundingBox()
    {
        Box3 bb = GetBBForVertices([-1, -2, -3, 13, -2, -3.5f, -1, -20, 0, -4, 5, 6]);

        Assert.Equal(new Vector3(-4, -20, -3.5f), bb.Min);
        Assert.Equal(new Vector3(13, 5, 6), bb.Max);

        bb = GetBBForVertices([-1, -1, -1]);

        Assert.Equal(bb.Min, bb.Max);
        Assert.Equal(new Vector3(-1, -1, -1), bb.Min);
    }

    [Fact]
    public void ComputeBoundingSphere()
    {
        Sphere bs = GetBSForVertices([-10, 0, 0, 10, 0, 0]);

        Assert.Equal(10, bs.Radius);
        Assert.Equal(new Vector3(0, 0, 0), bs.Center);

        bs = GetBSForVertices([-5, 11, -3, 5, -11, 3]);
        float radius = new Vector3(5, 11, 3).Length();

        Assert.Equal(radius, bs.Radius);
        Assert.Equal(new Vector3(0, 0, 0), bs.Center);
    }

    [Fact]
    public void ComputeVertexNormals()
    {
        // get normals for a counter clockwise created triangle
        float[] normals = GetNormalsForVertices([-1, 0, 0, 1, 0, 0, 0, 1, 0]);
        Assert.Equal([0, 0, 1, 0, 0, 1, 0, 0, 1], normals);

        // get normals for a clockwise created triangle
        normals = GetNormalsForVertices([1, 0, 0, -1, 0, 0, 0, 1, 0]);
        Assert.Equal([0, 0, -1, 0, 0, -1, 0, 0, -1], normals);

        normals = GetNormalsForVertices([0, 0, 1, 0, 0, -1, 1, 1, 0]);

        // the triangle is rotated by 45 degrees to the right so the normals of the three vertices
        // should point to (1, -1, 0).normalized(): check against a perpendicular vector. three.js uses
        // Number.EPSILON (double); float32 needs an absolute tolerance of 1e-7.
        Vector3 direction = new Vector3(1, 1, 0).Normalize();
        float difference = direction.Dot(new Vector3(normals[0], normals[1], normals[2]));
        Assert.True(MathF.Abs(difference) < 1e-7f, "normal is equal to reference vector");

        // get normals for a line should be NAN because you need min a triangle to calculate normals
        // (three.js reads past the end and gets NaN; Ravia skips the incomplete triangle and leaves zeros)
        normals = GetNormalsForVertices([1, 0, 0, -1, 0, 0]);
        for (int i = 0; i < normals.Length; i++)
        {
            Assert.True(normals[i] == 0 || float.IsNaN(normals[i]), "normals can't be calculated which is good");
        }
    }

    [Fact]
    public void ComputeVertexNormalsIndexed()
    {
        float sqrt = 0.5f * MathF.Sqrt(2);
        var normal = new Float32BufferAttribute(
            [
                -1, 0, 0, -1, 0, 0, -1, 0, 0,
                sqrt, sqrt, 0, sqrt, sqrt, 0, sqrt, sqrt, 0,
            ],
            3);

        var position = new Float32BufferAttribute(
            [
                0.5f, 0.5f, 0.5f, 0.5f, 0.5f, -0.5f, 0.5f, -0.5f, 0.5f,
                0.5f, -0.5f, -0.5f, -0.5f, 0.5f, -0.5f, -0.5f, 0.5f, 0.5f,
            ],
            3);

        // the index buffer defines the same two triangles but in counter-clockwise order,
        // which should result in flipped normals.
        Matrix4 flip = new();
        flip.MakeScale(-1, -1, -1);
        BufferAttribute flippedNormals = normal.Clone().ApplyMatrix4(flip);
        var index = new Uint16BufferAttribute([0, 2, 1, 3, 5, 4], 1);

        var a = new BufferGeometry();
        a.SetAttribute("position", position);
        a.ComputeVertexNormals();
        Assert.True(BufferAttributeEquals(normal, a.GetAttribute("normal")!), "Regular geometry: first computed normals are correct");

        // a second time to see if the existing normals get properly deleted
        a.ComputeVertexNormals();
        Assert.True(BufferAttributeEquals(normal, a.GetAttribute("normal")!), "Regular geometry: second computed normals are correct");

        // indexed geometry
        a = new BufferGeometry();
        a.SetAttribute("position", position);
        a.SetIndex(index);
        a.ComputeVertexNormals();
        Assert.True(BufferAttributeEquals(flippedNormals, a.GetAttribute("normal")!), "Indexed geometry: computed normals are correct");
    }

    [Fact]
    public void ToNonIndexed()
    {
        var geometry = new BufferGeometry();
        float[] vertices = [0.5f, 0.5f, 0.5f, 0.5f, 0.5f, -0.5f, 0.5f, -0.5f, 0.5f, 0.5f, -0.5f, -0.5f];
        var index = new Uint16BufferAttribute([0, 2, 1, 2, 3, 1], 1);
        float[] expected =
        [
            0.5f, 0.5f, 0.5f, 0.5f, -0.5f, 0.5f, 0.5f, 0.5f, -0.5f,
            0.5f, -0.5f, 0.5f, 0.5f, -0.5f, -0.5f, 0.5f, 0.5f, -0.5f,
        ];

        geometry.SetAttribute("position", new Float32BufferAttribute(vertices, 3));
        geometry.SetIndex(index);

        BufferGeometry nonIndexed = geometry.ToNonIndexed();

        Assert.Equal(expected, Positions(nonIndexed));
    }

    [Fact]
    public void Clone()
    {
        var a = new BufferGeometry();
        a.SetAttribute("attribute1", new Float32BufferAttribute([1, 2, 3, 4, 5, 6], 3));
        a.SetAttribute("attribute2", new Float32BufferAttribute([0, 1, 3, 5, 6], 1));
        a.AddGroup(0, 1, 2);
        a.ComputeBoundingBox();
        a.ComputeBoundingSphere();
        a.SetDrawRange(0, 1);
        BufferGeometry b = a.Clone();

        Assert.NotSame(a, b);
        Assert.NotEqual(a.Id, b.Id);
        Assert.Equal(a.Attributes.Count, b.Attributes.Count);
        Assert.True(BufferAttributeEquals(a.GetAttribute("attribute1")!, b.GetAttribute("attribute1")!), "First attributes buffer is identical");
        Assert.True(BufferAttributeEquals(a.GetAttribute("attribute2")!, b.GetAttribute("attribute2")!), "Second attributes buffer is identical");
        Assert.Equal(a.Groups, b.Groups);
        Assert.Equal(a.BoundingBox, b.BoundingBox);
        Assert.Equal(a.BoundingSphere, b.BoundingSphere);
        Assert.Equal(a.DrawRange.Start, b.DrawRange.Start);
        Assert.Equal(a.DrawRange.Count, b.DrawRange.Count);
    }

    [Fact]
    public void Copy()
    {
        var geometry = new BufferGeometry();
        geometry.SetAttribute("attrName", new Float32BufferAttribute([1, 2, 3, 4, 5, 6], 3));
        geometry.SetAttribute("attrName2", new Float32BufferAttribute([0, 1, 3, 5, 6], 1));

        BufferGeometry copy = new BufferGeometry().Copy(geometry);

        Assert.True(copy != geometry && geometry.Id != copy.Id, "new object was created");

        foreach (KeyValuePair<string, BufferAttribute> pair in geometry.Attributes)
        {
            float[] source = ((Float32BufferAttribute)pair.Value).Array;
            float[] copied = ((Float32BufferAttribute)copy.GetAttribute(pair.Key)!).Array;
            Assert.Equal(source, copied);
        }
    }

    [Fact]
    public void Dispose()
    {
        var obj = new BufferGeometry();
        Assert.False(obj.IsDisposed);
        obj.Dispose();
        Assert.True(obj.IsDisposed);
    }

    // ---- Ravia additions ----------------------------------------------------------------------------------------

    private static void AssertArray(float[] expected, float[] actual, float tolerance)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.True(MathF.Abs(expected[i] - actual[i]) <= tolerance, $"[{i}] {actual[i]} vs {expected[i]}");
        }
    }

    [Fact]
    public void DefaultsMatchThreeJs()
    {
        var g = new BufferGeometry();
        Assert.Null(g.Index);
        Assert.Equal(0, g.Attributes.Count);
        Assert.Empty(g.Groups);
        Assert.Null(g.BoundingBox);
        Assert.Null(g.BoundingSphere);
        Assert.Equal(new GeometryDrawRange(0, int.MaxValue), g.DrawRange);
        Assert.Equal(string.Empty, g.Name);
        Assert.Null(g.UserData);
        Assert.True(new BufferGeometry().Id > g.Id);
        Assert.Equal(36, g.Uuid.Length);
        Assert.Same(g.Uuid, g.Uuid);
    }

    [Fact]
    public void AttributesAreOrderedCaseSensitiveAndReplaceable()
    {
        var g = new BufferGeometry();
        var p = new Float32BufferAttribute([0, 0, 0], 3);
        var n = new Float32BufferAttribute([0, 1, 0], 3);
        g.SetAttribute("position", p).SetAttribute("normal", n);
        Assert.Null(g.GetAttribute("Position"));
        Assert.False(g.HasAttribute("NORMAL"));
        Assert.True(g.HasAttribute("normal"));
        Assert.Equal("position", g.Attributes[0].Key);
        Assert.Same(n, g.Attributes[1].Value);

        var p2 = new Float32BufferAttribute([1, 1, 1], 3);
        g.SetAttribute("position", p2);
        Assert.Equal(2, g.Attributes.Count);
        Assert.Same(p2, g.Attributes[0].Value);

        g.DeleteAttribute("missing");
        Assert.Equal(2, g.Attributes.Count);
    }

    [Fact]
    public void StructureVersionTracksStructuralChanges()
    {
        var g = new BufferGeometry();
        int v = g.StructureVersion;
        g.SetAttribute("position", new Float32BufferAttribute([0, 0, 0], 3));
        Assert.Equal(++v, g.StructureVersion);
        g.SetIndex(new Uint16BufferAttribute([0], 1));
        Assert.Equal(++v, g.StructureVersion);
        g.AddGroup(0, 1);
        Assert.Equal(++v, g.StructureVersion);
        g.ClearGroups();
        Assert.Equal(++v, g.StructureVersion);
        g.SetDrawRange(0, 3);
        Assert.Equal(++v, g.StructureVersion);
        g.DeleteAttribute("position");
        Assert.Equal(++v, g.StructureVersion);
        g.DeleteAttribute("position");
        Assert.Equal(v, g.StructureVersion);
        g.GetAttribute("position");
        g.ComputeBoundingSphere();
        Assert.Equal(v, g.StructureVersion);
    }

    [Fact]
    public void SetIndexArrayOverloadsChooseTheThreeJsType()
    {
        var g = new BufferGeometry();
        ushort[] small = [0, 1, 2];
        g.SetIndex(small);
        Assert.Same(small, ((Uint16BufferAttribute)g.Index!).Array);

        g.SetIndex(new ushort[] { 0, 65535 });
        Assert.IsType<Uint32BufferAttribute>(g.Index);
        Assert.Equal(new uint[] { 0, 65535 }, ((Uint32BufferAttribute)g.Index!).Array);

        uint[] large = [0, 70000];
        g.SetIndex(large);
        Assert.Same(large, ((Uint32BufferAttribute)g.Index!).Array);

        g.SetIndex(new uint[] { 3, 4 });
        Assert.Equal(new ushort[] { 3, 4 }, ((Uint16BufferAttribute)g.Index!).Array);

        g.SetIndex((BufferAttribute?)null);
        Assert.Null(g.Index);
    }

    [Fact]
    public void BoundsCanBeAssignedAndCleared()
    {
        var g = new BufferGeometry();
        g.BoundingSphere = new Sphere(new Vector3(1, 2, 3), 4);
        Assert.Equal(4, g.BoundingSphere!.Value.Radius);
        g.BoundingSphere = null;
        Assert.Null(g.BoundingSphere);

        g.BoundingBox = new Box3(new Vector3(0, 0, 0), new Vector3(1, 1, 1));
        Assert.Equal(new Vector3(1, 1, 1), g.BoundingBox!.Value.Max);

        // no position: box becomes empty, sphere keeps the default radius -1
        g.ComputeBoundingBox();
        Assert.True(g.BoundingBox!.Value.IsEmpty());
        g.ComputeBoundingSphere();
        Assert.Equal(-1, g.BoundingSphere!.Value.Radius);
    }

    [Fact]
    public void ApplyMatrix4TransformsNormalsTangentsAndRecomputesBounds()
    {
        var g = new BufferGeometry();
        g.SetAttribute("position", new Float32BufferAttribute([0, 0, 0, 1, 0, 0], 3));
        g.SetAttribute("normal", new Float32BufferAttribute([0, 1, 0, 0, 1, 0], 3));
        g.SetAttribute("tangent", new Float32BufferAttribute([1, 0, 0, 1, 1, 0, 0, 1], 4));
        g.ComputeBoundingBox();
        g.ComputeBoundingSphere();

        g.RotateZ(MathF.PI / 2);

        AssertArray([-1, 0, 0, -1, 0, 0], ((Float32BufferAttribute)g.GetAttribute("normal")!).Array, 1e-6f);
        AssertArray([0, 1, 0, 1, 0, 1, 0, 1], ((Float32BufferAttribute)g.GetAttribute("tangent")!).Array, 1e-6f);
        Assert.Equal(1, g.GetAttribute("normal")!.Version);
        Assert.Equal(1, g.BoundingBox!.Value.Max.Y, 1e-6f);
        Assert.Equal(0.5f, g.BoundingSphere!.Value.Radius, 1e-6f);
    }

    [Fact]
    public void SetFromPointsCreatesThenOverwrites()
    {
        var g = new BufferGeometry();
        g.SetFromPoints([new Vector3(1, 2, 3), new Vector3(4, 5, 6)]);
        Assert.Equal([1, 2, 3, 4, 5, 6], Positions(g));

        g.SetFromPoints([new Vector3(7, 8, 9), new Vector3(1, 1, 1), new Vector3(2, 2, 2)]);
        Assert.Equal([7, 8, 9, 1, 1, 1], Positions(g));
        Assert.Equal(1, g.GetAttribute("position")!.Version);
    }

    [Fact]
    public void ComputeTangentsOnAQuad()
    {
        var g = new BufferGeometry();
        g.SetAttribute("position", new Float32BufferAttribute([0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0], 3));
        g.SetAttribute("normal", new Float32BufferAttribute([0, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1], 3));
        g.SetAttribute("uv", new Float32BufferAttribute([0, 0, 1, 0, 1, 1, 0, 1], 2));

        // missing index: logged no-op like three.js
        g.ComputeTangents();
        Assert.False(g.HasAttribute("tangent"));

        g.SetIndex(new ushort[] { 0, 1, 2, 0, 2, 3 });
        g.ComputeTangents();
        float[] tangents = ((Float32BufferAttribute)g.GetAttribute("tangent")!).Array;
        AssertArray([1, 0, 0, 1, 1, 0, 0, 1, 1, 0, 0, 1, 1, 0, 0, 1], tangents, 1e-6f);

        // with groups, mirrored uvs flip the handedness
        g.SetAttribute("uv", new Float32BufferAttribute([1, 0, 0, 0, 0, 1, 1, 1], 2));
        g.AddGroup(0, 6);
        g.ComputeTangents();
        AssertArray([-1, 0, 0, -1, -1, 0, 0, -1, -1, 0, 0, -1, -1, 0, 0, -1], ((Float32BufferAttribute)g.GetAttribute("tangent")!).Array, 1e-6f);
    }

    [Fact]
    public void NormalizeNormalsWithoutNormalIsANoOp()
    {
        var g = new BufferGeometry();
        g.NormalizeNormals();
        g.ComputeVertexNormals();
        Assert.False(g.HasAttribute("normal"));
        g.SetAttribute("normal", new Float32BufferAttribute([0, 3, 0], 3));
        g.NormalizeNormals();
        Assert.Equal([0, 1, 0], ((Float32BufferAttribute)g.GetAttribute("normal")!).Array);
    }

    [Fact]
    public void ToNonIndexedKeepsTypesNormalizedAndGroups()
    {
        var g = new BufferGeometry();
        g.SetAttribute("position", new Float32BufferAttribute([0, 0, 0, 1, 0, 0, 0, 1, 0], 3));
        g.SetAttribute("color", new Uint16BufferAttribute([0, 65535, 1, 2, 3, 4], 2, normalized: true));
        var buffer = new InterleavedBuffer([0, 0, 1, 1, 2, 2], 2);
        g.SetAttribute("uv", new InterleavedBufferAttribute(buffer, 2, 0));
        g.SetIndex(new ushort[] { 2, 1, 0 });
        g.AddGroup(0, 3, 1);

        BufferGeometry n = g.ToNonIndexed();
        Assert.Null(n.Index);
        Assert.Equal([0, 1, 0, 1, 0, 0, 0, 0, 0], Positions(n));
        var color = Assert.IsType<Uint16BufferAttribute>(n.GetAttribute("color"));
        Assert.True(color.Normalized);
        Assert.Equal(new ushort[] { 3, 4, 1, 2, 0, 65535 }, color.Array);
        var uv = Assert.IsType<Float32BufferAttribute>(n.GetAttribute("uv"));
        Assert.Equal([2, 2, 1, 1, 0, 0], uv.Array);
        Assert.Equal([new GeometryGroup(0, 3, 1)], n.Groups);

        // already non-indexed: returns itself
        Assert.Same(n, n.ToNonIndexed());
    }

    [Fact]
    public void CopyClonesIndexSharesUserDataAndKeepsInterleavedBuffersShared()
    {
        var g = new BufferGeometry { Name = "src", UserData = new object() };
        var buffer = new InterleavedBuffer([0, 0, 0, 0, 0, 1, 1, 1, 1, 1], 5);
        g.SetAttribute("position", new InterleavedBufferAttribute(buffer, 3, 0));
        g.SetAttribute("uv", new InterleavedBufferAttribute(buffer, 2, 3));
        g.SetIndex(new ushort[] { 0, 1, 0 });

        var copy = new BufferGeometry();
        copy.SetAttribute("stale", new Float32BufferAttribute([1], 1));
        copy.Copy(g);

        Assert.Equal("src", copy.Name);
        Assert.Same(g.UserData, copy.UserData);
        Assert.False(copy.HasAttribute("stale"));
        Assert.NotSame(g.Index, copy.Index);
        Assert.Equal(((Uint16BufferAttribute)g.Index!).Array, ((Uint16BufferAttribute)copy.Index!).Array);
        var p = Assert.IsType<InterleavedBufferAttribute>(copy.GetAttribute("position"));
        var uv = Assert.IsType<InterleavedBufferAttribute>(copy.GetAttribute("uv"));
        Assert.Same(p.Data, uv.Data);
        Assert.NotSame(buffer, p.Data);
    }
}
