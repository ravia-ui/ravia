using Ravia.Three.Interop;
using Ravia.Three.Tests.Textures;
using Xunit;

namespace Ravia.Three.Tests.Rendering;

/// <summary>
/// Must-fail #7 (plan m10b F2b): textured meshes of every map-carrying kind, with loaded and data textures, a
/// per-frame UV offset/rotation animation, a per-frame <c>NeedsUpdate</c> on a data texture (full re-upload of its
/// pinned array) and on a loaded texture (state-only record) allocate 0 managed bytes per frame.
/// </summary>
public sealed class ZeroGcTexturedFrameTests
{
    private const int Meshes = 60;
    private const int Frames = 120;

    [Fact]
    public void TexturedScene_WithUvAnimationAndUploads_AllocatesNothing()
    {
        var camera = new PerspectiveCamera(60, 1, 0.1f, 200);
        camera.Position.Set(0, 0, 25);
        using var rig = new ThreeTestRig(64, 64, camera: camera);
        var loader = new TextureLoader();
        string dir = Path.Combine(GoldenScenes.Directory, "textures");
        Texture grid = loader.Load(ImageSource.FromFile(Path.Combine(dir, "uv_grid.png")));
        grid.ColorSpace = ColorSpace.SRGB;
        Texture normal = loader.Load(ImageSource.FromFile(Path.Combine(dir, "normal_bumps.png")));
        Texture orm = loader.Load(ImageSource.FromFile(Path.Combine(dir, "orm.png")));
        DecodeWait.Settled(grid, normal, orm);
        var data = new DataTexture(new byte[4 * 4 * 4], 4, 4) { NeedsUpdate = true };
        var gradient = new DataTexture(new byte[] { 64, 128, 255 }, 3, 1, ThreeConstants.RedFormat) { NeedsUpdate = true };
        var state = new LoopState(rig.Renderer, camera, grid, data);
        var geometry = new SphereGeometry(0.8f, 16, 8);
        for (int i = 0; i < Meshes; i++)
        {
            Material material = (i % 6) switch
            {
                0 => new MeshBasicMaterial { Map = grid, AlphaMap = data },
                1 => new MeshLambertMaterial { Map = grid, NormalMap = normal },
                2 => new MeshPhongMaterial { Map = data, SpecularMap = orm, BumpMap = orm },
                3 => new MeshStandardMaterial { Map = grid, NormalMap = normal, RoughnessMap = orm, MetalnessMap = orm, AoMap = orm },
                4 => new MeshToonMaterial { Map = grid, GradientMap = gradient },
                _ => new MeshPhysicalMaterial { Map = grid, ClearcoatMap = orm, SheenColorMap = data, Clearcoat = 1, Sheen = 1 },
            };
            var mesh = new Mesh(geometry, material);
            mesh.Position.Set(((i % 10) - 5) * 2.5f, ((i / 10) - 3) * 2.5f, 0);
            state.Scene.Add(mesh);
        }

        state.Scene.Add(new AmbientLight(0xffffff, 0.5f));
        state.Scene.Add(new DirectionalLight(0xffffff, 1));
        rig.Renderer.SetAnimationLoop(state, static (s, _) =>
        {
            s.Tick++;
            s.Grid.Offset.Set(s.Tick * 0.01f, 0);
            s.Grid.Rotation = s.Tick * 0.02f;
            s.Grid.NeedsUpdate = (s.Tick & 7) == 0;
            ((byte[])s.Data.Image!.Data!)[0] = (byte)s.Tick;
            s.Data.NeedsUpdate = true;
            s.Renderer.Render(s.Scene, s.Camera);
        });
        _ = rig.Harness.Controller.StepIfDirty();
        for (int i = 0; i < 30; i++)
        {
            rig.Frame();
        }

        Assert.True(rig.Renderer.Info.Memory.Textures >= 5);
        long frameBefore = rig.Renderer.Info.Frame;
        nuint writerCapacity = rig.Renderer.Writer.CapacityBytes;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < Frames; i++)
        {
            rig.Frame();
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
        Assert.Equal(frameBefore + Frames, rig.Renderer.Info.Frame);
        Assert.Equal(writerCapacity, rig.Renderer.Writer.CapacityBytes);
        Assert.Equal(0, rig.Renderer.Info.Render.Errors);
        Assert.Equal(rig.Renderer.Tracker.TextureBytes, rig.Renderer.Info.Memory.TextureBytes);
        Assert.Equal(0, rig.Renderer.Writer.PinCount);
    }

    [Fact]
    public void HundredMeshesOverSevenKinds_ThreeAnimatedTextures_SendOnlyAnimatedMapsRecords()
    {
        var camera = new PerspectiveCamera(60, 1, 0.1f, 200);
        camera.Position.Set(0, 0, 30);
        using var rig = new ThreeTestRig(64, 64, camera: camera);
        var loader = new TextureLoader();
        string dir = Path.Combine(GoldenScenes.Directory, "textures");
        Texture[] images = [.. new[] { "uv_grid.png", "orm.png", "normal_bumps.png", "ao_rings.png", "matcap_clay.png", "emissive_dots.png" }
            .Select(f => loader.Load(ImageSource.FromFile(Path.Combine(dir, f))))];
        DecodeWait.Settled(images);
        Texture[] animated = [images[0].Clone(), images[1].Clone(), images[2].Clone()];
        var animatedState = new AnimatedState(rig.Renderer, camera, animated);
        var geometry = new SphereGeometry(0.8f, 12, 6);
        int animatedMaterials = 0;
        for (int i = 0; i < 100; i++)
        {
            Texture t(int k) => (i % 4 == 0) ? animated[k % 3] : images[k % images.Length];
            Material material = (i % 7) switch
            {
                0 => new MeshBasicMaterial { Map = t(0) },
                1 => new MeshLambertMaterial { Map = t(1), EmissiveMap = images[5] },
                2 => new MeshPhongMaterial { Map = t(2), SpecularMap = images[1], NormalMap = images[2] },
                3 => new MeshToonMaterial { Map = t(0), AoMap = images[3] },
                4 => new MeshMatcapMaterial { Map = t(1), Matcap = images[4] },
                5 => new MeshStandardMaterial { Map = t(2), RoughnessMap = images[1], MetalnessMap = images[1], NormalMap = images[2], AoMap = images[3], EmissiveMap = images[5] },
                _ => new MeshPhysicalMaterial { Map = t(0), ClearcoatMap = images[1], SheenColorMap = images[0], Clearcoat = 1, Sheen = 1 },
            };
            animatedMaterials += i % 4 == 0 ? 1 : 0;
            var mesh = new Mesh(geometry, material);
            mesh.Position.Set(((i % 10) - 5) * 2.5f, ((i / 10) - 5) * 2.5f, 0);
            animatedState.Scene.Add(mesh);
        }

        animatedState.Scene.Add(new AmbientLight(0xffffff, 0.5f));
        animatedState.Scene.Add(new DirectionalLight(0xffffff, 1));
        // Accumulated over every measured frame (not only the last): no texture record ever, and exactly one maps
        // record per animated material per frame.
        int textureRecords = 0, minMapRecords = int.MaxValue, maxMapRecords = 0, submits = 0;
        rig.Renderer.TestBeforeSubmit = w =>
        {
            textureRecords += w.TextureCount;
            minMapRecords = global::System.Math.Min(minMapRecords, w.MaterialMapCount);
            maxMapRecords = global::System.Math.Max(maxMapRecords, w.MaterialMapCount);
            submits++;
        };
        rig.Renderer.SetAnimationLoop(animatedState, static (s, _) =>
        {
            s.Tick++;
            for (int k = 0; k < s.Animated.Length; k++)
            {
                s.Animated[k].Offset.Set(s.Tick * 0.01f * (k + 1), 0);
                s.Animated[k].Rotation = s.Tick * 0.01f;
            }

            s.Renderer.Render(s.Scene, s.Camera);
        });
        _ = rig.Harness.Controller.StepIfDirty();
        for (int i = 0; i < 30; i++)
        {
            rig.Frame();
        }

        Assert.Equal(0, DecodedImageHandle.Live);
        nuint writerCapacity = rig.Renderer.Writer.CapacityBytes;
        (textureRecords, minMapRecords, maxMapRecords, submits) = (0, int.MaxValue, 0, 0);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < Frames; i++)
        {
            rig.Frame();
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
        Assert.Equal(writerCapacity, rig.Renderer.Writer.CapacityBytes);
        Assert.Equal(Frames, submits);
        Assert.Equal(0, textureRecords);
        Assert.Equal(animatedMaterials, minMapRecords);
        Assert.Equal(animatedMaterials, maxMapRecords);
        Assert.Equal(9, rig.Renderer.Info.Memory.Textures);
        Assert.Equal(rig.Renderer.Tracker.TextureBytes, rig.Renderer.Info.Memory.TextureBytes);
    }

    private sealed class AnimatedState(WebGPURenderer renderer, Camera camera, Texture[] animated)
    {
        public WebGPURenderer Renderer { get; } = renderer;

        public Camera Camera { get; } = camera;

        public Scene Scene { get; } = new();

        public Texture[] Animated { get; } = animated;

        public int Tick { get; set; }
    }

    private sealed class LoopState(WebGPURenderer renderer, Camera camera, Texture grid, DataTexture data)
    {
        public WebGPURenderer Renderer { get; } = renderer;

        public Camera Camera { get; } = camera;

        public Scene Scene { get; } = new();

        public Texture Grid { get; } = grid;

        public DataTexture Data { get; } = data;

        public int Tick { get; set; }
    }
}
