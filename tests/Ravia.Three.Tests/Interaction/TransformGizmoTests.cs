using Ravia.Host;
using Ravia.Three.Addons.Controls;
using Ravia.Three.Components;
using Ravia.Three.Interop;
using Xunit;
using TransformControls = Ravia.Three.Addons.Controls.TransformControls;

namespace Ravia.Three.Tests.Interaction;

/// <summary>F3b-3 matrix 4: the handles are only visible to the viewer, and always the same size.</summary>
public sealed class TransformGizmoTests
{
    [Fact]
    public void NothingThatReadsTheSceneSeesTheHandles()
    {
        using var rig = new EditorRig();
        static (int Children, int Visited, int Hits, int Casters, string Order) Read(EditorRig rig)
        {
            int visited = 0, casters = 0;
            rig.State.Scene.Traverse(o => { visited++; if (o.CastShadow) casters++; });
            var ray = new Raycaster();
            ray.Layers.EnableAll();
            ray.SetFromCamera(new(.19f, 0), rig.State.Camera);
            int hits = ray.IntersectObject(rig.State.Scene).Count;
            return (rig.State.Scene.Children.Count, visited, hits, casters, string.Join(',', rig.State.Scene.Children.Items.Select(static c => c.Type)));
        }

        var before = Read(rig);
        rig.Set(static p => p.ShowTransform = true);
        Assert.True(Gizmo(rig).Root.Visible);
        Assert.Equal(before, Read(rig));
        Assert.Null(Gizmo(rig).Root.Parent!.Parent);
        rig.State.Helpers.Traverse(static o => Assert.False(o.CastShadow || o.ReceiveShadow));

        // Picking for events: the mouse over a handle finds no mesh there.
        rig.State.EnsureInput().Registry.Begin();
        rig.State.Picking.CollectUi(rig.State.Scene, rig.State.Camera, new(.19f, 0), rig.State.Input!.Registry);
        Assert.Equal(0, rig.State.Input.Registry.Length);
    }

    /// <summary>The label lies behind the X handle as the camera sees it. An opaque handle must not hide it either.</summary>
    [Fact]
    public void HandlesDoNotHideLabels()
    {
        using var rig = new EditorRig(static p => p.ShowLabel = true);
        Assert.False(Hidden(rig));
        rig.Set(static p => p.ShowTransform = true);
        Gizmo(rig).Root.Traverse(static o =>
        {
            if (o is Mesh { Material: { } material }) (material.Transparent, material.DepthWrite) = (false, true);
        });
        rig.State.Invalidate();
        rig.Settle();
        Assert.False(Hidden(rig));

        // The same spot is hidden once a real mesh stands there.
        rig.State.Scene.Add(new Mesh(new BoxGeometry(1, 1, .1f), new MeshBasicMaterial()) { Position = (1, 0, 0) });
        rig.State.Invalidate();
        rig.Settle();
        Assert.True(Hidden(rig));
    }

    private static bool Hidden(EditorRig rig) => !rig.State.Overlay!.IsShown(rig.State.Overlay.Html[0]);

    /// <summary>A scene that is edited and lit by a generated environment: the capture holds its own items and no handle.</summary>
    [Fact]
    public unsafe void ACaptureInTheEditedSceneCountsOnlyItsOwnItems()
    {
        using var rig = new BareRig(new PerspectiveCamera(50, 1, .1f, 100) { Position = (4, 3, 7) });
        WebGPURenderer renderer = rig.State.Renderer;
        var room = new Scene();
        room.Add(new Mesh(new BoxGeometry(), new MeshBasicMaterial()), new Mesh(new BoxGeometry(), new MeshBasicMaterial()));
        using var generator = new PMREMGenerator(renderer);
        using var target = generator.FromScene(room, size: 16);
        rig.State.Scene.Background = target.Texture;

        (uint First, uint Count) Capture()
        {
            target.Refresh();
            rig.Frame();
            RaviaThreeFrameDesc frame = default;
            renderer.Writer.ResolveEnvironment(ref frame);
            var rows = new ReadOnlySpan<RaviaThreeEnvironmentRecord>((void*)frame.Environment, (int)frame.EnvironmentCount);
            foreach (ref readonly RaviaThreeEnvironmentRecord row in rows)
                if (row.Kind == 5) return (row.A, row.B);
            throw new InvalidOperationException("nothing captured");
        }

        rig.Controls.Object = null;
        (uint first, uint count) = Capture();
        Assert.Equal(2u, count);
        rig.Controls.Object = rig.Cube;
        Assert.Equal((first + 13, count), Capture());
        Assert.Equal((int)(first + 13 + count), renderer.Writer.ItemCount);
    }

    [Theory]
    [InlineData(false, 1f)]
    [InlineData(true, 1f)]
    [InlineData(true, 4f)]
    public void KeepsItsHeightOnScreen(bool ortho, float zoom)
    {
        Camera camera = ortho ? new OrthographicCamera(-100, 100, 100, -100, .1f, 200) { Zoom = zoom } : new PerspectiveCamera(50, 1, .1f, 200);
        using var rig = new BareRig(camera);
        float reference = 0;
        foreach (float distance in new[] { 5f, 2, 50 })
        {
            camera.Position.Set(0, 0, distance);
            (camera as OrthographicCamera)?.UpdateProjectionMatrix();
            rig.Frame();
            float height = Height(rig.Controls.Gizmo.Root, camera);
            if (reference == 0) reference = height;
            Assert.InRange(height / reference, .99f, 1.01f);
        }

        // Half a unit of a handle is an eighth of the view for an orthographic camera.
        if (ortho) Assert.Equal(.25f, reference, 1e-3f);
        rig.Controls.Configure(TransformMode.Translate, TransformSpace.World, 2, default);
        rig.Frame();
        Assert.Equal(2 * reference, Height(rig.Controls.Gizmo.Root, camera), 1e-3f);
    }

    [Fact]
    public void AResizeWithoutAFrameKeepsTheSize()
    {
        using var rig = new EditorRig(static p =>
        {
            p.ShowTransform = true;
            p.Loop = FrameLoop.Never;
            p.View = new CanvasCamera { Orthographic = true };
        });
        rig.State.Advance(0);
        rig.State.Advance(16);
        rig.Settle();
        long frames = rig.State.FrameCount;
        float before = Gizmo(rig).Root.Scale.X;
        Assert.True(before > 0);
        rig.Page.Set(static p => p.Tall = true);
        rig.Settle();
        Assert.Equal(frames, rig.State.FrameCount);
        Assert.Equal(before * rig.State.Size.Y / 200, Gizmo(rig).Root.Scale.X, 1e-2f);
        Assert.NotEqual(200, rig.State.Size.Y);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("hidden")]
    [InlineData("foreign")]
    [InlineData("manual")]
    [InlineData("disabled")]
    [InlineData("removed")]
    public void HidesWhenThereIsNothingToEdit(string how)
    {
        using var rig = new EditorRig(static p => p.ShowTransform = p.ShowWall = true);
        Assert.True(Gizmo(rig).Root.Visible);
        TransformGizmo gizmo = Gizmo(rig);
        switch (how)
        {
            case "null": rig.Set(static p => p.Target = null); break;
            case "hidden": rig.Page.Outer!.Object.Visible = false; break;
            case "foreign": new Scene().Add(rig.Cube); break;
            case "manual": rig.Cube.MatrixAutoUpdate = false; break;
            case "disabled": rig.Set(static p => p.EditorsEnabled = false); break;
            default: rig.Set(static p => p.ShowTransform = false); break;
        }

        rig.State.Invalidate();
        rig.Settle();
        if (how == "removed") Assert.Null(gizmo.Root.Parent);
        else Assert.False(gizmo.Root.Visible);
        rig.DragTo(EditorRig.OnX, 100, 140, 100);
        Assert.Equal(0, rig.Count("start"));
        Assert.Equal(default, rig.Cube.Position);
    }

    [Fact]
    public void HandlesSeenEndOnAreNeitherDrawnNorPicked()
    {
        using var rig = new BareRig(new PerspectiveCamera(50, 1, .1f, 100) { Position = (0, 0, 5) });
        var shown = new Dictionary<TransformMode, HashSet<TransformAxis>>();
        foreach (TransformMode mode in Enum.GetValues<TransformMode>())
        {
            rig.Controls.Configure(mode, TransformSpace.World, 1, default);
            rig.Frame();
            var found = shown[mode] = [];
            for (float x = -.6f; x <= .6f; x += .01f)
                for (float y = -.6f; y <= .6f; y += .01f)
                    if (rig.Controls.Press(new EditPointer(new(x, y)))) found.Add(Pressed(rig.Controls));
        }

        // Looking along Z: no Z arrow, no plane that contains Z.
        Assert.Equal([TransformAxis.X, TransformAxis.Y, TransformAxis.XY, TransformAxis.XYZ], shown[TransformMode.Translate].Order());
        Assert.Equal(shown[TransformMode.Translate], shown[TransformMode.Scale]);
        Assert.Contains(TransformAxis.E, shown[TransformMode.Rotate]);
        Assert.Contains(TransformAxis.Z, shown[TransformMode.Rotate]);
        Assert.Contains(TransformAxis.XYZE, shown[TransformMode.Rotate]);
    }

    [Fact]
    public void HalfRingsFaceTheViewer()
    {
        foreach (Vector3 from in new Vector3[] { new(4, 3, 7), new(-5, 2, 1), new(1, -6, -3) })
        {
            using var rig = new BareRig(new PerspectiveCamera(50, 1, .1f, 100) { Position = from });
            rig.Cube.Rotation = new(.4f, .8f, -.3f);
            rig.State.Camera.LookAt(default);
            rig.Controls.Configure(TransformMode.Rotate, TransformSpace.Local, 1, default);
            rig.Frame();
            Vector3 eye = from.Clone().Normalize();
            int rings = 0;
            rig.Controls.Gizmo.Root.Traverse(node =>
            {
                if (node is not Mesh mesh || mesh.Geometry is not TorusGeometry { Parameters.Arc: < 4 } torus || !mesh.Parent!.Visible) return;
                rings++;
                Vector3 sum = default;
                BufferAttribute points = torus.GetAttribute("position")!;
                for (int i = 0; i < points.Count; i++)
                {
                    Vector3 point = default;
                    sum.Add(point.FromBufferAttribute(points, i).ApplyMatrix4(mesh.MatrixWorld));
                }

                // The middle of the arc, projected on the ring's plane, points at the viewer.
                Vector3 normal = new Vector3(1, 0, 0).TransformDirection(mesh.MatrixWorld);
                Vector3 wanted = eye.Clone().ProjectOnPlane(normal).Normalize();
                Assert.True(sum.Normalize().Dot(wanted) > .999f, $"{sum} against {wanted}");
            });
            Assert.Equal(3, rings);
        }
    }

    [Fact]
    public void HighlightsTheHandleAndTheAxesItStandsFor()
    {
        using var rig = new BareRig(new PerspectiveCamera(50, 1, .1f, 100) { Position = (4, 3, 7) });
        rig.Frame();
        TransformGizmo gizmo = rig.Controls.Gizmo;
        int Yellow()
        {
            int count = 0;
            gizmo.Root.Children[0].Traverse(n =>
            {
                if (n is Mesh { Material: MeshBasicMaterial { Opacity: 1 } paint } && n.Parent!.Visible && paint.Color.R == 1 && paint.Color.G == 1) count++;
            });
            return count;
        }

        Assert.Equal(0, Yellow());
        gizmo.Highlight = TransformAxis.X;
        Assert.Equal(3, Yellow());
        gizmo.Highlight = TransformAxis.XY;
        Assert.Equal(7, Yellow());
        gizmo.Highlight = TransformAxis.None;
        Assert.Equal(0, Yellow());
    }

    [Fact]
    public void AFingerLeavesNoHandleMarked()
    {
        using var rig = new EditorRig(static p => p.ShowTransform = true);
        rig.Finger(TouchEventKind.Down, 1, EditorRig.OnX);
        rig.Finger(TouchEventKind.Move, 1, 140);
        Assert.Equal(TransformAxis.X, Gizmo(rig).Highlight);
        rig.Finger(TouchEventKind.Up, 1, 140);
        Assert.Equal(["start", "end"], rig.Trace);
        rig.Settle();
        Assert.Equal(TransformAxis.None, Gizmo(rig).Highlight);
    }

    [Fact]
    public void AHeldHandleStaysMarkedOutsideTheView()
    {
        using var rig = new EditorRig(static p => p.ShowTransform = true);
        rig.DragTo(EditorRig.OnX, 100, 140, 100, release: false);
        rig.Mouse(PointerEventKind.Move, 140, 220);
        rig.Settle();
        Assert.Equal(TransformAxis.X, Gizmo(rig).Highlight);
        rig.Mouse(PointerEventKind.Move, 150);
        rig.Settle();
        Assert.Equal(TransformAxis.X, Gizmo(rig).Highlight);
        rig.Mouse(PointerEventKind.Move, 150, 220);
        rig.Mouse(PointerEventKind.Up, 150, 220);
        rig.Settle();
        Assert.Equal(TransformAxis.None, Gizmo(rig).Highlight);
    }

    [Fact]
    public void DrawsOverANearerMesh()
    {
        using var rig = new EditorRig(static p => p.ShowTransform = true);
        rig.State.Scene.Add(new Mesh(new BoxGeometry(6, 6, .1f), new MeshBasicMaterial()) { Position = (0, 0, 1) });
        rig.State.Invalidate();
        rig.Settle();
        byte[] arrow = rig.Rig.Harness.Pixel(125, 100), cover = rig.Rig.Harness.Pixel(125, 140);
        Assert.True(cover[0] > 200 && cover[1] > 200 && cover[2] > 200, $"cover {string.Join(',', cover)}");
        Assert.True(arrow[0] > 150 && arrow[1] < 120 && arrow[2] < 120, $"arrow {string.Join(',', arrow)}");
    }

    [Fact]
    public void HandlesAreDrawnOnlyWithTheirOwnScene()
    {
        using var rig = new BareRig(new PerspectiveCamera(50, 1, .1f, 100) { Position = (4, 3, 7) });
        WebGPURenderer renderer = rig.State.Renderer;
        rig.Controls.Object = null;
        rig.Frame();
        int plain = renderer.Writer.ItemCount;
        rig.Controls.Object = rig.Cube;
        rig.Frame();
        Assert.Equal(plain + 13, renderer.Writer.ItemCount);
        var other = new Scene();
        renderer.Render(other, rig.State.Camera);
        Assert.Equal(0, renderer.Writer.ItemCount);

        // An environment captured from the edited scene shows the scene without its handles.
        using var generator = new PMREMGenerator(renderer);
        using var target = generator.FromScene(rig.State.Scene, size: 16);
        other.Background = target.Texture;
        renderer.Render(other, rig.State.Camera);
        int captured = renderer.Writer.ItemCount;
        Assert.True(captured > 0);
        rig.Controls.Object = null;
        rig.Controls.Place();
        target.Refresh();
        renderer.Render(other, rig.State.Camera);
        Assert.Equal(captured, renderer.Writer.ItemCount);
    }

    private static TransformGizmo Gizmo(EditorRig rig) => rig.Page.Transform!.Controller!.Gizmo;

    private static TransformAxis Pressed(TransformControls controls)
    {
        Assert.True(controls.Begin());
        TransformAxis axis = controls.Gizmo.Highlight;
        controls.End(true);
        return axis;
    }

    /// <summary>Height of the Y handle in normalized device units.</summary>
    private static float Height(Object3D root, Camera camera)
    {
        Vector3 bottom = root.Position, top = bottom;
        top.Y += root.Scale.Y / 2;
        return top.Project(camera).Y - bottom.Project(camera).Y;
    }

    private sealed class BareRig : IDisposable
    {
        internal readonly ThreeState State;
        internal readonly Mesh Cube = new(new BoxGeometry());
        internal readonly TransformControls Controls;

        internal BareRig(Camera camera)
        {
            var scene = new Scene();
            scene.Add(Cube);
            State = new ThreeState(new WebGPURenderer(), scene, camera, true, FrameLoop.Never);
            Controls = new TransformControls(State) { Object = Cube };
            State.AddEditor(Controls);
        }

        internal void Frame() => State.Advance(State.FrameCount * 16);

        public void Dispose()
        {
            State.MarkDisposed();
            State.Renderer.Dispose();
            Controls.Dispose();
        }
    }
}
