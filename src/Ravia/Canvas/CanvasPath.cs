using System.Globalization;
using System.Runtime.CompilerServices;

namespace Ravia;

/// <summary>
/// Zero-GC reusable 2D Bezier vector path builder for <see cref="CanvasDrawContext"/>.
/// </summary>
/// <remarks>
/// Store a <see cref="CanvasPath"/> instance on your component and call <see cref="Clear"/> each
/// frame before appending segments (<see cref="MoveTo"/>, <see cref="LineTo"/>, <see cref="QuadTo"/>,
/// <see cref="CubicTo"/>, <see cref="ArcTo"/>, <see cref="Close"/>) for 0 B steady-state GC.
/// Encodes directly into <see cref="CanvasPoint"/> verb packets ready for bulk copy into
/// <see cref="FrameArena"/>.
/// </remarks>
public sealed class CanvasPath
{
    private const int DefaultCapacity = 32;
    private const float Kappa = 0.5522847498307936f;

    private CanvasPoint[] _packets;
    private int _count;
    private int _segmentCount;
    private float _currentX;
    private float _currentY;
    private float _subpathStartX;
    private float _subpathStartY;
    private bool _hasCurrentPoint;

    /// <summary>Creates an empty reusable <see cref="CanvasPath"/> with initial packet capacity.</summary>
    public CanvasPath(int initialCapacity = DefaultCapacity)
    {
        int cap = initialCapacity > 0 ? initialCapacity : DefaultCapacity;
        _packets = new CanvasPoint[cap];
    }

    /// <summary>Total number of encoded <see cref="CanvasPoint"/> wire packets in this path.</summary>
    public int PacketCount => _count;

    /// <summary>Total number of path verb segments appended since creation or last <see cref="Clear"/>.</summary>
    public int SegmentCount => _segmentCount;

    /// <summary>True when no path segments have been recorded.</summary>
    public bool IsEmpty => _count == 0;

    /// <summary>Read-only view over the wire verb packet buffer.</summary>
    public ReadOnlySpan<CanvasPoint> Packets => _packets.AsSpan(0, _count);

    /// <summary>Resets the path without releasing its backing buffer (0 B steady-state GC).</summary>
    public void Clear()
    {
        _count = 0;
        _segmentCount = 0;
        _currentX = 0f;
        _currentY = 0f;
        _subpathStartX = 0f;
        _subpathStartY = 0f;
        _hasCurrentPoint = false;
    }

    /// <summary>Starts a new subpath at (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public void MoveTo(float x, float y)
    {
        if (!AreFinite(x, y))
        {
            return;
        }

        EnsureCapacity(_count + 2);
        _packets[_count++] = new CanvasPoint((float)CanvasPathVerb.MoveTo, 0f);
        _packets[_count++] = new CanvasPoint(x, y);
        _segmentCount++;
        _currentX = x;
        _currentY = y;
        _subpathStartX = x;
        _subpathStartY = y;
        _hasCurrentPoint = true;
    }

    /// <summary>Appends a straight line segment from the current point to (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public void LineTo(float x, float y)
    {
        if (!AreFinite(x, y))
        {
            return;
        }

        if (!_hasCurrentPoint)
        {
            MoveTo(x, y);
            return;
        }

        EnsureCapacity(_count + 2);
        _packets[_count++] = new CanvasPoint((float)CanvasPathVerb.LineTo, 0f);
        _packets[_count++] = new CanvasPoint(x, y);
        _segmentCount++;
        _currentX = x;
        _currentY = y;
    }

    /// <summary>Appends a quadratic Bezier curve with control point (<paramref name="cx"/>, <paramref name="cy"/>) to (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public void QuadTo(float cx, float cy, float x, float y)
    {
        if (!AreFinite(cx, cy) || !AreFinite(x, y))
        {
            return;
        }

        if (!_hasCurrentPoint)
        {
            MoveTo(0f, 0f);
        }

        EnsureCapacity(_count + 3);
        _packets[_count++] = new CanvasPoint((float)CanvasPathVerb.QuadTo, 0f);
        _packets[_count++] = new CanvasPoint(cx, cy);
        _packets[_count++] = new CanvasPoint(x, y);
        _segmentCount++;
        _currentX = x;
        _currentY = y;
    }

    /// <summary>Appends a cubic Bezier curve with control points (<paramref name="c1x"/>, <paramref name="c1y"/>) and (<paramref name="c2x"/>, <paramref name="c2y"/>) to (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y)
    {
        if (!AreFinite(c1x, c1y) || !AreFinite(c2x, c2y) || !AreFinite(x, y))
        {
            return;
        }

        if (!_hasCurrentPoint)
        {
            MoveTo(0f, 0f);
        }

        EnsureCapacity(_count + 4);
        _packets[_count++] = new CanvasPoint((float)CanvasPathVerb.CubicTo, 0f);
        _packets[_count++] = new CanvasPoint(c1x, c1y);
        _packets[_count++] = new CanvasPoint(c2x, c2y);
        _packets[_count++] = new CanvasPoint(x, y);
        _segmentCount++;
        _currentX = x;
        _currentY = y;
    }

    /// <summary>
    /// Appends an SVG elliptical arc from the current point to (<paramref name="x"/>, <paramref name="y"/>),
    /// lowered into 1–4 exact cubic Bezier segments per the W3C SVG 1.1 F.6.5–F.6.6 specification.
    /// </summary>
    public void ArcTo(
        float rx,
        float ry,
        float xAxisRotationDegrees,
        bool largeArc,
        bool sweep,
        float x,
        float y)
    {
        if (!AreFinite(rx, ry) || !float.IsFinite(xAxisRotationDegrees) || !AreFinite(x, y))
        {
            return;
        }

        if (!_hasCurrentPoint)
        {
            MoveTo(x, y);
            return;
        }

        double x1 = _currentX;
        double y1 = _currentY;
        double x2 = x;
        double y2 = y;

        if (Math.Abs(x1 - x2) < 1e-6 && Math.Abs(y1 - y2) < 1e-6)
        {
            return;
        }

        double absRx = Math.Abs(rx);
        double absRy = Math.Abs(ry);
        if (absRx < 1e-6 || absRy < 1e-6)
        {
            LineTo(x, y);
            return;
        }

        double phi = xAxisRotationDegrees * (Math.PI / 180.0);
        double sinPhi = Math.Sin(phi);
        double cosPhi = Math.Cos(phi);

        double dx2 = (x1 - x2) * 0.5;
        double dy2 = (y1 - y2) * 0.5;
        double x1p = (cosPhi * dx2) + (sinPhi * dy2);
        double y1p = (-sinPhi * dx2) + (cosPhi * dy2);

        double rxSq = absRx * absRx;
        double rySq = absRy * absRy;
        double x1pSq = x1p * x1p;
        double y1pSq = y1p * y1p;

        double lambda = (x1pSq / rxSq) + (y1pSq / rySq);
        if (lambda > 1.0)
        {
            double scale = Math.Sqrt(lambda);
            absRx *= scale;
            absRy *= scale;
            rxSq = absRx * absRx;
            rySq = absRy * absRy;
        }

        double num = Math.Max(0.0, (rxSq * rySq) - (rxSq * y1pSq) - (rySq * x1pSq));
        double den = (rxSq * y1pSq) + (rySq * x1pSq);
        double factor = den > 1e-12 ? Math.Sqrt(num / den) : 0.0;
        if (largeArc == sweep)
        {
            factor = -factor;
        }

        double cxp = factor * ((absRx * y1p) / absRy);
        double cyp = factor * (-(absRy * x1p) / absRx);

        double cx = (cosPhi * cxp) - (sinPhi * cyp) + ((x1 + x2) * 0.5);
        double cy = (sinPhi * cxp) + (cosPhi * cyp) + ((y1 + y2) * 0.5);

        double ux = (x1p - cxp) / absRx;
        double uy = (y1p - cyp) / absRy;
        double vx = (-x1p - cxp) / absRx;
        double vy = (-y1p - cyp) / absRy;

        double theta1 = VectorAngle(1.0, 0.0, ux, uy);
        double deltaTheta = VectorAngle(ux, uy, vx, vy);
        if (!sweep && deltaTheta > 0.0)
        {
            deltaTheta -= 2.0 * Math.PI;
        }
        else if (sweep && deltaTheta < 0.0)
        {
            deltaTheta += 2.0 * Math.PI;
        }

        int segs = Math.Clamp((int)Math.Ceiling(Math.Abs(deltaTheta) / (Math.PI * 0.5)), 1, 4);
        double segAngle = deltaTheta / segs;
        double alpha = (4.0 / 3.0) * Math.Tan(segAngle * 0.25);

        for (int i = 0; i < segs; i++)
        {
            double a0 = theta1 + (i * segAngle);
            double a1 = a0 + segAngle;
            double cos0 = Math.Cos(a0);
            double sin0 = Math.Sin(a0);
            double cos1 = Math.Cos(a1);
            double sin1 = Math.Sin(a1);

            double p1x = cos0 - (alpha * sin0);
            double p1y = sin0 + (alpha * cos0);
            double p2x = cos1 + (alpha * sin1);
            double p2y = sin1 - (alpha * cos1);

            float c1x = (float)((cosPhi * absRx * p1x) - (sinPhi * absRy * p1y) + cx);
            float c1y = (float)((sinPhi * absRx * p1x) + (cosPhi * absRy * p1y) + cy);
            float c2x = (float)((cosPhi * absRx * p2x) - (sinPhi * absRy * p2y) + cx);
            float c2y = (float)((sinPhi * absRx * p2x) + (cosPhi * absRy * p2y) + cy);
            float ex = i == segs - 1
                ? x
                : (float)((cosPhi * absRx * cos1) - (sinPhi * absRy * sin1) + cx);
            float ey = i == segs - 1
                ? y
                : (float)((sinPhi * absRx * cos1) + (cosPhi * absRy * sin1) + cy);

            CubicTo(c1x, c1y, c2x, c2y, ex, ey);
        }
    }

    /// <summary>Closes the current subpath back to its initial <see cref="MoveTo"/> point.</summary>
    public void Close()
    {
        if (!_hasCurrentPoint)
        {
            return;
        }

        EnsureCapacity(_count + 1);
        _packets[_count++] = new CanvasPoint((float)CanvasPathVerb.Close, 0f);
        _segmentCount++;
        _currentX = _subpathStartX;
        _currentY = _subpathStartY;
    }

    /// <summary>Appends a closed axis-aligned rectangle subpath.</summary>
    public void AddRect(float x, float y, float width, float height)
    {
        if (!AreFinite(x, y) || !AreFinite(width, height) || width <= 0f || height <= 0f)
        {
            return;
        }

        MoveTo(x, y);
        LineTo(x + width, y);
        LineTo(x + width, y + height);
        LineTo(x, y + height);
        Close();
    }

    /// <summary>Appends a closed rounded-rectangle subpath using exact circular corner cubics.</summary>
    public void AddRoundedRect(float x, float y, float width, float height, float radius)
    {
        if (!AreFinite(x, y) || !AreFinite(width, height) || width <= 0f || height <= 0f)
        {
            return;
        }

        float r = float.IsFinite(radius) && radius > 0f ? MathF.Min(radius, MathF.Min(width, height) * 0.5f) : 0f;
        if (r <= 1e-4f)
        {
            AddRect(x, y, width, height);
            return;
        }

        float k = r * Kappa;
        float x1 = x + width;
        float y1 = y + height;
        MoveTo(x + r, y);
        LineTo(x1 - r, y);
        CubicTo(x1 - r + k, y, x1, y + r - k, x1, y + r);
        LineTo(x1, y1 - r);
        CubicTo(x1, y1 - r + k, x1 - r + k, y1, x1 - r, y1);
        LineTo(x + r, y1);
        CubicTo(x + r - k, y1, x, y1 - r + k, x, y1 - r);
        LineTo(x, y + r);
        CubicTo(x, y + r - k, x + r - k, y, x + r, y);
        Close();
    }

    /// <summary>Appends a closed ellipse inscribed in (<paramref name="x"/>, <paramref name="y"/>, <paramref name="width"/>, <paramref name="height"/>).</summary>
    public void AddOval(float x, float y, float width, float height)
    {
        if (!AreFinite(x, y) || !AreFinite(width, height) || width <= 0f || height <= 0f)
        {
            return;
        }

        float rx = width * 0.5f;
        float ry = height * 0.5f;
        float cx = x + rx;
        float cy = y + ry;
        float kx = rx * Kappa;
        float ky = ry * Kappa;

        MoveTo(cx + rx, cy);
        CubicTo(cx + rx, cy + ky, cx + kx, cy + ry, cx, cy + ry);
        CubicTo(cx - kx, cy + ry, cx - rx, cy + ky, cx - rx, cy);
        CubicTo(cx - rx, cy - ky, cx - kx, cy - ry, cx, cy - ry);
        CubicTo(cx + kx, cy - ry, cx + rx, cy - ky, cx + rx, cy);
        Close();
    }

    /// <summary>Appends a closed circle centered at (<paramref name="cx"/>, <paramref name="cy"/>).</summary>
    public void AddCircle(float cx, float cy, float radius)
    {
        if (!AreFinite(cx, cy) || !float.IsFinite(radius) || radius <= 0f)
        {
            return;
        }

        AddOval(cx - radius, cy - radius, radius * 2f, radius * 2f);
    }

    /// <summary>
    /// Parses an SVG path data (<c>d</c>) string into a new <see cref="CanvasPath"/>.
    /// Supports <c>M/m, L/l, H/h, V/v, Q/q, T/t, C/c, S/s, A/a, Z/z</c>.
    /// </summary>
    public static CanvasPath ParseSvg(ReadOnlySpan<char> d)
    {
        CanvasPath path = new();
        _ = TryParseSvg(d, path);
        return path;
    }

    /// <summary>
    /// Parses an SVG path data (<c>d</c>) string directly into an existing reusable <paramref name="target"/>
    /// with 0 B steady-state GC allocation (after <paramref name="target"/> reaches capacity).
    /// </summary>
    public static bool TryParseSvg(ReadOnlySpan<char> d, CanvasPath target)
    {
        ArgumentNullException.ThrowIfNull(target);
        target.Clear();
        int pos = 0;
        char cmd = '\0';
        char prevCmd = '\0';
        float lastCtrlX = 0f;
        float lastCtrlY = 0f;

        while (true)
        {
            SkipSeparators(d, ref pos);
            if (pos >= d.Length)
            {
                return true;
            }

            char ch = d[pos];
            if (IsSvgCommand(ch))
            {
                cmd = ch;
                pos++;
            }
            else if (cmd == '\0')
            {
                return false;
            }

            bool relative = cmd is >= 'a' and <= 'z';
            char upper = relative ? (char)(cmd - 32) : cmd;

            switch (upper)
            {
                case 'M':
                    if (!ReadFloat(d, ref pos, out float mx) || !ReadFloat(d, ref pos, out float my))
                    {
                        return false;
                    }

                    if (relative && target._hasCurrentPoint)
                    {
                        mx += target._currentX;
                        my += target._currentY;
                    }

                    target.MoveTo(mx, my);
                    lastCtrlX = mx;
                    lastCtrlY = my;
                    prevCmd = cmd;
                    // Subsequent implicit coordinate pairs after M/m are treated as L/l per SVG spec.
                    cmd = relative ? 'l' : 'L';
                    break;

                case 'L':
                    if (!ReadFloat(d, ref pos, out float lx) || !ReadFloat(d, ref pos, out float ly))
                    {
                        return false;
                    }

                    if (relative && target._hasCurrentPoint)
                    {
                        lx += target._currentX;
                        ly += target._currentY;
                    }

                    target.LineTo(lx, ly);
                    lastCtrlX = lx;
                    lastCtrlY = ly;
                    prevCmd = cmd;
                    break;

                case 'H':
                    if (!ReadFloat(d, ref pos, out float hx))
                    {
                        return false;
                    }

                    if (relative && target._hasCurrentPoint)
                    {
                        hx += target._currentX;
                    }

                    target.LineTo(hx, target._currentY);
                    lastCtrlX = target._currentX;
                    lastCtrlY = target._currentY;
                    prevCmd = cmd;
                    break;

                case 'V':
                    if (!ReadFloat(d, ref pos, out float vy))
                    {
                        return false;
                    }

                    if (relative && target._hasCurrentPoint)
                    {
                        vy += target._currentY;
                    }

                    target.LineTo(target._currentX, vy);
                    lastCtrlX = target._currentX;
                    lastCtrlY = target._currentY;
                    prevCmd = cmd;
                    break;

                case 'Q':
                    if (!ReadFloat(d, ref pos, out float qcx) || !ReadFloat(d, ref pos, out float qcy) ||
                        !ReadFloat(d, ref pos, out float qx) || !ReadFloat(d, ref pos, out float qy))
                    {
                        return false;
                    }

                    if (relative && target._hasCurrentPoint)
                    {
                        qcx += target._currentX;
                        qcy += target._currentY;
                        qx += target._currentX;
                        qy += target._currentY;
                    }

                    target.QuadTo(qcx, qcy, qx, qy);
                    lastCtrlX = qcx;
                    lastCtrlY = qcy;
                    prevCmd = cmd;
                    break;

                case 'T':
                    if (!ReadFloat(d, ref pos, out float tx) || !ReadFloat(d, ref pos, out float ty))
                    {
                        return false;
                    }

                    float tcx = prevCmd is 'Q' or 'q' or 'T' or 't'
                        ? (2f * target._currentX) - lastCtrlX
                        : target._currentX;
                    float tcy = prevCmd is 'Q' or 'q' or 'T' or 't'
                        ? (2f * target._currentY) - lastCtrlY
                        : target._currentY;
                    if (relative && target._hasCurrentPoint)
                    {
                        tx += target._currentX;
                        ty += target._currentY;
                    }

                    target.QuadTo(tcx, tcy, tx, ty);
                    lastCtrlX = tcx;
                    lastCtrlY = tcy;
                    prevCmd = cmd;
                    break;

                case 'C':
                    if (!ReadFloat(d, ref pos, out float c1x) || !ReadFloat(d, ref pos, out float c1y) ||
                        !ReadFloat(d, ref pos, out float c2x) || !ReadFloat(d, ref pos, out float c2y) ||
                        !ReadFloat(d, ref pos, out float cx) || !ReadFloat(d, ref pos, out float cy))
                    {
                        return false;
                    }

                    if (relative && target._hasCurrentPoint)
                    {
                        c1x += target._currentX;
                        c1y += target._currentY;
                        c2x += target._currentX;
                        c2y += target._currentY;
                        cx += target._currentX;
                        cy += target._currentY;
                    }

                    target.CubicTo(c1x, c1y, c2x, c2y, cx, cy);
                    lastCtrlX = c2x;
                    lastCtrlY = c2y;
                    prevCmd = cmd;
                    break;

                case 'S':
                    if (!ReadFloat(d, ref pos, out float sc2x) || !ReadFloat(d, ref pos, out float sc2y) ||
                        !ReadFloat(d, ref pos, out float sx) || !ReadFloat(d, ref pos, out float sy))
                    {
                        return false;
                    }

                    float sc1x = prevCmd is 'C' or 'c' or 'S' or 's'
                        ? (2f * target._currentX) - lastCtrlX
                        : target._currentX;
                    float sc1y = prevCmd is 'C' or 'c' or 'S' or 's'
                        ? (2f * target._currentY) - lastCtrlY
                        : target._currentY;
                    if (relative && target._hasCurrentPoint)
                    {
                        sc2x += target._currentX;
                        sc2y += target._currentY;
                        sx += target._currentX;
                        sy += target._currentY;
                    }

                    target.CubicTo(sc1x, sc1y, sc2x, sc2y, sx, sy);
                    lastCtrlX = sc2x;
                    lastCtrlY = sc2y;
                    prevCmd = cmd;
                    break;

                case 'A':
                    if (!ReadFloat(d, ref pos, out float arx) || !ReadFloat(d, ref pos, out float ary) ||
                        !ReadFloat(d, ref pos, out float arot) || !ReadArcFlag(d, ref pos, out bool largeArc) ||
                        !ReadArcFlag(d, ref pos, out bool sweep) || !ReadFloat(d, ref pos, out float ax) ||
                        !ReadFloat(d, ref pos, out float ay))
                    {
                        return false;
                    }

                    if (relative && target._hasCurrentPoint)
                    {
                        ax += target._currentX;
                        ay += target._currentY;
                    }

                    target.ArcTo(arx, ary, arot, largeArc, sweep, ax, ay);
                    lastCtrlX = target._currentX;
                    lastCtrlY = target._currentY;
                    prevCmd = cmd;
                    break;

                case 'Z':
                    target.Close();
                    lastCtrlX = target._currentX;
                    lastCtrlY = target._currentY;
                    prevCmd = cmd;
                    cmd = '\0';
                    break;

                default:
                    return false;
            }
        }
    }

    private void EnsureCapacity(int required)
    {
        if (required <= _packets.Length)
        {
            return;
        }

        int next = _packets.Length * 2;
        while (next < required)
        {
            next *= 2;
        }

        Array.Resize(ref _packets, next);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool AreFinite(float x, float y) => float.IsFinite(x) && float.IsFinite(y);

    private static double VectorAngle(double ux, double uy, double vx, double vy)
    {
        double dot = (ux * vx) + (uy * vy);
        double len = Math.Sqrt(((ux * ux) + (uy * uy)) * ((vx * vx) + (vy * vy)));
        double cos = len > 1e-12 ? Math.Clamp(dot / len, -1.0, 1.0) : 1.0;
        double angle = Math.Acos(cos);
        if ((ux * vy) - (uy * vx) < 0.0)
        {
            angle = -angle;
        }

        return angle;
    }

    private static bool IsSvgCommand(char c) =>
        c is 'M' or 'm' or 'L' or 'l' or 'H' or 'h' or 'V' or 'v'
          or 'Q' or 'q' or 'T' or 't' or 'C' or 'c' or 'S' or 's'
          or 'A' or 'a' or 'Z' or 'z';

    private static void SkipSeparators(ReadOnlySpan<char> d, ref int pos)
    {
        while (pos < d.Length && (d[pos] is ' ' or '\t' or '\r' or '\n' or ','))
        {
            pos++;
        }
    }

    private static bool ReadArcFlag(ReadOnlySpan<char> d, ref int pos, out bool flag)
    {
        SkipSeparators(d, ref pos);
        if (pos < d.Length && d[pos] is '0' or '1')
        {
            flag = d[pos] == '1';
            pos++;
            return true;
        }

        flag = false;
        return false;
    }

    private static bool ReadFloat(ReadOnlySpan<char> d, ref int pos, out float value)
    {
        SkipSeparators(d, ref pos);
        int start = pos;
        if (pos < d.Length && d[pos] is '+' or '-')
        {
            pos++;
        }

        bool hasDigits = false;
        while (pos < d.Length && d[pos] is >= '0' and <= '9')
        {
            pos++;
            hasDigits = true;
        }

        if (pos < d.Length && d[pos] == '.')
        {
            pos++;
            while (pos < d.Length && d[pos] is >= '0' and <= '9')
            {
                pos++;
                hasDigits = true;
            }
        }

        if (!hasDigits)
        {
            value = 0f;
            pos = start;
            return false;
        }

        if (pos < d.Length && d[pos] is 'e' or 'E')
        {
            int expPos = pos + 1;
            if (expPos < d.Length && d[expPos] is '+' or '-')
            {
                expPos++;
            }

            int expDigitsStart = expPos;
            while (expPos < d.Length && d[expPos] is >= '0' and <= '9')
            {
                expPos++;
            }

            if (expPos > expDigitsStart)
            {
                pos = expPos;
            }
        }

        return float.TryParse(d[start..pos], NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
               float.IsFinite(value);
    }
}
