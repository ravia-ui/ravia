using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Styling;

/// <summary>
/// Value-equatable entry describing a single styleable component target exported by the current
/// assembly or imported from a referenced assembly's <c>[assembly: RaviaStyleManifest]</c>.
/// </summary>
internal readonly record struct StyleManifestEntry(
    string TargetKey,
    string LibraryAlias,
    string LocalTargetName,
    string AssemblyName,
    EquatableArray<string> Parts,
    bool IsCurrentAssembly);

/// <summary>
/// Value-equatable candidate extracted via <c>ForAttributeWithMetadataName</c> from a class
/// decorated with <c>[RaviaStyleTarget]</c> or <c>[RaviaStylePart]</c> in the current compilation.
/// </summary>
internal readonly record struct LocalStyleTargetCandidate(
    string ClassDisplayName,
    string FullTypeKey,
    string? TargetName,
    EquatableArray<string> PartNames,
    bool InheritsRaviaComponent,
    bool IsAbstract,
    string FilePath,
    SourceSpan Span);

/// <summary>
/// Result of building a <see cref="StyleManifestTable"/>, separating the span-free, symbol-free
/// <see cref="Table"/> (for incremental caching of downstream stylesheet resolution) from any
/// current-assembly manifest <see cref="Diagnostics"/>.
/// </summary>
internal readonly record struct StyleManifestBuildResult(
    StyleManifestTable Table,
    EquatableArray<StylesheetDiagnostic> Diagnostics)
{
    public static readonly StyleManifestBuildResult Empty = new(
        StyleManifestTable.Empty,
        EquatableArray<StylesheetDiagnostic>.Empty);
}

/// <summary>
/// Strictly symbol-free, span-free, value-equatable manifest table combining built-in <c>ravia/*</c>
/// primitives, current-assembly <c>[RaviaStyleTarget]</c> / <c>[assembly: RaviaStyleManifest]</c>
/// exports, and referenced assemblies' <c>[assembly: RaviaStyleManifest]</c> metadata.
/// </summary>
internal readonly record struct StyleManifestTable(
    string DefaultLibraryAlias,
    EquatableArray<StyleManifestEntry> LocalEmitEntries,
    EquatableArray<StyleManifestEntry> AllTargets,
    EquatableArray<string> KnownAliases)
{
    public static readonly StyleManifestTable Empty = new(
        string.Empty,
        EquatableArray<StyleManifestEntry>.Empty,
        EquatableArray<StyleManifestEntry>.Empty,
        EquatableArray<string>.Empty);

    private static readonly HashSet<string> BuiltInPrimitives = new(StringComparer.Ordinal)
    {
        "Box",
        "Row",
        "Col",
        "Text",
        "Button",
        "TextInput",
        "TextArea",
        "ScrollView",
        "Icon",
        "Image",
        "SvgImage",
        "RichText",
        "Popover",
        "Tooltip",
        "SystemMaterial",
        "Canvas",
        "GpuViewport",
        "VideoSurface",
        "NativeHost",
        "LayoutBox",
    };

    private static readonly string[] BuiltInPrimitiveSuggestionCandidates = BuildBuiltInPrimitiveSuggestionCandidates();

    private static string[] BuildBuiltInPrimitiveSuggestionCandidates()
    {
        var list = new List<string>(BuiltInPrimitives.Count + 1);
        foreach (string prim in BuiltInPrimitives)
        {
            list.Add(prim);
        }

        list.Add("Column");
        list.Sort(StringComparer.Ordinal);
        return list.ToArray();
    }

    internal static IReadOnlyCollection<string> BuiltInPrimitiveNamesForTest => BuiltInPrimitives;

    public static bool TryResolveBuiltInPrimitive(string name, out string canonicalPrimitiveName)
    {
        if (string.Equals(name, "Column", StringComparison.Ordinal))
        {
            canonicalPrimitiveName = "Col";
            return true;
        }

        if (BuiltInPrimitives.Contains(name))
        {
            canonicalPrimitiveName = name;
            return true;
        }

        canonicalPrimitiveName = string.Empty;
        return false;
    }

    public static LocalStyleTargetCandidate? ExtractTargetCandidate(GeneratorAttributeSyntaxContext ctx) =>
        ctx.TargetSymbol is INamedTypeSymbol typeSymbol
            ? ExtractTargetCandidate(typeSymbol, ctx.TargetNode)
            : null;

    internal static LocalStyleTargetCandidate? ExtractTargetCandidate(
        INamedTypeSymbol typeSymbol,
        SyntaxNode? targetNode)
    {
        string? targetName = null;
        var parts = new List<string>();
        foreach (AttributeData attr in typeSymbol.GetAttributes())
        {
            string? attrFull = attr.AttributeClass?.ToDisplayString();
            if (string.Equals(attrFull, "Ravia.RaviaStyleTargetAttribute", StringComparison.Ordinal))
            {
                if (attr.ConstructorArguments.Length >= 1 && attr.ConstructorArguments[0].Value is string rawTarget)
                {
                    targetName = rawTarget.Trim();
                }
            }
            else if (string.Equals(attrFull, "Ravia.RaviaStylePartAttribute", StringComparison.Ordinal))
            {
                if (attr.ConstructorArguments.Length >= 1 && attr.ConstructorArguments[0].Value is string rawPart)
                {
                    parts.Add(rawPart.Trim());
                }
            }
        }

        if (targetName is null && parts.Count == 0)
        {
            return null;
        }

        parts.Sort(StringComparer.Ordinal);
        bool inheritsComponent = InheritsFromRaviaComponent(typeSymbol);
        Location loc = targetNode?.GetLocation()
            ?? typeSymbol.Locations.FirstOrDefault(static l => l.IsInSource)
            ?? Location.None;
        FileLinePositionSpan lineSpan = loc.GetLineSpan();
        string filePath = lineSpan.Path ?? string.Empty;
        var span = loc.IsInSource
            ? new SourceSpan(
                loc.SourceSpan.Start,
                Math.Max(1, loc.SourceSpan.Length),
                lineSpan.StartLinePosition.Line + 1,
                lineSpan.StartLinePosition.Character + 1)
            : new SourceSpan(0, 1, 1, 1);

        return new LocalStyleTargetCandidate(
            typeSymbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
            typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            targetName,
            EquatableArray<string>.FromList(parts),
            inheritsComponent,
            typeSymbol.IsAbstract,
            filePath,
            span);
    }

    public static StyleManifestBuildResult Build(
        Compilation compilation,
        ImmutableArray<LocalStyleTargetCandidate> targetCandidates,
        ImmutableArray<LocalStyleTargetCandidate> partOnlyCandidates,
        StyleHashFunc? hashFunc,
        CancellationToken ct)
    {
        StyleHashFunc computeHash = hashFunc ?? StyleIdentityHash.Compute;
        var diagnostics = new List<StylesheetDiagnostic>();
        string currentAsmName = compilation.AssemblyName ?? string.Empty;

        // 1. Inspect current assembly's [assembly: RaviaStyleLibraryAlias] and handwritten [assembly: RaviaStyleManifest].
        string effectiveAlias = currentAsmName;
        var handwrittenManifests = new Dictionary<string, EquatableArray<string>>(StringComparer.Ordinal);

        INamedTypeSymbol? aliasAttrSym = compilation.GetTypeByMetadataName("Ravia.RaviaStyleLibraryAliasAttribute");
        INamedTypeSymbol? manifestAttrSym = compilation.GetTypeByMetadataName("Ravia.RaviaStyleManifestAttribute");

        foreach (AttributeData attr in compilation.Assembly.GetAttributes())
        {
            ct.ThrowIfCancellationRequested();
            if (aliasAttrSym is not null && SymbolEqualityComparer.Default.Equals(attr.AttributeClass, aliasAttrSym))
            {
                if (attr.ConstructorArguments.Length >= 1 && attr.ConstructorArguments[0].Value is string rawAlias)
                {
                    string trimmed = rawAlias.Trim();
                    GetAttributeLocation(attr, out string attrPath, out SourceSpan attrSpan);
                    if (string.Equals(trimmed, "ravia", StringComparison.OrdinalIgnoreCase))
                    {
                        diagnostics.Add(new StylesheetDiagnostic(
                            "RAV094",
                            attrPath,
                            attrSpan,
                            trimmed,
                            "library alias 'ravia' is reserved for built-in Ravia primitives"));
                    }
                    else if (!ComponentStyleParser.IsValidLibraryAlias(trimmed))
                    {
                        diagnostics.Add(new StylesheetDiagnostic(
                            "RAV094",
                            attrPath,
                            attrSpan,
                            trimmed,
                            $"invalid [assembly: RaviaStyleLibraryAlias(\"{trimmed}\")] value"));
                    }
                    else
                    {
                        effectiveAlias = trimmed;
                    }
                }
            }
            else if (manifestAttrSym is not null && SymbolEqualityComparer.Default.Equals(attr.AttributeClass, manifestAttrSym))
            {
                GetAttributeLocation(attr, out string attrPath, out SourceSpan attrSpan);
                if (TryReadManifestAttribute(attr, out string targetKey, out string? alias, out string? localName, out EquatableArray<string> parts, out string errorId, out string? err))
                {
                    if (!handwrittenManifests.ContainsKey(targetKey))
                    {
                        handwrittenManifests[targetKey] = parts;
                    }
                }
                else if (err is not null)
                {
                    diagnostics.Add(new StylesheetDiagnostic(errorId, attrPath, attrSpan, targetKey, err));
                }
            }
        }

        // 2. Diagnose [RaviaStylePart] declared on classes missing [RaviaStyleTarget].
        if (!partOnlyCandidates.IsDefaultOrEmpty)
        {
            var seenPartOrphans = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < partOnlyCandidates.Length; i++)
            {
                LocalStyleTargetCandidate cand = partOnlyCandidates[i];
                if (cand.TargetName is not null)
                {
                    continue;
                }

                if (seenPartOrphans.Add(cand.ClassDisplayName + "|" + cand.FilePath + "|" + cand.Span.StartOffset))
                {
                    string firstPart = cand.PartNames.Length > 0 ? cand.PartNames[0] : "part";
                    diagnostics.Add(new StylesheetDiagnostic(
                        "RAV095",
                        cand.FilePath,
                        cand.Span,
                        firstPart,
                        $"[RaviaStylePart(\"{firstPart}\")] on '{cand.ClassDisplayName}' requires a [RaviaStyleTarget(...)] attribute on the same class"));
                }
            }
        }

        // 3. Validate local [RaviaStyleTarget] candidates and build local export + emit lists.
        var allTargets = new List<StyleManifestEntry>();
        var localEmit = new List<StyleManifestEntry>();
        var aliases = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(effectiveAlias))
        {
            aliases.Add(effectiveAlias);
        }

        var localKeys = new Dictionary<string, (string FullKey, string DisplayName)>(StringComparer.Ordinal);
        var localEntriesByKey = new Dictionary<string, StyleManifestEntry>(StringComparer.Ordinal);

        if (!targetCandidates.IsDefaultOrEmpty)
        {
            var orderedCands = new List<LocalStyleTargetCandidate>(targetCandidates.Length);
            for (int i = 0; i < targetCandidates.Length; i++) orderedCands.Add(targetCandidates[i]);
            orderedCands.Sort(static (a, b) =>
            {
                int cmp = StringComparer.Ordinal.Compare(a.FullTypeKey, b.FullTypeKey);
                return cmp != 0 ? cmp : a.Span.StartOffset.CompareTo(b.Span.StartOffset);
            });

            for (int i = 0; i < orderedCands.Count; i++)
            {
                LocalStyleTargetCandidate cand = orderedCands[i];
                if (!cand.InheritsRaviaComponent || cand.IsAbstract)
                {
                    diagnostics.Add(new StylesheetDiagnostic(
                        "RAV094",
                        cand.FilePath,
                        cand.Span,
                        cand.TargetName ?? cand.ClassDisplayName,
                        $"[RaviaStyleTarget] on '{cand.ClassDisplayName}' is only valid on non-abstract RaviaComponent subclasses"));
                    continue;
                }

                string rawTarget = cand.TargetName ?? string.Empty;
                if (!TryNormalizeTargetName(rawTarget, effectiveAlias, out string targetKey, out string alias, out string localName, out string? nameErr))
                {
                    diagnostics.Add(new StylesheetDiagnostic(
                        "RAV094",
                        cand.FilePath,
                        cand.Span,
                        rawTarget,
                        nameErr ?? $"invalid [RaviaStyleTarget(\"{rawTarget}\")] name"));
                    continue;
                }

                var validParts = new List<string>(cand.PartNames.Length);
                var seenParts = new HashSet<string>(StringComparer.Ordinal);
                for (int p = 0; p < cand.PartNames.Length; p++)
                {
                    string part = cand.PartNames[p];
                    if (!ComponentStyleParser.IsValidSimpleIdentifier(part))
                    {
                        diagnostics.Add(new StylesheetDiagnostic(
                            "RAV095",
                            cand.FilePath,
                            cand.Span,
                            part,
                            $"invalid [RaviaStylePart(\"{part}\")] identifier on '{cand.ClassDisplayName}'"));
                        continue;
                    }

                    if (seenParts.Add(part))
                    {
                        validParts.Add(part);
                    }
                }

                validParts.Sort(StringComparer.Ordinal);
                EquatableArray<string> partsArr = EquatableArray<string>.FromList(validParts);

                if (localKeys.TryGetValue(targetKey, out (string FullKey, string DisplayName) existingClass))
                {
                    if (!string.Equals(existingClass.FullKey, cand.FullTypeKey, StringComparison.Ordinal))
                    {
                        diagnostics.Add(new StylesheetDiagnostic(
                            "RAV094",
                            cand.FilePath,
                            cand.Span,
                            targetKey,
                            $"duplicate style target '{targetKey}' exported by both '{existingClass.DisplayName}' and '{cand.ClassDisplayName}'"));
                    }

                    continue;
                }

                localKeys[targetKey] = (cand.FullTypeKey, cand.ClassDisplayName);
                aliases.Add(alias);
                var entry = new StyleManifestEntry(targetKey, alias, localName, currentAsmName, partsArr, IsCurrentAssembly: true);
                localEntriesByKey[targetKey] = entry;
                allTargets.Add(entry);

                if (handwrittenManifests.TryGetValue(targetKey, out EquatableArray<string> hwParts))
                {
                    if (!hwParts.Equals(partsArr))
                    {
                        diagnostics.Add(new StylesheetDiagnostic(
                            "RAV095",
                            cand.FilePath,
                            cand.Span,
                            targetKey,
                            $"handwritten [assembly: RaviaStyleManifest(\"{targetKey}\")] parts do not match [RaviaStylePart] declarations on '{cand.ClassDisplayName}'"));
                    }
                }
                else
                {
                    localEmit.Add(entry);
                }
            }
        }

        // Include any handwritten [assembly: RaviaStyleManifest] on current assembly not already matched to a local class.
        foreach (KeyValuePair<string, EquatableArray<string>> kv in handwrittenManifests)
        {
            if (localEntriesByKey.ContainsKey(kv.Key))
            {
                continue;
            }

            int slash = kv.Key.IndexOf('/');
            string alias = kv.Key.Substring(0, slash);
            string local = kv.Key.Substring(slash + 1);
            aliases.Add(alias);
            allTargets.Add(new StyleManifestEntry(kv.Key, alias, local, currentAsmName, kv.Value, IsCurrentAssembly: true));
        }

        // 4. Import [assembly: RaviaStyleManifest] and [assembly: RaviaStyleLibraryAlias] from referenced metadata assemblies.
        if (manifestAttrSym is not null || aliasAttrSym is not null)
        {
            foreach (IAssemblySymbol asm in compilation.SourceModule.ReferencedAssemblySymbols)
            {
                ct.ThrowIfCancellationRequested();
                string refAsmName = asm.Name ?? string.Empty;
                var seenInAsm = new HashSet<string>(StringComparer.Ordinal);
                foreach (AttributeData attr in asm.GetAttributes())
                {
                    if (aliasAttrSym is not null && SymbolEqualityComparer.Default.Equals(attr.AttributeClass, aliasAttrSym))
                    {
                        if (attr.ConstructorArguments.Length >= 1 &&
                            attr.ConstructorArguments[0].Value is string rawRefAlias &&
                            ComponentStyleParser.IsValidLibraryAlias(rawRefAlias.Trim()) &&
                            !string.Equals(rawRefAlias.Trim(), "ravia", StringComparison.OrdinalIgnoreCase))
                        {
                            aliases.Add(rawRefAlias.Trim());
                        }
                    }
                    else if (manifestAttrSym is not null && SymbolEqualityComparer.Default.Equals(attr.AttributeClass, manifestAttrSym))
                    {
                        if (TryReadManifestAttribute(attr, out string targetKey, out string? alias, out string? localName, out EquatableArray<string> parts, out _, out _) &&
                            alias is not null && localName is not null &&
                            seenInAsm.Add(targetKey))
                        {
                            aliases.Add(alias);
                            allTargets.Add(new StyleManifestEntry(targetKey, alias, localName, refAsmName, parts, IsCurrentAssembly: false));
                        }
                    }
                }
            }
        }

        // 5. Sort deterministically and check 64-bit hash uniqueness across local exported targets/parts (RAV099).
        allTargets.Sort(static (a, b) =>
        {
            int cmp = StringComparer.Ordinal.Compare(a.TargetKey, b.TargetKey);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.AssemblyName, b.AssemblyName);
        });
        localEmit.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.TargetKey, b.TargetKey));

        var sortedAliases = new List<string>(aliases);
        sortedAliases.Sort(StringComparer.Ordinal);

        CheckLocalHashCollisions(allTargets, computeHash, diagnostics);

        var table = new StyleManifestTable(
            effectiveAlias,
            EquatableArray<StyleManifestEntry>.FromList(localEmit),
            EquatableArray<StyleManifestEntry>.FromList(allTargets),
            EquatableArray<string>.FromList(sortedAliases));

        return new StyleManifestBuildResult(table, EquatableArray<StylesheetDiagnostic>.FromList(diagnostics));
    }

    public bool TryResolveTarget(
        string? alias,
        string localTarget,
        out string canonicalKey,
        out bool isPrimitive,
        out EquatableArray<string> publishedParts,
        out string? errorMessage)
    {
        canonicalKey = string.Empty;
        isPrimitive = false;
        publishedParts = EquatableArray<string>.Empty;
        errorMessage = null;

        if (alias is not null)
        {
            if (string.Equals(alias, "ravia", StringComparison.Ordinal))
            {
                if (TryResolveBuiltInPrimitive(localTarget, out string primName))
                {
                    canonicalKey = "ravia/" + primName;
                    isPrimitive = true;
                    return true;
                }

                string primSuggestion = FormatPrefixedTargetSuggestion("ravia/", localTarget, BuiltInPrimitiveSuggestionCandidates, maxDistance: 2);
                errorMessage = $"unknown built-in Ravia primitive 'ravia/{localTarget}'{primSuggestion}";
                return false;
            }

            string queryKey = alias + "/" + localTarget;
            StyleManifestEntry? found = null;
            List<string>? conflictingAssemblies = null;
            for (int i = 0; i < AllTargets.Length; i++)
            {
                StyleManifestEntry e = AllTargets[i];
                if (!string.Equals(e.TargetKey, queryKey, StringComparison.Ordinal))
                {
                    continue;
                }

                if (found is null)
                {
                    found = e;
                }
                else if (!string.Equals(found.Value.AssemblyName, e.AssemblyName, StringComparison.Ordinal))
                {
                    conflictingAssemblies ??= new List<string> { found.Value.AssemblyName };
                    if (!conflictingAssemblies.Contains(e.AssemblyName))
                    {
                        conflictingAssemblies.Add(e.AssemblyName);
                    }
                }
            }

            if (conflictingAssemblies is not null)
            {
                conflictingAssemblies.Sort(StringComparer.Ordinal);
                errorMessage = $"ambiguous qualified target '{queryKey}' is exported by multiple assemblies ({string.Join(", ", conflictingAssemblies)})";
                return false;
            }

            if (found.HasValue)
            {
                canonicalKey = found.Value.TargetKey;
                publishedParts = found.Value.Parts;
                return true;
            }

            string qualifiedSuggestion = FormatQualifiedTargetSuggestion(queryKey);
            errorMessage = $"unknown style target '{queryKey}' (no referenced library manifest exports '{queryKey}'){qualifiedSuggestion}";
            return false;
        }

        // Bare target: built-in Ravia primitives always win bare lookup.
        if (TryResolveBuiltInPrimitive(localTarget, out string barePrim))
        {
            canonicalKey = "ravia/" + barePrim;
            isPrimitive = true;
            return true;
        }

        // Non-primitive bare lookup against imported + local library manifests.
        StyleManifestEntry? single = null;
        List<string>? matches = null;
        for (int i = 0; i < AllTargets.Length; i++)
        {
            StyleManifestEntry e = AllTargets[i];
            if (!string.Equals(e.LocalTargetName, localTarget, StringComparison.Ordinal))
            {
                continue;
            }

            if (single is null)
            {
                single = e;
            }
            else if (!string.Equals(single.Value.TargetKey, e.TargetKey, StringComparison.Ordinal) ||
                     !string.Equals(single.Value.AssemblyName, e.AssemblyName, StringComparison.Ordinal))
            {
                matches ??= new List<string> { single.Value.TargetKey };
                if (!matches.Contains(e.TargetKey))
                {
                    matches.Add(e.TargetKey);
                }
            }
        }

        if (matches is not null)
        {
            matches.Sort(StringComparer.Ordinal);
            errorMessage = $"ambiguous bare style target '{localTarget}' matches multiple libraries ({string.Join(", ", matches)}); qualify with 'Alias/{localTarget}'";
            return false;
        }

        if (single.HasValue)
        {
            canonicalKey = single.Value.TargetKey;
            publishedParts = single.Value.Parts;
            return true;
        }

        string bareSuggestion = FormatBareTargetSuggestion(localTarget);
        errorMessage = $"unknown style target '{localTarget}' (not a built-in Ravia primitive and not exported by any referenced [assembly: RaviaStyleManifest]){bareSuggestion}";
        return false;
    }

    private static string FormatPrefixedTargetSuggestion(string prefix, string localTarget, string[] candidates, int maxDistance)
    {
        string? best = null;
        int bestDist = maxDistance + 1;
        for (int i = 0; i < candidates.Length; i++)
        {
            string c = candidates[i];
            if (Math.Abs(c.Length - localTarget.Length) >= bestDist)
            {
                continue;
            }

            int dist = TailwindSuggestions.ComputeDistance(localTarget, c);
            if (dist < bestDist)
            {
                bestDist = dist;
                best = c;
                if (dist == 1)
                {
                    break;
                }
            }
        }

        return best is null ? string.Empty : $" (did you mean '{prefix}{best}'?)";
    }

    private string FormatQualifiedTargetSuggestion(string queryKey)
    {
        HashSet<string> ambiguousKeys = BuildAmbiguousQualifiedTargetKeys();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var candidates = new List<string>(AllTargets.Length + BuiltInPrimitiveSuggestionCandidates.Length);
        for (int i = 0; i < AllTargets.Length; i++)
        {
            string key = AllTargets[i].TargetKey;
            if (seen.Add(key) && !ambiguousKeys.Contains(key))
            {
                candidates.Add(key);
            }
        }

        for (int i = 0; i < BuiltInPrimitiveSuggestionCandidates.Length; i++)
        {
            string key = "ravia/" + BuiltInPrimitiveSuggestionCandidates[i];
            if (seen.Add(key))
            {
                candidates.Add(key);
            }
        }

        candidates.Sort(StringComparer.Ordinal);
        return TailwindSuggestions.FormatDidYouMeanFromList(queryKey, candidates.ToArray(), maxDistance: 3);
    }

    private string FormatBareTargetSuggestion(string localTarget)
    {
        HashSet<string> ambiguousKeys = BuildAmbiguousQualifiedTargetKeys();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var candidates = new List<string>(BuiltInPrimitiveSuggestionCandidates.Length + AllTargets.Length);
        for (int i = 0; i < BuiltInPrimitiveSuggestionCandidates.Length; i++)
        {
            if (seen.Add(BuiltInPrimitiveSuggestionCandidates[i]))
            {
                candidates.Add(BuiltInPrimitiveSuggestionCandidates[i]);
            }
        }

        var localCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < AllTargets.Length; i++)
        {
            string local = AllTargets[i].LocalTargetName;
            localCounts[local] = localCounts.TryGetValue(local, out int count) ? count + 1 : 1;
        }

        for (int i = 0; i < AllTargets.Length; i++)
        {
            StyleManifestEntry e = AllTargets[i];
            if (ambiguousKeys.Contains(e.TargetKey))
            {
                continue;
            }

            string candidate = localCounts[e.LocalTargetName] == 1 && !BuiltInPrimitives.Contains(e.LocalTargetName)
                ? e.LocalTargetName
                : e.TargetKey;
            if (seen.Add(candidate))
            {
                candidates.Add(candidate);
            }
        }

        candidates.Sort(StringComparer.Ordinal);
        return TailwindSuggestions.FormatDidYouMeanFromList(localTarget, candidates.ToArray(), maxDistance: 2);
    }

    private HashSet<string> BuildAmbiguousQualifiedTargetKeys()
    {
        var firstAssemblyByKey = new Dictionary<string, string>(AllTargets.Length, StringComparer.Ordinal);
        var ambiguous = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < AllTargets.Length; i++)
        {
            StyleManifestEntry e = AllTargets[i];
            if (firstAssemblyByKey.TryGetValue(e.TargetKey, out string? firstAssembly))
            {
                if (!string.Equals(firstAssembly, e.AssemblyName, StringComparison.Ordinal))
                {
                    ambiguous.Add(e.TargetKey);
                }
            }
            else
            {
                firstAssemblyByKey[e.TargetKey] = e.AssemblyName;
            }
        }

        return ambiguous;
    }

    public static bool HasPublishedPart(EquatableArray<string> publishedParts, string partName)
    {
        for (int i = 0; i < publishedParts.Length; i++)
        {
            if (string.Equals(publishedParts[i], partName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static void CheckLocalHashCollisions(
        List<StyleManifestEntry> entries,
        StyleHashFunc computeHash,
        List<StylesheetDiagnostic> diagnostics)
    {
        var targetHashes = new Dictionary<ulong, (string Name, bool IsCurrentAssembly)>();
        var partHashes = new Dictionary<ulong, (string Name, bool IsCurrentAssembly)>();

        foreach (string prim in BuiltInPrimitives)
        {
            ulong h = computeHash("target:ravia/", prim, asciiLowercase: false);
            targetHashes[h] = ("ravia/" + prim, false);
        }

        for (int i = 0; i < entries.Count; i++)
        {
            StyleManifestEntry e = entries[i];
            ulong h = computeHash("target:", e.TargetKey, asciiLowercase: false);
            if (targetHashes.TryGetValue(h, out (string Name, bool IsCurrentAssembly) existing) &&
                !string.Equals(existing.Name, e.TargetKey, StringComparison.Ordinal))
            {
                if (e.IsCurrentAssembly || existing.IsCurrentAssembly)
                {
                    string subject = e.IsCurrentAssembly ? e.TargetKey : existing.Name;
                    string other = e.IsCurrentAssembly ? existing.Name : e.TargetKey;
                    diagnostics.Add(new StylesheetDiagnostic(
                        "RAV099",
                        string.Empty,
                        new SourceSpan(0, 1, 1, 1),
                        subject,
                        $"64-bit style identity hash collision between manifest target '{subject}' and '{other}' (hash 0x{h:X16})"));
                }
            }
            else if (!targetHashes.ContainsKey(h) || e.IsCurrentAssembly)
            {
                targetHashes[h] = (e.TargetKey, e.IsCurrentAssembly);
            }

            for (int p = 0; p < e.Parts.Length; p++)
            {
                string part = e.Parts[p];
                ulong ph = computeHash("part:", part, asciiLowercase: false);
                if (partHashes.TryGetValue(ph, out (string Name, bool IsCurrentAssembly) existingPart) &&
                    !string.Equals(existingPart.Name, part, StringComparison.Ordinal))
                {
                    if (e.IsCurrentAssembly || existingPart.IsCurrentAssembly)
                    {
                        string subject = e.IsCurrentAssembly ? part : existingPart.Name;
                        string other = e.IsCurrentAssembly ? existingPart.Name : part;
                        diagnostics.Add(new StylesheetDiagnostic(
                            "RAV099",
                            string.Empty,
                            new SourceSpan(0, 1, 1, 1),
                            subject,
                            $"64-bit style identity hash collision between manifest part '{subject}' and '{other}' (hash 0x{ph:X16})"));
                    }
                }
                else if (!partHashes.ContainsKey(ph) || e.IsCurrentAssembly)
                {
                    partHashes[ph] = (part, e.IsCurrentAssembly);
                }
            }
        }
    }

    private static bool TryNormalizeTargetName(
        string rawTarget,
        string defaultAlias,
        out string targetKey,
        out string alias,
        out string localName,
        out string? error)
    {
        targetKey = string.Empty;
        alias = string.Empty;
        localName = string.Empty;
        error = null;

        if (string.IsNullOrWhiteSpace(rawTarget))
        {
            error = "[RaviaStyleTarget] target name must not be empty";
            return false;
        }

        int slash = rawTarget.IndexOf('/');
        if (slash >= 0)
        {
            if (rawTarget.IndexOf('/', slash + 1) >= 0)
            {
                error = $"invalid [RaviaStyleTarget(\"{rawTarget}\")] (at most one '/' separator is allowed)";
                return false;
            }

            alias = rawTarget.Substring(0, slash);
            localName = rawTarget.Substring(slash + 1);
            if (string.Equals(alias, "ravia", StringComparison.OrdinalIgnoreCase))
            {
                error = $"[RaviaStyleTarget(\"{rawTarget}\")] cannot use reserved library alias 'ravia'";
                return false;
            }

            if (!ComponentStyleParser.IsValidLibraryAlias(alias) || !ComponentStyleParser.IsValidSimpleIdentifier(localName))
            {
                error = $"invalid qualified [RaviaStyleTarget(\"{rawTarget}\")] name";
                return false;
            }

            targetKey = alias + "/" + localName;
            return true;
        }

        if (!ComponentStyleParser.IsValidSimpleIdentifier(rawTarget))
        {
            error = $"invalid [RaviaStyleTarget(\"{rawTarget}\")] identifier";
            return false;
        }

        if (string.IsNullOrWhiteSpace(defaultAlias) || !ComponentStyleParser.IsValidLibraryAlias(defaultAlias))
        {
            error = $"cannot qualify [RaviaStyleTarget(\"{rawTarget}\")] because assembly alias '{defaultAlias}' is invalid; declare [assembly: RaviaStyleLibraryAlias(\"...\")]";
            return false;
        }

        alias = defaultAlias;
        localName = rawTarget;
        targetKey = alias + "/" + localName;
        return true;
    }

    private static bool TryReadManifestAttribute(
        AttributeData attr,
        out string targetKey,
        out string? alias,
        out string? localName,
        out EquatableArray<string> parts,
        out string errorId,
        out string? error)
    {
        targetKey = string.Empty;
        alias = null;
        localName = null;
        parts = EquatableArray<string>.Empty;
        errorId = "RAV094";
        error = null;

        if (attr.ConstructorArguments.Length < 1 || attr.ConstructorArguments[0].Value is not string rawKey)
        {
            error = "malformed [assembly: RaviaStyleManifest] attribute";
            return false;
        }

        targetKey = rawKey.Trim();
        int slash = targetKey.IndexOf('/');
        if (slash <= 0 || slash == targetKey.Length - 1 || targetKey.IndexOf('/', slash + 1) >= 0)
        {
            error = $"[assembly: RaviaStyleManifest(\"{targetKey}\")] must use qualified 'Alias/Target' format";
            return false;
        }

        alias = targetKey.Substring(0, slash);
        localName = targetKey.Substring(slash + 1);
        if (string.Equals(alias, "ravia", StringComparison.OrdinalIgnoreCase))
        {
            error = $"[assembly: RaviaStyleManifest(\"{targetKey}\")] cannot use reserved library alias 'ravia'";
            return false;
        }

        if (!ComponentStyleParser.IsValidLibraryAlias(alias) || !ComponentStyleParser.IsValidSimpleIdentifier(localName))
        {
            error = $"invalid [assembly: RaviaStyleManifest(\"{targetKey}\")] identifier";
            return false;
        }

        string? rawParts = attr.ConstructorArguments.Length >= 2 ? attr.ConstructorArguments[1].Value as string : null;
        if (!string.IsNullOrWhiteSpace(rawParts))
        {
            string[] split = rawParts!.Split('|');
            var partList = new List<string>(split.Length);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < split.Length; i++)
            {
                string p = split[i].Trim();
                if (p.Length == 0)
                {
                    continue;
                }

                if (!ComponentStyleParser.IsValidSimpleIdentifier(p))
                {
                    errorId = "RAV095";
                    error = $"invalid part identifier '{p}' in [assembly: RaviaStyleManifest(\"{targetKey}\")]";
                    return false;
                }

                if (seen.Add(p))
                {
                    partList.Add(p);
                }
            }

            partList.Sort(StringComparer.Ordinal);
            parts = EquatableArray<string>.FromList(partList);
        }

        return true;
    }

    private static bool InheritsFromRaviaComponent(INamedTypeSymbol typeSymbol)
    {
        INamedTypeSymbol? cur = typeSymbol.BaseType;
        while (cur is not null)
        {
            if (string.Equals(cur.Name, "RaviaComponent", StringComparison.Ordinal) &&
                string.Equals(cur.ContainingNamespace?.ToDisplayString(), "Ravia", StringComparison.Ordinal))
            {
                return true;
            }

            cur = cur.BaseType;
        }

        return false;
    }

    private static void GetAttributeLocation(AttributeData attr, out string filePath, out SourceSpan span)
    {
        SyntaxNode? syntax = attr.ApplicationSyntaxReference?.GetSyntax();
        if (syntax is null)
        {
            filePath = string.Empty;
            span = new SourceSpan(0, 1, 1, 1);
            return;
        }

        Location loc = syntax.GetLocation();
        FileLinePositionSpan lineSpan = loc.GetLineSpan();
        filePath = lineSpan.Path ?? string.Empty;
        span = new SourceSpan(
            loc.SourceSpan.Start,
            Math.Max(1, loc.SourceSpan.Length),
            lineSpan.StartLinePosition.Line + 1,
            lineSpan.StartLinePosition.Character + 1);
    }
}
