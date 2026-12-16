using System.IO.Compression;
using System.Text.Json;

namespace Ravia.Cli.Commands;

/// <summary>Per-category Raw / Gzip / Brotli footprint summary emitted by <c>ravia analyze-size --web</c>.</summary>
internal sealed record AnalyzeWebSizeCategorySummary(
    string Category,
    int FileCount,
    long RawBytes,
    long GzipBytes,
    long BrotliBytes,
    double PercentageOfBrotli);

/// <summary>Single logical WebAssembly bundle contributor emitted by <c>ravia analyze-size --web</c>.</summary>
internal sealed record AnalyzeWebSizeAssetEntry(
    string RelativePath,
    string Category,
    long RawBytes,
    long GzipBytes,
    long BrotliBytes,
    bool HasPrecompressedBrotli,
    bool HasPrecompressedGzip);

/// <summary>Machine-readable output emitted by <c>ravia analyze-size --web --json</c>.</summary>
internal sealed record AnalyzeWebSizeReport(
    string SchemaVersion,
    string InputPath,
    string BundleRoot,
    long TotalRawBytes,
    long TotalGzipBytes,
    long TotalBrotliBytes,
    int AssetCount,
    bool PrecompressedBrotliPresent,
    bool PrecompressedGzipPresent,
    long? WarnBrotliBytes,
    long? MaxBrotliBytes,
    long? MaxRawBytes,
    bool BudgetExceeded,
    IReadOnlyList<AnalyzeWebSizeCategorySummary> Categories,
    IReadOnlyList<AnalyzeWebSizeAssetEntry> TopAssets,
    IReadOnlyList<string> Hints,
    IReadOnlyList<string> Warnings,
    int ExitCode);

/// <summary>
/// Analyzes published or packaged Browser WebAssembly bundles (<c>_framework/</c> + <c>_content/Ravia.Web*</c>
/// + app assets), reporting exact Raw, Gzip, and Brotli byte breakdowns, actionable size hints,
/// and CI budget enforcement.
/// </summary>
internal static class AnalyzeSizeWebAnalyzer
{
    public const long DefaultWarnBrotliKiB = 2560; // 2.5 MiB

    private const string CatRuntime = "Runtime (.NET WASM)";
    private const string CatRaviaManaged = "Managed Assemblies (Ravia)";
    private const string CatAppManaged = "Managed Assemblies (App)";
    private const string CatBclManaged = "Managed Assemblies (BCL & Dependencies)";
    private const string CatRaviaWebAssets = "Ravia Web Assets";
    private const string CatAppWebCode = "App JS / CSS / HTML";
    private const string CatFontsAndMedia = "Fonts & Media Assets";

    public static bool IsWebBundleCandidate(string rawInput)
    {
        if (string.IsNullOrWhiteSpace(rawInput))
        {
            return false;
        }

        string fullPath = Path.GetFullPath(rawInput);
        if (Directory.Exists(fullPath))
        {
            return Directory.Exists(Path.Combine(fullPath, "_framework")) ||
                Directory.Exists(Path.Combine(fullPath, "wwwroot", "_framework"));
        }

        if (File.Exists(fullPath) && fullPath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                string raw = File.ReadAllText(fullPath);
                return raw.Contains("Microsoft.NET.Sdk.WebAssembly", StringComparison.OrdinalIgnoreCase) ||
                    raw.Contains("browser-wasm", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        return false;
    }

    public static bool TryResolveWebBundleRoot(
        string rawInput,
        string configuration,
        IDoctorEnvironment env,
        out string bundleRoot,
        out string? appAssemblyName,
        out string? error)
    {
        bundleRoot = string.Empty;
        appAssemblyName = null;
        error = null;

        string fullPath = Path.GetFullPath(rawInput);

        if (Directory.Exists(fullPath))
        {
            if (Directory.Exists(Path.Combine(fullPath, "_framework")))
            {
                bundleRoot = fullPath;
                return true;
            }

            string nestedWwwroot = Path.Combine(fullPath, "wwwroot");
            if (Directory.Exists(Path.Combine(nestedWwwroot, "_framework")))
            {
                bundleRoot = nestedWwwroot;
                return true;
            }
        }

        // Fall back to resolving a companion .Web.csproj from project / solution / workspace dir.
        if (RunProjectResolver.TryResolve(rawInput, RunTarget.Web, env, workingDirectory: null, out ResolvedRunProject? resolved, out string? resolveErr))
        {
            appAssemblyName = resolved!.AssemblyName;
            string projDir = resolved.ProjectDirectory;
            string tfm = resolved.TargetFramework ?? "net11.0";

            var probeDirs = new List<string>
            {
                Path.Combine(projDir, "dist", "web"),
                Path.Combine(projDir, "bin", configuration, tfm, "browser-wasm", "publish", "wwwroot"),
                Path.Combine(projDir, "bin", configuration, tfm, "browser-wasm", "AppBundle"),
                Path.Combine(projDir, "bin", configuration, tfm, "publish", "wwwroot"),
                Path.Combine(projDir, "bin", configuration, "publish", "wwwroot"),
            };

            // Probe <UseArtifactsOutput>true</UseArtifactsOutput> publish layout walking up to workspace root.
            string? cur = projDir;
            for (int depth = 0; depth < 5 && !string.IsNullOrWhiteSpace(cur); depth++)
            {
                string artPub = Path.Combine(cur, "artifacts", "publish", resolved.AssemblyName);
                if (Directory.Exists(artPub))
                {
                    foreach (string dir in Directory.EnumerateDirectories(artPub, "wwwroot", SearchOption.AllDirectories))
                    {
                        probeDirs.Add(dir);
                    }
                }

                cur = Directory.GetParent(cur)?.FullName;
            }

            for (int i = 0; i < probeDirs.Count; i++)
            {
                string candidate = probeDirs[i];
                if (Directory.Exists(Path.Combine(candidate, "_framework")))
                {
                    bundleRoot = candidate;
                    return true;
                }
            }

            error = $"No published WebAssembly bundle ('_framework/') found for '{resolved.AssemblyName}' ({configuration}). Run 'ravia package web --project \"{resolved.ProjectPath}\"' or 'dotnet publish \"{resolved.ProjectPath}\" -c {configuration}' first.";
            return false;
        }

        error = resolveErr ?? $"Unable to locate a WebAssembly bundle ('_framework/') at '{fullPath}'.";
        return false;
    }

    public static AnalyzeWebSizeReport Analyze(
        string inputPath,
        string bundleRoot,
        string? appAssemblyName,
        int topCount,
        long? warnBrotliKiB,
        long? maxBrotliKiB,
        long? maxRawKiB)
    {
        int effectiveTop = Math.Clamp(topCount, 1, 200);
        string rootFull = Path.GetFullPath(bundleRoot);

        var assets = new List<AnalyzeWebSizeAssetEntry>();
        var warnings = new List<string>();
        var hints = new List<string>();

        bool anyPrecompressedBr = false;
        bool anyPrecompressedGz = false;
        bool hasPdb = false;
        bool hasLargeIcu = false;
        bool hasWebGpuAssets = false;
        long uncompressedLargeAssets = 0;

        string[] files = Directory.GetFiles(rootFull, "*", SearchOption.AllDirectories);
        Array.Sort(files, StringComparer.Ordinal);

        for (int i = 0; i < files.Length; i++)
        {
            string full = files[i];
            string rel = Path.GetRelativePath(rootFull, full).Replace('\\', '/');
            if (rel.EndsWith(".br", StringComparison.OrdinalIgnoreCase) ||
                rel.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(rel, "ravia-web-manifest.json", StringComparison.OrdinalIgnoreCase) ||
                PackageWebHostPresets.HostConfigFileNames.Contains(Path.GetFileName(full)))
            {
                continue;
            }

            byte[] raw = File.ReadAllBytes(full);
            long rawBytes = raw.LongLength;

            string brPath = full + ".br";
            string gzPath = full + ".gz";
            bool hasBr = File.Exists(brPath);
            bool hasGz = File.Exists(gzPath);
            if (hasBr) anyPrecompressedBr = true;
            if (hasGz) anyPrecompressedGz = true;

            long brBytes = hasBr ? new FileInfo(brPath).Length : ComputeBrotliSize(raw);
            long gzBytes = hasGz ? new FileInfo(gzPath).Length : ComputeGzipSize(raw);

            string category = ClassifyWebAsset(rel, appAssemblyName);
            assets.Add(new AnalyzeWebSizeAssetEntry(rel, category, rawBytes, gzBytes, brBytes, hasBr, hasGz));

            if (rel.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)) hasPdb = true;
            if (Path.GetFileName(rel).StartsWith("icudt", StringComparison.OrdinalIgnoreCase) && rawBytes >= 256 * 1024) hasLargeIcu = true;
            if (rel.StartsWith("_content/Ravia.WebGpu/", StringComparison.OrdinalIgnoreCase)) hasWebGpuAssets = true;
            if (!hasBr && rawBytes >= 16 * 1024 && !rel.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && !rel.EndsWith(".woff2", StringComparison.OrdinalIgnoreCase))
            {
                uncompressedLargeAssets++;
            }
        }

        long totalRaw = assets.Sum(static a => a.RawBytes);
        long totalGzip = assets.Sum(static a => a.GzipBytes);
        long totalBrotli = assets.Sum(static a => a.BrotliBytes);

        List<AnalyzeWebSizeCategorySummary> categories = assets
            .GroupBy(static a => a.Category, StringComparer.Ordinal)
            .Select(g =>
            {
                long br = g.Sum(static x => x.BrotliBytes);
                double pct = totalBrotli > 0 ? Math.Round(br * 100.0 / totalBrotli, 1) : 0.0;
                return new AnalyzeWebSizeCategorySummary(
                    Category: g.Key,
                    FileCount: g.Count(),
                    RawBytes: g.Sum(static x => x.RawBytes),
                    GzipBytes: g.Sum(static x => x.GzipBytes),
                    BrotliBytes: br,
                    PercentageOfBrotli: pct);
            })
            .OrderByDescending(static c => c.BrotliBytes)
            .ThenBy(static c => c.Category, StringComparer.Ordinal)
            .ToList();

        List<AnalyzeWebSizeAssetEntry> topAssets = assets
            .OrderByDescending(static a => a.BrotliBytes)
            .ThenByDescending(static a => a.RawBytes)
            .ThenBy(static a => a.RelativePath, StringComparer.Ordinal)
            .Take(effectiveTop)
            .ToList();

        if (!anyPrecompressedBr || uncompressedLargeAssets > 0)
        {
            hints.Add("Precompressed .br/.gz sidecars are missing; run 'ravia package web' so static hosts serve Brotli/Gzip directly.");
        }

        if (hasPdb)
        {
            hints.Add("Debug symbol (.pdb) files were detected in the bundle; publish with '-c Release' and '<DebugType>none</DebugType>' for production.");
        }

        if (hasLargeIcu)
        {
            hints.Add("Large ICU globalization data (icudt*.dat) detected; if full locale tables are not needed, set '<InvariantGlobalization>true</InvariantGlobalization>' to reduce WASM transfer size.");
        }

        if (hasWebGpuAssets)
        {
            hints.Add("Ravia.WebGpu assets are included; if this app targets Semantic HTML only, set '<RaviaWebRenderer>html</RaviaWebRenderer>' and remove Ravia.WebGpu.");
        }

        long? warnBrotliBytes = warnBrotliKiB.HasValue ? warnBrotliKiB.Value * 1024L : null;
        long? maxBrotliBytes = maxBrotliKiB.HasValue ? maxBrotliKiB.Value * 1024L : null;
        long? maxRawBytes = maxRawKiB.HasValue ? maxRawKiB.Value * 1024L : null;

        bool budgetExceeded = false;
        if (warnBrotliBytes.HasValue && totalBrotli > warnBrotliBytes.Value)
        {
            warnings.Add($"Total Brotli transfer size ({FormatBytes(totalBrotli)}) exceeds warning threshold ({FormatBytes(warnBrotliBytes.Value)}).");
        }

        if (maxBrotliBytes.HasValue && totalBrotli > maxBrotliBytes.Value)
        {
            budgetExceeded = true;
            warnings.Add($"BUDGET EXCEEDED: Total Brotli transfer size ({FormatBytes(totalBrotli)}) exceeds --max-brotli-kb ({FormatBytes(maxBrotliBytes.Value)}).");
        }

        if (maxRawBytes.HasValue && totalRaw > maxRawBytes.Value)
        {
            budgetExceeded = true;
            warnings.Add($"BUDGET EXCEEDED: Total raw bundle size ({FormatBytes(totalRaw)}) exceeds --max-raw-kb ({FormatBytes(maxRawBytes.Value)}).");
        }

        return new AnalyzeWebSizeReport(
            SchemaVersion: "1.0",
            InputPath: Path.GetFullPath(inputPath),
            BundleRoot: rootFull,
            TotalRawBytes: totalRaw,
            TotalGzipBytes: totalGzip,
            TotalBrotliBytes: totalBrotli,
            AssetCount: assets.Count,
            PrecompressedBrotliPresent: anyPrecompressedBr,
            PrecompressedGzipPresent: anyPrecompressedGz,
            WarnBrotliBytes: warnBrotliBytes,
            MaxBrotliBytes: maxBrotliBytes,
            MaxRawBytes: maxRawBytes,
            BudgetExceeded: budgetExceeded,
            Categories: categories,
            TopAssets: topAssets,
            Hints: hints,
            Warnings: warnings,
            ExitCode: budgetExceeded ? 1 : 0);
    }

    internal static string ClassifyWebAsset(string relativePath, string? appAssemblyName)
    {
        string rel = relativePath.Replace('\\', '/').TrimStart('/');
        string fileName = Path.GetFileName(rel);

        if (rel.StartsWith("_framework/", StringComparison.OrdinalIgnoreCase))
        {
            if (fileName.StartsWith("dotnet", StringComparison.OrdinalIgnoreCase) ||
                fileName.StartsWith("icudt", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(fileName, "blazor.boot.json", StringComparison.OrdinalIgnoreCase))
            {
                return CatRuntime;
            }

            if (fileName.StartsWith("Ravia", StringComparison.OrdinalIgnoreCase))
            {
                return CatRaviaManaged;
            }

            if (!string.IsNullOrWhiteSpace(appAssemblyName) &&
                fileName.StartsWith(appAssemblyName, StringComparison.OrdinalIgnoreCase))
            {
                return CatAppManaged;
            }

            if (fileName.StartsWith("System.", StringComparison.OrdinalIgnoreCase) ||
                fileName.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase) ||
                fileName.Equals("netstandard.wasm", StringComparison.OrdinalIgnoreCase) ||
                fileName.Equals("mscorlib.wasm", StringComparison.OrdinalIgnoreCase))
            {
                return CatBclManaged;
            }

            string ext = Path.GetExtension(fileName);
            if (ext.Equals(".wasm", StringComparison.OrdinalIgnoreCase) ||
                ext.Equals(".dll", StringComparison.OrdinalIgnoreCase) ||
                ext.Equals(".pdb", StringComparison.OrdinalIgnoreCase))
            {
                return appAssemblyName is null ? CatBclManaged : CatAppManaged;
            }

            return CatRuntime;
        }

        if (rel.StartsWith("_content/Ravia.", StringComparison.OrdinalIgnoreCase))
        {
            return CatRaviaWebAssets;
        }

        string fileExt = Path.GetExtension(fileName).ToLowerInvariant();
        if (fileExt is ".html" or ".js" or ".mjs" or ".css" or ".webmanifest" or ".json")
        {
            return CatAppWebCode;
        }

        return CatFontsAndMedia;
    }

    public static async Task WriteHumanReportAsync(TextWriter stdout, AnalyzeWebSizeReport report)
    {
        await stdout.WriteLineAsync($"Ravia WebAssembly Size Analysis — {report.BundleRoot}").ConfigureAwait(false);
        await stdout.WriteLineAsync($"  Files:       {report.AssetCount} logical assets (precompressed .br={report.PrecompressedBrotliPresent}, .gz={report.PrecompressedGzipPresent})").ConfigureAwait(false);
        await stdout.WriteLineAsync($"  Raw Size:    {FormatBytes(report.TotalRawBytes)} ({report.TotalRawBytes:N0} bytes)").ConfigureAwait(false);
        await stdout.WriteLineAsync($"  Gzip Size:   {FormatBytes(report.TotalGzipBytes)} ({report.TotalGzipBytes:N0} bytes)").ConfigureAwait(false);
        await stdout.WriteLineAsync($"  Brotli Size: {FormatBytes(report.TotalBrotliBytes)} ({report.TotalBrotliBytes:N0} bytes)").ConfigureAwait(false);

        if (report.Categories.Count > 0)
        {
            await stdout.WriteLineAsync().ConfigureAwait(false);
            await stdout.WriteLineAsync("Category Breakdown (by Brotli transfer size):").ConfigureAwait(false);
            foreach (AnalyzeWebSizeCategorySummary c in report.Categories)
            {
                await stdout.WriteLineAsync($"  {c.Category,-38} raw={FormatBytes(c.RawBytes),10}  gz={FormatBytes(c.GzipBytes),10}  br={FormatBytes(c.BrotliBytes),10} ({c.PercentageOfBrotli,5:F1}%) [{c.FileCount}]").ConfigureAwait(false);
            }
        }

        if (report.TopAssets.Count > 0)
        {
            await stdout.WriteLineAsync().ConfigureAwait(false);
            await stdout.WriteLineAsync($"Top {report.TopAssets.Count} Contributors:").ConfigureAwait(false);
            foreach (AnalyzeWebSizeAssetEntry a in report.TopAssets)
            {
                await stdout.WriteLineAsync($"  br={FormatBytes(a.BrotliBytes),10}  raw={FormatBytes(a.RawBytes),10}  {a.RelativePath}").ConfigureAwait(false);
            }
        }

        if (report.Hints.Count > 0)
        {
            await stdout.WriteLineAsync().ConfigureAwait(false);
            await stdout.WriteLineAsync("Web Size-Reduction Hints:").ConfigureAwait(false);
            foreach (string hint in report.Hints)
            {
                await stdout.WriteLineAsync($"  - {hint}").ConfigureAwait(false);
            }
        }

        if (report.Warnings.Count > 0)
        {
            await stdout.WriteLineAsync().ConfigureAwait(false);
            foreach (string w in report.Warnings)
            {
                await stdout.WriteLineAsync($"  [!] {w}").ConfigureAwait(false);
            }
        }
    }

    public static async Task WriteJsonReportAsync(TextWriter stdout, AnalyzeWebSizeReport report)
    {
        string json = JsonSerializer.Serialize(report, RaviaCliJsonContext.Default.AnalyzeWebSizeReport);
        await stdout.WriteLineAsync(json).ConfigureAwait(false);
    }

    private static long ComputeBrotliSize(byte[] raw)
    {
        if (raw.Length == 0) return 0L;
        using var ms = new MemoryStream(raw.Length / 2 + 64);
        using (var br = new BrotliStream(ms, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            br.Write(raw, 0, raw.Length);
        }

        return ms.Length;
    }

    private static long ComputeGzipSize(byte[] raw)
    {
        if (raw.Length == 0) return 0L;
        using var ms = new MemoryStream(raw.Length / 2 + 64);
        using (var gz = new GZipStream(ms, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            gz.Write(raw, 0, raw.Length);
        }

        return ms.Length;
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024L) return $"{bytes} B";
        if (bytes < 1024L * 1024L) return $"{bytes / 1024.0:F1} KiB";
        return $"{bytes / (1024.0 * 1024.0):F2} MiB";
    }
}
