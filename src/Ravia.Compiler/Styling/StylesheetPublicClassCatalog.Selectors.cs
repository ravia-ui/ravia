using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Styling;

/// <summary>
/// Value-equatable summary of a stylesheet <c>Target.variant</c> declaration across all selectable
/// design systems, used by <see cref="RaviaRazorGenerator"/> to validate literal <c>Variant</c> /
/// <c>StyleVariant</c> attributes and emit <c>RAV096</c> when any selectable system is missing the variant.
/// </summary>
internal readonly record struct TargetVariantCatalogEntry(
    string CanonicalTarget,
    string VariantName,
    ulong VariantHash,
    EquatableArray<string> MissingSystems,
    bool HasHover = false,
    bool HasFocus = false,
    bool HasActive = false)
{
    public bool IsCompleteAcrossAllSystems => MissingSystems.IsEmpty;
    public bool HasHoverOrActive => HasHover || HasActive;
}

/// <summary>
/// Value-equatable summary of a stylesheet <c>@scope</c> declaration across all selectable design
/// systems, used by <see cref="RaviaRazorGenerator"/> to validate literal <c>&lt;StyleScope Name="..."&gt;</c>
/// attributes and emit <c>RAV096</c> when any selectable system omits the scope.
/// </summary>
internal readonly record struct ScopeCatalogEntry(
    string Name,
    ulong ScopeHash,
    EquatableArray<string> MissingSystems)
{
    public bool IsCompleteAcrossAllSystems => MissingSystems.IsEmpty;
}

/// <summary>
/// Per-canonical-target root rule condition and breakpoint hints across all selectable systems
/// (covers unscoped base, <c>@scope</c>, and <c>.variant</c> root rules; omits unused <c>HasDisabled</c>).
/// </summary>
internal readonly record struct TargetStyleHints(
    string CanonicalTarget,
    bool HasAnyRules,
    bool HasBaseHover,
    bool HasBaseFocus,
    bool HasBaseActive,
    bool HasVariantHover,
    bool HasVariantFocus,
    bool HasVariantActive,
    bool HasResponsive)
{
    public bool HasHover => HasBaseHover || HasVariantHover;
    public bool HasFocus => HasBaseFocus || HasVariantFocus;
    public bool HasActive => HasBaseActive || HasVariantActive;
}

internal readonly partial record struct StylesheetPublicClassCatalog
{
    private const int MaxSuggestionDistance = 2;

    public bool TryGetVariant(string canonicalTarget, string variantName, out TargetVariantCatalogEntry entry)
    {
        if (HasStylesheets && !string.IsNullOrEmpty(canonicalTarget) && !string.IsNullOrEmpty(variantName))
        {
            for (int i = 0; i < Variants.Length; i++)
            {
                TargetVariantCatalogEntry v = Variants[i];
                if (string.Equals(v.CanonicalTarget, canonicalTarget, StringComparison.Ordinal) &&
                    string.Equals(v.VariantName, variantName, StringComparison.Ordinal))
                {
                    entry = v;
                    return true;
                }
            }
        }

        entry = default;
        return false;
    }

    public string? SuggestVariant(string canonicalTarget, string typo)
    {
        if (!HasStylesheets || string.IsNullOrEmpty(canonicalTarget) || string.IsNullOrEmpty(typo))
        {
            return null;
        }

        var candidates = new List<string>();
        for (int i = 0; i < Variants.Length; i++)
        {
            if (string.Equals(Variants[i].CanonicalTarget, canonicalTarget, StringComparison.Ordinal))
            {
                candidates.Add(Variants[i].VariantName);
            }
        }

        return FindClosestSuggestion(typo, candidates);
    }

    public bool TryGetScope(string scopeName, out ScopeCatalogEntry entry)
    {
        if (HasStylesheets && !string.IsNullOrEmpty(scopeName))
        {
            for (int i = 0; i < Scopes.Length; i++)
            {
                if (string.Equals(Scopes[i].Name, scopeName, StringComparison.Ordinal))
                {
                    entry = Scopes[i];
                    return true;
                }
            }
        }

        entry = default;
        return false;
    }

    public string? SuggestScope(string typo)
    {
        if (!HasStylesheets || string.IsNullOrEmpty(typo) || Scopes.IsEmpty)
        {
            return null;
        }

        var candidates = new List<string>(Scopes.Length);
        for (int i = 0; i < Scopes.Length; i++)
        {
            candidates.Add(Scopes[i].Name);
        }

        return FindClosestSuggestion(typo, candidates);
    }

    public bool TryGetTargetHints(string canonicalTarget, out TargetStyleHints hints)
    {
        if (HasStylesheets && !string.IsNullOrEmpty(canonicalTarget))
        {
            for (int i = 0; i < TargetHints.Length; i++)
            {
                if (string.Equals(TargetHints[i].CanonicalTarget, canonicalTarget, StringComparison.Ordinal))
                {
                    hints = TargetHints[i];
                    return true;
                }
            }
        }

        hints = default;
        return false;
    }

    public bool HasAnyTargetRules(string canonicalTarget) =>
        TryGetTargetHints(canonicalTarget, out TargetStyleHints hints) && hints.HasAnyRules;

    internal static string? FindClosestSuggestion(string input, EquatableArray<string> candidates)
    {
        if (string.IsNullOrEmpty(input) || candidates.IsEmpty)
        {
            return null;
        }

        var list = new List<string>(candidates.Length);
        for (int i = 0; i < candidates.Length; i++)
        {
            list.Add(candidates[i]);
        }

        return FindClosestSuggestion(input, list);
    }

    internal static string? FindClosestSuggestion(string input, List<string> candidates)
    {
        if (string.IsNullOrEmpty(input) || candidates.Count == 0)
        {
            return null;
        }

        candidates.Sort(StringComparer.Ordinal);
        string? best = null;
        int bestDist = MaxSuggestionDistance + 1;

        for (int i = 0; i < candidates.Count; i++)
        {
            string candidate = candidates[i];
            if (string.IsNullOrEmpty(candidate) || string.Equals(candidate, input, StringComparison.Ordinal))
            {
                continue;
            }

            int dist = TailwindSuggestions.ComputeDistance(input, candidate);
            if (dist < bestDist)
            {
                bestDist = dist;
                best = candidate;
            }
        }

        return best;
    }

    private sealed class MutableTargetHints
    {
        public bool HasAnyRules;
        public bool HasBaseHover;
        public bool HasBaseFocus;
        public bool HasBaseActive;
        public bool HasVariantHover;
        public bool HasVariantFocus;
        public bool HasVariantActive;
        public bool HasResponsive;
    }

    private sealed class MutableVariantHints
    {
        public bool HasHover;
        public bool HasFocus;
        public bool HasActive;
    }

    private static void BuildSelectorInventories(
        List<(string SystemName, ParsedStylesheetDocument Doc, Dictionary<string, ParsedStyleBlock> Classes)> systemDocs,
        bool hasImplicitDefault,
        StyleManifestTable manifestTable,
        out EquatableArray<TargetVariantCatalogEntry> variants,
        out EquatableArray<ScopeCatalogEntry> scopes,
        out EquatableArray<TargetStyleHints> targetHints)
    {
        var systemVariants = new List<(string SystemName, HashSet<(string Target, string Variant)> Variants)>(systemDocs.Count);
        var systemScopes = new List<(string SystemName, HashSet<string> Scopes)>(systemDocs.Count);
        var allVariants = new HashSet<(string Target, string Variant)>();
        var variantHints = new Dictionary<(string Target, string Variant), MutableVariantHints>();
        var allScopes = new HashSet<string>(StringComparer.Ordinal);
        var hintsByTarget = new Dictionary<string, MutableTargetHints>(StringComparer.Ordinal);

        for (int s = 0; s < systemDocs.Count; s++)
        {
            (string sysName, ParsedStylesheetDocument doc, Dictionary<string, ParsedStyleBlock> classMap) = systemDocs[s];
            var sysVarSet = new HashSet<(string Target, string Variant)>();
            var sysScopeSet = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < doc.DeclaredScopes.Length; i++)
            {
                string scopeName = doc.DeclaredScopes[i];
                if (!string.IsNullOrEmpty(scopeName))
                {
                    sysScopeSet.Add(scopeName);
                    allScopes.Add(scopeName);
                }
            }

            for (int b = 0; b < doc.Blocks.Length; b++)
            {
                ParsedStyleBlock blk = doc.Blocks[b];
                if (blk.Kind is ParsedStyleRuleKind.Target or ParsedStyleRuleKind.ScopedTarget)
                {
                    if (!string.IsNullOrEmpty(blk.ScopeName))
                    {
                        sysScopeSet.Add(blk.ScopeName!);
                        allScopes.Add(blk.ScopeName!);
                    }

                    ScanTargetBlock(blk, classMap, manifestTable, sysVarSet, allVariants, variantHints, hintsByTarget);
                }
            }

            systemVariants.Add((sysName, sysVarSet));
            systemScopes.Add((sysName, sysScopeSet));
        }

        // Build sorted TargetVariantCatalogEntry list.
        var sortedVariants = new List<(string Target, string Variant)>(allVariants);
        sortedVariants.Sort(static (a, b) =>
        {
            int cmp = StringComparer.Ordinal.Compare(a.Target, b.Target);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.Variant, b.Variant);
        });

        var variantEntries = new List<TargetVariantCatalogEntry>(sortedVariants.Count);
        for (int i = 0; i < sortedVariants.Count; i++)
        {
            (string target, string variant) = sortedVariants[i];
            var missing = new List<string>();
            if (hasImplicitDefault)
            {
                missing.Add("Default");
            }

            for (int s = 0; s < systemVariants.Count; s++)
            {
                if (!systemVariants[s].Variants.Contains((target, variant)))
                {
                    missing.Add(systemVariants[s].SystemName);
                }
            }

            missing.Sort(StringComparer.Ordinal);
            variantHints.TryGetValue((target, variant), out MutableVariantHints? vh);
            variantEntries.Add(new TargetVariantCatalogEntry(
                target,
                variant,
                StyleIdentityHash.ForVariant(variant),
                EquatableArray<string>.FromList(missing),
                vh?.HasHover ?? false,
                vh?.HasFocus ?? false,
                vh?.HasActive ?? false));
        }

        // Build sorted ScopeCatalogEntry list.
        var sortedScopes = new List<string>(allScopes);
        sortedScopes.Sort(StringComparer.Ordinal);

        var scopeEntries = new List<ScopeCatalogEntry>(sortedScopes.Count);
        for (int i = 0; i < sortedScopes.Count; i++)
        {
            string scopeName = sortedScopes[i];
            var missing = new List<string>();
            if (hasImplicitDefault)
            {
                missing.Add("Default");
            }

            for (int s = 0; s < systemScopes.Count; s++)
            {
                if (!systemScopes[s].Scopes.Contains(scopeName))
                {
                    missing.Add(systemScopes[s].SystemName);
                }
            }

            missing.Sort(StringComparer.Ordinal);
            scopeEntries.Add(new ScopeCatalogEntry(
                scopeName,
                StyleIdentityHash.ForScope(scopeName),
                EquatableArray<string>.FromList(missing)));
        }

        // Build sorted TargetStyleHints list.
        var sortedTargets = new List<string>(hintsByTarget.Keys);
        sortedTargets.Sort(StringComparer.Ordinal);

        var hintEntries = new List<TargetStyleHints>(sortedTargets.Count);
        for (int i = 0; i < sortedTargets.Count; i++)
        {
            string key = sortedTargets[i];
            MutableTargetHints h = hintsByTarget[key];
            hintEntries.Add(new TargetStyleHints(
                key,
                h.HasAnyRules,
                h.HasBaseHover,
                h.HasBaseFocus,
                h.HasBaseActive,
                h.HasVariantHover,
                h.HasVariantFocus,
                h.HasVariantActive,
                h.HasResponsive));
        }

        variants = EquatableArray<TargetVariantCatalogEntry>.FromList(variantEntries);
        scopes = EquatableArray<ScopeCatalogEntry>.FromList(scopeEntries);
        targetHints = EquatableArray<TargetStyleHints>.FromList(hintEntries);
    }

    private static void ScanTargetBlock(
        ParsedStyleBlock blk,
        Dictionary<string, ParsedStyleBlock> classMap,
        StyleManifestTable manifestTable,
        HashSet<(string Target, string Variant)> sysVarSet,
        HashSet<(string Target, string Variant)> allVariants,
        Dictionary<(string Target, string Variant), MutableVariantHints> variantHints,
        Dictionary<string, MutableTargetHints> hintsByTarget)
    {
        if (!manifestTable.TryResolveTarget(
            blk.LibraryAlias,
            blk.TargetLocalName,
            out string canonicalTarget,
            out _,
            out _,
            out _))
        {
            return;
        }

        if (!hintsByTarget.TryGetValue(canonicalTarget, out MutableTargetHints? hints))
        {
            hints = new MutableTargetHints();
            hintsByTarget[canonicalTarget] = hints;
        }

        hints.HasAnyRules = true;

        bool blkHover = false;
        bool blkFocus = false;
        bool blkActive = false;
        bool blkDisabled = false;
        bool blkResponsive = false;

        ScanBlockDeclarationsHints(
            blk.Declarations,
            classMap,
            ref blkHover,
            ref blkFocus,
            ref blkActive,
            ref blkDisabled,
            ref blkResponsive);

        hints.HasResponsive |= blkResponsive;

        if (!string.IsNullOrEmpty(blk.VariantName))
        {
            string variant = blk.VariantName!;
            sysVarSet.Add((canonicalTarget, variant));
            allVariants.Add((canonicalTarget, variant));

            hints.HasVariantHover |= blkHover;
            hints.HasVariantFocus |= blkFocus;
            hints.HasVariantActive |= blkActive;

            var vKey = (canonicalTarget, variant);
            if (!variantHints.TryGetValue(vKey, out MutableVariantHints? vh))
            {
                vh = new MutableVariantHints();
                variantHints[vKey] = vh;
            }

            vh.HasHover |= blkHover;
            vh.HasFocus |= blkFocus;
            vh.HasActive |= blkActive;
        }
        else
        {
            hints.HasBaseHover |= blkHover;
            hints.HasBaseFocus |= blkFocus;
            hints.HasBaseActive |= blkActive;
        }
    }

    private static void ScanBlockDeclarationsHints(
        EquatableArray<ParsedStyleDeclaration> declarations,
        Dictionary<string, ParsedStyleBlock> classMap,
        ref bool hasHover,
        ref bool hasFocus,
        ref bool hasActive,
        ref bool hasDisabled,
        ref bool hasResponsive)
    {
        for (int d = 0; d < declarations.Length; d++)
        {
            ParsedStyleDeclaration decl = declarations[d];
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
                    if (classMap.ContainsKey(raw))
                    {
                        ScanClassHintsIterative(raw, classMap, ref hasHover, ref hasFocus, ref hasActive, ref hasDisabled, ref hasResponsive);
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
