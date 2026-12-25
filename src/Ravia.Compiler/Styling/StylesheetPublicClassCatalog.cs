using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Styling;

/// <summary>
/// Value-equatable summary of a stylesheet <c>.class</c> declaration across all selectable design
/// systems, used by <see cref="RaviaRazorGenerator"/> and <see cref="TailwindParser"/> to bind
/// cross-system public classes and report <c>RAV096</c> when any selectable system is missing a class.
/// </summary>
internal readonly record struct PublicClassCatalogEntry(
    string Name,
    ulong ClassHash,
    EquatableArray<string> MissingSystems,
    bool HasHover,
    bool HasFocus,
    bool HasActive,
    bool HasDisabled,
    bool HasResponsive)
{
    public bool IsCompleteAcrossAllSystems => MissingSystems.IsEmpty;
}

/// <summary>
/// Lightweight, strictly value-equatable, read-only inventory of <c>.class</c> declarations from
/// project-root <c>Styles/*.ravia.css</c> files (suppresses all stylesheet parse diagnostics owned
/// by <see cref="RaviaStylesheetGenerator"/>; <see cref="Empty"/> preserves the zero-style fast path).
/// </summary>
internal readonly partial record struct StylesheetPublicClassCatalog(
    bool HasStylesheets,
    bool HasImplicitDefault,
    EquatableArray<string> SelectableSystemNames,
    EquatableArray<PublicClassCatalogEntry> Classes,
    EquatableArray<TargetVariantCatalogEntry> Variants = default,
    EquatableArray<ScopeCatalogEntry> Scopes = default,
    EquatableArray<TargetStyleHints> TargetHints = default)
{
    public static readonly StylesheetPublicClassCatalog Empty = new(
        HasStylesheets: false,
        HasImplicitDefault: false,
        EquatableArray<string>.Empty,
        EquatableArray<PublicClassCatalogEntry>.Empty,
        EquatableArray<TargetVariantCatalogEntry>.Empty,
        EquatableArray<ScopeCatalogEntry>.Empty,
        EquatableArray<TargetStyleHints>.Empty);

    public bool TryGetClass(string className, out PublicClassCatalogEntry entry)
    {
        if (HasStylesheets && !string.IsNullOrEmpty(className))
        {
            for (int i = 0; i < Classes.Length; i++)
            {
                if (string.Equals(Classes[i].Name, className, StringComparison.Ordinal))
                {
                    entry = Classes[i];
                    return true;
                }
            }
        }

        entry = default;
        return false;
    }

    public bool IsDeclaredInAnySystem(string className) => TryGetClass(className, out _);

    public static StylesheetPublicClassCatalog Build(
        EquatableArray<StylesheetSourceFile> rawFiles,
        CustomThemeModel customTheme) =>
        Build(rawFiles, customTheme, StyleManifestTable.Empty);

    public static StylesheetPublicClassCatalog Build(
        EquatableArray<StylesheetSourceFile> rawFiles,
        CustomThemeModel customTheme,
        StyleManifestTable manifestTable)
    {
        if (rawFiles.IsEmpty)
        {
            return Empty;
        }

        // Deduplicate exact-case paths and sort deterministically before scanning systems.
        var seenPaths = new HashSet<string>(StringComparer.Ordinal);
        var ordered = new List<StylesheetSourceFile>(rawFiles.Length);
        for (int i = 0; i < rawFiles.Length; i++)
        {
            string norm = rawFiles[i].Path.Replace('\\', '/');
            if (seenPaths.Add(norm))
            {
                ordered.Add(rawFiles[i]);
            }
        }

        if (ordered.Count == 0)
        {
            return Empty;
        }

        ordered.Sort(static (a, b) =>
        {
            int cmp = StringComparer.OrdinalIgnoreCase.Compare(a.Path, b.Path);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.Path, b.Path);
        });

        var seenNormalizedSystems = new HashSet<string>(StringComparer.Ordinal);
        var systemNames = new List<string>(ordered.Count + 1);
        var systemClassSets = new List<(string SystemName, Dictionary<string, ParsedStyleBlock> Classes)>(ordered.Count);
        var systemDocs = new List<(string SystemName, ParsedStylesheetDocument Doc, Dictionary<string, ParsedStyleBlock> Classes)>(ordered.Count);
        bool hasDefault = false;

        for (int i = 0; i < ordered.Count; i++)
        {
            StylesheetSourceFile src = ordered[i];
            string normName = ResolvedStylesheetCatalog.NormalizeSystemName(src.SystemName);
            if (!seenNormalizedSystems.Add(normName))
            {
                continue;
            }

            if (string.Equals(normName, "default", StringComparison.Ordinal))
            {
                hasDefault = true;
            }

            ParsedStylesheetDocument doc = ComponentStyleParser.Parse(src);
            var classMap = new Dictionary<string, ParsedStyleBlock>(StringComparer.Ordinal);
            for (int b = 0; b < doc.Blocks.Length; b++)
            {
                ParsedStyleBlock blk = doc.Blocks[b];
                if (blk.Kind != ParsedStyleRuleKind.ClassHelper)
                {
                    continue;
                }

                if (classMap.ContainsKey(blk.Name) || IsCollidingUtility(blk.Name, customTheme))
                {
                    continue;
                }

                classMap[blk.Name] = blk;
            }

            systemNames.Add(src.SystemName);
            systemClassSets.Add((src.SystemName, classMap));
            systemDocs.Add((src.SystemName, doc, classMap));
        }

        bool hasImplicitDefault = !hasDefault;
        if (hasImplicitDefault)
        {
            systemNames.Add("Default");
        }

        systemNames.Sort(StringComparer.Ordinal);

        // Union of all non-colliding .class names across all selectable systems.
        var allClassNames = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < systemClassSets.Count; i++)
        {
            foreach (string clsName in systemClassSets[i].Classes.Keys)
            {
                allClassNames.Add(clsName);
            }
        }

        var sortedClassNames = new List<string>(allClassNames);
        sortedClassNames.Sort(StringComparer.Ordinal);

        var entries = new List<PublicClassCatalogEntry>(sortedClassNames.Count);
        for (int i = 0; i < sortedClassNames.Count; i++)
        {
            string name = sortedClassNames[i];
            var missing = new List<string>();
            bool hasHover = false;
            bool hasFocus = false;
            bool hasActive = false;
            bool hasDisabled = false;
            bool hasResponsive = false;

            if (hasImplicitDefault)
            {
                missing.Add("Default");
            }

            for (int s = 0; s < systemClassSets.Count; s++)
            {
                (string sysName, Dictionary<string, ParsedStyleBlock> map) = systemClassSets[s];
                if (!map.ContainsKey(name))
                {
                    missing.Add(sysName);
                    continue;
                }

                ScanClassHintsIterative(name, map, ref hasHover, ref hasFocus, ref hasActive, ref hasDisabled, ref hasResponsive);
            }

            missing.Sort(StringComparer.Ordinal);
            entries.Add(new PublicClassCatalogEntry(
                name,
                StyleIdentityHash.ForPublicClass(name),
                EquatableArray<string>.FromList(missing),
                hasHover,
                hasFocus,
                hasActive,
                hasDisabled,
                hasResponsive));
        }

        BuildSelectorInventories(
            systemDocs,
            hasImplicitDefault,
            manifestTable,
            out EquatableArray<TargetVariantCatalogEntry> variants,
            out EquatableArray<ScopeCatalogEntry> scopes,
            out EquatableArray<TargetStyleHints> targetHints);

        return new StylesheetPublicClassCatalog(
            HasStylesheets: true,
            HasImplicitDefault: hasImplicitDefault,
            EquatableArray<string>.FromList(systemNames),
            EquatableArray<PublicClassCatalogEntry>.FromList(entries),
            variants,
            scopes,
            targetHints);
    }

    private static void ScanClassHintsIterative(
        string startClass,
        Dictionary<string, ParsedStyleBlock> classMap,
        ref bool hasHover,
        ref bool hasFocus,
        ref bool hasActive,
        ref bool hasDisabled,
        ref bool hasResponsive)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var stack = new Stack<string>();
        stack.Push(startClass);

        while (stack.Count > 0)
        {
            string cur = stack.Pop();
            if (!visited.Add(cur) || !classMap.TryGetValue(cur, out ParsedStyleBlock blk))
            {
                continue;
            }

            for (int d = 0; d < blk.Declarations.Length; d++)
            {
                ParsedStyleDeclaration decl = blk.Declarations[d];
                if (decl.Kind != ParsedStyleDeclKind.Apply)
                {
                    continue;
                }

                for (int t = 0; t < decl.ApplyTokens.Length; t++)
                {
                    string raw = decl.ApplyTokens[t].RawToken;
                    int colon = raw.IndexOf(':');
                    if (colon < 0)
                    {
                        if (classMap.ContainsKey(raw) && !visited.Contains(raw))
                        {
                            stack.Push(raw);
                        }

                        continue;
                    }

                    string p1 = raw.Substring(0, colon);
                    CheckPrefixHints(p1, ref hasHover, ref hasFocus, ref hasActive, ref hasDisabled, ref hasResponsive);
                    int secondColon = raw.IndexOf(':', colon + 1);
                    if (secondColon > colon)
                    {
                        string p2 = raw.Substring(colon + 1, secondColon - colon - 1);
                        CheckPrefixHints(p2, ref hasHover, ref hasFocus, ref hasActive, ref hasDisabled, ref hasResponsive);
                    }
                }
            }
        }
    }

    private static void CheckPrefixHints(
        string prefix,
        ref bool hasHover,
        ref bool hasFocus,
        ref bool hasActive,
        ref bool hasDisabled,
        ref bool hasResponsive)
    {
        switch (prefix)
        {
            case "hover": hasHover = true; break;
            case "focus": hasFocus = true; break;
            case "active": hasActive = true; break;
            case "disabled": hasDisabled = true; break;
            case "sm":
            case "md":
            case "lg":
            case "xl": hasResponsive = true; break;
        }
    }

    private static bool IsCollidingUtility(string className, CustomThemeModel customTheme)
    {
        if (className is "hover" or "focus" or "active" or "disabled" or "sm" or "md" or "lg" or "xl"
            or "inline-flex" or "overflow-auto" or "overflow-x-auto" or "overflow-y-auto" or "select-none" or "select-text")
        {
            return true;
        }

        var probe = new List<RazorDiagnosticInfo>(2);
        _ = TailwindParser.ParseTokenList(className, default, probe, customTheme);
        return probe.Count == 0;
    }
}
