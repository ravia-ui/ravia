using System.Text;
using Ravia.Host;
using Ravia.Three.Addons.Loaders;
using Ravia.Three.Loaders;
using Ravia.Three.Tests.Loaders;
using Ravia.Three.Tests.Rendering;
using Primitive = Ravia.Three.Components.Primitive;
using ThreeCanvas = Ravia.Three.Components.ThreeCanvas;
using Xunit;

namespace Ravia.Three.Tests.Interaction;

public sealed class ImportedCloneInteractionTests
{
    // One crease on the strip diagonal. Repeated final indices pad the strip to
    // the 256-triangle acceleration threshold without introducing another hit.
    private static byte[] Strip(bool deep)
    {
        float[] positions = [-1, -1, 0, 1, -1, 0, -1, 1, 0, 1, 1, 0.5f];
        byte[] bytes = new byte[306];
        Buffer.BlockCopy(positions, 0, bytes, 0, 48);
        bytes[49] = 1;
        bytes[50] = 2;
        Array.Fill(bytes, (byte)3, 51, 255);
        var nodes = new StringBuilder();
        if (deep)
        {
            for (int i = 1; i <= 126; i++)
                nodes.Append(FormattableString.Invariant($"{{\"children\":[{i}]}},"));
            nodes.Append("{\"children\":[");
            for (int i = 127; i <= 1152; i++)
            {
                if (i > 127) nodes.Append(',');
                nodes.Append(i.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            nodes.Append("]},");
            for (int i = 127; i <= 1150; i++) nodes.Append("{\"mesh\":0},");
            nodes.Append("{\"mesh\":0,\"translation\":[0,0,1]},");
        }
        nodes.Append("{\"mesh\":0,\"translation\":[0,0,1]}");
        return Encoding.UTF8.GetBytes($$$"""
            {"asset":{"version":"2.0"},"buffers":[{"byteLength":306,
             "uri":"data:application/octet-stream;base64,{{{Convert.ToBase64String(bytes)}}}"}],
             "bufferViews":[{"buffer":0,"byteLength":48},{"buffer":0,"byteOffset":48,"byteLength":258}],
             "accessors":[{"bufferView":0,"componentType":5126,"count":4,"type":"VEC3","min":[-1,-1,0],"max":[1,1,0.5]},
                          {"bufferView":1,"componentType":5121,"count":258,"type":"SCALAR"}],
             "materials":[{"doubleSided":true}],
             "meshes":[{"primitives":[{"attributes":{"POSITION":0},"indices":1,"material":0,"mode":5}]}],
             "nodes":[{{{nodes}}}],"scenes":[{"nodes":[0]}]}
            """);
    }

    private static GltfMesh Winner(GltfScene scene)
    {
        Object3D node = scene;
        for (int i = 0; i < 127; i++)
        {
            Assert.Equal(1, node.Children.Count);
            node = node.Children[0];
        }
        Assert.Equal(1026, node.Children.Count);
        return Assert.IsType<GltfMesh>(node.Children[1024].Children[0]);
    }

    [Fact]
    public void MirroredDeepCloneRetainsLateTieAndStripFaceAcrossAcceleration()
    {
        using var loop = new DocumentTests.Loop();
        using var asset = SceneTests.LoadBytes(loop, "deep.gltf", Strip(true));
        using var clone = asset.Scene.Clone();
        var original = Winner(asset.Scene);
        var mesh = Winner(clone);
        Assert.NotEqual(original.Id, mesh.Id);
        Assert.Equal(original.SourceIds, mesh.SourceIds);
        Assert.Same(original.Geometry, mesh.Geometry);
        asset.Dispose();

        using var r = new PointerRig();
        r.Scene.Remove(r.Cube);
        clone.Position.X = 0.5f;
        clone.Scale.X = -1;
        r.Scene.Add(clone);
        r.Scene.UpdateMatrixWorld();
        var events = new List<(Object3D Root, Object3D Mesh, TriangleFace Face)>();
        int slot = r.Add(clone, default(PointerHandlers) with
        {
            PointerMove = new(events, static (o, e) =>
                ((List<(Object3D, Object3D, TriangleFace)>)o).Add((e.EventObject, e.Object, e.Face)))
        });
        var picker = r.State.Picking;
        var geometry = mesh.Geometry;
        geometry.SetDrawRange(3, 3);
        Hit();
        var exact = Check();
        Assert.Equal(0, picker.AcceleratedQueries);
        Assert.Equal(new GltfSourceIds(1151, 0, 0), exact.SourceIds);
        Assert.Equal(3.875f, exact.Distance, 5);
        Assert.Equal(1, exact.FaceIndex);
        Assert.Equal((3, 4, 5), (exact.Face.A, exact.Face.B, exact.Face.C));
        Assert.True(mesh.TryGetSourceFace(exact.FaceIndex * 3, out var face));
        Assert.Equal(new GltfFace(1, 2, 1, 3, 2, 1, 3), face);

        Assert.True(picker.Prepare(geometry));
        Assert.True(SpinWait.SpinUntil(() =>
        {
            picker.PublishReady();
            Hit();
            return picker.AcceleratedQueries > 0;
        }, TimeSpan.FromSeconds(10)));
        int accelerated = picker.AcceleratedQueries;
        Hit();
        Assert.Equal(accelerated + 1026, picker.AcceleratedQueries);
        Assert.Equal(exact, Check());
        geometry.SetDrawRange(0, 3);
        Hit();
        Assert.Empty(events);
        geometry.SetDrawRange(3, 3);
        geometry.GetAttribute("position")!.NeedsUpdate = true;
        picker.PublishReady();
        accelerated = picker.AcceleratedQueries;
        Hit();
        Assert.Equal(exact, Check());
        Assert.Equal(accelerated, picker.AcceleratedQueries);

        Object3D ancestor = clone;
        for (int i = 0; i < 64; i++)
        {
            ancestor = ancestor.Children[0];
            r.Add(ancestor, default);
        }
        events.Clear();
        Assert.True(r.Send(ViewAction.Move).Aborted);
        Assert.Empty(events);

        void Hit()
        {
            events.Clear();
            Assert.False(r.Send(ViewAction.Move).Aborted);
        }

        Intersection Check()
        {
            Assert.Equal(1, r.Dispatcher.Registry.Length);
            var hit = r.Dispatcher.Registry.Slots[slot].Hit;
            Assert.Same(mesh, hit.Object);
            var delivered = Assert.Single(events);
            Assert.Same(clone, delivered.Root);
            Assert.Same(mesh, delivered.Mesh);
            Assert.Equal(hit.Face, delivered.Face);
            return hit;
        }
    }

    private sealed class Page(GltfScene root) : RaviaComponent
    {
        internal readonly ThreeCanvas Canvas = new();
        internal readonly List<string> Trace = [];
        private readonly Primitive _primitive = new() { Object = root, Position = (-0.5f, 0, 0) };
        private bool _visible = true;

        internal void Hide()
        {
            _visible = false;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            if (!b.TryGetChild(selfId, 1, 0, out ThreeCanvas? canvas, out var id))
            {
                canvas = Canvas;
                id = b.MountChild(selfId, 1, 0, canvas);
                canvas.ChildContent = new(this, selfId, static (object o, scoped ref FrameBuilder frame, ComponentId owner, uint _) =>
                    ((Page)o).Content(ref frame, owner));
            }
            b.RenderChild(canvas, id, true);
        }

        private void Content(scoped ref FrameBuilder b, ComponentId owner)
        {
            if (!_visible) return;
            if (!b.TryGetChild(owner, 2, 0, out Primitive? primitive, out var id))
            {
                primitive = _primitive;
                id = b.MountChild(owner, 2, 0, primitive);
                primitive.OnPointerDown = new(Trace, static (o, e) => { ((List<string>)o).Add("down"); e.SetPointerCapture(); });
                primitive.OnPointerMove = new(Trace, static (o, e) => ((List<string>)o).Add(e.HasIntersection ? "hit" : "captured"));
                primitive.OnPointerUp = new(Trace, static (o, _) => ((List<string>)o).Add("up"));
                primitive.OnPointerCancel = new(this, static (o, e) =>
                {
                    var page = (Page)o;
                    Assert.NotEqual(ComponentId.None, page._primitive.Id);
                    Assert.Same(page._primitive.Object, e.EventObject);
                    Assert.Same(page.Canvas.State!.Scene, e.EventObject.Parent);
                    page.Trace.Add("cancel");
                });
            }
            b.RenderChild(primitive, id, true);
        }
    }

    [MacOsGoldenFact]
    public void LastLeaseReturnsDuringCaptureAndPendingSnapshotThenRemountsIdle()
    {
        using var loop = new DocumentTests.Loop();
        long retained = AssetWorker.Retained.Used;
        long interaction = F3Admission.Interaction.Used;
        for (int pass = 0; pass < 2; pass++)
        {
            Mount();
            Assert.True(SpinWait.SpinUntil(() => F3Admission.Interaction.Used == interaction, TimeSpan.FromSeconds(5)));
        }

        void Mount()
        {
            using var asset = SceneTests.LoadBytes(loop, "strip.gltf", Strip(false));
            using var clone = asset.Scene.Clone();
            asset.Dispose();
            Assert.True(AssetWorker.Retained.Used > retained);
            var page = new Page(clone);
            using var rig = new Tests.Components.CanvasTestRig<Page>(page, 100, 100);
            bool held = false;
            try
            {
                rig.RunUntilIdle();
                Assert.True(rig.IsIdle);
                var state = page.Canvas.State!;
                Assert.Same(state.Scene, clone.Parent);
                Assert.Equal(1, state.Renderer.Info.Memory.Geometries);
                var dispatcher = state.EnsureInput();
                ViewInput input = new() { Action = ViewAction.Down, Width = 100, Height = 100, X = 50, Y = 50 };
                dispatcher.Dispatch(ref input);
                Assert.True(input.Claim);
                input = new() { Action = ViewAction.Move, Width = 100, Height = 100, X = 99, Y = 99 };
                dispatcher.Dispatch(ref input);
                Assert.Equal(new[] { "down", "captured" }, page.Trace);
                held = F3Admission.Heavy.Wait(0);
                Assert.True(held);
                long before = F3Admission.Interaction.Used;
                state.PreparePicking();
                // Cache scratch alone would not prove the snapshot was admitted.
                Assert.True(F3Admission.Interaction.Used > before + 20 * 1024);
                page.Hide();
                rig.RunUntilIdle();
                Assert.Null(clone.Parent);
                Assert.Equal(new[] { "down", "captured", "cancel" }, page.Trace);
                Assert.True(AssetWorker.Retained.Used > retained);
                clone.Dispose();
                Assert.Equal(retained, AssetWorker.Retained.Used);
                input = new() { Action = ViewAction.Up, Width = 100, Height = 100, X = 50, Y = 50 };
                dispatcher.Dispatch(ref input);
                Assert.Equal(new[] { "down", "captured", "cancel" }, page.Trace);
                rig.RunUntilIdle();
                Assert.Equal(0, state.Renderer.Info.Memory.Geometries);
                Assert.Equal(0, state.Renderer.Info.Memory.Materials);
                Assert.True(rig.IsIdle);
                Assert.Equal(FrameStepKind.Idle, rig.Frame());
            }
            finally
            {
                try
                {
                    rig.Harness.Scene.UnmountScene();
                }
                finally
                {
                    if (held) F3Admission.Heavy.Release();
                }
            }
        }
    }
}
