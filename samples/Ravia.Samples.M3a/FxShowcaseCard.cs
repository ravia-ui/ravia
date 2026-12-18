namespace Ravia.Samples.M3a;

/// <summary>
/// Interactive visual-FX &amp; 2.5D SDF lighting showcase panel demonstrating <c>FX2</c> Liquid Glass,
/// <c>FX3</c> Mesh Gradient + Inner Shadow + Procedural FX, and <c>FX4</c> scoped <c>&lt;LightScene&gt;</c>
/// with 0 B managed heap allocations per frame.
/// </summary>
public sealed class FxShowcaseCard : RaviaComponent
{
    /// <summary>Current normalized light X coordinate inside the scene (<c>0..1</c>).</summary>
    public float LightNormalizedX { get; set; } = 0.35f;

    /// <summary>Current normalized light Y coordinate inside the scene (<c>0..1</c>).</summary>
    public float LightNormalizedY { get; set; } = 0.35f;

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder ui, ComponentId id)
    {
        _ = id;
        // Outer backdrop container: Mesh Gradient + vibrant centered color orbs positioned behind
        // the Liquid Glass bezel (kept outside LightScene auto-occluder collection).
        Style outerStyle = Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            Position = PositionMode.Relative,
            BorderRadius = Corners.All(14f),
            Overflow = OverflowMode.Clip,
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
        };
        uint outerNode = ui.OpenBox(in outerStyle);
        GpuFxDescriptor meshFill = GpuFxDescriptor.MeshGradient(
            ColorToken.FromHexRgba(0x0F172AFFu),
            ColorToken.FromHexRgba(0x31105EFFu),
            ColorToken.FromHexRgba(0x0A1024FFu),
            ColorToken.FromHexRgba(0x0E7490FFu),
            warp: 0.35f,
            dither: true);
        ui.AttachFxDescriptor(outerNode, in meshFill);

        // Centered soft warm-violet bokeh glow offset toward the lower-right of the Liquid Glass
        // card (leaving the upper-left dark so the cyan point-light orb shines cleanly through
        // the translucent glass without saturating into a flat cyan sheet).
        Style backdropLayerStyle = Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = Edges.All(0f),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.Center,
        };
        _ = ui.OpenBox(in backdropLayerStyle);
        Style orbVioletStyle = Style.Default with
        {
            Width = Dimension.Px(340f),
            Height = Dimension.Px(340f),
            Margin = new Edges(68f, 0f, 0f, -180f),
            Background = ColorToken.Transparent,
        };
        uint orbVioletNode = ui.Box(in orbVioletStyle);
        GradientSpec violetGrad = GradientSpec.Radial(
            from: ColorToken.FromHexRgba(0xEC4899C4u),
            via: ColorToken.FromHexRgba(0xA855F720u),
            to: ColorToken.FromHexRgba(0xA855F700u),
            radiusX: 0.48f,
            radiusY: 0.48f,
            viaPos: 0.36f,
            toPos: 0.96f);
        _ = ui.TryAttachGradient(orbVioletNode, in violetGrad);
        ui.CloseBox();

        // Scoped 2.5D SDF <LightScene> layer containing ONLY the foreground showcase cards.
        Style sceneStyle = Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = Edges.All(0f),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.Center,
            GapColumn = 20f,
            Padding = Edges.All(24f),
            Background = ColorToken.Transparent,
        };
        uint sceneNode = ui.OpenBox(in sceneStyle);

        LightSceneDesc lightScene = LightSceneDesc.Default with
        {
            AmbientColor = ColorToken.FromHexRgba(0x94A3B8FFu),
            AmbientIntensity = 0.14f,
            ShadowSoftness = 10f,
            Flags = LightSceneFlags.EnableShadows
                | LightSceneFlags.EnableSpecular
                | LightSceneFlags.AutoCollectChildOccluders
                | LightSceneFlags.ClipToSceneBounds,
        };
        ReadOnlySpan<LightSource> lights =
        [
            LightSource.Point(
                x: LightNormalizedX * 420f,
                y: LightNormalizedY * 220f,
                color: ColorToken.FromHexRgba(0x38BDF8FFu),
                z: 96f,
                radius: 620f,
                intensity: 0.88f),
        ];
        ui.AttachLightScene(sceneNode, in lightScene, lights);

        // Card 1: Clear Apple-style Liquid Glass + Inner Shadow (true 3D Snell refraction + dispersion).
        Style glassCardStyle = Style.Default with
        {
            Width = Dimension.Px(220f),
            Height = Dimension.Px(150f),
            Direction = FlexDirection.Column,
            JustifyContent = JustifyContent.SpaceBetween,
            Padding = Edges.All(16f),
            BorderRadius = Corners.All(24f),
            Background = ColorToken.FromHexRgba(0xFFFFFF0Cu),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromHexRgba(0xFFFFFF28u),
        };
        uint glassNode = ui.OpenBox(in glassCardStyle);
        StyleOverride glassBackdrop = StyleOverride.Empty.WithBackdropBlur(3.5f).WithBackdropSaturation(1.35f);
        ui.ApplyStyleOverrideEffects(glassNode, in glassBackdrop);
        GpuFxDescriptor glassFx = GpuFxDescriptor.LiquidGlass(
            bevelWidthPx: 22f,
            refractionStrength: 0.72f,
            dispersion: 0.45f,
            fresnelIntensity: 0.95f,
            rimTint: ColorToken.FromHexRgba(0xFFFFFFD8u));
        ui.AttachFxDescriptor(glassNode, in glassFx);
        ReadOnlySpan<InnerShadow> innerShadows =
        [
            new InnerShadow(0f, 3f, 10f, 0f, ColorToken.FromHexRgba(0x00000070u)),
            new InnerShadow(0f, -1f, 3f, 0f, ColorToken.FromHexRgba(0xFFFFFF24u)),
        ];
        ui.AttachInnerShadows(glassNode, innerShadows);
        Style titleStyle = Style.Default with { FontSize = 14f, TextColor = ColorToken.FromHexRgba(0xF8FAFCFFu) };
        Style subStyle = Style.Default with { FontSize = 11f, TextColor = ColorToken.FromHexRgba(0xCBD5E1E0u) };
        ui.Text(in titleStyle, "Liquid Glass + InnerShadow"u8);
        ui.Text(in subStyle, "SDF bezel refraction · RGB dispersion"u8);
        ui.CloseBox();

        // Card 2: Pure Apple-style Liquid Glass without Inner Shadow.
        uint cleanGlassNode = ui.OpenBox(in glassCardStyle);
        ui.ApplyStyleOverrideEffects(cleanGlassNode, in glassBackdrop);
        ui.AttachFxDescriptor(cleanGlassNode, in glassFx);
        ui.Text(in titleStyle, "Liquid Glass (Clean)"u8);
        ui.Text(in subStyle, "Pure SDF refraction · no InnerShadow"u8);
        ui.CloseBox();

        // Card 3: Procedural Aurora card (deep midnight sky + emerald/cyan/violet ribbons) casting a soft 2.5D SDF shadow.
        Style auroraCardStyle = Style.Default with
        {
            Width = Dimension.Px(220f),
            Height = Dimension.Px(150f),
            Direction = FlexDirection.Column,
            JustifyContent = JustifyContent.SpaceBetween,
            Padding = Edges.All(16f),
            BorderRadius = Corners.All(24f),
            Background = ColorToken.FromHexRgba(0x090F22FFu),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromHexRgba(0xFFFFFF22u),
        };
        uint auroraNode = ui.OpenBox(in auroraCardStyle);
        var auroraFx = new GpuFxDescriptor
        {
            Kind = GpuFxKind.Aurora,
            LayerMode = GpuFxLayerMode.Fill,
            Flags = GpuFxFlags.TimeAnimated | GpuFxFlags.ThemeAwareFallback,
            TimeSeconds = 1.25f,
            Seed = 3.0f,
            Intensity = 1.0f,
            Param0 = 1.1f,
            Param1 = 0.8f,
            Param2 = 0.45f,
            Color0 = ColorToken.FromHexRgba(0x090F22FFu),
            Color1 = ColorToken.FromHexRgba(0x10B981FFu),
            Color2 = ColorToken.FromHexRgba(0x38BDF8FFu),
            Color3 = ColorToken.FromHexRgba(0xA855F7FFu),
        };
        ui.AttachFxDescriptor(auroraNode, in auroraFx);
        ui.Text(in titleStyle, "Aurora + 2.5D SDF Light"u8);
        ui.Text(in subStyle, "Procedural WGSL · soft SDF penumbra"u8);
        ui.CloseBox();

        ui.CloseBox();
        ui.CloseBox();
    }
}
