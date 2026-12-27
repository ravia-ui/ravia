using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Ravia.Compiler;
using Ravia.Compiler.Emission;
using Ravia.Compiler.Localization;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.LanguageServer.Workspace;

internal sealed class DiscoveredProjectInfo
{
    public required string? ProjectFilePath { get; init; }
    public required string ProjectDirectory { get; init; }
    public required string? RootNamespace { get; init; }
    public required string? PreferredTargetFramework { get; init; }
    public bool IsMultiTargeted { get; init; }
    public required IReadOnlyList<string> SiblingCSharpFiles { get; init; }
    public required IReadOnlyDictionary<string, string> PeerRaviaFilesByComponent { get; init; }
    public required IReadOnlySet<string> ReferencedProjectDirectories { get; init; }
    public bool HasUnresolvedProjectGraph { get; init; }
    public IReadOnlyList<string> ImportsFiles { get; init; } = Array.Empty<string>();
    public EquatableArray<string> GlobalUsings { get; init; }
    public EquatableArray<string> LocalAssets { get; init; }
    public EquatableArray<string> LocalFonts { get; init; }
    public string? PackageId { get; init; }
    public CustomThemeModel CustomTheme { get; init; }
    public IReadOnlyList<string> LocalizationFiles { get; init; } = Array.Empty<string>();
    public LocalizationIdeData LocalizationData { get; init; } = LocalizationIdeData.Empty;
    public ProjectItemMembership? MarkupMembership { get; init; }
}

internal static class ProjectDiscovery
{
    private static readonly ConcurrentDictionary<string, DiscoveredProjectInfo> CacheByProjectDir = new(StylesheetPathComparer.ExactComparer);
    private static readonly ConcurrentDictionary<string, string> DirToProjectDir = new(StylesheetPathComparer.ExactComparer);

    public static DiscoveredProjectInfo DiscoverForFile(string filePath)
    {
        string projectDir = ResolveProjectDirectory(filePath);
        string key = StylesheetPathComparer.NormalizeFullForFileComparison(projectDir);
        if (CacheByProjectDir.TryGetValue(key, out DiscoveredProjectInfo? exact))
        {
            return exact;
        }

        foreach (KeyValuePair<string, DiscoveredProjectInfo> kvp in CacheByProjectDir)
        {
            if (StylesheetPathComparer.DirectoryPathsEqual(kvp.Key, key))
            {
                return kvp.Value;
            }
        }

        return CacheByProjectDir.GetOrAdd(key, _ => DiscoverUncached(projectDir));
    }

    public static string ResolveProjectDirectory(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return Directory.GetCurrentDirectory();
        }

        string full = Path.GetFullPath(filePath!);
        string startDir = Path.GetDirectoryName(full) ?? full;
        string key = StylesheetPathComparer.NormalizeFullForFileComparison(startDir);
        if (DirToProjectDir.TryGetValue(key, out string? exact))
        {
            return exact;
        }

        foreach (KeyValuePair<string, string> kvp in DirToProjectDir)
        {
            if (StylesheetPathComparer.DirectoryPathsEqual(kvp.Key, key))
            {
                return kvp.Value;
            }
        }

        return DirToProjectDir.GetOrAdd(key, _ =>
        {
            string? projectFile = FindOwningCsproj(startDir);
            return projectFile is not null ? (Path.GetDirectoryName(projectFile) ?? startDir) : startDir;
        });
    }

    public static bool IsMsBuildProjectOrImportFile(string? path) =>
        !string.IsNullOrWhiteSpace(path) &&
        (path!.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) ||
         path.EndsWith(".props", StringComparison.OrdinalIgnoreCase) ||
         path.EndsWith(".targets", StringComparison.OrdinalIgnoreCase));

    public static bool IsImportsOrThemeFile(string? path) =>
        !string.IsNullOrWhiteSpace(path) &&
        (RazorParser.IsImportsFilePath(path) ||
         RaviaRazorGenerator.IsThemeCandidateFile(path!) ||
         LocalizationCatalogParser.IsLocalizationFile(path!));

    public static CustomThemeModel GetCustomThemeForFile(string filePath) =>
        DiscoverForFile(filePath).CustomTheme;

    public static RazorDocumentModel MergeImportsForDocument(
        RazorDocumentModel doc,
        DiscoveredProjectInfo info,
        IReadOnlyDictionary<string, string>? openFileTexts = null,
        Func<string, bool>? isImportIncluded = null,
        bool readFromDiskIfMissing = true)
    {
        if (doc.IsImportsFile ||
            (info.ImportsFiles.Count == 0 &&
             info.GlobalUsings.IsEmpty &&
             (openFileTexts is null || openFileTexts.Count == 0)))
        {
            return doc;
        }

        Func<string, bool>? effectiveImportFilter = isImportIncluded;
        if (effectiveImportFilter is null &&
            !string.IsNullOrWhiteSpace(info.ProjectFilePath) &&
            !string.IsNullOrWhiteSpace(info.ProjectDirectory))
        {
            ProjectItemMembership membership = info.MarkupMembership ??
                StylesheetProjectItemFilter.EvaluateMarkupMembership(
                    info.ProjectFilePath,
                    info.ProjectDirectory,
                    throwOnIoError: false);
            if (membership.HasProjectFile)
            {
                effectiveImportFilter = membership.IsIncluded;
            }
        }

        var parsedImports = new List<RazorDocumentModel>(info.ImportsFiles.Count);
        var seenImportKeys = new HashSet<string>(StylesheetPathComparer.ExactComparer);
        for (int i = 0; i < info.ImportsFiles.Count; i++)
        {
            string impPath = info.ImportsFiles[i];
            if (effectiveImportFilter is not null && !effectiveImportFilter(impPath))
            {
                continue;
            }

            string? text = null;
            if (StylesheetPathComparer.TryGetValue(openFileTexts, impPath, out string? openText, out string? matchedKey))
            {
                text = openText;
                if (matchedKey is not null)
                {
                    seenImportKeys.Add(StylesheetPathComparer.NormalizeFullForFileComparison(matchedKey));
                }
            }
            else if (readFromDiskIfMissing && File.Exists(impPath))
            {
                try
                {
                    text = File.ReadAllText(impPath);
                }
                catch
                {
                    // Ignore transient IO failures.
                }
            }

            if (text is not null)
            {
                seenImportKeys.Add(StylesheetPathComparer.NormalizeFullForFileComparison(impPath));
                parsedImports.Add(RazorParser.Parse(impPath, text, info.RootNamespace, info.ProjectDirectory));
            }
        }

        // Also merge any open/in-memory _Imports.ravia files belonging to this project not yet on disk.
        if (openFileTexts is not null)
        {
            foreach (KeyValuePair<string, string> kvp in openFileTexts)
            {
                if (!RazorParser.IsImportsFilePath(kvp.Key))
                {
                    continue;
                }

                string normKey = StylesheetPathComparer.NormalizeFullForFileComparison(kvp.Key);
                if (!seenImportKeys.Add(normKey))
                {
                    continue;
                }

                if (effectiveImportFilter is not null && !effectiveImportFilter(kvp.Key))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(info.ProjectDirectory) &&
                    !ProjectItemMembership.IsWithinDirectory(kvp.Key, info.ProjectDirectory))
                {
                    continue;
                }

                parsedImports.Add(RazorParser.Parse(kvp.Key, kvp.Value, info.RootNamespace, info.ProjectDirectory));
            }
        }

        if (parsedImports.Count == 0 && info.GlobalUsings.IsEmpty)
        {
            return doc;
        }

        return RazorImportsResolver.MergeForDocument(
            doc,
            EquatableArray<RazorDocumentModel>.FromList(parsedImports),
            info.GlobalUsings,
            info.ProjectDirectory);
    }

    public static bool IsGeneratedBuildOutputPath(string? path, string? projectDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string full = Path.GetFullPath(path!);
        string projDir = !string.IsNullOrWhiteSpace(projectDirectory)
            ? Path.GetFullPath(projectDirectory!)
            : ResolveProjectDirectory(full);
        string relative = Path.GetRelativePath(projDir, full);
        if (relative.StartsWith("..", StringComparison.Ordinal))
        {
            return false;
        }

        // Match actual project-root output directories (`<ProjectDir>/obj/...`, `<ProjectDir>/bin/...`),
        // not nested source folders such as `<ProjectDir>/src/bin/State.cs`.
        string[] segments = relative.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 2)
        {
            return false;
        }

        return string.Equals(segments[0], "obj", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(segments[0], "bin", StringComparison.OrdinalIgnoreCase);
    }

    public static void Invalidate(string? filePath = null)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            CacheByProjectDir.Clear();
            DirToProjectDir.Clear();
            XmlDocumentationResolver.InvalidateCache();
            return;
        }

        string full = Path.GetFullPath(filePath);
        if (IsMsBuildProjectOrImportFile(full) && !IsGeneratedBuildOutputPath(full))
        {
            CacheByProjectDir.Clear();
            DirToProjectDir.Clear();
            XmlDocumentationResolver.InvalidateCache();
            return;
        }

        string projectDir = ResolveProjectDirectory(full);
        string key = StylesheetPathComparer.NormalizeFullForFileComparison(projectDir);
        _ = ((IDictionary<string, DiscoveredProjectInfo>)CacheByProjectDir).Remove(key);
        foreach (string cachedKey in CacheByProjectDir.Keys)
        {
            if (StylesheetPathComparer.DirectoryPathsEqual(cachedKey, key))
            {
                _ = ((IDictionary<string, DiscoveredProjectInfo>)CacheByProjectDir).Remove(cachedKey);
            }
        }
    }

    private static DiscoveredProjectInfo DiscoverUncached(string projectDir)
    {
        string? projectFile = FindOwningCsproj(projectDir);
        string resolvedProjectDir = projectFile is not null
            ? (Path.GetDirectoryName(projectFile) ?? projectDir)
            : projectDir;

        (string? rootNs, string? tfm, bool isMultiTargeted) = FallbackMsBuildEvaluator.EvaluateProjectProperties(projectFile, resolvedProjectDir);
        (HashSet<string> referencedDirs, bool hasUnresolvedGraph) = CollectTransitiveReferencedProjectDirs(projectFile);
        (List<string> csFiles, List<string> markupFiles, List<string> l10nFiles) = CollectProjectFilesSinglePass(resolvedProjectDir);
        (EquatableArray<string> globalUsings, EquatableArray<string> localAssets, EquatableArray<string> localFonts, string? packageId) =
            ReadRaviaProjectMetadata(projectFile, resolvedProjectDir);
        CustomThemeModel customTheme = LoadRootCustomTheme(resolvedProjectDir);
        LocalizationIdeData l10nData = LocalizationProjectHelper.BuildFromDisk(projectFile, resolvedProjectDir, rootNs, l10nFiles);

        ProjectItemMembership? markupMembership = projectFile is not null
            ? StylesheetProjectItemFilter.EvaluateMarkupMembership(projectFile, resolvedProjectDir, throwOnIoError: false)
            : null;
        var peerMap = new Dictionary<string, string>(StringComparer.Ordinal);
        var importsFiles = new List<string>(4);
        for (int i = 0; i < markupFiles.Count; i++)
        {
            string p = markupFiles[i];
            if (RazorParser.IsImportsFilePath(p))
            {
                if (markupMembership is null || !markupMembership.HasProjectFile || markupMembership.IsIncluded(p))
                {
                    importsFiles.Add(p);
                }

                continue;
            }

            string stem = Path.GetFileNameWithoutExtension(p);
            if (stem.Length > 0 && !peerMap.ContainsKey(stem))
            {
                peerMap[stem] = p;
            }
        }

        return new DiscoveredProjectInfo
        {
            ProjectFilePath = projectFile,
            ProjectDirectory = resolvedProjectDir,
            RootNamespace = rootNs,
            PreferredTargetFramework = tfm,
            IsMultiTargeted = isMultiTargeted,
            SiblingCSharpFiles = csFiles,
            PeerRaviaFilesByComponent = peerMap,
            ReferencedProjectDirectories = referencedDirs,
            HasUnresolvedProjectGraph = hasUnresolvedGraph,
            ImportsFiles = importsFiles,
            GlobalUsings = globalUsings,
            LocalAssets = localAssets,
            LocalFonts = localFonts,
            PackageId = packageId,
            CustomTheme = customTheme,
            LocalizationFiles = l10nFiles,
            LocalizationData = l10nData,
            MarkupMembership = markupMembership,
        };
    }

    private static (EquatableArray<string> GlobalUsings, EquatableArray<string> LocalAssets, EquatableArray<string> LocalFonts, string? PackageId) ReadRaviaProjectMetadata(
        string? projectFile,
        string projectDir)
    {
        if (string.IsNullOrWhiteSpace(projectFile) || !File.Exists(projectFile))
        {
            return (EquatableArray<string>.Empty, EquatableArray<string>.Empty, EquatableArray<string>.Empty, null);
        }

        var usings = new List<string>();
        var seenUsings = new HashSet<string>(StringComparer.Ordinal);
        var assets = new List<AssetItem>();
        var fonts = new List<string>();
        var seenFonts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? packageId = null;
        string? assemblyName = null;

        try
        {
            XDocument doc = XDocument.Load(projectFile);
            foreach (XElement el in doc.Descendants())
            {
                string local = el.Name.LocalName;
                if (string.Equals(local, "PackageId", StringComparison.Ordinal))
                {
                    string v = el.Value.Trim();
                    if (v.Length > 0 && v.IndexOf("$(", StringComparison.Ordinal) < 0)
                    {
                        packageId = v;
                    }
                }
                else if (string.Equals(local, "AssemblyName", StringComparison.Ordinal))
                {
                    string v = el.Value.Trim();
                    if (v.Length > 0 && v.IndexOf("$(", StringComparison.Ordinal) < 0)
                    {
                        assemblyName = v;
                    }
                }
                else if (string.Equals(local, "RaviaUsing", StringComparison.Ordinal))
                {
                    string? inc = el.Attribute("Include")?.Value?.Trim();
                    if (!string.IsNullOrWhiteSpace(inc) && seenUsings.Add(inc!))
                    {
                        usings.Add(inc!);
                    }
                }
                else if (local is "RaviaAsset" or "RaviaModel") // a model is embedded under its own name, optimized or not
                {
                    ReadAssetItem(el, local, projectDir, assets);
                }
                else if (string.Equals(local, "RaviaFont", StringComparison.Ordinal))
                {
                    string? inc = el.Attribute("Include")?.Value?.Trim();
                    string? family = ReadItemMetadata(el, "Family");
                    if (string.IsNullOrWhiteSpace(family) && !string.IsNullOrWhiteSpace(inc) && inc!.IndexOf('*') < 0 && inc.IndexOf("$(", StringComparison.Ordinal) < 0)
                    {
                        family = Path.GetFileNameWithoutExtension(inc);
                    }

                    if (!string.IsNullOrWhiteSpace(family) && seenFonts.Add(family!))
                    {
                        fonts.Add(family!);
                    }
                }
            }
        }
        catch
        {
            // Ignore malformed .csproj XML while editing.
        }

        List<string> assetNames = [.. assets.Select(static a => a.Name).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        fonts.Sort(StringComparer.OrdinalIgnoreCase);
        string? effectivePkg = packageId ?? assemblyName ?? Path.GetFileNameWithoutExtension(projectFile);
        return (
            EquatableArray<string>.FromList(usings),
            EquatableArray<string>.FromList(assetNames),
            EquatableArray<string>.FromList(fonts),
            effectivePkg);
    }

    private static string? ReadItemMetadata(XElement item, string metadataName)
    {
        string? raw = item.Attribute(metadataName)?.Value;
        if (string.IsNullOrWhiteSpace(raw))
        {
            foreach (XElement child in item.Elements())
            {
                if (string.Equals(child.Name.LocalName, metadataName, StringComparison.Ordinal))
                {
                    raw = child.Value;
                    break;
                }
            }
        }

        string? trimmed = raw?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed!.IndexOf("$(", StringComparison.Ordinal) >= 0)
        {
            return null;
        }

        return trimmed;
    }

    private static string ApplyAssetMetadataTemplate(string template, string baseDir, string fullFilePath)
    {
        if (template.IndexOf("%(", StringComparison.Ordinal) < 0)
        {
            return template;
        }

        string relFromBase = Path.GetRelativePath(baseDir, fullFilePath).Replace('\\', '/');
        int lastSlash = relFromBase.LastIndexOf('/');
        string recursiveDir = lastSlash >= 0 ? relFromBase.Substring(0, lastSlash + 1) : string.Empty;
        string fileNameNoExt = Path.GetFileNameWithoutExtension(fullFilePath);
        string ext = Path.GetExtension(fullFilePath);

        return template
            .Replace("%(RecursiveDir)", recursiveDir, StringComparison.OrdinalIgnoreCase)
            .Replace("%(Filename)", fileNameNoExt, StringComparison.OrdinalIgnoreCase)
            .Replace("%(Extension)", ext, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>One file of an item list: the element's name, the full path with '/', and the name in the app.</summary>
    private readonly record struct AssetItem(string Kind, string Path, string Name);

    /// <summary>Applies one element as MSBuild does: Remove acts on the files so far, Exclude on those of its own Include.</summary>
    private static void ReadAssetItem(XElement el, string kind, string projectDir, List<AssetItem> items)
    {
        Regex[] removed = PathPatterns(el.Attribute("Remove")?.Value, projectDir);
        if (removed.Length != 0) items.RemoveAll(item => item.Kind == kind && MatchesAny(removed, item.Path));

        string? include = el.Attribute("Include")?.Value;
        if (string.IsNullOrWhiteSpace(include)) return;
        string? template = ReadItemMetadata(el, "LogicalName") ?? ReadItemMetadata(el, "Link");
        Regex[] excluded = PathPatterns(el.Attribute("Exclude")?.Value, projectDir);
        ExpandAssetInclude(include!, projectDir, template, (path, name) =>
        {
            path = path.Replace('\\', '/');
            if (name.Length > 0 && !MatchesAny(excluded, path)) items.Add(new AssetItem(kind, path, name));
        });
    }

    private static bool MatchesAny(Regex[] patterns, string path)
    {
        foreach (Regex pattern in patterns)
        {
            if (pattern.IsMatch(path)) return true;
        }

        return false;
    }

    /// <summary>The patterns of an Exclude or Remove. One with a property is left out, because its value is not known here.</summary>
    private static Regex[] PathPatterns(string? patterns, string projectDir) =>
    [
        .. (patterns ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(static part => part.IndexOf("$(", StringComparison.Ordinal) < 0)
            .Select(part =>
            {
                string full = Path.GetFullPath(Path.Combine(projectDir, part.Replace('\\', '/'))).Replace('\\', '/');
                string text = Regex.Escape(full).Replace(@"\*\*/", "(?:.*/)?", StringComparison.Ordinal).Replace(@"\*\*", ".*", StringComparison.Ordinal)
                    .Replace(@"\*", "[^/]*", StringComparison.Ordinal).Replace(@"\?", "[^/]", StringComparison.Ordinal);
                return new Regex($"^{text}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            }),
    ];

    private static void ExpandAssetInclude(
        string include,
        string projectDir,
        string? overrideTemplate,
        Action<string, string> add)
    {
        string optimizedModels = Path.GetFullPath(Path.Combine(projectDir, "obj", "ravia-models")) + Path.DirectorySeparatorChar;
        foreach (string rawPart in include.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (rawPart.IndexOf("$(", StringComparison.Ordinal) >= 0)
            {
                continue;
            }

            if (rawPart.IndexOf('*') < 0)
            {
                string fullPath = Path.GetFullPath(Path.Combine(projectDir, rawPart.Replace('\\', '/')));
                string candidate = overrideTemplate is null ? rawPart : ApplyAssetMetadataTemplate(overrideTemplate, projectDir, fullPath);
                add(fullPath, RazorCodeEmitter.NormalizeAssetPath(candidate));
                continue;
            }

            string normalizedPattern = rawPart.Replace('\\', '/');
            int starIdx = normalizedPattern.IndexOf('*');
            int slashBefore = normalizedPattern.LastIndexOf('/', starIdx);
            string baseRel = slashBefore >= 0 ? normalizedPattern.Substring(0, slashBefore) : string.Empty;
            string searchDir = string.IsNullOrEmpty(baseRel)
                ? projectDir
                : Path.Combine(projectDir, baseRel.Replace('/', Path.DirectorySeparatorChar));
            string declaredBaseDir = ProjectItemMembership.NormalizeFullPath(searchDir);
            if (!Directory.Exists(declaredBaseDir) || ProjectItemMembership.IsReparsePointOrSymlink(declaredBaseDir))
            {
                continue;
            }

            string canonicalBaseDir = ProjectItemMembership.ResolveCanonicalPath(declaredBaseDir);
            string filePattern = Path.GetFileName(normalizedPattern);
            if (string.IsNullOrWhiteSpace(filePattern) || filePattern == "**")
            {
                filePattern = "*";
            }

            bool recurse = normalizedPattern.Contains("**", StringComparison.Ordinal);
            var visitedDirs = new HashSet<string>(StringComparer.Ordinal) { canonicalBaseDir };
            var dirStack = new Stack<string>();
            dirStack.Push(declaredBaseDir);

            while (dirStack.Count > 0)
            {
                string curDir = dirStack.Pop();
                try
                {
                    foreach (string file in Directory.EnumerateFiles(curDir, filePattern, SearchOption.TopDirectoryOnly))
                    {
                        if (ProjectItemMembership.IsReparsePointOrSymlink(file) &&
                            !ProjectItemMembership.IsWithinDirectory(ProjectItemMembership.ResolveCanonicalPath(file), canonicalBaseDir))
                        {
                            continue;
                        }

                        // Ravia.Three.Addons.targets takes its own output out of every pattern.
                        string matched = Path.GetFullPath(file);
                        if (matched.StartsWith(optimizedModels, StringComparison.Ordinal)) continue;
                        string candidate = overrideTemplate is not null
                            ? ApplyAssetMetadataTemplate(overrideTemplate, declaredBaseDir, matched)
                            : Path.GetRelativePath(projectDir, matched);
                        add(matched, RazorCodeEmitter.NormalizeAssetPath(candidate));
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
                {
                    // Skip unreadable files in this directory; continue discovering remaining siblings.
                }

                if (!recurse)
                {
                    continue;
                }

                try
                {
                    foreach (string sub in Directory.EnumerateDirectories(curDir))
                    {
                        if (ProjectItemMembership.IsReparsePointOrSymlink(sub))
                        {
                            continue;
                        }

                        string canonicalSub = ProjectItemMembership.ResolveCanonicalPath(sub);
                        if (!ProjectItemMembership.IsWithinDirectory(canonicalSub, canonicalBaseDir) ||
                            !visitedDirs.Add(canonicalSub))
                        {
                            continue;
                        }

                        dirStack.Push(sub);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
                {
                    // Skip unreadable subdirectories; continue discovering remaining siblings.
                }
            }
        }
    }

    private static CustomThemeModel LoadRootCustomTheme(string projectDir)
    {
        if (string.IsNullOrWhiteSpace(projectDir) || !Directory.Exists(projectDir))
        {
            return CustomThemeModel.Empty;
        }

        var files = new List<ThemeSourceFile>(2);
        string jsonPath = Path.Combine(projectDir, "ravia.theme.json");
        if (File.Exists(jsonPath))
        {
            try
            {
                files.Add(new ThemeSourceFile(jsonPath, File.ReadAllText(jsonPath), isCss: false));
            }
            catch
            {
                // Ignore transient IO errors.
            }
        }

        string cssPath = Path.Combine(projectDir, "ravia.theme.css");
        if (File.Exists(cssPath))
        {
            try
            {
                files.Add(new ThemeSourceFile(cssPath, File.ReadAllText(cssPath), isCss: true));
            }
            catch
            {
                // Ignore transient IO errors.
            }
        }

        return files.Count == 0
            ? CustomThemeModel.Empty
            : CustomThemeParser.Parse(EquatableArray<ThemeSourceFile>.FromList(files));
    }

    private static (HashSet<string> Dirs, bool HasUnresolvedGraph) CollectTransitiveReferencedProjectDirs(string? rootProjectFile)
    {
        var dirs = new HashSet<string>(StylesheetPathComparer.ExactComparer);
        bool hasUnresolved = false;
        if (rootProjectFile is null || !File.Exists(rootProjectFile))
        {
            return (dirs, false);
        }

        var visitedProjects = new HashSet<string>(StylesheetPathComparer.ExactComparer) { Path.GetFullPath(rootProjectFile) };
        var queue = new Queue<string>();
        queue.Enqueue(Path.GetFullPath(rootProjectFile));

        while (queue.Count > 0)
        {
            string currentProj = queue.Dequeue();
            string? currentDir = Path.GetDirectoryName(currentProj);
            if (currentDir is null)
            {
                continue;
            }

            try
            {
                if (HasImplicitImportContributingReferences(currentDir))
                {
                    hasUnresolved = true;
                }

                XDocument doc = XDocument.Load(currentProj);
                if (doc.Descendants().Any(e => e.Name.LocalName == "Import"))
                {
                    hasUnresolved = true;
                }

                foreach (XElement pr in doc.Descendants().Where(e => e.Name.LocalName == "ProjectReference"))
                {
                    string? include = pr.Attribute("Include")?.Value?.Trim();
                    if (string.IsNullOrWhiteSpace(include))
                    {
                        continue;
                    }

                    if (include!.IndexOf("$(", StringComparison.Ordinal) >= 0 ||
                        include.IndexOf("@(", StringComparison.Ordinal) >= 0)
                    {
                        hasUnresolved = true;
                        continue;
                    }

                    string normalizedInclude = include.Replace('\\', Path.DirectorySeparatorChar);
                    string refPath = Path.GetFullPath(Path.Combine(currentDir, normalizedInclude));
                    string? refDir = Path.GetDirectoryName(refPath);
                    if (!string.IsNullOrEmpty(refDir))
                    {
                        dirs.Add(refDir!);
                    }

                    if (!File.Exists(refPath))
                    {
                        hasUnresolved = true;
                        continue;
                    }

                    if (visitedProjects.Add(refPath))
                    {
                        queue.Enqueue(refPath);
                    }
                }
            }
            catch
            {
                hasUnresolved = true;
            }
        }

        return (dirs, hasUnresolved);
    }

    private static bool HasImplicitImportContributingReferences(string startDir)
    {
        foreach (string implicitName in new[] { "Directory.Build.props", "Directory.Build.targets" })
        {
            string? dir = startDir;
            while (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                string candidate = Path.Combine(dir, implicitName);
                if (File.Exists(candidate))
                {
                    try
                    {
                        XDocument doc = XDocument.Load(candidate);
                        if (doc.Descendants().Any(e => e.Name.LocalName is "ProjectReference" or "Import"))
                        {
                            return true;
                        }
                    }
                    catch
                    {
                        return true;
                    }

                    // MSBuild stops at the nearest Directory.Build.props/.targets unless it explicitly imports another.
                    break;
                }

                dir = Directory.GetParent(dir)?.FullName;
            }
        }

        return false;
    }

    public static string? FindOwningCsproj(string? startDirectory)
    {
        string? dir = startDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (Directory.Exists(dir))
            {
                string[] matches = Directory.GetFiles(dir, "*.csproj", SearchOption.TopDirectoryOnly);
                if (matches.Length > 0)
                {
                    Array.Sort(matches, StringComparer.Ordinal);
                    return matches[0];
                }
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        return null;
    }

    public static string? SelectPreferredTargetFramework(string? singleTfm, string? multiTfms)
    {
        if (!string.IsNullOrWhiteSpace(singleTfm))
        {
            return singleTfm!.Trim();
        }

        if (string.IsNullOrWhiteSpace(multiTfms))
        {
            return null;
        }

        string[] tfms = multiTfms!.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        // Prefer desktop/shared `net11.0` (or plain `netX.0` without mobile platform suffix) first.
        for (int i = 0; i < tfms.Length; i++)
        {
            if (string.Equals(tfms[i], "net11.0", StringComparison.OrdinalIgnoreCase))
            {
                return tfms[i];
            }
        }

        for (int i = 0; i < tfms.Length; i++)
        {
            if (tfms[i].IndexOf('-') < 0)
            {
                return tfms[i];
            }
        }

        return tfms.Length > 0 ? tfms[0] : null;
    }

    private static (List<string> CSharpFiles, List<string> MarkupFiles, List<string> LocalizationFiles) CollectProjectFilesSinglePass(string projectDir)
    {
        var csFiles = new List<string>();
        var markupFiles = new List<string>();
        var l10nFiles = new List<string>();
        if (!Directory.Exists(projectDir))
        {
            return (csFiles, markupFiles, l10nFiles);
        }

        string normRoot = ProjectItemMembership.NormalizeFullPath(projectDir);
        string canonicalRoot = ProjectItemMembership.ResolveCanonicalPath(normRoot);
        var visitedCanonicalDirs = new HashSet<string>(StringComparer.Ordinal) { canonicalRoot };

        var stack = new Stack<string>();
        stack.Push(normRoot);
        while (stack.Count > 0)
        {
            string dir = stack.Pop();
            try
            {
                foreach (string file in Directory.EnumerateFiles(dir))
                {
                    if (ProjectItemMembership.IsReparsePointOrSymlink(file) &&
                        !ProjectItemMembership.IsWithinDirectory(ProjectItemMembership.ResolveCanonicalPath(file), canonicalRoot))
                    {
                        continue;
                    }

                    if (file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                    {
                        csFiles.Add(file);
                    }
                    else if (RaviaRazorGenerator.IsRaviaMarkupFile(file))
                    {
                        markupFiles.Add(file);
                    }
                    else if (LocalizationCatalogParser.IsLocalizationFile(file))
                    {
                        l10nFiles.Add(file);
                    }
                }

                bool isProjectBoundary = StylesheetPathComparer.DirectoryPathsEqual(dir, normRoot) ||
                    Directory.EnumerateFiles(dir, "*.csproj", SearchOption.TopDirectoryOnly).Any();
                foreach (string sub in Directory.EnumerateDirectories(dir))
                {
                    string name = Path.GetFileName(sub);
                    if (name.StartsWith(".", StringComparison.Ordinal) ||
                        (isProjectBoundary &&
                         (string.Equals(name, "bin", StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(name, "obj", StringComparison.OrdinalIgnoreCase))))
                    {
                        continue;
                    }

                    // Never traverse symlinked/junctioned directories or escape project-root containment.
                    if (ProjectItemMembership.IsReparsePointOrSymlink(sub))
                    {
                        continue;
                    }

                    string canonicalSub = ProjectItemMembership.ResolveCanonicalPath(sub);
                    if (!ProjectItemMembership.IsWithinDirectory(canonicalSub, canonicalRoot) ||
                        !visitedCanonicalDirs.Add(canonicalSub))
                    {
                        continue;
                    }

                    stack.Push(sub);
                }
            }
            catch
            {
                // Ignore transient IO/permission errors while enumerating workspace folders.
            }
        }

        csFiles.Sort(StringComparer.Ordinal);
        markupFiles.Sort(StringComparer.Ordinal);
        l10nFiles.Sort(StringComparer.Ordinal);
        return (csFiles, markupFiles, l10nFiles);
    }
}
