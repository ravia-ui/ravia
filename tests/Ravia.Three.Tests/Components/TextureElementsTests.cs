using Ravia.Three.Tests.Rendering;
using Ravia.Three.Tests.Textures;
using Xunit;
using E = global::Ravia.Three.Components;

namespace Ravia.Three.Tests.Components;

/// <summary>
/// Must-fail #1 elements half and #5 invalidation half (plan m10b F2b D7): every map parameter on every material
/// element reaches its material by reference, elements never dispose a passed texture, <see cref="E.ThreeHooks"/>
/// shares one texture per source and the texture-ready event redraws a Demand canvas exactly once (fixture
/// <see cref="TexturedScene"/>).
/// </summary>
public sealed class TextureElementsTests : IDisposable
{
    private static readonly Dictionary<string, string[]> MapParameters = new(StringComparer.Ordinal)
    {
        ["basic"] = ["Map", "AlphaMap", "AoMap", "LightMap", "SpecularMap"],
        ["normal"] = ["BumpMap", "NormalMap", "DisplacementMap"],
        ["depth"] = ["Map", "AlphaMap", "DisplacementMap"],
        ["lambert"] = ["Map", "AlphaMap", "AoMap", "LightMap", "EmissiveMap", "BumpMap", "NormalMap", "DisplacementMap", "SpecularMap"],
        ["phong"] = ["Map", "AlphaMap", "AoMap", "LightMap", "EmissiveMap", "BumpMap", "NormalMap", "DisplacementMap", "SpecularMap"],
        ["toon"] = ["Map", "AlphaMap", "AoMap", "LightMap", "EmissiveMap", "BumpMap", "NormalMap", "DisplacementMap", "GradientMap"],
        ["matcap"] = ["Map", "AlphaMap", "Matcap", "BumpMap", "NormalMap", "DisplacementMap"],
        ["standard"] = ["Map", "AlphaMap", "AoMap", "LightMap", "EmissiveMap", "BumpMap", "NormalMap", "DisplacementMap", "RoughnessMap", "MetalnessMap"],
        ["physical"] = ["Map", "AlphaMap", "AoMap", "LightMap", "EmissiveMap", "BumpMap", "NormalMap", "DisplacementMap", "RoughnessMap", "MetalnessMap", "ClearcoatMap", "ClearcoatRoughnessMap", "ClearcoatNormalMap", "SheenColorMap", "SheenRoughnessMap", "SpecularIntensityMap", "SpecularColorMap"],
    };

    public TextureElementsTests() => E.ThreeHooks.ClearAll();

    public void Dispose()
    {
        E.ThreeHooks.ClearAll();
        E.ThreeHooks.Loader = new TextureLoader();
    }

    private static CanvasTestRig<TexturedScene> Mount(Action<TexturedScene>? setup = null)
    {
        var page = new TexturedScene();
        setup?.Invoke(page);
        var rig = new CanvasTestRig<TexturedScene>(page);
        _ = rig.RunUntilIdle();
        return rig;
    }

    private static Mesh Find(TexturedScene page, string name)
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
    public void EveryMapParameter_ReachesTheMaterial()
    {
        using CanvasTestRig<TexturedScene> rig = Mount();
        Texture tex = rig.Page.Tex!;
        foreach ((string name, string[] maps) in MapParameters)
        {
            Material material = Find(rig.Page, name).Material;
            foreach (string map in maps)
            {
                object? value = material.GetType().GetProperty(map)!.GetValue(material);
                Assert.True(ReferenceEquals(tex, value), $"{name}.{map}");
            }
        }

        var standard = (MeshStandardMaterial)Find(rig.Page, "standard").Material;
        Assert.Equal((0.5f, 2f, 3f, 4f, -0.5f), (standard.AoMapIntensity, standard.LightMapIntensity, standard.BumpScale, standard.DisplacementScale, standard.DisplacementBias));
        Assert.Equal(new Vector2(0.25f, 0.75f), standard.NormalScale);
        Assert.Equal(NormalMapType.TangentSpace, standard.NormalMapType);
        var physical = (MeshPhysicalMaterial)Find(rig.Page, "physical").Material;
        Assert.Equal(new Vector2(0.6f, 0.4f), physical.ClearcoatNormalScale);
        Assert.Equal(new Vector2(0.25f, 0.75f), physical.NormalScale);
        var matcap = (MeshMatcapMaterial)Find(rig.Page, "matcap").Material;
        Assert.Equal((3f, 4f), (matcap.BumpScale, matcap.DisplacementScale));
        var toon = (MeshToonMaterial)Find(rig.Page, "toon").Material;
        Assert.Equal(0.5f, toon.AoMapIntensity);
        var basic = (MeshBasicMaterial)Find(rig.Page, "basic").Material;
        Assert.Equal((0.5f, 2f), (basic.AoMapIntensity, basic.LightMapIntensity));
    }

    [Fact]
    public void ChangingOrClearingTheTexture_UpdatesEveryMaterial_AndUnmountNeverDisposesIt()
    {
        CanvasTestRig<TexturedScene> rig = Mount();
        Texture first = rig.Page.Tex!;
        var replacement = new DataTexture([0, 0, 0, 255], 1, 1);
        rig.Page.Set(p => p.Tex = replacement);
        _ = rig.RunUntilIdle();
        var phong = (MeshPhongMaterial)Find(rig.Page, "phong").Material;
        Assert.Same(replacement, phong.Map);
        Assert.Same(replacement, phong.SpecularMap);
        rig.Page.Set(p => p.Tex = null);
        _ = rig.RunUntilIdle();
        Assert.Null(phong.Map);
        Assert.Null(phong.NormalMap);
        Assert.Equal(3f, phong.BumpScale);

        rig.Harness.Scene.UnmountScene();
        Assert.True(phong.IsDisposed);
        Assert.False(first.IsDisposed);
        Assert.False(replacement.IsDisposed);
        rig.Dispose();
    }

    [Fact]
    public void UseTexture_SharesOneTexturePerSource_ConfiguresOnce_AndClearDisposes()
    {
        TexturedScene.Configured = 0;
        using CanvasTestRig<TexturedScene> rig = Mount();
        Texture a = ((MeshBasicMaterial)Find(rig.Page, "hooked-a").Material).Map!;
        Texture b = ((MeshStandardMaterial)Find(rig.Page, "hooked-b").Material).Map!;
        Assert.Same(a, b);
        Assert.Equal(1, TexturedScene.Configured);
        Assert.Equal(ColorSpace.SRGB, a.ColorSpace);

        // Re-renders and another component get the same texture.
        rig.Page.Set(p => p.Tex = new DataTexture([1, 2, 3, 4], 1, 1));
        _ = rig.RunUntilIdle();
        using CanvasTestRig<TexturedScene> other = Mount();
        Assert.Same(a, ((MeshBasicMaterial)Find(other.Page, "hooked-a").Material).Map);
        Assert.Equal(1, TexturedScene.Configured);
        Assert.Equal(1, E.ThreeHooks.CachedCount);

        Assert.True(E.ThreeHooks.ClearTexture(rig.Page.Source));
        Assert.True(a.IsDisposed);
        Assert.False(E.ThreeHooks.ClearTexture(rig.Page.Source));
        Assert.Equal(0, E.ThreeHooks.CachedCount);
    }

    [Fact]
    public void UseTexture_KeysMemorySourcesByBufferIdentity()
    {
        byte[] png = File.ReadAllBytes(Path.Combine(GoldenScenes.Directory, "textures", "uv_grid.png"));
        byte[] copy = (byte[])png.Clone();
        Texture first = E.ThreeHooks.UseTexture(ImageSource.FromBytes("same-key", png));
        Texture again = E.ThreeHooks.UseTexture(ImageSource.FromBytes("same-key", png));
        Texture other = E.ThreeHooks.UseTexture(ImageSource.FromBytes("same-key", copy));
        Texture slice = E.ThreeHooks.UseTexture(ImageSource.FromBytes("same-key", png.AsMemory(0, png.Length - 1)));
        Assert.Same(first, again);
        Assert.NotSame(first, other);
        Assert.NotSame(first, slice);
        Texture embedded = E.ThreeHooks.UseTexture(ImageSource.FromEmbedded(typeof(TextureElementsTests).Assembly, "textures/uv_grid.png"));
        Assert.Same(embedded, E.ThreeHooks.UseTexture(ImageSource.FromEmbedded(typeof(TextureElementsTests).Assembly, "textures/uv_grid.png")));
        Texture svg = E.ThreeHooks.UseTexture(ImageSource.FromSvgMarkup("k", "<svg xmlns='http://www.w3.org/2000/svg' width='2' height='2'/>"));
        Assert.NotSame(svg, E.ThreeHooks.UseTexture(ImageSource.FromSvgMarkup("k", "<svg xmlns='http://www.w3.org/2000/svg' width='4' height='4'/>")));
        DecodeWait.Settled(first, other, slice, embedded, svg);
    }

    [Fact]
    public void TextureReady_RedrawsADemandCanvasExactlyOnce()
    {
        TextureLoaderTests.ResetDecodes();
        using var gate = new GatedFetcher(Path.Combine(GoldenScenes.Directory, "textures", "uv_grid.png"));
        E.ThreeHooks.Loader = new TextureLoader(gate);
        using CanvasTestRig<TexturedScene> rig = Mount();
        E.ThreeState state = rig.Page.Canvas!.State!;
        Assert.True(rig.IsIdle);
        long frames = state.FrameCount;
        Texture hooked = ((MeshBasicMaterial)Find(rig.Page, "hooked-a").Material).Map!;
        Assert.Equal(TextureLoadState.Loading, hooked.Source.LoadState);
        int ready = 0;
        state.Renderer.TextureReady += _ => ready++;

        gate.Open();
        DecodeWait.Settled(hooked);
        Assert.Equal(1, ready);
        _ = rig.RunUntilIdle();
        Assert.Equal(frames + 1, state.FrameCount);
        Assert.True(rig.IsIdle);
        Assert.Equal(1, ready);
    }

    [Fact]
    public void LifecycleAndPressure_ReachTheCanvasRenderer()
    {
        using CanvasTestRig<TexturedScene> rig = Mount(p => p.ShowHooked = false);
        WebGPURenderer renderer = rig.Page.Canvas!.State!.Renderer;
        Assert.True(renderer.Info.Memory.Textures > 0);
        rig.Harness.Scene.Host.NotifyMemoryPressure(MemoryPressureLevel.Critical);
        Assert.Equal(0, renderer.Info.Memory.Textures);
        rig.Page.Canvas.State.Invalidate();
        _ = rig.RunUntilIdle();
        Assert.True(renderer.Info.Memory.Textures > 0);
        rig.Harness.Scene.Host.NotifyLifecycleChanged(AppLifecycleState.Background);
        Assert.Equal(0, renderer.Info.Memory.Textures);
        rig.Harness.Scene.Host.NotifyLifecycleChanged(AppLifecycleState.Active);
        rig.Harness.Scene.Host.NotifyMemoryPressure(MemoryPressureLevel.Warning);
    }
}
