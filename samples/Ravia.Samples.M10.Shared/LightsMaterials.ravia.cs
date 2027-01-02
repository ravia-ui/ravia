using Ravia.Three.Components;
using THREE = Ravia.Three;

namespace Ravia.Samples.M10.Shared;

/// <summary>
/// The M10b "Lights &amp; materials" route: a 6 × 4 sphere grid (one row per lit material, columns sweeping roughness,
/// shininess or clearcoat), a hemisphere light plus an orbiting point light and a sweeping spot light, and buttons for
/// the tone-mapping operator, exposure and fog. <em>Pause</em> switches to <see cref="THREE.FrameLoop.Demand"/> (0 % CPU
/// when idle; each button press renders one frame).
/// </summary>
public partial class LightsMaterials
{
    /// <summary>Grid rows (one per lit material).</summary>
    public const int Rows = 6;

    /// <summary>Grid columns (the sweep).</summary>
    public const int Columns = 4;

    private static readonly THREE.ToneMapping[] Operators =
    [
        THREE.ToneMapping.ACESFilmic, THREE.ToneMapping.AgX, THREE.ToneMapping.Neutral,
        THREE.ToneMapping.Reinhard, THREE.ToneMapping.Cineon, THREE.ToneMapping.Linear, THREE.ToneMapping.None,
    ];

    private static readonly string[] OperatorNames = ["ACES Filmic", "AgX", "Neutral", "Reinhard", "Cineon", "Linear", "None"];
    private static readonly float[] Exposures = [1f, 1.6f, 0.6f];
    private static readonly string[] FogNames = ["off", "linear", "exp2"];
    private static readonly THREE.Color Sky = 0x9ec9ff;
    private static readonly THREE.Color Ground = 0x302818;
    private static readonly THREE.Color Warm = 0xffb070;
    private static readonly THREE.Color Cool = 0xb0d0ff;
    private static readonly THREE.Color Backdrop = 0x101418;

    private int _operator;
    private int _exposure;
    private int _fog;
    private bool _paused;

    /// <summary>One colour per row.</summary>
    public static readonly THREE.Color[] Tints = [0xd04040, 0x40a040, 0x2194ce, 0xd4af37, 0x8040c0, 0xff8800];

    /// <summary>The canvas (tests).</summary>
    public ThreeCanvas? Canvas;

    /// <summary>The selected tone-mapping operator.</summary>
    public THREE.ToneMapping ToneMapping => Operators[_operator];

    /// <summary>The selected exposure.</summary>
    public float Exposure => Exposures[_exposure];

    /// <summary>0 off, 1 linear, 2 exp2.</summary>
    public int FogMode => _fog;

    /// <summary>True while paused (Demand).</summary>
    public bool Paused => _paused;

    /// <summary>Always, or Demand while paused.</summary>
    public THREE.FrameLoop Loop => _paused ? THREE.FrameLoop.Demand : THREE.FrameLoop.Always;

    private string ToneMappingName => OperatorNames[_operator];

    private string FogName => FogNames[_fog];

    private string Status => Canvas?.State?.Renderer.IsAvailable == false
        ? "Ravia.Three renderer unavailable (native engine missing): the scene updates but nothing is drawn."
        : _paused
            ? "Paused: FrameLoop.Demand, 0 % CPU; each button press renders one frame."
            : "Rows: Lambert, Phong, Standard, Standard metal, Physical, Toon. Columns sweep roughness (Standard), shininess (Phong) and clearcoat (Physical).";

    /// <summary>Cycles the tone-mapping operator.</summary>
    public void NextToneMapping()
    {
        _operator = (_operator + 1) % Operators.Length;
        StateHasChanged();
    }

    /// <summary>Cycles the exposure (1, 1.6, 0.6).</summary>
    public void NextExposure()
    {
        _exposure = (_exposure + 1) % Exposures.Length;
        if (Canvas?.State is { IsDisposed: false } state)
        {
            state.Renderer.ToneMappingExposure = Exposure;
            state.Invalidate();
        }

        StateHasChanged();
    }

    /// <summary>Cycles the fog (off, linear, exp2).</summary>
    public void NextFog()
    {
        _fog = (_fog + 1) % FogNames.Length;
        StateHasChanged();
    }

    /// <summary>Switches between Always and Demand.</summary>
    public void TogglePaused()
    {
        _paused = !_paused;
        StateHasChanged();
    }

    private static float SweepOf(int cell) => cell % Columns / (float)(Columns - 1);

    private static THREE.Vector3 PositionOf(int cell) => (((cell % Columns) - 1.5f) * 1.1f, 2.5f - (cell / Columns), 0f);

    /// <summary>Frames the animated lights have moved (tests).</summary>
    public long LightFrames { get; private set; }

    private void Orbit(FrameState s)
    {
        LightFrames++;
        float t = (float)s.Elapsed;
        s.Object.Position.Set(MathF.Cos(t * 0.8f) * 3.2f, MathF.Sin(t * 1.1f) * 2.4f, 2.5f);
    }

    private void Sweep(FrameState s) => s.Object.Position.X = MathF.Sin((float)s.Elapsed * 0.5f) * 4;

    // The status line reads the canvas state, which exists only after the first render.
    private void Created(ThreeState state)
    {
        state.Renderer.ToneMappingExposure = Exposure;
        StateHasChanged();
    }
}

/// <summary>Compile-time <c>[RaviaPreview]</c> factory for the lights &amp; materials route.</summary>
public static class M10LightsMaterialsPreviews
{
    /// <summary>Builds the lights &amp; materials page.</summary>
    [RaviaPreview(Name = "M10LightsMaterials", Group = "M10", Viewports = ["phone", "desktop"], Themes = ["dark"])]
    public static RaviaComponent CreateLightsMaterials() => new LightsMaterials();
}
