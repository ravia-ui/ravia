namespace Ravia.Lottie;

/// <summary>
/// Stateful, zero-GC Bodymovin v5.x animation evaluator emitting directly into a
/// <see cref="CanvasDrawContext"/> using reusable <see cref="CanvasPath"/> and cubic-segment
/// scratch buffers (0 B steady-state GC).
/// </summary>
public sealed class LottieEvaluator
{
    private struct CubicSeg
    {
        public float X0, Y0, C1X, C1Y, C2X, C2Y, X1, Y1;
        public float Length;
        public bool NewSubpath;
    }

    private static readonly LottieTransform IdentityTransform = new();

    private readonly CanvasPath _workPath = new(128);
    private readonly CanvasPath _trimmedPath = new(128);
    private CubicSeg[] _segScratch = new CubicSeg[64];
    private int _segCount;

    /// <summary>
    /// Evaluates <paramref name="animation"/> at normalized <paramref name="normalizedProgress"/> (<c>[0..1]</c>)
    /// and emits all visible vector layers scaled to fit (<paramref name="canvasWidth"/>, <paramref name="canvasHeight"/>)
    /// into <paramref name="ctx"/> with 0 B steady-state GC allocation.
    /// </summary>
    public void Render(
        LottieAnimation animation,
        float normalizedProgress,
        float canvasWidth,
        float canvasHeight,
        ref CanvasDrawContext ctx)
    {
        if (animation is null || canvasWidth <= 0f || canvasHeight <= 0f)
        {
            return;
        }

        float p = float.IsFinite(normalizedProgress) ? Math.Clamp(normalizedProgress, 0f, 1f) : 0f;
        float frame = animation.FrameCount > 0f
            ? MathF.Min(
                animation.InPoint + (p * animation.FrameCount),
                MathF.Max(animation.InPoint, MathF.BitDecrement(animation.OutPoint)))
            : animation.InPoint;

        float scaleX = canvasWidth / animation.Width;
        float scaleY = canvasHeight / animation.Height;
        float fitScale = MathF.Min(scaleX, scaleY);
        float offsetX = (canvasWidth - (animation.Width * fitScale)) * 0.5f;
        float offsetY = (canvasHeight - (animation.Height * fitScale)) * 0.5f;

        CanvasTransform rootFit = CanvasTransform.Translate(offsetX, offsetY).Scale(fitScale);
        ctx.PushTransform(in rootFit);
        RenderLayerList(animation, animation.Layers, frame, parentOpacity: 1f, depth: 0, ref ctx);
        ctx.PopTransform();
    }

    /// <summary>Evaluates a scalar property at frame <paramref name="frame"/> (0 B GC).</summary>
    public static float EvaluateScalar(LottieScalarProperty prop, float frame)
    {
        LottieKeyframe<float>[]? kfs = prop.Keyframes;
        if (kfs is null || kfs.Length == 0)
        {
            return prop.StaticValue;
        }

        if (frame <= kfs[0].Time) return kfs[0].StartValue;
        int last = kfs.Length - 1;
        if (frame >= kfs[last].Time)
        {
            return kfs[last].HasEndValue ? kfs[last].EndValue : kfs[last].StartValue;
        }

        for (int i = 0; i < last; i++)
        {
            ref readonly LottieKeyframe<float> a = ref kfs[i];
            ref readonly LottieKeyframe<float> b = ref kfs[i + 1];
            if (frame < b.Time)
            {
                if (a.Hold) return a.StartValue;
                float span = b.Time - a.Time;
                float rawT = span > 1e-6f ? (frame - a.Time) / span : 0f;
                float eased = SolveCubicBezierY(rawT, a.OutX, a.OutY, a.InX, a.InY);
                float endVal = a.HasEndValue ? a.EndValue : b.StartValue;
                return a.StartValue + ((endVal - a.StartValue) * eased);
            }
        }

        return kfs[last].StartValue;
    }

    /// <summary>Evaluates a 2D vector property at frame <paramref name="frame"/> (0 B GC).</summary>
    public static LottieVec2 EvaluateVec2(LottieVec2Property prop, float frame)
    {
        if (prop.IsSplit)
        {
            return new LottieVec2(EvaluateScalar(prop.SplitX, frame), EvaluateScalar(prop.SplitY, frame));
        }

        LottieKeyframe<LottieVec2>[]? kfs = prop.Keyframes;
        if (kfs is null || kfs.Length == 0)
        {
            return prop.StaticValue;
        }

        if (frame <= kfs[0].Time) return kfs[0].StartValue;
        int last = kfs.Length - 1;
        if (frame >= kfs[last].Time)
        {
            return kfs[last].HasEndValue ? kfs[last].EndValue : kfs[last].StartValue;
        }

        for (int i = 0; i < last; i++)
        {
            ref readonly LottieKeyframe<LottieVec2> a = ref kfs[i];
            ref readonly LottieKeyframe<LottieVec2> b = ref kfs[i + 1];
            if (frame < b.Time)
            {
                if (a.Hold) return a.StartValue;
                float span = b.Time - a.Time;
                float rawT = span > 1e-6f ? (frame - a.Time) / span : 0f;
                float eased = SolveCubicBezierY(rawT, a.OutX, a.OutY, a.InX, a.InY);
                LottieVec2 endVal = a.HasEndValue ? a.EndValue : b.StartValue;
                return new LottieVec2(
                    a.StartValue.X + ((endVal.X - a.StartValue.X) * eased),
                    a.StartValue.Y + ((endVal.Y - a.StartValue.Y) * eased));
            }
        }

        return kfs[last].StartValue;
    }

    /// <summary>Evaluates a color property at frame <paramref name="frame"/> (0 B GC).</summary>
    public static LottieRgba EvaluateColor(LottieColorProperty prop, float frame)
    {
        LottieKeyframe<LottieRgba>[]? kfs = prop.Keyframes;
        if (kfs is null || kfs.Length == 0)
        {
            return prop.StaticValue;
        }

        if (frame <= kfs[0].Time) return kfs[0].StartValue;
        int last = kfs.Length - 1;
        if (frame >= kfs[last].Time)
        {
            return kfs[last].HasEndValue ? kfs[last].EndValue : kfs[last].StartValue;
        }

        for (int i = 0; i < last; i++)
        {
            ref readonly LottieKeyframe<LottieRgba> a = ref kfs[i];
            ref readonly LottieKeyframe<LottieRgba> b = ref kfs[i + 1];
            if (frame < b.Time)
            {
                if (a.Hold) return a.StartValue;
                float span = b.Time - a.Time;
                float rawT = span > 1e-6f ? (frame - a.Time) / span : 0f;
                float eased = SolveCubicBezierY(rawT, a.OutX, a.OutY, a.InX, a.InY);
                LottieRgba endVal = a.HasEndValue ? a.EndValue : b.StartValue;
                return new LottieRgba(
                    a.StartValue.R + ((endVal.R - a.StartValue.R) * eased),
                    a.StartValue.G + ((endVal.G - a.StartValue.G) * eased),
                    a.StartValue.B + ((endVal.B - a.StartValue.B) * eased),
                    a.StartValue.A + ((endVal.A - a.StartValue.A) * eased));
            }
        }

        return kfs[last].StartValue;
    }

    private void RenderLayerList(
        LottieAnimation animation,
        LottieLayer[] layers,
        float frame,
        float parentOpacity,
        int depth,
        ref CanvasDrawContext ctx)
    {
        if (depth >= LottieLimits.MaxNestingDepth || layers.Length == 0)
        {
            return;
        }

        // Bodymovin renders bottom-to-top (last layer in array is painted first).
        for (int i = layers.Length - 1; i >= 0; i--)
        {
            LottieLayer layer = layers[i];
            if (layer.Hidden || frame < layer.InPoint || frame >= layer.OutPoint)
            {
                continue;
            }

            if (layer.Type == LottieLayerType.Null || layer.Type == LottieLayerType.Unknown)
            {
                continue;
            }

            float layerOpacity = parentOpacity * Math.Clamp(EvaluateScalar(layer.Transform.Opacity, frame) * 0.01f, 0f, 1f);
            if (layerOpacity <= 0.001f)
            {
                continue;
            }

            CanvasTransform world = ComputeLayerTransform(layers, layer, frame);
            ctx.PushTransform(in world);

            if (layer.Type == LottieLayerType.Solid)
            {
                ColorToken col = layer.SolidColor.ToColorToken(layerOpacity);
                ctx.FillRect(0f, 0f, layer.SolidWidth, layer.SolidHeight, col, blendMode: layer.BlendMode);
            }
            else if (layer.Type == LottieLayerType.Precomp)
            {
                LottiePrecompAsset? asset = animation.FindAsset(layer.RefId);
                if (asset is not null)
                {
                    RenderLayerList(animation, asset.Layers, frame - layer.StartTime, layerOpacity, depth + 1, ref ctx);
                }
            }
            else if (layer.Type == LottieLayerType.Shape)
            {
                RenderShapeItems(layer.Shapes, frame, layerOpacity, layer.BlendMode, depth + 1, ref ctx);
            }

            ctx.PopTransform();
        }
    }

    private static CanvasTransform ComputeLayerTransform(LottieLayer[] layers, LottieLayer layer, float frame)
    {
        CanvasTransform local = BuildTransform(layer.Transform, frame);
        int parentIdx = layer.ParentIndex;
        int hops = 0;
        while (parentIdx >= 0 && hops < LottieLimits.MaxNestingDepth)
        {
            LottieLayer? parent = FindLayerByIndex(layers, parentIdx);
            if (parent is null)
            {
                break;
            }

            CanvasTransform parentXform = BuildTransform(parent.Transform, frame);
            local = CanvasTransform.Multiply(in parentXform, in local);
            parentIdx = parent.ParentIndex;
            hops++;
        }

        return local;
    }

    private static LottieLayer? FindLayerByIndex(LottieLayer[] layers, int index)
    {
        for (int i = 0; i < layers.Length; i++)
        {
            if (layers[i].Index == index)
            {
                return layers[i];
            }
        }

        return null;
    }

    private static CanvasTransform BuildTransform(LottieTransform tr, float frame)
    {
        LottieVec2 a = EvaluateVec2(tr.Anchor, frame);
        LottieVec2 p = EvaluateVec2(tr.Position, frame);
        LottieVec2 s = EvaluateVec2(tr.Scale, frame);
        float rotRad = EvaluateScalar(tr.Rotation, frame) * (MathF.PI / 180f);
        float skewDeg = EvaluateScalar(tr.Skew, frame);

        CanvasTransform m = CanvasTransform.Translate(p.X, p.Y);
        if (MathF.Abs(rotRad) > 1e-6f)
        {
            m = m.Rotate(rotRad);
        }

        if (MathF.Abs(skewDeg) > 1e-4f)
        {
            float axisRad = EvaluateScalar(tr.SkewAxis, frame) * (MathF.PI / 180f);
            float skewRad = Math.Clamp(skewDeg, -85f, 85f) * (MathF.PI / 180f);
            if (MathF.Abs(axisRad) > 1e-6f)
            {
                m = m.Rotate(-axisRad);
            }

            CanvasTransform sk = CanvasTransform.FromSkew(-skewRad, 0f);
            m = m.Concat(in sk);
            if (MathF.Abs(axisRad) > 1e-6f)
            {
                m = m.Rotate(axisRad);
            }
        }

        float sx = s.X * 0.01f;
        float sy = s.Y * 0.01f;
        if (MathF.Abs(sx - 1f) > 1e-6f || MathF.Abs(sy - 1f) > 1e-6f)
        {
            m = m.Scale(sx, sy);
        }

        if (MathF.Abs(a.X) > 1e-6f || MathF.Abs(a.Y) > 1e-6f)
        {
            m = m.ThenTranslate(-a.X, -a.Y);
        }

        return m;
    }

    private void RenderShapeItems(
        LottieShapeItem[] items,
        float frame,
        float parentOpacity,
        CanvasBlendMode blendMode,
        int depth,
        ref CanvasDrawContext ctx)
    {
        if (depth > LottieLimits.MaxNestingDepth || items.Length == 0)
        {
            return;
        }

        // First scan for any TrimPath modifier in this group.
        bool hasTrim = false;
        float trimStart = 0f;
        float trimEnd = 1f;
        float trimOffset = 0f;
        for (int i = 0; i < items.Length; i++)
        {
            if (!items[i].Hidden && items[i].Kind == LottieShapeKind.TrimPath)
            {
                hasTrim = true;
                trimStart = Math.Clamp(EvaluateScalar(items[i].ScalarA, frame) * 0.01f, 0f, 1f);
                trimEnd = Math.Clamp(EvaluateScalar(items[i].ScalarB, frame) * 0.01f, 0f, 1f);
                trimOffset = EvaluateScalar(items[i].ScalarC, frame) / 360f;
                break;
            }
        }

        // Recurse nested groups first (in reverse Bodymovin stack order).
        for (int i = items.Length - 1; i >= 0; i--)
        {
            LottieShapeItem item = items[i];
            if (item.Hidden || item.Kind != LottieShapeKind.Group || item.Items is null)
            {
                continue;
            }

            LottieTransform tr = item.GroupTransform ?? IdentityTransform;
            float grpOpacity = parentOpacity * Math.Clamp(EvaluateScalar(tr.Opacity, frame) * 0.01f, 0f, 1f);
            if (grpOpacity <= 0.001f)
            {
                continue;
            }

            CanvasTransform grpXform = BuildTransform(tr, frame);
            ctx.PushTransform(in grpXform);
            RenderShapeItems(item.Items, frame, grpOpacity, blendMode, depth + 1, ref ctx);
            ctx.PopTransform();
        }

        // Collect all geometry items in this group into `_workPath`.
        _workPath.Clear();
        bool hasGeometry = false;
        for (int i = 0; i < items.Length; i++)
        {
            LottieShapeItem item = items[i];
            if (item.Hidden) continue;
            switch (item.Kind)
            {
                case LottieShapeKind.Rect:
                    AppendRect(item, frame, _workPath);
                    hasGeometry = true;
                    break;
                case LottieShapeKind.Ellipse:
                    AppendEllipse(item, frame, _workPath);
                    hasGeometry = true;
                    break;
                case LottieShapeKind.PolyStar:
                    AppendPolyStar(item, frame, _workPath);
                    hasGeometry = true;
                    break;
                case LottieShapeKind.Path:
                    AppendBezierPath(item, frame, _workPath);
                    hasGeometry = true;
                    break;
            }
        }

        if (!hasGeometry || _workPath.IsEmpty)
        {
            return;
        }

        CanvasPath renderPath = _workPath;
        if (hasTrim)
        {
            BuildTrimmedPath(_workPath, trimStart, trimEnd, trimOffset, _trimmedPath);
            if (_trimmedPath.IsEmpty)
            {
                return;
            }

            renderPath = _trimmedPath;
        }

        // Paint fills and strokes in reverse Bodymovin order (bottom paint first).
        for (int i = items.Length - 1; i >= 0; i--)
        {
            LottieShapeItem paint = items[i];
            if (paint.Hidden) continue;
            float paintOpacity = parentOpacity * Math.Clamp(EvaluateScalar(paint.Opacity, frame) * 0.01f, 0f, 1f);
            if (paintOpacity <= 0.001f) continue;

            switch (paint.Kind)
            {
                case LottieShapeKind.Fill:
                    {
                        ColorToken col = EvaluateColor(paint.Color, frame).ToColorToken(1f);
                        ctx.FillPath(renderPath, col, paint.FillRule, paintOpacity, blendMode);
                        break;
                    }
                case LottieShapeKind.Stroke:
                    {
                        float sw = EvaluateScalar(paint.ScalarA, frame);
                        if (sw > 0f)
                        {
                            ColorToken col = EvaluateColor(paint.Color, frame).ToColorToken(1f);
                            float dash = paint.HasDash ? EvaluateScalar(paint.ScalarD, frame) : 0f;
                            float gap = paint.HasDash ? EvaluateScalar(paint.ScalarE, frame) : 0f;
                            float off = paint.HasDash ? EvaluateScalar(paint.ScalarF, frame) : 0f;
                            ctx.StrokePath(renderPath, sw, col, paint.LineCap, paint.LineJoin, paint.MiterLimit, dash, gap, off, paintOpacity, blendMode);
                        }

                        break;
                    }
                case LottieShapeKind.GradientFill:
                    {
                        GradientSpec grad = BuildGradientSpec(paint, frame);
                        if (grad.IsActive)
                        {
                            ctx.FillPath(renderPath, in grad, paint.FillRule, paintOpacity, blendMode);
                        }

                        break;
                    }
                case LottieShapeKind.GradientStroke:
                    {
                        float sw = EvaluateScalar(paint.ScalarA, frame);
                        GradientSpec grad = BuildGradientSpec(paint, frame);
                        if (sw > 0f && grad.IsActive)
                        {
                            float dash = paint.HasDash ? EvaluateScalar(paint.ScalarD, frame) : 0f;
                            float gap = paint.HasDash ? EvaluateScalar(paint.ScalarE, frame) : 0f;
                            float off = paint.HasDash ? EvaluateScalar(paint.ScalarF, frame) : 0f;
                            ctx.StrokePath(renderPath, sw, in grad, paint.LineCap, paint.LineJoin, paint.MiterLimit, dash, gap, off, paintOpacity, blendMode);
                        }

                        break;
                    }
            }
        }
    }

    private static void AppendRect(LottieShapeItem item, float frame, CanvasPath path)
    {
        LottieVec2 p = EvaluateVec2(item.Position, frame);
        LottieVec2 s = EvaluateVec2(item.Size, frame);
        float r = EvaluateScalar(item.ScalarA, frame);
        path.AddRoundedRect(p.X - (s.X * 0.5f), p.Y - (s.Y * 0.5f), s.X, s.Y, r);
    }

    private static void AppendEllipse(LottieShapeItem item, float frame, CanvasPath path)
    {
        LottieVec2 p = EvaluateVec2(item.Position, frame);
        LottieVec2 s = EvaluateVec2(item.Size, frame);
        path.AddOval(p.X - (s.X * 0.5f), p.Y - (s.Y * 0.5f), s.X, s.Y);
    }

    private static void AppendPolyStar(LottieShapeItem item, float frame, CanvasPath path)
    {
        LottieVec2 p = EvaluateVec2(item.Position, frame);
        int points = Math.Clamp((int)MathF.Round(EvaluateScalar(item.ScalarD, frame)), 3, 64);
        float outerR = MathF.Max(0f, EvaluateScalar(item.ScalarB, frame));
        float innerR = MathF.Max(0f, EvaluateScalar(item.ScalarC, frame));
        float startAngle = (EvaluateScalar(item.ScalarE, frame) - 90f) * (MathF.PI / 180f);
        bool isStar = item.SubType == 1;
        int totalVerts = isStar ? points * 2 : points;
        float step = MathF.Tau / totalVerts;

        for (int i = 0; i < totalVerts; i++)
        {
            float r = isStar && (i & 1) == 1 ? innerR : outerR;
            float ang = startAngle + (i * step);
            float vx = p.X + (MathF.Cos(ang) * r);
            float vy = p.Y + (MathF.Sin(ang) * r);
            if (i == 0) path.MoveTo(vx, vy);
            else path.LineTo(vx, vy);
        }

        path.Close();
    }

    private static void AppendBezierPath(LottieShapeItem item, float frame, CanvasPath path)
    {
        LottieKeyframe<LottieBezierData>[]? kfs = item.Path.Keyframes;
        LottieBezierData? aData = item.Path.StaticValue;
        LottieBezierData? bData = null;
        float t = 0f;

        if (kfs is not null && kfs.Length > 0)
        {
            if (frame <= kfs[0].Time)
            {
                aData = kfs[0].StartValue;
            }
            else if (frame >= kfs[^1].Time)
            {
                aData = kfs[^1].HasEndValue ? kfs[^1].EndValue : kfs[^1].StartValue;
            }
            else
            {
                for (int i = 0; i < kfs.Length - 1; i++)
                {
                    if (frame < kfs[i + 1].Time)
                    {
                        aData = kfs[i].StartValue;
                        if (!kfs[i].Hold)
                        {
                            bData = kfs[i].HasEndValue ? kfs[i].EndValue : kfs[i + 1].StartValue;
                            float span = kfs[i + 1].Time - kfs[i].Time;
                            float rawT = span > 1e-6f ? (frame - kfs[i].Time) / span : 0f;
                            t = SolveCubicBezierY(rawT, kfs[i].OutX, kfs[i].OutY, kfs[i].InX, kfs[i].InY);
                        }

                        break;
                    }
                }
            }
        }

        if (aData is null || aData.Vertices.Length == 0)
        {
            return;
        }

        bool morph = bData is not null && bData.Vertices.Length == aData.Vertices.Length;
        int n = aData.Vertices.Length;
        LottieVec2 v0 = LerpVec2(aData.Vertices[0], morph ? bData!.Vertices[0] : aData.Vertices[0], morph ? t : 0f);
        path.MoveTo(v0.X, v0.Y);

        int segs = aData.Closed ? n : n - 1;
        for (int i = 0; i < segs; i++)
        {
            int next = (i + 1) % n;
            LottieVec2 curV = LerpVec2(aData.Vertices[i], morph ? bData!.Vertices[i] : aData.Vertices[i], morph ? t : 0f);
            LottieVec2 nxtV = LerpVec2(aData.Vertices[next], morph ? bData!.Vertices[next] : aData.Vertices[next], morph ? t : 0f);
            LottieVec2 outT = i < aData.OutTangents.Length
                ? LerpVec2(aData.OutTangents[i], morph && i < bData!.OutTangents.Length ? bData.OutTangents[i] : aData.OutTangents[i], morph ? t : 0f)
                : default;
            LottieVec2 inT = next < aData.InTangents.Length
                ? LerpVec2(aData.InTangents[next], morph && next < bData!.InTangents.Length ? bData.InTangents[next] : aData.InTangents[next], morph ? t : 0f)
                : default;

            if (MathF.Abs(outT.X) < 1e-5f && MathF.Abs(outT.Y) < 1e-5f &&
                MathF.Abs(inT.X) < 1e-5f && MathF.Abs(inT.Y) < 1e-5f)
            {
                path.LineTo(nxtV.X, nxtV.Y);
            }
            else
            {
                path.CubicTo(
                    curV.X + outT.X,
                    curV.Y + outT.Y,
                    nxtV.X + inT.X,
                    nxtV.Y + inT.Y,
                    nxtV.X,
                    nxtV.Y);
            }
        }

        if (aData.Closed)
        {
            path.Close();
        }
    }

    private static GradientSpec BuildGradientSpec(LottieShapeItem item, float frame)
    {
        float[]? stops = item.GradientStops.StaticValues;
        if (item.GradientStops.Keyframes is { Length: > 0 } kfs)
        {
            stops = frame <= kfs[0].Time ? kfs[0].StartValue : kfs[^1].StartValue;
            for (int i = 0; i < kfs.Length - 1; i++)
            {
                if (frame < kfs[i + 1].Time)
                {
                    stops = kfs[i].StartValue;
                    break;
                }
            }
        }

        int count = item.GradientStops.ColorStopCount;
        if (stops is null || count < 2 || stops.Length < count * 4)
        {
            return GradientSpec.None;
        }

        ColorToken c0 = StopColor(stops, 0);
        float p0 = Math.Clamp(stops[0], 0f, 1f);
        int lastIdx = count - 1;
        ColorToken cLast = StopColor(stops, lastIdx);
        float pLast = Math.Clamp(stops[lastIdx * 4], 0f, 1f);

        LottieVec2 sPt = EvaluateVec2(item.GradientStart, frame);
        LottieVec2 ePt = EvaluateVec2(item.GradientEnd, frame);
        if (item.SubType == 2)
        {
            if (count >= 3)
            {
                int mid = count / 2;
                return GradientSpec.Radial(c0, StopColor(stops, mid), cLast, 0.5f, 0.5f, 0f, 0f, p0, Math.Clamp(stops[mid * 4], 0f, 1f), pLast);
            }

            return GradientSpec.Radial(c0, cLast, 0.5f, 0.5f, 0f, 0f, p0, pLast);
        }

        float dx = ePt.X - sPt.X;
        float dy = ePt.Y - sPt.Y;
        float angleRad = MathF.Atan2(dx, -dy);
        if (count >= 3)
        {
            int mid = count / 2;
            return GradientSpec.LinearRadians(angleRad, c0, StopColor(stops, mid), cLast, p0, Math.Clamp(stops[mid * 4], 0f, 1f), pLast);
        }

        return GradientSpec.LinearRadians(angleRad, c0, cLast, p0, pLast);
    }

    private static ColorToken StopColor(float[] stops, int idx)
    {
        int o = idx * 4;
        byte r = (byte)Math.Clamp((int)MathF.Round(stops[o + 1] * 255f), 0, 255);
        byte g = (byte)Math.Clamp((int)MathF.Round(stops[o + 2] * 255f), 0, 255);
        byte b = (byte)Math.Clamp((int)MathF.Round(stops[o + 3] * 255f), 0, 255);
        return ColorToken.FromRgba(r, g, b, 255);
    }

    private void BuildTrimmedPath(CanvasPath source, float start, float end, float offset, CanvasPath dst)
    {
        dst.Clear();
        float s = MathF.Min(start, end);
        float e = MathF.Max(start, end);
        float len = e - s;
        if (len <= 1e-5f)
        {
            return;
        }

        if (len >= 0.9999f)
        {
            CopyPackets(source, dst);
            return;
        }

        FlattenToCubics(source);
        if (_segCount == 0)
        {
            return;
        }

        float totalLen = 0f;
        for (int i = 0; i < _segCount; i++)
        {
            totalLen += _segScratch[i].Length;
        }

        if (totalLen <= 1e-5f)
        {
            return;
        }

        float off = offset - MathF.Floor(offset);
        float a0 = (s + off) % 1f;
        float a1 = a0 + len;
        if (a1 <= 1f)
        {
            EmitTrimRange(a0 * totalLen, a1 * totalLen, dst);
        }
        else
        {
            EmitTrimRange(a0 * totalLen, totalLen, dst);
            EmitTrimRange(0f, (a1 - 1f) * totalLen, dst);
        }
    }

    private void FlattenToCubics(CanvasPath source)
    {
        _segCount = 0;
        ReadOnlySpan<CanvasPoint> pkts = source.Packets;
        float curX = 0f, curY = 0f, startX = 0f, startY = 0f;
        bool needMove = true;
        int i = 0;

        while (i < pkts.Length)
        {
            CanvasPathVerb verb = (CanvasPathVerb)(int)pkts[i].X;
            switch (verb)
            {
                case CanvasPathVerb.MoveTo:
                    curX = startX = pkts[i + 1].X;
                    curY = startY = pkts[i + 1].Y;
                    needMove = true;
                    i += 2;
                    break;
                case CanvasPathVerb.LineTo:
                    {
                        float x = pkts[i + 1].X;
                        float y = pkts[i + 1].Y;
                        PushCubic(curX, curY, curX + ((x - curX) / 3f), curY + ((y - curY) / 3f), curX + (2f * (x - curX) / 3f), curY + (2f * (y - curY) / 3f), x, y, needMove);
                        curX = x;
                        curY = y;
                        needMove = false;
                        i += 2;
                        break;
                    }
                case CanvasPathVerb.QuadTo:
                    {
                        float cx = pkts[i + 1].X, cy = pkts[i + 1].Y;
                        float x = pkts[i + 2].X, y = pkts[i + 2].Y;
                        PushCubic(curX, curY, curX + (2f * (cx - curX) / 3f), curY + (2f * (cy - curY) / 3f), x + (2f * (cx - x) / 3f), y + (2f * (cy - y) / 3f), x, y, needMove);
                        curX = x;
                        curY = y;
                        needMove = false;
                        i += 3;
                        break;
                    }
                case CanvasPathVerb.CubicTo:
                    {
                        float c1x = pkts[i + 1].X, c1y = pkts[i + 1].Y;
                        float c2x = pkts[i + 2].X, c2y = pkts[i + 2].Y;
                        float x = pkts[i + 3].X, y = pkts[i + 3].Y;
                        PushCubic(curX, curY, c1x, c1y, c2x, c2y, x, y, needMove);
                        curX = x;
                        curY = y;
                        needMove = false;
                        i += 4;
                        break;
                    }
                case CanvasPathVerb.Close:
                    if (MathF.Abs(curX - startX) > 1e-4f || MathF.Abs(curY - startY) > 1e-4f)
                    {
                        PushCubic(curX, curY, curX + ((startX - curX) / 3f), curY + ((startY - curY) / 3f), curX + (2f * (startX - curX) / 3f), curY + (2f * (startY - curY) / 3f), startX, startY, needMove);
                        curX = startX;
                        curY = startY;
                    }

                    needMove = true;
                    i += 1;
                    break;
                default:
                    return;
            }
        }
    }

    private void PushCubic(float x0, float y0, float c1x, float c1y, float c2x, float c2y, float x1, float y1, bool newSub)
    {
        float len = ApproxCubicLength(x0, y0, c1x, c1y, c2x, c2y, x1, y1);
        if (len <= 1e-5f) return;
        if (_segCount >= _segScratch.Length)
        {
            Array.Resize(ref _segScratch, _segScratch.Length * 2);
        }

        _segScratch[_segCount++] = new CubicSeg
        {
            X0 = x0,
            Y0 = y0,
            C1X = c1x,
            C1Y = c1y,
            C2X = c2x,
            C2Y = c2y,
            X1 = x1,
            Y1 = y1,
            Length = len,
            NewSubpath = newSub,
        };
    }

    private void EmitTrimRange(float rangeStart, float rangeEnd, CanvasPath dst)
    {
        float acc = 0f;
        bool penDown = false;
        for (int i = 0; i < _segCount; i++)
        {
            ref readonly CubicSeg seg = ref _segScratch[i];
            float segStart = acc;
            float segEnd = acc + seg.Length;
            acc = segEnd;

            if (segEnd <= rangeStart || segStart >= rangeEnd)
            {
                penDown = false;
                continue;
            }

            float t0 = Math.Clamp((rangeStart - segStart) / seg.Length, 0f, 1f);
            float t1 = Math.Clamp((rangeEnd - segStart) / seg.Length, 0f, 1f);
            SubdivideCubic(in seg, t0, t1, out float ax, out float ay, out float b1x, out float b1y, out float b2x, out float b2y, out float bx, out float by);

            if (!penDown || seg.NewSubpath)
            {
                dst.MoveTo(ax, ay);
                penDown = true;
            }

            dst.CubicTo(b1x, b1y, b2x, b2y, bx, by);
        }
    }

    private static void SubdivideCubic(
        in CubicSeg s,
        float t0,
        float t1,
        out float x0, out float y0,
        out float c1x, out float c1y,
        out float c2x, out float c2y,
        out float x1, out float y1)
    {
        // Split at t0 (taking right half), then split at (t1 - t0)/(1 - t0) (taking left half).
        SplitCubicAt(s.X0, s.Y0, s.C1X, s.C1Y, s.C2X, s.C2Y, s.X1, s.Y1, t0,
            out _, out _, out _, out _, out _, out _, out _, out _,
            out float rx0, out float ry0, out float rc1x, out float rc1y, out float rc2x, out float rc2y, out float rx1, out float ry1);

        float denom = 1f - t0;
        float u = denom > 1e-6f ? Math.Clamp((t1 - t0) / denom, 0f, 1f) : 1f;
        SplitCubicAt(rx0, ry0, rc1x, rc1y, rc2x, rc2y, rx1, ry1, u,
            out x0, out y0, out c1x, out c1y, out c2x, out c2y, out x1, out y1,
            out _, out _, out _, out _, out _, out _, out _, out _);
    }

    private static void SplitCubicAt(
        float x0, float y0, float c1x, float c1y, float c2x, float c2y, float x1, float y1, float t,
        out float lx0, out float ly0, out float lc1x, out float lc1y, out float lc2x, out float lc2y, out float lx1, out float ly1,
        out float rx0, out float ry0, out float rc1x, out float rc1y, out float rc2x, out float rc2y, out float rx1, out float ry1)
    {
        float p01x = Lerp(x0, c1x, t); float p01y = Lerp(y0, c1y, t);
        float p12x = Lerp(c1x, c2x, t); float p12y = Lerp(c1y, c2y, t);
        float p23x = Lerp(c2x, x1, t); float p23y = Lerp(c2y, y1, t);
        float p012x = Lerp(p01x, p12x, t); float p012y = Lerp(p01y, p12y, t);
        float p123x = Lerp(p12x, p23x, t); float p123y = Lerp(p12y, p23y, t);
        float mx = Lerp(p012x, p123x, t); float my = Lerp(p012y, p123y, t);

        lx0 = x0; ly0 = y0; lc1x = p01x; lc1y = p01y; lc2x = p012x; lc2y = p012y; lx1 = mx; ly1 = my;
        rx0 = mx; ry0 = my; rc1x = p123x; rc1y = p123y; rc2x = p23x; rc2y = p23y; rx1 = x1; ry1 = y1;
    }

    private static float ApproxCubicLength(float x0, float y0, float c1x, float c1y, float c2x, float c2y, float x1, float y1)
    {
        const int Steps = 8;
        float len = 0f;
        float px = x0, py = y0;
        for (int i = 1; i <= Steps; i++)
        {
            float t = i / (float)Steps;
            float mt = 1f - t;
            float nx = (mt * mt * mt * x0) + (3f * mt * mt * t * c1x) + (3f * mt * t * t * c2x) + (t * t * t * x1);
            float ny = (mt * mt * mt * y0) + (3f * mt * mt * t * c1y) + (3f * mt * t * t * c2y) + (t * t * t * y1);
            float dx = nx - px;
            float dy = ny - py;
            len += MathF.Sqrt((dx * dx) + (dy * dy));
            px = nx;
            py = ny;
        }

        return len;
    }

    private static void CopyPackets(CanvasPath src, CanvasPath dst)
    {
        ReadOnlySpan<CanvasPoint> pkts = src.Packets;
        int i = 0;
        while (i < pkts.Length)
        {
            switch ((CanvasPathVerb)(int)pkts[i].X)
            {
                case CanvasPathVerb.MoveTo:
                    dst.MoveTo(pkts[i + 1].X, pkts[i + 1].Y);
                    i += 2;
                    break;
                case CanvasPathVerb.LineTo:
                    dst.LineTo(pkts[i + 1].X, pkts[i + 1].Y);
                    i += 2;
                    break;
                case CanvasPathVerb.QuadTo:
                    dst.QuadTo(pkts[i + 1].X, pkts[i + 1].Y, pkts[i + 2].X, pkts[i + 2].Y);
                    i += 3;
                    break;
                case CanvasPathVerb.CubicTo:
                    dst.CubicTo(pkts[i + 1].X, pkts[i + 1].Y, pkts[i + 2].X, pkts[i + 2].Y, pkts[i + 3].X, pkts[i + 3].Y);
                    i += 4;
                    break;
                case CanvasPathVerb.Close:
                    dst.Close();
                    i += 1;
                    break;
                default:
                    return;
            }
        }
    }

    /// <summary>Solves a CSS/Bodymovin cubic-Bezier easing curve with Newton-Raphson + bisection fallback (0 B GC).</summary>
    public static float SolveCubicBezierY(float x, float x1, float y1, float x2, float y2)
    {
        x = Math.Clamp(x, 0f, 1f);
        if (MathF.Abs(x1 - y1) < 1e-5f && MathF.Abs(x2 - y2) < 1e-5f)
        {
            return x;
        }

        float t = x;
        for (int i = 0; i < 6; i++)
        {
            float cx = SampleBezier(t, x1, x2) - x;
            if (MathF.Abs(cx) < 1e-5f) break;
            float dx = SampleBezierDerivative(t, x1, x2);
            if (MathF.Abs(dx) < 1e-5f) break;
            t = Math.Clamp(t - (cx / dx), 0f, 1f);
        }

        if (MathF.Abs(SampleBezier(t, x1, x2) - x) > 1e-4f)
        {
            float lo = 0f, hi = 1f;
            t = x;
            for (int i = 0; i < 12; i++)
            {
                float mid = (lo + hi) * 0.5f;
                if (SampleBezier(mid, x1, x2) < x) lo = mid;
                else hi = mid;
                t = mid;
            }
        }

        return SampleBezier(t, y1, y2);
    }

    private static float SampleBezier(float t, float p1, float p2)
    {
        float mt = 1f - t;
        return (3f * mt * mt * t * p1) + (3f * mt * t * t * p2) + (t * t * t);
    }

    private static float SampleBezierDerivative(float t, float p1, float p2)
    {
        float mt = 1f - t;
        return (3f * mt * mt * p1) + (6f * mt * t * (p2 - p1)) + (3f * t * t * (1f - p2));
    }

    private static float Lerp(float a, float b, float t) => a + ((b - a) * t);

    private static LottieVec2 LerpVec2(LottieVec2 a, LottieVec2 b, float t) =>
        new(a.X + ((b.X - a.X) * t), a.Y + ((b.Y - a.Y) * t));
}
