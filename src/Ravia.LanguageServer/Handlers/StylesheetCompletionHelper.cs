using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;
using Ravia.LanguageServer.Projection;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;

namespace Ravia.LanguageServer.Handlers;

/// <summary>
/// Schema-driven completion provider for <c>.ravia.css</c>, <c>ravia.theme.css</c>, and M16 style
/// selectors (<c>Class</c> public classes, <c>Variant</c>/<c>StyleVariant</c>, <c>&lt;StyleScope Name&gt;</c>,
/// and custom-component <c>StyleVariant</c>/<c>Unstyled</c> attributes) inside <c>.ravia</c> markup.
/// </summary>
internal static class StylesheetCompletionHelper
{
    private static readonly string[] AllElevenColorPrefixes =
    {
        "bg-", "text-", "border-", "ring-", "shadow-",
        "from-", "via-", "to-",
        "shadow-inner-", "ring-glow-", "shimmer-",
    };

    private static readonly string[] BreakpointPrefixes = { "sm:", "md:", "lg:", "xl:" };
    private static readonly string[] PrimitiveStatePrefixes = { "hover:", "focus:", "active:" };
    private static readonly string[] LibraryStatePrefixes = { "hover:", "focus:", "active:", "disabled:" };

    public static async Task<LspCompletionList> CompleteStylesheetOrThemeAsync(
        OpenDocument document,
        LspPosition position,
        IRoslynWorkspace workspace,
        CancellationToken ct)
    {
        int offset = document.Positions.GetOffset(position);
        bool isThemeCss = document.Kind == OpenDocumentKind.ThemeCss;
        StylesheetCursorContext cursor = StylesheetCursorScanner.Detect(document.Text, offset, isThemeCss);
        if (cursor.Kind == StylesheetCursorKind.None)
        {
            return new LspCompletionList();
        }

        StylesheetIdeContext ctx = await workspace.GetStylesheetContextAsync(document, ct).ConfigureAwait(false);
        LspRange replaceRange = document.Positions.GetRange(cursor.ReplaceStart, cursor.ReplaceLength);
        var items = new List<LspCompletionItem>(48);

        switch (cursor.Kind)
        {
            case StylesheetCursorKind.TopLevelSelector:
                CompleteTopLevelSelector(items, cursor, replaceRange, ctx, isThemeCss);
                break;

            case StylesheetCursorKind.TargetAliasMember:
                CompleteTargetAliasMembers(items, cursor, replaceRange, ctx);
                break;

            case StylesheetCursorKind.TargetVariant:
                CompleteTargetVariants(items, cursor, replaceRange, ctx);
                break;

            case StylesheetCursorKind.ScopeName:
                CompleteScopeNames(items, cursor.Prefix, replaceRange, ctx);
                break;

            case StylesheetCursorKind.InsideTargetRule:
            case StylesheetCursorKind.InsideClassRule:
            case StylesheetCursorKind.InsidePartRule:
                CompleteRuleBodyProperties(items, cursor, replaceRange, ctx);
                break;

            case StylesheetCursorKind.PartName:
                CompletePublishedParts(items, cursor, replaceRange, ctx);
                break;

            case StylesheetCursorKind.PropertyValue:
                CompletePropertyValues(items, cursor, replaceRange, ctx, document.FilePath);
                break;

            case StylesheetCursorKind.VarToken:
                CompleteVarTokens(items, cursor, replaceRange, ctx, document.FilePath, isThemeCss);
                break;

            case StylesheetCursorKind.ApplyToken:
                CompleteApplyTokens(items, cursor, replaceRange, ctx, document);
                break;

            case StylesheetCursorKind.ThemeBlockProperty:
                CompleteThemeBlockProperties(items, cursor, replaceRange, ctx, isThemeCss);
                break;

            case StylesheetCursorKind.ThemeBlockValue:
                CompleteThemeBlockValues(items, cursor, replaceRange, ctx, document.FilePath);
                break;
        }

        return new LspCompletionList { Items = items };
    }

    public static void AppendPublicClassesToTailwindCompletions(
        List<LspCompletionItem> items,
        string variantPrefix,
        string tokenPrefix,
        LspRange replaceRange,
        StylesheetIdeContext? stylesheets)
    {
        if (stylesheets is null || !stylesheets.PublicCatalog.HasStylesheets || variantPrefix.Length > 0)
        {
            return;
        }

        EquatableArray<PublicClassCatalogEntry> classes = stylesheets.PublicCatalog.Classes;
        for (int i = 0; i < classes.Length; i++)
        {
            PublicClassCatalogEntry entry = classes[i];
            if (tokenPrefix.Length > 0 && !entry.Name.StartsWith(tokenPrefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string detail = entry.IsCompleteAcrossAllSystems
                ? "Public stylesheet class (all systems)"
                : $"Stylesheet class (missing in: {JoinArray(entry.MissingSystems)})";
            items.Add(new LspCompletionItem
            {
                Label = entry.Name,
                Kind = LspCompletionItemKind.Class,
                Detail = detail,
                Documentation = new LspMarkupContent { Value = $"Public M16 stylesheet class `.{entry.Name}`." },
                TextEdit = new LspTextEdit { Range = replaceRange, NewText = entry.Name },
                SortText = "05_" + entry.Name,
            });
        }
    }

    public static async Task<LspCompletionList> CompleteStyleVariantValueAsync(
        OpenDocument document,
        CursorContext ctx,
        IRoslynWorkspace workspace,
        CancellationToken ct)
    {
        var items = new List<LspCompletionItem>();
        if (string.IsNullOrWhiteSpace(ctx.TargetTagName))
        {
            return new LspCompletionList { Items = items };
        }

        SemanticSnapshot? snapshot = await workspace.GetSemanticSnapshotAsync(document, ct: ct).ConfigureAwait(false);
        StylesheetIdeContext stylesheets = snapshot?.Stylesheets
            ?? await workspace.GetStylesheetContextAsync(document, ct).ConfigureAwait(false);
        if (!stylesheets.PublicCatalog.HasStylesheets)
        {
            return new LspCompletionList { Items = items };
        }

        string? canonicalTarget = ResolveCanonicalTargetForMarkupTag(
            ctx.TargetTagName!,
            ctx.AttributeName,
            document,
            snapshot);
        if (canonicalTarget is null)
        {
            return new LspCompletionList { Items = items };
        }

        LspRange replaceRange = document.Positions.GetRange(ctx.ReplaceStart, ctx.ReplaceLength);
        EquatableArray<TargetVariantCatalogEntry> variants = stylesheets.PublicCatalog.Variants;
        for (int i = 0; i < variants.Length; i++)
        {
            TargetVariantCatalogEntry v = variants[i];
            if (!string.Equals(v.CanonicalTarget, canonicalTarget, StringComparison.Ordinal))
            {
                continue;
            }

            if (ctx.Prefix.Length > 0 && !v.VariantName.StartsWith(ctx.Prefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string detail = v.IsCompleteAcrossAllSystems
                ? $"Style variant for {canonicalTarget}"
                : $"Style variant for {canonicalTarget} (missing in: {JoinArray(v.MissingSystems)})";
            items.Add(new LspCompletionItem
            {
                Label = v.VariantName,
                Kind = LspCompletionItemKind.Value,
                Detail = detail,
                TextEdit = new LspTextEdit { Range = replaceRange, NewText = v.VariantName },
                SortText = "0_" + v.VariantName,
            });
        }

        return new LspCompletionList { Items = items };
    }

    public static async Task<LspCompletionList> CompleteStyleScopeNameAsync(
        OpenDocument document,
        CursorContext ctx,
        IRoslynWorkspace workspace,
        CancellationToken ct)
    {
        SemanticSnapshot? snapshot = await workspace.GetSemanticSnapshotAsync(document, ct: ct).ConfigureAwait(false);
        StylesheetIdeContext stylesheets = snapshot?.Stylesheets
            ?? await workspace.GetStylesheetContextAsync(document, ct).ConfigureAwait(false);

        var items = new List<LspCompletionItem>();
        LspRange replaceRange = document.Positions.GetRange(ctx.ReplaceStart, ctx.ReplaceLength);
        CompleteScopeNames(items, ctx.Prefix, replaceRange, stylesheets);
        return new LspCompletionList { Items = items };
    }

    public static void AppendCustomComponentStyleAttributes(
        List<LspCompletionItem> items,
        HashSet<string> seenAttrs,
        string prefix,
        ComponentDescriptor compDesc,
        bool hasMetadata)
    {
        if (!hasMetadata || compDesc.StyleTargetKey is null)
        {
            return;
        }

        if (seenAttrs.Add("StyleVariant") &&
            (prefix.Length == 0 || "StyleVariant".StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
        {
            items.Add(new LspCompletionItem
            {
                Label = "StyleVariant",
                Kind = LspCompletionItemKind.Property,
                Detail = $"M16 style variant selector for {compDesc.StyleTargetKey}",
            });
        }

        if (!compDesc.HasNonStyleVariantParameter &&
            seenAttrs.Add("Variant") &&
            (prefix.Length == 0 || "Variant".StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
        {
            items.Add(new LspCompletionItem
            {
                Label = "Variant",
                Kind = LspCompletionItemKind.Property,
                Detail = $"M16 style variant selector for {compDesc.StyleTargetKey}",
            });
        }

        if (seenAttrs.Add("Unstyled") &&
            (prefix.Length == 0 || "Unstyled".StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
        {
            items.Add(new LspCompletionItem
            {
                Label = "Unstyled",
                Kind = LspCompletionItemKind.Property,
                Detail = $"Opt {compDesc.StyleTargetKey} out of active design system defaults (bool)",
            });
        }
    }

    internal static string? ResolveCanonicalTargetForMarkupTag(
        string tagName,
        string? attributeName,
        OpenDocument document,
        SemanticSnapshot? snapshot) =>
        ResolveCanonicalTargetForMarkupTag(
            tagName,
            attributeName,
            snapshot?.EffectiveNamespace ?? document.Parsed.Namespace,
            document.Parsed.Usings,
            snapshot is not null ? snapshot.ComponentMetadata : ComponentMetadataTable.Empty);

    internal static string? ResolveCanonicalTargetForMarkupTag(
        string tagName,
        string? attributeName,
        string pageNamespace,
        EquatableArray<string> pageUsings,
        ComponentMetadataTable compMeta)
    {
        if (StyleManifestTable.TryResolveBuiltInPrimitive(tagName, out string canonicalPrim))
        {
            return "ravia/" + canonicalPrim;
        }

        if (compMeta.IsEmpty)
        {
            return null;
        }

        // For unqualified tags that do not match in the current namespace hierarchy, reject when
        // >= 2 distinct explicit @using namespaces declare a matching component (CS0104 ambiguity).
        // Probe ONLY `pageNamespace` and its enclosing parent namespaces via qualified lookups so
        // fallback types in `Ravia` or the global namespace never bypass the ambiguity check.
        if (tagName.IndexOf('.') < 0 && pageUsings.Length > 1)
        {
            bool inCurrentNs = false;
            if (!string.IsNullOrEmpty(pageNamespace))
            {
                string nsProbe = pageNamespace.StartsWith("global::", StringComparison.Ordinal)
                    ? pageNamespace.Substring("global::".Length)
                    : pageNamespace;
                while (!string.IsNullOrEmpty(nsProbe))
                {
                    string qualifiedProbe = nsProbe + "." + tagName;
                    bool foundInNs = compMeta.TryResolveComponent(
                        qualifiedProbe,
                        string.Empty,
                        EquatableArray<string>.Empty,
                        null,
                        out _,
                        out bool curAmbigGen,
                        out bool curCrossAmbig);
                    if (foundInNs || curAmbigGen || curCrossAmbig)
                    {
                        if (curAmbigGen || curCrossAmbig)
                        {
                            return null;
                        }

                        inCurrentNs = true;
                        break;
                    }

                    int dot = nsProbe.LastIndexOf('.');
                    nsProbe = dot > 0 ? nsProbe.Substring(0, dot) : string.Empty;
                }
            }

            if (!inCurrentNs)
            {
                int usingMatches = 0;
                var seenNamespaces = new HashSet<string>(StringComparer.Ordinal);
                for (int u = 0; u < pageUsings.Length; u++)
                {
                    string usingNs = pageUsings[u];
                    if (usingNs.StartsWith("global::", StringComparison.Ordinal))
                    {
                        usingNs = usingNs.Substring("global::".Length);
                    }

                    if (string.IsNullOrEmpty(usingNs) || !seenNamespaces.Add(usingNs)) continue;
                    string qualified = usingNs + "." + tagName;
                    bool matched = compMeta.TryResolveComponent(qualified, string.Empty, EquatableArray<string>.Empty, null, out _, out bool ambigGen, out bool crossAmbig);
                    if ((matched || ambigGen || crossAmbig) && ++usingMatches > 1)
                    {
                        return null;
                    }
                }
            }
        }

        if (!compMeta.TryResolveComponent(tagName, pageNamespace, pageUsings, null, out ComponentDescriptor compDesc, out bool isAmbigGeneric, out bool isCrossAsmAmbig) ||
            isAmbigGeneric || isCrossAsmAmbig || compDesc.StyleTargetKey is null)
        {
            return null;
        }

        if (string.Equals(attributeName, "Variant", StringComparison.Ordinal) && compDesc.HasNonStyleVariantParameter)
        {
            return null;
        }

        return compDesc.StyleTargetKey;
    }

    private static void CompleteTopLevelSelector(
        List<LspCompletionItem> items,
        StylesheetCursorContext cursor,
        LspRange replaceRange,
        StylesheetIdeContext ctx,
        bool isThemeCss)
    {
        string prefix = cursor.Prefix;
        if (isThemeCss)
        {
            AddIfMatch(items, "@theme", prefix, replaceRange, LspCompletionItemKind.Keyword, "Base light @theme token declarations", "00_theme");
            AddIfMatch(items, "@theme dark", prefix, replaceRange, LspCompletionItemKind.Keyword, "Dark-scheme @theme color overrides", "01_theme_dark");
            return;
        }

        if (cursor.EnclosingScopeName is null)
        {
            AddIfMatch(items, "@theme", prefix, replaceRange, LspCompletionItemKind.Keyword, "Per-system non-color @theme token overrides", "00_theme");
            AddIfMatch(items, "@scope", prefix, replaceRange, LspCompletionItemKind.Keyword, "Named lexical style scope block", "01_scope");
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string prim in StyleManifestTable.BuiltInPrimitiveNamesForTest)
        {
            if (seen.Add(prim))
            {
                AddIfMatch(items, prim, prefix, replaceRange, LspCompletionItemKind.Class, $"Built-in Ravia primitive (ravia/{prim})", "10_" + prim);
            }
        }

        AddIfMatch(items, "ravia/", prefix, replaceRange, LspCompletionItemKind.Interface, "Built-in Ravia primitive library alias", "15_ravia/");

        for (int i = 0; i < ctx.ManifestTable.KnownAliases.Length; i++)
        {
            string alias = ctx.ManifestTable.KnownAliases[i];
            AddIfMatch(items, alias + "/", prefix, replaceRange, LspCompletionItemKind.Interface, $"Library style alias '{alias}'", "16_" + alias);
        }

        for (int i = 0; i < ctx.ManifestTable.AllTargets.Length; i++)
        {
            StyleManifestEntry entry = ctx.ManifestTable.AllTargets[i];
            if (seen.Add(entry.TargetKey) &&
                ctx.ManifestTable.TryResolveTarget(entry.LibraryAlias, entry.LocalTargetName, out _, out _, out _, out _))
            {
                string partsNote = entry.Parts.IsEmpty ? "no parts" : $"parts: {JoinArray(entry.Parts)}";
                AddIfMatch(items, entry.TargetKey, prefix, replaceRange, LspCompletionItemKind.Class, $"Library target from {entry.AssemblyName} ({partsNote})", "20_" + entry.TargetKey);
            }

            if (ctx.ManifestTable.TryResolveTarget(null, entry.LocalTargetName, out string bareCanonical, out _, out _, out _) &&
                string.Equals(bareCanonical, entry.TargetKey, StringComparison.Ordinal) &&
                seen.Add(entry.LocalTargetName))
            {
                AddIfMatch(items, entry.LocalTargetName, prefix, replaceRange, LspCompletionItemKind.Class, $"Target '{entry.TargetKey}' ({entry.AssemblyName})", "21_" + entry.LocalTargetName);
            }
        }

        if (cursor.EnclosingScopeName is null)
        {
            for (int i = 0; i < ctx.PublicCatalog.Classes.Length; i++)
            {
                string cls = "." + ctx.PublicCatalog.Classes[i].Name;
                if (seen.Add(cls))
                {
                    AddIfMatch(items, cls, prefix, replaceRange, LspCompletionItemKind.Class, "Cross-system stylesheet class", "30_" + cls);
                }
            }
        }
    }

    private static void CompleteTargetAliasMembers(
        List<LspCompletionItem> items,
        StylesheetCursorContext cursor,
        LspRange replaceRange,
        StylesheetIdeContext ctx)
    {
        if (string.IsNullOrEmpty(cursor.TargetAlias)) return;
        string alias = cursor.TargetAlias!;
        if (string.Equals(alias, "ravia", StringComparison.Ordinal))
        {
            foreach (string prim in StyleManifestTable.BuiltInPrimitiveNamesForTest)
            {
                AddIfMatch(items, prim, cursor.Prefix, replaceRange, LspCompletionItemKind.Class, $"Built-in Ravia primitive ravia/{prim}", "0_" + prim);
            }

            return;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < ctx.ManifestTable.AllTargets.Length; i++)
        {
            StyleManifestEntry entry = ctx.ManifestTable.AllTargets[i];
            if (string.Equals(entry.LibraryAlias, alias, StringComparison.Ordinal) &&
                seen.Add(entry.LocalTargetName) &&
                ctx.ManifestTable.TryResolveTarget(alias, entry.LocalTargetName, out _, out _, out _, out _))
            {
                AddIfMatch(items, entry.LocalTargetName, cursor.Prefix, replaceRange, LspCompletionItemKind.Class, $"{entry.TargetKey} ({entry.AssemblyName})", "0_" + entry.LocalTargetName);
            }
        }
    }

    private static void CompleteTargetVariants(
        List<LspCompletionItem> items,
        StylesheetCursorContext cursor,
        LspRange replaceRange,
        StylesheetIdeContext ctx)
    {
        if (string.IsNullOrEmpty(cursor.TargetLocalName)) return;
        if (!ctx.ManifestTable.TryResolveTarget(cursor.TargetAlias, cursor.TargetLocalName!, out string canonical, out _, out _, out _))
        {
            return;
        }

        for (int i = 0; i < ctx.PublicCatalog.Variants.Length; i++)
        {
            TargetVariantCatalogEntry v = ctx.PublicCatalog.Variants[i];
            if (string.Equals(v.CanonicalTarget, canonical, StringComparison.Ordinal))
            {
                AddIfMatch(items, v.VariantName, cursor.Prefix, replaceRange, LspCompletionItemKind.Value, $"Variant on {canonical}", "0_" + v.VariantName);
            }
        }
    }

    private static void CompleteScopeNames(
        List<LspCompletionItem> items,
        string prefix,
        LspRange replaceRange,
        StylesheetIdeContext ctx)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < ctx.PublicCatalog.Scopes.Length; i++)
        {
            ScopeCatalogEntry sc = ctx.PublicCatalog.Scopes[i];
            if (seen.Add(sc.Name))
            {
                string detail = sc.IsCompleteAcrossAllSystems
                    ? "Public style scope (all systems)"
                    : $"Style scope (missing in: {JoinArray(sc.MissingSystems)})";
                AddIfMatch(items, sc.Name, prefix, replaceRange, LspCompletionItemKind.Value, detail, "0_" + sc.Name);
            }
        }

        for (int i = 0; i < ctx.ScopeDecls.Count; i++)
        {
            string name = ctx.ScopeDecls[i].ScopeName;
            if (seen.Add(name))
            {
                AddIfMatch(items, name, prefix, replaceRange, LspCompletionItemKind.Value, "Declared @scope", "1_" + name);
            }
        }
    }

    private static void CompleteRuleBodyProperties(
        List<LspCompletionItem> items,
        StylesheetCursorContext cursor,
        LspRange replaceRange,
        StylesheetIdeContext ctx)
    {
        AddIfMatch(items, "@apply", cursor.Prefix, replaceRange, LspCompletionItemKind.Keyword, "Compose Tailwind utilities and local .class helpers", "00_apply");

        if (cursor.Kind == StylesheetCursorKind.InsideTargetRule &&
            !string.IsNullOrEmpty(cursor.TargetLocalName) &&
            ctx.ManifestTable.TryResolveTarget(cursor.TargetAlias, cursor.TargetLocalName!, out _, out bool isPrimitive, out EquatableArray<string> parts, out _) &&
            !isPrimitive &&
            !parts.IsEmpty)
        {
            AddIfMatch(items, "@part", cursor.Prefix, replaceRange, LspCompletionItemKind.Keyword, $"Style published component part ({JoinArray(parts)})", "01_part");
        }

        for (int i = 0; i < StylePropertySchema.Entries.Length; i++)
        {
            StylePropertySchemaEntry entry = StylePropertySchema.Entries[i];
            if (entry.CanonicalName.StartsWith("@apply:", StringComparison.Ordinal))
            {
                continue;
            }

            string detail = $"{entry.Family} ({entry.Impact})";
            AddIfMatch(items, entry.CanonicalName, cursor.Prefix, replaceRange, LspCompletionItemKind.Property, detail, "10_" + entry.CanonicalName);
            if (entry.Alias is not null)
            {
                AddIfMatch(items, entry.Alias, cursor.Prefix, replaceRange, LspCompletionItemKind.Property, $"Alias for '{entry.CanonicalName}' ({entry.Impact})", "11_" + entry.Alias);
            }
        }
    }

    private static void CompletePublishedParts(
        List<LspCompletionItem> items,
        StylesheetCursorContext cursor,
        LspRange replaceRange,
        StylesheetIdeContext ctx)
    {
        if (string.IsNullOrEmpty(cursor.TargetLocalName)) return;
        if (!ctx.ManifestTable.TryResolveTarget(cursor.TargetAlias, cursor.TargetLocalName!, out string canonical, out bool isPrimitive, out EquatableArray<string> parts, out _) ||
            isPrimitive)
        {
            return;
        }

        for (int i = 0; i < parts.Length; i++)
        {
            AddIfMatch(items, parts[i], cursor.Prefix, replaceRange, LspCompletionItemKind.Property, $"Published [RaviaStylePart] on {canonical}", "0_" + parts[i]);
        }
    }

    private static void CompletePropertyValues(
        List<LspCompletionItem> items,
        StylesheetCursorContext cursor,
        LspRange replaceRange,
        StylesheetIdeContext ctx,
        string activeFilePath)
    {
        if (string.IsNullOrEmpty(cursor.PropertyName) ||
            !StylePropertySchema.TryGetProperty(cursor.PropertyName!, out StylePropertySchemaEntry entry))
        {
            return;
        }

        string[] keywords = entry.ValueKind switch
        {
            StylePropertyValueKind.FlexDirectionEnum => new[] { "row", "column", "row-reverse", "column-reverse" },
            StylePropertyValueKind.AlignItemsEnum => new[] { "stretch", "flex-start", "start", "flex-end", "end", "center" },
            StylePropertyValueKind.JustifyContentEnum => new[] { "flex-start", "start", "flex-end", "end", "center", "space-between", "space-around", "space-evenly" },
            StylePropertyValueKind.FontWeightEnum => new[] { "100", "200", "300", "400", "500", "600", "700", "800", "900", "normal", "medium", "semibold", "bold" },
            StylePropertyValueKind.DimensionPxPercentAuto => new[] { "auto" },
            StylePropertyValueKind.LineHeightValue => new[] { "normal" },
            StylePropertyValueKind.ColorValue => new[] { "transparent" },
            _ => Array.Empty<string>(),
        };

        for (int i = 0; i < keywords.Length; i++)
        {
            AddIfMatch(items, keywords[i], cursor.Prefix, replaceRange, LspCompletionItemKind.Value, $"Valid '{entry.CanonicalName}' keyword", "0_" + keywords[i]);
        }

        if (entry.ValueKind is StylePropertyValueKind.ColorValue
            or StylePropertyValueKind.DimensionPxPercentAuto
            or StylePropertyValueKind.NonNegativeSpacingShorthand
            or StylePropertyValueKind.SignedSpacingShorthand
            or StylePropertyValueKind.NonNegativeLengthPx
            or StylePropertyValueKind.SignedLengthPx
            or StylePropertyValueKind.PositiveLengthPx
            or StylePropertyValueKind.LineHeightValue
            or StylePropertyValueKind.RadiusShorthand)
        {
            ThemeTokenKind expectedKind = GetExpectedTokenKind(entry);
            foreach ((string cssName, string detail) in EnumerateTokensOfKind(expectedKind, ctx, activeFilePath))
            {
                string varExpr = $"var({cssName})";
                AddIfMatch(items, varExpr, cursor.Prefix, replaceRange,
                    expectedKind == ThemeTokenKind.Color ? LspCompletionItemKind.Color : LspCompletionItemKind.Variable,
                    detail, "1_" + cssName);
            }
        }
    }

    private static void CompleteVarTokens(
        List<LspCompletionItem> items,
        StylesheetCursorContext cursor,
        LspRange replaceRange,
        StylesheetIdeContext ctx,
        string activeFilePath,
        bool isThemeCss)
    {
        ThemeTokenKind? expectedKind = null;
        if (!string.IsNullOrEmpty(cursor.PropertyName))
        {
            if (cursor.PropertyName!.StartsWith("--", StringComparison.Ordinal))
            {
                if (StylePropertySchema.TryClassifyThemeToken(cursor.PropertyName!, out ThemeTokenKind declKind, out _))
                {
                    expectedKind = declKind;
                }
            }
            else if (StylePropertySchema.TryGetProperty(cursor.PropertyName!, out StylePropertySchemaEntry entry))
            {
                expectedKind = GetExpectedTokenKind(entry);
            }
        }

        if (!expectedKind.HasValue)
        {
            return;
        }

        // CustomThemeParser requires hex literals for --color-* inside @theme / @theme dark (var(--color-*) is forbidden).
        if (expectedKind.Value == ThemeTokenKind.Color &&
            (isThemeCss || (cursor.PropertyName?.StartsWith("--color-", StringComparison.Ordinal) ?? false)))
        {
            return;
        }

        foreach ((string cssName, string detail) in EnumerateTokensOfKind(expectedKind.Value, ctx, activeFilePath))
        {
            if (string.Equals(cssName, cursor.PropertyName, StringComparison.Ordinal))
            {
                continue;
            }

            AddIfMatch(
                items,
                cssName,
                cursor.Prefix,
                replaceRange,
                expectedKind.Value == ThemeTokenKind.Color ? LspCompletionItemKind.Color : LspCompletionItemKind.Variable,
                detail,
                "0_" + cssName);
        }
    }

    private static void CompleteApplyTokens(
        List<LspCompletionItem> items,
        StylesheetCursorContext cursor,
        LspRange replaceRange,
        StylesheetIdeContext ctx,
        OpenDocument document)
    {
        bool allowDisabledPrefix = true;
        if (!string.IsNullOrEmpty(cursor.TargetLocalName) &&
            ctx.ManifestTable.TryResolveTarget(cursor.TargetAlias, cursor.TargetLocalName!, out _, out bool isPrimitive, out _, out _) &&
            isPrimitive)
        {
            allowDisabledPrefix = false;
        }

        string rawPrefix = cursor.Prefix;
        string variantPrefix = string.Empty;
        string tokenPrefix = rawPrefix;
        int colonIdx = rawPrefix.LastIndexOf(':');
        string[] statePrefixes = allowDisabledPrefix ? LibraryStatePrefixes : PrimitiveStatePrefixes;

        if (colonIdx >= 0)
        {
            variantPrefix = rawPrefix.Substring(0, colonIdx + 1);
            tokenPrefix = rawPrefix.Substring(colonIdx + 1);
            if (Array.IndexOf(BreakpointPrefixes, variantPrefix) >= 0)
            {
                for (int i = 0; i < statePrefixes.Length; i++)
                {
                    string stacked = variantPrefix + statePrefixes[i];
                    if (statePrefixes[i].StartsWith(tokenPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        items.Add(new LspCompletionItem
                        {
                            Label = stacked,
                            Kind = LspCompletionItemKind.Keyword,
                            Detail = "Responsive state prefix",
                            TextEdit = new LspTextEdit { Range = replaceRange, NewText = stacked },
                            SortText = "00_" + stacked,
                        });
                    }
                }
            }
        }
        else
        {
            for (int i = 0; i < BreakpointPrefixes.Length; i++)
            {
                AddIfMatch(items, BreakpointPrefixes[i], rawPrefix, replaceRange, LspCompletionItemKind.Keyword, "Responsive breakpoint prefix", "00_" + BreakpointPrefixes[i]);
            }

            for (int i = 0; i < statePrefixes.Length; i++)
            {
                AddIfMatch(items, statePrefixes[i], rawPrefix, replaceRange, LspCompletionItemKind.Keyword, "Interactive state prefix", "01_" + statePrefixes[i]);
            }

            // Local .class helpers declared in the current .ravia.css file (excluding enclosing class to prevent self-cycle).
            if (document.ParsedStylesheet.HasValue)
            {
                ParsedStylesheetDocument parsed = document.ParsedStylesheet.Value;
                var seenClasses = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < parsed.Blocks.Length; i++)
                {
                    ParsedStyleBlock blk = parsed.Blocks[i];
                    if (blk.Kind != ParsedStyleRuleKind.ClassHelper) continue;
                    if (string.Equals(blk.Name, cursor.EnclosingClassName, StringComparison.Ordinal)) continue;
                    if (seenClasses.Add(blk.Name))
                    {
                        AddIfMatch(items, blk.Name, rawPrefix, replaceRange, LspCompletionItemKind.Class, "Local stylesheet .class helper", "02_" + blk.Name);
                    }
                }
            }
        }

        string[] vocab = TailwindTokenTables.KnownSuggestionVocabulary;
        for (int i = 0; i < vocab.Length; i++)
        {
            string tok = vocab[i];
            if (tokenPrefix.Length > 0 && !tok.StartsWith(tokenPrefix, StringComparison.OrdinalIgnoreCase)) continue;
            string full = variantPrefix + tok;
            items.Add(new LspCompletionItem
            {
                Label = full,
                Kind = LspCompletionItemKind.Value,
                Detail = "Ravia Tailwind utility",
                Documentation = new LspMarkupContent { Value = TailwindTokenDescriptions.DescribeToken(full, ctx.CustomTheme) },
                TextEdit = new LspTextEdit { Range = replaceRange, NewText = full },
                SortText = "10_" + full,
            });
        }

        if (ctx.CustomTheme.HasColors)
        {
            for (int i = 0; i < ctx.CustomTheme.Colors.Length; i++)
            {
                CustomThemeColorEntry color = ctx.CustomTheme.Colors[i];
                if (color.IsBuiltInOverride) continue;
                for (int p = 0; p < AllElevenColorPrefixes.Length; p++)
                {
                    string tok = AllElevenColorPrefixes[p] + color.TokenName;
                    if (tokenPrefix.Length > 0 && !tok.StartsWith(tokenPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                    string full = variantPrefix + tok;
                    items.Add(new LspCompletionItem
                    {
                        Label = full,
                        Kind = LspCompletionItemKind.Color,
                        Detail = $"Custom @theme color (slot {color.SlotIndex})",
                        Documentation = new LspMarkupContent { Value = TailwindTokenDescriptions.DescribeToken(full, ctx.CustomTheme) },
                        TextEdit = new LspTextEdit { Range = replaceRange, NewText = full },
                        SortText = "09_" + full,
                    });
                }
            }
        }
    }

    private static void CompleteThemeBlockProperties(
        List<LspCompletionItem> items,
        StylesheetCursorContext cursor,
        LspRange replaceRange,
        StylesheetIdeContext ctx,
        bool isThemeCss)
    {
        if (isThemeCss)
        {
            AddIfMatch(items, "--color-", cursor.Prefix, replaceRange, LspCompletionItemKind.Color, "Custom semantic color token prefix", "00_color");
            if (!cursor.IsDarkThemeBlock)
            {
                AddIfMatch(items, "--spacing-", cursor.Prefix, replaceRange, LspCompletionItemKind.Variable, "Non-color spacing token prefix (px)", "01_spacing");
                AddIfMatch(items, "--radius-", cursor.Prefix, replaceRange, LspCompletionItemKind.Variable, "Non-color radius token prefix (px)", "02_radius");
                AddIfMatch(items, "--font-size-", cursor.Prefix, replaceRange, LspCompletionItemKind.Variable, "Non-color font-size token prefix (px)", "03_font_size");
            }

            foreach (KeyValuePair<string, string> builtIn in TailwindColorTable.GetSemanticColorEntries())
            {
                string cssName = "--color-" + builtIn.Key;
                AddIfMatch(items, cssName, cursor.Prefix, replaceRange, LspCompletionItemKind.Color, $"Override built-in ThemeColorId.{builtIn.Value}", "10_" + cssName);
            }

            if (cursor.IsDarkThemeBlock && ctx.CustomTheme.HasColors)
            {
                for (int i = 0; i < ctx.CustomTheme.Colors.Length; i++)
                {
                    CustomThemeColorEntry c = ctx.CustomTheme.Colors[i];
                    if (!c.IsBuiltInOverride)
                    {
                        string cssName = "--color-" + c.TokenName;
                        AddIfMatch(items, cssName, cursor.Prefix, replaceRange, LspCompletionItemKind.Color, $"Dark-scheme override for custom color '{c.TokenName}'", "05_" + cssName);
                    }
                }
            }
        }
        else
        {
            AddIfMatch(items, "--spacing-", cursor.Prefix, replaceRange, LspCompletionItemKind.Variable, "System spacing token override (px)", "00_spacing");
            AddIfMatch(items, "--radius-", cursor.Prefix, replaceRange, LspCompletionItemKind.Variable, "System radius token override (px)", "01_radius");
            AddIfMatch(items, "--font-size-", cursor.Prefix, replaceRange, LspCompletionItemKind.Variable, "System font-size token override (px)", "02_font_size");

            for (int i = 0; i < ctx.CustomTheme.NonColorTokens.Length; i++)
            {
                CustomThemeTokenEntry t = ctx.CustomTheme.NonColorTokens[i];
                string cssName = StylePropertySchema.GetThemeTokenPrefix(t.Kind) + t.TokenName;
                AddIfMatch(items, cssName, cursor.Prefix, replaceRange, LspCompletionItemKind.Variable, $"Override root {cssName} (root: {t.ValuePx:0.##}px)", "05_" + cssName);
            }
        }
    }

    private static void CompleteThemeBlockValues(
        List<LspCompletionItem> items,
        StylesheetCursorContext cursor,
        LspRange replaceRange,
        StylesheetIdeContext ctx,
        string activeFilePath)
    {
        if (string.IsNullOrEmpty(cursor.PropertyName) ||
            !StylePropertySchema.TryClassifyThemeToken(cursor.PropertyName!, out ThemeTokenKind kind, out _))
        {
            return;
        }

        // CustomThemeParser forbids var(--color-*) aliases in @theme / @theme dark blocks.
        if (kind == ThemeTokenKind.Color)
        {
            return;
        }

        foreach ((string cssName, string detail) in EnumerateTokensOfKind(kind, ctx, activeFilePath))
        {
            if (string.Equals(cssName, cursor.PropertyName, StringComparison.Ordinal)) continue;
            string varExpr = $"var({cssName})";
            AddIfMatch(items, varExpr, cursor.Prefix, replaceRange,
                kind == ThemeTokenKind.Color ? LspCompletionItemKind.Color : LspCompletionItemKind.Variable,
                detail, "0_" + cssName);
        }
    }

    internal static ThemeTokenKind GetExpectedTokenKind(StylePropertySchemaEntry entry)
    {
        if (entry.Family == StylePropertyFamily.Paint) return ThemeTokenKind.Color;
        if (entry.Family == StylePropertyFamily.Text) return ThemeTokenKind.FontSize;
        if (entry.Family == StylePropertyFamily.Outline &&
            (string.Equals(entry.CanonicalName, "border-radius", StringComparison.Ordinal) ||
             entry.CanonicalName.EndsWith("-radius", StringComparison.Ordinal)))
        {
            return ThemeTokenKind.Radius;
        }

        return ThemeTokenKind.Spacing;
    }

    private static IEnumerable<(string CssName, string Detail)> EnumerateTokensOfKind(
        ThemeTokenKind kind,
        StylesheetIdeContext ctx,
        string activeFilePath)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (kind == ThemeTokenKind.Color)
        {
            for (int i = 0; i < ctx.CustomTheme.Colors.Length; i++)
            {
                CustomThemeColorEntry c = ctx.CustomTheme.Colors[i];
                if (!c.HasExplicitLight) continue;
                string cssName = "--color-" + c.TokenName;
                if (seen.Add(cssName))
                {
                    yield return (cssName, $"Custom @theme color (Light #{c.LightRgba8:X8}, Dark #{c.DarkRgba8:X8})");
                }
            }

            foreach (KeyValuePair<string, string> builtIn in TailwindColorTable.GetSemanticColorEntries())
            {
                string cssName = "--color-" + builtIn.Key;
                if (seen.Add(cssName))
                {
                    yield return (cssName, $"Built-in semantic color (ThemeColorId.{builtIn.Value})");
                }
            }

            yield break;
        }

        // Non-color tokens: strictly scoped to active system + root theme (never leak sibling system tokens).
        bool isRootTheme = StylesheetProjectHelper.IsThemeCssFile(activeFilePath);
        if (!isRootTheme)
        {
            string activeSysName = RaviaStylesheetGenerator.ExtractSystemName(activeFilePath);
            if (ctx.ResolvedCatalog.TryGetSystem(activeSysName, out ResolvedStyleSystem activeSys))
            {
                for (int i = 0; i < activeSys.ResolvedTokens.Length; i++)
                {
                    CustomThemeTokenEntry t = activeSys.ResolvedTokens[i];
                    if (t.Kind != kind) continue;
                    string cssName = StylePropertySchema.GetThemeTokenPrefix(kind) + t.TokenName;
                    if (seen.Add(cssName))
                    {
                        yield return (cssName, $"{activeSys.Name} token ({t.ValuePx:0.##}px)");
                    }
                }
            }
        }

        for (int i = 0; i < ctx.CustomTheme.NonColorTokens.Length; i++)
        {
            CustomThemeTokenEntry t = ctx.CustomTheme.NonColorTokens[i];
            if (t.Kind != kind) continue;
            string cssName = StylePropertySchema.GetThemeTokenPrefix(kind) + t.TokenName;
            if (seen.Add(cssName))
            {
                yield return (cssName, $"Root @theme token ({t.ValuePx:0.##}px)");
            }
        }

        for (int i = 0; i < ctx.ThemeTokenDecls.Count; i++)
        {
            ThemeTokenDeclSpan d = ctx.ThemeTokenDecls[i];
            if (d.Kind != kind) continue;
            bool inScope = StylesheetProjectHelper.IsThemeCssFile(d.FilePath) ||
                (!isRootTheme && PathsMatch(d.FilePath, activeFilePath));
            if (!inScope) continue;
            if (seen.Add(d.CssName))
            {
                yield return (d.CssName, $"@theme token ({d.RawValue})");
            }
        }
    }

    private static bool PathsMatch(string a, string b) =>
        string.Equals(a.Replace('\\', '/'), b.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase);

    internal static string JoinArray(EquatableArray<string> arr)
    {
        if (arr.IsEmpty) return string.Empty;
        if (arr.Length == 1) return arr[0];
        var sb = new System.Text.StringBuilder(arr.Length * 12);
        for (int i = 0; i < arr.Length; i++)
        {
            if (i > 0) sb.Append(", ");
            sb.Append(arr[i]);
        }

        return sb.ToString();
    }

    private static void AddIfMatch(
        List<LspCompletionItem> items,
        string label,
        string prefix,
        LspRange replaceRange,
        int kind,
        string detail,
        string sortText)
    {
        if (prefix.Length > 0 && !label.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        items.Add(new LspCompletionItem
        {
            Label = label,
            Kind = kind,
            Detail = detail,
            TextEdit = new LspTextEdit { Range = replaceRange, NewText = label },
            SortText = sortText,
        });
    }
}
