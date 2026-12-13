using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Ravia.Compiler.Diagnostics;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Routing;
using Ravia.LanguageServer.Projection;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;

namespace Ravia.LanguageServer.Handlers;

internal static class RouteCompletionAndHoverHelper
{
    private static readonly CSharpParseOptions ParseOptions =
        CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    public static async Task<LspCompletionList> CompletePageRouteTemplateAsync(
        OpenDocument document,
        CursorContext ctx,
        IRoslynWorkspace workspace,
        CancellationToken ct)
    {
        var items = new List<LspCompletionItem>(32);
        LspRange replaceRange = document.Positions.GetRange(ctx.ReplaceStart, ctx.ReplaceLength);
        SemanticSnapshot? snapshot = await workspace.GetSemanticSnapshotAsync(document, ct: ct).ConfigureAwait(false);

        if (ctx.IsPageConstraint)
        {
            for (int i = 0; i < RouteTemplateParser.BuiltInConstraints.Length; i++)
            {
                RouteConstraintInfo c = RouteTemplateParser.BuiltInConstraints[i];
                if (ctx.Prefix.Length == 0 || c.Name.StartsWith(ctx.Prefix, StringComparison.OrdinalIgnoreCase))
                {
                    items.Add(new LspCompletionItem
                    {
                        Label = c.Name,
                        Kind = LspCompletionItemKind.Keyword,
                        Detail = c.ClrFullTypeName.Replace("global::", string.Empty),
                        Documentation = new LspMarkupContent { Value = c.Summary },
                        TextEdit = new LspTextEdit { Range = replaceRange, NewText = c.Name },
                        SortText = "0_" + c.Name,
                    });
                }
            }

            if (snapshot is not null)
            {
                AddAccessibleEnumConstraintCompletions(document, snapshot.SemanticModel.Compilation, ctx.Prefix, replaceRange, items);
            }
        }
        else
        {
            var seenProps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. [Parameter] properties declared in @code blocks.
            foreach ((string propName, string typeName, _) in ScanCodeBlockParameterProperties(document))
            {
                if (seenProps.Add(propName) &&
                    (ctx.Prefix.Length == 0 || propName.StartsWith(ctx.Prefix, StringComparison.OrdinalIgnoreCase)))
                {
                    items.Add(new LspCompletionItem
                    {
                        Label = propName,
                        Kind = LspCompletionItemKind.Property,
                        Detail = $"[Parameter] {typeName} {propName}",
                        TextEdit = new LspTextEdit { Range = replaceRange, NewText = propName },
                        SortText = "0_" + propName,
                    });
                }
            }

            // 2. [Parameter] properties from Roslyn symbols (code-behind & @inherits base classes).
            if (snapshot is not null)
            {
                INamedTypeSymbol? selfType = ResolveComponentType(document, snapshot.SemanticModel.Compilation);
                for (INamedTypeSymbol? cur = selfType; cur is not null; cur = cur.BaseType)
                {
                    if (string.Equals(RouteDiscovery.GetFullMetadataName(cur), "Ravia.RaviaComponent", StringComparison.Ordinal))
                    {
                        break;
                    }

                    foreach (ISymbol member in cur.GetMembers())
                    {
                        if (member is IPropertySymbol prop &&
                            !prop.IsStatic &&
                            HasParameterAttribute(prop) &&
                            seenProps.Add(prop.Name) &&
                            (ctx.Prefix.Length == 0 || prop.Name.StartsWith(ctx.Prefix, StringComparison.OrdinalIgnoreCase)))
                        {
                            items.Add(new LspCompletionItem
                            {
                                Label = prop.Name,
                                Kind = LspCompletionItemKind.Property,
                                Detail = $"[Parameter] {prop.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)} {prop.Name}",
                                TextEdit = new LspTextEdit { Range = replaceRange, NewText = prop.Name },
                                SortText = "0_" + prop.Name,
                            });
                        }
                    }
                }
            }
        }

        return new LspCompletionList { IsIncomplete = false, Items = items };
    }

    public static async Task<LspHover?> TryBuildPageHoverAsync(
        OpenDocument document,
        int offset,
        IRoslynWorkspace workspace,
        CancellationToken ct)
    {
        if (document.Parsed.Pages.IsEmpty)
        {
            return null;
        }

        RazorPageDirective? hitPage = FindPageDirectiveAtOffset(document.Parsed, offset);
        if (hitPage is null)
        {
            return null;
        }

        if (!RouteTemplateParser.TryParse(hitPage.RawTemplate, out ParsedRouteTemplate? parsed, out string? parseError) || parsed is null)
        {
            return new LspHover
            {
                Contents = new LspMarkupContent
                {
                    Value = $"**`@page \"{hitPage.RawTemplate}\"`**\n\nInvalid route template: {parseError}",
                },
            };
        }

        int relOffset = hitPage.TemplateSpan.Length == hitPage.RawTemplate.Length
            ? offset - hitPage.TemplateSpan.StartOffset
            : -1;

        SemanticSnapshot? snapshot = await workspace.GetSemanticSnapshotAsync(document, ct: ct).ConfigureAwait(false);

        // Check if cursor is specifically on a `{Param}` name or `:constraint`.
        if (relOffset >= 0)
        {
            for (int i = 0; i < parsed.Segments.Length; i++)
            {
                RouteTemplateSegment seg = parsed.Segments[i];
                if (!seg.IsParam) continue;

                if (seg.ConstraintOffset >= 0 &&
                    relOffset >= seg.ConstraintOffset &&
                    relOffset <= seg.ConstraintOffset + seg.ConstraintLength)
                {
                    string cName = seg.Constraint!;
                    string detail = RouteTemplateParser.TryGetBuiltInConstraint(cName, out RouteConstraintInfo info)
                        ? $"{info.Summary}\n\nCLR type: `{info.ClrFullTypeName.Replace("global::", string.Empty)}`"
                        : ResolveCustomConstraintHover(document, cName, snapshot?.SemanticModel.Compilation);
                    return new LspHover
                    {
                        Contents = new LspMarkupContent
                        {
                            Value = $"**Route constraint `:{cName}`** (parameter `{{{seg.Text}:{cName}}}`)\n\n{detail}\n\nNormalized pattern: `{parsed.NormalizedRegistryPattern}`",
                        },
                    };
                }

                if (relOffset >= seg.NameOffset && relOffset <= seg.NameOffset + seg.NameLength)
                {
                    string bindingSig = ResolveBoundPropertySignature(document, seg.Text, snapshot?.SemanticModel.Compilation);
                    string constraintText = string.IsNullOrEmpty(seg.Constraint) ? "unconstrained" : $"constraint `:{seg.Constraint}`";
                    return new LspHover
                    {
                        Contents = new LspMarkupContent
                        {
                            Value = $"**Route parameter `{{{seg.Text}}}`** ({constraintText})\n\nBound property: `{bindingSig}`\n\nNormalized `RouteRegistry` pattern: `{parsed.NormalizedRegistryPattern}`",
                        },
                    };
                }
            }
        }

        // General @page directive hover.
        var md = new StringBuilder();
        md.Append("**`@page \"").Append(hitPage.RawTemplate).AppendLine("\"`**\n");
        md.Append("- Normalized `RouteRegistry` pattern: `").Append(parsed.NormalizedRegistryPattern).AppendLine("`");
        md.Append("- Component: `").Append(document.Parsed.Namespace).Append('.').Append(document.Parsed.ComponentName).AppendLine("`");
        md.Append("- Typed builder: `Routes.").Append(document.Parsed.ComponentName).AppendLine("(...)`");
        return new LspHover
        {
            Contents = new LspMarkupContent { Value = md.ToString().TrimEnd() },
        };
    }

    public static LspLocation? TryResolvePageDefinition(
        OpenDocument document,
        int offset,
        SemanticSnapshot? snapshot)
    {
        if (document.Parsed.Pages.IsEmpty)
        {
            return null;
        }

        RazorPageDirective? hitPage = FindPageDirectiveAtOffset(document.Parsed, offset);
        if (hitPage is null || hitPage.TemplateSpan.Length != hitPage.RawTemplate.Length)
        {
            return null;
        }

        if (!RouteTemplateParser.TryParse(hitPage.RawTemplate, out ParsedRouteTemplate? parsed, out _) || parsed is null)
        {
            return null;
        }

        int relOffset = offset - hitPage.TemplateSpan.StartOffset;
        for (int i = 0; i < parsed.Segments.Length; i++)
        {
            RouteTemplateSegment seg = parsed.Segments[i];
            if (!seg.IsParam) continue;

            if (relOffset >= seg.NameOffset && relOffset <= seg.NameOffset + seg.NameLength)
            {
                // 1. Check @code block properties case-insensitively.
                foreach ((string propName, _, SourceSpan span) in ScanCodeBlockParameterProperties(document))
                {
                    if (string.Equals(propName, seg.Text, StringComparison.OrdinalIgnoreCase))
                    {
                        return new LspLocation(document.Uri, document.Positions.GetRange(span.StartOffset, span.Length));
                    }
                }

                // 2. Check Roslyn symbols (code-behind & @inherits base class) case-insensitively.
                if (snapshot is not null)
                {
                    INamedTypeSymbol? selfType = ResolveComponentType(document, snapshot.SemanticModel.Compilation);
                    for (INamedTypeSymbol? cur = selfType; cur is not null; cur = cur.BaseType)
                    {
                        foreach (ISymbol member in cur.GetMembers())
                        {
                            if (member is IPropertySymbol prop &&
                                !prop.IsStatic &&
                                string.Equals(prop.Name, seg.Text, StringComparison.OrdinalIgnoreCase))
                            {
                                LspLocation? loc = TrySymbolLocation(prop, document, snapshot);
                                if (loc is not null) return loc;
                            }
                        }
                    }
                }
            }

            if (seg.ConstraintOffset >= 0 &&
                relOffset >= seg.ConstraintOffset &&
                relOffset <= seg.ConstraintOffset + seg.ConstraintLength &&
                snapshot is not null &&
                !RouteTemplateParser.TryGetBuiltInConstraint(seg.Constraint!, out _))
            {
                PageComponentInput input = PageComponentInput.FromDocument(document.Parsed);
                INamedTypeSymbol? selfType = ResolveComponentType(document, snapshot.SemanticModel.Compilation);
                ITypeSymbol? sym = RouteDiscovery.ResolveTypeSymbol(seg.Constraint!, input, selfType, snapshot.SemanticModel.Compilation);
                if (sym is not null)
                {
                    return TrySymbolLocation(sym, document, snapshot);
                }
            }
        }

        return null;
    }

    public static void CollectRouteDiagnostics(
        OpenDocument document,
        SemanticSnapshot? snapshot,
        List<LspDiagnostic> diagnostics,
        CancellationToken ct)
    {
        if (snapshot is null)
        {
            return;
        }

        Compilation comp = snapshot.SemanticModel.Compilation;
        if (comp.GetTypeByMetadataName("Ravia.Navigation.RouteRegistry") is null)
        {
            return;
        }

        IReadOnlyList<RazorDocumentModel> peerDocs = snapshot.PeerParsedDocuments ?? new[] { document.Parsed };
        var pageInputs = new List<PageComponentInput>();
        bool docIncluded = false;
        for (int i = 0; i < peerDocs.Count; i++)
        {
            if (string.Equals(peerDocs[i].FilePath, document.FilePath, StringComparison.OrdinalIgnoreCase))
            {
                docIncluded = true;
            }

            if (!peerDocs[i].Pages.IsEmpty)
            {
                pageInputs.Add(PageComponentInput.FromDocument(peerDocs[i]));
            }
        }

        if (!docIncluded && !document.Parsed.Pages.IsEmpty)
        {
            pageInputs.Add(PageComponentInput.FromDocument(document.Parsed));
        }

        // 1. Report @page route discovery RAV061 / RAV031 / RAV032 diagnostics targeting this document.
        RouteCompilationModel routeModel = RouteDiscovery.Discover(
            comp,
            EquatableArray<PageComponentInput>.FromList(pageInputs),
            explicitRoutesNamespace: null,
            rootNamespace: document.RootNamespace ?? document.Parsed.Namespace,
            ct);

        for (int i = 0; i < routeModel.Diagnostics.Length; i++)
        {
            RouteDiagnosticModel d = routeModel.Diagnostics[i];
            if (!string.Equals(d.FilePath, document.FilePath, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            LspRange range = ResolveAnchorRange(document, d);
            DiagnosticDescriptor desc = RaviaDiagnostics.Resolve(d.DiagnosticId);
            string msg = string.Format(CultureInfo.InvariantCulture, desc.MessageFormat.ToString(CultureInfo.InvariantCulture), d.Subject, d.Message);
            diagnostics.Add(new LspDiagnostic
            {
                Range = range,
                Severity = 1,
                Code = d.DiagnosticId,
                Source = "ravia",
                Message = msg,
            });
        }

        // 2. Validate hardcoded navigation string literals inside this document against all known routes.
        CollectNavigationLiteralDiagnostics(document, snapshot, routeModel, peerDocs, diagnostics, ct);
    }

    private static void CollectNavigationLiteralDiagnostics(
        OpenDocument document,
        SemanticSnapshot snapshot,
        RouteCompilationModel routeModel,
        IReadOnlyList<RazorDocumentModel> peerDocs,
        List<LspDiagnostic> diagnostics,
        CancellationToken ct)
    {
        Compilation comp = snapshot.SemanticModel.Compilation;
        var entries = new List<RaviaRouteLiteralAnalyzer.AnalyzedRouteEntry>();
        var seenKeys = new Dictionary<string, int>(StringComparer.Ordinal);
        bool hasAnyPage = !routeModel.Routes.IsEmpty;

        for (int i = 0; i < routeModel.Routes.Length; i++)
        {
            if (RouteTemplateParser.TryParse(routeModel.Routes[i].CanonicalMetadataTemplate, out ParsedRouteTemplate? tpl, out _, allowNestedMetadataSeparator: true) && tpl is not null)
            {
                AddEntry(tpl, ownerDoc: null, comp, entries, seenKeys);
            }
        }

        for (int i = 0; i < peerDocs.Count; i++)
        {
            for (int p = 0; p < peerDocs[i].Pages.Length; p++)
            {
                if (RouteTemplateParser.TryParse(peerDocs[i].Pages[p].RawTemplate, out ParsedRouteTemplate? tpl, out _) && tpl is not null)
                {
                    hasAnyPage = true;
                    AddEntry(tpl, peerDocs[i], comp, entries, seenKeys);
                }
            }
        }

        foreach (IAssemblySymbol refAsm in comp.SourceModule.ReferencedAssemblySymbols)
        {
            List<string>? asmTemplates = null;
            bool hasRouteModule = false;
            foreach (AttributeData attr in refAsm.GetAttributes())
            {
                if (!string.Equals(RouteDiscovery.GetFullMetadataName(attr.AttributeClass), RouteDiscovery.AssemblyMetadataAttrName, StringComparison.Ordinal) ||
                    attr.ConstructorArguments.Length != 2 ||
                    attr.ConstructorArguments[0].Value is not string key ||
                    attr.ConstructorArguments[1].Value is not string raw)
                {
                    continue;
                }

                if (string.Equals(key, "Ravia.RouteModule", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(raw))
                {
                    hasRouteModule = true;
                }
                else if (string.Equals(key, "Ravia.Route", StringComparison.Ordinal))
                {
                    asmTemplates ??= new List<string>(4);
                    asmTemplates.Add(raw);
                }
            }

            if (!hasRouteModule || asmTemplates is null)
            {
                continue;
            }

            for (int t = 0; t < asmTemplates.Count; t++)
            {
                if (RouteTemplateParser.TryParse(asmTemplates[t], out ParsedRouteTemplate? tpl, out _, allowNestedMetadataSeparator: true) &&
                    tpl is not null)
                {
                    hasAnyPage = true;
                    AddEntry(tpl, ownerDoc: null, comp, entries, seenKeys);
                }
            }
        }

        if (!hasAnyPage)
        {
            return;
        }

        // Include manual RouteRegistry.Map("...", ...) routes from syntax trees.
        foreach (SyntaxTree tree in comp.SyntaxTrees)
        {
            if (tree.FilePath.EndsWith(RaviaRouteEmitter.HintName, StringComparison.OrdinalIgnoreCase)) continue;
            SyntaxNode treeRoot = tree.GetRoot(ct);
            foreach (InvocationExpressionSyntax inv in treeRoot.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                string? mName = inv.Expression switch
                {
                    MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
                    IdentifierNameSyntax id => id.Identifier.ValueText,
                    _ => null,
                };
                if (string.Equals(mName, "Map", StringComparison.Ordinal) &&
                    inv.ArgumentList.Arguments.Count is >= 2 and <= 3 &&
                    inv.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit &&
                    lit.IsKind(SyntaxKind.StringLiteralExpression) &&
                    lit.Token.ValueText.StartsWith("/", StringComparison.Ordinal) &&
                    RouteTemplateParser.TryParse(lit.Token.ValueText, out ParsedRouteTemplate? tpl, out _) &&
                    tpl is not null &&
                    !seenKeys.ContainsKey(tpl.StructuralKey))
                {
                    seenKeys[tpl.StructuralKey] = entries.Count;
                    entries.Add(new RaviaRouteLiteralAnalyzer.AnalyzedRouteEntry(tpl, ImmutableArray<RaviaRouteLiteralAnalyzer.AnalyzedEnumConstraint>.Empty));
                }
            }
        }

        ImmutableArray<RaviaRouteLiteralAnalyzer.AnalyzedRouteEntry> knownRoutes = entries.ToImmutableArray();
        var suggestionTemplates = new ParsedRouteTemplate[knownRoutes.Length];
        for (int i = 0; i < knownRoutes.Length; i++)
        {
            suggestionTemplates[i] = knownRoutes[i].Template;
        }

        INamedTypeSymbol? iNavSym = comp.GetTypeByMetadataName("Ravia.Navigation.INavigator");
        INamedTypeSymbol? navCtrlSym = comp.GetTypeByMetadataName("Ravia.Navigation.NavigationController");
        INamedTypeSymbol? shellNavSym = comp.GetTypeByMetadataName("Ravia.Navigation.ShellNavigationController");
        INamedTypeSymbol? shellBranchSym = comp.GetTypeByMetadataName("Ravia.Navigation.ShellBranch");

        SyntaxNode root = snapshot.ProjectedTree.GetRoot(ct);
        foreach (SyntaxNode node in root.DescendantNodes())
        {
            IOperation? argValue = null;
            if (node is InvocationExpressionSyntax)
            {
                if (snapshot.SemanticModel.GetOperation(node, ct) is IInvocationOperation invOp)
                {
                    INamedTypeSymbol? owner = invOp.TargetMethod.ContainingType;
                    string name = invOp.TargetMethod.Name;
                    bool isNav =
                        (iNavSym is not null && SymbolEqualityComparer.Default.Equals(owner, iNavSym) &&
                         name is "Push" or "PushAsync" or "Replace" or "TryReplaceAsync") ||
                        (navCtrlSym is not null && SymbolEqualityComparer.Default.Equals(owner, navCtrlSym) &&
                         name is "Push" or "PushAsync" or "Replace" or "ResetTo" or "TryReplaceAsync") ||
                        (shellNavSym is not null && SymbolEqualityComparer.Default.Equals(owner, shellNavSym) &&
                         string.Equals(name, "NavigateDeepLinkAsync", StringComparison.Ordinal));
                    if (isNav)
                    {
                        foreach (IArgumentOperation arg in invOp.Arguments)
                        {
                            if (string.Equals(arg.Parameter?.Name, "path", StringComparison.Ordinal))
                            {
                                argValue = arg.Value;
                                break;
                            }
                        }
                    }
                }
            }
            else if (node is BaseObjectCreationExpressionSyntax)
            {
                if (snapshot.SemanticModel.GetOperation(node, ct) is IObjectCreationOperation ctorOp &&
                    ctorOp.Type is INamedTypeSymbol createdType &&
                    ((navCtrlSym is not null && SymbolEqualityComparer.Default.Equals(createdType, navCtrlSym)) ||
                     (shellBranchSym is not null && SymbolEqualityComparer.Default.Equals(createdType, shellBranchSym))))
                {
                    foreach (IArgumentOperation arg in ctorOp.Arguments)
                    {
                        if (arg.ArgumentKind != ArgumentKind.DefaultValue &&
                            (string.Equals(arg.Parameter?.Name, "initialPath", StringComparison.Ordinal) ||
                             string.Equals(arg.Parameter?.Name, "InitialPath", StringComparison.Ordinal)))
                        {
                            argValue = arg.Value;
                            break;
                        }
                    }
                }
            }

            if (argValue is null || !argValue.ConstantValue.HasValue || argValue.ConstantValue.Value is not string literal)
            {
                continue;
            }

            if (!RaviaRouteLiteralAnalyzer.TryValidateLiteralAgainstKnownRoutes(literal, knownRoutes, suggestionTemplates, out string? errorMessage))
            {
                Microsoft.CodeAnalysis.Text.TextSpan span = argValue.Syntax.Span;
                if (snapshot.Projected.SpanMap.TryMapProjectedSpanToRavia(span.Start, span.Length, out int raviaStart, out int raviaLen))
                {
                    string fmt = RaviaDiagnostics.InvalidPageRoute.MessageFormat.ToString(CultureInfo.InvariantCulture);
                    diagnostics.Add(new LspDiagnostic
                    {
                        Range = document.Positions.GetRange(raviaStart, Math.Max(1, raviaLen)),
                        Severity = 1,
                        Code = "RAV061",
                        Source = "ravia",
                        Message = string.Format(CultureInfo.InvariantCulture, fmt, literal, errorMessage),
                    });
                }
            }
        }
    }

    private static void AddEntry(
        ParsedRouteTemplate tpl,
        RazorDocumentModel? ownerDoc,
        Compilation comp,
        List<RaviaRouteLiteralAnalyzer.AnalyzedRouteEntry> entries,
        Dictionary<string, int> seenKeys)
    {
        if (seenKeys.ContainsKey(tpl.StructuralKey)) return;

        List<RaviaRouteLiteralAnalyzer.AnalyzedEnumConstraint>? enums = null;
        for (int i = 0; i < tpl.Segments.Length; i++)
        {
            RouteTemplateSegment seg = tpl.Segments[i];
            if (!seg.IsParam || string.IsNullOrEmpty(seg.Constraint) || RouteTemplateParser.TryGetBuiltInConstraint(seg.Constraint!, out _))
            {
                continue;
            }

            string constraint = seg.Constraint!;
            INamedTypeSymbol? sym = comp.GetTypeByMetadataName(constraint);
            if (sym is null && ownerDoc is not null)
            {
                sym = RouteDiscovery.ResolveTypeSymbol(
                    constraint,
                    PageComponentInput.FromDocument(ownerDoc),
                    componentSymbol: null,
                    comp) as INamedTypeSymbol;
            }

            if (sym is null)
            {
                int lastDot = constraint.LastIndexOf('.');
                if (lastDot > 0)
                {
                    sym = comp.GetTypeByMetadataName(constraint.Substring(0, lastDot) + "+" + constraint.Substring(lastDot + 1));
                }
            }

            if (sym is { TypeKind: TypeKind.Enum })
            {
                enums ??= new List<RaviaRouteLiteralAnalyzer.AnalyzedEnumConstraint>();
                enums.Add(RaviaRouteLiteralAnalyzer.AnalyzedEnumConstraint.FromEnumSymbol(constraint, sym));
            }
        }

        seenKeys[tpl.StructuralKey] = entries.Count;
        entries.Add(new RaviaRouteLiteralAnalyzer.AnalyzedRouteEntry(
            tpl,
            enums is null ? ImmutableArray<RaviaRouteLiteralAnalyzer.AnalyzedEnumConstraint>.Empty : enums.ToImmutableArray()));
    }

    private static LspRange ResolveAnchorRange(OpenDocument document, RouteDiagnosticModel d)
    {
        if (d.AnchorKind == RouteDiagnosticAnchorKind.PageDirective &&
            (uint)d.AnchorIndex < (uint)document.Parsed.Pages.Length)
        {
            RazorPageDirective p = document.Parsed.Pages[d.AnchorIndex];
            return document.Positions.GetRange(p.TemplateSpan.Length > 0 ? p.TemplateSpan : p.Span);
        }

        if (d.AnchorKind == RouteDiagnosticAnchorKind.AttributeDirective &&
            (uint)d.AnchorIndex < (uint)document.Parsed.Attributes.Length)
        {
            return document.Positions.GetRange(document.Parsed.Attributes[d.AnchorIndex].Span);
        }

        if (d.AnchorKind == RouteDiagnosticAnchorKind.CodeProperty && !string.IsNullOrEmpty(d.AnchorText))
        {
            foreach ((string propName, _, SourceSpan span) in ScanCodeBlockParameterProperties(document))
            {
                if (string.Equals(propName, d.AnchorText, StringComparison.Ordinal))
                {
                    return document.Positions.GetRange(span.StartOffset, span.Length);
                }
            }
        }

        if (!document.Parsed.Pages.IsEmpty)
        {
            return document.Positions.GetRange(document.Parsed.Pages[0].Span);
        }

        return new LspRange(new LspPosition(0, 0), new LspPosition(0, 1));
    }

    private static RazorPageDirective? FindPageDirectiveAtOffset(RazorDocumentModel doc, int offset)
    {
        for (int i = 0; i < doc.Pages.Length; i++)
        {
            RazorPageDirective p = doc.Pages[i];
            if (offset >= p.Span.StartOffset && offset <= p.Span.StartOffset + p.Span.Length)
            {
                return p;
            }
        }

        return null;
    }

    private static List<(string Name, string TypeName, SourceSpan Span)> ScanCodeBlockParameterProperties(OpenDocument document)
    {
        var results = new List<(string, string, SourceSpan)>();
        for (int b = 0; b < document.Parsed.CodeBlocks.Length; b++)
        {
            RazorCodeBlock block = document.Parsed.CodeBlocks[b];
            if (string.IsNullOrWhiteSpace(block.Code)) continue;

            const string prefix = "partial class __RaviaRoutePropScan {\n";
            SyntaxTree tree = CSharpSyntaxTree.ParseText(prefix + block.Code + "\n}", ParseOptions);
            SyntaxNode root = tree.GetRoot();
            foreach (PropertyDeclarationSyntax prop in root.DescendantNodes().OfType<PropertyDeclarationSyntax>())
            {
                if (prop.Parent is not ClassDeclarationSyntax cls ||
                    !string.Equals(cls.Identifier.ValueText, "__RaviaRoutePropScan", StringComparison.Ordinal) ||
                    prop.Modifiers.Any(SyntaxKind.StaticKeyword))
                {
                    continue;
                }

                bool hasParam = false;
                for (int i = 0; i < prop.AttributeLists.Count && !hasParam; i++)
                {
                    foreach (AttributeSyntax attr in prop.AttributeLists[i].Attributes)
                    {
                        string n = attr.Name.ToString();
                        if (n is "Parameter" or "ParameterAttribute" ||
                            n.EndsWith(".Parameter", StringComparison.Ordinal) ||
                            n.EndsWith(".ParameterAttribute", StringComparison.Ordinal))
                        {
                            hasParam = true;
                            break;
                        }
                    }
                }

                if (!hasParam) continue;

                int raviaOffset = block.StartOffset + Math.Max(0, prop.Identifier.Span.Start - prefix.Length);
                var span = new SourceSpan(raviaOffset, prop.Identifier.Span.Length, 1, 1);
                results.Add((prop.Identifier.ValueText, prop.Type.ToString().Trim(), span));
            }
        }

        return results;
    }

    private static void AddAccessibleEnumConstraintCompletions(
        OpenDocument document,
        Compilation compilation,
        string prefix,
        LspRange replaceRange,
        List<LspCompletionItem> items)
    {
        var namespaces = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(document.Parsed.Namespace)) namespaces.Add(document.Parsed.Namespace);
        for (int i = 0; i < document.Parsed.Usings.Length; i++)
        {
            namespaces.Add(document.Parsed.Usings[i].Replace("global::", string.Empty));
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string nsName in namespaces)
        {
            INamespaceSymbol? nsSym = ResolveNamespace(compilation.GlobalNamespace, nsName);
            if (nsSym is null) continue;
            foreach (INamedTypeSymbol type in nsSym.GetTypeMembers())
            {
                if (type.TypeKind == TypeKind.Enum &&
                    compilation.IsSymbolAccessibleWithin(type, compilation.Assembly) &&
                    seen.Add(type.Name) &&
                    (prefix.Length == 0 || type.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                {
                    items.Add(new LspCompletionItem
                    {
                        Label = type.Name,
                        Kind = LspCompletionItemKind.Enum,
                        Detail = $"enum {type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}",
                        TextEdit = new LspTextEdit { Range = replaceRange, NewText = type.Name },
                        SortText = "1_" + type.Name,
                    });
                }
            }
        }
    }

    private static INamespaceSymbol? ResolveNamespace(INamespaceSymbol root, string fullName)
    {
        INamespaceSymbol? cur = root;
        foreach (string part in fullName.Split('.'))
        {
            cur = cur?.GetNamespaceMembers().FirstOrDefault(n => string.Equals(n.Name, part, StringComparison.Ordinal));
            if (cur is null) return null;
        }

        return cur;
    }

    private static INamedTypeSymbol? ResolveComponentType(OpenDocument document, Compilation compilation)
    {
        string full = string.IsNullOrEmpty(document.Parsed.Namespace)
            ? document.Parsed.ComponentName
            : document.Parsed.Namespace + "." + document.Parsed.ComponentName;
        return compilation.GetTypeByMetadataName(full);
    }

    private static bool HasParameterAttribute(IPropertySymbol prop)
    {
        foreach (AttributeData attr in prop.GetAttributes())
        {
            if (string.Equals(RouteDiscovery.GetFullMetadataName(attr.AttributeClass), RouteDiscovery.ParameterAttrMetadataName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string ResolveBoundPropertySignature(OpenDocument document, string placeholderName, Compilation? compilation)
    {
        foreach ((string name, string typeName, _) in ScanCodeBlockParameterProperties(document))
        {
            if (string.Equals(name, placeholderName, StringComparison.OrdinalIgnoreCase))
            {
                return $"[Parameter] {typeName} {name}";
            }
        }

        if (compilation is not null)
        {
            INamedTypeSymbol? selfType = ResolveComponentType(document, compilation);
            for (INamedTypeSymbol? cur = selfType; cur is not null; cur = cur.BaseType)
            {
                foreach (ISymbol m in cur.GetMembers())
                {
                    if (m is IPropertySymbol prop &&
                        !prop.IsStatic &&
                        string.Equals(prop.Name, placeholderName, StringComparison.OrdinalIgnoreCase))
                    {
                        return $"[Parameter] {prop.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)} {prop.Name}";
                    }
                }
            }
        }

        return $"(unbound placeholder '{placeholderName}')";
    }

    private static string ResolveCustomConstraintHover(OpenDocument document, string constraint, Compilation? compilation)
    {
        if (compilation is null) return $"Custom route constraint `{constraint}`.";
        PageComponentInput input = PageComponentInput.FromDocument(document.Parsed);
        ITypeSymbol? sym = RouteDiscovery.ResolveTypeSymbol(constraint, input, ResolveComponentType(document, compilation), compilation);
        if (sym is null) return $"Unresolved route constraint `{constraint}`.";
        return sym.TypeKind == TypeKind.Enum
            ? $"Enum route constraint `{sym.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}` (case-insensitive member name)."
            : $"Custom `ISpanParsable<T>` constraint `{sym.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}`.";
    }

    private static LspLocation? TrySymbolLocation(ISymbol symbol, OpenDocument document, SemanticSnapshot snapshot)
    {
        foreach (Location loc in symbol.Locations)
        {
            if (!loc.IsInSource || loc.SourceTree is null) continue;
            if (loc.SourceTree == snapshot.ProjectedTree)
            {
                if (snapshot.Projected.SpanMap.TryMapProjectedSpanToRavia(loc.SourceSpan.Start, loc.SourceSpan.Length, out int rStart, out int rLen))
                {
                    return new LspLocation(document.Uri, document.Positions.GetRange(rStart, rLen));
                }

                continue;
            }

            if (string.IsNullOrEmpty(loc.SourceTree.FilePath)) continue;
            FileLinePositionSpan ls = loc.GetLineSpan();
            return new LspLocation(
                PositionMapper.FilePathToUri(loc.SourceTree.FilePath),
                new LspRange(
                    new LspPosition(ls.StartLinePosition.Line, ls.StartLinePosition.Character),
                    new LspPosition(ls.EndLinePosition.Line, ls.EndLinePosition.Character)));
        }

        return null;
    }
}
