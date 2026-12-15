using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace Ravia.WebGpu;

/// <summary>
/// Active canvas-local clip record tracked across interleaved <see cref="CanvasOp.ImageRect"/> splits
/// so subsequent rasterized layers replay identical clip state with balanced <c>ctx.save()</c>/<c>restore()</c>.
/// </summary>
public struct CanvasClipRecord
{
    /// <summary>True when this clip uses rounded corners (<see cref="CanvasOp.PushClipRoundedRect"/>).</summary>
    public bool IsRounded;

    /// <summary>Clip logical X origin relative to canvas top-left.</summary>
    public float X;

    /// <summary>Clip logical Y origin relative to canvas top-left.</summary>
    public float Y;

    /// <summary>Clip logical width.</summary>
    public float W;

    /// <summary>Clip logical height.</summary>
    public float H;

    /// <summary>Top-left corner radius in logical points.</summary>
    public float Rtl;

    /// <summary>Top-right corner radius in logical points.</summary>
    public float Rtr;

    /// <summary>Bottom-right corner radius in logical points.</summary>
    public float Rbr;

    /// <summary>Bottom-left corner radius in logical points.</summary>
    public float Rbl;
}

/// <summary>
/// Single ordered canvas state stack entry (either a <see cref="CanvasTransform"/> or a
/// <see cref="CanvasClipRecord"/>) preserved in exact push order across interleaved
/// <see cref="CanvasOp.ImageRect"/> layer splits.
/// </summary>
public struct CanvasStateEntry
{
    /// <summary>True when this entry represents a clip push; false for a transform push.</summary>
    public bool IsClip;

    /// <summary>
    /// Transform payload when <see cref="IsClip"/> is <c>false</c>; otherwise the composed local
    /// transform active at the exact moment this clip was pushed.
    /// </summary>
    public CanvasTransform Transform;

    /// <summary>Clip payload when <see cref="IsClip"/> is <c>true</c>.</summary>
    public CanvasClipRecord Clip;
}

/// <summary>
/// Zero-GC classifier and compact little-endian v1 binary encoder for 2D <c>&lt;Canvas&gt;</c>
/// <see cref="CanvasCommand"/> draw lists routed to the bounded <c>OffscreenCanvas</c> 2D rasterizer
/// (<c>ravia-webgpu-canvas2d.js</c>).
/// </summary>
public sealed unsafe class WebGpuCanvas2DEncoder
{
    /// <summary>Current binary wire format version (<c>1</c>).</summary>
    public const byte WireVersion = 1;

    /// <summary>Header flag bit 0: Layer 0 seeds the canvas node's solid <c>bg-*</c> color before drawing commands.</summary>
    public const byte HeaderFlagHasSeededBg = 1 << 0;

    /// <summary>Fixed binary header byte size (<c>12</c> bytes).</summary>
    public const int HeaderBytes = 12;

    private byte[] _buffer = new byte[4096];
    private int _length;

    /// <summary>Read-only span over the most recently encoded binary command buffer.</summary>
    public ReadOnlySpan<byte> EncodedBytes => _buffer.AsSpan(0, _length);

    /// <summary>
    /// Returns <c>true</c> when the <c>&lt;Canvas&gt;</c> command range requires the rich 2D rasterizer
    /// (any <c>Path</c>, <c>Polyline</c>, <c>DashedLine</c>, <c>DashedRect</c>, <c>Text</c>,
    /// <c>PushTransform</c>/<c>PopTransform</c>, non-circular <c>Oval</c>, transformed <c>Line</c>,
    /// asymmetric <c>Rect</c> radii, gradient fill/stroke, or non-<c>SrcOver</c> <see cref="CanvasBlendMode"/>).
    /// Butt-cap and round-cap <c>Line</c> commands under an identity <paramref name="nodeWorld"/> render
    /// directly on the GPU fast path via rounded capsule SDF quads.
    /// Also reports whether any command uses a non-<c>SrcOver</c> blend mode so the caller can seed solid <c>bg-*</c>
    /// into Layer 0.
    /// </summary>
    public static bool RequiresRich2DRasterizer(
        in FramePacket packet,
        uint cmdStart,
        uint cmdCount,
        in Transform2D nodeWorld,
        out bool hasNonSrcOverBlend)
    {
        hasNonSrcOverBlend = false;
        if (packet.CanvasCommands == null || cmdCount == 0 || cmdStart >= packet.CanvasCommandCount)
        {
            return false;
        }

        uint end = Math.Min(cmdStart + cmdCount, packet.CanvasCommandCount);
        bool requiresRich = false;
        bool identityWorld = nodeWorld.IsGeometricIdentity;

        for (uint i = cmdStart; i < end; i++)
        {
            CanvasCommand* cmd = packet.CanvasCommands + i;
            CanvasBlendMode blend = DecodeBlendMode(cmd);
            if (blend != CanvasBlendMode.SrcOver)
            {
                hasNonSrcOverBlend = true;
                requiresRich = true;
            }

            switch (cmd->Op)
            {
                case CanvasOp.Rect:
                    if (CanvasCommand.DecodeFillGradientIndex(cmd->Aux) != 0)
                    {
                        requiresRich = true;
                    }
                    else
                    {
                        float r0 = cmd->P4;
                        if (MathF.Abs(cmd->P5 - r0) > 0.01f ||
                            MathF.Abs(cmd->P6 - r0) > 0.01f ||
                            MathF.Abs(cmd->P7 - r0) > 0.01f)
                        {
                            requiresRich = true;
                        }
                    }

                    break;

                case CanvasOp.Oval:
                    if (CanvasCommand.DecodeFillGradientIndex(cmd->Aux) != 0 ||
                        MathF.Abs(cmd->P2 - cmd->P3) > 0.01f)
                    {
                        requiresRich = true;
                    }

                    break;

                case CanvasOp.Line:
                    if (!identityWorld)
                    {
                        requiresRich = true;
                    }

                    break;

                case CanvasOp.ImageRect:
                case CanvasOp.PushClipRect:
                case CanvasOp.PushClipRoundedRect:
                case CanvasOp.PopClip:
                    break;

                case CanvasOp.DashedLine:
                case CanvasOp.DashedRect:
                case CanvasOp.Polyline:
                case CanvasOp.Path:
                case CanvasOp.Text:
                case CanvasOp.PushTransform:
                case CanvasOp.PopTransform:
                    requiresRich = true;
                    break;
            }
        }

        return requiresRich;
    }

    /// <summary>
    /// Encodes a contiguous non-<see cref="CanvasOp.ImageRect"/> command slice into the reusable binary buffer,
    /// prepending active transform/clip stack preambles in exact push order and appending balanced pop closures
    /// in reverse LIFO order so the JS 2D context stack depth always returns to <c>0</c> (0 B steady-state GC).
    /// </summary>
    public ReadOnlySpan<byte> EncodeLayer(
        in FramePacket packet,
        uint runStart,
        uint runEnd,
        in ThemePalette palette,
        bool seedSolidBg,
        ColorToken seededBgToken,
        ReadOnlySpan<CanvasStateEntry> preambleStates,
        ReadOnlySpan<CanvasStateEntry> endingStates,
        out bool usedThemeColor)
    {
        _length = 0;
        usedThemeColor = false;

        uint seededBgRgba8 = 0u;
        byte headerFlags = 0;
        if (seedSolidBg && seededBgToken.IsVisible)
        {
            headerFlags |= HeaderFlagHasSeededBg;
            seededBgRgba8 = ResolveColorRgba8(seededBgToken, in palette, ref usedThemeColor);
        }

        // Reserve 12-byte header; fill exact commandCount after writing all commands.
        EnsureCapacity(HeaderBytes);
        _buffer[0] = WireVersion;
        _buffer[1] = headerFlags;
        _buffer[2] = 0;
        _buffer[3] = 0;
        BinaryPrimitives.WriteUInt32LittleEndian(_buffer.AsSpan(4, 4), seededBgRgba8);
        BinaryPrimitives.WriteUInt32LittleEndian(_buffer.AsSpan(8, 4), 0u);
        _length = HeaderBytes;

        uint emittedCommands = 0u;

        // 1. Replay active preamble transforms and clips in exact push order from prior layer splits.
        for (int i = 0; i < preambleStates.Length; i++)
        {
            if (preambleStates[i].IsClip)
            {
                WriteClipRecord(in preambleStates[i].Clip);
            }
            else
            {
                WritePushTransform(in preambleStates[i].Transform);
            }

            emittedCommands++;
        }

        float osTextScale = packet.OsTextScale > 0f && float.IsFinite(packet.OsTextScale)
            ? Math.Clamp(packet.OsTextScale, 0.5f, 4f)
            : 1f;

        // 2. Encode actual commands in [runStart, runEnd).
        uint clampedEnd = Math.Min(runEnd, packet.CanvasCommandCount);
        for (uint i = runStart; i < clampedEnd; i++)
        {
            CanvasCommand* cmd = packet.CanvasCommands + i;
            if (cmd->Op is CanvasOp.None or CanvasOp.ImageRect)
            {
                continue;
            }

            if (EncodeCommand(in packet, cmd, in palette, osTextScale, ref usedThemeColor))
            {
                emittedCommands++;
            }
        }

        // 3. Emit balanced closing pops in reverse LIFO order so JS ctx.save()/restore() returns to depth 0.
        for (int i = endingStates.Length - 1; i >= 0; i--)
        {
            WriteRecordHeader(endingStates[i].IsClip ? CanvasOp.PopClip : CanvasOp.PopTransform, CanvasFlags.None, 0);
            emittedCommands++;
        }

        BinaryPrimitives.WriteUInt32LittleEndian(_buffer.AsSpan(8, 4), emittedCommands);
        return _buffer.AsSpan(0, _length);
    }

    /// <summary>
    /// Computes a deterministic 128-bit FNV-1a content hash over physical dimensions, DPI scale,
    /// and the encoded binary command stream (0 B GC).
    /// </summary>
    public static void ComputeContentHash(
        uint physWidth,
        uint physHeight,
        float dpiScale,
        ReadOnlySpan<byte> encodedCommands,
        out ulong hashLo,
        out ulong hashHi)
    {
        Span<byte> prefix = stackalloc byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(prefix[0..4], physWidth);
        BinaryPrimitives.WriteUInt32LittleEndian(prefix[4..8], physHeight);
        BinaryPrimitives.WriteInt32LittleEndian(prefix[8..12], BitConverter.SingleToInt32Bits(dpiScale));

        WebGpuGlyphKey.HashUtf8(prefix, out ulong pLo, out ulong pHi);
        WebGpuGlyphKey.HashUtf8(encodedCommands, out ulong cLo, out ulong cHi);

        hashLo = pLo ^ (cLo * 1099511628211UL) ^ ((ulong)encodedCommands.Length << 17);
        hashHi = pHi ^ (cHi * 0x9E3779B97F4A7C15UL) ^ ((pLo << 13) | (pLo >> 51));
    }

    /// <summary>Extracts the <see cref="CanvasBlendMode"/> encoded in <paramref name="cmd"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static CanvasBlendMode DecodeBlendMode(CanvasCommand* cmd) =>
        cmd->Op switch
        {
            CanvasOp.Rect or CanvasOp.Oval or CanvasOp.Path => (CanvasBlendMode)((cmd->Aux >> 10) & 0x3u),
            CanvasOp.ImageRect or CanvasOp.Text => (CanvasBlendMode)(((uint)cmd->Flags >> 1) & 0x3u),
            _ => CanvasBlendMode.SrcOver,
        };

    /// <summary>Resolves a <see cref="ColorToken"/> to straight <c>0xRRGGBBAA</c> and records whether it references the theme palette.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static uint ResolveColorRgba8(ColorToken token, in ThemePalette palette, ref bool usedThemeColor)
    {
        if (token.IsLiteral)
        {
            return token.LiteralRgba8;
        }

        if (token.PaletteIndex == 0 || token.PaletteIndex >= ThemePalette.SlotCount)
        {
            return 0u;
        }

        usedThemeColor = true;
        ThemeColorRgba c = palette.GetColor((ThemeColorId)token.PaletteIndex);
        float alpha = token.HasThemeAlphaScale ? c.A * token.ThemeAlphaMultiplier : c.A;
        uint r = (uint)Math.Clamp((int)MathF.Round(c.R * 255f), 0, 255);
        uint g = (uint)Math.Clamp((int)MathF.Round(c.G * 255f), 0, 255);
        uint b = (uint)Math.Clamp((int)MathF.Round(c.B * 255f), 0, 255);
        uint a = (uint)Math.Clamp((int)MathF.Round(alpha * 255f), 0, 255);
        return (r << 24) | (g << 16) | (b << 8) | a;
    }

    private bool EncodeCommand(
        in FramePacket packet,
        CanvasCommand* cmd,
        in ThemePalette palette,
        float osTextScale,
        ref bool usedThemeColor)
    {
        switch (cmd->Op)
        {
            case CanvasOp.Rect:
                {
                    ushort gradIdx = CanvasCommand.DecodeFillGradientIndex(cmd->Aux);
                    bool hasGrad = gradIdx > 0 && gradIdx <= packet.GradientCount && packet.Gradients != null && packet.Gradients[gradIdx - 1].IsActive;
                    uint fillRgba = (cmd->Flags & CanvasFlags.FillActive) != 0 && !hasGrad
                        ? ResolveColorRgba8(cmd->Color, in palette, ref usedThemeColor)
                        : 0u;
                    uint strokeRgba = (cmd->Flags & CanvasFlags.StrokeActive) != 0
                        ? ResolveColorRgba8(cmd->StrokeColor, in palette, ref usedThemeColor)
                        : 0u;

                    WriteRecordHeader(CanvasOp.Rect, cmd->Flags, cmd->Aux);
                    WriteUInt32(fillRgba);
                    WriteUInt32(strokeRgba);
                    WriteFloat(cmd->P0);
                    WriteFloat(cmd->P1);
                    WriteFloat(cmd->P2);
                    WriteFloat(cmd->P3);
                    WriteFloat(cmd->P4);
                    WriteFloat(cmd->P5);
                    WriteFloat(cmd->P6);
                    WriteFloat(cmd->P7);
                    WriteFloat(cmd->P8);
                    WriteByte(hasGrad ? (byte)1 : (byte)0);
                    if (hasGrad)
                    {
                        WriteGradient(in packet.Gradients[gradIdx - 1], in palette, ref usedThemeColor);
                    }

                    return true;
                }

            case CanvasOp.Oval:
                {
                    ushort gradIdx = CanvasCommand.DecodeFillGradientIndex(cmd->Aux);
                    bool hasGrad = gradIdx > 0 && gradIdx <= packet.GradientCount && packet.Gradients != null && packet.Gradients[gradIdx - 1].IsActive;
                    uint fillRgba = (cmd->Flags & CanvasFlags.FillActive) != 0 && !hasGrad
                        ? ResolveColorRgba8(cmd->Color, in palette, ref usedThemeColor)
                        : 0u;
                    uint strokeRgba = (cmd->Flags & CanvasFlags.StrokeActive) != 0
                        ? ResolveColorRgba8(cmd->StrokeColor, in palette, ref usedThemeColor)
                        : 0u;

                    WriteRecordHeader(CanvasOp.Oval, cmd->Flags, cmd->Aux);
                    WriteUInt32(fillRgba);
                    WriteUInt32(strokeRgba);
                    WriteFloat(cmd->P0);
                    WriteFloat(cmd->P1);
                    WriteFloat(cmd->P2);
                    WriteFloat(cmd->P3);
                    WriteFloat(cmd->P4);
                    WriteByte(hasGrad ? (byte)1 : (byte)0);
                    if (hasGrad)
                    {
                        WriteGradient(in packet.Gradients[gradIdx - 1], in palette, ref usedThemeColor);
                    }

                    return true;
                }

            case CanvasOp.Line:
                {
                    uint col = ResolveColorRgba8(cmd->Color, in palette, ref usedThemeColor);
                    WriteRecordHeader(CanvasOp.Line, cmd->Flags, cmd->Aux);
                    WriteUInt32(col);
                    WriteFloat(cmd->P0);
                    WriteFloat(cmd->P1);
                    WriteFloat(cmd->P2);
                    WriteFloat(cmd->P3);
                    WriteFloat(cmd->P4);
                    return true;
                }

            case CanvasOp.DashedLine:
                {
                    uint col = ResolveColorRgba8(cmd->Color, in palette, ref usedThemeColor);
                    uint halo = (cmd->Flags & CanvasFlags.HasStrokeHalo) != 0
                        ? ResolveColorRgba8(cmd->StrokeColor, in palette, ref usedThemeColor)
                        : 0u;
                    WriteRecordHeader(CanvasOp.DashedLine, cmd->Flags, cmd->Aux);
                    WriteUInt32(col);
                    WriteUInt32(halo);
                    WriteFloat(cmd->P0);
                    WriteFloat(cmd->P1);
                    WriteFloat(cmd->P2);
                    WriteFloat(cmd->P3);
                    WriteFloat(cmd->P4);
                    WriteFloat(cmd->P5);
                    WriteFloat(cmd->P6);
                    WriteFloat(cmd->P7);
                    WriteFloat(cmd->P8);
                    return true;
                }

            case CanvasOp.DashedRect:
                {
                    uint col = ResolveColorRgba8(cmd->Color, in palette, ref usedThemeColor);
                    uint halo = (cmd->Flags & CanvasFlags.HasStrokeHalo) != 0
                        ? ResolveColorRgba8(cmd->StrokeColor, in palette, ref usedThemeColor)
                        : 0u;
                    WriteRecordHeader(CanvasOp.DashedRect, cmd->Flags, cmd->Aux);
                    WriteUInt32(col);
                    WriteUInt32(halo);
                    WriteFloat(cmd->P0);
                    WriteFloat(cmd->P1);
                    WriteFloat(cmd->P2);
                    WriteFloat(cmd->P3);
                    WriteFloat(cmd->P4);
                    WriteFloat(cmd->P5);
                    WriteFloat(cmd->P6);
                    WriteFloat(cmd->P7);
                    WriteFloat(cmd->P8);
                    return true;
                }

            case CanvasOp.Polyline:
                {
                    if (packet.CanvasPoints == null || cmd->U1 < 2 || (ulong)cmd->U0 + cmd->U1 > packet.CanvasPointCount)
                    {
                        return false;
                    }

                    uint col = ResolveColorRgba8(cmd->Color, in palette, ref usedThemeColor);
                    WriteRecordHeader(CanvasOp.Polyline, cmd->Flags, cmd->Aux);
                    WriteUInt32(col);
                    WriteFloat(cmd->P0);
                    WriteFloat(cmd->P1);
                    WriteFloat(cmd->P2);
                    WriteFloat(cmd->P3);
                    WriteUInt32(cmd->U1);
                    for (uint p = 0; p < cmd->U1; p++)
                    {
                        CanvasPoint pt = packet.CanvasPoints[cmd->U0 + p];
                        WriteFloat(pt.X);
                        WriteFloat(pt.Y);
                    }

                    return true;
                }

            case CanvasOp.PushClipRect:
                WriteRecordHeader(CanvasOp.PushClipRect, CanvasFlags.None, 0);
                WriteFloat(cmd->P0);
                WriteFloat(cmd->P1);
                WriteFloat(cmd->P2);
                WriteFloat(cmd->P3);
                return true;

            case CanvasOp.PushClipRoundedRect:
                WriteRecordHeader(CanvasOp.PushClipRoundedRect, CanvasFlags.None, 0);
                WriteFloat(cmd->P0);
                WriteFloat(cmd->P1);
                WriteFloat(cmd->P2);
                WriteFloat(cmd->P3);
                WriteFloat(cmd->P4);
                WriteFloat(cmd->P5);
                WriteFloat(cmd->P6);
                WriteFloat(cmd->P7);
                return true;

            case CanvasOp.PopClip:
                WriteRecordHeader(CanvasOp.PopClip, CanvasFlags.None, 0);
                return true;

            case CanvasOp.Path:
                {
                    if (packet.CanvasPoints == null || cmd->U1 == 0 || (ulong)cmd->U0 + cmd->U1 > packet.CanvasPointCount)
                    {
                        return false;
                    }

                    ushort fillGradIdx = CanvasCommand.DecodeFillGradientIndex(cmd->Aux);
                    ushort strokeGradIdx = CanvasCommand.DecodePathStrokeGradientIndex(cmd->P7);
                    bool hasFillGrad = fillGradIdx > 0 && fillGradIdx <= packet.GradientCount && packet.Gradients != null && packet.Gradients[fillGradIdx - 1].IsActive;
                    bool hasStrokeGrad = strokeGradIdx > 0 && strokeGradIdx <= packet.GradientCount && packet.Gradients != null && packet.Gradients[strokeGradIdx - 1].IsActive;

                    uint fillRgba = (cmd->Flags & CanvasFlags.FillActive) != 0 && !hasFillGrad
                        ? ResolveColorRgba8(cmd->Color, in palette, ref usedThemeColor)
                        : 0u;
                    uint strokeRgba = (cmd->Flags & CanvasFlags.StrokeActive) != 0 && !hasStrokeGrad
                        ? ResolveColorRgba8(cmd->StrokeColor, in palette, ref usedThemeColor)
                        : 0u;

                    WriteRecordHeader(CanvasOp.Path, cmd->Flags, cmd->Aux);
                    WriteUInt32(fillRgba);
                    WriteUInt32(strokeRgba);
                    WriteFloat(cmd->P0);
                    WriteFloat(cmd->P1);
                    WriteFloat(cmd->P2);
                    WriteFloat(cmd->P3);
                    WriteFloat(cmd->P4);
                    WriteFloat(cmd->P5);
                    WriteFloat(cmd->P6);
                    byte gradMask = (byte)((hasFillGrad ? 1 : 0) | (hasStrokeGrad ? 2 : 0));
                    WriteByte(gradMask);
                    if (hasFillGrad)
                    {
                        WriteGradient(in packet.Gradients[fillGradIdx - 1], in palette, ref usedThemeColor);
                    }

                    if (hasStrokeGrad)
                    {
                        WriteGradient(in packet.Gradients[strokeGradIdx - 1], in palette, ref usedThemeColor);
                    }

                    WriteUInt32(cmd->U1);
                    for (uint p = 0; p < cmd->U1; p++)
                    {
                        CanvasPoint pt = packet.CanvasPoints[cmd->U0 + p];
                        WriteFloat(pt.X);
                        WriteFloat(pt.Y);
                    }

                    return true;
                }

            case CanvasOp.Text:
                {
                    if (packet.Utf8Bytes == null || cmd->U1 == 0 || (ulong)cmd->U0 + cmd->U1 > packet.Utf8ByteCount)
                    {
                        return false;
                    }

                    uint col = ResolveColorRgba8(cmd->Color, in palette, ref usedThemeColor);
                    bool ignoreOsScale = ((uint)cmd->Flags & 1u) != 0u;
                    float effectiveScale = ignoreOsScale ? 1f : osTextScale;
                    float effectiveFontSize = cmd->P3 * effectiveScale;

                    WriteRecordHeader(CanvasOp.Text, cmd->Flags, cmd->Aux);
                    WriteUInt32(col);
                    WriteFloat(cmd->P0);
                    WriteFloat(cmd->P1);
                    WriteFloat(cmd->P2);
                    WriteFloat(effectiveFontSize);
                    WriteFloat(cmd->P4);
                    WriteFloat(cmd->P5);
                    WriteFloat(cmd->P6);
                    WriteUInt32(cmd->U1);
                    WriteBytes(new ReadOnlySpan<byte>(packet.Utf8Bytes + cmd->U0, (int)cmd->U1));
                    return true;
                }

            case CanvasOp.PushTransform:
                WriteRecordHeader(CanvasOp.PushTransform, CanvasFlags.None, 0);
                WriteFloat(cmd->P0);
                WriteFloat(cmd->P1);
                WriteFloat(cmd->P2);
                WriteFloat(cmd->P3);
                WriteFloat(cmd->P4);
                WriteFloat(cmd->P5);
                return true;

            case CanvasOp.PopTransform:
                WriteRecordHeader(CanvasOp.PopTransform, CanvasFlags.None, 0);
                return true;

            default:
                return false;
        }
    }

    /// <summary>Composes all transform entries in <paramref name="stack"/> into a single local <see cref="CanvasTransform"/>.</summary>
    internal static CanvasTransform ComposeLocalCanvasTransforms(ReadOnlySpan<CanvasStateEntry> stack)
    {
        CanvasTransform local = CanvasTransform.Identity;
        for (int i = 0; i < stack.Length; i++)
        {
            if (!stack[i].IsClip)
            {
                local = CanvasTransform.Multiply(in local, in stack[i].Transform);
            }
        }

        return local;
    }

    /// <summary>Composes a single canvas-local <paramref name="local"/> transform onto <paramref name="world"/>.</summary>
    internal static Transform2D ComposeCanvasSingleTransform(in Transform2D world, in LayoutBox box, in CanvasTransform local)
    {
        if (local.M00 == 1f && local.M01 == 0f && local.M10 == 0f && local.M11 == 1f && local.Tx == 0f && local.Ty == 0f)
        {
            return world;
        }

        float ox = box.X, oy = box.Y;
        float conjTx = ox - (local.M00 * ox) - (local.M01 * oy) + local.Tx;
        float conjTy = oy - (local.M10 * ox) - (local.M11 * oy) + local.Ty;
        return new Transform2D(
            (world.A * local.M00) + (world.B * local.M10),
            (world.A * local.M01) + (world.B * local.M11),
            (world.C * local.M00) + (world.D * local.M10),
            (world.C * local.M01) + (world.D * local.M11),
            (world.A * conjTx) + (world.B * conjTy) + world.TranslateX,
            (world.C * conjTx) + (world.D * conjTy) + world.TranslateY,
            world.Opacity);
    }

    /// <summary>Composes all active canvas-local transforms in <paramref name="stack"/> onto <paramref name="world"/>.</summary>
    internal static Transform2D ComposeCanvasTransform(in Transform2D world, in LayoutBox box, ReadOnlySpan<CanvasStateEntry> stack)
    {
        if (stack.IsEmpty) return world;
        CanvasTransform local = ComposeLocalCanvasTransforms(stack);
        return ComposeCanvasSingleTransform(in world, in box, in local);
    }

    /// <summary>Measures logical X advance of a UTF-8 text prefix using <paramref name="glyphs"/> with 0 B GC.</summary>
    internal static float MeasureSelectionPrefixAdvance(
        ReadOnlySpan<byte> prefixUtf8,
        ushort fontFamily,
        float fontSize,
        ushort fontWeight,
        WebGpuGlyphFlags flags,
        float dpi,
        WebGpuGlyphCache? glyphs,
        uint currentFrame,
        ref bool atlasGenChanged)
    {
        if (prefixUtf8.IsEmpty) return 0f;
        if (glyphs is null) return prefixUtf8.Length * fontSize * 0.56f;
        float total = 0f;
        int cursor = 0;
        while (cursor < prefixUtf8.Length)
        {
            WebGpuTextToken tok = WebGpuTextMeasure.NextToken(prefixUtf8, ref cursor);
            if (tok.Length <= 0) break;
            if (tok.IsNewline) continue;
            ReadOnlySpan<byte> cluster = prefixUtf8.Slice(tok.Start, tok.Length);
            WebGpuGlyphFlags cFlags = tok.IsColorEmoji ? (flags | WebGpuGlyphFlags.ColorEmoji) : flags;
            if (glyphs.TryGetOrRasterizeCluster(cluster, fontFamily, fontSize, fontWeight, cFlags, dpi, currentFrame, out WebGpuGlyphEntry entry, out bool genChanged))
            {
                if (genChanged) atlasGenChanged = true;
                total += entry.AdvancePx;
            }
            else
            {
                total += fontSize * 0.56f;
            }
        }

        return total;
    }

    private void WritePushTransform(in CanvasTransform t)
    {
        WriteRecordHeader(CanvasOp.PushTransform, CanvasFlags.None, 0);
        WriteFloat(t.M00);
        WriteFloat(t.M01);
        WriteFloat(t.M10);
        WriteFloat(t.M11);
        WriteFloat(t.Tx);
        WriteFloat(t.Ty);
    }

    private void WriteClipRecord(in CanvasClipRecord clip)
    {
        if (clip.IsRounded)
        {
            WriteRecordHeader(CanvasOp.PushClipRoundedRect, CanvasFlags.None, 0);
            WriteFloat(clip.X);
            WriteFloat(clip.Y);
            WriteFloat(clip.W);
            WriteFloat(clip.H);
            WriteFloat(clip.Rtl);
            WriteFloat(clip.Rtr);
            WriteFloat(clip.Rbr);
            WriteFloat(clip.Rbl);
        }
        else
        {
            WriteRecordHeader(CanvasOp.PushClipRect, CanvasFlags.None, 0);
            WriteFloat(clip.X);
            WriteFloat(clip.Y);
            WriteFloat(clip.W);
            WriteFloat(clip.H);
        }
    }

    private void WriteGradient(in GradientSpec spec, in ThemePalette palette, ref bool usedThemeColor)
    {
        uint c0 = ResolveColorRgba8(spec.Stop0, in palette, ref usedThemeColor);
        uint c1 = ResolveColorRgba8(spec.Stop1, in palette, ref usedThemeColor);
        uint c2 = spec.StopCount >= 3 ? ResolveColorRgba8(spec.Stop2, in palette, ref usedThemeColor) : c1;

        WriteByte((byte)spec.Kind);
        WriteByte(spec.StopCount);
        WriteUInt16(0);
        WriteUInt32(c0);
        WriteUInt32(c1);
        WriteUInt32(c2);
        WriteFloat(spec.Param0);
        WriteFloat(spec.Param1);
        WriteFloat(spec.Param2);
        WriteFloat(spec.Param3);
        WriteFloat(spec.Stop0PosU16 / 65535f);
        WriteFloat(spec.Stop1PosU16 / 65535f);
        WriteFloat(spec.Stop2PosU16 / 65535f);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteRecordHeader(CanvasOp op, CanvasFlags flags, ushort aux)
    {
        EnsureCapacity(_length + 4);
        _buffer[_length++] = (byte)op;
        _buffer[_length++] = (byte)flags;
        BinaryPrimitives.WriteUInt16LittleEndian(_buffer.AsSpan(_length, 2), aux);
        _length += 2;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteByte(byte v)
    {
        EnsureCapacity(_length + 1);
        _buffer[_length++] = v;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteUInt16(ushort v)
    {
        EnsureCapacity(_length + 2);
        BinaryPrimitives.WriteUInt16LittleEndian(_buffer.AsSpan(_length, 2), v);
        _length += 2;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteUInt32(uint v)
    {
        EnsureCapacity(_length + 4);
        BinaryPrimitives.WriteUInt32LittleEndian(_buffer.AsSpan(_length, 4), v);
        _length += 4;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteFloat(float v)
    {
        EnsureCapacity(_length + 4);
        BinaryPrimitives.WriteSingleLittleEndian(_buffer.AsSpan(_length, 4), v);
        _length += 4;
    }

    private void WriteBytes(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            return;
        }

        EnsureCapacity(_length + bytes.Length);
        bytes.CopyTo(_buffer.AsSpan(_length, bytes.Length));
        _length += bytes.Length;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void EnsureCapacity(int required)
    {
        if (_buffer.Length < required)
        {
            int next = _buffer.Length * 2;
            while (next < required)
            {
                next *= 2;
            }

            Array.Resize(ref _buffer, next);
        }
    }
}
