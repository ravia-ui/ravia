using System.Security.Cryptography;
using System.Text;

namespace Ravia.Cli.Plugins;

/// <summary>Options controlling plugin resolution scope and selected-target filtering.</summary>
public sealed record RaviaPluginResolveOptions(
    IReadOnlyList<string>? ExplicitSources = null,
    bool Offline = false,
    string? SelectedPlatform = null,
    string? SelectedRid = null,
    string? BaselineInputDigest = null);

/// <summary>Per-target resolution status for a single plugin across declared workspace targets.</summary>
public sealed record RaviaPluginTargetStatus(
    string PluginId,
    string Os,
    string Rid,
    string Status,
    string? AdapterPackage,
    string? AdapterVersion,
    string? EntryPoint,
    bool IsOverride,
    IReadOnlyList<string> Permissions,
    IReadOnlyList<string> NativeAssetKinds,
    IReadOnlyList<string> RequiredCapabilities,
    IReadOnlyList<string> OptionalCapabilities,
    string? Note = null);

/// <summary>Complete deterministic resolution outcome produced by <see cref="RaviaPluginResolver"/>.</summary>
public sealed record RaviaPluginResolutionResult(
    bool Succeeded,
    string InputDigest,
    RaviaPluginsLockV1? LockFile,
    IReadOnlyList<RaviaPluginFeedSource> Sources,
    IReadOnlyList<RaviaPluginTargetStatus> TargetStatuses,
    IReadOnlyList<RaviaPluginDiagnostic> Diagnostics,
    IReadOnlyList<RaviaPluginPackageIdentity> Candidates,
    string? FeedError = null);

/// <summary>
/// Core deterministic plugin resolver: evaluates manifests, validates exact target RID coverage, validates
/// community adapter overrides, reuses locked inactive override metadata on selected-target restores, detects
/// duplicate manual ownership and global version conflicts (<c>RAVPLG003</c>), and constructs canonical lock files.
/// </summary>
public static partial class RaviaPluginResolver
{
    /// <summary>Resolver schema implementation version recorded in <c>ravia.plugins.lock.json</c>.</summary>
    public const string ResolverVersion = "1.0.0";

    /// <summary>
    /// Computes the deterministic cross-machine <c>inputDigest</c> (<c>sha256:&lt;64-lower-hex&gt;</c>) from
    /// normalized <paramref name="config"/>, sorted declared workspace <paramref name="targets"/>, CPM flag, and split flag.
    /// Never includes timestamps, local paths, feed URLs, or host OS defaults.
    /// </summary>
    public static string ComputeInputDigest(
        RaviaPluginsAppConfigV1 config,
        IReadOnlyList<RaviaPluginDeclaredTarget> targets,
        bool isCentralPackageManagement,
        bool isSplit)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(targets);

        var sb = new StringBuilder(512);
        sb.Append("schema=1\n");
        sb.Append("cpm=");
        sb.Append(isCentralPackageManagement ? "true\n" : "false\n");
        sb.Append("split=");
        sb.Append(isSplit ? "true\n" : "false\n");

        foreach ((string os, string rid) in targets
            .Select(static t => (t.Os.ToLowerInvariant(), t.Rid.ToLowerInvariant()))
            .Distinct()
            .OrderBy(static t => t.Item1, StringComparer.Ordinal)
            .ThenBy(static t => t.Item2, StringComparer.Ordinal))
        {
            sb.Append("target=");
            sb.Append(os);
            sb.Append('/');
            sb.Append(rid);
            sb.Append('\n');
        }

        if (config.Plugins is not null)
        {
            foreach (KeyValuePair<string, RaviaPluginSelectionV1> kvp in config.Plugins
                .OrderBy(static p => p.Key, StringComparer.Ordinal))
            {
                RaviaPluginSelectionV1 sel = kvp.Value;
                sb.Append("plugin=");
                sb.Append(kvp.Key);
                sb.Append('@');
                sb.Append(sel?.Version ?? string.Empty);
                sb.Append(";optional=");
                sb.Append(sel is not null && sel.Optional ? "true" : "false");
                sb.Append(";manual=");
                sb.Append(sel is not null && sel.ManualRegistration ? "true" : "false");
                sb.Append(";platforms=");
                if (sel?.Platforms is null)
                {
                    sb.Append('*');
                }
                else
                {
                    sb.Append(string.Join(',', sel.Platforms
                        .Select(static p => p.Trim().ToLowerInvariant())
                        .Distinct(StringComparer.Ordinal)
                        .OrderBy(static p => p, StringComparer.Ordinal)));
                }

                sb.Append('\n');

                if (sel?.Adapters is { Count: > 0 })
                {
                    foreach (KeyValuePair<string, RaviaPluginAdapterOverrideV1> ovKvp in sel.Adapters
                        .OrderBy(static a => a.Key, StringComparer.OrdinalIgnoreCase))
                    {
                        RaviaPluginAdapterOverrideV1 ov = ovKvp.Value;
                        sb.Append("override=");
                        sb.Append(kvp.Key);
                        sb.Append(':');
                        sb.Append(ovKvp.Key.Trim().ToLowerInvariant());
                        sb.Append('=');
                        sb.Append(ov?.Package ?? string.Empty);
                        sb.Append('@');
                        sb.Append(ov?.Version ?? string.Empty);
                        sb.Append(";rids=");
                        if (ov?.Rids is { Count: > 0 })
                        {
                            sb.Append(string.Join(',', ov.Rids
                                .Select(static r => r.Trim().ToLowerInvariant())
                                .Distinct(StringComparer.Ordinal)
                                .OrderBy(static r => r, StringComparer.Ordinal)));
                        }

                        sb.Append(";entryPoint=");
                        sb.Append(ov?.EntryPoint ?? string.Empty);
                        sb.Append('\n');
                    }
                }
            }
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return "sha256:" + Convert.ToHexStringLower(hash);
    }

    /// <summary>
    /// Resolves all plugins declared in <paramref name="appConfig"/> against <paramref name="workspace"/> and
    /// <paramref name="feedClient"/>, returning a validated <see cref="RaviaPluginsLockV1"/> on success.
    /// </summary>
    public static async Task<RaviaPluginResolutionResult> ResolveAsync(
        RaviaPluginWorkspace workspace,
        RaviaPluginsAppConfigV1 appConfig,
        RaviaPluginsLockV1? existingLock,
        IRaviaPluginFeedClient feedClient,
        RaviaPluginResolveOptions options,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(appConfig);
        ArgumentNullException.ThrowIfNull(feedClient);
        ArgumentNullException.ThrowIfNull(options);

        string inputDigest = ComputeInputDigest(
            appConfig,
            workspace.AllDeclaredTargets,
            workspace.IsCentralPackageManagement,
            workspace.IsSplit);

        var diagnostics = new List<RaviaPluginDiagnostic>();
        var targetStatuses = new List<RaviaPluginTargetStatus>();
        var candidates = new List<RaviaPluginPackageIdentity>();

        RaviaPluginValidationResult configValidation = RaviaPluginManifestValidator.ValidateAppConfig(appConfig);
        if (!configValidation.IsValid)
        {
            diagnostics.AddRange(configValidation.Diagnostics);
            return new RaviaPluginResolutionResult(
                false,
                inputDigest,
                null,
                Array.Empty<RaviaPluginFeedSource>(),
                targetStatuses,
                diagnostics,
                candidates);
        }

        IReadOnlyList<RaviaPluginFeedSource> sources = await feedClient.GetConfiguredSourcesAsync(
            workspace.WorkspaceRoot,
            options.ExplicitSources,
            options.Offline,
            ct).ConfigureAwait(false);

        if (appConfig.Plugins.Count == 0)
        {
            var emptyLock = new RaviaPluginsLockV1
            {
                SchemaVersion = RaviaPluginManifestV1.SupportedSchemaVersion,
                ResolverVersion = ResolverVersion,
                InputDigest = inputDigest,
                Plugins = new List<RaviaPluginLockEntryV1>(),
            };
            return new RaviaPluginResolutionResult(true, inputDigest, emptyLock, sources, targetStatuses, diagnostics, candidates);
        }

        if (!RaviaSemVer.TryParse(workspace.RaviaFrameworkVersion, out RaviaSemVer workspaceFrameworkVer))
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                "workspace.raviaFrameworkVersion",
                $"Workspace Ravia framework version '{workspace.RaviaFrameworkVersion}' is not a valid SemVer 2.0.0 version."));
            return new RaviaPluginResolutionResult(false, inputDigest, null, sources, targetStatuses, diagnostics, candidates);
        }

        bool hasTargetFilter = !string.IsNullOrWhiteSpace(options.SelectedPlatform) ||
                               !string.IsNullOrWhiteSpace(options.SelectedRid);
        string? filterOs = options.SelectedPlatform?.Trim().ToLowerInvariant();
        string? filterRid = options.SelectedRid?.Trim().ToLowerInvariant();

        var lockEntries = new List<RaviaPluginLockEntryV1>();
        var declaredPluginIds = new HashSet<string>(appConfig.Plugins.Keys, StringComparer.OrdinalIgnoreCase);
        var overridePackageCache = new Dictionary<(string Package, string Version), RaviaPluginResolvedPackage?>(new PackageKeyComparer());

        try
        {
            foreach (KeyValuePair<string, RaviaPluginSelectionV1> kvp in appConfig.Plugins
                .OrderBy(static p => p.Key, StringComparer.Ordinal))
            {
                ct.ThrowIfCancellationRequested();
                string pluginId = kvp.Key;
                RaviaPluginSelectionV1 selection = kvp.Value;

                IReadOnlyList<RaviaPluginFeedSource> pkgSources = feedClient.FilterSourcesForPackage(
                    pluginId,
                    sources,
                    out bool blockedByMapping);

                if (blockedByMapping)
                {
                    diagnostics.Add(new RaviaPluginDiagnostic(
                        RaviaPluginDiagnosticCode.UnknownOrAmbiguousId,
                        $"plugins.{pluginId}",
                        $"Plugin '{pluginId}' is blocked by NuGet.Config <packageSourceMapping>; no configured source maps this package ID."));
                    continue;
                }

                RaviaPluginResolvedPackage? publicPkg = await feedClient.FetchPackageAsync(
                    pluginId,
                    selection.Version,
                    pkgSources,
                    ct).ConfigureAwait(false);

                if (publicPkg is null)
                {
                    IReadOnlyList<RaviaPluginPackageIdentity> foundCandidates = await feedClient.FindCandidatesAsync(
                        pluginId,
                        pkgSources,
                        ct).ConfigureAwait(false);
                    candidates.AddRange(foundCandidates);

                    string candidateHint = FormatCandidateHint(foundCandidates);
                    diagnostics.Add(new RaviaPluginDiagnostic(
                        RaviaPluginDiagnosticCode.UnknownOrAmbiguousId,
                        $"plugins.{pluginId}",
                        $"Plugin package '{pluginId}' version '{selection.Version}' was not found on configured feeds.{candidateHint}"));
                    continue;
                }

                if (!ValidateResolvedPublicPackage(publicPkg, pluginId, selection.Version, workspaceFrameworkVer, diagnostics))
                {
                    continue;
                }

                RaviaPluginManifestV1 manifest = publicPkg.Manifest!;
                bool isPortable = manifest.TryParseKind(out RaviaPluginKind parsedKind) && parsedKind == RaviaPluginKind.Portable;

                HashSet<string>? platformAllowlist = selection.Platforms is not null
                    ? new HashSet<string>(selection.Platforms.Select(static p => p.Trim().ToLowerInvariant()), StringComparer.Ordinal)
                    : null;

                var adaptersByOs = new Dictionary<string, MutableLockAdapter>(StringComparer.Ordinal);
                RaviaPluginLockEntryV1? existingPluginLock = FindExistingLockEntry(existingLock, pluginId);

                foreach (RaviaPluginDeclaredTarget target in workspace.AllDeclaredTargets)
                {
                    if (platformAllowlist is not null && !platformAllowlist.Contains(target.Os))
                    {
                        targetStatuses.Add(new RaviaPluginTargetStatus(
                            pluginId,
                            target.Os,
                            target.Rid,
                            "excluded-by-platforms",
                            null,
                            null,
                            null,
                            false,
                            Array.Empty<string>(),
                            Array.Empty<string>(),
                            Array.Empty<string>(),
                            Array.Empty<string>(),
                            "Excluded by selection 'platforms' allowlist."));
                        continue;
                    }

                    if (isPortable)
                    {
                        targetStatuses.Add(new RaviaPluginTargetStatus(
                            pluginId,
                            target.Os,
                            target.Rid,
                            "supported-portable",
                            null,
                            null,
                            null,
                            false,
                            Array.Empty<string>(),
                            Array.Empty<string>(),
                            Array.Empty<string>(),
                            Array.Empty<string>()));
                        continue;
                    }

                    bool isTargetActive = !hasTargetFilter ||
                                          ((filterOs is null || string.Equals(target.Os, filterOs, StringComparison.Ordinal)) &&
                                           (filterRid is null || string.Equals(target.Rid, filterRid, StringComparison.Ordinal)));

                    if (selection.Adapters is not null &&
                        selection.Adapters.TryGetValue(target.Os, out RaviaPluginAdapterOverrideV1? overrideSpec) &&
                        overrideSpec is not null)
                    {
                        string baselineDigest = options.BaselineInputDigest ?? inputDigest;
                        bool lockDigestMatchesCurrentInput = existingLock is not null &&
                                                             string.Equals(existingLock.InputDigest, baselineDigest, StringComparison.Ordinal);
                        await ResolveOverrideTargetAsync(
                            pluginId,
                            target,
                            overrideSpec,
                            isTargetActive,
                            lockDigestMatchesCurrentInput,
                            workspaceFrameworkVer,
                            existingPluginLock,
                            sources,
                            feedClient,
                            overridePackageCache,
                            adaptersByOs,
                            targetStatuses,
                            diagnostics,
                            ct).ConfigureAwait(false);
                        continue;
                    }

                    ResolveFirstPartyTarget(
                        pluginId,
                        manifest,
                        selection,
                        target,
                        adaptersByOs,
                        targetStatuses,
                        diagnostics);
                }

                List<RaviaPluginLockAdapterV1> finalAdapters = adaptersByOs.Values
                    .OrderBy(static a => a.Os, StringComparer.Ordinal)
                    .Select(static a => new RaviaPluginLockAdapterV1
                    {
                        Os = a.Os,
                        Rids = a.Rids.OrderBy(static r => r, StringComparer.Ordinal).ToList(),
                        Package = a.Package,
                        Version = a.Version,
                        EntryPoint = a.EntryPoint,
                        Permissions = a.Permissions.OrderBy(static p => p, StringComparer.Ordinal).ToList(),
                        IsOverride = a.IsOverride,
                    })
                    .ToList();

                List<string>? interPluginDeps = publicPkg.NuspecDependencyIds
                    .Where(dep => !string.Equals(dep, manifest.Id, StringComparison.OrdinalIgnoreCase) && declaredPluginIds.Contains(dep))
                    .Select(dep => appConfig.Plugins.Keys.FirstOrDefault(k => string.Equals(k, dep, StringComparison.OrdinalIgnoreCase)) ?? dep)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(static d => d, StringComparer.Ordinal)
                    .ToList();

                lockEntries.Add(new RaviaPluginLockEntryV1
                {
                    Id = manifest.Id,
                    Version = manifest.Version,
                    ContentHash = publicPkg.ContentHash,
                    ManualRegistration = selection.ManualRegistration,
                    Dependencies = interPluginDeps.Count > 0 ? interPluginDeps : null,
                    Adapters = finalAdapters,
                });
            }
        }
        catch (RaviaPluginFeedException ex)
        {
            return new RaviaPluginResolutionResult(
                false,
                inputDigest,
                null,
                sources,
                targetStatuses,
                diagnostics,
                candidates,
                FeedError: ex.Message);
        }

        // Global conflict checks: duplicate manual ownership, cross-plugin/cross-target version skew, duplicate entryPoint, and dependency cycles.
        ValidateGlobalOwnershipAndConsistency(workspace, lockEntries, diagnostics);
        ValidatePluginDependencyAcyclicity(lockEntries, diagnostics);

        if (diagnostics.Count > 0)
        {
            return new RaviaPluginResolutionResult(false, inputDigest, null, sources, targetStatuses, diagnostics, candidates);
        }

        lockEntries.Sort(static (a, b) => string.CompareOrdinal(a.Id, b.Id));
        var lockFile = new RaviaPluginsLockV1
        {
            SchemaVersion = RaviaPluginManifestV1.SupportedSchemaVersion,
            ResolverVersion = ResolverVersion,
            InputDigest = inputDigest,
            Plugins = lockEntries,
        };

        RaviaPluginValidationResult lockValidation = RaviaPluginManifestValidator.ValidateLock(lockFile, inputDigest);
        if (!lockValidation.IsValid)
        {
            diagnostics.AddRange(lockValidation.Diagnostics);
            return new RaviaPluginResolutionResult(false, inputDigest, null, sources, targetStatuses, diagnostics, candidates);
        }

        return new RaviaPluginResolutionResult(true, inputDigest, lockFile, sources, targetStatuses, diagnostics, candidates);
    }

    private static void ValidatePluginDependencyAcyclicity(
        List<RaviaPluginLockEntryV1> lockEntries,
        List<RaviaPluginDiagnostic> diagnostics)
    {
        if (lockEntries.Count <= 1)
        {
            return;
        }

        if (!PluginPropsGenerator.TryComputeTopologicalOrder(lockEntries, out _, out List<string>? cycleNodes) &&
            cycleNodes is { Count: > 0 })
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.DependencyConflict,
                "plugins",
                $"Plugin dependency cycle detected involving: {string.Join(", ", cycleNodes)}. Break the cycle between public plugin .nuspec dependencies."));
        }
    }

    private static bool ValidateResolvedPublicPackage(
        RaviaPluginResolvedPackage pkg,
        string expectedId,
        string expectedVersion,
        RaviaSemVer workspaceFrameworkVer,
        List<RaviaPluginDiagnostic> diagnostics)
    {
        if (!string.IsNullOrEmpty(pkg.ManifestParseError))
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                $"plugins.{expectedId}",
                $"Invalid package metadata for '{expectedId}' {expectedVersion}: {pkg.ManifestParseError}"));
            return false;
        }

        if (pkg.Manifest is null)
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                $"plugins.{expectedId}",
                $"Package '{expectedId}' {expectedVersion} is missing required 'ravia/ravia.plugin.json' manifest."));
            return false;
        }

        RaviaPluginValidationResult manifestVal = RaviaPluginManifestValidator.ValidateManifest(pkg.Manifest);
        if (!manifestVal.IsValid)
        {
            diagnostics.AddRange(manifestVal.Diagnostics);
            return false;
        }

        if (!string.Equals(pkg.Id, expectedId, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(pkg.Version, expectedVersion, StringComparison.Ordinal) ||
            !string.Equals(pkg.Id, pkg.Manifest.Id, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(pkg.Version, pkg.Manifest.Version, StringComparison.Ordinal))
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                $"plugins.{expectedId}",
                $"Package identity mismatch: requested '{expectedId}' {expectedVersion}, .nuspec declared '{pkg.Id}' {pkg.Version}, ravia/ravia.plugin.json declared '{pkg.Manifest.Id}' {pkg.Manifest.Version}."));
            return false;
        }

        if (!string.IsNullOrWhiteSpace(pkg.Manifest.RaviaVersionRange))
        {
            if (!RaviaSemVerRange.TryParse(pkg.Manifest.RaviaVersionRange, out RaviaSemVerRange? range) || range is null)
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                    $"plugins.{expectedId}.raviaVersionRange",
                    $"Invalid raviaVersionRange '{pkg.Manifest.RaviaVersionRange}'."));
                return false;
            }

            if (!range.IsSatisfiedBy(workspaceFrameworkVer))
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                    $"plugins.{expectedId}.raviaVersionRange",
                    $"Plugin '{expectedId}' {expectedVersion} requires Ravia '{pkg.Manifest.RaviaVersionRange}', incompatible with workspace version '{workspaceFrameworkVer}'."));
                return false;
            }
        }

        // Check self-adapter dependency cycle: public .nuspec must never depend on its own platform adapter packages.
        if (pkg.Manifest.Platforms is not null && pkg.NuspecDependencyIds.Count > 0)
        {
            var depSet = new HashSet<string>(pkg.NuspecDependencyIds, StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, RaviaPluginPlatformSpecV1> plat in pkg.Manifest.Platforms)
            {
                if (plat.Value is not null && !string.IsNullOrWhiteSpace(plat.Value.Package) && depSet.Contains(plat.Value.Package))
                {
                    diagnostics.Add(new RaviaPluginDiagnostic(
                        RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                        $"plugins.{expectedId}.platforms.{plat.Key}",
                        $"Dependency cycle detected: public package '{pkg.Id}' declares a .nuspec dependency on its own '{plat.Key}' adapter '{plat.Value.Package}'."));
                    return false;
                }
            }
        }

        return true;
    }


    private static void ResolveFirstPartyTarget(
        string pluginId,
        RaviaPluginManifestV1 manifest,
        RaviaPluginSelectionV1 selection,
        RaviaPluginDeclaredTarget target,
        Dictionary<string, MutableLockAdapter> adaptersByOs,
        List<RaviaPluginTargetStatus> targetStatuses,
        List<RaviaPluginDiagnostic> diagnostics)
    {
        RaviaPluginPlatformSpecV1? spec = null;
        bool supported = manifest.Platforms is not null &&
                         manifest.Platforms.TryGetValue(target.Os, out spec) &&
                         spec is not null &&
                         (ContainsExactRid(spec.Rids, target.Rid) || ContainsExactRid(spec.SimulatorRids, target.Rid));

        if (supported && spec is not null)
        {
            IReadOnlyList<string> perms = spec.Permissions ?? (IReadOnlyList<string>)Array.Empty<string>();
            IReadOnlyList<string> assetKinds = spec.NativeAssetKinds ?? (IReadOnlyList<string>)Array.Empty<string>();
            IReadOnlyList<string> reqCaps = spec.RequiredCapabilities ?? (IReadOnlyList<string>)Array.Empty<string>();
            IReadOnlyList<string> optCaps = spec.OptionalCapabilities ?? (IReadOnlyList<string>)Array.Empty<string>();

            AddOrUpdateLockAdapter(
                adaptersByOs,
                target.Os,
                target.Rid,
                spec.Package,
                spec.Version,
                spec.EntryPoint,
                perms,
                isOverride: false);

            targetStatuses.Add(new RaviaPluginTargetStatus(
                pluginId,
                target.Os,
                target.Rid,
                "supported",
                spec.Package,
                spec.Version,
                spec.EntryPoint,
                false,
                perms,
                assetKinds,
                reqCaps,
                optCaps));
            return;
        }

        if (selection.Optional)
        {
            targetStatuses.Add(new RaviaPluginTargetStatus(
                pluginId,
                target.Os,
                target.Rid,
                "optional-fallback",
                null,
                null,
                null,
                false,
                Array.Empty<string>(),
                Array.Empty<string>(),
                Array.Empty<string>(),
                Array.Empty<string>(),
                $"No adapter for '{target.Os}/{target.Rid}'; running with portable fallback (optional: true)."));
            return;
        }

        string supportedRids = spec is null
            ? "none"
            : string.Join(", ", (spec.Rids ?? []).Concat(spec.SimulatorRids ?? []));
        diagnostics.Add(new RaviaPluginDiagnostic(
            RaviaPluginDiagnosticCode.MissingRequiredTarget,
            $"plugins.{pluginId}.platforms.{target.Os}",
            $"Plugin '{manifest.Id}' {manifest.Version} does not support required target '{target.Os}/{target.Rid}' (declared RIDs for '{target.Os}': {supportedRids}). " +
            "Pass --optional for portable fallback, restrict --platforms, or configure an explicit --adapter override."));
    }

}
