using Ravia.Three.Interop;
using Ravia.Three.Tests.Textures;
using Xunit;

namespace Ravia.Three.Tests.Rendering;

/// <summary>
/// Must-fail #5 (plan m10b F2b, headless pixels): the C# texture / maps record flow reaches the GPU — UV transforms
/// without <c>NeedsUpdate</c>, state-only records, re-decode / re-stage on pixel changes, mask changes, pending →
/// ready, the texture-ready event, absent <c>uv1</c>, D12 drops and Depth/Normal maps.
/// </summary>
public sealed unsafe class TextureRecordFlowTests
{
    private static readonly string Dir = Path.Combine(GoldenScenes.Directory, "textures");

    [Fact]
    public void OffsetChange_WithoutNeedsUpdate_ChangesTheNextFrame()
    {
        using var rig = new ThreeTestRig(32, 32);
        var texture = Halves();
        (Scene scene, Camera camera, _) = Plane(new MeshBasicMaterial { Map = texture });
        rig.RenderWarm(scene, camera);
        byte[] before = rig.Harness.Pixel(8, 16);
        Assert.True(before[0] > 200 && before[2] < 50, Rgb(before));

        var probe = new RecordProbe(rig.Renderer);
        texture.Offset.Set(0.5f, 0);
        rig.Frame();
        byte[] after = rig.Harness.Pixel(8, 16);
        Assert.True(after[2] > 200 && after[0] < 50, Rgb(after));
        Assert.Equal(0, probe.Textures);
        Assert.Equal(1, probe.Maps);

        // Unchanged frames send neither.
        rig.Frame();
        Assert.Equal(0, probe.Textures);
        Assert.Equal(0, probe.Maps);
    }

    [Fact]
    public void SamplerChange_WithNeedsUpdate_SendsAStateOnlyRecord()
    {
        TextureLoaderTests.ResetDecodes();
        Texture texture = TextureLoaderTests.LoadSettled(ImageSource.FromFile(Path.Combine(Dir, "uv_grid.png")));
        using var rig = new ThreeTestRig(32, 32);
        (Scene scene, Camera camera, _) = Plane(new MeshBasicMaterial { Map = texture });
        rig.RenderWarm(scene, camera);
        Assert.Equal(1, rig.Renderer.Info.Memory.Textures);
        Assert.Null(texture.Source.DecodedImage);

        var probe = new RecordProbe(rig.Renderer);
        texture.WrapS = ThreeConstants.RepeatWrapping;
        texture.MinFilter = ThreeConstants.NearestFilter;
        texture.NeedsUpdate = true;
        rig.Frame();
        Assert.Equal(1, probe.Textures);
        Assert.Equal(0UL, probe.Last.Data);
        Assert.Equal(0UL, probe.Last.ByteLen);
        Assert.Equal((uint)ThreeConstants.RepeatWrapping, probe.Last.WrapS);
        Assert.Equal((uint)ThreeConstants.NearestFilter, probe.Last.MinFilter);
        Assert.Equal(0, rig.Renderer.Info.Render.Errors);
        Assert.True(DecodeScheduler.IsIdle);
    }

    [Fact]
    public void ColorSpaceChange_ReDecodesALoaderTexture_KeepingTheOldCopyMeanwhile()
    {
        TextureLoaderTests.ResetDecodes();
        Texture texture = TextureLoaderTests.LoadSettled(ImageSource.FromFile(Path.Combine(Dir, "uv_grid.png")));
        using var rig = new ThreeTestRig(32, 32);
        (Scene scene, Camera camera, _) = Plane(new MeshBasicMaterial { Map = texture });
        rig.RenderWarm(scene, camera);
        int generation = texture.Source.DecodeGeneration;
        byte[] linear = rig.Centre;

        texture.ColorSpace = ColorSpace.SRGB;
        texture.NeedsUpdate = true;
        rig.Frame();
        Assert.Equal(TextureLoadState.Reloading, texture.Source.LoadState);
        Assert.Equal(1, rig.Renderer.Info.Memory.Textures);
        Assert.Equal(linear, rig.Centre);

        DecodeWait.Settled(texture);
        rig.Frame();
        // Same origin, same size: the re-decoded pixels are the same bytes, so the generation stays (other renderers keep
        // their copies); the colour-space change in the texture's pixel format is what re-uploads it.
        Assert.Equal(generation, texture.Source.DecodeGeneration);
        Assert.NotEqual(linear, rig.Centre);
        Assert.Equal(0, DecodedImageHandle.Live);
    }

    [Fact]
    public void FlipYChange_ReStagesADataTexture()
    {
        using var rig = new ThreeTestRig(32, 32);
        var texture = new DataTexture([255, 0, 0, 255, 0, 0, 255, 255], 1, 2) { NeedsUpdate = true };
        (Scene scene, Camera camera, _) = Plane(new MeshBasicMaterial { Map = texture });
        rig.RenderWarm(scene, camera);
        byte[] top = rig.Harness.Pixel(16, 4);
        var probe = new RecordProbe(rig.Renderer);
        texture.FlipY = true;
        texture.NeedsUpdate = true;
        rig.Frame();
        Assert.Equal(1, probe.Textures);
        Assert.NotEqual(0UL, probe.Last.Data);
        Assert.Equal(ThreeAbi.TexfFlipY, probe.Last.Flags & ThreeAbi.TexfFlipY);
        Assert.NotEqual(top, rig.Harness.Pixel(16, 4));
        Assert.Equal(0, rig.Renderer.Writer.PinCount);
    }

    [Fact]
    public void MapNullTexNull_ChangesTheMaskAndBack()
    {
        using var rig = new ThreeTestRig(32, 32);
        var material = new MeshBasicMaterial();
        (Scene scene, Camera camera, _) = Plane(material);
        rig.RenderWarm(scene, camera);
        byte[] white = rig.Centre;
        var probe = new RecordProbe(rig.Renderer);
        rig.Frame();
        Assert.Equal(0, probe.Maps);

        material.Map = Halves();
        rig.Frame();
        Assert.Equal(1, probe.Maps);
        Assert.Equal(1u << ThreeAbi.MapMap, probe.LastMaps.Mask);
        Assert.NotEqual(white, rig.Harness.Pixel(8, 16));

        material.Map = null;
        rig.Frame();
        Assert.Equal(1, probe.Maps);
        Assert.Equal(0u, probe.LastMaps.Mask);
        Assert.Equal(white, rig.Centre);
    }

    [Fact]
    public void PendingTexture_RendersTheDefault_ThenTheImage_WithOneReadyEvent()
    {
        TextureLoaderTests.ResetDecodes();
        using var gate = new GatedFetcher(Path.Combine(Dir, "uv_grid.png"));
        using var rig = new ThreeTestRig(32, 32);
        Texture texture = new TextureLoader(gate).Load(ImageSource.FromUri("https://example.invalid/grid.png"));
        (Scene scene, Camera camera, _) = Plane(new MeshBasicMaterial { Map = texture });
        int ready = 0;
        rig.Renderer.TextureReady += _ => ready++;
        rig.RenderWarm(scene, camera);
        rig.Frame();
        rig.Frame();
        Assert.Equal(TextureLoadState.Loading, texture.Source.LoadState);
        byte[] pending = rig.Centre;
        Assert.Equal((255, 255, 255), (pending[0], pending[1], pending[2]));
        Assert.Equal(0, ready);

        gate.Open();
        DecodeWait.Settled(texture);
        Assert.Equal(1, ready);
        rig.Frame();
        Assert.NotEqual(pending, rig.Centre);
        Assert.Equal(1, ready);
    }

    [Fact]
    public void ReadyEvent_WithoutSubscriber_InvalidatesAPlainView()
    {
        TextureLoaderTests.ResetDecodes();
        using var gate = new GatedFetcher(Path.Combine(Dir, "uv_grid.png"));
        using var rig = new ThreeTestRig(32, 32);
        Texture texture = new TextureLoader(gate).Load(ImageSource.FromUri("https://example.invalid/grid.png"));
        (Scene scene, Camera camera, _) = Plane(new MeshBasicMaterial { Map = texture });
        rig.Renderer.Render(scene, camera);
        _ = rig.Harness.Controller.StepIfDirty();
        rig.Frame();
        byte[] pending = rig.Centre;
        Assert.False(rig.Harness.Controller.IsDirty);
        gate.Open();
        DecodeWait.Settled(texture);

        // The ready event invalidates the view: the next host step re-renders the last scene with the image.
        Assert.True(rig.Harness.Controller.IsDirty);
        _ = rig.Harness.Controller.StepIfDirty();
        Assert.NotEqual(pending, rig.Centre);
    }

    [Fact]
    public void AbsentUv1_ReadsTheFirstTexel()
    {
        using var rig = new ThreeTestRig(32, 32);
        var texture = new DataTexture([0, 255, 0, 255, 255, 0, 0, 255, 255, 0, 0, 255, 255, 0, 0, 255], 2, 2) { NeedsUpdate = true, Channel = 1 };
        (Scene scene, Camera camera, PlaneGeometry geometry) = Plane(new MeshBasicMaterial { Map = texture });
        Assert.Null(geometry.GetAttribute("uv1"));
        rig.RenderWarm(scene, camera);
        foreach ((int x, int y) in new[] { (4, 4), (16, 16), (28, 28) })
        {
            byte[] p = rig.Harness.Pixel(x, y);
            Assert.True(p[1] > 200 && p[0] < 50, Rgb(p));
        }
    }

    [Fact]
    public void Uv1_IsStagedAndUsedByChannelOneMaps()
    {
        using var rig = new ThreeTestRig(32, 32);
        var texture = Halves();
        texture.Channel = 1;
        (Scene scene, Camera camera, PlaneGeometry geometry) = Plane(new MeshBasicMaterial { Map = texture });
        BufferAttribute uv = geometry.GetAttribute("uv")!;
        float[] mirrored = new float[uv.Count * 2];
        for (int i = 0; i < uv.Count; i++)
        {
            mirrored[(i * 2) + 0] = 1 - uv.GetX(i);
            mirrored[(i * 2) + 1] = uv.GetY(i);
        }

        geometry.SetAttribute("uv1", new Float32BufferAttribute(mirrored, 2));
        rig.RenderWarm(scene, camera);
        byte[] left = rig.Harness.Pixel(8, 16);
        Assert.True(left[2] > 200 && left[0] < 50, Rgb(left));
    }

    [Fact]
    public void PhysicalWithEveryMap_DropsByD12Order_AndCountsErrors()
    {
        using var rig = new ThreeTestRig(32, 32);
        var t = new DataTexture([128, 128, 255, 255], 1, 1) { NeedsUpdate = true };
        var physical = new MeshPhysicalMaterial
        {
            Map = t,
            AlphaMap = t,
            AoMap = t,
            LightMap = t,
            EmissiveMap = t,
            NormalMap = t,
            BumpMap = t,
            DisplacementMap = t,
            RoughnessMap = t,
            MetalnessMap = t,
            ClearcoatMap = t,
            ClearcoatRoughnessMap = t,
            ClearcoatNormalMap = t,
            SheenColorMap = t,
            SheenRoughnessMap = t,
            SpecularIntensityMap = t,
            SpecularColorMap = t,
        };
        (Scene scene, Camera camera, _) = Plane(physical);
        scene.Add(new AmbientLight());
        var probe = new RecordProbe(rig.Renderer);
        rig.RenderWarm(scene, camera);
        uint mask = probe.SentMasks[^1];
        Assert.Equal(0u, mask & (1u << ThreeAbi.MapBump));
        Assert.Equal(16, System.Numerics.BitOperations.PopCount(mask));

        // 15 fragment maps against an 11-map budget: the four lowest-priority maps are dropped and counted.
        rig.Frame();
        Assert.Equal(4, rig.Renderer.Info.Render.Errors);
        Assert.True(rig.Renderer.Info.Render.DrawCalls > 0);
    }

    [Fact]
    public void DepthAndNormalMaps_UploadSharedTextureAndRotateNormals()
    {
        using var rig = new ThreeTestRig(32, 32);
        var t = new DataTexture([255, 0, 0, 255], 1, 1) { NeedsUpdate = true };
        var normal = new MeshNormalMaterial { NormalMap = t, BumpMap = t, DisplacementMap = t };
        var depth = new MeshDepthMaterial { Map = t, AlphaMap = t };
        (Scene scene, Camera camera, _) = Plane(normal);
        var second = new Mesh(new PlaneGeometry(0.2f, 0.2f), depth);
        second.Position.Set(0.9f, 0.9f, 0);
        scene.Add(second);
        var probe = new RecordProbe(rig.Renderer);
        rig.RenderWarm(scene, camera);
        rig.Frame();
        Assert.Equal(0, rig.Renderer.Info.Render.Errors);
        Assert.Equal(0, probe.Maps);
        Assert.Equal(1, rig.Renderer.Info.Memory.Textures);
        byte[] centre = rig.Centre;
        Assert.True(centre[0] > 180 && centre[2] < 100, Rgb(centre));
        normal.NormalMap = null;
        rig.Frame();
        Assert.True(rig.Centre[2] > 200, Rgb(rig.Centre));
    }

    [Fact]
    public void ObjectSpaceNormalMap_UsesObjectFrame()
    {
        using var rig = new ThreeTestRig(16, 16);
        var t = new DataTexture([255, 128, 128, 255], 1, 1) { NeedsUpdate = true };
        var material = new MeshNormalMaterial { NormalMap = t, NormalMapType = NormalMapType.ObjectSpace };
        (Scene scene, Camera camera, _) = Plane(material);
        var mesh = Assert.IsType<Mesh>(scene.Children[0]);
        mesh.Rotation.Z = MathF.PI / 2;
        rig.RenderWarm(scene, camera);
        Assert.Equal(0, rig.Renderer.Info.Render.Errors);
        byte[] centre = rig.Centre;
        Assert.True(centre[1] > 240 && centre[0] is > 120 and < 136, Rgb(centre));
        mesh.Rotation.Z = 0;
        rig.Frame();
        Assert.True(rig.Centre[0] > 240, Rgb(rig.Centre));
    }

    [Fact]
    public void BasicAndLambertOnlyUseSpecularStrengthWithAnEnvironment()
    {
        var tracker = new ResourceTracker();
        using var writer = new DrawListWriter();
        try
        {
            var map = new DataTexture([64, 0, 0, 255], 1, 1);
            var basic = new MeshBasicMaterial { SpecularMap = map };
            var lambert = new MeshLambertMaterial { SpecularMap = map };
            tracker.BeginFrame(writer);
            MaterialMapsBuilder.Prepare(basic, tracker.GetMaterialSlot(basic), tracker, writer);
            MaterialMapsBuilder.Prepare(lambert, tracker.GetMaterialSlot(lambert), tracker, writer);
            Assert.Equal(0, writer.MaterialMapCount);
            tracker.Commit(default);

            basic.EnvMap = lambert.EnvMap = new CubeTexture();
            tracker.BeginFrame(writer);
            MaterialMapsBuilder.Prepare(basic, tracker.GetMaterialSlot(basic), tracker, writer);
            MaterialMapsBuilder.Prepare(lambert, tracker.GetMaterialSlot(lambert), tracker, writer);
            Assert.Equal(2, writer.MaterialMapCount);
            Assert.Equal(1, writer.TextureCount);
            Assert.Equal(1u << ThreeAbi.MapSpecular, writer.MaterialMaps[0].Mask);
            Assert.Equal(1u << ThreeAbi.MapSpecular, writer.MaterialMaps[1].Mask);
            tracker.Commit(default);
        }
        finally
        {
            tracker.Dispose();
        }
    }

    [Fact]
    public void UnsupportedDataTexture_CountsOneErrorPerChange_AndSamplesTheDefault()
    {
        using var rig = new ThreeTestRig(16, 16);
        var t = new DataTexture([255, 0, 0, 255], 1, 1) { NeedsUpdate = true };
        (Scene scene, Camera camera, _) = Plane(new MeshBasicMaterial { Map = t });
        rig.RenderWarm(scene, camera);
        Assert.Equal(1, rig.Renderer.Info.Memory.Textures);
        rig.Renderer.Info.AutoReset = false;
        long errors = rig.Renderer.Info.Render.Errors;

        t.Type = ThreeConstants.FloatType; // byte[] data with a float type: unsupported combination
        t.NeedsUpdate = true;
        rig.Frame();
        rig.Frame();
        Assert.Equal(errors + 1, rig.Renderer.Info.Render.Errors);

        t.Type = ThreeConstants.UnsignedByteType;
        t.ColorSpace = ColorSpace.SRGB;
        t.Format = ThreeConstants.RedFormat; // sRGB on a non-RGBA8 format
        t.NeedsUpdate = true;
        rig.Frame();
        Assert.Equal(errors + 2, rig.Renderer.Info.Render.Errors);
    }

    [Fact]
    public void ReleasedTexture_DropsItsNativeCopy_AndRecyclesTheSlot()
    {
        using var rig = new ThreeTestRig(16, 16);
        var t = new DataTexture([255, 0, 0, 255], 1, 1) { NeedsUpdate = true };
        var material = new MeshBasicMaterial { Map = t };
        (Scene scene, Camera camera, _) = Plane(material);
        rig.RenderWarm(scene, camera);
        Assert.Equal(1, rig.Renderer.Info.Memory.Textures);
        Assert.Equal(1, rig.Renderer.Tracker.LiveTextureSlots);
        material.Map = null;
        t.Dispose();
        rig.Frame();
        Assert.Equal(0, rig.Renderer.Info.Memory.Textures);
        Assert.Equal(0, rig.Renderer.Info.Memory.TextureBytes);
        Assert.Equal(0, rig.Renderer.Tracker.LiveTextureSlots);
        Assert.Equal(0L, rig.Renderer.Tracker.TextureBytes);

        var next = new DataTexture([0, 0, 255, 255], 1, 1) { NeedsUpdate = true };
        material.Map = next;
        rig.Frame();
        Assert.Equal(1, rig.Renderer.Info.Memory.Textures);
    }

    internal static DataTexture Halves() =>
        new([255, 0, 0, 255, 0, 0, 255, 255], 2, 1) { NeedsUpdate = true, WrapS = ThreeConstants.RepeatWrapping };

    internal static (Scene Scene, Camera Camera, PlaneGeometry Geometry) Plane(Material material)
    {
        var scene = new Scene();
        var geometry = new PlaneGeometry(2, 2);
        scene.Add(new Mesh(geometry, material));
        var camera = new OrthographicCamera(-1, 1, 1, -1, 0.1f, 10);
        camera.Position.Set(0, 0, 2);
        camera.UpdateProjectionMatrix();
        return (scene, camera, geometry);
    }

    private static string Rgb(byte[] p) => $"{p[0]},{p[1]},{p[2]}";

    /// <summary>Counts the texture / maps records of every submit (reset each frame).</summary>
    private sealed class RecordProbe
    {
        public RecordProbe(WebGPURenderer renderer)
        {
            renderer.TestBeforeSubmit = writer =>
            {
                Textures = writer.TextureCount;
                Maps = writer.MaterialMapCount;
                if (Textures > 0)
                {
                    Last = writer.Textures[Textures - 1];
                }

                if (Maps > 0)
                {
                    LastMaps = writer.MaterialMaps[Maps - 1];
                    SentMasks.Add(LastMaps.Mask);
                }
            };
        }

        public int Textures { get; private set; }

        public int Maps { get; private set; }

        public RaviaThreeTexture Last { get; private set; }

        public RaviaThreeMaterialMaps LastMaps { get; private set; }

        public List<uint> SentMasks { get; } = [];
    }
}

/// <summary>A URI fetcher that blocks until <see cref="Open"/> (keeps a texture pending deterministically).</summary>
internal sealed class GatedFetcher(string path) : IImageFetcher, IDisposable
{
    private readonly ManualResetEventSlim _gate = new();

    public void Open() => _gate.Set();

    public async ValueTask<UnmanagedByteBuffer?> FetchAsync(ImageSource source, int maxBytes, CancellationToken ct)
    {
        await Task.Run(() => _gate.Wait(ct), ct).ConfigureAwait(false);
        byte[] bytes = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
        var buffer = new UnmanagedByteBuffer(bytes.Length);
        _ = buffer.TryAppend(bytes, maxBytes);
        return buffer;
    }

    public void Dispose()
    {
        _gate.Set();
        _gate.Dispose();
    }
}
