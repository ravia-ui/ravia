using System.Globalization;
using Ravia.Compiler.Emission;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;
using Ravia.LanguageServer.Protocol;

namespace Ravia.LanguageServer.Workspace;

internal static partial class StylesheetProjectHelper
{
    internal static void ScanThemeDeclarations(string filePath, string text, List<ThemeTokenDeclSpan> output)
    {
        int i = 0;
        int len = text.Length;
        while (i < len)
        {
            if (text[i] == '/' && i + 1 < len && text[i + 1] == '*')
            {
                i = SkipBlockComment(text, i);
                continue;
            }

            if (text[i] == '@' && StartsWithWord(text, i, "@theme"))
            {
                int pos = i + "@theme".Length;
                SkipWhitespaceAndComments(text, ref pos);
                bool isDark = false;
                if (StartsWithWord(text, pos, "dark"))
                {
                    isDark = true;
                    pos += "dark".Length;
                    SkipWhitespaceAndComments(text, ref pos);
                }

                if (pos < len && text[pos] == '{')
                {
                    pos++;
                    ScanThemeBlockBody(filePath, text, ref pos, isDark, output);
                    i = pos;
                    continue;
                }
            }

            i++;
        }
    }

    private static void ScanThemeBlockBody(
        string filePath,
        string text,
        ref int pos,
        bool isDark,
        List<ThemeTokenDeclSpan> output)
    {
        int len = text.Length;
        while (pos < len)
        {
            SkipWhitespaceAndComments(text, ref pos);
            if (pos >= len) break;
            if (text[pos] == '}')
            {
                pos++;
                return;
            }

            if (text[pos] == '-' && pos + 1 < len && text[pos + 1] == '-')
            {
                int nameStart = pos;
                while (pos < len && text[pos] != ':' && text[pos] != ';' && text[pos] != '}' && !char.IsWhiteSpace(text[pos]))
                {
                    pos++;
                }

                int nameEnd = pos;
                string cssName = text.Substring(nameStart, nameEnd - nameStart);
                SkipWhitespaceAndComments(text, ref pos);
                if (pos < len && text[pos] == ':')
                {
                    pos++;
                    SkipWhitespaceAndComments(text, ref pos);
                    int valStart = pos;
                    while (pos < len && text[pos] != ';' && text[pos] != '}')
                    {
                        if (text[pos] == '/' && pos + 1 < len && text[pos + 1] == '*')
                        {
                            pos = SkipBlockComment(text, pos);
                            continue;
                        }

                        pos++;
                    }

                    int valEnd = pos;
                    while (valEnd > valStart && char.IsWhiteSpace(text[valEnd - 1]))
                    {
                        valEnd--;
                    }

                    if (StylePropertySchema.TryClassifyThemeToken(cssName, out ThemeTokenKind kind, out string tokName))
                    {
                        output.Add(new ThemeTokenDeclSpan(
                            filePath,
                            cssName,
                            kind,
                            tokName,
                            isDark,
                            new SourceSpan(nameStart, nameEnd - nameStart, 1, 1),
                            new SourceSpan(valStart, Math.Max(0, valEnd - valStart), 1, 1),
                            text.Substring(valStart, Math.Max(0, valEnd - valStart))));
                    }

                    if (pos < len && text[pos] == ';')
                    {
                        pos++;
                    }

                    continue;
                }
            }

            pos++;
        }
    }

    internal static void ScanScopeDeclarations(string filePath, string systemName, string text, List<ScopeDeclSpan> output)
    {
        int i = 0;
        int len = text.Length;
        while (i < len)
        {
            if (text[i] == '/' && i + 1 < len && text[i + 1] == '*')
            {
                i = SkipBlockComment(text, i);
                continue;
            }

            if (text[i] == '@' && StartsWithWord(text, i, "@scope"))
            {
                int pos = i + "@scope".Length;
                SkipWhitespaceAndComments(text, ref pos);
                int nameStart = pos;
                while (pos < len && (char.IsLetterOrDigit(text[pos]) || text[pos] == '-' || text[pos] == '_'))
                {
                    pos++;
                }

                if (pos > nameStart)
                {
                    string name = text.Substring(nameStart, pos - nameStart);
                    output.Add(new ScopeDeclSpan(
                        filePath,
                        systemName,
                        name,
                        new SourceSpan(nameStart, pos - nameStart, 1, 1)));
                }

                i = pos;
                continue;
            }

            i++;
        }
    }

    private readonly record struct IndexedSystemInfo(
        string MemberName,
        string NormalizedName,
        bool IsImplicitDefault,
        ResolvedStyleSystem System);

    private static Dictionary<(string TypeFullName, string MemberName), List<LspLocation>> BuildGeneratedSymbolLocations(
        string? rootNamespace,
        CustomThemeModel customTheme,
        List<ThemeSourceFile> themeFiles,
        ResolvedStylesheetCatalog catalog,
        StyleManifestTable manifestTable,
        List<StylesheetSourceFile> sourceFiles,
        Dictionary<string, ParsedStylesheetDocument> parsedByPath,
        Dictionary<string, TargetSourceInfo> sourceTargetsByKey,
        List<ThemeTokenDeclSpan> themeTokenDecls,
        List<ScopeDeclSpan> scopeDecls)
    {
        var map = new Dictionary<(string TypeFullName, string MemberName), List<LspLocation>>();
        string ns = string.IsNullOrWhiteSpace(rootNamespace) ? "Ravia.Generated" : rootNamespace!.Trim();
        var mapperCache = new Dictionary<string, PositionMapper>(StylesheetPathComparer.ExactComparer);

        PositionMapper GetMapper(string path, string? fallbackText = null)
        {
            if (mapperCache.TryGetValue(path, out PositionMapper? m)) return m;
            string text = fallbackText ?? string.Empty;
            if (text.Length == 0)
            {
                for (int i = 0; i < themeFiles.Count; i++)
                {
                    if (StylesheetPathComparer.FilePathsEqual(themeFiles[i].Path, path))
                    {
                        text = themeFiles[i].Content;
                        break;
                    }
                }
            }

            if (text.Length == 0)
            {
                for (int i = 0; i < sourceFiles.Count; i++)
                {
                    if (StylesheetPathComparer.FilePathsEqual(sourceFiles[i].Path, path))
                    {
                        text = sourceFiles[i].Content;
                        break;
                    }
                }
            }

            if (text.Length == 0 && File.Exists(path))
            {
                try { text = File.ReadAllText(path); } catch { }
            }

            m = new PositionMapper(text);
            mapperCache[path] = m;
            return m;
        }

        void AddLoc(string typeFullName, string memberName, LspLocation loc)
        {
            var key = (typeFullName, memberName);
            if (!map.TryGetValue(key, out List<LspLocation>? list))
            {
                list = new List<LspLocation>(2);
                map[key] = list;
            }

            if (!list.Contains(loc))
            {
                list.Add(loc);
            }
        }

        // DesignSystems.<System> & RaviaStyleProviders.<System>/Create<System> -> Styles/<System>.ravia.css
        // Mirror ComponentStyleEmitter.BuildOrderedSystemList exact reserved-name collision resolution.
        List<IndexedSystemInfo> orderedSystems = BuildOrderedIndexedSystems(catalog);
        for (int i = 0; i < orderedSystems.Count; i++)
        {
            IndexedSystemInfo sys = orderedSystems[i];
            if (sys.IsImplicitDefault || string.IsNullOrEmpty(sys.System.FilePath))
            {
                continue;
            }

            var loc = new LspLocation(
                PositionMapper.FilePathToUri(sys.System.FilePath),
                new LspRange(new LspPosition(0, 0), new LspPosition(0, 0)));
            AddLoc(ns + ".DesignSystems", sys.MemberName, loc);
            AddLoc(ns + ".RaviaStyleProviders", sys.MemberName, loc);
            AddLoc(ns + ".RaviaStyleProviders", "Create" + sys.MemberName, loc);
        }

        // RaviaStyleClasses.<Class> -> .<class> blocks across systems
        var usedClassNames = new HashSet<string>(StringComparer.Ordinal) { "RaviaStyleClasses", "Equals", "ReferenceEquals", "GetHashCode", "GetType", "ToString" };
        for (int i = 0; i < catalog.PublicClassNames.Length; i++)
        {
            string clsName = catalog.PublicClassNames[i];
            string prop = ComponentStyleEmitter.ToUniquePascalIdentifier(clsName, "Class", usedClassNames);
            foreach (KeyValuePair<string, ParsedStylesheetDocument> kvp in parsedByPath)
            {
                PositionMapper mapper = GetMapper(kvp.Key);
                for (int b = 0; b < kvp.Value.Blocks.Length; b++)
                {
                    ParsedStyleBlock blk = kvp.Value.Blocks[b];
                    if (blk.Kind == ParsedStyleRuleKind.ClassHelper && string.Equals(blk.Name, clsName, StringComparison.Ordinal))
                    {
                        AddLoc(ns + ".RaviaStyleClasses", prop, new LspLocation(PositionMapper.FilePathToUri(kvp.Key), mapper.GetRange(blk.Span)));
                    }
                }
            }
        }

        // RaviaStyleVariants.<Variant> -> Target.<variant> blocks across systems
        var usedVarNames = new HashSet<string>(StringComparer.Ordinal) { "RaviaStyleVariants", "Equals", "ReferenceEquals", "GetHashCode", "GetType", "ToString" };
        for (int i = 0; i < catalog.PublicVariantNames.Length; i++)
        {
            string vName = catalog.PublicVariantNames[i];
            string prop = ComponentStyleEmitter.ToUniquePascalIdentifier(vName, "Variant", usedVarNames);
            foreach (KeyValuePair<string, ParsedStylesheetDocument> kvp in parsedByPath)
            {
                PositionMapper mapper = GetMapper(kvp.Key);
                for (int b = 0; b < kvp.Value.Blocks.Length; b++)
                {
                    ParsedStyleBlock blk = kvp.Value.Blocks[b];
                    if (string.Equals(blk.VariantName, vName, StringComparison.Ordinal))
                    {
                        AddLoc(ns + ".RaviaStyleVariants", prop, new LspLocation(PositionMapper.FilePathToUri(kvp.Key), mapper.GetRange(blk.Span)));
                    }
                }
            }
        }

        // RaviaStyleScopes.<Scope> -> @scope <scope> headers across systems
        var usedScopeNames = new HashSet<string>(StringComparer.Ordinal) { "RaviaStyleScopes", "Equals", "ReferenceEquals", "GetHashCode", "GetType", "ToString" };
        for (int i = 0; i < catalog.PublicScopeNames.Length; i++)
        {
            string scName = catalog.PublicScopeNames[i];
            string prop = ComponentStyleEmitter.ToUniquePascalIdentifier(scName, "Scope", usedScopeNames);
            for (int d = 0; d < scopeDecls.Count; d++)
            {
                if (string.Equals(scopeDecls[d].ScopeName, scName, StringComparison.Ordinal))
                {
                    PositionMapper mapper = GetMapper(scopeDecls[d].FilePath);
                    AddLoc(ns + ".RaviaStyleScopes", prop, new LspLocation(PositionMapper.FilePathToUri(scopeDecls[d].FilePath), mapper.GetRange(scopeDecls[d].NameSpan)));
                }
            }
        }

        // RaviaStyleTargets & RaviaStyleParts -> source C# declarations (when source-available)
        ComponentStyleEmitter.CollectEmittedSelectorSets(manifestTable, catalog, out HashSet<string> prims, out Dictionary<string, (string Alias, string LocalName)> nonPrims, out HashSet<string> parts);
        List<(string PropName, string TargetKey, ulong Hash)> targetMembers = ComponentStyleEmitter.ComputeEmittedTargetMembers(prims, nonPrims);
        for (int i = 0; i < targetMembers.Count; i++)
        {
            if (sourceTargetsByKey.TryGetValue(targetMembers[i].TargetKey, out TargetSourceInfo? info) && info.TargetLocation.HasValue)
            {
                AddLoc(ns + ".RaviaStyleTargets", targetMembers[i].PropName, info.TargetLocation.Value);
            }
        }

        List<(string PropName, string PartName, ulong Hash)> partMembers = ComponentStyleEmitter.ComputeEmittedPartMembers(parts);
        for (int i = 0; i < partMembers.Count; i++)
        {
            foreach (TargetSourceInfo info in sourceTargetsByKey.Values)
            {
                if (info.PartLocations.TryGetValue(partMembers[i].PartName, out LspLocation pLoc))
                {
                    AddLoc(ns + ".RaviaStyleParts", partMembers[i].PropName, pLoc);
                }
            }
        }

        // Index live @theme token declaration locations (root theme vs per-system stylesheet).
        var rootThemeLocs = new Dictionary<(ThemeTokenKind Kind, string TokenName), List<LspLocation>>();
        var systemThemeLocs = new Dictionary<(string NormalizedSystem, ThemeTokenKind Kind, string TokenName), List<LspLocation>>();

        for (int i = 0; i < themeTokenDecls.Count; i++)
        {
            ThemeTokenDeclSpan td = themeTokenDecls[i];
            PositionMapper mapper = GetMapper(td.FilePath);
            var loc = new LspLocation(PositionMapper.FilePathToUri(td.FilePath), mapper.GetRange(td.NameSpan));

            if (IsThemeCssFile(td.FilePath))
            {
                var rKey = (td.Kind, td.TokenName);
                if (!rootThemeLocs.TryGetValue(rKey, out List<LspLocation>? rList))
                {
                    rList = new List<LspLocation>(2);
                    rootThemeLocs[rKey] = rList;
                }

                if (!rList.Contains(loc))
                {
                    rList.Add(loc);
                }
            }
            else
            {
                string normSys = ResolvedStylesheetCatalog.NormalizeSystemName(RaviaStylesheetGenerator.ExtractSystemName(td.FilePath));
                var sKey = (normSys, td.Kind, td.TokenName);
                if (!systemThemeLocs.TryGetValue(sKey, out List<LspLocation>? sList))
                {
                    sList = new List<LspLocation>(2);
                    systemThemeLocs[sKey] = sList;
                }

                if (!sList.Contains(loc))
                {
                    sList.Add(loc);
                }
            }
        }

        // RaviaThemeTokens custom color members & *Slot constants (exact match to RaviaThemeTokensEmitter.AllocateColorMembers).
        if (customTheme.HasColors)
        {
            List<EmittedThemeColorMember> allocatedColors = RaviaThemeTokensEmitter.AllocateColorMembers(customTheme);
            for (int i = 0; i < allocatedColors.Count; i++)
            {
                EmittedThemeColorMember member = allocatedColors[i];
                if (rootThemeLocs.TryGetValue((ThemeTokenKind.Color, member.Entry.TokenName), out List<LspLocation>? locs))
                {
                    for (int k = 0; k < locs.Count; k++)
                    {
                        AddLoc(ns + ".RaviaThemeTokens", member.PropertyName, locs[k]);
                        AddLoc(ns + ".RaviaThemeTokens", member.SlotConstName, locs[k]);
                    }
                }
            }
        }

        // RaviaThemeTokens.{Spacing,Radius,FontSize}.* (exact match to ComponentStyleEmitter.EmitNonColorTokenGroupClasses).
        if (customTheme.HasNonColorTokens)
        {
            IndexNonColorTokenGroups(
                ns + ".RaviaThemeTokens",
                customTheme.NonColorTokens,
                normalizedSystemName: null,
                rootThemeLocs,
                systemThemeLocs,
                AddLoc);
        }

        // RaviaStyleTokens.<System>.{Spacing,Radius,FontSize}.* (including inherited root theme declarations!).
        for (int i = 0; i < orderedSystems.Count; i++)
        {
            IndexedSystemInfo sys = orderedSystems[i];
            EquatableArray<CustomThemeTokenEntry> tokens = sys.IsImplicitDefault
                ? catalog.RootNonColorTokens
                : sys.System.ResolvedTokens;
            if (tokens.IsEmpty)
            {
                continue;
            }

            IndexNonColorTokenGroups(
                ns + ".RaviaStyleTokens." + sys.MemberName,
                tokens,
                sys.IsImplicitDefault ? null : sys.NormalizedName,
                rootThemeLocs,
                systemThemeLocs,
                AddLoc);
        }

        return map;
    }

    private static void IndexNonColorTokenGroups(
        string parentTypeFullName,
        EquatableArray<CustomThemeTokenEntry> tokens,
        string? normalizedSystemName,
        Dictionary<(ThemeTokenKind Kind, string TokenName), List<LspLocation>> rootThemeLocs,
        Dictionary<(string NormalizedSystem, ThemeTokenKind Kind, string TokenName), List<LspLocation>> systemThemeLocs,
        Action<string, string, LspLocation> addLoc)
    {
        IndexSingleNonColorTokenGroup(parentTypeFullName, tokens, ThemeTokenKind.Spacing, "Spacing", normalizedSystemName, rootThemeLocs, systemThemeLocs, addLoc);
        IndexSingleNonColorTokenGroup(parentTypeFullName, tokens, ThemeTokenKind.Radius, "Radius", normalizedSystemName, rootThemeLocs, systemThemeLocs, addLoc);
        IndexSingleNonColorTokenGroup(parentTypeFullName, tokens, ThemeTokenKind.FontSize, "FontSize", normalizedSystemName, rootThemeLocs, systemThemeLocs, addLoc);
    }

    private static void IndexSingleNonColorTokenGroup(
        string parentTypeFullName,
        EquatableArray<CustomThemeTokenEntry> tokens,
        ThemeTokenKind kind,
        string className,
        string? normalizedSystemName,
        Dictionary<(ThemeTokenKind Kind, string TokenName), List<LspLocation>> rootThemeLocs,
        Dictionary<(string NormalizedSystem, ThemeTokenKind Kind, string TokenName), List<LspLocation>> systemThemeLocs,
        Action<string, string, LspLocation> addLoc)
    {
        var items = new List<CustomThemeTokenEntry>();
        for (int i = 0; i < tokens.Length; i++)
        {
            if (tokens[i].Kind == kind)
            {
                items.Add(tokens[i]);
            }
        }

        if (items.Count == 0)
        {
            return;
        }

        items.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.TokenName, b.TokenName));
        var used = new HashSet<string>(StringComparer.Ordinal)
        {
            className,
            "Equals",
            "ReferenceEquals",
            "GetHashCode",
            "GetType",
            "ToString",
        };

        string groupType = parentTypeFullName + "." + className;
        for (int i = 0; i < items.Count; i++)
        {
            CustomThemeTokenEntry entry = items[i];
            string constName = ComponentStyleEmitter.ToUniquePascalIdentifier(entry.TokenName, className, used);

            List<LspLocation>? locs = null;
            if (normalizedSystemName is not null)
            {
                systemThemeLocs.TryGetValue((normalizedSystemName, kind, entry.TokenName), out locs);
            }

            if (locs is null || locs.Count == 0)
            {
                rootThemeLocs.TryGetValue((kind, entry.TokenName), out locs);
            }

            if (locs is not null)
            {
                for (int k = 0; k < locs.Count; k++)
                {
                    addLoc(groupType, constName, locs[k]);
                }
            }
        }
    }

    private static List<IndexedSystemInfo> BuildOrderedIndexedSystems(ResolvedStylesheetCatalog catalog)
    {
        var list = new List<IndexedSystemInfo>(catalog.Systems.Length + (catalog.HasImplicitDefault ? 1 : 0));
        if (catalog.Systems.IsEmpty)
        {
            return list;
        }

        var usedIds = new HashSet<string>(StringComparer.Ordinal)
        {
            "Default",
            "All",
            "AllIds",
            "CreateDefault",
            "CreateAll",
            "CreateAllIds",
            "TryCreate",
            "TryGet",
            "ResetCache",
            "ManifestShapeHash",
            "CurrentVersion",
            "LastReloadError",
            "LastReloadFailureKind",
            "TryReload",
            "ClearCache",
            "UpdateApplication",
            "Spacing",
            "Radius",
            "FontSize",
            "Equals",
            "ReferenceEquals",
            "GetHashCode",
            "GetType",
            "ToString",
            "DesignSystems",
            "RaviaStyleProviders",
            "RaviaStyleTokens",
        };

        if (catalog.TryGetSystem("default", out ResolvedStyleSystem explicitDefault))
        {
            list.Add(new IndexedSystemInfo("Default", "default", IsImplicitDefault: false, explicitDefault));
        }
        else
        {
            list.Add(new IndexedSystemInfo("Default", "default", IsImplicitDefault: true, default));
        }

        var others = new List<ResolvedStyleSystem>(catalog.Systems.Length);
        for (int i = 0; i < catalog.Systems.Length; i++)
        {
            if (!string.Equals(catalog.Systems[i].NormalizedName, "default", StringComparison.Ordinal))
            {
                others.Add(catalog.Systems[i]);
            }
        }

        others.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.NormalizedName, b.NormalizedName));

        string[] assignedNames = new string[others.Count];
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i < others.Count; i++)
            {
                string rawCandidate = ComponentStyleEmitter.ToPascalCandidate(others[i].Name, "System");
                bool isCreatePrefixed = rawCandidate.StartsWith("Create", StringComparison.Ordinal);
                if ((pass == 0) == isCreatePrefixed)
                {
                    continue;
                }

                string unique = rawCandidate;
                int suffix = 2;
                while (usedIds.Contains(unique) || usedIds.Contains("Create" + unique))
                {
                    unique = rawCandidate + suffix.ToString(CultureInfo.InvariantCulture);
                    suffix++;
                }

                usedIds.Add(unique);
                usedIds.Add("Create" + unique);
                assignedNames[i] = unique;
            }
        }

        for (int i = 0; i < others.Count; i++)
        {
            list.Add(new IndexedSystemInfo(assignedNames[i], others[i].NormalizedName, IsImplicitDefault: false, others[i]));
        }

        return list;
    }

    private static int SkipBlockComment(string text, int start)
    {
        int close = text.IndexOf("*/", start + 2, StringComparison.Ordinal);
        return close >= 0 ? close + 2 : text.Length;
    }

    private static void SkipWhitespaceAndComments(string text, ref int pos)
    {
        while (pos < text.Length)
        {
            if (char.IsWhiteSpace(text[pos])) { pos++; continue; }
            if (text[pos] == '/' && pos + 1 < text.Length && text[pos + 1] == '*')
            {
                pos = SkipBlockComment(text, pos);
                continue;
            }

            break;
        }
    }

    private static bool StartsWithWord(string text, int index, string word)
    {
        if (index < 0 || index + word.Length > text.Length) return false;
        if (string.Compare(text, index, word, 0, word.Length, StringComparison.Ordinal) != 0) return false;
        int end = index + word.Length;
        return end == text.Length || (!char.IsLetterOrDigit(text[end]) && text[end] != '-' && text[end] != '_');
    }
}
