using Ravia.Fx;

namespace Ravia.Samples.M4b;

/// <summary>
/// Interactive <c>/fx-gallery</c> showcase for opt-in <c>Ravia.Fx</c> procedural shaders,
/// Liquid/Fluted <see cref="GlassCard"/>, <see cref="Shimmer"/>, Mesh Gradients, and exponential
/// <see cref="GpuFxKind.NeonHeatGlow"/> cooling (0 B steady-state GC, Hot Reload clean).
/// </summary>
public sealed partial class M13FxGalleryPage
{
    private bool _isAnimated;
    private bool _isShimmerActive;
    private int _heatPulseCount;
    private int _scrubStep = 2;

    /// <summary>Whether live shader clocks are running (toggled by the Pause/Play button).</summary>
    public bool IsAnimated => _isAnimated;

    /// <summary>Whether the skeleton <see cref="Shimmer"/> cards are actively sweeping.</summary>
    public bool IsShimmerActive => _isShimmerActive;

    /// <summary>Monotonic pulse counter driving <see cref="GpuFxKind.NeonHeatGlow"/> exponential cooling.</summary>
    public int HeatPulseCount => _heatPulseCount;

    /// <summary>Optional deterministic scrub timestamp (<c>null</c> = live clock).</summary>
    public float? ScrubTimeSeconds => _scrubStep switch
    {
        1 => 0.0f,
        2 => 1.25f,
        3 => 2.5f,
        _ => null,
    };

    /// <summary>Static display label for the active scrub mode (0 B GC).</summary>
    public string EffectiveScrubDisplay => _scrubStep switch
    {
        1 => "0.00s",
        2 => "1.25s",
        3 => "2.50s",
        _ => "Live",
    };

    internal void SetLivePlayback(bool animated, bool shimmerActive)
    {
        _isAnimated = animated;
        _isShimmerActive = shimmerActive;
        if (animated || shimmerActive)
        {
            _scrubStep = 0;
        }

        StateHasChanged();
    }

    private void ToggleAnimated()
    {
        _isAnimated = !_isAnimated;
        if (_isAnimated)
        {
            _scrubStep = 0;
        }

        StateHasChanged();
    }

    private void CycleScrubTime()
    {
        _scrubStep = (_scrubStep + 1) & 3;
        StateHasChanged();
    }

    private void PulseNeonHeat()
    {
        _heatPulseCount++;
        StateHasChanged();
    }

    private void ToggleShimmer()
    {
        _isShimmerActive = !_isShimmerActive;
        if (_isShimmerActive)
        {
            _scrubStep = 0;
        }

        StateHasChanged();
    }

    private static InnerShadow PrimaryInnerShadow() =>
        new(0f, 3f, 10f, 0f, ColorToken.FromHexRgba(0x00000066u));

    private static FxSpec CreateMeshSpec() =>
        FxSpec.MeshGradient(
            ColorToken.FromHexRgba(0x0F172AFFu),
            ColorToken.FromHexRgba(0x31105EFFu),
            ColorToken.FromHexRgba(0x0A1024FFu),
            ColorToken.FromHexRgba(0x0E7490FFu),
            warp: 0.35f,
            dither: true);

    private static FxSpec CreateLiquidMetalSpec() =>
        FxSpec.LiquidMetal(scale: 2.2f, speed: 0.9f, distortion: 0.65f, metallic: 0.9f, baseColor: ColorToken.FromHexRgba(0x1E293BFFu));

    private static FxSpec CreateAuroraSpec() =>
        FxSpec.Aurora(curtainScale: 1.6f, speed: 0.65f, bandHeight: 0.52f, turbulence: 0.55f);

    private static FxSpec CreateMetaballsSpec() =>
        FxSpec.Metaballs(count: 5, speed: 0.8f, radius: 0.22f, threshold: 1.0f);

    private static FxSpec CreateVoronoiSpec() =>
        FxSpec.Voronoi(scale: 5.0f, speed: 0.5f, edgeWidth: 0.06f, jitter: 0.85f);

    private static FxSpec CreateSwirlSpec() =>
        FxSpec.Swirl(twist: 3.5f, speed: 0.7f, arms: 3.0f, radius: 0.8f);

    private static FxSpec CreateWavesSpec() =>
        FxSpec.Waves(frequency: 4.0f, speed: 1.0f, amplitude: 0.18f, layers: 3);

    private static FxSpec CreateHalftoneSpec() =>
        FxSpec.Halftone(pitchPx: 8.0f, angleRadians: 0.7853982f, dotScale: 0.85f, contrast: 1.0f);

    private static FxSpec CreatePlasticSpec() =>
        FxSpec.Plastic(bevelWidthPx: 12.0f, gloss: 32.0f, lightAngleRadians: 0.7853982f, subsurface: 0.22f, baseColor: ColorToken.FromHexRgba(0x1D4ED8FFu));

    private static FxSpec CreateNeonHeatSpec() =>
        FxSpec.NeonHeatGlow(heat: 1.35f, radiusPx: 26f, hotspotX: 0.5f, hotspotY: 0.5f, coolingRate: 2.2f);

    private static FxSpec CreatePulsesSpec() =>
        FxSpec.Pulses(ringCount: 3.0f, speed: 0.8f, ringWidth: 0.08f, centerX: 0.5f, centerY: 0.5f);

    private static FxSpec CreateElectricSpec() =>
        FxSpec.Electric(scale: 4.0f, speed: 1.8f, thickness: 0.04f, branching: 0.55f);

    private static FxSpec CreateFireSpec() =>
        FxSpec.Fire(scale: 3.5f, speed: 1.4f, turbulence: 0.7f, height: 0.85f, emberColor: ColorToken.FromHexRgba(0x450A0AFFu));

    private static FxSpec CreateSparklesSpec() =>
        FxSpec.Sparkles(density: 12.0f, speed: 1.2f, size: 0.35f, twinkle: 0.8f);
}
