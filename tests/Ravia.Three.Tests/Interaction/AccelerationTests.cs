using ThreeState = Ravia.Three.Components.ThreeState;
using Ravia.Three.Loaders;
using Ravia.Three.Tests.Rendering;
using Xunit;

namespace Ravia.Three.Tests.Interaction;

public sealed class AccelerationTests
{
    private static void AwaitTree(Raycaster picker, Mesh mesh, List<Intersection> hits)
    {
        int initial = picker.AcceleratedQueries;
        Assert.True(SpinWait.SpinUntil(() =>
        {
            hits.Clear();
            picker.IntersectObject(mesh, false, hits);
            return picker.AcceleratedQueries > initial;
        }, TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void CanvasPreparesSharedGeometryAndReleasesIt()
    {
        long initial = F3Admission.Interaction.Used;
        using var renderer = new WebGPURenderer();
        var scene = new Scene();
        var state = new ThreeState(renderer, scene, new PerspectiveCamera(), false, FrameLoop.Never);
        var mesh = new Mesh(new SphereGeometry());
        var clone = mesh.Clone();
        scene.Add(mesh, clone);
        state.PreparePicking();
        Raycaster picker = state.Picking;
        picker.Set((.1f, .2f, 4), (0, 0, -1));
        List<Intersection> hits = new(8);
        AwaitTree(picker, mesh, hits);
        var hit = Assert.Single(hits);
        clone.Position.Z = -1;
        clone.UpdateMatrixWorld();
        mesh.Geometry.Dispose();
        int before = picker.AcceleratedQueries;
        var moved = Assert.Single(picker.IntersectObject(clone));
        Assert.Equal(hit.Distance + 1, moved.Distance, 5);
        Assert.True(picker.AcceleratedQueries > before);
        state.MarkDisposed();
        Assert.Throws<ObjectDisposedException>(() => picker.IntersectObject(mesh));
        Assert.Throws<ObjectDisposedException>(() => state.PreparePicking());
        Assert.Equal(initial, F3Admission.Interaction.Used);
    }

    [Fact]
    public async Task PendingStaleAndCancelledUseExactAndRelease()
    {
        long initial = F3Admission.Interaction.Used;
        var mesh = new Mesh(new SphereGeometry());
        using var picker = new Raycaster();
        picker.Set((.1f, .2f, 4), (0, 0, -1));
        await F3Admission.Heavy.WaitAsync();
        try
        {
            Assert.True(picker.Prepare(mesh.Geometry));
            using var competing = new Raycaster();
            Assert.False(competing.Prepare(mesh.Geometry));
            Assert.Single(picker.IntersectObject(mesh));
            Assert.Equal(0, picker.AcceleratedQueries);
            mesh.Geometry.GetAttribute("position")!.NeedsUpdate = true;
            picker.PublishReady();
            Assert.Single(picker.IntersectObject(mesh));
            picker.Dispose();
            competing.Dispose();
            Assert.True(SpinWait.SpinUntil(() => F3Admission.Interaction.Used == initial, TimeSpan.FromSeconds(5)));
        }
        finally
        {
            F3Admission.Heavy.Release();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExactParityAndZeroBytes(bool accelerate)
    {
        var mesh = new Mesh(new SphereGeometry());
        using var picker = new Raycaster();
        picker.Set((.1f, .2f, 4), (0, 0, -1));
        Object3D[] roots = [mesh];
        List<Intersection> hits = new(8);
        Intersection exact = Assert.Single(picker.IntersectObject(mesh));
        if (accelerate)
        {
            Assert.True(picker.Prepare(mesh.Geometry));
            AwaitTree(picker, mesh, hits);
            Assert.Equal(exact, Assert.Single(hits));
        }

        void Query()
        {
            hits.Clear();
            picker.IntersectObjects(roots, true, hits);
            picker.IntersectObject(mesh, true, hits);
        }

        for (int i = 0; i < 1024; i++) Query();
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10000; i++) Query();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.Equal(0, bytes);
        Assert.Equal(2, hits.Count);
        Assert.Equal(exact, hits[0]);
        Assert.Equal(exact, hits[1]);
    }

    [Fact]
    public void StaleIndexAndPositionRepresentationNeverReachNativeQuery()
    {
        var mesh = new Mesh(new SphereGeometry());
        var g = mesh.Geometry;
        using var picker = new Raycaster();
        picker.Set((.1f, .2f, 4), (0, 0, -1));
        List<Intersection> hits = new();
        foreach (Action invalidate in new Action[]
        {
            () => g.GetAttribute("position")!.Normalized = true,
            () => g.Index!.NeedsUpdate = true,
            () => g.SetIndex(g.Index!.Clone()),
            () => g.SetAttribute("position", g.GetAttribute("position")!.Clone()),
        })
        {
            Assert.True(picker.Prepare(g));
            AwaitTree(picker, mesh, hits);
            g.Groups.Clear();
            g.SetDrawRange(0, int.MaxValue);
            int before = picker.AcceleratedQueries;
            Assert.Single(picker.IntersectObject(mesh));
            Assert.Equal(before + 1, picker.AcceleratedQueries);
            invalidate();
            Assert.Single(picker.IntersectObject(mesh));
            Assert.Equal(before + 1, picker.AcceleratedQueries);
        }
    }

    [Fact]
    public void ThinTriangleHugeAndTinyDirections()
    {
        using var picker = new Raycaster();
        var g = new BufferGeometry().SetAttribute("position",
            new Float32BufferAttribute([0, 0, 0, 1, 0, 0, 1, .0001f, 0], 3));
        var mesh = new Mesh(g);
        Assert.False(picker.Prepare(g));
        foreach (float magnitude in new[] { float.Epsilon, 1e-30f, 1e20f })
        {
            picker.Set((.75f, .000025f, 1), (0, 0, -magnitude));
            var hit = Assert.Single(picker.IntersectObject(mesh));
            Assert.InRange(hit.Barycoord.DistanceTo(new Vector3(.25f, .5f, .25f)), 0, .00001f);
        }
    }

    [Fact]
    public void InvalidInterleavedViewsAndCandidateOverflow()
    {
        var data = new InterleavedBuffer(new float[3000], 3);
        using var picker = new Raycaster();
        var g = new BufferGeometry().SetAttribute("position", new InterleavedBufferAttribute(data, 3, 1));
        var mesh = new Mesh(g);
        Assert.False(picker.Prepare(g));
        Assert.Empty(picker.IntersectObject(mesh));
        g.SetAttribute("position", new Float32BufferAttribute([0, 0, 0, 1, 0, 0, 0, 1, 0], 3));
        g.SetAttribute("uv", new InterleavedBufferAttribute(data, 2, -1));
        g.SetAttribute("normal", new InterleavedBufferAttribute(data, 3, 1));
        g.SetIndex(new InterleavedBufferAttribute(data, 1, 3));
        Assert.False(picker.Prepare(g));
        Assert.Empty(picker.IntersectObject(mesh));
        g.SetIndex(Enumerable.Range(0, 4100 * 3).Select(i => i % 3).ToArray());
        picker.Set((.2f, .2f, 1), (0, 0, -1));
        Assert.True(picker.Prepare(g));
        picker.Set((4, 4, 1), (0, 0, -1));
        AwaitTree(picker, mesh, []);
        picker.Set((.2f, .2f, 1), (0, 0, -1));
        g.SetDrawRange(0, 3);
        var hit = Assert.Single(picker.IntersectObject(mesh));
        Assert.Null(hit.Normal);
        Assert.Null(hit.Uv);
        g.SetDrawRange(1, 3);
        Assert.Single(picker.IntersectObject(mesh));
    }

    [Fact]
    public void CoincidentFacesKeepSourceOrderAcrossMirrorsAndDeviceLoss()
    {
        var g = new BufferGeometry().SetAttribute("position", new Float32BufferAttribute(
            [0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 1, 0, 1, 0, 1, 1], 3));
        g.SetIndex(Enumerable.Range(0, 768).Select(i => i % 6).ToArray());
        var mesh = new Mesh(g) { Scale = (-2, 1, .5f) };
        var scene = new Scene();
        scene.Add(mesh);
        scene.UpdateMatrixWorld();
        using var picker = new Raycaster();
        picker.Set((-.5f, .25f, 4), (0, 0, -1));
        var exact = picker.IntersectObject(mesh);
        Assert.Equal(256, exact.Count);
        Assert.Equal(1, exact[0].FaceIndex);
        Assert.Equal(254, exact[^1].FaceIndex);
        Assert.Equal(3.5f, exact[0].Distance);
        Assert.True(picker.Prepare(g));
        List<Intersection> hits = new(256);
        AwaitTree(picker, mesh, hits);
        Assert.Equal(exact, hits);
        using var rig = new ThreeTestRig(32, 32);
        rig.RenderWarm(scene, new PerspectiveCamera { Position = (0, 0, 4) });
        uint epoch = rig.Renderer.ResyncEpoch;
        rig.Renderer.ResetGpuState();
        for (int i = 0; i < 3; i++) rig.Frame();
        Assert.NotEqual(epoch, rig.Renderer.ResyncEpoch);
        int before = picker.AcceleratedQueries;
        Assert.Equal(exact, picker.IntersectObject(mesh));
        Assert.Equal(before + 1, picker.AcceleratedQueries);
    }

    [Fact]
    public void LruAndPressureReturnToExactAndReleaseReservations()
    {
        long initial = F3Admission.Interaction.Used;
        var meshes = new Mesh[17];
        using var picker = new Raycaster();
        picker.Set((.1f, .2f, 4), (0, 0, -1));
        List<Intersection> hits = new(8);
        for (int i = 0; i < meshes.Length; i++)
        {
            meshes[i] = new Mesh(new SphereGeometry());
            Assert.True(picker.Prepare(meshes[i].Geometry));
            AwaitTree(picker, meshes[i], hits);
        }

        int before = picker.AcceleratedQueries;
        var exact = Assert.Single(picker.IntersectObject(meshes[0]));
        Assert.Equal(before, picker.AcceleratedQueries);
        Assert.Equal(exact.Distance, Assert.Single(picker.IntersectObject(meshes[1])).Distance);
        Assert.Equal(before + 1, picker.AcceleratedQueries);

        long remaining = F3Admission.Interaction.Limit - F3Admission.Interaction.Used;
        Assert.True(F3Admission.Interaction.TryReserve(remaining));
        try
        {
            Assert.False(picker.Prepare(meshes[0].Geometry));
            Assert.Equal(exact, Assert.Single(picker.IntersectObject(meshes[0])));
            using var blocked = new Raycaster();
            Assert.False(blocked.Prepare(meshes[0].Geometry));
        }
        finally
        {
            F3Admission.Interaction.Release(remaining);
        }

        picker.Dispose();
        Assert.Equal(initial, F3Admission.Interaction.Used);
        GC.KeepAlive(meshes);
    }

    [Fact]
    public void ReplacingInterleavedStorageInvalidatesAllThreeConsumers()
    {
        var data = new InterleavedBuffer([0, 0, 0, 1, 0, 0, 0, 1, 0], 3);
        var g = new BufferGeometry().SetAttribute("position", new InterleavedBufferAttribute(data, 3, 0));
        g.SetIndex(Enumerable.Range(0, 768).Select(i => i % 3).ToArray());
        var mesh = new Mesh(g);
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

        Submit(2);
        g.ComputeBoundingSphere();
        using var picker = new Raycaster();
        picker.Set((.25f, .25f, 4), (0, 0, -1));
        Assert.True(picker.Prepare(g));
        List<Intersection> hits = new(256);
        AwaitTree(picker, mesh, hits);
        Assert.Equal(256, hits.Count);
        int before = picker.AcceleratedQueries;
        data.Copy(new InterleavedBuffer([2, 2, 0, 3, 2, 0, 2, 3, 0], 3));
        Assert.Null(g.BoundingSphere);
        Assert.Empty(picker.IntersectObject(mesh));
        Assert.Equal(before, picker.AcceleratedQueries);
        Submit(1);
        Submit(0);
        tracker.Dispose();
    }

    [Theory]
    [InlineData(1e10f)]
    [InlineData(1e-14f)]
    public void NormalMagnitudeDoesNotDiscardFiniteHits(float size)
    {
        var g = new BufferGeometry().SetAttribute("position", new Float32BufferAttribute(
            [0, 0, 0, size, 0, 0, 0, size, 0], 3));
        g.SetIndex(Enumerable.Range(0, 768).Select(i => i % 3).ToArray());
        g.SetDrawRange(0, 3);
        using var picker = new Raycaster();
        float offset = MathF.Min(1, size * .25f);
        picker.Set((offset, offset, 1), (0, 0, -1));
        var mesh = new Mesh(g);
        var hit = Assert.Single(picker.IntersectObject(mesh));
        Assert.Equal(new Vector3(0, 0, 1), hit.Face.Normal);
        Assert.True(picker.Prepare(g));
        List<Intersection> hits = new(1);
        AwaitTree(picker, mesh, hits);
        Assert.Equal(hit, Assert.Single(hits));
    }
}
