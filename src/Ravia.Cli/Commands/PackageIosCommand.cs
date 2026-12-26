using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using Ravia.Diagnostics;

namespace Ravia.Cli.Commands;

/// <summary>Machine-readable output emitted by <c>ravia package ios --json</c>.</summary>
internal sealed record PackageIosReport(
    string SchemaVersion,
    string ProjectPath,
    string TargetFramework,
    string Configuration,
    string Rid,
    bool Signed,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? CodesignIdentity,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? ProvisioningProfile,
    bool Verified,
    bool ValidatedWithAppStore,
    string IpaPath,
    IReadOnlyList<string> Warnings,
    int ExitCode);

/// <summary>
/// Implements <c>ravia package ios</c>: drives <c>Microsoft.iOS.Sdk</c> (<c>-p:BuildIpa=true</c>,
/// <c>CodesignKey</c>/<c>CodesignProvision</c>/<c>IpaPackageDir</c>, or <c>--unsigned</c>),
/// extracts <c>Payload/&lt;App&gt;.app</c> with Zip-Slip confinement to verify via
/// <c>codesign --verify --deep --strict</c>, and supports zero-argv-secret <c>xcrun altool --validate-app</c>
/// via Keychain profile or <c>0700</c> <c>API_PRIVATE_KEYS_DIR</c>.
/// </summary>
internal static class PackageIosCommand
{
    public static async Task<int> RunAsync(
        IReadOnlyList<string> args,
        TextWriter stdout,
        TextWriter stderr,
        IProcessCommandRunner runner,
        IDoctorEnvironment? environment = null,
        CancellationToken ct = default)
    {
        IDoctorEnvironment env = environment ?? SystemDoctorEnvironment.Instance;
        if (!TryParseArgs(args, out IosPackageOptions? options, out string? parseError))
        {
            await stderr.WriteLineAsync(parseError).ConfigureAwait(false);
            return 2;
        }

        if (options!.ShowHelp)
        {
            WriteHelp(stdout);
            return 0;
        }

        if (!env.IsMacOS)
        {
            await stderr.WriteLineAsync("iOS .ipa packaging requires a macOS host with Xcode and Microsoft.iOS.Sdk.").ConfigureAwait(false);
            return 2;
        }

        bool signed = !options.Unsigned;
        if (signed && (string.IsNullOrWhiteSpace(options.CodesignIdentity) || string.IsNullOrWhiteSpace(options.ProvisioningProfile)))
        {
            await stderr.WriteLineAsync("Signed iOS packaging requires both --codesign-identity and --provisioning-profile (or pass --unsigned).").ConfigureAwait(false);
            return 2;
        }

        if (options.Validate)
        {
            bool hasProfile = !string.IsNullOrWhiteSpace(options.NotaryProfile);
            bool hasApiKey = !string.IsNullOrWhiteSpace(options.ApiKeyId) && !string.IsNullOrWhiteSpace(options.ApiIssuer);
            if (!hasProfile && !hasApiKey)
            {
                await stderr.WriteLineAsync("--validate requires either --notary-profile <profile> or --api-key-id <ID> --api-issuer <UUID>.").ConfigureAwait(false);
                return 2;
            }

            if (hasProfile && hasApiKey)
            {
                await stderr.WriteLineAsync("Specify either --notary-profile or --api-key-id/--api-issuer for --validate, not both.").ConfigureAwait(false);
                return 2;
            }

            if (hasApiKey && !IsValidAsciiAlphanumeric(options.ApiKeyId))
            {
                await stderr.WriteLineAsync($"Invalid --api-key-id '{options.ApiKeyId}': expected non-empty ASCII alphanumeric characters.").ConfigureAwait(false);
                return 2;
            }

            if (!string.IsNullOrWhiteSpace(options.ApiKeyPath) && !env.FileExists(Path.GetFullPath(options.ApiKeyPath)))
            {
                await stderr.WriteLineAsync($"App Store Connect API key file not found: '{options.ApiKeyPath}'.").ConfigureAwait(false);
                return 2;
            }
        }

        if (!RunProjectResolver.TryResolve(
            options.ProjectArg,
            RunTarget.Ios,
            env,
            workingDirectory: null,
            out ResolvedRunProject? resolved,
            out string? projectError))
        {
            await stderr.WriteLineAsync(projectError).ConfigureAwait(false);
            return 2;
        }

        string tfm = !string.IsNullOrWhiteSpace(options.FrameworkOverride)
            ? options.FrameworkOverride.Trim()
            : resolved!.TargetFramework ?? "net11.0-ios";

        string tempRoot = Path.Combine(Path.GetTempPath(), $"ravia-pkg-ios-{Guid.NewGuid():N}");
        string tempIpaDir = Path.Combine(tempRoot, "ipa");
        string tempExtractDir = Path.Combine(tempRoot, "extract");
        string? tempApiKeyDir = null;

        var warnings = new List<string>();
        bool verified = false;
        bool validatedWithAppStore = false;
        string finalIpaPath;

        try
        {
            Directory.CreateDirectory(tempIpaDir);

            var publishArgs = new List<string>
            {
                "publish",
                resolved!.ProjectPath,
                "-f", tfm,
                "-c", options.Configuration,
                "-r", "ios-arm64",
                "-p:BuildIpa=true",
                $"-p:IpaPackageDir={tempIpaDir}",
            };
            if (resolved.IsMultiTargetSingleProject)
            {
                // Without the filter the desktop target is restored for ios-arm64 too, which fails with NativeAOT.
                publishArgs.Add("-p:RaviaTargets=ios");
            }

            if (signed)
            {
                publishArgs.Add($"-p:CodesignKey={options.CodesignIdentity}");
                publishArgs.Add($"-p:CodesignProvision={options.ProvisioningProfile}");
            }
            else
            {
                publishArgs.Add("-p:EnableCodeSigning=false");
                publishArgs.Add("-p:_RequireCodeSigning=false");
            }

            ProcessCommandResult pubRes = await runner.RunAsync("dotnet", publishArgs, ct).ConfigureAwait(false);
            if (pubRes.ExitCode != 0)
            {
                string detail = FirstNonEmpty(pubRes.StandardError, pubRes.StandardOutput) ?? "dotnet publish failed.";
                await stderr.WriteLineAsync($"iOS .ipa publish failed ({pubRes.ExitCode}): {detail}").ConfigureAwait(false);
                return 1;
            }

            string[] ipas = Directory.GetFiles(tempIpaDir, "*.ipa", SearchOption.AllDirectories)
                .OrderBy(static p => p, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (ipas.Length == 0)
            {
                await stderr.WriteLineAsync($"dotnet publish succeeded but no .ipa file was produced in '{tempIpaDir}'.").ConfigureAwait(false);
                return 1;
            }

            // Validate ZIP entries against Zip-Slip and verify codesign inside temp dir BEFORE copying to --output.
            Directory.CreateDirectory(tempExtractDir);
            if (!TryExtractPayloadAppSafe(ipas[0], tempExtractDir, out string? extractedAppPath, out string? extractError))
            {
                await stderr.WriteLineAsync(extractError).ConfigureAwait(false);
                return 1;
            }

            if (signed && !options.NoVerify)
            {
                ProcessCommandResult verifyRes = await runner.RunAsync(
                    "codesign",
                    ["--verify", "--deep", "--strict", extractedAppPath!],
                    ct).ConfigureAwait(false);
                if (verifyRes.ExitCode != 0)
                {
                    await stderr.WriteLineAsync(
                        $"codesign --verify --deep --strict failed for '{Path.GetFileName(extractedAppPath)}' ({verifyRes.ExitCode}): {FirstNonEmpty(verifyRes.StandardError, verifyRes.StandardOutput)}")
                        .ConfigureAwait(false);
                    return 1;
                }

                verified = true;
            }

            finalIpaPath = ResolveOutputIpaPath(options.OutputPath, resolved.AssemblyName);
            string? outDir = Path.GetDirectoryName(finalIpaPath);
            if (!string.IsNullOrWhiteSpace(outDir))
            {
                Directory.CreateDirectory(outDir);
            }

            File.Copy(ipas[0], finalIpaPath, overwrite: true);

            if (options.Validate)
            {
                (bool valOk, string? valErr, tempApiKeyDir) = await RunAltoolValidateAsync(
                    finalIpaPath,
                    options,
                    runner,
                    tempRoot,
                    ct).ConfigureAwait(false);
                if (!valOk)
                {
                    await stderr.WriteLineAsync(valErr).ConfigureAwait(false);
                    return 1;
                }

                validatedWithAppStore = true;
            }
        }
        finally
        {
            TryDeleteDirectoryQuietly(tempApiKeyDir);
            TryDeleteDirectoryQuietly(tempRoot);
        }

        var report = new PackageIosReport(
            SchemaVersion: "1.0",
            ProjectPath: resolved!.ProjectPath,
            TargetFramework: tfm,
            Configuration: options.Configuration,
            Rid: "ios-arm64",
            Signed: signed,
            CodesignIdentity: signed ? options.CodesignIdentity : null,
            ProvisioningProfile: signed ? options.ProvisioningProfile : null,
            Verified: verified,
            ValidatedWithAppStore: validatedWithAppStore,
            IpaPath: finalIpaPath,
            Warnings: warnings,
            ExitCode: 0);

        if (options.AsJson)
        {
            string json = JsonSerializer.Serialize(report, RaviaCliJsonContext.Default.PackageIosReport);
            await stdout.WriteLineAsync(json).ConfigureAwait(false);
        }
        else
        {
            await stdout.WriteLineAsync($"Packaged iOS IPA: {finalIpaPath} (signed={signed}, verified={verified}, validated={validatedWithAppStore})").ConfigureAwait(false);
        }

        return 0;
    }

    /// <summary>
    /// Safely extracts an <c>.ipa</c> archive into <paramref name="extractRoot"/> while rejecting Zip-Slip
    /// path traversal entries, then returns the extracted <c>Payload/&lt;App&gt;.app</c> directory.
    /// </summary>
    internal static bool TryExtractPayloadAppSafe(
        string ipaPath,
        string extractRoot,
        out string? appBundlePath,
        out string? error)
    {
        appBundlePath = null;
        error = null;

        string rootFull = Path.GetFullPath(extractRoot);
        try
        {
            using ZipArchive archive = ZipFile.OpenRead(ipaPath);
            for (int i = 0; i < archive.Entries.Count; i++)
            {
                ZipArchiveEntry entry = archive.Entries[i];
                string entryName = entry.FullName.Replace('\\', '/');
                if (string.IsNullOrEmpty(entryName))
                {
                    continue;
                }

                if (Path.IsPathRooted(entryName) ||
                    entryName.StartsWith("/", StringComparison.Ordinal) ||
                    entryName.Split('/').Any(static seg => seg == ".."))
                {
                    error = $"Refusing unsafe IPA archive entry '{entry.FullName}' (Zip-Slip path traversal detected).";
                    return false;
                }

                string destFull = Path.GetFullPath(Path.Combine(rootFull, entryName));
                if (!MacOsBundleBuilder.IsPathWithinBoundary(destFull, rootFull))
                {
                    error = $"Refusing IPA archive entry '{entry.FullName}' resolving outside extraction root.";
                    return false;
                }

                if (entryName.EndsWith('/'))
                {
                    Directory.CreateDirectory(destFull);
                }
                else
                {
                    string? parent = Path.GetDirectoryName(destFull);
                    if (!string.IsNullOrWhiteSpace(parent))
                    {
                        Directory.CreateDirectory(parent);
                    }

                    entry.ExtractToFile(destFull, overwrite: true);
                }
            }
        }
        catch (InvalidDataException ex)
        {
            error = $"Invalid .ipa ZIP archive '{ipaPath}': {ex.Message}";
            return false;
        }

        string payloadDir = Path.Combine(rootFull, "Payload");
        if (!Directory.Exists(payloadDir))
        {
            error = $"IPA '{ipaPath}' does not contain a Payload/ directory.";
            return false;
        }

        string[] apps = Directory.GetDirectories(payloadDir, "*.app", SearchOption.TopDirectoryOnly)
            .OrderBy(static p => p, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (apps.Length == 0)
        {
            error = $"IPA '{ipaPath}' does not contain a Payload/<App>.app bundle.";
            return false;
        }

        appBundlePath = apps[0];
        return true;
    }

    private static async Task<(bool Ok, string? Error, string? TempKeyDir)> RunAltoolValidateAsync(
        string ipaPath,
        IosPackageOptions options,
        IProcessCommandRunner runner,
        string tempRoot,
        CancellationToken ct)
    {
        string? tempKeyDir = null;
        var args = new List<string> { "altool", "--validate-app", "-f", ipaPath, "-t", "ios" };
        Dictionary<string, string>? envOverrides = null;

        if (!string.IsNullOrWhiteSpace(options.NotaryProfile))
        {
            args.Add("--keychain-profile");
            args.Add(options.NotaryProfile);
        }
        else
        {
            args.Add("--apiKey");
            args.Add(options.ApiKeyId!);
            args.Add("--apiIssuer");
            args.Add(options.ApiIssuer!);

            if (!string.IsNullOrWhiteSpace(options.ApiKeyPath))
            {
                tempKeyDir = Path.Combine(tempRoot, "private-keys");
                CreateRestrictedDirectory0700(tempKeyDir);
                string stagedKey = Path.GetFullPath(Path.Combine(tempKeyDir, $"AuthKey_{options.ApiKeyId}.p8"));
                if (!MacOsBundleBuilder.IsPathWithinBoundary(stagedKey, tempKeyDir))
                {
                    return (false, $"Invalid --api-key-id '{options.ApiKeyId}': staged key path escapes temporary key directory.", tempKeyDir);
                }

                CopyFileRestricted0600(Path.GetFullPath(options.ApiKeyPath), stagedKey);
                envOverrides = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["API_PRIVATE_KEYS_DIR"] = tempKeyDir,
                };
            }
        }

        ProcessCommandResult res = await ProcessCommandExtensions.RunWithEnvironmentAsync(
            runner,
            "xcrun",
            args,
            envOverrides,
            ct).ConfigureAwait(false);
        if (res.ExitCode != 0)
        {
            return (false, $"xcrun altool --validate-app failed ({res.ExitCode}): {FirstNonEmpty(res.StandardError, res.StandardOutput)}", tempKeyDir);
        }

        return (true, null, tempKeyDir);
    }

    private static void CreateRestrictedDirectory0700(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        else
        {
            Directory.CreateDirectory(path);
        }
    }

    private static void CopyFileRestricted0600(string sourcePath, string destPath)
    {
        byte[] content = File.ReadAllBytes(sourcePath);
        var opts = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
        };
        if (!OperatingSystem.IsWindows())
        {
            opts.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using var fs = new FileStream(destPath, opts);
        fs.Write(content);
    }

    private static string ResolveOutputIpaPath(string? outputArg, string assemblyName)
    {
        if (string.IsNullOrWhiteSpace(outputArg))
        {
            return Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, "dist", $"{assemblyName}.ipa"));
        }

        string full = Path.GetFullPath(outputArg);
        return full.EndsWith(".ipa", StringComparison.OrdinalIgnoreCase)
            ? full
            : Path.Combine(full, $"{assemblyName}.ipa");
    }

    private static void TryDeleteDirectoryQuietly(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // Best-effort temp cleanup.
        }
    }

    private static bool IsValidAsciiAlphanumeric(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        for (int i = 0; i < value.Length; i++)
        {
            if (!char.IsAsciiLetterOrDigit(value[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static string? FirstNonEmpty(string? a, string? b) =>
        !string.IsNullOrWhiteSpace(a) ? a.Trim() : !string.IsNullOrWhiteSpace(b) ? b.Trim() : null;

    private sealed class IosPackageOptions
    {
        public string? ProjectArg { get; init; }
        public string Configuration { get; init; } = "Release";
        public string? FrameworkOverride { get; init; }
        public string? CodesignIdentity { get; init; }
        public string? ProvisioningProfile { get; init; }
        public bool Unsigned { get; init; }
        public bool NoVerify { get; init; }
        public bool Validate { get; init; }
        public string? NotaryProfile { get; init; }
        public string? ApiKeyId { get; init; }
        public string? ApiIssuer { get; init; }
        public string? ApiKeyPath { get; init; }
        public string? OutputPath { get; init; }
        public bool AsJson { get; init; }
        public bool ShowHelp { get; init; }
    }

    private static bool TryParseArgs(IReadOnlyList<string> args, out IosPackageOptions? options, out string? error)
    {
        options = null;
        error = null;

        string? projectArg = null;
        string? configuration = "Release";
        string? framework = null;
        string? codesignIdentity = null;
        string? provisioningProfile = null;
        bool unsigned = false;
        bool noVerify = false;
        bool validate = false;
        string? notaryProfile = null;
        string? apiKeyId = null;
        string? apiIssuer = null;
        string? apiKeyPath = null;
        string? outputPath = null;
        bool asJson = false;
        bool showHelp = false;

        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];
            int eqIdx = arg.IndexOf('=');
            string flagName = eqIdx > 0 && arg.StartsWith("-", StringComparison.Ordinal) ? arg[..eqIdx] : arg;

            if (flagName is "--password" or "--apple-password" or "--keystore-pass" or "--key-pass")
            {
                error = $"Refusing raw secret option '{flagName}' on argv. Use --notary-profile (Keychain) or --api-key-id / --api-issuer / --api-key <path.p8> instead.";
                return false;
            }

            switch (arg)
            {
                case "-h":
                case "--help":
                    showHelp = true;
                    break;
                case "--unsigned":
                    unsigned = true;
                    break;
                case "--no-verify":
                    noVerify = true;
                    break;
                case "--validate":
                    validate = true;
                    break;
                case "--json":
                    asJson = true;
                    break;
                case "-p":
                case "--project":
                    if (!TryReadArg(args, ref i, arg, out projectArg, out error)) return false;
                    break;
                case "-c":
                case "--configuration":
                    if (!TryReadArg(args, ref i, arg, out configuration, out error)) return false;
                    break;
                case "-f":
                case "--framework":
                    if (!TryReadArg(args, ref i, arg, out framework, out error)) return false;
                    break;
                case "--codesign-identity":
                    if (!TryReadArg(args, ref i, arg, out codesignIdentity, out error)) return false;
                    break;
                case "--provisioning-profile":
                    if (!TryReadArg(args, ref i, arg, out provisioningProfile, out error)) return false;
                    break;
                case "--notary-profile":
                    if (!TryReadArg(args, ref i, arg, out notaryProfile, out error)) return false;
                    break;
                case "--api-key-id":
                    if (!TryReadArg(args, ref i, arg, out apiKeyId, out error)) return false;
                    break;
                case "--api-issuer":
                    if (!TryReadArg(args, ref i, arg, out apiIssuer, out error)) return false;
                    break;
                case "--api-key":
                    if (!TryReadArg(args, ref i, arg, out apiKeyPath, out error)) return false;
                    break;
                case "-o":
                case "--output":
                    if (!TryReadArg(args, ref i, arg, out outputPath, out error)) return false;
                    break;
                default:
                    if (arg.StartsWith("-", StringComparison.Ordinal))
                    {
                        error = $"Unknown option '{flagName}'. Run 'ravia package ios --help' for usage.";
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

        options = new IosPackageOptions
        {
            ProjectArg = projectArg,
            Configuration = configuration ?? "Release",
            FrameworkOverride = framework,
            CodesignIdentity = codesignIdentity,
            ProvisioningProfile = provisioningProfile,
            Unsigned = unsigned,
            NoVerify = noVerify,
            Validate = validate,
            NotaryProfile = notaryProfile,
            ApiKeyId = apiKeyId,
            ApiIssuer = apiIssuer,
            ApiKeyPath = apiKeyPath,
            OutputPath = outputPath,
            AsJson = asJson,
            ShowHelp = showHelp,
        };
        return true;
    }

    private static bool TryReadArg(IReadOnlyList<string> args, ref int idx, string flag, out string? value, out string? error)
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
        stdout.WriteLine("Usage: ravia package ios [options]");
        stdout.WriteLine();
        stdout.WriteLine("Build, sign, verify (codesign on extracted Payload/<App>.app), and optionally validate an iOS .ipa.");
        stdout.WriteLine();
        stdout.WriteLine("Options:");
        stdout.WriteLine("  -p, --project <path>             Target .csproj, .slnx, or directory");
        stdout.WriteLine("  -c, --configuration <cfg>        Build configuration (default: Release)");
        stdout.WriteLine("  -f, --framework <tfm>            Explicit iOS TargetFramework override");
        stdout.WriteLine("  --codesign-identity <identity>   Apple Distribution / Development signing identity (CodesignKey)");
        stdout.WriteLine("  --provisioning-profile <name>    Provisioning profile name or UUID (CodesignProvision)");
        stdout.WriteLine("  --unsigned                       Build an unsigned .ipa (EnableCodeSigning=false)");
        stdout.WriteLine("  --no-verify                      Skip codesign --verify --deep --strict");
        stdout.WriteLine("  --validate                       Validate the .ipa via xcrun altool --validate-app");
        stdout.WriteLine("  --notary-profile <profile>       Keychain profile name for altool --validate-app");
        stdout.WriteLine("  --api-key-id <ID>                App Store Connect API Key ID");
        stdout.WriteLine("  --api-issuer <UUID>              App Store Connect API Issuer UUID");
        stdout.WriteLine("  --api-key <path.p8>              Path to AuthKey .p8 file (staged into 0700 API_PRIVATE_KEYS_DIR)");
        stdout.WriteLine("  -o, --output <path>              Output .ipa path or directory (default: ./dist/<App>.ipa)");
        stdout.WriteLine("  --json                           Emit camelCase JSON report");
        stdout.WriteLine("  -h, --help                       Show this help message");
    }
}
