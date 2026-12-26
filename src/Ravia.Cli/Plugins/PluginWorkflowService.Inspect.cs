using System.IO.Compression;
using System.Text.Json;
using Ravia.Cli.Cng;

namespace Ravia.Cli.Plugins;

public sealed partial class PluginWorkflowService
{
    /// <summary>Read-only check verifying plugin config, lock, props drift, and target coverage without writing files.</summary>
    public async Task<RaviaPluginCommandReport> CheckAsync(RaviaPluginCheckRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!ValidateTargetSelectors(request.Platform, request.Rid, out string? selectorError))
        {
            return FailureReport("check", 2, dryRun: true, null, false, selectorError);
        }

        if (!RaviaPluginWorkspaceDiscovery.TryDiscover(request.ProjectArg, request.BaseDirectory, _env, out RaviaPluginWorkspace? workspace, out string? discoveryError) ||
            workspace is null)
        {
            return FailureReport("check", 2, dryRun: true, null, false, discoveryError);
        }

        string configPath = Path.Combine(workspace.WorkspaceRoot, "ravia.plugins.json");
        string lockPath = Path.Combine(workspace.WorkspaceRoot, "ravia.plugins.lock.json");
        string propsPath = Path.Combine(workspace.WorkspaceRoot, "ravia.plugins.generated.props");
        if (!File.Exists(configPath))
        {
            if (File.Exists(lockPath) || File.Exists(propsPath))
            {
                var missingDiag = new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.StaleMapping,
                    "ravia.plugins.json",
                    "Found ravia.plugins.lock.json or ravia.plugins.generated.props without ravia.plugins.json.");
                return BuildReport(
                    "check",
                    false,
                    1,
                    dryRun: true,
                    modified: false,
                    workspace,
                    null,
                    Array.Empty<RaviaPluginFeedSource>(),
                    Array.Empty<RaviaPluginEditEntry>(),
                    Array.Empty<RaviaPluginTargetStatus>(),
                    [missingDiag],
                    Array.Empty<RaviaPluginPackageIdentity>(),
                    Array.Empty<string>(),
                    missingDiag.Message);
            }

            return BuildReport(
                "check",
                true,
                0,
                dryRun: true,
                modified: false,
                workspace,
                null,
                Array.Empty<RaviaPluginFeedSource>(),
                Array.Empty<RaviaPluginEditEntry>(),
                Array.Empty<RaviaPluginTargetStatus>(),
                Array.Empty<RaviaPluginDiagnostic>(),
                Array.Empty<RaviaPluginPackageIdentity>(),
                ["No ravia.plugins.json found in workspace."]);
        }

        if (!TryLoadAppConfig(workspace.WorkspaceRoot, out RaviaPluginsAppConfigV1 config, out IReadOnlyList<RaviaPluginDiagnostic> configDiags, out string? configError))
        {
            return FailureReport("check", 1, dryRun: true, workspace.WorkspaceRoot, workspace.IsCentralPackageManagement, configError, diagnostics: configDiags);
        }

        var diagnostics = new List<RaviaPluginDiagnostic>();
        string expectedDigest = RaviaPluginResolver.ComputeInputDigest(
            config,
            workspace.AllDeclaredTargets,
            workspace.IsCentralPackageManagement,
            workspace.IsSplit);

        IReadOnlyList<RaviaPluginDiagnostic> lockLoadDiagnostics = TryLoadLockFile(workspace.WorkspaceRoot, out RaviaPluginsLockV1? existingLock);
        CheckSyncArtifactsDrift(workspace, existingLock, lockLoadDiagnostics, expectedDigest, diagnostics);

        // If user asked to check a specific platform/RID not currently in workspace.AllDeclaredTargets (e.g. iossimulator-arm64),
        // include it in the probe workspace so RAVPLG004 is evaluated cleanly without mutating anything.
        RaviaPluginWorkspace checkWorkspace = AugmentWorkspaceForCheckProbe(workspace, request.Platform, request.Rid);
        var resolveOptions = new RaviaPluginResolveOptions(
            request.Sources,
            request.Offline,
            request.Platform,
            request.Rid,
            BaselineInputDigest: expectedDigest);
        RaviaPluginResolutionResult resolution = await RaviaPluginResolver.ResolveAsync(
            checkWorkspace,
            config,
            existingLock,
            _feedClient,
            resolveOptions,
            ct).ConfigureAwait(false);

        diagnostics.AddRange(resolution.Diagnostics);

        if (existingLock is not null && resolution.LockFile is not null)
        {
            CompareResolvedLockWithExisting(workspace, existingLock, resolution.LockFile, diagnostics);
        }

        bool succeeded = string.IsNullOrEmpty(resolution.FeedError) && diagnostics.Count == 0;
        return BuildReport(
            "check",
            succeeded,
            succeeded ? 0 : 1,
            dryRun: true,
            modified: false,
            workspace,
            expectedDigest,
            resolution.Sources,
            Array.Empty<RaviaPluginEditEntry>(),
            resolution.TargetStatuses,
            diagnostics,
            resolution.Candidates,
            BuildTargetNotes(resolution.TargetStatuses),
            resolution.FeedError);
    }

    /// <summary>Lists all declared plugins and their locked target mappings.</summary>
    public Task<RaviaPluginListReport> ListAsync(string? projectArg, string baseDirectory, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (!RaviaPluginWorkspaceDiscovery.TryDiscover(projectArg, baseDirectory, _env, out RaviaPluginWorkspace? workspace, out string? discoveryError) ||
            workspace is null)
        {
            return Task.FromResult(new RaviaPluginListReport(
                "1.0",
                false,
                2,
                null,
                false,
                Array.Empty<RaviaPluginListItemReport>(),
                Array.Empty<RaviaPluginDiagnosticReport>(),
                discoveryError));
        }

        if (!TryLoadAppConfig(workspace.WorkspaceRoot, out RaviaPluginsAppConfigV1 config, out IReadOnlyList<RaviaPluginDiagnostic> configDiags, out string? configError))
        {
            return Task.FromResult(new RaviaPluginListReport(
                "1.0",
                false,
                1,
                workspace.WorkspaceRoot,
                workspace.IsCentralPackageManagement,
                Array.Empty<RaviaPluginListItemReport>(),
                configDiags.Select(static d => new RaviaPluginDiagnosticReport(d.Code, d.FieldPath, PluginCredentialRedactor.RedactSecrets(d.Message))).ToList(),
                configError));
        }

        _ = TryLoadLockFile(workspace.WorkspaceRoot, out RaviaPluginsLockV1? lockFile);
        var items = new List<RaviaPluginListItemReport>();
        foreach (KeyValuePair<string, RaviaPluginSelectionV1> kvp in config.Plugins.OrderBy(static p => p.Key, StringComparer.Ordinal))
        {
            RaviaPluginSelectionV1 sel = kvp.Value;
            RaviaPluginLockEntryV1? locked = lockFile?.Plugins?.FirstOrDefault(e =>
                string.Equals(e.Id, kvp.Key, StringComparison.OrdinalIgnoreCase));

            var targetReports = new List<RaviaPluginTargetReport>();
            if (locked?.Adapters is not null)
            {
                for (int a = 0; a < locked.Adapters.Count; a++)
                {
                    RaviaPluginLockAdapterV1 ad = locked.Adapters[a];
                    for (int r = 0; r < ad.Rids.Count; r++)
                    {
                        targetReports.Add(new RaviaPluginTargetReport(
                            kvp.Key,
                            ad.Os,
                            ad.Rids[r],
                            ad.IsOverride ? "locked-override" : "locked",
                            ad.Package,
                            ad.Version,
                            ad.EntryPoint,
                            ad.IsOverride,
                            ad.Permissions,
                            Array.Empty<string>(),
                            Array.Empty<string>(),
                            Array.Empty<string>()));
                    }
                }
            }

            items.Add(new RaviaPluginListItemReport(
                kvp.Key,
                sel.Version,
                sel.Optional,
                sel.ManualRegistration,
                sel.Platforms,
                targetReports));
        }

        return Task.FromResult(new RaviaPluginListReport(
            "1.0",
            true,
            0,
            workspace.WorkspaceRoot,
            workspace.IsCentralPackageManagement,
            items,
            Array.Empty<RaviaPluginDiagnosticReport>()));
    }

    /// <summary>Updates one or all declared plugins safely, aborting with zero file edits on any compatibility failure.</summary>
    public async Task<RaviaPluginCommandReport> UpdateAsync(RaviaPluginUpdateRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!RaviaPluginWorkspaceDiscovery.TryDiscover(request.ProjectArg, request.BaseDirectory, _env, out RaviaPluginWorkspace? workspace, out string? discoveryError) ||
            workspace is null)
        {
            return FailureReport("update", 2, request.DryRun, null, false, discoveryError);
        }

        Dictionary<string, string?> baseline = PluginWorkspaceTransaction.CaptureBaselineHashes(workspace);
        if (!TryLoadAppConfig(workspace.WorkspaceRoot, out RaviaPluginsAppConfigV1 config, out IReadOnlyList<RaviaPluginDiagnostic> configDiags, out string? configError))
        {
            return FailureReport("update", 1, request.DryRun, workspace.WorkspaceRoot, workspace.IsCentralPackageManagement, configError, diagnostics: configDiags);
        }

        if (config.Plugins.Count == 0)
        {
            return BuildReport(
                "update",
                true,
                0,
                request.DryRun,
                false,
                workspace,
                null,
                Array.Empty<RaviaPluginFeedSource>(),
                Array.Empty<RaviaPluginEditEntry>(),
                Array.Empty<RaviaPluginTargetStatus>(),
                Array.Empty<RaviaPluginDiagnostic>(),
                Array.Empty<RaviaPluginPackageIdentity>(),
                ["No plugins declared in ravia.plugins.json."]);
        }

        List<string> targetPluginIds;
        if (!string.IsNullOrWhiteSpace(request.PluginId))
        {
            string? existingKey = config.Plugins.Keys.FirstOrDefault(k =>
                string.Equals(k, request.PluginId, StringComparison.OrdinalIgnoreCase));
            if (existingKey is null)
            {
                var diag = new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.UnknownOrAmbiguousId,
                    $"plugins.{request.PluginId}",
                    $"Plugin '{request.PluginId}' is not declared in ravia.plugins.json.");
                return BuildReport(
                    "update",
                    false,
                    1,
                    request.DryRun,
                    false,
                    workspace,
                    null,
                    Array.Empty<RaviaPluginFeedSource>(),
                    Array.Empty<RaviaPluginEditEntry>(),
                    Array.Empty<RaviaPluginTargetStatus>(),
                    [diag],
                    Array.Empty<RaviaPluginPackageIdentity>(),
                    Array.Empty<string>(),
                    diag.Message);
            }

            targetPluginIds = [existingKey];
        }
        else
        {
            targetPluginIds = config.Plugins.Keys.OrderBy(static k => k, StringComparer.Ordinal).ToList();
        }

        var scopedFeedClient = new OperationScopedFeedClient(_feedClient);
        IReadOnlyList<RaviaPluginFeedSource> sources = await scopedFeedClient.GetConfiguredSourcesAsync(
            workspace.WorkspaceRoot,
            request.Sources,
            request.Offline,
            ct).ConfigureAwait(false);

        RaviaPluginsAppConfigV1 updatedConfig = CloneAppConfig(config);
        var updateNotes = new List<string>();
        bool anyVersionChanged = false;
        try
        {
            for (int i = 0; i < targetPluginIds.Count; i++)
            {
                string id = targetPluginIds[i];
                string? requestedVer = targetPluginIds.Count == 1 ? request.Version : null;
                (bool okVer, string? newVer, RaviaPluginDiagnostic? verDiag, IReadOnlyList<RaviaPluginPackageIdentity> cands) =
                    await SelectPluginVersionAsync(scopedFeedClient, id, requestedVer, workspace.RaviaFrameworkVersion, sources, ct).ConfigureAwait(false);

                if (!okVer || string.IsNullOrWhiteSpace(newVer))
                {
                    return BuildReport(
                        "update",
                        false,
                        1,
                        request.DryRun,
                        false,
                        workspace,
                        null,
                        sources,
                        Array.Empty<RaviaPluginEditEntry>(),
                        Array.Empty<RaviaPluginTargetStatus>(),
                        verDiag is not null ? [verDiag] : Array.Empty<RaviaPluginDiagnostic>(),
                        cands,
                        Array.Empty<string>(),
                        verDiag?.Message);
                }

                // Prevent implicit downgrades unless user explicitly passed --version.
                string currentVerStr = config.Plugins[id].Version;
                if (string.IsNullOrWhiteSpace(requestedVer) &&
                    RaviaSemVer.TryParse(currentVerStr, out RaviaSemVer currentSemVer) &&
                    RaviaSemVer.TryParse(newVer, out RaviaSemVer candidateSemVer) &&
                    candidateSemVer.CompareTo(currentSemVer) < 0)
                {
                    updateNotes.Add($"Kept '{id}' at {currentVerStr}; highest compatible version on configured feeds is {newVer} (pass --version {newVer} to downgrade explicitly).");
                    continue;
                }

                if (!string.Equals(currentVerStr, newVer, StringComparison.Ordinal))
                {
                    anyVersionChanged = true;
                }

                updatedConfig.Plugins[id].Version = newVer;
            }
        }
        catch (RaviaPluginFeedException ex)
        {
            return FailureReport("update", 1, request.DryRun, workspace.WorkspaceRoot, workspace.IsCentralPackageManagement, ex.Message, sources);
        }

        _ = TryLoadLockFile(workspace.WorkspaceRoot, out RaviaPluginsLockV1? existingLock);
        if (!anyVersionChanged && updateNotes.Count > 0 && existingLock is not null)
        {
            return BuildReport(
                "update",
                true,
                0,
                request.DryRun,
                false,
                workspace,
                existingLock.InputDigest,
                sources,
                Array.Empty<RaviaPluginEditEntry>(),
                Array.Empty<RaviaPluginTargetStatus>(),
                Array.Empty<RaviaPluginDiagnostic>(),
                Array.Empty<RaviaPluginPackageIdentity>(),
                updateNotes);
        }

        var resolveOptions = new RaviaPluginResolveOptions(request.Sources, request.Offline);
        RaviaPluginResolutionResult resolution = await RaviaPluginResolver.ResolveAsync(
            workspace,
            updatedConfig,
            existingLock,
            scopedFeedClient,
            resolveOptions,
            ct).ConfigureAwait(false);

        if (!resolution.Succeeded || resolution.LockFile is null)
        {
            // Failed update leaves existing working app files completely untouched.
            return BuildReport(
                "update",
                false,
                1,
                request.DryRun,
                false,
                workspace,
                resolution.InputDigest,
                resolution.Sources,
                Array.Empty<RaviaPluginEditEntry>(),
                resolution.TargetStatuses,
                resolution.Diagnostics,
                resolution.Candidates,
                Array.Empty<string>(),
                resolution.FeedError);
        }

        RaviaPluginCommitResult commit = await PluginWorkspaceTransaction.CommitWorkspaceAsync(
            workspace,
            updatedConfig,
            resolution.LockFile,
            baseline,
            request.DryRun,
            _beforeReplaceHook,
            ct).ConfigureAwait(false);

        var allNotes = new List<string>(updateNotes);
        allNotes.AddRange(BuildTargetNotes(resolution.TargetStatuses));

        return BuildReport(
            "update",
            commit.Succeeded,
            commit.Succeeded ? 0 : 1,
            request.DryRun,
            commit.Modified,
            workspace,
            resolution.LockFile.InputDigest,
            resolution.Sources,
            commit.Edits,
            resolution.TargetStatuses,
            Array.Empty<RaviaPluginDiagnostic>(),
            Array.Empty<RaviaPluginPackageIdentity>(),
            allNotes,
            commit.Error);
    }

    /// <summary>
    /// Verifies a <c>.nupkg</c> package archive or standalone <c>ravia.plugin.json</c> manifest file,
    /// optionally auditing compiled adapter <c>.dll</c> entry points across all <c>lib/</c> TFMs using
    /// <see cref="RaviaPluginMetadataIndex"/> (<c>RAVPLG006</c>).
    /// </summary>
    public static RaviaPluginVerifyReport VerifyPackageOrManifest(
        string targetPath,
        string baseDirectory,
        string? feedDirectory = null)
    {
        string fullPath = Path.IsPathRooted(targetPath)
            ? Path.GetFullPath(targetPath)
            : Path.GetFullPath(Path.Combine(baseDirectory, targetPath));

        string? resolvedFeedDir = null;
        if (!string.IsNullOrWhiteSpace(feedDirectory))
        {
            resolvedFeedDir = Path.IsPathRooted(feedDirectory)
                ? Path.GetFullPath(feedDirectory)
                : Path.GetFullPath(Path.Combine(baseDirectory, feedDirectory));
            if (!Directory.Exists(resolvedFeedDir))
            {
                return BuildVerifyReport(
                    fullPath,
                    null,
                    null,
                    null,
                    null,
                    [new RaviaPluginDiagnostic(RaviaPluginDiagnosticCode.InvalidMetadataOrSchema, "--feed", $"Feed directory '{resolvedFeedDir}' does not exist.")]);
            }
        }

        if (!File.Exists(fullPath))
        {
            return new RaviaPluginVerifyReport(
                "1.0",
                false,
                1,
                fullPath,
                null,
                null,
                null,
                null,
                [new RaviaPluginDiagnosticReport(RaviaPluginDiagnosticCode.InvalidMetadataOrSchema, "$", $"Target file '{fullPath}' does not exist.")],
                $"Target file '{fullPath}' does not exist.");
        }

        var diagnostics = new List<RaviaPluginDiagnostic>();
        if (fullPath.EndsWith(".nupkg", StringComparison.OrdinalIgnoreCase))
        {
            RaviaPluginResolvedPackage pkg;
            try
            {
                pkg = LocalAndHttpPluginFeedClient.InspectNupkgFile(fullPath, "local-file", fullPath);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                    "$",
                    $"Failed to read .nupkg archive: {ex.Message}"));
                return BuildVerifyReport(fullPath, null, null, null, null, diagnostics);
            }

            if (!string.IsNullOrEmpty(pkg.ManifestParseError))
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                    "ravia/ravia.plugin.json",
                    pkg.ManifestParseError));
                return BuildVerifyReport(fullPath, pkg.Id, pkg.Version, null, pkg.ContentHash, diagnostics);
            }

            if (pkg.Manifest is null)
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                    "ravia/ravia.plugin.json",
                    "Package archive is missing 'ravia/ravia.plugin.json'."));
                return BuildVerifyReport(fullPath, pkg.Id, pkg.Version, null, pkg.ContentHash, diagnostics);
            }

            diagnostics.AddRange(RaviaPluginManifestValidator.ValidateManifest(pkg.Manifest).Diagnostics);

            if (!string.Equals(pkg.Id, pkg.Manifest.Id, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(pkg.Version, pkg.Manifest.Version, StringComparison.Ordinal))
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                    "id",
                    $"Package .nuspec identity ({pkg.Id} {pkg.Version}) does not match ravia/ravia.plugin.json ({pkg.Manifest.Id} {pkg.Manifest.Version})."));
            }

            if (pkg.Manifest.Platforms is not null && pkg.NuspecDependencyIds.Count > 0)
            {
                var deps = new HashSet<string>(pkg.NuspecDependencyIds, StringComparer.OrdinalIgnoreCase);
                foreach (KeyValuePair<string, RaviaPluginPlatformSpecV1> kvp in pkg.Manifest.Platforms)
                {
                    if (kvp.Value is not null && !string.IsNullOrWhiteSpace(kvp.Value.Package) && deps.Contains(kvp.Value.Package))
                    {
                        diagnostics.Add(new RaviaPluginDiagnostic(
                            RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                            $"platforms.{kvp.Key}",
                            $"Dependency cycle: package '{pkg.Id}' declares a .nuspec dependency on its own '{kvp.Key}' adapter '{kvp.Value.Package}'."));
                    }
                }
            }

            var notes = new List<string>();
            if (diagnostics.Count == 0 && pkg.Manifest.Platforms is { Count: > 0 })
            {
                VerifyCompiledEntryPointsInPackages(fullPath, pkg.Id, pkg.Version, pkg.Manifest, resolvedFeedDir, diagnostics, notes);
            }

            return BuildVerifyReport(fullPath, pkg.Manifest.Id, pkg.Manifest.Version, pkg.Manifest.Kind, pkg.ContentHash, diagnostics, notes);
        }

        // Standalone manifest JSON file.
        var fileInfo = new FileInfo(fullPath);
        if (fileInfo.Length > LocalAndHttpPluginFeedClient.MaxZipEntryBytes)
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                "$",
                $"Manifest file size ({fileInfo.Length} bytes) exceeds the 1 MB ({LocalAndHttpPluginFeedClient.MaxZipEntryBytes} bytes) safety cap."));
            return BuildVerifyReport(fullPath, null, null, null, null, diagnostics);
        }

        try
        {
            string json = File.ReadAllText(fullPath);
            RaviaPluginManifestV1? manifest = JsonSerializer.Deserialize(
                json,
                RaviaPluginSchemaJsonContext.Default.RaviaPluginManifestV1);
            if (manifest is null)
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                    "$",
                    "Manifest JSON deserialized to null."));
                return BuildVerifyReport(fullPath, null, null, null, null, diagnostics);
            }

            diagnostics.AddRange(RaviaPluginManifestValidator.ValidateManifest(manifest).Diagnostics);
            var standaloneNotes = new List<string>();
            if (diagnostics.Count == 0 && manifest.Platforms is { Count: > 0 } && resolvedFeedDir is not null)
            {
                VerifyCompiledEntryPointsInPackages(
                    primaryNupkgPath: null,
                    primaryPackageId: manifest.Id,
                    primaryPackageVersion: manifest.Version,
                    manifest: manifest,
                    feedDirectory: resolvedFeedDir,
                    diagnostics: diagnostics,
                    notes: standaloneNotes);
            }

            return BuildVerifyReport(fullPath, manifest.Id, manifest.Version, manifest.Kind, null, diagnostics, standaloneNotes);
        }
        catch (JsonException ex)
        {
            diagnostics.Add(new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                "$",
                $"Invalid JSON in manifest: {PluginCredentialRedactor.RedactSecrets(ex.Message)}"));
            return BuildVerifyReport(fullPath, null, null, null, null, diagnostics);
        }
    }

    private static void VerifyCompiledEntryPointsInPackages(
        string? primaryNupkgPath,
        string? primaryPackageId,
        string? primaryPackageVersion,
        RaviaPluginManifestV1 manifest,
        string? feedDirectory,
        List<RaviaPluginDiagnostic> diagnostics,
        List<string> notes)
    {
        if (manifest.Platforms is null || manifest.Platforms.Count == 0)
        {
            return;
        }

        // Collect auxiliary dependency .nupkg DLLs tagged by package ID + path so each adapter TFM
        // audit can resolve cross-assembly base IRaviaPlugin classes WITHOUT allowing another TFM or
        // another version of the adapter package itself to mask a missing entry point.
        var auxiliaryPackages = new List<(string PackageId, string FullPath, List<(string Label, byte[] Bytes)> Dlls)>();
        string? normalizedPrimaryPath = primaryNupkgPath is not null ? Path.GetFullPath(primaryNupkgPath) : null;
        if (primaryNupkgPath is not null && !string.IsNullOrWhiteSpace(primaryPackageId))
        {
            var primaryDlls = new List<(string Label, byte[] Bytes)>();
            try
            {
                CollectNupkgLibDlls(primaryNupkgPath, primaryDlls);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                    "$",
                    $"Failed to read .nupkg archive: {ex.Message}"));
                return;
            }

            auxiliaryPackages.Add((primaryPackageId, normalizedPrimaryPath!, primaryDlls));
        }

        var feedNupkgsByKey = new Dictionary<(string Id, string Version), string>(new PackageVersionKeyComparer());
        if (feedDirectory is not null)
        {
            foreach (string candidatePath in Directory.EnumerateFiles(feedDirectory, "*.nupkg", SearchOption.AllDirectories))
            {
                try
                {
                    RaviaPluginResolvedPackage inspected = LocalAndHttpPluginFeedClient.InspectNupkgFile(candidatePath, "feed", candidatePath);
                    if (string.IsNullOrWhiteSpace(inspected.Id))
                    {
                        string reason = string.IsNullOrWhiteSpace(inspected.ManifestParseError)
                            ? "missing or invalid .nuspec metadata"
                            : inspected.ManifestParseError;
                        notes.Add($"Skipped unreadable package '{Path.GetFileName(candidatePath)}' in --feed: {reason}");
                        continue;
                    }

                    string normalizedCandidate = Path.GetFullPath(candidatePath);
                    var candidateDlls = new List<(string Label, byte[] Bytes)>();
                    CollectNupkgLibDlls(candidatePath, candidateDlls);

                    feedNupkgsByKey[(inspected.Id, inspected.Version)] = candidatePath;
                    if (normalizedPrimaryPath is null ||
                        !string.Equals(normalizedCandidate, normalizedPrimaryPath, StringComparison.OrdinalIgnoreCase))
                    {
                        auxiliaryPackages.Add((inspected.Id, normalizedCandidate, candidateDlls));
                    }
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or FormatException or InvalidOperationException)
                {
                    notes.Add($"Skipped unreadable package '{Path.GetFileName(candidatePath)}' in --feed: {ex.Message}");
                }
            }
        }

        foreach (KeyValuePair<string, RaviaPluginPlatformSpecV1> plat in manifest.Platforms.OrderBy(static k => k.Key, StringComparer.Ordinal))
        {
            RaviaPluginPlatformSpecV1? spec = plat.Value;
            if (spec is null || string.IsNullOrWhiteSpace(spec.EntryPoint))
            {
                continue;
            }

            string? adapterNupkgPath = null;
            if (primaryNupkgPath is not null &&
                string.Equals(spec.Package, primaryPackageId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(spec.Version, primaryPackageVersion, StringComparison.Ordinal))
            {
                adapterNupkgPath = primaryNupkgPath;
            }
            else if (feedDirectory is not null &&
                     feedNupkgsByKey.TryGetValue((spec.Package, spec.Version), out string? foundAdapter))
            {
                adapterNupkgPath = foundAdapter;
            }
            else if (feedDirectory is null)
            {
                notes.Add($"Skipped binary entryPoint check for platforms.{plat.Key} ('{spec.Package}@{spec.Version}'): pass --feed <dir> containing adapter .nupkg files to verify '{spec.EntryPoint}'.");
                continue;
            }
            else
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.InvalidProvider,
                    $"platforms.{plat.Key}.package",
                    $"Adapter package '{spec.Package}@{spec.Version}' was not found in --feed directory '{feedDirectory}' while verifying entryPoint '{spec.EntryPoint}'."));
                continue;
            }

            Dictionary<string, List<(string Label, byte[] Bytes)>> byTfm;
            try
            {
                byTfm = ExtractNupkgDllsByTfm(adapterNupkgPath);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.InvalidMetadataOrSchema,
                    $"platforms.{plat.Key}.package",
                    $"Failed to read .nupkg archive '{Path.GetFileName(adapterNupkgPath)}': {ex.Message}"));
                continue;
            }
            if (byTfm.Count == 0)
            {
                diagnostics.Add(new RaviaPluginDiagnostic(
                    RaviaPluginDiagnosticCode.InvalidProvider,
                    $"platforms.{plat.Key}.entryPoint",
                    $"Adapter package '{spec.Package}@{spec.Version}' contains no compiled assemblies under lib/ to satisfy entryPoint '{spec.EntryPoint}'."));
                continue;
            }

            string normalizedAdapterPath = Path.GetFullPath(adapterNupkgPath);
            foreach (KeyValuePair<string, List<(string Label, byte[] Bytes)>> tfmGroup in byTfm.OrderBy(static k => k.Key, StringComparer.OrdinalIgnoreCase))
            {
                using var index = new RaviaPluginMetadataIndex();
                for (int i = 0; i < tfmGroup.Value.Count; i++)
                {
                    index.TryAddAssemblyBytes(tfmGroup.Value[i].Bytes, tfmGroup.Value[i].Label, isAuxiliary: false);
                }

                for (int p = 0; p < auxiliaryPackages.Count; p++)
                {
                    (string auxPkgId, string auxPath, List<(string Label, byte[] Bytes)> auxDlls) = auxiliaryPackages[p];
                    // Exclude the adapter package itself (all TFMs) and any other version of the same adapter package ID.
                    if (string.Equals(auxPath, normalizedAdapterPath, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(auxPkgId, spec.Package, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    for (int i = 0; i < auxDlls.Count; i++)
                    {
                        index.TryAddAssemblyBytes(auxDlls[i].Bytes, auxDlls[i].Label, isAuxiliary: true);
                    }
                }

                RaviaPluginMetadataCheckResult check = index.VerifyEntryPoint(spec.Package, spec.EntryPoint, requireInPrimary: true);
                if (!check.IsValid)
                {
                    if (!string.IsNullOrWhiteSpace(check.UnresolvedDependencyAssembly))
                    {
                        notes.Add($"[{tfmGroup.Key}] {check.ErrorMessage}");
                    }
                    else
                    {
                        diagnostics.Add(new RaviaPluginDiagnostic(
                            RaviaPluginDiagnosticCode.InvalidProvider,
                            $"platforms.{plat.Key}.entryPoint",
                            $"[{tfmGroup.Key}] {check.ErrorMessage}"));
                    }
                }
            }
        }
    }

    private static void CollectNupkgLibDlls(string nupkgPath, List<(string Label, byte[] Bytes)> target)
    {
        Dictionary<string, List<(string Label, byte[] Bytes)>> byTfm = ExtractNupkgDllsByTfm(nupkgPath);
        foreach (List<(string Label, byte[] Bytes)> list in byTfm.Values)
        {
            target.AddRange(list);
        }
    }

    private static Dictionary<string, List<(string Label, byte[] Bytes)>> ExtractNupkgDllsByTfm(string nupkgPath)
    {
        var result = new Dictionary<string, List<(string Label, byte[] Bytes)>>(StringComparer.OrdinalIgnoreCase);
        using FileStream fs = File.OpenRead(nupkgPath);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: false);
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            string normalized = entry.FullName.Replace('\\', '/');
            if (!normalized.StartsWith("lib/", StringComparison.OrdinalIgnoreCase) ||
                !normalized.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string[] segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
            string tfm = segments.Length >= 3 ? segments[1] : "lib";
            using Stream s = entry.Open();
            using var ms = new MemoryStream((int)Math.Min(entry.Length, 4 * 1024 * 1024));
            s.CopyTo(ms);
            if (!result.TryGetValue(tfm, out List<(string Label, byte[] Bytes)>? list))
            {
                list = new List<(string Label, byte[] Bytes)>();
                result[tfm] = list;
            }

            list.Add(($"{Path.GetFileName(nupkgPath)}!{normalized}", ms.ToArray()));
        }

        return result;
    }

    private sealed class PackageVersionKeyComparer : IEqualityComparer<(string Id, string Version)>
    {
        public bool Equals((string Id, string Version) x, (string Id, string Version) y) =>
            string.Equals(x.Id, y.Id, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(x.Version, y.Version, StringComparison.Ordinal);

        public int GetHashCode((string Id, string Version) obj) =>
            HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Id),
                StringComparer.Ordinal.GetHashCode(obj.Version));
    }

    internal static bool ValidateTargetSelectors(string? platform, string? rid, out string? error)
    {
        error = null;
        string? normOs = null;
        if (!string.IsNullOrWhiteSpace(platform))
        {
            normOs = platform.Trim().ToLowerInvariant();
            if (normOs is not ("windows" or "linux" or "macos" or "ios" or "android" or "web"))
            {
                error = $"Unknown platform '{platform.Trim()}'. Expected one of: windows, linux, macos, ios, android, web.";
                return false;
            }
        }

        if (!string.IsNullOrWhiteSpace(rid))
        {
            string normRid = rid.Trim().ToLowerInvariant();
            string? mappedOs = RaviaPluginManifestValidator.IsValidExactRid(normRid)
                ? RaviaPluginWorkspaceDiscovery.MapRidToOs(normRid)
                : null;
            if (mappedOs is null)
            {
                error = $"Unsupported runtime identifier '{rid.Trim()}'. Expected an exact Ravia target RID (e.g., osx-arm64, win-x64, linux-arm64, ios-arm64, iossimulator-arm64, android-arm64, browser-wasm).";
                return false;
            }

            if (normOs is not null && !string.Equals(normOs, mappedOs, StringComparison.Ordinal))
            {
                error = $"Platform '{normOs}' does not match runtime identifier '{normRid}' (expected platform '{mappedOs}').";
                return false;
            }
        }

        return true;
    }
}
