namespace Ravia.WebGpu;

public sealed unsafe partial class WebGpuInstanceEmitter
{
    private const ushort LowPowerMaxLightSteps = 8;

    private WebGpuLightSceneUniform[]? _lightScenes;
    private int _lightSceneCount;
    private int _lightDrawCount;

    /// <summary>Contiguous span of 4,736-byte scoped <c>&lt;LightScene&gt;</c> uniform payloads emitted in the active frame.</summary>
    public ReadOnlySpan<WebGpuLightSceneUniform> LightScenes =>
        _lightScenes is not null && _lightSceneCount > 0
            ? _lightScenes.AsSpan(0, _lightSceneCount)
            : ReadOnlySpan<WebGpuLightSceneUniform>.Empty;

    /// <summary>Number of active <c>&lt;LightScene&gt;</c> uniform slots emitted in the active frame.</summary>
    public int LightSceneCount => _lightSceneCount;

    /// <summary>Total number of <c>&lt;LightScene&gt;</c> floor and specular draw passes emitted in the active frame.</summary>
    public int LightDrawCount => _lightDrawCount;

    private void ResetLightFrameCounters()
    {
        _lightSceneCount = 0;
        _lightDrawCount = 0;
    }

    private int MaybeEmitLightSceneFloor(
        in FramePacket packet,
        uint nodeIndex,
        NodeEffectExt* nodeFx,
        in LayoutBox sceneBox,
        float px,
        float py,
        float pw,
        float ph,
        float rTL,
        float rTR,
        float rBR,
        float rBL,
        float clipX,
        float clipY,
        float clipW,
        float clipH,
        in Transform2D world,
        bool useAffine,
        float dpi,
        uint roundedClipSlot)
    {
        if (nodeFx == null || nodeFx->LightSceneIndex == 0 || packet.LightScenes == null)
        {
            return -1;
        }

        if ((EffectiveCapabilities(in packet) & RenderCapabilities.SdfLighting) == 0)
        {
            return -1;
        }

        if (_lightSceneCount >= WebGpuLightSceneUniform.MaxScenesPerFrame)
        {
            return -1;
        }

        uint sceneIdx = (uint)nodeFx->LightSceneIndex - 1u;
        if (sceneIdx >= packet.LightSceneCount)
        {
            return -1;
        }

        ref readonly LightSceneDesc scene = ref packet.LightScenes[sceneIdx];
        if (scene.LightCount == 0 && (!float.IsFinite(scene.AmbientIntensity) || scene.AmbientIntensity <= 1e-4f))
        {
            return -1;
        }

        if (clipW <= 0f || clipH <= 0f)
        {
            return -1;
        }

        ComputePhysicalAabb(in world, in sceneBox, dpi, px, py, pw, ph, out float aabbMinX, out float aabbMinY, out float aabbMaxX, out float aabbMaxY);
        float clipMinX = clipX;
        float clipMinY = clipY;
        float clipMaxX = clipX + clipW;
        float clipMaxY = clipY + clipH;

        float quadMinX = clipMinX;
        float quadMinY = clipMinY;
        float quadMaxX = clipMaxX;
        float quadMaxY = clipMaxY;
        if ((scene.Flags & LightSceneFlags.ClipToSceneBounds) != 0)
        {
            quadMinX = MathF.Max(clipMinX, aabbMinX - 1f);
            quadMinY = MathF.Max(clipMinY, aabbMinY - 1f);
            quadMaxX = MathF.Min(clipMaxX, aabbMaxX + 1f);
            quadMaxY = MathF.Min(clipMaxY, aabbMaxY + 1f);
        }

        if (quadMaxX <= quadMinX || quadMaxY <= quadMinY)
        {
            return -1;
        }

        _lightScenes ??= new WebGpuLightSceneUniform[WebGpuLightSceneUniform.MaxScenesPerFrame];
        int slot = _lightSceneCount++;
        BuildLightSceneUniform(
            in packet,
            nodeIndex,
            in scene,
            in sceneBox,
            px, py, pw, ph,
            rTL, rTR, rBR, rBL,
            clipMinX, clipMinY, clipMaxX, clipMaxY,
            quadMinX, quadMinY, quadMaxX, quadMaxY,
            in world,
            useAffine,
            dpi,
            roundedClipSlot,
            out _lightScenes[slot]);

        PushRenderCommand(WebGpuRenderCommandKind.LightSceneFloor, (uint)slot, 1u);
        _lightDrawCount++;
        return (scene.Flags & LightSceneFlags.EnableSpecular) != 0 ? slot : -1;
    }

    private void EmitLightSceneSpecular(int sceneSlot)
    {
        if (sceneSlot < 0)
        {
            return;
        }

        PushRenderCommand(WebGpuRenderCommandKind.LightSceneSpecular, (uint)sceneSlot, 1u);
        _lightDrawCount++;
    }

    private static void BuildLightSceneUniform(
        in FramePacket packet,
        uint nodeIndex,
        in LightSceneDesc scene,
        in LayoutBox sceneBox,
        float px,
        float py,
        float pw,
        float ph,
        float rTL,
        float rTR,
        float rBR,
        float rBL,
        float clipMinX,
        float clipMinY,
        float clipMaxX,
        float clipMaxY,
        float quadMinX,
        float quadMinY,
        float quadMaxX,
        float quadMaxY,
        in Transform2D world,
        bool useAffine,
        float dpi,
        uint roundedClipSlot,
        out WebGpuLightSceneUniform uniform)
    {
        uniform = default;
        float uniformScale = MathF.Min(world.ScaleX, world.ScaleY);
        float effectScale = useAffine ? dpi : dpi * uniformScale;
        ComputeInverseLinearMatrix(in world, useAffine, out float invA, out float invB, out float invC, out float invD);
        float aaScale = useAffine ? ComputeMinAxisScale(in world) : 1f;

        ushort rawSteps = scene.MaxSteps == 0
            ? LightSceneDesc.DefaultTraceSteps
            : Math.Min(scene.MaxSteps, LightSceneDesc.MaxTraceSteps);
        bool lowPower = (packet.FrameFlags & FramePacketFlags.LowPowerMode) != 0;
        ushort effSteps = lowPower ? Math.Min(rawSteps, LowPowerMaxLightSteps) : rawSteps;

        float elevScale = float.IsFinite(scene.ElevationScale) && scene.ElevationScale >= 0f ? scene.ElevationScale : 1f;
        uniform.SceneRectX = px;
        uniform.SceneRectY = py;
        uniform.SceneRectW = pw;
        uniform.SceneRectH = ph;
        uniform.RadiusTL = rTL;
        uniform.RadiusTR = rTR;
        uniform.RadiusBR = rBR;
        uniform.RadiusBL = rBL;
        uniform.ClipMinX = clipMinX;
        uniform.ClipMinY = clipMinY;
        uniform.ClipMaxX = clipMaxX;
        uniform.ClipMaxY = clipMaxY;
        uniform.InvA = invA;
        uniform.InvB = invB;
        uniform.InvC = invC;
        uniform.InvD = invD;
        uniform.AmbientPaletteTag = PaletteSlot(scene.AmbientColor);
        uniform.AmbientLiteralRgba8 = scene.AmbientColor.LiteralRgba8;
        uniform.AmbientIntensity = float.IsFinite(scene.AmbientIntensity) ? Math.Clamp(scene.AmbientIntensity, 0f, 2f) : 0f;
        uniform.ShadowSoftness = float.IsFinite(scene.ShadowSoftness) && scene.ShadowSoftness > 0f ? scene.ShadowSoftness : 8f;
        uniform.MaxSteps = effSteps;
        uniform.FlagsF32 = (ushort)scene.Flags;
        uniform.ElevationScale = elevScale;
        uniform.Opacity = Math.Clamp(world.Opacity, 0f, 1f);
        uniform.RoundedClipSlotF32 = roundedClipSlot;
        uniform.AaScale = aaScale;
        uniform.QuadMinX = quadMinX;
        uniform.QuadMinY = quadMinY;
        uniform.QuadMaxX = quadMaxX;
        uniform.QuadMaxY = quadMaxY;

        int lightCount = 0;
        if (packet.LightSources != null && scene.LightCount > 0)
        {
            uint end = Math.Min((uint)scene.LightStart + scene.LightCount, packet.LightSourceCount);
            for (uint i = scene.LightStart; i < end && lightCount < WebGpuLightSceneUniform.MaxLights; i++)
            {
                LightSource src = packet.LightSources[i];
                float lx = float.IsFinite(src.X) ? src.X : 0f;
                float ly = float.IsFinite(src.Y) ? src.Y : 0f;
                float lpx;
                float lpy;
                if ((src.Flags & LightSourceFlags.SceneLocalCoords) != 0)
                {
                    world.TransformPoint(sceneBox.X + lx, sceneBox.Y + ly, out float tx, out float ty);
                    lpx = tx * dpi;
                    lpy = ty * dpi;
                }
                else
                {
                    lpx = lx * dpi;
                    lpy = ly * dpi;
                }

                float dx = float.IsFinite(src.DirX) ? src.DirX : 0f;
                float dy = float.IsFinite(src.DirY) ? src.DirY : 0f;
                float tdx = (src.Flags & LightSourceFlags.SceneLocalCoords) != 0 ? (world.A * dx) + (world.B * dy) : dx;
                float tdy = (src.Flags & LightSourceFlags.SceneLocalCoords) != 0 ? (world.C * dx) + (world.D * dy) : dy;

                WebGpuLightSource packed = new()
                {
                    PosX = lpx,
                    PosY = lpy,
                    PosZ = MathF.Max(1f, SanitizeNonNeg(src.Z)) * effectScale,
                    RadiusPx = MathF.Max(1f, SanitizeNonNeg(src.Radius)) * effectScale,
                    DirX = tdx,
                    DirY = tdy,
                    ConeCosOuter = float.IsFinite(src.ConeCosOuter) ? Math.Clamp(src.ConeCosOuter, -1f, 0.998f) : -1f,
                    Falloff = float.IsFinite(src.Falloff) && src.Falloff > 0f ? src.Falloff : 2f,
                    PaletteTag = PaletteSlot(src.Color),
                    LiteralRgba8 = src.Color.LiteralRgba8,
                    Kind = (uint)src.Kind,
                    Flags = (uint)src.Flags,
                    Intensity = float.IsFinite(src.Intensity) ? Math.Clamp(src.Intensity, 0f, 16f) : 0f,
                };
                uniform.SetLight(lightCount++, in packed);
            }
        }

        uniform.LightCount = (uint)lightCount;

        int occCount = 0;
        ReadOnlySpan<VisualEffect> vfxSpan = packet.VisualEffects != null && packet.VisualEffectCount > 0
            ? new ReadOnlySpan<VisualEffect>(packet.VisualEffects, (int)packet.VisualEffectCount)
            : ReadOnlySpan<VisualEffect>.Empty;

        if (packet.LightOccluders != null && scene.OccluderCount > 0)
        {
            uint end = Math.Min((uint)scene.OccluderStart + scene.OccluderCount, packet.LightOccluderCount);
            for (uint i = scene.OccluderStart; i < end && occCount < WebGpuLightSceneUniform.MaxOccluders; i++)
            {
                LightOccluder occ = packet.LightOccluders[i];
                float op = float.IsFinite(occ.Opacity) ? Math.Clamp(occ.Opacity, 0f, 1f) : 1f;
                if (op <= 0.001f)
                {
                    continue;
                }

                float elevPx = SanitizeNonNeg(occ.Elevation) * elevScale * effectScale;
                if (occ.TargetNodeIndex == ElementNode.NoneIndex)
                {
                    float wLog = SanitizeNonNeg(occ.Width);
                    float hLog = SanitizeNonNeg(occ.Height);
                    if (wLog <= 0f || hLog <= 0f)
                    {
                        continue;
                    }

                    float ox = float.IsFinite(occ.X) ? occ.X : 0f;
                    float oy = float.IsFinite(occ.Y) ? occ.Y : 0f;
                    world.TransformPoint(sceneBox.X + ox + (wLog * 0.5f), sceneBox.Y + oy + (hLog * 0.5f), out float cx, out float cy);
                    WebGpuLightOccluder packed = new()
                    {
                        CenterX = cx * dpi,
                        CenterY = cy * dpi,
                        HalfWidth = wLog * 0.5f * dpi * world.ScaleX,
                        HalfHeight = hLog * 0.5f * dpi * world.ScaleY,
                        CornerRadiusPx = SanitizeNonNeg(occ.CornerRadius) * effectScale,
                        ElevationPx = elevPx,
                        Opacity = op,
                    };
                    uniform.SetOccluder(occCount++, in packed);
                }
                else if (occ.TargetNodeIndex < packet.NodeCount)
                {
                    ElementNode* target = packet.Nodes + occ.TargetNodeIndex;
                    if ((target->Style.Flags & StyleFlags.DisplayNone) != 0)
                    {
                        continue;
                    }

                    Transform2D targetWorld = ResolveNodeWorldTransform(in packet, occ.TargetNodeIndex, vfxSpan);
                    LayoutBox targetBox = packet.LayoutBoxesOut[occ.TargetNodeIndex];
                    bool snap = (target->Style.Flags & StyleFlags.ActiveMotionNoSnap) == 0 && targetWorld.IsGeometricIdentity;
                    WebGpuImageFit.MapPhysicalRectForGpu(in targetWorld, targetBox.X, targetBox.Y, targetBox.Width, targetBox.Height, dpi, snap, useAffine: false, out float tpx, out float tpy, out float tpw, out float tph);
                    ComputePhysicalAabb(in targetWorld, in targetBox, dpi, tpx, tpy, tpw, tph, out float minX, out float minY, out float maxX, out float maxY);
                    float w = MathF.Max(0f, maxX - minX);
                    float h = MathF.Max(0f, maxY - minY);
                    if (w > 0.5f && h > 0.5f)
                    {
                        float r = AverageCornerRadius(in target->Style.BorderRadius) * dpi * MathF.Min(targetWorld.ScaleX, targetWorld.ScaleY);
                        WebGpuLightOccluder packed = new()
                        {
                            CenterX = minX + (w * 0.5f),
                            CenterY = minY + (h * 0.5f),
                            HalfWidth = w * 0.5f,
                            HalfHeight = h * 0.5f,
                            CornerRadiusPx = r,
                            ElevationPx = elevPx,
                            Opacity = op,
                        };
                        uniform.SetOccluder(occCount++, in packed);
                    }
                }
            }
        }

        if ((scene.Flags & LightSceneFlags.AutoCollectChildOccluders) != 0 &&
            occCount < WebGpuLightSceneUniform.MaxOccluders)
        {
            // Match native light_pass.rs: descendant occluder opacity starts at 1.0 (scene opacity applies globally in WGSL).
            Transform2D sceneOrigin = new(world.A, world.B, world.C, world.D, world.TranslateX, world.TranslateY, 1f);
            CollectDescendantOccluders(
                in packet,
                vfxSpan,
                nodeIndex,
                in sceneOrigin,
                dpi,
                defaultElevPx: 8f * elevScale * effectScale,
                ref uniform,
                ref occCount);
        }

        uniform.OccluderCount = (uint)occCount;
    }

    private static void CollectDescendantOccluders(
        in FramePacket packet,
        ReadOnlySpan<VisualEffect> vfxSpan,
        uint parentIdx,
        in Transform2D parentTransform,
        float dpi,
        float defaultElevPx,
        ref WebGpuLightSceneUniform uniform,
        ref int occCount)
    {
        uint child = packet.Nodes[parentIdx].FirstChildIndex;
        int guard = 0;
        while (child != ElementNode.NoneIndex &&
               child < packet.NodeCount &&
               occCount < WebGpuLightSceneUniform.MaxOccluders &&
               guard++ < FrameArena.MaxNodes)
        {
            ElementNode* node = packet.Nodes + child;
            uint nextSibling = node->NextSiblingIndex;

            if ((node->Style.Flags & (StyleFlags.DisplayNone | StyleFlags.OverlayPortal)) != 0 ||
                IsNodeHeroOverlay(in packet, child))
            {
                child = nextSibling;
                continue;
            }

            LayoutBox lbox = packet.LayoutBoxesOut[child];
            Transform2D childWorld = parentTransform.ComposeNode(in *node, in lbox, vfxSpan);
            if (childWorld.IsInvisible || childWorld.IsCollapsed)
            {
                child = nextSibling;
                continue;
            }

            bool hasGrad = NodeHasGradient(in packet, child);
            bool isVisibleBox = node->Kind != ElementKind.Text &&
                (node->Style.Background.IsVisible ||
                 (node->Style.BorderWidth > 0f && node->Style.BorderColor.IsVisible) ||
                 hasGrad);

            if (isVisibleBox)
            {
                bool snap = (node->Style.Flags & StyleFlags.ActiveMotionNoSnap) == 0 && childWorld.IsGeometricIdentity;
                WebGpuImageFit.MapPhysicalRectForGpu(in childWorld, lbox.X, lbox.Y, lbox.Width, lbox.Height, dpi, snap, useAffine: false, out float cpx, out float cpy, out float cpw, out float cph);
                ComputePhysicalAabb(in childWorld, in lbox, dpi, cpx, cpy, cpw, cph, out float minX, out float minY, out float maxX, out float maxY);
                float w = MathF.Max(0f, maxX - minX);
                float h = MathF.Max(0f, maxY - minY);
                if (w > 0.5f && h > 0.5f)
                {
                    float r = AverageCornerRadius(in node->Style.BorderRadius) * dpi * MathF.Min(childWorld.ScaleX, childWorld.ScaleY);
                    float occOpacity = ComputeAutoOccluderOpacity(in packet, child, node, hasGrad, childWorld.Opacity);
                    WebGpuLightOccluder packed = new()
                    {
                        CenterX = minX + (w * 0.5f),
                        CenterY = minY + (h * 0.5f),
                        HalfWidth = w * 0.5f,
                        HalfHeight = h * 0.5f,
                        CornerRadiusPx = r,
                        ElevationPx = defaultElevPx,
                        Opacity = occOpacity,
                    };
                    uniform.SetOccluder(occCount++, in packed);
                }
            }

            if (node->FirstChildIndex != ElementNode.NoneIndex && occCount < WebGpuLightSceneUniform.MaxOccluders)
            {
                CollectDescendantOccluders(in packet, vfxSpan, child, in childWorld, dpi, defaultElevPx, ref uniform, ref occCount);
            }

            child = nextSibling;
        }
    }

    private static float ComputeAutoOccluderOpacity(
        in FramePacket packet,
        uint nodeIdx,
        ElementNode* node,
        bool hasGradient,
        float childOpacity)
    {
        float baseOp = Math.Clamp(childOpacity, 0f, 1f);
        bool hasBackdropGlass = false;
        bool hasFillFx = false;

        if (packet.NodeEffectIndices != null && packet.NodeEffects != null)
        {
            ushort fxIdx = packet.NodeEffectIndices[nodeIdx];
            if (fxIdx > 0 && fxIdx <= packet.NodeEffectCount)
            {
                NodeEffectExt* fx = packet.NodeEffects + (fxIdx - 1);
                if (float.IsFinite(fx->BackdropBlurPx) && fx->BackdropBlurPx > 0f)
                {
                    hasBackdropGlass = true;
                }

                if (fx->FxDescriptorCount > 0 && packet.FxDescriptors != null)
                {
                    uint end = Math.Min((uint)fx->FxDescriptorStart + fx->FxDescriptorCount, packet.FxDescriptorCount);
                    for (uint i = fx->FxDescriptorStart; i < end; i++)
                    {
                        GpuFxLayerMode lm = packet.FxDescriptors[i].LayerMode;
                        if (lm == GpuFxLayerMode.Backdrop)
                        {
                            hasBackdropGlass = true;
                        }
                        else if (lm == GpuFxLayerMode.Fill)
                        {
                            hasFillFx = true;
                        }
                    }
                }
            }
        }

        if (hasGradient || hasFillFx)
        {
            return baseOp;
        }

        ColorToken bg = node->Style.Background;
        float bgAlpha = !bg.IsVisible
            ? 0f
            : (bg.IsLiteral || (bg.LiteralRgba8 & ColorToken.ThemeAlphaScaleFlag) != 0u
                ? (bg.LiteralRgba8 & 0xFFu) / 255f
                : 1f);

        if (hasBackdropGlass)
        {
            return Math.Clamp(baseOp * (0.24f + (bgAlpha * 0.45f)), 0.20f, 0.55f);
        }

        if (bgAlpha < 0.99f)
        {
            return Math.Clamp(baseOp * MathF.Max(bgAlpha, 0.20f), 0f, 1f);
        }

        return baseOp;
    }

    private static bool IsNodeHeroOverlay(in FramePacket packet, uint nodeIdx)
    {
        if (packet.NodeEffectIndices == null || packet.NodeEffects == null || nodeIdx >= packet.NodeCount)
        {
            return false;
        }

        ushort fxIdx = packet.NodeEffectIndices[nodeIdx];
        return fxIdx > 0 && fxIdx <= packet.NodeEffectCount &&
               (packet.NodeEffects[fxIdx - 1].Flags & NodeEffectFlags.HeroOverlay) != 0;
    }

    private static bool NodeHasGradient(in FramePacket packet, uint nodeIdx)
    {
        if (packet.NodeExtIndices == null || packet.NodeExts == null || nodeIdx >= packet.NodeCount)
        {
            return false;
        }

        ushort extIdx = packet.NodeExtIndices[nodeIdx];
        return extIdx > 0 && extIdx <= packet.NodeExtCount &&
               (packet.NodeExts[extIdx - 1].Flags & NodeExtFlags.HasGradient) != 0;
    }

    private static Transform2D ResolveNodeWorldTransform(
        in FramePacket packet,
        uint targetIdx,
        ReadOnlySpan<VisualEffect> vfxSpan)
    {
        if (packet.RootNodeIndex == ElementNode.NoneIndex ||
            packet.RootNodeIndex >= packet.NodeCount ||
            targetIdx >= packet.NodeCount)
        {
            return Transform2D.Identity;
        }

        Transform2D identity = Transform2D.Identity;
        return TryFindNodeWorldTransform(in packet, packet.RootNodeIndex, targetIdx, in identity, vfxSpan, out Transform2D found)
            ? found
            : Transform2D.Identity;
    }

    private static bool TryFindNodeWorldTransform(
        in FramePacket packet,
        uint curIdx,
        uint targetIdx,
        in Transform2D parentTransform,
        ReadOnlySpan<VisualEffect> vfxSpan,
        out Transform2D result)
    {
        ElementNode* node = packet.Nodes + curIdx;
        Transform2D current = parentTransform.ComposeNode(in *node, in packet.LayoutBoxesOut[curIdx], vfxSpan);
        if (curIdx == targetIdx)
        {
            result = current;
            return true;
        }

        uint child = node->FirstChildIndex;
        int guard = 0;
        while (child != ElementNode.NoneIndex && child < packet.NodeCount && guard++ < FrameArena.MaxNodes)
        {
            if (TryFindNodeWorldTransform(in packet, child, targetIdx, in current, vfxSpan, out result))
            {
                return true;
            }

            child = packet.Nodes[child].NextSiblingIndex;
        }

        result = Transform2D.Identity;
        return false;
    }

    private static float AverageCornerRadius(in Corners c) =>
        (SanitizeNonNeg(c.TopLeft) + SanitizeNonNeg(c.TopRight) + SanitizeNonNeg(c.BottomRight) + SanitizeNonNeg(c.BottomLeft)) * 0.25f;
}
