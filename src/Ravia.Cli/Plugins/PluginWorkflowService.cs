using Ravia.Cli.Commands;

namespace Ravia.Cli.Plugins;

/// <summary>Parameters for <see cref="PluginWorkflowService.AddAsync"/>.</summary>
public sealed record RaviaPluginAddRequest(
    string PluginId,
    string? ProjectArg,
    string BaseDirectory,
    string? Version = null,
    bool Optional = false,
    bool ManualRegistration = false,
    IReadOnlyList<string>? Platforms = null,
    IReadOnlyDictionary<string, RaviaPluginAdapterOverrideV1>? AdapterOverrides = null,
    IReadOnlyList<string>? Sources = null,
    bool Offline = false,
    bool DryRun = false);

/// <summary>Parameters for <see cref="PluginWorkflowService.RestoreAsync"/>.</summary>
public sealed record RaviaPluginRestoreRequest(
    string? ProjectArg,
    string BaseDirectory,
    string? Platform = null,
    string? Rid = null,
    IReadOnlyList<string>? Sources = null,
    bool Offline = false,
    bool DryRun = false);

/// <summary>Parameters for <see cref="PluginWorkflowService.CheckAsync"/>.</summary>
public sealed record RaviaPluginCheckRequest(
    string? ProjectArg,
    string BaseDirectory,
    string? Platform = null,
    string? Rid = null,
    IReadOnlyList<string>? Sources = null,
    bool Offline = false);

/// <summary>Parameters for <see cref="PluginWorkflowService.UpdateAsync"/>.</summary>
public sealed record RaviaPluginUpdateRequest(
    string? PluginId,
    string? ProjectArg,
    string BaseDirectory,
    string? Version = null,
    IReadOnlyList<string>? Sources = null,
    bool Offline = false,
    bool DryRun = false);

/// <summary>Parameters for <see cref="PluginWorkflowService.RemoveAsync"/>.</summary>
public sealed record RaviaPluginRemoveRequest(
    string PluginId,
    string? ProjectArg,
    string BaseDirectory,
    IReadOnlyList<string>? Sources = null,
    bool Offline = false,
    bool DryRun = false);

/// <summary>
/// Orchestrates end-to-end plugin CLI workflows (<c>add</c>, <c>restore</c>, <c>check</c>, <c>list</c>,
/// <c>update</c>, <c>remove</c>, and <c>verify</c>) over <see cref="IRaviaPluginFeedClient"/>,
/// <see cref="RaviaPluginResolver"/>, and <see cref="PluginWorkspaceTransaction"/>.
/// </summary>
public sealed partial class PluginWorkflowService
{
    private readonly IRaviaPluginFeedClient _feedClient;
    private readonly IDoctorEnvironment _env;
    private readonly Func<string, int, Task>? _beforeReplaceHook;

    /// <summary>Initializes a new <see cref="PluginWorkflowService"/>.</summary>
    internal PluginWorkflowService(
        IRaviaPluginFeedClient? feedClient = null,
        IDoctorEnvironment? environment = null,
        Func<string, int, Task>? beforeReplaceHook = null)
    {
        _env = environment ?? SystemDoctorEnvironment.Instance;
        _feedClient = feedClient ?? new LocalAndHttpPluginFeedClient(httpMessageHandler: null, environment: _env);
        _beforeReplaceHook = beforeReplaceHook;
    }

    /// <summary>Creates a default <see cref="PluginWorkflowService"/> backed by <see cref="LocalAndHttpPluginFeedClient"/>.</summary>
    public static PluginWorkflowService CreateDefault(IRaviaPluginFeedClient? feedClient = null) =>
        new(feedClient, SystemDoctorEnvironment.Instance);

    /// <summary>Installs or updates a plugin declaration and atomically writes manifest, lock, and props.</summary>
    public async Task<RaviaPluginCommandReport> AddAsync(RaviaPluginAddRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!RaviaPluginWorkspaceDiscovery.TryDiscover(request.ProjectArg, request.BaseDirectory, _env, out RaviaPluginWorkspace? workspace, out string? discoveryError) ||
            workspace is null)
        {
            return FailureReport("add", 2, request.DryRun, null, false, discoveryError);
        }

        Dictionary<string, string?> baseline = PluginWorkspaceTransaction.CaptureBaselineHashes(workspace);
        if (!TryLoadAppConfig(workspace.WorkspaceRoot, out RaviaPluginsAppConfigV1 config, out IReadOnlyList<RaviaPluginDiagnostic> configDiags, out string? configError))
        {
            return FailureReport("add", 1, request.DryRun, workspace.WorkspaceRoot, workspace.IsCentralPackageManagement, configError, diagnostics: configDiags);
        }

        _ = TryLoadLockFile(workspace.WorkspaceRoot, out RaviaPluginsLockV1? existingLock);
        var scopedFeedClient = new OperationScopedFeedClient(_feedClient);

        IReadOnlyList<RaviaPluginFeedSource> sources = await scopedFeedClient.GetConfiguredSourcesAsync(
            workspace.WorkspaceRoot,
            request.Sources,
            request.Offline,
            ct).ConfigureAwait(false);

        string resolvedVersion;
        try
        {
            (bool okVer, string? selectedVer, RaviaPluginDiagnostic? verDiag, IReadOnlyList<RaviaPluginPackageIdentity> cands) =
                await SelectPluginVersionAsync(scopedFeedClient, request.PluginId, request.Version, workspace.RaviaFrameworkVersion, sources, ct).ConfigureAwait(false);
            if (!okVer || string.IsNullOrWhiteSpace(selectedVer))
            {
                return BuildReport(
                    "add",
                    succeeded: false,
                    exitCode: 1,
                    request.DryRun,
                    modified: false,
                    workspace,
                    inputDigest: null,
                    sources,
                    Array.Empty<RaviaPluginEditEntry>(),
                    Array.Empty<RaviaPluginTargetStatus>(),
                    verDiag is not null ? [verDiag] : Array.Empty<RaviaPluginDiagnostic>(),
                    cands,
                    Array.Empty<string>(),
                    error: verDiag?.Message ?? $"Could not resolve version for '{request.PluginId}'.");
            }

            resolvedVersion = selectedVer;
        }
        catch (RaviaPluginFeedException ex)
        {
            return FailureReport("add", 1, request.DryRun, workspace.WorkspaceRoot, workspace.IsCentralPackageManagement, ex.Message, sources);
        }

        RaviaPluginsAppConfigV1 updatedConfig = CloneAppConfig(config);
        RemoveCaseInsensitiveKey(updatedConfig.Plugins, request.PluginId);

        Dictionary<string, RaviaPluginAdapterOverrideV1>? overrides = null;
        if (request.AdapterOverrides is { Count: > 0 })
        {
            overrides = new Dictionary<string, RaviaPluginAdapterOverrideV1>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, RaviaPluginAdapterOverrideV1> kvp in request.AdapterOverrides)
            {
                overrides[kvp.Key.Trim().ToLowerInvariant()] = new RaviaPluginAdapterOverrideV1
                {
                    Package = kvp.Value.Package,
                    Version = kvp.Value.Version,
                    Rids = kvp.Value.Rids is null ? null : new List<string>(kvp.Value.Rids),
                    EntryPoint = kvp.Value.EntryPoint,
                };
            }
        }

        updatedConfig.Plugins[request.PluginId] = new RaviaPluginSelectionV1
        {
            Version = resolvedVersion,
            Optional = request.Optional,
            ManualRegistration = request.ManualRegistration,
            Platforms = request.Platforms is null ? null : request.Platforms.Select(static p => p.Trim().ToLowerInvariant()).ToList(),
            Adapters = overrides,
        };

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
            return BuildReport(
                "add",
                succeeded: false,
                exitCode: 1,
                request.DryRun,
                modified: false,
                workspace,
                resolution.InputDigest,
                resolution.Sources,
                Array.Empty<RaviaPluginEditEntry>(),
                resolution.TargetStatuses,
                resolution.Diagnostics,
                resolution.Candidates,
                Array.Empty<string>(),
                error: resolution.FeedError);
        }

        // Enrich override declarations in ravia.plugins.json with verified rids & entryPoint from the resolved lock.
        RaviaPluginsLockV1 finalLock = EnrichOverridesAndRecomputeDigest(workspace, updatedConfig, resolution.LockFile);

        RaviaPluginCommitResult commit = await PluginWorkspaceTransaction.CommitWorkspaceAsync(
            workspace,
            updatedConfig,
            finalLock,
            baseline,
            request.DryRun,
            _beforeReplaceHook,
            ct).ConfigureAwait(false);

        return BuildReport(
            "add",
            commit.Succeeded,
            commit.Succeeded ? 0 : 1,
            request.DryRun,
            commit.Modified,
            workspace,
            finalLock.InputDigest,
            resolution.Sources,
            commit.Edits,
            resolution.TargetStatuses,
            Array.Empty<RaviaPluginDiagnostic>(),
            Array.Empty<RaviaPluginPackageIdentity>(),
            BuildTargetNotes(resolution.TargetStatuses),
            error: commit.Error);
    }

    /// <summary>Restores lock and generated pre-restore props from <c>ravia.plugins.json</c>.</summary>
    public async Task<RaviaPluginCommandReport> RestoreAsync(RaviaPluginRestoreRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!ValidateTargetSelectors(request.Platform, request.Rid, out string? selectorError))
        {
            return FailureReport("restore", 2, request.DryRun, null, false, selectorError);
        }

        if (!RaviaPluginWorkspaceDiscovery.TryDiscover(request.ProjectArg, request.BaseDirectory, _env, out RaviaPluginWorkspace? workspace, out string? discoveryError) ||
            workspace is null)
        {
            return FailureReport("restore", 2, request.DryRun, null, false, discoveryError);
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
                    "restore",
                    false,
                    1,
                    request.DryRun,
                    false,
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
                "restore",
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
                ["No ravia.plugins.json found in workspace; nothing to restore."]);
        }

        Dictionary<string, string?> baseline = PluginWorkspaceTransaction.CaptureBaselineHashes(workspace);
        if (!TryLoadAppConfig(workspace.WorkspaceRoot, out RaviaPluginsAppConfigV1 config, out IReadOnlyList<RaviaPluginDiagnostic> configDiags, out string? configError))
        {
            return FailureReport("restore", 1, request.DryRun, workspace.WorkspaceRoot, workspace.IsCentralPackageManagement, configError, diagnostics: configDiags);
        }

        _ = TryLoadLockFile(workspace.WorkspaceRoot, out RaviaPluginsLockV1? existingLock);

        var resolveOptions = new RaviaPluginResolveOptions(
            request.Sources,
            request.Offline,
            request.Platform,
            request.Rid);

        RaviaPluginResolutionResult resolution = await RaviaPluginResolver.ResolveAsync(
            workspace,
            config,
            existingLock,
            _feedClient,
            resolveOptions,
            ct).ConfigureAwait(false);

        if (!resolution.Succeeded || resolution.LockFile is null)
        {
            return BuildReport(
                "restore",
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
            config,
            resolution.LockFile,
            baseline,
            request.DryRun,
            _beforeReplaceHook,
            ct).ConfigureAwait(false);

        return BuildReport(
            "restore",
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
            BuildTargetNotes(resolution.TargetStatuses),
            commit.Error);
    }

    /// <summary>Removes a plugin cleanly, leaving valid empty manifest/lock/props/CPM files when the last plugin is removed.</summary>
    public async Task<RaviaPluginCommandReport> RemoveAsync(RaviaPluginRemoveRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!RaviaPluginWorkspaceDiscovery.TryDiscover(request.ProjectArg, request.BaseDirectory, _env, out RaviaPluginWorkspace? workspace, out string? discoveryError) ||
            workspace is null)
        {
            return FailureReport("remove", 2, request.DryRun, null, false, discoveryError);
        }

        Dictionary<string, string?> baseline = PluginWorkspaceTransaction.CaptureBaselineHashes(workspace);
        if (!TryLoadAppConfig(workspace.WorkspaceRoot, out RaviaPluginsAppConfigV1 config, out IReadOnlyList<RaviaPluginDiagnostic> configDiags, out string? configError))
        {
            return FailureReport("remove", 1, request.DryRun, workspace.WorkspaceRoot, workspace.IsCentralPackageManagement, configError, diagnostics: configDiags);
        }

        RaviaPluginsAppConfigV1 updatedConfig = CloneAppConfig(config);
        if (!RemoveCaseInsensitiveKey(updatedConfig.Plugins, request.PluginId))
        {
            var diag = new RaviaPluginDiagnostic(
                RaviaPluginDiagnosticCode.UnknownOrAmbiguousId,
                $"plugins.{request.PluginId}",
                $"Plugin '{request.PluginId}' is not declared in ravia.plugins.json.");
            return BuildReport(
                "remove",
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

        RaviaPluginsLockV1 newLock;
        IReadOnlyList<RaviaPluginFeedSource> sources = Array.Empty<RaviaPluginFeedSource>();
        IReadOnlyList<RaviaPluginTargetStatus> statuses = Array.Empty<RaviaPluginTargetStatus>();

        if (updatedConfig.Plugins.Count == 0)
        {
            string emptyDigest = RaviaPluginResolver.ComputeInputDigest(
                updatedConfig,
                workspace.AllDeclaredTargets,
                workspace.IsCentralPackageManagement,
                workspace.IsSplit);
            newLock = new RaviaPluginsLockV1
            {
                SchemaVersion = RaviaPluginManifestV1.SupportedSchemaVersion,
                ResolverVersion = RaviaPluginResolver.ResolverVersion,
                InputDigest = emptyDigest,
                Plugins = new List<RaviaPluginLockEntryV1>(),
            };
        }
        else
        {
            _ = TryLoadLockFile(workspace.WorkspaceRoot, out RaviaPluginsLockV1? existingLock);
            var resolveOptions = new RaviaPluginResolveOptions(request.Sources, request.Offline);
            RaviaPluginResolutionResult resolution = await RaviaPluginResolver.ResolveAsync(
                workspace,
                updatedConfig,
                existingLock,
                _feedClient,
                resolveOptions,
                ct).ConfigureAwait(false);

            if (!resolution.Succeeded || resolution.LockFile is null)
            {
                return BuildReport(
                    "remove",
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

            newLock = resolution.LockFile;
            sources = resolution.Sources;
            statuses = resolution.TargetStatuses;
        }

        RaviaPluginCommitResult commit = await PluginWorkspaceTransaction.CommitWorkspaceAsync(
            workspace,
            updatedConfig,
            newLock,
            baseline,
            request.DryRun,
            _beforeReplaceHook,
            ct).ConfigureAwait(false);

        return BuildReport(
            "remove",
            commit.Succeeded,
            commit.Succeeded ? 0 : 1,
            request.DryRun,
            commit.Modified,
            workspace,
            newLock.InputDigest,
            sources,
            commit.Edits,
            statuses,
            Array.Empty<RaviaPluginDiagnostic>(),
            Array.Empty<RaviaPluginPackageIdentity>(),
            updatedConfig.Plugins.Count == 0
                ? ["Removed last plugin; workspace manifest, lock, and generated props remain valid and synchronized."]
                : BuildTargetNotes(statuses),
            commit.Error);
    }
}
