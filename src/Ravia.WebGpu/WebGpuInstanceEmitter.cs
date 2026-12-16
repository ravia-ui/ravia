namespace Ravia.WebGpu;

/// <summary>
/// Zero-GC WebGPU primitive instance emitter converting a laid-out <see cref="FrameArena"/> into exact
/// 80-byte <see cref="WebGpuPrimitiveInstance"/> quads, <see cref="WebGpuDrawBatch"/> runs,
/// <see cref="ViewportUniform"/>, <see cref="ThemePaletteUniform"/>, <see cref="FrameExtrasUniform"/>
/// (analytical linear/radial gradients + 2×2 affines), and <see cref="CanvasClipUniform"/>.
/// </summary>
public sealed unsafe partial class WebGpuInstanceEmitter
{
    private const uint ReducedTransparencyMinAlphaU8 = 240u;

    private readonly WebGpuTextEmitter _textEmitter = new();
    private readonly WebGpuCanvas2DEncoder _canvas2DEncoder = new();
    private WebGpuPrimitiveInstance[] _instances = new WebGpuPrimitiveInstance[2048];
    private WebGpuDrawBatch[] _batches = new WebGpuDrawBatch[32];
    private uint[] _overlayRoots = new uint[256];
    private readonly ClipFrame[] _clipStack = new ClipFrame[32];
    private readonly CanvasStateEntry[] _canvasStateStack = new CanvasStateEntry[32];
    private readonly CanvasStateEntry[] _canvasPreambleStates = new CanvasStateEntry[32];
    private CanvasOccurrenceKey[] _canvasOccurrences = new CanvasOccurrenceKey[32];
    private int _canvasOccurrenceCount;

    private struct CanvasOccurrenceKey
    {
        public uint ComponentId;
        public uint StableKey;
        public uint Count;
    }

    private struct ClipFrame
    {
        public float X;
        public float Y;
        public float W;
        public float H;
        public uint RoundedClipSlot;
    }

    private int _instanceCount;
    private int _batchCount;
    private int _gradientCount;
    private int _affineCount;
    private int _canvasClipCount;
    private int _overlayInstanceCount;
    private int _canvasCommandInstanceCount;
    private int _canvasSurfaceInstanceCount;
    private int _rippleInstanceCount;
    private int _selectionHighlightInstanceCount;
    private bool _hasThemeDependentRasterizedCanvas;
    private int _glyphInstanceCount;
    private int _colorEmojiInstanceCount;
    private int _iconInstanceCount;
    private int _imageInstanceCount;
    private int _degradedBackdropCount;
    private int _backdropSurfaceCount;

    private ViewportUniform _viewport;
    private ThemePaletteUniform _themePalette;
    private FrameExtrasUniform _frameExtras;
    private CanvasClipUniform _canvasClips;

    /// <summary>Contiguous span of 80-byte GPU instances emitted for the active frame.</summary>
    public ReadOnlySpan<WebGpuPrimitiveInstance> Instances => _instances.AsSpan(0, _instanceCount);

    /// <summary>Contiguous span of draw batches switching <c>@group(1) @binding(0)</c> only at standalone image boundaries.</summary>
    public ReadOnlySpan<WebGpuDrawBatch> DrawBatches => _batches.AsSpan(0, _batchCount);

    /// <summary>Number of emitted GPU instances in the active frame.</summary>
    public int InstanceCount => _instanceCount;

    /// <summary>Number of instances emitted during the Pass-2 <see cref="StyleFlags.OverlayPortal"/> Z-pass.</summary>
    public int OverlayInstanceCount => _overlayInstanceCount;

    /// <summary>Number of instances emitted from <see cref="ElementKind.Canvas"/> <see cref="CanvasCommand"/> draw lists.</summary>
    public int CanvasCommandInstanceCount => _canvasCommandInstanceCount;

    /// <summary>Number of rasterized 2D <c>&lt;Canvas&gt;</c> standalone surface <c>KindImage</c> instances emitted in the active frame.</summary>
    public int CanvasSurfaceInstanceCount => _canvasSurfaceInstanceCount;

    /// <summary>Number of active <see cref="RippleEffect"/> circular SDF quads emitted in the active frame.</summary>
    public int RippleInstanceCount => _rippleInstanceCount;

    /// <summary>Number of <see cref="SelectionHighlight"/> behind-text highlight quads emitted in the active frame.</summary>
    public int SelectionHighlightInstanceCount => _selectionHighlightInstanceCount;

    /// <summary>
    /// True when at least one rasterized 2D <c>&lt;Canvas&gt;</c> surface in the active frame resolved a
    /// theme-palette <see cref="ColorToken"/> (so <see cref="RaviaWebGpuHost.SetThemePalette"/> re-emits
    /// without relayout rather than only uploading <see cref="ThemePaletteUniform"/>).
    /// </summary>
    public bool HasThemeDependentRasterizedCanvas => _hasThemeDependentRasterizedCanvas;

    /// <summary>Number of monochrome <c>R8Unorm</c> text glyph instances emitted in the active frame.</summary>
    public int GlyphInstanceCount => _glyphInstanceCount;

    /// <summary>Number of premultiplied <c>RGBA8</c> color-emoji instances emitted in the active frame.</summary>
    public int ColorEmojiInstanceCount => _colorEmojiInstanceCount;

    /// <summary>Number of monochrome vector <c>&lt;Icon&gt;</c> instances emitted in the active frame.</summary>
    public int IconInstanceCount => _iconInstanceCount;

    /// <summary>Number of <c>KindImage</c> instances emitted in the active frame.</summary>
    public int ImageInstanceCount => _imageInstanceCount;

    /// <summary>Number of <c>BackdropFilter</c> nodes degraded to solid fallback under reduced transparency.</summary>
    public int DegradedBackdropCount => _degradedBackdropCount;

    /// <summary>Total number of <c>BackdropFilter</c> surfaces encountered in the active frame.</summary>
    public int BackdropSurfaceCount => _backdropSurfaceCount;

    /// <summary>Number of 2×2 affine slots populated in <see cref="FrameExtrasUniform.Affines"/>.</summary>
    public int AffineSlotCount => _affineCount;

    /// <summary>Number of analytical gradient slots populated in <see cref="FrameExtrasUniform"/>.</summary>
    public int GradientCount => _gradientCount;

    /// <summary>Number of rounded clip slots populated in <see cref="CanvasClipUniform"/>.</summary>
    public int CanvasClipCount => _canvasClipCount;

    /// <summary>Active <see cref="ViewportUniform"/> (<c>@group(0) @binding(0)</c>).</summary>
    public ref readonly ViewportUniform Viewport => ref _viewport;

    /// <summary>Active <see cref="ThemePaletteUniform"/> (<c>@group(0) @binding(1)</c>).</summary>
    public ref readonly ThemePaletteUniform ThemePalette => ref _themePalette;

    /// <summary>Active <see cref="FrameExtrasUniform"/> (<c>@group(0) @binding(7)</c>).</summary>
    public ref readonly FrameExtrasUniform FrameExtras => ref _frameExtras;

    /// <summary>Active <see cref="CanvasClipUniform"/> (<c>@group(0) @binding(8)</c>).</summary>
    public ref readonly CanvasClipUniform CanvasClips => ref _canvasClips;

    /// <summary>Updates <see cref="ThemePalette"/> in O(1) without relayout or instance regeneration (0 B GC).</summary>
    public void UpdateThemePalette(in ThemePalette palette) => _themePalette.CopyFrom(in palette);

    /// <summary>Emits GPU instances and uniform buffers from <paramref name="arena"/> (0 B steady-state GC).</summary>
    public int EmitFrame(FrameArena arena, in ThemePalette palette) =>
        EmitFrame(arena, in palette, glyphs: null, images: null, canvasSurfaces: null, currentFrame: 0u);

    /// <summary>
    /// Emits GPU instances, draw batches, and uniform buffers using real glyph/emoji/icon shelf
    /// coordinates (<paramref name="glyphs"/>) and resident image metadata (<paramref name="images"/>),
    /// performing at most 1 bounded retry if a max-dimension shelf overflow resets an atlas mid-frame.
    /// </summary>
    public int EmitFrame(
        FrameArena arena,
        in ThemePalette palette,
        WebGpuGlyphCache? glyphs,
        WebGpuImageTable? images,
        uint currentFrame) =>
        EmitFrame(arena, in palette, glyphs, images, canvasSurfaces: null, currentFrame);

    /// <summary>
    /// Emits GPU instances, draw batches, and uniform buffers using real glyph/emoji/icon shelf
    /// coordinates (<paramref name="glyphs"/>), resident image metadata (<paramref name="images"/>),
    /// and bounded 2D <c>&lt;Canvas&gt;</c> surface cache (<paramref name="canvasSurfaces"/>).
    /// </summary>
    public int EmitFrame(
        FrameArena arena,
        in ThemePalette palette,
        WebGpuGlyphCache? glyphs,
        WebGpuImageTable? images,
        WebGpuCanvasSurfaceCache? canvasSurfaces,
        uint currentFrame)
    {
        ArgumentNullException.ThrowIfNull(arena);
        FramePacket packet = arena.BuildPacket();

        for (int attempt = 0; attempt < 3; attempt++)
        {
            ResetFrameCounters();
            float dpi = packet.DpiScale > 0f && float.IsFinite(packet.DpiScale) ? packet.DpiScale : 1f;
            float physW = MathF.Max(1f, MathF.Round(packet.LogicalWidth * dpi));
            float physH = MathF.Max(1f, MathF.Round(packet.LogicalHeight * dpi));

            _viewport = new ViewportUniform
            {
                ViewportWidthPx = physW,
                ViewportHeightPx = physH,
                AtlasWidthPx = glyphs is not null ? glyphs.GlyphAtlasWidthPx : 1024f,
                AtlasHeightPx = glyphs is not null ? glyphs.GlyphAtlasHeightPx : 1024f,
            };
            _themePalette.CopyFrom(in palette);

            if (packet.NodeCount == 0 || packet.RootNodeIndex == ElementNode.NoneIndex || packet.RootNodeIndex >= packet.NodeCount)
            {
                return 0;
            }

            bool rootRtl = (packet.FrameFlags & FramePacketFlags.DefaultRtl) != 0;
            bool reducedTransparency = (packet.FrameFlags & FramePacketFlags.ReducedTransparency) != 0;
            int overlayCount = 0;
            bool atlasGenChanged = false;
            Transform2D identity = Transform2D.Identity;

            EmitSubtree(
                in packet,
                in palette,
                packet.RootNodeIndex,
                dpi,
                in identity,
                clipX: 0f,
                clipY: 0f,
                clipW: physW,
                clipH: physH,
                roundedClipSlot: 0u,
                ambientRtl: rootRtl,
                reducedTransparency: reducedTransparency,
                inOverlayPass: false,
                glyphs,
                images,
                canvasSurfaces,
                currentFrame,
                ref overlayCount,
                ref atlasGenChanged);

            int beforeOverlays = _instanceCount;
            for (int i = 0; i < overlayCount; i++)
            {
                int ignored = 0;
                EmitSubtree(
                    in packet,
                    in palette,
                    _overlayRoots[i],
                    dpi,
                    in identity,
                    clipX: 0f,
                    clipY: 0f,
                    clipW: physW,
                    clipH: physH,
                    roundedClipSlot: 0u,
                    ambientRtl: rootRtl,
                    reducedTransparency: reducedTransparency,
                    inOverlayPass: true,
                    glyphs,
                    images,
                    canvasSurfaces,
                    currentFrame,
                    ref ignored,
                    ref atlasGenChanged);
            }

            EmitDragSessionOverlay(in packet, dpi, physW, physH);

            _overlayInstanceCount = _instanceCount - beforeOverlays;

            // Update viewport atlas dimensions in case shelf grew during emission.
            if (glyphs is not null)
            {
                _viewport.AtlasWidthPx = glyphs.GlyphAtlasWidthPx;
                _viewport.AtlasHeightPx = glyphs.GlyphAtlasHeightPx;
            }

            if (!atlasGenChanged || attempt == 2)
            {
                return _instanceCount;
            }
        }

        return _instanceCount;
    }

    internal void EmitNonStandaloneInstance(in WebGpuPrimitiveInstance inst) =>
        EmitInstance(in inst, standaloneImageId: 0u);

    internal void RecordGlyphEmitted() => _glyphInstanceCount++;
    internal void RecordColorEmojiEmitted() => _colorEmojiInstanceCount++;
    internal void RecordIconEmitted() => _iconInstanceCount++;

    private void ResetFrameCounters()
    {
        _instanceCount = 0;
        _batchCount = 0;
        _gradientCount = 0;
        _affineCount = 0;
        _canvasClipCount = 0;
        _overlayInstanceCount = 0;
        _canvasCommandInstanceCount = 0;
        _canvasSurfaceInstanceCount = 0;
        _rippleInstanceCount = 0;
        _selectionHighlightInstanceCount = 0;
        _hasThemeDependentRasterizedCanvas = false;
        _canvasOccurrenceCount = 0;
        _glyphInstanceCount = 0;
        _colorEmojiInstanceCount = 0;
        _iconInstanceCount = 0;
        _imageInstanceCount = 0;
        _degradedBackdropCount = 0;
        _backdropSurfaceCount = 0;
    }

    private void EmitSubtree(
        in FramePacket packet,
        in ThemePalette palette,
        uint nodeIndex,
        float dpi,
        in Transform2D parentTransform,
        float clipX,
        float clipY,
        float clipW,
        float clipH,
        uint roundedClipSlot,
        bool ambientRtl,
        bool reducedTransparency,
        bool inOverlayPass,
        WebGpuGlyphCache? glyphs,
        WebGpuImageTable? images,
        WebGpuCanvasSurfaceCache? canvasSurfaces,
        uint currentFrame,
        ref int overlayCount,
        ref bool atlasGenChanged)
    {
        if (nodeIndex >= packet.NodeCount) return;

        ElementNode* node = packet.Nodes + nodeIndex;
        if ((node->Style.Flags & StyleFlags.DisplayNone) != 0) return;

        if (!inOverlayPass && (node->Style.Flags & StyleFlags.OverlayPortal) != 0)
        {
            if (overlayCount == _overlayRoots.Length)
            {
                Array.Resize(ref _overlayRoots, _overlayRoots.Length * 2);
            }

            _overlayRoots[overlayCount++] = nodeIndex;
            return;
        }

        LayoutBox box = packet.LayoutBoxesOut[nodeIndex];
        ReadOnlySpan<VisualEffect> vfxSpan = packet.VisualEffects != null && packet.VisualEffectCount > 0
            ? new ReadOnlySpan<VisualEffect>(packet.VisualEffects, (int)packet.VisualEffectCount)
            : ReadOnlySpan<VisualEffect>.Empty;
        Transform2D world = parentTransform.ComposeNode(in *node, in box, vfxSpan);
        if (world.IsInvisible || world.IsCollapsed) return;

        bool snap = (node->Style.Flags & StyleFlags.ActiveMotionNoSnap) == 0;
        uint packedFx = ResolveTransformFx(in world, out bool useAffine);
        WebGpuImageFit.MapPhysicalRectForGpu(in world, box.X, box.Y, box.Width, box.Height, dpi, snap, useAffine, out float px, out float py, out float pw, out float ph);

        float scaleForRadii = useAffine ? dpi : dpi * MathF.Min(world.ScaleX, world.ScaleY);
        float rTL = node->Style.BorderRadius.TopLeft * scaleForRadii;
        float rTR = node->Style.BorderRadius.TopRight * scaleForRadii;
        float rBR = node->Style.BorderRadius.BottomRight * scaleForRadii;
        float rBL = node->Style.BorderRadius.BottomLeft * scaleForRadii;

        // Read optional NodeExt, NodeEffectExt, and NodeLayoutExt.
        NodeExt* nodeExt = null;
        uint gradientSlot = 0u;
        if (packet.NodeExtIndices != null && packet.NodeExts != null)
        {
            ushort extIdx = packet.NodeExtIndices[nodeIndex];
            if (extIdx > 0 && extIdx <= packet.NodeExtCount)
            {
                nodeExt = packet.NodeExts + (extIdx - 1);
                if ((nodeExt->Flags & NodeExtFlags.HasGradient) != 0)
                {
                    uint gradOneBased = nodeExt->VisualExtIndex >> 16;
                    if (gradOneBased > 0 && gradOneBased <= packet.GradientCount && packet.Gradients != null)
                    {
                        gradientSlot = RegisterGradient(in packet.Gradients[gradOneBased - 1]);
                    }
                }
            }
        }

        NodeEffectExt* nodeFx = null;
        if (packet.NodeEffectIndices != null && packet.NodeEffects != null)
        {
            ushort fxIdx = packet.NodeEffectIndices[nodeIndex];
            if (fxIdx > 0 && fxIdx <= packet.NodeEffectCount)
            {
                nodeFx = packet.NodeEffects + (fxIdx - 1);
            }
        }

        bool isRtl = ambientRtl;
        ResolveBordersPx(in packet, nodeIndex, node->Style.BorderWidth, node->Style.BorderColor.IsVisible, dpi, out float bTop, out float bRight, out float bBottom, out float bLeft, out bool hasBorder, out bool isAsymmetricBorder, ref isRtl);

        // 1. Inline outer drop shadow + ExtraShadow / ring-* layers (kind=0).
        if (node->Style.ShadowColor.IsVisible && (node->Style.ShadowBlur > 0f || node->Style.ShadowSpread > 0f))
        {
            EmitShadow(px, py, pw, ph, rTL, rTR, rBR, rBL, node->Style.ShadowOffsetX * scaleForRadii, node->Style.ShadowOffsetY * scaleForRadii, node->Style.ShadowBlur * scaleForRadii, node->Style.ShadowSpread * scaleForRadii, node->Style.ShadowColor, clipX, clipY, clipW, clipH, roundedClipSlot, packedFx);
        }

        if (nodeFx != null && nodeFx->ExtraShadowCount > 0 && packet.ExtraShadows != null)
        {
            uint endSh = Math.Min((uint)nodeFx->ExtraShadowStart + nodeFx->ExtraShadowCount, packet.ExtraShadowCount);
            for (uint s = nodeFx->ExtraShadowStart; s < endSh; s++)
            {
                ExtraShadow sh = packet.ExtraShadows[s];
                if (sh.Color.IsVisible && (sh.BlurPx > 0f || sh.SpreadPx != 0f))
                {
                    EmitShadow(px, py, pw, ph, rTL, rTR, rBR, rBL, sh.OffsetX * scaleForRadii, sh.OffsetY * scaleForRadii, sh.BlurPx * scaleForRadii, sh.SpreadPx * scaleForRadii, sh.Color, clipX, clipY, clipW, clipH, roundedClipSlot, packedFx);
                }
            }
        }

        // 2. Resolve background (with reduced-transparency BackdropFilter degradation per emit_m6c.rs).
        ColorToken bgToken = node->Style.Background;
        if (nodeFx != null && ((nodeFx->Flags & NodeEffectFlags.BackdropActive) != 0 || nodeFx->BackdropBlurPx > 0f))
        {
            _backdropSurfaceCount++;
            if (reducedTransparency || (nodeFx->Flags & NodeEffectFlags.BackdropFallbackSolid) != 0)
            {
                bgToken = ResolveDegradedBackdropBackground(in *nodeFx, bgToken);
                _degradedBackdropCount++;
            }
        }

        bool isTexturedMedia = node->Kind is ElementKind.Image or ElementKind.Video or ElementKind.GpuViewport;
        bool deferBorder = isTexturedMedia && hasBorder;

        // Classify <Canvas> draw-lists up front so Layer-0 solid bg-* seeding can suppress duplicate main-pass bg fill.
        bool isRichCanvas = false;
        bool seedCanvasSolidBg = false;
        bool hasCanvasCommands = node->Kind == ElementKind.Canvas &&
            nodeExt != null &&
            nodeExt->CanvasCmdCount > 0 &&
            packet.CanvasCommands != null;
        if (hasCanvasCommands)
        {
            isRichCanvas = WebGpuCanvas2DEncoder.RequiresRich2DRasterizer(
                in packet,
                nodeExt->CanvasCmdStart,
                nodeExt->CanvasCmdCount,
                in world,
                out bool hasNonSrcOverBlend);
            bool hasBackdrop = nodeFx != null && ((nodeFx->Flags & NodeEffectFlags.BackdropActive) != 0 || nodeFx->BackdropBlurPx > 0f);
            if (isRichCanvas &&
                hasNonSrcOverBlend &&
                canvasSurfaces is not null &&
                bgToken.IsVisible &&
                gradientSlot == 0u &&
                !hasBackdrop)
            {
                seedCanvasSolidBg = true;
            }
        }

        // 3. Background & non-deferred border quad (kind=1 uniform or kind=8 asymmetric per-side).
        bool hasBg = (bgToken.IsVisible || gradientSlot != 0u) && !seedCanvasSolidBg;
        bool drawBorderNow = hasBorder && !deferBorder;
        if ((hasBg || drawBorderNow) && pw > 0f && ph > 0f)
        {
            EmitQuadChrome(
                px, py, pw, ph, rTL, rTR, rBR, rBL,
                seedCanvasSolidBg ? ColorToken.Transparent : bgToken,
                drawBorderNow ? node->Style.BorderColor : ColorToken.Transparent,
                seedCanvasSolidBg ? 0u : gradientSlot,
                drawBorderNow ? bTop : 0f,
                drawBorderNow ? bRight : 0f,
                drawBorderNow ? bBottom : 0f,
                drawBorderNow ? bLeft : 0f,
                drawBorderNow && isAsymmetricBorder,
                clipX, clipY, clipW, clipH,
                roundedClipSlot,
                packedFx);
        }

        // 3b. Active SDF Material tap-ripples targeting this node (clipped cleanly inside rounded corners).
        if (packet.RippleCount > 0 && packet.Ripples != null && pw > 0f && ph > 0f)
        {
            EmitNodeRipples(
                in packet,
                nodeIndex,
                in box,
                in world,
                px, py, pw, ph,
                rTL, rTR, rBR, rBL,
                dpi,
                useAffine,
                clipX, clipY, clipW, clipH,
                roundedClipSlot);
        }

        // 4. Leaf content: Text / RichText / Icon / Image / Video / GpuViewport.
        if (node->Kind is ElementKind.Text or ElementKind.RichText && node->TextUtf8Length > 0 && pw > 0f && ph > 0f)
        {
            if (packet.SelectionHighlightCount > 0 && packet.SelectionHighlights != null)
            {
                EmitNodeSelectionHighlights(
                    in packet,
                    nodeIndex,
                    in box,
                    in world,
                    useAffine,
                    dpi,
                    clipX, clipY, clipW, clipH,
                    roundedClipSlot,
                    packedFx,
                    isRtl,
                    glyphs,
                    currentFrame,
                    ref atlasGenChanged);
            }
            if (glyphs is not null)
            {
                if (_textEmitter.EmitTextNode(
                    this, in packet, nodeIndex, in box, in world, useAffine, dpi,
                    clipX, clipY, clipW, clipH, roundedClipSlot, packedFx, isRtl, glyphs, currentFrame))
                {
                    atlasGenChanged = true;
                }
            }
            else
            {
                // Legacy fallback when EmitFrame(arena, palette) is invoked directly without a glyph cache.
                EmitInstance(new WebGpuPrimitiveInstance
                {
                    RectX = px,
                    RectY = py,
                    RectWidth = pw,
                    RectHeight = ph,
                    RadiiOrUv0 = 0f,
                    RadiiOrUv1 = 0f,
                    RadiiOrUv2 = 1f,
                    RadiiOrUv3 = 1f,
                    ClipX = clipX,
                    ClipY = clipY,
                    ClipWidth = clipW,
                    ClipHeight = clipH,
                    PackedMeta = WebGpuPrimitiveInstance.PackMetaWithClip(
                        WebGpuPrimitiveInstance.KindGlyph,
                        PaletteSlot(node->Style.TextColor),
                        WebGpuPrimitiveInstance.LiteralPaletteSentinel,
                        tierOrGradSlot: 0u,
                        roundedClipSlot: roundedClipSlot),
                    PackedFillColor = node->Style.TextColor.LiteralRgba8,
                    PackedEffects = packedFx,
                }, standaloneImageId: 0u);
                _glyphInstanceCount++;
            }
        }
        else if (node->Kind == ElementKind.Icon && pw > 0f && ph > 0f && glyphs is not null)
        {
            if (_textEmitter.EmitIconNode(
                this, in packet, nodeIndex, px, py, pw, ph,
                clipX, clipY, clipW, clipH, roundedClipSlot, packedFx, glyphs, currentFrame))
            {
                atlasGenChanged = true;
            }
        }
        else if (isTexturedMedia && pw > 0f && ph > 0f)
        {
            EmitImageNode(in packet, node, nodeExt, px, py, pw, ph, rTL, rTR, rBR, rBL, dpi, world.Opacity, packedFx, clipX, clipY, clipW, clipH, roundedClipSlot, images, currentFrame);
        }

        // 5. Deferred border-only quad atop rounded <Image>/<Video>/<GpuViewport> (emit_m5a2.rs parity).
        if (deferBorder && pw > 0f && ph > 0f)
        {
            EmitQuadChrome(
                px, py, pw, ph, rTL, rTR, rBR, rBL,
                ColorToken.Transparent,
                node->Style.BorderColor,
                gradientSlot: 0u,
                bTop, bRight, bBottom, bLeft,
                isAsymmetricBorder,
                clipX, clipY, clipW, clipH,
                roundedClipSlot,
                packedFx);
        }

        // 6. Compute per-axis [x, y, w, h] bordered content clip + optional rounded clip slot.
        float clipNodeX = px;
        float clipNodeY = py;
        float clipNodeW = pw;
        float clipNodeH = ph;
        if (!world.IsAxisAligned)
        {
            world.TransformPoint(box.X, box.Y, out float x0, out float y0);
            world.TransformPoint(box.X + box.Width, box.Y, out float x1, out float y1);
            world.TransformPoint(box.X + box.Width, box.Y + box.Height, out float x2, out float y2);
            world.TransformPoint(box.X, box.Y + box.Height, out float x3, out float y3);
            float minX = MathF.Min(MathF.Min(x0, x1), MathF.Min(x2, x3)) * dpi;
            float minY = MathF.Min(MathF.Min(y0, y1), MathF.Min(y2, y3)) * dpi;
            float maxX = MathF.Max(MathF.Max(x0, x1), MathF.Max(x2, x3)) * dpi;
            float maxY = MathF.Max(MathF.Max(y0, y1), MathF.Max(y2, y3)) * dpi;
            clipNodeX = minX;
            clipNodeY = minY;
            clipNodeW = MathF.Max(0f, maxX - minX);
            clipNodeH = MathF.Max(0f, maxY - minY);
        }

        WebGpuImageFit.ComputeContentClip(
            in node->Style, clipNodeX, clipNodeY, clipNodeW, clipNodeH,
            bTop, bRight, bBottom, bLeft,
            clipX, clipY, clipW, clipH,
            out float childClipX, out float childClipY, out float childClipW, out float childClipH);

        uint childRoundedClip = roundedClipSlot;
        bool clipsAny = node->Style.EffectiveOverflowX != OverflowMode.Visible || node->Style.EffectiveOverflowY != OverflowMode.Visible;
        if (clipsAny && (rTL > 0.5f || rTR > 0.5f || rBR > 0.5f || rBL > 0.5f) && _canvasClipCount < CanvasClipUniform.MaxClips)
        {
            if (world.IsAxisAligned)
            {
                childRoundedClip = RegisterRoundedClip(px, py, pw, ph, rTL, rTR, rBR, rBL, in world, roundedClipSlot);
            }
            else
            {
                world.TransformPoint(box.X + (box.Width * 0.5f), box.Y + (box.Height * 0.5f), out float rcx, out float rcy);
                float unscaledW = MathF.Max(0f, box.Width * dpi);
                float unscaledH = MathF.Max(0f, box.Height * dpi);
                childRoundedClip = RegisterRoundedClip(
                    (rcx * dpi) - (unscaledW * 0.5f),
                    (rcy * dpi) - (unscaledH * 0.5f),
                    unscaledW,
                    unscaledH,
                    node->Style.BorderRadius.TopLeft * dpi,
                    node->Style.BorderRadius.TopRight * dpi,
                    node->Style.BorderRadius.BottomRight * dpi,
                    node->Style.BorderRadius.BottomLeft * dpi,
                    in world,
                    roundedClipSlot);
            }
        }

        // 7. Emit <Canvas> 2D draw list commands chaining onto childRoundedClip.
        if (hasCanvasCommands && nodeExt != null)
        {
            EmitCanvasCommands(
                in packet,
                in palette,
                node,
                in box,
                in world,
                nodeExt->CanvasCmdStart,
                nodeExt->CanvasCmdCount,
                isRichCanvas,
                seedCanvasSolidBg,
                bgToken,
                px, py, pw, ph,
                rTL, rTR, rBR, rBL,
                dpi,
                childClipX, childClipY, childClipW, childClipH,
                childRoundedClip,
                packedFx,
                images,
                canvasSurfaces,
                currentFrame);
        }

        uint child = node->FirstChildIndex;
        int guard = 0;
        while (child != ElementNode.NoneIndex && child < packet.NodeCount && guard++ < FrameArena.MaxNodes)
        {
            EmitSubtree(
                in packet, in palette, child, dpi, in world,
                childClipX, childClipY, childClipW, childClipH,
                childRoundedClip, isRtl, reducedTransparency, inOverlayPass,
                glyphs, images, canvasSurfaces, currentFrame, ref overlayCount, ref atlasGenChanged);
            child = packet.Nodes[child].NextSiblingIndex;
        }
    }

    private void EmitImageNode(
        in FramePacket packet,
        ElementNode* node,
        NodeExt* nodeExt,
        float px, float py, float pw, float ph,
        float rTL, float rTR, float rBR, float rBL,
        float dpi,
        float worldOpacity,
        uint packedFx,
        float clipX, float clipY, float clipW, float clipH,
        uint roundedClipSlot,
        WebGpuImageTable? images,
        uint currentFrame)
    {
        if (node->Kind != ElementKind.Image)
        {
            // Unbound <Video> / <GpuViewport> external surfaces have no WebGPU texture bound yet;
            // skip emitting a UV=(0..1) image-atlas quad so unrelated packed atlas tiles never bleed through.
            return;
        }

        if (images is null)
        {
            EmitInstance(new WebGpuPrimitiveInstance
            {
                RectX = px,
                RectY = py,
                RectWidth = pw,
                RectHeight = ph,
                RadiiOrUv0 = 0f,
                RadiiOrUv1 = 0f,
                RadiiOrUv2 = 1f,
                RadiiOrUv3 = 1f,
                ClipX = clipX,
                ClipY = clipY,
                ClipWidth = clipW,
                ClipHeight = clipH,
                Param0 = rTL,
                Param1 = rTR,
                Param2 = rBR,
                Param3 = rBL,
                PackedMeta = WebGpuPrimitiveInstance.PackMetaWithClip(
                    WebGpuPrimitiveInstance.KindImage,
                    WebGpuPrimitiveInstance.LiteralPaletteSentinel,
                    WebGpuPrimitiveInstance.LiteralPaletteSentinel,
                    tierOrGradSlot: 0u,
                    roundedClipSlot: roundedClipSlot),
                PackedFillColor = 0xFFFFFFFFu,
                PackedEffects = packedFx,
            }, standaloneImageId: 0u);
            _imageInstanceCount++;
            return;
        }

        ImageCrop crop = default;
        bool hasCrop = false;
        if (nodeExt != null && nodeExt->HasImageCrop && packet.ImageCrops != null)
        {
            ushort cropIdx = nodeExt->ImageCropIndex;
            if (cropIdx > 0 && cropIdx <= packet.ImageCropCount)
            {
                crop = packet.ImageCrops[cropIdx - 1];
                hasCrop = true;
            }
        }

        ImageHandle primaryHandle = node->ImageHandle;
        ImageHandle placeholderHandle = nodeExt != null ? nodeExt->ImagePlaceholderHandle : ImageHandle.None;
        bool hasCrossfade = nodeExt != null && nodeExt->HasImageCrossfade;
        float fadeAlpha = hasCrossfade ? nodeExt->ImageCrossfadeAlpha : 1f;

        if (primaryHandle.IsValid && placeholderHandle.IsValid)
        {
            images.RecordFallbackPlaceholder(primaryHandle, placeholderHandle);
        }

        // Cross-fade underlay (placeholder or gapless previous image).
        if (hasCrossfade && fadeAlpha < 0.999f && placeholderHandle.IsValid &&
            images.TryResolveForRender(placeholderHandle, currentFrame, out WebGpuImageRenderInfo phInfo) && phInfo.IsValid)
        {
            ImageFit phFit = nodeExt->ImageIsSyntheticPlaceholder ? ImageFit.Cover : node->Style.ImageFit;
            EmitResolvedImageQuad(in phInfo, px, py, pw, ph, rTL, rTR, rBR, rBL, dpi, phFit, in crop, hasCrop && !nodeExt->ImageIsSyntheticPlaceholder, clipX, clipY, clipW, clipH, roundedClipSlot, packedFx);
        }

        if (primaryHandle.IsValid && images.TryResolveForRender(primaryHandle, currentFrame, out WebGpuImageRenderInfo primaryInfo) && primaryInfo.IsValid)
        {
            uint fgFx = hasCrossfade && !primaryInfo.IsFallbackPlaceholder
                ? ReplacePackedOpacity(packedFx, worldOpacity * fadeAlpha)
                : packedFx;
            EmitResolvedImageQuad(in primaryInfo, px, py, pw, ph, rTL, rTR, rBR, rBL, dpi, node->Style.ImageFit, in crop, hasCrop, clipX, clipY, clipW, clipH, roundedClipSlot, fgFx);
            return;
        }

        if (placeholderHandle.IsValid && !hasCrossfade &&
            images.TryResolveForRender(placeholderHandle, currentFrame, out WebGpuImageRenderInfo fallbackInfo) && fallbackInfo.IsValid)
        {
            ImageFit phFit = nodeExt != null && nodeExt->ImageIsSyntheticPlaceholder ? ImageFit.Cover : node->Style.ImageFit;
            EmitResolvedImageQuad(in fallbackInfo, px, py, pw, ph, rTL, rTR, rBR, rBL, dpi, phFit, in crop, hasCrop: false, clipX, clipY, clipW, clipH, roundedClipSlot, packedFx);
        }
    }

    private void EmitResolvedImageQuad(
        in WebGpuImageRenderInfo info,
        float px, float py, float pw, float ph,
        float rTL, float rTR, float rBR, float rBL,
        float dpi,
        ImageFit fit,
        in ImageCrop crop,
        bool hasCrop,
        float clipX, float clipY, float clipW, float clipH,
        uint roundedClipSlot,
        uint packedFx)
    {
        WebGpuImageFit.ComputeFittedRectAndUv(
            px, py, pw, ph,
            info.NaturalWidth, info.NaturalHeight, dpi,
            info.U0, info.V0, info.U1, info.V1,
            fit, in crop, hasCrop,
            out float dx, out float dy, out float dw, out float dh,
            out float u0, out float v0, out float u1, out float v1);
        if (dw <= 0f || dh <= 0f) return;

        uint texTier = info.Tier switch
        {
            WebGpuImageTier.Standalone => 1u,
            WebGpuImageTier.PremultipliedStandalone => 2u,
            _ => 0u,
        };
        uint standaloneId = texTier != 0u ? info.ImageId : 0u;

        EmitInstance(new WebGpuPrimitiveInstance
        {
            RectX = dx,
            RectY = dy,
            RectWidth = dw,
            RectHeight = dh,
            RadiiOrUv0 = u0,
            RadiiOrUv1 = v0,
            RadiiOrUv2 = u1,
            RadiiOrUv3 = v1,
            ClipX = clipX,
            ClipY = clipY,
            ClipWidth = clipW,
            ClipHeight = clipH,
            Param0 = rTL,
            Param1 = rTR,
            Param2 = rBR,
            Param3 = rBL,
            PackedMeta = WebGpuPrimitiveInstance.PackMetaWithClip(
                WebGpuPrimitiveInstance.KindImage,
                WebGpuPrimitiveInstance.LiteralPaletteSentinel,
                WebGpuPrimitiveInstance.LiteralPaletteSentinel,
                tierOrGradSlot: texTier,
                roundedClipSlot: roundedClipSlot),
            PackedFillColor = 0xFFFFFFFFu,
            PackedBorderColor = 0u,
            PackedEffects = packedFx,
        }, standaloneImageId: standaloneId);
        _imageInstanceCount++;
    }

    private void EmitNodeRipples(
        in FramePacket packet, uint nodeIndex, in LayoutBox box, in Transform2D world,
        float px, float py, float pw, float ph, float rTL, float rTR, float rBR, float rBL,
        float dpi, bool useAffine, float clipX, float clipY, float clipW, float clipH, uint parentRoundedClipSlot)
    {
        uint rippleRoundedClip = parentRoundedClipSlot;
        bool registeredRippleClip = false;
        float rClipX = clipX, rClipY = clipY, rClipW = clipW, rClipH = clipH;
        if (world.IsAxisAligned) IntersectClip(clipX, clipY, clipW, clipH, px, py, pw, ph, out rClipX, out rClipY, out rClipW, out rClipH);
        if (rClipW <= 0f || rClipH <= 0f) return;

        float scaleForRadius = useAffine ? dpi : dpi * MathF.Min(world.ScaleX, world.ScaleY);
        for (uint i = 0; i < packet.RippleCount; i++)
        {
            RippleEffect r = packet.Ripples[i];
            if (r.TargetNodeIndex != nodeIndex || !r.Color.IsVisible) continue;
            float combinedOpacity = (float.IsFinite(r.Alpha) ? Math.Clamp(r.Alpha, 0f, 1f) : 0f) * world.Opacity;
            float radiusPx = float.IsFinite(r.RadiusPt) && r.RadiusPt > 0f ? r.RadiusPt * scaleForRadius : 0f;
            if (combinedOpacity <= 0.001f || radiusPx <= 0.01f) continue;

            if (!registeredRippleClip && (rTL > 0.5f || rTR > 0.5f || rBR > 0.5f || rBL > 0.5f) && _canvasClipCount < CanvasClipUniform.MaxClips)
            {
                if (world.IsAxisAligned)
                {
                    rippleRoundedClip = RegisterRoundedClip(px, py, pw, ph, rTL, rTR, rBR, rBL, in world, parentRoundedClipSlot);
                }
                else
                {
                    world.TransformPoint(box.X + (box.Width * 0.5f), box.Y + (box.Height * 0.5f), out float rcx, out float rcy);
                    float uw = MathF.Max(0f, box.Width * dpi), uh = MathF.Max(0f, box.Height * dpi);
                    ElementNode* targetNode = packet.Nodes + nodeIndex;
                    rippleRoundedClip = RegisterRoundedClip(
                        (rcx * dpi) - (uw * 0.5f), (rcy * dpi) - (uh * 0.5f), uw, uh,
                        targetNode->Style.BorderRadius.TopLeft * dpi, targetNode->Style.BorderRadius.TopRight * dpi,
                        targetNode->Style.BorderRadius.BottomRight * dpi, targetNode->Style.BorderRadius.BottomLeft * dpi,
                        in world, parentRoundedClipSlot);
                }

                registeredRippleClip = true;
            }

            float u = float.IsFinite(r.OriginU) ? Math.Clamp(r.OriginU, 0f, 1f) : 0.5f;
            float v = float.IsFinite(r.OriginV) ? Math.Clamp(r.OriginV, 0f, 1f) : 0.5f;
            world.TransformPoint(box.X + (u * box.Width), box.Y + (v * box.Height), out float gx, out float gy);
            float cxPx = gx * dpi, cyPx = gy * dpi, diamPx = radiusPx * 2f;
            EmitInstance(new WebGpuPrimitiveInstance
            {
                RectX = cxPx - radiusPx,
                RectY = cyPx - radiusPx,
                RectWidth = diamPx,
                RectHeight = diamPx,
                RadiiOrUv0 = radiusPx,
                RadiiOrUv1 = radiusPx,
                RadiiOrUv2 = radiusPx,
                RadiiOrUv3 = radiusPx,
                ClipX = rClipX,
                ClipY = rClipY,
                ClipWidth = rClipW,
                ClipHeight = rClipH,
                PackedMeta = WebGpuPrimitiveInstance.PackMetaWithClip(WebGpuPrimitiveInstance.KindQuad, PaletteSlot(r.Color), WebGpuPrimitiveInstance.LiteralPaletteSentinel, 0u, rippleRoundedClip),
                PackedFillColor = r.Color.LiteralRgba8,
                PackedEffects = WebGpuPrimitiveInstance.PackEffects(combinedOpacity, 0f),
            }, standaloneImageId: 0u);
            _rippleInstanceCount++;
        }
    }

    private void EmitNodeSelectionHighlights(
        in FramePacket packet, uint nodeIndex, in LayoutBox box, in Transform2D world, bool useAffine, float dpi,
        float clipX, float clipY, float clipW, float clipH, uint roundedClipSlot, uint packedFx, bool ambientRtl,
        WebGpuGlyphCache? glyphs, uint currentFrame, ref bool atlasGenChanged)
    {
        ElementNode* node = packet.Nodes + nodeIndex;
        if (packet.Utf8Bytes == null || node->TextUtf8Length == 0 || (ulong)node->TextUtf8Offset + node->TextUtf8Length > packet.Utf8ByteCount) return;

        ReadOnlySpan<byte> utf8 = new(packet.Utf8Bytes + node->TextUtf8Offset, (int)node->TextUtf8Length);
        float osScale = packet.OsTextScale > 0f && float.IsFinite(packet.OsTextScale) ? packet.OsTextScale : 1f;
        bool hasExt = WebGpuTextMeasure.TryGetNodeExt(in packet, nodeIndex, out NodeExt ext);
        float textScale = hasExt && ext.IgnoreTextScale ? 1f : osScale;
        float fontSize = (node->Style.FontSize > 0f ? node->Style.FontSize : 14f) * textScale;
        float lineHeight = node->Style.LineHeight > 0f ? node->Style.LineHeight * textScale : fontSize * 1.35f;
        ushort fontWeight = node->Style.FontWeight > 0 ? node->Style.FontWeight : (ushort)400;
        ushort fontFamily = hasExt ? ext.FontFamilyId : (ushort)0;
        bool isRtl = WebGpuTextMeasure.ResolveEffectiveTextRtl(in packet, nodeIndex, utf8, ambientRtl);
        bool isPhysicalAlign = packet.NodeLayoutExts != null && nodeIndex < packet.NodeCount && packet.NodeLayoutExts[nodeIndex].IsTextAlignPhysical;
        TextAlign align = hasExt ? ext.TextAlign : TextAlign.Start;
        bool noWrap = (node->Style.Flags & StyleFlags.TextNoWrap) != 0;
        float wrapW = !noWrap && box.Width > 0f ? box.Width : float.PositiveInfinity;
        WebGpuGlyphFlags glyphFlags = WebGpuTextMeasure.BuildGlyphFlags(hasExt && ext.IsItalic, hasExt && ext.IsTabularNums, isRtl);

        for (uint i = 0; i < packet.SelectionHighlightCount; i++)
        {
            SelectionHighlight hl = packet.SelectionHighlights[i];
            if (hl.TargetNodeIndex != nodeIndex || hl.StartByte >= hl.EndByte || !hl.Color.IsVisible) continue;
            int selStart = (int)Math.Min(hl.StartByte, (uint)utf8.Length);
            int selEnd = (int)Math.Min(hl.EndByte, (uint)utf8.Length);
            if (selEnd <= selStart) continue;

            // Emit per-line highlight rects across explicit '\n' breaks and word-wrapped lines (0 B GC).
            int cursor = 0, lineStart = 0, lineIdx = 0;
            float lineW = 0f;
            while (cursor <= utf8.Length)
            {
                bool atEnd = cursor == utf8.Length;
                int prevCursor = cursor;
                WebGpuTextToken tok = atEnd ? default : WebGpuTextMeasure.NextToken(utf8, ref cursor);
                float tokW = 0f;
                if (!atEnd && !tok.IsNewline && tok.Length > 0)
                {
                    tokW = WebGpuCanvas2DEncoder.MeasureSelectionPrefixAdvance(
                        utf8.Slice(tok.Start, tok.Length), fontFamily, fontSize, fontWeight, glyphFlags, dpi, glyphs, currentFrame, ref atlasGenChanged);
                }

                bool wrapBreak = !atEnd && !tok.IsNewline && lineW > 0f && lineW + tokW > wrapW;
                if (atEnd || tok.IsNewline || wrapBreak)
                {
                    int lineEnd = wrapBreak ? prevCursor : (atEnd ? utf8.Length : tok.Start);
                    EmitLineHighlightRect(
                        utf8, lineStart, lineEnd, lineW, selStart, selEnd, lineIdx, lineHeight, fontSize,
                        fontFamily, fontWeight, glyphFlags, align, isPhysicalAlign, isRtl, hl.Color,
                        in box, in world, useAffine, dpi, clipX, clipY, clipW, clipH, roundedClipSlot, packedFx,
                        glyphs, currentFrame, ref atlasGenChanged);
                    lineIdx++;
                    if (atEnd) break;
                    lineStart = wrapBreak ? prevCursor : cursor;
                    lineW = wrapBreak ? tokW : 0f;
                    continue;
                }

                lineW += tokW;
            }
        }
    }

    private void EmitLineHighlightRect(
        ReadOnlySpan<byte> utf8, int lineStart, int lineEnd, float lineW, int selStart, int selEnd,
        int lineIdx, float lineHeight, float fontSize, ushort fontFamily, ushort fontWeight, WebGpuGlyphFlags glyphFlags,
        TextAlign align, bool isPhysicalAlign, bool isRtl, ColorToken color,
        in LayoutBox box, in Transform2D world, bool useAffine, float dpi,
        float clipX, float clipY, float clipW, float clipH, uint roundedClipSlot, uint packedFx,
        WebGpuGlyphCache? glyphs, uint currentFrame, ref bool atlasGenChanged)
    {
        int ovStart = Math.Max(selStart, lineStart);
        int ovEnd = Math.Min(selEnd, lineEnd);
        if (ovEnd <= ovStart) return;
        float startX = WebGpuCanvas2DEncoder.MeasureSelectionPrefixAdvance(
            utf8.Slice(lineStart, ovStart - lineStart), fontFamily, fontSize, fontWeight, glyphFlags, dpi, glyphs, currentFrame, ref atlasGenChanged);
        float endX = startX + WebGpuCanvas2DEncoder.MeasureSelectionPrefixAdvance(
            utf8.Slice(ovStart, ovEnd - ovStart), fontFamily, fontSize, fontWeight, glyphFlags, dpi, glyphs, currentFrame, ref atlasGenChanged);
        bool rightAligned = align == TextAlign.End ? (!isRtl || isPhysicalAlign) : (align == TextAlign.Start && isRtl && !isPhysicalAlign);
        float alignOff = align == TextAlign.Center
            ? MathF.Max(0f, (box.Width - lineW) * 0.5f)
            : (rightAligned ? MathF.Max(0f, box.Width - lineW) : 0f);
        float hlX = box.X + alignOff + MathF.Min(startX, box.Width);
        float hlY = box.Y + (lineIdx * lineHeight);
        float hlW = MathF.Max(2f, MathF.Min(MathF.Max(endX - startX, 2f), MathF.Max(0f, (box.X + box.Width) - hlX)));
        float hlH = MathF.Max(lineHeight, fontSize);
        WebGpuImageFit.MapPhysicalRectForGpu(in world, hlX, hlY, hlW, hlH, dpi, snap: true, useAffine, out float hx, out float hy, out float hw, out float hh);
        if (hw <= 0f || hh <= 0f) return;

        float rad = 2f * dpi;
        EmitInstance(new WebGpuPrimitiveInstance
        {
            RectX = hx,
            RectY = hy,
            RectWidth = hw,
            RectHeight = hh,
            RadiiOrUv0 = rad,
            RadiiOrUv1 = rad,
            RadiiOrUv2 = rad,
            RadiiOrUv3 = rad,
            ClipX = clipX,
            ClipY = clipY,
            ClipWidth = clipW,
            ClipHeight = clipH,
            PackedMeta = WebGpuPrimitiveInstance.PackMetaWithClip(WebGpuPrimitiveInstance.KindQuad, PaletteSlot(color), WebGpuPrimitiveInstance.LiteralPaletteSentinel, 0u, roundedClipSlot),
            PackedFillColor = color.LiteralRgba8,
            PackedEffects = packedFx,
        }, standaloneImageId: 0u);
        _selectionHighlightInstanceCount++;
    }
}
