using System.Collections.Concurrent;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;
using Ravia.LanguageServer.Projection;
using Ravia.LanguageServer.Protocol;

namespace Ravia.LanguageServer.Workspace;

internal enum OpenDocumentKind : byte
{
    RaviaMarkup = 0,
    Stylesheet = 1,
    ThemeCss = 2,
}

internal sealed class OpenDocument
{
    public required string Uri { get; init; }
    public required string FilePath { get; init; }
    public required int Version { get; init; }
    public required string Text { get; init; }
    public required PositionMapper Positions { get; init; }
    public OpenDocumentKind Kind { get; init; } = OpenDocumentKind.RaviaMarkup;
    public required RazorDocumentModel Parsed { get; init; }
    public required ProjectedDocument Projected { get; init; }
    public ParsedStylesheetDocument? ParsedStylesheet { get; init; }
    public CustomThemeModel? ParsedTheme { get; init; }
    public required string? RootNamespace { get; init; }
    public required string ProjectDirectory { get; init; }
    public IReadOnlySet<string> ReferencedProjectDirectories { get; init; } = EmptyProjectDirs;
    public bool HasUnresolvedProjectGraph { get; init; }

    private static readonly IReadOnlySet<string> EmptyProjectDirs = new HashSet<string>(StylesheetPathComparer.ExactComparer);
}

/// <summary>
/// Thread-safe store of currently open <c>.ravia</c>, <c>.razor</c>, <c>.ravia.css</c>, and
/// <c>ravia.theme.css</c> documents maintaining instant parsed ASTs, UTF-16 position mappers,
/// and baseline virtual C# projections (strictly for markup documents).
/// </summary>
internal sealed class DocumentStore
{
    private static readonly ProjectedDocument EmptyProjected = new()
    {
        ProjectedCode = string.Empty,
        SpanMap = new ProjectedSpanMap(new List<SpanMapping>()),
        CursorProbeProjectedOffset = -1,
    };

    private readonly ConcurrentDictionary<string, OpenDocument> _documents = new(StringComparer.Ordinal);

    public OpenDocument Upsert(string uri, int version, string text)
    {
        string filePath = PositionMapper.UriToFilePath(uri);
        DiscoveredProjectInfo info = ProjectDiscovery.DiscoverForFile(filePath);
        OpenDocumentKind kind = ClassifyDocumentKind(filePath);
        string? rootNs = info.RootNamespace;
        string projectDir = NormalizeProjectDirectory(info, kind);
        IReadOnlySet<string> refDirs = info.ReferencedProjectDirectories;
        bool hasUnresolvedGraph = info.HasUnresolvedProjectGraph;

        RazorDocumentModel parsed;
        ProjectedDocument projected;
        ParsedStylesheetDocument? parsedStylesheet = null;
        CustomThemeModel? parsedTheme = null;

        if (kind == OpenDocumentKind.Stylesheet)
        {
            parsed = CreateSentinelRazorModel(filePath, rootNs);
            projected = EmptyProjected;
            parsedStylesheet = ComponentStyleParser.Parse(new StylesheetSourceFile(
                filePath,
                RaviaStylesheetGenerator.ExtractSystemName(filePath),
                text));
        }
        else if (kind == OpenDocumentKind.ThemeCss)
        {
            parsed = CreateSentinelRazorModel(filePath, rootNs);
            projected = EmptyProjected;
            parsedTheme = CustomThemeParser.Parse(EquatableArray<ThemeSourceFile>.FromList(
                new List<ThemeSourceFile> { new(filePath, text, isCss: true) }));
        }
        else
        {
            IReadOnlyDictionary<string, string> openTexts = SnapshotOpenFileTexts(filePath, text);
            RazorDocumentModel rawParsed = RazorParser.Parse(filePath, text, rootNs, projectDir);
            parsed = ProjectDiscovery.MergeImportsForDocument(rawParsed, info, openTexts);
            projected = VirtualCSharpProjector.Project(parsed, text);
        }

        var doc = new OpenDocument
        {
            Uri = uri,
            FilePath = filePath,
            Version = version,
            Text = text,
            Positions = new PositionMapper(text),
            Kind = kind,
            Parsed = parsed,
            Projected = projected,
            ParsedStylesheet = parsedStylesheet,
            ParsedTheme = parsedTheme,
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
        var affectedProjectDirs = new HashSet<string>(StylesheetPathComparer.ExactComparer);

        foreach (string path in changedFilePaths)
        {
            if (string.IsNullOrWhiteSpace(path) ||
                (ProjectDiscovery.IsMsBuildProjectOrImportFile(path) && !ProjectDiscovery.IsGeneratedBuildOutputPath(path)))
            {
                refreshAll = true;
                break;
            }

            string resolvedDir = ProjectDiscovery.ResolveProjectDirectory(path);
            affectedProjectDirs.Add(resolvedDir);
            if (StylesheetProjectHelper.IsStylesheetFile(path))
            {
                string trimmed = resolvedDir.TrimEnd('/', '\\');
                if (string.Equals(Path.GetFileName(trimmed), "Styles", StringComparison.OrdinalIgnoreCase))
                {
                    string? parent = Path.GetDirectoryName(trimmed);
                    if (!string.IsNullOrEmpty(parent))
                    {
                        affectedProjectDirs.Add(parent);
                    }
                }
            }
        }

        var affectedDocs = new List<OpenDocument>();
        foreach (KeyValuePair<string, OpenDocument> kvp in _documents.ToArray())
        {
            OpenDocument existing = kvp.Value;
            bool directlyAffected = StylesheetPathComparer.ContainsDirectory(affectedProjectDirs, existing.ProjectDirectory);
            bool transitivelyAffected = false;
            if (!directlyAffected && !refreshAll)
            {
                IReadOnlySet<string>? evaluatedRefs = evaluatedRefsLookup?.Invoke(existing.FilePath);
                if (evaluatedRefs is not null)
                {
                    transitivelyAffected = evaluatedRefs.Any(d => StylesheetPathComparer.ContainsDirectory(affectedProjectDirs, d));
                }
                else
                {
                    transitivelyAffected = existing.HasUnresolvedProjectGraph ||
                        existing.ReferencedProjectDirectories.Any(d => StylesheetPathComparer.ContainsDirectory(affectedProjectDirs, d));
                }
            }

            if (!refreshAll && !directlyAffected && !transitivelyAffected)
            {
                continue;
            }

            DiscoveredProjectInfo info = ProjectDiscovery.DiscoverForFile(existing.FilePath);
            string normalizedProjDir = NormalizeProjectDirectory(info, existing.Kind);
            bool refSetChanged = existing.HasUnresolvedProjectGraph != info.HasUnresolvedProjectGraph ||
                existing.ReferencedProjectDirectories.Count != info.ReferencedProjectDirectories.Count ||
                !existing.ReferencedProjectDirectories.All(d => StylesheetPathComparer.ContainsDirectory(info.ReferencedProjectDirectories, d));
            bool metaSame = string.Equals(existing.RootNamespace, info.RootNamespace, StringComparison.Ordinal) &&
                StylesheetPathComparer.DirectoryPathsEqual(existing.ProjectDirectory, normalizedProjDir) &&
                !refSetChanged;

            if (existing.Kind != OpenDocumentKind.RaviaMarkup)
            {
                if (metaSame)
                {
                    affectedDocs.Add(existing);
                    continue;
                }

                var updatedNonMarkup = new OpenDocument
                {
                    Uri = existing.Uri,
                    FilePath = existing.FilePath,
                    Version = existing.Version,
                    Text = existing.Text,
                    Positions = existing.Positions,
                    Kind = existing.Kind,
                    Parsed = CreateSentinelRazorModel(existing.FilePath, info.RootNamespace),
                    Projected = EmptyProjected,
                    ParsedStylesheet = existing.ParsedStylesheet,
                    ParsedTheme = existing.ParsedTheme,
                    RootNamespace = info.RootNamespace,
                    ProjectDirectory = normalizedProjDir,
                    ReferencedProjectDirectories = info.ReferencedProjectDirectories,
                    HasUnresolvedProjectGraph = info.HasUnresolvedProjectGraph,
                };
                if (_documents.TryUpdate(kvp.Key, updatedNonMarkup, existing))
                {
                    affectedDocs.Add(updatedNonMarkup);
                }

                continue;
            }

            IReadOnlyDictionary<string, string> openTexts = SnapshotOpenFileTexts();
            RazorDocumentModel rawParsed = RazorParser.Parse(existing.FilePath, existing.Text, info.RootNamespace, info.ProjectDirectory);
            RazorDocumentModel parsed = ProjectDiscovery.MergeImportsForDocument(rawParsed, info, openTexts);
            bool parsedChanged = !parsed.Equals(existing.Parsed);
            if (metaSame && !parsedChanged)
            {
                affectedDocs.Add(existing);
                continue;
            }

            ProjectedDocument projected = VirtualCSharpProjector.Project(parsed, existing.Text);
            var updated = new OpenDocument
            {
                Uri = existing.Uri,
                FilePath = existing.FilePath,
                Version = existing.Version,
                Text = existing.Text,
                Positions = existing.Positions,
                Kind = OpenDocumentKind.RaviaMarkup,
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

    private static string NormalizeProjectDirectory(DiscoveredProjectInfo info, OpenDocumentKind kind)
    {
        if (info.ProjectFilePath is null && kind == OpenDocumentKind.Stylesheet && !string.IsNullOrWhiteSpace(info.ProjectDirectory))
        {
            string trimmed = info.ProjectDirectory.TrimEnd('/', '\\');
            if (string.Equals(Path.GetFileName(trimmed), "Styles", StringComparison.OrdinalIgnoreCase))
            {
                string? parent = Path.GetDirectoryName(trimmed);
                if (!string.IsNullOrEmpty(parent))
                {
                    return parent;
                }
            }
        }

        return info.ProjectDirectory;
    }

    private static OpenDocumentKind ClassifyDocumentKind(string filePath)
    {
        if (StylesheetProjectHelper.IsStylesheetFile(filePath))
        {
            return OpenDocumentKind.Stylesheet;
        }

        if (StylesheetProjectHelper.IsThemeCssFile(filePath))
        {
            return OpenDocumentKind.ThemeCss;
        }

        return OpenDocumentKind.RaviaMarkup;
    }

    private static RazorDocumentModel CreateSentinelRazorModel(string filePath, string? rootNs) => new(
        filePath,
        string.Empty,
        string.Empty,
        rootNs ?? string.Empty,
        EquatableArray<string>.Empty,
        EquatableArray<RazorNode>.Empty,
        EquatableArray<RazorCodeBlock>.Empty,
        EquatableArray<RazorDiagnosticInfo>.Empty);

    private Dictionary<string, string> SnapshotOpenFileTexts(string? overridePath = null, string? overrideText = null)
    {
        var map = new Dictionary<string, string>(StylesheetPathComparer.ExactComparer);
        foreach (OpenDocument d in _documents.Values)
        {
            map[d.FilePath] = d.Text;
        }

        if (overridePath is not null && overrideText is not null)
        {
            map[overridePath] = overrideText;
        }

        return map;
    }
}
