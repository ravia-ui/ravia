using Xunit;

namespace Ravia.Three.Tests.Rendering;

/// <summary>
/// Must-fail #5 (plan m10b A5/A4): every lit record reaches the GPU — parameter changes without a <c>Version</c> bump,
/// light visibility and layers, invalid parameters, the 128-light cap in traversal order, hemisphere direction.
/// </summary>
public sealed class LitRecordFlowTests
{
    private static (ThreeTestRig Rig, Scene Scene, Camera Camera, Mesh Mesh) Setup(Material material)
    {
        var camera = new PerspectiveCamera(50, 1, 0.1f, 100);
        camera.Position.Set(0, 0, 3);
        var rig = new ThreeTestRig(16, 16, camera: camera);
        var scene = new Scene();
        var mesh = new Mesh(new BoxGeometry(2, 2, 2), material);
        scene.Add(mesh);
        return (rig, scene, camera, mesh);
    }

    private static byte[] Draw(ThreeTestRig rig, Scene scene, Camera camera)
    {
        rig.RenderWarm(scene, camera);
        return rig.Centre;
    }

    [Fact]
    public void ColorAndRoughnessChanges_WithoutVersionBump_ChangePixels()
    {
        var material = new MeshStandardMaterial { Color = 0x808080, Roughness = 0.9f };
        (ThreeTestRig rig, Scene scene, Camera camera, _) = Setup(material);
        using (rig)
        {
            var light = new PointLight(0xffffff, 2);
            light.Position.Set(0, 0, 3);
            scene.Add(light);
            byte[] first = Draw(rig, scene, camera);
            Assert.InRange(first[0], 1, 200);
            int version = material.Version;
            material.Roughness = 0.1f;
            byte[] glossy = Draw(rig, scene, camera);
            Assert.NotEqual(first, glossy);
            material.Color = 0x2040ff;
            byte[] blue = Draw(rig, scene, camera);
            Assert.True(blue[2] > blue[0], $"blue expected, got {string.Join(',', blue)}");
            Assert.Equal(version, material.Version);
        }
    }

    [Fact]
    public void LightsOnDisabledLayersOrUnderInvisibleParents_ContributeNothing()
    {
        (ThreeTestRig rig, Scene scene, Camera camera, _) = Setup(new MeshLambertMaterial());
        using (rig)
        {
            byte[] dark = Draw(rig, scene, camera);
            Assert.Equal(new byte[] { 0, 0, 0 }, dark[..3]);
            var light = new DirectionalLight(0xffffff, 3);
            light.Position.Set(0, 0, 1);
            scene.Add(light);
            Assert.True(Draw(rig, scene, camera)[0] > 100);
            light.Layers.Set(1);
            Assert.Equal(dark, Draw(rig, scene, camera));
            light.Layers.Set(0);
            var parent = new Group { Visible = false };
            scene.Add(parent);
            parent.Add(light);
            Assert.Equal(dark, Draw(rig, scene, camera));
            Assert.Equal(0, rig.Renderer.Writer.LightCount);
        }
    }

    [Fact]
    public void NonFiniteParams_SkipTheMeshAndCountOnce_UntilValid()
    {
        var material = new MeshStandardMaterial();
        (ThreeTestRig rig, Scene scene, Camera camera, _) = Setup(material);
        using (rig)
        {
            scene.Add(new AmbientLight(0xffffff, 3));
            byte[] lit = Draw(rig, scene, camera);
            Assert.Equal(1, rig.Renderer.Info.Render.DrawCalls);
            material.Roughness = float.NaN;
            rig.Renderer.SetAnimationLoop(_ => rig.Renderer.Render(scene, camera));
            rig.Frame();
            Assert.Equal(1, rig.Renderer.Info.Render.Errors);
            Assert.Equal(0, rig.Renderer.Info.Render.DrawCalls);
            rig.Frame();
            Assert.Equal(0, rig.Renderer.Info.Render.DrawCalls);
            material.Roughness = 1;
            rig.Frame();
            Assert.Equal(0, rig.Renderer.Info.Render.Errors);
            Assert.Equal(1, rig.Renderer.Info.Render.DrawCalls);
            Assert.Equal(lit, rig.Centre);
        }
    }

    [Fact]
    public void MoreThan128Lights_KeepTheFirst128InTraversalOrder_AndCountOnce()
    {
        (ThreeTestRig rig, Scene scene, Camera camera, _) = Setup(new MeshLambertMaterial());
        using (rig)
        {
            for (int i = 0; i < 128; i++)
            {
                var off = new DirectionalLight(0xffffff, 0);
                off.Position.Set(0, 0, 1);
                scene.Add(off);
            }

            var red = new DirectionalLight(0xff0000, 5);
            red.Position.Set(0, 0, 1);
            scene.Add(red);
            scene.Add(new AmbientLight(0x00ff00, 3)); // ambient lights never take a slot
            byte[] capped = Draw(rig, scene, camera);
            Assert.Equal(1, rig.Renderer.Info.Render.Errors);
            Assert.Equal(0, capped[0]);
            Assert.True(capped[1] > 100);
            scene.Remove(scene.Children[1]); // the first light (Children[0] is the mesh)
            byte[] fits = Draw(rig, scene, camera);
            Assert.Equal(0, rig.Renderer.Info.Render.Errors);
            Assert.True(fits[0] > 100);
        }
    }

    [Fact]
    public void MovedHemisphereLight_ChangesShading()
    {
        (ThreeTestRig rig, Scene scene, Camera camera, _) = Setup(new MeshLambertMaterial());
        using (rig)
        {
            var hemisphere = new HemisphereLight(0xffffff, 0x000000, 3);
            hemisphere.Position.Set(0, 0, 1);
            scene.Add(hemisphere);
            byte[] sky = Draw(rig, scene, camera);
            hemisphere.Position.Set(0, 0, -1);
            byte[] ground = Draw(rig, scene, camera);
            Assert.True(sky[0] > 100, $"sky {sky[0]}");
            Assert.Equal(0, ground[0]);
        }
    }
}
