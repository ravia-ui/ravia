using System.Text.RegularExpressions;
using Ravia.Cli.Cng;

namespace Ravia.Cli.Plugins;

/// <summary>
/// Pure, reflection-free validator for <c>M9.0</c> <c>D5</c> v1 plugin manifests, app configs, target RID
/// coverage, and lock-file hygiene emitting canonical <c>RAVPLG001</c>–<c>RAVPLG006</c> diagnostics.
/// </summary>
public static partial class RaviaPluginManifestValidator
{
    private static readonly HashSet<string> AllowedOsKeys = new(StringComparer.Ordinal)
    {
        "windows",
        "linux",
        "macos",
        "ios",
        "android",
        "web",
    };

    private static readonly HashSet<string> AllowedNativeAssetKinds = new(StringComparer.Ordinal)
    {
        "dll",
        "so",
        "dylib",
        "xcframework",
        "framework",
        "aar",
        "jar",
        "a",
        "lib",
        "wasm",
        "js",
    };

    private static readonly HashSet<string> ForbiddenMetadataKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "installScript",
        "postInstall",
        "preInstall",
        "scripts",
        "command",
        "commands",
        "sourceFragment",
        "importPath",
        "msbuildImport",
        "generatedAt",
        "timestamp",
        "localCachePath",
        "cacheDir",
        "token",
        "apiKey",
        "password",
        "secret",
    };

    private static readonly HashSet<string> CSharpReservedKeywords = new(StringComparer.Ordinal)
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked",
        "class", "const", "continue", "decimal", "default", "delegate", "do", "double", "else",
        "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float", "for",
        "foreach", "goto", "if", "implicit", "in", "int", "interface", "internal", "is", "lock",
        "long", "namespace", "new", "null", "object", "operator", "out", "override", "params",
        "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short",
        "sizeof", "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true",
        "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "virtual",
        "void", "volatile", "while",
    };

    [GeneratedRegex(@"\A[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)+\z", RegexOptions.CultureInvariant)]
    private static partial Regex QualifiedTypeNameRegex();

    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9._-]{0,127}\z", RegexOptions.CultureInvariant)]
    private static partial Regex PackageIdRegex();

    [GeneratedRegex(@"\A(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(-(0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*)(\.(0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*))*)?(\+[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex ExactSemVerRegex();

    [GeneratedRegex(@"\A(?:<=|>=|<|>|=)?(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(-(0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*)(\.(0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*))*)?(\+[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex SemVerRangeClauseRegex();

    [GeneratedRegex(@"\A(0|[1-9][0-9]*)(\.(0|[1-9][0-9]*)){0,3}\z", RegexOptions.CultureInvariant)]
    private static partial Regex MinOsVersionRegex();

    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9._/-]{0,127}\z", RegexOptions.CultureInvariant)]
    private static partial Regex OptionsSchemaRegex();

    [GeneratedRegex(@"\Asha256:[0-9a-fA-F]{64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Sha256DigestRegex();

    [GeneratedRegex(@"\A[a-z0-9]+(-[a-z0-9.]+)+\z", RegexOptions.CultureInvariant)]
    private static partial Regex RidRegex();

    /// <summary>Returns true when <paramref name="rid"/> is a syntactically valid exact lowercase RID.</summary>
    internal static bool IsValidExactRid(string? rid) =>
        !string.IsNullOrWhiteSpace(rid) && RidRegex().IsMatch(rid);

    [GeneratedRegex(@"\A[a-z][a-z0-9_-]*(\.[a-z][a-z0-9_-]*)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex CapabilityIdRegex();

    [GeneratedRegex(@"[A-Za-z]:[/\\]", RegexOptions.CultureInvariant)]
    private static partial Regex WindowsDrivePathRegex();

    /// <summary>Validates a workspace-root <c>ravia.plugins.json</c> application configuration.</summary>
    public static RaviaPluginValidationResult ValidateAppConfig(RaviaPluginsAppConfigV1 config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var diagnostics = new List<RaviaPluginDiagnostic>();
        ValidateNoForbiddenExtensionData(config.ExtensionData, "$", diagnostics);

        if (config.Plugins is null)
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                "plugins",
                "'plugins' map must not be null."));
            return new RaviaPluginValidationResult(diagnostics);
        }

        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, RaviaPluginSelectionV1> kvp in config.Plugins)
        {
            string id = kvp.Key;
            string safeId = FormatValueForDiagnostic(id);
            RaviaPluginSelectionV1? selection = kvp.Value;
            string prefix = $"plugins.{safeId}";

            if (!IsValidPackageId(id))
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.UnknownOrAmbiguousId,
                    prefix,
                    $"Invalid plugin package ID '{safeId}'."));
            }

            if (!seenIds.Add(id))
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.DependencyConflict,
                    prefix,
                    $"Duplicate case-insensitive plugin entry '{safeId}' in ravia.plugins.json."));
            }

            if (selection is null)
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                    prefix,
                    $"Plugin selection for '{safeId}' cannot be null."));
                continue;
            }

            if (!IsExactSemVer(selection.Version))
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                    $"{prefix}.version",
                    $"Plugin '{safeId}' must specify an exact semantic version (floating ranges are not allowed)."));
            }

            if (selection.Platforms is not null)
            {
                if (selection.Platforms.Count == 0)
                {
                    diagnostics.Add(new RaviaPluginDiagnostic(
                        RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                        $"{prefix}.platforms",
                        "Platform allowlist cannot be empty; omit 'platforms' to target all platforms or specify at least one OS."));
                }

                for (int i = 0; i < selection.Platforms.Count; i++)
                {
                    string os = selection.Platforms[i];
                    if (string.IsNullOrWhiteSpace(os) || !AllowedOsKeys.Contains(os))
                    {
                        diagnostics.Add(new RaviaPluginDiagnostic(
                            RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                            $"{prefix}.platforms[{i}]",
                            $"Unknown platform '{FormatValueForDiagnostic(os)}' in allowlist."));
                    }
                }
            }

            if (selection.Adapters is not null)
            {
                foreach (KeyValuePair<string, RaviaPluginAdapterOverrideV1> adapterKvp in selection.Adapters)
                {
                    string safeAdapterOs = FormatValueForDiagnostic(adapterKvp.Key);
                    ValidateAdapterOverride(adapterKvp.Key, adapterKvp.Value, $"{prefix}.adapters.{safeAdapterOs}", diagnostics);
                }
            }
        }

        return new RaviaPluginValidationResult(diagnostics);
    }

    /// <summary>Validates a package-authored <c>ravia/ravia.plugin.json</c> manifest.</summary>
    public static RaviaPluginValidationResult ValidateManifest(RaviaPluginManifestV1 manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var diagnostics = new List<RaviaPluginDiagnostic>();

        if (manifest.SchemaVersion != RaviaPluginManifestV1.SupportedSchemaVersion)
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                "schemaVersion",
                $"Unsupported plugin manifest schemaVersion '{manifest.SchemaVersion}'. Supported version: {RaviaPluginManifestV1.SupportedSchemaVersion}."));
        }

        if (!IsValidPackageId(manifest.Id))
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.UnknownOrAmbiguousId,
                "id",
                $"Invalid plugin package ID '{FormatValueForDiagnostic(manifest.Id)}'."));
        }

        if (!IsExactSemVer(manifest.Version))
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                "version",
                "Plugin manifest version must be an exact semantic version."));
        }

        if (manifest.RaviaVersionRange is not null && !IsValidSemVerRange(manifest.RaviaVersionRange))
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                "raviaVersionRange",
                $"Invalid Ravia version range '{FormatValueForDiagnostic(manifest.RaviaVersionRange)}'."));
        }

        ValidateNoForbiddenExtensionData(manifest.ExtensionData, "$", diagnostics);

        bool hasValidKind = manifest.TryParseKind(out RaviaPluginKind parsedKind);
        if (!hasValidKind)
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                "kind",
                $"Unknown plugin kind '{FormatValueForDiagnostic(manifest.Kind)}'. Expected 'native' or 'portable'."));
        }

        int platformCount = manifest.Platforms?.Count ?? 0;
        if (hasValidKind && parsedKind == RaviaPluginKind.Native && platformCount == 0)
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                "platforms",
                "Native plugin manifest must declare at least one platform entry; use kind 'portable' for pure managed libraries."));
        }

        if (manifest.Platforms is not null)
        {
            foreach (KeyValuePair<string, RaviaPluginPlatformSpecV1> kvp in manifest.Platforms)
            {
                ValidatePlatformSpec(kvp.Key, kvp.Value, diagnostics);
            }
        }

        return new RaviaPluginValidationResult(diagnostics);
    }

    /// <summary>
    /// Validates that <paramref name="manifest"/> (plus any <paramref name="selection"/> overrides) covers
    /// every required application target <c>(os, rid)</c> without ever inferring simulator support from device RIDs.
    /// </summary>
    public static RaviaPluginValidationResult ValidateTargetCoverage(
        RaviaPluginManifestV1 manifest,
        RaviaPluginSelectionV1 selection,
        IReadOnlyList<(string Os, string Rid)> requiredTargets)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(selection);
        ArgumentNullException.ThrowIfNull(requiredTargets);

        var diagnostics = new List<RaviaPluginDiagnostic>();
        if (manifest.TryParseKind(out RaviaPluginKind kind) && kind == RaviaPluginKind.Portable)
        {
            return new RaviaPluginValidationResult(diagnostics);
        }

        HashSet<string>? allowlist = selection.Platforms is not null
            ? new HashSet<string>(selection.Platforms.Where(static p => !string.IsNullOrWhiteSpace(p)), StringComparer.OrdinalIgnoreCase)
            : null;

        for (int i = 0; i < requiredTargets.Count; i++)
        {
            (string os, string rid) = requiredTargets[i];
            if (allowlist is not null && !allowlist.Contains(os))
            {
                continue;
            }

            string safeOs = FormatValueForDiagnostic(os);
            string safeRid = FormatValueForDiagnostic(rid);
            if (selection.Adapters is not null &&
                selection.Adapters.TryGetValue(os, out RaviaPluginAdapterOverrideV1? overrideAdapter))
            {
                ValidateAdapterOverride(os, overrideAdapter, $"adapters.{safeOs}", diagnostics);
                bool overrideSupportsRid = overrideAdapter is not null && ContainsExactRid(overrideAdapter.Rids, rid);
                if (!overrideSupportsRid && !selection.Optional)
                {
                    diagnostics.Add(new RaviaPluginDiagnostic(
                        RaviaPluginDiagnosticCode.MissingRequiredTarget,
                        $"adapters.{safeOs}.rids",
                        $"Adapter override for '{safeOs}' does not declare verified exact support for required RID '{safeRid}'."));
                }

                continue;
            }

            bool supported = false;
            if (manifest.Platforms is not null &&
                manifest.Platforms.TryGetValue(os, out RaviaPluginPlatformSpecV1? platformSpec) &&
                platformSpec is not null)
            {
                supported = ContainsExactRid(platformSpec.Rids, rid) ||
                            ContainsExactRid(platformSpec.SimulatorRids, rid);
            }

            if (!supported && !selection.Optional)
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.MissingRequiredTarget,
                    $"platforms.{safeOs}",
                    $"Plugin '{FormatValueForDiagnostic(manifest.Id)}' {FormatValueForDiagnostic(manifest.Version)} does not support required target '{safeOs}' ({safeRid}). " +
                    "Mark the plugin optional, restrict 'platforms', or configure an explicit adapter override."));
            }
        }

        return new RaviaPluginValidationResult(diagnostics);
    }

    /// <summary>
    /// Validates <c>ravia.plugins.lock.json</c> schema version, <paramref name="expectedInputDigest"/> freshness,
    /// core adapter fields, and cross-machine lock hygiene (no local paths, timestamps, or credentials).
    /// </summary>
    public static RaviaPluginValidationResult ValidateLock(
        RaviaPluginsLockV1 lockFile,
        string expectedInputDigest)
    {
        ArgumentNullException.ThrowIfNull(lockFile);
        var diagnostics = new List<RaviaPluginDiagnostic>();

        if (lockFile.SchemaVersion != RaviaPluginManifestV1.SupportedSchemaVersion)
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                "schemaVersion",
                $"Unsupported lock schemaVersion '{lockFile.SchemaVersion}'."));
        }

        if (!IsExactSemVer(lockFile.ResolverVersion) ||
            ContainsForbiddenLocalPathOrSecret(lockFile.ResolverVersion))
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                "resolverVersion",
                "Lock file 'resolverVersion' must be an exact semantic version free of local paths or credentials."));
        }

        if (!IsValidSha256Digest(lockFile.InputDigest) || ContainsForbiddenLocalPathOrSecret(lockFile.InputDigest))
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                "inputDigest",
                "Lock file 'inputDigest' must be a valid sha256:<64-hex> digest."));
        }
        else if (!string.Equals(lockFile.InputDigest, expectedInputDigest, StringComparison.Ordinal))
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.StaleMapping,
                "inputDigest",
                "Plugin lock inputDigest does not match current workspace inputs. Run 'ravia plugin restore'."));
        }

        ValidateNoForbiddenExtensionData(lockFile.ExtensionData, "$", diagnostics);

        if (lockFile.Plugins is null)
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                "plugins",
                "Lock file 'plugins' list must not be null."));
            return new RaviaPluginValidationResult(diagnostics);
        }

        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < lockFile.Plugins.Count; i++)
        {
            RaviaPluginLockEntryV1? entry = lockFile.Plugins[i];
            string entryPrefix = $"plugins[{i}]";
            if (entry is null)
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                    entryPrefix,
                    "Lock file plugin entry must not be null."));
                continue;
            }

            ValidateNoForbiddenExtensionData(entry.ExtensionData, entryPrefix, diagnostics);

            string safeEntryId = FormatValueForDiagnostic(entry.Id);
            if (!IsValidPackageId(entry.Id))
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.UnknownOrAmbiguousId,
                    $"{entryPrefix}.id",
                    $"Invalid plugin package ID '{safeEntryId}' in lock file."));
            }
            else if (!seenIds.Add(entry.Id))
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.DependencyConflict,
                    $"{entryPrefix}.id",
                    $"Duplicate lock entry for plugin '{safeEntryId}'."));
            }

            if (!IsExactSemVer(entry.Version) || ContainsForbiddenLocalPathOrSecret(entry.Version))
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                    $"{entryPrefix}.version",
                    $"Lock entry for '{safeEntryId}' must specify an exact semantic version free of local paths or credentials."));
            }

            if (ContainsForbiddenLocalPathOrSecret(entry.ContentHash))
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                    $"{entryPrefix}.contentHash",
                    $"Lock entry for '{safeEntryId}' contains a forbidden local path or credential token."));
            }
            else if (!IsValidSha256Digest(entry.ContentHash))
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                    $"{entryPrefix}.contentHash",
                    $"Lock entry for '{safeEntryId}' must specify a valid sha256:<64-hex> contentHash."));
            }

            if (entry.Dependencies is not null)
            {
                for (int d = 0; d < entry.Dependencies.Count; d++)
                {
                    string? dep = entry.Dependencies[d];
                    if (ContainsForbiddenLocalPathOrSecret(dep) || !IsValidPackageId(dep))
                    {
                        diagnostics.Add(new RaviaPluginDiagnostic(
                            RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                            $"{entryPrefix}.dependencies[{d}]",
                            $"Lock entry for '{safeEntryId}' contains invalid dependency package ID '{FormatValueForDiagnostic(dep)}'."));
                    }
                }
            }

            if (entry.Adapters is null)
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                    $"{entryPrefix}.adapters",
                    $"Lock entry for '{safeEntryId}' has null 'adapters' list."));
                continue;
            }

            var seenAdapterTargets = new HashSet<(string Os, string Rid)>();
            for (int a = 0; a < entry.Adapters.Count; a++)
            {
                ValidateLockAdapter(entry.Adapters[a], $"{entryPrefix}.adapters[{a}]", seenAdapterTargets, diagnostics);
            }
        }

        return new RaviaPluginValidationResult(diagnostics);
    }

    private static void ValidateLockAdapter(
        RaviaPluginLockAdapterV1? adapter,
        string prefix,
        HashSet<(string Os, string Rid)> seenAdapterTargets,
        List<RaviaPluginDiagnostic> diagnostics)
    {
        if (adapter is null)
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                prefix,
                "Lock adapter entry must not be null."));
            return;
        }

        ValidateNoForbiddenExtensionData(adapter.ExtensionData, prefix, diagnostics);

        if (string.IsNullOrWhiteSpace(adapter.Os) || !AllowedOsKeys.Contains(adapter.Os))
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                $"{prefix}.os",
                "Unknown platform key in lock adapter."));
        }

        if (ContainsForbiddenLocalPathOrSecret(adapter.Package))
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                $"{prefix}.package",
                "Lock adapter package contains a forbidden local path or credential token."));
        }
        else if (!IsValidPackageId(adapter.Package))
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                $"{prefix}.package",
                $"Invalid adapter package '{FormatValueForDiagnostic(adapter.Package)}' in lock file."));
        }

        if (!IsExactSemVer(adapter.Version) || ContainsForbiddenLocalPathOrSecret(adapter.Version))
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                $"{prefix}.version",
                "Lock adapter version must be an exact semantic version free of local paths or credentials."));
        }

        if (adapter.Rids is null || adapter.Rids.Count == 0)
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                $"{prefix}.rids",
                "Lock adapter must declare at least one exact RID."));
        }
        else
        {
            ValidateRidList(adapter.Rids, $"{prefix}.rids", diagnostics);
            if (!string.IsNullOrWhiteSpace(adapter.Os) && AllowedOsKeys.Contains(adapter.Os))
            {
                string osNorm = adapter.Os.ToLowerInvariant();
                for (int r = 0; r < adapter.Rids.Count; r++)
                {
                    string? rid = adapter.Rids[r];
                    if (!string.IsNullOrWhiteSpace(rid) &&
                        RidRegex().IsMatch(rid) &&
                        !seenAdapterTargets.Add((osNorm, rid.ToLowerInvariant())))
                    {
                        diagnostics.Add(new RaviaPluginDiagnostic(
                            RaviaPluginDiagnosticCode.DependencyConflict,
                            $"{prefix}.rids[{r}]",
                            $"Conflicting lock adapter mappings claim target '{osNorm}/{rid}'."));
                    }
                }
            }
        }

        if (!IsValidQualifiedTypeName(adapter.EntryPoint))
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidProvider,
                $"{prefix}.entryPoint",
                "Invalid IRaviaPlugin entry point in lock file."));
        }

        ValidatePermissionsList(adapter.Permissions, $"{prefix}.permissions", diagnostics);
    }

    private static void ValidateAdapterOverride(
        string osKey,
        RaviaPluginAdapterOverrideV1? overrideAdapter,
        string prefix,
        List<RaviaPluginDiagnostic> diagnostics)
    {
        string safeOsKey = FormatValueForDiagnostic(osKey);
        if (string.IsNullOrWhiteSpace(osKey) || !AllowedOsKeys.Contains(osKey))
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                prefix,
                $"Unknown platform key '{safeOsKey}' in adapter override."));
        }

        if (overrideAdapter is null)
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                prefix,
                $"Adapter override for '{safeOsKey}' cannot be null."));
            return;
        }

        if (!IsValidPackageId(overrideAdapter.Package) || !IsExactSemVer(overrideAdapter.Version))
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                prefix,
                $"Adapter override for '{safeOsKey}' must specify a valid package ID and exact semantic version."));
        }

        if (overrideAdapter.Rids is not null)
        {
            if (overrideAdapter.Rids.Count == 0)
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                    $"{prefix}.rids",
                    $"Adapter override for '{safeOsKey}' cannot declare an empty 'rids' list."));
            }
            else
            {
                ValidateRidList(overrideAdapter.Rids, $"{prefix}.rids", diagnostics);
            }
        }

        if (!string.IsNullOrWhiteSpace(overrideAdapter.EntryPoint) &&
            !IsValidQualifiedTypeName(overrideAdapter.EntryPoint))
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidProvider,
                $"{prefix}.entryPoint",
                $"Invalid IRaviaPlugin entry point identifier '{FormatValueForDiagnostic(overrideAdapter.EntryPoint)}'."));
        }
    }

    private static void ValidatePlatformSpec(
        string osKey,
        RaviaPluginPlatformSpecV1? spec,
        List<RaviaPluginDiagnostic> diagnostics)
    {
        string safeOsKey = FormatValueForDiagnostic(osKey);
        string prefix = $"platforms.{safeOsKey}";
        if (!AllowedOsKeys.Contains(osKey))
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                prefix,
                $"Unknown platform key '{safeOsKey}'. Expected one of: windows, linux, macos, ios, android, web."));
        }

        if (spec is null)
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                prefix,
                $"Platform specification for '{safeOsKey}' cannot be null."));
            return;
        }

        ValidateNoForbiddenExtensionData(spec.ExtensionData, prefix, diagnostics);

        if (!IsValidPackageId(spec.Package))
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                $"{prefix}.package",
                $"Invalid adapter package ID '{FormatValueForDiagnostic(spec.Package)}'."));
        }

        if (!IsExactSemVer(spec.Version))
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                $"{prefix}.version",
                $"Adapter version for '{safeOsKey}' must be an exact semantic version."));
        }

        int ridCount = spec.Rids?.Count ?? 0;
        int simRidCount = spec.SimulatorRids?.Count ?? 0;
        if (ridCount == 0 && simRidCount == 0)
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                $"{prefix}.rids",
                $"Platform '{safeOsKey}' must declare at least one exact RID."));
        }

        if (spec.Rids is not null)
        {
            ValidateRidList(spec.Rids, $"{prefix}.rids", diagnostics);
        }

        if (spec.SimulatorRids is not null)
        {
            ValidateRidList(spec.SimulatorRids, $"{prefix}.simulatorRids", diagnostics);
        }

        if (!IsValidQualifiedTypeName(spec.EntryPoint))
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidProvider,
                $"{prefix}.entryPoint",
                $"Invalid IRaviaPlugin entryPoint identifier '{FormatValueForDiagnostic(spec.EntryPoint)}'."));
        }

        ValidatePermissionsList(spec.Permissions, $"{prefix}.permissions", diagnostics);
        ValidateNativeAssetKinds(spec.NativeAssetKinds, $"{prefix}.nativeAssetKinds", diagnostics);
        ValidateCapabilityList(spec.RequiredCapabilities, $"{prefix}.requiredCapabilities", diagnostics);
        ValidateCapabilityList(spec.OptionalCapabilities, $"{prefix}.optionalCapabilities", diagnostics);

        if (spec.MinOsVersion is not null && !MinOsVersionRegex().IsMatch(spec.MinOsVersion))
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                $"{prefix}.minOsVersion",
                $"Invalid minOsVersion '{FormatValueForDiagnostic(spec.MinOsVersion)}' for platform '{safeOsKey}'."));
        }

        if (spec.OptionsSchema is not null && !IsValidOptionsSchema(spec.OptionsSchema))
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                $"{prefix}.optionsSchema",
                $"Invalid optionsSchema '{FormatValueForDiagnostic(spec.OptionsSchema)}' for platform '{safeOsKey}'."));
        }
    }

    private static bool IsValidSemVerRange(string value)
    {
        if (string.IsNullOrWhiteSpace(value) ||
            ContainsForbiddenLocalPathOrSecret(value) ||
            value.IndexOfAny(['\r', '\n', '\t']) >= 0)
        {
            return false;
        }

        string[] clauses = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (clauses.Length == 0)
        {
            return false;
        }

        for (int i = 0; i < clauses.Length; i++)
        {
            if (!SemVerRangeClauseRegex().IsMatch(clauses[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsValidOptionsSchema(string value) =>
        !string.IsNullOrWhiteSpace(value) &&
        !ContainsForbiddenLocalPathOrSecret(value) &&
        !value.Contains("..", StringComparison.Ordinal) &&
        OptionsSchemaRegex().IsMatch(value);

    private static void ValidatePermissionsList(
        List<string>? permissions,
        string fieldPath,
        List<RaviaPluginDiagnostic> diagnostics)
    {
        if (permissions is null)
        {
            return;
        }

        for (int i = 0; i < permissions.Count; i++)
        {
            string? perm = permissions[i];
            if (string.IsNullOrWhiteSpace(perm) ||
                !RaviaPermissionCatalog.TryGetStandard(perm, out RaviaPermissionDefinition? permissionDef) ||
                permissionDef is null)
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                    $"{fieldPath}[{i}]",
                    $"Unknown permission '{FormatValueForDiagnostic(perm)}' not present in RaviaPermissionCatalog."));
            }
        }
    }

    private static void ValidateNativeAssetKinds(
        List<string>? assetKinds,
        string fieldPath,
        List<RaviaPluginDiagnostic> diagnostics)
    {
        if (assetKinds is null)
        {
            return;
        }

        for (int i = 0; i < assetKinds.Count; i++)
        {
            string? kind = assetKinds[i];
            if (string.IsNullOrWhiteSpace(kind) || !AllowedNativeAssetKinds.Contains(kind))
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                    $"{fieldPath}[{i}]",
                    $"Unsupported native asset kind '{FormatValueForDiagnostic(kind)}'."));
            }
        }
    }

    private static void ValidateCapabilityList(
        List<string>? capabilities,
        string fieldPath,
        List<RaviaPluginDiagnostic> diagnostics)
    {
        if (capabilities is null)
        {
            return;
        }

        for (int i = 0; i < capabilities.Count; i++)
        {
            string? cap = capabilities[i];
            if (string.IsNullOrWhiteSpace(cap) || !CapabilityIdRegex().IsMatch(cap))
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                    $"{fieldPath}[{i}]",
                    $"Invalid capability identifier '{FormatValueForDiagnostic(cap)}'."));
            }
        }
    }

    private static void ValidateRidList(
        List<string> rids,
        string fieldPath,
        List<RaviaPluginDiagnostic> diagnostics)
    {
        for (int i = 0; i < rids.Count; i++)
        {
            string? rid = rids[i];
            if (string.IsNullOrWhiteSpace(rid) || !RidRegex().IsMatch(rid))
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                    $"{fieldPath}[{i}]",
                    $"Invalid runtime identifier '{FormatValueForDiagnostic(rid)}'."));
            }
        }
    }

    private static void ValidateNoForbiddenExtensionData(
        Dictionary<string, System.Text.Json.JsonElement>? extensionData,
        string pathPrefix,
        List<RaviaPluginDiagnostic> diagnostics)
    {
        if (extensionData is null || extensionData.Count == 0)
        {
            return;
        }

        foreach (string key in extensionData.Keys)
        {
            string safeKey = FormatValueForDiagnostic(key);
            string reason = ForbiddenMetadataKeys.Contains(key)
                ? $"Forbidden unsafe or machine-local metadata field '{safeKey}' is not permitted."
                : $"Unrecognized schema v1 metadata field '{safeKey}'.";
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                $"{pathPrefix}.{safeKey}",
                reason));
        }
    }

    private static bool IsValidPackageId(string? id) =>
        !string.IsNullOrWhiteSpace(id) &&
        PackageIdRegex().IsMatch(id) &&
        !id.Contains("..", StringComparison.Ordinal);

    private static bool IsExactSemVer(string? version) =>
        !string.IsNullOrWhiteSpace(version) &&
        ExactSemVerRegex().IsMatch(version);

    private static bool IsValidSha256Digest(string? digest) =>
        !string.IsNullOrWhiteSpace(digest) &&
        Sha256DigestRegex().IsMatch(digest);

    private static bool IsValidQualifiedTypeName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || !QualifiedTypeNameRegex().IsMatch(value))
        {
            return false;
        }

        string[] segments = value.Split('.');
        for (int i = 0; i < segments.Length; i++)
        {
            if (CSharpReservedKeywords.Contains(segments[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ContainsExactRid(List<string>? rids, string rid)
    {
        if (rids is null)
        {
            return false;
        }

        for (int i = 0; i < rids.Count; i++)
        {
            if (string.Equals(rids[i], rid, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string FormatValueForDiagnostic(string? value) =>
        ContainsForbiddenLocalPathOrSecret(value) ? "<redacted>" : value ?? "<null>";

    private static bool ContainsForbiddenLocalPathOrSecret(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        ReadOnlySpan<char> trimmed = value.AsSpan().TrimStart();
        return trimmed.StartsWith("/", StringComparison.Ordinal) ||
               trimmed.StartsWith("~/", StringComparison.Ordinal) ||
               trimmed.StartsWith("./", StringComparison.Ordinal) ||
               trimmed.StartsWith(".\\", StringComparison.Ordinal) ||
               trimmed.StartsWith("\\\\", StringComparison.Ordinal) ||
               value.Contains("file://", StringComparison.OrdinalIgnoreCase) ||
               value.Contains("..", StringComparison.Ordinal) ||
               WindowsDrivePathRegex().IsMatch(value) ||
               value.Contains("Bearer ", StringComparison.OrdinalIgnoreCase) ||
               value.Contains("Basic ", StringComparison.OrdinalIgnoreCase) ||
               value.Contains("token=", StringComparison.OrdinalIgnoreCase) ||
               value.Contains("apiKey=", StringComparison.OrdinalIgnoreCase) ||
               value.Contains("secret=", StringComparison.OrdinalIgnoreCase) ||
               value.Contains("password=", StringComparison.OrdinalIgnoreCase);
    }
}
