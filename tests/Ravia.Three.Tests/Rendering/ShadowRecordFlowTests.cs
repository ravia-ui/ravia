using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Ravia.Three.Interop;
using Xunit;

namespace Ravia.Three.Tests.Rendering;

[Collection("ProcessBudget")]
public sealed class ShadowRecordFlowTests
{
    [Fact]
    public void Layout()
    {
        Assert.Equal(448, Unsafe.SizeOf<RaviaThreeShadow>());
        string[] fields = ["LightIndex", "Width", "Height", "MapSlot", "Bias", "NormalBias", "Radius", "Intensity",
            "Near", "Far", "BlurSamples", "FaceCount", "Reserved", "Matrices"];
        for (int i = 0; i < fields.Length; i++)
        {
            Assert.Equal(i == 13 ? 64 : i * 4, Marshal.OffsetOf<RaviaThreeShadow>(fields[i]).ToInt32());
        }
    }

    [Fact]
    public unsafe void MatricesMatchR186()
    {
        using var renderer = new WebGPURenderer();
        renderer.ShadowMap.Enabled = true;
        renderer.ShadowMap.Type = ShadowMapType.PCFSoft;
        var scene = new Scene();
        var sun = new DirectionalLight();
        var spot = new SpotLight();
        var point = new PointLight();
        point.Shadow.Camera.FilmOffset = 5;
        point.Shadow.Camera.Zoom = 2;
        scene.Add(new AmbientLight());
        foreach (Light light in new Light[] { sun, spot, point })
        {
            light.Position.Set(2, 4, 3);
            light.CastShadow = true;
            scene.Add(light);
        }

        renderer.Render(scene, new PerspectiveCamera());
        Assert.Equal(ShadowMapType.PCF, renderer.ShadowMap.Type);
        Assert.Equal(0, point.Shadow.Camera.FilmOffset);
        Assert.Equal(1, point.Shadow.Camera.Zoom);
        Assert.Equal(3, renderer.Writer.ShadowCount);
        using var expected = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "three-r186", "shadows.json")));
        int index = 0;
        for (int i = 0; i < 3; i++)
        {
            RaviaThreeShadow* projection = renderer.Writer.Shadows + i;
            Assert.Equal((uint)i + 1, projection->LightIndex);
            Assert.Equal(i, renderer.Writer.Lights[i + 1].Shadow);
            Assert.Equal(i == 2 ? 6u : 1u, projection->FaceCount);
            for (int face = 0; face < projection->FaceCount; face++)
            {
                JsonElement reference = expected.RootElement.GetProperty("matrices")[index++];
                for (int j = 0; j < 16; j++)
                {
                    Assert.InRange(MathF.Abs(reference[j].GetSingle() - projection->Matrices[face * 16 + j]), 0, 1e-5f);
                }
            }
        }

        Assert.Equal(8, index);
    }

    [Fact]
    public unsafe void ProjectorSurvivesDisabledDepthAndClonesShareTheTexture()
    {
        using var renderer = new WebGPURenderer();
        Assert.Throws<ArgumentOutOfRangeException>(() => renderer.ShadowMap.Type = (ShadowMapType)7);
        var spot = new SpotLight { Map = new Texture(), CastShadow = true, Distance = 8 };
        spot.Shadow.Focus = 0.6f;
        spot.Shadow.MapSize.Set(512, 256);
        SpotLight copy = spot.Clone();
        Assert.NotSame(copy.Shadow.Camera, spot.Shadow.Camera);
        Assert.Same(spot.Map, copy.Map);
        Assert.Equal(spot.Shadow.Focus, copy.Shadow.Focus);
        Assert.Throws<ArgumentException>(() => copy.Shadow.Copy(new PointLightShadow()));
        var scene = new Scene();
        scene.Add(copy);
        var camera = new PerspectiveCamera();
        renderer.Render(scene, camera);
        Assert.Equal(2u, renderer.Writer.Lights->Flags);
        Assert.Equal(8, renderer.Writer.Shadows->Far);
        Assert.Equal(2, copy.Shadow.Camera.Aspect);
        copy.Shadow.MapSize.X = float.NaN;
        renderer.Render(scene, camera);
        Assert.Equal(0u, renderer.Writer.Shadows->FaceCount);
        copy.Map = null;
        renderer.Render(scene, camera);
        Assert.Equal(0, renderer.Writer.ShadowCount);
        Assert.Equal(-1, renderer.Writer.Lights->Shadow);
    }

    [Theory]
    [InlineData(ShadowMapType.PCF)]
    [InlineData(ShadowMapType.VSM)]
    public void MovingShadowFramesAllocateNothing(ShadowMapType filter)
    {
        var camera = new PerspectiveCamera(55, 1, 0.1f, 50);
        camera.Position.Z = 16;
        using var rig = new ThreeTestRig(64, 64, parameters: new WebGPURendererParameters { Antialias = true }, camera: camera);
        WebGPURenderer renderer = rig.Renderer;
        renderer.ShadowMap.Enabled = true;
        renderer.ShadowMap.Type = filter;
        var scene = new Scene();
        var sun = new DirectionalLight();
        var point = new PointLight();
        var a = new SpotLight();
        var b = new SpotLight();
        Light[] lights = [sun, point, a, b];
        foreach (LightShadow s in new LightShadow[] { sun.Shadow, point.Shadow, a.Shadow, b.Shadow })
        {
            s.MapSize.Set(64, 64);
        }

        foreach (Light light in lights)
        {
            light.CastShadow = true;
            scene.Add(light);
        }

        var red = new DataTexture(new byte[] { 255, 0, 0, 255 }, 1, 1) { NeedsUpdate = true };
        var blue = new DataTexture(new byte[] { 0, 0, 255, 255 }, 1, 1) { NeedsUpdate = true };
        var material = new MeshStandardMaterial { Map = red, AlphaTest = 0.5f };
        var geometry = new BoxGeometry(0.5f, 0.5f, 0.5f);
        for (int i = 0; i < 100; i++)
        {
            var mesh = new Mesh(geometry, material) { CastShadow = true, ReceiveShadow = true };
            mesh.Position.Set((i % 10) - 5, (i / 10) - 5, 0);
            scene.Add(mesh);
        }

        int tick = 0;
        renderer.SetAnimationLoop(_ =>
        {
            tick++;
            for (int i = 0; i < lights.Length; i++)
            {
                lights[i].Position.Set(MathF.Cos(tick * 0.01f + i) * 4, i, 6);
            }
            a.Map = (tick & 1) == 0 ? red : blue;
            b.Map = (tick & 1) == 0 ? blue : red;
            renderer.Render(scene, camera);
        });
        _ = rig.Harness.Controller.StepIfDirty();
        for (int i = 0; i < 30; i++) rig.Frame();
        nuint capacity = renderer.Writer.CapacityBytes;
        int start = tick;
        for (int i = 0; i < 120; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            rig.Frame();
            long delta = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(0, delta);
            Assert.Equal(capacity, renderer.Writer.CapacityBytes);
            Assert.Equal(4, renderer.Info.Render.ShadowLights);
            Assert.Equal(0, renderer.Info.Render.Errors);
        }
        Assert.Equal(start + 120, tick);
        renderer.PurgeTextures();
        Assert.Equal(0, renderer.Info.Render.ShadowLights);
        rig.Frame();
        rig.Frame();
        Assert.Equal(4, renderer.Info.Render.ShadowLights);
        renderer.ResetGpuState();
        Assert.Equal(0, renderer.Info.Render.TargetBytes);
    }

    [Fact]
    public unsafe void PendingReplacementDropsOldPixelsAndRetainsOrdinal()
    {
        var camera = new PerspectiveCamera();
        using var rig = new ThreeTestRig(64, 64, camera: camera);
        var texture = new DataTexture(new byte[] { 255, 0, 0, 255 }, 1, 1) { NeedsUpdate = true };
        var spot = new SpotLight { Map = texture };
        var scene = new Scene();
        scene.Add(spot);
        WebGPURenderer r = rig.Renderer;
        r.SetAnimationLoop(_ => r.Render(scene, camera));
        _ = rig.Harness.Controller.StepIfDirty();
        for (int i = 0; i < 4; i++) rig.Frame();
        uint slot = r.Writer.Shadows->MapSlot;
        Assert.Equal(1, r.Info.Memory.Textures);
        long charged = TextureBudget.UsedBytes;
        texture.Source = new TextureSource();
        r.TestBeforeSubmit = static _ => throw new InvalidOperationException("abandon release");
        Assert.Throws<InvalidOperationException>(() => r.Render(scene, camera));
        Assert.Equal(charged, TextureBudget.UsedBytes);
        Assert.Equal(4, r.Tracker.TextureBytes);
        r.TestBeforeSubmit = null;
        rig.Frame();
        Assert.Equal(charged - 4, TextureBudget.UsedBytes);
        Assert.Equal(slot, r.Writer.Shadows->MapSlot);
        Assert.Equal(0, r.Info.Memory.Textures);
        texture.Image = new TextureImage(1, 1, new byte[] { 0, 0, 255, 255 });
        texture.NeedsUpdate = true;
        rig.Frame();
        Assert.Equal(slot, r.Writer.Shadows->MapSlot);
        Assert.Equal(1, r.Info.Memory.Textures);
        long limit = WebGPURenderer.MaxTextureBytes;
        try
        {
            foreach (bool invalid in new[] { true, false })
            {
                WebGPURenderer.MaxTextureBytes = charged + 4;
                texture.Image = new TextureImage(2, 2, new byte[invalid ? 3 : 16]);
                texture.NeedsUpdate = true;
                rig.Frame();
                Assert.Equal(slot, r.Writer.Shadows->MapSlot);
                Assert.Equal(0, r.Info.Memory.Textures);
                Assert.Equal(charged - 4, TextureBudget.UsedBytes);
                WebGPURenderer.MaxTextureBytes = limit;
                texture.Image = new TextureImage(1, 1, new byte[] { 0, 0, 255, 255 });
                texture.NeedsUpdate = true;
                rig.Frame();
                Assert.Equal(1, r.Info.Memory.Textures);
                Assert.Equal(slot, r.Writer.Shadows->MapSlot);
            }
        }
        finally
        {
            WebGPURenderer.MaxTextureBytes = limit;
        }
    }

    [Fact]
    public unsafe void AdmissionSkipsInvalidDuplicateFifthAndOverflowBeforeStaging()
    {
        var camera = new PerspectiveCamera();
        using var rig = new ThreeTestRig(64, 64, camera: camera);
        var scene = new Scene();
        var lights = new SpotLight[6];
        for (int i = 0; i < lights.Length; i++)
        {
            lights[i] = new SpotLight { Map = new DataTexture(new byte[] { (byte)i, 0, 0, 255 }, 1, 1) { NeedsUpdate = true } };
            scene.Add(lights[i]);
        }
        lights[0].Position.Set(0, 0, 3);
        lights[0].Shadow.Aspect = 1e15f;
        scene.Add(new SpotLight { Map = lights[1].Map });
        for (int i = 0; i < 122; i++) scene.Add(new DirectionalLight());
        var overflow = new SpotLight { Map = lights[0].Map };
        scene.Add(overflow);
        WebGPURenderer r = rig.Renderer;
        int pins = 0;
        r.TestBeforeSubmit = writer => pins = writer.PinCount;
        r.SetAnimationLoop(_ => r.Render(scene, camera));
        _ = rig.Harness.Controller.StepIfDirty();
        for (int i = 0; i < 4; i++) rig.Frame();
        Assert.True(r.Info.Render.ProjectorsOverflowed);
        Assert.Equal(4, r.Info.Memory.Textures);
        lights[1].Visible = false;
        lights[2].Visible = false;
        rig.Frame();
        Assert.Equal(1, pins);
        Assert.Equal(1, r.Writer.TextureCount);
        Assert.Equal(5, r.Info.Memory.Textures);
        Assert.Equal(r.Writer.Shadows[3].MapSlot, r.Writer.Textures->Slot);
        lights[3].Visible = false;
        rig.Frame();
        Assert.Equal(1, pins);
        Assert.Equal(1, r.Writer.TextureCount);
        Assert.Equal(6, r.Info.Memory.Textures);
        Assert.Equal(r.Writer.Shadows[r.Writer.ShadowCount - 1].MapSlot, r.Writer.Textures->Slot);
    }
}
