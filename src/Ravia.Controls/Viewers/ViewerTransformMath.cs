namespace Ravia.Controls;

/// <summary>
/// Pan/zoom transform of an <see cref="InteractiveViewer"/>: a content-space point <c>p</c> is drawn at
/// viewport-local <c>T + Scale·p</c> (uniform scale, top-left origin, no rotation).
/// </summary>
/// <param name="Scale">Uniform zoom factor (<c>1</c> = natural size).</param>
/// <param name="TranslateX">Viewport-local X of the content origin, in logical points.</param>
/// <param name="TranslateY">Viewport-local Y of the content origin, in logical points.</param>
public readonly record struct ViewerTransform(float Scale, float TranslateX, float TranslateY)
{
    /// <summary>The identity transform (<c>Scale = 1</c>, no translation).</summary>
    public static ViewerTransform Identity => new(1f, 0f, 0f);

    /// <summary>Maps a viewport-local point to content coordinates.</summary>
    public void ViewportToContent(float viewportX, float viewportY, out float contentX, out float contentY)
    {
        float s = Scale > 0f ? Scale : 1f;
        contentX = (viewportX - TranslateX) / s;
        contentY = (viewportY - TranslateY) / s;
    }
}

/// <summary>Pure, allocation-free pan/zoom math shared by <see cref="InteractiveViewer"/> (unit-tested directly).</summary>
internal static class ViewerTransformMath
{
    /// <summary>Inertia projection horizon in seconds (target = <c>T + v·τ</c>).</summary>
    public const float InertiaHorizonSeconds = 0.325f;

    /// <summary>Resistance applied to drags past a bound while a finger is down.</summary>
    public const float RubberBandFactor = 0.5f;

    /// <summary>
    /// Focal zoom: <c>S' = clamp(S·k)</c>, <c>T' = f − (f − T)·(S'/S)</c> so the content point under the focal
    /// point (<paramref name="focalX"/>, <paramref name="focalY"/>) stays fixed.
    /// </summary>
    public static ViewerTransform ZoomAbout(in ViewerTransform t, float requestedScale, float focalX, float focalY, float minScale, float maxScale)
    {
        float s0 = t.Scale > 0f ? t.Scale : 1f;
        float s1 = Math.Clamp(float.IsFinite(requestedScale) ? requestedScale : s0, minScale, maxScale);
        float r = s1 / s0;
        return new ViewerTransform(
            s1,
            focalX - ((focalX - t.TranslateX) * r),
            focalY - ((focalY - t.TranslateY) * r));
    }

    /// <summary>
    /// Translation bounds on one axis: centered (<c>min == max</c>) when the scaled content plus both margins fits
    /// (<c>S·c + 2m ≤ v</c>); otherwise <c>[v − S·c − m, m]</c>.
    /// </summary>
    public static void GetBounds(float viewport, float content, float scale, float margin, out float min, out float max)
    {
        float scaled = content * scale;
        float m = MathF.Max(0f, margin);
        if (scaled + (2f * m) <= viewport + 0.01f)
        {
            min = max = (viewport - scaled) * 0.5f;
            return;
        }

        min = viewport - scaled - m;
        max = m;
    }

    /// <summary>True when the scaled content (plus margins) overflows the viewport on this axis.</summary>
    public static bool CanPanAxis(float viewport, float content, float scale, float margin) =>
        (content * scale) + (2f * MathF.Max(0f, margin)) > viewport + 0.01f;

    /// <summary>Clamps <paramref name="value"/> into <c>[min, max]</c>.</summary>
    public static float HardClamp(float value, float min, float max) =>
        value < min ? min : value > max ? max : value;

    /// <summary>Clamps both translation axes of <paramref name="t"/> to their bounds.</summary>
    public static ViewerTransform Clamp(in ViewerTransform t, float viewportW, float viewportH, float contentW, float contentH, float margin)
    {
        GetBounds(viewportW, contentW, t.Scale, margin, out float minX, out float maxX);
        GetBounds(viewportH, contentH, t.Scale, margin, out float minY, out float maxY);
        return new ViewerTransform(t.Scale, HardClamp(t.TranslateX, minX, maxX), HardClamp(t.TranslateY, minY, maxY));
    }

    /// <summary>
    /// Applies a drag delta with rubber-band resistance: movement that ends past a bound is scaled by
    /// <see cref="RubberBandFactor"/> (only the out-of-bounds portion is resisted).
    /// </summary>
    public static float RubberBand(float current, float delta, float min, float max)
    {
        float next = current + delta;
        if (next > max)
        {
            float inside = MathF.Max(0f, max - current);
            float applied = MathF.Min(delta, inside);
            return current + applied + ((delta - applied) * RubberBandFactor);
        }

        if (next < min)
        {
            float inside = MathF.Min(0f, min - current);
            float applied = MathF.Max(delta, inside);
            return current + applied + ((delta - applied) * RubberBandFactor);
        }

        return next;
    }

    /// <summary>Inertia target: <c>clamp(T + v·τ)</c>; outward velocity released outside the bounds is discarded.</summary>
    public static float ProjectInertia(float current, float velocity, float min, float max, out float effectiveVelocity)
    {
        bool outsideLow = current < min - 0.01f;
        bool outsideHigh = current > max + 0.01f;
        if (outsideLow || outsideHigh)
        {
            // Released past a bound: return monotonically to the bound with no velocity (critical damping, no overshoot).
            effectiveVelocity = 0f;
            return outsideLow ? min : max;
        }

        effectiveVelocity = float.IsFinite(velocity) ? velocity : 0f;
        return HardClamp(current + (effectiveVelocity * InertiaHorizonSeconds), min, max);
    }

    /// <summary>Log-space scale interpolation <c>exp(lerp(ln s0, ln s1, p))</c>.</summary>
    public static float InterpolateLog(float s0, float s1, float progress)
    {
        float a = MathF.Log(MathF.Max(1e-4f, s0));
        float b = MathF.Log(MathF.Max(1e-4f, s1));
        return MathF.Exp(a + ((b - a) * Math.Clamp(progress, 0f, 1f)));
    }

    /// <summary>
    /// Interpolates a zoom from <paramref name="from"/> to <paramref name="to"/> at progress <paramref name="p"/> with a
    /// log-space scale and a translation that keeps the transition's fixed point stationary (a pure pan lerps).
    /// </summary>
    public static ViewerTransform InterpolateZoom(in ViewerTransform from, in ViewerTransform to, float p)
    {
        float pc = Math.Clamp(p, 0f, 1f);
        float s0 = from.Scale > 0f ? from.Scale : 1f;
        float r = to.Scale / s0;
        if (MathF.Abs(r - 1f) < 1e-4f)
        {
            return new ViewerTransform(
                to.Scale,
                from.TranslateX + ((to.TranslateX - from.TranslateX) * pc),
                from.TranslateY + ((to.TranslateY - from.TranslateY) * pc));
        }

        // Fixed point f satisfies to.T = f − (f − from.T)·r  ⇒  f = (to.T − from.T·r) / (1 − r).
        float fx = (to.TranslateX - (from.TranslateX * r)) / (1f - r);
        float fy = (to.TranslateY - (from.TranslateY * r)) / (1f - r);
        float s = InterpolateLog(s0, to.Scale, pc);
        float k = s / s0;
        return new ViewerTransform(s, fx - ((fx - from.TranslateX) * k), fy - ((fy - from.TranslateY) * k));
    }
}
