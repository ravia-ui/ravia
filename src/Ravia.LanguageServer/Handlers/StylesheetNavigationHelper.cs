using System.Globalization;
using Microsoft.CodeAnalysis;
using Ravia.Compiler.Diagnostics;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;
using Ravia.LanguageServer.Projection;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;

namespace Ravia.LanguageServer.Handlers;

/// <summary>
/// Live diagnostics, rich Hover, and multi-location Go-to-Definition for <c>.ravia.css</c>,
/// <c>ravia.theme.css</c>, M16 <c>.ravia</c> style attributes, and generated C# style symbols.
/// </summary>
internal static class StylesheetNavigationHelper
{
    public static async Task<List<LspDiagnostic>> CollectStylesheetOrThemeDiagnosticsAsync(
        OpenDocument document,
        IRoslynWorkspace workspace,
        CancellationToken ct)
    {
        StylesheetIdeContext ctx = await workspace.GetStylesheetContextAsync(document, ct).ConfigureAwait(false);
        var results = new List<LspDiagnostic>();

        if (document.Kind == OpenDocumentKind.ThemeCss)
        {
            var seen = new HashSet<(string Id, int Start, int Length, string Subject, string Message)>();
            for (int i = 0; i < ctx.CustomTheme.Diagnostics.Length; i++)
            {
                CustomThemeDiagnostic d = ctx.CustomTheme.Diagnostics[i];
                if (!PathsMatch(d.FilePath, document.FilePath)) continue;
                if (!seen.Add((d.DiagnosticId, d.Span.StartOffset, d.Span.Length, d.Subject, d.Message))) continue;
                DiagnosticDescriptor desc = RaviaDiagnostics.Resolve(d.DiagnosticId);
                string msg = string.Format(CultureInfo.InvariantCulture, desc.MessageFormat.ToString(CultureInfo.InvariantCulture), d.Subject, d.Message);
                results.Add(new LspDiagnostic
                {
                    Range = document.Positions.GetRange(d.Span),
                    Severity = desc.DefaultSeverity == DiagnosticSeverity.Warning ? 2 : 1,
                    Code = d.DiagnosticId,
                    Source = "ravia",
                    Message = msg,
                });
            }

            return results;
        }

        // Open .ravia.css stylesheet diagnostics (RAV090..RAV099).
        var seenStyle = new HashSet<(string Id, int Start, int Length, string Subject, string Message)>();
        bool isIncludedInProject = false;
        for (int i = 0; i < ctx.SourceFiles.Count; i++)
        {
            if (PathsMatch(ctx.SourceFiles[i].Path, document.FilePath))
            {
                isIncludedInProject = true;
                break;
            }
        }

        if (isIncludedInProject)
        {
            for (int i = 0; i < ctx.ResolvedCatalog.Diagnostics.Length; i++)
            {
                StylesheetDiagnostic d = ctx.ResolvedCatalog.Diagnostics[i];
                if (!PathsMatch(d.FilePath, document.FilePath)) continue;
                if (!seenStyle.Add((d.DiagnosticId, d.Span.StartOffset, d.Span.Length, d.Subject, d.Message))) continue;
                DiagnosticDescriptor desc = RaviaDiagnostics.Resolve(d.DiagnosticId);
                string msg = string.Format(CultureInfo.InvariantCulture, desc.MessageFormat.ToString(CultureInfo.InvariantCulture), d.Subject, d.Message);
                results.Add(new LspDiagnostic
                {
                    Range = document.Positions.GetRange(d.Span),
                    Severity = desc.DefaultSeverity == DiagnosticSeverity.Warning ? 2 : 1,
                    Code = d.DiagnosticId,
                    Source = "ravia",
                    Message = msg,
                });
            }
        }
        else if (document.ParsedStylesheet.HasValue)
        {
            // Excluded or out-of-Styles/ .ravia.css: analyze locally without polluting project peers.
            ResolvedStylesheetCatalog localCatalog = ComponentStyleResolver.Resolve(
                EquatableArray<ParsedStylesheetDocument>.FromList(new List<ParsedStylesheetDocument> { document.ParsedStylesheet.Value }),
                ctx.CustomTheme.WithoutDiagnostics(),
                hashFunc: null,
                ctx.ManifestTable);
            for (int i = 0; i < localCatalog.Diagnostics.Length; i++)
            {
                StylesheetDiagnostic d = localCatalog.Diagnostics[i];
                if (!seenStyle.Add((d.DiagnosticId, d.Span.StartOffset, d.Span.Length, d.Subject, d.Message))) continue;
                DiagnosticDescriptor desc = RaviaDiagnostics.Resolve(d.DiagnosticId);
                string msg = string.Format(CultureInfo.InvariantCulture, desc.MessageFormat.ToString(CultureInfo.InvariantCulture), d.Subject, d.Message);
                results.Add(new LspDiagnostic
                {
                    Range = document.Positions.GetRange(d.Span),
                    Severity = desc.DefaultSeverity == DiagnosticSeverity.Warning ? 2 : 1,
                    Code = d.DiagnosticId,
                    Source = "ravia",
                    Message = msg,
                });
            }
        }

        return results;
    }

    public static async Task<LspHover?> HandleStylesheetOrThemeHoverAsync(
        OpenDocument document,
        LspPosition position,
        IRoslynWorkspace workspace,
        CancellationToken ct)
    {
        int offset = document.Positions.GetOffset(position);
        bool isThemeCss = document.Kind == OpenDocumentKind.ThemeCss;
        StylesheetCursorContext cursor = StylesheetCursorScanner.Detect(document.Text, offset, isThemeCss);
        if (cursor.Kind == StylesheetCursorKind.None) return null;

        StylesheetIdeContext ctx = await workspace.GetStylesheetContextAsync(document, ct).ConfigureAwait(false);
        string word = ReadFullStylesheetToken(document.Text, offset, stopAtDot: cursor.Kind is StylesheetCursorKind.TargetVariant or StylesheetCursorKind.TargetAliasMember);

        switch (cursor.Kind)
        {
            case StylesheetCursorKind.VarToken:
                return DescribeThemeTokenHover(word, ctx, document.FilePath);

            case StylesheetCursorKind.ThemeBlockProperty:
                return DescribeThemeTokenHover(word, ctx, document.FilePath);

            case StylesheetCursorKind.InsideTargetRule:
            case StylesheetCursorKind.InsideClassRule:
            case StylesheetCursorKind.InsidePartRule:
                if (StylePropertySchema.TryGetProperty(word, out StylePropertySchemaEntry prop))
                {
                    string aliasText = prop.Alias is not null ? $" (alias: `{prop.Alias}`)" : string.Empty;
                    return MakeHover($"**`{prop.CanonicalName}`**{aliasText}\n\n- Family: `{prop.Family}`\n- Impact: `{prop.Impact}`\n- Web CSS: `{prop.WebCssProperty}`");
                }

                break;

            case StylesheetCursorKind.ApplyToken:
                if (document.ParsedStylesheet.HasValue)
                {
                    for (int i = 0; i < document.ParsedStylesheet.Value.Blocks.Length; i++)
                    {
                        ParsedStyleBlock blk = document.ParsedStylesheet.Value.Blocks[i];
                        if (blk.Kind == ParsedStyleRuleKind.ClassHelper && string.Equals(blk.Name, word, StringComparison.Ordinal))
                        {
                            return MakeHover($"**`.{blk.Name}`** (local stylesheet helper)\n\nDeclared in `{Path.GetFileName(document.FilePath)}`.");
                        }
                    }
                }

                if (word.Length > 0)
                {
                    return MakeHover($"**`{word}`**\n\n{TailwindTokenDescriptions.DescribeToken(word, ctx.CustomTheme)}");
                }

                break;

            case StylesheetCursorKind.PartName:
                if (!string.IsNullOrEmpty(cursor.TargetLocalName) &&
                    ctx.ManifestTable.TryResolveTarget(cursor.TargetAlias, cursor.TargetLocalName!, out string canonicalPartTarget, out _, out EquatableArray<string> parts, out _))
                {
                    bool published = StyleManifestTable.HasPublishedPart(parts, word);
                    return MakeHover(published
                        ? $"**`@part {word}`** on `{canonicalPartTarget}`\n\nPublished `[RaviaStylePart]`."
                        : $"**`@part {word}`** on `{canonicalPartTarget}`\n\nUnpublished part (available: {(parts.IsEmpty ? "none" : StylesheetCompletionHelper.JoinArray(parts))}).");
                }

                break;

            case StylesheetCursorKind.ScopeName:
                if (word.Length > 0)
                {
                    if (ctx.PublicCatalog.TryGetScope(word, out ScopeCatalogEntry sc))
                    {
                        string status = sc.IsCompleteAcrossAllSystems ? "Defined in all selectable systems." : $"Missing in: {StylesheetCompletionHelper.JoinArray(sc.MissingSystems)}.";
                        return MakeHover($"**`@scope {word}`**\n\n{status}");
                    }

                    return MakeHover($"**`@scope {word}`**");
                }

                break;

            case StylesheetCursorKind.TargetVariant:
                if (!string.IsNullOrEmpty(cursor.TargetLocalName) &&
                    ctx.ManifestTable.TryResolveTarget(cursor.TargetAlias, cursor.TargetLocalName!, out string varTarget, out _, out _, out _))
                {
                    if (ctx.PublicCatalog.TryGetVariant(varTarget, word, out TargetVariantCatalogEntry vEntry))
                    {
                        string status = vEntry.IsCompleteAcrossAllSystems ? "Defined in all selectable systems." : $"Missing in: {StylesheetCompletionHelper.JoinArray(vEntry.MissingSystems)}.";
                        return MakeHover($"**`{varTarget}.{word}`** (variant)\n\n{status}");
                    }

                    return MakeHover($"**`{varTarget}.{word}`** (variant)");
                }

                break;

            case StylesheetCursorKind.TopLevelSelector:
            case StylesheetCursorKind.TargetAliasMember:
                return DescribeSelectorHover(document.Text, offset, ctx);
        }

        return null;
    }

    public static async Task<List<LspLocation>> HandleStylesheetOrThemeDefinitionsAsync(
        OpenDocument document,
        LspPosition position,
        IRoslynWorkspace workspace,
        CancellationToken ct)
    {
        int offset = document.Positions.GetOffset(position);
        bool isThemeCss = document.Kind == OpenDocumentKind.ThemeCss;
        StylesheetCursorContext cursor = StylesheetCursorScanner.Detect(document.Text, offset, isThemeCss);
        var results = new List<LspLocation>();
        if (cursor.Kind == StylesheetCursorKind.None) return results;

        StylesheetIdeContext ctx = await workspace.GetStylesheetContextAsync(document, ct).ConfigureAwait(false);

        switch (cursor.Kind)
        {
            case StylesheetCursorKind.VarToken:
                {
                    string varName = ReadFullStylesheetToken(document.Text, offset, stopAtDot: true);
                    AddThemeTokenDeclarationLocations(varName, ctx, results);
                    break;
                }

            case StylesheetCursorKind.ApplyToken:
                {
                    string helperName = ReadFullStylesheetToken(document.Text, offset, stopAtDot: false);
                    if (document.ParsedStylesheet.HasValue)
                    {
                        ParsedStylesheetDocument parsed = document.ParsedStylesheet.Value;
                        for (int i = 0; i < parsed.Blocks.Length; i++)
                        {
                            ParsedStyleBlock blk = parsed.Blocks[i];
                            if (blk.Kind == ParsedStyleRuleKind.ClassHelper && string.Equals(blk.Name, helperName, StringComparison.Ordinal))
                            {
                                results.Add(new LspLocation(document.Uri, document.Positions.GetRange(blk.Span)));
                            }
                        }
                    }

                    break;
                }

            case StylesheetCursorKind.PartName:
                {
                    string partName = ReadFullStylesheetToken(document.Text, offset, stopAtDot: true);
                    if (!string.IsNullOrEmpty(cursor.TargetLocalName) &&
                        ctx.ManifestTable.TryResolveTarget(cursor.TargetAlias, cursor.TargetLocalName!, out string canonical, out _, out _, out _) &&
                        ctx.SourceTargetsByKey.TryGetValue(canonical, out TargetSourceInfo? targetInfo) &&
                        targetInfo.PartLocations.TryGetValue(partName, out LspLocation partLoc))
                    {
                        results.Add(partLoc);
                    }

                    break;
                }

            case StylesheetCursorKind.TopLevelSelector:
            case StylesheetCursorKind.TargetAliasMember:
                {
                    string sel = ReadFullStylesheetToken(document.Text, offset, stopAtDot: false);
                    if (TrySplitTargetSelector(sel, out string? alias, out string local, out _))
                    {
                        if (ctx.ManifestTable.TryResolveTarget(alias, local, out string canonical, out _, out _, out _) &&
                            ctx.SourceTargetsByKey.TryGetValue(canonical, out TargetSourceInfo? targetInfo) &&
                            targetInfo.TargetLocation.HasValue)
                        {
                            results.Add(targetInfo.TargetLocation.Value);
                        }
                    }

                    break;
                }
        }

        return results;
    }

    public static async Task<LspHover?> TryHandleMarkupM16HoverAsync(
        OpenDocument document,
        int offset,
        CursorContext ctx,
        IRoslynWorkspace workspace,
        CancellationToken ct)
    {
        if (ctx.Kind == CursorContextKind.TailwindClass)
        {
            string fullToken = ReadMarkupToken(document.Text, offset, allowSlash: true);
            if (fullToken.Length == 0) return null;
            SemanticSnapshot? snapshot = await workspace.GetSemanticSnapshotAsync(document, ct: ct).ConfigureAwait(false);
            StylesheetIdeContext stylesheets = snapshot?.Stylesheets
                ?? await workspace.GetStylesheetContextAsync(document, ct).ConfigureAwait(false);
            if (stylesheets.PublicCatalog.TryGetClass(fullToken, out PublicClassCatalogEntry cls))
            {
                string status = cls.IsCompleteAcrossAllSystems
                    ? $"Defined in all selectable design systems ({StylesheetCompletionHelper.JoinArray(stylesheets.PublicCatalog.SelectableSystemNames)})."
                    : $"Missing in: {StylesheetCompletionHelper.JoinArray(cls.MissingSystems)}.";
                return MakeHover($"**`.{cls.Name}`** (M16 stylesheet class)\n\n{status}");
            }

            CustomThemeModel theme = stylesheets.ThemeFiles.Count > 0
                ? stylesheets.CustomTheme
                : (snapshot?.CustomTheme ?? ProjectDiscovery.GetCustomThemeForFile(document.FilePath));
            return MakeHover($"**`{fullToken}`**\n\n{TailwindTokenDescriptions.DescribeToken(fullToken, theme)}");
        }

        if (ctx.Kind == CursorContextKind.StyleVariantValue)
        {
            string variantName = ReadMarkupToken(document.Text, offset);
            if (variantName.Length == 0 || string.IsNullOrWhiteSpace(ctx.TargetTagName)) return null;
            SemanticSnapshot? snapshot = await workspace.GetSemanticSnapshotAsync(document, ct: ct).ConfigureAwait(false);
            StylesheetIdeContext stylesheets = snapshot?.Stylesheets
                ?? await workspace.GetStylesheetContextAsync(document, ct).ConfigureAwait(false);
            string? canonical = StylesheetCompletionHelper.ResolveCanonicalTargetForMarkupTag(ctx.TargetTagName!, ctx.AttributeName, document, snapshot);
            if (canonical is not null && stylesheets.PublicCatalog.TryGetVariant(canonical, variantName, out TargetVariantCatalogEntry v))
            {
                string status = v.IsCompleteAcrossAllSystems
                    ? "Defined in all selectable design systems."
                    : $"Missing in: {StylesheetCompletionHelper.JoinArray(v.MissingSystems)}.";
                return MakeHover($"**`{canonical}.{variantName}`** (M16 style variant)\n\n{status}");
            }
        }

        if (ctx.Kind == CursorContextKind.StyleScopeName)
        {
            string scopeName = ReadMarkupToken(document.Text, offset);
            if (scopeName.Length == 0) return null;
            SemanticSnapshot? snapshot = await workspace.GetSemanticSnapshotAsync(document, ct: ct).ConfigureAwait(false);
            StylesheetIdeContext stylesheets = snapshot?.Stylesheets
                ?? await workspace.GetStylesheetContextAsync(document, ct).ConfigureAwait(false);
            if (stylesheets.PublicCatalog.TryGetScope(scopeName, out ScopeCatalogEntry sc))
            {
                string status = sc.IsCompleteAcrossAllSystems
                    ? "Defined in all selectable design systems."
                    : $"Missing in: {StylesheetCompletionHelper.JoinArray(sc.MissingSystems)}.";
                return MakeHover($"**`@scope {scopeName}`** (M16 lexical style scope)\n\n{status}");
            }
        }

        return null;
    }

    public static async Task<List<LspLocation>> TryHandleMarkupM16DefinitionsAsync(
        OpenDocument document,
        int offset,
        SemanticSnapshot? snapshot,
        IRoslynWorkspace workspace,
        CancellationToken ct)
    {
        var results = new List<LspLocation>();
        CursorContext ctx = IncompleteCursorScanner.Detect(document.Text, offset);
        if (ctx.Kind is not (CursorContextKind.TailwindClass or CursorContextKind.StyleVariantValue or CursorContextKind.StyleScopeName))
        {
            return results;
        }

        StylesheetIdeContext stylesheets = snapshot?.Stylesheets
            ?? await workspace.GetStylesheetContextAsync(document, ct).ConfigureAwait(false);
        if (stylesheets.SourceFiles.Count == 0 && stylesheets.ThemeTokenDecls.Count == 0)
        {
            return results;
        }

        string token = ReadMarkupToken(document.Text, offset);
        if (token.Length == 0) return results;

        if (ctx.Kind == CursorContextKind.TailwindClass)
        {
            // Public .class declarations across all Styles/*.ravia.css files.
            if (stylesheets.PublicCatalog.TryGetClass(token, out _))
            {
                for (int i = 0; i < stylesheets.SourceFiles.Count; i++)
                {
                    StylesheetSourceFile sf = stylesheets.SourceFiles[i];
                    if (!stylesheets.ParsedByPath.TryGetValue(sf.Path, out ParsedStylesheetDocument parsed)) continue;
                    var mapper = new PositionMapper(sf.Content);
                    for (int b = 0; b < parsed.Blocks.Length; b++)
                    {
                        ParsedStyleBlock blk = parsed.Blocks[b];
                        if (blk.Kind == ParsedStyleRuleKind.ClassHelper && string.Equals(blk.Name, token, StringComparison.Ordinal))
                        {
                            results.Add(new LspLocation(PositionMapper.FilePathToUri(sf.Path), mapper.GetRange(blk.Span)));
                        }
                    }
                }
            }
        }
        else if (ctx.Kind == CursorContextKind.StyleVariantValue && !string.IsNullOrWhiteSpace(ctx.TargetTagName))
        {
            string? canonical = StylesheetCompletionHelper.ResolveCanonicalTargetForMarkupTag(ctx.TargetTagName!, ctx.AttributeName, document, snapshot);
            if (canonical is not null)
            {
                for (int i = 0; i < stylesheets.SourceFiles.Count; i++)
                {
                    StylesheetSourceFile sf = stylesheets.SourceFiles[i];
                    if (!stylesheets.ParsedByPath.TryGetValue(sf.Path, out ParsedStylesheetDocument parsed)) continue;
                    var mapper = new PositionMapper(sf.Content);
                    for (int b = 0; b < parsed.Blocks.Length; b++)
                    {
                        ParsedStyleBlock blk = parsed.Blocks[b];
                        if (blk.Kind is ParsedStyleRuleKind.Target or ParsedStyleRuleKind.ScopedTarget &&
                            string.Equals(blk.VariantName, token, StringComparison.Ordinal) &&
                            stylesheets.ManifestTable.TryResolveTarget(blk.LibraryAlias, blk.TargetLocalName, out string blkCanonical, out _, out _, out _) &&
                            string.Equals(blkCanonical, canonical, StringComparison.Ordinal))
                        {
                            results.Add(new LspLocation(PositionMapper.FilePathToUri(sf.Path), mapper.GetRange(blk.Span)));
                        }
                    }
                }
            }
        }
        else if (ctx.Kind == CursorContextKind.StyleScopeName)
        {
            var mappers = new Dictionary<string, PositionMapper>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < stylesheets.ScopeDecls.Count; i++)
            {
                ScopeDeclSpan sc = stylesheets.ScopeDecls[i];
                if (!string.Equals(sc.ScopeName, token, StringComparison.Ordinal)) continue;
                PositionMapper mapper = GetOrCreateMapper(sc.FilePath, stylesheets, mappers);
                results.Add(new LspLocation(PositionMapper.FilePathToUri(sc.FilePath), mapper.GetRange(sc.NameSpan)));
            }
        }

        return results;
    }

    public static bool TryResolveGeneratedStyleSymbolLocations(
        ISymbol symbol,
        SemanticSnapshot snapshot,
        out List<LspLocation> locations)
    {
        locations = new List<LspLocation>();
        StylesheetIdeContext? ctx = snapshot.Stylesheets;
        if (ctx is null || ctx.GeneratedSymbolLocations.Count == 0 || symbol.ContainingType is null)
        {
            return false;
        }

        string typeFull = BuildContainingTypeChain(symbol.ContainingType);
        if (ctx.GeneratedSymbolLocations.TryGetValue((typeFull, symbol.Name), out List<LspLocation>? found) && found.Count > 0)
        {
            locations.AddRange(found);
            return true;
        }

        // Fallback match by generated type chain suffix (handles @namespace overrides or non-identifier folder names).
        string typeChain = BuildUnqualifiedTypeChain(symbol.ContainingType);
        string suffix = "." + typeChain;
        foreach (KeyValuePair<(string TypeFullName, string MemberName), List<LspLocation>> kvp in ctx.GeneratedSymbolLocations)
        {
            if (string.Equals(kvp.Key.MemberName, symbol.Name, StringComparison.Ordinal) &&
                (string.Equals(kvp.Key.TypeFullName, typeChain, StringComparison.Ordinal) ||
                 kvp.Key.TypeFullName.EndsWith(suffix, StringComparison.Ordinal)) &&
                kvp.Value.Count > 0)
            {
                locations.AddRange(kvp.Value);
                return true;
            }
        }

        return false;
    }

    private static string BuildUnqualifiedTypeChain(INamedTypeSymbol type)
    {
        var parts = new Stack<string>();
        INamedTypeSymbol? cur = type;
        while (cur is not null)
        {
            parts.Push(cur.Name);
            cur = cur.ContainingType;
        }

        return string.Join(".", parts);
    }

    private static string BuildContainingTypeChain(INamedTypeSymbol type)
    {
        string chain = BuildUnqualifiedTypeChain(type);
        string ns = type.ContainingNamespace is { IsGlobalNamespace: false } n ? n.ToDisplayString() : string.Empty;
        return string.IsNullOrEmpty(ns) ? chain : ns + "." + chain;
    }

    private static LspHover? DescribeSelectorHover(string text, int offset, StylesheetIdeContext ctx)
    {
        string sel = ReadFullStylesheetToken(text, offset, stopAtDot: false);
        if (sel.Length == 0) return null;

        if (sel.StartsWith(".", StringComparison.Ordinal))
        {
            string clsName = sel.Substring(1);
            if (ctx.PublicCatalog.TryGetClass(clsName, out PublicClassCatalogEntry cls))
            {
                string status = cls.IsCompleteAcrossAllSystems
                    ? "Public class (defined in all selectable design systems)."
                    : $"Stylesheet class (missing in: {StylesheetCompletionHelper.JoinArray(cls.MissingSystems)}).";
                return MakeHover($"**`.{clsName}`**\n\n{status}");
            }

            return MakeHover($"**`.{clsName}`**\n\nLocal stylesheet class helper.");
        }

        if (TrySplitTargetSelector(sel, out string? alias, out string local, out string? variant))
        {
            if (ctx.ManifestTable.TryResolveTarget(alias, local, out string canonical, out bool isPrim, out EquatableArray<string> parts, out _))
            {
                if (variant is not null)
                {
                    return MakeHover($"**`{canonical}.{variant}`**\n\nStyle variant selector targeting `{canonical}`.");
                }

                if (isPrim)
                {
                    string summary = TailwindTokenDescriptions.TryGetPrimitive(local, out RaviaPrimitiveMetadata prim) ? prim.Summary : "Built-in Ravia primitive.";
                    return MakeHover($"**`{canonical}`** (built-in primitive)\n\n{summary}");
                }

                string asmName = string.Empty;
                for (int i = 0; i < ctx.ManifestTable.AllTargets.Length; i++)
                {
                    if (string.Equals(ctx.ManifestTable.AllTargets[i].TargetKey, canonical, StringComparison.Ordinal))
                    {
                        asmName = ctx.ManifestTable.AllTargets[i].AssemblyName;
                        break;
                    }
                }

                string partsDesc = parts.IsEmpty ? "none" : StylesheetCompletionHelper.JoinArray(parts);
                string originDesc = ctx.SourceTargetsByKey.ContainsKey(canonical) ? "source" : "precompiled assembly";
                return MakeHover($"**`{canonical}`** (`{asmName}`, {originDesc})\n\nPublished `@part`s: `{partsDesc}`");
            }
        }

        return null;
    }

    private static LspHover? DescribeThemeTokenHover(string cssName, StylesheetIdeContext ctx, string activeFilePath)
    {
        if (string.IsNullOrEmpty(cssName) || !StylePropertySchema.TryClassifyThemeToken(cssName, out ThemeTokenKind kind, out string tokName))
        {
            return null;
        }

        if (kind == ThemeTokenKind.Color)
        {
            if (ctx.CustomTheme.TryGetColor(tokName, out CustomThemeColorEntry entry))
            {
                return MakeHover($"**`{cssName}`** (`@theme` color, slot `{entry.SlotIndex}`)\n\n- Light: `#{entry.LightRgba8:X8}`\n- Dark: `#{entry.DarkRgba8:X8}`");
            }

            if (TailwindColorTable.GetSemanticColorEntries().TryGetValue(tokName, out string? member))
            {
                return MakeHover($"**`{cssName}`** (built-in semantic color)\n\nMaps to `ThemeColorId.{member}` (`O(1)` GPU palette swap).");
            }

            return null;
        }

        string activeSysName = RaviaStylesheetGenerator.ExtractSystemName(activeFilePath);
        if (ctx.ResolvedCatalog.TryGetSystem(activeSysName, out ResolvedStyleSystem sys) &&
            sys.TryGetToken(kind, tokName, out CustomThemeTokenEntry sysEntry))
        {
            return MakeHover($"**`{cssName}`** (`{kind}` token in `{sys.Name}`)\n\nResolved value: `{sysEntry.ValuePx:0.##}px`");
        }

        if (ctx.CustomTheme.TryGetNonColorToken(kind, tokName, out CustomThemeTokenEntry rootEntry))
        {
            return MakeHover($"**`{cssName}`** (root `@theme` `{kind}` token)\n\nResolved value: `{rootEntry.ValuePx:0.##}px`");
        }

        return null;
    }

    private static void AddThemeTokenDeclarationLocations(string cssName, StylesheetIdeContext ctx, List<LspLocation> results)
    {
        if (string.IsNullOrEmpty(cssName)) return;
        var mappers = new Dictionary<string, PositionMapper>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < ctx.ThemeTokenDecls.Count; i++)
        {
            ThemeTokenDeclSpan d = ctx.ThemeTokenDecls[i];
            if (!string.Equals(d.CssName, cssName, StringComparison.Ordinal)) continue;
            PositionMapper mapper = GetOrCreateMapper(d.FilePath, ctx, mappers);
            results.Add(new LspLocation(PositionMapper.FilePathToUri(d.FilePath), mapper.GetRange(d.NameSpan)));
        }
    }

    private static PositionMapper GetOrCreateMapper(
        string filePath,
        StylesheetIdeContext ctx,
        Dictionary<string, PositionMapper> cache)
    {
        if (cache.TryGetValue(filePath, out PositionMapper? mapper)) return mapper;
        string text = string.Empty;
        for (int i = 0; i < ctx.ThemeFiles.Count; i++)
        {
            if (PathsMatch(ctx.ThemeFiles[i].Path, filePath)) { text = ctx.ThemeFiles[i].Content; break; }
        }

        if (text.Length == 0)
        {
            for (int i = 0; i < ctx.SourceFiles.Count; i++)
            {
                if (PathsMatch(ctx.SourceFiles[i].Path, filePath)) { text = ctx.SourceFiles[i].Content; break; }
            }
        }

        if (text.Length == 0 && File.Exists(filePath))
        {
            try { text = File.ReadAllText(filePath); } catch { }
        }

        mapper = new PositionMapper(text);
        cache[filePath] = mapper;
        return mapper;
    }

    internal static bool TrySplitTargetSelector(string sel, out string? alias, out string local, out string? variant)
    {
        alias = null;
        local = string.Empty;
        variant = null;
        if (string.IsNullOrWhiteSpace(sel) || sel[0] is '.' or '@') return false;

        string rest = sel;
        int slash = sel.IndexOf('/');
        if (slash > 0)
        {
            alias = sel.Substring(0, slash);
            rest = sel.Substring(slash + 1);
        }

        int dot = rest.IndexOf('.');
        if (dot > 0)
        {
            local = rest.Substring(0, dot);
            variant = rest.Substring(dot + 1);
        }
        else
        {
            local = rest;
        }

        return local.Length > 0;
    }

    internal static string ReadFullStylesheetToken(string text, int offset, bool stopAtDot)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        int p = Math.Clamp(offset, 0, text.Length);
        if (p == text.Length && p > 0) p--;
        if (p > 0 && IsStopChar(text[p], stopAtDot) && !IsStopChar(text[p - 1], stopAtDot)) p--;
        if (IsStopChar(text[p], stopAtDot)) return string.Empty;

        int start = p;
        while (start > 0 && !IsStopChar(text[start - 1], stopAtDot)) start--;
        int end = p + 1;
        while (end < text.Length && !IsStopChar(text[end], stopAtDot)) end++;
        return text.Substring(start, end - start);
    }

    private static bool IsStopChar(char c, bool stopAtDot) =>
        char.IsWhiteSpace(c) || c is '{' or '}' or ';' or ':' or '(' or ')' or ',' or '"' || (stopAtDot && c == '.');

    private static string ReadMarkupToken(string text, int offset, bool allowSlash = false)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        int p = Math.Clamp(offset, 0, text.Length);
        if (p == text.Length && p > 0) p--;
        int start = p;
        while (start > 0 && !char.IsWhiteSpace(text[start - 1]) && text[start - 1] is not ('"' or '\'' or '<' or '=')) start--;
        int end = p;
        while (end < text.Length && !char.IsWhiteSpace(text[end]) && text[end] is not ('"' or '\'' or '>') && (allowSlash || text[end] != '/')) end++;
        return end > start ? text.Substring(start, end - start) : string.Empty;
    }

    private static bool PathsMatch(string a, string b)
    {
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;
        return string.Equals(a.Replace('\\', '/'), b.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase);
    }

    private static LspHover MakeHover(string markdown) => new()
    {
        Contents = new LspMarkupContent { Value = markdown },
    };
}
