namespace Ravia.WebGpu;

/// <summary>
/// Zero-GC WebGPU primitive instance emitter converting a laid-out <see cref="FrameArena"/> into exact
/// 80-byte <see cref="WebGpuPrimitiveInstance"/> quads, <see cref="ViewportUniform"/>,
/// <see cref="ThemePaletteUniform"/>, <see cref="FrameExtrasUniform"/> (analytical gradients + affines),
/// and <see cref="CanvasClipUniform"/>.
/// </summary>
/// <remarks>
/// Applies global-edge HiDPI physical pixel snapping (<c>physRight - physLeft</c>), hairline border clamping
/// (<c>MathF.Max(1f, MathF.Round(border * dpiScale))</c>), two-pass Z-ordering (normal tree + hoisted
/// <see cref="StyleFlags.OverlayPortal"/> pass), <see cref="ElementKind.Canvas"/> <see cref="CanvasCommand"/>
/// draw lists, and <see cref="ElementKind.Video"/>/<see cref="ElementKind.GpuViewport"/> frames.
/// </remarks>
public sealed unsafe class WebGpuInstanceEmitter
{
    private const uint KindShadow = 0u;
    private const uint KindQuad = 1u;
    private const uint KindGlyph = 2u;
    private const uint KindImage = 3u;

    private WebGpuPrimitiveInstance[] _instances = new WebGpuPrimitiveInstance[2048];
    private uint[] _overlayRoots = new uint[256];
    private readonly ClipFrame[] _clipStack = new ClipFrame[32];

    private struct ClipFrame
    {
        public float X;
        public float Y;
        public float W;
        public float H;
        public uint RoundedClipSlot;
    }
    private int _instanceCount;
    private int _gradientCount;
    private int _canvasClipCount;
    private int _overlayInstanceCount;
    private int _canvasCommandInstanceCount;

    private ViewportUniform _viewport;
    private ThemePaletteUniform _themePalette;
    private FrameExtrasUniform _frameExtras;
    private CanvasClipUniform _canvasClips;

    /// <summary>Contiguous span of 80-byte GPU instances emitted for the active frame.</summary>
    public ReadOnlySpan<WebGpuPrimitiveInstance> Instances => _instances.AsSpan(0, _instanceCount);

    /// <summary>Number of emitted GPU instances in the active frame.</summary>
    public int InstanceCount => _instanceCount;

    /// <summary>Number of instances emitted during the Pass-2 <see cref="StyleFlags.OverlayPortal"/> Z-pass.</summary>
    public int OverlayInstanceCount => _overlayInstanceCount;

    /// <summary>Number of instances emitted from <see cref="ElementKind.Canvas"/> <see cref="CanvasCommand"/> draw lists.</summary>
    public int CanvasCommandInstanceCount => _canvasCommandInstanceCount;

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
    public int EmitFrame(FrameArena arena, in ThemePalette palette)
    {
        ArgumentNullException.ThrowIfNull(arena);
        FramePacket packet = arena.BuildPacket();

        _instanceCount = 0;
        _gradientCount = 0;
        _canvasClipCount = 0;
        _overlayInstanceCount = 0;
        _canvasCommandInstanceCount = 0;

        float dpi = packet.DpiScale > 0f && float.IsFinite(packet.DpiScale) ? packet.DpiScale : 1f;
        float physW = MathF.Max(1f, MathF.Round(packet.LogicalWidth * dpi));
        float physH = MathF.Max(1f, MathF.Round(packet.LogicalHeight * dpi));

        _viewport = new ViewportUniform
        {
            ViewportWidthPx = physW,
            ViewportHeightPx = physH,
            AtlasWidthPx = 1024f,
            AtlasHeightPx = 1024f,
        };
        _themePalette.CopyFrom(in palette);

        if (packet.NodeCount == 0 || packet.RootNodeIndex == ElementNode.NoneIndex || packet.RootNodeIndex >= packet.NodeCount)
        {
            return 0;
        }

        int overlayCount = 0;
        EmitSubtree(
            in packet,
            packet.RootNodeIndex,
            dpi,
            clipX: 0f,
            clipY: 0f,
            clipW: physW,
            clipH: physH,
            opacity: 1f,
            inOverlayPass: false,
            ref overlayCount);

        // Pass 2: Hoisted OverlayPortal subtrees escape ancestor clips and render on top.
        int beforeOverlays = _instanceCount;
        for (int i = 0; i < overlayCount; i++)
        {
            int ignored = 0;
            EmitSubtree(
                in packet,
                _overlayRoots[i],
                dpi,
                clipX: 0f,
                clipY: 0f,
                clipW: physW,
                clipH: physH,
                opacity: 1f,
                inOverlayPass: true,
                ref ignored);
        }

        _overlayInstanceCount = _instanceCount - beforeOverlays;
        return _instanceCount;
    }

    private void EmitSubtree(
        in FramePacket packet,
        uint nodeIndex,
        float dpi,
        float clipX,
        float clipY,
        float clipW,
        float clipH,
        float opacity,
        bool inOverlayPass,
        ref int overlayCount)
    {
        if (nodeIndex >= packet.NodeCount)
        {
            return;
        }

        ElementNode* node = packet.Nodes + nodeIndex;
        if ((node->Style.Flags & StyleFlags.DisplayNone) != 0)
        {
            return;
        }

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
        bool snap = (node->Style.Flags & StyleFlags.ActiveMotionNoSnap) == 0;
        SnapBox(box.X, box.Y, box.Width, box.Height, dpi, snap, out float px, out float py, out float pw, out float ph);

        float nodeOpacity = opacity;
        float rotationRad = 0f;
        uint vfxIdx = node->Style.VisualEffectIndex;
        if (vfxIdx > 0 && vfxIdx <= packet.VisualEffectCount && packet.VisualEffects != null)
        {
            VisualEffect* vfx = packet.VisualEffects + (vfxIdx - 1);
            nodeOpacity *= vfx->Opacity;
            px += vfx->TranslateX * dpi;
            py += vfx->TranslateY * dpi;
            rotationRad = vfx->RotationRadians;
        }

        uint packedFx = WebGpuPrimitiveInstance.PackEffects(nodeOpacity, rotationRad);

        // Optional analytic Gaussian drop shadow (kind=0).
        if (node->Style.ShadowColor.IsVisible && (node->Style.ShadowBlur > 0f || node->Style.ShadowSpread > 0f))
        {
            EmitInstance(new WebGpuPrimitiveInstance
            {
                RectX = px,
                RectY = py,
                RectWidth = pw,
                RectHeight = ph,
                RadiiOrUv0 = node->Style.BorderRadius.TopLeft * dpi,
                RadiiOrUv1 = node->Style.BorderRadius.TopRight * dpi,
                RadiiOrUv2 = node->Style.BorderRadius.BottomRight * dpi,
                RadiiOrUv3 = node->Style.BorderRadius.BottomLeft * dpi,
                ClipX = clipX,
                ClipY = clipY,
                ClipWidth = clipW,
                ClipHeight = clipH,
                Param0 = node->Style.ShadowOffsetX * dpi,
                Param1 = node->Style.ShadowOffsetY * dpi,
                Param2 = node->Style.ShadowBlur * dpi,
                Param3 = node->Style.ShadowSpread * dpi,
                PackedMeta = WebGpuPrimitiveInstance.PackMeta(KindShadow, PaletteSlot(node->Style.ShadowColor), 0xFFu),
                PackedFillColor = node->Style.ShadowColor.LiteralRgba8,
                PackedBorderColor = 0u,
                PackedEffects = packedFx,
            });
        }

        // Check optional NodeExt for GradientSpec & CanvasCommands.
        uint gradientSlot = 0u;
        NodeExt* nodeExt = null;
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

        // Rounded quad background / border (kind=1).
        bool hasBg = node->Style.Background.IsVisible || gradientSlot != 0u;
        bool hasBorder = node->Style.BorderWidth > 0f && node->Style.BorderColor.IsVisible;
        if ((hasBg || hasBorder) && pw > 0f && ph > 0f)
        {
            float borderPx = hasBorder ? MathF.Max(1f, MathF.Round(node->Style.BorderWidth * dpi)) : 0f;
            EmitInstance(new WebGpuPrimitiveInstance
            {
                RectX = px,
                RectY = py,
                RectWidth = pw,
                RectHeight = ph,
                RadiiOrUv0 = node->Style.BorderRadius.TopLeft * dpi,
                RadiiOrUv1 = node->Style.BorderRadius.TopRight * dpi,
                RadiiOrUv2 = node->Style.BorderRadius.BottomRight * dpi,
                RadiiOrUv3 = node->Style.BorderRadius.BottomLeft * dpi,
                ClipX = clipX,
                ClipY = clipY,
                ClipWidth = clipW,
                ClipHeight = clipH,
                Param0 = borderPx,
                PackedMeta = WebGpuPrimitiveInstance.PackMeta(
                    KindQuad,
                    PaletteSlot(node->Style.Background),
                    PaletteSlot(node->Style.BorderColor),
                    gradientSlot),
                PackedFillColor = node->Style.Background.LiteralRgba8,
                PackedBorderColor = node->Style.BorderColor.LiteralRgba8,
                PackedEffects = packedFx,
            });
        }

        // Leaf text glyph quad placeholder (kind=2) or image/video/viewport quad (kind=3).
        if (node->Kind == ElementKind.Text && node->TextUtf8Length > 0 && pw > 0f && ph > 0f)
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
                Param0 = node->Style.FontSize * dpi,
                PackedMeta = WebGpuPrimitiveInstance.PackMeta(KindGlyph, PaletteSlot(node->Style.TextColor), 0xFFu),
                PackedFillColor = node->Style.TextColor.LiteralRgba8,
                PackedEffects = packedFx,
            });
        }
        else if (node->Kind is ElementKind.Image or ElementKind.Video or ElementKind.GpuViewport && pw > 0f && ph > 0f)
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
                Param0 = node->Style.BorderRadius.TopLeft * dpi,
                PackedMeta = WebGpuPrimitiveInstance.PackMeta(KindImage, 0xFFu, 0xFFu),
                PackedFillColor = 0xFFFFFFFFu,
                PackedEffects = packedFx,
            });
        }

        float childClipX = clipX;
        float childClipY = clipY;
        float childClipW = clipW;
        float childClipH = clipH;
        if (node->Style.Overflow is OverflowMode.Clip or OverflowMode.Scroll)
        {
            IntersectClip(clipX, clipY, clipW, clipH, px, py, pw, ph, out childClipX, out childClipY, out childClipW, out childClipH);
        }

        // Emit <Canvas> 2D vector draw list commands (used by MapView, charts, custom vector art).
        if (node->Kind == ElementKind.Canvas && nodeExt != null && nodeExt->CanvasCmdCount > 0 && packet.CanvasCommands != null)
        {
            EmitCanvasCommands(in packet, nodeExt->CanvasCmdStart, nodeExt->CanvasCmdCount, box.X, box.Y, dpi, childClipX, childClipY, childClipW, childClipH, packedFx);
        }

        uint child = node->FirstChildIndex;
        int guard = 0;
        while (child != ElementNode.NoneIndex && child < packet.NodeCount && guard++ < FrameArena.MaxNodes)
        {
            EmitSubtree(in packet, child, dpi, childClipX, childClipY, childClipW, childClipH, nodeOpacity, inOverlayPass, ref overlayCount);
            child = packet.Nodes[child].NextSiblingIndex;
        }
    }

    private void EmitCanvasCommands(
        in FramePacket packet,
        uint cmdStart,
        uint cmdCount,
        float originX,
        float originY,
        float dpi,
        float baseClipX,
        float baseClipY,
        float baseClipW,
        float baseClipH,
        uint packedFx)
    {
        float curClipX = baseClipX;
        float curClipY = baseClipY;
        float curClipW = baseClipW;
        float curClipH = baseClipH;
        uint curRoundedClipSlot = 0u;
        int clipDepth = 0;

        uint end = Math.Min(cmdStart + cmdCount, packet.CanvasCommandCount);
        for (uint i = cmdStart; i < end; i++)
        {
            CanvasCommand* cmd = packet.CanvasCommands + i;
            float packedClipParam = curRoundedClipSlot;
            switch (cmd->Op)
            {
                case CanvasOp.Rect:
                case CanvasOp.Oval:
                    {
                        SnapBox(originX + cmd->P0, originY + cmd->P1, cmd->P2, cmd->P3, dpi, snap: true, out float rx, out float ry, out float rw, out float rh);
                        float radius = cmd->Op == CanvasOp.Oval ? MathF.Min(rw, rh) * 0.5f : cmd->P4 * dpi;
                        float strokePx = (cmd->Flags & CanvasFlags.StrokeActive) != 0 ? MathF.Max(1f, MathF.Round(cmd->P5 * dpi)) : 0f;
                        EmitInstance(new WebGpuPrimitiveInstance
                        {
                            RectX = rx,
                            RectY = ry,
                            RectWidth = rw,
                            RectHeight = rh,
                            RadiiOrUv0 = radius,
                            RadiiOrUv1 = radius,
                            RadiiOrUv2 = radius,
                            RadiiOrUv3 = radius,
                            ClipX = curClipX,
                            ClipY = curClipY,
                            ClipWidth = curClipW,
                            ClipHeight = curClipH,
                            Param0 = strokePx,
                            Param3 = packedClipParam,
                            PackedMeta = WebGpuPrimitiveInstance.PackMeta(KindQuad, PaletteSlot(cmd->Color), PaletteSlot(cmd->StrokeColor)),
                            PackedFillColor = cmd->Color.LiteralRgba8,
                            PackedBorderColor = cmd->StrokeColor.LiteralRgba8,
                            PackedEffects = packedFx,
                        });
                        _canvasCommandInstanceCount++;
                        break;
                    }

                case CanvasOp.Line:
                case CanvasOp.DashedLine:
                    {
                        float x0 = (originX + cmd->P0) * dpi;
                        float y0 = (originY + cmd->P1) * dpi;
                        float x1 = (originX + cmd->P2) * dpi;
                        float y1 = (originY + cmd->P3) * dpi;
                        float dx = x1 - x0;
                        float dy = y1 - y0;
                        float len = MathF.Sqrt((dx * dx) + (dy * dy));
                        float thick = MathF.Max(1f, MathF.Round(MathF.Max(1f, cmd->P4) * dpi));
                        if (len > 0.01f)
                        {
                            float cx = ((x0 + x1) * 0.5f) - (len * 0.5f);
                            float cy = ((y0 + y1) * 0.5f) - (thick * 0.5f);
                            float angle = MathF.Atan2(dy, dx);
                            EmitInstance(new WebGpuPrimitiveInstance
                            {
                                RectX = cx,
                                RectY = cy,
                                RectWidth = len,
                                RectHeight = thick,
                                ClipX = curClipX,
                                ClipY = curClipY,
                                ClipWidth = curClipW,
                                ClipHeight = curClipH,
                                Param3 = packedClipParam,
                                PackedMeta = WebGpuPrimitiveInstance.PackMeta(KindQuad, PaletteSlot(cmd->Color), 0xFFu),
                                PackedFillColor = cmd->Color.LiteralRgba8,
                                PackedEffects = WebGpuPrimitiveInstance.PackEffects(1f, angle),
                            });
                            _canvasCommandInstanceCount++;
                        }

                        break;
                    }

                case CanvasOp.ImageRect:
                    {
                        SnapBox(originX + cmd->P0, originY + cmd->P1, cmd->P2, cmd->P3, dpi, snap: true, out float ix, out float iy, out float iw, out float ih);
                        EmitInstance(new WebGpuPrimitiveInstance
                        {
                            RectX = ix,
                            RectY = iy,
                            RectWidth = iw,
                            RectHeight = ih,
                            RadiiOrUv0 = cmd->P4,
                            RadiiOrUv1 = cmd->P5,
                            RadiiOrUv2 = cmd->P6,
                            RadiiOrUv3 = cmd->P7,
                            ClipX = curClipX,
                            ClipY = curClipY,
                            ClipWidth = curClipW,
                            ClipHeight = curClipH,
                            Param3 = packedClipParam,
                            PackedMeta = WebGpuPrimitiveInstance.PackMeta(KindImage, 0xFFu, 0xFFu),
                            PackedFillColor = 0xFFFFFFFFu,
                            PackedEffects = packedFx,
                        });
                        _canvasCommandInstanceCount++;
                        break;
                    }

                case CanvasOp.PushClipRect:
                    {
                        if (clipDepth < _clipStack.Length)
                        {
                            _clipStack[clipDepth++] = new ClipFrame { X = curClipX, Y = curClipY, W = curClipW, H = curClipH, RoundedClipSlot = curRoundedClipSlot };
                        }

                        SnapBox(originX + cmd->P0, originY + cmd->P1, cmd->P2, cmd->P3, dpi, snap: true, out float cx, out float cy, out float cw, out float ch);
                        IntersectClip(curClipX, curClipY, curClipW, curClipH, cx, cy, cw, ch, out curClipX, out curClipY, out curClipW, out curClipH);
                        break;
                    }

                case CanvasOp.PushClipRoundedRect:
                    {
                        if (clipDepth < _clipStack.Length)
                        {
                            _clipStack[clipDepth++] = new ClipFrame { X = curClipX, Y = curClipY, W = curClipW, H = curClipH, RoundedClipSlot = curRoundedClipSlot };
                        }

                        SnapBox(originX + cmd->P0, originY + cmd->P1, cmd->P2, cmd->P3, dpi, snap: true, out float cx, out float cy, out float cw, out float ch);
                        IntersectClip(curClipX, curClipY, curClipW, curClipH, cx, cy, cw, ch, out curClipX, out curClipY, out curClipW, out curClipH);
                        if (_canvasClipCount < CanvasClipUniform.MaxClips)
                        {
                            var clip = new GpuRoundedClip
                            {
                                CenterX = cx + (cw * 0.5f),
                                CenterY = cy + (ch * 0.5f),
                                HalfWidth = cw * 0.5f,
                                HalfHeight = ch * 0.5f,
                                RadiusTL = cmd->P4 * dpi,
                                RadiusTR = cmd->P5 * dpi,
                                RadiusBR = cmd->P6 * dpi,
                                RadiusBL = cmd->P7 * dpi,
                                InvA = 1f,
                                InvD = 1f,
                                ParentSlot = curRoundedClipSlot,
                            };
                            _canvasClips.SetClip(_canvasClipCount, in clip);
                            _canvasClipCount++;
                            curRoundedClipSlot = (uint)_canvasClipCount;
                        }

                        break;
                    }

                case CanvasOp.PopClip:
                    if (clipDepth > 0)
                    {
                        ClipFrame prev = _clipStack[--clipDepth];
                        curClipX = prev.X;
                        curClipY = prev.Y;
                        curClipW = prev.W;
                        curClipH = prev.H;
                        curRoundedClipSlot = prev.RoundedClipSlot;
                    }
                    else
                    {
                        curClipX = baseClipX;
                        curClipY = baseClipY;
                        curClipW = baseClipW;
                        curClipH = baseClipH;
                        curRoundedClipSlot = 0u;
                    }

                    break;
            }
        }
    }

    private uint RegisterGradient(in GradientSpec spec)
    {
        if (!spec.IsActive || _gradientCount >= FrameExtrasUniform.MaxGradients)
        {
            return 0u;
        }

        int slot = _gradientCount++;
        uint pal0 = PaletteSlot(spec.Stop0);
        uint pal1 = PaletteSlot(spec.Stop1);
        uint pal2 = PaletteSlot(spec.Stop2);
        uint meta = (pal0 & 0xFFu) |
                    ((pal1 & 0xFFu) << 8) |
                    ((pal2 & 0xFFu) << 16) |
                    (((uint)spec.Kind & 0x0Fu) << 24) |
                    (((uint)spec.StopCount & 0x0Fu) << 28);

        float gx = spec.Kind == GradientKind.Linear ? MathF.Sin(spec.Param0) : spec.Param0;
        float gy = spec.Kind == GradientKind.Linear ? -MathF.Cos(spec.Param0) : spec.Param1;

        var entry = new GpuGradientEntry
        {
            PackedMeta = meta,
            Literal0 = spec.Stop0.LiteralRgba8,
            Literal1 = spec.Stop1.LiteralRgba8,
            Literal2 = spec.Stop2.LiteralRgba8,
            GeomX = gx,
            GeomY = gy,
            GeomZ = spec.Param2,
            GeomW = spec.Param3,
            Pos0 = spec.Stop0PosU16 / 65535f,
            Pos1 = spec.Stop1PosU16 / 65535f,
            Pos2 = spec.Stop2PosU16 / 65535f,
        };
        _frameExtras.SetGradient(slot, in entry);
        return (uint)(slot + 1);
    }

    private void EmitInstance(in WebGpuPrimitiveInstance inst)
    {
        if (_instanceCount == _instances.Length)
        {
            Array.Resize(ref _instances, _instances.Length * 2);
        }

        _instances[_instanceCount++] = inst;
    }

    /// <summary>
    /// Global-edge HiDPI physical pixel snapping (<c>physRight - physLeft</c>) guaranteeing zero 1px seams
    /// across fractional DPI scales (1.25×, 1.5×, 2.0×).
    /// </summary>
    public static void SnapBox(
        float x,
        float y,
        float width,
        float height,
        float dpiScale,
        bool snap,
        out float physX,
        out float physY,
        out float physWidth,
        out float physHeight)
    {
        if (!snap)
        {
            physX = x * dpiScale;
            physY = y * dpiScale;
            physWidth = MathF.Max(0f, width * dpiScale);
            physHeight = MathF.Max(0f, height * dpiScale);
            return;
        }

        float left = MathF.Round(x * dpiScale);
        float top = MathF.Round(y * dpiScale);
        float right = MathF.Round((x + width) * dpiScale);
        float bottom = MathF.Round((y + height) * dpiScale);
        physX = left;
        physY = top;
        physWidth = MathF.Max(0f, right - left);
        physHeight = MathF.Max(0f, bottom - top);
    }

    private static uint PaletteSlot(ColorToken token) =>
        token.IsLiteral ? 0xFFu : (uint)(token.PaletteIndex & 0xFFu);

    private static void IntersectClip(
        float ax, float ay, float aw, float ah,
        float bx, float by, float bw, float bh,
        out float ox, out float oy, out float ow, out float oh)
    {
        float x0 = MathF.Max(ax, bx);
        float y0 = MathF.Max(ay, by);
        float x1 = MathF.Min(ax + aw, bx + bw);
        float y1 = MathF.Min(ay + ah, by + bh);
        ox = x0;
        oy = y0;
        ow = MathF.Max(0f, x1 - x0);
        oh = MathF.Max(0f, y1 - y0);
    }
}
