using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Styling;

/// <summary>
/// Resolves parsed project-root <c>Styles/*.ravia.css</c> documents against project-root
/// <see cref="CustomThemeModel"/> into deterministic, value-equatable <see cref="ResolvedStylesheetCatalog"/> IR.
/// </summary>
internal static partial class ComponentStyleResolver
{
    private static readonly HashSet<string> ReservedPrefixAndWebOnlyNames = new(StringComparer.Ordinal)
    {
        "hover", "focus", "active", "disabled",
        "sm", "md", "lg", "xl",
        "inline-flex", "overflow-auto", "overflow-x-auto", "overflow-y-auto",
        "select-none", "select-text",
    };

    public static ResolvedStylesheetCatalog Resolve(
        EquatableArray<ParsedStylesheetDocument> documents,
        CustomThemeModel customTheme,
        StyleHashFunc? hashFunc = null,
        StyleManifestTable? manifestTable = null)
    {
        if (documents.IsEmpty)
        {
            return ResolvedStylesheetCatalog.Empty;
        }

        StyleHashFunc computeHash = hashFunc ?? StyleIdentityHash.Compute;
        var ordered = new List<ParsedStylesheetDocument>(documents.Length);
        for (int i = 0; i < documents.Length; i++) ordered.Add(documents[i]);
        ordered.Sort(static (a, b) =>
        {
            int cmp = StringComparer.OrdinalIgnoreCase.Compare(a.FilePath, b.FilePath);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.FilePath, b.FilePath);
        });

        var diagnostics = new List<StylesheetDiagnostic>();
        var systems = new List<ResolvedStyleSystem>(ordered.Count);
        var seenSystems = new Dictionary<string, string>(StringComparer.Ordinal);
        bool hasDefaultSystem = false;

        var systemHashes = new Dictionary<ulong, string>();
        var targetHashes = new Dictionary<ulong, string>();
        var partHashes = new Dictionary<ulong, string>();
        var scopeHashes = new Dictionary<ulong, string>();
        var variantHashes = new Dictionary<ulong, string>();
        var classHashes = new Dictionary<ulong, string>();

        for (int i = 0; i < ordered.Count; i++)
        {
            ParsedStylesheetDocument doc = ordered[i];
            for (int d = 0; d < doc.Diagnostics.Length; d++) diagnostics.Add(doc.Diagnostics[d]);

            string normalizedName = ResolvedStylesheetCatalog.NormalizeSystemName(doc.SystemName);
            if (seenSystems.TryGetValue(normalizedName, out string? firstFile))
            {
                diagnostics.Add(new StylesheetDiagnostic(
                    "RAV093",
                    doc.FilePath,
                    new SourceSpan(0, 1, 1, 1),
                    doc.SystemName,
                    $"duplicate normalized design system name '{normalizedName}' (conflicts with '{ExtractFileName(firstFile)}')"));
                continue;
            }

            seenSystems[normalizedName] = doc.FilePath;
            if (string.Equals(normalizedName, "default", StringComparison.Ordinal)) hasDefaultSystem = true;

            ulong sysHash = computeHash("system:", doc.SystemName, asciiLowercase: true);
            CheckHashCollision(systemHashes, sysHash, normalizedName, "design system", doc.FilePath, new SourceSpan(0, 1, 1, 1), diagnostics);

            systems.Add(ResolveSingleSystem(
                doc,
                normalizedName,
                sysHash,
                customTheme,
                computeHash,
                manifestTable,
                targetHashes,
                partHashes,
                scopeHashes,
                variantHashes,
                classHashes,
                diagnostics));
        }

        bool hasImplicitDefault = !hasDefaultSystem;
        EquatableArray<string> publicClassNames = ComputeCrossSystemPublicClasses(systems, hasImplicitDefault);
        EquatableArray<string> publicVariantNames = ComputeCrossSystemPublicVariants(systems, hasImplicitDefault);
        EquatableArray<string> publicScopeNames = ComputeCrossSystemPublicScopes(systems, hasImplicitDefault);

        return new ResolvedStylesheetCatalog(
            EquatableArray<ResolvedStyleSystem>.FromList(systems),
            HasImplicitDefault: hasImplicitDefault,
            EquatableArray<StylesheetDiagnostic>.FromList(diagnostics),
            PublicClassNames: publicClassNames,
            RootNonColorTokens: customTheme.NonColorTokens,
            PublicVariantNames: publicVariantNames,
            PublicScopeNames: publicScopeNames);
    }

    private static EquatableArray<string> ComputeCrossSystemPublicVariants(
        List<ResolvedStyleSystem> systems,
        bool hasImplicitDefault)
    {
        // A variant name V belongs in PublicVariantNames iff there exists at least one canonical
        // target T such that (T, V) is declared in EVERY selectable system.
        if (hasImplicitDefault || systems.Count == 0)
        {
            return EquatableArray<string>.Empty;
        }

        var intersection = CollectTargetVariants(systems[0]);
        for (int s = 1; s < systems.Count && intersection.Count > 0; s++)
        {
            intersection.IntersectWith(CollectTargetVariants(systems[s]));
        }

        if (intersection.Count == 0)
        {
            return EquatableArray<string>.Empty;
        }

        var distinctNames = new HashSet<string>(StringComparer.Ordinal);
        foreach ((string _, string variant) in intersection)
        {
            distinctNames.Add(variant);
        }

        var sorted = new List<string>(distinctNames);
        sorted.Sort(StringComparer.Ordinal);
        return EquatableArray<string>.FromList(sorted);
    }

    private static HashSet<(string CanonicalTarget, string Variant)> CollectTargetVariants(ResolvedStyleSystem sys)
    {
        var set = new HashSet<(string, string)>();
        for (int i = 0; i < sys.Rules.Length; i++)
        {
            ResolvedStyleRule r = sys.Rules[i];
            if (r.VariantName is not null)
            {
                string canonical = r.LibraryAlias is null ? "ravia/" + r.LocalTargetName : r.TargetName;
                set.Add((canonical, r.VariantName));
            }
        }

        return set;
    }

    private static EquatableArray<string> ComputeCrossSystemPublicScopes(
        List<ResolvedStyleSystem> systems,
        bool hasImplicitDefault)
    {
        if (hasImplicitDefault || systems.Count == 0)
        {
            return EquatableArray<string>.Empty;
        }

        var intersection = new HashSet<string>(StringComparer.Ordinal);
        ResolvedStyleSystem first = systems[0];
        for (int i = 0; i < first.DeclaredScopes.Length; i++)
        {
            intersection.Add(first.DeclaredScopes[i]);
        }

        for (int s = 1; s < systems.Count && intersection.Count > 0; s++)
        {
            var current = new HashSet<string>(StringComparer.Ordinal);
            ResolvedStyleSystem sys = systems[s];
            for (int i = 0; i < sys.DeclaredScopes.Length; i++)
            {
                current.Add(sys.DeclaredScopes[i]);
            }

            intersection.IntersectWith(current);
        }

        if (intersection.Count == 0)
        {
            return EquatableArray<string>.Empty;
        }

        var sorted = new List<string>(intersection);
        sorted.Sort(StringComparer.Ordinal);
        return EquatableArray<string>.FromList(sorted);
    }

    private static EquatableArray<string> ComputeCrossSystemPublicClasses(
        List<ResolvedStyleSystem> systems,
        bool hasImplicitDefault)
    {
        // When Styles/Default.ravia.css is omitted, built-in Default has 0 class definitions,
        // so no .class is defined across ALL selectable systems.
        if (hasImplicitDefault || systems.Count == 0)
        {
            return EquatableArray<string>.Empty;
        }

        var intersection = new HashSet<string>(StringComparer.Ordinal);
        ResolvedStyleSystem first = systems[0];
        for (int c = 0; c < first.Classes.Length; c++)
        {
            intersection.Add(first.Classes[c].TargetName);
        }

        for (int s = 1; s < systems.Count && intersection.Count > 0; s++)
        {
            var current = new HashSet<string>(StringComparer.Ordinal);
            ResolvedStyleSystem sys = systems[s];
            for (int c = 0; c < sys.Classes.Length; c++)
            {
                current.Add(sys.Classes[c].TargetName);
            }

            intersection.IntersectWith(current);
        }

        if (intersection.Count == 0)
        {
            return EquatableArray<string>.Empty;
        }

        var sorted = new List<string>(intersection);
        sorted.Sort(StringComparer.Ordinal);
        return EquatableArray<string>.FromList(sorted);
    }

    private static string ExtractFileName(string path)
    {
        if (string.IsNullOrEmpty(path)) return string.Empty;
        string normalized = path.Replace('\\', '/');
        int slash = normalized.LastIndexOf('/');
        return slash >= 0 ? normalized.Substring(slash + 1) : normalized;
    }

    private static ResolvedStyleSystem ResolveSingleSystem(
        ParsedStylesheetDocument doc,
        string normalizedName,
        ulong systemHash,
        CustomThemeModel customTheme,
        StyleHashFunc computeHash,
        StyleManifestTable? manifestTable,
        Dictionary<ulong, string> targetHashes,
        Dictionary<ulong, string> partHashes,
        Dictionary<ulong, string> scopeHashes,
        Dictionary<ulong, string> variantHashes,
        Dictionary<ulong, string> classHashes,
        List<StylesheetDiagnostic> diagnostics)
    {
        // 1. Overlay raw root non-color tokens with this system's @theme declarations before iterative resolution.
        var overlayList = new List<RawNonColorTokenSnapshot>(doc.ThemeTokens.Length);
        for (int i = 0; i < doc.ThemeTokens.Length; i++) overlayList.Add(doc.ThemeTokens[i]);

        var overlayThemeDiags = new List<CustomThemeDiagnostic>();
        EquatableArray<CustomThemeTokenEntry> resolvedTokens = CustomThemeParser.ResolveNonColorTokensWithOverlay(
            customTheme.RawNonColorTokens,
            overlayList,
            overlayThemeDiags);
        for (int i = 0; i < overlayThemeDiags.Count; i++)
        {
            CustomThemeDiagnostic td = overlayThemeDiags[i];
            diagnostics.Add(new StylesheetDiagnostic(td.DiagnosticId, td.FilePath, td.Span, td.Subject, td.Message));
        }

        var tokenMap = new Dictionary<(ThemeTokenKind, string), float>(resolvedTokens.Length);
        for (int i = 0; i < resolvedTokens.Length; i++) tokenMap[(resolvedTokens[i].Kind, resolvedTokens[i].TokenName)] = resolvedTokens[i].ValuePx;

        // 2. Collect .class definitions, enforce uniqueness & utility/class collision rules (RAV093).
        var classBlocks = new Dictionary<string, ParsedStyleBlock>(StringComparer.Ordinal);
        var classOrder = new List<string>();
        for (int i = 0; i < doc.Blocks.Length; i++)
        {
            ParsedStyleBlock blk = doc.Blocks[i];
            if (blk.Kind != ParsedStyleRuleKind.ClassHelper) continue;

            if (classBlocks.ContainsKey(blk.Name))
            {
                diagnostics.Add(new StylesheetDiagnostic("RAV093", doc.FilePath, blk.Span, "." + blk.Name, $"duplicate class '.{blk.Name}' in design system '{doc.SystemName}'"));
                continue;
            }

            if (IsCollidingUtilityName(blk.Name, customTheme))
            {
                diagnostics.Add(new StylesheetDiagnostic("RAV093", doc.FilePath, blk.Span, "." + blk.Name, $"class '.{blk.Name}' collides with a built-in Tailwind utility, reserved variant prefix, or Web utility"));
                continue;
            }

            classBlocks[blk.Name] = blk;
            classOrder.Add(blk.Name);
        }

        // 3. Iteratively resolve .class helpers with 3-color cycle detection (RAV097).
        var resolvedClassMap = ResolveClassHelpersIterative(doc.FilePath, classOrder, classBlocks, tokenMap, customTheme, diagnostics);
        var resolvedClasses = new List<ResolvedStyleRule>(classOrder.Count);
        for (int i = 0; i < classOrder.Count; i++)
        {
            string className = classOrder[i];
            ParsedStyleBlock blk = classBlocks[className];
            ulong classHash = computeHash("class:", className, asciiLowercase: false);
            CheckHashCollision(classHashes, classHash, className, "public class", doc.FilePath, blk.Span, diagnostics);
            EquatableArray<ResolvedStyleBucket> buckets = resolvedClassMap.TryGetValue(className, out EquatableArray<ResolvedStyleBucket> b) ? b : EquatableArray<ResolvedStyleBucket>.Empty;
            resolvedClasses.Add(new ResolvedStyleRule(ParsedStyleRuleKind.ClassHelper, className, null, className, null, null, null, classHash, 0UL, 0UL, 0UL, buckets, blk.Span));
        }

        // 4. Merge repeated Target / @scope / @part blocks in exact source order using canonical target identity
        //    so unqualified 'Button' + 'ravia/Button' (or bare 'Panel' + 'Acme/Panel') merge cleanly.
        var targetGroups = new Dictionary<TargetRuleKey, TargetRuleGroup>();
        var targetOrder = new List<TargetRuleKey>();
        for (int i = 0; i < doc.Blocks.Length; i++)
        {
            ParsedStyleBlock blk = doc.Blocks[i];
            if (blk.Kind == ParsedStyleRuleKind.ClassHelper) continue;

            string canonicalTarget;
            string? resolvedAlias;
            string resolvedLocal;
            EquatableArray<string> publishedParts = EquatableArray<string>.Empty;
            bool validateParts = manifestTable.HasValue;

            if (manifestTable.HasValue)
            {
                if (!manifestTable.Value.TryResolveTarget(
                    blk.LibraryAlias,
                    blk.TargetLocalName,
                    out canonicalTarget,
                    out bool isPrim,
                    out publishedParts,
                    out string? targetErr))
                {
                    diagnostics.Add(new StylesheetDiagnostic("RAV094", doc.FilePath, blk.Span, blk.Name, targetErr ?? $"unknown style target '{blk.Name}'"));
                    continue;
                }

                int slashIdx = canonicalTarget.IndexOf('/');
                resolvedAlias = isPrim ? null : canonicalTarget.Substring(0, slashIdx);
                resolvedLocal = canonicalTarget.Substring(slashIdx + 1);
            }
            else
            {
                canonicalTarget = blk.LibraryAlias is null ? "ravia/" + blk.TargetLocalName : blk.Name;
                resolvedAlias = blk.LibraryAlias;
                resolvedLocal = blk.TargetLocalName;
            }

            string resolvedTargetDisplay = resolvedAlias is null ? resolvedLocal : canonicalTarget;
            var rootKey = new TargetRuleKey(blk.ScopeName, canonicalTarget, blk.VariantName, PartName: null);
            if (!targetGroups.TryGetValue(rootKey, out TargetRuleGroup? group))
            {
                group = new TargetRuleGroup(blk.Kind, resolvedTargetDisplay, resolvedAlias, resolvedLocal, blk.ScopeName, blk.VariantName, partName: null, blk.Span);
                targetGroups[rootKey] = group;
                targetOrder.Add(rootKey);
            }

            for (int d = 0; d < blk.Declarations.Length; d++) group.Declarations.Add(blk.Declarations[d]);

            for (int p = 0; p < blk.Parts.Length; p++)
            {
                ParsedPartBlock part = blk.Parts[p];
                if (validateParts && !StyleManifestTable.HasPublishedPart(publishedParts, part.PartName))
                {
                    string hint = publishedParts.Length > 0
                        ? $" (published parts: {string.Join(", ", publishedParts.AsImmutableArray())})"
                        : " (target publishes no @part slots)";
                    string? suggestion = StylesheetPublicClassCatalog.FindClosestSuggestion(part.PartName, publishedParts);
                    string didYouMean = suggestion is not null ? $"; did you mean '{suggestion}'?" : string.Empty;
                    diagnostics.Add(new StylesheetDiagnostic(
                        "RAV095",
                        doc.FilePath,
                        part.Span,
                        part.PartName,
                        $"unknown or unpublished '@part {part.PartName}' on target '{canonicalTarget}'{hint}{didYouMean}"));
                    continue;
                }

                var partKey = new TargetRuleKey(blk.ScopeName, canonicalTarget, blk.VariantName, part.PartName);
                if (!targetGroups.TryGetValue(partKey, out TargetRuleGroup? partGroup))
                {
                    partGroup = new TargetRuleGroup(blk.Kind, resolvedTargetDisplay, resolvedAlias, resolvedLocal, blk.ScopeName, blk.VariantName, part.PartName, part.Span);
                    targetGroups[partKey] = partGroup;
                    targetOrder.Add(partKey);
                }

                for (int pd = 0; pd < part.Declarations.Length; pd++) partGroup.Declarations.Add(part.Declarations[pd]);
            }
        }

        // 5. Evaluate merged target/part rules and verify 64-bit hash uniqueness (RAV099).
        var resolvedRules = new List<ResolvedStyleRule>(targetOrder.Count);
        for (int i = 0; i < targetOrder.Count; i++)
        {
            TargetRuleGroup group = targetGroups[targetOrder[i]];
            ulong targetHash = group.LibraryAlias is null
                ? computeHash("target:ravia/", group.LocalTargetName, asciiLowercase: false)
                : computeHash("target:", group.TargetName, asciiLowercase: false);
            string canonicalTargetKey = group.LibraryAlias is null ? "ravia/" + group.LocalTargetName : group.TargetName;
            CheckHashCollision(targetHashes, targetHash, canonicalTargetKey, "target", doc.FilePath, group.FirstSpan, diagnostics);

            ulong partHash = group.PartName is null ? 0UL : computeHash("part:", group.PartName, asciiLowercase: false);
            if (group.PartName is not null) CheckHashCollision(partHashes, partHash, group.PartName, "part", doc.FilePath, group.FirstSpan, diagnostics);

            ulong scopeHash = group.ScopeName is null ? 0UL : computeHash("scope:", group.ScopeName, asciiLowercase: false);
            if (group.ScopeName is not null) CheckHashCollision(scopeHashes, scopeHash, group.ScopeName, "scope", doc.FilePath, group.FirstSpan, diagnostics);

            ulong variantHash = group.VariantName is null ? 0UL : computeHash("variant:", group.VariantName, asciiLowercase: false);
            if (group.VariantName is not null) CheckHashCollision(variantHashes, variantHash, group.VariantName, "variant", doc.FilePath, group.FirstSpan, diagnostics);

            bool isBuiltInPrimitive = manifestTable.HasValue
                ? group.LibraryAlias is null
                : (group.LibraryAlias is null && StyleManifestTable.TryResolveBuiltInPrimitive(group.LocalTargetName, out _));
            EquatableArray<ResolvedStyleBucket> buckets = EvaluateDeclarationList(
                doc.FilePath,
                group.Declarations,
                classBlocks,
                resolvedClassMap,
                tokenMap,
                customTheme,
                diagnostics,
                disallowDisabledTarget: isBuiltInPrimitive ? canonicalTargetKey : null);
            resolvedRules.Add(new ResolvedStyleRule(group.Kind, group.TargetName, group.LibraryAlias, group.LocalTargetName, group.PartName, group.ScopeName, group.VariantName, targetHash, partHash, scopeHash, variantHash, buckets, group.FirstSpan));
        }

        // Ensure even empty '@scope <name> { }' blocks participate in 64-bit hash collision checks (RAV099).
        for (int i = 0; i < doc.DeclaredScopes.Length; i++)
        {
            string scopeName = doc.DeclaredScopes[i];
            ulong scopeHash = computeHash("scope:", scopeName, asciiLowercase: false);
            CheckHashCollision(scopeHashes, scopeHash, scopeName, "scope", doc.FilePath, new SourceSpan(0, 1, 1, 1), diagnostics);
        }

        return new ResolvedStyleSystem(doc.SystemName, normalizedName, systemHash, doc.FilePath, resolvedTokens, EquatableArray<ResolvedStyleRule>.FromList(resolvedClasses), EquatableArray<ResolvedStyleRule>.FromList(resolvedRules), doc.DeclaredScopes);
    }

    private static Dictionary<string, EquatableArray<ResolvedStyleBucket>> ResolveClassHelpersIterative(
        string filePath,
        List<string> classOrder,
        Dictionary<string, ParsedStyleBlock> classBlocks,
        Dictionary<(ThemeTokenKind, string), float> tokenMap,
        CustomThemeModel customTheme,
        List<StylesheetDiagnostic> diagnostics)
    {
        var resolved = new Dictionary<string, EquatableArray<ResolvedStyleBucket>>(classOrder.Count, StringComparer.Ordinal);
        var state = new Dictionary<string, byte>(classOrder.Count, StringComparer.Ordinal); // 0=unvisited, 1=visiting, 2=done
        var cycleReported = new HashSet<string>(StringComparer.Ordinal);
        var workStack = new Stack<(string Name, bool Expanded)>();

        for (int i = 0; i < classOrder.Count; i++)
        {
            string rootClass = classOrder[i];
            if (state.TryGetValue(rootClass, out byte st) && st == 2) continue;

            workStack.Push((rootClass, false));
            while (workStack.Count > 0)
            {
                (string current, bool expanded) = workStack.Pop();
                if (!expanded)
                {
                    if (state.TryGetValue(current, out byte curState) && curState == 2) continue;
                    state[current] = 1;
                    workStack.Push((current, true));

                    ParsedStyleBlock blk = classBlocks[current];
                    for (int d = blk.Declarations.Length - 1; d >= 0; d--)
                    {
                        ParsedStyleDeclaration decl = blk.Declarations[d];
                        if (decl.Kind != ParsedStyleDeclKind.Apply) continue;
                        for (int t = decl.ApplyTokens.Length - 1; t >= 0; t--)
                        {
                            ParsedApplyToken tok = decl.ApplyTokens[t];
                            if (!TrySplitApplyPrefixes(tok.RawToken, out StyleBreakpointBucketKind bp, out StyleConditionBucketKind cond, out string bare)) continue;
                            if (bp != StyleBreakpointBucketKind.None || cond != StyleConditionBucketKind.Base || !classBlocks.ContainsKey(bare)) continue;

                            if (state.TryGetValue(bare, out byte depState))
                            {
                                if (depState == 1 && cycleReported.Add(current + "->" + bare))
                                {
                                    diagnostics.Add(new StylesheetDiagnostic("RAV097", filePath, tok.Span, bare, $"cyclic '@apply' helper reference '.{current}' -> '.{bare}'"));
                                }

                                continue;
                            }

                            workStack.Push((bare, false));
                        }
                    }
                }
                else
                {
                    if (state.TryGetValue(current, out byte doneState) && doneState == 2) continue;
                    ParsedStyleBlock blk = classBlocks[current];
                    var declList = new List<ParsedStyleDeclaration>(blk.Declarations.Length);
                    for (int d = 0; d < blk.Declarations.Length; d++) declList.Add(blk.Declarations[d]);
                    resolved[current] = EvaluateDeclarationList(filePath, declList, classBlocks, resolved, tokenMap, customTheme, diagnostics);
                    state[current] = 2;
                }
            }
        }

        return resolved;
    }

    private static bool TryResolveDimension(
        string filePath,
        ParsedStyleDeclaration decl,
        ParsedScalarValue scalar,
        Dictionary<(ThemeTokenKind, string), float> tokenMap,
        List<StylesheetDiagnostic> diagnostics,
        out TailwindDimension dim)
    {
        switch (scalar.Kind)
        {
            case ParsedScalarKind.Auto: dim = TailwindDimension.Auto; return true;
            case ParsedScalarKind.Percent: dim = TailwindDimension.Percent(scalar.NumericValue); return true;
            case ParsedScalarKind.Pixels: dim = TailwindDimension.Px(scalar.NumericValue); return true;
            case ParsedScalarKind.TokenVar:
                if (TryResolveLength(filePath, decl, scalar, tokenMap, diagnostics, out float px)) { dim = TailwindDimension.Px(px); return true; }
                dim = default;
                return false;
            default:
                dim = default;
                return false;
        }
    }

    private static bool TryResolveLength(
        string filePath,
        ParsedStyleDeclaration decl,
        ParsedScalarValue scalar,
        Dictionary<(ThemeTokenKind, string), float> tokenMap,
        List<StylesheetDiagnostic> diagnostics,
        out float px)
    {
        if (scalar.Kind == ParsedScalarKind.Pixels) { px = StyleFloatBits.Canonicalize(scalar.NumericValue); return true; }
        if (scalar.Kind == ParsedScalarKind.TokenVar && scalar.VarTokenName is not null)
        {
            if (tokenMap.TryGetValue((scalar.VarKind, scalar.VarTokenName), out float resolved))
            {
                px = StyleFloatBits.Canonicalize(resolved);
                return true;
            }

            diagnostics.Add(new StylesheetDiagnostic("RAV092", filePath, decl.Span, scalar.VarCssName ?? decl.RawName, $"unknown or unresolved @theme token '{scalar.VarCssName}' referenced by '{decl.RawName}'"));
        }

        px = 0f;
        return false;
    }

    private static bool TryResolveColor(
        string filePath,
        ParsedStyleDeclaration decl,
        ParsedStyleValue val,
        CustomThemeModel customTheme,
        List<StylesheetDiagnostic> diagnostics,
        out TailwindColor color)
    {
        if (val.ColorIsTransparent) { color = TailwindColor.FromTheme("Transparent"); return true; }
        if (!val.ColorIsVar) { color = TailwindColor.FromHexRgba(val.ColorRgba8); return true; }

        string tokenName = val.ColorVarName ?? string.Empty;
        if (customTheme.TryGetColor(tokenName, out CustomThemeColorEntry entry))
        {
            if (entry.IsBuiltInOverride && entry.BuiltInEnumMember is not null) { color = TailwindColor.FromTheme(entry.BuiltInEnumMember); return true; }
            if (!entry.HasExplicitLight)
            {
                diagnostics.Add(new StylesheetDiagnostic("RAV091", filePath, decl.Span, "--color-" + tokenName, $"color token '--color-{tokenName}' is only declared in '@theme dark' without a base '@theme' definition"));
                color = default;
                return false;
            }

            color = TailwindColor.FromCustomSlot(entry.SlotIndex);
            return true;
        }

        if (TailwindColorTable.GetSemanticColorEntries().TryGetValue(tokenName, out string? builtInMember) && builtInMember is not null)
        {
            color = TailwindColor.FromTheme(builtInMember);
            return true;
        }

        diagnostics.Add(new StylesheetDiagnostic("RAV091", filePath, decl.Span, "--color-" + tokenName, $"unknown semantic color token '--color-{tokenName}'"));
        color = default;
        return false;
    }

    private static bool IsCollidingUtilityName(string className, CustomThemeModel customTheme)
    {
        if (ReservedPrefixAndWebOnlyNames.Contains(className)) return true;
        var probeDiags = new List<RazorDiagnosticInfo>(2);
        _ = TailwindParser.ParseTokenList(className, default, probeDiags, customTheme);
        return probeDiags.Count == 0;
    }

    private static void CheckHashCollision(
        Dictionary<ulong, string> table,
        ulong hash,
        string name,
        string domainLabel,
        string filePath,
        SourceSpan span,
        List<StylesheetDiagnostic> diagnostics)
    {
        if (table.TryGetValue(hash, out string? existingName))
        {
            if (!string.Equals(existingName, name, StringComparison.Ordinal))
            {
                diagnostics.Add(new StylesheetDiagnostic("RAV099", filePath, span, name, $"64-bit style identity hash collision between {domainLabel} '{name}' and '{existingName}' (hash 0x{hash:X16})"));
            }

            return;
        }

        table[hash] = name;
    }

    private static bool TrySplitApplyPrefixes(string fullToken, out StyleBreakpointBucketKind bp, out StyleConditionBucketKind cond, out string bareToken)
    {
        bp = StyleBreakpointBucketKind.None;
        cond = StyleConditionBucketKind.Base;
        bareToken = fullToken;
        int firstColon = IndexOfColonOutsideBrackets(fullToken, 0);
        if (firstColon < 0) return fullToken.Length > 0;

        string p1 = fullToken.Substring(0, firstColon);
        string rem1 = fullToken.Substring(firstColon + 1);
        int secondColon = IndexOfColonOutsideBrackets(rem1, 0);
        if (secondColon < 0)
        {
            if (TryParseBreakpoint(p1, out bp) || TryParseCondition(p1, out cond)) { bareToken = rem1; return bareToken.Length > 0; }
            return false;
        }

        string p2 = rem1.Substring(0, secondColon);
        string rem2 = rem1.Substring(secondColon + 1);
        if (IndexOfColonOutsideBrackets(rem2, 0) >= 0) return false;
        if (!TryParseBreakpoint(p1, out bp) || !TryParseCondition(p2, out cond)) return false;
        bareToken = rem2;
        return bareToken.Length > 0;
    }

    private static int IndexOfColonOutsideBrackets(string s, int start)
    {
        int depth = 0;
        for (int i = start; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '[') depth++;
            else if (c == ']' && depth > 0) depth--;
            else if (c == ':' && depth == 0) return i;
        }

        return -1;
    }

    private static bool TryParseBreakpoint(string prefix, out StyleBreakpointBucketKind bp)
    {
        bp = prefix switch { "sm" => StyleBreakpointBucketKind.Sm, "md" => StyleBreakpointBucketKind.Md, "lg" => StyleBreakpointBucketKind.Lg, "xl" => StyleBreakpointBucketKind.Xl, _ => StyleBreakpointBucketKind.None };
        return bp != StyleBreakpointBucketKind.None;
    }

    private static bool TryParseCondition(string prefix, out StyleConditionBucketKind cond)
    {
        cond = prefix switch { "hover" => StyleConditionBucketKind.Hover, "focus" => StyleConditionBucketKind.Focus, "active" => StyleConditionBucketKind.Active, "disabled" => StyleConditionBucketKind.Disabled, _ => StyleConditionBucketKind.Base };
        return cond != StyleConditionBucketKind.Base;
    }

    private readonly record struct TargetRuleKey(string? ScopeName, string TargetName, string? VariantName, string? PartName);

    private sealed class TargetRuleGroup(
        ParsedStyleRuleKind kind,
        string targetName,
        string? libraryAlias,
        string localTargetName,
        string? scopeName,
        string? variantName,
        string? partName,
        SourceSpan firstSpan)
    {
        public readonly ParsedStyleRuleKind Kind = kind;
        public readonly string TargetName = targetName;
        public readonly string? LibraryAlias = libraryAlias;
        public readonly string LocalTargetName = localTargetName;
        public readonly string? ScopeName = scopeName;
        public readonly string? VariantName = variantName;
        public readonly string? PartName = partName;
        public readonly SourceSpan FirstSpan = firstSpan;
        public readonly List<ParsedStyleDeclaration> Declarations = new();
    }
}
