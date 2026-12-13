using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Ravia.Compiler.Assets;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Routing;
using Ravia.LanguageServer.Projection;

namespace Ravia.LanguageServer.Workspace;

/// <summary>
/// Project-scoped Roslyn workspace coordinator: loads the owning <c>.csproj</c> via
/// <see cref="MsBuildProjectLoader"/>, injects the live virtual projected C# document while excluding
/// the open <c>.ravia</c> from <see cref="Project.AdditionalDocuments"/>, and automatically falls back
/// to <see cref="DirectCompilationWorkspace"/> whenever MSBuild evaluation is unavailable.
/// </summary>
internal sealed class MsBuildRoslynWorkspace : IRoslynWorkspace
{
    private readonly DirectCompilationWorkspace _fallback;
    private readonly TextWriter? _logWriter;
    private readonly bool _enableMsBuild;
    private readonly ConcurrentDictionary<string, Lazy<Task<LoadedMsBuildProject?>>> _projects = new(StringComparer.OrdinalIgnoreCase);
    private Func<IReadOnlyDictionary<string, string>>? _openDocumentTextsProvider;

    public MsBuildRoslynWorkspace(
        DirectCompilationWorkspace? fallback = null,
        TextWriter? logWriter = null,
        bool enableMsBuild = true)
    {
        _fallback = fallback ?? new DirectCompilationWorkspace();
        _logWriter = logWriter;
        _enableMsBuild = enableMsBuild;
    }

    public async Task<SemanticSnapshot?> GetSemanticSnapshotAsync(
        OpenDocument document,
        int probeRaviaOffset = -1,
        string? probeExpression = null,
        CancellationToken ct = default)
    {
        if (_enableMsBuild)
        {
            DiscoveredProjectInfo info = ProjectDiscovery.DiscoverForFile(document.FilePath);
            if (info.ProjectFilePath is not null)
            {
                LoadedMsBuildProject? loaded = await GetOrLoadProjectAsync(info, ct).ConfigureAwait(false);
                if (loaded is not null)
                {
                    SemanticSnapshot? snapshot = await TryBuildMsBuildSnapshotAsync(
                        loaded,
                        document,
                        probeRaviaOffset,
                        probeExpression,
                        ct).ConfigureAwait(false);
                    if (snapshot is not null)
                    {
                        return snapshot;
                    }
                }
            }
        }

        return await _fallback.GetSemanticSnapshotAsync(document, probeRaviaOffset, probeExpression, ct).ConfigureAwait(false);
    }

    public void InvalidateFile(string filePath)
    {
        _fallback.InvalidateFile(filePath);
        string fullChanged = Path.GetFullPath(filePath);
        string changedProjectDir = ProjectDiscovery.ResolveProjectDirectory(fullChanged);

        foreach (KeyValuePair<string, Lazy<Task<LoadedMsBuildProject?>>> kvp in _projects.ToArray())
        {
            IReadOnlySet<string>? evaluatedRefs = TryGetCompletedEvaluatedRefs(kvp.Value);
            if (IsProjectAffectedByChange(kvp.Key, fullChanged, changedProjectDir, evaluatedRefs) &&
                _projects.TryRemove(kvp.Key, out Lazy<Task<LoadedMsBuildProject?>>? existing) &&
                existing.IsValueCreated)
            {
                _ = DisposeLoadedAsync(existing.Value);
            }
        }
    }

    public IReadOnlySet<string>? TryGetEvaluatedReferencedProjectDirectories(string filePath)
    {
        string? csproj = ProjectDiscovery.FindOwningCsproj(Path.GetDirectoryName(Path.GetFullPath(filePath)));
        if (csproj is not null && _projects.TryGetValue(csproj, out Lazy<Task<LoadedMsBuildProject?>>? lazy))
        {
            return TryGetCompletedEvaluatedRefs(lazy);
        }

        return null;
    }

    public void AttachOpenDocumentProvider(Func<IReadOnlyDictionary<string, string>> provider)
    {
        _openDocumentTextsProvider = provider;
        _fallback.AttachOpenDocumentProvider(provider);
    }

    internal static bool IsProjectAffectedByChange(
        string cachedCsprojPath,
        string changedFilePath,
        string? changedProjectDir = null,
        IReadOnlySet<string>? evaluatedReferencedDirs = null)
    {
        bool isImportFile = changedFilePath.EndsWith(".props", StringComparison.OrdinalIgnoreCase) ||
            changedFilePath.EndsWith(".targets", StringComparison.OrdinalIgnoreCase);
        if (isImportFile && !ProjectDiscovery.IsGeneratedBuildOutputPath(changedFilePath))
        {
            return true;
        }

        string projDir = Path.GetDirectoryName(Path.GetFullPath(cachedCsprojPath)) ?? cachedCsprojPath;
        string resolvedChangedDir = changedProjectDir ?? ProjectDiscovery.ResolveProjectDirectory(changedFilePath);
        if (string.Equals(projDir, resolvedChangedDir, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (evaluatedReferencedDirs is not null)
        {
            return evaluatedReferencedDirs.Contains(resolvedChangedDir);
        }

        DiscoveredProjectInfo info = ProjectDiscovery.DiscoverForFile(cachedCsprojPath);
        return info.HasUnresolvedProjectGraph || info.ReferencedProjectDirectories.Contains(resolvedChangedDir);
    }

    private static IReadOnlySet<string>? TryGetCompletedEvaluatedRefs(Lazy<Task<LoadedMsBuildProject?>> lazy)
    {
        if (lazy.IsValueCreated && lazy.Value.IsCompletedSuccessfully)
        {
            return lazy.Value.Result?.EvaluatedReferencedProjectDirectories;
        }

        return null;
    }

    public void Dispose()
    {
        foreach (Lazy<Task<LoadedMsBuildProject?>> lazy in _projects.Values)
        {
            if (lazy.IsValueCreated)
            {
                _ = DisposeLoadedAsync(lazy.Value);
            }
        }

        _projects.Clear();
        _fallback.Dispose();
    }

    private Task<LoadedMsBuildProject?> GetOrLoadProjectAsync(DiscoveredProjectInfo info, CancellationToken ct)
    {
        string csproj = info.ProjectFilePath!;
        Lazy<Task<LoadedMsBuildProject?>> lazy = _projects.GetOrAdd(
            csproj,
            key => new Lazy<Task<LoadedMsBuildProject?>>(() =>
                MsBuildProjectLoader.TryLoadProjectAsync(
                    key,
                    info.IsMultiTargeted ? info.PreferredTargetFramework : null,
                    info.PeerRaviaFilesByComponent,
                    _logWriter,
                    CancellationToken.None)));
        return lazy.Value.WaitAsync(ct);
    }

    private async Task<SemanticSnapshot?> TryBuildMsBuildSnapshotAsync(
        LoadedMsBuildProject loaded,
        OpenDocument document,
        int probeRaviaOffset,
        string? probeExpression,
        CancellationToken ct)
    {
        try
        {
            DiscoveredProjectInfo info = ProjectDiscovery.DiscoverForFile(document.FilePath);
            RazorDocumentModel effectiveParsed = document.Parsed;
            string? evaluatedRootNs = loaded.Project.DefaultNamespace;
            if (!string.IsNullOrWhiteSpace(evaluatedRootNs) &&
                !string.Equals(evaluatedRootNs, document.RootNamespace, StringComparison.Ordinal))
            {
                RazorDocumentModel rawReparsed = RazorParser.Parse(
                    document.FilePath,
                    document.Text,
                    evaluatedRootNs,
                    document.ProjectDirectory);
                effectiveParsed = ProjectDiscovery.MergeImportsForDocument(rawReparsed, info);
            }

            ProjectedDocument projected = probeRaviaOffset >= 0 && probeExpression is not null
                ? VirtualCSharpProjector.Project(effectiveParsed, document.Text, probeRaviaOffset, probeExpression)
                : (!ReferenceEquals(effectiveParsed, document.Parsed)
                    ? VirtualCSharpProjector.Project(effectiveParsed, document.Text)
                    : document.Projected);

            IReadOnlyDictionary<string, string>? liveOpenTexts = _openDocumentTextsProvider?.Invoke();
            Project project = MsBuildProjectLoader.ExcludeOpenMarkupFromAdditionalDocuments(loaded.Project, document.FilePath);
            project = SyncOpenMarkupAdditionalDocuments(project, document.FilePath, info.ProjectDirectory, liveOpenTexts);
            string virtualPath = document.FilePath + ".ide.g.cs";
            Document? existingDoc = project.Documents.FirstOrDefault(d =>
                string.Equals(d.FilePath, virtualPath, StringComparison.OrdinalIgnoreCase));

            SourceText sourceText = SourceText.From(projected.ProjectedCode);
            Document projectedDoc = existingDoc is not null
                ? existingDoc.WithText(sourceText)
                : project.AddDocument(Path.GetFileName(virtualPath), sourceText, filePath: virtualPath);

            // Refresh paired code-behind (`App.ravia.cs`) from disk so saved edits are immediately visible.
            string codeBehindPath = document.FilePath + ".cs";
            if (File.Exists(codeBehindPath))
            {
                Document? cbDoc = projectedDoc.Project.Documents.FirstOrDefault(d =>
                    d.FilePath is not null &&
                    string.Equals(Path.GetFullPath(d.FilePath), Path.GetFullPath(codeBehindPath), StringComparison.OrdinalIgnoreCase));
                if (cbDoc is not null)
                {
                    string diskText = await File.ReadAllTextAsync(codeBehindPath, ct).ConfigureAwait(false);
                    Document updatedCb = cbDoc.WithText(SourceText.From(diskText));
                    projectedDoc = updatedCb.Project.GetDocument(projectedDoc.Id)!;
                }
            }

            // Build project-wide peer parsed docs (merging PeerRaviaFilesByComponent + live unsaved open tabs)
            // so diagnostics, cross-file ParentPath validation, and open-tab Routes.* synthesis see all peer pages.
            List<RazorDocumentModel> peerDocs = CollectProjectPeerDocs(
                loaded,
                document,
                effectiveParsed,
                info,
                evaluatedRootNs,
                liveOpenTexts);

            // Read optional RaviaRoutesNamespace compiler property from project analyzer config.
            string? explicitRoutesNs = null;
            if (projectedDoc.Project.AnalyzerOptions.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue(
                    "build_property.RaviaRoutesNamespace",
                    out string? configuredRoutesNs) &&
                !string.IsNullOrWhiteSpace(configuredRoutesNs))
            {
                explicitRoutesNs = configuredRoutesNs.Trim();
            }

            // Synthesize __RaviaIdeOpenPageRoutes.g.cs (`static partial class Routes`) for any route missing from
            // preComp's `Routes` type (both the excluded active @page and any child @page whose ParentPath depended on it,
            // plus unsaved peer @page tabs) with zero CS0111 duplicates and zero false CS0117 errors.
            var pageInputs = new List<PageComponentInput>(peerDocs.Count);
            for (int i = 0; i < peerDocs.Count; i++)
            {
                if (!peerDocs[i].Pages.IsEmpty)
                {
                    pageInputs.Add(PageComponentInput.FromDocument(peerDocs[i]));
                }
            }

            if (pageInputs.Count > 0)
            {
                Compilation? preComp = await projectedDoc.Project.GetCompilationAsync(ct).ConfigureAwait(false);
                if (preComp is not null && preComp.GetTypeByMetadataName("Ravia.Navigation.RouteRegistry") is not null)
                {
                    RouteCompilationModel openRouteModel = RouteDiscovery.Discover(
                        preComp,
                        EquatableArray<PageComponentInput>.FromList(pageInputs),
                        explicitRoutesNamespace: explicitRoutesNs,
                        rootNamespace: evaluatedRootNs ?? document.RootNamespace ?? effectiveParsed.Namespace,
                        ct,
                        forOpenPagePartialSynthesis: true);
                    INamedTypeSymbol? existingRoutesType = preComp.GetTypeByMetadataName(openRouteModel.RoutesNamespace + ".Routes");
                    string? openRoutesPartial = RaviaRouteEmitter.EmitOpenPageRoutesPartial(openRouteModel, existingRoutesType);
                    if (openRoutesPartial is not null)
                    {
                        const string openRoutesDocName = "__RaviaIdeOpenPageRoutes.g.cs";
                        Project proj = projectedDoc.Project;
                        Document? existingOpenRoutes = proj.Documents.FirstOrDefault(d =>
                            string.Equals(d.Name, openRoutesDocName, StringComparison.OrdinalIgnoreCase));
                        SourceText openRoutesText = SourceText.From(openRoutesPartial);
                        Document updatedOpenRoutes = existingOpenRoutes is not null
                            ? existingOpenRoutes.WithText(openRoutesText)
                            : proj.AddDocument(openRoutesDocName, openRoutesText);
                        projectedDoc = updatedOpenRoutes.Project.GetDocument(projectedDoc.Id)!;
                    }
                }
            }

            SemanticModel? model = await projectedDoc.GetSemanticModelAsync(ct).ConfigureAwait(false);
            SyntaxTree? tree = await projectedDoc.GetSyntaxTreeAsync(ct).ConfigureAwait(false);
            if (model is null || tree is null)
            {
                return null;
            }

            ComponentMetadataTable metadata = ComponentMetadataTable.Build(model.Compilation, peerDocs, ct);
            HashSet<string>? resolvedCustomConstraints = DirectCompilationWorkspace.CollectResolvedCustomConstraints(effectiveParsed, model.Compilation);
            if (!metadata.IsEmpty || resolvedCustomConstraints is { Count: > 0 })
            {
                ProjectedDocument enriched = probeRaviaOffset >= 0 && probeExpression is not null
                    ? VirtualCSharpProjector.Project(effectiveParsed, document.Text, probeRaviaOffset, probeExpression, metadata, resolvedCustomConstraints)
                    : VirtualCSharpProjector.Project(effectiveParsed, document.Text, components: metadata, resolvedCustomConstraints: resolvedCustomConstraints);
                if (!string.Equals(enriched.ProjectedCode, projected.ProjectedCode, StringComparison.Ordinal))
                {
                    projectedDoc = projectedDoc.WithText(SourceText.From(enriched.ProjectedCode));
                    SemanticModel? enrichedModel = await projectedDoc.GetSemanticModelAsync(ct).ConfigureAwait(false);
                    SyntaxTree? enrichedTree = await projectedDoc.GetSyntaxTreeAsync(ct).ConfigureAwait(false);
                    if (enrichedModel is not null && enrichedTree is not null)
                    {
                        model = enrichedModel;
                        tree = enrichedTree;
                        projected = enriched;
                    }
                }
            }

            AssetPackageTable assetPackages = AssetPackageTable.Build(
                model.Compilation,
                info.PackageId,
                info.LocalAssets,
                ct);

            return new SemanticSnapshot
            {
                SemanticModel = model,
                ProjectedTree = tree,
                Projected = projected,
                PeerRaviaFilesByComponent = loaded.PeerRaviaFilesByComponent,
                EffectiveNamespace = effectiveParsed.Namespace,
                ComponentMetadata = metadata,
                AssetPackages = assetPackages,
                CustomTheme = info.CustomTheme,
                LocalizationKeyLocations = info.LocalizationData.KeyLocations.Count > 0 ? info.LocalizationData.KeyLocations : null,
                PeerParsedDocuments = peerDocs,
            };
        }
        catch (Exception ex)
        {
            _logWriter?.WriteLine($"[ravia-lsp] MSBuild snapshot failed (falling back): {ex.Message}");
            return null;
        }
    }

    internal static Project SyncOpenMarkupAdditionalDocuments(
        Project project,
        string activeFilePath,
        string projectDirectory,
        IReadOnlyDictionary<string, string>? liveOpenTexts)
    {
        if (liveOpenTexts is null || liveOpenTexts.Count == 0)
        {
            return project;
        }

        string activeFullPath = NormalizePathSafe(activeFilePath);
        var existingByPath = new Dictionary<string, DocumentId>(StringComparer.OrdinalIgnoreCase);
        foreach (TextDocument additional in project.AdditionalDocuments)
        {
            if (!string.IsNullOrWhiteSpace(additional.FilePath))
            {
                existingByPath[NormalizePathSafe(additional.FilePath!)] = additional.Id;
            }
        }

        Project current = project;
        foreach (KeyValuePair<string, string> kvp in liveOpenTexts)
        {
            if (!kvp.Key.EndsWith(".ravia", StringComparison.OrdinalIgnoreCase) &&
                !kvp.Key.EndsWith(".razor", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string fullPath = NormalizePathSafe(kvp.Key);
            if (string.Equals(fullPath, activeFullPath, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (existingByPath.TryGetValue(fullPath, out DocumentId? existingId))
            {
                current = current.Solution
                    .WithAdditionalDocumentText(existingId, SourceText.From(kvp.Value))
                    .GetProject(current.Id)!;
            }
            else if (string.Equals(ProjectDiscovery.ResolveProjectDirectory(kvp.Key), projectDirectory, StringComparison.OrdinalIgnoreCase))
            {
                current = current.AddAdditionalDocument(
                    Path.GetFileName(kvp.Key),
                    SourceText.From(kvp.Value),
                    filePath: kvp.Key).Project;
            }
        }

        return current;
    }

    private static string NormalizePathSafe(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch
        {
            return path;
        }
    }

    internal static List<RazorDocumentModel> CollectProjectPeerDocs(
        LoadedMsBuildProject? loaded,
        OpenDocument openDocument,
        RazorDocumentModel effectiveParsed,
        DiscoveredProjectInfo info,
        string? evaluatedRootNs,
        IReadOnlyDictionary<string, string>? liveOpenTexts)
    {
        var peerDocs = new List<RazorDocumentModel> { effectiveParsed };
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { openDocument.FilePath };
        string? rootNs = !string.IsNullOrWhiteSpace(evaluatedRootNs) ? evaluatedRootNs : (info.RootNamespace ?? openDocument.RootNamespace);
        string projectDir = info.ProjectDirectory;

        IReadOnlyDictionary<string, string> peerMap = loaded?.PeerRaviaFilesByComponent ?? info.PeerRaviaFilesByComponent;
        foreach (KeyValuePair<string, string> peer in peerMap)
        {
            if (!seenPaths.Add(peer.Value) || RazorParser.IsImportsFilePath(peer.Value))
            {
                continue;
            }

            string? peerText = null;
            if (liveOpenTexts is not null && liveOpenTexts.TryGetValue(peer.Value, out string? openText))
            {
                peerText = openText;
            }
            else if (File.Exists(peer.Value))
            {
                peerText = File.ReadAllText(peer.Value);
            }

            if (peerText is not null)
            {
                RazorDocumentModel raw = RazorParser.Parse(peer.Value, peerText, rootNs, projectDir);
                peerDocs.Add(ProjectDiscovery.MergeImportsForDocument(raw, info, liveOpenTexts));
            }
        }

        if (liveOpenTexts is not null)
        {
            foreach (KeyValuePair<string, string> kvp in liveOpenTexts)
            {
                if (!seenPaths.Add(kvp.Key) || RazorParser.IsImportsFilePath(kvp.Key))
                {
                    continue;
                }

                string peerDir = ProjectDiscovery.ResolveProjectDirectory(kvp.Key);
                if (!string.Equals(peerDir, openDocument.ProjectDirectory, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                RazorDocumentModel raw = RazorParser.Parse(kvp.Key, kvp.Value, rootNs, projectDir);
                peerDocs.Add(ProjectDiscovery.MergeImportsForDocument(raw, info, liveOpenTexts));
            }
        }

        return peerDocs;
    }

    private static async Task DisposeLoadedAsync(Task<LoadedMsBuildProject?> task)
    {
        try
        {
            LoadedMsBuildProject? loaded = await task.ConfigureAwait(false);
            loaded?.Dispose();
        }
        catch
        {
            // Ignore disposal races during shutdown/invalidation.
        }
    }
}
