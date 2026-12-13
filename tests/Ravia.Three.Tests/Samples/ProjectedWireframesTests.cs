// Plan m10a A20: the ProjectedWireframes sample route (M10.Shared) builds a welded, deduplicated edge list once per
// geometry at selection time and projects/draws it every animation tick with 0 B of managed allocation.

using Ravia.Samples.M10.Shared;
using Ravia.Testing;
using Xunit;

namespace Ravia.Three.Tests.Samples;

public sealed class ProjectedWireframesTests
{
    private static readonly RaviaTestHostOptions s_options = new() { LogicalWidth = 800f, LogicalHeight = 600f, DpiScale = 1f };

    // Euler characteristic V − E + F of each welded catalog surface: closed sphere-like 2, disc-like 1, annulus/torus 0.
    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 2)]
    [InlineData(4, 2)]
    [InlineData(5, 1)]
    [InlineData(6, 0)]
    [InlineData(7, 0)]
    [InlineData(8, 0)]
    [InlineData(9, 2)]
    [InlineData(10, 2)]
    [InlineData(11, 2)]
    [InlineData(12, 2)]
    [InlineData(13, 2)]
    [InlineData(14, 2)]
    public void CatalogEdgeListsAreUniqueWeldedAndUnderTheCap(int index, int eulerCharacteristic)
    {
        var model = new WireframeModel(WireframeCatalog.Names[index], WireframeCatalog.Create(index));

        Assert.Equal(eulerCharacteristic, model.VertexCount - model.EdgeCount + model.FaceCount);
        Assert.False(model.IsClipped);
        Assert.InRange(model.EdgeCount, 6, WireframeModel.MaxLines);

        ReadOnlySpan<int> edges = model.Edges;
        Assert.Equal(model.EdgeCount * 2, edges.Length);
        var unique = new HashSet<(int, int)>();
        for (int e = 0; e < edges.Length; e += 2)
        {
            Assert.True(edges[e] < edges[e + 1]);
            Assert.InRange(edges[e + 1], 0, model.VertexCount - 1);
            Assert.True(unique.Add((edges[e], edges[e + 1])));
        }
    }

    [Theory]
    [InlineData(0, 26, 72, 48)] // Box 2×2×2 segments: per-face vertices welded
    [InlineData(10, 42, 120, 80)] // Icosahedron detail 1 (non-indexed: deduped by position)
    [InlineData(11, 6, 12, 8)]
    [InlineData(12, 4, 6, 4)]
    [InlineData(13, 20, 54, 36)] // Dodecahedron: 12 pentagons × 3 triangles
    public void KnownShapesHaveExactCounts(int index, int vertices, int edges, int faces)
    {
        var model = new WireframeModel(WireframeCatalog.Names[index], WireframeCatalog.Create(index));
        Assert.Equal(vertices, model.VertexCount);
        Assert.Equal(edges, model.EdgeCount);
        Assert.Equal(faces, model.FaceCount);
    }

    [Fact]
    public void ProjectionCentresTheShapeAndRotatesWithPhase()
    {
        var model = new WireframeModel("Tetrahedron", new TetrahedronGeometry(1));
        model.Project(400, 200, 0);
        float[] first = model.ScreenPositions.ToArray();
        float cx = 0, cy = 0;
        for (int i = 0; i < first.Length; i += 2)
        {
            Assert.InRange(first[i], 0, 400);
            Assert.InRange(first[i + 1], 0, 200);
            cx += first[i];
            cy += first[i + 1];
        }

        Assert.Equal(400f / 2, cx / model.VertexCount, 40f);
        Assert.Equal(200f / 2, cy / model.VertexCount, 40f);
        Assert.Equal(400f / 200, model.Camera.Aspect);

        model.Project(400, 200, 0.25f);
        Assert.NotEqual(first, model.ScreenPositions.ToArray());
        model.Project(400, 200, 0);
        Assert.Equal(first, model.ScreenPositions.ToArray());
    }

    [Fact]
    public async Task PageSwitchesGeometriesAndAnimatesWithZeroAllocation()
    {
        using RaviaTestHost<ProjectedWireframes> host = RaviaTestHost.Create(new ProjectedWireframes(), s_options);
        ProjectedWireframes page = host.Root;
        Assert.Equal(0, page.SelectedIndex);
        Assert.Equal("Box", page.Model.Name);
        Assert.NotNull(await host.FindByKeyAsync("wireframe-summary"));
        Assert.Null(await host.FindByKeyAsync("edges-clipped"));

        for (int i = WireframeCatalog.Count - 1; i >= 0; i--)
        {
            await host.TapAsync(UiTarget.ByKey(WireframeCatalog.TestIds[i]));
            _ = host.AdvanceTime(1f / 60);
            Assert.Equal(i, page.SelectedIndex);
            Assert.Equal(WireframeCatalog.Names[i], page.Model.Name);
        }

        // Selection is cached: re-selecting reuses the model built the first time.
        page.Select(8);
        WireframeModel torusKnot = page.Model;
        page.Select(14);
        page.Select(8);
        Assert.Same(torusKnot, page.Model);

        _ = host.AdvanceTime(0.1f);
        float[] before = page.Model.ScreenPositions.ToArray();
        _ = host.AdvanceTime(0.5f);
        Assert.NotEqual(before, page.Model.ScreenPositions.ToArray());
        Assert.True(host.Arena.CanvasCommandCount >= (uint)page.Model.EdgeCount);

        host.AssertZeroGc(static h => _ = h.AdvanceTime(1f / 60), warmupFrames: 5, measuredFrames: 60, label: "ProjectedWireframes");
    }

    [Fact]
    public void ReducedMotionFreezesTheRotation()
    {
        using RaviaTestHost<ProjectedWireframes> host = RaviaTestHost.Create(new ProjectedWireframes(), s_options);
        _ = host.SetAccessibilityPreferences(new AccessibilityPreferences(prefersReducedMotion: true));
        _ = host.AdvanceTime(0.1f);
        float[] before = host.Root.Model.ScreenPositions.ToArray();
        _ = host.AdvanceTime(1f);
        _ = host.StepFrame();
        Assert.Equal(before, host.Root.Model.ScreenPositions.ToArray());
    }

    [Fact]
    public void DenseGeometryIsCappedAt1800Lines()
    {
        var dense = new WireframeModel("Dense sphere", new SphereGeometry(1, 64, 32));
        Assert.Equal((64 * 31) + 2, dense.VertexCount);
        Assert.True(dense.IsClipped);
        Assert.True(dense.EdgeCount > WireframeModel.MaxLines);

        using RaviaTestHost<WireframeCanvas> host = RaviaTestHost.Create(new WireframeCanvas { Model = dense }, s_options);
        _ = host.AdvanceTime(1f / 30);
        Assert.Equal(WireframeModel.MaxLines, host.Root.LastLineCount);
        Assert.InRange(host.Arena.CanvasCommandCount, (uint)WireframeModel.MaxLines, (uint)FrameArena.MaxCanvasCommands);

        host.AssertZeroGc(static h => _ = h.AdvanceTime(1f / 60), warmupFrames: 5, measuredFrames: 30, label: "DenseWireframe");
    }

    [Fact]
    public async Task RoutesSwitchBetweenSeamsAndWireframes()
    {
        using RaviaTestHost<M10Routes> host = RaviaTestHost.Create(new M10Routes(), s_options);
        Assert.False(host.Root.ShowsWireframes);
        Assert.NotNull(await host.FindByKeyAsync("msaa-viewport"));

        await host.TapAsync(UiTarget.ByKey("route-wireframes"));
        _ = host.AdvanceTime(1f / 60);
        Assert.True(host.Root.ShowsWireframes);
        Assert.NotNull(await host.FindByKeyAsync("wireframe-summary"));
        Assert.Null(await host.FindByKeyAsync("msaa-viewport"));

        await host.TapAsync(UiTarget.ByKey("route-seams"));
        _ = host.AdvanceTime(1f / 60);
        Assert.False(host.Root.ShowsWireframes);
        Assert.NotNull(await host.FindByKeyAsync("msaa-viewport"));
    }
}
