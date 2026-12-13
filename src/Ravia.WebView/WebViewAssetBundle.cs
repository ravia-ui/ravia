using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text;

namespace Ravia.WebView;

/// <summary>HTTP status code produced when resolving a local <c>ravia-asset://</c> bundle request.</summary>
public enum WebViewAssetLookupStatus
{
    /// <summary>Resource resolved and opened.</summary>
    Ok = 200,

    /// <summary>Request blocked by security policy (unregistered package, path traversal, or cross-site fetch).</summary>
    Forbidden = 403,

    /// <summary>Resource path not present in the registered bundle.</summary>
    NotFound = 404,

    /// <summary>HTTP method other than <c>GET</c> or <c>HEAD</c>.</summary>
    MethodNotAllowed = 405,
}

/// <summary>Opened stream and HTTP metadata for one resource served from an <see cref="IWebViewAssetBundle"/>.</summary>
public sealed class WebViewAssetResource : IDisposable
{
    /// <summary>Creates a resource wrapper owning <paramref name="content"/>.</summary>
    public WebViewAssetResource(Stream content, string contentType, long contentLength, string relativePath)
    {
        ArgumentNullException.ThrowIfNull(content);
        Content = content;
        ContentType = string.IsNullOrWhiteSpace(contentType) ? WebViewMimeTypes.DefaultContentType : contentType;
        ContentLength = contentLength;
        RelativePath = relativePath ?? string.Empty;
    }

    /// <summary>Readable byte stream (disposed with this instance).</summary>
    public Stream Content { get; }

    /// <summary>MIME <c>Content-Type</c> header (including <c>charset=utf-8</c> for text assets).</summary>
    public string ContentType { get; }

    /// <summary>Exact byte length when known, or <c>-1</c>.</summary>
    public long ContentLength { get; }

    /// <summary>Normalized bundle-relative path (forward-slash separated, no leading slash).</summary>
    public string RelativePath { get; }

    /// <inheritdoc />
    public void Dispose() => Content.Dispose();
}

/// <summary>
/// Zero-reflection static web asset bundle served under <c>ravia-asset://{PackageId}/...</c> (Apple) and
/// <c>https://{PackageId}.appassets.ravia.local/...</c> (Android).
/// </summary>
public interface IWebViewAssetBundle
{
    /// <summary>Validated lowercase single-label package identifier (e.g. <c>"weblab"</c>).</summary>
    string PackageId { get; }

    /// <summary>Opens the asset at <paramref name="relativePath"/> when present in this bundle.</summary>
    bool TryOpen(string relativePath, [NotNullWhen(true)] out WebViewAssetResource? resource);
}

/// <summary>Path sanitization and bundle request resolution shared across Apple, Android, and InMemory adapters.</summary>
public static class WebViewAssetPath
{
    /// <summary>
    /// Normalizes <paramref name="rawPath"/> (from a URL path) to a safe bundle-relative path (stripping query/fragment
    /// and resolving <c>"/"</c> or trailing <c>"/"</c> to <c>"index.html"</c>). Rejects traversal (<c>..</c>, <c>.</c>),
    /// encoded traversal (<c>%2e</c>, <c>%2f</c>, <c>%5c</c>, <c>%00</c>), backslashes, NUL bytes, and control chars.
    /// </summary>
    public static bool TryNormalizeRelativePath(string? rawPath, out string normalized, out bool isSecurityViolation)
    {
        normalized = string.Empty;
        isSecurityViolation = false;

        if (rawPath is null)
        {
            normalized = "index.html";
            return true;
        }

        // Strip query / fragment first if a caller forwarded a raw path+query string.
        ReadOnlySpan<char> raw = rawPath.AsSpan();
        int qIdx = raw.IndexOfAny('?', '#');
        if (qIdx >= 0)
        {
            raw = raw[..qIdx];
        }

        if (ContainsRawSecurityHazard(raw))
        {
            isSecurityViolation = true;
            return false;
        }

        string candidate;
        if (raw.IndexOf('%') >= 0)
        {
            try
            {
                candidate = Uri.UnescapeDataString(raw.ToString());
            }
            catch (UriFormatException)
            {
                isSecurityViolation = true;
                return false;
            }
        }
        else
        {
            candidate = raw.ToString();
        }

        if (ContainsDecodedSecurityHazard(candidate))
        {
            isSecurityViolation = true;
            return false;
        }

        bool endsWithSlash = candidate.Length == 0 || candidate[^1] == '/';
        ReadOnlySpan<char> trimmed = candidate.AsSpan().TrimStart('/');
        if (trimmed.IsEmpty)
        {
            normalized = "index.html";
            return true;
        }

        if (endsWithSlash)
        {
            trimmed = trimmed.TrimEnd('/');
            if (trimmed.IsEmpty)
            {
                normalized = "index.html";
                return true;
            }
        }

        // Validate every path segment strictly.
        var sb = new StringBuilder(trimmed.Length + (endsWithSlash ? 11 : 0));
        int start = 0;
        while (start <= trimmed.Length)
        {
            int slash = trimmed[start..].IndexOf('/');
            ReadOnlySpan<char> seg = slash < 0 ? trimmed[start..] : trimmed.Slice(start, slash);
            if (seg.IsEmpty)
            {
                // Empty interior segment (e.g. "a//b") is rejected as not found / malformed.
                return false;
            }

            if (seg.SequenceEqual(".") || seg.SequenceEqual(".."))
            {
                isSecurityViolation = true;
                return false;
            }

            if (sb.Length > 0)
            {
                sb.Append('/');
            }

            sb.Append(seg);
            if (slash < 0)
            {
                break;
            }

            start += slash + 1;
        }

        if (endsWithSlash)
        {
            sb.Append("/index.html");
        }

        normalized = sb.ToString();
        return true;
    }

    /// <summary>
    /// Resolves a local asset request against <paramref name="bundles"/>, enforcing HTTP method (<c>GET</c>/<c>HEAD</c>),
    /// same-origin <c>Sec-Fetch-Site</c>, registered package allowlist, and path traversal checks.
    /// </summary>
    public static WebViewAssetLookupStatus ResolveRequest(
        IReadOnlyList<IWebViewAssetBundle>? bundles,
        string? packageId,
        string? rawPath,
        string? httpMethod,
        string? secFetchSite,
        out WebViewAssetResource? resource)
    {
        resource = null;
        if (!string.IsNullOrEmpty(httpMethod) &&
            !string.Equals(httpMethod, "GET", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(httpMethod, "HEAD", StringComparison.OrdinalIgnoreCase))
        {
            return WebViewAssetLookupStatus.MethodNotAllowed;
        }

        if (string.Equals(secFetchSite, "cross-site", StringComparison.OrdinalIgnoreCase))
        {
            return WebViewAssetLookupStatus.Forbidden;
        }

        if (bundles is null || bundles.Count == 0 || !WebViewAssetOrigin.TryValidatePackageId(packageId, out string pkg))
        {
            return WebViewAssetLookupStatus.Forbidden;
        }

        IWebViewAssetBundle? matched = null;
        for (int i = 0; i < bundles.Count; i++)
        {
            IWebViewAssetBundle candidate = bundles[i];
            if (candidate is not null && string.Equals(candidate.PackageId, pkg, StringComparison.OrdinalIgnoreCase))
            {
                matched = candidate;
                break;
            }
        }

        if (matched is null)
        {
            return WebViewAssetLookupStatus.Forbidden;
        }

        if (!TryNormalizeRelativePath(rawPath, out string normalized, out bool isSecurityViolation))
        {
            return isSecurityViolation ? WebViewAssetLookupStatus.Forbidden : WebViewAssetLookupStatus.NotFound;
        }

        return matched.TryOpen(normalized, out resource)
            ? WebViewAssetLookupStatus.Ok
            : WebViewAssetLookupStatus.NotFound;
    }

    private static bool ContainsRawSecurityHazard(ReadOnlySpan<char> raw)
    {
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            if (c == '\0' || c == '\\' || c < 0x20 || c == 0x7F)
            {
                return true;
            }

            if (c == '%')
            {
                if (i + 2 >= raw.Length || !TryDecodeHexByte(raw[i + 1], raw[i + 2], out byte b))
                {
                    return true;
                }

                // Block encoded NUL, dot, slash, backslash, and control chars before unescaping.
                if (b == 0x00 || b == 0x2E || b == 0x2F || b == 0x5C || b < 0x20 || b == 0x7F)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool ContainsDecodedSecurityHazard(string candidate)
    {
        for (int i = 0; i < candidate.Length; i++)
        {
            char c = candidate[i];
            if (c == '\0' || c == '\\' || c < 0x20 || c == 0x7F)
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryDecodeHexByte(char hi, char lo, out byte value)
    {
        int h = HexDigit(hi);
        int l = HexDigit(lo);
        if (h < 0 || l < 0)
        {
            value = 0;
            return false;
        }

        value = (byte)((h << 4) | l);
        return true;
    }

    private static int HexDigit(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'a' and <= 'f' => c - 'a' + 10,
        >= 'A' and <= 'F' => c - 'A' + 10,
        _ => -1,
    };
}

/// <summary>
/// <see cref="IWebViewAssetBundle"/> backed by assembly <c>&lt;RaviaAsset&gt;</c> / <c>&lt;EmbeddedResource&gt;</c>
/// entries pre-indexed strictly under <c>{rootPrefix}/</c> so sibling assembly resources are unreachable.
/// </summary>
public sealed class EmbeddedWebViewAssetBundle : IWebViewAssetBundle
{
    private readonly Assembly _assembly;
    private readonly Dictionary<string, string> _resources;

    private EmbeddedWebViewAssetBundle(Assembly assembly, string packageId, Dictionary<string, string> resources)
    {
        _assembly = assembly;
        PackageId = packageId;
        _resources = resources;
    }

    /// <inheritdoc />
    public string PackageId { get; }

    /// <summary>Number of indexed resources exposed by this bundle.</summary>
    public int ResourceCount => _resources.Count;

    /// <summary>
    /// Creates an <see cref="EmbeddedWebViewAssetBundle"/> by pre-indexing manifest resources in
    /// <paramref name="assembly"/> strictly under <paramref name="rootPrefix"/> + <c>"/"</c>.
    /// </summary>
    public static EmbeddedWebViewAssetBundle FromAssembly(Assembly assembly, string packageId, string rootPrefix)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        if (!WebViewAssetOrigin.TryValidatePackageId(packageId, out string normalizedPkg))
        {
            throw new ArgumentException($"Invalid Ravia web asset package id '{packageId}'.", nameof(packageId));
        }

        string normalizedRoot = (rootPrefix ?? string.Empty).Replace('\\', '/').Trim('/');
        if (string.IsNullOrEmpty(normalizedRoot))
        {
            throw new ArgumentException("Root prefix must be non-empty so sibling assembly resources cannot be exposed.", nameof(rootPrefix));
        }

        string prefix = normalizedRoot + "/";
        string[] names = assembly.GetManifestResourceNames();
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < names.Length; i++)
        {
            string name = names[i];
            if (name.Length > prefix.Length && name.StartsWith(prefix, StringComparison.Ordinal))
            {
                string relative = name[prefix.Length..];
                if (WebViewAssetPath.TryNormalizeRelativePath(relative, out string cleanRelative, out bool violation) &&
                    !violation &&
                    string.Equals(cleanRelative, relative, StringComparison.Ordinal))
                {
                    map[cleanRelative] = name;
                }
            }
        }

        return new EmbeddedWebViewAssetBundle(assembly, normalizedPkg, map);
    }

    /// <inheritdoc />
    public bool TryOpen(string relativePath, [NotNullWhen(true)] out WebViewAssetResource? resource)
    {
        resource = null;
        if (!WebViewAssetPath.TryNormalizeRelativePath(relativePath, out string normalized, out _) ||
            !_resources.TryGetValue(normalized, out string? manifestName))
        {
            return false;
        }

        Stream? stream = _assembly.GetManifestResourceStream(manifestName);
        if (stream is null)
        {
            return false;
        }

        long length = stream.CanSeek ? stream.Length : -1L;
        resource = new WebViewAssetResource(stream, WebViewMimeTypes.GetContentType(normalized), length, normalized);
        return true;
    }
}

/// <summary>
/// In-memory <see cref="IWebViewAssetBundle"/> for tests, previews, and dynamically generated local widgets.
/// </summary>
public sealed class InMemoryWebViewAssetBundle : IWebViewAssetBundle
{
    private readonly Dictionary<string, (byte[] Bytes, string ContentType)> _files = new(StringComparer.Ordinal);

    /// <summary>Creates an in-memory bundle for <paramref name="packageId"/>.</summary>
    public InMemoryWebViewAssetBundle(string packageId, IReadOnlyDictionary<string, byte[]>? files = null)
    {
        if (!WebViewAssetOrigin.TryValidatePackageId(packageId, out string normalizedPkg))
        {
            throw new ArgumentException($"Invalid Ravia web asset package id '{packageId}'.", nameof(packageId));
        }

        PackageId = normalizedPkg;
        if (files is not null)
        {
            foreach (KeyValuePair<string, byte[]> kvp in files)
            {
                Add(kvp.Key, kvp.Value);
            }
        }
    }

    /// <inheritdoc />
    public string PackageId { get; }

    /// <summary>Number of files currently registered in this bundle.</summary>
    public int Count => _files.Count;

    /// <summary>Adds or replaces a binary asset at <paramref name="relativePath"/>.</summary>
    public InMemoryWebViewAssetBundle Add(string relativePath, byte[] bytes, string? contentType = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (!WebViewAssetPath.TryNormalizeRelativePath(relativePath, out string normalized, out _))
        {
            throw new ArgumentException($"Invalid asset relative path '{relativePath}'.", nameof(relativePath));
        }

        string mime = string.IsNullOrWhiteSpace(contentType) ? WebViewMimeTypes.GetContentType(normalized) : contentType;
        _files[normalized] = (bytes, mime);
        return this;
    }

    /// <summary>Adds or replaces a UTF-8 text asset at <paramref name="relativePath"/>.</summary>
    public InMemoryWebViewAssetBundle AddText(string relativePath, string content, string? contentType = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        return Add(relativePath, Encoding.UTF8.GetBytes(content), contentType);
    }

    /// <inheritdoc />
    public bool TryOpen(string relativePath, [NotNullWhen(true)] out WebViewAssetResource? resource)
    {
        resource = null;
        if (!WebViewAssetPath.TryNormalizeRelativePath(relativePath, out string normalized, out _) ||
            !_files.TryGetValue(normalized, out (byte[] Bytes, string ContentType) entry))
        {
            return false;
        }

        resource = new WebViewAssetResource(
            new MemoryStream(entry.Bytes, 0, entry.Bytes.Length, writable: false, publiclyVisible: true),
            entry.ContentType,
            entry.Bytes.Length,
            normalized);
        return true;
    }
}
