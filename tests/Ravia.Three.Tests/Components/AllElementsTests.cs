using Xunit;
using E = global::Ravia.Three.Components;

namespace Ravia.Three.Tests.Components;

/// <summary>
/// F1c C7/C8: every geometry and material element and both camera elements apply their parameters, rebuild or mutate on
/// change, and the orthographic <c>Manual</c> flag can change after the camera became the default (fixture
/// <see cref="AllElementsScene"/>).
/// </summary>
public sealed class AllElementsTests
{
    private static CanvasTestRig<AllElementsScene> Mount(Action<AllElementsScene>? setup = null)
    {
        var page = new AllElementsScene();
        setup?.Invoke(page);
        var rig = new CanvasTestRig<AllElementsScene>(page);
        _ = rig.RunUntilIdle();
        return rig;
    }

    private static Mesh Find(AllElementsScene page, string name)
    {
        foreach (Object3D child in page.Canvas!.State!.Scene.Children)
        {
            if (child.Name == name)
            {
                return (Mesh)child;
            }
        }

        throw new InvalidOperationException(name);
    }

    [Fact]
    public void EveryGeometryElement_CreatesItsGeometryFromArgs()
    {
        using CanvasTestRig<AllElementsScene> rig = Mount();
        AllElementsScene page = rig.Page;
        Assert.Equal(new BoxGeometryParameters(2, 2, 2, 1, 1, 1), Assert.IsType<BoxGeometry>(Find(page, "box").Geometry).Parameters);
        Assert.Equal(0.5f, Assert.IsType<CapsuleGeometry>(Find(page, "capsule").Geometry).Parameters.Radius);
        Assert.Equal(12, Assert.IsType<CircleGeometry>(Find(page, "circle").Geometry).Parameters.Segments);
        Assert.Equal(12, Assert.IsType<ConeGeometry>(Find(page, "cone").Geometry).Parameters.RadialSegments);
        Assert.Equal(12, Assert.IsType<CylinderGeometry>(Find(page, "cylinder").Geometry).Parameters.RadialSegments);
        Assert.Equal(1, Assert.IsType<DodecahedronGeometry>(Find(page, "dodecahedron").Geometry).Parameters.Radius);
        Assert.Equal(1, Assert.IsType<IcosahedronGeometry>(Find(page, "icosahedron").Geometry).Parameters.Radius);
        Assert.Equal(1, Assert.IsType<OctahedronGeometry>(Find(page, "octahedron").Geometry).Parameters.Radius);
        Assert.Equal(12, Assert.IsType<PlaneGeometry>(Find(page, "plane").Geometry).Parameters.WidthSegments);
        Assert.Same(page.Vertices, Assert.IsType<PolyhedronGeometry>(Find(page, "polyhedron").Geometry).Parameters.Vertices);
        Assert.Equal(12, Assert.IsType<RingGeometry>(Find(page, "ring").Geometry).Parameters.ThetaSegments);
        Assert.Equal(12, Assert.IsType<SphereGeometry>(Find(page, "sphere").Geometry).Parameters.WidthSegments);
        Assert.Equal(1, Assert.IsType<TetrahedronGeometry>(Find(page, "tetrahedron").Geometry).Parameters.Radius);
        Assert.Equal(12, Assert.IsType<TorusGeometry>(Find(page, "torus").Geometry).Parameters.TubularSegments);
        Assert.Equal(12, Assert.IsType<TorusKnotGeometry>(Find(page, "torusknot").Geometry).Parameters.TubularSegments);
    }

    [Fact]
    public void ChangingArgs_RebuildsEveryGeometry()
    {
        using CanvasTestRig<AllElementsScene> rig = Mount();
        AllElementsScene page = rig.Page;
        string[] names = ["circle", "cone", "cylinder", "dodecahedron", "icosahedron", "octahedron", "plane", "polyhedron", "ring", "sphere", "tetrahedron", "torus", "torusknot"];
        var before = new BufferGeometry[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            before[i] = Find(page, names[i]).Geometry;
        }

        page.Set(p =>
        {
            p.Segments = 16;
            p.Detail = 1;
        });
        _ = rig.RunUntilIdle();
        for (int i = 0; i < names.Length; i++)
        {
            Assert.NotSame(before[i], Find(page, names[i]).Geometry);
            Assert.True(before[i].IsDisposed, names[i]);
        }

        Assert.Equal(16, ((SphereGeometry)Find(page, "sphere").Geometry).Parameters.WidthSegments);
        Assert.Equal(1, ((IcosahedronGeometry)Find(page, "icosahedron").Geometry).Parameters.Detail);
    }

    [Fact]
    public void MaterialElements_ApplyEveryParameter()
    {
        using CanvasTestRig<AllElementsScene> rig = Mount();
        AllElementsScene page = rig.Page;
        var basic = (MeshBasicMaterial)Find(page, "box").Material;
        Assert.Equal(new Color("orange"), basic.Color);
        Assert.True(basic.Wireframe);
        Assert.Equal(Side.Double, basic.Side);
        Assert.True(basic.Transparent);
        Assert.Equal(0.5f, basic.Opacity);
        Assert.False(basic.DepthTest);
        Assert.False(basic.DepthWrite);
        Assert.True(basic.Visible);
        Assert.Equal(0.25f, basic.AlphaTest);
        Assert.True(basic.VertexColors);
        Assert.Equal("basic", basic.Name);

        var normal = (MeshNormalMaterial)Find(page, "capsule").Material;
        Assert.True(normal.FlatShading);
        Assert.True(normal.Wireframe);

        var depth = (MeshDepthMaterial)Find(page, "circle").Material;
        Assert.Equal(DepthPacking.Basic, depth.DepthPacking);
        Assert.True(depth.Wireframe);

        // F2b D7: every map parameter reaches the material (by reference).
        Texture tex = page.Tex!;
        Assert.All(new[] { basic.Map, basic.AlphaMap, basic.AoMap, basic.LightMap, basic.SpecularMap }, m => Assert.Same(tex, m));
        Assert.Equal((0.5f, 2f), (basic.AoMapIntensity, basic.LightMapIntensity));
        Assert.All(new[] { normal.BumpMap, normal.NormalMap, normal.DisplacementMap }, m => Assert.Same(tex, m));
        Assert.Equal((2f, 3f, -1f), (normal.BumpScale, normal.DisplacementScale, normal.DisplacementBias));
        Assert.Equal(NormalMapType.ObjectSpace, normal.NormalMapType);
        Assert.Equal(new Vector2(0.5f, -1), normal.NormalScale);
        Assert.All(new[] { depth.Map, depth.AlphaMap, depth.DisplacementMap }, m => Assert.Same(tex, m));
        Assert.Equal((2f, 0.5f), (depth.DisplacementScale, depth.DisplacementBias));
    }

    [Fact]
    public void MapParameters_NullRemovesTheMap_AndUnmountNeverDisposesIt()
    {
        CanvasTestRig<AllElementsScene> rig = Mount();
        AllElementsScene page = rig.Page;
        var basic = (MeshBasicMaterial)Find(page, "box").Material;
        Texture tex = page.Tex!;
        page.Set(p => p.Tex = null);
        _ = rig.RunUntilIdle();
        Assert.Null(basic.Map);
        Assert.Null(basic.AlphaMap);
        Assert.Equal(0.5f, basic.AoMapIntensity);
        page.Set(p => p.Tex = tex);
        _ = rig.RunUntilIdle();
        Assert.Same(tex, basic.Map);
        rig.Harness.Scene.UnmountScene();
        Assert.True(basic.IsDisposed);
        Assert.False(tex.IsDisposed);
        rig.Dispose();
    }

    [Fact]
    public void MaterialParameters_ChangeInPlace_AndNullKeepsTheValue()
    {
        using CanvasTestRig<AllElementsScene> rig = Mount();
        AllElementsScene page = rig.Page;
        var basic = (MeshBasicMaterial)Find(page, "box").Material;
        var normal = (MeshNormalMaterial)Find(page, "capsule").Material;
        page.Set(p =>
        {
            p.Tint = "hotpink";
            p.Wire = false;
            p.Opacity = 0.75f;
        });
        _ = rig.RunUntilIdle();
        Assert.Same(basic, Find(page, "box").Material);
        Assert.Equal(new Color("hotpink"), basic.Color);
        Assert.False(basic.Wireframe);
        Assert.False(normal.FlatShading);
        Assert.Equal(0.75f, basic.Opacity);

        basic.Opacity = 0.3f;
        page.Set(p =>
        {
            p.Opacity = null;
            p.Tint = null;
        });
        _ = rig.RunUntilIdle();
        Assert.Equal(0.3f, basic.Opacity);
        Assert.Equal(new Color("hotpink"), basic.Color);
    }

    [Fact]
    public void PerspectiveCamera_AppliesItsParameters()
    {
        using CanvasTestRig<AllElementsScene> rig = Mount(p => p.UsePerspective = true);
        AllElementsScene page = rig.Page;
        PerspectiveCamera camera = page.Perspective!.Object;
        Assert.Same(camera, page.Canvas!.State!.Camera);
        Assert.Equal(40, camera.Fov);
        Assert.Equal(0.5f, camera.Near);
        Assert.Equal(50, camera.Far);
        Assert.Equal(2, camera.Zoom);
        page.Set(p => p.Fov = 60);
        _ = rig.RunUntilIdle();
        Assert.Equal(60, camera.Fov);
    }

    [Fact]
    public void OrthographicCamera_FollowsTheCanvasSize_UnlessManual()
    {
        using CanvasTestRig<AllElementsScene> rig = Mount(p => p.UseOrthographic = true);
        AllElementsScene page = rig.Page;
        OrthographicCamera camera = page.Orthographic!.Object;
        Assert.Same(camera, page.Canvas!.State!.Camera);
        Assert.Equal(-32, camera.Left);
        Assert.Equal(32, camera.Right);
        Assert.Equal(24, camera.Top);
        Assert.Equal(-24, camera.Bottom);
        Assert.Equal(0.5f, camera.Near);
        Assert.Equal(50, camera.Far);

        page.Set(p => p.Manual = true);
        _ = rig.RunUntilIdle();
        Assert.Equal(-4, camera.Left);
        Assert.Equal(4, camera.Right);
        Assert.Equal(3, camera.Top);
        Assert.Equal(-3, camera.Bottom);

        page.Set(p => p.Zoom = 2);
        _ = rig.RunUntilIdle();
        Assert.Equal(-4, camera.Left);
        Assert.Equal(2, camera.Zoom);

        page.Set(p => p.Manual = false);
        _ = rig.RunUntilIdle();
        Assert.Equal(-32, camera.Left);
    }

    [Fact]
    public void ManualOrthographicCamera_KeepsItsPlanesFromTheStart()
    {
        using CanvasTestRig<AllElementsScene> rig = Mount(p =>
        {
            p.UseOrthographic = true;
            p.Manual = true;
        });
        OrthographicCamera camera = rig.Page.Orthographic!.Object;
        Assert.Equal(-4, camera.Left);
        Assert.Equal(3, camera.Top);
    }

    [Fact]
    public void FrameState_ExposesTheFrame_AndCompares()
    {
        var page = new SpikeScene();
        using var rig = new CanvasTestRig<SpikeScene>(page);
        _ = rig.RunUntilIdle();
        E.ThreeState state = page.Canvas!.State!;
        var a = new E.FrameState(state.Scene, 0.5f, 1.25, state);
        var b = new E.FrameState(state.Scene, 0.5f, 1.25, state);
        var c = new E.FrameState(state.Scene, 0.25f, 1.25, state);
        Assert.Equal(a, b);
        Assert.True(a == b);
        Assert.True(a != c);
        Assert.True(a.Equals((object)b));
        Assert.False(a.Equals(c));
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.Same(state.Scene, a.Object);
        Assert.Equal(0.5f, a.Delta);
        Assert.Equal(1.25, a.Elapsed);
        Assert.Same(state, a.State);
    }
}
