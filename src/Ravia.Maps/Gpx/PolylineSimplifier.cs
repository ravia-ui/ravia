namespace Ravia.Maps;

/// <summary>
/// Zero-GC geographic polyline projector, antimeridian unwrapper, Liang-Barsky viewport segment
/// clipper, and iterative stack-based Douglas-Peucker simplifier writing directly into reusable
/// <see cref="CanvasPoint"/> scratch buffers (staying safely within <see cref="FrameArena.MaxCanvasPoints"/>).
/// </summary>
public sealed class PolylineSimplifier
{
    /// <summary>Default Douglas-Peucker perpendicular tolerance in logical pixels.</summary>
    public const float DefaultEpsilonPt = 1.25f;

    /// <summary>Maximum simplified vertices emitted per draw run so multi-track maps never saturate <see cref="FrameArena.MaxCanvasPoints"/>.</summary>
    public const int DefaultMaxPointsPerRun = 2048;

    private CanvasPoint[] _runBuffer;
    private CanvasPoint[] _simplifiedBuffer;
    private byte[] _keepMask;
    private int[] _stackStart;
    private int[] _stackEnd;

    /// <summary>Creates a reusable <see cref="PolylineSimplifier"/> pre-allocated for <paramref name="initialCapacity"/> vertices.</summary>
    public PolylineSimplifier(int initialCapacity = 512)
    {
        int cap = Math.Max(64, initialCapacity);
        _runBuffer = new CanvasPoint[cap];
        _simplifiedBuffer = new CanvasPoint[cap];
        _keepMask = new byte[cap];
        _stackStart = new int[cap];
        _stackEnd = new int[cap];
    }

    /// <summary>
    /// Projects, antimeridian-unwraps, Liang-Barsky clips, and simplifies <paramref name="polyline"/>
    /// into <paramref name="ctx"/> with optional contrast casing (0 B steady-state GC).
    /// Returns the total number of simplified vertices emitted across all visible clipped runs.
    /// </summary>
    public int DrawPolyline(
        ref CanvasDrawContext ctx,
        MapPolyline polyline,
        in MapViewportSnapshot viewport,
        float epsilonPt = DefaultEpsilonPt,
        int maxPointsBudget = DefaultMaxPointsPerRun)
    {
        ArgumentNullException.ThrowIfNull(polyline);
        GeoPoint[] pts = polyline.Points;
        if (pts.Length < 2 || !viewport.HasSettledSize)
        {
            return 0;
        }

        int budget = Math.Clamp(maxPointsBudget, 2, FrameArena.MaxCanvasPoints - 16);
        float margin = MathF.Max(16f, MathF.Max(polyline.StrokeWidth, polyline.CasingWidth) * 2f);
        float clipMinX = -margin;
        float clipMinY = -margin;
        float clipMaxX = viewport.Width + margin;
        float clipMaxY = viewport.Height + margin;

        double world = WebMercatorProjection.WorldSize(viewport.Zoom, viewport.TileSize);
        WebMercatorProjection.ProjectWorld(viewport.CenterLatitude, viewport.CenterLongitude, viewport.Zoom, out double cx, out double cy, viewport.TileSize);
        double originX = (viewport.Width * 0.5) - cx;
        double originY = (viewport.Height * 0.5) - cy;

        int totalPoints = polyline.Closed ? pts.Length + 1 : pts.Length;
        bool hasPrev = false;
        double prevLon = 0.0;
        float prevX = 0f;
        float prevY = 0f;
        int runCount = 0;
        int totalEmitted = 0;

        for (int idx = 0; idx < totalPoints; idx++)
        {
            GeoPoint nextGeo = pts[idx % pts.Length];
            if (!nextGeo.IsFinite)
            {
                if (runCount >= 2)
                {
                    totalEmitted += FlushRun(ref ctx, polyline, runCount, epsilonPt, budget - totalEmitted);
                }

                runCount = 0;
                hasPrev = false;
                continue;
            }

            if (!hasPrev)
            {
                prevLon = UnwrapNear(WebMercatorProjection.NormalizeLongitude(nextGeo.Longitude), viewport.CenterLongitude);
                WebMercatorProjection.ProjectWorldUnwrapped(nextGeo.Latitude, prevLon, viewport.Zoom, out double prevWx, out double prevWy, viewport.TileSize);
                prevX = (float)(originX + prevWx);
                prevY = (float)(originY + prevWy);
                hasPrev = true;
                continue;
            }

            // Unwrap consecutive longitude to shortest horizontal delta across the antimeridian (±180°).
            double nextLon = UnwrapNear(WebMercatorProjection.NormalizeLongitude(nextGeo.Longitude), prevLon);
            WebMercatorProjection.ProjectWorldUnwrapped(nextGeo.Latitude, nextLon, viewport.Zoom, out double nextWx, out double nextWy, viewport.TileSize);
            float nextX = (float)(originX + nextWx);
            float nextY = (float)(originY + nextWy);

            // Check horizontal world shift copies if the run drifted more than half a world away from viewport center.
            double midX = (prevX + nextX) * 0.5;
            bool shifted = false;
            if (midX < -world * 0.5)
            {
                double shift = Math.Ceiling((-(world * 0.5) - midX) / world) * world;
                prevX += (float)shift;
                nextX += (float)shift;
                nextLon += (shift / world) * 360.0;
                shifted = true;
            }
            else if (midX > viewport.Width + (world * 0.5))
            {
                double shift = Math.Ceiling((midX - (viewport.Width + (world * 0.5))) / world) * world;
                prevX -= (float)shift;
                nextX -= (float)shift;
                nextLon -= (shift / world) * 360.0;
                shifted = true;
            }

            if (shifted && runCount > 0)
            {
                if (runCount >= 2)
                {
                    totalEmitted += FlushRun(ref ctx, polyline, runCount, epsilonPt, budget - totalEmitted);
                }

                runCount = 0;
            }

            if (TryClipSegmentLiangBarsky(
                prevX, prevY, nextX, nextY,
                clipMinX, clipMinY, clipMaxX, clipMaxY,
                out float cx0, out float cy0, out float cx1, out float cy1,
                out bool clippedStart, out bool clippedEnd))
            {
                if (runCount == 0 || clippedStart)
                {
                    if (runCount >= 2)
                    {
                        totalEmitted += FlushRun(ref ctx, polyline, runCount, epsilonPt, budget - totalEmitted);
                    }

                    runCount = 0;
                    AppendRunPoint(ref runCount, new CanvasPoint(cx0, cy0));
                }

                AppendRunPoint(ref runCount, new CanvasPoint(cx1, cy1));

                if (clippedEnd)
                {
                    totalEmitted += FlushRun(ref ctx, polyline, runCount, epsilonPt, budget - totalEmitted);
                    runCount = 0;
                }
            }
            else if (runCount >= 2)
            {
                totalEmitted += FlushRun(ref ctx, polyline, runCount, epsilonPt, budget - totalEmitted);
                runCount = 0;
            }
            else
            {
                runCount = 0;
            }

            prevLon = nextLon;
            prevX = nextX;
            prevY = nextY;

            if (totalEmitted >= budget)
            {
                return totalEmitted;
            }
        }

        if (runCount >= 2 && totalEmitted < budget)
        {
            totalEmitted += FlushRun(ref ctx, polyline, runCount, epsilonPt, budget - totalEmitted);
        }

        return totalEmitted;
    }

    /// <summary>
    /// Runs iterative stack-based Douglas-Peucker simplification on <paramref name="input"/> with
    /// tolerance <paramref name="epsilonPt"/>, writing simplified points into <paramref name="output"/>
    /// (0 B steady-state GC).
    /// </summary>
    public int Simplify(ReadOnlySpan<CanvasPoint> input, float epsilonPt, Span<CanvasPoint> output)
    {
        int n = input.Length;
        if (n == 0 || output.IsEmpty)
        {
            return 0;
        }

        if (n <= 2 || epsilonPt <= 0f)
        {
            int copy = Math.Min(n, output.Length);
            input.Slice(0, copy).CopyTo(output);
            return copy;
        }

        EnsureWorkspace(n);
        Array.Clear(_keepMask, 0, n);
        _keepMask[0] = 1;
        _keepMask[n - 1] = 1;

        float epsSq = epsilonPt * epsilonPt;
        int top = 0;
        _stackStart[top] = 0;
        _stackEnd[top] = n - 1;
        top++;

        while (top > 0)
        {
            top--;
            int start = _stackStart[top];
            int end = _stackEnd[top];
            if (end - start <= 1)
            {
                continue;
            }

            CanvasPoint a = input[start];
            CanvasPoint b = input[end];
            float dx = b.X - a.X;
            float dy = b.Y - a.Y;
            float lenSq = (dx * dx) + (dy * dy);

            float maxDistSq = -1f;
            int splitIdx = -1;
            for (int i = start + 1; i < end; i++)
            {
                CanvasPoint p = input[i];
                float distSq = PerpendicularDistanceSquared(p, a, dx, dy, lenSq);
                if (distSq > maxDistSq)
                {
                    maxDistSq = distSq;
                    splitIdx = i;
                }
            }

            if (splitIdx > start && maxDistSq > epsSq)
            {
                _keepMask[splitIdx] = 1;
                if (top + 2 >= _stackStart.Length)
                {
                    int nextCap = _stackStart.Length * 2;
                    Array.Resize(ref _stackStart, nextCap);
                    Array.Resize(ref _stackEnd, nextCap);
                }

                _stackStart[top] = start;
                _stackEnd[top] = splitIdx;
                top++;
                _stackStart[top] = splitIdx;
                _stackEnd[top] = end;
                top++;
            }
        }

        int written = 0;
        for (int i = 0; i < n && written < output.Length; i++)
        {
            if (_keepMask[i] != 0)
            {
                output[written++] = input[i];
            }
        }

        return written;
    }

    private int FlushRun(
        ref CanvasDrawContext ctx,
        MapPolyline polyline,
        int runCount,
        float epsilonPt,
        int remainingBudget)
    {
        bool hasCasing = polyline.CasingWidth > polyline.StrokeWidth && polyline.CasingColor.IsVisible;
        int maxSinglePass = hasCasing ? remainingBudget / 2 : remainingBudget;
        if (runCount < 2 || maxSinglePass < 2)
        {
            return 0;
        }

        EnsureWorkspace(runCount);
        float eps = float.IsFinite(epsilonPt) && epsilonPt > 0f ? epsilonPt : DefaultEpsilonPt;
        int simplifiedCount = Simplify(_runBuffer.AsSpan(0, runCount), eps, _simplifiedBuffer.AsSpan(0, runCount));

        // If a single run still exceeds maxSinglePass (e.g., dense zigzag GPX), adaptively decimate.
        while (simplifiedCount > maxSinglePass && eps < 64f)
        {
            eps *= 2f;
            simplifiedCount = Simplify(_runBuffer.AsSpan(0, runCount), eps, _simplifiedBuffer.AsSpan(0, runCount));
        }

        if (simplifiedCount > maxSinglePass)
        {
            simplifiedCount = DecimateUniform(_simplifiedBuffer, simplifiedCount, maxSinglePass);
        }

        if (simplifiedCount < 2)
        {
            return 0;
        }

        ReadOnlySpan<CanvasPoint> span = _simplifiedBuffer.AsSpan(0, simplifiedCount);
        if (hasCasing)
        {
            ctx.DrawPolyline(
                span,
                polyline.CasingWidth,
                polyline.CasingColor,
                roundCapsAndJoins: true,
                closed: false,
                dashLength: polyline.DashLength,
                gapLength: polyline.GapLength);
        }

        ctx.DrawPolyline(
            span,
            polyline.StrokeWidth,
            polyline.StrokeColor,
            roundCapsAndJoins: true,
            closed: false,
            dashLength: polyline.DashLength,
            gapLength: polyline.GapLength);

        return hasCasing ? simplifiedCount * 2 : simplifiedCount;
    }

    private void AppendRunPoint(ref int runCount, CanvasPoint pt)
    {
        if (runCount > 0)
        {
            CanvasPoint last = _runBuffer[runCount - 1];
            float dx = pt.X - last.X;
            float dy = pt.Y - last.Y;
            if ((dx * dx) + (dy * dy) < 0.01f)
            {
                return;
            }
        }

        if (runCount >= _runBuffer.Length)
        {
            Array.Resize(ref _runBuffer, _runBuffer.Length * 2);
        }

        _runBuffer[runCount++] = pt;
    }

    private void EnsureWorkspace(int required)
    {
        if (required <= _simplifiedBuffer.Length)
        {
            return;
        }

        int nextCap = _simplifiedBuffer.Length;
        while (nextCap < required)
        {
            nextCap *= 2;
        }

        Array.Resize(ref _simplifiedBuffer, nextCap);
        Array.Resize(ref _keepMask, nextCap);
        if (_stackStart.Length < nextCap)
        {
            Array.Resize(ref _stackStart, nextCap);
            Array.Resize(ref _stackEnd, nextCap);
        }
    }

    private static int DecimateUniform(CanvasPoint[] buffer, int count, int targetMax)
    {
        if (count <= targetMax || targetMax < 2)
        {
            return Math.Min(count, targetMax);
        }

        double step = (count - 1.0) / (targetMax - 1.0);
        for (int i = 1; i < targetMax - 1; i++)
        {
            int src = (int)Math.Round(i * step);
            buffer[i] = buffer[Math.Clamp(src, 0, count - 1)];
        }

        buffer[targetMax - 1] = buffer[count - 1];
        return targetMax;
    }

    private static double UnwrapNear(double lon, double referenceLon)
    {
        double diff = lon - referenceLon;
        while (diff > 180.0)
        {
            lon -= 360.0;
            diff -= 360.0;
        }

        while (diff < -180.0)
        {
            lon += 360.0;
            diff += 360.0;
        }

        return lon;
    }

    private static float PerpendicularDistanceSquared(CanvasPoint p, CanvasPoint a, float dx, float dy, float lenSq)
    {
        if (lenSq <= 1e-8f)
        {
            float px = p.X - a.X;
            float py = p.Y - a.Y;
            return (px * px) + (py * py);
        }

        float t = Math.Clamp((((p.X - a.X) * dx) + ((p.Y - a.Y) * dy)) / lenSq, 0f, 1f);
        float projX = a.X + (t * dx);
        float projY = a.Y + (t * dy);
        float ex = p.X - projX;
        float ey = p.Y - projY;
        return (ex * ex) + (ey * ey);
    }

    /// <summary>Liang-Barsky parametric line-segment clip against an axis-aligned rectangle.</summary>
    internal static bool TryClipSegmentLiangBarsky(
        float x0,
        float y0,
        float x1,
        float y1,
        float minX,
        float minY,
        float maxX,
        float maxY,
        out float cx0,
        out float cy0,
        out float cx1,
        out float cy1,
        out bool clippedStart,
        out bool clippedEnd)
    {
        float dx = x1 - x0;
        float dy = y1 - y0;
        float t0 = 0f;
        float t1 = 1f;

        if (!ClipTest(-dx, x0 - minX, ref t0, ref t1) ||
            !ClipTest(dx, maxX - x0, ref t0, ref t1) ||
            !ClipTest(-dy, y0 - minY, ref t0, ref t1) ||
            !ClipTest(dy, maxY - y0, ref t0, ref t1))
        {
            cx0 = cy0 = cx1 = cy1 = 0f;
            clippedStart = clippedEnd = false;
            return false;
        }

        clippedStart = t0 > 0f;
        clippedEnd = t1 < 1f;
        cx0 = x0 + (t0 * dx);
        cy0 = y0 + (t0 * dy);
        cx1 = x0 + (t1 * dx);
        cy1 = y0 + (t1 * dy);
        return true;
    }

    private static bool ClipTest(float p, float q, ref float t0, ref float t1)
    {
        if (MathF.Abs(p) < 1e-8f)
        {
            return q >= 0f;
        }

        float r = q / p;
        if (p < 0f)
        {
            if (r > t1)
            {
                return false;
            }

            if (r > t0)
            {
                t0 = r;
            }
        }
        else
        {
            if (r < t0)
            {
                return false;
            }

            if (r < t1)
            {
                t1 = r;
            }
        }

        return true;
    }
}
