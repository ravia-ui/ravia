using Xunit;

namespace Ravia.Three.Tests.Rendering;

/// <summary>
/// Per-golden thresholds: measured noise + margin, never above the plan ceiling (ΔE 6, 1 %). Measured 2026-12-13
/// (Apple M-series, Chrome 159 WebGPU/Metal vs wgpu 24/Metal, 4× MSAA): max per-pixel ΔE 0.00–0.51 for every scene
/// except <c>primitive_torus</c> (1.28); 0 failing pixels at ΔE 2 for all 25 scenes. Margin: ΔE 2 (a just-noticeable
/// difference) and at most 0.1 % failing pixels — tight enough that the 1-px-shift negative control fails.
/// <c>materials_depth</c> (WebGL golden, F1b-2) has its own failing-pixel ratio (<c>Overrides</c>). The 18 m10b (F2a)
/// lit / fog / tone-mapping scenes, measured 2026-12-13 on the same setup: p99 ΔE 0.00–0.03, max per-pixel ΔE 0.00–6.66
/// (MSAA silhouette pixels only), at most 0.019 % failing at ΔE 2 (<c>materials_standard_grid</c>), so the default holds.
/// The 12 m10b (F2b, plan row 4) textured scenes (<c>GoldenScenes.TexturedNames</c>, compared by the texture
/// golden test) were rendered twice by r186 on 2026-12-14 (Chrome 159 WebGPU/Metal, <c>render-goldens.mjs --out</c>):
/// the two runs are byte-identical (ΔE 0 for every pixel), so their threshold is the F2a margin, the default, for all
/// 12. <c>phong_specular_bump</c> was re-scoped on 2026-12-14 (bumpScale 6 → 2, torus knot (0.6, 0.22, 128, 16) →
/// (0.55, 0.3, 256, 32)) after a per-object diagnosis: at bumpScale 6 every failing pixel sat at grazing angles (sphere:
/// r/R ≥ 0.75, 95 % beyond 0.92; the thin knot: its high-|duv/dx| tube and self-overlap edges), where the forward
/// height differences of <c>BumpMapNode</c> amplify Dawn vs wgpu derivative/LOD rounding; the sphere interior was exact.
/// Re-rendered three times by r186 (byte-identical); now 0.069 % failing at ΔE 2 (sphere silhouette speckles 94 px,
/// knot 87 px), and <c>NegativeControl_MissingBumpMap_Fails</c> (4 % failing without the bump map) keeps the bump visible.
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
internal static partial class GoldenRender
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
            reason = "unified native engine / GPU adapter unavailable";
            return false;
        }

        reason = string.Empty;
        return true;
    }
}
