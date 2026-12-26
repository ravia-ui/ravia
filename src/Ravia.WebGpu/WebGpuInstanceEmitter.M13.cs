namespace Ravia.WebGpu;

public sealed unsafe partial class WebGpuInstanceEmitter
{
    private const byte ThemeColorIdSurface = (byte)ThemeColorId.Surface;

    private WebGpuFxInstance[]? _fxInstances;
    private WebGpuBackdropBlurUpload[]? _backdropBlurs;
    private ColorToken[]? _backdropRimTokens;
    private WebGpuRenderCommand[]? _commands;

    private int _fxInstanceCount;
    private int _fxCoreInstanceCount;
    private int _fxProceduralInstanceCount;
    private int _innerShadowInstanceCount;
    private int _backdropBlurCount;
    private int _liquidGlassCount;
    private int _flutedGlassCount;
    private int _viewportCompositeCount;
    private int _commandCount;
    private bool _usesExtendedCommands;
    private bool _hasThemeDependentBackdropGlass;

    private WebGpuViewportBackend? _activeViewportBackend;

    /// <summary>Contiguous span of 112-byte Tier-1/Tier-2 visual-FX instances emitted for the active frame.</summary>
    public ReadOnlySpan<WebGpuFxInstance> FxInstances =>
        _fxInstances is not null && _fxInstanceCount > 0
            ? _fxInstances.AsSpan(0, _fxInstanceCount)
            : ReadOnlySpan<WebGpuFxInstance>.Empty;

    /// <summary>Contiguous span of 192-byte segmented Dual-Kawase / Liquid &amp; Fluted Glass backdrop payloads.</summary>
    public ReadOnlySpan<WebGpuBackdropBlurUpload> BackdropBlurs =>
        _backdropBlurs is not null && _backdropBlurCount > 0
            ? _backdropBlurs.AsSpan(0, _backdropBlurCount)
            : ReadOnlySpan<WebGpuBackdropBlurUpload>.Empty;

    /// <summary>Contiguous span of unified 16-byte painter's-order commands when <see cref="UsesExtendedFrame"/> is <c>true</c>.</summary>
    public ReadOnlySpan<WebGpuRenderCommand> RenderCommands =>
        _commands is not null && _commandCount > 0
            ? _commands.AsSpan(0, _commandCount)
            : ReadOnlySpan<WebGpuRenderCommand>.Empty;

    /// <summary>True when the active frame requires <see cref="IWebGpuBackend.SubmitExtendedFrame"/>.</summary>
    public bool UsesExtendedFrame => _usesExtendedCommands;

    /// <summary>True when at least one active backdrop glass pass resolves a theme-indexed rim color.</summary>
    public bool HasThemeDependentBackdropGlass => _hasThemeDependentBackdropGlass;

    /// <summary>Number of Tier-1 <c>fx_core.wgsl</c> instances emitted in the active frame.</summary>
    public int FxCoreInstanceCount => _fxCoreInstanceCount;

    /// <summary>Number of Tier-2 <c>fx_procedural.wgsl</c> instances emitted in the active frame.</summary>
    public int FxProceduralInstanceCount => _fxProceduralInstanceCount;

    /// <summary>Number of analytic Gaussian <c>KindInnerShadow</c> instances emitted in the active frame.</summary>
    public int InnerShadowInstanceCount => _innerShadowInstanceCount;

    /// <summary>Number of segmented Dual-Kawase / Liquid &amp; Fluted Glass backdrop passes emitted in the active frame.</summary>
    public int BackdropBlurCount => _backdropBlurCount;

    /// <summary>Number of Liquid Glass backdrop passes emitted in the active frame.</summary>
    public int LiquidGlassCount => _liquidGlassCount;

    /// <summary>Number of Fluted Glass backdrop passes emitted in the active frame.</summary>
    public int FlutedGlassCount => _flutedGlassCount;

    /// <summary>Number of offscreen <c>&lt;GpuViewport&gt;</c> composite quads emitted in the active frame.</summary>
    public int ViewportCompositeCount => _viewportCompositeCount;

    /// <summary>Attaches an optional <see cref="WebGpuViewportBackend"/> for <c>&lt;GpuViewport&gt;</c> metadata lookup during emission.</summary>
    internal void SetViewportBackend(WebGpuViewportBackend? viewportBackend) =>
        _activeViewportBackend = viewportBackend;

    /// <summary>Captures a zero-allocation <see cref="WebGpuM13Metrics"/> snapshot for the active frame.</summary>
    public WebGpuM13Metrics GetM13Metrics(int computeDispatchCount = 0) =>
        new(
            FxCoreInstanceCount: _fxCoreInstanceCount,
            FxProceduralInstanceCount: _fxProceduralInstanceCount,
            InnerShadowInstanceCount: _innerShadowInstanceCount,
            BackdropBlurCount: _backdropBlurCount,
            LiquidGlassCount: _liquidGlassCount,
            FlutedGlassCount: _flutedGlassCount,
            DegradedBackdropCount: _degradedBackdropCount,
            LightSceneCount: _lightSceneCount,
            LightDrawCount: _lightDrawCount,
            ViewportCompositeCount: _viewportCompositeCount,
            ComputeDispatchCount: computeDispatchCount);

    /// <summary>
    /// Refreshes theme-resolved backdrop glass rim colors in-place against <paramref name="palette"/>
    /// with 0 relayouts and 0 B GC for <c>O(1)</c> theme switches.
    /// </summary>
    public void RefreshThemeResolvedBackdropColors(in ThemePalette palette)
    {
        if (_backdropBlurs is null || _backdropRimTokens is null || _backdropBlurCount == 0)
        {
            return;
        }

        for (int i = 0; i < _backdropBlurCount; i++)
        {
            ColorToken rim = _backdropRimTokens[i];
            if (_backdropBlurs[i].Params.GlassKind <= 0.5f || rim.IsLiteral)
            {
                continue;
            }

            ResolveColorTokenCpu(rim, in palette, out float r, out float g, out float b, out float a);
            _backdropBlurs[i].Params.RimColorR = r;
            _backdropBlurs[i].Params.RimColorG = g;
            _backdropBlurs[i].Params.RimColorB = b;
            _backdropBlurs[i].Params.RimColorA = a;
        }
    }

    private void ResetM13FrameCounters()
    {
        _fxInstanceCount = 0;
        _fxCoreInstanceCount = 0;
        _fxProceduralInstanceCount = 0;
        _innerShadowInstanceCount = 0;
        _backdropBlurCount = 0;
        _liquidGlassCount = 0;
        _flutedGlassCount = 0;
        _viewportCompositeCount = 0;
        _commandCount = 0;
        _usesExtendedCommands = false;
        _hasThemeDependentBackdropGlass = false;
        ResetLightFrameCounters();
    }

    internal void EnsureExtendedCommands()
    {
        if (_usesExtendedCommands)
        {
            return;
        }

        _usesExtendedCommands = true;
        int needed = Math.Max(64, _batchCount + 8);
        if (_commands is null || _commands.Length < needed)
        {
            _commands = new WebGpuRenderCommand[needed];
        }

        _commandCount = 0;
        for (int i = 0; i < _batchCount; i++)
        {
            WebGpuDrawBatch batch = _batches[i];
            WebGpuRenderCommandKind kind = batch.StandaloneImageId == 0u
                ? WebGpuRenderCommandKind.PrimaryPrimitives
                : WebGpuRenderCommandKind.StandaloneImage;
            _commands[_commandCount++] = new WebGpuRenderCommand(kind, batch.FirstInstance, batch.InstanceCount, batch.StandaloneImageId);
        }
    }

    internal void PushRenderCommand(WebGpuRenderCommandKind kind, uint firstIndex, uint count, uint resourceId = 0u)
    {
        EnsureExtendedCommands();
        WebGpuRenderCommand[] cmds = _commands!;

        bool coalescible = kind is WebGpuRenderCommandKind.PrimaryPrimitives
            or WebGpuRenderCommandKind.StandaloneImage
            or WebGpuRenderCommandKind.ViewportTexture
            or WebGpuRenderCommandKind.FxCore
            or WebGpuRenderCommandKind.FxProcedural;
        if (coalescible && _commandCount > 0)
        {
            ref WebGpuRenderCommand last = ref cmds[_commandCount - 1];
            if (last.Kind == kind && last.ResourceId == resourceId && last.FirstIndex + last.Count == firstIndex)
            {
                last.Count += count;
                return;
            }
        }

        if (_commandCount == cmds.Length)
        {
            Array.Resize(ref _commands, cmds.Length * 2);
            cmds = _commands;
        }

        cmds[_commandCount++] = new WebGpuRenderCommand(kind, firstIndex, count, resourceId);
    }

    private static RenderCapabilities EffectiveCapabilities(in FramePacket packet) =>
        (packet.FrameFlags & FramePacketFlags.CapabilityMaskValid) != 0
            ? packet.CapabilityMask
            : RenderCapabilities.StandardGpu;

    private static bool IsTimeVaryingFxKind(GpuFxKind kind) =>
        kind is GpuFxKind.Shimmer or GpuFxKind.BorderBeam ||
        (kind >= GpuFxKind.LiquidMetal &&
         kind <= GpuFxKind.Sparkles &&
         kind != GpuFxKind.Halftone &&
         kind != GpuFxKind.Plastic);

    private static RenderCapabilities RequiredCapabilityForFxKind(GpuFxKind kind) => kind switch
    {
        GpuFxKind.LiquidGlass or GpuFxKind.FlutedGlass => RenderCapabilities.LiquidGlass,
        GpuFxKind.MeshGradient => RenderCapabilities.MeshGradient,
        GpuFxKind.DitherGrain => RenderCapabilities.DitherAndGrain,
        GpuFxKind.Shimmer or GpuFxKind.BorderBeam or GpuFxKind.RingGlow => RenderCapabilities.ShimmerAndBeam,
        >= GpuFxKind.LiquidMetal and <= GpuFxKind.Sparkles => RenderCapabilities.ProceduralFx,
        _ => RenderCapabilities.None,
    };

    private static void ComputeKawaseLevelsAndOffset(float sigmaPx, out uint levels, out float offset)
    {
        float s = MathF.Max(0f, float.IsFinite(sigmaPx) ? sigmaPx : 0f);
        if (s <= 0.01f)
        {
            levels = 0u;
            offset = 0f;
            return;
        }

        levels = s <= 4f ? 1u : (s <= 12f ? 2u : (s <= 32f ? 3u : 4u));
        float denom = 1u << (int)levels;
        offset = Math.Clamp(s / denom, 0.5f, 4f);
    }

    private static void ResolveColorTokenCpu(
        ColorToken token,
        in ThemePalette palette,
        out float r,
        out float g,
        out float b,
        out float a)
    {
        if (!token.IsLiteral && token.PaletteIndex < Ravia.ThemePalette.SlotCount)
        {
            ThemeColorRgba c = palette.GetColor((ThemeColorId)token.PaletteIndex);
            r = c.R;
            g = c.G;
            b = c.B;
            a = c.A;
            if ((token.LiteralRgba8 & ColorToken.ThemeAlphaScaleFlag) != 0u)
            {
                a *= (token.LiteralRgba8 & ColorToken.ThemeAlphaMask) / 255f;
            }

            return;
        }

        uint packed = token.LiteralRgba8;
        r = ((packed >> 24) & 0xFFu) / 255f;
        g = ((packed >> 16) & 0xFFu) / 255f;
        b = ((packed >> 8) & 0xFFu) / 255f;
        a = (packed & 0xFFu) / 255f;
    }

    private bool TryEmitBackdropFilterOrGlass(
        in FramePacket packet,
        in ThemePalette palette,
        uint nodeIndex,
        NodeEffectExt* nodeFx,
        float px,
        float py,
        float pw,
        float ph,
        float rTL,
        float rTR,
        float rBR,
        float rBL,
        float effectScale,
        in Transform2D world,
        bool useAffine,
        float clipX,
        float clipY,
        float clipW,
        float clipH,
        bool intersectsClip,
        uint roundedClipSlot,
        bool reducedTransparency,
        out ColorToken fallbackBg)
    {
        fallbackBg = default;
        if (nodeFx == null)
        {
            return false;
        }

        bool hasRequestedGlass = false;
        GpuFxDescriptor requestedGlass = default;
        if (nodeFx->FxDescriptorCount > 0 && packet.FxDescriptors != null)
        {
            uint fxEnd = Math.Min((uint)nodeFx->FxDescriptorStart + nodeFx->FxDescriptorCount, packet.FxDescriptorCount);
            for (uint i = nodeFx->FxDescriptorStart; i < fxEnd; i++)
            {
                GpuFxDescriptor d = packet.FxDescriptors[i];
                if (d.LayerMode == GpuFxLayerMode.Backdrop &&
                    d.Kind is GpuFxKind.LiquidGlass or GpuFxKind.FlutedGlass &&
                    float.IsFinite(d.Intensity) &&
                    d.Intensity > 1e-4f)
                {
                    hasRequestedGlass = true;
                    requestedGlass = d;
                    break;
                }
            }
        }

        float safeBlur = float.IsFinite(nodeFx->BackdropBlurPx) && nodeFx->BackdropBlurPx > 0f
            ? MathF.Min(nodeFx->BackdropBlurPx, NodeEffectExt.MaxBlurRadiusPx)
            : 0f;
        float safeSat = (nodeFx->Flags & NodeEffectFlags.HasBackdropSaturation) != 0 && float.IsFinite(nodeFx->BackdropSaturation)
            ? Math.Clamp(nodeFx->BackdropSaturation, 0f, NodeEffectExt.MaxBackdropSaturation)
            : 1f;
        bool isFallbackSolid = (nodeFx->Flags & NodeEffectFlags.BackdropFallbackSolid) != 0;
        bool isBackdropActive = (nodeFx->Flags & NodeEffectFlags.BackdropActive) != 0 || safeBlur > 0f;
        bool requestedBlur = isBackdropActive &&
            (safeBlur > 0f || MathF.Abs(safeSat - 1f) > 1e-4f || isFallbackSolid);

        if (!requestedBlur && !hasRequestedGlass)
        {
            return false;
        }

        _backdropSurfaceCount++;
        RenderCapabilities caps = EffectiveCapabilities(in packet);
        bool hasBlurCap = (caps & RenderCapabilities.BackdropBlur) != 0;
        bool hasGlassCap = (caps & RenderCapabilities.LiquidGlass) != 0;
        bool hasDitherCap = (caps & RenderCapabilities.DitherAndGrain) != 0;
        bool useSurfaceFallback = hasRequestedGlass && (requestedGlass.Flags & GpuFxFlags.ThemeAwareFallback) != 0;

        bool activeGlass = hasRequestedGlass && hasGlassCap;
        float rawBlurPx = hasBlurCap ? safeBlur * effectScale : 0f;
        float rawSat = hasBlurCap ? safeSat : 1f;

        bool highContrast = (packet.FrameFlags & FramePacketFlags.HighContrast) != 0;
        bool degrade = reducedTransparency || isFallbackSolid || (!hasBlurCap && !activeGlass);
        if (degrade)
        {
            _degradedBackdropCount++;
            fallbackBg = ResolveDegradedBackdropBackground(in *nodeFx, packet.Nodes[nodeIndex].Style.Background, useSurfaceFallback, highContrast);
            return fallbackBg.IsVisible;
        }

        if (rawBlurPx <= 0f && MathF.Abs(rawSat - 1f) <= 1e-4f && !activeGlass)
        {
            if (hasRequestedGlass)
            {
                _degradedBackdropCount++;
                fallbackBg = ResolveDegradedBackdropBackground(in *nodeFx, packet.Nodes[nodeIndex].Style.Background, useSurfaceFallback, highContrast);
                return fallbackBg.IsVisible;
            }

            return false;
        }

        if (!intersectsClip || pw <= 0f || ph <= 0f || _backdropBlurCount >= WebGpuBackdropBlurUpload.MaxBlurPassesPerFrame)
        {
            return false;
        }

        WebGpuBlurPassParams blurParams = WebGpuBlurPassParams.CreateDefault();
        blurParams.RectX = px;
        blurParams.RectY = py;
        blurParams.RectW = pw;
        blurParams.RectH = ph;
        blurParams.RadiusTL = rTL;
        blurParams.RadiusTR = rTR;
        blurParams.RadiusBR = rBR;
        blurParams.RadiusBL = rBL;
        blurParams.ClipMinX = clipX;
        blurParams.ClipMinY = clipY;
        blurParams.ClipMaxX = clipX + clipW;
        blurParams.ClipMaxY = clipY + clipH;

        ComputeInverseLinearMatrix(in world, useAffine, out blurParams.InvA, out blurParams.InvB, out blurParams.InvC, out blurParams.InvD);
        blurParams.Saturation = rawSat;
        blurParams.Opacity = Math.Clamp(world.Opacity, 0f, 1f);
        blurParams.AaScale = useAffine ? ComputeMinAxisScale(in world) : 1f;
        blurParams.ViewportWidthPx = _viewport.ViewportWidthPx;
        blurParams.ViewportHeightPx = _viewport.ViewportHeightPx;
        blurParams.RoundedClipSlotF32 = roundedClipSlot;
        blurParams.DpiScale = MathF.Max(effectScale, 0.5f);
        blurParams.MaxRgb = 1f;

        ColorToken rimToken = ColorToken.Transparent;
        if (activeGlass)
        {
            GpuFxFlags gFlags = requestedGlass.Flags;
            if (!hasDitherCap)
            {
                gFlags &= ~(GpuFxFlags.Dither | GpuFxFlags.Grain);
            }

            float gIntensity = Math.Clamp(requestedGlass.Intensity, 0f, GpuFxDescriptor.MaxIntensity);
            float p0 = requestedGlass.Kind == GpuFxKind.LiquidGlass
                ? SanitizeNonNeg(requestedGlass.Param0) * effectScale
                : MathF.Max(1f, SanitizeNonNeg(requestedGlass.Param0));
            float p1 = float.IsFinite(requestedGlass.Param1) ? Math.Clamp(requestedGlass.Param1, 0f, 2f) : 0f;
            float p2 = float.IsFinite(requestedGlass.Param2) ? requestedGlass.Param2 : 0f;
            float p3 = float.IsFinite(requestedGlass.Param3) ? Math.Clamp(requestedGlass.Param3, 0f, 2f) : 0f;
            float seed = float.IsFinite(requestedGlass.Seed) ? requestedGlass.Seed : 0f;
            float grain = (gFlags & GpuFxFlags.Grain) != 0 ? Math.Clamp(seed, 0f, 1f) : 0f;

            blurParams.GlassKind = (byte)requestedGlass.Kind;
            blurParams.GlassFlags = (ushort)gFlags;
            blurParams.GlassIntensity = gIntensity;
            blurParams.GrainStrength = grain;
            blurParams.GlassParam0 = p0;
            blurParams.GlassParam1 = p1;
            blurParams.GlassParam2 = p2;
            blurParams.GlassParam3 = p3;
            blurParams.DitherEnabled = (gFlags & GpuFxFlags.Dither) != 0 ? 1f : 0f;
            blurParams.Seed = seed;

            rimToken = requestedGlass.Color0;
            ResolveColorTokenCpu(rimToken, in palette, out blurParams.RimColorR, out blurParams.RimColorG, out blurParams.RimColorB, out blurParams.RimColorA);
            if (!rimToken.IsLiteral && rimToken.IsVisible)
            {
                _hasThemeDependentBackdropGlass = true;
            }

            if (requestedGlass.Kind == GpuFxKind.LiquidGlass)
            {
                _liquidGlassCount++;
            }
            else
            {
                _flutedGlassCount++;
            }
        }

        ComputeKawaseLevelsAndOffset(rawBlurPx, out uint levels, out float kawaseOffset);
        _backdropBlurs ??= new WebGpuBackdropBlurUpload[WebGpuBackdropBlurUpload.MaxBlurPassesPerFrame];
        _backdropRimTokens ??= new ColorToken[WebGpuBackdropBlurUpload.MaxBlurPassesPerFrame];

        int slot = _backdropBlurCount++;
        _backdropBlurs[slot] = new WebGpuBackdropBlurUpload
        {
            Params = blurParams,
            BlurPx = rawBlurPx,
            KawaseLevels = levels,
            KawaseOffset = kawaseOffset,
            Flags = 0u,
        };
        _backdropRimTokens[slot] = rimToken;

        PushRenderCommand(WebGpuRenderCommandKind.BackdropBlurSegment, (uint)slot, 1u);
        return false;
    }

    private void EmitNodeInnerShadows(
        in FramePacket packet,
        NodeEffectExt* nodeFx,
        float px,
        float py,
        float pw,
        float ph,
        float rTL,
        float rTR,
        float rBR,
        float rBL,
        float bTop,
        float bRight,
        float bBottom,
        float bLeft,
        float effectScale,
        float clipX,
        float clipY,
        float clipW,
        float clipH,
        bool intersectsClip,
        uint roundedClipSlot,
        uint packedFx)
    {
        if (nodeFx == null || nodeFx->InnerShadowCount == 0 || packet.InnerShadows == null)
        {
            return;
        }

        if ((EffectiveCapabilities(in packet) & RenderCapabilities.InnerShadow) == 0)
        {
            return;
        }

        if (!intersectsClip)
        {
            return;
        }

        float bt = MathF.Max(0f, bTop);
        float br = MathF.Max(0f, bRight);
        float bb = MathF.Max(0f, bBottom);
        float bl = MathF.Max(0f, bLeft);
        float insetW = pw - bl - br;
        float insetH = ph - bt - bb;
        if (insetW <= 0.5f || insetH <= 0.5f)
        {
            return;
        }

        ComputeInnerRadiiPerSide(rTL, rTR, rBR, rBL, bt, br, bb, bl, out float irTL, out float irTR, out float irBR, out float irBL);
        uint end = Math.Min((uint)nodeFx->InnerShadowStart + nodeFx->InnerShadowCount, packet.InnerShadowCount);
        for (uint i = nodeFx->InnerShadowStart; i < end; i++)
        {
            InnerShadow sh = packet.InnerShadows[i];
            float ox = float.IsFinite(sh.OffsetX) ? sh.OffsetX : 0f;
            float oy = float.IsFinite(sh.OffsetY) ? sh.OffsetY : 0f;
            float blur = SanitizeNonNeg(sh.BlurPx);
            float spread = float.IsFinite(sh.SpreadPx) ? sh.SpreadPx : 0f;
            bool hasGeom = blur > 0f || MathF.Abs(spread) > 0f || MathF.Abs(ox) > 0f || MathF.Abs(oy) > 0f;
            if (!hasGeom || !sh.Color.IsVisible)
            {
                continue;
            }

            EmitInstance(new WebGpuPrimitiveInstance
            {
                RectX = px + bl,
                RectY = py + bt,
                RectWidth = insetW,
                RectHeight = insetH,
                RadiiOrUv0 = irTL,
                RadiiOrUv1 = irTR,
                RadiiOrUv2 = irBR,
                RadiiOrUv3 = irBL,
                ClipX = clipX,
                ClipY = clipY,
                ClipWidth = clipW,
                ClipHeight = clipH,
                Param0 = ox * effectScale,
                Param1 = oy * effectScale,
                Param2 = blur * effectScale,
                Param3 = spread * effectScale,
                PackedMeta = WebGpuPrimitiveInstance.PackMetaWithClip(
                    WebGpuPrimitiveInstance.KindInnerShadow,
                    PaletteSlot(sh.Color),
                    WebGpuPrimitiveInstance.LiteralPaletteSentinel,
                    tierOrGradSlot: 0u,
                    roundedClipSlot: roundedClipSlot),
                PackedFillColor = sh.Color.LiteralRgba8,
                PackedEffects = packedFx,
            }, standaloneImageId: 0u);
            _innerShadowInstanceCount++;
        }
    }

    private void EmitNodeFxLayer(
        in FramePacket packet,
        uint nodeIndex,
        NodeEffectExt* nodeFx,
        GpuFxLayerMode targetLayer,
        float px,
        float py,
        float pw,
        float ph,
        float rTL,
        float rTR,
        float rBR,
        float rBL,
        float effectScale,
        float clipX,
        float clipY,
        float clipW,
        float clipH,
        bool intersectsClip,
        uint roundedClipSlot,
        uint packedFx)
    {
        if (pw <= 0f || ph <= 0f || nodeFx == null || nodeFx->FxDescriptorCount == 0 || packet.FxDescriptors == null)
        {
            return;
        }

        RenderCapabilities caps = EffectiveCapabilities(in packet);
        bool freezeTime = (packet.FrameFlags & (FramePacketFlags.ReducedMotion | FramePacketFlags.LowPowerMode)) != 0;
        bool hasDitherCap = (caps & RenderCapabilities.DitherAndGrain) != 0;
        bool nodeHasBaseBg = packet.Nodes[nodeIndex].Style.Background.IsVisible;

        uint fxEnd = Math.Min((uint)nodeFx->FxDescriptorStart + nodeFx->FxDescriptorCount, packet.FxDescriptorCount);
        for (uint i = nodeFx->FxDescriptorStart; i < fxEnd; i++)
        {
            GpuFxDescriptor desc = packet.FxDescriptors[i];
            if (desc.LayerMode != targetLayer || desc.Kind is GpuFxKind.LiquidGlass or GpuFxKind.FlutedGlass)
            {
                continue;
            }

            RenderCapabilities reqCap = RequiredCapabilityForFxKind(desc.Kind);
            if (reqCap == RenderCapabilities.None)
            {
                continue;
            }

            if ((caps & reqCap) == 0)
            {
                if (targetLayer == GpuFxLayerMode.Fill &&
                    (desc.Flags & GpuFxFlags.ThemeAwareFallback) != 0 &&
                    !nodeHasBaseBg &&
                    intersectsClip)
                {
                    ColorToken fallback = desc.Color0.IsVisible
                        ? desc.Color0
                        : ColorToken.FromThemeSlot(ThemeColorIdSurface);
                    EmitQuadChrome(
                        px, py, pw, ph, rTL, rTR, rBR, rBL,
                        fallback,
                        ColorToken.Transparent,
                        gradientSlot: 0u,
                        0f, 0f, 0f, 0f,
                        isAsymmetric: false,
                        clipX, clipY, clipW, clipH,
                        roundedClipSlot,
                        packedFx);
                }

                continue;
            }

            bool isOuterFx = desc.Kind is GpuFxKind.RingGlow or GpuFxKind.BorderBeam;
            if (!intersectsClip && !isOuterFx)
            {
                continue;
            }

            float intensity = float.IsFinite(desc.Intensity)
                ? Math.Clamp(desc.Intensity, 0f, GpuFxDescriptor.MaxIntensity)
                : 0f;
            if (intensity <= 1e-4f)
            {
                continue;
            }

            GpuFxFlags flags = desc.Flags;
            if (!hasDitherCap)
            {
                flags &= ~(GpuFxFlags.Dither | GpuFxFlags.Grain);
            }

            float rawTime = float.IsFinite(desc.TimeSeconds) ? desc.TimeSeconds : 0f;
            float effTime = freezeTime && ((flags & GpuFxFlags.TimeAnimated) != 0 || IsTimeVaryingFxKind(desc.Kind))
                ? 0f
                : rawTime;
            float seed = float.IsFinite(desc.Seed) ? desc.Seed : 0f;

            ScaleFxParams(in desc, effectScale, out float p0, out float p1, out float p2, out float p3);
            uint palTags = (PaletteSlot(desc.Color0) & 0x7Fu)
                | ((PaletteSlot(desc.Color1) & 0x7Fu) << 8)
                | ((PaletteSlot(desc.Color2) & 0x7Fu) << 16)
                | ((PaletteSlot(desc.Color3) & 0x7Fu) << 24);
            uint meta0 = (uint)desc.Kind | ((uint)desc.LayerMode << 8) | ((uint)flags << 16);

            _fxInstances ??= new WebGpuFxInstance[64];
            if (_fxInstanceCount == _fxInstances.Length)
            {
                Array.Resize(ref _fxInstances, _fxInstances.Length * 2);
            }

            uint idx = (uint)_fxInstanceCount;
            _fxInstances[_fxInstanceCount++] = new WebGpuFxInstance
            {
                RectX = px,
                RectY = py,
                RectWidth = pw,
                RectHeight = ph,
                RadiusTL = rTL,
                RadiusTR = rTR,
                RadiusBR = rBR,
                RadiusBL = rBL,
                ClipMinX = clipX,
                ClipMinY = clipY,
                ClipMaxX = clipX + clipW,
                ClipMaxY = clipY + clipH,
                TimeSeconds = effTime,
                Seed = seed,
                Intensity = intensity,
                EffectScale = effectScale,
                Param0 = p0,
                Param1 = p1,
                Param2 = p2,
                Param3 = p3,
                Meta0 = meta0,
                PackedFx = packedFx,
                RoundedClipSlot = roundedClipSlot,
                PaletteTags = palTags,
                ColorLit0 = desc.Color0.LiteralRgba8,
                ColorLit1 = desc.Color1.LiteralRgba8,
                ColorLit2 = desc.Color2.LiteralRgba8,
                ColorLit3 = desc.Color3.LiteralRgba8,
            };

            if (desc.Kind >= GpuFxKind.LiquidMetal)
            {
                _fxProceduralInstanceCount++;
                PushRenderCommand(WebGpuRenderCommandKind.FxProcedural, idx, 1u);
            }
            else
            {
                _fxCoreInstanceCount++;
                PushRenderCommand(WebGpuRenderCommandKind.FxCore, idx, 1u);
            }
        }
    }

    private void EmitViewportNode(
        ElementNode* node,
        float px,
        float py,
        float pw,
        float ph,
        float rTL,
        float rTR,
        float rBR,
        float rBL,
        float bTop,
        float bRight,
        float bBottom,
        float bLeft,
        float clipX,
        float clipY,
        float clipW,
        float clipH,
        bool useAffine,
        uint roundedClipSlot,
        uint packedFx)
    {
        if (node->Kind != ElementKind.GpuViewport || !node->ViewportHandle.IsValid || _activeViewportBackend is null)
        {
            return;
        }

        if (!_activeViewportBackend.TryResolveViewportMeta(
                node->ViewportHandle,
                out GpuViewportFlags flags,
                out uint texW,
                out uint texH) ||
            texW == 0 ||
            texH == 0)
        {
            return;
        }

        float bt = MathF.Max(0f, bTop);
        float br = MathF.Max(0f, bRight);
        float bb = MathF.Max(0f, bBottom);
        float bl = MathF.Max(0f, bLeft);
        float contentW = pw - bl - br;
        float contentH = ph - bt - bb;
        if (contentW <= 0.5f || contentH <= 0.5f)
        {
            return;
        }

        float contentX = px + bl;
        float contentY = py + bt;
        ComputeInnerRadiiPerSide(rTL, rTR, rBR, rBL, bt, br, bb, bl, out float irTL, out float irTR, out float irBR, out float irBL);

        float drawX = contentX;
        float drawY = contentY;
        float drawW = contentW;
        float drawH = contentH;
        float u0 = 0f;
        float u1 = 1f;
        float v0 = (flags & GpuViewportFlags.FlipY) != 0 ? 1f : 0f;
        float v1 = (flags & GpuViewportFlags.FlipY) != 0 ? 0f : 1f;

        if ((flags & GpuViewportFlags.PixelCentered) != 0 && !useAffine)
        {
            float fw = texW;
            float fh = texH;
            if (fw < contentW)
            {
                drawX = contentX + ((contentW - fw) * 0.5f);
                drawW = fw;
            }
            else if (fw > contentW)
            {
                float pad = (fw - contentW) * 0.5f / fw;
                u0 = pad;
                u1 = 1f - pad;
            }

            if (fh < contentH)
            {
                drawY = contentY + ((contentH - fh) * 0.5f);
                drawH = fh;
            }
            else if (fh > contentH)
            {
                float pad = (fh - contentH) * 0.5f / fh;
                if ((flags & GpuViewportFlags.FlipY) != 0)
                {
                    v0 = 1f - pad;
                    v1 = pad;
                }
                else
                {
                    v0 = pad;
                    v1 = 1f - pad;
                }
            }
        }

        uint texTier = (flags & GpuViewportFlags.PremultipliedAlpha) != 0 ? 2u : 1u;
        EnsureExtendedCommands();
        if (_instanceCount == _instances.Length)
        {
            Array.Resize(ref _instances, _instances.Length * 2);
        }

        uint instIdx = (uint)_instanceCount;
        _instances[_instanceCount++] = new WebGpuPrimitiveInstance
        {
            RectX = drawX,
            RectY = drawY,
            RectWidth = drawW,
            RectHeight = drawH,
            RadiiOrUv0 = u0,
            RadiiOrUv1 = v0,
            RadiiOrUv2 = u1,
            RadiiOrUv3 = v1,
            ClipX = clipX,
            ClipY = clipY,
            ClipWidth = clipW,
            ClipHeight = clipH,
            Param0 = irTL,
            Param1 = irTR,
            Param2 = irBR,
            Param3 = irBL,
            PackedMeta = WebGpuPrimitiveInstance.PackMetaWithClip(
                WebGpuPrimitiveInstance.KindImage,
                WebGpuPrimitiveInstance.LiteralPaletteSentinel,
                WebGpuPrimitiveInstance.LiteralPaletteSentinel,
                tierOrGradSlot: texTier,
                roundedClipSlot: roundedClipSlot),
            PackedFillColor = 0xFFFFFFFFu,
            PackedEffects = packedFx,
        };

        PushRenderCommand(WebGpuRenderCommandKind.ViewportTexture, instIdx, 1u, node->ViewportHandle.Id);
        _viewportCompositeCount++;
    }

    private static void ScaleFxParams(
        in GpuFxDescriptor desc,
        float effectScale,
        out float p0,
        out float p1,
        out float p2,
        out float p3)
    {
        p0 = float.IsFinite(desc.Param0) ? desc.Param0 : 0f;
        p1 = float.IsFinite(desc.Param1) ? desc.Param1 : 0f;
        p2 = float.IsFinite(desc.Param2) ? desc.Param2 : 0f;
        p3 = float.IsFinite(desc.Param3) ? desc.Param3 : 0f;

        switch (desc.Kind)
        {
            case GpuFxKind.DitherGrain:
            case GpuFxKind.NeonHeatGlow:
                if (p1 > 0f)
                {
                    p1 *= effectScale;
                }

                break;

            case GpuFxKind.BorderBeam:
                if (p0 > 0f)
                {
                    p0 *= effectScale;
                }

                if (p3 > 0f)
                {
                    p3 *= effectScale;
                }

                break;

            case GpuFxKind.RingGlow:
            case GpuFxKind.Halftone:
            case GpuFxKind.Plastic:
                if (p0 > 0f)
                {
                    p0 *= effectScale;
                }

                break;
        }
    }

    private static float SanitizeNonNeg(float v) => float.IsFinite(v) && v > 0f ? v : 0f;
}
