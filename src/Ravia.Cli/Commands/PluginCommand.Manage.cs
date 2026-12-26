using System.Text.Json;
using Ravia.Cli.Plugins;

namespace Ravia.Cli.Commands;

internal static partial class PluginCommand
{
    private static readonly HashSet<string> KnownManageOptions = new(StringComparer.Ordinal)
    {
        "-h",
        "--help",
        "-p",
        "--project",
        "--platform",
        "--rid",
        "--version",
        "--source",
        "--feed",
        "--offline",
        "--dry-run",
        "--json",
    };

    internal static bool IsMissingOptionValue(
        IReadOnlyList<string> args,
        int index,
        HashSet<string> knownOptions) =>
        index + 1 >= args.Count || knownOptions.Contains(args[index + 1]);

    internal static async Task<int> RunManageSubcommandAsync(
        string subcommand,
        IReadOnlyList<string> args,
        TextWriter stdout,
        TextWriter stderr,
        string? workingDirectory,
        PluginWorkflowService? service,
        CancellationToken ct)
    {
        string? projectArg = null;
        string? platform = null;
        string? rid = null;
        string? version = null;
        string? feedDir = null;
        string? positional = null;
        bool offline = false;
        bool dryRun = false;
        bool asJson = false;
        bool showHelp = false;
        List<string>? sources = null;

        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];
            switch (arg)
            {
                case "-h":
                case "--help":
                    showHelp = true;
                    break;
                case "--offline":
                    offline = true;
                    break;
                case "--dry-run":
                    dryRun = true;
                    break;
                case "--json":
                    asJson = true;
                    break;
                case "-p":
                case "--project":
                    if (IsMissingOptionValue(args, i, KnownManageOptions))
                    {
                        await stderr.WriteLineAsync($"Missing value for '{arg}'.").ConfigureAwait(false);
                        return 2;
                    }

                    projectArg = args[++i];
                    break;
                case "--platform":
                    if (IsMissingOptionValue(args, i, KnownManageOptions))
                    {
                        await stderr.WriteLineAsync("Missing value for '--platform'.").ConfigureAwait(false);
                        return 2;
                    }

                    platform = args[++i];
                    break;
                case "--rid":
                    if (IsMissingOptionValue(args, i, KnownManageOptions))
                    {
                        await stderr.WriteLineAsync("Missing value for '--rid'.").ConfigureAwait(false);
                        return 2;
                    }

                    rid = args[++i];
                    break;
                case "--version":
                    if (IsMissingOptionValue(args, i, KnownManageOptions))
                    {
                        await stderr.WriteLineAsync("Missing value for '--version'.").ConfigureAwait(false);
                        return 2;
                    }

                    version = args[++i];
                    break;
                case "--source":
                    if (IsMissingOptionValue(args, i, KnownManageOptions))
                    {
                        await stderr.WriteLineAsync("Missing value for '--source'.").ConfigureAwait(false);
                        return 2;
                    }

                    sources ??= new List<string>();
                    sources.Add(args[++i]);
                    break;
                case "--feed":
                    if (IsMissingOptionValue(args, i, KnownManageOptions))
                    {
                        await stderr.WriteLineAsync("Missing value for '--feed'.").ConfigureAwait(false);
                        return 2;
                    }

                    feedDir = args[++i];
                    break;
                default:
                    if (arg.StartsWith("-", StringComparison.Ordinal))
                    {
                        await stderr.WriteLineAsync($"Unknown option '{arg}'. Run 'ravia plugin {subcommand} --help' for usage.").ConfigureAwait(false);
                        return 2;
                    }

                    if (positional is not null)
                    {
                        await stderr.WriteLineAsync($"Unexpected extra argument '{arg}'.").ConfigureAwait(false);
                        return 2;
                    }

                    positional = arg;
                    break;
            }
        }

        if (showHelp)
        {
            WriteManageSubcommandHelp(subcommand, stdout);
            return 0;
        }

        string baseDir = string.IsNullOrWhiteSpace(workingDirectory)
            ? Environment.CurrentDirectory
            : Path.GetFullPath(workingDirectory);

        PluginWorkflowService effectiveService = service ?? PluginWorkflowService.CreateDefault();

        if (version is not null && !string.Equals(subcommand, "update", StringComparison.Ordinal))
        {
            await stderr.WriteLineAsync($"Option '--version' is not supported by 'ravia plugin {subcommand}'.").ConfigureAwait(false);
            return 2;
        }

        if (feedDir is not null && !string.Equals(subcommand, "verify", StringComparison.Ordinal))
        {
            await stderr.WriteLineAsync($"Option '--feed' is not supported by 'ravia plugin {subcommand}'.").ConfigureAwait(false);
            return 2;
        }

        if ((platform is not null || rid is not null) &&
            !PluginWorkflowService.ValidateTargetSelectors(platform, rid, out string? selectorError))
        {
            await stderr.WriteLineAsync(selectorError).ConfigureAwait(false);
            return 2;
        }

        switch (subcommand)
        {
            case "check":
                {
                    if (!string.IsNullOrWhiteSpace(positional))
                    {
                        await stderr.WriteLineAsync($"Unexpected positional argument '{positional}' for 'ravia plugin check'.").ConfigureAwait(false);
                        return 2;
                    }

                    RaviaPluginCommandReport report = await effectiveService.CheckAsync(
                        new RaviaPluginCheckRequest(projectArg, baseDir, platform, rid, sources, offline),
                        ct).ConfigureAwait(false);
                    await WriteCommandReportAsync(report, asJson, stdout, stderr).ConfigureAwait(false);
                    return report.ExitCode;
                }

            case "restore":
                {
                    if (!string.IsNullOrWhiteSpace(positional))
                    {
                        await stderr.WriteLineAsync($"Unexpected positional argument '{positional}' for 'ravia plugin restore'.").ConfigureAwait(false);
                        return 2;
                    }

                    RaviaPluginCommandReport report = await effectiveService.RestoreAsync(
                        new RaviaPluginRestoreRequest(projectArg, baseDir, platform, rid, sources, offline, dryRun),
                        ct).ConfigureAwait(false);
                    await WriteCommandReportAsync(report, asJson, stdout, stderr).ConfigureAwait(false);
                    return report.ExitCode;
                }

            case "list":
                {
                    if (!string.IsNullOrWhiteSpace(positional))
                    {
                        await stderr.WriteLineAsync($"Unexpected positional argument '{positional}' for 'ravia plugin list'.").ConfigureAwait(false);
                        return 2;
                    }

                    RaviaPluginListReport report = await effectiveService.ListAsync(projectArg, baseDir, ct).ConfigureAwait(false);
                    await WriteListReportAsync(report, asJson, stdout, stderr).ConfigureAwait(false);
                    return report.ExitCode;
                }

            case "update":
                {
                    if (!string.IsNullOrWhiteSpace(version) && string.IsNullOrWhiteSpace(positional))
                    {
                        await stderr.WriteLineAsync("Option '--version' requires a specific plugin package ID (e.g., 'ravia plugin update Acme.BarcodeScanner --version 2.5.0').").ConfigureAwait(false);
                        return 2;
                    }

                    RaviaPluginCommandReport report = await effectiveService.UpdateAsync(
                        new RaviaPluginUpdateRequest(positional, projectArg, baseDir, version, sources, offline, dryRun),
                        ct).ConfigureAwait(false);
                    await WriteCommandReportAsync(report, asJson, stdout, stderr).ConfigureAwait(false);
                    return report.ExitCode;
                }

            case "remove":
                {
                    if (string.IsNullOrWhiteSpace(positional))
                    {
                        await stderr.WriteLineAsync("Specify a plugin package ID to remove (e.g., 'ravia plugin remove Acme.BarcodeScanner').").ConfigureAwait(false);
                        return 2;
                    }

                    RaviaPluginCommandReport report = await effectiveService.RemoveAsync(
                        new RaviaPluginRemoveRequest(positional, projectArg, baseDir, sources, offline, dryRun),
                        ct).ConfigureAwait(false);
                    await WriteCommandReportAsync(report, asJson, stdout, stderr).ConfigureAwait(false);
                    return report.ExitCode;
                }

            case "verify":
                {
                    if (string.IsNullOrWhiteSpace(positional))
                    {
                        await stderr.WriteLineAsync("Specify a .nupkg or ravia.plugin.json file path to verify.").ConfigureAwait(false);
                        return 2;
                    }

                    RaviaPluginVerifyReport report = PluginWorkflowService.VerifyPackageOrManifest(positional, baseDir, feedDir);
                    await WriteVerifyReportAsync(report, asJson, stdout, stderr).ConfigureAwait(false);
                    return report.ExitCode;
                }

            default:
                await stderr.WriteLineAsync($"Unknown plugin subcommand '{subcommand}'.").ConfigureAwait(false);
                return 2;
        }
    }

    internal static async Task WriteCommandReportAsync(
        RaviaPluginCommandReport report,
        bool asJson,
        TextWriter stdout,
        TextWriter stderr)
    {
        if (asJson)
        {
            string json = JsonSerializer.Serialize(report, RaviaPluginCliJsonContext.Default.RaviaPluginCommandReport);
            await stdout.WriteLineAsync(json).ConfigureAwait(false);
            return;
        }

        bool errorAlreadyPrinted = false;
        for (int i = 0; i < report.Diagnostics.Count; i++)
        {
            RaviaPluginDiagnosticReport d = report.Diagnostics[i];
            if (!string.IsNullOrWhiteSpace(report.Error) &&
                string.Equals(d.Message, report.Error, StringComparison.Ordinal))
            {
                errorAlreadyPrinted = true;
            }

            await stderr.WriteLineAsync($"error {d.Code} ({d.FieldPath}): {d.Message}").ConfigureAwait(false);
        }

        if (!string.IsNullOrWhiteSpace(report.Error) && !errorAlreadyPrinted)
        {
            await stderr.WriteLineAsync(report.Error).ConfigureAwait(false);
        }

        if (report.Candidates.Count > 0)
        {
            await stderr.WriteLineAsync("Candidate packages:").ConfigureAwait(false);
            for (int i = 0; i < report.Candidates.Count; i++)
            {
                RaviaPluginCandidateReport c = report.Candidates[i];
                string pub = c.Publishers.Count > 0 ? $" by {string.Join(", ", c.Publishers)}" : string.Empty;
                await stderr.WriteLineAsync($"  - {c.Id} {c.Version}{pub} [{c.SourceName}: {c.SourceLocation}]").ConfigureAwait(false);
            }
        }

        string prefix = report.DryRun ? "[dry-run] " : string.Empty;
        if (report.Succeeded)
        {
            await stdout.WriteLineAsync(
                $"{prefix}ravia plugin {report.Command}: ok (modified={report.Modified}, targets={report.Targets.Count}, permissions={report.Permissions.Count}, nativeAssets={report.NativeAssets.Count})")
                .ConfigureAwait(false);
            if (report.Sources.Count > 0)
            {
                await stdout.WriteLineAsync($"Sources: {string.Join(", ", report.Sources.Select(static s => $"{s.Name} ({s.Location})"))}")
                    .ConfigureAwait(false);
            }

            if (report.Permissions.Count > 0)
            {
                await stdout.WriteLineAsync($"Permissions: {string.Join(", ", report.Permissions)}").ConfigureAwait(false);
            }

            if (report.NativeAssets.Count > 0)
            {
                await stdout.WriteLineAsync($"Native assets: {string.Join(", ", report.NativeAssets)}").ConfigureAwait(false);
            }

            for (int i = 0; i < report.Edits.Count; i++)
            {
                RaviaPluginEditEntry e = report.Edits[i];
                await stdout.WriteLineAsync($"  [{e.Action}] {e.Path} ({e.Kind})").ConfigureAwait(false);
            }
        }

        for (int i = 0; i < report.Notes.Count; i++)
        {
            await stdout.WriteLineAsync($"Note: {report.Notes[i]}").ConfigureAwait(false);
        }
    }

    private static async Task WriteListReportAsync(
        RaviaPluginListReport report,
        bool asJson,
        TextWriter stdout,
        TextWriter stderr)
    {
        if (asJson)
        {
            string json = JsonSerializer.Serialize(report, RaviaPluginCliJsonContext.Default.RaviaPluginListReport);
            await stdout.WriteLineAsync(json).ConfigureAwait(false);
            return;
        }

        if (!report.Succeeded)
        {
            if (!string.IsNullOrWhiteSpace(report.Error))
            {
                await stderr.WriteLineAsync(report.Error).ConfigureAwait(false);
            }

            return;
        }

        if (report.Plugins.Count == 0)
        {
            await stdout.WriteLineAsync("No plugins declared in workspace.").ConfigureAwait(false);
            return;
        }

        for (int i = 0; i < report.Plugins.Count; i++)
        {
            RaviaPluginListItemReport p = report.Plugins[i];
            string flags = string.Join(", ", new[]
            {
                p.Optional ? "optional" : null,
                p.ManualRegistration ? "manual" : null,
            }.Where(static s => s is not null));
            string flagSuffix = string.IsNullOrEmpty(flags) ? string.Empty : $" [{flags}]";
            await stdout.WriteLineAsync($"  {p.Id} {p.Version}{flagSuffix} (locked targets: {p.Targets.Count})").ConfigureAwait(false);
        }
    }

    private static async Task WriteVerifyReportAsync(
        RaviaPluginVerifyReport report,
        bool asJson,
        TextWriter stdout,
        TextWriter stderr)
    {
        if (asJson)
        {
            string json = JsonSerializer.Serialize(report, RaviaPluginCliJsonContext.Default.RaviaPluginVerifyReport);
            await stdout.WriteLineAsync(json).ConfigureAwait(false);
            return;
        }

        for (int i = 0; i < report.Diagnostics.Count; i++)
        {
            RaviaPluginDiagnosticReport d = report.Diagnostics[i];
            await stderr.WriteLineAsync($"error {d.Code} ({d.FieldPath}): {d.Message}").ConfigureAwait(false);
        }

        if (report.Notes is { Count: > 0 })
        {
            for (int i = 0; i < report.Notes.Count; i++)
            {
                await stdout.WriteLineAsync($"note: {report.Notes[i]}").ConfigureAwait(false);
            }
        }

        if (report.Succeeded)
        {
            await stdout.WriteLineAsync(
                $"ravia plugin verify: ok ({report.PluginId} {report.Version}, kind={report.Kind})")
                .ConfigureAwait(false);
        }
    }

    private static void WriteManageSubcommandHelp(string subcommand, TextWriter stdout)
    {
        stdout.WriteLine($"Usage: ravia plugin {subcommand} [target] [options]");
        stdout.WriteLine();
        stdout.WriteLine("Options:");
        stdout.WriteLine("  -p, --project <path>     Target .csproj, .slnx, or workspace directory");
        stdout.WriteLine("  --platform <os>          Optional OS filter (windows|linux|macos|ios|android|web)");
        stdout.WriteLine("  --rid <rid>              Optional exact RID filter (e.g., win-arm64, iossimulator-arm64)");
        stdout.WriteLine("  --version <semver>       Optional exact version (for update)");
        stdout.WriteLine("  --source <path|url|name> Explicit NuGet feed source (repeatable)");
        stdout.WriteLine("  --feed <dir>             Local .nupkg directory for binary entryPoint verification (for verify)");
        stdout.WriteLine("  --offline                Resolve strictly from local sources and NuGet global cache");
        stdout.WriteLine("  --dry-run                Preview changes without writing files");
        stdout.WriteLine("  --json                   Emit camelCase JSON report");
        stdout.WriteLine("  -h, --help               Show this help message");
    }
}
