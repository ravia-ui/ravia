using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Unicode;

namespace Ravia;

/// <summary>
/// Zero-GC interpolated string handler writing UTF-8 text directly into the active <see cref="FrameArena"/>
/// slab for <see cref="CanvasDrawContext.DrawText(float, float, float, float, ColorToken, CanvasUtf8InterpolatedStringHandler, ushort, ushort, bool, TextAlign, bool, float, float, float, bool, CanvasBlendMode)"/>.
/// </summary>
[InterpolatedStringHandler]
public unsafe ref struct CanvasUtf8InterpolatedStringHandler
{
    private readonly FrameArena? _arena;
    private readonly byte* _utf8Base;
    private readonly uint _generation;
    private readonly uint _capacity;
    private readonly uint _startOffset;
    private readonly uint _expectedScopeSeq;
    private readonly uint _expectedScopeRevision;
    private uint _expectedHandlerSeq;
    private uint _writeOffset;
    private bool _overflowed;

    /// <summary>Initializes the handler from a <see cref="CanvasDrawContext"/> without capturing a <c>ref</c> field.</summary>
    public CanvasUtf8InterpolatedStringHandler(
        int literalLength,
        int formattedCount,
        scoped in CanvasDrawContext ctx,
        out bool shouldAppend)
    {
        _ = literalLength;
        _ = formattedCount;
        _arena = ctx.Arena;
        _generation = ctx.Generation;
        _utf8Base = ctx.Utf8BasePointer;
        _capacity = FrameArena.Utf8CapacityBytes;
        _startOffset = ctx.CurrentUtf8ByteCount;
        _expectedScopeSeq = 0u;
        _expectedScopeRevision = 0u;
        _expectedHandlerSeq = 0u;
        _writeOffset = _startOffset;
        _overflowed = !ctx.CanAcceptText || _startOffset > _capacity;
        shouldAppend = !_overflowed;
    }

    /// <summary>
    /// Initializes the handler from an exclusively guarded <see cref="CanvasScope"/> without
    /// capturing a <c>ref</c> field, validating the scope's generation, sequence, and revision token
    /// before writing any UTF-8 byte.
    /// </summary>
    public CanvasUtf8InterpolatedStringHandler(
        int literalLength,
        int formattedCount,
        scoped in CanvasScope scope,
        out bool shouldAppend)
    {
        _ = literalLength;
        _ = formattedCount;
        scope.ValidateActiveForInterpolatedText(
            out _arena,
            out _utf8Base,
            out _generation,
            out _startOffset,
            out _expectedScopeSeq,
            out _expectedScopeRevision,
            out _expectedHandlerSeq,
            out bool canAcceptText);
        _capacity = FrameArena.Utf8CapacityBytes;
        _writeOffset = _startOffset;
        _overflowed = !canAcceptText || _startOffset > _capacity;
        shouldAppend = !_overflowed;
    }

    /// <summary>Start byte offset within the UTF-8 slab.</summary>
    public readonly uint StartOffset => _startOffset;

    /// <summary>End byte offset within the UTF-8 slab (equals <see cref="StartOffset"/> on overflow).</summary>
    public readonly uint EndOffset => _overflowed ? _startOffset : _writeOffset;

    /// <summary>Committed UTF-8 byte length (<c>0</c> if overflowed).</summary>
    public readonly uint Length => _overflowed ? 0u : (_writeOffset - _startOffset);

    /// <summary>Returns <c>true</c> when any append exceeded the UTF-8 slab capacity and was rolled back.</summary>
    public readonly bool Overflowed => _overflowed;

    internal readonly byte* Utf8BasePointer => _utf8Base;
    internal readonly FrameArena? Arena => _arena;
    internal readonly uint Generation => _generation;
    internal readonly uint ExpectedScopeSeq => _expectedScopeSeq;
    internal readonly uint ExpectedScopeRevision => _expectedScopeRevision;
    internal readonly uint ExpectedHandlerSeq => _expectedHandlerSeq;

    private readonly bool IsTargetValid =>
        !_overflowed &&
        _utf8Base != null &&
        (_arena is null || _arena.IsBuilderActive(_generation)) &&
        (_expectedScopeSeq == 0u
            ? (_arena is null || _arena.ActiveCanvasScopeSeq == 0u)
            : (_arena is not null &&
               _arena.IsCanvasScopeCurrent(_generation, _expectedScopeSeq, _expectedScopeRevision) &&
               _arena.ActiveCanvasTextHandlerSeq == _expectedHandlerSeq));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryBeginWrite()
    {
        if (!IsTargetValid)
        {
            Rollback();
            return false;
        }

        if (_expectedScopeSeq != 0u)
        {
            _expectedHandlerSeq = _arena!.AcquireCanvasTextHandlerSeq();
        }

        return true;
    }

    /// <summary>Appends a UTF-16 string literal encoded as UTF-8 into the arena slab.</summary>
    public bool AppendLiteral(string value) => AppendUtf16Span(value.AsSpan());

    /// <summary>Appends a nullable UTF-16 string encoded as UTF-8 into the arena slab.</summary>
    public bool AppendFormatted(string? value) => AppendUtf16Span(value.AsSpan());

    /// <summary>Appends a UTF-16 character span encoded as UTF-8 into the arena slab.</summary>
    public bool AppendFormatted(ReadOnlySpan<char> value) => AppendUtf16Span(value);

    /// <summary>Appends a boolean value directly as UTF-8 (<c>"True"</c> or <c>"False"</c>) with zero heap allocations.</summary>
    public bool AppendFormatted(bool value) => AppendFormatted(value ? "True"u8 : "False"u8);

    /// <summary>Appends a nullable boolean value directly as UTF-8 (writing nothing when <c>null</c>).</summary>
    public bool AppendFormatted(bool? value)
    {
        if (!value.HasValue)
        {
            if (!IsTargetValid)
            {
                Rollback();
                return false;
            }

            return true;
        }

        return AppendFormatted(value.Value);
    }

    /// <summary>Appends pre-encoded UTF-8 bytes directly into the arena slab.</summary>
    public bool AppendFormatted(ReadOnlySpan<byte> value)
    {
        if (!TryBeginWrite())
        {
            return false;
        }

        if (value.IsEmpty)
        {
            return true;
        }

        if (!Utf8.IsValid(value))
        {
            Rollback();
            return false;
        }

        uint remaining = _capacity - _writeOffset;
        if ((uint)value.Length > remaining)
        {
            Rollback();
            return false;
        }

        value.CopyTo(new Span<byte>(_utf8Base + _writeOffset, value.Length));
        _writeOffset += (uint)value.Length;
        return true;
    }

    /// <summary>Formats an <see cref="IUtf8SpanFormattable"/> value directly to UTF-8 with 0 B GC.</summary>
    public bool AppendFormatted<T>(T value, ReadOnlySpan<char> format = default)
        where T : IUtf8SpanFormattable
    {
        if (!TryBeginWrite())
        {
            return false;
        }

        int remaining = (int)(_capacity - _writeOffset);
        Span<byte> destination = new(_utf8Base + _writeOffset, remaining);
        if (!value.TryFormat(destination, out int bytesWritten, format, CultureInfo.InvariantCulture))
        {
            Rollback();
            return false;
        }

        _writeOffset += (uint)bytesWritten;
        return true;
    }

    /// <summary>Formats a nullable <see cref="IUtf8SpanFormattable"/> value directly to UTF-8 with 0 B GC.</summary>
    public bool AppendFormatted<T>(T? value, ReadOnlySpan<char> format = default)
        where T : struct, IUtf8SpanFormattable
    {
        if (!value.HasValue)
        {
            if (!IsTargetValid)
            {
                Rollback();
                return false;
            }

            return true;
        }

        return AppendFormatted(value.Value, format);
    }

    private bool AppendUtf16Span(ReadOnlySpan<char> source)
    {
        if (!TryBeginWrite())
        {
            return false;
        }

        if (source.IsEmpty)
        {
            return true;
        }

        int remaining = (int)(_capacity - _writeOffset);
        Span<byte> destination = new(_utf8Base + _writeOffset, remaining);
        System.Buffers.OperationStatus status = Utf8.FromUtf16(
            source,
            destination,
            out _,
            out int bytesWritten,
            replaceInvalidSequences: true,
            isFinalBlock: true);
        if (status != System.Buffers.OperationStatus.Done)
        {
            Rollback();
            return false;
        }

        _writeOffset += (uint)bytesWritten;
        return true;
    }

    private void Rollback()
    {
        _overflowed = true;
        _writeOffset = _startOffset;
    }
}

public unsafe ref partial struct CanvasDrawContext
{
    /// <summary>Pushes a canvas-local 2D affine transform onto the transform stack (origin-conjugated around canvas top-left).</summary>
    public void PushTransform(in CanvasTransform transform)
    {
        EnsureNotBlockedByCanvasScope();
        if (_commands == null || _transformDepth >= FrameArena.MaxCanvasTransformDepth)
        {
            _truncated = true;
            _overflowTransformDepth++;
            return;
        }

        if ((ulong)_cmdCount + (uint)_clipDepth + (uint)_transformDepth + 2 > FrameArena.MaxCanvasCommands)
        {
            _truncated = true;
            _overflowTransformDepth++;
            return;
        }

        _commands[_cmdCount++] = new CanvasCommand
        {
            Op = CanvasOp.PushTransform,
            P0 = transform.M00,
            P1 = transform.M01,
            P2 = transform.M10,
            P3 = transform.M11,
            P4 = transform.Tx,
            P5 = transform.Ty,
        };
        _transformDepth++;
    }

    /// <summary>Pops the innermost canvas-local 2D affine transform pushed via <see cref="PushTransform(in CanvasTransform)"/>.</summary>
    public void PopTransform()
    {
        EnsureNotBlockedByCanvasScope();
        if (_overflowTransformDepth > 0)
        {
            _overflowTransformDepth--;
            return;
        }

        if (_transformDepth <= 0)
        {
            return;
        }

        if (_commands != null && _cmdCount < FrameArena.MaxCanvasCommands)
        {
            _commands[_cmdCount++] = new CanvasCommand { Op = CanvasOp.PopTransform };
        }

        _transformDepth--;
    }

    /// <summary>Fills a sharp rectangle with an analytical GPU <see cref="GradientSpec"/> (<c>O(1)</c> theme swap).</summary>
    public void FillRectGradient(
        float x,
        float y,
        float width,
        float height,
        in GradientSpec gradient,
        CanvasBlendMode blendMode = CanvasBlendMode.SrcOver) =>
        FillRoundedRectGradient(x, y, width, height, Corners.Zero, in gradient, stroke: default, strokeWidth: 0f, blendMode);

    /// <summary>Fills a uniformly rounded rectangle with an analytical GPU <see cref="GradientSpec"/> (<c>O(1)</c> theme swap).</summary>
    public void FillRoundedRectGradient(
        float x,
        float y,
        float width,
        float height,
        float radius,
        in GradientSpec gradient,
        CanvasBlendMode blendMode = CanvasBlendMode.SrcOver) =>
        FillRoundedRectGradient(x, y, width, height, Corners.All(radius), in gradient, stroke: default, strokeWidth: 0f, blendMode);

    /// <summary>Fills an asymmetric rounded rectangle with an analytical GPU <see cref="GradientSpec"/> and optional border stroke.</summary>
    public void FillRoundedRectGradient(
        float x,
        float y,
        float width,
        float height,
        Corners radii,
        in GradientSpec gradient,
        ColorToken stroke = default,
        float strokeWidth = 0f,
        CanvasBlendMode blendMode = CanvasBlendMode.SrcOver)
    {
        if (!AreFinite(x, y, width, height) || width <= 0f || height <= 0f || !gradient.IsActive)
        {
            return;
        }

        if (!HasCommandSlotForDraw() || _gradients == null || _gradientCount >= FrameArena.MaxGradients)
        {
            _truncated = true;
            return;
        }

        ushort gradIdx = PushGradientUnchecked(in gradient);
        CanvasFlags flags = CanvasFlags.FillActive;
        float safeStroke = float.IsFinite(strokeWidth) && strokeWidth > 0f ? strokeWidth : 0f;
        if (safeStroke > 0f && stroke.IsVisible)
        {
            flags |= CanvasFlags.StrokeActive;
        }

        _commands[_cmdCount++] = new CanvasCommand
        {
            Op = CanvasOp.Rect,
            Flags = flags,
            Aux = CanvasCommand.PackShapeAux(gradIdx, blendMode),
            StrokeColor = stroke,
            P0 = x,
            P1 = y,
            P2 = width,
            P3 = height,
            P4 = SanitizeNonNegative(radii.TopLeft),
            P5 = SanitizeNonNegative(radii.TopRight),
            P6 = SanitizeNonNegative(radii.BottomRight),
            P7 = SanitizeNonNegative(radii.BottomLeft),
            P8 = safeStroke,
        };
    }

    /// <summary>Fills an oval/ellipse with an analytical GPU <see cref="GradientSpec"/> and optional stroke.</summary>
    public void FillOvalGradient(
        float x,
        float y,
        float width,
        float height,
        in GradientSpec gradient,
        ColorToken stroke = default,
        float strokeWidth = 0f,
        CanvasBlendMode blendMode = CanvasBlendMode.SrcOver)
    {
        if (!AreFinite(x, y, width, height) || width <= 0f || height <= 0f || !gradient.IsActive)
        {
            return;
        }

        if (!HasCommandSlotForDraw() || _gradients == null || _gradientCount >= FrameArena.MaxGradients)
        {
            _truncated = true;
            return;
        }

        ushort gradIdx = PushGradientUnchecked(in gradient);
        CanvasFlags flags = CanvasFlags.FillActive;
        float safeStroke = float.IsFinite(strokeWidth) && strokeWidth > 0f ? strokeWidth : 0f;
        if (safeStroke > 0f && stroke.IsVisible)
        {
            flags |= CanvasFlags.StrokeActive;
        }

        _commands[_cmdCount++] = new CanvasCommand
        {
            Op = CanvasOp.Oval,
            Flags = flags,
            Aux = CanvasCommand.PackShapeAux(gradIdx, blendMode),
            StrokeColor = stroke,
            P0 = x,
            P1 = y,
            P2 = width,
            P3 = height,
            P4 = safeStroke,
        };
    }

    /// <summary>Fills a Bezier <see cref="CanvasPath"/> with a solid <see cref="ColorToken"/>.</summary>
    public void FillPath(
        CanvasPath path,
        ColorToken fill,
        CanvasFillRule fillRule = CanvasFillRule.NonZero,
        float opacity = 1f,
        CanvasBlendMode blendMode = CanvasBlendMode.SrcOver)
    {
        if (path is null || path.IsEmpty || !fill.IsVisible)
        {
            return;
        }

        GradientSpec noGrad = default;
        EmitPathInternal(
            path.Packets,
            fill,
            in noGrad,
            stroke: default,
            in noGrad,
            strokeWidth: 0f,
            fillRule,
            CanvasLineCap.Butt,
            CanvasLineJoin.Miter,
            miterLimit: 4f,
            dashLength: 0f,
            gapLength: 0f,
            dashPhase: 0f,
            opacity,
            blendMode);
    }

    /// <summary>Fills a Bezier <see cref="CanvasPath"/> with a linear or radial <see cref="GradientSpec"/>.</summary>
    public void FillPath(
        CanvasPath path,
        in GradientSpec fillGradient,
        CanvasFillRule fillRule = CanvasFillRule.NonZero,
        float opacity = 1f,
        CanvasBlendMode blendMode = CanvasBlendMode.SrcOver)
    {
        if (path is null || path.IsEmpty || !fillGradient.IsActive)
        {
            return;
        }

        GradientSpec noGrad = default;
        EmitPathInternal(
            path.Packets,
            fill: default,
            in fillGradient,
            stroke: default,
            in noGrad,
            strokeWidth: 0f,
            fillRule,
            CanvasLineCap.Butt,
            CanvasLineJoin.Miter,
            miterLimit: 4f,
            dashLength: 0f,
            gapLength: 0f,
            dashPhase: 0f,
            opacity,
            blendMode);
    }

    /// <summary>Strokes a Bezier <see cref="CanvasPath"/> with a solid <see cref="ColorToken"/> and optional dash pattern.</summary>
    public void StrokePath(
        CanvasPath path,
        float strokeWidth,
        ColorToken color,
        CanvasLineCap cap = CanvasLineCap.Butt,
        CanvasLineJoin join = CanvasLineJoin.Miter,
        float miterLimit = 4f,
        float dashLength = 0f,
        float gapLength = 0f,
        float dashPhase = 0f,
        float opacity = 1f,
        CanvasBlendMode blendMode = CanvasBlendMode.SrcOver)
    {
        if (path is null || path.IsEmpty || !float.IsFinite(strokeWidth) || strokeWidth <= 0f || !color.IsVisible)
        {
            return;
        }

        GradientSpec noGrad = default;
        EmitPathInternal(
            path.Packets,
            fill: default,
            in noGrad,
            stroke: color,
            in noGrad,
            strokeWidth,
            CanvasFillRule.NonZero,
            cap,
            join,
            miterLimit,
            dashLength,
            gapLength,
            dashPhase,
            opacity,
            blendMode);
    }

    /// <summary>Strokes a Bezier <see cref="CanvasPath"/> with a linear or radial <see cref="GradientSpec"/> and optional dash pattern.</summary>
    public void StrokePath(
        CanvasPath path,
        float strokeWidth,
        in GradientSpec strokeGradient,
        CanvasLineCap cap = CanvasLineCap.Butt,
        CanvasLineJoin join = CanvasLineJoin.Miter,
        float miterLimit = 4f,
        float dashLength = 0f,
        float gapLength = 0f,
        float dashPhase = 0f,
        float opacity = 1f,
        CanvasBlendMode blendMode = CanvasBlendMode.SrcOver)
    {
        if (path is null || path.IsEmpty || !float.IsFinite(strokeWidth) || strokeWidth <= 0f || !strokeGradient.IsActive)
        {
            return;
        }

        GradientSpec noGrad = default;
        EmitPathInternal(
            path.Packets,
            fill: default,
            in noGrad,
            stroke: default,
            in strokeGradient,
            strokeWidth,
            CanvasFillRule.NonZero,
            cap,
            join,
            miterLimit,
            dashLength,
            gapLength,
            dashPhase,
            opacity,
            blendMode);
    }

    /// <summary>Draws a Bezier <see cref="CanvasPath"/> with optional solid fill and/or stroke in a single atomic command.</summary>
    public void DrawPath(
        CanvasPath path,
        ColorToken fill = default,
        ColorToken stroke = default,
        float strokeWidth = 0f,
        CanvasFillRule fillRule = CanvasFillRule.NonZero,
        CanvasLineCap cap = CanvasLineCap.Butt,
        CanvasLineJoin join = CanvasLineJoin.Miter,
        float miterLimit = 4f,
        float dashLength = 0f,
        float gapLength = 0f,
        float dashPhase = 0f,
        float opacity = 1f,
        CanvasBlendMode blendMode = CanvasBlendMode.SrcOver)
    {
        if (path is null || path.IsEmpty)
        {
            return;
        }

        GradientSpec noGrad = default;
        EmitPathInternal(
            path.Packets,
            fill,
            in noGrad,
            stroke,
            in noGrad,
            strokeWidth,
            fillRule,
            cap,
            join,
            miterLimit,
            dashLength,
            gapLength,
            dashPhase,
            opacity,
            blendMode);
    }

    /// <summary>Draws a Bezier <see cref="CanvasPath"/> with optional gradient/solid fill and stroke in a single atomic command.</summary>
    public void DrawPath(
        CanvasPath path,
        in GradientSpec fillGradient,
        in GradientSpec strokeGradient,
        ColorToken fill = default,
        ColorToken stroke = default,
        float strokeWidth = 0f,
        CanvasFillRule fillRule = CanvasFillRule.NonZero,
        CanvasLineCap cap = CanvasLineCap.Butt,
        CanvasLineJoin join = CanvasLineJoin.Miter,
        float miterLimit = 4f,
        float dashLength = 0f,
        float gapLength = 0f,
        float dashPhase = 0f,
        float opacity = 1f,
        CanvasBlendMode blendMode = CanvasBlendMode.SrcOver)
    {
        if (path is null || path.IsEmpty)
        {
            return;
        }

        EmitPathInternal(
            path.Packets,
            fill,
            in fillGradient,
            stroke,
            in strokeGradient,
            strokeWidth,
            fillRule,
            cap,
            join,
            miterLimit,
            dashLength,
            gapLength,
            dashPhase,
            opacity,
            blendMode);
    }

    /// <summary>Draws pre-encoded UTF-8 text inside <c>&lt;Canvas&gt;</c> using the native BiDi / OS-fallback glyph atlas (0 B GC).</summary>
    public void DrawText(
        float x,
        float y,
        float maxWidth,
        float fontSizePx,
        ColorToken color,
        scoped ReadOnlySpan<byte> text,
        ushort fontFamilyId = 0,
        ushort fontWeight = 400,
        bool italic = false,
        TextAlign align = TextAlign.Start,
        bool rtl = false,
        float lineHeightMultiplier = 1.25f,
        float letterSpacingPx = 0f,
        float opacity = 1f,
        bool ignoreOsTextScale = false,
        CanvasBlendMode blendMode = CanvasBlendMode.SrcOver)
    {
        EnsureNotBlockedByCanvasScope();
        if (text.IsEmpty || !AreFinite(x, y, maxWidth, fontSizePx) || fontSizePx <= 0f || !color.IsVisible)
        {
            return;
        }

        if (!Utf8.IsValid(text))
        {
            return;
        }

        if (!HasCommandSlotForDraw() ||
            _utf8Base == null ||
            (ulong)_utf8ByteCount + (uint)text.Length > FrameArena.Utf8CapacityBytes)
        {
            _truncated = true;
            return;
        }

        uint utf8Start = _utf8ByteCount;
        text.CopyTo(new Span<byte>(_utf8Base + utf8Start, text.Length));
        _utf8ByteCount += (uint)text.Length;

        EmitTextCommand(
            x,
            y,
            maxWidth,
            fontSizePx,
            color,
            utf8Start,
            (uint)text.Length,
            fontFamilyId,
            fontWeight,
            italic,
            align,
            rtl,
            lineHeightMultiplier,
            letterSpacingPx,
            opacity,
            ignoreOsTextScale,
            blendMode);
    }

    /// <summary>Draws zero-GC interpolated UTF-8 text inside <c>&lt;Canvas&gt;</c> using the native BiDi / OS-fallback glyph atlas.</summary>
    public void DrawText(
        float x,
        float y,
        float maxWidth,
        float fontSizePx,
        ColorToken color,
        [InterpolatedStringHandlerArgument("")] scoped CanvasUtf8InterpolatedStringHandler text,
        ushort fontFamilyId = 0,
        ushort fontWeight = 400,
        bool italic = false,
        TextAlign align = TextAlign.Start,
        bool rtl = false,
        float lineHeightMultiplier = 1.25f,
        float letterSpacingPx = 0f,
        float opacity = 1f,
        bool ignoreOsTextScale = false,
        CanvasBlendMode blendMode = CanvasBlendMode.SrcOver)
    {
        EnsureNotBlockedByCanvasScope();
        if (text.Overflowed)
        {
            _truncated = true;
            return;
        }

        if (text.Length == 0 || !AreFinite(x, y, maxWidth, fontSizePx) || fontSizePx <= 0f || !color.IsVisible)
        {
            return;
        }

        if (!ReferenceEquals(text.Arena, _arena) ||
            text.Generation != _generation ||
            text.ExpectedScopeSeq != _ownedByScopeSeq ||
            text.Utf8BasePointer != _utf8Base ||
            text.StartOffset != _utf8ByteCount)
        {
            _truncated = true;
            return;
        }

        if (!HasCommandSlotForDraw())
        {
            _truncated = true;
            return;
        }

        uint utf8Start = text.StartOffset;
        uint utf8Len = text.Length;
        _utf8ByteCount = text.EndOffset;

        EmitTextCommand(
            x,
            y,
            maxWidth,
            fontSizePx,
            color,
            utf8Start,
            utf8Len,
            fontFamilyId,
            fontWeight,
            italic,
            align,
            rtl,
            lineHeightMultiplier,
            letterSpacingPx,
            opacity,
            ignoreOsTextScale,
            blendMode);
    }

    private void EmitPathInternal(
        ReadOnlySpan<CanvasPoint> packets,
        ColorToken fill,
        in GradientSpec fillGradient,
        ColorToken stroke,
        in GradientSpec strokeGradient,
        float strokeWidth,
        CanvasFillRule fillRule,
        CanvasLineCap cap,
        CanvasLineJoin join,
        float miterLimit,
        float dashLength,
        float gapLength,
        float dashPhase,
        float opacity,
        CanvasBlendMode blendMode)
    {
        if (packets.IsEmpty)
        {
            return;
        }

        bool fillGradActive = fillGradient.IsActive;
        bool fillActive = fillGradActive || fill.IsVisible;
        float safeStrokeW = float.IsFinite(strokeWidth) && strokeWidth > 0f ? strokeWidth : 0f;
        bool strokeGradActive = safeStrokeW > 0f && strokeGradient.IsActive;
        bool strokeActive = safeStrokeW > 0f && (strokeGradActive || stroke.IsVisible);
        if (!fillActive && !strokeActive)
        {
            return;
        }

        float safeOpacity = float.IsFinite(opacity) ? Math.Clamp(opacity, 0f, 1f) : 1f;
        if (safeOpacity <= 0.001f)
        {
            return;
        }

        uint neededGradients = (fillGradActive ? 1u : 0u) + (strokeGradActive ? 1u : 0u);
        // Atomic all-or-nothing check: never emit partial verb packets or commands on capacity overflow.
        if (!HasCommandSlotForDraw() ||
            _points == null ||
            (ulong)_pointCount + (uint)packets.Length > FrameArena.MaxCanvasPoints ||
            (neededGradients > 0 && (_gradients == null || (ulong)_gradientCount + neededGradients > FrameArena.MaxGradients)))
        {
            _truncated = true;
            return;
        }

        uint pointStart = _pointCount;
        packets.CopyTo(new Span<CanvasPoint>(_points + pointStart, packets.Length));
        _pointCount += (uint)packets.Length;

        ushort fillGradIdx = fillGradActive ? PushGradientUnchecked(in fillGradient) : (ushort)0;
        ushort strokeGradIdx = strokeGradActive ? PushGradientUnchecked(in strokeGradient) : (ushort)0;

        CanvasFlags flags = CanvasFlags.None;
        if (fillActive)
        {
            flags |= CanvasFlags.FillActive;
        }

        if (strokeActive)
        {
            flags |= CanvasFlags.StrokeActive;
        }

        float safeDash = float.IsFinite(dashLength) && dashLength > 0f ? dashLength : 0f;
        float safeGap = float.IsFinite(gapLength) && gapLength > 0f ? gapLength : 0f;
        if (strokeActive && safeDash > 0f && safeGap > 0f)
        {
            flags |= CanvasFlags.HasDash;
        }

        float safeMiter = float.IsFinite(miterLimit) && miterLimit > 0f ? miterLimit : 4f;
        float safePhase = float.IsFinite(dashPhase) ? dashPhase : 0f;

        _commands[_cmdCount++] = new CanvasCommand
        {
            Op = CanvasOp.Path,
            Flags = flags,
            Aux = CanvasCommand.PackShapeAux(fillGradIdx, blendMode, fillRule),
            Color = fill,
            StrokeColor = stroke,
            U0 = pointStart,
            U1 = (uint)packets.Length,
            P0 = safeStrokeW,
            P1 = safeMiter,
            P2 = safeDash,
            P3 = safeGap,
            P4 = safePhase,
            P5 = safeOpacity,
            P6 = CanvasCommand.EncodePathCapJoin(cap, join),
            P7 = strokeGradIdx,
            P8 = 0f,
        };
    }

    private void EmitTextCommand(
        float x,
        float y,
        float maxWidth,
        float fontSizePx,
        ColorToken color,
        uint utf8Start,
        uint utf8Length,
        ushort fontFamilyId,
        ushort fontWeight,
        bool italic,
        TextAlign align,
        bool rtl,
        float lineHeightMultiplier,
        float letterSpacingPx,
        float opacity,
        bool ignoreOsTextScale,
        CanvasBlendMode blendMode)
    {
        float safeOpacity = float.IsFinite(opacity) ? Math.Clamp(opacity, 0f, 1f) : 1f;
        float safeLineHeight = float.IsFinite(lineHeightMultiplier) && lineHeightMultiplier > 0f
            ? lineHeightMultiplier
            : 1.25f;
        float safeLetterSpacing = float.IsFinite(letterSpacingPx) ? letterSpacingPx : 0f;

        _commands[_cmdCount++] = new CanvasCommand
        {
            Op = CanvasOp.Text,
            Flags = CanvasCommand.PackBlendModeFlags(blendMode, ignoreOsTextScale),
            Aux = CanvasCommand.PackTextAux(fontFamilyId, fontWeight, italic, align, rtl),
            Color = color,
            U0 = utf8Start,
            U1 = utf8Length,
            P0 = x,
            P1 = y,
            P2 = SanitizeNonNegative(maxWidth),
            P3 = fontSizePx,
            P4 = safeLineHeight,
            P5 = safeLetterSpacing,
            P6 = safeOpacity,
            P7 = 0f,
            P8 = 0f,
        };
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ushort PushGradientUnchecked(in GradientSpec gradient)
    {
        _gradients[_gradientCount] = gradient;
        _gradientCount++;
        return (ushort)_gradientCount;
    }
}
