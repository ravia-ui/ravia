using System.Reflection;
using System.Runtime.CompilerServices;

namespace Ravia;

/// <summary>Origin kind for an <see cref="ImageSource"/> descriptor.</summary>
public enum ImageSourceKind : byte
{
    /// <summary>Empty / unspecified image source (renders placeholder only).</summary>
    None = 0,

    /// <summary>Local filesystem path.</summary>
    File = 1,

    /// <summary>Remote <c>http://</c> or <c>https://</c> URI.</summary>
    Uri = 2,

    /// <summary>Pre-loaded in-memory or procedurally generated compressed image bytes.</summary>
    Memory = 3,

    /// <summary>Project-embedded assembly resource declared via <c>&lt;RaviaAsset&gt;</c> or <c>&lt;EmbeddedResource&gt;</c>.</summary>
    Embedded = 4,

    /// <summary>Inline UTF-16 SVG XML markup keyed by a stable cache key (<see cref="ImageSource.Location"/>).</summary>
    SvgMarkup = 5,

    /// <summary>Pre-staged native <see cref="ImageHandle"/> (zero-lookup fast path for offscreen rendering).</summary>
    NativeHandle = 6,

    /// <summary>Application-supplied custom zero-LOH loader entry (e.g., <c>Ravia.Maps</c> slippy tiles).</summary>
    Custom = 7,
}

/// <summary>
/// Non-boxing descriptor identifying a raster image from an embedded project asset, local file,
/// in-memory compressed bytes, or an HTTP(S) URI. Supports zero-allocation implicit conversion
/// from string literals.
/// </summary>
public readonly struct ImageSource : IEquatable<ImageSource>
{
    /// <summary>Empty image source.</summary>
    public static readonly ImageSource None;

    private static readonly Func<object, string, Stream?> EmbeddedStreamOpener =
        static (owner, name) => ((Assembly)owner).GetManifestResourceStream(name);

    /// <summary>Source origin kind.</summary>
    public readonly ImageSourceKind Kind;

    /// <summary>
    /// Normalized asset logical name (<see cref="ImageSourceKind.Embedded"/>), file path
    /// (<see cref="ImageSourceKind.File"/>), HTTP(S) URI (<see cref="ImageSourceKind.Uri"/>),
    /// or stable cache key (<see cref="ImageSourceKind.Memory"/>).
    /// </summary>
    public readonly string? Location;

    /// <summary>Compressed image bytes when <see cref="Kind"/> is <see cref="ImageSourceKind.Memory"/>.</summary>
    public readonly ReadOnlyMemory<byte> Bytes;

    /// <summary>Inline SVG XML markup when <see cref="Kind"/> is <see cref="ImageSourceKind.SvgMarkup"/>.</summary>
    public readonly string? SvgMarkup;

    /// <summary>Pre-staged native image handle when <see cref="Kind"/> is <see cref="ImageSourceKind.NativeHandle"/>.</summary>
    public readonly ImageHandle Handle;

    internal readonly object? ResourceOwner;
    private readonly Func<object, string, Stream?>? _streamOpener;

    private ImageSource(
        ImageSourceKind kind,
        string? location,
        ReadOnlyMemory<byte> bytes,
        object? resourceOwner,
        Func<object, string, Stream?>? streamOpener,
        string? svgMarkup = null,
        ImageHandle handle = default)
    {
        Kind = kind;
        Location = location;
        Bytes = bytes;
        ResourceOwner = resourceOwner;
        _streamOpener = streamOpener;
        SvgMarkup = svgMarkup;
        Handle = handle;
    }

    /// <summary>Owning assembly when <see cref="Kind"/> is <see cref="ImageSourceKind.Embedded"/>.</summary>
    public Assembly? ResourceAssembly => ResourceOwner as Assembly;

    /// <summary>True when this source has no usable location, owner, handle, or payload.</summary>
    public bool IsEmpty => Kind switch
    {
        ImageSourceKind.None => true,
        ImageSourceKind.NativeHandle => !Handle.IsValid,
        ImageSourceKind.SvgMarkup => string.IsNullOrEmpty(Location) || string.IsNullOrEmpty(SvgMarkup),
        ImageSourceKind.Embedded => string.IsNullOrEmpty(Location) || ResourceOwner is null || _streamOpener is null,
        _ => string.IsNullOrEmpty(Location),
    };

    /// <summary>Creates a local filesystem <see cref="ImageSource"/>.</summary>
    public static ImageSource FromFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return None;
        }

        string normalized = StripFileSchemeIfPresent(path);
        return string.IsNullOrWhiteSpace(normalized)
            ? None
            : new ImageSource(ImageSourceKind.File, normalized, ReadOnlyMemory<byte>.Empty, null, null);
    }

    /// <summary>Creates a remote HTTP(S) <see cref="ImageSource"/>.</summary>
    public static ImageSource FromUri(string uri) =>
        string.IsNullOrWhiteSpace(uri)
            ? None
            : new ImageSource(ImageSourceKind.Uri, uri, ReadOnlyMemory<byte>.Empty, null, null);

    /// <summary>
    /// Creates an in-memory <see cref="ImageSource"/> keyed by <paramref name="cacheKey"/>.
    /// </summary>
    public static ImageSource FromBytes(string cacheKey, ReadOnlyMemory<byte> compressedBytes) =>
        string.IsNullOrWhiteSpace(cacheKey) || compressedBytes.IsEmpty
            ? None
            : new ImageSource(ImageSourceKind.Memory, cacheKey, compressedBytes, null, null);

    /// <summary>
    /// Creates an inline SVG markup <see cref="ImageSource"/> keyed by <paramref name="cacheKey"/>.
    /// </summary>
    public static ImageSource FromSvgMarkup(string cacheKey, string svgMarkup) =>
        string.IsNullOrWhiteSpace(cacheKey) || string.IsNullOrWhiteSpace(svgMarkup)
            ? None
            : new ImageSource(ImageSourceKind.SvgMarkup, cacheKey, ReadOnlyMemory<byte>.Empty, null, null, svgMarkup);

    /// <summary>
    /// Creates an in-memory UTF-8 SVG byte <see cref="ImageSource"/> keyed by <paramref name="cacheKey"/>.
    /// </summary>
    public static ImageSource FromSvgBytes(string cacheKey, ReadOnlyMemory<byte> svgUtf8Bytes) =>
        FromBytes(cacheKey, svgUtf8Bytes);

    /// <summary>
    /// Wraps an already-staged native <see cref="ImageHandle"/> (zero cache-lookup fast path for
    /// <c>RaviaOffscreenRenderer</c> pre-decoded assets).
    /// </summary>
    public static ImageSource FromHandle(ImageHandle handle) =>
        !handle.IsValid
            ? None
            : new ImageSource(ImageSourceKind.NativeHandle, null, ReadOnlyMemory<byte>.Empty, null, null, null, handle);

    /// <summary>
    /// Creates an embedded assembly-resource <see cref="ImageSource"/> (zero-allocation when
    /// <paramref name="logicalName"/> is already normalized with forward slashes, e.g.
    /// <c>"assets/images/testimg.jpg"</c>).
    /// </summary>
    public static ImageSource FromEmbedded(Assembly assembly, string logicalName)
    {
        if (assembly is null || string.IsNullOrWhiteSpace(logicalName))
        {
            return None;
        }

        string normalized = NormalizeAssetLogicalName(logicalName);
        return string.IsNullOrEmpty(normalized)
            ? None
            : new ImageSource(ImageSourceKind.Embedded, normalized, ReadOnlyMemory<byte>.Empty, assembly, EmbeddedStreamOpener);
    }

    /// <summary>
    /// Implicitly converts a path, <c>file://</c> path, or <c>http(s)://</c> URL string into an
    /// <see cref="ImageSource"/> with 0 managed allocations on normalized paths.
    /// </summary>
    public static implicit operator ImageSource(string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return None;
        }

        if (source.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            source.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            return new ImageSource(ImageSourceKind.Uri, source, ReadOnlyMemory<byte>.Empty, null, null);
        }

        string path = StripFileSchemeIfPresent(source);
        return string.IsNullOrWhiteSpace(path)
            ? None
            : new ImageSource(ImageSourceKind.File, path, ReadOnlyMemory<byte>.Empty, null, null);
    }

    internal Stream? OpenEmbeddedStream() =>
        _streamOpener is not null && ResourceOwner is not null && !string.IsNullOrEmpty(Location)
            ? _streamOpener(ResourceOwner, Location)
            : null;

    internal static string NormalizeAssetLogicalName(string logicalName)
    {
        bool needsNormalize =
            logicalName.StartsWith("./", StringComparison.Ordinal) ||
            logicalName.StartsWith(".\\", StringComparison.Ordinal) ||
            (logicalName.Length > 0 && (logicalName[0] == '/' || logicalName[0] == '\\')) ||
            logicalName.IndexOf('\\') >= 0;

        if (!needsNormalize)
        {
            return logicalName;
        }

        string normalized = logicalName.Replace('\\', '/');
        while (normalized.StartsWith("./", StringComparison.Ordinal))
        {
            normalized = normalized.Substring(2);
        }

        return normalized.TrimStart('/');
    }

    internal static string StripFileSchemeIfPresent(string source)
    {
        if (!source.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            return source;
        }

        string rest = source.Substring("file://".Length);
        if (rest.Length >= 3 && rest[0] == '/' && rest[2] == ':' && char.IsAsciiLetter(rest[1]))
        {
            return rest.Substring(1);
        }

        return rest;
    }

    /// <inheritdoc />
    public bool Equals(ImageSource other) =>
        Kind == other.Kind &&
        Handle == other.Handle &&
        ReferenceEquals(ResourceOwner, other.ResourceOwner) &&
        string.Equals(Location, other.Location, StringComparison.Ordinal) &&
        Bytes.Length == other.Bytes.Length &&
        string.Equals(SvgMarkup, other.SvgMarkup, StringComparison.Ordinal);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ImageSource other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() =>
        HashCode.Combine(
            (byte)Kind,
            Handle,
            RuntimeHelpers.GetHashCode(ResourceOwner),
            Location is null ? 0 : StringComparer.Ordinal.GetHashCode(Location),
            Bytes.Length,
            SvgMarkup is null ? 0 : StringComparer.Ordinal.GetHashCode(SvgMarkup));

    /// <summary>Equality operator.</summary>
    public static bool operator ==(ImageSource left, ImageSource right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(ImageSource left, ImageSource right) => !left.Equals(right);
}
