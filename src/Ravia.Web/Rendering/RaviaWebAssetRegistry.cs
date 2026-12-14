using System.Buffers;
using System.Buffers.Text;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace Ravia.Web;

/// <summary>
/// Zero-reflection, NativeAOT/WASM-safe registry mapping <c>asset://{PackageId}/...</c> URIs,
/// embedded <see cref="ImageSource"/> descriptors, <see cref="ImageSourceKind.SvgMarkup"/>, and
/// <see cref="RaviaIconAsset"/> paths into browser-consumable URLs directly inside
/// <see cref="WebNodeTree"/>'s UTF-8 slab (<c>0 B</c> steady-state GC).
/// </summary>
public static class RaviaWebAssetRegistry
{
    private sealed class PackageRecord
    {
        public readonly string PackageId;
        public readonly byte[] PackageIdUtf8;
        public readonly Assembly Assembly;
        public readonly HashSet<string> LogicalPaths;

        public PackageRecord(string packageId, Assembly assembly, HashSet<string> logicalPaths)
        {
            PackageId = packageId;
            PackageIdUtf8 = Encoding.UTF8.GetBytes(packageId);
            Assembly = assembly;
            LogicalPaths = logicalPaths;
        }
    }

    private static readonly Lock s_lock = new();
    private static readonly Dictionary<string, PackageRecord> s_byPackageId = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<Assembly, PackageRecord> s_byAssembly = new();
    private static string? s_defaultPackageId;
    private static byte[] s_defaultPackageIdUtf8 = Array.Empty<byte>();
    private static Func<string, string, string?>? s_customUrlResolver;

    /// <summary>
    /// Configures the default package identifier used for unqualified <c>asset://assets/...</c> URIs.
    /// </summary>
    public static void SetDefaultPackageId(string? packageId)
    {
        lock (s_lock)
        {
            string? trimmed = string.IsNullOrWhiteSpace(packageId) ? null : packageId.Trim();
            s_defaultPackageId = trimmed;
            s_defaultPackageIdUtf8 = trimmed is null ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(trimmed);
        }
    }

    /// <summary>
    /// Installs an optional custom URL resolver mapping <c>(packageId, logicalPath)</c> to a custom
    /// CDN/base URL or pre-allocated Blob URL. Return <c>null</c> to fall back to <c>_content/{packageId}/{logicalPath}</c>.
    /// </summary>
    public static void SetCustomUrlResolver(Func<string, string, string?>? resolver)
    {
        lock (s_lock)
        {
            s_customUrlResolver = resolver;
        }
    }

    /// <summary>
    /// Registers an asset/font package and its static anchor <see cref="Assembly"/> without reflection.
    /// Called automatically by generated <c>RaviaWebAssetsBootstrap.g.cs</c> <c>[ModuleInitializer]</c>s.
    /// </summary>
    public static void RegisterPackage(string packageId, Assembly assembly, params string[] logicalPaths)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packageId);
        ArgumentNullException.ThrowIfNull(assembly);

        string trimmedPkg = packageId.Trim();
        lock (s_lock)
        {
            if (!s_byPackageId.TryGetValue(trimmedPkg, out PackageRecord? existing))
            {
                existing = new PackageRecord(trimmedPkg, assembly, new HashSet<string>(StringComparer.Ordinal));
                s_byPackageId[trimmedPkg] = existing;
            }

            if (logicalPaths is not null)
            {
                for (int i = 0; i < logicalPaths.Length; i++)
                {
                    string norm = NormalizeRelativePath(logicalPaths[i]);
                    if (norm.Length > 0)
                    {
                        existing.LogicalPaths.Add(norm);
                    }
                }
            }

            s_byAssembly[assembly] = existing;
        }
    }

    /// <summary>
    /// Zero-reflection fallback opening an embedded manifest resource stream from the registered
    /// anchor <see cref="Assembly"/> for <paramref name="packageId"/> and <paramref name="logicalPath"/>.
    /// </summary>
    public static bool TryOpenEmbeddedStream(string packageId, string logicalPath, out Stream? stream)
    {
        stream = null;
        if (string.IsNullOrWhiteSpace(packageId) || string.IsNullOrWhiteSpace(logicalPath))
        {
            return false;
        }

        string norm = NormalizeRelativePath(logicalPath);
        if (norm.Length == 0 || ContainsUnsafeTraversal(norm.AsSpan()))
        {
            return false;
        }

        PackageRecord? rec;
        lock (s_lock)
        {
            _ = s_byPackageId.TryGetValue(packageId.Trim(), out rec);
        }

        if (rec is null)
        {
            return false;
        }

        stream = rec.Assembly.GetManifestResourceStream(norm);
        return stream is not null;
    }

    /// <summary>
    /// Resolves a raw asset or web URI string into a safe browser URL (<c>_content/{PackageId}/{path}</c>,
    /// <c>https://...</c>, or empty string if rejected for security).
    /// </summary>
    public static string ResolveAssetUrl(string? rawUri)
    {
        if (string.IsNullOrWhiteSpace(rawUri))
        {
            return string.Empty;
        }

        var tmpTree = new WebNodeTree();
        WebUtf8Slice slice = ResolveToUtf8Slice(tmpTree, rawUri.AsSpan());
        return tmpTree.DecodeSlice(slice);
    }

    /// <summary>
    /// Resolves <paramref name="rawUri"/> directly into <paramref name="tree"/>'s UTF-8 slab with
    /// <c>0 B</c> steady-state GC allocation (unless a custom resolver callback is installed).
    /// </summary>
    internal static WebUtf8Slice ResolveToUtf8Slice(WebNodeTree tree, ReadOnlySpan<char> rawUri)
    {
        ReadOnlySpan<char> trimmed = rawUri.Trim();
        if (trimmed.IsEmpty || HasUnsafeControlOrQuote(trimmed))
        {
            return WebUtf8Slice.Empty;
        }

        if (IsUnsafeScheme(trimmed))
        {
            return WebUtf8Slice.Empty;
        }

        if (trimmed.StartsWith("asset://".AsSpan(), StringComparison.OrdinalIgnoreCase))
        {
            return ResolveAssetSchemeToUtf8Slice(tree, trimmed.Slice(8));
        }

        if (trimmed.StartsWith("https://".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("http://".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("blob:".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("data:image/".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("_content/".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("/".AsSpan(), StringComparison.Ordinal) ||
            trimmed.StartsWith("./".AsSpan(), StringComparison.Ordinal))
        {
            if (ContainsUnsafeTraversal(trimmed))
            {
                return WebUtf8Slice.Empty;
            }

            return AppendCharSpanAsUtf8(tree, trimmed);
        }

        if (ContainsUnsafeTraversal(trimmed))
        {
            return WebUtf8Slice.Empty;
        }

        return AppendCharSpanAsUtf8(tree, trimmed);
    }

    /// <summary>
    /// Resolves an <see cref="ImageSource"/> (including <see cref="ImageSourceKind.Embedded"/> and
    /// <see cref="ImageSourceKind.SvgMarkup"/>) directly into <paramref name="tree"/>'s UTF-8 slab (<c>0 B</c> GC).
    /// </summary>
    internal static WebUtf8Slice ResolveImageSourceToUtf8Slice(WebNodeTree tree, in ImageSource source)
    {
        switch (source.Kind)
        {
            case ImageSourceKind.None:
                return WebUtf8Slice.Empty;

            case ImageSourceKind.Uri:
                return source.Location is null ? WebUtf8Slice.Empty : ResolveToUtf8Slice(tree, source.Location.AsSpan());

            case ImageSourceKind.File:
                return source.Location is null ? WebUtf8Slice.Empty : ResolveToUtf8Slice(tree, source.Location.AsSpan());

            case ImageSourceKind.Embedded:
                return ResolveEmbeddedImageToUtf8Slice(tree, source.ResourceAssembly, source.Location);

            case ImageSourceKind.SvgMarkup:
                return source.SvgMarkup is null ? WebUtf8Slice.Empty : EncodeSvgMarkupToDataUrlSlice(tree, source.SvgMarkup.AsSpan());

            case ImageSourceKind.Memory:
                return source.Bytes.IsEmpty ? WebUtf8Slice.Empty : EncodeMemoryImageToDataUrlSlice(tree, source.Bytes.Span);

            default:
                return WebUtf8Slice.Empty;
        }
    }

    /// <summary>
    /// Encodes a monochrome SVG path <c>d</c> command buffer (from <see cref="RaviaIconAsset.PathUtf8"/> or
    /// <c>&lt;Icon Path="..." /&gt;</c>) into a percent-encoded <c>data:image/svg+xml;utf8,...</c> URL
    /// directly inside <paramref name="tree"/>'s UTF-8 slab (<c>0 B</c> GC).
    /// </summary>
    internal static WebUtf8Slice EncodeIconPathToDataUrlSlice(
        WebNodeTree tree,
        ReadOnlySpan<byte> pathUtf8,
        float viewBox,
        float strokeWidth)
    {
        if (pathUtf8.IsEmpty || ContainsUnsafeSvgBytes(pathUtf8))
        {
            return WebUtf8Slice.Empty;
        }

        float safeVb = float.IsFinite(viewBox) && viewBox > 0f ? viewBox : 24f;
        float safeSw = float.IsFinite(strokeWidth) && strokeWidth > 0f ? strokeWidth : 0f;

        int start = tree.Utf8Length;
        _ = tree.AppendUtf8("data:image/svg+xml;utf8,%3Csvg%20xmlns%3D%27http%3A%2F%2Fwww.w3.org%2F2000%2Fsvg%27%20viewBox%3D%270%200%20"u8);
        AppendFloatUtf8(tree, safeVb);
        _ = tree.AppendUtf8("%20"u8);
        AppendFloatUtf8(tree, safeVb);
        _ = tree.AppendUtf8("%27%3E%3Cpath%20d%3D%27"u8);
        AppendPercentEncodedUtf8(tree, pathUtf8);
        if (safeSw > 0f)
        {
            _ = tree.AppendUtf8("%27%20fill%3D%27none%27%20stroke%3D%27black%27%20stroke-width%3D%27"u8);
            AppendFloatUtf8(tree, safeSw);
            _ = tree.AppendUtf8("%27%20stroke-linecap%3D%27round%27%20stroke-linejoin%3D%27round%27%2F%3E%3C%2Fsvg%3E"u8);
        }
        else
        {
            _ = tree.AppendUtf8("%27%20fill%3D%27black%27%2F%3E%3C%2Fsvg%3E"u8);
        }

        return new WebUtf8Slice(start, tree.Utf8Length - start);
    }

    internal static WebUtf8Slice EncodeSvgMarkupToDataUrlSlice(WebNodeTree tree, ReadOnlySpan<char> svgMarkup)
    {
        ReadOnlySpan<char> trimmed = svgMarkup.Trim();
        if (trimmed.IsEmpty || ContainsUnsafeSvgChars(trimmed))
        {
            return WebUtf8Slice.Empty;
        }

        int start = tree.Utf8Length;
        _ = tree.AppendUtf8("data:image/svg+xml;utf8,"u8);
        Span<byte> charUtf8 = stackalloc byte[4];
        for (int i = 0; i < trimmed.Length; i++)
        {
            char c = trimmed[i];
            if (char.IsHighSurrogate(c) && i + 1 < trimmed.Length && char.IsLowSurrogate(trimmed[i + 1]))
            {
                int n = Encoding.UTF8.GetBytes(trimmed.Slice(i, 2), charUtf8);
                AppendPercentEncodedUtf8(tree, charUtf8.Slice(0, n));
                i++;
                continue;
            }

            int written = Encoding.UTF8.GetBytes(trimmed.Slice(i, 1), charUtf8);
            AppendPercentEncodedUtf8(tree, charUtf8.Slice(0, written));
        }

        return new WebUtf8Slice(start, tree.Utf8Length - start);
    }

    internal static WebUtf8Slice EncodeMemoryImageToDataUrlSlice(WebNodeTree tree, ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            return WebUtf8Slice.Empty;
        }

        // Trim optional UTF-8 BOM and leading ASCII whitespace to detect inline SVG bytes.
        ReadOnlySpan<byte> trimmed = bytes;
        if (trimmed.Length >= 3 && trimmed[0] == 0xEF && trimmed[1] == 0xBB && trimmed[2] == 0xBF)
        {
            trimmed = trimmed.Slice(3);
        }

        while (!trimmed.IsEmpty && trimmed[0] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
        {
            trimmed = trimmed.Slice(1);
        }

        if (trimmed.StartsWith("<svg"u8) || trimmed.StartsWith("<?xml"u8))
        {
            if (ContainsUnsafeSvgMarkupUtf8(trimmed))
            {
                return WebUtf8Slice.Empty;
            }

            int svgStart = tree.Utf8Length;
            _ = tree.AppendUtf8("data:image/svg+xml;utf8,"u8);
            AppendPercentEncodedUtf8(tree, trimmed);
            return new WebUtf8Slice(svgStart, tree.Utf8Length - svgStart);
        }

        ReadOnlySpan<byte> prefix;
        if (bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
        {
            prefix = "data:image/png;base64,"u8;
        }
        else if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            prefix = "data:image/jpeg;base64,"u8;
        }
        else if (bytes.Length >= 12 && bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F' &&
                 bytes[8] == (byte)'W' && bytes[9] == (byte)'E' && bytes[10] == (byte)'B' && bytes[11] == (byte)'P')
        {
            prefix = "data:image/webp;base64,"u8;
        }
        else if (bytes.Length >= 6 && bytes[0] == (byte)'G' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'8')
        {
            prefix = "data:image/gif;base64,"u8;
        }
        else
        {
            return WebUtf8Slice.Empty;
        }

        int encodedLen = Base64.GetMaxEncodedToUtf8Length(bytes.Length);
        int start = tree.Utf8Length;
        _ = tree.AppendUtf8(prefix);
        Span<byte> dest = tree.ReserveUtf8Tail(encodedLen, out _);
        OperationStatus status = Base64.EncodeToUtf8(bytes, dest, out _, out int bytesWritten, isFinalBlock: true);
        if (status != OperationStatus.Done)
        {
            return WebUtf8Slice.Empty;
        }

        tree.AdvanceUtf8(bytesWritten);
        return new WebUtf8Slice(start, tree.Utf8Length - start);
    }

    internal static WebUtf8Slice ResolveUtf8ToUtf8Slice(WebNodeTree tree, ReadOnlySpan<byte> rawUriUtf8)
    {
        if (rawUriUtf8.IsEmpty)
        {
            return WebUtf8Slice.Empty;
        }

        if (rawUriUtf8.Length <= 512)
        {
            Span<char> stackChars = stackalloc char[512];
            int charCount = Encoding.UTF8.GetChars(rawUriUtf8, stackChars);
            return ResolveToUtf8Slice(tree, stackChars.Slice(0, charCount));
        }

        string decoded = Encoding.UTF8.GetString(rawUriUtf8);
        return ResolveToUtf8Slice(tree, decoded.AsSpan());
    }

    private static WebUtf8Slice ResolveAssetSchemeToUtf8Slice(WebNodeTree tree, ReadOnlySpan<char> rest)
    {
        while (rest.StartsWith("/".AsSpan(), StringComparison.Ordinal))
        {
            rest = rest.Slice(1);
        }

        if (rest.IsEmpty || ContainsUnsafeTraversal(rest))
        {
            return WebUtf8Slice.Empty;
        }

        int slash = rest.IndexOf('/');
        if (slash > 0 && slash + 1 < rest.Length)
        {
            ReadOnlySpan<char> firstSeg = rest.Slice(0, slash);
            ReadOnlySpan<char> remainder = rest.Slice(slash + 1);
            if (TryLookupPackageRecordBySpan(firstSeg, out PackageRecord? matchedPkg) && matchedPkg is not null)
            {
                return WriteResolvedPackageUrl(tree, matchedPkg.PackageId, matchedPkg.PackageIdUtf8, remainder);
            }

            // Treat first segment as explicit PackageId even before assembly load if it contains no path-only prefix.
            if (!firstSeg.Equals("assets".AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                return WriteResolvedSpanPackageUrl(tree, firstSeg, remainder);
            }
        }

        byte[] defPkgUtf8;
        string? defPkg;
        lock (s_lock)
        {
            defPkg = s_defaultPackageId;
            defPkgUtf8 = s_defaultPackageIdUtf8;
        }

        if (defPkg is not null && defPkgUtf8.Length > 0)
        {
            return WriteResolvedPackageUrl(tree, defPkg, defPkgUtf8, rest);
        }

        return AppendCharSpanAsUtf8(tree, rest);
    }

    private static WebUtf8Slice ResolveEmbeddedImageToUtf8Slice(WebNodeTree tree, Assembly? assembly, string? location)
    {
        if (string.IsNullOrWhiteSpace(location))
        {
            return WebUtf8Slice.Empty;
        }

        ReadOnlySpan<char> locSpan = location.AsSpan().Trim();
        while (locSpan.StartsWith("/".AsSpan(), StringComparison.Ordinal))
        {
            locSpan = locSpan.Slice(1);
        }

        if (locSpan.IsEmpty || ContainsUnsafeTraversal(locSpan))
        {
            return WebUtf8Slice.Empty;
        }

        PackageRecord? rec = null;
        string? defPkg = null;
        byte[] defPkgUtf8 = Array.Empty<byte>();
        lock (s_lock)
        {
            if (assembly is not null)
            {
                _ = s_byAssembly.TryGetValue(assembly, out rec);
            }

            if (rec is null)
            {
                defPkg = s_defaultPackageId;
                defPkgUtf8 = s_defaultPackageIdUtf8;
            }
        }

        if (rec is not null)
        {
            return WriteResolvedPackageUrl(tree, rec.PackageId, rec.PackageIdUtf8, locSpan);
        }

        if (defPkg is not null && defPkgUtf8.Length > 0)
        {
            return WriteResolvedPackageUrl(tree, defPkg, defPkgUtf8, locSpan);
        }

        return WebUtf8Slice.Empty;
    }

    private static WebUtf8Slice WriteResolvedPackageUrl(
        WebNodeTree tree,
        string packageId,
        byte[] packageIdUtf8,
        ReadOnlySpan<char> logicalPath)
    {
        Func<string, string, string?>? custom;
        lock (s_lock)
        {
            custom = s_customUrlResolver;
        }

        if (custom is not null)
        {
            string? overridden = custom(packageId, logicalPath.ToString());
            if (!string.IsNullOrEmpty(overridden))
            {
                return AppendCharSpanAsUtf8(tree, overridden.AsSpan());
            }
        }

        int start = tree.Utf8Length;
        _ = tree.AppendUtf8("_content/"u8);
        _ = tree.AppendUtf8(packageIdUtf8);
        _ = tree.AppendUtf8("/"u8);
        _ = AppendNormalizedPathUtf8(tree, logicalPath);
        return new WebUtf8Slice(start, tree.Utf8Length - start);
    }

    private static WebUtf8Slice WriteResolvedSpanPackageUrl(
        WebNodeTree tree,
        ReadOnlySpan<char> packageId,
        ReadOnlySpan<char> logicalPath)
    {
        Func<string, string, string?>? custom;
        lock (s_lock)
        {
            custom = s_customUrlResolver;
        }

        if (custom is not null)
        {
            string? overridden = custom(packageId.ToString(), logicalPath.ToString());
            if (!string.IsNullOrEmpty(overridden))
            {
                return AppendCharSpanAsUtf8(tree, overridden.AsSpan());
            }
        }

        int start = tree.Utf8Length;
        _ = tree.AppendUtf8("_content/"u8);
        _ = AppendCharSpanAsUtf8(tree, packageId);
        _ = tree.AppendUtf8("/"u8);
        _ = AppendNormalizedPathUtf8(tree, logicalPath);
        return new WebUtf8Slice(start, tree.Utf8Length - start);
    }

    private static bool TryLookupPackageRecordBySpan(ReadOnlySpan<char> packageId, out PackageRecord? record)
    {
        lock (s_lock)
        {
            foreach (KeyValuePair<string, PackageRecord> kv in s_byPackageId)
            {
                if (packageId.Equals(kv.Key.AsSpan(), StringComparison.OrdinalIgnoreCase))
                {
                    record = kv.Value;
                    return true;
                }
            }
        }

        record = null;
        return false;
    }

    private static WebUtf8Slice AppendCharSpanAsUtf8(WebNodeTree tree, ReadOnlySpan<char> chars)
    {
        if (chars.IsEmpty)
        {
            return WebUtf8Slice.Empty;
        }

        int maxBytes = Encoding.UTF8.GetMaxByteCount(chars.Length);
        Span<byte> dest = tree.ReserveUtf8Tail(maxBytes, out int start);
        int written = Encoding.UTF8.GetBytes(chars, dest);
        tree.AdvanceUtf8(written);
        return new WebUtf8Slice(start, written);
    }

    private static WebUtf8Slice AppendNormalizedPathUtf8(WebNodeTree tree, ReadOnlySpan<char> path)
    {
        int start = tree.Utf8Length;
        Span<byte> buf = stackalloc byte[4];
        for (int i = 0; i < path.Length; i++)
        {
            char c = path[i] == '\\' ? '/' : path[i];
            if (c < 0x80)
            {
                buf[0] = (byte)c;
                _ = tree.AppendUtf8(buf.Slice(0, 1));
            }
            else if (char.IsHighSurrogate(c) && i + 1 < path.Length && char.IsLowSurrogate(path[i + 1]))
            {
                int n = Encoding.UTF8.GetBytes(path.Slice(i, 2), buf);
                _ = tree.AppendUtf8(buf.Slice(0, n));
                i++;
            }
            else
            {
                int n = Encoding.UTF8.GetBytes(path.Slice(i, 1), buf);
                _ = tree.AppendUtf8(buf.Slice(0, n));
            }
        }

        return new WebUtf8Slice(start, tree.Utf8Length - start);
    }

    private static void AppendFloatUtf8(WebNodeTree tree, float value)
    {
        Span<byte> dest = tree.ReserveUtf8Tail(24, out _);
        if (value.TryFormat(dest, out int written, "0.####", CultureInfo.InvariantCulture))
        {
            tree.AdvanceUtf8(written);
        }
    }

    private static void AppendPercentEncodedUtf8(WebNodeTree tree, ReadOnlySpan<byte> bytes)
    {
        const string Hex = "0123456789ABCDEF";
        Span<byte> enc = stackalloc byte[3];
        enc[0] = (byte)'%';
        for (int i = 0; i < bytes.Length; i++)
        {
            byte b = bytes[i];
            bool safe =
                (b >= (byte)'a' && b <= (byte)'z') ||
                (b >= (byte)'A' && b <= (byte)'Z') ||
                (b >= (byte)'0' && b <= (byte)'9') ||
                b == (byte)'-' || b == (byte)'_' || b == (byte)'.' || b == (byte)'~' || b == (byte)',';
            if (safe)
            {
                Span<byte> dst = tree.ReserveUtf8Tail(1, out _);
                dst[0] = b;
                tree.AdvanceUtf8(1);
            }
            else
            {
                enc[1] = (byte)Hex[b >> 4];
                enc[2] = (byte)Hex[b & 0x0F];
                _ = tree.AppendUtf8(enc);
            }
        }
    }

    private static string NormalizeRelativePath(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        string norm = raw.Trim().Replace('\\', '/');
        while (norm.StartsWith("./", StringComparison.Ordinal))
        {
            norm = norm.Substring(2);
        }

        return norm.TrimStart('/');
    }

    internal static bool ContainsUnsafeTraversal(ReadOnlySpan<char> path)
    {
        int i = 0;
        while (i < path.Length)
        {
            int segStart = i;
            while (i < path.Length && path[i] != '/' && path[i] != '\\')
            {
                i++;
            }

            ReadOnlySpan<char> seg = path.Slice(segStart, i - segStart);
            if (seg.Equals("..".AsSpan(), StringComparison.Ordinal))
            {
                return true;
            }

            i++;
        }

        return false;
    }

    internal static bool IsUnsafeScheme(ReadOnlySpan<char> uri) =>
        uri.StartsWith("javascript:".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
        uri.StartsWith("vbscript:".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
        (uri.StartsWith("data:".AsSpan(), StringComparison.OrdinalIgnoreCase) &&
         !uri.StartsWith("data:image/".AsSpan(), StringComparison.OrdinalIgnoreCase));

    private static bool HasUnsafeControlOrQuote(ReadOnlySpan<char> s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (char.IsControl(c) || c == '"' || c == '\'' || c == '<' || c == '>')
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsUnsafeSvgBytes(ReadOnlySpan<byte> pathUtf8)
    {
        for (int i = 0; i < pathUtf8.Length; i++)
        {
            byte b = pathUtf8[i];
            if (b < 0x20 || b == (byte)'<' || b == (byte)'>' || b == (byte)'"' || b == (byte)'\'' || b == (byte)'\\')
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsUnsafeSvgMarkupUtf8(ReadOnlySpan<byte> svg)
    {
        if (ContainsAsciiIgnoreCase(svg, "<script"u8) ||
            ContainsAsciiIgnoreCase(svg, "<foreignobject"u8) ||
            ContainsAsciiIgnoreCase(svg, "javascript:"u8) ||
            ContainsAsciiIgnoreCase(svg, "vbscript:"u8))
        {
            return true;
        }

        for (int i = 0; i + 3 < svg.Length; i++)
        {
            if ((svg[i] | 0x20) != (byte)'o' || (svg[i + 1] | 0x20) != (byte)'n')
            {
                continue;
            }

            if (i > 0 && IsAsciiIdentChar((char)svg[i - 1]))
            {
                continue;
            }

            int j = i + 2;
            while (j < svg.Length && IsAsciiLetter((char)svg[j]))
            {
                j++;
            }

            if (j == i + 2)
            {
                continue;
            }

            while (j < svg.Length && svg[j] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
            {
                j++;
            }

            if (j < svg.Length && svg[j] == (byte)'=')
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsAsciiIgnoreCase(ReadOnlySpan<byte> haystack, ReadOnlySpan<byte> lowerNeedle)
    {
        int limit = haystack.Length - lowerNeedle.Length;
        for (int i = 0; i <= limit; i++)
        {
            bool match = true;
            for (int k = 0; k < lowerNeedle.Length; k++)
            {
                byte h = haystack[i + k];
                if (h is >= (byte)'A' and <= (byte)'Z') h = (byte)(h | 0x20);
                if (h != lowerNeedle[k])
                {
                    match = false;
                    break;
                }
            }

            if (match) return true;
        }

        return false;
    }

    private static bool ContainsUnsafeSvgChars(ReadOnlySpan<char> svg)
    {
        if (svg.IndexOf("<script".AsSpan(), StringComparison.OrdinalIgnoreCase) >= 0 ||
            svg.IndexOf("<foreignObject".AsSpan(), StringComparison.OrdinalIgnoreCase) >= 0 ||
            svg.IndexOf("javascript:".AsSpan(), StringComparison.OrdinalIgnoreCase) >= 0 ||
            svg.IndexOf("vbscript:".AsSpan(), StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return true;
        }

        // Zero-GC scan rejecting any inline SVG/HTML event handler attribute (on[a-z]+\s*=).
        for (int i = 0; i + 3 < svg.Length; i++)
        {
            char c0 = svg[i];
            if (c0 != 'o' && c0 != 'O')
            {
                continue;
            }

            char c1 = svg[i + 1];
            if (c1 != 'n' && c1 != 'N')
            {
                continue;
            }

            // Require a non-identifier boundary immediately before "on" so benign attributes like version="1.1" pass.
            if (i > 0)
            {
                char prev = svg[i - 1];
                if (IsAsciiIdentChar(prev))
                {
                    continue;
                }
            }

            int j = i + 2;
            while (j < svg.Length && IsAsciiLetter(svg[j]))
            {
                j++;
            }

            if (j == i + 2)
            {
                continue;
            }

            while (j < svg.Length && char.IsWhiteSpace(svg[j]))
            {
                j++;
            }

            if (j < svg.Length && svg[j] == '=')
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsAsciiLetter(char c) =>
        (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');

    private static bool IsAsciiIdentChar(char c) =>
        IsAsciiLetter(c) || (c >= '0' && c <= '9') || c == '-' || c == '_' || c == ':';

    /// <summary>Clears all registered asset packages and overrides (intended for isolated test harnesses).</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public static void ResetForTests()
    {
        lock (s_lock)
        {
            s_byPackageId.Clear();
            s_byAssembly.Clear();
            s_defaultPackageId = null;
            s_defaultPackageIdUtf8 = Array.Empty<byte>();
            s_customUrlResolver = null;
        }
    }
}
