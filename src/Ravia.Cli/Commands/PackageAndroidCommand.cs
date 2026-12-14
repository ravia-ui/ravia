using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml.Linq;
using Ravia.Diagnostics;

namespace Ravia.Cli.Commands;

/// <summary>Machine-readable output emitted by <c>ravia package android --json</c>.</summary>
internal sealed record PackageAndroidReport(
    string SchemaVersion,
    string ProjectPath,
    string TargetFramework,
    string Configuration,
    string Format,
    bool Signed,
    bool Verified,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? AabPath,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? ApkPath,
    IReadOnlyList<string> Warnings,
    int ExitCode);

/// <summary>
/// Implements <c>ravia package android</c>: builds signed or unsigned Android <c>.aab</c>/<c>.apk</c>
/// artifacts with strict zero-argv-secret hygiene via an atomic <c>0600</c>
/// <c>CustomAfterMicrosoftCommonProps</c> file, MSBuild property escaping, explicit <c>-o &lt;tempPublishDir&gt;</c>
/// (immune to <c>UseArtifactsOutput</c>), and <c>jarsigner</c>/<c>apksigner</c> verification.
/// </summary>
internal static class PackageAndroidCommand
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
        if (!TryParseArgs(args, out AndroidPackageOptions? options, out string? parseError))
        {
            await stderr.WriteLineAsync(parseError).ConfigureAwait(false);
            return 2;
        }

        if (options!.ShowHelp)
        {
            WriteHelp(stdout);
            return 0;
        }

        if (!RunProjectResolver.TryResolve(
            options.ProjectArg,
            RunTarget.Android,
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
            : resolved!.TargetFramework ?? "net11.0-android";

        string? keystorePath = null;
        string? storePass = null;
        string? keyPass = null;
        bool signed = !options.Unsigned;

        if (signed)
        {
            if (string.IsNullOrWhiteSpace(options.KeystorePath))
            {
                await stderr.WriteLineAsync("Signed Android packaging requires --keystore <path> (or pass --unsigned for an unsigned build).").ConfigureAwait(false);
                return 2;
            }

            keystorePath = Path.GetFullPath(options.KeystorePath);
            if (!env.FileExists(keystorePath))
            {
                await stderr.WriteLineAsync($"Android keystore file not found: '{keystorePath}'.").ConfigureAwait(false);
                return 2;
            }

            if (string.IsNullOrWhiteSpace(options.KeyAlias))
            {
                await stderr.WriteLineAsync("Signed Android packaging requires --key-alias <alias>.").ConfigureAwait(false);
                return 2;
            }

            if (!TryReadSecret(
                options.KeystorePassEnv,
                options.KeystorePassFile,
                "--keystore-pass-env",
                "--keystore-pass-file",
                env,
                out storePass,
                out string? storeErr))
            {
                await stderr.WriteLineAsync(storeErr).ConfigureAwait(false);
                return 2;
            }

            if (!string.IsNullOrWhiteSpace(options.KeyPassEnv) || !string.IsNullOrWhiteSpace(options.KeyPassFile))
            {
                if (!TryReadSecret(
                    options.KeyPassEnv,
                    options.KeyPassFile,
                    "--key-pass-env",
                    "--key-pass-file",
                    env,
                    out keyPass,
                    out string? keyErr))
                {
                    await stderr.WriteLineAsync(keyErr).ConfigureAwait(false);
                    return 2;
                }
            }
            else
            {
                keyPass = storePass;
            }
        }

        string tempRoot = Path.Combine(Path.GetTempPath(), $"ravia-pkg-android-{Guid.NewGuid():N}");
        string? tempPropsPath = null;
        var warnings = new List<string>();
        string? finalAabPath = null;
        string? finalApkPath = null;
        bool verified = false;

        try
        {
            Directory.CreateDirectory(tempRoot);
            if (signed)
            {
                tempPropsPath = Path.Combine(tempRoot, "ravia-android-signing.props");
                WriteRestrictedSigningProps(tempPropsPath, keystorePath!, options.KeyAlias!, storePass!, keyPass!);
            }

            string[] formats = options.Format switch
            {
                "both" => ["aab", "apk"],
                "apk" => ["apk"],
                _ => ["aab"],
            };

            bool allVerified = signed && !options.NoVerify;
            for (int f = 0; f < formats.Length; f++)
            {
                string fmt = formats[f];
                string publishDir = Path.Combine(tempRoot, "publish-" + fmt);
                Directory.CreateDirectory(publishDir);

                var publishArgs = new List<string>
                {
                    "publish",
                    resolved!.ProjectPath,
                    "-f", tfm,
                    "-c", options.Configuration,
                    "-o", publishDir,
                    $"-p:AndroidPackageFormat={fmt}",
                };

                if (signed)
                {
                    publishArgs.Add($"-p:CustomAfterMicrosoftCommonProps={tempPropsPath}");
                }
                else
                {
                    publishArgs.Add("-p:AndroidKeyStore=false");
                }

                ProcessCommandResult pubRes = await runner.RunAsync("dotnet", publishArgs, ct).ConfigureAwait(false);
                if (pubRes.ExitCode != 0)
                {
                    string detail = FirstNonEmpty(pubRes.StandardError, pubRes.StandardOutput) ?? "dotnet publish failed.";
                    await stderr.WriteLineAsync($"Android {fmt} publish failed ({pubRes.ExitCode}): {detail}").ConfigureAwait(false);
                    return 1;
                }

                string? produced = FindProducedArtifact(publishDir, fmt, signed);
                if (produced is null)
                {
                    await stderr.WriteLineAsync($"dotnet publish succeeded but no .{fmt} artifact was found in '{publishDir}'.").ConfigureAwait(false);
                    return 1;
                }

                // Verify inside temp publish dir BEFORE copying to --output so failed verification never writes unverified artifacts.
                if (signed && !options.NoVerify)
                {
                    (bool vOk, string? vErr) = await VerifyAndroidArtifactAsync(fmt, produced, runner, env, ct).ConfigureAwait(false);
                    if (!vOk)
                    {
                        await stderr.WriteLineAsync(vErr).ConfigureAwait(false);
                        return 1;
                    }
                }

                string destPath = ResolveOutputArtifactPath(options.OutputPath, resolved.AssemblyName, fmt, formats.Length > 1);
                string? destDir = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrWhiteSpace(destDir))
                {
                    Directory.CreateDirectory(destDir);
                }

                File.Copy(produced, destPath, overwrite: true);

                if (fmt == "aab")
                {
                    finalAabPath = destPath;
                }
                else
                {
                    finalApkPath = destPath;
                }
            }

            verified = allVerified;
        }
        finally
        {
            TryDeleteFileQuietly(tempPropsPath);
            TryDeleteDirectoryQuietly(tempRoot);
        }

        var report = new PackageAndroidReport(
            SchemaVersion: "1.0",
            ProjectPath: resolved!.ProjectPath,
            TargetFramework: tfm,
            Configuration: options.Configuration,
            Format: options.Format,
            Signed: signed,
            Verified: verified,
            AabPath: finalAabPath,
            ApkPath: finalApkPath,
            Warnings: warnings,
            ExitCode: 0);

        if (options.AsJson)
        {
            string json = JsonSerializer.Serialize(report, RaviaCliJsonContext.Default.PackageAndroidReport);
            await stdout.WriteLineAsync(json).ConfigureAwait(false);
        }
        else
        {
            await stdout.WriteLineAsync($"Packaged Android ({options.Format}, signed={signed}, verified={verified}):").ConfigureAwait(false);
            if (finalAabPath is not null)
            {
                await stdout.WriteLineAsync($"  AAB: {finalAabPath}").ConfigureAwait(false);
            }

            if (finalApkPath is not null)
            {
                await stdout.WriteLineAsync($"  APK: {finalApkPath}").ConfigureAwait(false);
            }
        }

        return 0;
    }

    /// <summary>
    /// Escapes MSBuild special characters (<c>%</c>, <c>$</c>, <c>@</c>, <c>;</c>, <c>?</c>, <c>*</c>)
    /// before XML serialization so secrets containing <c>$</c> or <c>%</c> are preserved verbatim by MSBuild.
    /// </summary>
    internal static string EscapeMsBuildPropertyValue(string raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(raw.Length + 8);
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            switch (c)
            {
                case '%': sb.Append("%25"); break;
                case '$': sb.Append("%24"); break;
                case '@': sb.Append("%40"); break;
                case ';': sb.Append("%3B"); break;
                case '?': sb.Append("%3F"); break;
                case '*': sb.Append("%2A"); break;
                default: sb.Append(c); break;
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// Atomically creates a <c>0600</c> temporary MSBuild <c>.props</c> file containing MSBuild-escaped
    /// Android signing properties for <c>-p:CustomAfterMicrosoftCommonProps=&lt;path&gt;</c>.
    /// </summary>
    internal static void WriteRestrictedSigningProps(
        string propsPath,
        string keystorePath,
        string keyAlias,
        string storePass,
        string keyPass)
    {
        var doc = new XDocument(
            new XElement("Project",
                new XElement("PropertyGroup",
                    new XElement("AndroidKeyStore", "true"),
                    new XElement("AndroidSigningKeyStore", EscapeMsBuildPropertyValue(keystorePath)),
                    new XElement("AndroidSigningKeyAlias", EscapeMsBuildPropertyValue(keyAlias)),
                    new XElement("AndroidSigningStorePass", EscapeMsBuildPropertyValue(storePass)),
                    new XElement("AndroidSigningKeyPass", EscapeMsBuildPropertyValue(keyPass)))));

        var fileOpts = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
        };
        if (!OperatingSystem.IsWindows())
        {
            fileOpts.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using var fs = new FileStream(propsPath, fileOpts);
        using var writer = new StreamWriter(fs, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(doc.ToString());
        writer.Write('\n');
    }

    private static async Task<(bool Ok, string? Error)> VerifyAndroidArtifactAsync(
        string format,
        string artifactPath,
        IProcessCommandRunner runner,
        IDoctorEnvironment env,
        CancellationToken ct)
    {
        if (string.Equals(format, "aab", StringComparison.OrdinalIgnoreCase))
        {
            ProcessCommandResult res = await runner.RunAsync("jarsigner", ["-verify", artifactPath], ct).ConfigureAwait(false);
            if (res.ExitCode != 0)
            {
                return (false, $"jarsigner -verify failed for '{artifactPath}' ({res.ExitCode}): {FirstNonEmpty(res.StandardError, res.StandardOutput)}");
            }

            return (true, null);
        }

        string apkSigner = ResolveApkSignerTool(env);
        ProcessCommandResult apkRes = await runner.RunAsync(apkSigner, ["verify", artifactPath], ct).ConfigureAwait(false);
        if (apkRes.ExitCode != 0)
        {
            return (false, $"apksigner verify failed for '{artifactPath}' ({apkRes.ExitCode}): {FirstNonEmpty(apkRes.StandardError, apkRes.StandardOutput)}");
        }

        return (true, null);
    }

    private static string ResolveApkSignerTool(IDoctorEnvironment env)
    {
        string? onPath = env.FindExecutableOnPath("apksigner");
        if (!string.IsNullOrWhiteSpace(onPath))
        {
            return onPath;
        }

        string? sdkRoot = env.GetEnvironmentVariable("ANDROID_HOME") ?? env.GetEnvironmentVariable("ANDROID_SDK_ROOT");
        if (!string.IsNullOrWhiteSpace(sdkRoot))
        {
            string buildTools = Path.Combine(sdkRoot, "build-tools");
            if (env.DirectoryExists(buildTools))
            {
                IReadOnlyList<string> versions = env.EnumerateDirectories(buildTools);
                for (int i = versions.Count - 1; i >= 0; i--)
                {
                    string candidate = Path.Combine(versions[i], env.IsWindows ? "apksigner.bat" : "apksigner");
                    if (env.FileExists(candidate))
                    {
                        return candidate;
                    }
                }
            }
        }

        return "apksigner";
    }

    private static string? FindProducedArtifact(string publishDir, string format, bool preferSigned)
    {
        string ext = "." + format;
        string[] files = Directory.GetFiles(publishDir, "*" + ext, SearchOption.AllDirectories)
            .OrderBy(static p => p, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (files.Length == 0)
        {
            return null;
        }

        if (preferSigned)
        {
            string? signedFile = files.FirstOrDefault(f =>
                Path.GetFileNameWithoutExtension(f).EndsWith("-Signed", StringComparison.OrdinalIgnoreCase));
            if (signedFile is not null)
            {
                return signedFile;
            }
        }

        return files[0];
    }

    private static string ResolveOutputArtifactPath(string? outputArg, string assemblyName, string format, bool multiFormat)
    {
        string defaultFile = $"{assemblyName}.{format}";
        if (string.IsNullOrWhiteSpace(outputArg))
        {
            return Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, "dist", defaultFile));
        }

        string full = Path.GetFullPath(outputArg);
        if (!multiFormat &&
            (full.EndsWith(".aab", StringComparison.OrdinalIgnoreCase) || full.EndsWith(".apk", StringComparison.OrdinalIgnoreCase)))
        {
            return full;
        }

        return Path.Combine(full, defaultFile);
    }

    private static bool TryReadSecret(
        string? envVarName,
        string? filePath,
        string envFlagName,
        string fileFlagName,
        IDoctorEnvironment env,
        out string? secret,
        out string? error)
    {
        secret = null;
        error = null;

        if (string.IsNullOrWhiteSpace(envVarName) && string.IsNullOrWhiteSpace(filePath))
        {
            error = $"Signed Android packaging requires {envFlagName} <VAR> or {fileFlagName} <path> (raw password flags are rejected).";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(envVarName) && !string.IsNullOrWhiteSpace(filePath))
        {
            error = $"Specify either {envFlagName} or {fileFlagName}, not both.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(envVarName))
        {
            secret = env.GetEnvironmentVariable(envVarName);
            if (string.IsNullOrEmpty(secret))
            {
                error = $"Environment variable '{envVarName}' is unset or empty.";
                return false;
            }

            return true;
        }

        string fullFile = Path.GetFullPath(filePath!);
        if (!env.FileExists(fullFile))
        {
            error = $"Secret file not found: '{fullFile}'.";
            return false;
        }

        string? content = env.TryReadAllText(fullFile);
        secret = content?.TrimEnd('\r', '\n');
        if (string.IsNullOrEmpty(secret))
        {
            error = $"Secret file '{fullFile}' is empty.";
            return false;
        }

        return true;
    }

    private static void TryDeleteFileQuietly(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore best-effort cleanup error.
        }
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
            // Ignore best-effort cleanup error.
        }
    }

    private static string? FirstNonEmpty(string? a, string? b) =>
        !string.IsNullOrWhiteSpace(a) ? a.Trim() : !string.IsNullOrWhiteSpace(b) ? b.Trim() : null;

    private sealed class AndroidPackageOptions
    {
        public string? ProjectArg { get; init; }
        public string Format { get; init; } = "aab";
        public string Configuration { get; init; } = "Release";
        public string? FrameworkOverride { get; init; }
        public string? KeystorePath { get; init; }
        public string? KeyAlias { get; init; }
        public string? KeystorePassEnv { get; init; }
        public string? KeystorePassFile { get; init; }
        public string? KeyPassEnv { get; init; }
        public string? KeyPassFile { get; init; }
        public bool Unsigned { get; init; }
        public bool NoVerify { get; init; }
        public string? OutputPath { get; init; }
        public bool AsJson { get; init; }
        public bool ShowHelp { get; init; }
    }

    private static bool TryParseArgs(IReadOnlyList<string> args, out AndroidPackageOptions? options, out string? error)
    {
        options = null;
        error = null;

        string? projectArg = null;
        string format = "aab";
        string? configuration = "Release";
        string? framework = null;
        string? keystore = null;
        string? keyAlias = null;
        string? keystorePassEnv = null;
        string? keystorePassFile = null;
        string? keyPassEnv = null;
        string? keyPassFile = null;
        bool unsigned = false;
        bool noVerify = false;
        string? outputPath = null;
        bool asJson = false;
        bool showHelp = false;

        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];
            int eqIdx = arg.IndexOf('=');
            string flagName = eqIdx > 0 && arg.StartsWith("-", StringComparison.Ordinal) ? arg[..eqIdx] : arg;

            if (flagName is "--keystore-pass" or "--key-pass" or "--password" or "--storepass" or "--keypass")
            {
                error = $"Refusing raw secret option '{flagName}' on argv. Use --keystore-pass-env / --keystore-pass-file and --key-pass-env / --key-pass-file instead.";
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
                case "--json":
                    asJson = true;
                    break;
                case "-p":
                case "--project":
                    if (!TryReadArg(args, ref i, arg, out projectArg, out error)) return false;
                    break;
                case "--format":
                    if (!TryReadArg(args, ref i, arg, out string? rawFmt, out error)) return false;
                    string normFmt = rawFmt!.Trim().ToLowerInvariant();
                    if (normFmt is not ("aab" or "apk" or "both"))
                    {
                        error = $"Unsupported --format '{rawFmt}'. Expected aab, apk, or both.";
                        return false;
                    }

                    format = normFmt;
                    break;
                case "-c":
                case "--configuration":
                    if (!TryReadArg(args, ref i, arg, out configuration, out error)) return false;
                    break;
                case "-f":
                case "--framework":
                    if (!TryReadArg(args, ref i, arg, out framework, out error)) return false;
                    break;
                case "--keystore":
                    if (!TryReadArg(args, ref i, arg, out keystore, out error)) return false;
                    break;
                case "--key-alias":
                    if (!TryReadArg(args, ref i, arg, out keyAlias, out error)) return false;
                    break;
                case "--keystore-pass-env":
                    if (!TryReadArg(args, ref i, arg, out keystorePassEnv, out error)) return false;
                    break;
                case "--keystore-pass-file":
                    if (!TryReadArg(args, ref i, arg, out keystorePassFile, out error)) return false;
                    break;
                case "--key-pass-env":
                    if (!TryReadArg(args, ref i, arg, out keyPassEnv, out error)) return false;
                    break;
                case "--key-pass-file":
                    if (!TryReadArg(args, ref i, arg, out keyPassFile, out error)) return false;
                    break;
                case "-o":
                case "--output":
                    if (!TryReadArg(args, ref i, arg, out outputPath, out error)) return false;
                    break;
                default:
                    if (arg.StartsWith("-", StringComparison.Ordinal))
                    {
                        error = $"Unknown option '{flagName}'. Run 'ravia package android --help' for usage.";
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

        options = new AndroidPackageOptions
        {
            ProjectArg = projectArg,
            Format = format,
            Configuration = configuration ?? "Release",
            FrameworkOverride = framework,
            KeystorePath = keystore,
            KeyAlias = keyAlias,
            KeystorePassEnv = keystorePassEnv,
            KeystorePassFile = keystorePassFile,
            KeyPassEnv = keyPassEnv,
            KeyPassFile = keyPassFile,
            Unsigned = unsigned,
            NoVerify = noVerify,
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
        stdout.WriteLine("Usage: ravia package android [options]");
        stdout.WriteLine();
        stdout.WriteLine("Build, sign, and verify Android .aab / .apk packages with zero secrets on process argv.");
        stdout.WriteLine();
        stdout.WriteLine("Options:");
        stdout.WriteLine("  -p, --project <path>           Target .csproj, .slnx, or directory");
        stdout.WriteLine("  --format <aab|apk|both>        Output package format (default: aab)");
        stdout.WriteLine("  -c, --configuration <cfg>      Build configuration (default: Release)");
        stdout.WriteLine("  -f, --framework <tfm>          Explicit Android TargetFramework override");
        stdout.WriteLine("  --keystore <path>              Path to JKS/PKCS12 signing keystore");
        stdout.WriteLine("  --key-alias <alias>            Signing key alias inside the keystore");
        stdout.WriteLine("  --keystore-pass-env <VAR>      Environment variable holding the keystore password");
        stdout.WriteLine("  --keystore-pass-file <path>    File holding the keystore password");
        stdout.WriteLine("  --key-pass-env <VAR>           Environment variable holding the key password (defaults to keystore pass)");
        stdout.WriteLine("  --key-pass-file <path>         File holding the key password (defaults to keystore pass)");
        stdout.WriteLine("  --unsigned                     Produce an unsigned Android build");
        stdout.WriteLine("  --no-verify                    Skip jarsigner / apksigner verification");
        stdout.WriteLine("  -o, --output <path>            Output file path or directory (default: ./dist/<App>.<fmt>)");
        stdout.WriteLine("  --json                         Emit camelCase JSON report");
        stdout.WriteLine("  -h, --help                     Show this help message");
    }
}
