using System.Runtime.InteropServices;
using System.Text.Json;
using Ravia.MapLibre.Native;
using Ravia.Maps;

namespace Ravia.MapLibre;

/// <summary>
/// Logical-point camera edge insets (<c>Top</c>, <c>Right</c>, <c>Bottom</c>, <c>Left</c>,
/// matching <see cref="SafeAreaInsets"/> clockwise order) that shift the optical center of
/// <see cref="MapLibreView"/> away from persistent overlays such as bottom sheets or sidebars
/// (0 B steady-state GC, zero boxing).
/// </summary>
public readonly record struct MapEdgeInsets(
    double Top = 0.0,
    double Right = 0.0,
    double Bottom = 0.0,
    double Left = 0.0)
{
    /// <summary>Zero edge insets on all four sides.</summary>
    public static MapEdgeInsets Zero => default;

    /// <summary>True when all four inset values are finite and non-negative.</summary>
    public bool IsValid =>
        double.IsFinite(Top) && Top >= 0.0 &&
        double.IsFinite(Right) && Right >= 0.0 &&
        double.IsFinite(Bottom) && Bottom >= 0.0 &&
        double.IsFinite(Left) && Left >= 0.0;

    /// <summary>True when all four inset values are zero.</summary>
    public bool IsZero => Top == 0.0 && Right == 0.0 && Bottom == 0.0 && Left == 0.0;

    /// <summary>Creates uniform edge insets of <paramref name="all"/> logical points on every side.</summary>
    public static MapEdgeInsets Uniform(double all) => new(all, all, all, all);

    /// <summary>Creates symmetric vertical and horizontal edge insets in logical points.</summary>
    public static MapEdgeInsets Symmetric(double vertical = 0.0, double horizontal = 0.0) =>
        new(vertical, horizontal, vertical, horizontal);

    /// <summary>True when two edge-inset values differ by more than <paramref name="epsilon"/> logical points.</summary>
    public bool DiffersFrom(in MapEdgeInsets other, double epsilon = 1e-3) =>
        Math.Abs(Top - other.Top) > epsilon ||
        Math.Abs(Right - other.Right) > epsilon ||
        Math.Abs(Bottom - other.Bottom) > epsilon ||
        Math.Abs(Left - other.Left) > epsilon;

    internal void ValidateOrThrow(string paramName)
    {
        if (!IsValid)
        {
            throw new ArgumentOutOfRangeException(paramName, "Camera edge insets must be finite and non-negative.");
        }
    }

    internal MlnEdgeInsets ToMlnEdgeInsets() =>
        new()
        {
            Top = Top,
            Left = Left,
            Bottom = Bottom,
            Right = Right,
        };

    internal static MapEdgeInsets FromMlnEdgeInsets(in MlnEdgeInsets native) =>
        new(
            Top: double.IsFinite(native.Top) && native.Top > 0.0 ? native.Top : 0.0,
            Right: double.IsFinite(native.Right) && native.Right > 0.0 ? native.Right : 0.0,
            Bottom: double.IsFinite(native.Bottom) && native.Bottom > 0.0 ? native.Bottom : 0.0,
            Left: double.IsFinite(native.Left) && native.Left > 0.0 ? native.Left : 0.0);
}

/// <summary>
/// Creation-time configuration options for a MapLibre GeoJSON source, including point clustering
/// (<see cref="Cluster"/>, <see cref="ClusterRadius"/>, <see cref="ClusterMaxZoom"/>,
/// <see cref="ClusterMinPoints"/>, <see cref="ClusterPropertiesJson"/>). Per MapLibre Native rules,
/// source options stay fixed for the lifetime of the source in the style.
/// </summary>
public readonly struct MapGeoJsonSourceOptions : IEquatable<MapGeoJsonSourceOptions>
{
    /// <summary>Minimum zoom level at which to create vector tiles (whole number).</summary>
    public double? MinZoom { get; init; }

    /// <summary>Maximum zoom level at which to create vector tiles (whole number, default 18).</summary>
    public double? MaxZoom { get; init; }

    /// <summary>Douglas-Peucker simplification tolerance (default 0.375).</summary>
    public double? Tolerance { get; init; }

    /// <summary>Tile buffer size on each side in tile units (default 128).</summary>
    public uint? Buffer { get; init; }

    /// <summary>Enables <c>line-progress</c> distance metrics for gradient line styling.</summary>
    public bool? LineMetrics { get; init; }

    /// <summary>When <c>true</c>, clusters point features by <see cref="ClusterRadius"/> up to <see cref="ClusterMaxZoom"/>.</summary>
    public bool? Cluster { get; init; }

    /// <summary>Radius of each cluster in tile pixels when clustering points (default 50).</summary>
    public uint? ClusterRadius { get; init; }

    /// <summary>Maximum zoom level on which to cluster points (whole number in <c>[0, 30]</c>, default <c>MaxZoom - 1</c>).</summary>
    public double? ClusterMaxZoom { get; init; }

    /// <summary>Minimum number of points required to form a cluster (at least 2, default 2).</summary>
    public ulong? ClusterMinPoints { get; init; }

    /// <summary>Optional JSON object defining MapLibre <c>clusterProperties</c> aggregation expressions.</summary>
    public string? ClusterPropertiesJson { get; init; }

    /// <summary>True when no GeoJSON source options are set.</summary>
    public bool IsEmpty =>
        !MinZoom.HasValue &&
        !MaxZoom.HasValue &&
        !Tolerance.HasValue &&
        !Buffer.HasValue &&
        !LineMetrics.HasValue &&
        !Cluster.HasValue &&
        !ClusterRadius.HasValue &&
        !ClusterMaxZoom.HasValue &&
        !ClusterMinPoints.HasValue &&
        string.IsNullOrWhiteSpace(ClusterPropertiesJson);

    internal void ValidateOrThrow(string paramName)
    {
        if (MinZoom is double minZ && (!double.IsFinite(minZ) || minZ < 0.0 || minZ > 30.0 || Math.Truncate(minZ) != minZ))
        {
            throw new ArgumentOutOfRangeException(paramName, "MinZoom must be a whole number within [0, 30].");
        }

        if (MaxZoom is double maxZ && (!double.IsFinite(maxZ) || maxZ < 0.0 || maxZ > 30.0 || Math.Truncate(maxZ) != maxZ))
        {
            throw new ArgumentOutOfRangeException(paramName, "MaxZoom must be a whole number within [0, 30].");
        }

        if (MinZoom.HasValue && MaxZoom.HasValue && MinZoom.Value > MaxZoom.Value)
        {
            throw new ArgumentOutOfRangeException(paramName, $"MinZoom ({MinZoom.Value}) cannot exceed MaxZoom ({MaxZoom.Value}).");
        }

        if (Tolerance is double tol && (!double.IsFinite(tol) || tol < 0.0))
        {
            throw new ArgumentOutOfRangeException(paramName, "Tolerance must be finite and non-negative.");
        }

        if (ClusterMaxZoom is double cMax && (!double.IsFinite(cMax) || cMax < 0.0 || cMax > 30.0 || Math.Truncate(cMax) != cMax))
        {
            throw new ArgumentOutOfRangeException(paramName, "ClusterMaxZoom must be a whole number within [0, 30].");
        }

        if (ClusterMinPoints is ulong minPts && minPts < 2UL)
        {
            throw new ArgumentOutOfRangeException(paramName, "ClusterMinPoints must be at least 2.");
        }

        if (!string.IsNullOrWhiteSpace(ClusterPropertiesJson))
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(ClusterPropertiesJson);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    throw new ArgumentException("ClusterPropertiesJson must be a JSON object.", paramName);
                }
            }
            catch (JsonException ex)
            {
                throw new ArgumentException($"ClusterPropertiesJson is not valid JSON: {ex.Message}", paramName, ex);
            }
        }
    }

    /// <inheritdoc />
    public bool Equals(MapGeoJsonSourceOptions other) =>
        NullableDoubleBitsEqual(MinZoom, other.MinZoom) &&
        NullableDoubleBitsEqual(MaxZoom, other.MaxZoom) &&
        NullableDoubleBitsEqual(Tolerance, other.Tolerance) &&
        Buffer == other.Buffer &&
        LineMetrics == other.LineMetrics &&
        Cluster == other.Cluster &&
        ClusterRadius == other.ClusterRadius &&
        NullableDoubleBitsEqual(ClusterMaxZoom, other.ClusterMaxZoom) &&
        ClusterMinPoints == other.ClusterMinPoints &&
        string.Equals(
            string.IsNullOrWhiteSpace(ClusterPropertiesJson) ? null : ClusterPropertiesJson,
            string.IsNullOrWhiteSpace(other.ClusterPropertiesJson) ? null : other.ClusterPropertiesJson,
            StringComparison.Ordinal);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is MapGeoJsonSourceOptions other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hc = new HashCode();
        hc.Add(NormalizeDoubleBits(MinZoom));
        hc.Add(NormalizeDoubleBits(MaxZoom));
        hc.Add(NormalizeDoubleBits(Tolerance));
        hc.Add(Buffer);
        hc.Add(LineMetrics);
        hc.Add(Cluster);
        hc.Add(ClusterRadius);
        hc.Add(NormalizeDoubleBits(ClusterMaxZoom));
        hc.Add(ClusterMinPoints);
        string? props = string.IsNullOrWhiteSpace(ClusterPropertiesJson) ? null : ClusterPropertiesJson;
        if (props is not null)
        {
            hc.Add(StringComparer.Ordinal.GetHashCode(props));
        }

        return hc.ToHashCode();
    }

    /// <summary>Equality operator.</summary>
    public static bool operator ==(MapGeoJsonSourceOptions left, MapGeoJsonSourceOptions right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(MapGeoJsonSourceOptions left, MapGeoJsonSourceOptions right) => !left.Equals(right);

    private static bool NullableDoubleBitsEqual(double? a, double? b) =>
        a.HasValue == b.HasValue && (!a.HasValue || NormalizeDoubleBits(a) == NormalizeDoubleBits(b));

    private static long NormalizeDoubleBits(double? v) =>
        v is double d ? BitConverter.DoubleToInt64Bits(d == 0.0 ? 0.0 : d) : 0L;
}

/// <summary>
/// Source or cluster feature returned by <see cref="MapLibreController.QuerySourceFeaturesAsync"/>,
/// <see cref="MapLibreController.GetClusterChildrenAsync"/>, and
/// <see cref="MapLibreController.GetClusterLeavesAsync"/>.
/// </summary>
public readonly record struct MapSourceFeature(
    string SourceId,
    string? SourceLayer,
    string FeatureGeoJson,
    string PropertiesJson);

/// <summary>
/// Raw 8-bit RGBA image payload passed to <see cref="MapLibreController.AddImageAsync"/> and
/// geo-referenced image overlay methods. When <see cref="IsPremultiplied"/> is <c>false</c>
/// (default), straight RGBA8 pixels are automatically premultiplied into a temporary unmanaged
/// buffer with zero LOH allocations.
/// </summary>
public readonly record struct MapImageData(
    uint Width,
    uint Height,
    ReadOnlyMemory<byte> Pixels,
    uint Stride = 0,
    bool IsPremultiplied = false)
{
    /// <summary>Maximum allowed image width or height in pixels.</summary>
    public const uint MaxDimension = 16384u;

    /// <summary>Effective row stride in bytes (<c>Width * 4</c> when <see cref="Stride"/> is <c>0</c>).</summary>
    public uint EffectiveStride => Stride == 0 ? Width * 4u : Stride;

    internal void ValidateOrThrow(string paramName)
    {
        if (Width == 0 || Height == 0 || Width > MaxDimension || Height > MaxDimension)
        {
            throw new ArgumentOutOfRangeException(
                paramName,
                $"Image dimensions ({Width}x{Height}) must be within 1..{MaxDimension}.");
        }

        ulong minRowBytes = (ulong)Width * 4UL;
        ulong effectiveStride = Stride == 0 ? minRowBytes : Stride;
        if (effectiveStride < minRowBytes || effectiveStride > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(
                paramName,
                $"Image stride ({effectiveStride}) must be at least Width * 4 ({minRowBytes}).");
        }

        ulong requiredBytes = effectiveStride * Height;
        if ((ulong)Pixels.Length < requiredBytes)
        {
            throw new ArgumentException(
                $"Image pixel buffer length ({Pixels.Length}) is smaller than required {requiredBytes} bytes ({Height} rows x {effectiveStride} stride).",
                paramName);
        }
    }
}

/// <summary>Range of image pixel coordinates (<c>[From, To]</c>) that stretches to fit symbol text.</summary>
public readonly record struct MapImageStretch(float From, float To);

/// <summary>Inner content rectangle in image pixels that symbol text fits inside.</summary>
public readonly record struct MapImageContent(float Left, float Top, float Right, float Bottom);

/// <summary>How a stretchable style image scales along one axis to fit symbol text.</summary>
public enum MapStyleImageTextFit : byte
{
    /// <summary>Stretches or shrinks freely to fit text.</summary>
    StretchOrShrink = 0,

    /// <summary>Stretches to fit larger text without shrinking below the source image size.</summary>
    StretchOnly = 1,

    /// <summary>Scales proportionally with the opposite axis.</summary>
    Proportional = 2,
}

/// <summary>Sprite metadata options for <see cref="MapLibreController.AddImageAsync"/>.</summary>
public readonly record struct MapStyleImageOptions
{
    /// <summary>Device pixel ratio of the sprite (defaults to <c>1.0</c>).</summary>
    public float PixelRatio { get; init; } = 1f;

    /// <summary>When <c>true</c>, treats the image as a single-channel signed distance field (SDF) tintable via <c>icon-color</c>.</summary>
    public bool Sdf { get; init; }

    /// <summary>Optional strictly increasing, non-overlapping horizontal stretchable pixel ranges.</summary>
    public MapImageStretch[]? StretchX { get; init; }

    /// <summary>Optional strictly increasing, non-overlapping vertical stretchable pixel ranges.</summary>
    public MapImageStretch[]? StretchY { get; init; }

    /// <summary>Optional inner pixel rectangle where <c>icon-text-fit</c> places symbol text.</summary>
    public MapImageContent? Content { get; init; }

    /// <summary>Optional horizontal fit mode when <see cref="Content"/> is used.</summary>
    public MapStyleImageTextFit? TextFitWidth { get; init; }

    /// <summary>Optional vertical fit mode when <see cref="Content"/> is used.</summary>
    public MapStyleImageTextFit? TextFitHeight { get; init; }

    /// <summary>When <c>true</c>, retains the sprite in the style even when no layer currently references it.</summary>
    public bool KeepUnused { get; init; }

    /// <summary>Creates default sprite options (<see cref="PixelRatio"/> = <c>1.0</c>).</summary>
    public MapStyleImageOptions()
    {
    }

    internal void ValidateOrThrow(string paramName)
    {
        if (!float.IsFinite(PixelRatio) || PixelRatio <= 0f)
        {
            throw new ArgumentOutOfRangeException(paramName, "PixelRatio must be finite and greater than 0.");
        }

        ValidateStretches(StretchX, nameof(StretchX), paramName);
        ValidateStretches(StretchY, nameof(StretchY), paramName);

        if (Content is MapImageContent c)
        {
            if (!float.IsFinite(c.Left) || !float.IsFinite(c.Top) || !float.IsFinite(c.Right) || !float.IsFinite(c.Bottom) ||
                c.Left < 0f || c.Top < 0f || c.Left > c.Right || c.Top > c.Bottom)
            {
                throw new ArgumentOutOfRangeException(paramName, "Content rectangle must be finite, non-negative, and ordered (Left <= Right, Top <= Bottom).");
            }
        }
    }

    private static void ValidateStretches(MapImageStretch[]? stretches, string axisName, string paramName)
    {
        if (stretches is null || stretches.Length == 0)
        {
            return;
        }

        float prevEnd = -1f;
        for (int i = 0; i < stretches.Length; i++)
        {
            MapImageStretch s = stretches[i];
            if (!float.IsFinite(s.From) || !float.IsFinite(s.To) || s.From < 0f || s.From >= s.To)
            {
                throw new ArgumentOutOfRangeException(paramName, $"{axisName}[{i}] must have finite 0 <= From < To.");
            }

            if (i > 0 && s.From < prevEnd)
            {
                throw new ArgumentOutOfRangeException(paramName, $"{axisName} ranges must be increasing and non-overlapping.");
            }

            prevEnd = s.To;
        }
    }
}

/// <summary>
/// Four geographic corners of a geo-referenced image overlay source, ordered clockwise starting
/// from the top-left corner (<see cref="TopLeft"/> → <see cref="TopRight"/> → <see cref="BottomRight"/> → <see cref="BottomLeft"/>).
/// </summary>
public readonly record struct MapImageQuad(
    GeoPoint TopLeft,
    GeoPoint TopRight,
    GeoPoint BottomRight,
    GeoPoint BottomLeft)
{
    /// <summary>True when all four corner coordinates are finite.</summary>
    public bool IsValid =>
        TopLeft.IsFinite && TopRight.IsFinite && BottomRight.IsFinite && BottomLeft.IsFinite;

    internal void ValidateOrThrow(string paramName)
    {
        if (!IsValid)
        {
            throw new ArgumentOutOfRangeException(paramName, "All four MapImageQuad corner coordinates must be finite.");
        }
    }
}

/// <summary>Event payload raised on the UI thread when a map style source loads or changes.</summary>
public readonly record struct MapSourceDataEvent(string SourceId);

/// <summary>Kind of network resource requested by MapLibre Native.</summary>
public enum MapResourceKind : byte
{
    /// <summary>Unknown or unspecified resource kind.</summary>
    Unknown = 0,

    /// <summary>Style JSON document.</summary>
    Style = 1,

    /// <summary>Source TileJSON or GeoJSON document.</summary>
    Source = 2,

    /// <summary>Vector, raster, or DEM tile.</summary>
    Tile = 3,

    /// <summary>SDF glyph PBF range.</summary>
    Glyphs = 4,

    /// <summary>Sprite atlas PNG image.</summary>
    SpriteImage = 5,

    /// <summary>Sprite atlas JSON metadata.</summary>
    SpriteJson = 6,

    /// <summary>Geo-referenced image source asset.</summary>
    Image = 7,

    /// <summary>Plugin layer resource asset.</summary>
    Plugin = 8,
}

/// <summary>Bitmask of <see cref="MapResourceKind"/> values matched by a declarative HTTP or URL transform rule.</summary>
[Flags]
public enum MapResourceKindFlags : uint
{
    /// <summary>Matches every resource kind (equivalent to MapLibre's <c>0</c> wildcard).</summary>
    All = 0,

    /// <summary>Matches <see cref="MapResourceKind.Unknown"/>.</summary>
    Unknown = 1u << 0,

    /// <summary>Matches <see cref="MapResourceKind.Style"/>.</summary>
    Style = 1u << 1,

    /// <summary>Matches <see cref="MapResourceKind.Source"/>.</summary>
    Source = 1u << 2,

    /// <summary>Matches <see cref="MapResourceKind.Tile"/>.</summary>
    Tile = 1u << 3,

    /// <summary>Matches <see cref="MapResourceKind.Glyphs"/>.</summary>
    Glyphs = 1u << 4,

    /// <summary>Matches <see cref="MapResourceKind.SpriteImage"/>.</summary>
    SpriteImage = 1u << 5,

    /// <summary>Matches <see cref="MapResourceKind.SpriteJson"/>.</summary>
    SpriteJson = 1u << 6,

    /// <summary>Matches <see cref="MapResourceKind.Image"/>.</summary>
    Image = 1u << 7,

    /// <summary>Matches <see cref="MapResourceKind.Plugin"/>.</summary>
    Plugin = 1u << 8,
}

/// <summary>How a declarative transform rule matches a request URL.</summary>
public enum MapUrlMatchMode : byte
{
    /// <summary>Matches only the exact full URL string (query string included).</summary>
    Exact = 0,

    /// <summary>Matches as a MapLibre glob (<c>*</c> non-slash, <c>**</c> any chars, <c>?</c> single non-slash, <c>\</c> escape).</summary>
    Glob = 1,
}

/// <summary>Name/value pair for a custom HTTP header added to MapLibre network requests.</summary>
public readonly record struct MapHttpHeader(string Name, string Value);

/// <summary>Declarative HTTP header injection rule evaluated natively without managed thread hops (first matching rule wins).</summary>
public readonly record struct MapHttpHeaderRule(
    string UrlPattern,
    IReadOnlyList<MapHttpHeader> Headers,
    MapUrlMatchMode MatchMode = MapUrlMatchMode.Glob,
    MapResourceKindFlags Kinds = MapResourceKindFlags.All);

/// <summary>Unencoded query parameter name/value pair appended by a <see cref="MapUrlQueryRule"/>.</summary>
public readonly record struct MapUrlQueryParameter(string Name, string Value);

/// <summary>Declarative URL query-parameter injection rule evaluated natively (first matching rule wins).</summary>
public readonly record struct MapUrlQueryRule(
    string UrlPattern,
    IReadOnlyList<MapUrlQueryParameter> Parameters,
    MapUrlMatchMode MatchMode = MapUrlMatchMode.Glob,
    MapResourceKindFlags Kinds = MapResourceKindFlags.All);

/// <summary>
/// Dynamic callback supplying custom HTTP headers for outgoing MapLibre HTTP requests.
/// Runs synchronously on a MapLibre background HTTP thread and blocks the request until it returns:
/// implementations must be thread-safe, fast, non-blocking, and must not mutate UI state directly.
/// </summary>
public delegate IReadOnlyList<MapHttpHeader>? MapHttpHeaderTransformCallback(MapResourceKind kind, string url);

/// <summary>
/// Dynamic callback rewriting outgoing MapLibre request URLs before headers are attached.
/// Return a non-empty rewritten URL, or <c>null</c> / empty to keep <paramref name="url"/> unchanged.
/// May run on a MapLibre background worker thread: implementations must be thread-safe, fast,
/// non-blocking, and must not mutate UI state directly.
/// </summary>
public delegate string? MapUrlTransformCallback(MapResourceKind kind, string url);

internal static class MapLibreTier2Validation
{
    private static readonly string[] s_forbiddenHeaders =
    [
        "Accept-Encoding",
        "Connection",
        "Content-Length",
        "Host",
        "If-Modified-Since",
        "If-None-Match",
        "Keep-Alive",
        "Proxy-Authorization",
        "Proxy-Connection",
        "Range",
        "TE",
        "Trailer",
        "Transfer-Encoding",
        "Upgrade",
    ];

    internal static bool IsForbiddenHttpHeader(string name)
    {
        for (int i = 0; i < s_forbiddenHeaders.Length; i++)
        {
            if (string.Equals(name, s_forbiddenHeaders[i], StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool IsValidHttpHeaderToken(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            bool ok =
                (c >= 'A' && c <= 'Z') ||
                (c >= 'a' && c <= 'z') ||
                (c >= '0' && c <= '9') ||
                c is '!' or '#' or '$' or '%' or '&' or '\'' or '*' or '+' or '-' or '.' or '^' or '_' or '`' or '|' or '~';
            if (!ok)
            {
                return false;
            }
        }

        return true;
    }

    internal static bool IsValidHttpHeaderValue(string? value)
    {
        if (value is null)
        {
            return false;
        }

        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c == '\r' || c == '\n' || c == '\0')
            {
                return false;
            }
        }

        return true;
    }

    internal static void ValidateHttpHeader(in MapHttpHeader header, string paramName)
    {
        if (!IsValidHttpHeaderToken(header.Name))
        {
            throw new ArgumentException($"Invalid HTTP header name '{header.Name}'.", paramName);
        }

        if (IsForbiddenHttpHeader(header.Name))
        {
            throw new ArgumentException(
                $"HTTP header '{header.Name}' is managed by MapLibre/platform and cannot be overridden.",
                paramName);
        }

        if (!IsValidHttpHeaderValue(header.Value))
        {
            throw new ArgumentException(
                $"HTTP header '{header.Name}' value must be non-null and cannot contain CR, LF, or NUL characters.",
                paramName);
        }
    }

    internal static void ValidateHttpHeaderRules(IReadOnlyList<MapHttpHeaderRule> rules, string paramName)
    {
        ArgumentNullException.ThrowIfNull(rules, paramName);
        for (int i = 0; i < rules.Count; i++)
        {
            MapHttpHeaderRule rule = rules[i];
            if (string.IsNullOrEmpty(rule.UrlPattern))
            {
                throw new ArgumentException($"HTTP header rule at index {i} must specify a non-empty UrlPattern.", paramName);
            }

            if (rule.Headers is null)
            {
                throw new ArgumentException($"HTTP header rule at index {i} must specify a non-null Headers list.", paramName);
            }

            for (int h = 0; h < rule.Headers.Count; h++)
            {
                ValidateHttpHeader(rule.Headers[h], paramName);
            }
        }
    }

    internal static void ValidateUrlQueryRules(IReadOnlyList<MapUrlQueryRule> rules, string paramName)
    {
        ArgumentNullException.ThrowIfNull(rules, paramName);
        for (int i = 0; i < rules.Count; i++)
        {
            MapUrlQueryRule rule = rules[i];
            if (string.IsNullOrEmpty(rule.UrlPattern))
            {
                throw new ArgumentException($"URL query rule at index {i} must specify a non-empty UrlPattern.", paramName);
            }

            if (rule.Parameters is null)
            {
                throw new ArgumentException($"URL query rule at index {i} must specify a non-null Parameters list.", paramName);
            }

            for (int p = 0; p < rule.Parameters.Count; p++)
            {
                MapUrlQueryParameter qp = rule.Parameters[p];
                if (string.IsNullOrEmpty(qp.Name))
                {
                    throw new ArgumentException($"URL query parameter name at rule {i}, index {p} must be non-empty.", paramName);
                }

                if (qp.Value is null)
                {
                    throw new ArgumentException($"URL query parameter value at rule {i}, index {p} must be non-null.", paramName);
                }
            }
        }
    }

    internal static void ValidateOptions(MapLibreOptions options)
    {
        if (options.HttpHeaderRules is { Count: > 0 } && options.HttpHeaderTransform is not null)
        {
            throw new ArgumentException(
                "MapLibreOptions cannot set both HttpHeaderRules and HttpHeaderTransform simultaneously.",
                nameof(options));
        }

        if (options.UrlQueryRules is { Count: > 0 } && options.UrlTransform is not null)
        {
            throw new ArgumentException(
                "MapLibreOptions cannot set both UrlQueryRules and UrlTransform simultaneously.",
                nameof(options));
        }

        if (options.HttpHeaderRules is { Count: > 0 })
        {
            ValidateHttpHeaderRules(options.HttpHeaderRules, nameof(options));
        }

        if (options.UrlQueryRules is { Count: > 0 })
        {
            ValidateUrlQueryRules(options.UrlQueryRules, nameof(options));
        }
    }
}

/// <summary>
/// Unmanaged <see cref="NativeMemory"/>-backed tightly packed premultiplied RGBA8 pixel buffer
/// eliminating managed LOH allocations during straight→premultiplied conversion and pre-style
/// command queueing.
/// </summary>
internal sealed unsafe class OwnedRgbaBuffer : IDisposable
{
    private nint _ptr;

    public uint Width { get; }
    public uint Height { get; }
    public uint Stride { get; }
    public nuint ByteLength { get; }

    public byte* Pointer => (byte*)Volatile.Read(ref _ptr);

    private OwnedRgbaBuffer(byte* ptr, uint width, uint height, uint stride, nuint byteLength)
    {
        _ptr = (nint)ptr;
        Width = width;
        Height = height;
        Stride = stride;
        ByteLength = byteLength;
    }

    ~OwnedRgbaBuffer() => Free();

    public static OwnedRgbaBuffer CreatePremultipliedCopy(in MapImageData image, string paramName)
    {
        image.ValidateOrThrow(paramName);
        uint w = image.Width;
        uint h = image.Height;
        uint srcStride = image.EffectiveStride;
        uint dstStride = checked(w * 4u);
        nuint totalBytes = checked((nuint)dstStride * h);

        byte* dst = (byte*)NativeMemory.Alloc(totalBytes);
        try
        {
            ReadOnlySpan<byte> src = image.Pixels.Span;
            if (image.IsPremultiplied)
            {
                for (uint y = 0; y < h; y++)
                {
                    ReadOnlySpan<byte> srcRow = src.Slice((int)(y * srcStride), (int)dstStride);
                    var dstRow = new Span<byte>(dst + ((nuint)y * dstStride), (int)dstStride);
                    srcRow.CopyTo(dstRow);
                }
            }
            else
            {
                for (uint y = 0; y < h; y++)
                {
                    ReadOnlySpan<byte> srcRow = src.Slice((int)(y * srcStride), (int)dstStride);
                    byte* dstRow = dst + ((nuint)y * dstStride);
                    for (int x = 0; x < (int)dstStride; x += 4)
                    {
                        byte a = srcRow[x + 3];
                        if (a == 255)
                        {
                            dstRow[x] = srcRow[x];
                            dstRow[x + 1] = srcRow[x + 1];
                            dstRow[x + 2] = srcRow[x + 2];
                            dstRow[x + 3] = 255;
                        }
                        else if (a == 0)
                        {
                            dstRow[x] = 0;
                            dstRow[x + 1] = 0;
                            dstRow[x + 2] = 0;
                            dstRow[x + 3] = 0;
                        }
                        else
                        {
                            dstRow[x] = (byte)(((srcRow[x] * a) + 127) / 255);
                            dstRow[x + 1] = (byte)(((srcRow[x + 1] * a) + 127) / 255);
                            dstRow[x + 2] = (byte)(((srcRow[x + 2] * a) + 127) / 255);
                            dstRow[x + 3] = a;
                        }
                    }
                }
            }

            return new OwnedRgbaBuffer(dst, w, h, dstStride, totalBytes);
        }
        catch
        {
            NativeMemory.Free(dst);
            throw;
        }
    }

    public byte[] CopyToManagedArrayForMock()
    {
        byte* ptr = Pointer;
        if (ptr is null || ByteLength == 0)
        {
            return Array.Empty<byte>();
        }

        int len = checked((int)ByteLength);
        byte[] arr = new byte[len];
        new ReadOnlySpan<byte>(ptr, len).CopyTo(arr);
        return arr;
    }

    public void Dispose()
    {
        Free();
        GC.SuppressFinalize(this);
    }

    private void Free()
    {
        nint ptr = Interlocked.Exchange(ref _ptr, 0);
        if (ptr != 0)
        {
            NativeMemory.Free((void*)ptr);
        }
    }
}
