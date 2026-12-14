using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ravia.Cli.Cng;
using Ravia.Diagnostics;

namespace Ravia.Cli.Commands;

/// <summary>Single generated well-known manifest entry emitted by <c>ravia routes --well-known --json</c>.</summary>
internal sealed record WellKnownEmittedFile(
    string Host,
    string Kind,
    string Path);

/// <summary>Machine-readable output emitted by <c>ravia routes [--well-known] --json</c>.</summary>
internal sealed record RoutesCommandReport(
    string SchemaVersion,
    string ProjectPath,
    string AppleBundleId,
    string AndroidPackageName,
    IReadOnlyList<DiscoveredPageRoute> Routes,
    IReadOnlyList<string> HttpsHosts,
    IReadOnlyList<WellKnownEmittedFile> EmittedFiles,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Implements <c>ravia routes [--well-known]</c>: lists discovered <c>@page</c> routes across single and
/// <c>--split</c> workspaces and emits deterministic <c>.well-known/apple-app-site-association</c> and
/// <c>.well-known/assetlinks.json</c> manifests with zero-argv-secret <c>keytool</c> SHA-256 extraction.
/// </summary>
internal static partial class RoutesCommand
{
    [GeneratedRegex(@"SHA-?256\s*:\s*(?<fp>(?:[0-9A-Fa-f]{2}:){31}[0-9A-Fa-f]{2})", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex KeytoolSha256Regex();

    public static async Task<int> RunAsync(
        IReadOnlyList<string> args,
        TextWriter stdout,
        TextWriter stderr,
        IProcessCommandRunner runner,
        IDoctorEnvironment? doctorEnvironment = null,
        string? workingDirectory = null,
        CancellationToken ct = default)
    {
        if (!TryParseArgs(args, out RoutesOptions? options, out string? parseError))
        {
            await stderr.WriteLineAsync(parseError).ConfigureAwait(false);
            return 2;
        }

        if (options!.ShowHelp)
        {
            WriteHelp(stdout);
            return 0;
        }

        IDoctorEnvironment env = doctorEnvironment ?? SystemDoctorEnvironment.Instance;
        string baseDir = string.IsNullOrWhiteSpace(workingDirectory)
            ? Environment.CurrentDirectory
            : Path.GetFullPath(workingDirectory);

        if (!WellKnownGenerator.TryScanProject(options.ProjectArg, baseDir, out RouteProjectScanResult? scan, out string? scanError))
        {
            await stderr.WriteLineAsync(scanError).ConfigureAwait(false);
            return 2;
        }

        RouteProjectScanResult scanResult = scan!;
        IReadOnlyList<string> discoveredHosts = WellKnownGenerator.GetDistinctHttpsHosts(scanResult.DeepLinks);
        var emittedFiles = new List<WellKnownEmittedFile>();

        if (options.WellKnown)
        {
            string? normalizedTeamId = null;
            if (!string.IsNullOrWhiteSpace(options.TeamId))
            {
                if (!WellKnownGenerator.TryValidateTeamId(options.TeamId, out normalizedTeamId, out string? teamErr))
                {
                    await stderr.WriteLineAsync(teamErr).ConfigureAwait(false);
                    return 2;
                }
            }

            var fingerprints = new List<string>();
            for (int i = 0; i < options.Sha256Fingerprints.Count; i++)
            {
                if (!WellKnownGenerator.TryNormalizeSha256Fingerprint(options.Sha256Fingerprints[i], out string fp, out string? fpErr))
                {
                    await stderr.WriteLineAsync(fpErr).ConfigureAwait(false);
                    return 2;
                }

                if (!fingerprints.Contains(fp, StringComparer.Ordinal))
                {
                    fingerprints.Add(fp);
                }
            }

            if (!string.IsNullOrWhiteSpace(options.KeystorePath))
            {
                (bool ok, string? extractedFp, string? ksErr, int ksExit) = await ExtractKeystoreSha256Async(
                    options,
                    runner,
                    env,
                    ct).ConfigureAwait(false);
                if (!ok)
                {
                    await stderr.WriteLineAsync(ksErr).ConfigureAwait(false);
                    return ksExit;
                }

                if (!fingerprints.Contains(extractedFp!, StringComparer.Ordinal))
                {
                    fingerprints.Add(extractedFp!);
                }
            }

            if (normalizedTeamId is null && fingerprints.Count == 0)
            {
                await stderr.WriteLineAsync(
                    "Specify --team-id <10-char-ID> (for apple-app-site-association) and/or --sha256 <fingerprint> or --keystore <path> (for assetlinks.json).")
                    .ConfigureAwait(false);
                return 2;
            }

            // Resolve host scoping for AASA / multi-host emission.
            List<string?> targetHosts = [];
            bool perHostSubdirectories = false;

            if (!string.IsNullOrWhiteSpace(options.Host))
            {
                if (!RaviaPermissionCatalog.IsValidHost(options.Host))
                {
                    await stderr.WriteLineAsync($"Invalid --host '{options.Host}'.").ConfigureAwait(false);
                    return 2;
                }

                targetHosts.Add(options.Host.Trim().ToLowerInvariant());
            }
            else if (options.AllHosts)
            {
                if (discoveredHosts.Count == 0)
                {
                    await stderr.WriteLineAsync("--all-hosts specified, but no https <RaviaDeepLink Host=\"...\" /> items were found.").ConfigureAwait(false);
                    return 2;
                }

                for (int i = 0; i < discoveredHosts.Count; i++)
                {
                    if (!RaviaPermissionCatalog.IsValidHost(discoveredHosts[i]))
                    {
                        await stderr.WriteLineAsync($"Invalid https deep-link host '{discoveredHosts[i]}'.").ConfigureAwait(false);
                        return 2;
                    }

                    targetHosts.Add(discoveredHosts[i]);
                }

                perHostSubdirectories = true;
            }
            else if (discoveredHosts.Count > 1)
            {
                await stderr.WriteLineAsync(
                    $"Multiple https deep-link hosts found ({string.Join(", ", discoveredHosts)}). Pass --host <domain> to scope AASA output to one host, or --all-hosts to emit per-host folders.")
                    .ConfigureAwait(false);
                return 2;
            }
            else if (discoveredHosts.Count == 1)
            {
                targetHosts.Add(discoveredHosts[0]);
            }
            else
            {
                targetHosts.Add(null);
            }

            string outRoot = string.IsNullOrWhiteSpace(options.OutputDir)
                ? Path.Combine(baseDir, ".well-known")
                : Path.IsPathRooted(options.OutputDir)
                    ? Path.GetFullPath(options.OutputDir)
                    : Path.GetFullPath(Path.Combine(baseDir, options.OutputDir));

            Directory.CreateDirectory(outRoot);
            var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

            for (int h = 0; h < targetHosts.Count; h++)
            {
                string? host = targetHosts[h];
                string hostOutDir = perHostSubdirectories && host is not null
                    ? Path.GetFullPath(Path.Combine(outRoot, host))
                    : outRoot;

                if (perHostSubdirectories && !MacOsBundleBuilder.IsPathWithinBoundary(hostOutDir, outRoot))
                {
                    await stderr.WriteLineAsync($"Host '{host}' resolved outside output directory boundary.").ConfigureAwait(false);
                    return 2;
                }

                Directory.CreateDirectory(hostOutDir);

                if (normalizedTeamId is not null)
                {
                    IReadOnlyList<string> aasaPaths = WellKnownGenerator.ResolveAasaPathsForHost(
                        host,
                        scanResult.Routes,
                        scanResult.DeepLinks);
                    AppleAppSiteAssociationDocument aasaDoc = WellKnownGenerator.BuildAasaDocument(
                        normalizedTeamId,
                        scanResult.AppleBundleId,
                        aasaPaths);
                    string aasaJson = JsonSerializer.Serialize(
                        aasaDoc,
                        RaviaCliJsonContext.Default.AppleAppSiteAssociationDocument);
                    string aasaPath = Path.Combine(hostOutDir, "apple-app-site-association");
                    await File.WriteAllTextAsync(aasaPath, aasaJson + "\n", utf8NoBom, ct).ConfigureAwait(false);
                    emittedFiles.Add(new WellKnownEmittedFile(host ?? "*", "apple-app-site-association", aasaPath));
                }

                if (fingerprints.Count > 0)
                {
                    IReadOnlyList<AndroidAssetLinkStatement> assetLinks = WellKnownGenerator.BuildAssetLinksDocument(
                        scanResult.AndroidPackageName,
                        fingerprints);
                    string assetLinksJson = JsonSerializer.Serialize(
                        assetLinks,
                        RaviaCliJsonContext.Default.IReadOnlyListAndroidAssetLinkStatement);
                    string assetLinksPath = Path.Combine(hostOutDir, "assetlinks.json");
                    await File.WriteAllTextAsync(assetLinksPath, assetLinksJson + "\n", utf8NoBom, ct).ConfigureAwait(false);
                    emittedFiles.Add(new WellKnownEmittedFile(host ?? "*", "assetlinks.json", assetLinksPath));
                }
            }
        }

        var report = new RoutesCommandReport(
            SchemaVersion: "1.0",
            ProjectPath: scanResult.RootProjectPath,
            AppleBundleId: scanResult.AppleBundleId,
            AndroidPackageName: scanResult.AndroidPackageName,
            Routes: scanResult.Routes,
            HttpsHosts: discoveredHosts,
            EmittedFiles: emittedFiles,
            Warnings: scanResult.Warnings);

        if (options.AsJson)
        {
            string json = JsonSerializer.Serialize(report, RaviaCliJsonContext.Default.RoutesCommandReport);
            await stdout.WriteLineAsync(json).ConfigureAwait(false);
        }
        else
        {
            await WriteHumanOutputAsync(report, stdout).ConfigureAwait(false);
        }

        return 0;
    }

    private static async Task<(bool Ok, string? Fingerprint, string? Error, int ExitCode)> ExtractKeystoreSha256Async(
        RoutesOptions options,
        IProcessCommandRunner runner,
        IDoctorEnvironment env,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(options.KeystorePassEnv) && string.IsNullOrWhiteSpace(options.KeystorePassFile))
        {
            return (false, null, "Using --keystore requires --keystore-pass-env <VAR> or --keystore-pass-file <path> (raw password flags are rejected for security).", 2);
        }

        if (!string.IsNullOrWhiteSpace(options.KeystorePassEnv) && !string.IsNullOrWhiteSpace(options.KeystorePassFile))
        {
            return (false, null, "Specify either --keystore-pass-env or --keystore-pass-file, not both.", 2);
        }

        if (!string.IsNullOrWhiteSpace(options.KeystorePassEnv))
        {
            string? val = env.GetEnvironmentVariable(options.KeystorePassEnv);
            if (string.IsNullOrEmpty(val))
            {
                return (false, null, $"Environment variable '{options.KeystorePassEnv}' is unset or empty.", 2);
            }
        }
        else if (!env.FileExists(options.KeystorePassFile!))
        {
            return (false, null, $"Keystore password file not found: '{options.KeystorePassFile}'.", 2);
        }

        var args = new List<string> { "-list", "-v", "-keystore", options.KeystorePath! };
        if (!string.IsNullOrWhiteSpace(options.KeyAlias))
        {
            args.Add("-alias");
            args.Add(options.KeyAlias);
        }

        if (!string.IsNullOrWhiteSpace(options.KeystorePassEnv))
        {
            args.Add($"-storepass:env");
            args.Add(options.KeystorePassEnv);
        }
        else
        {
            args.Add($"-storepass:file");
            args.Add(options.KeystorePassFile!);
        }

        ProcessCommandResult res = await runner.RunAsync("keytool", args, ct).ConfigureAwait(false);
        if (res.ExitCode != 0)
        {
            string detail = !string.IsNullOrWhiteSpace(res.StandardError) ? res.StandardError.Trim() : res.StandardOutput.Trim();
            return (false, null, $"keytool failed ({res.ExitCode}): {detail}", 1);
        }

        Match m = KeytoolSha256Regex().Match(res.StandardOutput);
        if (!m.Success)
        {
            return (false, null, "Could not locate SHA256 certificate fingerprint in keytool output.", 1);
        }

        if (!WellKnownGenerator.TryNormalizeSha256Fingerprint(m.Groups["fp"].Value, out string normalized, out string? normErr))
        {
            return (false, null, normErr, 1);
        }

        return (true, normalized, null, 0);
    }

    private static async Task WriteHumanOutputAsync(RoutesCommandReport report, TextWriter stdout)
    {
        await stdout.WriteLineAsync($"Routes ({report.Routes.Count}) | Apple: {report.AppleBundleId} | Android: {report.AndroidPackageName}").ConfigureAwait(false);
        for (int i = 0; i < report.Routes.Count; i++)
        {
            DiscoveredPageRoute r = report.Routes[i];
            await stdout.WriteLineAsync($"  {r.RawTemplate,-28} -> {r.AasaPattern,-24} ({r.ComponentName})").ConfigureAwait(false);
        }

        if (report.EmittedFiles.Count > 0)
        {
            await stdout.WriteLineAsync("Emitted well-known manifests:").ConfigureAwait(false);
            for (int i = 0; i < report.EmittedFiles.Count; i++)
            {
                WellKnownEmittedFile f = report.EmittedFiles[i];
                await stdout.WriteLineAsync($"  [{f.Host}] {f.Kind}: {f.Path}").ConfigureAwait(false);
            }
        }
    }

    private sealed class RoutesOptions
    {
        public string? ProjectArg { get; init; }
        public bool WellKnown { get; init; }
        public string? Host { get; init; }
        public bool AllHosts { get; init; }
        public string? TeamId { get; init; }
        public IReadOnlyList<string> Sha256Fingerprints { get; init; } = Array.Empty<string>();
        public string? KeystorePath { get; init; }
        public string? KeyAlias { get; init; }
        public string? KeystorePassEnv { get; init; }
        public string? KeystorePassFile { get; init; }
        public string? OutputDir { get; init; }
        public bool AsJson { get; init; }
        public bool ShowHelp { get; init; }
    }

    private static bool TryParseArgs(IReadOnlyList<string> args, out RoutesOptions? options, out string? error)
    {
        options = null;
        error = null;

        string? projectArg = null;
        bool wellKnown = false;
        string? host = null;
        bool allHosts = false;
        string? teamId = null;
        var sha256s = new List<string>();
        string? keystorePath = null;
        string? keyAlias = null;
        string? keystorePassEnv = null;
        string? keystorePassFile = null;
        string? outputDir = null;
        bool asJson = false;
        bool showHelp = false;

        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];
            int eqIdx = arg.IndexOf('=');
            string flagName = eqIdx > 0 && arg.StartsWith("-", StringComparison.Ordinal) ? arg[..eqIdx] : arg;

            if (flagName is "--keystore-pass" or "--storepass" or "--password")
            {
                error = $"Refusing raw secret option '{flagName}' on argv. Use --keystore-pass-env <VAR> or --keystore-pass-file <path> instead.";
                return false;
            }

            switch (arg)
            {
                case "-h":
                case "--help":
                    showHelp = true;
                    break;
                case "--well-known":
                    wellKnown = true;
                    break;
                case "--all-hosts":
                    allHosts = true;
                    break;
                case "--json":
                    asJson = true;
                    break;
                case "-p":
                case "--project":
                    if (!TryReadArgValue(args, ref i, arg, out projectArg, out error)) return false;
                    break;
                case "--host":
                    if (!TryReadArgValue(args, ref i, arg, out host, out error)) return false;
                    break;
                case "--team-id":
                    if (!TryReadArgValue(args, ref i, arg, out teamId, out error)) return false;
                    break;
                case "--sha256":
                    if (!TryReadArgValue(args, ref i, arg, out string? fp, out error)) return false;
                    sha256s.Add(fp!);
                    break;
                case "--keystore":
                    if (!TryReadArgValue(args, ref i, arg, out keystorePath, out error)) return false;
                    break;
                case "--key-alias":
                    if (!TryReadArgValue(args, ref i, arg, out keyAlias, out error)) return false;
                    break;
                case "--keystore-pass-env":
                    if (!TryReadArgValue(args, ref i, arg, out keystorePassEnv, out error)) return false;
                    break;
                case "--keystore-pass-file":
                    if (!TryReadArgValue(args, ref i, arg, out keystorePassFile, out error)) return false;
                    break;
                case "-o":
                case "--output":
                    if (!TryReadArgValue(args, ref i, arg, out outputDir, out error)) return false;
                    break;
                default:
                    if (arg.StartsWith("-", StringComparison.Ordinal))
                    {
                        error = $"Unknown option '{flagName}'. Run 'ravia routes --help' for usage.";
                        return false;
                    }

                    if (projectArg is not null)
                    {
                        error = $"Unexpected extra argument '{arg}'.";
                        return false;
                    }

                    projectArg = arg;
                    break;
            }
        }

        options = new RoutesOptions
        {
            ProjectArg = projectArg,
            WellKnown = wellKnown,
            Host = host,
            AllHosts = allHosts,
            TeamId = teamId,
            Sha256Fingerprints = sha256s,
            KeystorePath = keystorePath,
            KeyAlias = keyAlias,
            KeystorePassEnv = keystorePassEnv,
            KeystorePassFile = keystorePassFile,
            OutputDir = outputDir,
            AsJson = asJson,
            ShowHelp = showHelp,
        };
        return true;
    }

    private static bool TryReadArgValue(IReadOnlyList<string> args, ref int idx, string flag, out string? value, out string? error)
    {
        value = null;
        error = null;
        if (idx + 1 >= args.Count)
        {
            error = $"Missing value for '{flag}'.";
            return false;
        }

        value = args[++idx];
        return true;
    }

    private static void WriteHelp(TextWriter stdout)
    {
        stdout.WriteLine("Usage: ravia routes [options]");
        stdout.WriteLine();
        stdout.WriteLine("Inspect @page routes and export Apple Universal Links (AASA) & Android App Links (assetlinks.json) manifests.");
        stdout.WriteLine();
        stdout.WriteLine("Options:");
        stdout.WriteLine("  -p, --project <path>           Target .csproj, .slnx, or directory (default: current directory)");
        stdout.WriteLine("  --well-known                   Emit apple-app-site-association and/or assetlinks.json");
        stdout.WriteLine("  --host <domain>                Scope AASA output to a specific https deep-link host");
        stdout.WriteLine("  --all-hosts                    Emit per-host subdirectories for all https <RaviaDeepLink> hosts");
        stdout.WriteLine("  --team-id <10-char-ID>         Apple Developer Team ID for apple-app-site-association");
        stdout.WriteLine("  --sha256 <AA:BB:...>           Android signing certificate SHA-256 fingerprint (repeatable)");
        stdout.WriteLine("  --keystore <path>              Extract SHA-256 fingerprint via keytool (zero-argv secrets)");
        stdout.WriteLine("  --key-alias <alias>            Optional key alias for --keystore");
        stdout.WriteLine("  --keystore-pass-env <VAR>      Environment variable holding the keystore password");
        stdout.WriteLine("  --keystore-pass-file <path>    File holding the keystore password");
        stdout.WriteLine("  -o, --output <dir>             Output directory (default: ./.well-known)");
        stdout.WriteLine("  --json                         Emit camelCase JSON output");
        stdout.WriteLine("  -h, --help                     Show this help message");
    }
}
