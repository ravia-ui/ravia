using System.Runtime.InteropServices;
using System.Text.Json;
using Ravia.Diagnostics;

namespace Ravia.Cli.Commands;

/// <summary>Validated configuration for a single <c>ravia package macos</c> execution.</summary>
internal sealed record MacOsPackageOptions(
    string? ProjectPath,
    string? ProjectDir,
    string? SharedProjectDir,
    string? PublishTargetFramework,
    string? PublishDir,
    string OutDir,
    string Configuration,
    string Rid,
    string AppName,
    string DisplayName,
    string BundleIdentifier,
    string Executable,
    string ShortVersion,
    string BuildVersion,
    string MinMacOsVersion,
    string? IconPath,
    bool IconIsExplicitCli,
    string? IconBackgroundHex,
    string? IconPaddingRaw,
    string? EntitlementsPath,
    string? CategoryType,
    IReadOnlyList<string> UrlSchemes,
    IReadOnlyDictionary<string, string> UsageDescriptions,
    IReadOnlyList<string> FrameworkPaths,
    bool SignEnabled,
    string? SigningIdentity,
    bool HardenedRuntime,
    bool VerifySignature,
    bool Notarize,
    string? NotaryProfile,
    string? NotaryKeyPath,
    string? NotaryKeyId,
    string? NotaryIssuer,
    bool Staple,
    bool CreateDmg,
    bool CreatePkg,
    string? InstallerSigningIdentity,
    bool AsJson);

/// <summary>
/// Implements <c>ravia package macos</c>: CLI argument parsing, single/split/desktop metadata
/// resolution, strict Path B (zero-<c>argv</c>-secret) validation, and orchestration of bundle
/// assembly, Mach-O/XCFramework normalization, signing, notarization, and <c>.dmg</c>/<c>.pkg</c> output.
/// </summary>
internal static partial class PackageMacOsCommand
{
    public static async Task<int> RunAsync(
        IReadOnlyList<string> args,
        TextWriter stdout,
        TextWriter stderr,
        IProcessCommandRunner runner,
        IDoctorEnvironment? environment = null,
        Func<ISvgAssetRasterizer>? rasterizerFactory = null,
        CancellationToken ct = default)
    {
        IDoctorEnvironment env = environment ?? SystemDoctorEnvironment.Instance;
        if (!TryParseArguments(args, env, stdout, stderr, out MacOsPackageOptions? options, out bool showedHelp))
        {
            return showedHelp ? 0 : 2;
        }

        MacOsPackageOptions opts = options!;
        try
        {
            PackageMacOsReport report = await MacOsBundleBuilder.ExecuteAsync(
                opts,
                runner,
                env,
                stderr,
                rasterizerFactory,
                ct).ConfigureAwait(false);

            if (opts.AsJson)
            {
                string json = JsonSerializer.Serialize(report, RaviaCliJsonContext.Default.PackageMacOsReport);
                await stdout.WriteLineAsync(json).ConfigureAwait(false);
            }
            else
            {
                await WriteHumanSummaryAsync(report, stdout).ConfigureAwait(false);
            }

            return report.ExitCode;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            await stderr.WriteLineAsync($"ravia package macos failed: {ex.Message}").ConfigureAwait(false);
            return 1;
        }
    }

    private static bool TryParseArguments(
        IReadOnlyList<string> args,
        IDoctorEnvironment env,
        TextWriter stdout,
        TextWriter stderr,
        out MacOsPackageOptions? options,
        out bool showedHelp)
    {
        options = null;
        showedHelp = false;

        string? projectArg = null;
        string? publishDir = null;
        string? outDirArg = null;
        string configuration = "Release";
        string? ridArg = null;
        string? appNameArg = null;
        string? displayNameArg = null;
        string? bundleIdArg = null;
        string? buildVersionArg = null;
        string? shortVersionArg = null;
        string minMacOs = "13.0";
        string? executableArg = null;
        string? iconArg = null;
        string? entitlementsArg = null;
        var cliUrlSchemes = new List<string>();
        var cliUsageDescs = new Dictionary<string, string>(StringComparer.Ordinal);
        var cliFrameworks = new List<string>();
        string? signArg = null;
        bool noSign = false;
        bool hardenedRuntimeArg = false;
        bool noVerify = false;
        bool notarize = false;
        string? notaryProfile = null;
        string? notaryKey = null;
        string? notaryKeyId = null;
        string? notaryIssuer = null;
        bool? stapleArg = null;
        bool createDmg = false;
        bool createPkg = false;
        string? installerSign = null;
        bool asJson = false;

        bool Fail(string message)
        {
            stderr.WriteLine(message);
            return false;
        }

        string? NextValue(ref int index, string flag)
        {
            if (index + 1 >= args.Count)
            {
                stderr.WriteLine($"Option '{flag}' requires a value.");
                return null;
            }

            return args[++index];
        }

        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];
            switch (arg)
            {
                case "-h":
                case "--help":
                    WriteHelp(stdout);
                    showedHelp = true;
                    return false;
                case "--password":
                case "--password-env":
                case "--apple-id":
                    return Fail(
                        $"Option '{arg}' is intentionally unsupported (Path B zero-argv-secret security policy). " +
                        "Use Keychain '--notary-profile <profile>' or App Store Connect JWT '--notary-key <path.p8> --notary-key-id <id> [--notary-issuer <uuid>]'.");
                case string unsafeOpt when IsUnsafeLegacyNotaryFlagWithValue(unsafeOpt, out string flagName):
                    return Fail(
                        $"Option '{flagName}' is intentionally unsupported (Path B zero-argv-secret security policy). " +
                        "Use Keychain '--notary-profile <profile>' or App Store Connect JWT '--notary-key <path.p8> --notary-key-id <id> [--notary-issuer <uuid>]'.");
                case "-p":
                case "--project":
                    projectArg = NextValue(ref i, arg);
                    if (projectArg is null) return false;
                    break;
                case "--publish-dir":
                    publishDir = NextValue(ref i, arg);
                    if (publishDir is null) return false;
                    break;
                case "-o":
                case "--out":
                    outDirArg = NextValue(ref i, arg);
                    if (outDirArg is null) return false;
                    break;
                case "-c":
                case "--configuration":
                    string? cfg = NextValue(ref i, arg);
                    if (cfg is null) return false;
                    if (string.Equals(cfg, "Release", StringComparison.OrdinalIgnoreCase)) configuration = "Release";
                    else if (string.Equals(cfg, "Debug", StringComparison.OrdinalIgnoreCase)) configuration = "Debug";
                    else return Fail($"Invalid --configuration '{cfg}' (expected Release or Debug).");
                    break;
                case "--rid":
                    ridArg = NextValue(ref i, arg);
                    if (ridArg is null) return false;
                    break;
                case "--app-name":
                    appNameArg = NextValue(ref i, arg);
                    if (appNameArg is null) return false;
                    break;
                case "--display-name":
                    displayNameArg = NextValue(ref i, arg);
                    if (displayNameArg is null) return false;
                    break;
                case "--bundle-id":
                    bundleIdArg = NextValue(ref i, arg);
                    if (bundleIdArg is null) return false;
                    break;
                case "--version":
                    buildVersionArg = NextValue(ref i, arg);
                    if (buildVersionArg is null) return false;
                    break;
                case "--short-version":
                    shortVersionArg = NextValue(ref i, arg);
                    if (shortVersionArg is null) return false;
                    break;
                case "--min-macos":
                    string? minVer = NextValue(ref i, arg);
                    if (minVer is null) return false;
                    minMacOs = minVer.Trim();
                    break;
                case "--executable":
                    executableArg = NextValue(ref i, arg);
                    if (executableArg is null) return false;
                    break;
                case "--icon":
                    iconArg = NextValue(ref i, arg);
                    if (iconArg is null) return false;
                    break;
                case "--entitlements":
                    entitlementsArg = NextValue(ref i, arg);
                    if (entitlementsArg is null) return false;
                    break;
                case "--url-scheme":
                    string? scheme = NextValue(ref i, arg);
                    if (scheme is null) return false;
                    cliUrlSchemes.Add(scheme.Trim());
                    break;
                case "--usage-description":
                    string? rawUsage = NextValue(ref i, arg);
                    if (rawUsage is null) return false;
                    if (!TryParseUsageDescription(rawUsage, out string uKey, out string uVal, out string? uErr))
                    {
                        return Fail(uErr!);
                    }

                    cliUsageDescs[uKey] = uVal;
                    break;
                case "--framework":
                    string? fw = NextValue(ref i, arg);
                    if (fw is null) return false;
                    cliFrameworks.Add(fw);
                    break;
                case "--sign":
                    signArg = NextValue(ref i, arg);
                    if (signArg is null) return false;
                    break;
                case "--no-sign":
                    noSign = true;
                    break;
                case "--hardened-runtime":
                    hardenedRuntimeArg = true;
                    break;
                case "--no-verify":
                    noVerify = true;
                    break;
                case "--notarize":
                    notarize = true;
                    break;
                case "--notary-profile":
                    notaryProfile = NextValue(ref i, arg);
                    if (notaryProfile is null) return false;
                    break;
                case "--notary-key":
                    notaryKey = NextValue(ref i, arg);
                    if (notaryKey is null) return false;
                    break;
                case "--notary-key-id":
                    notaryKeyId = NextValue(ref i, arg);
                    if (notaryKeyId is null) return false;
                    break;
                case "--notary-issuer":
                    notaryIssuer = NextValue(ref i, arg);
                    if (notaryIssuer is null) return false;
                    break;
                case "--staple":
                    stapleArg = true;
                    break;
                case "--no-staple":
                    stapleArg = false;
                    break;
                case "--dmg":
                    createDmg = true;
                    break;
                case "--pkg":
                    createPkg = true;
                    break;
                case "--installer-sign":
                    installerSign = NextValue(ref i, arg);
                    if (installerSign is null) return false;
                    break;
                case "--json":
                    asJson = true;
                    break;
                default:
                    return Fail($"Unknown option '{arg}' for 'ravia package macos'. Run 'ravia package macos --help' for usage.");
            }
        }

        string rid = string.IsNullOrWhiteSpace(ridArg)
            ? (env.IsMacOS && env.ProcessArchitecture == Architecture.X64 ? "osx-x64" : "osx-arm64")
            : ridArg.Trim().ToLowerInvariant();
        if (rid is not ("osx-arm64" or "osx-x64"))
        {
            return Fail($"Invalid --rid '{rid}' (expected osx-arm64 or osx-x64).");
        }

        if (!TryResolveProjectMetadata(projectArg, publishDir, out ResolvedProjectMeta meta, out string? metaErr))
        {
            return Fail(metaErr!);
        }

        string? effectivePublishDir = publishDir is null ? null : Path.GetFullPath(publishDir);
        if (effectivePublishDir is not null && !Directory.Exists(effectivePublishDir))
        {
            return Fail($"--publish-dir directory not found: '{effectivePublishDir}'.");
        }

        string defaultOutRoot = meta.DesktopProjectDir ?? Environment.CurrentDirectory;
        string outDir = Path.GetFullPath(string.IsNullOrWhiteSpace(outDirArg)
            ? Path.Combine(defaultOutRoot, "artifacts", "macos")
            : outDirArg);

        string? csprojStem = meta.DesktopCsprojPath is not null
            ? Path.GetFileNameWithoutExtension(meta.DesktopCsprojPath)
            : null;

        string appName = FirstNonEmpty(appNameArg, meta.ApplicationTitle, meta.AssemblyName, csprojStem, executableArg) ?? "RaviaApp";
        string displayName = FirstNonEmpty(displayNameArg, appName) ?? appName;
        string executable = FirstNonEmpty(executableArg, meta.AssemblyName, csprojStem, appName) ?? "RaviaApp";

        if (!IsSafeFileNameSegment(appName))
        {
            return Fail($"Invalid --app-name '{appName}': must be a single safe filename segment without '/', '\\', ':', '..', control chars, or leading '.'/'-'.");
        }

        if (!IsSafeFileNameSegment(executable))
        {
            return Fail($"Invalid --executable '{executable}': must be a single safe filename segment without '/', '\\', ':', '..', control chars, or leading '.'/'-'.");
        }

        string bundleId = FirstNonEmpty(bundleIdArg, meta.ApplicationId) ?? SynthesizeDefaultBundleId(executable);
        if (!IsValidReverseDnsBundleId(bundleId))
        {
            return Fail($"Invalid --bundle-id '{bundleId}': expected reverse-DNS ASCII identifier (e.g. com.example.myapp).");
        }

        string rawShortVersion = FirstNonEmpty(shortVersionArg, meta.ApplicationDisplayVersion, meta.Version) ?? "1.0.0";
        string shortVersion = MacOsBundleBuilder.StripSemVerForPlist(rawShortVersion);
        string buildVersion = FirstNonEmpty(buildVersionArg, meta.ApplicationVersion)
            ?? MacOsBundleBuilder.DeriveNumericBuildVersion(meta.Version ?? "1");

        var urlSchemes = new List<string>(meta.UrlSchemes);
        for (int i = 0; i < cliUrlSchemes.Count; i++)
        {
            if (!urlSchemes.Contains(cliUrlSchemes[i], StringComparer.OrdinalIgnoreCase))
            {
                urlSchemes.Add(cliUrlSchemes[i]);
            }
        }

        for (int i = 0; i < urlSchemes.Count; i++)
        {
            if (!IsValidUrlScheme(urlSchemes[i]))
            {
                return Fail($"Invalid --url-scheme '{urlSchemes[i]}': expected [A-Za-z][A-Za-z0-9+.-]*.");
            }
        }

        var usageDescs = new Dictionary<string, string>(meta.UsageDescriptions, StringComparer.Ordinal);
        foreach (KeyValuePair<string, string> kv in cliUsageDescs)
        {
            usageDescs[kv.Key] = kv.Value;
        }

        var frameworks = new List<string>(meta.Frameworks);
        for (int i = 0; i < cliFrameworks.Count; i++)
        {
            string fullFw = Path.GetFullPath(cliFrameworks[i]);
            if (!frameworks.Contains(fullFw, StringComparer.OrdinalIgnoreCase))
            {
                frameworks.Add(fullFw);
            }
        }

        string? resolvedEntitlements = FirstNonEmpty(entitlementsArg, meta.EntitlementsPath);
        if (resolvedEntitlements is not null)
        {
            resolvedEntitlements = Path.GetFullPath(resolvedEntitlements);
            if (!File.Exists(resolvedEntitlements))
            {
                return Fail($"Entitlements plist not found: '{resolvedEntitlements}'.");
            }

            try
            {
                _ = AssetsGenerator.LoadPlistXmlSafe(resolvedEntitlements);
            }
            catch (Exception ex)
            {
                return Fail($"Invalid entitlements plist '{resolvedEntitlements}': {ex.Message}");
            }
        }

        if (noSign && !string.IsNullOrWhiteSpace(signArg))
        {
            return Fail("Cannot combine --no-sign with --sign.");
        }

        bool signEnabled = !noSign && (env.IsMacOS || !string.IsNullOrWhiteSpace(signArg));
        string? signingIdentity = signEnabled ? (string.IsNullOrWhiteSpace(signArg) ? "-" : signArg.Trim()) : null;
        bool isDeveloperId = signEnabled && !string.Equals(signingIdentity, "-", StringComparison.Ordinal);
        bool hardenedRuntime = signEnabled && (hardenedRuntimeArg || isDeveloperId);
        bool verifySignature = signEnabled && !noVerify;

        if (notarize)
        {
            if (!signEnabled || !isDeveloperId)
            {
                return Fail("--notarize requires a Developer ID Application signing identity via '--sign \"Developer ID Application: ...\"' (ad-hoc '-' and --no-sign cannot be notarized).");
            }

            bool hasProfile = !string.IsNullOrWhiteSpace(notaryProfile);
            bool hasKey = !string.IsNullOrWhiteSpace(notaryKey) || !string.IsNullOrWhiteSpace(notaryKeyId) || !string.IsNullOrWhiteSpace(notaryIssuer);
            if (hasProfile && hasKey)
            {
                return Fail("Cannot mix --notary-profile with --notary-key/--notary-key-id/--notary-issuer; choose one notarization mode.");
            }

            if (!hasProfile && !hasKey)
            {
                return Fail("--notarize requires either '--notary-profile <profile>' or App Store Connect JWT '--notary-key <path.p8> --notary-key-id <id> [--notary-issuer <uuid>]'.");
            }

            if (hasKey)
            {
                if (string.IsNullOrWhiteSpace(notaryKey) || string.IsNullOrWhiteSpace(notaryKeyId))
                {
                    return Fail("App Store Connect JWT notarization requires both --notary-key <path.p8> and --notary-key-id <id>.");
                }

                notaryKey = Path.GetFullPath(notaryKey);
                if (!File.Exists(notaryKey))
                {
                    return Fail($"Notary API key (.p8) file not found: '{notaryKey}'.");
                }
            }

            if (createPkg && string.IsNullOrWhiteSpace(installerSign))
            {
                return Fail("--pkg combined with --notarize requires '--installer-sign \"Developer ID Installer: ...\"' because Apple rejects unsigned installer packages.");
            }
        }

        string appBundleCandidate = Path.Combine(outDir, appName + ".app");
        if (!MacOsBundleBuilder.IsPathWithinBoundary(appBundleCandidate, outDir))
        {
            return Fail($"Resolved app bundle path '{appBundleCandidate}' escapes output directory '{outDir}'.");
        }

        string? resolvedIcon = iconArg is not null ? Path.GetFullPath(iconArg) : meta.IconPath;
        if (iconArg is not null && !File.Exists(resolvedIcon))
        {
            return Fail($"Icon file not found: '{resolvedIcon}'.");
        }

        options = new MacOsPackageOptions(
            ProjectPath: meta.DesktopCsprojPath,
            ProjectDir: meta.DesktopProjectDir,
            SharedProjectDir: meta.SharedProjectDir,
            PublishTargetFramework: meta.PublishTargetFramework,
            PublishDir: effectivePublishDir,
            OutDir: outDir,
            Configuration: configuration,
            Rid: rid,
            AppName: appName,
            DisplayName: displayName,
            BundleIdentifier: bundleId,
            Executable: executable,
            ShortVersion: shortVersion,
            BuildVersion: buildVersion,
            MinMacOsVersion: minMacOs,
            IconPath: resolvedIcon,
            IconIsExplicitCli: iconArg is not null,
            IconBackgroundHex: meta.IconBackgroundHex,
            IconPaddingRaw: meta.IconPaddingRaw,
            EntitlementsPath: resolvedEntitlements,
            CategoryType: meta.CategoryType,
            UrlSchemes: urlSchemes,
            UsageDescriptions: usageDescs,
            FrameworkPaths: frameworks,
            SignEnabled: signEnabled,
            SigningIdentity: signingIdentity,
            HardenedRuntime: hardenedRuntime,
            VerifySignature: verifySignature,
            Notarize: notarize,
            NotaryProfile: notaryProfile?.Trim(),
            NotaryKeyPath: notaryKey,
            NotaryKeyId: notaryKeyId?.Trim(),
            NotaryIssuer: notaryIssuer?.Trim(),
            Staple: stapleArg ?? notarize,
            CreateDmg: createDmg,
            CreatePkg: createPkg,
            InstallerSigningIdentity: string.IsNullOrWhiteSpace(installerSign) ? null : installerSign.Trim(),
            AsJson: asJson);
        return true;
    }

    private static bool IsUnsafeLegacyNotaryFlagWithValue(string arg, out string flagName)
    {
        if (arg.StartsWith("--password=", StringComparison.OrdinalIgnoreCase))
        {
            flagName = "--password";
            return true;
        }

        if (arg.StartsWith("--password-env=", StringComparison.OrdinalIgnoreCase))
        {
            flagName = "--password-env";
            return true;
        }

        if (arg.StartsWith("--apple-id=", StringComparison.OrdinalIgnoreCase))
        {
            flagName = "--apple-id";
            return true;
        }

        flagName = string.Empty;
        return false;
    }

    internal static bool IsSafeFileNameSegment(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        if (value[0] is '.' or '-') return false;
        if (value.Contains("..", StringComparison.Ordinal)) return false;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c is '/' or '\\' or ':' or '\0' || c < 0x20 || c == 0x7F)
            {
                return false;
            }
        }

        return true;
    }

    internal static bool IsValidReverseDnsBundleId(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || !id.Contains('.') || id.StartsWith('.') || id.EndsWith('.') || id.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        for (int i = 0; i < id.Length; i++)
        {
            char c = id[i];
            bool ok = (c is >= 'A' and <= 'Z') || (c is >= 'a' and <= 'z') || (c is >= '0' and <= '9') || c is '.' or '-';
            if (!ok) return false;
        }

        return true;
    }

    internal static bool IsValidUrlScheme(string scheme)
    {
        if (string.IsNullOrWhiteSpace(scheme) || !char.IsAsciiLetter(scheme[0]))
        {
            return false;
        }

        for (int i = 1; i < scheme.Length; i++)
        {
            char c = scheme[i];
            bool ok = char.IsAsciiLetterOrDigit(c) || c is '+' or '.' or '-';
            if (!ok) return false;
        }

        return true;
    }

    internal static bool TryParseUsageDescription(string raw, out string key, out string value, out string? error)
    {
        key = string.Empty;
        value = string.Empty;
        error = null;
        int eq = raw.IndexOf('=');
        if (eq <= 0)
        {
            error = $"Invalid --usage-description '{raw}': expected 'Key=Description' (e.g. NSCameraUsageDescription=Scan QR codes).";
            return false;
        }

        string candidateKey = raw[..eq].Trim();
        string candidateVal = raw[(eq + 1)..].Trim();
        if (candidateKey.Length == 0 || !char.IsAsciiLetter(candidateKey[0]) ||
            candidateKey.Any(static c => !char.IsAsciiLetterOrDigit(c) && c != '_'))
        {
            error = $"Invalid Info.plist usage description key '{candidateKey}'.";
            return false;
        }

        if (candidateVal.Length == 0)
        {
            error = $"Usage description for '{candidateKey}' must have a non-empty value.";
            return false;
        }

        key = candidateKey;
        value = candidateVal;
        return true;
    }

    private static string SynthesizeDefaultBundleId(string executable)
    {
        var chars = new List<char>(executable.Length);
        for (int i = 0; i < executable.Length; i++)
        {
            char c = char.ToLowerInvariant(executable[i]);
            if (char.IsAsciiLetterOrDigit(c) || c == '-')
            {
                chars.Add(c);
            }
            else if (c == '.' && chars.Count > 0 && chars[^1] != '.')
            {
                chars.Add('.');
            }
        }

        string suffix = new string(chars.ToArray()).Trim('.');
        return string.IsNullOrEmpty(suffix) ? "dev.raviaui.app" : "dev.raviaui." + suffix;
    }

    private static string? FirstNonEmpty(params string?[] values)
    {
        for (int i = 0; i < values.Length; i++)
        {
            if (!string.IsNullOrWhiteSpace(values[i]))
            {
                return values[i]!.Trim();
            }
        }

        return null;
    }

    private static async Task WriteHumanSummaryAsync(PackageMacOsReport r, TextWriter stdout)
    {
        await stdout.WriteLineAsync($"Packaged macOS app bundle: {r.AppBundlePath}").ConfigureAwait(false);
        await stdout.WriteLineAsync($"  Bundle ID:    {r.BundleIdentifier} ({r.ShortVersion} / build {r.BuildVersion})").ConfigureAwait(false);
        await stdout.WriteLineAsync($"  Executable:   Contents/MacOS/{r.Executable} ({r.Rid}, {r.Configuration})").ConfigureAwait(false);
        await stdout.WriteLineAsync($"  Icon:         {(r.IconBundled ? "AppIcon.icns" : "none")}").ConfigureAwait(false);
        await stdout.WriteLineAsync($"  Signing:      {(r.Signed ? $"{r.SigningIdentity} (hardened-runtime={r.HardenedRuntime}, verified={r.Verified})" : "unsigned (--no-sign)")}").ConfigureAwait(false);
        if (r.BundledFrameworks.Count > 0)
        {
            await stdout.WriteLineAsync($"  Frameworks:   {string.Join(", ", r.BundledFrameworks)}").ConfigureAwait(false);
        }

        if (r.BundledDylibs.Count > 0)
        {
            await stdout.WriteLineAsync($"  Dylibs:       {string.Join(", ", r.BundledDylibs)}").ConfigureAwait(false);
        }

        if (r.Notarized)
        {
            await stdout.WriteLineAsync($"  Notarization: submitted & accepted (stapled={r.Stapled})").ConfigureAwait(false);
        }

        if (r.DmgPath is not null)
        {
            await stdout.WriteLineAsync($"  DMG:          {r.DmgPath}").ConfigureAwait(false);
        }

        if (r.PkgPath is not null)
        {
            await stdout.WriteLineAsync($"  PKG:          {r.PkgPath}").ConfigureAwait(false);
        }

        for (int i = 0; i < r.Warnings.Count; i++)
        {
            await stdout.WriteLineAsync($"  [WARN]        {r.Warnings[i]}").ConfigureAwait(false);
        }
    }

    private static void WriteHelp(TextWriter stdout)
    {
        stdout.WriteLine("Usage: ravia package macos [options]");
        stdout.WriteLine();
        stdout.WriteLine("Assemble a macOS .app bundle, rewrite Mach-O rpaths, sign inside-out, optionally notarize/staple (Path B Keychain/JWT), and emit .dmg/.pkg archives.");
        stdout.WriteLine();
        stdout.WriteLine("Options:");
        stdout.WriteLine("  -p, --project <path>            Path to .csproj, .slnx, or directory");
        stdout.WriteLine("  --publish-dir <dir>             Use pre-published output directory (skips dotnet publish)");
        stdout.WriteLine("  -o, --out <dir>                 Output directory (default: <project>/artifacts/macos)");
        stdout.WriteLine("  -c, --configuration <cfg>       Release (default) or Debug");
        stdout.WriteLine("  --rid <rid>                     osx-arm64 (default on Apple Silicon) or osx-x64");
        stdout.WriteLine("  --app-name <name>               .app bundle name and CFBundleName");
        stdout.WriteLine("  --display-name <name>           CFBundleDisplayName");
        stdout.WriteLine("  --bundle-id <id>                CFBundleIdentifier (reverse-DNS)");
        stdout.WriteLine("  --short-version <semver>        CFBundleShortVersionString");
        stdout.WriteLine("  --version <build>               CFBundleVersion");
        stdout.WriteLine("  --min-macos <ver>               LSMinimumSystemVersion (default: 13.0)");
        stdout.WriteLine("  --executable <name>             CFBundleExecutable name inside Contents/MacOS/");
        stdout.WriteLine("  --icon <path.icns|.svg>         App icon (.icns reused at 0 GPU, .svg rasterized via resvg)");
        stdout.WriteLine("  --entitlements <path.plist>     macOS entitlements plist for codesign");
        stdout.WriteLine("  --url-scheme <scheme>           Register a CFBundleURLSchemes entry (repeatable)");
        stdout.WriteLine("  --usage-description <Key=Text>  Add an NS*UsageDescription plist entry (repeatable)");
        stdout.WriteLine("  --framework <path>              Embed .xcframework, .framework, or .dylib (repeatable)");
        stdout.WriteLine("  --sign <identity|->             codesign identity (default: '-' ad-hoc on macOS)");
        stdout.WriteLine("  --no-sign                       Skip codesign and install_name_tool mutations");
        stdout.WriteLine("  --hardened-runtime              Enable --options runtime --timestamp");
        stdout.WriteLine("  --no-verify                     Skip codesign --verify --deep --strict");
        stdout.WriteLine("  --notarize                      Submit to Apple notarytool (requires Developer ID --sign)");
        stdout.WriteLine("  --notary-profile <profile>      Keychain profile created via 'xcrun notarytool store-credentials'");
        stdout.WriteLine("  --notary-key <path.p8>          App Store Connect .p8 API key file (zero-argv secret)");
        stdout.WriteLine("  --notary-key-id <id>            App Store Connect API Key ID");
        stdout.WriteLine("  --notary-issuer <uuid>          App Store Connect Issuer UUID");
        stdout.WriteLine("  --staple / --no-staple          Staple notarization ticket (default: enabled with --notarize)");
        stdout.WriteLine("  --dmg                           Create a compressed UDZO .dmg image with Applications symlink");
        stdout.WriteLine("  --pkg                           Create a non-relocatable .pkg installer");
        stdout.WriteLine("  --installer-sign <identity>     Developer ID Installer signing identity for --pkg");
        stdout.WriteLine("  --json                          Emit machine-readable PackageMacOsReport JSON");
    }
}
