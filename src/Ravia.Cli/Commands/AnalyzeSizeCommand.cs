using System.Globalization;
using System.Text.Json;
using Ravia.Diagnostics;

namespace Ravia.Cli.Commands;

/// <summary>
/// Implements <c>ravia analyze-size &lt;binary-or-app-or-csproj&gt;</c> reporting exact Mach-O section
/// footprints, clamped symbol attributions, <c>.mstat</c> metadata, bundle assets, and size hints.
/// </summary>
internal static class AnalyzeSizeCommand
{
    public static async Task<int> RunAsync(
        IReadOnlyList<string> args,
        TextWriter stdout,
        TextWriter stderr,
        IProcessCommandRunner runner,
        CancellationToken ct)
    {
        if (args.Count == 0 || args[0] is "-h" or "--help")
        {
            WriteHelp(stdout);
            return 0;
        }

        string? inputPath = null;
        string? mstatPath = null;
        string configuration = "Release";
        string? rid = null;
        int topCount = 20;
        bool asJson = false;

        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--json":
                    asJson = true;
                    break;
                case "--top" when i + 1 < args.Count:
                    if (!int.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out topCount) || topCount <= 0)
                    {
                        await stderr.WriteLineAsync("Invalid --top value (expected positive integer).").ConfigureAwait(false);
                        return 2;
                    }
                    break;
                case "--mstat" when i + 1 < args.Count:
                    mstatPath = args[++i];
                    break;
                case "--configuration" or "-c" when i + 1 < args.Count:
                    configuration = args[++i];
                    break;
                case "--rid" or "-r" when i + 1 < args.Count:
                    rid = args[++i];
                    break;
                case "-h" or "--help":
                    WriteHelp(stdout);
                    return 0;
                default:
                    if (args[i].StartsWith("-", StringComparison.Ordinal))
                    {
                        await stderr.WriteLineAsync($"Unknown option '{args[i]}' for 'ravia analyze-size'.").ConfigureAwait(false);
                        return 2;
                    }

                    if (inputPath is not null)
                    {
                        await stderr.WriteLineAsync($"Unexpected extra argument '{args[i]}'.").ConfigureAwait(false);
                        return 2;
                    }

                    inputPath = args[i];
                    break;
            }
        }

        if (string.IsNullOrWhiteSpace(inputPath))
        {
            await stderr.WriteLineAsync("Missing target path. Run 'ravia analyze-size --help' for usage.").ConfigureAwait(false);
            return 2;
        }

        if (!TryResolveTargetBinary(inputPath, configuration, rid, out string binaryPath, out string? bundleRoot, out string? resolveError))
        {
            await stderr.WriteLineAsync(resolveError ?? $"Unable to locate binary for '{inputPath}'.").ConfigureAwait(false);
            return 1;
        }

        AnalyzeSizeReport report = await AnalyzeSizeAnalyzer.AnalyzeAsync(
            Path.GetFullPath(inputPath),
            binaryPath,
            bundleRoot,
            mstatPath,
            topCount,
            runner,
            ct).ConfigureAwait(false);

        if (asJson)
        {
            string json = JsonSerializer.Serialize(report, RaviaCliJsonContext.Default.AnalyzeSizeReport);
            await stdout.WriteLineAsync(json).ConfigureAwait(false);
            return 0;
        }

        await WriteHumanReportAsync(stdout, report).ConfigureAwait(false);
        return 0;
    }

    internal static bool TryResolveTargetBinary(
        string rawInput,
        string configuration,
        string? rid,
        out string binaryPath,
        out string? bundleRoot,
        out string? error)
    {
        binaryPath = string.Empty;
        bundleRoot = null;
        error = null;

        string fullPath = Path.GetFullPath(rawInput);

        if (Directory.Exists(fullPath))
        {
            bundleRoot = fullPath;
            // macOS .app bundle layout: Contents/MacOS/<Executable>
            string macOsDir = Path.Combine(fullPath, "Contents", "MacOS");
            if (Directory.Exists(macOsDir))
            {
                string? exe = FindPrimaryExecutableInDir(macOsDir);
                if (exe is not null)
                {
                    binaryPath = exe;
                    return true;
                }
            }

            string? pubExe = FindPrimaryExecutableInDir(fullPath);
            if (pubExe is not null)
            {
                binaryPath = pubExe;
                return true;
            }

            error = $"No executable binary found inside directory '{fullPath}'.";
            return false;
        }

        if (!File.Exists(fullPath))
        {
            error = $"Target path not found: '{fullPath}'.";
            return false;
        }

        if (fullPath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
        {
            string projDir = Path.GetDirectoryName(fullPath) ?? ".";
            string asmName = Path.GetFileNameWithoutExtension(fullPath);
            var probeDirs = new List<string>();
            if (!string.IsNullOrWhiteSpace(rid))
            {
                probeDirs.Add(Path.Combine(projDir, "bin", configuration, "net11.0", rid, "publish"));
            }

            probeDirs.Add(Path.Combine(projDir, "bin", configuration, "aot-publish"));
            string cfgBin = Path.Combine(projDir, "bin", configuration);
            if (Directory.Exists(cfgBin))
            {
                string[] publishDirs = Directory.GetDirectories(cfgBin, "publish", SearchOption.AllDirectories);
                Array.Sort(publishDirs, StringComparer.Ordinal);
                probeDirs.AddRange(publishDirs);
            }

            for (int i = 0; i < probeDirs.Count; i++)
            {
                string dir = probeDirs[i];
                if (!Directory.Exists(dir)) continue;

                string direct = Path.Combine(dir, asmName);
                string directExe = Path.Combine(dir, asmName + ".exe");
                if (File.Exists(direct))
                {
                    binaryPath = direct;
                    bundleRoot = dir;
                    return true;
                }

                if (File.Exists(directExe))
                {
                    binaryPath = directExe;
                    bundleRoot = dir;
                    return true;
                }

                string? fallback = FindPrimaryExecutableInDir(dir);
                if (fallback is not null)
                {
                    binaryPath = fallback;
                    bundleRoot = dir;
                    return true;
                }
            }

            error = $"No published NativeAOT binary found for '{asmName}' ({configuration}). Run 'dotnet publish -c {configuration} -p:PublishAot=true' first.";
            return false;
        }

        binaryPath = fullPath;
        return true;
    }

    private static string? FindPrimaryExecutableInDir(string dir)
    {
        string[] files = Directory.GetFiles(dir, "*", SearchOption.TopDirectoryOnly);
        string? best = null;
        long bestLen = -1L;
        for (int i = 0; i < files.Length; i++)
        {
            string f = files[i];
            string ext = Path.GetExtension(f).ToLowerInvariant();
            if (ext is ".dylib" or ".so" or ".a" or ".pdb" or ".dsym" or ".mstat" or ".json" or ".plist" or ".xml" or ".txt" or ".dbg")
            {
                continue;
            }

            long len = new FileInfo(f).Length;
            if (len > bestLen)
            {
                bestLen = len;
                best = f;
            }
        }

        return best;
    }

    private static async Task WriteHumanReportAsync(TextWriter stdout, AnalyzeSizeReport report)
    {
        await stdout.WriteLineAsync($"Ravia Binary Size Analysis — {Path.GetFileName(report.BinaryPath)}").ConfigureAwait(false);
        await stdout.WriteLineAsync($"  Format:      {report.Format}{(report.IsStripped ? " [stripped]" : string.Empty)}").ConfigureAwait(false);
        await stdout.WriteLineAsync($"  Binary Size: {FormatBytes(report.BinarySizeBytes)} ({report.BinarySizeBytes:N0} bytes)").ConfigureAwait(false);
        if (report.TotalBundleSizeBytes > report.BinarySizeBytes)
        {
            await stdout.WriteLineAsync($"  Bundle Size: {FormatBytes(report.TotalBundleSizeBytes)} ({report.BundleAssets.Count} files)").ConfigureAwait(false);
        }

        if (report.Sections.Count > 0)
        {
            await stdout.WriteLineAsync().ConfigureAwait(false);
            await stdout.WriteLineAsync("Top Sections:").ConfigureAwait(false);
            foreach (AnalyzeSizeSectionEntry s in report.Sections.OrderByDescending(static x => x.SizeBytes).Take(10))
            {
                await stdout.WriteLineAsync($"  {s.SegmentName,-14} {s.SectionName,-18} {FormatBytes(s.SizeBytes),12}").ConfigureAwait(false);
            }
        }

        if (report.Buckets.Count > 0)
        {
            await stdout.WriteLineAsync().ConfigureAwait(false);
            await stdout.WriteLineAsync("Attribution Buckets:").ConfigureAwait(false);
            foreach (AnalyzeSizeBucketSummary b in report.Buckets)
            {
                await stdout.WriteLineAsync($"  {b.Bucket,-30} {FormatBytes(b.SizeBytes),12} ({b.Percentage,5:F1}%)  [{b.SymbolCount} syms]").ConfigureAwait(false);
            }
        }

        if (report.TopSymbols.Count > 0)
        {
            await stdout.WriteLineAsync().ConfigureAwait(false);
            await stdout.WriteLineAsync($"Top {report.TopSymbols.Count} Symbols:").ConfigureAwait(false);
            foreach (AnalyzeSizeSymbolEntry sym in report.TopSymbols)
            {
                await stdout.WriteLineAsync($"  {FormatBytes(sym.SizeBytes),10}  [{sym.Bucket}]  {sym.Name}").ConfigureAwait(false);
            }
        }

        if (report.Mstat is not null)
        {
            await stdout.WriteLineAsync().ConfigureAwait(false);
            await stdout.WriteLineAsync($"Managed .mstat: {report.Mstat.TypeCount} types, {report.Mstat.MethodCount} methods, {report.Mstat.AssemblyRefCount} assembly refs").ConfigureAwait(false);
        }

        if (report.Hints.Count > 0)
        {
            await stdout.WriteLineAsync().ConfigureAwait(false);
            await stdout.WriteLineAsync("Size-Reduction Hints:").ConfigureAwait(false);
            foreach (string hint in report.Hints)
            {
                await stdout.WriteLineAsync($"  - {hint}").ConfigureAwait(false);
            }
        }
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024L) return $"{bytes} B";
        if (bytes < 1024L * 1024L) return $"{bytes / 1024.0:F1} KiB";
        return $"{bytes / (1024.0 * 1024.0):F2} MiB";
    }

    private static void WriteHelp(TextWriter stdout)
    {
        stdout.WriteLine("Usage: ravia analyze-size <binary-or-app-or-csproj> [options]");
        stdout.WriteLine();
        stdout.WriteLine("Options:");
        stdout.WriteLine("  --top <N>                 Number of largest symbols to display (default: 20)");
        stdout.WriteLine("  --mstat <path>            Optional NativeAOT .mstat metadata file");
        stdout.WriteLine("  --configuration, -c <cfg> Configuration when resolving a .csproj (default: Release)");
        stdout.WriteLine("  --rid, -r <rid>           Optional RID subfolder when resolving a .csproj");
        stdout.WriteLine("  --json                    Emit machine-readable JSON report");
    }
}
