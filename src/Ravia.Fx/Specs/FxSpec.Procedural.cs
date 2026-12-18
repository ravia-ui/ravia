namespace Ravia.Fx;

public readonly partial struct FxSpec
{
    private const float DefaultAngle45Rad = 0.7853982f;

    /// <summary>
    /// Creates a procedural Liquid Metal FBM shader specification (<see cref="GpuFxKind.LiquidMetal"/>,
    /// matching <c>fx_procedural.wgsl::eval_liquid_metal</c>, 0 B GC).
    /// </summary>
    public static FxSpec LiquidMetal(
        float scale = 2.0f,
        float speed = 1.0f,
        float distortion = 0.6f,
        float metallic = 0.85f,
        ColorToken baseColor = default,
        ColorToken specularColor = default,
        ColorToken shadowColor = default,
        float seed = 0f)
    {
        float safeSpeed = MathF.Max(0f, SanitizeFinite(speed));
        ColorToken c0 = baseColor.IsVisible ? baseColor : ColorToken.FromHexRgba(0x6B7A8FFFu);
        var desc = new GpuFxDescriptor
        {
            Kind = GpuFxKind.LiquidMetal,
            LayerMode = GpuFxLayerMode.Fill,
            Flags = BuildAnimatedFlags(safeSpeed),
            Seed = SanitizeFinite(seed),
            Intensity = 1f,
            Param0 = SanitizePositiveOrDefault(scale, 2.0f),
            Param1 = safeSpeed,
            Param2 = SanitizePositiveOrDefault(distortion, 0.6f),
            Param3 = Math.Clamp(SanitizeFinite(metallic), 0.001f, 1f),
            Color0 = c0,
            Color1 = specularColor.IsVisible ? specularColor : ColorToken.FromHexRgba(0xF0F7FFFFu),
            Color2 = shadowColor.IsVisible ? shadowColor : ColorToken.FromHexRgba(0x171F2EFFu),
        };
        return new FxSpec(in desc, fallbackColor: c0);
    }

    /// <summary>
    /// Creates a procedural Aurora northern-lights ribbon specification (<see cref="GpuFxKind.Aurora"/>,
    /// matching <c>fx_procedural.wgsl::eval_aurora</c>, 0 B GC).
    /// </summary>
    public static FxSpec Aurora(
        float curtainScale = 1.8f,
        float speed = 0.6f,
        float bandHeight = 0.5f,
        float turbulence = 0.5f,
        ColorToken skyColor = default,
        ColorToken bandColor1 = default,
        ColorToken bandColor2 = default,
        ColorToken bandColor3 = default,
        float seed = 0f)
    {
        float safeSpeed = MathF.Max(0f, SanitizeFinite(speed));
        ColorToken c0 = skyColor.IsVisible ? skyColor : ColorToken.FromHexRgba(0x0A1224FFu);
        var desc = new GpuFxDescriptor
        {
            Kind = GpuFxKind.Aurora,
            LayerMode = GpuFxLayerMode.Fill,
            Flags = BuildAnimatedFlags(safeSpeed),
            Seed = SanitizeFinite(seed),
            Intensity = 1f,
            Param0 = SanitizePositiveOrDefault(curtainScale, 1.8f),
            Param1 = safeSpeed,
            Param2 = Math.Clamp(SanitizePositiveOrDefault(bandHeight, 0.5f), 0.1f, 1f),
            Param3 = SanitizePositiveOrDefault(turbulence, 0.5f),
            Color0 = c0,
            Color1 = bandColor1.IsVisible ? bandColor1 : ColorToken.FromHexRgba(0x2EEBADFFu),
            Color2 = bandColor2.IsVisible ? bandColor2 : ColorToken.FromHexRgba(0x5C8FFAFFu),
            Color3 = bandColor3.IsVisible ? bandColor3 : ColorToken.FromHexRgba(0xD657E0FFu),
        };
        return new FxSpec(in desc, fallbackColor: c0);
    }

    /// <summary>
    /// Creates a procedural organic Metaballs field specification (<see cref="GpuFxKind.Metaballs"/>,
    /// matching <c>fx_procedural.wgsl::eval_metaballs</c>, 0 B GC).
    /// </summary>
    public static FxSpec Metaballs(
        int count = 5,
        float speed = 0.8f,
        float radius = 0.22f,
        float threshold = 1.0f,
        ColorToken backgroundColor = default,
        ColorToken blobColorA = default,
        ColorToken blobColorB = default,
        float seed = 0f)
    {
        float safeSpeed = MathF.Max(0f, SanitizeFinite(speed));
        ColorToken c0 = backgroundColor.IsVisible ? backgroundColor : ColorToken.FromHexRgba(0x0F1729FFu);
        var desc = new GpuFxDescriptor
        {
            Kind = GpuFxKind.Metaballs,
            LayerMode = GpuFxLayerMode.Fill,
            Flags = BuildAnimatedFlags(safeSpeed),
            Seed = SanitizeFinite(seed),
            Intensity = 1f,
            Param0 = Math.Clamp(count, 2, 8),
            Param1 = safeSpeed,
            Param2 = SanitizePositiveOrDefault(radius, 0.22f),
            Param3 = MathF.Max(0.05f, SanitizePositiveOrDefault(threshold, 1.0f)),
            Color0 = c0,
            Color1 = blobColorA.IsVisible ? blobColorA : ColorToken.FromHexRgba(0x3DADF9FFu),
            Color2 = blobColorB.IsVisible ? blobColorB : ColorToken.FromHexRgba(0xEB52B8FFu),
        };
        return new FxSpec(in desc, fallbackColor: c0);
    }

    /// <summary>
    /// Creates a procedural cellular Voronoi specification (<see cref="GpuFxKind.Voronoi"/>,
    /// matching <c>fx_procedural.wgsl::eval_voronoi</c>, 0 B GC).
    /// </summary>
    public static FxSpec Voronoi(
        float scale = 5.0f,
        float speed = 0.5f,
        float edgeWidth = 0.06f,
        float jitter = 0.85f,
        ColorToken cellColorA = default,
        ColorToken cellColorB = default,
        ColorToken edgeColor = default,
        float seed = 0f)
    {
        float safeSpeed = MathF.Max(0f, SanitizeFinite(speed));
        ColorToken c0 = cellColorA.IsVisible ? cellColorA : ColorToken.FromHexRgba(0x1A2E57FFu);
        var desc = new GpuFxDescriptor
        {
            Kind = GpuFxKind.Voronoi,
            LayerMode = GpuFxLayerMode.Fill,
            Flags = BuildAnimatedFlags(safeSpeed),
            Seed = SanitizeFinite(seed),
            Intensity = 1f,
            Param0 = SanitizePositiveOrDefault(scale, 5.0f),
            Param1 = safeSpeed,
            Param2 = MathF.Max(0.01f, SanitizePositiveOrDefault(edgeWidth, 0.06f)),
            Param3 = Math.Clamp(SanitizeFinite(jitter), 0.001f, 1f),
            Color0 = c0,
            Color1 = cellColorB.IsVisible ? cellColorB : ColorToken.FromHexRgba(0x3875C2FFu),
            Color2 = edgeColor.IsVisible ? edgeColor : ColorToken.FromHexRgba(0xD9F0FFFFu),
        };
        return new FxSpec(in desc, fallbackColor: c0);
    }

    /// <summary>
    /// Creates a procedural spiral Swirl specification (<see cref="GpuFxKind.Swirl"/>,
    /// matching <c>fx_procedural.wgsl::eval_swirl</c>, 0 B GC).
    /// </summary>
    public static FxSpec Swirl(
        float twist = 3.5f,
        float speed = 0.7f,
        float arms = 3.0f,
        float radius = 0.8f,
        ColorToken coreColor = default,
        ColorToken armColorA = default,
        ColorToken armColorB = default,
        float seed = 0f)
    {
        float safeSpeed = MathF.Max(0f, SanitizeFinite(speed));
        ColorToken c0 = coreColor.IsVisible ? coreColor : ColorToken.FromHexRgba(0x141A33FFu);
        var desc = new GpuFxDescriptor
        {
            Kind = GpuFxKind.Swirl,
            LayerMode = GpuFxLayerMode.Fill,
            Flags = BuildAnimatedFlags(safeSpeed),
            Seed = SanitizeFinite(seed),
            Intensity = 1f,
            Param0 = MathF.Abs(SanitizeFinite(twist)) > 1e-4f ? SanitizeFinite(twist) : 3.5f,
            Param1 = safeSpeed,
            Param2 = SanitizePositiveOrDefault(arms, 3.0f),
            Param3 = MathF.Max(0.05f, SanitizePositiveOrDefault(radius, 0.8f)),
            Color0 = c0,
            Color1 = armColorA.IsVisible ? armColorA : ColorToken.FromHexRgba(0x5785F5FFu),
            Color2 = armColorB.IsVisible ? armColorB : ColorToken.FromHexRgba(0xDB61D1FFu),
        };
        return new FxSpec(in desc, fallbackColor: c0);
    }

    /// <summary>
    /// Creates a procedural layered sine Waves specification (<see cref="GpuFxKind.Waves"/>,
    /// matching <c>fx_procedural.wgsl::eval_waves</c>, 0 B GC).
    /// </summary>
    public static FxSpec Waves(
        float frequency = 4.0f,
        float speed = 1.0f,
        float amplitude = 0.18f,
        int layers = 3,
        ColorToken backgroundColor = default,
        ColorToken waveColorA = default,
        ColorToken waveColorB = default,
        float seed = 0f)
    {
        float safeSpeed = MathF.Max(0f, SanitizeFinite(speed));
        ColorToken c0 = backgroundColor.IsVisible ? backgroundColor : ColorToken.FromHexRgba(0x0D1A33FFu);
        var desc = new GpuFxDescriptor
        {
            Kind = GpuFxKind.Waves,
            LayerMode = GpuFxLayerMode.Fill,
            Flags = BuildAnimatedFlags(safeSpeed),
            Seed = SanitizeFinite(seed),
            Intensity = 1f,
            Param0 = SanitizePositiveOrDefault(frequency, 4.0f),
            Param1 = safeSpeed,
            Param2 = SanitizePositiveOrDefault(amplitude, 0.18f),
            Param3 = Math.Clamp(layers, 1, 5),
            Color0 = c0,
            Color1 = waveColorA.IsVisible ? waveColorA : ColorToken.FromHexRgba(0x248FDBFFu),
            Color2 = waveColorB.IsVisible ? waveColorB : ColorToken.FromHexRgba(0x52DBF0FFu),
        };
        return new FxSpec(in desc, fallbackColor: c0);
    }

    /// <summary>
    /// Creates a strictly static procedural Halftone dot-matrix specification (<see cref="GpuFxKind.Halftone"/>,
    /// matching <c>fx_procedural.wgsl::eval_halftone</c>; <c>0</c> animation leases, 0 B GC).
    /// </summary>
    public static FxSpec Halftone(
        float pitchPx = 8.0f,
        float angleRadians = DefaultAngle45Rad,
        float dotScale = 0.85f,
        float contrast = 1.0f,
        ColorToken backgroundColor = default,
        ColorToken dotColorA = default,
        ColorToken dotColorB = default)
    {
        ColorToken c0 = backgroundColor.IsVisible ? backgroundColor : ColorToken.FromHexRgba(0x1A1F2EFFu);
        var desc = new GpuFxDescriptor
        {
            Kind = GpuFxKind.Halftone,
            LayerMode = GpuFxLayerMode.Fill,
            Flags = GpuFxFlags.ThemeAwareFallback,
            Intensity = 1f,
            Param0 = MathF.Max(2f, SanitizePositiveOrDefault(pitchPx, 8.0f)),
            Param1 = EncodeNonZeroAngle(angleRadians),
            Param2 = Math.Clamp(SanitizePositiveOrDefault(dotScale, 0.85f), 0.1f, 1.4f),
            Param3 = MathF.Max(0.2f, SanitizePositiveOrDefault(contrast, 1.0f)),
            Color0 = c0,
            Color1 = dotColorA.IsVisible ? dotColorA : ColorToken.FromHexRgba(0xEB7542FFu),
            Color2 = dotColorB.IsVisible ? dotColorB : ColorToken.FromHexRgba(0xFAD152FFu),
        };
        return new FxSpec(in desc, fallbackColor: c0);
    }

    /// <summary>
    /// Creates a strictly static procedural glossy beveled Plastic specification (<see cref="GpuFxKind.Plastic"/>,
    /// matching <c>fx_procedural.wgsl::eval_plastic</c>; <c>0</c> animation leases, 0 B GC).
    /// </summary>
    public static FxSpec Plastic(
        float bevelWidthPx = 12.0f,
        float gloss = 32.0f,
        float lightAngleRadians = DefaultAngle45Rad,
        float subsurface = 0.2f,
        ColorToken baseColor = default,
        ColorToken highlightColor = default,
        ColorToken rimColor = default)
    {
        ColorToken c0 = baseColor.IsVisible ? baseColor : ColorToken.FromHexRgba(0x2970E0FFu);
        var desc = new GpuFxDescriptor
        {
            Kind = GpuFxKind.Plastic,
            LayerMode = GpuFxLayerMode.Fill,
            Flags = GpuFxFlags.ThemeAwareFallback,
            Intensity = 1f,
            Param0 = MathF.Max(1f, SanitizePositiveOrDefault(bevelWidthPx, 12.0f)),
            Param1 = MathF.Max(2f, SanitizePositiveOrDefault(gloss, 32.0f)),
            Param2 = EncodeNonZeroAngle(lightAngleRadians),
            Param3 = Math.Clamp(SanitizeFinite(subsurface), 0.001f, 1f),
            Color0 = c0,
            Color1 = highlightColor.IsVisible ? highlightColor : ColorToken.FromHexRgba(0xFFFFFFFFu),
            Color2 = rimColor.IsVisible ? rimColor : ColorToken.FromHexRgba(0xA6D9FFFFu),
        };
        return new FxSpec(in desc, fallbackColor: c0);
    }

    /// <summary>
    /// Creates a procedural Neon Heat Glow specification (<see cref="GpuFxKind.NeonHeatGlow"/>,
    /// matching <c>fx_procedural.wgsl::eval_neon_heat_glow</c>, 0 B GC) with optional exponential cooling
    /// (<paramref name="coolingRate"/> in <c>s^-1</c>).
    /// </summary>
    public static FxSpec NeonHeatGlow(
        float heat = 1.0f,
        float radiusPx = 16.0f,
        float hotspotX = 0.5f,
        float hotspotY = 0.5f,
        float coolingRate = 0f,
        ColorToken coolColor = default,
        ColorToken midColor = default,
        ColorToken hotColor = default,
        float seed = 0f)
    {
        float safeHeat = Math.Clamp(SanitizeFinite(heat), 0f, NeonHeatCooling.MaxHeat);
        float safeCooling = float.IsFinite(coolingRate) && coolingRate > 0f ? coolingRate : 0f;
        float safeHx = Math.Clamp(SanitizeFinite(hotspotX), 0f, 1f);
        float safeHy = Math.Clamp(SanitizeFinite(hotspotY), 0f, 1f);
        ColorToken c0 = coolColor.IsVisible ? coolColor : ColorToken.FromHexRgba(0x7314A6FFu);
        var desc = new GpuFxDescriptor
        {
            Kind = GpuFxKind.NeonHeatGlow,
            LayerMode = GpuFxLayerMode.Overlay,
            Flags = safeHeat > FxFallbackPolicy.MinAnimatedIntensity
                ? (GpuFxFlags.TimeAnimated | GpuFxFlags.ThemeAwareFallback)
                : GpuFxFlags.ThemeAwareFallback,
            Seed = SanitizeFinite(seed),
            Intensity = 1f,
            Param0 = safeHeat,
            Param1 = MathF.Max(1f, SanitizePositiveOrDefault(radiusPx, 16.0f)),
            Param2 = safeHx,
            Param3 = safeHy,
            Color0 = c0,
            Color1 = midColor.IsVisible ? midColor : ColorToken.FromHexRgba(0xFA4073FFu),
            Color2 = hotColor.IsVisible ? hotColor : ColorToken.FromHexRgba(0xFFEBBAFFu),
        };
        return new FxSpec(in desc, coolingRate: safeCooling, fallbackColor: c0);
    }

    /// <summary>
    /// Creates a procedural expanding concentric Pulses specification (<see cref="GpuFxKind.Pulses"/>,
    /// matching <c>fx_procedural.wgsl::eval_pulses</c>, 0 B GC).
    /// </summary>
    public static FxSpec Pulses(
        float ringCount = 3.0f,
        float speed = 0.8f,
        float ringWidth = 0.08f,
        float centerX = 0.5f,
        float centerY = 0.5f,
        ColorToken backgroundColor = default,
        ColorToken ringColor = default,
        float seed = 0f)
    {
        float safeSpeed = MathF.Max(0f, SanitizeFinite(speed));
        float safeCx = Math.Clamp(SanitizeFinite(centerX), 0.01f, 1f);
        ColorToken c0 = backgroundColor.IsVisible ? backgroundColor : ColorToken.FromHexRgba(0x0D1424FFu);
        var desc = new GpuFxDescriptor
        {
            Kind = GpuFxKind.Pulses,
            LayerMode = GpuFxLayerMode.Fill,
            Flags = BuildAnimatedFlags(safeSpeed),
            Seed = PackPulsesSeed(seed, centerY),
            Intensity = 1f,
            Param0 = Math.Clamp(SanitizePositiveOrDefault(ringCount, 3.0f), 1f, 6f),
            Param1 = safeSpeed,
            Param2 = Math.Clamp(SanitizePositiveOrDefault(ringWidth, 0.08f), 0.01f, 0.4f),
            Param3 = safeCx,
            Color0 = c0,
            Color1 = ringColor.IsVisible ? ringColor : ColorToken.FromHexRgba(0x47C7FFFFu),
        };
        return new FxSpec(in desc, fallbackColor: c0);
    }

    /// <summary>
    /// Creates a procedural branching Electric arc specification (<see cref="GpuFxKind.Electric"/>,
    /// matching <c>fx_procedural.wgsl::eval_electric</c>, 0 B GC).
    /// </summary>
    public static FxSpec Electric(
        float scale = 4.0f,
        float speed = 2.0f,
        float thickness = 0.04f,
        float branching = 0.5f,
        ColorToken backgroundColor = default,
        ColorToken glowColor = default,
        ColorToken coreColor = default,
        float seed = 0f)
    {
        float safeSpeed = MathF.Max(0f, SanitizeFinite(speed));
        ColorToken c0 = backgroundColor.IsVisible ? backgroundColor : ColorToken.FromHexRgba(0x0A0F24FFu);
        var desc = new GpuFxDescriptor
        {
            Kind = GpuFxKind.Electric,
            LayerMode = GpuFxLayerMode.Fill,
            Flags = BuildAnimatedFlags(safeSpeed),
            Seed = SanitizeFinite(seed),
            Intensity = 1f,
            Param0 = SanitizePositiveOrDefault(scale, 4.0f),
            Param1 = safeSpeed,
            Param2 = Math.Clamp(SanitizePositiveOrDefault(thickness, 0.04f), 0.005f, 0.25f),
            Param3 = Math.Clamp(SanitizeFinite(branching), 0.001f, 1f),
            Color0 = c0,
            Color1 = glowColor.IsVisible ? glowColor : ColorToken.FromHexRgba(0x529EFFFFu),
            Color2 = coreColor.IsVisible ? coreColor : ColorToken.FromHexRgba(0xF5FAFFFFu),
        };
        return new FxSpec(in desc, fallbackColor: c0);
    }

    /// <summary>
    /// Creates a procedural rising Fire flame specification (<see cref="GpuFxKind.Fire"/>,
    /// matching <c>fx_procedural.wgsl::eval_fire</c>, 0 B GC).
    /// </summary>
    public static FxSpec Fire(
        float scale = 3.5f,
        float speed = 1.4f,
        float turbulence = 0.7f,
        float height = 0.85f,
        ColorToken emberColor = default,
        ColorToken midColor = default,
        ColorToken tipColor = default,
        float seed = 0f)
    {
        float safeSpeed = MathF.Max(0f, SanitizeFinite(speed));
        ColorToken c0 = emberColor.IsVisible ? emberColor : ColorToken.FromHexRgba(0x8C1405FFu);
        var desc = new GpuFxDescriptor
        {
            Kind = GpuFxKind.Fire,
            LayerMode = GpuFxLayerMode.Fill,
            Flags = BuildAnimatedFlags(safeSpeed),
            Seed = SanitizeFinite(seed),
            Intensity = 1f,
            Param0 = SanitizePositiveOrDefault(scale, 3.5f),
            Param1 = safeSpeed,
            Param2 = SanitizePositiveOrDefault(turbulence, 0.7f),
            Param3 = Math.Clamp(SanitizePositiveOrDefault(height, 0.85f), 0.2f, 1.5f),
            Color0 = c0,
            Color1 = midColor.IsVisible ? midColor : ColorToken.FromHexRgba(0xFA730FFFu),
            Color2 = tipColor.IsVisible ? tipColor : ColorToken.FromHexRgba(0xFFF094FFu),
        };
        return new FxSpec(in desc, fallbackColor: c0);
    }

    /// <summary>
    /// Creates a procedural twinkling Sparkles starfield specification (<see cref="GpuFxKind.Sparkles"/>,
    /// matching <c>fx_procedural.wgsl::eval_sparkles</c>, 0 B GC).
    /// </summary>
    public static FxSpec Sparkles(
        float density = 12.0f,
        float speed = 1.2f,
        float size = 0.35f,
        float twinkle = 0.8f,
        ColorToken backgroundColor = default,
        ColorToken starColorA = default,
        ColorToken starColorB = default,
        float seed = 0f)
    {
        float safeSpeed = MathF.Max(0f, SanitizeFinite(speed));
        ColorToken c0 = backgroundColor.IsVisible ? backgroundColor : ColorToken.FromHexRgba(0x0A0F1FFFu);
        var desc = new GpuFxDescriptor
        {
            Kind = GpuFxKind.Sparkles,
            LayerMode = GpuFxLayerMode.Fill,
            Flags = BuildAnimatedFlags(safeSpeed),
            Seed = SanitizeFinite(seed),
            Intensity = 1f,
            Param0 = Math.Clamp(SanitizePositiveOrDefault(density, 12.0f), 2f, 32f),
            Param1 = safeSpeed,
            Param2 = Math.Clamp(SanitizePositiveOrDefault(size, 0.35f), 0.05f, 1f),
            Param3 = Math.Clamp(SanitizeFinite(twinkle), 0.001f, 1f),
            Color0 = c0,
            Color1 = starColorA.IsVisible ? starColorA : ColorToken.FromHexRgba(0xFFF5D1FFu),
            Color2 = starColorB.IsVisible ? starColorB : ColorToken.FromHexRgba(0xADDBFFFFu),
        };
        return new FxSpec(in desc, fallbackColor: c0);
    }

    private static GpuFxFlags BuildAnimatedFlags(float safeSpeed) =>
        safeSpeed > 1e-4f
            ? (GpuFxFlags.TimeAnimated | GpuFxFlags.ThemeAwareFallback)
            : GpuFxFlags.ThemeAwareFallback;

    /// <summary>
    /// Encodes an angle for WGSL shaders using <c>nz(p.*, 0.785)</c> so explicit <c>0 rad</c> maps to
    /// <see cref="MathF.Tau"/> (<c>cos(TAU) == 1, sin(TAU) == 0</c>) instead of snapping to 45°.
    /// </summary>
    private static float EncodeNonZeroAngle(float angleRadians)
    {
        if (!float.IsFinite(angleRadians))
        {
            return DefaultAngle45Rad;
        }

        return MathF.Abs(angleRadians) <= 1e-4f ? MathF.Tau : angleRadians;
    }
}
