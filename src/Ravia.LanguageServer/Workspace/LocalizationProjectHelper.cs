using System.Xml.Linq;
using Ravia.Compiler.Localization;
using Ravia.Compiler.Parsing;
using Ravia.LanguageServer.Protocol;

namespace Ravia.LanguageServer.Workspace;

internal sealed class LocalizationIdeData
{
    public static readonly LocalizationIdeData Empty = new(
        Array.Empty<(string HintName, string SourceCode)>(),
        new Dictionary<(string TypeFullName, string MemberName), LspLocation>(),
        EquatableArray<string>.Empty);

    public IReadOnlyList<(string HintName, string SourceCode)> EmittedSources { get; }
    public IReadOnlyDictionary<(string TypeFullName, string MemberName), LspLocation> KeyLocations { get; }
    public EquatableArray<string> GeneratedCatalogFqns { get; }

    public LocalizationIdeData(
        IReadOnlyList<(string HintName, string SourceCode)> emittedSources,
        IReadOnlyDictionary<(string TypeFullName, string MemberName), LspLocation> keyLocations,
        EquatableArray<string> generatedCatalogFqns)
    {
        EmittedSources = emittedSources;
        KeyLocations = keyLocations;
        GeneratedCatalogFqns = generatedCatalogFqns;
    }
}

/// <summary>
/// Discovers <c>.arb</c> and <c>.ravia.l10n.json</c> catalogs for <c>Ravia.LanguageServer</c>,
/// emits in-memory catalog syntax trees for <see cref="DirectCompilationWorkspace"/>, and maps
/// generated member symbols to exact 0-based UTF-16 <see cref="LspLocation"/>s in template catalog files.
/// </summary>
internal static class LocalizationProjectHelper
{
    public static LocalizationIdeData BuildFromDisk(
        string? projectFile,
        string projectDir,
        string? rootNamespace,
        IReadOnlyList<string> discoveredFiles)
    {
        (LocalizationGlobalOptions globalOpts, bool enableDefaults, Dictionary<string, LocalizationFileOptions> itemOverrides, List<string> explicitIncludes) =
            ReadCsprojLocalizationConfig(projectFile, projectDir, rootNamespace);

        var filePaths = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < explicitIncludes.Count; i++)
        {
            string full = Path.GetFullPath(explicitIncludes[i]);
            if (File.Exists(full) && LocalizationCatalogParser.IsLocalizationFile(full) && seen.Add(full))
            {
                filePaths.Add(full);
            }
        }

        if (enableDefaults)
        {
            for (int i = 0; i < discoveredFiles.Count; i++)
            {
                string full = Path.GetFullPath(discoveredFiles[i]);
                if (File.Exists(full) && seen.Add(full))
                {
                    filePaths.Add(full);
                }
            }
        }

        if (filePaths.Count == 0)
        {
            return LocalizationIdeData.Empty;
        }

        var sources = new List<LocalizationSourceFile>(filePaths.Count);
        var textByPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < filePaths.Count; i++)
        {
            string path = filePaths[i];
            try
            {
                string content = File.ReadAllText(path);
                textByPath[path] = content;
                LocalizationFileOptions fileOpts = itemOverrides.TryGetValue(path, out LocalizationFileOptions ov)
                    ? ov
                    : default;
                sources.Add(new LocalizationSourceFile(path, content, fileOpts));
            }
            catch
            {
                // Ignore transient IO failures during IDE editing.
            }
        }

        return BuildCore(sources, textByPath, globalOpts);
    }

    public static LocalizationIdeData BuildFromInMemory(
        IReadOnlyDictionary<string, string> inMemoryFiles,
        LocalizationGlobalOptions globalOptions)
    {
        if (inMemoryFiles.Count == 0)
        {
            return LocalizationIdeData.Empty;
        }

        var sources = new List<LocalizationSourceFile>(inMemoryFiles.Count);
        var textByPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, string> kvp in inMemoryFiles)
        {
            if (LocalizationCatalogParser.IsLocalizationFile(kvp.Key))
            {
                sources.Add(new LocalizationSourceFile(kvp.Key, kvp.Value, default));
                textByPath[kvp.Key] = kvp.Value;
            }
        }

        return BuildCore(sources, textByPath, globalOptions);
    }

    private static LocalizationIdeData BuildCore(
        List<LocalizationSourceFile> sources,
        Dictionary<string, string> textByPath,
        LocalizationGlobalOptions globalOpts)
    {
        if (sources.Count == 0)
        {
            return LocalizationIdeData.Empty;
        }

        LocalizationParseResult parsed = LocalizationCatalogParser.Parse(
            EquatableArray<LocalizationSourceFile>.FromList(sources),
            globalOpts);
        if (parsed.Catalogs.IsEmpty)
        {
            return LocalizationIdeData.Empty;
        }

        var emitted = new List<(string HintName, string SourceCode)>(parsed.Catalogs.Length);
        var keyLocations = new Dictionary<(string TypeFullName, string MemberName), LspLocation>();
        var mapperCache = new Dictionary<string, PositionMapper>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < parsed.Catalogs.Length; i++)
        {
            ResolvedLocalizationCatalog catalog = parsed.Catalogs[i];
            emitted.Add((catalog.HintName, LocalizationCodeEmitter.Emit(catalog)));

            string catalogFullName = catalog.FullTypeName;
            for (int m = 0; m < catalog.Messages.Length; m++)
            {
                ResolvedMessageEntry msg = catalog.Messages[m];
                if (!mapperCache.TryGetValue(msg.TemplateFilePath, out PositionMapper? mapper) || mapper is null)
                {
                    string rawText = textByPath.TryGetValue(msg.TemplateFilePath, out string? t) && t is not null
                        ? t
                        : string.Empty;
                    mapper = new PositionMapper(rawText);
                    mapperCache[msg.TemplateFilePath] = mapper;
                }

                LspRange range = mapper.GetRange(msg.TemplateKeySpan);
                keyLocations[(catalogFullName, msg.MemberName)] = new LspLocation(
                    PositionMapper.FilePathToUri(msg.TemplateFilePath),
                    range);
            }
        }

        return new LocalizationIdeData(emitted, keyLocations, parsed.GetCatalogFullTypeNames());
    }

    private static (
        LocalizationGlobalOptions GlobalOptions,
        bool EnableDefaults,
        Dictionary<string, LocalizationFileOptions> Overrides,
        List<string> ExplicitIncludes) ReadCsprojLocalizationConfig(
        string? projectFile,
        string projectDir,
        string? rootNamespace)
    {
        string? defaultLocale = null;
        string? className = null;
        string? l10nNs = null;
        bool enableDefaults = true;
        var overrides = new Dictionary<string, LocalizationFileOptions>(StringComparer.OrdinalIgnoreCase);
        var explicitIncludes = new List<string>();

        if (!string.IsNullOrWhiteSpace(projectFile) && File.Exists(projectFile))
        {
            try
            {
                XDocument doc = XDocument.Load(projectFile);
                foreach (XElement el in doc.Descendants())
                {
                    string local = el.Name.LocalName;
                    if (string.Equals(local, "RaviaLocalizationDefaultLocale", StringComparison.Ordinal))
                    {
                        defaultLocale = ReadNonExpr(el.Value);
                    }
                    else if (string.Equals(local, "RaviaLocalizationClassName", StringComparison.Ordinal))
                    {
                        className = ReadNonExpr(el.Value);
                    }
                    else if (string.Equals(local, "RaviaLocalizationNamespace", StringComparison.Ordinal))
                    {
                        l10nNs = ReadNonExpr(el.Value);
                    }
                    else if (string.Equals(local, "EnableDefaultRaviaLocalizationItems", StringComparison.Ordinal))
                    {
                        if (string.Equals(el.Value.Trim(), "false", StringComparison.OrdinalIgnoreCase))
                        {
                            enableDefaults = false;
                        }
                    }
                    else if (string.Equals(local, "RaviaLocalization", StringComparison.Ordinal))
                    {
                        string? inc = el.Attribute("Include")?.Value?.Trim();
                        string? upd = el.Attribute("Update")?.Value?.Trim();
                        string? spec = !string.IsNullOrWhiteSpace(inc) ? inc : upd;
                        if (string.IsNullOrWhiteSpace(spec) || spec!.IndexOf("$(", StringComparison.Ordinal) >= 0)
                        {
                            continue;
                        }

                        var opts = new LocalizationFileOptions(
                            ReadItemAttrOrChild(el, "ClassName"),
                            ReadItemAttrOrChild(el, "Namespace"),
                            ReadItemAttrOrChild(el, "Locale"),
                            string.Equals(ReadItemAttrOrChild(el, "IsTemplate"), "true", StringComparison.OrdinalIgnoreCase));

                        foreach (string matched in ExpandProjectGlob(projectDir, spec!))
                        {
                            string full = Path.GetFullPath(matched);
                            overrides[full] = opts;
                            if (!string.IsNullOrWhiteSpace(inc))
                            {
                                explicitIncludes.Add(full);
                            }
                        }
                    }
                }
            }
            catch
            {
                // Ignore malformed .csproj XML while editing.
            }
        }

        return (
            new LocalizationGlobalOptions(rootNamespace, defaultLocale, className, l10nNs),
            enableDefaults,
            overrides,
            explicitIncludes);
    }

    private static IEnumerable<string> ExpandProjectGlob(string projectDir, string spec)
    {
        foreach (string part in spec.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.IndexOf('*') < 0)
            {
                yield return Path.Combine(projectDir, part.Replace('/', Path.DirectorySeparatorChar));
                continue;
            }

            string normalized = part.Replace('\\', '/');
            int starIdx = normalized.IndexOf('*');
            int slashBefore = normalized.LastIndexOf('/', starIdx);
            string baseRel = slashBefore >= 0 ? normalized.Substring(0, slashBefore) : string.Empty;
            string searchDir = string.IsNullOrEmpty(baseRel)
                ? projectDir
                : Path.Combine(projectDir, baseRel.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(searchDir))
            {
                continue;
            }

            string pattern = Path.GetFileName(normalized);
            if (string.IsNullOrWhiteSpace(pattern) || pattern == "**")
            {
                pattern = "*";
            }

            SearchOption searchOpt = normalized.Contains("**", StringComparison.Ordinal)
                ? SearchOption.AllDirectories
                : SearchOption.TopDirectoryOnly;

            IEnumerable<string> matches;
            try
            {
                matches = Directory.EnumerateFiles(searchDir, pattern, searchOpt).ToList();
            }
            catch
            {
                continue;
            }

            foreach (string m in matches)
            {
                yield return m;
            }
        }
    }

    private static string? ReadNonExpr(string? raw)
    {
        string? trimmed = raw?.Trim();
        return string.IsNullOrEmpty(trimmed) || trimmed!.IndexOf("$(", StringComparison.Ordinal) >= 0
            ? null
            : trimmed;
    }

    private static string? ReadItemAttrOrChild(XElement item, string name)
    {
        string? val = item.Attribute(name)?.Value;
        if (string.IsNullOrWhiteSpace(val))
        {
            foreach (XElement child in item.Elements())
            {
                if (string.Equals(child.Name.LocalName, name, StringComparison.Ordinal))
                {
                    val = child.Value;
                    break;
                }
            }
        }

        return ReadNonExpr(val);
    }
}
