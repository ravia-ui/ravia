namespace Ravia.Cli.Plugins;

public static partial class RaviaPluginResolver
{
    private static async Task ResolveOverrideTargetAsync(
        string pluginId,
        RaviaPluginDeclaredTarget target,
        RaviaPluginAdapterOverrideV1 overrideSpec,
        bool isTargetActive,
        bool lockDigestMatchesCurrentInput,
        RaviaSemVer workspaceFrameworkVer,
        RaviaPluginLockEntryV1? existingPluginLock,
        IReadOnlyList<RaviaPluginFeedSource> sources,
        IRaviaPluginFeedClient feedClient,
        Dictionary<(string Package, string Version), RaviaPluginResolvedPackage?> overrideCache,
        Dictionary<string, MutableLockAdapter> adaptersByOs,
        List<RaviaPluginTargetStatus> targetStatuses,
        List<RaviaPluginDiagnostic> diagnostics,
        CancellationToken ct)
    {
        if (!isTargetActive)
        {
            RaviaPluginLockAdapterV1? locked = existingPluginLock?.Adapters?.FirstOrDefault(a =>
                a is not null &&
                string.Equals(a.Os, target.Os, StringComparison.Ordinal) &&
                string.Equals(a.Package, overrideSpec.Package, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(a.Version, overrideSpec.Version, StringComparison.Ordinal) &&
                a.IsOverride);

            bool overrideRidsVerified = overrideSpec.Rids is null ||
                (ContainsExactRid(overrideSpec.Rids, target.Rid) &&
                 (overrideSpec.Rids.All(r => locked?.Rids?.Contains(r, StringComparer.Ordinal) == true) ||
                  lockDigestMatchesCurrentInput));

            bool lockedMatches = locked is not null &&
                                 locked.Rids is not null &&
                                 locked.Rids.Contains(target.Rid, StringComparer.Ordinal) &&
                                 !string.IsNullOrWhiteSpace(locked.EntryPoint) &&
                                 (string.IsNullOrWhiteSpace(overrideSpec.EntryPoint) ||
                                  string.Equals(locked.EntryPoint, overrideSpec.EntryPoint, StringComparison.Ordinal)) &&
                                 overrideRidsVerified;

            if (!lockedMatches || locked is null)
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.StaleMapping,
                    $"plugins.{pluginId}.adapters.{target.Os}",
                    $"Inactive adapter override '{overrideSpec.Package}@{overrideSpec.Version}' for '{target.Os}' on plugin '{pluginId}' lacks verified locked metadata. Run a full 'ravia plugin restore' (without --platform/--rid) first."));
                return;
            }

            AddOrUpdateLockAdapter(
                adaptersByOs,
                target.Os,
                target.Rid,
                locked.Package,
                locked.Version,
                locked.EntryPoint,
                locked.Permissions ?? (IReadOnlyList<string>)Array.Empty<string>(),
                isOverride: true);

            targetStatuses.Add(new RaviaPluginTargetStatus(
                pluginId,
                target.Os,
                target.Rid,
                "locked-inactive-override",
                locked.Package,
                locked.Version,
                locked.EntryPoint,
                true,
                locked.Permissions ?? (IReadOnlyList<string>)Array.Empty<string>(),
                Array.Empty<string>(),
                Array.Empty<string>(),
                Array.Empty<string>(),
                "Reused verified locked metadata (0 fetches)."));
            return;
        }

        // Active override: fetch once per (package, version) and validate exhaustively.
        (string Package, string Version) cacheKey = (overrideSpec.Package, overrideSpec.Version);
        if (!overrideCache.TryGetValue(cacheKey, out RaviaPluginResolvedPackage? overridePkg))
        {
            IReadOnlyList<RaviaPluginFeedSource> ovSources = feedClient.FilterSourcesForPackage(
                overrideSpec.Package,
                sources,
                out bool ovBlocked);

            if (ovBlocked)
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.UnknownOrAmbiguousId,
                    $"plugins.{pluginId}.adapters.{target.Os}",
                    $"Override adapter '{overrideSpec.Package}' is blocked by NuGet.Config <packageSourceMapping>."));
                return;
            }

            overridePkg = await feedClient.FetchPackageAsync(
                overrideSpec.Package,
                overrideSpec.Version,
                ovSources,
                ct).ConfigureAwait(false);
            overrideCache[cacheKey] = overridePkg;
        }

        if (overridePkg is null)
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.UnknownOrAmbiguousId,
                $"plugins.{pluginId}.adapters.{target.Os}",
                $"Override adapter package '{overrideSpec.Package}' version '{overrideSpec.Version}' was not found on configured feeds."));
            return;
        }

        if (!string.IsNullOrEmpty(overridePkg.ManifestParseError) || overridePkg.Manifest is null)
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                $"plugins.{pluginId}.adapters.{target.Os}",
                $"Override adapter '{overrideSpec.Package}' {overrideSpec.Version} has invalid or missing ravia/ravia.plugin.json: {overridePkg.ManifestParseError ?? "missing manifest"}."));
            return;
        }

        RaviaPluginValidationResult ovManifestVal = RaviaPluginManifestValidator.ValidateManifest(overridePkg.Manifest);
        if (!ovManifestVal.IsValid)
        {
            diagnostics.AddRange(ovManifestVal.Diagnostics);
            return;
        }

        if (!string.Equals(overridePkg.Id, overridePkg.Manifest.Id, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(overridePkg.Version, overridePkg.Manifest.Version, StringComparison.Ordinal) ||
            !string.Equals(overridePkg.Id, overrideSpec.Package, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(overridePkg.Version, overrideSpec.Version, StringComparison.Ordinal))
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                $"plugins.{pluginId}.adapters.{target.Os}",
                $"Override adapter .nuspec/manifest identity ({overridePkg.Id} {overridePkg.Version}) does not match requested override '{overrideSpec.Package}@{overrideSpec.Version}'."));
            return;
        }

        if (!string.IsNullOrWhiteSpace(overridePkg.Manifest.RaviaVersionRange))
        {
            if (!RaviaSemVerRange.TryParse(overridePkg.Manifest.RaviaVersionRange, out RaviaSemVerRange? ovRange) ||
                ovRange is null ||
                !ovRange.IsSatisfiedBy(workspaceFrameworkVer))
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                    $"plugins.{pluginId}.adapters.{target.Os}.raviaVersionRange",
                    $"Override adapter '{overrideSpec.Package}' {overrideSpec.Version} requires Ravia '{overridePkg.Manifest.RaviaVersionRange}', incompatible with workspace version '{workspaceFrameworkVer}'."));
                return;
            }
        }

        if (!overridePkg.NuspecDependencyIds.Contains(pluginId, StringComparer.OrdinalIgnoreCase))
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                $"plugins.{pluginId}.adapters.{target.Os}",
                $"Override adapter '{overrideSpec.Package}' {overrideSpec.Version} must declare a .nuspec dependency on public plugin '{pluginId}'."));
            return;
        }

        if (overridePkg.Manifest.Platforms is null ||
            !overridePkg.Manifest.Platforms.TryGetValue(target.Os, out RaviaPluginPlatformSpecV1? ovPlat) ||
            ovPlat is null)
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.MissingRequiredTarget,
                $"plugins.{pluginId}.adapters.{target.Os}",
                $"Override adapter '{overrideSpec.Package}' {overrideSpec.Version} does not declare support for OS '{target.Os}'."));
            return;
        }

        if (!string.Equals(ovPlat.Package, overrideSpec.Package, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(ovPlat.Version, overrideSpec.Version, StringComparison.Ordinal))
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                $"plugins.{pluginId}.adapters.{target.Os}",
                $"Override adapter manifest platforms.{target.Os} ({ovPlat.Package} {ovPlat.Version}) does not match requested override '{overrideSpec.Package}@{overrideSpec.Version}'."));
            return;
        }

        bool manifestCoversRid = ContainsExactRid(ovPlat.Rids, target.Rid) || ContainsExactRid(ovPlat.SimulatorRids, target.Rid);
        if (!manifestCoversRid)
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.MissingRequiredTarget,
                $"plugins.{pluginId}.adapters.{target.Os}.rids",
                $"Override adapter '{overrideSpec.Package}' {overrideSpec.Version} does not declare exact support for RID '{target.Rid}' on '{target.Os}'."));
            return;
        }

        if (overrideSpec.Rids is not null)
        {
            for (int i = 0; i < overrideSpec.Rids.Count; i++)
            {
                string declaredRid = overrideSpec.Rids[i];
                if (!ContainsExactRid(ovPlat.Rids, declaredRid) && !ContainsExactRid(ovPlat.SimulatorRids, declaredRid))
                {
                    diagnostics.Add(new RaviaPluginDiagnostic(
                        RaviaPluginDiagnosticCode.MissingRequiredTarget,
                        $"plugins.{pluginId}.adapters.{target.Os}.rids",
                        $"Override adapter declaration for '{target.Os}' lists RID '{declaredRid}', which is not supported by '{overrideSpec.Package}' {overrideSpec.Version}."));
                    return;
                }
            }

            if (!ContainsExactRid(overrideSpec.Rids, target.Rid))
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.MissingRequiredTarget,
                    $"plugins.{pluginId}.adapters.{target.Os}.rids",
                    $"Override adapter declaration for '{target.Os}' does not include required workspace RID '{target.Rid}'."));
                return;
            }
        }

        string effectiveEntryPoint = ovPlat.EntryPoint;
        if (!string.IsNullOrWhiteSpace(overrideSpec.EntryPoint) &&
            !string.Equals(overrideSpec.EntryPoint, ovPlat.EntryPoint, StringComparison.Ordinal))
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidProvider,
                $"plugins.{pluginId}.adapters.{target.Os}.entryPoint",
                $"Configured override entryPoint '{overrideSpec.EntryPoint}' does not match '{overrideSpec.Package}' manifest entryPoint '{ovPlat.EntryPoint}'."));
            return;
        }

        // Source permissions & capabilities strictly from override manifest (never inherit replaced adapter's permissions/capabilities).
        IReadOnlyList<string> ovPerms = ovPlat.Permissions ?? (IReadOnlyList<string>)Array.Empty<string>();
        IReadOnlyList<string> ovAssetKinds = ovPlat.NativeAssetKinds ?? (IReadOnlyList<string>)Array.Empty<string>();
        IReadOnlyList<string> ovReqCaps = ovPlat.RequiredCapabilities ?? (IReadOnlyList<string>)Array.Empty<string>();
        IReadOnlyList<string> ovOptCaps = ovPlat.OptionalCapabilities ?? (IReadOnlyList<string>)Array.Empty<string>();

        AddOrUpdateLockAdapter(
            adaptersByOs,
            target.Os,
            target.Rid,
            ovPlat.Package,
            ovPlat.Version,
            effectiveEntryPoint,
            ovPerms,
            isOverride: true);

        targetStatuses.Add(new RaviaPluginTargetStatus(
            pluginId,
            target.Os,
            target.Rid,
            "supported-override",
            ovPlat.Package,
            ovPlat.Version,
            effectiveEntryPoint,
            true,
            ovPerms,
            ovAssetKinds,
            ovReqCaps,
            ovOptCaps));
    }


    private static void ValidateGlobalOwnershipAndConsistency(
        RaviaPluginWorkspace workspace,
        List<RaviaPluginLockEntryV1> lockEntries,
        List<RaviaPluginDiagnostic> diagnostics)
    {
        var packageVersions = new Dictionary<string, (string Version, string Source)>(StringComparer.OrdinalIgnoreCase);
        var entryPointOwners = new Dictionary<(string Os, string Rid, string EntryPoint), string>();

        void RegisterManagedPackage(string packageId, string version, string ownerLabel)
        {
            if (packageVersions.TryGetValue(packageId, out (string Version, string Source) existing))
            {
                if (!string.Equals(existing.Version, version, StringComparison.Ordinal))
                {
                    diagnostics.Add(new RaviaPluginDiagnostic(
                        RaviaPluginDiagnosticCode.DependencyConflict,
                        $"packages.{packageId}",
                        $"Version conflict for package '{packageId}': '{existing.Source}' requires {existing.Version}, while '{ownerLabel}' requires {version}."));
                }
            }
            else
            {
                packageVersions[packageId] = (version, ownerLabel);
            }
        }

        for (int i = 0; i < lockEntries.Count; i++)
        {
            RaviaPluginLockEntryV1 entry = lockEntries[i];
            RegisterManagedPackage(entry.Id, entry.Version, $"ravia.plugins.json ({entry.Id})");

            for (int a = 0; a < entry.Adapters.Count; a++)
            {
                RaviaPluginLockAdapterV1 adapter = entry.Adapters[a];
                RegisterManagedPackage(adapter.Package, adapter.Version, $"ravia.plugins.json ({entry.Id} -> {adapter.Os})");

                for (int r = 0; r < adapter.Rids.Count; r++)
                {
                    (string Os, string Rid, string EntryPoint) epKey = (adapter.Os, adapter.Rids[r], adapter.EntryPoint);
                    if (entryPointOwners.TryGetValue(epKey, out string? existingPlugin) &&
                        !string.Equals(existingPlugin, entry.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        diagnostics.Add(new RaviaPluginDiagnostic(
                            RaviaPluginDiagnosticCode.DependencyConflict,
                            $"plugins.{entry.Id}.adapters.{adapter.Os}.entryPoint",
                            $"Conflicting IRaviaPlugin entryPoint '{adapter.EntryPoint}' on '{adapter.Os}/{adapter.Rids[r]}' claimed by both '{existingPlugin}' and '{entry.Id}'."));
                    }
                    else
                    {
                        entryPointOwners[epKey] = entry.Id;
                    }
                }
            }
        }

        // Reject ANY overlapping manual <PackageReference> or <PackageVersion> (even matching version) to prevent NU1504/NU1506.
        for (int i = 0; i < workspace.AllExplicitReferences.Count; i++)
        {
            RaviaPluginExistingPackageRef manualRef = workspace.AllExplicitReferences[i];
            if (!packageVersions.TryGetValue(manualRef.PackageId, out (string Version, string Source) managed))
            {
                continue;
            }

            string refKind = manualRef.IsCentralVersion ? "<PackageVersion>" : "<PackageReference>";
            string originFile = Path.GetFileName(manualRef.OriginPath);
            bool versionMatches = !string.IsNullOrWhiteSpace(manualRef.Version) &&
                                  RaviaSemVer.TryParseNuGetExactOrVersion(manualRef.Version, out RaviaSemVer manualVer) &&
                                  string.Equals(manualVer.ToString(), managed.Version, StringComparison.Ordinal);

            string detail = versionMatches
                ? $"Duplicate manual {refKind} for plugin-managed package '{manualRef.PackageId}' ({managed.Version}) in '{originFile}' conflicts with {managed.Source}. Remove the manual {refKind} so ravia.plugins.json remains the single source of truth."
                : $"Manual {refKind} for '{manualRef.PackageId}' ({manualRef.Version ?? "unversioned"}) in '{originFile}' conflicts with {managed.Source} ({managed.Version}). Remove the manual {refKind} from '{originFile}'.";

            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.DependencyConflict,
                $"packages.{manualRef.PackageId}",
                detail));
        }
    }

    private static void AddOrUpdateLockAdapter(
        Dictionary<string, MutableLockAdapter> adaptersByOs,
        string os,
        string rid,
        string package,
        string version,
        string entryPoint,
        IReadOnlyList<string> permissions,
        bool isOverride)
    {
        if (!adaptersByOs.TryGetValue(os, out MutableLockAdapter? existing))
        {
            existing = new MutableLockAdapter(os, package, version, entryPoint, isOverride);
            adaptersByOs[os] = existing;
        }

        existing.Rids.Add(rid);
        for (int i = 0; i < permissions.Count; i++)
        {
            existing.Permissions.Add(permissions[i]);
        }
    }

    private static RaviaPluginLockEntryV1? FindExistingLockEntry(RaviaPluginsLockV1? existingLock, string pluginId)
    {
        if (existingLock?.Plugins is null)
        {
            return null;
        }

        for (int i = 0; i < existingLock.Plugins.Count; i++)
        {
            RaviaPluginLockEntryV1? entry = existingLock.Plugins[i];
            if (entry is not null &&
                string.Equals(entry.Id, pluginId, StringComparison.OrdinalIgnoreCase))
            {
                return entry;
            }
        }

        return null;
    }

    private static bool ContainsExactRid(List<string>? list, string rid)
    {
        if (list is null)
        {
            return false;
        }

        for (int i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i], rid, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string FormatCandidateHint(IReadOnlyList<RaviaPluginPackageIdentity> candidates)
    {
        if (candidates.Count == 0)
        {
            return string.Empty;
        }

        var parts = new List<string>(Math.Min(candidates.Count, 5));
        for (int i = 0; i < candidates.Count && i < 5; i++)
        {
            RaviaPluginPackageIdentity c = candidates[i];
            string pub = c.Publishers.Count > 0 ? $" by {string.Join(", ", c.Publishers)}" : string.Empty;
            parts.Add($"{c.Id} {c.Version}{pub} [{c.SourceName}]");
        }

        return $" Candidates: {string.Join("; ", parts)}. Specify an exact package ID.";
    }

    private sealed class MutableLockAdapter
    {
        public MutableLockAdapter(string os, string package, string version, string entryPoint, bool isOverride)
        {
            Os = os;
            Package = package;
            Version = version;
            EntryPoint = entryPoint;
            IsOverride = isOverride;
        }

        public string Os { get; }
        public string Package { get; }
        public string Version { get; }
        public string EntryPoint { get; }
        public bool IsOverride { get; }
        public HashSet<string> Rids { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Permissions { get; } = new(StringComparer.Ordinal);
    }

    private sealed class PackageKeyComparer : IEqualityComparer<(string Package, string Version)>
    {
        public bool Equals((string Package, string Version) x, (string Package, string Version) y) =>
            string.Equals(x.Package, y.Package, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(x.Version, y.Version, StringComparison.Ordinal);

        public int GetHashCode((string Package, string Version) obj) =>
            HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Package),
                StringComparer.Ordinal.GetHashCode(obj.Version));
    }
}
