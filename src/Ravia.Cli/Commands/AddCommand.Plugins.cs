using Ravia.Cli.Plugins;

namespace Ravia.Cli.Commands;

internal static partial class AddCommand
{
    private static readonly HashSet<string> PluginOnlyFlags = new(StringComparer.Ordinal)
    {
        "--plugin",
        "--version",
        "--optional",
        "--manual",
        "--platforms",
        "--adapter",
        "--source",
        "--offline",
    };

    private static readonly HashSet<string> KnownPluginAddOptions = new(StringComparer.Ordinal)
    {
        "-h",
        "--help",
        "-p",
        "--project",
        "--plugin",
        "--version",
        "--optional",
        "--manual",
        "--platforms",
        "--adapter",
        "--source",
        "--offline",
        "--dry-run",
        "--json",
        "--list",
        "--no-wire",
        "--usage-description",
        "--renderer",
        "--web-renderer",
    };

    private static async Task<(bool Handled, int ExitCode)> TryRunPluginModeAsync(
        IReadOnlyList<string> args,
        TextWriter stdout,
        TextWriter stderr,
        string? workingDirectory,
        CancellationToken ct)
    {
        if (args.Count == 0)
        {
            return (false, 0);
        }

        bool explicitPluginFlag = false;
        bool hasAnyPluginFlag = false;
        bool hasListFlag = false;
        bool hasHelpFlag = false;
        string? positional = null;

        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];
            if (string.Equals(arg, "--plugin", StringComparison.Ordinal))
            {
                explicitPluginFlag = true;
                hasAnyPluginFlag = true;
            }
            else if (PluginOnlyFlags.Contains(arg))
            {
                hasAnyPluginFlag = true;
                if (arg is "--version" or "--platforms" or "--adapter" or "--source" &&
                    !PluginCommand.IsMissingOptionValue(args, i, KnownPluginAddOptions))
                {
                    i++;
                }
            }
            else if (arg is "-p" or "--project" or "--usage-description" or "--renderer" or "--web-renderer")
            {
                if (!PluginCommand.IsMissingOptionValue(args, i, KnownPluginAddOptions))
                {
                    i++;
                }
            }
            else if (arg is "--list")
            {
                hasListFlag = true;
            }
            else if (arg is "-h" or "--help")
            {
                hasHelpFlag = true;
            }
            else if (!arg.StartsWith("-", StringComparison.Ordinal) && positional is null)
            {
                positional = arg;
            }
        }

        if (hasListFlag && !hasAnyPluginFlag)
        {
            return (false, 0);
        }

        if (hasHelpFlag && !hasAnyPluginFlag)
        {
            return (false, 0);
        }

        if (positional is not null && AddFeatureCatalog.TryGet(positional, out AddFeatureSpec? curatedFeature) && curatedFeature is not null)
        {
            if (!hasAnyPluginFlag)
            {
                // Preserve curated 17-feature path 100% verbatim.
                return (false, 0);
            }

            if (!explicitPluginFlag)
            {
                await stderr.WriteLineAsync(
                    $"Curated feature alias '{positional}' uses built-in template wiring and cannot be combined with plugin options without '--plugin'. " +
                    $"Run 'ravia add {positional} --plugin ...' or pass the explicit NuGet ID '{curatedFeature.CorePackageId}'.")
                    .ConfigureAwait(false);
                return (true, 2);
            }

            // Explicit --plugin maps curated alias deterministically to its canonical CorePackageId.
            int code = await ExecutePluginAddAsync(
                args,
                curatedFeature.CorePackageId,
                stdout,
                stderr,
                workingDirectory,
                service: null,
                ct).ConfigureAwait(false);
            return (true, code);
        }

        bool isMultiSegmentId = positional is not null && positional.Contains('.', StringComparison.Ordinal);
        if (!explicitPluginFlag && !hasAnyPluginFlag && !isMultiSegmentId)
        {
            // Unrecognized single-segment names without --plugin or plugin flags must never auto-install;
            // fall through to legacy AddCommand so it exits 2 with "Unknown or unpackaged feature '<name>'".
            return (false, 0);
        }

        int exitCode = await ExecutePluginAddAsync(
            args,
            mappedPluginIdOverride: null,
            stdout,
            stderr,
            workingDirectory,
            service: null,
            ct).ConfigureAwait(false);
        return (true, exitCode);
    }

    internal static async Task<int> ExecutePluginAddAsync(
        IReadOnlyList<string> args,
        string? mappedPluginIdOverride,
        TextWriter stdout,
        TextWriter stderr,
        string? workingDirectory,
        PluginWorkflowService? service,
        CancellationToken ct)
    {
        string? pluginId = null;
        string? projectArg = null;
        string? version = null;
        bool optional = false;
        bool manual = false;
        bool offline = false;
        bool dryRun = false;
        bool asJson = false;
        bool showHelp = false;
        List<string>? platforms = null;
        Dictionary<string, RaviaPluginAdapterOverrideV1>? adapters = null;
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
                case "--plugin":
                    break;
                case "--optional":
                    optional = true;
                    break;
                case "--manual":
                    manual = true;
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
                    if (PluginCommand.IsMissingOptionValue(args, i, KnownPluginAddOptions))
                    {
                        await stderr.WriteLineAsync($"Missing value for '{arg}'.").ConfigureAwait(false);
                        return 2;
                    }

                    projectArg = args[++i];
                    break;
                case "--version":
                    if (PluginCommand.IsMissingOptionValue(args, i, KnownPluginAddOptions))
                    {
                        await stderr.WriteLineAsync("Missing value for '--version'.").ConfigureAwait(false);
                        return 2;
                    }

                    version = args[++i];
                    break;
                case "--platforms":
                    if (PluginCommand.IsMissingOptionValue(args, i, KnownPluginAddOptions))
                    {
                        await stderr.WriteLineAsync("Missing value for '--platforms'.").ConfigureAwait(false);
                        return 2;
                    }

                    platforms = args[++i]
                        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Select(static p => p.ToLowerInvariant())
                        .ToList();
                    break;
                case "--adapter":
                    if (PluginCommand.IsMissingOptionValue(args, i, KnownPluginAddOptions))
                    {
                        await stderr.WriteLineAsync("Missing value for '--adapter'. Expected '<os>=<PackageId>@<Version>'.").ConfigureAwait(false);
                        return 2;
                    }

                    if (!TryParseAdapterOverrideArg(args[++i], out string? ovOs, out RaviaPluginAdapterOverrideV1? ovSpec, out string? ovErr) ||
                        ovOs is null ||
                        ovSpec is null)
                    {
                        await stderr.WriteLineAsync(ovErr).ConfigureAwait(false);
                        return 2;
                    }

                    adapters ??= new Dictionary<string, RaviaPluginAdapterOverrideV1>(StringComparer.OrdinalIgnoreCase);
                    adapters[ovOs] = ovSpec;
                    break;
                case "--source":
                    if (PluginCommand.IsMissingOptionValue(args, i, KnownPluginAddOptions))
                    {
                        await stderr.WriteLineAsync("Missing value for '--source'.").ConfigureAwait(false);
                        return 2;
                    }

                    sources ??= new List<string>();
                    sources.Add(args[++i]);
                    break;
                default:
                    if (arg.StartsWith("-", StringComparison.Ordinal))
                    {
                        await stderr.WriteLineAsync($"Unknown option '{arg}' for plugin add mode. Run 'ravia add --plugin --help' for usage.").ConfigureAwait(false);
                        return 2;
                    }

                    if (pluginId is not null)
                    {
                        await stderr.WriteLineAsync($"Unexpected extra argument '{arg}'. Specify a single plugin package ID.").ConfigureAwait(false);
                        return 2;
                    }

                    pluginId = arg;
                    break;
            }
        }

        if (showHelp)
        {
            WritePluginAddHelp(stdout);
            return 0;
        }

        string? effectiveId = mappedPluginIdOverride ?? pluginId;
        if (string.IsNullOrWhiteSpace(effectiveId))
        {
            await stderr.WriteLineAsync("Specify a NuGet plugin package ID (e.g., 'ravia add Acme.BarcodeScanner').").ConfigureAwait(false);
            return 2;
        }

        string baseDir = string.IsNullOrWhiteSpace(workingDirectory)
            ? Environment.CurrentDirectory
            : Path.GetFullPath(workingDirectory);

        PluginWorkflowService effectiveService = service ?? PluginWorkflowService.CreateDefault();
        var request = new RaviaPluginAddRequest(
            effectiveId,
            projectArg,
            baseDir,
            version,
            optional,
            manual,
            platforms,
            adapters,
            sources,
            offline,
            dryRun);

        RaviaPluginCommandReport report = await effectiveService.AddAsync(request, ct).ConfigureAwait(false);
        await PluginCommand.WriteCommandReportAsync(report, asJson, stdout, stderr).ConfigureAwait(false);
        return report.ExitCode;
    }

    internal static bool TryParseAdapterOverrideArg(
        string raw,
        out string? os,
        out RaviaPluginAdapterOverrideV1? spec,
        out string? error)
    {
        os = null;
        spec = null;
        error = null;

        int eq = raw.IndexOf('=');
        if (eq <= 0 || eq >= raw.Length - 1)
        {
            error = $"Invalid --adapter '{raw}'. Expected format '<os>=<PackageId>@<Version>'.";
            return false;
        }

        string osPart = raw[..eq].Trim().ToLowerInvariant();
        string rhs = raw[(eq + 1)..].Trim();
        int at = rhs.LastIndexOf('@');
        if (at <= 0 || at >= rhs.Length - 1)
        {
            error = $"Invalid --adapter '{raw}'. Expected exact version in '<os>=<PackageId>@<Version>'.";
            return false;
        }

        string pkg = rhs[..at].Trim();
        string ver = rhs[(at + 1)..].Trim();
        if (string.IsNullOrWhiteSpace(pkg) || !RaviaSemVer.TryParse(ver, out RaviaSemVer parsedVer))
        {
            error = $"Invalid --adapter '{raw}'. Package ID must be non-empty and version must be exact SemVer 2.0.0.";
            return false;
        }

        os = osPart;
        spec = new RaviaPluginAdapterOverrideV1
        {
            Package = pkg,
            Version = parsedVer.ToString(),
        };
        return true;
    }

    private static void WritePluginAddHelp(TextWriter stdout)
    {
        stdout.WriteLine("Usage: ravia add <PackageId> [options]");
        stdout.WriteLine("       ravia add <curated-alias> --plugin [options]");
        stdout.WriteLine();
        stdout.WriteLine("Resolve a Ravia plugin from configured NuGet feeds and write ravia.plugins.json, lock, and pre-restore props.");
        stdout.WriteLine();
        stdout.WriteLine("Options:");
        stdout.WriteLine("  --plugin                         Force NuGet plugin resolution mode (required to resolve curated aliases)");
        stdout.WriteLine("  --version <semver>               Install an exact plugin version");
        stdout.WriteLine("  --optional                       Allow portable fallback on targets without a native adapter");
        stdout.WriteLine("  --manual                         Disable automatic CNG UsePlugin(...) wiring");
        stdout.WriteLine("  --platforms <os1,os2>            Restrict plugin adapters and permissions to named OS targets");
        stdout.WriteLine("  --adapter <os=pkg@ver>           Explicit replacement adapter package for an OS target (repeatable)");
        stdout.WriteLine("  --source <path|url|name>         Explicit NuGet feed source (repeatable)");
        stdout.WriteLine("  --offline                        Resolve strictly from local sources and NuGet global packages cache");
        stdout.WriteLine("  -p, --project <path>             Target .csproj, .slnx, or workspace directory");
        stdout.WriteLine("  --dry-run                        Preview resolution, permissions, native assets, and edits without writing");
        stdout.WriteLine("  --json                           Emit camelCase JSON report");
        stdout.WriteLine("  -h, --help                       Show this help message");
    }

    private static bool TryUpgradeLegacyCoreCall(
        string original,
        string maskedBody,
        int bodyOffset,
        string paramName,
        string useMethod,
        string wiringBlock,
        string newline,
        out string updated)
    {
        // Match ONLY an unambiguous, top-level, standalone invocation statement (never assignments, lambdas,
        // nested blocks, parameterized calls, or invocations containing inline comments that would be discarded).
        var legacyCallRegex = new System.Text.RegularExpressions.Regex(
            $@"\b{System.Text.RegularExpressions.Regex.Escape(paramName)}\s*\.\s*{System.Text.RegularExpressions.Regex.Escape(useMethod)}\s*\(\s*\)\s*;",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        System.Text.RegularExpressions.MatchCollection matches = legacyCallRegex.Matches(maskedBody);
        if (matches.Count != 1)
        {
            updated = original;
            return false;
        }

        System.Text.RegularExpressions.Match legacyMatch = matches[0];

        // Require top-level statement position inside Configure(...) body (braceDepth == 0, preceded only by
        // block start, ';', or '}'), rejecting expression contexts (`var x = ...`, `_ = ...`, `() => ...`, etc.).
        int braceDepth = 0;
        for (int k = 0; k < legacyMatch.Index; k++)
        {
            if (maskedBody[k] == '{')
            {
                braceDepth++;
            }
            else if (maskedBody[k] == '}')
            {
                braceDepth--;
            }
        }

        int prevNonWs = legacyMatch.Index - 1;
        while (prevNonWs >= 0 && char.IsWhiteSpace(maskedBody[prevNonWs]))
        {
            prevNonWs--;
        }

        if (braceDepth != 0 || (prevNonWs >= 0 && maskedBody[prevNonWs] is not (';' or '}')))
        {
            updated = original;
            return false;
        }

        int absStart = bodyOffset + legacyMatch.Index;
        int absEnd = absStart + legacyMatch.Length;

        // Preserve any invocation containing comments inside the call itself rather than silently discarding them.
        ReadOnlySpan<char> originalCall = original.AsSpan(absStart, legacyMatch.Length);
        if (originalCall.Contains("/*", StringComparison.Ordinal) || originalCall.Contains("//", StringComparison.Ordinal))
        {
            updated = original;
            return false;
        }

        // If only indentation whitespace precedes the invocation on its line, replace from line start;
        // otherwise preserve preceding code/comments (e.g. `{ ` or `*/ `) and start `#if` on a new line (CS1040).
        int lineStart = original.LastIndexOf('\n', Math.Max(0, absStart - 1));
        int prefixStart = lineStart >= 0 ? lineStart + 1 : 0;
        bool onlyWhitespaceBefore = true;
        for (int k = prefixStart; k < absStart; k++)
        {
            if (original[k] is not (' ' or '\t'))
            {
                onlyWhitespaceBefore = false;
                break;
            }
        }

        int replaceStart = onlyWhitespaceBefore ? prefixStart : absStart;
        string replacementPrefix = onlyWhitespaceBefore ? string.Empty : newline;

        // Consume trailing whitespace + newline only when nothing else remains on the invocation's line.
        int replaceEnd = absEnd;
        int tail = absEnd;
        while (tail < original.Length && original[tail] is ' ' or '\t')
        {
            tail++;
        }

        if (tail < original.Length && original[tail] == '\r')
        {
            tail++;
            if (tail < original.Length && original[tail] == '\n')
            {
                tail++;
            }

            replaceEnd = tail;
        }
        else if (tail < original.Length && original[tail] == '\n')
        {
            replaceEnd = tail + 1;
        }

        updated = original[..replaceStart] + replacementPrefix + wiringBlock + original[replaceEnd..];
        return true;
    }

    private static int FindMatchingClosingBrace(string maskedSource, int openBraceIdx)
    {
        int depth = 0;
        for (int i = openBraceIdx; i < maskedSource.Length; i++)
        {
            char c = maskedSource[i];
            if (c == '{')
            {
                depth++;
            }
            else if (c == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return i;
                }
            }
        }

        return -1;
    }

    private static string MaskCSharpCommentsAndStrings(string source)
    {
        char[] chars = source.ToCharArray();
        int i = 0;
        int n = chars.Length;

        static void Blank(char[] buf, int idx)
        {
            if (buf[idx] != '\n' && buf[idx] != '\r')
            {
                buf[idx] = ' ';
            }
        }

        while (i < n)
        {
            // Single-line comment // ...
            if (chars[i] == '/' && i + 1 < n && chars[i + 1] == '/')
            {
                while (i < n && chars[i] != '\n')
                {
                    Blank(chars, i++);
                }

                continue;
            }

            // Multi-line comment /* ... */
            if (chars[i] == '/' && i + 1 < n && chars[i + 1] == '*')
            {
                Blank(chars, i++);
                Blank(chars, i++);
                while (i < n)
                {
                    if (chars[i] == '*' && i + 1 < n && chars[i + 1] == '/')
                    {
                        Blank(chars, i++);
                        Blank(chars, i++);
                        break;
                    }

                    Blank(chars, i++);
                }

                continue;
            }

            // Raw string literal """..."""
            if (chars[i] == '"' && i + 2 < n && chars[i + 1] == '"' && chars[i + 2] == '"')
            {
                int quoteCount = 0;
                while (i < n && chars[i] == '"')
                {
                    Blank(chars, i++);
                    quoteCount++;
                }

                while (i < n)
                {
                    if (chars[i] == '"')
                    {
                        int run = 0;
                        while (i + run < n && chars[i + run] == '"')
                        {
                            run++;
                        }

                        for (int k = 0; k < run; k++)
                        {
                            Blank(chars, i++);
                        }

                        if (run >= quoteCount)
                        {
                            break;
                        }
                    }
                    else
                    {
                        Blank(chars, i++);
                    }
                }

                continue;
            }

            // Verbatim string literal @"..." (or $@"..." / @$"...")
            if (chars[i] == '@' && i + 1 < n && chars[i + 1] == '"')
            {
                Blank(chars, i++);
                Blank(chars, i++);
                while (i < n)
                {
                    if (chars[i] == '"')
                    {
                        Blank(chars, i++);
                        if (i < n && chars[i] == '"')
                        {
                            Blank(chars, i++);
                            continue;
                        }

                        break;
                    }

                    Blank(chars, i++);
                }

                continue;
            }

            // Regular string literal "..."
            if (chars[i] == '"')
            {
                Blank(chars, i++);
                while (i < n)
                {
                    if (chars[i] == '\\' && i + 1 < n)
                    {
                        Blank(chars, i++);
                        Blank(chars, i++);
                        continue;
                    }

                    bool isEnd = chars[i] == '"';
                    Blank(chars, i++);
                    if (isEnd)
                    {
                        break;
                    }
                }

                continue;
            }

            // Char literal '...'
            if (chars[i] == '\'')
            {
                Blank(chars, i++);
                while (i < n)
                {
                    if (chars[i] == '\\' && i + 1 < n)
                    {
                        Blank(chars, i++);
                        Blank(chars, i++);
                        continue;
                    }

                    bool isEnd = chars[i] == '\'';
                    Blank(chars, i++);
                    if (isEnd)
                    {
                        break;
                    }
                }

                continue;
            }

            i++;
        }

        return new string(chars);
    }
}
