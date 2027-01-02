using Ravia.Testing;
using Xunit;
using Xunit.Abstractions;

namespace Ravia.Three.Tests.Rendering;

/// <summary>
/// Must-fail #2/#3 (plan F1b B12): every scene of <c>scenes.json</c> rendered by <see cref="WebGPURenderer"/>
/// through <see cref="ThreeView"/> (512², dpi 1, 4× MSAA) matches the three.js r186 <c>WebGPURenderer</c> golden.
/// Reported as <b>skipped</b> off macOS (the goldens come from Chrome WebGPU on Metal); on macOS a missing GPU
/// adapter or unified native engine fails the test instead of passing silently.
/// </summary>
public sealed class GoldenSceneTests(ITestOutputHelper output)
{
    public static TheoryData<string> Scenes => GoldenScenes.Names();

    [MacOsGoldenTheory]
    [MemberData(nameof(Scenes))]
    public void Scene_MatchesR186Golden(string name)
    {
        Assert.True(GoldenRender.CanRun(out string reason), reason);

        (DiffResult diff, GoldenThreshold limit) = GoldenRender.Diff(name);
        output.WriteLine($"{name}: {diff} (threshold ΔE {limit.DeltaE}, failing ≤ {limit.FailingRatio * 100:F2} %)");
        Assert.True(diff.FailingRatio <= limit.FailingRatio, $"{name}: {diff}");
    }

    [MacOsGoldenFact]
    public void NegativeControl_WrongColourAndShift_Fail()
    {
        Assert.True(GoldenRender.CanRun(out string reason), reason);

        GoldenScene scene = GoldenScenes.Get("creating_a_scene");
        RgbaImage golden = RgbaImage.LoadPng(Path.Combine(GoldenScenes.Directory, scene.Name + ".png"));
        GoldenThreshold limit = GoldenThreshold.For(scene.Name);

        // Deliberately wrong colour: a red cube instead of green.
        byte[] wrong = GoldenRender.Render(scene, s => ((MeshBasicMaterial)((Mesh)s.Children[0]).Material).Color = new Color(0xff0000));
        DiffResult colour = PerceptualDiff.Compare(golden, wrong, GoldenRender.Background, limit.DeltaE);
        output.WriteLine($"wrong colour: {colour}");
        Assert.True(colour.FailingRatio > limit.FailingRatio);

        // The right image shifted by one pixel.
        byte[] right = GoldenRender.Render(scene, null);
        byte[] shifted = new byte[right.Length];
        Array.Copy(right, 0, shifted, 4, right.Length - 4);
        DiffResult shift = PerceptualDiff.Compare(golden, shifted, GoldenRender.Background, limit.DeltaE);
        output.WriteLine($"1-px shift: {shift}");
        Assert.True(shift.FailingRatio > limit.FailingRatio);
    }
}

internal static partial class GoldenRender
{
    public static (DiffResult Diff, GoldenThreshold Limit) Diff(string name)
    {
        GoldenScene scene = GoldenScenes.Get(name);
        RgbaImage golden = RgbaImage.LoadPng(Path.Combine(GoldenScenes.Directory, name + ".png"));
        byte[] actual = Render(scene, null);
        GoldenThreshold limit = GoldenThreshold.For(name);
        return (PerceptualDiff.Compare(golden, actual, Background, limit.DeltaE), limit);
    }

    /// <summary>Renders <paramref name="desc"/> (optionally edited) and returns the readback.</summary>
    public static byte[] Render(GoldenScene desc, Action<Scene>? edit, Func<string, Texture>? loadImage = null,
        Action<DrawListWriter>? beforeSubmit = null)
    {
        using var renderer = new WebGPURenderer(new WebGPURendererParameters { Antialias = true });
        using var sources = desc.EnvironmentSetup is { } settings ? new GoldenSources(renderer, settings) : null;
        (Scene scene, Camera camera) = GoldenScenes.Build(desc, loadImage, sources);
        edit?.Invoke(scene);
        if (sources is not null)
        {
            sources.WaitForDecodes();
        }
        else if (loadImage is not null)
        {
            // Plan F2b row 4: the images go through TextureLoader + the D9 decode path; render once they are decoded.
            Textures.DecodeWait.Settled(Textures.DecodeWait.TexturesOf(scene));
        }

        renderer.TestBeforeSubmit = beforeSubmit;
        if (desc.ShadowMap is { } shadows)
        {
            renderer.ShadowMap.Enabled = shadows.Enabled;
            renderer.ShadowMap.Type = (ShadowMapType)shadows.Type;
        }

        if (desc.Clear is { } clear)
        {
            renderer.SetClearColor(new Color(clear.Color), clear.Alpha);
        }

        renderer.ToneMapping = (ToneMapping)(desc.ToneMapping ?? 0);
        renderer.ToneMappingExposure = desc.Exposure ?? 1;

        var view = new ThreeView { Renderer = renderer, Camera = camera };
        using var harness = new HeadlessHarness((RaviaComponent)view, desc.Size[0], desc.Size[1]);
        renderer.SetAnimationLoop(_ => renderer.Render(scene, camera));
        _ = harness.Controller.StepIfDirty();
        view.Invalidate();
        _ = harness.Controller.StepIfDirty();
        if (desc.ShadowMap is not null)
        {
            Assert.Equal(0, renderer.Info.Render.Errors);
            Assert.Equal(Textures.DecodeWait.TexturesOf(scene).Length, (int)renderer.Info.Memory.Textures);
        }

        if (sources is not null)
        {
            Assert.Equal(0, renderer.Info.Render.Errors);
            Assert.False(renderer.Info.Memory.TexturesOverBudget);
            sources.AssertPrepared();
        }

        return (byte[])harness.Pixels.Clone();
    }
}
