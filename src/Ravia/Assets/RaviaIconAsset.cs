using System.Globalization;
using System.Reflection;
using System.Text;
using System.Xml;

namespace Ravia;

/// <summary>
/// Immutable, lazily decoded monochrome SVG icon asset loaded from an embedded assembly resource
/// (via <c>asset://{PackageId}/...</c>) or raw SVG/path text. Parses once on first access into a
/// bounded UTF-8 SVG path buffer (<c>&lt;= 8,192</c> bytes) and serves <see cref="PathUtf8"/> with
/// <c>0 B</c> steady-state GC allocation on every subsequent frame.
/// </summary>
public sealed class RaviaIconAsset
{
    /// <summary>Empty invalid icon asset.</summary>
    public static RaviaIconAsset Empty { get; } = new(null, null, null, preParsedEmpty: true);

    private const float DefaultViewBoxSize = 24f;
    private const int MaxSvgStreamBytes = 64 * 1024;

    private readonly Assembly? _assembly;
    private readonly string? _logicalName;
    private readonly string? _rawText;
    private readonly Lock _initLock = new();

    private volatile bool _initialized;
    private byte[] _pathUtf8 = Array.Empty<byte>();
    private float _viewBox = DefaultViewBoxSize;
    private float _defaultStrokeWidth;
    private bool _isValid;

    private RaviaIconAsset(Assembly? assembly, string? logicalName, string? rawText, bool preParsedEmpty = false)
    {
        _assembly = assembly;
        _logicalName = logicalName;
        _rawText = rawText;
        if (preParsedEmpty)
        {
            _initialized = true;
            _isValid = false;
        }
    }

    /// <summary>
    /// Creates a cached monochrome icon asset backed by an embedded assembly resource declared via
    /// <c>&lt;RaviaAsset&gt;</c> (zero reflection; NativeAOT-safe when paired with a static anchor type).
    /// </summary>
    public static RaviaIconAsset FromEmbedded(Assembly assembly, string logicalName)
    {
        if (assembly is null || string.IsNullOrWhiteSpace(logicalName))
        {
            return Empty;
        }

        string normalized = ImageSource.NormalizeAssetLogicalName(logicalName);
        return string.IsNullOrEmpty(normalized) ? Empty : new RaviaIconAsset(assembly, normalized, null);
    }

    /// <summary>
    /// Creates a monochrome icon asset directly from SVG markup or raw SVG path <c>d</c> commands.
    /// </summary>
    public static RaviaIconAsset FromSvgText(string? svgOrPathText) =>
        string.IsNullOrWhiteSpace(svgOrPathText)
            ? Empty
            : new RaviaIconAsset(null, null, svgOrPathText);

    /// <summary>True when the underlying SVG/path resource parsed into a non-empty monochrome path within the 8 KiB cap.</summary>
    public bool IsValid
    {
        get
        {
            EnsureInitialized();
            return _isValid;
        }
    }

    /// <summary>Cached UTF-8 SVG path commands (<c>0 B</c> GC after initial load).</summary>
    public ReadOnlySpan<byte> PathUtf8
    {
        get
        {
            EnsureInitialized();
            return _pathUtf8;
        }
    }

    /// <summary>Parsed square SVG viewBox side length (defaults to <c>24</c>).</summary>
    public float ViewBox
    {
        get
        {
            EnsureInitialized();
            return _viewBox;
        }
    }

    /// <summary>Parsed default stroke width when the SVG uses <c>fill="none"</c> stroke icons (else <c>0</c> for filled icons).</summary>
    public float DefaultStrokeWidth
    {
        get
        {
            EnsureInitialized();
            return _defaultStrokeWidth;
        }
    }

    private void EnsureInitialized()
    {
        if (_initialized)
        {
            return;
        }

        lock (_initLock)
        {
            if (_initialized)
            {
                return;
            }

            try
            {
                string? content = _rawText ?? ReadEmbeddedText(_assembly, _logicalName);
                if (!string.IsNullOrWhiteSpace(content) &&
                    TryParseSvgOrPath(content!, out byte[] utf8, out float viewBox, out float strokeWidth))
                {
                    _pathUtf8 = utf8;
                    _viewBox = viewBox;
                    _defaultStrokeWidth = strokeWidth;
                    _isValid = true;
                }
            }
            catch
            {
                _pathUtf8 = Array.Empty<byte>();
                _isValid = false;
            }
            finally
            {
                _initialized = true;
            }
        }
    }

    private static string? ReadEmbeddedText(Assembly? assembly, string? logicalName)
    {
        if (assembly is null || string.IsNullOrEmpty(logicalName))
        {
            return null;
        }

        using Stream? stream = assembly.GetManifestResourceStream(logicalName);
        if (stream is null)
        {
            return null;
        }

        if (stream.CanSeek && stream.Length > MaxSvgStreamBytes)
        {
            return null;
        }

        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 4096, leaveOpen: false);
        char[] buf = new char[Math.Min(MaxSvgStreamBytes + 1, 8192)];
        var sb = new StringBuilder(512);
        while (true)
        {
            int read = reader.Read(buf, 0, buf.Length);
            if (read <= 0)
            {
                break;
            }

            sb.Append(buf, 0, read);
            if (sb.Length > MaxSvgStreamBytes)
            {
                return null;
            }
        }

        return sb.ToString();
    }

    internal static bool TryParseSvgOrPath(
        string text,
        out byte[] pathUtf8,
        out float viewBox,
        out float defaultStrokeWidth)
    {
        pathUtf8 = Array.Empty<byte>();
        viewBox = DefaultViewBoxSize;
        defaultStrokeWidth = 0f;

        string trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return false;
        }

        if (trimmed[0] != '<')
        {
            byte[] rawBytes = Encoding.UTF8.GetBytes(trimmed);
            if (rawBytes.Length == 0 || rawBytes.Length > FrameBuilderState.MaxSvgPathBytes)
            {
                return false;
            }

            pathUtf8 = rawBytes;
            return true;
        }

        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreWhitespace = true,
            IgnoreProcessingInstructions = true,
        };

        var combinedPath = new StringBuilder(256);
        bool sawSvgRoot = false;
        bool rootFillNone = false;
        float rootStrokeWidth = 0f;
        bool sawAnyFilledShape = false;
        float firstShapeStrokeWidth = 0f;
        int ignoredSubtreeDepth = -1;

        using var stringReader = new StringReader(trimmed);
        using var reader = XmlReader.Create(stringReader, settings);

        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.EndElement)
            {
                if (ignoredSubtreeDepth >= 0 && reader.Depth <= ignoredSubtreeDepth)
                {
                    ignoredSubtreeDepth = -1;
                }

                continue;
            }

            if (reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            if (ignoredSubtreeDepth >= 0)
            {
                continue;
            }

            string local = reader.LocalName;
            if (string.Equals(local, "defs", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(local, "metadata", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(local, "title", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(local, "desc", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(local, "style", StringComparison.OrdinalIgnoreCase))
            {
                if (!reader.IsEmptyElement)
                {
                    ignoredSubtreeDepth = reader.Depth;
                }

                continue;
            }

            string? transform = reader.GetAttribute("transform");
            if (!string.IsNullOrWhiteSpace(transform))
            {
                return false;
            }

            if (string.Equals(local, "svg", StringComparison.OrdinalIgnoreCase))
            {
                sawSvgRoot = true;
                string? vbAttr = reader.GetAttribute("viewBox");
                if (!string.IsNullOrWhiteSpace(vbAttr))
                {
                    if (!TryParseSquareViewBox(vbAttr!, out viewBox))
                    {
                        return false;
                    }
                }
                else if (TryParseSvgLength(reader.GetAttribute("width"), out float w) &&
                         TryParseSvgLength(reader.GetAttribute("height"), out float h) &&
                         w > 0f && MathF.Abs(w - h) < 0.01f)
                {
                    viewBox = w;
                }

                string? rootFill = reader.GetAttribute("fill");
                rootFillNone = string.Equals(rootFill?.Trim(), "none", StringComparison.OrdinalIgnoreCase);
                if (TryParseSvgLength(reader.GetAttribute("stroke-width"), out float sw) && sw > 0f)
                {
                    rootStrokeWidth = sw;
                }

                continue;
            }

            string? shapePath = local.ToLowerInvariant() switch
            {
                "path" => reader.GetAttribute("d")?.Trim(),
                "circle" => ConvertCircleToPath(reader),
                "rect" => ConvertRectToPath(reader),
                "line" => ConvertLineToPath(reader),
                "polyline" => ConvertPolyToPath(reader, close: false),
                "polygon" => ConvertPolyToPath(reader, close: true),
                _ => null,
            };

            if (string.IsNullOrWhiteSpace(shapePath))
            {
                continue;
            }

            string? elemFill = reader.GetAttribute("fill")?.Trim();
            bool elemFillNone = elemFill is not null
                ? string.Equals(elemFill, "none", StringComparison.OrdinalIgnoreCase)
                : rootFillNone;
            if (!elemFillNone)
            {
                sawAnyFilledShape = true;
            }

            if (firstShapeStrokeWidth <= 0f &&
                TryParseSvgLength(reader.GetAttribute("stroke-width"), out float elemSw) &&
                elemSw > 0f)
            {
                firstShapeStrokeWidth = elemSw;
            }

            if (combinedPath.Length > 0)
            {
                combinedPath.Append(' ');
            }

            combinedPath.Append(shapePath);
            if (combinedPath.Length > FrameBuilderState.MaxSvgPathBytes)
            {
                return false;
            }
        }

        if (!sawSvgRoot || combinedPath.Length == 0)
        {
            return false;
        }

        byte[] encoded = Encoding.UTF8.GetBytes(combinedPath.ToString());
        if (encoded.Length == 0 || encoded.Length > FrameBuilderState.MaxSvgPathBytes)
        {
            return false;
        }

        if (!sawAnyFilledShape)
        {
            defaultStrokeWidth = firstShapeStrokeWidth > 0f
                ? firstShapeStrokeWidth
                : (rootStrokeWidth > 0f ? rootStrokeWidth : 2f);
        }

        pathUtf8 = encoded;
        return true;
    }

    private static bool TryParseSquareViewBox(string raw, out float side)
    {
        side = DefaultViewBoxSize;
        string[] parts = raw.Split([' ', '\t', '\r', '\n', ','], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 4)
        {
            return false;
        }

        if (!TryParseFloat(parts[0], out float minX) ||
            !TryParseFloat(parts[1], out float minY) ||
            !TryParseFloat(parts[2], out float width) ||
            !TryParseFloat(parts[3], out float height))
        {
            return false;
        }

        // Native icon_atlas expects a square origin-0 viewBox (0 0 V V).
        if (MathF.Abs(minX) > 0.001f || MathF.Abs(minY) > 0.001f || width <= 0f || height <= 0f)
        {
            return false;
        }

        if (MathF.Abs(width - height) > 0.01f)
        {
            return false;
        }

        side = width;
        return true;
    }

    private static string? ConvertCircleToPath(XmlReader r)
    {
        float cx = ParseAttrFloat(r, "cx", 0f);
        float cy = ParseAttrFloat(r, "cy", 0f);
        float rad = ParseAttrFloat(r, "r", 0f);
        if (rad <= 0f)
        {
            return null;
        }

        // Approximate circle with four cubic Bezier arcs (kappa = 0.55228475) since native icon_atlas supports M/L/Q/C/Z.
        float k = rad * 0.55228475f;
        float x0 = cx - rad;
        float x1 = cx + rad;
        float y0 = cy - rad;
        float y1 = cy + rad;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"M{cx} {y0} C{cx + k} {y0} {x1} {cy - k} {x1} {cy} C{x1} {cy + k} {cx + k} {y1} {cx} {y1} C{cx - k} {y1} {x0} {cy + k} {x0} {cy} C{x0} {cy - k} {cx - k} {y0} {cx} {y0} Z");
    }

    private static string? ConvertRectToPath(XmlReader r)
    {
        float x = ParseAttrFloat(r, "x", 0f);
        float y = ParseAttrFloat(r, "y", 0f);
        float w = ParseAttrFloat(r, "width", 0f);
        float h = ParseAttrFloat(r, "height", 0f);
        if (w <= 0f || h <= 0f)
        {
            return null;
        }

        float rx = ParseAttrFloat(r, "rx", 0f);
        float ry = ParseAttrFloat(r, "ry", rx);
        if (rx <= 0f && ry > 0f)
        {
            rx = ry;
        }

        rx = Math.Clamp(rx, 0f, w * 0.5f);
        ry = Math.Clamp(ry, 0f, h * 0.5f);
        if (rx <= 0.001f || ry <= 0.001f)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"M{x} {y} L{x + w} {y} L{x + w} {y + h} L{x} {y + h} Z");
        }

        float kx = rx * 0.55228475f;
        float ky = ry * 0.55228475f;
        float xR = x + w;
        float yB = y + h;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"M{x + rx} {y} L{xR - rx} {y} C{xR - rx + kx} {y} {xR} {y + ry - ky} {xR} {y + ry} L{xR} {yB - ry} C{xR} {yB - ry + ky} {xR - rx + kx} {yB} {xR - rx} {yB} L{x + rx} {yB} C{x + rx - kx} {yB} {x} {yB - ry + ky} {x} {yB - ry} L{x} {y + ry} C{x} {y + ry - ky} {x + rx - kx} {y} {x + rx} {y} Z");
    }

    private static string? ConvertLineToPath(XmlReader r)
    {
        float x1 = ParseAttrFloat(r, "x1", 0f);
        float y1 = ParseAttrFloat(r, "y1", 0f);
        float x2 = ParseAttrFloat(r, "x2", 0f);
        float y2 = ParseAttrFloat(r, "y2", 0f);
        return string.Create(CultureInfo.InvariantCulture, $"M{x1} {y1} L{x2} {y2}");
    }

    private static string? ConvertPolyToPath(XmlReader r, bool close)
    {
        string? pts = r.GetAttribute("points");
        if (string.IsNullOrWhiteSpace(pts))
        {
            return null;
        }

        string[] tokens = pts!.Split([' ', '\t', '\r', '\n', ','], StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length < 4 || (tokens.Length & 1) != 0)
        {
            return null;
        }

        var sb = new StringBuilder(tokens.Length * 6);
        for (int i = 0; i < tokens.Length; i += 2)
        {
            if (!TryParseFloat(tokens[i], out float px) || !TryParseFloat(tokens[i + 1], out float py))
            {
                return null;
            }

            if (i == 0)
            {
                sb.Append('M');
            }
            else
            {
                sb.Append(" L");
            }

            sb.Append(px.ToString(CultureInfo.InvariantCulture))
                .Append(' ')
                .Append(py.ToString(CultureInfo.InvariantCulture));
        }

        if (close)
        {
            sb.Append(" Z");
        }

        return sb.ToString();
    }

    private static float ParseAttrFloat(XmlReader r, string name, float fallback) =>
        TryParseSvgLength(r.GetAttribute(name), out float val) ? val : fallback;

    private static bool TryParseSvgLength(string? raw, out float value)
    {
        value = 0f;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        ReadOnlySpan<char> span = raw!.AsSpan().Trim();
        if (span.EndsWith("px", StringComparison.OrdinalIgnoreCase))
        {
            span = span[..^2].Trim();
        }

        return float.TryParse(span, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);
    }

    private static bool TryParseFloat(string raw, out float value) =>
        float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);
}
