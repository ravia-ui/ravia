using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Ravia.Compiler.Assets;
using Ravia.Compiler.Parsing;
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

            Project project = MsBuildProjectLoader.ExcludeOpenMarkupFromAdditionalDocuments(loaded.Project, document.FilePath);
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

            SemanticModel? model = await projectedDoc.GetSemanticModelAsync(ct).ConfigureAwait(false);
            SyntaxTree? tree = await projectedDoc.GetSyntaxTreeAsync(ct).ConfigureAwait(false);
            if (model is null || tree is null)
            {
                return null;
            }

            ComponentMetadataTable metadata = ComponentMetadataTable.Build(model.Compilation, [effectiveParsed], ct);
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
            };
        }
        catch (Exception ex)
        {
            _logWriter?.WriteLine($"[ravia-lsp] MSBuild snapshot failed (falling back): {ex.Message}");
            return null;
        }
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
