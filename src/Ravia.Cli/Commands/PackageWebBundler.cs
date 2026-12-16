using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ravia.Cli.Commands;

internal sealed record PackageWebBundleOptions(
    string SourceWwwrootDir,
    string OutputDirectory,
    string AppName,
    string BaseHref,
    bool Precompress,
    bool EnablePwa,
    string PwaName,
    string PwaShortName,
    string PwaThemeColor,
    string PwaBackgroundColor,
    bool CoopCoepEnabled,
    string CoepPolicy,
    IReadOnlyList<string> HostPresets);

internal sealed record PackageWebBundleResult(
    IReadOnlyList<PackageWebAssetEntry> Assets,
    IReadOnlyList<string> GeneratedConfigFiles,
    long TotalRawBytes,
    long TotalGzipBytes,
    long TotalBrotliBytes,
    string ManifestPath,
    string? ServiceWorkerCacheName,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Deterministic static-site bundler for <c>ravia package web</c>.
/// Executes all HTML/PWA/host-config mutations strictly BEFORE Brotli/Gzip sidecar generation so
/// precompressed <c>index.html.br</c>/<c>.gz</c> are never stale.
/// </summary>
internal static partial class PackageWebBundler
{
    private const int MinCompressBytes = 256;
    private static readonly UTF8Encoding s_utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly HashSet<string> AlreadyCompressedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".br", ".gz", ".png", ".jpg", ".jpeg", ".webp", ".avif", ".gif", ".woff2", ".mp4", ".webm", ".ogg", ".zip",
    };

    [GeneratedRegex(@"<base\s+href\s*=\s*""[^""]*""\s*/?>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BaseHrefTagRegex();

    public static PackageWebBundleResult Bundle(PackageWebBundleOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        string srcRoot = Path.GetFullPath(options.SourceWwwrootDir);
        string outRoot = Path.GetFullPath(options.OutputDirectory);
        var warnings = new List<string>();

        string frameworkDir = Path.Combine(srcRoot, "_framework");
        if (!Directory.Exists(frameworkDir))
        {
            throw new InvalidOperationException($"Published WebAssembly wwwroot '{srcRoot}' is missing '_framework/'.");
        }

        string stagingDir = Path.Combine(Path.GetTempPath(), $"ravia-web-stage-{Guid.NewGuid():N}");
        Directory.CreateDirectory(stagingDir);
        try
        {
            // Step 1: Copy published wwwroot with path-confinement guard.
            CopyTreeConfined(srcRoot, stagingDir);

            // Step 2: Rewrite <base href> in index.html & purge stale precompressed sidecars.
            string indexPath = Path.Combine(stagingDir, "index.html");
            if (File.Exists(indexPath))
            {
                string originalHtml = File.ReadAllText(indexPath);
                string rewrittenHtml = ApplyBaseHref(originalHtml, options.BaseHref);
                if (!string.Equals(rewrittenHtml, originalHtml, StringComparison.Ordinal))
                {
                    File.WriteAllText(indexPath, rewrittenHtml, s_utf8NoBom);
                    DeleteSidecars(indexPath);
                }
            }
            else
            {
                warnings.Add("Published wwwroot does not contain 'index.html'; skipped <base href> and PWA HTML wiring.");
            }

            // Step 3: Opt-in --pwa (manifest.webmanifest + deterministic SHA-256 sw.js + index.html injection).
            string? swCacheName = null;
            if (options.EnablePwa)
            {
                swCacheName = EmitPwaArtifacts(stagingDir, options, indexPath);
            }

            // Step 4: Emit static host configuration presets (_headers, _redirects, vercel.json, staticwebapp.config.json, nginx).
            List<string> generatedConfigs = PackageWebHostPresets.WritePresets(
                stagingDir,
                options.HostPresets,
                options.BaseHref,
                options.CoopCoepEnabled,
                options.CoepPolicy);

            // Step 5 (STRICTLY AFTER ALL MUTATIONS): Verify/generate Brotli (.br) & Gzip (.gz) sidecars,
            // or strip pre-existing sidecars when --no-compress was requested.
            if (options.Precompress)
            {
                EnsurePrecompressedSidecars(stagingDir);
            }
            else
            {
                RemoveAllPrecompressedSidecars(stagingDir);
            }

            // Step 6: Build deterministic sorted asset inventory & write ravia-web-manifest.json.
            List<PackageWebAssetEntry> assets = BuildSortedAssetInventory(stagingDir, out long totalRaw, out long totalGzip, out long totalBrotli);
            string manifestStagingPath = Path.Combine(stagingDir, "ravia-web-manifest.json");
            WriteManifestJson(manifestStagingPath, options, swCacheName, assets, totalRaw, totalGzip, totalBrotli);

            // Step 7: Commit staging directory cleanly into output directory.
            CommitStagingDirectory(stagingDir, outRoot);

            return new PackageWebBundleResult(
                Assets: assets,
                GeneratedConfigFiles: generatedConfigs,
                TotalRawBytes: totalRaw,
                TotalGzipBytes: totalGzip,
                TotalBrotliBytes: totalBrotli,
                ManifestPath: Path.Combine(outRoot, "ravia-web-manifest.json"),
                ServiceWorkerCacheName: swCacheName,
                Warnings: warnings);
        }
        finally
        {
            if (Directory.Exists(stagingDir))
            {
                try
                {
                    Directory.Delete(stagingDir, recursive: true);
                }
                catch
                {
                    // Best-effort temp cleanup.
                }
            }
        }
    }

    internal static string ApplyBaseHref(string html, string baseHref)
    {
        string escapedHref = baseHref.Replace("\"", "&quot;", StringComparison.Ordinal);
        string tag = $"<base href=\"{escapedHref}\" />";
        if (BaseHrefTagRegex().IsMatch(html))
        {
            return BaseHrefTagRegex().Replace(html, tag, count: 1);
        }

        int headIdx = html.IndexOf("<head>", StringComparison.OrdinalIgnoreCase);
        if (headIdx >= 0)
        {
            return html.Insert(headIdx + "<head>".Length, "\n    " + tag);
        }

        return html;
    }

    private static string EmitPwaArtifacts(string stagingDir, PackageWebBundleOptions options, string indexPath)
    {
        string manifestPath = Path.Combine(stagingDir, "manifest.webmanifest");
        List<string> discoveredIcons = DiscoverPwaIcons(stagingDir);
        string webManifestJson = BuildWebManifestJson(options, discoveredIcons);
        File.WriteAllText(manifestPath, webManifestJson, s_utf8NoBom);
        DeleteSidecars(manifestPath);

        // Inject <link rel="manifest"> and baseURI-aware SW registration into index.html BEFORE computing precache hash.
        if (File.Exists(indexPath))
        {
            string html = File.ReadAllText(indexPath);
            string updated = InjectPwaIntoIndexHtml(html, options.PwaThemeColor);
            if (!string.Equals(updated, html, StringComparison.Ordinal))
            {
                File.WriteAllText(indexPath, updated, s_utf8NoBom);
                DeleteSidecars(indexPath);
            }
        }

        // Compute deterministic sorted precache list & SHA-256 cache name.
        List<string> precacheRelPaths = Directory.EnumerateFiles(stagingDir, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(stagingDir, f).Replace('\\', '/'))
            .Where(static rel => !IsExcludedFromPrecache(rel))
            .OrderBy(static rel => rel, StringComparer.Ordinal)
            .ToList();

        using var hashInput = new MemoryStream(4096);
        for (int i = 0; i < precacheRelPaths.Count; i++)
        {
            string rel = precacheRelPaths[i];
            byte[] pathBytes = s_utf8NoBom.GetBytes(rel + "\n");
            hashInput.Write(pathBytes, 0, pathBytes.Length);
            byte[] fileHash = SHA256.HashData(File.ReadAllBytes(Path.Combine(stagingDir, rel.Replace('/', Path.DirectorySeparatorChar))));
            hashInput.Write(fileHash, 0, fileHash.Length);
        }

        string digestHex = Convert.ToHexStringLower(SHA256.HashData(hashInput.ToArray()));
        string cacheName = "ravia-precache-" + digestHex[..12];

        string swPath = Path.Combine(stagingDir, "sw.js");
        File.WriteAllText(swPath, BuildServiceWorkerJs(cacheName, precacheRelPaths), s_utf8NoBom);
        DeleteSidecars(swPath);
        return cacheName;
    }

    private static string InjectPwaIntoIndexHtml(string html, string themeColor)
    {
        string result = html;
        if (!result.Contains("manifest.webmanifest", StringComparison.OrdinalIgnoreCase))
        {
            int headClose = result.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
            if (headClose >= 0)
            {
                string escapedColor = themeColor.Replace("\"", "&quot;", StringComparison.Ordinal);
                string pwaHead =
                    $"    <link rel=\"manifest\" href=\"manifest.webmanifest\" />\n" +
                    $"    <meta name=\"theme-color\" content=\"{escapedColor}\" />\n";
                result = result.Insert(headClose, pwaHead);
            }
        }

        if (!result.Contains("serviceWorker.register", StringComparison.Ordinal))
        {
            int bodyClose = result.IndexOf("</body>", StringComparison.OrdinalIgnoreCase);
            if (bodyClose >= 0)
            {
                const string swReg =
                    "    <script>if ('serviceWorker' in navigator) { window.addEventListener('load', () => { navigator.serviceWorker.register(new URL('sw.js', document.baseURI)).catch(() => {}); }); }</script>\n";
                result = result.Insert(bodyClose, swReg);
            }
        }

        return result;
    }

    private static string BuildWebManifestJson(PackageWebBundleOptions options, IReadOnlyList<string> icons)
    {
        using var ms = new MemoryStream(512);
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteString("name", options.PwaName);
            w.WriteString("short_name", options.PwaShortName);
            w.WriteString("start_url", "./");
            w.WriteString("scope", "./");
            w.WriteString("display", "standalone");
            w.WriteString("theme_color", options.PwaThemeColor);
            w.WriteString("background_color", options.PwaBackgroundColor);
            w.WriteStartArray("icons");
            for (int i = 0; i < icons.Count; i++)
            {
                string icon = icons[i];
                bool isSvg = icon.EndsWith(".svg", StringComparison.OrdinalIgnoreCase);
                w.WriteStartObject();
                w.WriteString("src", "./" + icon);
                w.WriteString("sizes", isSvg ? "any" : "512x512");
                w.WriteString("type", isSvg ? "image/svg+xml" : "image/png");
                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(ms.ToArray()) + "\n";
    }

    private static string BuildServiceWorkerJs(string cacheName, IReadOnlyList<string> precacheRelPaths)
    {
        var sb = new StringBuilder(1024);
        sb.Append("// Generated by ravia package web --pwa\n");
        sb.Append("const CACHE_NAME = '").Append(cacheName).Append("';\n");
        sb.Append("const PRECACHE_PATHS = [\n");
        for (int i = 0; i < precacheRelPaths.Count; i++)
        {
            string escaped = precacheRelPaths[i].Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal);
            sb.Append("  '").Append(escaped).Append("',\n");
        }

        sb.Append("];\n\n");
        sb.Append("""
self.addEventListener('install', (event) => {
  event.waitUntil(
    caches.open(CACHE_NAME).then((cache) => {
      const base = self.registration.scope;
      return cache.addAll(PRECACHE_PATHS.map((p) => new URL(p, base).toString()));
    }).then(() => self.skipWaiting())
  );
});

self.addEventListener('activate', (event) => {
  event.waitUntil(
    caches.keys().then((keys) =>
      Promise.all(keys.filter((k) => k.startsWith('ravia-precache-') && k !== CACHE_NAME).map((k) => caches.delete(k)))
    ).then(() => self.clients.claim())
  );
});

self.addEventListener('fetch', (event) => {
  const req = event.request;
  if (req.method !== 'GET') return;
  const url = new URL(req.url);
  if (url.origin !== self.location.origin) return;

  if (req.mode === 'navigate') {
    event.respondWith(
      fetch(req).catch(() => caches.match(new URL('index.html', self.registration.scope).toString()))
    );
    return;
  }

  event.respondWith(
    caches.match(req).then((hit) => hit || fetch(req))
  );
});
""");
        return sb.ToString();
    }

    private static void RemoveAllPrecompressedSidecars(string stagingDir)
    {
        foreach (string file in Directory.EnumerateFiles(stagingDir, "*", SearchOption.AllDirectories))
        {
            if (file.EndsWith(".br", StringComparison.OrdinalIgnoreCase) ||
                file.EndsWith(".gz", StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(file);
            }
        }
    }

    private static void EnsurePrecompressedSidecars(string stagingDir)
    {
        string[] files = Directory.GetFiles(stagingDir, "*", SearchOption.AllDirectories);
        Array.Sort(files, StringComparer.Ordinal);
        for (int i = 0; i < files.Length; i++)
        {
            string file = files[i];
            string rel = Path.GetRelativePath(stagingDir, file).Replace('\\', '/');
            if (!ShouldPrecompress(file, rel))
            {
                continue;
            }

            byte[] raw = File.ReadAllBytes(file);
            if (raw.Length < MinCompressBytes)
            {
                continue;
            }

            DateTime srcWriteUtc = File.GetLastWriteTimeUtc(file);
            string brPath = file + ".br";
            if (!File.Exists(brPath) || File.GetLastWriteTimeUtc(brPath) < srcWriteUtc)
            {
                using FileStream brFs = File.Create(brPath);
                using var br = new BrotliStream(brFs, CompressionLevel.SmallestSize, leaveOpen: false);
                br.Write(raw, 0, raw.Length);
            }

            string gzPath = file + ".gz";
            if (!File.Exists(gzPath) || File.GetLastWriteTimeUtc(gzPath) < srcWriteUtc)
            {
                using FileStream gzFs = File.Create(gzPath);
                using var gz = new GZipStream(gzFs, CompressionLevel.SmallestSize, leaveOpen: false);
                gz.Write(raw, 0, raw.Length);
            }
        }
    }

    private static List<PackageWebAssetEntry> BuildSortedAssetInventory(
        string stagingDir,
        out long totalRaw,
        out long totalGzip,
        out long totalBrotli)
    {
        totalRaw = 0;
        totalGzip = 0;
        totalBrotli = 0;

        var list = new List<PackageWebAssetEntry>();
        string[] allFiles = Directory.GetFiles(stagingDir, "*", SearchOption.AllDirectories);
        Array.Sort(allFiles, StringComparer.Ordinal);
        for (int i = 0; i < allFiles.Length; i++)
        {
            string full = allFiles[i];
            string rel = Path.GetRelativePath(stagingDir, full).Replace('\\', '/');
            if (rel.EndsWith(".br", StringComparison.OrdinalIgnoreCase) ||
                rel.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(rel, "ravia-web-manifest.json", StringComparison.OrdinalIgnoreCase) ||
                PackageWebHostPresets.HostConfigFileNames.Contains(rel))
            {
                continue;
            }

            byte[] bytes = File.ReadAllBytes(full);
            long rawLen = bytes.LongLength;
            long? gzLen = File.Exists(full + ".gz") ? new FileInfo(full + ".gz").Length : null;
            long? brLen = File.Exists(full + ".br") ? new FileInfo(full + ".br").Length : null;
            string sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
            string category = AnalyzeSizeWebAnalyzer.ClassifyWebAsset(rel, appAssemblyName: null);

            totalRaw += rawLen;
            totalGzip += gzLen ?? rawLen;
            totalBrotli += brLen ?? rawLen;
            list.Add(new PackageWebAssetEntry(rel, category, rawLen, gzLen, brLen, sha));
        }

        return list;
    }

    private static void WriteManifestJson(
        string manifestPath,
        PackageWebBundleOptions options,
        string? swCacheName,
        IReadOnlyList<PackageWebAssetEntry> assets,
        long totalRaw,
        long totalGzip,
        long totalBrotli)
    {
        using var ms = new MemoryStream(4096);
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteString("schemaVersion", "1.0");
            w.WriteString("appName", options.AppName);
            w.WriteString("baseHref", options.BaseHref);
            w.WriteBoolean("pwaEnabled", options.EnablePwa);
            if (!string.IsNullOrEmpty(swCacheName))
            {
                w.WriteString("serviceWorkerCacheName", swCacheName);
            }

            w.WriteNumber("totalRawBytes", totalRaw);
            w.WriteNumber("totalGzipBytes", totalGzip);
            w.WriteNumber("totalBrotliBytes", totalBrotli);
            w.WriteStartArray("assets");
            for (int i = 0; i < assets.Count; i++)
            {
                PackageWebAssetEntry a = assets[i];
                w.WriteStartObject();
                w.WriteString("relativePath", a.RelativePath);
                w.WriteString("category", a.Category);
                w.WriteNumber("rawBytes", a.RawBytes);
                if (a.GzipBytes.HasValue)
                {
                    w.WriteNumber("gzipBytes", a.GzipBytes.Value);
                }

                if (a.BrotliBytes.HasValue)
                {
                    w.WriteNumber("brotliBytes", a.BrotliBytes.Value);
                }

                w.WriteString("sha256", a.Sha256);
                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteEndObject();
        }

        File.WriteAllBytes(manifestPath, ms.ToArray());
    }

    private static bool ShouldPrecompress(string fullPath, string relativePath)
    {
        string fileName = Path.GetFileName(fullPath);
        if (PackageWebHostPresets.HostConfigFileNames.Contains(fileName) ||
            string.Equals(fileName, "ravia-web-manifest.json", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string ext = Path.GetExtension(relativePath);
        return !AlreadyCompressedExtensions.Contains(ext);
    }

    private static bool IsExcludedFromPrecache(string rel)
    {
        string fileName = Path.GetFileName(rel);
        return rel.EndsWith(".br", StringComparison.OrdinalIgnoreCase) ||
            rel.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(rel, "sw.js", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(rel, "ravia-web-manifest.json", StringComparison.OrdinalIgnoreCase) ||
            PackageWebHostPresets.HostConfigFileNames.Contains(fileName);
    }

    private static List<string> DiscoverPwaIcons(string stagingDir)
    {
        var icons = new List<string>();
        foreach (string candidate in new[] { "favicon.svg", "icon-512.png", "icon-192.png", "assets/app-icon.svg" })
        {
            if (File.Exists(Path.Combine(stagingDir, candidate.Replace('/', Path.DirectorySeparatorChar))))
            {
                icons.Add(candidate);
            }
        }

        return icons;
    }

    private static void DeleteSidecars(string path)
    {
        if (File.Exists(path + ".br"))
        {
            File.Delete(path + ".br");
        }

        if (File.Exists(path + ".gz"))
        {
            File.Delete(path + ".gz");
        }
    }

    private static void CopyTreeConfined(string sourceRoot, string destRoot)
    {
        string[] files = Directory.GetFiles(sourceRoot, "*", SearchOption.AllDirectories);
        Array.Sort(files, StringComparer.Ordinal);
        for (int i = 0; i < files.Length; i++)
        {
            string srcFile = Path.GetFullPath(files[i]);
            if (!MacOsBundleBuilder.IsPathWithinBoundary(srcFile, sourceRoot))
            {
                throw new InvalidOperationException($"Source asset '{srcFile}' escapes wwwroot boundary '{sourceRoot}'.");
            }

            string rel = Path.GetRelativePath(sourceRoot, srcFile);
            string destFile = Path.GetFullPath(Path.Combine(destRoot, rel));
            if (!MacOsBundleBuilder.IsPathWithinBoundary(destFile, destRoot))
            {
                throw new InvalidOperationException($"Destination asset '{destFile}' escapes staging boundary '{destRoot}'.");
            }

            string? destDir = Path.GetDirectoryName(destFile);
            if (!string.IsNullOrEmpty(destDir))
            {
                Directory.CreateDirectory(destDir);
            }

            File.Copy(srcFile, destFile, overwrite: true);
        }
    }

    private static void CommitStagingDirectory(string stagingDir, string outputDir)
    {
        if (Directory.Exists(outputDir))
        {
            Directory.Delete(outputDir, recursive: true);
        }

        Directory.CreateDirectory(outputDir);
        CopyTreeConfined(stagingDir, outputDir);
    }
}
