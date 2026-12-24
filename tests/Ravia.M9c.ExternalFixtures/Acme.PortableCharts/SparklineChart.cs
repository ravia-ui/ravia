using Ravia;

namespace Acme.Charts;

/// <summary>
/// Pure portable zero-GC sparkline chart rendered directly via <see cref="FrameBuilder.Canvas"/>
/// and <see cref="CanvasScope"/> with zero platform adapters.
/// </summary>
public sealed class SparklineChart : RaviaComponent
{
    private const int MaxRenderedPoints = 64;

    /// <summary>Numeric data series to plot (non-finite values are safely skipped).</summary>
    [Parameter]
    public float[]? Values { get; set; }

    /// <summary>Logical width of the sparkline canvas in points.</summary>
    [Parameter]
    public float Width { get; set; } = 240f;

    /// <summary>Logical height of the sparkline canvas in points.</summary>
    [Parameter]
    public float Height { get; set; } = 64f;

    /// <summary>Polyline stroke width in logical points.</summary>
    [Parameter]
    public float StrokeWidth { get; set; } = 2f;

    /// <summary>Stroke color token for the sparkline curve.</summary>
    [Parameter]
    public ColorToken LineColor { get; set; } = ColorToken.FromTheme(ThemeColorId.Accent);

    /// <summary>Fill color token for the sparkline background bars.</summary>
    [Parameter]
    public ColorToken BarColor { get; set; } = ColorToken.FromTheme(ThemeColorId.AccentMuted);

    /// <summary>Number of 2D canvas commands emitted during the most recent render.</summary>
    public uint LastEmittedCommandCount { get; private set; }

    /// <summary>Number of finite samples plotted during the most recent render.</summary>
    public int LastPlottedSampleCount { get; private set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        float width = float.IsFinite(Width) && Width > 8f ? Width : 240f;
        float height = float.IsFinite(Height) && Height > 8f ? Height : 64f;
        float strokeWidth = float.IsFinite(StrokeWidth) && StrokeWidth > 0.25f ? StrokeWidth : 2f;

        Style canvasStyle = CanvasStyle(width, height);
        CanvasScope scope = b.Canvas(in canvasStyle);
        try
        {
            float drawW = scope.Width > 0f ? scope.Width : width;
            float drawH = scope.Height > 0f ? scope.Height : height;
            const float pad = 4f;
            float innerW = MathF.Max(0f, drawW - (pad * 2f));
            float innerH = MathF.Max(1f, drawH - (pad * 2f));

            scope.FillRect(0f, 0f, drawW, drawH, ColorToken.FromTheme(ThemeColorId.Surface), radius: 6f);
            scope.DrawLine(
                pad,
                drawH - pad,
                drawW - pad,
                drawH - pad,
                strokeWidth: 1f,
                ColorToken.FromTheme(ThemeColorId.BorderSubtle));

            Span<float> samples = stackalloc float[MaxRenderedPoints];
            int sampleCount = ExtractFiniteSamples(Values, samples, out float min, out float max);
            LastPlottedSampleCount = sampleCount;

            if (sampleCount == 1)
            {
                float cx = pad + (innerW * 0.5f);
                float cy = pad + (innerH * 0.5f);
                scope.FillRect(cx - 4f, cy, 8f, MathF.Max(2f, (drawH - pad) - cy), BarColor, radius: 2f);
                scope.DrawCircle(cx, cy, radius: 3f, fill: LineColor);
            }
            else if (sampleCount >= 2)
            {
                float span = max - min;
                bool flat = span <= 1e-6f;
                Span<CanvasPoint> points = stackalloc CanvasPoint[sampleCount];
                float stepX = innerW / (sampleCount - 1);
                float barWidth = MathF.Min(innerW, MathF.Max(2f, (innerW / sampleCount) * 0.5f));
                float maxBarX = MathF.Max(pad, (drawW - pad) - barWidth);

                for (int i = 0; i < sampleCount; i++)
                {
                    float norm = flat ? 0.5f : (samples[i] - min) / span;
                    float x = pad + (i * stepX);
                    float y = pad + ((1f - norm) * innerH);
                    points[i] = new CanvasPoint(x, y);

                    if (barWidth > 0f)
                    {
                        float barHeight = MathF.Max(2f, (drawH - pad) - y);
                        float barX = Math.Clamp(x - (barWidth * 0.5f), pad, maxBarX);
                        scope.FillRect(barX, y, barWidth, barHeight, BarColor, radius: 1f);
                    }
                }

                scope.DrawPolyline(points, strokeWidth, LineColor, roundCapsAndJoins: true);
            }

            LastEmittedCommandCount = scope.EmittedCommandCount;
        }
        finally
        {
            scope.Dispose();
        }
    }

    private static int ExtractFiniteSamples(
        float[]? source,
        Span<float> destination,
        out float min,
        out float max)
    {
        min = float.PositiveInfinity;
        max = float.NegativeInfinity;
        if (source is null || source.Length == 0)
        {
            return 0;
        }

        int stride = source.Length <= destination.Length
            ? 1
            : (source.Length + destination.Length - 1) / destination.Length;

        int count = 0;
        for (int i = 0; i < source.Length && count < destination.Length; i += stride)
        {
            float v = source[i];
            if (!float.IsFinite(v))
            {
                continue;
            }

            destination[count++] = v;
            if (v < min)
            {
                min = v;
            }

            if (v > max)
            {
                max = v;
            }
        }

        return count;
    }

    private static Style CanvasStyle(float width, float height) => Style.Default with
    {
        Width = Dimension.Px(width),
        Height = Dimension.Px(height),
    };
}
