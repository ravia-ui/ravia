using System.Collections.Concurrent;
using Ravia.Compiler.Parsing;
using Ravia.LanguageServer.Projection;
using Ravia.LanguageServer.Protocol;

namespace Ravia.LanguageServer.Workspace;

internal sealed class OpenDocument
{
    public required string Uri { get; init; }
    public required string FilePath { get; init; }
    public required int Version { get; init; }
    public required string Text { get; init; }
    public required PositionMapper Positions { get; init; }
    public required RazorDocumentModel Parsed { get; init; }
    public required ProjectedDocument Projected { get; init; }
    public required string? RootNamespace { get; init; }
    public required string ProjectDirectory { get; init; }
    public IReadOnlySet<string> ReferencedProjectDirectories { get; init; } = EmptyProjectDirs;
    public bool HasUnresolvedProjectGraph { get; init; }

    private static readonly IReadOnlySet<string> EmptyProjectDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Thread-safe store of currently open <c>.ravia</c> / <c>.razor</c> documents maintaining instant
/// parsed ASTs, UTF-16 position mappers, and baseline virtual C# projections.
/// </summary>
internal sealed class DocumentStore
{
    private readonly ConcurrentDictionary<string, OpenDocument> _documents = new(StringComparer.Ordinal);

    public OpenDocument Upsert(string uri, int version, string text)
    {
        string filePath = PositionMapper.UriToFilePath(uri);
        string? rootNs;
        string projectDir;
        IReadOnlySet<string> refDirs;
        bool hasUnresolvedGraph;
        if (_documents.TryGetValue(uri, out OpenDocument? existing))
        {
            rootNs = existing.RootNamespace;
            projectDir = existing.ProjectDirectory;
            refDirs = existing.ReferencedProjectDirectories;
            hasUnresolvedGraph = existing.HasUnresolvedProjectGraph;
        }
        else
        {
            DiscoveredProjectInfo info = ProjectDiscovery.DiscoverForFile(filePath);
            rootNs = info.RootNamespace;
            projectDir = info.ProjectDirectory;
            refDirs = info.ReferencedProjectDirectories;
            hasUnresolvedGraph = info.HasUnresolvedProjectGraph;
        }

        RazorDocumentModel parsed = RazorParser.Parse(filePath, text, rootNs, projectDir);
        ProjectedDocument projected = VirtualCSharpProjector.Project(parsed, text);

        var doc = new OpenDocument
        {
            Uri = uri,
            FilePath = filePath,
            Version = version,
            Text = text,
            Positions = new PositionMapper(text),
            Parsed = parsed,
            Projected = projected,
            RootNamespace = rootNs,
            ProjectDirectory = projectDir,
            ReferencedProjectDirectories = refDirs,
            HasUnresolvedProjectGraph = hasUnresolvedGraph,
        };
        _documents[uri] = doc;
        return doc;
    }

    public bool TryGet(string uri, out OpenDocument document) => _documents.TryGetValue(uri, out document!);

    public bool Remove(string uri) => ((IDictionary<string, OpenDocument>)_documents).Remove(uri);

    public IEnumerable<OpenDocument> AllOpenDocuments => _documents.Values;

    /// <summary>
    /// Re-discovers project metadata (<c>RootNamespace</c>, <c>ProjectDirectory</c>) once per affected
    /// project across a batch of changed file paths, reparsing and reprojecting only open documents
    /// whose metadata actually changed. Uses MSBuild-evaluated project references when supplied, and
    /// conservatively refreshes open documents whose XML reference graph could not be fully resolved.
    /// </summary>
    public List<OpenDocument> RefreshMetadata(
        IReadOnlyCollection<string> changedFilePaths,
        Func<string, IReadOnlySet<string>?>? evaluatedRefsLookup = null)
    {
        bool refreshAll = changedFilePaths.Count == 0;
        var affectedProjectDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string path in changedFilePaths)
        {
            if (string.IsNullOrWhiteSpace(path) ||
                (ProjectDiscovery.IsMsBuildProjectOrImportFile(path) && !ProjectDiscovery.IsGeneratedBuildOutputPath(path)))
            {
                refreshAll = true;
                break;
            }

            affectedProjectDirs.Add(ProjectDiscovery.ResolveProjectDirectory(path));
        }

        var affectedDocs = new List<OpenDocument>();
        foreach (KeyValuePair<string, OpenDocument> kvp in _documents.ToArray())
        {
            OpenDocument existing = kvp.Value;
            bool directlyAffected = affectedProjectDirs.Contains(existing.ProjectDirectory);
            bool transitivelyAffected = false;
            if (!directlyAffected && !refreshAll)
            {
                IReadOnlySet<string>? evaluatedRefs = evaluatedRefsLookup?.Invoke(existing.FilePath);
                if (evaluatedRefs is not null)
                {
                    transitivelyAffected = evaluatedRefs.Any(d => affectedProjectDirs.Contains(d));
                }
                else
                {
                    transitivelyAffected = existing.HasUnresolvedProjectGraph ||
                        existing.ReferencedProjectDirectories.Any(d => affectedProjectDirs.Contains(d));
                }
            }

            if (!refreshAll && !directlyAffected && !transitivelyAffected)
            {
                continue;
            }

            DiscoveredProjectInfo info = ProjectDiscovery.DiscoverForFile(existing.FilePath);
            bool refSetChanged = existing.HasUnresolvedProjectGraph != info.HasUnresolvedProjectGraph ||
                existing.ReferencedProjectDirectories.Count != info.ReferencedProjectDirectories.Count ||
                !existing.ReferencedProjectDirectories.All(d => info.ReferencedProjectDirectories.Contains(d));
            if (string.Equals(existing.RootNamespace, info.RootNamespace, StringComparison.Ordinal) &&
                string.Equals(existing.ProjectDirectory, info.ProjectDirectory, StringComparison.OrdinalIgnoreCase) &&
                !refSetChanged)
            {
                affectedDocs.Add(existing);
                continue;
            }

            RazorDocumentModel parsed = RazorParser.Parse(existing.FilePath, existing.Text, info.RootNamespace, info.ProjectDirectory);
            ProjectedDocument projected = VirtualCSharpProjector.Project(parsed, existing.Text);
            var updated = new OpenDocument
            {
                Uri = existing.Uri,
                FilePath = existing.FilePath,
                Version = existing.Version,
                Text = existing.Text,
                Positions = existing.Positions,
                Parsed = parsed,
                Projected = projected,
                RootNamespace = info.RootNamespace,
                ProjectDirectory = info.ProjectDirectory,
                ReferencedProjectDirectories = info.ReferencedProjectDirectories,
                HasUnresolvedProjectGraph = info.HasUnresolvedProjectGraph,
            };
            if (_documents.TryUpdate(kvp.Key, updated, existing))
            {
                affectedDocs.Add(updated);
            }
        }

        return affectedDocs;
    }

    public List<OpenDocument> RefreshMetadata(
        string? changedFilePath = null,
        Func<string, IReadOnlySet<string>?>? evaluatedRefsLookup = null) =>
        string.IsNullOrWhiteSpace(changedFilePath)
            ? RefreshMetadata(Array.Empty<string>(), evaluatedRefsLookup)
            : RefreshMetadata(new[] { changedFilePath! }, evaluatedRefsLookup);
}
