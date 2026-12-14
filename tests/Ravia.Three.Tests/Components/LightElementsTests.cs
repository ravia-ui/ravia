using Xunit;
using E = global::Ravia.Three.Components;
using THREE = global::Ravia.Three;

namespace Ravia.Three.Tests.Components;

/// <summary>
/// F2a row 8: every light, lit material and fog element applies its parameters (R3F defaults when unset), changes
/// reach the objects without recreating them, unmount disposes owned objects only, declarative targets work without
/// being in the scene, the canvas tone mapping defaults to ACES (Flat → none), and each change in Demand renders one
/// frame (fixture <see cref="LitScene"/>).
/// </summary>
public sealed class LightElementsTests
{
    private static CanvasTestRig<LitScene> Mount(Action<LitScene>? setup = null)
    {
        var page = new LitScene();
        setup?.Invoke(page);
        var rig = new CanvasTestRig<LitScene>(page);
        _ = rig.RunUntilIdle();
        return rig;
    }

    private static E.ThreeState StateOf(LitScene page) => page.Canvas!.State!;

    [Fact]
    public void Lights_AttachWithTheirParameters()
    {
        using CanvasTestRig<LitScene> rig = Mount();
        LitScene page = rig.Page;
        Scene scene = StateOf(page).Scene;
        Assert.Same(scene, page.Ambient!.Object.Parent);
        Assert.Equal(0.25f, page.Ambient.Object.Intensity);
        Assert.Equal(new Color(0xffeedd), page.Ambient.Object.Color);
        Assert.Equal(new Color(0x404020), page.Hemisphere!.Object.GroundColor);
        Assert.Equal(0.6f, page.Hemisphere.Object.Intensity);
        Assert.Equal(2, page.Directional!.Object.Intensity);
        Assert.Equal(new Vector3(5, 10, 7), page.Directional.Object.Position);
        Assert.Equal(30, page.Point!.Object.Distance);
        Assert.Equal(0, page.Point.Object.Decay);
        SpotLight spot = page.Spot!.Object;
        Assert.Equal(0.3f, spot.Angle);
        Assert.Equal(0.5f, spot.Penumbra);
        Assert.Equal(50, spot.Distance);
        Assert.Equal(1, spot.Decay);
        Assert.Equal(MathF.PI, spot.Intensity);
    }

    [Fact]
    public void UnsetParameters_KeepR186Defaults()
    {
        using CanvasTestRig<LitScene> rig = Mount(p =>
        {
            p.AmbientIntensity = null;
            p.LightColor = null;
            p.Distance = null;
            p.Penumbra = null;
            p.Roughness = null;
            p.Shininess = null;
        });
        LitScene page = rig.Page;
        Assert.Equal(1, page.Ambient!.Object.Intensity);
        Assert.Equal(new Color(1, 1, 1), page.Ambient.Object.Color);
        Assert.Equal(0, page.Point!.Object.Distance);
        Assert.Equal(0, page.Spot!.Object.Penumbra);
        Assert.Equal(1, page.Standard!.Object.Roughness);
        Assert.Equal(30, page.Phong!.Object.Shininess);
    }

    [Fact]
    public void Targets_UpdateTheirOwnMatrix_WithoutJoiningTheScene()
    {
        using CanvasTestRig<LitScene> rig = Mount();
        LitScene page = rig.Page;
        Object3D sun = page.Directional!.Object.Target;
        Assert.Null(sun.Parent);
        Assert.Equal(1, sun.MatrixWorld.Elements[12]);
        Object3D spot = page.Spot!.Object.Target;
        Assert.Null(spot.Parent);
        Assert.Equal(-1, spot.MatrixWorld.Elements[13]);
        page.Set(p => p.SpotTarget = (3, 0, 0));
        _ = rig.RunUntilIdle();
        Assert.Equal(3, spot.MatrixWorld.Elements[12]);
        Assert.Equal(0, spot.MatrixWorld.Elements[13]);
    }

    [Fact]
    public void LitMaterials_ApplyEveryParameter()
    {
        using CanvasTestRig<LitScene> rig = Mount();
        LitScene page = rig.Page;
        var orange = new Color("orange");
        Assert.Equal(orange, page.Lambert!.Object.Color);
        Assert.Equal(new Color(0x101010), page.Lambert.Object.Emissive);
        Assert.Equal(0.5f, page.Lambert.Object.EmissiveIntensity);
        Assert.False(page.Lambert.Object.FlatShading);
        Assert.Equal(new Color(0x333333), page.Phong!.Object.Specular);
        Assert.Equal(60, page.Phong.Object.Shininess);
        Assert.Equal(0.4f, page.Standard!.Object.Roughness);
        Assert.Equal(0.5f, page.Standard.Object.Metalness);
        Assert.Equal(0.75f, page.Standard.Object.EnvMapIntensity);
        THREE.MeshPhysicalMaterial physical = page.Physical!.Object;
        Assert.Equal(0.7f, physical.Clearcoat);
        Assert.Equal(0.2f, physical.ClearcoatRoughness);
        Assert.Equal(1.6f, physical.Ior);
        Assert.Equal(0.5f, physical.Sheen);
        Assert.Equal(0.4f, physical.SheenRoughness);
        Assert.Equal(new Color(0x333333), physical.SheenColor);
        Assert.Equal(0.8f, physical.SpecularIntensity);
        Assert.Equal(new Color(0x333333), physical.SpecularColor);
        Assert.Equal(0.1f, physical.Transmission);
        Assert.Equal(0.2f, physical.Thickness);
        Assert.Equal(3, physical.AttenuationDistance);
        Assert.Equal(new Color(0x333333), physical.AttenuationColor);
        Assert.Equal(0.3f, physical.Iridescence);
        Assert.Equal(1.4f, physical.IridescenceIOR);
        Assert.Equal(0.2f, physical.Anisotropy);
        Assert.Equal(0.1f, physical.AnisotropyRotation);
        Assert.Equal(0.05f, physical.Dispersion);
        Assert.Equal(0.8f, page.Reflective!.Object.Reflectivity, 4);
        Assert.Equal(orange, page.Toon!.Object.Color);
        Assert.Equal(orange, page.Matcap!.Object.Color);
        Assert.True(page.Basic!.Object.Fog);
        Assert.True(page.Normal!.Object.Fog);
        Assert.Equal(9, StateOf(page).Renderer.Info.Render.DrawCalls);
    }

    [Fact]
    public void Changes_MutateWithoutRecreating()
    {
        using CanvasTestRig<LitScene> rig = Mount();
        LitScene page = rig.Page;
        THREE.MeshStandardMaterial standard = page.Standard!.Object;
        PointLight point = page.Point!.Object;
        page.Set(p =>
        {
            p.Roughness = 0.9f;
            p.Clearcoat = 0.1f;
            p.Shininess = 5;
            p.Distance = 12;
            p.Penumbra = 1;
            p.Ground = 0x00ff00;
            p.Fogged = false;
            p.Flatness = true;
            p.Tint = "red";
            p.Emissive = 0x000000;
            p.Specular = 0xffffff;
            p.Reflectivity = 0.2f;
            p.SunTarget = (0, 0, 4);
        });
        _ = rig.RunUntilIdle();
        Assert.Same(standard, page.Standard.Object);
        Assert.Same(standard, ((Mesh)StateOf(page).Scene.GetObjectByName("standard")!).Material);
        Assert.Same(point, page.Point.Object);
        Assert.Equal(0.9f, standard.Roughness);
        Assert.Equal(0.1f, page.Physical!.Object.Clearcoat);
        Assert.Equal(5, page.Phong!.Object.Shininess);
        Assert.Equal(12, point.Distance);
        Assert.Equal(1, page.Spot!.Object.Penumbra);
        Assert.Equal(new Color(0x00ff00), page.Hemisphere!.Object.GroundColor);
        Assert.False(page.Lambert!.Object.Fog);
        Assert.False(page.Basic!.Object.Fog);
        Assert.False(page.Normal!.Object.Fog);
        Assert.True(page.Matcap!.Object.FlatShading);
        Assert.Equal(new Color("red"), page.Toon!.Object.Color);
        Assert.Equal(0.2f, page.Reflective!.Object.Reflectivity, 4);
        Assert.Equal(4, page.Directional!.Object.Target.MatrixWorld.Elements[14]);
    }

    [Fact]
    public void Fog_SetsSceneFog_AndSwitchesKinds()
    {
        using CanvasTestRig<LitScene> rig = Mount();
        LitScene page = rig.Page;
        Scene scene = StateOf(page).Scene;
        THREE.Fog linear = Assert.IsType<THREE.Fog>(scene.Fog);
        Assert.Same(page.LinearFog!.Object, linear);
        Assert.Equal(2, linear.Near);
        Assert.Equal(20, linear.Far);
        Assert.Equal(new Color(0x202020), linear.Color);
        page.Set(p => p.Near = 5);
        _ = rig.RunUntilIdle();
        Assert.Equal(5, linear.Near);

        page.Set(p => p.FogMode = 2);
        _ = rig.RunUntilIdle();
        THREE.FogExp2 exp = Assert.IsType<THREE.FogExp2>(scene.Fog);
        Assert.Equal(0.05f, exp.Density);
        page.Set(p =>
        {
            p.Density = 0.1f;
            p.FogColor = 0xffffff;
        });
        _ = rig.RunUntilIdle();
        Assert.Equal(0.1f, exp.Density);
        Assert.Equal(new Color(1, 1, 1), exp.Color);

        page.Set(p => p.FogMode = 0);
        _ = rig.RunUntilIdle();
        Assert.Null(scene.Fog);
    }

    [Fact]
    public void FogUnmount_RestoresThePreviousFog()
    {
        using CanvasTestRig<LitScene> rig = Mount(p => p.FogMode = 0);
        LitScene page = rig.Page;
        Scene scene = StateOf(page).Scene;
        var mine = new THREE.Fog(new Color(1, 0, 0), 1, 2);
        scene.Fog = mine;
        page.Set(p => p.FogMode = 2);
        _ = rig.RunUntilIdle();
        Assert.IsType<THREE.FogExp2>(scene.Fog);
        page.Set(p => p.FogMode = 0);
        _ = rig.RunUntilIdle();
        Assert.Same(mine, scene.Fog);
    }

    [Fact]
    public void Unmount_RemovesAndDisposesOwnedLightsOnly()
    {
        using CanvasTestRig<LitScene> rig = Mount();
        LitScene page = rig.Page;
        Scene scene = StateOf(page).Scene;
        PointLight point = page.Point!.Object;
        SpotLight spot = page.Spot!.Object;
        int children = scene.Children.Count;
        page.Set(p => p.ShowLights = false);
        _ = rig.RunUntilIdle();
        Assert.Equal(children - 5, scene.Children.Count);
        Assert.Null(point.Parent);
        Assert.True(point.IsDisposed);
        Assert.True(spot.IsDisposed);
        Assert.False(page.Standard!.Object.IsDisposed);
        Assert.Equal(0, StateOf(page).Renderer.Info.Render.Errors);
    }

    [Fact]
    public void Canvas_DefaultsToAces_AndFlatTurnsItOff()
    {
        using CanvasTestRig<LitScene> rig = Mount();
        LitScene page = rig.Page;
        THREE.WebGPURenderer renderer = StateOf(page).Renderer;
        Assert.Equal(ToneMapping.ACESFilmic, renderer.ToneMapping);
        Assert.Equal(4u, (uint)renderer.ToneMapping);
        page.Set(p => p.Flat = true);
        _ = rig.RunUntilIdle();
        Assert.Equal(ToneMapping.None, renderer.ToneMapping);
        page.Set(p =>
        {
            p.Flat = false;
            p.ToneMapping = ToneMapping.AgX;
        });
        _ = rig.RunUntilIdle();
        Assert.Equal(ToneMapping.AgX, renderer.ToneMapping);
    }

    [Fact]
    public void CanvasWithoutParameters_UsesAces()
    {
        var canvas = new E.ThreeCanvas();
        Assert.Equal(ToneMapping.ACESFilmic, canvas.ToneMapping);
        Assert.False(canvas.Flat);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Demand_EachChange_RendersExactlyOneFrame(int which)
    {
        using CanvasTestRig<LitScene> rig = Mount();
        LitScene page = rig.Page;
        E.ThreeState state = StateOf(page);
        long frames = state.FrameCount;
        page.Set(p =>
        {
            switch (which)
            {
                case 0: p.AmbientIntensity = 0.9f; break;
                case 1: p.Near = 7; break;
                case 2: p.ToneMapping = ToneMapping.Neutral; break;
                default: p.Roughness = 0.1f; break;
            }
        });
        _ = rig.RunUntilIdle();
        Assert.Equal(frames + 1, state.FrameCount);
        Assert.True(rig.IsIdle);
    }
}
