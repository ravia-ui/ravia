using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Ravia.Compiler.Styling;
using Ravia.LanguageServer.Projection;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;

namespace Ravia.LanguageServer.Handlers;

internal static class NavigationAndHoverHandler
{
    public static async Task<LspLocation?> HandleDefinitionAsync(
        OpenDocument document,
        LspPosition position,
        IRoslynWorkspace workspace,
        CancellationToken ct)
    {
        List<LspLocation> locs = await HandleDefinitionsAsync(document, position, workspace, ct).ConfigureAwait(false);
        return locs.Count > 0 ? locs[0] : null;
    }

    public static async Task<List<LspLocation>> HandleDefinitionsAsync(
        OpenDocument document,
        LspPosition position,
        IRoslynWorkspace workspace,
        CancellationToken ct)
    {
        if (document.Kind != OpenDocumentKind.RaviaMarkup)
        {
            return await StylesheetNavigationHelper.HandleStylesheetOrThemeDefinitionsAsync(document, position, workspace, ct).ConfigureAwait(false);
        }

        int offset = document.Positions.GetOffset(position);
        SemanticSnapshot? snapshot = await workspace.GetSemanticSnapshotAsync(document, ct: ct).ConfigureAwait(false);

        // 0. `@page` route parameter (case-insensitive) and custom constraint Go-to-Definition.
        LspLocation? pageDef = RouteCompletionAndHoverHelper.TryResolvePageDefinition(document, offset, snapshot);
        if (pageDef is not null)
        {
            return new List<LspLocation> { pageDef.Value };
        }

        // 0.5. M16 markup style attributes (`Class`, `Variant`, `StyleVariant`, `<StyleScope Name>`).
        List<LspLocation> styleMarkupLocs = await StylesheetNavigationHelper.TryHandleMarkupM16DefinitionsAsync(
            document,
            offset,
            snapshot,
            workspace,
            ct).ConfigureAwait(false);
        if (styleMarkupLocs.Count > 0)
        {
            return styleMarkupLocs;
        }

        if (snapshot is not null && snapshot.Projected.SpanMap.TryMapRaviaToProjected(offset, out int projOffset))
        {
            ISymbol? symbol = await ResolveSymbolAtProjectedOffsetAsync(snapshot, projOffset, ct).ConfigureAwait(false);
            if (symbol is not null)
            {
                // Navigate generated M16 style symbols (DesignSystems.*, RaviaStyle*, RaviaThemeTokens.*) to CSS/source declarations.
                if (StylesheetNavigationHelper.TryResolveGeneratedStyleSymbolLocations(symbol, snapshot, out List<LspLocation> styleGenLocs))
                {
                    return styleGenLocs;
                }

                // Navigate generated localization catalog members (including AppStrings.For(loc).Key via nested View struct) directly to the template .arb/.ravia.l10n.json key!
                if (snapshot.LocalizationKeyLocations is not null &&
                    symbol is IPropertySymbol or IMethodSymbol &&
                    symbol.ContainingType is { } containingType)
                {
                    INamedTypeSymbol catalogType = containingType is { TypeKind: TypeKind.Struct, Name: "View", ContainingType: { } outer }
                        ? outer
                        : containingType;
                    string catalogFullName = catalogType.ContainingNamespace is { IsGlobalNamespace: false } ns
                        ? ns.ToDisplayString() + "." + catalogType.Name
                        : catalogType.Name;
                    if (snapshot.LocalizationKeyLocations.TryGetValue((catalogFullName, symbol.Name), out LspLocation l10nLoc))
                    {
                        return new List<LspLocation> { l10nLoc };
                    }
                }

                // If navigating to a Ravia component type (e.g. `<CounterCard>`), jump directly to `CounterCard.ravia`!
                if (symbol is INamedTypeSymbol namedType &&
                    snapshot.PeerRaviaFilesByComponent.TryGetValue(namedType.Name, out string? peerRaviaPath))
                {
                    return new List<LspLocation>
                    {
                        new(
                            PositionMapper.FilePathToUri(peerRaviaPath),
                            new LspRange(new LspPosition(0, 0), new LspPosition(0, 0))),
                    };
                }

                LspLocation? loc = TryResolveSymbolSourceLocation(symbol, document, snapshot);
                if (loc is not null)
                {
                    return new List<LspLocation> { loc.Value };
                }
            }
        }

        // Fast syntax fallback scanning paired code-behind (`App.ravia.cs`) while MSBuild warms up.
        LspLocation? fallback = TrySyntaxFallbackDefinition(document, offset);
        return fallback.HasValue ? new List<LspLocation> { fallback.Value } : new List<LspLocation>();
    }

    public static async Task<LspHover?> HandleHoverAsync(
        OpenDocument document,
        LspPosition position,
        IRoslynWorkspace workspace,
        CancellationToken ct)
    {
        if (document.Kind != OpenDocumentKind.RaviaMarkup)
        {
            return await StylesheetNavigationHelper.HandleStylesheetOrThemeHoverAsync(document, position, workspace, ct).ConfigureAwait(false);
        }

        int offset = document.Positions.GetOffset(position);

        // 1. Tailwind token, public stylesheet class, Variant/StyleVariant, and <StyleScope Name> hover (with live theme overlay).
        CursorContext ctx = IncompleteCursorScanner.Detect(document.Text, offset);
        if (ctx.Kind is CursorContextKind.TailwindClass or CursorContextKind.StyleVariantValue or CursorContextKind.StyleScopeName)
        {
            LspHover? m16Hover = await StylesheetNavigationHelper.TryHandleMarkupM16HoverAsync(
                document,
                offset,
                ctx,
                workspace,
                ct).ConfigureAwait(false);
            if (m16Hover is not null)
            {
                return m16Hover;
            }
        }

        // 2. Ravia primitive tag hover.
        SemanticSnapshot? snapshot = null;
        if (ctx.Kind == CursorContextKind.TagName)
        {
            string tag = ReadWholeTokenAt(document.Text, offset, stopOnQuote: false);
            (string? meaning, snapshot) = await ThreeTextAtCursor.ResolveAsync(document, tag, ctx.ReplaceStart, workspace, ct).ConfigureAwait(false);
            if (TailwindTokenDescriptions.TryGetPrimitive(meaning ?? tag, out RaviaPrimitiveMetadata prim))
            {
                return new LspHover
                {
                    Contents = new LspMarkupContent
                    {
                        Value = $"**`<{prim.Name}>`**\n\n{prim.Summary}",
                    },
                };
            }
        }

        // 2.5. `@page` directive, route parameter & constraint hover (BEFORE Step 3 so Roslyn symbol hover never shadows rich route docs).
        LspHover? pageHover = await RouteCompletionAndHoverHelper.TryBuildPageHoverAsync(document, offset, workspace, ct).ConfigureAwait(false);
        if (pageHover is not null)
        {
            return pageHover;
        }

        // 3. Roslyn C# symbol hover.
        snapshot ??= await workspace.GetSemanticSnapshotAsync(document, ct: ct).ConfigureAwait(false);
        if (snapshot is not null && snapshot.Projected.SpanMap.TryMapRaviaToProjected(offset, out int projOffset))
        {
            ISymbol? symbol = await ResolveSymbolAtProjectedOffsetAsync(snapshot, projOffset, ct).ConfigureAwait(false);
            if (symbol is not null)
            {
                string signature = symbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
                string? docs = XmlDocFormatter.FormatSymbolDocumentation(symbol, ct);
                string md = string.IsNullOrWhiteSpace(docs)
                    ? $"```csharp\n{signature}\n```"
                    : $"```csharp\n{signature}\n```\n\n{docs}";
                return new LspHover
                {
                    Contents = new LspMarkupContent { Value = md },
                };
            }
        }

        return null;
    }

    private static async Task<ISymbol?> ResolveSymbolAtProjectedOffsetAsync(
        SemanticSnapshot snapshot,
        int projectedOffset,
        CancellationToken ct)
    {
        SyntaxNode root = await snapshot.ProjectedTree.GetRootAsync(ct).ConfigureAwait(false);
        int clamped = Math.Clamp(projectedOffset, 0, Math.Max(0, root.FullSpan.End - 1));
        SyntaxToken token = root.FindToken(clamped);
        if (clamped > 0 && (!token.Span.IntersectsWith(clamped) || !token.IsKind(SyntaxKind.IdentifierToken)))
        {
            SyntaxToken prev = root.FindToken(clamped - 1);
            if (prev.IsKind(SyntaxKind.IdentifierToken) && prev.Span.End >= clamped)
            {
                token = prev;
            }
            else if (!token.Span.IntersectsWith(clamped))
            {
                token = prev;
            }
        }

        SyntaxNode? node = token.Parent;
        if (node is null)
        {
            return null;
        }

        SymbolInfo info = snapshot.SemanticModel.GetSymbolInfo(node, ct);
        ISymbol? symbol = info.Symbol ?? info.CandidateSymbols.FirstOrDefault();
        symbol ??= snapshot.SemanticModel.GetDeclaredSymbol(node, ct);
        if (symbol is null && node.Parent is not null)
        {
            SymbolInfo parentInfo = snapshot.SemanticModel.GetSymbolInfo(node.Parent, ct);
            symbol = parentInfo.Symbol ?? parentInfo.CandidateSymbols.FirstOrDefault()
                ?? snapshot.SemanticModel.GetDeclaredSymbol(node.Parent, ct);
        }

        return symbol;
    }

    private static LspLocation? TryResolveSymbolSourceLocation(
        ISymbol symbol,
        OpenDocument document,
        SemanticSnapshot snapshot)
    {
        foreach (Location loc in symbol.Locations)
        {
            if (!loc.IsInSource || loc.SourceTree is null)
            {
                continue;
            }

            if (loc.SourceTree == snapshot.ProjectedTree)
            {
                if (snapshot.Projected.SpanMap.TryMapProjectedSpanToRavia(
                    loc.SourceSpan.Start,
                    loc.SourceSpan.Length,
                    out int rStart,
                    out int rLen))
                {
                    return new LspLocation(document.Uri, document.Positions.GetRange(rStart, rLen));
                }

                continue;
            }

            string path = loc.SourceTree.FilePath;
            if (string.IsNullOrEmpty(path))
            {
                continue;
            }

            FileLinePositionSpan lineSpan = loc.GetLineSpan();
            return new LspLocation(
                PositionMapper.FilePathToUri(path),
                new LspRange(
                    new LspPosition(lineSpan.StartLinePosition.Line, lineSpan.StartLinePosition.Character),
                    new LspPosition(lineSpan.EndLinePosition.Line, lineSpan.EndLinePosition.Character)));
        }

        return null;
    }

    private static LspLocation? TrySyntaxFallbackDefinition(OpenDocument document, int offset)
    {
        string ident = ReadIdentifierAt(document.Text, offset);
        if (ident.Length == 0)
        {
            return null;
        }

        string codeBehindPath = document.FilePath + ".cs";
        if (!File.Exists(codeBehindPath))
        {
            return null;
        }

        try
        {
            string cbText = File.ReadAllText(codeBehindPath);
            SyntaxTree tree = CSharpSyntaxTree.ParseText(cbText, path: codeBehindPath);
            SyntaxNode root = tree.GetRoot();
            foreach (SyntaxNode node in root.DescendantNodes())
            {
                SyntaxToken? idToken = node switch
                {
                    BaseTypeDeclarationSyntax t when t.Identifier.ValueText == ident => t.Identifier,
                    MethodDeclarationSyntax m when m.Identifier.ValueText == ident => m.Identifier,
                    PropertyDeclarationSyntax p when p.Identifier.ValueText == ident => p.Identifier,
                    VariableDeclaratorSyntax v when v.Identifier.ValueText == ident => v.Identifier,
                    _ => null,
                };

                if (idToken.HasValue)
                {
                    FileLinePositionSpan span = tree.GetLineSpan(idToken.Value.Span);
                    return new LspLocation(
                        PositionMapper.FilePathToUri(codeBehindPath),
                        new LspRange(
                            new LspPosition(span.StartLinePosition.Line, span.StartLinePosition.Character),
                            new LspPosition(span.EndLinePosition.Line, span.EndLinePosition.Character)));
                }
            }
        }
        catch
        {
            // Ignore transient IO failures during fallback scan.
        }

        return null;
    }

    private static string ReadIdentifierAt(string text, int offset)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        int p = Math.Clamp(offset, 0, text.Length);
        if (p == text.Length && p > 0) p--;
        if (!IsIdentChar(text[p]) && p > 0 && IsIdentChar(text[p - 1])) p--;
        if (!IsIdentChar(text[p])) return string.Empty;

        int start = p;
        while (start > 0 && IsIdentChar(text[start - 1])) start--;
        int end = p + 1;
        while (end < text.Length && IsIdentChar(text[end])) end++;
        return text.Substring(start, end - start);
    }

    private static string ReadWholeTokenAt(string text, int offset, bool stopOnQuote)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        int p = Math.Clamp(offset, 0, text.Length);
        if (p == text.Length && p > 0) p--;
        int start = p;
        while (start > 0 && !char.IsWhiteSpace(text[start - 1]) && text[start - 1] != '<' && (!stopOnQuote || text[start - 1] != '"'))
        {
            start--;
        }

        int end = p;
        while (end < text.Length && !char.IsWhiteSpace(text[end]) && text[end] != '>' && text[end] != '/' && (!stopOnQuote || text[end] != '"'))
        {
            end++;
        }

        return end > start ? text.Substring(start, end - start) : string.Empty;
    }

    private static bool IsIdentChar(char c) => char.IsLetterOrDigit(c) || c == '_';
}
