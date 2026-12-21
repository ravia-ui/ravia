namespace Ravia;

/// <summary>
/// Stack-only, zero-GC 2D vector drawing surface writing blittable <see cref="CanvasCommand"/> and
/// <see cref="CanvasPoint"/> entries straight into the active <see cref="FrameArena"/> half-arena.
/// </summary>
public unsafe ref partial struct CanvasDrawContext
{
    private readonly CanvasCommand* _commands;
    private readonly CanvasPoint* _points;
    private readonly GradientSpec* _gradients;
    private readonly byte* _utf8Base;
    private readonly FrameArena? _arena;
    private readonly uint _generation;
    private readonly uint _ownedByScopeSeq;
    private readonly uint _cmdStart;
    private uint _cmdCount;
    private uint _pointCount;
    private uint _gradientCount;
    private uint _utf8ByteCount;
    private int _clipDepth;
    private int _transformDepth;
    private int _overflowClipDepth;
    private int _overflowTransformDepth;
    private bool _truncated;

    internal CanvasDrawContext(
        CanvasCommand* commands,
        CanvasPoint* points,
        GradientSpec* gradients,
        byte* utf8Base,
        FrameArena? arena,
        uint generation,
        uint currentCommandCount,
        uint currentPointCount,
        uint currentGradientCount,
        uint currentUtf8ByteCount,
        uint ownedByScopeSeq = 0u)
    {
        _commands = commands;
        _points = points;
        _gradients = gradients;
        _utf8Base = utf8Base;
        _arena = arena;
        _generation = generation;
        _ownedByScopeSeq = ownedByScopeSeq;
        _cmdStart = currentCommandCount;
        _cmdCount = currentCommandCount;
        _pointCount = currentPointCount;
        _gradientCount = currentGradientCount;
        _utf8ByteCount = currentUtf8ByteCount;
        _clipDepth = 0;
        _transformDepth = 0;
        _overflowClipDepth = 0;
        _overflowTransformDepth = 0;
        _truncated = false;
    }

    internal readonly CanvasDrawContext WithScopeOwner(uint scopeSeq) =>
        new(
            _commands,
            _points,
            _gradients,
            _utf8Base,
            _arena,
            _generation,
            _cmdCount,
            _pointCount,
            _gradientCount,
            _utf8ByteCount,
            scopeSeq);

    internal readonly bool IsActive => _commands != null;

    /// <summary>
    /// True when this drawing context was opened on a live <see cref="ElementKind.Canvas"/> node
    /// (distinguishing an empty successful canvas from a failed open at node or depth capacity).
    /// </summary>
    public readonly bool IsOpen => IsActive;

    /// <summary>Number of commands emitted into the owning <c>&lt;Canvas&gt;</c> node.</summary>
    public readonly uint EmittedCommandCount => _cmdCount - _cmdStart;

    /// <summary>True when one or more draw commands, path points, gradients, or UTF-8 text exceeded <see cref="FrameArena"/> capacity.</summary>
    public readonly bool Truncated => _truncated;

    /// <summary>
    /// Remaining live <see cref="FrameArena"/> drawing capacity for this context (returns <c>default</c>
    /// all-zero budget when <see cref="IsOpen"/> is <c>false</c> or the owning builder is stale).
    /// </summary>
    /// <remarks>
    /// <see cref="CanvasBudget.RemainingCommands"/> already deducts reserved auto-balance pop slots
    /// for currently pushed clips and transforms. Ordinary draws consume <c>1</c> command slot;
    /// <see cref="PushClipRect"/>, <see cref="PushClipRoundedRect(float, float, float, float, float)"/>, and <see cref="PushTransform"/>
    /// require <c>2</c> command slots plus depth below <c>16</c>.
    /// </remarks>
    public readonly CanvasBudget RemainingBudget
    {
        get
        {
            if (_commands == null ||
                (_arena is not null && (!_arena.IsBuilderActive(_generation) || IsBlockedByGuardedCanvasScope)))
            {
                return default;
            }

            ulong reservedCommands = (ulong)_cmdCount + (uint)_clipDepth + (uint)_transformDepth;
            uint remCommands = reservedCommands < (ulong)FrameArena.MaxCanvasCommands
                ? (uint)((ulong)FrameArena.MaxCanvasCommands - reservedCommands)
                : 0u;
            uint remPoints = _points != null && _pointCount < (uint)FrameArena.MaxCanvasPoints
                ? (uint)((ulong)FrameArena.MaxCanvasPoints - _pointCount)
                : 0u;
            uint remGradients = _gradients != null && _gradientCount < (uint)FrameArena.MaxGradients
                ? (uint)((ulong)FrameArena.MaxGradients - _gradientCount)
                : 0u;
            uint remUtf8 = _utf8Base != null && _utf8ByteCount < (uint)FrameArena.Utf8CapacityBytes
                ? (uint)((ulong)FrameArena.Utf8CapacityBytes - _utf8ByteCount)
                : 0u;
            return new CanvasBudget(remCommands, remPoints, remGradients, remUtf8);
        }
    }

    internal readonly uint FinalCommandCount => _cmdCount;
    internal readonly uint FinalPointCount => _pointCount;
    internal readonly uint FinalGradientCount => _gradientCount;
    internal readonly uint FinalUtf8ByteCount => _utf8ByteCount;
    internal readonly uint CommandStart => _cmdStart;
    internal readonly byte* Utf8BasePointer => _utf8Base;
    internal readonly FrameArena? Arena => _arena;
    internal readonly uint Generation => _generation;
    internal readonly uint CurrentUtf8ByteCount => _utf8ByteCount;
    internal readonly bool CanAcceptText =>
        _utf8Base != null &&
        (_arena is null || (_arena.IsBuilderActive(_generation) && !IsBlockedByGuardedCanvasScope));

    private readonly bool IsBlockedByGuardedCanvasScope =>
        _arena is not null &&
        (_ownedByScopeSeq == 0u
            ? _arena.ActiveCanvasScopeSeq != 0u
            : _arena.ActiveCanvasScopeSeq != _ownedByScopeSeq);

    private readonly void EnsureNotBlockedByCanvasScope()
    {
        if (_ownedByScopeSeq == 0u && _arena is not null && _arena.ActiveCanvasScopeSeq != 0u)
        {
            throw new InvalidOperationException(
                "Cannot draw through a raw CanvasDrawContext while an active CanvasScope is open; dispose the CanvasScope first.");
        }
    }

    /// <summary>Fills an axis-aligned rectangle (optionally rounded with uniform <paramref name="radius"/>).</summary>
    public void FillRect(float x, float y, float width, float height, ColorToken fill, float radius = 0f, CanvasBlendMode blendMode = CanvasBlendMode.SrcOver) =>
        DrawRoundedRect(x, y, width, height, Corners.All(radius), fill, stroke: default, strokeWidth: 0f, blendMode);

    /// <summary>Strokes an axis-aligned rectangle outline (optionally rounded with uniform <paramref name="radius"/>).</summary>
    public void StrokeRect(float x, float y, float width, float height, ColorToken stroke, float strokeWidth, float radius = 0f, CanvasBlendMode blendMode = CanvasBlendMode.SrcOver) =>
        DrawRoundedRect(x, y, width, height, Corners.All(radius), fill: default, stroke, strokeWidth, blendMode);

    /// <summary>Draws a sharp rectangle with optional <paramref name="fill"/> and/or <paramref name="stroke"/>.</summary>
    public void DrawRect(
        float x,
        float y,
        float width,
        float height,
        ColorToken fill = default,
        ColorToken stroke = default,
        float strokeWidth = 0f,
        CanvasBlendMode blendMode = CanvasBlendMode.SrcOver) =>
        DrawRoundedRect(x, y, width, height, Corners.Zero, fill, stroke, strokeWidth, blendMode);

    /// <summary>Draws a rounded rectangle with uniform <paramref name="radius"/> and optional fill and/or stroke.</summary>
    public void DrawRoundedRect(
        float x,
        float y,
        float width,
        float height,
        float radius,
        ColorToken fill = default,
        ColorToken stroke = default,
        float strokeWidth = 0f,
        CanvasBlendMode blendMode = CanvasBlendMode.SrcOver) =>
        DrawRoundedRect(x, y, width, height, Corners.All(radius), fill, stroke, strokeWidth, blendMode);

    /// <summary>Draws an asymmetric rounded rectangle with optional fill and/or stroke in a single GPU command.</summary>
    public void DrawRoundedRect(
        float x,
        float y,
        float width,
        float height,
        Corners radii,
        ColorToken fill = default,
        ColorToken stroke = default,
        float strokeWidth = 0f,
        CanvasBlendMode blendMode = CanvasBlendMode.SrcOver)
    {
        if (!AreFinite(x, y, width, height) || width <= 0f || height <= 0f)
        {
            return;
        }

        CanvasFlags flags = CanvasFlags.None;
        if (fill.IsVisible)
        {
            flags |= CanvasFlags.FillActive;
        }

        float safeStroke = float.IsFinite(strokeWidth) && strokeWidth > 0f ? strokeWidth : 0f;
        if (safeStroke > 0f && stroke.IsVisible)
        {
            flags |= CanvasFlags.StrokeActive;
        }

        if (flags == CanvasFlags.None)
        {
            return;
        }

        Emit(new CanvasCommand
        {
            Op = CanvasOp.Rect,
            Flags = flags,
            Aux = CanvasCommand.PackShapeAux(0, blendMode),
            Color = fill,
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
        });
    }

    /// <summary>Draws an axis-aligned oval/ellipse inscribed in (<paramref name="x"/>, <paramref name="y"/>, <paramref name="width"/>, <paramref name="height"/>).</summary>
    public void DrawOval(
        float x,
        float y,
        float width,
        float height,
        ColorToken fill = default,
        ColorToken stroke = default,
        float strokeWidth = 0f,
        CanvasBlendMode blendMode = CanvasBlendMode.SrcOver)
    {
        if (!AreFinite(x, y, width, height) || width <= 0f || height <= 0f)
        {
            return;
        }

        CanvasFlags flags = CanvasFlags.None;
        if (fill.IsVisible)
        {
            flags |= CanvasFlags.FillActive;
        }

        float safeStroke = float.IsFinite(strokeWidth) && strokeWidth > 0f ? strokeWidth : 0f;
        if (safeStroke > 0f && stroke.IsVisible)
        {
            flags |= CanvasFlags.StrokeActive;
        }

        if (flags == CanvasFlags.None)
        {
            return;
        }

        Emit(new CanvasCommand
        {
            Op = CanvasOp.Oval,
            Flags = flags,
            Aux = CanvasCommand.PackShapeAux(0, blendMode),
            Color = fill,
            StrokeColor = stroke,
            P0 = x,
            P1 = y,
            P2 = width,
            P3 = height,
            P4 = safeStroke,
        });
    }

    /// <summary>Draws a circle or map/studio pin centered at (<paramref name="cx"/>, <paramref name="cy"/>) with optional fill and border stroke.</summary>
    public void DrawCircle(
        float cx,
        float cy,
        float radius,
        ColorToken fill = default,
        ColorToken stroke = default,
        float strokeWidth = 0f,
        CanvasBlendMode blendMode = CanvasBlendMode.SrcOver)
    {
        if (!float.IsFinite(radius) || radius <= 0f)
        {
            return;
        }

        float d = radius * 2f;
        DrawOval(cx - radius, cy - radius, d, d, fill, stroke, strokeWidth, blendMode);
    }

    /// <summary>Draws a solid line segment from (<paramref name="x0"/>, <paramref name="y0"/>) to (<paramref name="x1"/>, <paramref name="y1"/>).</summary>
    public void DrawLine(
        float x0,
        float y0,
        float x1,
        float y1,
        float strokeWidth,
        ColorToken color,
        bool roundCaps = true)
    {
        if (!AreFinite(x0, y0, x1, y1) || !float.IsFinite(strokeWidth) || strokeWidth <= 0f || !color.IsVisible)
        {
            return;
        }

        Emit(new CanvasCommand
        {
            Op = CanvasOp.Line,
            Flags = roundCaps ? CanvasFlags.RoundCapsAndJoins : CanvasFlags.None,
            Color = color,
            P0 = x0,
            P1 = y0,
            P2 = x1,
            P3 = y1,
            P4 = strokeWidth,
        });
    }

    /// <summary>Draws a dashed line segment with optional contrast halo (<paramref name="haloColor"/>).</summary>
    public void DrawDashedLine(
        float x0,
        float y0,
        float x1,
        float y1,
        float strokeWidth,
        float dashLength,
        float gapLength,
        float phase,
        ColorToken color,
        bool roundCaps = false,
        ColorToken haloColor = default,
        float haloWidth = 0f)
    {
        if (!AreFinite(x0, y0, x1, y1) || !float.IsFinite(strokeWidth) || strokeWidth <= 0f || !color.IsVisible)
        {
            return;
        }

        float safeDash = float.IsFinite(dashLength) && dashLength > 0f ? dashLength : 4f;
        float safeGap = float.IsFinite(gapLength) && gapLength >= 0f ? gapLength : 4f;
        float safePhase = float.IsFinite(phase) ? phase : 0f;
        float safeHalo = float.IsFinite(haloWidth) && haloWidth > 0f ? haloWidth : 0f;
        CanvasFlags flags = roundCaps ? CanvasFlags.RoundCapsAndJoins : CanvasFlags.None;
        if (safeHalo > 0f && haloColor.IsVisible)
        {
            flags |= CanvasFlags.HasStrokeHalo;
        }

        Emit(new CanvasCommand
        {
            Op = CanvasOp.DashedLine,
            Flags = flags,
            Color = color,
            StrokeColor = haloColor,
            P0 = x0,
            P1 = y0,
            P2 = x1,
            P3 = y1,
            P4 = strokeWidth,
            P5 = safeDash,
            P6 = safeGap,
            P7 = safePhase,
            P8 = safeHalo,
        });
    }

    /// <summary>Draws a dashed rounded-rectangle outline with optional contrast halo (<paramref name="haloColor"/>).</summary>
    public void DrawDashedRect(
        float x,
        float y,
        float width,
        float height,
        float radius,
        float strokeWidth,
        float dashLength,
        float gapLength,
        float phase,
        ColorToken color,
        ColorToken haloColor = default)
    {
        if (!AreFinite(x, y, width, height) || width <= 0f || height <= 0f ||
            !float.IsFinite(strokeWidth) || strokeWidth <= 0f || !color.IsVisible)
        {
            return;
        }

        CanvasFlags flags = haloColor.IsVisible ? CanvasFlags.HasStrokeHalo : CanvasFlags.None;
        Emit(new CanvasCommand
        {
            Op = CanvasOp.DashedRect,
            Flags = flags,
            Color = color,
            StrokeColor = haloColor,
            P0 = x,
            P1 = y,
            P2 = width,
            P3 = height,
            P4 = SanitizeNonNegative(radius),
            P5 = strokeWidth,
            P6 = float.IsFinite(dashLength) && dashLength > 0f ? dashLength : 4f,
            P7 = float.IsFinite(gapLength) && gapLength >= 0f ? gapLength : 4f,
            P8 = float.IsFinite(phase) ? phase : 0f,
        });
    }

    /// <summary>Draws a stroked polyline with round or butt caps/joins (optionally closed or dashed).</summary>
    public void DrawPolyline(
        scoped ReadOnlySpan<CanvasPoint> points,
        float strokeWidth,
        ColorToken color,
        bool roundCapsAndJoins = true,
        bool closed = false,
        float dashLength = 0f,
        float gapLength = 0f,
        float phase = 0f)
    {
        if (points.Length < 2 || !float.IsFinite(strokeWidth) || strokeWidth <= 0f || !color.IsVisible)
        {
            return;
        }

        if (!HasCommandSlotForDraw() || _points == null)
        {
            _truncated = true;
            return;
        }

        uint available = _pointCount < FrameArena.MaxCanvasPoints
            ? (uint)FrameArena.MaxCanvasPoints - _pointCount
            : 0u;
        if (available < 2)
        {
            _truncated = true;
            return;
        }

        int copyCount = points.Length;
        if ((uint)copyCount > available)
        {
            copyCount = (int)available;
            _truncated = true;
        }

        uint ptStart = _pointCount;
        uint emittedPts = 0;
        for (int i = 0; i < copyCount; i++)
        {
            CanvasPoint pt = points[i];
            if (float.IsFinite(pt.X) && float.IsFinite(pt.Y))
            {
                _points[_pointCount++] = pt;
                emittedPts++;
            }
        }

        if (emittedPts < 2)
        {
            _pointCount = ptStart;
            return;
        }

        CanvasFlags flags = CanvasFlags.None;
        if (roundCapsAndJoins)
        {
            flags |= CanvasFlags.RoundCapsAndJoins;
        }

        if (closed)
        {
            flags |= CanvasFlags.ClosedPolyline;
        }

        Emit(new CanvasCommand
        {
            Op = CanvasOp.Polyline,
            Flags = flags,
            Color = color,
            U0 = ptStart,
            U1 = emittedPts,
            P0 = strokeWidth,
            P1 = float.IsFinite(dashLength) && dashLength > 0f ? dashLength : 0f,
            P2 = float.IsFinite(gapLength) && gapLength >= 0f ? gapLength : 0f,
            P3 = float.IsFinite(phase) ? phase : 0f,
        });
    }

    /// <summary>
    /// Blits a normalized sub-rectangle (<paramref name="srcX"/>, <paramref name="srcY"/>, <paramref name="srcWidth"/>, <paramref name="srcHeight"/>)
    /// of a resident <see cref="ImageHandle"/> into destination bounds with optional corner rounding and opacity.
    /// </summary>
    public void DrawImageRect(
        ImageHandle handle,
        float dstX,
        float dstY,
        float dstWidth,
        float dstHeight,
        float srcX = 0f,
        float srcY = 0f,
        float srcWidth = 1f,
        float srcHeight = 1f,
        float cornerRadius = 0f,
        float opacity = 1f,
        CanvasBlendMode blendMode = CanvasBlendMode.SrcOver)
    {
        if (!handle.IsValid || !AreFinite(dstX, dstY, dstWidth, dstHeight) || dstWidth <= 0f || dstHeight <= 0f)
        {
            return;
        }

        if (!AreFinite(srcX, srcY, srcWidth, srcHeight))
        {
            return;
        }

        float sx = Math.Clamp(srcX, 0f, 1f);
        float sy = Math.Clamp(srcY, 0f, 1f);
        float sw = Math.Clamp(srcWidth, 0f, 1f - sx);
        float sh = Math.Clamp(srcHeight, 0f, 1f - sy);
        if (sw <= 1e-6f || sh <= 1e-6f)
        {
            return;
        }

        Emit(new CanvasCommand
        {
            Op = CanvasOp.ImageRect,
            Flags = CanvasCommand.PackBlendModeFlags(blendMode),
            Aux = CanvasCommand.EncodeInvertedOpacity(opacity),
            U0 = handle.Id,
            U1 = handle.Generation,
            P0 = dstX,
            P1 = dstY,
            P2 = dstWidth,
            P3 = dstHeight,
            P4 = sx,
            P5 = sy,
            P6 = sw,
            P7 = sh,
            P8 = SanitizeNonNegative(cornerRadius),
        });
    }

    /// <summary>Pushes a local axis-aligned clip rectangle onto the canvas clip stack.</summary>
    public void PushClipRect(float x, float y, float width, float height)
    {
        EnsureNotBlockedByCanvasScope();
        if (_commands == null || !AreFinite(x, y, width, height) || _clipDepth >= FrameArena.MaxCanvasClipDepth)
        {
            _truncated = true;
            _overflowClipDepth++;
            return;
        }

        // Reserve command slots for this push AND all pending PopClip + PopTransform slots so truncation can never unbalance stacks.
        if ((ulong)_cmdCount + (uint)_clipDepth + (uint)_transformDepth + 2 > FrameArena.MaxCanvasCommands)
        {
            _truncated = true;
            _overflowClipDepth++;
            return;
        }

        _commands[_cmdCount++] = new CanvasCommand
        {
            Op = CanvasOp.PushClipRect,
            P0 = x,
            P1 = y,
            P2 = MathF.Max(0f, width),
            P3 = MathF.Max(0f, height),
        };
        _clipDepth++;
    }

    /// <summary>Pushes a local rounded clip rectangle with uniform <paramref name="radius"/> onto the canvas clip stack.</summary>
    public void PushClipRoundedRect(float x, float y, float width, float height, float radius) =>
        PushClipRoundedRect(x, y, width, height, Corners.All(radius));

    /// <summary>Pushes a local asymmetric rounded clip rectangle onto the canvas clip stack.</summary>
    public void PushClipRoundedRect(float x, float y, float width, float height, Corners radii)
    {
        EnsureNotBlockedByCanvasScope();
        if (_commands == null || !AreFinite(x, y, width, height) || _clipDepth >= FrameArena.MaxCanvasClipDepth)
        {
            _truncated = true;
            _overflowClipDepth++;
            return;
        }

        if ((ulong)_cmdCount + (uint)_clipDepth + (uint)_transformDepth + 2 > FrameArena.MaxCanvasCommands)
        {
            _truncated = true;
            _overflowClipDepth++;
            return;
        }

        _commands[_cmdCount++] = new CanvasCommand
        {
            Op = CanvasOp.PushClipRoundedRect,
            P0 = x,
            P1 = y,
            P2 = MathF.Max(0f, width),
            P3 = MathF.Max(0f, height),
            P4 = SanitizeNonNegative(radii.TopLeft),
            P5 = SanitizeNonNegative(radii.TopRight),
            P6 = SanitizeNonNegative(radii.BottomRight),
            P7 = SanitizeNonNegative(radii.BottomLeft),
        };
        _clipDepth++;
    }

    /// <summary>Pops the innermost clip rectangle or rounded clip from the canvas clip stack.</summary>
    public void PopClip()
    {
        EnsureNotBlockedByCanvasScope();
        if (_overflowClipDepth > 0)
        {
            _overflowClipDepth--;
            return;
        }

        if (_clipDepth <= 0)
        {
            return;
        }

        if (_commands != null && _cmdCount < FrameArena.MaxCanvasCommands)
        {
            _commands[_cmdCount++] = new CanvasCommand { Op = CanvasOp.PopClip };
        }

        _clipDepth--;
    }

    /// <summary>Automatically balances any unclosed clip and transform pushes at canvas end.</summary>
    internal void AutoBalanceClips()
    {
        _overflowTransformDepth = 0;
        _overflowClipDepth = 0;
        while (_transformDepth > 0)
        {
            PopTransform();
        }

        while (_clipDepth > 0)
        {
            PopClip();
        }
    }

    private readonly bool HasCommandSlotForDraw()
    {
        EnsureNotBlockedByCanvasScope();
        return _commands != null &&
            (ulong)_cmdCount + (uint)_clipDepth + (uint)_transformDepth + 1 <= FrameArena.MaxCanvasCommands;
    }

    private void Emit(in CanvasCommand cmd)
    {
        if (!HasCommandSlotForDraw() || _points == null)
        {
            _truncated = true;
            return;
        }

        _commands[_cmdCount++] = cmd;
    }

    private static bool AreFinite(float a, float b, float c, float d) =>
        float.IsFinite(a) && float.IsFinite(b) && float.IsFinite(c) && float.IsFinite(d);

    private static float SanitizeNonNegative(float v) =>
        float.IsFinite(v) && v > 0f ? v : 0f;
}
