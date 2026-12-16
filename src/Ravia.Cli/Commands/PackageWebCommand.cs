using System.Text.Json;
using Ravia.Diagnostics;

namespace Ravia.Cli.Commands;

/// <summary>Single logical WebAssembly bundle asset entry emitted by <c>ravia package web</c>.</summary>
internal sealed record PackageWebAssetEntry(
    string RelativePath,
    string Category,
    long RawBytes,
    long? GzipBytes,
    long? BrotliBytes,
    string Sha256);

/// <summary>Machine-readable output emitted by <c>ravia package web --json</c>.</summary>
internal sealed record PackageWebReport(
    string SchemaVersion,
    string ProjectPath,
    string Configuration,
    string OutputDirectory,
    string BaseHref,
    bool DryRun,
    bool Precompressed,
    bool PwaEnabled,
    bool CoopCoepEnabled,
    string? CoepPolicy,
    IReadOnlyList<string> HostPresets,
    IReadOnlyList<string> GeneratedConfigFiles,
    int AssetCount,
    long TotalRawBytes,
    long TotalGzipBytes,
    long TotalBrotliBytes,
    string ManifestPath,
    string? ServiceWorkerCacheName,
    IReadOnlyList<RunPlannedCommand> PlannedCommands,
    IReadOnlyList<string> Warnings,
    int ExitCode);

/// <summary>
/// Implements <c>ravia package web</c>: publishes trimmed Release WebAssembly output (or consumes
/// <c>--publish-dir</c>), rewrites <c>&lt;base href&gt;</c>, emits opt-in <c>--pwa</c> manifest &amp;
/// SHA-256 precache <c>sw.js</c>, writes static host presets (<c>_headers</c>, <c>_redirects</c>,
/// <c>vercel.json</c>, <c>staticwebapp.config.json</c>, <c>nginx-ravia-web.conf</c>) with optional
/// <c>--coop-coep</c>/<c>--coep</c>, refreshes Brotli/Gzip sidecars post-mutation, and writes a
/// deterministic <c>ravia-web-manifest.json</c>.
/// </summary>
internal static class PackageWebCommand
{
    private sealed record WebPackageOptions(
        string? ProjectArg,
        string? OutputArg,
        string? PublishDirArg,
        string Configuration,
        string? WebRenderer,
        string BaseHref,
        bool Precompress,
        bool Pwa,
        string? PwaName,
        string? PwaShortName,
        string PwaThemeColor,
        string PwaBackgroundColor,
        bool CoopCoep,
        string CoepPolicy,
        IReadOnlyList<string> HostPresets,
        bool DryRun,
        bool Json,
        bool ShowHelp);

    public static async Task<int> RunAsync(
        IReadOnlyList<string> args,
        TextWriter stdout,
        TextWriter stderr,
        IProcessCommandRunner runner,
        IDoctorEnvironment? environment = null,
        CancellationToken ct = default)
    {
        IDoctorEnvironment env = environment ?? SystemDoctorEnvironment.Instance;
        if (!TryParseArgs(args, out WebPackageOptions? options, out string? parseError))
        {
            await stderr.WriteLineAsync(parseError).ConfigureAwait(false);
            return 2;
        }

        if (options!.ShowHelp)
        {
            WriteHelp(stdout);
            return 0;
        }

        string projectPath;
        string? projectDirectory = null;
        string appName;
        string defaultOutputDir;
        if (!string.IsNullOrWhiteSpace(options.PublishDirArg))
        {
            string pubFull = Path.GetFullPath(options.PublishDirArg);
            projectPath = pubFull;
            appName = options.PwaName ?? Path.GetFileName(pubFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (string.IsNullOrWhiteSpace(appName))
            {
                appName = "RaviaWebApp";
            }

            defaultOutputDir = Path.Combine(Directory.GetParent(pubFull)?.FullName ?? pubFull, "dist", "web");
        }
        else
        {
            if (!RunProjectResolver.TryResolve(
                options.ProjectArg,
                RunTarget.Web,
                env,
                workingDirectory: null,
                out ResolvedRunProject? resolved,
                out string? resolveError))
            {
                await stderr.WriteLineAsync(resolveError).ConfigureAwait(false);
                return 2;
            }

            projectPath = resolved!.ProjectPath;
            projectDirectory = resolved.ProjectDirectory;
            appName = resolved.ApplicationTitle ?? resolved.AssemblyName;
            defaultOutputDir = Path.Combine(resolved.ProjectDirectory, "dist", "web");
        }

        string outputDir = string.IsNullOrWhiteSpace(options.OutputArg)
            ? defaultOutputDir
            : Path.GetFullPath(options.OutputArg);

        string? initialSourceCheck = !string.IsNullOrWhiteSpace(options.PublishDirArg)
            ? Path.GetFullPath(options.PublishDirArg)
            : null;
        if (!ValidateSafeOutputDirectory(outputDir, projectDirectory, initialSourceCheck, out string? outputError))
        {
            await stderr.WriteLineAsync(outputError).ConfigureAwait(false);
            return 2;
        }

        string tempPublishRoot = Path.Combine(Path.GetTempPath(), $"ravia-pkg-web-pub-{Guid.NewGuid():N}");
        var plannedCommands = new List<RunPlannedCommand>();
        if (string.IsNullOrWhiteSpace(options.PublishDirArg))
        {
            var pubArgs = new List<string>
            {
                "publish",
                projectPath,
                "-c", options.Configuration,
                "-o", tempPublishRoot,
            };
            if (!string.IsNullOrWhiteSpace(options.WebRenderer))
            {
                pubArgs.Add($"-p:RaviaWebRenderer={options.WebRenderer}");
            }

            if (!options.Precompress)
            {
                pubArgs.Add("-p:CompressionEnabled=false");
            }

            plannedCommands.Add(new RunPlannedCommand("dotnet", pubArgs));
        }

        if (options.DryRun)
        {
            var dryReport = new PackageWebReport(
                SchemaVersion: "1.0",
                ProjectPath: projectPath,
                Configuration: options.Configuration,
                OutputDirectory: outputDir,
                BaseHref: options.BaseHref,
                DryRun: true,
                Precompressed: options.Precompress,
                PwaEnabled: options.Pwa,
                CoopCoepEnabled: options.CoopCoep,
                CoepPolicy: options.CoopCoep ? options.CoepPolicy : null,
                HostPresets: options.HostPresets,
                GeneratedConfigFiles: PredictHostConfigFiles(options.HostPresets),
                AssetCount: 0,
                TotalRawBytes: 0,
                TotalGzipBytes: 0,
                TotalBrotliBytes: 0,
                ManifestPath: Path.Combine(outputDir, "ravia-web-manifest.json"),
                ServiceWorkerCacheName: null,
                PlannedCommands: plannedCommands,
                Warnings: [],
                ExitCode: 0);
            await WriteReportAsync(dryReport, options.Json, stdout).ConfigureAwait(false);
            return 0;
        }

        try
        {
            string sourceWwwroot;
            if (!string.IsNullOrWhiteSpace(options.PublishDirArg))
            {
                sourceWwwroot = ResolveWwwrootFromPublishDir(Path.GetFullPath(options.PublishDirArg));
            }
            else
            {
                Directory.CreateDirectory(tempPublishRoot);
                RunPlannedCommand pubCmd = plannedCommands[0];
                ProcessCommandResult pubRes = await runner.RunAsync(pubCmd.FileName, pubCmd.Arguments, ct).ConfigureAwait(false);
                if (pubRes.ExitCode != 0)
                {
                    string detail = !string.IsNullOrWhiteSpace(pubRes.StandardError) ? pubRes.StandardError.Trim() : pubRes.StandardOutput.Trim();
                    await stderr.WriteLineAsync($"dotnet publish failed (exit {pubRes.ExitCode}): {detail}").ConfigureAwait(false);
                    return 1;
                }

                sourceWwwroot = ResolveWwwrootFromPublishDir(tempPublishRoot);
            }

            if (!ValidateSafeOutputDirectory(outputDir, projectDirectory, sourceWwwroot, out string? resolvedOutputError))
            {
                await stderr.WriteLineAsync(resolvedOutputError).ConfigureAwait(false);
                return 2;
            }

            string pwaName = options.PwaName ?? appName;
            string pwaShortName = options.PwaShortName ?? pwaName;

            PackageWebBundleResult bundleResult = PackageWebBundler.Bundle(new PackageWebBundleOptions(
                SourceWwwrootDir: sourceWwwroot,
                OutputDirectory: outputDir,
                AppName: appName,
                BaseHref: options.BaseHref,
                Precompress: options.Precompress,
                EnablePwa: options.Pwa,
                PwaName: pwaName,
                PwaShortName: pwaShortName,
                PwaThemeColor: options.PwaThemeColor,
                PwaBackgroundColor: options.PwaBackgroundColor,
                CoopCoepEnabled: options.CoopCoep,
                CoepPolicy: options.CoepPolicy,
                HostPresets: options.HostPresets));

            var report = new PackageWebReport(
                SchemaVersion: "1.0",
                ProjectPath: projectPath,
                Configuration: options.Configuration,
                OutputDirectory: outputDir,
                BaseHref: options.BaseHref,
                DryRun: false,
                Precompressed: options.Precompress,
                PwaEnabled: options.Pwa,
                CoopCoepEnabled: options.CoopCoep,
                CoepPolicy: options.CoopCoep ? options.CoepPolicy : null,
                HostPresets: options.HostPresets,
                GeneratedConfigFiles: bundleResult.GeneratedConfigFiles,
                AssetCount: bundleResult.Assets.Count,
                TotalRawBytes: bundleResult.TotalRawBytes,
                TotalGzipBytes: bundleResult.TotalGzipBytes,
                TotalBrotliBytes: bundleResult.TotalBrotliBytes,
                ManifestPath: bundleResult.ManifestPath,
                ServiceWorkerCacheName: bundleResult.ServiceWorkerCacheName,
                PlannedCommands: plannedCommands,
                Warnings: bundleResult.Warnings,
                ExitCode: 0);

            await WriteReportAsync(report, options.Json, stdout).ConfigureAwait(false);
            return 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            await stderr.WriteLineAsync($"[ravia package web] {ex.Message}").ConfigureAwait(false);
            return 1;
        }
        finally
        {
            if (Directory.Exists(tempPublishRoot))
            {
                try
                {
                    Directory.Delete(tempPublishRoot, recursive: true);
                }
                catch
                {
                    // Best-effort temp cleanup.
                }
            }
        }
    }

    internal static bool ValidateSafeOutputDirectory(
        string outputDir,
        string? projectDirectory,
        string? sourceWwwroot,
        out string? error)
    {
        error = null;
        string normOut = Path.TrimEndingDirectorySeparator(Path.GetFullPath(outputDir));
        if (string.IsNullOrEmpty(normOut) || Directory.GetParent(normOut) is null)
        {
            error = $"Refusing unsafe --output directory '{outputDir}': filesystem roots cannot be overwritten by 'ravia package web'.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(projectDirectory))
        {
            string normProj = Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectDirectory));
            if (MacOsBundleBuilder.IsPathWithinBoundary(normProj, normOut))
            {
                error = $"Refusing unsafe --output directory '{outputDir}': output directory must not equal or contain the project directory '{normProj}'.";
                return false;
            }
        }

        if (!string.IsNullOrWhiteSpace(sourceWwwroot))
        {
            string normSrc = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sourceWwwroot));
            StringComparison cmp = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            if (!string.Equals(normOut, normSrc, cmp) && MacOsBundleBuilder.IsPathWithinBoundary(normSrc, normOut))
            {
                error = $"Refusing unsafe --output directory '{outputDir}': output directory must not be a strict ancestor of source publish directory '{normSrc}'.";
                return false;
            }
        }

        return true;
    }

    private static string ResolveWwwrootFromPublishDir(string publishDir)
    {
        if (Directory.Exists(Path.Combine(publishDir, "_framework")))
        {
            return publishDir;
        }

        string wwwroot = Path.Combine(publishDir, "wwwroot");
        if (Directory.Exists(Path.Combine(wwwroot, "_framework")))
        {
            return wwwroot;
        }

        throw new InvalidOperationException($"Could not locate '_framework/' under '{publishDir}' or '{wwwroot}'.");
    }

    private static IReadOnlyList<string> PredictHostConfigFiles(IReadOnlyList<string> presets)
    {
        var files = new List<string>();
        for (int i = 0; i < presets.Count; i++)
        {
            switch (presets[i])
            {
                case "cloudflare":
                    files.Add("_headers");
                    files.Add("_redirects");
                    break;
                case "vercel":
                    files.Add("vercel.json");
                    break;
                case "azure":
                    files.Add("staticwebapp.config.json");
                    break;
                case "nginx":
                    files.Add("nginx-ravia-web.conf");
                    break;
            }
        }

        return files;
    }

    private static async Task WriteReportAsync(PackageWebReport report, bool asJson, TextWriter stdout)
    {
        if (asJson)
        {
            string json = JsonSerializer.Serialize(report, RaviaCliJsonContext.Default.PackageWebReport);
            await stdout.WriteLineAsync(json).ConfigureAwait(false);
            return;
        }

        string prefix = report.DryRun ? "[dry-run] " : string.Empty;
        await stdout.WriteLineAsync($"{prefix}Ravia Web Package ({report.Configuration})").ConfigureAwait(false);
        await stdout.WriteLineAsync($"  Source:  {report.ProjectPath}").ConfigureAwait(false);
        await stdout.WriteLineAsync($"  Output:  {report.OutputDirectory} (baseHref={report.BaseHref})").ConfigureAwait(false);
        await stdout.WriteLineAsync($"  Options: precompress={report.Precompressed}, pwa={report.PwaEnabled}, coopCoep={report.CoopCoepEnabled}{(report.CoepPolicy is not null ? $" ({report.CoepPolicy})" : string.Empty)}").ConfigureAwait(false);
        if (!report.DryRun)
        {
            await stdout.WriteLineAsync($"  Assets:  {report.AssetCount} files | raw={FormatKiB(report.TotalRawBytes)} | gzip={FormatKiB(report.TotalGzipBytes)} | brotli={FormatKiB(report.TotalBrotliBytes)}").ConfigureAwait(false);
            if (!string.IsNullOrEmpty(report.ServiceWorkerCacheName))
            {
                await stdout.WriteLineAsync($"  PWA SW:  {report.ServiceWorkerCacheName}").ConfigureAwait(false);
            }

            if (report.GeneratedConfigFiles.Count > 0)
            {
                await stdout.WriteLineAsync($"  Configs: {string.Join(", ", report.GeneratedConfigFiles)}").ConfigureAwait(false);
            }
        }
    }

    private static string FormatKiB(long bytes) =>
        bytes < 1024L * 1024L ? $"{bytes / 1024.0:F1} KiB" : $"{bytes / (1024.0 * 1024.0):F2} MiB";

    private static bool TryParseArgs(IReadOnlyList<string> args, out WebPackageOptions? options, out string? error)
    {
        options = null;
        error = null;

        string? projectArg = null;
        string? outputArg = null;
        string? publishDirArg = null;
        string configuration = "Release";
        string? webRenderer = null;
        string baseHref = "/";
        bool precompress = true;
        bool pwa = false;
        string? pwaName = null;
        string? pwaShortName = null;
        string pwaThemeColor = "#0a0d12";
        string pwaBackgroundColor = "#0a0d12";
        bool coopCoep = false;
        string coepPolicy = "require-corp";
        var rawPresets = new List<string>();
        bool dryRun = false;
        bool json = false;
        bool showHelp = false;

        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];
            switch (arg)
            {
                case "-h":
                case "--help":
                    showHelp = true;
                    break;
                case "-p":
                case "--project":
                    if (i + 1 >= args.Count) { error = $"Missing value for '{arg}'."; return false; }
                    projectArg = args[++i];
                    break;
                case "-o":
                case "--output":
                    if (i + 1 >= args.Count) { error = $"Missing value for '{arg}'."; return false; }
                    outputArg = args[++i];
                    break;
                case "--publish-dir":
                    if (i + 1 >= args.Count) { error = $"Missing value for '{arg}'."; return false; }
                    publishDirArg = args[++i];
                    break;
                case "-c":
                case "--configuration":
                    if (i + 1 >= args.Count) { error = $"Missing value for '{arg}'."; return false; }
                    string cfg = args[++i];
                    if (string.Equals(cfg, "Release", StringComparison.OrdinalIgnoreCase)) configuration = "Release";
                    else if (string.Equals(cfg, "Debug", StringComparison.OrdinalIgnoreCase)) configuration = "Debug";
                    else { error = $"Unsupported --configuration '{cfg}'. Expected Release or Debug."; return false; }
                    break;
                case "--web-renderer":
                    if (i + 1 >= args.Count) { error = $"Missing value for '{arg}'."; return false; }
                    string r = args[++i].Trim().ToLowerInvariant();
                    if (r is not ("html" or "webgpu" or "both")) { error = $"Unsupported --web-renderer '{r}'. Expected html, webgpu, or both."; return false; }
                    webRenderer = r;
                    break;
                case "--base-href":
                    if (i + 1 >= args.Count) { error = $"Missing value for '{arg}'."; return false; }
                    string rawHref = args[++i].Trim();
                    if (!IsValidBaseHref(rawHref))
                    {
                        error = $"Invalid --base-href '{rawHref}'. Must start and end with '/' and contain no '..' or control characters (for example '/' or '/my-app/').";
                        return false;
                    }

                    baseHref = rawHref;
                    break;
                case "--pwa":
                    pwa = true;
                    break;
                case "--pwa-name":
                    if (i + 1 >= args.Count) { error = $"Missing value for '{arg}'."; return false; }
                    pwaName = args[++i].Trim();
                    pwa = true;
                    break;
                case "--pwa-short-name":
                    if (i + 1 >= args.Count) { error = $"Missing value for '{arg}'."; return false; }
                    pwaShortName = args[++i].Trim();
                    pwa = true;
                    break;
                case "--pwa-theme-color":
                    if (i + 1 >= args.Count) { error = $"Missing value for '{arg}'."; return false; }
                    pwaThemeColor = args[++i].Trim();
                    pwa = true;
                    break;
                case "--pwa-background-color":
                    if (i + 1 >= args.Count) { error = $"Missing value for '{arg}'."; return false; }
                    pwaBackgroundColor = args[++i].Trim();
                    pwa = true;
                    break;
                case "--coop-coep":
                    coopCoep = true;
                    break;
                case "--coep":
                    if (i + 1 >= args.Count) { error = $"Missing value for '{arg}'."; return false; }
                    string pol = args[++i].Trim().ToLowerInvariant();
                    if (pol is not ("require-corp" or "credentialless"))
                    {
                        error = $"Unsupported --coep value '{pol}'. Expected require-corp or credentialless.";
                        return false;
                    }

                    coepPolicy = pol;
                    coopCoep = true;
                    break;
                case "--host-preset":
                    if (i + 1 >= args.Count) { error = $"Missing value for '{arg}'."; return false; }
                    rawPresets.Add(args[++i]);
                    break;
                case "--no-compress":
                    precompress = false;
                    break;
                case "--dry-run":
                    dryRun = true;
                    break;
                case "--json":
                    json = true;
                    break;
                default:
                    error = $"Unknown option '{arg}' for 'ravia package web'. Run 'ravia package web --help' for usage.";
                    return false;
            }
        }

        if (!PackageWebHostPresets.TryParsePresets(rawPresets, coopCoep, out List<string> hostPresets, out error))
        {
            return false;
        }

        options = new WebPackageOptions(
            ProjectArg: projectArg,
            OutputArg: outputArg,
            PublishDirArg: publishDirArg,
            Configuration: configuration,
            WebRenderer: webRenderer,
            BaseHref: baseHref,
            Precompress: precompress,
            Pwa: pwa,
            PwaName: pwaName,
            PwaShortName: pwaShortName,
            PwaThemeColor: pwaThemeColor,
            PwaBackgroundColor: pwaBackgroundColor,
            CoopCoep: coopCoep,
            CoepPolicy: coepPolicy,
            HostPresets: hostPresets,
            DryRun: dryRun,
            Json: json,
            ShowHelp: showHelp);
        return true;
    }

    internal static bool IsValidBaseHref(string value)
    {
        if (string.IsNullOrEmpty(value) || value[0] != '/' || value[^1] != '/')
        {
            return false;
        }

        if (value.Contains("..", StringComparison.Ordinal) || value.Contains('\\', StringComparison.Ordinal))
        {
            return false;
        }

        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (char.IsControl(c) || c is '<' or '>' or '"' or '\'' or ' ')
            {
                return false;
            }
        }

        return true;
    }

    private static void WriteHelp(TextWriter stdout)
    {
        stdout.WriteLine("Usage: ravia package web [options]");
        stdout.WriteLine();
        stdout.WriteLine("Publish a trimmed Release WebAssembly static bundle with Brotli/Gzip, opt-in PWA, and host presets.");
        stdout.WriteLine();
        stdout.WriteLine("Options:");
        stdout.WriteLine("  -p, --project <path>                  Target .Web.csproj, .slnx, or workspace directory");
        stdout.WriteLine("  -o, --output <dir>                    Output dist directory (default: <webProj>/dist/web)");
        stdout.WriteLine("  --publish-dir <dir>                   Package an existing published wwwroot/ directory (skips dotnet publish)");
        stdout.WriteLine("  -c, --configuration <Release|Debug>   Build configuration (default: Release)");
        stdout.WriteLine("  --web-renderer <html|webgpu|both>     Optional -p:RaviaWebRenderer override passed to dotnet publish");
        stdout.WriteLine("  --base-href <path>                    Base URL path starting & ending with '/' (default: /)");
        stdout.WriteLine("  --pwa                                 Generate manifest.webmanifest + deterministic SHA-256 precache sw.js");
        stdout.WriteLine("  --pwa-name / --pwa-short-name <text>  Custom PWA manifest name / short_name");
        stdout.WriteLine("  --pwa-theme-color / --pwa-background-color <hex>");
        stdout.WriteLine("  --coop-coep                           Emit COOP/COEP headers (for WasmEnableThreads / SharedArrayBuffer)");
        stdout.WriteLine("  --coep <require-corp|credentialless>  COEP policy value (default: require-corp; implies --coop-coep)");
        stdout.WriteLine("  --host-preset <all|none|cloudflare|netlify|vercel|azure|nginx>");
        stdout.WriteLine("  --no-compress                         Skip Brotli (.br) / Gzip (.gz) precompression sidecars");
        stdout.WriteLine("  --dry-run                             Print planned commands without modifying files");
        stdout.WriteLine("  --json                                Emit camelCase JSON report");
        stdout.WriteLine("  -h, --help                            Show this help message");
    }
}
