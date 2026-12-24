using System.Text.Json;

namespace Ravia.Cli.Commands;

/// <summary>
/// Implements <c>ravia plugin &lt;subcommand&gt;</c> (<c>check</c>, <c>restore</c>, <c>list</c>, <c>update</c>,
/// <c>remove</c>, <c>verify</c>, and <c>codegen</c> for <c>[RaviaNativeModule]</c>).
/// </summary>
internal static partial class PluginCommand
{
    public static async Task<int> RunAsync(
        IReadOnlyList<string> args,
        TextWriter stdout,
        TextWriter stderr,
        string? workingDirectory = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (args.Count == 0)
        {
            WriteHelp(stdout);
            await stderr.WriteLineAsync("Specify a plugin subcommand (e.g., 'ravia plugin codegen').").ConfigureAwait(false);
            return 2;
        }

        if (args[0] is "-h" or "--help")
        {
            WriteHelp(stdout);
            return 0;
        }

        string sub = args[0].Trim().ToLowerInvariant();
        string[] rest = args.Count > 1 ? args.Skip(1).ToArray() : Array.Empty<string>();

        if (string.Equals(sub, "codegen", StringComparison.Ordinal))
        {
            return await RunCodegenAsync(rest, stdout, stderr, workingDirectory, ct).ConfigureAwait(false);
        }

        if (sub is "check" or "restore" or "list" or "update" or "remove" or "verify")
        {
            return await RunManageSubcommandAsync(sub, rest, stdout, stderr, workingDirectory, service: null, ct).ConfigureAwait(false);
        }

        await stderr.WriteLineAsync($"Unknown plugin subcommand '{sub}'. Supported: check, restore, list, update, remove, verify, codegen. Run 'ravia plugin --help' for usage.").ConfigureAwait(false);
        return 2;
    }

    private static async Task<int> RunCodegenAsync(
        IReadOnlyList<string> args,
        TextWriter stdout,
        TextWriter stderr,
        string? workingDirectory,
        CancellationToken ct)
    {
        string? projectArg = null;
        string? outputRootOverride = null;
        bool checkOnly = false;
        bool dryRun = false;
        bool asJson = false;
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
                case "--check":
                    checkOnly = true;
                    break;
                case "--dry-run":
                    dryRun = true;
                    break;
                case "--json":
                    asJson = true;
                    break;
                case "-p":
                case "--project":
                    if (i + 1 >= args.Count)
                    {
                        await stderr.WriteLineAsync($"Missing value for '{arg}'.").ConfigureAwait(false);
                        return 2;
                    }

                    projectArg = args[++i];
                    break;
                case "-o":
                case "--output":
                    if (i + 1 >= args.Count)
                    {
                        await stderr.WriteLineAsync($"Missing value for '{arg}'.").ConfigureAwait(false);
                        return 2;
                    }

                    outputRootOverride = args[++i];
                    break;
                default:
                    if (arg.StartsWith("-", StringComparison.Ordinal))
                    {
                        await stderr.WriteLineAsync($"Unknown option '{arg}'. Run 'ravia plugin codegen --help' for usage.").ConfigureAwait(false);
                        return 2;
                    }

                    if (projectArg is not null)
                    {
                        await stderr.WriteLineAsync($"Unexpected extra argument '{arg}'.").ConfigureAwait(false);
                        return 2;
                    }

                    projectArg = arg;
                    break;
            }
        }

        if (showHelp)
        {
            WriteCodegenHelp(stdout);
            return 0;
        }

        string baseDir = string.IsNullOrWhiteSpace(workingDirectory)
            ? Environment.CurrentDirectory
            : Path.GetFullPath(workingDirectory);

        PluginCodegenReport report = PluginCodegenRunner.Execute(
            projectArg,
            baseDir,
            outputRootOverride,
            checkOnly,
            dryRun,
            ct);

        if (asJson)
        {
            string json = JsonSerializer.Serialize(report, RaviaCliJsonContext.Default.PluginCodegenReport);
            await stdout.WriteLineAsync(json).ConfigureAwait(false);
        }
        else
        {
            await WriteHumanReportAsync(report, stdout, stderr).ConfigureAwait(false);
        }

        return report.ExitCode;
    }

    private static async Task WriteHumanReportAsync(PluginCodegenReport report, TextWriter stdout, TextWriter stderr)
    {
        if (report.Diagnostics.Count > 0)
        {
            for (int i = 0; i < report.Diagnostics.Count; i++)
            {
                PluginCodegenDiagnosticEntry d = report.Diagnostics[i];
                string loc = string.IsNullOrEmpty(d.FilePath) ? string.Empty : $"{d.FilePath}({d.Line},{d.Column}): ";
                await stderr.WriteLineAsync($"{loc}error {d.Id}: {d.Message}").ConfigureAwait(false);
            }
        }

        if (report.Errors.Count > 0)
        {
            for (int i = 0; i < report.Errors.Count; i++)
            {
                await stderr.WriteLineAsync(report.Errors[i]).ConfigureAwait(false);
            }
        }

        string modeLabel = report.CheckOnly ? "check" : report.DryRun ? "dry-run" : "generate";
        await stdout.WriteLineAsync(
            $"ravia plugin codegen ({modeLabel}): modules={report.Modules.Count}, files={report.Files.Count}, drift={report.DriftCount}, errors={report.Diagnostics.Count + report.Errors.Count}")
            .ConfigureAwait(false);

        for (int i = 0; i < report.Files.Count; i++)
        {
            PluginCodegenFileEntry f = report.Files[i];
            await stdout.WriteLineAsync($"  [{f.Status}] {f.OutputPath}").ConfigureAwait(false);
        }
    }

    private static void WriteHelp(TextWriter stdout)
    {
        stdout.WriteLine("Usage: ravia plugin <subcommand> [options]");
        stdout.WriteLine();
        stdout.WriteLine("Manage Ravia UI NuGet plugins and federated native modules ([RaviaNativeModule]).");
        stdout.WriteLine();
        stdout.WriteLine("Subcommands:");
        stdout.WriteLine("  check     Verify ravia.plugins.json, lock freshness, props drift, and target RID coverage (read-only)");
        stdout.WriteLine("  restore   Resolve plugins and regenerate deterministic lock and pre-restore MSBuild props");
        stdout.WriteLine("  list      List declared workspace plugins and locked target mappings");
        stdout.WriteLine("  update    Safely update one or all plugins across all declared workspace targets");
        stdout.WriteLine("  remove    Remove a plugin and cleanly regenerate manifest, lock, props, and CPM versions");
        stdout.WriteLine("  verify    Validate a plugin .nupkg archive or standalone ravia.plugin.json manifest");
        stdout.WriteLine("  codegen   Generate or verify Swift 6, Kotlin, and ProGuard native bridge stubs from [RaviaNativeModule]");
    }

    private static void WriteCodegenHelp(TextWriter stdout)
    {
        stdout.WriteLine("Usage: ravia plugin codegen [options]");
        stdout.WriteLine();
        stdout.WriteLine("Compile [RaviaNativeModule] C# declarations per project and emit/verify Swift 6, Kotlin, and ProGuard stubs.");
        stdout.WriteLine();
        stdout.WriteLine("Options:");
        stdout.WriteLine("  -p, --project <path>    Target .csproj, .slnx, or plugin directory (default: current directory)");
        stdout.WriteLine("  -o, --output <dir>      Optional explicit output root override");
        stdout.WriteLine("  --check                 Verify *.generated.* SHA-256 parity and user impl file existence (exits 1 on drift)");
        stdout.WriteLine("  --dry-run               Compute planned file updates without writing to disk");
        stdout.WriteLine("  --json                  Emit camelCase JSON report");
        stdout.WriteLine("  -h, --help              Show this help message");
    }
}
