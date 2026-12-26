using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Ravia.Cli.Commands;

namespace Ravia.Cli.Plugins;

public sealed partial class PluginWorkflowService
{
    private static async Task<(bool Ok, string? Version, RaviaPluginDiagnostic? Diagnostic, IReadOnlyList<RaviaPluginPackageIdentity> Candidates)> SelectPluginVersionAsync(
        IRaviaPluginFeedClient feedClient,
        string pluginId,
        string? explicitVersion,
        string workspaceFrameworkVersion,
        IReadOnlyList<RaviaPluginFeedSource> sources,
        CancellationToken ct)
    {
        IReadOnlyList<RaviaPluginFeedSource> filtered = feedClient.FilterSourcesForPackage(pluginId, sources, out bool blockedByMapping);
        if (blockedByMapping)
        {
            return (
                false,
                null,
                new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.UnknownOrAmbiguousId,
                    $"plugins.{pluginId}",
                    $"Plugin '{pluginId}' is blocked by NuGet.Config <packageSourceMapping>; no configured source maps this package ID."),
                Array.Empty<RaviaPluginPackageIdentity>());
        }

        if (!string.IsNullOrWhiteSpace(explicitVersion))
        {
            if (!RaviaSemVer.TryParse(explicitVersion.Trim(), out RaviaSemVer parsedExplicit))
            {
                return (
                    false,
                    null,
                    new RaviaPluginDiagnostic(
                        RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                        $"plugins.{pluginId}.version",
                        $"Version '{explicitVersion}' is not a valid exact SemVer 2.0.0 version."),
                    Array.Empty<RaviaPluginPackageIdentity>());
            }

            return (true, parsedExplicit.ToString(), null, Array.Empty<RaviaPluginPackageIdentity>());
        }

        IReadOnlyList<RaviaPluginPackageIdentity> available = await feedClient.ListVersionsAsync(pluginId, filtered, ct).ConfigureAwait(false);
        if (available.Count == 0)
        {
            IReadOnlyList<RaviaPluginPackageIdentity> candidates = await feedClient.FindCandidatesAsync(pluginId, filtered, ct).ConfigureAwait(false);
            string candHint = candidates.Count == 0
                ? string.Empty
                : $" Candidates: {string.Join("; ", candidates.Take(5).Select(static c => $"{c.Id} {c.Version} [{c.SourceName}]"))}.";
            return (
                false,
                null,
                new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.UnknownOrAmbiguousId,
                    $"plugins.{pluginId}",
                    $"No package versions found for '{pluginId}' on configured feeds.{candHint}"),
                candidates);
        }

        var parsedVersions = new List<RaviaSemVer>(available.Count);
        for (int i = 0; i < available.Count; i++)
        {
            if (RaviaSemVer.TryParse(available[i].Version, out RaviaSemVer sv))
            {
                parsedVersions.Add(sv);
            }
        }

        if (parsedVersions.Count == 0)
        {
            return (
                false,
                null,
                new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                    $"plugins.{pluginId}",
                    $"Package '{pluginId}' has no valid SemVer 2.0.0 versions on configured feeds."),
                Array.Empty<RaviaPluginPackageIdentity>());
        }

        RaviaSemVer? fwVer = RaviaSemVer.TryParse(workspaceFrameworkVersion, out RaviaSemVer fw) ? fw : null;

        // Inspect candidate manifests in descending preference order (stable before prerelease) to evaluate raviaVersionRange.
        var rangeByVersion = new Dictionary<RaviaSemVer, string?>();
        List<RaviaSemVer> ordered = parsedVersions
            .Distinct()
            .OrderBy(static v => v.IsPrerelease ? 1 : 0)
            .ThenByDescending(static v => v)
            .ToList();

        for (int i = 0; i < ordered.Count; i++)
        {
            RaviaSemVer v = ordered[i];
            RaviaPluginResolvedPackage? pkg = await feedClient.FetchPackageAsync(pluginId, v.ToString(), filtered, ct).ConfigureAwait(false);
            string? range = pkg?.Manifest?.RaviaVersionRange;
            rangeByVersion[v] = range;

            if (fwVer is null || string.IsNullOrWhiteSpace(range) ||
                (RaviaSemVerRange.TryParse(range, out RaviaSemVerRange? parsedRange) &&
                 parsedRange is not null &&
                 parsedRange.IsSatisfiedBy(fwVer.Value)))
            {
                // Found highest preferred compatible version.
                return (true, v.ToString(), null, Array.Empty<RaviaPluginPackageIdentity>());
            }
        }

        if (RaviaSemVerRange.TrySelectBestVersion(
            ordered,
            explicitVersion: null,
            fwVer,
            v => rangeByVersion.TryGetValue(v, out string? r) ? r : null,
            out RaviaSemVer fallbackSelected,
            out string? reason))
        {
            return (true, fallbackSelected.ToString(), null, Array.Empty<RaviaPluginPackageIdentity>());
        }

        return (
            false,
            null,
            new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                $"plugins.{pluginId}.raviaVersionRange",
                reason ?? $"No version of '{pluginId}' is compatible with workspace Ravia version '{workspaceFrameworkVersion}'."),
            Array.Empty<RaviaPluginPackageIdentity>());
    }

    private static RaviaPluginsLockV1 EnrichOverridesAndRecomputeDigest(
        RaviaPluginWorkspace workspace,
        RaviaPluginsAppConfigV1 config,
        RaviaPluginsLockV1 lockFile)
    {
        bool changed = false;
        if (lockFile.Plugins is not null)
        {
            for (int i = 0; i < lockFile.Plugins.Count; i++)
            {
                RaviaPluginLockEntryV1 entry = lockFile.Plugins[i];
                if (!config.Plugins.TryGetValue(entry.Id, out RaviaPluginSelectionV1? sel) ||
                    sel.Adapters is null ||
                    entry.Adapters is null)
                {
                    continue;
                }

                for (int a = 0; a < entry.Adapters.Count; a++)
                {
                    RaviaPluginLockAdapterV1 ad = entry.Adapters[a];
                    if (!ad.IsOverride || !sel.Adapters.TryGetValue(ad.Os, out RaviaPluginAdapterOverrideV1? ov) || ov is null)
                    {
                        continue;
                    }

                    if (ov.Rids is null && ad.Rids.Count > 0)
                    {
                        ov.Rids = new List<string>(ad.Rids);
                        changed = true;
                    }

                    if (string.IsNullOrWhiteSpace(ov.EntryPoint) && !string.IsNullOrWhiteSpace(ad.EntryPoint))
                    {
                        ov.EntryPoint = ad.EntryPoint;
                        changed = true;
                    }
                }
            }
        }

        if (!changed)
        {
            return lockFile;
        }

        string updatedDigest = RaviaPluginResolver.ComputeInputDigest(
            config,
            workspace.AllDeclaredTargets,
            workspace.IsCentralPackageManagement,
            workspace.IsSplit);

        return new RaviaPluginsLockV1
        {
            SchemaVersion = lockFile.SchemaVersion,
            ResolverVersion = lockFile.ResolverVersion,
            InputDigest = updatedDigest,
            Plugins = lockFile.Plugins,
        };
    }

    private static void CheckSyncArtifactsDrift(
        RaviaPluginWorkspace workspace,
        RaviaPluginsLockV1? existingLock,
        IReadOnlyList<RaviaPluginDiagnostic> lockLoadDiagnostics,
        string expectedDigest,
        List<RaviaPluginDiagnostic> diagnostics)
    {
        string configPath = Path.Combine(workspace.WorkspaceRoot, "ravia.plugins.json");
        string lockPath = Path.Combine(workspace.WorkspaceRoot, "ravia.plugins.lock.json");
        string propsPath = Path.Combine(workspace.WorkspaceRoot, "ravia.plugins.generated.props");
        string versionsPath = Path.Combine(workspace.WorkspaceRoot, "ravia.plugins.versions.props");

        if (existingLock is null)
        {
            if (lockLoadDiagnostics.Count > 0)
            {
                diagnostics.AddRange(lockLoadDiagnostics);
            }
            else
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.StaleMapping,
                    "ravia.plugins.lock.json",
                    "Missing or invalid ravia.plugins.lock.json. Run 'ravia plugin restore'."));
            }
        }
        else
        {
            diagnostics.AddRange(RaviaPluginManifestValidator.ValidateLock(existingLock, expectedDigest).Diagnostics);
        }

        // Verify every workspace project imports the exact workspace ravia.plugins.generated.props path.
        for (int i = 0; i < workspace.Projects.Count; i++)
        {
            RaviaPluginWorkspaceProject project = workspace.Projects[i];
            if (!project.ImportsGeneratedProps)
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.StaleMapping,
                    Path.GetFileName(project.ProjectPath),
                    $"Project '{Path.GetFileName(project.ProjectPath)}' is missing the expected import '{project.ExpectedGeneratedPropsRelativePath}'. Run 'ravia plugin restore'."));
            }
        }

        if (!File.Exists(propsPath))
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.StaleMapping,
                "ravia.plugins.generated.props",
                "Missing ravia.plugins.generated.props. Run 'ravia plugin restore'."));
            return;
        }

        try
        {
            string actualPropsRaw = File.ReadAllText(propsPath);
            XDocument propsDoc = AssetsGenerator.LoadXmlSafe(propsPath);
            string? embeddedCfgHash = GetProp(propsDoc, "RaviaPluginsConfigContentHash");
            string? embeddedLockHash = GetProp(propsDoc, "RaviaPluginsLockContentHash");
            string? embeddedCpm = GetProp(propsDoc, "RaviaPluginsCpmEnabled");
            string? embeddedVersionsHash = GetProp(propsDoc, "RaviaPluginsVersionsContentHash");
            string? embeddedKnownTargets = GetProp(propsDoc, "RaviaPluginsKnownTargets");

            string actualCfgHash = PluginPropsGenerator.ComputeNormalizedContentHash(File.ReadAllText(configPath));
            if (!string.Equals(embeddedCfgHash, actualCfgHash, StringComparison.Ordinal))
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.StaleMapping,
                    "ravia.plugins.generated.props",
                    "ravia.plugins.generated.props config hash is out of date with ravia.plugins.json. Run 'ravia plugin restore'."));
            }

            string? actualLockHash = null;
            if (File.Exists(lockPath))
            {
                actualLockHash = PluginPropsGenerator.ComputeNormalizedContentHash(File.ReadAllText(lockPath));
                if (!string.Equals(embeddedLockHash, actualLockHash, StringComparison.Ordinal))
                {
                    diagnostics.Add(new RaviaPluginDiagnostic(
                        RaviaPluginDiagnosticCode.StaleMapping,
                        "ravia.plugins.generated.props",
                        "ravia.plugins.generated.props lock hash is out of date with ravia.plugins.lock.json. Run 'ravia plugin restore'."));
                }
            }

            string expectedCpm = workspace.IsCentralPackageManagement ? "true" : "false";
            if (!string.Equals(embeddedCpm, expectedCpm, StringComparison.OrdinalIgnoreCase))
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.StaleMapping,
                    "ravia.plugins.generated.props",
                    "ravia.plugins.generated.props CPM mode does not match current workspace configuration. Run 'ravia plugin restore'."));
            }

            string? actualVersionsHash = null;
            if (workspace.IsCentralPackageManagement)
            {
                if (!File.Exists(versionsPath))
                {
                    diagnostics.Add(new RaviaPluginDiagnostic(
                        RaviaPluginDiagnosticCode.StaleMapping,
                        "ravia.plugins.versions.props",
                        "Missing ravia.plugins.versions.props for Central Package Management. Run 'ravia plugin restore'."));
                }
                else
                {
                    string actualVersionsRaw = File.ReadAllText(versionsPath);
                    actualVersionsHash = PluginPropsGenerator.ComputeNormalizedContentHash(actualVersionsRaw);
                    if (!string.Equals(embeddedVersionsHash, actualVersionsHash, StringComparison.Ordinal))
                    {
                        diagnostics.Add(new RaviaPluginDiagnostic(
                            RaviaPluginDiagnosticCode.StaleMapping,
                            "ravia.plugins.versions.props",
                            "ravia.plugins.versions.props hash is out of date with ravia.plugins.generated.props. Run 'ravia plugin restore'."));
                    }

                    if (existingLock is not null)
                    {
                        string expectedVersionsXml = PluginPropsGenerator.GenerateVersionsPropsXml(existingLock);
                        if (!string.Equals(
                                actualVersionsHash,
                                PluginPropsGenerator.ComputeNormalizedContentHash(expectedVersionsXml),
                                StringComparison.Ordinal))
                        {
                            diagnostics.Add(new RaviaPluginDiagnostic(
                                RaviaPluginDiagnosticCode.StaleMapping,
                                "ravia.plugins.versions.props",
                                "ravia.plugins.versions.props content does not match the expected CPM version entries. Run 'ravia plugin restore'."));
                        }
                    }
                }

                IReadOnlyList<string> dirPkgPaths = workspace.EffectiveDirectoryPackagesPropsPaths;
                if (dirPkgPaths.Count == 0)
                {
                    diagnostics.Add(new RaviaPluginDiagnostic(
                        RaviaPluginDiagnosticCode.StaleMapping,
                        "Directory.Packages.props",
                        "Central Package Management is enabled but Directory.Packages.props is missing. Run 'ravia plugin restore'."));
                }
                else
                {
                    for (int i = 0; i < dirPkgPaths.Count; i++)
                    {
                        string dirPkgPath = dirPkgPaths[i];
                        string displayName = Path.GetRelativePath(workspace.WorkspaceRoot, dirPkgPath).Replace('\\', '/');
                        if (!File.Exists(dirPkgPath))
                        {
                            diagnostics.Add(new RaviaPluginDiagnostic(
                                RaviaPluginDiagnosticCode.StaleMapping,
                                displayName,
                                $"Central Package Management is enabled but '{displayName}' is missing. Run 'ravia plugin restore'."));
                            continue;
                        }

                        string dirPkgDir = Path.GetDirectoryName(dirPkgPath) ?? workspace.WorkspaceRoot;
                        XDocument dirPkgDoc = AssetsGenerator.LoadXmlSafe(dirPkgPath);
                        if (!RaviaPluginWorkspaceDiscovery.HasExactImportTarget(dirPkgDoc, dirPkgDir, versionsPath))
                        {
                            diagnostics.Add(new RaviaPluginDiagnostic(
                                RaviaPluginDiagnosticCode.StaleMapping,
                                displayName,
                                $"'{displayName}' does not import '{Path.GetRelativePath(dirPkgDir, versionsPath).Replace('\\', '/')}'. Run 'ravia plugin restore'."));
                        }
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(embeddedKnownTargets))
            {
                if (workspace.AllDeclaredTargets.Count > 0)
                {
                    diagnostics.Add(new RaviaPluginDiagnostic(
                        RaviaPluginDiagnosticCode.StaleMapping,
                        "ravia.plugins.generated.props",
                        "ravia.plugins.generated.props is missing RaviaPluginsKnownTargets. Run 'ravia plugin restore'."));
                }
            }
            else
            {
                for (int i = 0; i < workspace.AllDeclaredTargets.Count; i++)
                {
                    RaviaPluginDeclaredTarget t = workspace.AllDeclaredTargets[i];
                    string token = $";{t.Os}/{t.Rid};";
                    if (!embeddedKnownTargets.Contains(token, StringComparison.Ordinal))
                    {
                        diagnostics.Add(new RaviaPluginDiagnostic(
                            RaviaPluginDiagnosticCode.StaleMapping,
                            "ravia.plugins.generated.props",
                            $"Declared workspace target '{t.Os}/{t.Rid}' is missing from ravia.plugins.generated.props. Run 'ravia plugin restore'."));
                    }
                }
            }

            // Verify full generated MSBuild body (package references, permissions, targets) against regenerated output.
            if (existingLock is not null && actualLockHash is not null &&
                (!workspace.IsCentralPackageManagement || actualVersionsHash is not null))
            {
                string expectedPropsXml = PluginPropsGenerator.GeneratePropsXml(
                    existingLock,
                    workspace,
                    actualCfgHash,
                    actualLockHash,
                    actualVersionsHash);
                string actualPropsHash = PluginPropsGenerator.ComputeNormalizedContentHash(actualPropsRaw);
                string expectedPropsHash = PluginPropsGenerator.ComputeNormalizedContentHash(expectedPropsXml);
                if (!string.Equals(actualPropsHash, expectedPropsHash, StringComparison.Ordinal))
                {
                    diagnostics.Add(new RaviaPluginDiagnostic(
                        RaviaPluginDiagnosticCode.StaleMapping,
                        "ravia.plugins.generated.props",
                        "ravia.plugins.generated.props content has drifted from expected generated MSBuild items/targets. Run 'ravia plugin restore'."));
                }
            }
        }
        catch (Exception ex) when (ex is XmlException or IOException)
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.StaleMapping,
                "ravia.plugins.generated.props",
                $"Failed to parse ravia.plugins.generated.props: {ex.Message}"));
        }
    }

    private static void CompareResolvedLockWithExisting(
        RaviaPluginWorkspace workspace,
        RaviaPluginsLockV1 existingLock,
        RaviaPluginsLockV1 resolvedLock,
        List<RaviaPluginDiagnostic> diagnostics)
    {
        if (existingLock.Plugins is null || resolvedLock.Plugins is null)
        {
            return;
        }

        var declaredTargetSet = new HashSet<(string Os, string Rid)>(
            workspace.AllDeclaredTargets.Select(static t => (t.Os, t.Rid)));

        var existingById = new Dictionary<string, RaviaPluginLockEntryV1>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < existingLock.Plugins.Count; i++)
        {
            RaviaPluginLockEntryV1? entry = existingLock.Plugins[i];
            if (entry is not null && !string.IsNullOrWhiteSpace(entry.Id))
            {
                existingById[entry.Id] = entry;
            }
        }

        var resolvedById = new Dictionary<string, RaviaPluginLockEntryV1>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < resolvedLock.Plugins.Count; i++)
        {
            RaviaPluginLockEntryV1 entry = resolvedLock.Plugins[i];
            resolvedById[entry.Id] = entry;

            if (!existingById.TryGetValue(entry.Id, out RaviaPluginLockEntryV1? locked))
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.StaleMapping,
                    $"plugins.{entry.Id}",
                    $"Plugin '{entry.Id}' is missing from ravia.plugins.lock.json. Run 'ravia plugin restore'."));
                continue;
            }

            string expectedDeps = entry.Dependencies is { Count: > 0 }
                ? string.Join(',', entry.Dependencies.OrderBy(static d => d, StringComparer.Ordinal))
                : string.Empty;
            string lockedDeps = locked.Dependencies is { Count: > 0 }
                ? string.Join(',', locked.Dependencies.OrderBy(static d => d, StringComparer.Ordinal))
                : string.Empty;

            bool versionDiff = !string.Equals(locked.Version, entry.Version, StringComparison.Ordinal);
            bool hashDiff = !string.Equals(locked.ContentHash, entry.ContentHash, StringComparison.Ordinal);
            bool manualDiff = locked.ManualRegistration != entry.ManualRegistration;
            bool depsDiff = !string.Equals(lockedDeps, expectedDeps, StringComparison.Ordinal);

            if (versionDiff || hashDiff || manualDiff || depsDiff)
            {
                var diffFields = new List<string>(4);
                if (versionDiff)
                {
                    diffFields.Add($"version (resolved={entry.Version}, locked={locked.Version})");
                }

                if (hashDiff)
                {
                    diffFields.Add($"contentHash (resolved={entry.ContentHash}, locked={locked.ContentHash})");
                }

                if (manualDiff)
                {
                    diffFields.Add($"manualRegistration (resolved={entry.ManualRegistration}, locked={locked.ManualRegistration})");
                }

                if (depsDiff)
                {
                    diffFields.Add($"dependencies (resolved=[{expectedDeps}], locked=[{lockedDeps}])");
                }

                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.StaleMapping,
                    $"plugins.{entry.Id}",
                    $"Resolved package '{entry.Id}@{entry.Version}' does not match ravia.plugins.lock.json: {string.Join("; ", diffFields)}. Run 'ravia plugin restore'."));
                continue;
            }

            Dictionary<(string Os, string Rid), (string Package, string Version, string EntryPoint, bool IsOverride, string Perms)> expectedMap =
                BuildDeclaredAdapterSignatureMap(entry.Adapters, declaredTargetSet);
            Dictionary<(string Os, string Rid), (string Package, string Version, string EntryPoint, bool IsOverride, string Perms)> lockedMap =
                BuildDeclaredAdapterSignatureMap(locked.Adapters, declaredTargetSet);

            if (expectedMap.Count != lockedMap.Count ||
                expectedMap.Any(kvp => !lockedMap.TryGetValue(kvp.Key, out var actual) || !actual.Equals(kvp.Value)))
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.StaleMapping,
                    $"plugins.{entry.Id}.adapters",
                    $"Resolved adapter metadata/permissions for '{entry.Id}' differ from ravia.plugins.lock.json. Run 'ravia plugin restore'."));
            }
        }

        foreach (string lockedId in existingById.Keys)
        {
            if (!resolvedById.ContainsKey(lockedId))
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.StaleMapping,
                    $"plugins.{lockedId}",
                    $"Stale plugin '{lockedId}' remains in ravia.plugins.lock.json. Run 'ravia plugin restore'."));
            }
        }
    }

    private static Dictionary<(string Os, string Rid), (string Package, string Version, string EntryPoint, bool IsOverride, string Perms)> BuildDeclaredAdapterSignatureMap(
        List<RaviaPluginLockAdapterV1>? adapters,
        HashSet<(string Os, string Rid)> declaredTargets)
    {
        var map = new Dictionary<(string Os, string Rid), (string Package, string Version, string EntryPoint, bool IsOverride, string Perms)>();
        if (adapters is null)
        {
            return map;
        }

        for (int a = 0; a < adapters.Count; a++)
        {
            RaviaPluginLockAdapterV1? ad = adapters[a];
            if (ad?.Rids is null)
            {
                continue;
            }

            string permsKey = ad.Permissions is null
                ? string.Empty
                : string.Join(';', ad.Permissions.OrderBy(static p => p, StringComparer.Ordinal));

            for (int r = 0; r < ad.Rids.Count; r++)
            {
                (string Os, string Rid) key = (ad.Os, ad.Rids[r]);
                if (declaredTargets.Contains(key))
                {
                    map[key] = (
                        ad.Package.ToLowerInvariant(),
                        ad.Version,
                        ad.EntryPoint,
                        ad.IsOverride,
                        permsKey);
                }
            }
        }

        return map;
    }

    private static RaviaPluginWorkspace AugmentWorkspaceForCheckProbe(
        RaviaPluginWorkspace workspace,
        string? platform,
        string? rid)
    {
        if (string.IsNullOrWhiteSpace(platform) && string.IsNullOrWhiteSpace(rid))
        {
            return workspace;
        }

        string? normOs = platform?.Trim().ToLowerInvariant();
        string? normRid = rid?.Trim().ToLowerInvariant();
        if (normOs is null && normRid is not null)
        {
            normOs = RaviaPluginWorkspaceDiscovery.MapRidToOs(normRid);
        }

        var probeTargets = new List<RaviaPluginDeclaredTarget>(workspace.AllDeclaredTargets);
        bool added = false;

        if (!string.IsNullOrEmpty(normOs) && !string.IsNullOrEmpty(normRid))
        {
            if (!probeTargets.Any(t => string.Equals(t.Os, normOs, StringComparison.Ordinal) &&
                                       string.Equals(t.Rid, normRid, StringComparison.Ordinal)))
            {
                probeTargets.Add(new RaviaPluginDeclaredTarget(normOs, normRid, workspace.WorkspaceRoot));
                added = true;
            }
        }
        else if (!string.IsNullOrEmpty(normOs) &&
                 !probeTargets.Any(t => string.Equals(t.Os, normOs, StringComparison.Ordinal)))
        {
            string[] defaultRids = normOs switch
            {
                "macos" => ["osx-arm64"],
                "windows" => ["win-arm64", "win-x64"],
                "linux" => ["linux-arm64", "linux-x64"],
                "ios" => ["ios-arm64"],
                "android" => ["android-arm64"],
                "web" => ["browser-wasm"],
                _ => Array.Empty<string>(),
            };
            for (int i = 0; i < defaultRids.Length; i++)
            {
                probeTargets.Add(new RaviaPluginDeclaredTarget(normOs, defaultRids[i], workspace.WorkspaceRoot));
                added = true;
            }
        }

        if (!added)
        {
            return workspace;
        }

        List<RaviaPluginDeclaredTarget> sorted = probeTargets
            .OrderBy(static t => t.Os, StringComparer.Ordinal)
            .ThenBy(static t => t.Rid, StringComparer.Ordinal)
            .ToList();
        return workspace with { AllDeclaredTargets = sorted };
    }

    private static bool TryLoadAppConfig(
        string workspaceRoot,
        out RaviaPluginsAppConfigV1 config,
        out IReadOnlyList<RaviaPluginDiagnostic> diagnostics,
        out string? error)
    {
        error = null;
        diagnostics = Array.Empty<RaviaPluginDiagnostic>();
        string path = Path.Combine(workspaceRoot, "ravia.plugins.json");
        if (!File.Exists(path))
        {
            config = new RaviaPluginsAppConfigV1();
            return true;
        }

        try
        {
            string raw = File.ReadAllText(path);
            RaviaPluginsAppConfigV1? parsed = JsonSerializer.Deserialize(
                raw,
                RaviaPluginSchemaJsonContext.Default.RaviaPluginsAppConfigV1);
            if (parsed is null)
            {
                config = new RaviaPluginsAppConfigV1();
                error = "ravia.plugins.json deserialized to null.";
                diagnostics =
                [
                    new RaviaPluginDiagnostic(
                        RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                        "ravia.plugins.json",
                        error),
                ];
                return false;
            }

            RaviaPluginValidationResult validation = RaviaPluginManifestValidator.ValidateAppConfig(parsed);
            if (!validation.IsValid)
            {
                config = new RaviaPluginsAppConfigV1();
                diagnostics = validation.Diagnostics;
                error = validation.Diagnostics[0].Message;
                return false;
            }

            config = parsed;
            return true;
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            config = new RaviaPluginsAppConfigV1();
            error = $"Failed to parse ravia.plugins.json: {PluginCredentialRedactor.RedactSecrets(ex.Message)}";
            diagnostics =
            [
                new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                    "ravia.plugins.json",
                    error),
            ];
            return false;
        }
    }

    private static IReadOnlyList<RaviaPluginDiagnostic> TryLoadLockFile(string workspaceRoot, out RaviaPluginsLockV1? lockFile)
    {
        lockFile = null;
        string path = Path.Combine(workspaceRoot, "ravia.plugins.lock.json");
        if (!File.Exists(path))
        {
            return Array.Empty<RaviaPluginDiagnostic>();
        }

        try
        {
            string raw = File.ReadAllText(path);
            RaviaPluginsLockV1? parsed = JsonSerializer.Deserialize(raw, RaviaPluginSchemaJsonContext.Default.RaviaPluginsLockV1);
            if (parsed is null)
            {
                return
                [
                    new RaviaPluginDiagnostic(
                        RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                        "ravia.plugins.lock.json",
                        "ravia.plugins.lock.json deserialized to null."),
                ];
            }

            RaviaPluginValidationResult validation = RaviaPluginManifestValidator.ValidateLock(parsed, expectedInputDigest: parsed.InputDigest);
            if (!validation.IsValid)
            {
                return validation.Diagnostics;
            }

            lockFile = parsed;
            return Array.Empty<RaviaPluginDiagnostic>();
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return
            [
                new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                    "ravia.plugins.lock.json",
                    $"Failed to parse ravia.plugins.lock.json: {PluginCredentialRedactor.RedactSecrets(ex.Message)}"),
            ];
        }
    }

    private static RaviaPluginsAppConfigV1 CloneAppConfig(RaviaPluginsAppConfigV1 source)
    {
        var copy = new RaviaPluginsAppConfigV1
        {
            Plugins = new Dictionary<string, RaviaPluginSelectionV1>(StringComparer.OrdinalIgnoreCase),
        };

        foreach (KeyValuePair<string, RaviaPluginSelectionV1> kvp in source.Plugins)
        {
            RaviaPluginSelectionV1 s = kvp.Value;
            Dictionary<string, RaviaPluginAdapterOverrideV1>? ovCopy = null;
            if (s.Adapters is not null)
            {
                ovCopy = new Dictionary<string, RaviaPluginAdapterOverrideV1>(StringComparer.OrdinalIgnoreCase);
                foreach (KeyValuePair<string, RaviaPluginAdapterOverrideV1> ovKvp in s.Adapters)
                {
                    ovCopy[ovKvp.Key] = new RaviaPluginAdapterOverrideV1
                    {
                        Package = ovKvp.Value.Package,
                        Version = ovKvp.Value.Version,
                        Rids = ovKvp.Value.Rids is null ? null : new List<string>(ovKvp.Value.Rids),
                        EntryPoint = ovKvp.Value.EntryPoint,
                    };
                }
            }

            copy.Plugins[kvp.Key] = new RaviaPluginSelectionV1
            {
                Version = s.Version,
                Optional = s.Optional,
                ManualRegistration = s.ManualRegistration,
                Platforms = s.Platforms is null ? null : new List<string>(s.Platforms),
                Adapters = ovCopy,
            };
        }

        return copy;
    }

    private static bool RemoveCaseInsensitiveKey(Dictionary<string, RaviaPluginSelectionV1> map, string key)
    {
        string? matchedKey = map.Keys.FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
        if (matchedKey is null)
        {
            return false;
        }

        return map.Remove(matchedKey);
    }

    private static string? GetProp(XDocument doc, string name) =>
        doc.Descendants().FirstOrDefault(e => string.Equals(e.Name.LocalName, name, StringComparison.OrdinalIgnoreCase))?.Value.Trim();

    private static List<string> BuildTargetNotes(IReadOnlyList<RaviaPluginTargetStatus> statuses)
    {
        var notes = new List<string>();
        for (int i = 0; i < statuses.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(statuses[i].Note))
            {
                notes.Add($"{statuses[i].PluginId} ({statuses[i].Os}/{statuses[i].Rid}): {statuses[i].Note}");
            }
        }

        return notes;
    }

    private static RaviaPluginVerifyReport BuildVerifyReport(
        string fullPath,
        string? id,
        string? version,
        string? kind,
        string? contentHash,
        List<RaviaPluginDiagnostic> diagnostics,
        List<string>? notes = null)
    {
        bool ok = diagnostics.Count == 0;
        List<RaviaPluginDiagnosticReport> diagReports = diagnostics
            .Select(static d => new RaviaPluginDiagnosticReport(d.Code, d.FieldPath, PluginCredentialRedactor.RedactSecrets(d.Message)))
            .ToList();
        return new RaviaPluginVerifyReport(
            "1.0",
            ok,
            ok ? 0 : 1,
            fullPath,
            id,
            version,
            kind,
            contentHash,
            diagReports,
            ok ? null : diagReports[0].Message,
            notes is { Count: > 0 } ? notes : null);
    }

    private static RaviaPluginCommandReport FailureReport(
        string command,
        int exitCode,
        bool dryRun,
        string? workspaceRoot,
        bool cpmEnabled,
        string? error,
        IReadOnlyList<RaviaPluginFeedSource>? sources = null,
        IReadOnlyList<RaviaPluginDiagnostic>? diagnostics = null) =>
        new(
            "1.0",
            command,
            false,
            exitCode,
            dryRun,
            false,
            workspaceRoot,
            null,
            cpmEnabled,
            (sources ?? Array.Empty<RaviaPluginFeedSource>())
                .Select(static s => new RaviaPluginSourceReport(s.Name, s.DisplayLocation, s.IsLocal))
                .ToList(),
            Array.Empty<RaviaPluginEditEntry>(),
            Array.Empty<RaviaPluginTargetReport>(),
            Array.Empty<string>(),
            Array.Empty<string>(),
            (diagnostics ?? Array.Empty<RaviaPluginDiagnostic>())
                .Select(static d => new RaviaPluginDiagnosticReport(d.Code, d.FieldPath, PluginCredentialRedactor.RedactSecrets(d.Message)))
                .ToList(),
            Array.Empty<RaviaPluginCandidateReport>(),
            Array.Empty<string>(),
            PluginCredentialRedactor.RedactSecrets(error));

    private sealed class OperationScopedFeedClient(IRaviaPluginFeedClient inner) : IRaviaPluginFeedClient
    {
        private readonly Dictionary<string, RaviaPluginResolvedPackage?> _packageCache = new(StringComparer.OrdinalIgnoreCase);

        public Task<IReadOnlyList<RaviaPluginFeedSource>> GetConfiguredSourcesAsync(
            string workspaceRoot,
            IReadOnlyList<string>? explicitSources,
            bool offline,
            CancellationToken ct = default) =>
            inner.GetConfiguredSourcesAsync(workspaceRoot, explicitSources, offline, ct);

        public IReadOnlyList<RaviaPluginFeedSource> FilterSourcesForPackage(
            string packageId,
            IReadOnlyList<RaviaPluginFeedSource> sources,
            out bool blockedBySourceMapping) =>
            inner.FilterSourcesForPackage(packageId, sources, out blockedBySourceMapping);

        public Task<IReadOnlyList<RaviaPluginPackageIdentity>> ListVersionsAsync(
            string packageId,
            IReadOnlyList<RaviaPluginFeedSource> sources,
            CancellationToken ct = default) =>
            inner.ListVersionsAsync(packageId, sources, ct);

        public Task<IReadOnlyList<RaviaPluginPackageIdentity>> FindCandidatesAsync(
            string queryOrAlias,
            IReadOnlyList<RaviaPluginFeedSource> sources,
            CancellationToken ct = default) =>
            inner.FindCandidatesAsync(queryOrAlias, sources, ct);

        public async Task<RaviaPluginResolvedPackage?> FetchPackageAsync(
            string packageId,
            string exactVersion,
            IReadOnlyList<RaviaPluginFeedSource> sources,
            CancellationToken ct = default)
        {
            string sourceKey = string.Join('|', sources.Select(static s => $"{s.Name}={s.Location}"));
            string cacheKey = $"{sourceKey}::{packageId}::{exactVersion}";
            if (_packageCache.TryGetValue(cacheKey, out RaviaPluginResolvedPackage? cached))
            {
                return cached;
            }

            RaviaPluginResolvedPackage? fetched = await inner.FetchPackageAsync(packageId, exactVersion, sources, ct).ConfigureAwait(false);
            _packageCache[cacheKey] = fetched;
            return fetched;
        }
    }

    private static RaviaPluginCommandReport BuildReport(
        string command,
        bool succeeded,
        int exitCode,
        bool dryRun,
        bool modified,
        RaviaPluginWorkspace workspace,
        string? inputDigest,
        IReadOnlyList<RaviaPluginFeedSource> sources,
        IReadOnlyList<RaviaPluginEditEntry> edits,
        IReadOnlyList<RaviaPluginTargetStatus> statuses,
        IReadOnlyList<RaviaPluginDiagnostic> diagnostics,
        IReadOnlyList<RaviaPluginPackageIdentity> candidates,
        IReadOnlyList<string> notes,
        string? error = null)
    {
        List<RaviaPluginSourceReport> srcReports = sources
            .Select(static s => new RaviaPluginSourceReport(s.Name, s.DisplayLocation, s.IsLocal))
            .ToList();

        List<RaviaPluginTargetReport> targetReports = statuses
            .Select(static t => new RaviaPluginTargetReport(
                t.PluginId,
                t.Os,
                t.Rid,
                t.Status,
                t.AdapterPackage,
                t.AdapterVersion,
                t.EntryPoint,
                t.IsOverride,
                t.Permissions,
                t.NativeAssetKinds,
                t.RequiredCapabilities,
                t.OptionalCapabilities,
                t.Note))
            .ToList();

        List<string> permissions = statuses
            .SelectMany(static t => t.Permissions)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static p => p, StringComparer.Ordinal)
            .ToList();

        List<string> nativeAssets = statuses
            .SelectMany(static t => t.NativeAssetKinds)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static a => a, StringComparer.Ordinal)
            .ToList();

        List<RaviaPluginDiagnosticReport> diagReports = diagnostics
            .Select(static d => new RaviaPluginDiagnosticReport(d.Code, d.FieldPath, PluginCredentialRedactor.RedactSecrets(d.Message)))
            .ToList();

        List<RaviaPluginCandidateReport> candReports = candidates
            .Select(static c => new RaviaPluginCandidateReport(
                c.Id,
                c.Version,
                c.Publishers,
                c.SourceName,
                c.SourceDisplayLocation))
            .ToList();

        return new RaviaPluginCommandReport(
            "1.0",
            command,
            succeeded,
            exitCode,
            dryRun,
            modified,
            workspace.WorkspaceRoot,
            inputDigest,
            workspace.IsCentralPackageManagement,
            srcReports,
            edits,
            targetReports,
            permissions,
            nativeAssets,
            diagReports,
            candReports,
            notes,
            string.IsNullOrWhiteSpace(error) ? null : PluginCredentialRedactor.RedactSecrets(error));
    }
}
