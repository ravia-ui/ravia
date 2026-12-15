using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace Ravia.Web;

/// <summary>
/// Zero-GC binary encoder serializing <see cref="FramePacket"/> 2D <c>&lt;Canvas&gt;</c> draw commands
/// into the compact v1 little-endian stream consumed by <c>ravia-web-canvas2d.js</c> on HTML
/// <c>&lt;canvas&gt;</c> elements, computing a 64-bit FNV-1a content hash so unchanged frames emit
/// zero <see cref="WebDomPatchOp.SyncCanvas"/> patches.
/// </summary>
internal sealed unsafe class WebCanvas2DEncoder
{
    private const byte FormatVersion = 1;
    private byte[] _buffer = new byte[4096];
    private int _length;

    public ReadOnlySpan<byte> EncodedBytes => _buffer.AsSpan(0, _length);

    public bool Encode(
        in FramePacket packet,
        uint cmdStart,
        uint cmdEnd,
        in ThemePalette palette,
        float osTextScale,
        out ulong contentHash,
        out bool usedThemeColor)
    {
        _length = 0;
        contentHash = 0UL;
        usedThemeColor = false;

        if (packet.CanvasCommands == null || cmdEnd <= cmdStart || cmdEnd > packet.CanvasCommandCount)
        {
            return false;
        }

        float safeTextScale = float.IsFinite(osTextScale) && osTextScale > 0f ? osTextScale : 1f;
        EnsureCapacity(12);
        _length = 12;

        uint writtenCount = 0u;
        for (uint i = cmdStart; i < cmdEnd; i++)
        {
            CanvasCommand* cmd = packet.CanvasCommands + i;
            if (EncodeCommand(in packet, cmd, in palette, safeTextScale, ref usedThemeColor))
            {
                writtenCount++;
            }
        }

        if (writtenCount == 0u)
        {
            _length = 0;
            return false;
        }

        // 12-byte header: [version:u8][flags:u8][reserved:u16][seededBg:u32][cmdCount:u32].
        _buffer[0] = FormatVersion;
        _buffer[1] = 0;
        _buffer[2] = 0;
        _buffer[3] = 0;
        BinaryPrimitives.WriteUInt32LittleEndian(_buffer.AsSpan(4, 4), 0u);
        BinaryPrimitives.WriteUInt32LittleEndian(_buffer.AsSpan(8, 4), writtenCount);

        contentHash = ComputeFnv1a(_buffer.AsSpan(0, _length));
        return true;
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
                    float effectiveFontSize = cmd->P3 * (ignoreOsScale ? 1f : osTextScale);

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

    private static uint ResolveColorRgba8(ColorToken token, in ThemePalette palette, ref bool usedThemeColor)
    {
        if (!token.IsVisible)
        {
            return 0u;
        }

        if (token.IsLiteral)
        {
            return token.LiteralRgba8;
        }

        usedThemeColor = true;
        ThemeColorRgba c = palette.Resolve(token);
        uint r = (uint)Math.Clamp((int)MathF.Round(c.R * 255f), 0, 255);
        uint g = (uint)Math.Clamp((int)MathF.Round(c.G * 255f), 0, 255);
        uint b = (uint)Math.Clamp((int)MathF.Round(c.B * 255f), 0, 255);
        uint a = (uint)Math.Clamp((int)MathF.Round(c.A * 255f), 0, 255);
        return (r << 24) | (g << 16) | (b << 8) | a;
    }

    private static ulong ComputeFnv1a(ReadOnlySpan<byte> bytes)
    {
        ulong hash = 14695981039346656037UL;
        for (int i = 0; i < bytes.Length; i++)
        {
            hash ^= bytes[i];
            hash *= 1099511628211UL;
        }

        return hash;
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
