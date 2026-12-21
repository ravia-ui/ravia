using System.Runtime.CompilerServices;

namespace Ravia;

public unsafe ref partial struct CanvasScope
{
    /// <summary>Pushes a canvas-local 2D affine transform onto the transform stack (origin-conjugated around canvas top-left).</summary>
    public void PushTransform(in CanvasTransform transform)
    {
        EnsureLiveAndAdvanceRevision();
        if (!_isOpen)
        {
            return;
        }

        _ctx.PushTransform(in transform);
    }

    /// <summary>Pops the innermost canvas-local 2D affine transform pushed via <see cref="PushTransform(in CanvasTransform)"/>.</summary>
    public void PopTransform()
    {
        EnsureLiveAndAdvanceRevision();
        if (!_isOpen)
        {
            return;
        }

        _ctx.PopTransform();
    }

    /// <summary>Fills a sharp rectangle with an analytical GPU <see cref="GradientSpec"/> (<c>O(1)</c> theme swap).</summary>
    public void FillRectGradient(
        float x,
        float y,
        float width,
        float height,
        in GradientSpec gradient,
        CanvasBlendMode blendMode = CanvasBlendMode.SrcOver)
    {
        EnsureLiveAndAdvanceRevision();
        if (!_isOpen)
        {
            return;
        }

        _ctx.FillRectGradient(x, y, width, height, in gradient, blendMode);
    }

    /// <summary>Fills a uniformly rounded rectangle with an analytical GPU <see cref="GradientSpec"/> (<c>O(1)</c> theme swap).</summary>
    public void FillRoundedRectGradient(
        float x,
        float y,
        float width,
        float height,
        float radius,
        in GradientSpec gradient,
        CanvasBlendMode blendMode = CanvasBlendMode.SrcOver)
    {
        EnsureLiveAndAdvanceRevision();
        if (!_isOpen)
        {
            return;
        }

        _ctx.FillRoundedRectGradient(x, y, width, height, radius, in gradient, blendMode);
    }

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
        EnsureLiveAndAdvanceRevision();
        if (!_isOpen)
        {
            return;
        }

        _ctx.FillRoundedRectGradient(x, y, width, height, radii, in gradient, stroke, strokeWidth, blendMode);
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
        EnsureLiveAndAdvanceRevision();
        if (!_isOpen)
        {
            return;
        }

        _ctx.FillOvalGradient(x, y, width, height, in gradient, stroke, strokeWidth, blendMode);
    }

    /// <summary>Fills a Bezier <see cref="CanvasPath"/> with a solid <see cref="ColorToken"/>.</summary>
    public void FillPath(
        CanvasPath path,
        ColorToken fill,
        CanvasFillRule fillRule = CanvasFillRule.NonZero,
        float opacity = 1f,
        CanvasBlendMode blendMode = CanvasBlendMode.SrcOver)
    {
        EnsureLiveAndAdvanceRevision();
        if (!_isOpen)
        {
            return;
        }

        _ctx.FillPath(path, fill, fillRule, opacity, blendMode);
    }

    /// <summary>Fills a Bezier <see cref="CanvasPath"/> with a linear or radial <see cref="GradientSpec"/>.</summary>
    public void FillPath(
        CanvasPath path,
        in GradientSpec fillGradient,
        CanvasFillRule fillRule = CanvasFillRule.NonZero,
        float opacity = 1f,
        CanvasBlendMode blendMode = CanvasBlendMode.SrcOver)
    {
        EnsureLiveAndAdvanceRevision();
        if (!_isOpen)
        {
            return;
        }

        _ctx.FillPath(path, in fillGradient, fillRule, opacity, blendMode);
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
        EnsureLiveAndAdvanceRevision();
        if (!_isOpen)
        {
            return;
        }

        _ctx.StrokePath(path, strokeWidth, color, cap, join, miterLimit, dashLength, gapLength, dashPhase, opacity, blendMode);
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
        EnsureLiveAndAdvanceRevision();
        if (!_isOpen)
        {
            return;
        }

        _ctx.StrokePath(path, strokeWidth, in strokeGradient, cap, join, miterLimit, dashLength, gapLength, dashPhase, opacity, blendMode);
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
        EnsureLiveAndAdvanceRevision();
        if (!_isOpen)
        {
            return;
        }

        _ctx.DrawPath(path, fill, stroke, strokeWidth, fillRule, cap, join, miterLimit, dashLength, gapLength, dashPhase, opacity, blendMode);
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
        EnsureLiveAndAdvanceRevision();
        if (!_isOpen)
        {
            return;
        }

        _ctx.DrawPath(path, in fillGradient, in strokeGradient, fill, stroke, strokeWidth, fillRule, cap, join, miterLimit, dashLength, gapLength, dashPhase, opacity, blendMode);
    }

    /// <summary>Draws pre-encoded UTF-8 text inside this canvas using the native BiDi / OS-fallback glyph atlas (0 B GC).</summary>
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
        EnsureLiveAndAdvanceRevision();
        if (!_isOpen)
        {
            return;
        }

        _ctx.DrawText(
            x,
            y,
            maxWidth,
            fontSizePx,
            color,
            text,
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

    /// <summary>Draws zero-GC interpolated UTF-8 text inside this canvas using the native BiDi / OS-fallback glyph atlas.</summary>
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
        if (!ReferenceEquals(text.Arena, _arena) ||
            text.Generation != _generation ||
            text.ExpectedScopeSeq != _scopeSeq ||
            text.ExpectedScopeRevision != _revision ||
            (_isOpen && (_arena is null || text.ExpectedHandlerSeq == 0u || _arena.ActiveCanvasTextHandlerSeq != text.ExpectedHandlerSeq)))
        {
            throw new InvalidOperationException(
                "CanvasUtf8InterpolatedStringHandler is stale, superseded, or does not match the active CanvasScope.");
        }

        EnsureLiveAndAdvanceRevision();
        if (!_isOpen)
        {
            return;
        }

        _ctx.DrawText(
            x,
            y,
            maxWidth,
            fontSizePx,
            color,
            text,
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
}
