using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Ravia.Compiler.Emission;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;
using Ravia.LanguageServer.Protocol;

namespace Ravia.LanguageServer.Workspace;

internal readonly record struct ThemeTokenDeclSpan(
    string FilePath,
    string CssName,
    ThemeTokenKind Kind,
    string TokenName,
    bool IsDark,
    SourceSpan NameSpan,
    SourceSpan ValueSpan,
    string RawValue);

internal readonly record struct ScopeDeclSpan(
    string FilePath,
    string SystemName,
    string ScopeName,
    SourceSpan NameSpan);

internal sealed class TargetSourceInfo
{
    public required string TargetKey { get; init; }
    public required string AssemblyName { get; init; }
    public required string TypeDisplayName { get; init; }
    public LspLocation? TargetLocation { get; init; }
    public required Dictionary<string, LspLocation> PartLocations { get; init; }
}

internal sealed class StylesheetIdeContext
{
    private static readonly IReadOnlySet<string> EmptyStringSet = new HashSet<string>(StringComparer.Ordinal);

    public static readonly StylesheetIdeContext Empty = new()
    {
        ProjectDirectory = string.Empty,
        RootNamespace = null,
        CustomTheme = CustomThemeModel.Empty,
        ThemeFiles = Array.Empty<ThemeSourceFile>(),
        JsonOwnedColorTokens = EmptyStringSet,
        ManifestTable = StyleManifestTable.Empty,
        ManifestDiagnostics = EquatableArray<StylesheetDiagnostic>.Empty,
        SourceFiles = Array.Empty<StylesheetSourceFile>(),
        ParsedByPath = new Dictionary<string, ParsedStylesheetDocument>(StylesheetPathComparer.ExactComparer),
        ResolvedCatalog = ResolvedStylesheetCatalog.Empty,
        PublicCatalog = StylesheetPublicClassCatalog.Empty,
        SourceTargetsByKey = new Dictionary<string, TargetSourceInfo>(StringComparer.Ordinal),
        ComponentMetadata = ComponentMetadataTable.Empty,
        ThemeTokenDecls = Array.Empty<ThemeTokenDeclSpan>(),
        ScopeDecls = Array.Empty<ScopeDeclSpan>(),
        GeneratedSymbolLocations = new Dictionary<(string TypeFullName, string MemberName), List<LspLocation>>(),
    };

    public required string ProjectDirectory { get; init; }
    public string? RootNamespace { get; init; }
    public required CustomThemeModel CustomTheme { get; init; }
    public required IReadOnlyList<ThemeSourceFile> ThemeFiles { get; init; }
    public IReadOnlySet<string> JsonOwnedColorTokens { get; init; } = EmptyStringSet;
    public required StyleManifestTable ManifestTable { get; init; }
    public required EquatableArray<StylesheetDiagnostic> ManifestDiagnostics { get; init; }
    public required IReadOnlyList<StylesheetSourceFile> SourceFiles { get; init; }
    public required IReadOnlyDictionary<string, ParsedStylesheetDocument> ParsedByPath { get; init; }
    public required ResolvedStylesheetCatalog ResolvedCatalog { get; init; }
    public required StylesheetPublicClassCatalog PublicCatalog { get; init; }
    public required IReadOnlyDictionary<string, TargetSourceInfo> SourceTargetsByKey { get; init; }
    public required ComponentMetadataTable ComponentMetadata { get; init; }
    public required IReadOnlyList<ThemeTokenDeclSpan> ThemeTokenDecls { get; init; }
    public required IReadOnlyList<ScopeDeclSpan> ScopeDecls { get; init; }
    public required IReadOnlyDictionary<(string TypeFullName, string MemberName), List<LspLocation>> GeneratedSymbolLocations { get; init; }
}

/// <summary>
/// Discovers project-root <c>Styles/*.ravia.css</c> and <c>ravia.theme.{css,json}</c> files for
/// <c>Ravia.LanguageServer</c> (without touching <see cref="ProjectDiscovery"/>), overlays unsaved
/// open buffers, builds <see cref="StyleManifestTable"/> / <see cref="ResolvedStylesheetCatalog"/> /
/// <see cref="StylesheetPublicClassCatalog"/>, and indexes source spans &amp; generated C# symbols.
/// </summary>
internal static partial class StylesheetProjectHelper
{
    private const string StylesheetSuffix = ".ravia.css";

    public static bool IsStylesheetFile(string? path) =>
        !string.IsNullOrWhiteSpace(path) &&
        path!.EndsWith(StylesheetSuffix, StringComparison.OrdinalIgnoreCase);

    public static bool IsThemeCssFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string fileName = Path.GetFileName(path!.Replace('\\', '/'));
        return string.Equals(fileName, "ravia.theme.css", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsStylesheetOrThemeFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        if (IsStylesheetFile(path) || IsThemeCssFile(path))
        {
            return true;
        }

        string fileName = Path.GetFileName(path!.Replace('\\', '/'));
        return string.Equals(fileName, "ravia.theme.json", StringComparison.OrdinalIgnoreCase);
    }

    public static StylesheetIdeContext BuildContext(
        string? projectFile,
        string projectDir,
        string? rootNamespace,
        Compilation? compilation,
        IReadOnlyDictionary<string, string>? liveOpenTexts,
        IReadOnlyDictionary<string, string>? inMemoryStylesheetFiles,
        IReadOnlyDictionary<string, string>? inMemoryThemeFiles,
        CancellationToken ct = default,
        bool throwOnReadError = false)
    {
        ct.ThrowIfCancellationRequested();

        // When no .csproj exists on disk (e.g. unsaved or in-memory test directories), opening
        // `<proj>/Styles/Glass.ravia.css` leaves ProjectDirectory at `<proj>/Styles`; step up to `<proj>`.
        if (string.IsNullOrWhiteSpace(projectFile) && !string.IsNullOrWhiteSpace(projectDir))
        {
            string trimmedDir = projectDir.TrimEnd('/', '\\');
            if (string.Equals(Path.GetFileName(trimmedDir), "Styles", StringComparison.OrdinalIgnoreCase))
            {
                string? parent = Path.GetDirectoryName(trimmedDir);
                if (!string.IsNullOrEmpty(parent))
                {
                    projectDir = parent;
                }
            }
        }

        // 1. Live ravia.theme.css / ravia.theme.json overlay.
        List<ThemeSourceFile> themeFiles = CollectThemeFiles(
            projectFile,
            projectDir,
            liveOpenTexts,
            inMemoryThemeFiles,
            throwOnReadError);
        CustomThemeModel customTheme = themeFiles.Count == 0
            ? CustomThemeModel.Empty
            : CustomThemeParser.Parse(EquatableArray<ThemeSourceFile>.FromList(themeFiles));
        CustomThemeModel themeContext = customTheme.WithoutDiagnostics();
        HashSet<string> jsonOwnedColorTokens = CollectJsonOwnedColorTokens(themeFiles);

        // 2. Build StyleManifestTable + source target/part Go-to-Definition index + ComponentMetadataTable.
        Dictionary<string, TargetSourceInfo> sourceTargetsByKey = new(StringComparer.Ordinal);
        StyleManifestBuildResult manifestResult = BuildManifestAndSourceIndex(compilation, sourceTargetsByKey, ct);
        StyleManifestTable manifestTable = manifestResult.Table;
        ComponentMetadataTable componentMetadata = compilation is not null
            ? ComponentMetadataTable.Build(compilation, ImmutableArray<RazorDocumentModel>.Empty, ct)
            : ComponentMetadataTable.Empty;

        // 3. Collect project-root Styles/*.ravia.css files (honoring .csproj flags & live open buffers).
        List<StylesheetSourceFile> sourceFiles = CollectStylesheetFiles(
            projectFile,
            projectDir,
            liveOpenTexts,
            inMemoryStylesheetFiles,
            throwOnReadError);

        var parsedDocs = new List<ParsedStylesheetDocument>(sourceFiles.Count);
        var parsedByPath = new Dictionary<string, ParsedStylesheetDocument>(StylesheetPathComparer.ExactComparer);
        for (int i = 0; i < sourceFiles.Count; i++)
        {
            ParsedStylesheetDocument doc = ComponentStyleParser.Parse(sourceFiles[i]);
            parsedDocs.Add(doc);
            parsedByPath[sourceFiles[i].Path] = doc;
        }

        ResolvedStylesheetCatalog resolvedCatalog = parsedDocs.Count == 0
            ? ResolvedStylesheetCatalog.Empty
            : ComponentStyleResolver.Resolve(
                EquatableArray<ParsedStylesheetDocument>.FromList(parsedDocs),
                themeContext,
                hashFunc: null,
                manifestTable);

        StylesheetPublicClassCatalog publicCatalog = sourceFiles.Count == 0
            ? StylesheetPublicClassCatalog.Empty
            : StylesheetPublicClassCatalog.Build(
                EquatableArray<StylesheetSourceFile>.FromList(sourceFiles),
                themeContext,
                manifestTable);

        // 4. Scan exact @theme token declaration spans & @scope header spans.
        var themeTokenDecls = new List<ThemeTokenDeclSpan>();
        for (int i = 0; i < themeFiles.Count; i++)
        {
            if (themeFiles[i].IsCss)
            {
                ScanThemeDeclarations(themeFiles[i].Path, themeFiles[i].Content, themeTokenDecls);
            }
        }

        var scopeDecls = new List<ScopeDeclSpan>();
        for (int i = 0; i < sourceFiles.Count; i++)
        {
            ScanThemeDeclarations(sourceFiles[i].Path, sourceFiles[i].Content, themeTokenDecls);
            ScanScopeDeclarations(sourceFiles[i].Path, sourceFiles[i].SystemName, sourceFiles[i].Content, scopeDecls);
        }

        // 5. Build generated C# symbol -> source declaration location index.
        Dictionary<(string TypeFullName, string MemberName), List<LspLocation>> generatedSymbolLocations =
            BuildGeneratedSymbolLocations(
                rootNamespace,
                customTheme,
                themeFiles,
                resolvedCatalog,
                manifestTable,
                sourceFiles,
                parsedByPath,
                sourceTargetsByKey,
                themeTokenDecls,
                scopeDecls);

        return new StylesheetIdeContext
        {
            ProjectDirectory = projectDir,
            RootNamespace = rootNamespace,
            CustomTheme = customTheme,
            ThemeFiles = themeFiles,
            JsonOwnedColorTokens = jsonOwnedColorTokens,
            ManifestTable = manifestTable,
            ManifestDiagnostics = manifestResult.Diagnostics,
            SourceFiles = sourceFiles,
            ParsedByPath = parsedByPath,
            ResolvedCatalog = resolvedCatalog,
            PublicCatalog = publicCatalog,
            SourceTargetsByKey = sourceTargetsByKey,
            ComponentMetadata = componentMetadata,
            ThemeTokenDecls = themeTokenDecls,
            ScopeDecls = scopeDecls,
            GeneratedSymbolLocations = generatedSymbolLocations,
        };
    }

    public static List<(string HintName, string SourceCode)> EmitInMemoryGeneratedSources(StylesheetIdeContext ctx)
    {
        var results = new List<(string HintName, string SourceCode)>(3);
        string? themeSrc = RaviaThemeTokensEmitter.Emit(ctx.RootNamespace, ctx.CustomTheme);
        if (themeSrc is not null)
        {
            results.Add((RaviaThemeTokensEmitter.HintName, themeSrc));
        }

        if (ctx.ManifestDiagnostics.IsEmpty)
        {
            string? providersSrc = ComponentStyleEmitter.EmitProviders(ctx.RootNamespace, ctx.ResolvedCatalog, ctx.ManifestTable);
            if (providersSrc is not null)
            {
                results.Add((ComponentStyleEmitter.ProvidersHintName, providersSrc));
            }

            string? selectorsSrc = ComponentStyleEmitter.EmitSelectors(
                ctx.RootNamespace,
                ctx.ManifestTable,
                ctx.ResolvedCatalog,
                hasManifestErrors: false);
            if (selectorsSrc is not null)
            {
                results.Add((ComponentStyleEmitter.SelectorsHintName, selectorsSrc));
            }
        }

        return results;
    }

    private static List<ThemeSourceFile> CollectThemeFiles(
        string? projectFile,
        string projectDir,
        IReadOnlyDictionary<string, string>? liveOpenTexts,
        IReadOnlyDictionary<string, string>? inMemoryThemeFiles,
        bool throwOnReadError)
    {
        var files = new List<ThemeSourceFile>(2);
        var seen = new HashSet<string>(StylesheetPathComparer.ExactComparer);

        if (inMemoryThemeFiles is not null)
        {
            foreach (KeyValuePair<string, string> kvp in inMemoryThemeFiles)
            {
                bool hasOpen = StylesheetPathComparer.TryGetValue(liveOpenTexts, kvp.Key, out string? open, out string? matchedKey);
                string text = hasOpen ? open! : kvp.Value;
                string effectivePath = hasOpen && matchedKey is not null ? matchedKey : kvp.Key;
                bool isCss = kvp.Key.EndsWith(".css", StringComparison.OrdinalIgnoreCase);
                string normEffective = NormalizePathSafe(effectivePath);
                if (!StylesheetPathComparer.ContainsSameFilePath(seen, normEffective) && seen.Add(normEffective))
                {
                    seen.Add(NormalizePathSafe(kvp.Key));
                    files.Add(new ThemeSourceFile(effectivePath, text, isCss));
                }
            }
        }

        ProjectItemMembership? themeMembership = null;
        if (inMemoryThemeFiles is null && !string.IsNullOrWhiteSpace(projectFile))
        {
            try
            {
                themeMembership = StylesheetProjectItemFilter.EvaluateThemeMembership(projectFile, projectDir, throwOnIoError: throwOnReadError);
            }
            catch (Exception ex) when (throwOnReadError && ex is IOException or UnauthorizedAccessException)
            {
                throw new LspRequestException(-32603, $"Cannot complete rename because project file '{projectFile}' could not be read: {ex.Message}");
            }
        }

        if (!string.IsNullOrWhiteSpace(projectDir))
        {
            string cssPath = Path.Combine(projectDir, "ravia.theme.css");
            string jsonPath = Path.Combine(projectDir, "ravia.theme.json");
            if (themeMembership is null || themeMembership.IsIncluded(cssPath))
            {
                TryAddThemePath(cssPath, isCss: true, liveOpenTexts, seen, files, throwOnReadError);
            }

            if (themeMembership is null || themeMembership.IsIncluded(jsonPath))
            {
                TryAddThemePath(jsonPath, isCss: false, liveOpenTexts, seen, files, throwOnReadError);
            }
        }

        // Also capture any unsaved open ravia.theme.css belonging to this projectDir (when not excluded by .csproj).
        if (liveOpenTexts is not null)
        {
            foreach (KeyValuePair<string, string> kvp in liveOpenTexts)
            {
                if (!IsThemeCssFile(kvp.Key))
                {
                    continue;
                }

                string dir = Path.GetDirectoryName(NormalizePathSafe(kvp.Key)) ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(projectDir) &&
                    !StylesheetPathComparer.DirectoryPathsEqual(dir, NormalizePathSafe(projectDir)))
                {
                    continue;
                }

                if (themeMembership is not null && !themeMembership.IsIncluded(kvp.Key))
                {
                    continue;
                }

                string normOpen = NormalizePathSafe(kvp.Key);
                if (!StylesheetPathComparer.ContainsSameFilePath(seen, normOpen) && seen.Add(normOpen))
                {
                    files.Add(new ThemeSourceFile(kvp.Key, kvp.Value, isCss: true));
                }
            }
        }

        return files;
    }

    private static void TryAddThemePath(
        string path,
        bool isCss,
        IReadOnlyDictionary<string, string>? liveOpenTexts,
        HashSet<string> seen,
        List<ThemeSourceFile> files,
        bool throwOnReadError)
    {
        string norm = NormalizePathSafe(path);
        if (StylesheetPathComparer.ContainsSameFilePath(seen, norm))
        {
            return;
        }

        if (StylesheetPathComparer.TryGetValue(liveOpenTexts, path, out string? openText, out string? matchedKey))
        {
            string effectivePath = matchedKey ?? path;
            seen.Add(norm);
            seen.Add(NormalizePathSafe(effectivePath));
            files.Add(new ThemeSourceFile(effectivePath, openText!, isCss));
            return;
        }

        if (File.Exists(path))
        {
            try
            {
                string diskText = File.ReadAllText(path);
                seen.Add(norm);
                files.Add(new ThemeSourceFile(path, diskText, isCss));
            }
            catch (Exception ex) when (throwOnReadError && ex is IOException or UnauthorizedAccessException)
            {
                throw new LspRequestException(-32603, $"Cannot complete rename because theme file '{path}' could not be read: {ex.Message}");
            }
            catch when (!throwOnReadError)
            {
                // Ignore transient IO failures when browsing diagnostics/completions.
            }
        }
    }

    private static HashSet<string> CollectJsonOwnedColorTokens(List<ThemeSourceFile> themeFiles)
    {
        var owned = new HashSet<string>(StringComparer.Ordinal);
        List<ThemeSourceFile>? jsonOnly = null;
        for (int i = 0; i < themeFiles.Count; i++)
        {
            if (!themeFiles[i].IsCss)
            {
                jsonOnly ??= new List<ThemeSourceFile>(1);
                jsonOnly.Add(themeFiles[i]);
            }
        }

        if (jsonOnly is null)
        {
            return owned;
        }

        CustomThemeModel jsonModel = CustomThemeParser.Parse(EquatableArray<ThemeSourceFile>.FromList(jsonOnly));
        for (int i = 0; i < jsonModel.Colors.Length; i++)
        {
            owned.Add(jsonModel.Colors[i].TokenName);
        }

        return owned;
    }

    private static List<StylesheetSourceFile> CollectStylesheetFiles(
        string? projectFile,
        string projectDir,
        IReadOnlyDictionary<string, string>? liveOpenTexts,
        IReadOnlyDictionary<string, string>? inMemoryStylesheetFiles,
        bool throwOnReadError)
    {
        var files = new List<StylesheetSourceFile>();
        // Preserve case-distinct paths via Ordinal comparison for RAV093 collision detection.
        var seenExact = new HashSet<string>(StringComparer.Ordinal);

        void AddFile(string path, string content, string? systemNameOverride = null)
        {
            string exactKey = path.Replace('\\', '/');
            if (!seenExact.Add(exactKey))
            {
                return;
            }

            if (!RaviaStylesheetGenerator.IsProjectRootStylesheetFile(path, projectDir))
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(projectDir))
            {
                string? fileDir = Path.GetDirectoryName(NormalizePathSafe(path));
                string expectedStylesDir = Path.Combine(NormalizePathSafe(projectDir), "Styles");
                if (string.IsNullOrEmpty(fileDir) ||
                    !StylesheetPathComparer.DirectoryPathsEqual(fileDir, expectedStylesDir))
                {
                    return;
                }
            }

            files.Add(new StylesheetSourceFile(
                path,
                systemNameOverride ?? RaviaStylesheetGenerator.ExtractSystemName(path),
                content));
        }

        if (inMemoryStylesheetFiles is not null)
        {
            var claimedInMemory = new HashSet<string>(StylesheetPathComparer.ExactComparer);
            foreach (string k in inMemoryStylesheetFiles.Keys)
            {
                claimedInMemory.Add(k);
                claimedInMemory.Add(StylesheetPathComparer.NormalizeFullForFileComparison(k));
            }

            var matchedOpenKeys = new HashSet<string>(StylesheetPathComparer.ExactComparer);
            foreach (KeyValuePair<string, string> kvp in inMemoryStylesheetFiles)
            {
                if (StylesheetPathComparer.TryGetValue(liveOpenTexts, kvp.Key, out string? open, out string? matchedKey, claimedInMemory))
                {
                    if (matchedKey is not null)
                    {
                        matchedOpenKeys.Add(matchedKey);
                    }

                    AddFile(matchedKey ?? kvp.Key, open!, RaviaStylesheetGenerator.ExtractSystemName(kvp.Key));
                }
                else
                {
                    AddFile(kvp.Key, kvp.Value);
                }
            }

            if (liveOpenTexts is not null)
            {
                foreach (KeyValuePair<string, string> kvp in liveOpenTexts)
                {
                    if (!matchedOpenKeys.Contains(kvp.Key) &&
                        !StylesheetPathComparer.ContainsSameFilePath(matchedOpenKeys, kvp.Key) &&
                        IsStylesheetFile(kvp.Key))
                    {
                        AddFile(kvp.Key, kvp.Value);
                    }
                }
            }
        }
        else
        {
            ProjectItemMembership membership;
            List<string> diskFiles;
            try
            {
                membership = StylesheetProjectItemFilter.EvaluateStylesheetMembership(projectFile, projectDir, throwOnIoError: throwOnReadError);
                diskFiles = membership.EnumerateIncludedFilesOnDisk(throwOnIoError: throwOnReadError);
            }
            catch (Exception ex) when (throwOnReadError && ex is IOException or UnauthorizedAccessException)
            {
                throw new LspRequestException(-32603, $"Cannot complete rename because project stylesheets could not be enumerated: {ex.Message}");
            }

            var claimedDisk = new HashSet<string>(StylesheetPathComparer.ExactComparer);
            for (int i = 0; i < diskFiles.Count; i++)
            {
                claimedDisk.Add(diskFiles[i]);
                claimedDisk.Add(StylesheetPathComparer.NormalizeFullForFileComparison(diskFiles[i]));
            }

            var matchedOpenKeys = new HashSet<string>(StylesheetPathComparer.ExactComparer);
            for (int i = 0; i < diskFiles.Count; i++)
            {
                string p = diskFiles[i];
                if (StylesheetPathComparer.TryGetValue(liveOpenTexts, p, out string? open, out string? matchedKey, claimedDisk))
                {
                    if (matchedKey is not null) matchedOpenKeys.Add(matchedKey);
                    AddFile(matchedKey ?? p, open!, RaviaStylesheetGenerator.ExtractSystemName(p));
                }
                else
                {
                    try
                    {
                        AddFile(p, File.ReadAllText(p));
                    }
                    catch (Exception ex) when (throwOnReadError && ex is IOException or UnauthorizedAccessException)
                    {
                        throw new LspRequestException(-32603, $"Cannot complete rename because stylesheet file '{p}' could not be read: {ex.Message}");
                    }
                    catch when (!throwOnReadError)
                    {
                        // Ignore transient IO failures when browsing diagnostics/completions.
                    }
                }
            }

            // Overlay unsaved open project-root Styles/*.ravia.css buffers ONLY when included by project membership.
            if (liveOpenTexts is not null)
            {
                foreach (KeyValuePair<string, string> kvp in liveOpenTexts)
                {
                    if (!matchedOpenKeys.Contains(kvp.Key) &&
                        !StylesheetPathComparer.ContainsSameFilePath(matchedOpenKeys, kvp.Key) &&
                        IsStylesheetFile(kvp.Key) &&
                        membership.IsIncluded(kvp.Key))
                    {
                        AddFile(kvp.Key, kvp.Value);
                    }
                }
            }
        }

        files.Sort(static (a, b) =>
        {
            int cmp = StringComparer.OrdinalIgnoreCase.Compare(a.Path, b.Path);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.Path, b.Path);
        });

        return files;
    }

    private static StyleManifestBuildResult BuildManifestAndSourceIndex(
        Compilation? compilation,
        Dictionary<string, TargetSourceInfo> sourceTargetsByKey,
        CancellationToken ct)
    {
        if (compilation is null)
        {
            return StyleManifestBuildResult.Empty;
        }

        var targetCandidates = ImmutableArray.CreateBuilder<LocalStyleTargetCandidate>();
        var partOnlyCandidates = ImmutableArray.CreateBuilder<LocalStyleTargetCandidate>();
        var candidateTypes = new List<(LocalStyleTargetCandidate Candidate, INamedTypeSymbol Symbol)>();

        WalkNamespaceTypes(compilation.Assembly.GlobalNamespace, typeSymbol =>
        {
            ct.ThrowIfCancellationRequested();
            LocalStyleTargetCandidate? cand = StyleManifestTable.ExtractTargetCandidate(typeSymbol, targetNode: null);
            if (!cand.HasValue)
            {
                return;
            }

            if (cand.Value.TargetName is not null)
            {
                targetCandidates.Add(cand.Value);
                candidateTypes.Add((cand.Value, typeSymbol));
            }
            else if (!cand.Value.PartNames.IsEmpty)
            {
                partOnlyCandidates.Add(cand.Value);
            }
        }, ct);

        StyleManifestBuildResult result = StyleManifestTable.Build(
            compilation,
            targetCandidates.ToImmutable(),
            partOnlyCandidates.ToImmutable(),
            hashFunc: null,
            ct);

        IndexAssemblySourceTargets(
            candidateTypes,
            result.Table.DefaultLibraryAlias,
            sourceTargetsByKey,
            overwriteExisting: true);

        // Also index referenced source-backed projects (CompilationReference / assemblies with source syntax trees)
        // while keeping binary-only PortableExecutableReferences cleanly unindexed (empty Go-to-Definition).
        List<StyleManifestEntry>? extraRefEntries = null;
        HashSet<string>? extraRefAliases = null;
        HashSet<(string Key, string Asm)>? existingTargetKeys = null;
        var seenSourceRefAssemblies = new HashSet<string>(StringComparer.Ordinal);

        void IndexReferencedSourceAssembly(IAssemblySymbol sourceAsm)
        {
            string asmName = sourceAsm.Name ?? string.Empty;
            if (!seenSourceRefAssemblies.Add(asmName))
            {
                return;
            }

            string refEffectiveAlias = ResolveAssemblyEffectiveAlias(sourceAsm);
            var refCandidates = new List<(LocalStyleTargetCandidate Candidate, INamedTypeSymbol Symbol)>();
            WalkNamespaceTypes(sourceAsm.GlobalNamespace, typeSymbol =>
            {
                ct.ThrowIfCancellationRequested();
                LocalStyleTargetCandidate? cand = StyleManifestTable.ExtractTargetCandidate(typeSymbol, targetNode: null);
                if (cand.HasValue && cand.Value.TargetName is not null && cand.Value.InheritsRaviaComponent && !cand.Value.IsAbstract)
                {
                    refCandidates.Add((cand.Value, typeSymbol));
                }
            }, ct);

            if (refCandidates.Count == 0)
            {
                return;
            }

            IndexAssemblySourceTargets(
                refCandidates,
                refEffectiveAlias,
                sourceTargetsByKey,
                overwriteExisting: false);

            // If the referenced source CompilationReference hasn't emitted [assembly: RaviaStyleManifest] yet,
            // surface its valid [RaviaStyleTarget] / [RaviaStylePart] entries in the IDE manifest table.
            existingTargetKeys ??= BuildExistingTargetKeySet(result.Table.AllTargets);
            for (int i = 0; i < refCandidates.Count; i++)
            {
                LocalStyleTargetCandidate cand = refCandidates[i].Candidate;
                if (!TryNormalizeSourceTargetKey(cand.TargetName ?? string.Empty, refEffectiveAlias, out string targetKey, out string alias, out string localName))
                {
                    continue;
                }

                if (!existingTargetKeys.Add((targetKey, asmName)))
                {
                    continue;
                }

                extraRefEntries ??= new List<StyleManifestEntry>();
                extraRefAliases ??= new HashSet<string>(StringComparer.Ordinal);
                extraRefAliases.Add(alias);
                extraRefEntries.Add(new StyleManifestEntry(
                    targetKey,
                    alias,
                    localName,
                    asmName,
                    cand.PartNames,
                    IsCurrentAssembly: false));
            }
        }

        // Prefer inspecting CompilationReference.Compilation.Assembly directly so Roslyn's
        // RetargetingAssemblySymbol never strips ApplicationSyntaxReference / source locations.
        foreach (MetadataReference metaRef in compilation.References)
        {
            ct.ThrowIfCancellationRequested();
            if (metaRef is CompilationReference compRef)
            {
                IndexReferencedSourceAssembly(compRef.Compilation.Assembly);
            }
        }

        foreach (IAssemblySymbol refAsm in compilation.SourceModule.ReferencedAssemblySymbols)
        {
            ct.ThrowIfCancellationRequested();
            if (!IsSourceBackedReferencedAssembly(compilation, refAsm))
            {
                continue;
            }

            IndexReferencedSourceAssembly(refAsm);
        }

        if (extraRefEntries is { Count: > 0 })
        {
            var mergedTargets = new List<StyleManifestEntry>(result.Table.AllTargets.Length + extraRefEntries.Count);
            for (int i = 0; i < result.Table.AllTargets.Length; i++) mergedTargets.Add(result.Table.AllTargets[i]);
            mergedTargets.AddRange(extraRefEntries);
            mergedTargets.Sort(static (a, b) =>
            {
                int cmp = StringComparer.Ordinal.Compare(a.TargetKey, b.TargetKey);
                return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.AssemblyName, b.AssemblyName);
            });

            var mergedAliases = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < result.Table.KnownAliases.Length; i++) mergedAliases.Add(result.Table.KnownAliases[i]);
            foreach (string a in extraRefAliases!) mergedAliases.Add(a);
            var sortedAliases = new List<string>(mergedAliases);
            sortedAliases.Sort(StringComparer.Ordinal);

            var augmentedTable = new StyleManifestTable(
                result.Table.DefaultLibraryAlias,
                result.Table.LocalEmitEntries,
                EquatableArray<StyleManifestEntry>.FromList(mergedTargets),
                EquatableArray<string>.FromList(sortedAliases));
            result = new StyleManifestBuildResult(augmentedTable, result.Diagnostics);
        }

        return result;
    }

    private static bool IsSourceBackedReferencedAssembly(Compilation compilation, IAssemblySymbol refAsm)
    {
        if (compilation.GetMetadataReference(refAsm) is CompilationReference)
        {
            return true;
        }

        foreach (Location loc in refAsm.Locations)
        {
            if (loc.IsInSource)
            {
                return true;
            }
        }

        return false;
    }

    private static string ResolveAssemblyEffectiveAlias(IAssemblySymbol asm)
    {
        string effectiveAlias = asm.Name ?? string.Empty;
        foreach (AttributeData attr in asm.GetAttributes())
        {
            if (string.Equals(attr.AttributeClass?.ToDisplayString(), "Ravia.RaviaStyleLibraryAliasAttribute", StringComparison.Ordinal) &&
                attr.ConstructorArguments.Length >= 1 &&
                attr.ConstructorArguments[0].Value is string rawAlias)
            {
                string trimmed = rawAlias.Trim();
                if (!string.Equals(trimmed, "ravia", StringComparison.OrdinalIgnoreCase) &&
                    ComponentStyleParser.IsValidLibraryAlias(trimmed))
                {
                    effectiveAlias = trimmed;
                }
            }
        }

        return effectiveAlias;
    }

    private static void IndexAssemblySourceTargets(
        List<(LocalStyleTargetCandidate Candidate, INamedTypeSymbol Symbol)> candidateTypes,
        string effectiveAlias,
        Dictionary<string, TargetSourceInfo> sourceTargetsByKey,
        bool overwriteExisting)
    {
        for (int i = 0; i < candidateTypes.Count; i++)
        {
            (LocalStyleTargetCandidate cand, INamedTypeSymbol sym) = candidateTypes[i];
            if (!TryNormalizeSourceTargetKey(cand.TargetName ?? string.Empty, effectiveAlias, out string targetKey, out _, out _))
            {
                continue;
            }

            if (!overwriteExisting && sourceTargetsByKey.ContainsKey(targetKey))
            {
                continue;
            }

            LspLocation? targetLoc = null;
            var partLocs = new Dictionary<string, LspLocation>(StringComparer.Ordinal);
            foreach (AttributeData attr in sym.GetAttributes())
            {
                string? attrFull = attr.AttributeClass?.ToDisplayString();
                if (string.Equals(attrFull, "Ravia.RaviaStyleTargetAttribute", StringComparison.Ordinal))
                {
                    targetLoc ??= TryGetAttributeLspLocation(attr);
                }
                else if (string.Equals(attrFull, "Ravia.RaviaStylePartAttribute", StringComparison.Ordinal) &&
                         attr.ConstructorArguments.Length >= 1 &&
                         attr.ConstructorArguments[0].Value is string rawPart)
                {
                    LspLocation? pLoc = TryGetAttributeLspLocation(attr);
                    if (pLoc.HasValue)
                    {
                        partLocs[rawPart.Trim()] = pLoc.Value;
                    }
                }
            }

            targetLoc ??= TryGetSymbolLspLocation(sym);
            if (!targetLoc.HasValue && partLocs.Count == 0)
            {
                continue;
            }

            sourceTargetsByKey[targetKey] = new TargetSourceInfo
            {
                TargetKey = targetKey,
                AssemblyName = sym.ContainingAssembly?.Name ?? string.Empty,
                TypeDisplayName = sym.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                TargetLocation = targetLoc,
                PartLocations = partLocs,
            };
        }
    }

    private static bool TryNormalizeSourceTargetKey(
        string rawTarget,
        string effectiveAlias,
        out string targetKey,
        out string alias,
        out string localName)
    {
        targetKey = string.Empty;
        alias = string.Empty;
        localName = string.Empty;
        if (string.IsNullOrWhiteSpace(rawTarget))
        {
            return false;
        }

        int slash = rawTarget.IndexOf('/');
        if (slash >= 0)
        {
            if (rawTarget.IndexOf('/', slash + 1) >= 0) return false;
            alias = rawTarget.Substring(0, slash);
            localName = rawTarget.Substring(slash + 1);
            if (string.Equals(alias, "ravia", StringComparison.OrdinalIgnoreCase) ||
                !ComponentStyleParser.IsValidLibraryAlias(alias) ||
                !ComponentStyleParser.IsValidSimpleIdentifier(localName))
            {
                return false;
            }

            targetKey = alias + "/" + localName;
            return true;
        }

        if (!ComponentStyleParser.IsValidSimpleIdentifier(rawTarget) ||
            string.IsNullOrWhiteSpace(effectiveAlias) ||
            !ComponentStyleParser.IsValidLibraryAlias(effectiveAlias))
        {
            return false;
        }

        alias = effectiveAlias;
        localName = rawTarget;
        targetKey = alias + "/" + localName;
        return true;
    }

    private static HashSet<(string Key, string Asm)> BuildExistingTargetKeySet(EquatableArray<StyleManifestEntry> entries)
    {
        var set = new HashSet<(string, string)>();
        for (int i = 0; i < entries.Length; i++)
        {
            set.Add((entries[i].TargetKey, entries[i].AssemblyName));
        }

        return set;
    }

    private static void WalkNamespaceTypes(INamespaceSymbol ns, Action<INamedTypeSymbol> visitor, CancellationToken ct)
    {
        foreach (INamedTypeSymbol type in ns.GetTypeMembers())
        {
            ct.ThrowIfCancellationRequested();
            VisitTypeRecursive(type, visitor, ct);
        }

        foreach (INamespaceSymbol childNs in ns.GetNamespaceMembers())
        {
            ct.ThrowIfCancellationRequested();
            WalkNamespaceTypes(childNs, visitor, ct);
        }
    }

    private static void VisitTypeRecursive(INamedTypeSymbol type, Action<INamedTypeSymbol> visitor, CancellationToken ct)
    {
        if (type.IsImplicitlyDeclared)
        {
            return;
        }

        visitor(type);
        foreach (INamedTypeSymbol nested in type.GetTypeMembers())
        {
            ct.ThrowIfCancellationRequested();
            VisitTypeRecursive(nested, visitor, ct);
        }
    }

    private static LspLocation? TryGetAttributeLspLocation(AttributeData attr)
    {
        SyntaxNode? syntax = attr.ApplicationSyntaxReference?.GetSyntax();
        if (syntax is null) return null;
        Location loc = syntax.GetLocation();
        if (!loc.IsInSource || loc.SourceTree is null || string.IsNullOrEmpty(loc.SourceTree.FilePath)) return null;
        FileLinePositionSpan span = loc.GetLineSpan();
        return new LspLocation(
            PositionMapper.FilePathToUri(loc.SourceTree.FilePath),
            new LspRange(
                new LspPosition(span.StartLinePosition.Line, span.StartLinePosition.Character),
                new LspPosition(span.EndLinePosition.Line, span.EndLinePosition.Character)));
    }

    private static LspLocation? TryGetSymbolLspLocation(ISymbol sym)
    {
        foreach (Location loc in sym.Locations)
        {
            if (!loc.IsInSource || loc.SourceTree is null || string.IsNullOrEmpty(loc.SourceTree.FilePath)) continue;
            FileLinePositionSpan span = loc.GetLineSpan();
            return new LspLocation(
                PositionMapper.FilePathToUri(loc.SourceTree.FilePath),
                new LspRange(
                    new LspPosition(span.StartLinePosition.Line, span.StartLinePosition.Character),
                    new LspPosition(span.EndLinePosition.Line, span.EndLinePosition.Character)));
        }

        return null;
    }

    private static string NormalizePathSafe(string path)
    {
        try { return Path.GetFullPath(path); }
        catch { return path; }
    }
}
