using Ravia.Testing;
using Xunit;
using Xunit.Abstractions;

namespace Ravia.Three.Tests.Rendering;

/// <summary>
/// Must-fail #2/#3 (plan F1b B12): every scene of <c>scenes.json</c> rendered by <see cref="WebGPURenderer"/>
/// through <see cref="ThreeView"/> (512², dpi 1, 4× MSAA) matches the three.js r186 <c>WebGPURenderer</c> golden.
/// Reported as <b>skipped</b> off macOS (the goldens come from Chrome WebGPU on Metal); on macOS a missing GPU
/// adapter or three-flavour engine fails the test instead of passing silently.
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

/// <summary>
/// Per-golden thresholds: measured noise + margin, never above the plan ceiling (ΔE 6, 1 %). Measured 2026-12-13
/// (Apple M-series, Chrome 159 WebGPU/Metal vs wgpu 24/Metal, 4× MSAA): max per-pixel ΔE 0.00–0.51 for every scene
/// except <c>primitive_torus</c> (1.28); 0 failing pixels at ΔE 2 for all 25 scenes. Margin: ΔE 2 (a just-noticeable
/// difference) and at most 0.1 % failing pixels — tight enough that the 1-px-shift negative control fails.
/// <c>materials_depth</c> (WebGL golden, F1b-2) has its own failing-pixel ratio (<c>Overrides</c>). The 18 m10b (F2a)
/// lit / fog / tone-mapping scenes, measured 2026-12-13 on the same setup: p99 ΔE 0.00–0.03, max per-pixel ΔE 0.00–6.66
/// (MSAA silhouette pixels only), at most 0.019 % failing at ΔE 2 (<c>materials_standard_grid</c>), so the default holds.
/// </summary>
internal readonly record struct GoldenThreshold(double DeltaE, double FailingRatio)
{
    private static readonly Dictionary<string, GoldenThreshold> Overrides = new(StringComparer.Ordinal)
    {
        // r186 WebGLRenderer golden (plan delta Q3). Interior pixels match exactly (p99 ΔE 0.00); WebGL resolves its
        // 4× MSAA on the unencoded 8-bit output while Ravia resolves linear fp16 before the sRGB output pass, so
        // silhouette pixels differ (measured 2026-12-13: max ΔE 19.6, 0.268 % failing at ΔE 2, 0.183 % at ΔE 6).
        ["materials_depth"] = new(2.0, 0.004),
    };

    /// <summary>The default threshold (every scene today).</summary>
    public static GoldenThreshold Default => new(2.0, 0.001);

    public static GoldenThreshold For(string name)
    {
        GoldenThreshold t = Overrides.GetValueOrDefault(name, Default);
        Assert.True(t.DeltaE <= PerceptualDiff.DeltaECeiling && t.FailingRatio <= PerceptualDiff.FailingRatioCeiling, "threshold above the plan ceiling");
        return t;
    }
}

/// <summary>Renders golden scenes through the headless harness.</summary>
internal static class GoldenRender
{
    /// <summary>
    /// Colour the harness composites the premultiplied viewport onto: the headless readback keeps transparent black
    /// where nothing is drawn, so its RGB equals the golden composited over black.
    /// </summary>
    public static (byte R, byte G, byte B) Background => (0, 0, 0);

    public static bool CanRun(out string reason)
    {
        if (!OperatingSystem.IsMacOS())
        {
            reason = "goldens were rendered by Chrome WebGPU on macOS/Metal";
            return false;
        }

        using var probe = new WebGPURenderer();
        if (!probe.IsAvailable)
        {
            reason = "three-flavour engine / GPU adapter unavailable";
            return false;
        }

        reason = string.Empty;
        return true;
    }

    public static (DiffResult Diff, GoldenThreshold Limit) Diff(string name)
    {
        GoldenScene scene = GoldenScenes.Get(name);
        RgbaImage golden = RgbaImage.LoadPng(Path.Combine(GoldenScenes.Directory, name + ".png"));
        byte[] actual = Render(scene, null);
        GoldenThreshold limit = GoldenThreshold.For(name);
        return (PerceptualDiff.Compare(golden, actual, Background, limit.DeltaE), limit);
    }

    /// <summary>Renders <paramref name="desc"/> (optionally edited) and returns the readback.</summary>
    public static byte[] Render(GoldenScene desc, Action<Scene>? edit)
    {
        (Scene scene, Camera camera) = GoldenScenes.Build(desc);
        edit?.Invoke(scene);
        using var renderer = new WebGPURenderer(new WebGPURendererParameters { Antialias = true });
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
        return (byte[])harness.Pixels.Clone();
    }
}
