using System.Runtime.CompilerServices;

namespace Ravia.WebGpu;

/// <summary>
/// Zero-GC image aspect-fit, <see cref="ImageCrop"/> focal-point/zoom/<c>SourceRect</c> UV crop,
/// explicit <c>[x, y, w, h]</c> per-axis bordered content-clip math, and <see cref="Transform2D"/>
/// GPU affine helpers matching <c>native/ravia_gpu/src/image_fit.rs</c> and <c>native/ravia_paint/src/transform.rs</c>.
/// </summary>
internal static class WebGpuImageFit
{
    /// <summary>
    /// Computes the fitted physical destination rectangle and cropped UV coordinates for
    /// <c>&lt;Image&gt;</c> / <c>&lt;SvgImage&gt;</c> / <c>&lt;Video&gt;</c> matching
    /// <c>native/ravia_gpu/src/image_fit.rs</c>.
    /// </summary>
    public static void ComputeFittedRectAndUv(
        float boxX,
        float boxY,
        float boxW,
        float boxH,
        float naturalW,
        float naturalH,
        float dpiScale,
        float uv0,
        float uv1,
        float uv2,
        float uv3,
        ImageFit fit,
        in ImageCrop crop,
        bool hasCrop,
        out float outX,
        out float outY,
        out float outW,
        out float outH,
        out float outU0,
        out float outV0,
        out float outU1,
        out float outV1)
    {
        outX = boxX;
        outY = boxY;
        outW = boxW;
        outH = boxH;
        outU0 = uv0;
        outV0 = uv1;
        outU1 = uv2;
        outV1 = uv3;

        if (naturalW <= 0f || naturalH <= 0f || boxW <= 0f || boxH <= 0f)
        {
            return;
        }

        float effU0 = uv0;
        float effV0 = uv1;
        float effU1 = uv2;
        float effV1 = uv3;
        float effW = naturalW;
        float effH = naturalH;
        float fx = 0.5f;
        float fy = 0.5f;
        float zoom = 1f;

        if (hasCrop)
        {
            fx = float.IsFinite(crop.FocalX) ? Math.Clamp(crop.FocalX, 0f, 1f) : 0.5f;
            fy = float.IsFinite(crop.FocalY) ? Math.Clamp(crop.FocalY, 0f, 1f) : 0.5f;
            zoom = float.IsFinite(crop.Zoom) ? Math.Clamp(crop.Zoom, 1f, 16f) : 1f;
            if (crop.HasSourceRect)
            {
                float sx = float.IsFinite(crop.SrcX) ? Math.Clamp(crop.SrcX, 0f, 1f - 1e-4f) : 0f;
                float sy = float.IsFinite(crop.SrcY) ? Math.Clamp(crop.SrcY, 0f, 1f - 1e-4f) : 0f;
                float sw = float.IsFinite(crop.SrcW) ? Math.Clamp(crop.SrcW, 1e-4f, MathF.Max(1e-4f, 1f - sx)) : (1f - sx);
                float sh = float.IsFinite(crop.SrcH) ? Math.Clamp(crop.SrcH, 1e-4f, MathF.Max(1e-4f, 1f - sy)) : (1f - sy);
                SubUv(uv0, uv1, uv2, uv3, sx, sy, sx + sw, sy + sh, out effU0, out effV0, out effU1, out effV1);
                effW = naturalW * sw;
                effH = naturalH * sh;
            }
        }

        switch (fit)
        {
            case ImageFit.Cover:
                {
                    float boxAspect = boxW / boxH;
                    float imgAspect = effW / effH;
                    float baseU = 1f;
                    float baseV = 1f;
                    if (imgAspect > boxAspect)
                    {
                        baseU = Math.Clamp(boxAspect / imgAspect, 0f, 1f);
                    }
                    else if (imgAspect < boxAspect)
                    {
                        baseV = Math.Clamp(imgAspect / boxAspect, 0f, 1f);
                    }

                    FocalClampedWindow(fx, fy, baseU / zoom, baseV / zoom, out float wu0, out float wv0, out float wu1, out float wv1);
                    SubUv(effU0, effV0, effU1, effV1, wu0, wv0, wu1, wv1, out outU0, out outV0, out outU1, out outV1);
                    return;
                }

            case ImageFit.Contain:
                {
                    float scale = MathF.Min(boxW / effW, boxH / effH);
                    outW = effW * scale;
                    outH = effH * scale;
                    outX = boxX + ((boxW - outW) * 0.5f);
                    outY = boxY + ((boxH - outH) * 0.5f);
                    if (zoom > 1f)
                    {
                        FocalClampedWindow(fx, fy, 1f / zoom, 1f / zoom, out float wu0, out float wv0, out float wu1, out float wv1);
                        SubUv(effU0, effV0, effU1, effV1, wu0, wv0, wu1, wv1, out outU0, out outV0, out outU1, out outV1);
                    }
                    else
                    {
                        outU0 = effU0;
                        outV0 = effV0;
                        outU1 = effU1;
                        outV1 = effV1;
                    }

                    return;
                }

            case ImageFit.None:
                {
                    float rawW = effW * dpiScale * zoom;
                    float rawH = effH * dpiScale * zoom;
                    float rawX = boxX + ((boxW - rawW) * fx);
                    float rawY = boxY + ((boxH - rawH) * fy);
                    float x0 = MathF.Max(rawX, boxX);
                    float y0 = MathF.Max(rawY, boxY);
                    float x1 = MathF.Min(rawX + rawW, boxX + boxW);
                    float y1 = MathF.Min(rawY + rawH, boxY + boxH);
                    if (x1 <= x0 || y1 <= y0 || rawW <= 0f || rawH <= 0f)
                    {
                        outX = x0;
                        outY = y0;
                        outW = 0f;
                        outH = 0f;
                        outU0 = effU0;
                        outV0 = effV0;
                        outU1 = effU1;
                        outV1 = effV1;
                        return;
                    }

                    float wu0 = Math.Clamp((x0 - rawX) / rawW, 0f, 1f);
                    float wv0 = Math.Clamp((y0 - rawY) / rawH, 0f, 1f);
                    float wu1 = Math.Clamp((x1 - rawX) / rawW, 0f, 1f);
                    float wv1 = Math.Clamp((y1 - rawY) / rawH, 0f, 1f);
                    outX = x0;
                    outY = y0;
                    outW = x1 - x0;
                    outH = y1 - y0;
                    SubUv(effU0, effV0, effU1, effV1, wu0, wv0, wu1, wv1, out outU0, out outV0, out outU1, out outV1);
                    return;
                }

            default:
                {
                    if (zoom > 1f)
                    {
                        FocalClampedWindow(fx, fy, 1f / zoom, 1f / zoom, out float wu0, out float wv0, out float wu1, out float wv1);
                        SubUv(effU0, effV0, effU1, effV1, wu0, wv0, wu1, wv1, out outU0, out outV0, out outU1, out outV1);
                    }
                    else
                    {
                        outU0 = effU0;
                        outV0 = effV0;
                        outU1 = effU1;
                        outV1 = effV1;
                    }

                    return;
                }
        }
    }

    /// <summary>
    /// Computes the per-axis bordered content clip rectangle strictly in <c>[x, y, w, h]</c>
    /// physical pixel coordinates matching <c>Ravia.WebGpu</c>'s <c>clip_rect_px</c> convention.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ComputeContentClip(
        in Style style,
        float physX,
        float physY,
        float physW,
        float physH,
        float borderTopPx,
        float borderRightPx,
        float borderBottomPx,
        float borderLeftPx,
        float clipX,
        float clipY,
        float clipW,
        float clipH,
        out float outX,
        out float outY,
        out float outW,
        out float outH)
    {
        bool clipAxisX = style.EffectiveOverflowX != OverflowMode.Visible;
        bool clipAxisY = style.EffectiveOverflowY != OverflowMode.Visible;
        outX = clipX;
        outY = clipY;
        outW = clipW;
        outH = clipH;
        if (!clipAxisX && !clipAxisY)
        {
            return;
        }

        if (clipAxisX)
        {
            float cLeft = physX + MathF.Max(0f, borderLeftPx);
            float cRight = MathF.Max(cLeft, physX + physW - MathF.Max(0f, borderRightPx));
            float curRight = clipX + MathF.Max(0f, clipW);
            float nextLeft = MathF.Max(clipX, cLeft);
            float nextRight = MathF.Min(curRight, cRight);
            outX = nextLeft;
            outW = MathF.Max(0f, nextRight - nextLeft);
        }

        if (clipAxisY)
        {
            float cTop = physY + MathF.Max(0f, borderTopPx);
            float cBottom = MathF.Max(cTop, physY + physH - MathF.Max(0f, borderBottomPx));
            float curBottom = clipY + MathF.Max(0f, clipH);
            float nextTop = MathF.Max(clipY, cTop);
            float nextBottom = MathF.Min(curBottom, cBottom);
            outY = nextTop;
            outH = MathF.Max(0f, nextBottom - nextTop);
        }
    }

    /// <summary>
    /// Returns <c>true</c> when <paramref name="t"/> has non-orthogonal shear (<c>a*b + c*d != 0</c>)
    /// or negative-scale reflection (<c>det &lt; 0</c>), matching <c>native/ravia_paint/src/transform.rs</c>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsShearedOrFlipped(in Transform2D t)
    {
        if (t.IsAxisAligned)
        {
            return false;
        }

        float det = (t.A * t.D) - (t.B * t.C);
        if (det < 0f)
        {
            return true;
        }

        float dot = (t.A * t.B) + (t.C * t.D);
        float scaleProd = MathF.Max(t.ScaleX * t.ScaleY, 1e-6f);
        return MathF.Abs(dot) > 1e-4f * scaleProd;
    }

    /// <summary>
    /// Maps an untransformed logical rectangle (scaled to physical pixels) into a GPU instance rect.
    /// When <paramref name="useAffine"/> is <c>true</c> (<c>bit 31 == 1</c>), preserves **unscaled local**
    /// physical dimensions <c>(physW, physH)</c> centered at the transformed physical center so WGSL
    /// <c>vs_main</c> applies the 2×2 affine matrix <c>[A, B; C, D]</c> once without double-scaling.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void MapPhysicalRectForGpu(
        in Transform2D logicalWorld,
        float logicalX,
        float logicalY,
        float logicalW,
        float logicalH,
        float dpi,
        bool snap,
        bool useAffine,
        out float outX,
        out float outY,
        out float outW,
        out float outH)
    {
        if (logicalWorld.IsGeometricIdentity)
        {
            WebGpuInstanceEmitter.SnapBox(logicalX, logicalY, logicalW, logicalH, dpi, snap, out outX, out outY, out outW, out outH);
            return;
        }

        if (!useAffine && logicalWorld.IsAxisAligned)
        {
            logicalWorld.TransformRect(logicalX, logicalY, logicalW, logicalH, out float tx, out float ty, out float tw, out float th);
            WebGpuInstanceEmitter.SnapBox(tx, ty, tw, th, dpi, snap, out outX, out outY, out outW, out outH);
            return;
        }

        float cx = logicalX + (logicalW * 0.5f);
        float cy = logicalY + (logicalH * 0.5f);
        logicalWorld.TransformPoint(cx, cy, out float tcx, out float tcy);
        float tcxPx = tcx * dpi;
        float tcyPx = tcy * dpi;

        if (useAffine)
        {
            float localW = MathF.Max(0f, logicalW * dpi);
            float localH = MathF.Max(0f, logicalH * dpi);
            outX = tcxPx - (localW * 0.5f);
            outY = tcyPx - (localH * 0.5f);
            outW = localW;
            outH = localH;
            return;
        }

        float scaledW = MathF.Max(0f, logicalW * logicalWorld.ScaleX * dpi);
        float scaledH = MathF.Max(0f, logicalH * logicalWorld.ScaleY * dpi);
        outX = tcxPx - (scaledW * 0.5f);
        outY = tcyPx - (scaledH * 0.5f);
        outW = scaledW;
        outH = scaledH;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SubUv(
        float u0, float v0, float u1, float v1,
        float left, float top, float right, float bottom,
        out float outU0, out float outV0, out float outU1, out float outV1)
    {
        float uSpan = u1 - u0;
        float vSpan = v1 - v0;
        outU0 = u0 + (left * uSpan);
        outV0 = v0 + (top * vSpan);
        outU1 = u0 + (right * uSpan);
        outV1 = v0 + (bottom * vSpan);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void FocalClampedWindow(
        float fx, float fy, float visU, float visV,
        out float u0, out float v0, out float u1, out float v1)
    {
        float vu = Math.Clamp(visU, 1e-4f, 1f);
        float vv = Math.Clamp(visV, 1e-4f, 1f);
        u0 = Math.Clamp(fx - (vu * 0.5f), 0f, 1f - vu);
        v0 = Math.Clamp(fy - (vv * 0.5f), 0f, 1f - vv);
        u1 = u0 + vu;
        v1 = v0 + vv;
    }
}
