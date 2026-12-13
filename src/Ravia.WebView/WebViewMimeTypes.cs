namespace Ravia.WebView;

/// <summary>
/// AOT-safe static file extension to MIME <c>Content-Type</c> table for local <c>ravia-asset://</c> web bundles.
/// </summary>
public static class WebViewMimeTypes
{
    /// <summary>Fallback content type for unknown or extensionless assets.</summary>
    public const string DefaultContentType = "application/octet-stream";

    /// <summary>
    /// Returns the RFC-compliant <c>Content-Type</c> (including <c>charset=utf-8</c> for text-based formats) for
    /// <paramref name="path"/>.
    /// </summary>
    public static string GetContentType(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return DefaultContentType;
        }

        ReadOnlySpan<char> span = path.AsSpan();
        int queryOrHash = span.IndexOfAny('?', '#');
        if (queryOrHash >= 0)
        {
            span = span[..queryOrHash];
        }

        int lastSlash = span.LastIndexOf('/');
        if (lastSlash >= 0)
        {
            span = span[(lastSlash + 1)..];
        }

        int lastDot = span.LastIndexOf('.');
        if (lastDot < 0 || lastDot == span.Length - 1)
        {
            return DefaultContentType;
        }

        ReadOnlySpan<char> ext = span[lastDot..];
        if (ext.Length > 12)
        {
            return DefaultContentType;
        }

        Span<char> lower = stackalloc char[ext.Length];
        for (int i = 0; i < ext.Length; i++)
        {
            char c = ext[i];
            lower[i] = c is >= 'A' and <= 'Z' ? (char)(c + ('a' - 'A')) : c;
        }

        return lower switch
        {
            ".html" or ".htm" => "text/html; charset=utf-8",
            ".js" or ".mjs" or ".cjs" => "text/javascript; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".json" or ".map" => "application/json; charset=utf-8",
            ".wasm" => "application/wasm",
            ".svg" => "image/svg+xml; charset=utf-8",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".gif" => "image/gif",
            ".webp" => "image/webp",
            ".avif" => "image/avif",
            ".ico" => "image/x-icon",
            ".woff" => "font/woff",
            ".woff2" => "font/woff2",
            ".ttf" => "font/ttf",
            ".otf" => "font/otf",
            ".txt" => "text/plain; charset=utf-8",
            ".xml" => "application/xml; charset=utf-8",
            ".mp3" => "audio/mpeg",
            ".ogg" => "audio/ogg",
            ".wav" => "audio/wav",
            ".mp4" => "video/mp4",
            ".webm" => "video/webm",
            ".pdf" => "application/pdf",
            _ => DefaultContentType,
        };
    }

    /// <summary>
    /// Splits a combined <c>Content-Type</c> header (e.g. <c>"text/html; charset=utf-8"</c>) into its bare MIME type
    /// and optional character encoding name for platform response constructors (such as Android <c>WebResourceResponse</c>).
    /// </summary>
    public static (string MimeType, string? Encoding) SplitContentType(string contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return (DefaultContentType, null);
        }

        int semi = contentType.IndexOf(';', StringComparison.Ordinal);
        if (semi < 0)
        {
            return (contentType.Trim(), null);
        }

        string mime = contentType[..semi].Trim();
        ReadOnlySpan<char> rest = contentType.AsSpan(semi + 1).Trim();
        const string CharsetPrefix = "charset=";
        if (rest.StartsWith(CharsetPrefix, StringComparison.OrdinalIgnoreCase))
        {
            string enc = rest[CharsetPrefix.Length..].Trim().ToString();
            return (mime, enc.Length > 0 ? enc : null);
        }

        return (mime, null);
    }
}
