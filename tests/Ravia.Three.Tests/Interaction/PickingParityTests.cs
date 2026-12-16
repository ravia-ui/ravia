using System.Text.Json;
using Ravia.Three.Loaders;
using Xunit;

namespace Ravia.Three.Tests.Interaction;

public sealed class PickingParityTests
{
    [Fact]
    public void R186NestedMirroredCameras()
    {
        using JsonDocument data = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Interaction", "picking.json")));
        var root = new Group { Position = (0, 0, -1), Scale = (-2, 1, .5f) };
        var cube = new Mesh(new BoxGeometry());
        cube.Rotation.Y = .3f;
        root.Add(cube);
        root.UpdateMatrixWorld();
        using var picker = new Raycaster();
        int i = 0;
        foreach (Camera camera in new Camera[] { new PerspectiveCamera(50, 1, .1f, 100), new OrthographicCamera(-1, 1, 1, -1, .1f, 100) })
        {
            camera.Position.Z = 5;
            camera.UpdateMatrixWorld();
            picker.SetFromCamera(new Vector2(.11f, -.08f), camera);
            Assert.Same(camera, picker.Camera);
            Intersection hit = Assert.Single(picker.IntersectObject(root));
            JsonElement expected = data.RootElement[i++];
            float[] values = [hit.Distance, hit.FaceIndex, hit.Point.X, hit.Point.Y, hit.Point.Z,
                hit.Uv!.Value.X, hit.Uv.Value.Y, hit.Normal!.Value.X, hit.Normal.Value.Y, hit.Normal.Value.Z];
            for (int j = 0; j < values.Length; j++)
            {
                Assert.InRange(MathF.Abs(expected[j].GetSingle() - values[j]), 0, .00001f);
            }
        }

        root.Scale.Y = 0;
        root.UpdateMatrixWorld();
        Assert.Empty(picker.IntersectObject(root));
    }

    private sealed class Imported(BufferGeometry geometry) : Mesh(geometry), ISourcePrimitive
    {
        public GltfSourceIds SourceIds => new(12, 3, 5);
    }

    [Fact]
    public void LayersSidesRangesAndTies()
    {
        var interleaved = new InterleavedBuffer([9, 0, 0, 0, 9, 1, 0, 0, 9, 0, 1, 0], 4);
        var geometry = new BufferGeometry()
            .SetAttribute("position", new InterleavedBufferAttribute(interleaved, 3, 1))
            .SetAttribute("uv1", new Uint16BufferAttribute([0, 0, 65535, 0, 0, 65535], 2, true))
            .SetIndex(new ushort[] { 9, 0, 1, 2, 2 });
        geometry.Groups.Add(new GeometryGroup(0, 0, 10));
        geometry.SetDrawRange(1, 4);
        var parent = new Group { Visible = false };
        parent.Layers.Set(3);
        var mesh = new Imported(geometry);
        parent.Add(mesh);
        var clone = mesh.Clone();
        using var picker = new Raycaster { Near = 2, Far = 2 };
        picker.Set((.25f, .25f, 2), (0, 0, -4));
        Assert.Empty(picker.IntersectObject(parent, false));
        var hits = picker.IntersectObjects([parent, clone]);
        Assert.Equal(2, hits.Count);
        Assert.Same(mesh, hits[0].Object);
        Assert.Same(clone, hits[1].Object);
        Assert.Equal(new GltfSourceIds(12, 3, 5), hits[0].SourceIds);
        Assert.Null(hits[1].SourceIds);
        Assert.Equal(new Vector2(.25f, .25f), hits[0].Uv1);
        Assert.Equal(new Vector3(.5f, .25f, .25f), hits[0].Barycoord);
        Assert.Equal(new TriangleFace(0, 1, 2, new Vector3(0, 0, 1)), hits[0].Face);
        picker.Layers.Set(1);
        Assert.Empty(picker.IntersectObject(parent));
        picker.Layers.Enable(0);
        mesh.Material.Side = Side.Back;
        Assert.Empty(picker.IntersectObject(mesh));
        picker.Set((.25f, .25f, -2), (0, 0, 1));
        Assert.Single(picker.IntersectObject(mesh));
        mesh.Material.Side = Side.Double;
        picker.Far = 1;
        Assert.Throws<InvalidOperationException>(() => picker.IntersectObject(mesh));
        picker.Near = 0;
        Assert.Empty(picker.IntersectObject(mesh));
        picker.Far = 2;
        geometry.SetDrawRange(-1, int.MaxValue);
        Assert.Empty(picker.IntersectObject(mesh));
        geometry.SetIndex((BufferAttribute?)null);
        Assert.Single(picker.IntersectObject(mesh));
        geometry.SetDrawRange(0, 2);
        Assert.Empty(picker.IntersectObject(mesh));
        Assert.Throws<ArgumentException>(() => picker.Set(default, default));
        Assert.Throws<ArgumentException>(() => picker.SetFromCamera(default, new Camera()));
        Assert.Equal(1, picker.Params.Line.Threshold);
        Assert.Equal(1, picker.Params.Points.Threshold);
    }

    [Fact]
    public void NormalizedFlipRestagesAndInvalidatesBounds()
    {
        var p = new Uint16BufferAttribute([0, 0, 0, 65535, 0, 0, 0, 65535, 0], 3);
        var g = new BufferGeometry().SetAttribute("position", p);
        g.ComputeBoundingBox();
        g.ComputeBoundingSphere();
        var tracker = new ResourceTracker();
        using var writer = new DrawListWriter();
        void Submit(int expected)
        {
            writer.Reset();
            tracker.BeginFrame(writer);
            Assert.True(tracker.PrepareGeometry(g, tracker.GetGeometrySlot(g), writer));
            Assert.Equal(expected, writer.UploadCount);
            tracker.Commit(default);
        }

        Submit(1);
        Submit(0);
        p.Normalized = true;
        Assert.Null(g.BoundingBox);
        Assert.Null(g.BoundingSphere);
        g.ComputeBoundingBox();
        Assert.Equal(1, g.BoundingBox!.Value.Max.X);
        Submit(1);
        Submit(0);
        p.NeedsUpdate = true;
        Assert.Null(g.BoundingBox);
        Submit(1);
    }
}
