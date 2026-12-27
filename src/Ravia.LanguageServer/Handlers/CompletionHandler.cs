using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Ravia.Compiler.Styling;
using Ravia.LanguageServer.Projection;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;

namespace Ravia.LanguageServer.Handlers;

internal static class CompletionHandler
{
    private static readonly string[] BreakpointPrefixes = { "sm:", "md:", "lg:", "xl:" };
    private static readonly string[] VariantPrefixes = { "hover:", "focus:", "active:" };
    private static readonly (string Name, string Detail)[] RaviaDirectives =
    {
        ("page", "Declare a compile-time route template (e.g. @page \"/items/{Id:int}\") for this component"),
        ("using", "Import a C# namespace into this .ravia component"),
        ("inject", "Inject a service from IServiceProvider as a component property"),
        ("namespace", "Override the generated C# namespace for this .ravia component"),
        ("inherits", "Specify a custom RaviaComponent base class for this .ravia component"),
        ("typeparam", "Declare a generic type parameter (with optional 'where' constraints) for this .ravia component"),
        ("implements", "Implement an interface (e.g. ICanDeactivate) on this .ravia component"),
        ("attribute", "Apply a C# attribute (e.g. [RaviaPreview]) to this .ravia component class"),
        ("code", "Declare C# fields, properties, parameters, and methods for this component"),
    };

    public static async Task<LspCompletionList> HandleAsync(
        OpenDocument document,
        LspPosition position,
        IRoslynWorkspace workspace,
        CancellationToken ct)
    {
        if (document.Kind != OpenDocumentKind.RaviaMarkup)
        {
            return await StylesheetCompletionHelper.CompleteStylesheetOrThemeAsync(document, position, workspace, ct).ConfigureAwait(false);
        }

        int offset = document.Positions.GetOffset(position);
        CursorContext ctx = IncompleteCursorScanner.Detect(document.Text, offset);

        return ctx.Kind switch
        {
            CursorContextKind.TailwindClass => await CompleteTailwindAsync(document, ctx, workspace, ct).ConfigureAwait(false),
            CursorContextKind.StyleVariantValue => await CompleteStyleVariantOrCSharpAsync(document, offset, ctx, workspace, ct).ConfigureAwait(false),
            CursorContextKind.StyleScopeName => await StylesheetCompletionHelper.CompleteStyleScopeNameAsync(document, ctx, workspace, ct).ConfigureAwait(false),
            CursorContextKind.TagName => await CompleteTagNamesAsync(document, ctx.Prefix, workspace, ct).ConfigureAwait(false),
            CursorContextKind.AttributeName => await CompleteAttributesAsync(document, ctx.TargetTagName, ctx.TagStart, ctx.Prefix, workspace, ct).ConfigureAwait(false),
            CursorContextKind.CSharpMemberAccess => await CompleteCSharpMembersAsync(document, offset, ctx, workspace, ct).ConfigureAwait(false),
            CursorContextKind.CSharpExpression => await CompleteCSharpSymbolsAsync(document, offset, ctx.Prefix, workspace, ct).ConfigureAwait(false),
            CursorContextKind.Directive => await CompleteDirectivesAndCSharpAsync(document, offset, ctx, workspace, ct).ConfigureAwait(false),
            CursorContextKind.PageRouteTemplate => await RouteCompletionAndHoverHelper.CompletePageRouteTemplateAsync(document, ctx, workspace, ct).ConfigureAwait(false),
            _ => await TryCompleteProjectedCSharpAsync(document, offset, workspace, ct).ConfigureAwait(false),
        };
    }

    private static async Task<LspCompletionList> CompleteStyleVariantOrCSharpAsync(
        OpenDocument document,
        int offset,
        CursorContext ctx,
        IRoslynWorkspace workspace,
        CancellationToken ct)
    {
        if (string.Equals(ctx.AttributeName, "Variant", StringComparison.Ordinal) &&
            !string.IsNullOrWhiteSpace(ctx.TargetTagName))
        {
            SemanticSnapshot? snapshot = await workspace.GetSemanticSnapshotAsync(document, ct: ct).ConfigureAwait(false);
            string effectiveNs = snapshot?.EffectiveNamespace ?? document.RootNamespace ?? document.Parsed.Namespace;
            if (snapshot is not null &&
                !snapshot.ComponentMetadata.IsEmpty &&
                snapshot.ComponentMetadata.TryResolveComponent(ctx.TargetTagName!, effectiveNs, document.Parsed.Usings, out Ravia.Compiler.Parsing.ComponentDescriptor compDesc) &&
                compDesc.HasNonStyleVariantParameter)
            {
                return await CompleteCSharpSymbolsAsync(document, offset, ctx.Prefix, workspace, ct).ConfigureAwait(false);
            }
        }

        return await StylesheetCompletionHelper.CompleteStyleVariantValueAsync(document, ctx, workspace, ct).ConfigureAwait(false);
    }

    private static async Task<LspCompletionList> CompleteTailwindAsync(
        OpenDocument document,
        CursorContext ctx,
        IRoslynWorkspace workspace,
        CancellationToken ct)
    {
        DiscoveredProjectInfo projectInfo = ProjectDiscovery.DiscoverForFile(document.FilePath);
        StylesheetIdeContext stylesheets = await workspace.GetStylesheetContextAsync(document, ct).ConfigureAwait(false);
        return CompleteTailwind(
            ctx.Prefix,
            document.Positions.GetRange(ctx.ReplaceStart, ctx.ReplaceLength),
            projectInfo,
            stylesheets);
    }

    private static LspCompletionList CompleteTailwind(
        string rawPrefix,
        LspRange replaceRange,
        DiscoveredProjectInfo projectInfo,
        StylesheetIdeContext? stylesheets = null)
    {
        CustomThemeModel customTheme = stylesheets is not null && stylesheets.ThemeFiles.Count > 0
            ? stylesheets.CustomTheme
            : projectInfo.CustomTheme;
        var items = new List<LspCompletionItem>(64);
        string variantPrefix = string.Empty;
        string tokenPrefix = rawPrefix;

        int colonIdx = rawPrefix.LastIndexOf(':');
        if (colonIdx >= 0)
        {
            variantPrefix = rawPrefix.Substring(0, colonIdx + 1);
            tokenPrefix = rawPrefix.Substring(colonIdx + 1);

            bool isBreakpointOnly = Array.IndexOf(BreakpointPrefixes, variantPrefix) >= 0;
            if (isBreakpointOnly)
            {
                for (int i = 0; i < VariantPrefixes.Length; i++)
                {
                    if (VariantPrefixes[i].StartsWith(tokenPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        string stacked = variantPrefix + VariantPrefixes[i];
                        items.Add(new LspCompletionItem
                        {
                            Label = stacked,
                            Kind = LspCompletionItemKind.Keyword,
                            Detail = "Ravia responsive interactive variant",
                            TextEdit = new LspTextEdit { Range = replaceRange, NewText = stacked },
                            SortText = "0_" + stacked,
                        });
                    }
                }
            }
        }
        else
        {
            for (int i = 0; i < BreakpointPrefixes.Length; i++)
            {
                if (BreakpointPrefixes[i].StartsWith(rawPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    items.Add(new LspCompletionItem
                    {
                        Label = BreakpointPrefixes[i],
                        Kind = LspCompletionItemKind.Keyword,
                        Detail = "Ravia responsive breakpoint variant (sm:640 / md:768 / lg:1024 / xl:1280)",
                        TextEdit = new LspTextEdit { Range = replaceRange, NewText = BreakpointPrefixes[i] },
                        SortText = "00_" + BreakpointPrefixes[i],
                    });
                }
            }

            for (int i = 0; i < VariantPrefixes.Length; i++)
            {
                if (VariantPrefixes[i].StartsWith(rawPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    items.Add(new LspCompletionItem
                    {
                        Label = VariantPrefixes[i],
                        Kind = LspCompletionItemKind.Keyword,
                        Detail = "Ravia interactive state variant",
                        TextEdit = new LspTextEdit { Range = replaceRange, NewText = VariantPrefixes[i] },
                        SortText = "01_" + VariantPrefixes[i],
                    });
                }
            }
        }

        bool hasInteractiveVariantPrefix = HasInteractiveVariantPrefix(variantPrefix);
        string[] vocab = TailwindTokenTables.KnownSuggestionVocabulary;
        for (int i = 0; i < vocab.Length; i++)
        {
            string tok = vocab[i];
            if (variantPrefix.Length > 0 && IsBaseOnlyMotionDirective(tok))
            {
                continue;
            }

            if (hasInteractiveVariantPrefix && IsNonInteractiveOnlyToken(tok))
            {
                continue;
            }

            if (tokenPrefix.Length > 0 && !tok.StartsWith(tokenPrefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string fullLabel = variantPrefix + tok;
            bool isColor = IsTailwindColorCompletion(tok);
            items.Add(new LspCompletionItem
            {
                Label = fullLabel,
                Kind = isColor ? LspCompletionItemKind.Color : LspCompletionItemKind.Value,
                Detail = "Ravia Tailwind utility",
                Documentation = new LspMarkupContent { Value = TailwindTokenDescriptions.DescribeToken(fullLabel, customTheme) },
                TextEdit = new LspTextEdit { Range = replaceRange, NewText = fullLabel },
                SortText = "1_" + fullLabel,
            });
        }

        StylesheetCompletionHelper.AppendPublicClassesToTailwindCompletions(
            items,
            variantPrefix,
            tokenPrefix,
            replaceRange,
            stylesheets);

        if (customTheme.HasColors)
        {
            string[] prefixes = { "bg-", "text-", "border-", "ring-", "shadow-", "from-", "via-", "to-", "shadow-inner-", "ring-glow-", "shimmer-" };
            for (int i = 0; i < customTheme.Colors.Length; i++)
            {
                CustomThemeColorEntry color = customTheme.Colors[i];
                if (color.IsBuiltInOverride)
                {
                    continue;
                }

                for (int p = 0; p < prefixes.Length; p++)
                {
                    string tok = prefixes[p] + color.TokenName;
                    if (tokenPrefix.Length > 0 && !tok.StartsWith(tokenPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string fullLabel = variantPrefix + tok;
                    items.Add(new LspCompletionItem
                    {
                        Label = fullLabel,
                        Kind = LspCompletionItemKind.Color,
                        Detail = $"Custom @theme color (slot {color.SlotIndex})",
                        Documentation = new LspMarkupContent { Value = TailwindTokenDescriptions.DescribeToken(fullLabel, customTheme) },
                        TextEdit = new LspTextEdit { Range = replaceRange, NewText = fullLabel },
                        SortText = "09_" + fullLabel,
                    });
                }
            }
        }

        if (!projectInfo.LocalFonts.IsEmpty)
        {
            for (int i = 0; i < projectInfo.LocalFonts.Length; i++)
            {
                string family = projectInfo.LocalFonts[i];
                string encodedFamily = family.Replace(' ', '_');
                string tok = $"font-[{encodedFamily}]";
                if (tokenPrefix.Length > 0 && !tok.StartsWith(tokenPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string fullLabel = variantPrefix + tok;
                items.Add(new LspCompletionItem
                {
                    Label = fullLabel,
                    Kind = LspCompletionItemKind.Value,
                    Detail = $"Custom <RaviaFont> family '{family}'",
                    Documentation = new LspMarkupContent { Value = TailwindTokenDescriptions.DescribeToken(fullLabel, customTheme) },
                    TextEdit = new LspTextEdit { Range = replaceRange, NewText = fullLabel },
                    SortText = "08_" + fullLabel,
                });
            }
        }

        return new LspCompletionList { Items = items };
    }

    private static bool IsBaseOnlyMotionDirective(string tok) =>
        string.Equals(tok, "transition", StringComparison.Ordinal) ||
        tok.StartsWith("transition-", StringComparison.Ordinal) ||
        tok.StartsWith("duration-", StringComparison.Ordinal) ||
        tok.StartsWith("ease-", StringComparison.Ordinal) ||
        (tok.StartsWith("animate-", StringComparison.Ordinal) &&
         !string.Equals(tok, "animate-shimmer", StringComparison.Ordinal) &&
         !tok.StartsWith("animate-shimmer-", StringComparison.Ordinal)) ||
        string.Equals(tok, "ripple", StringComparison.Ordinal) ||
        tok.StartsWith("ripple-", StringComparison.Ordinal);

    private static bool HasInteractiveVariantPrefix(string variantPrefix) =>
        variantPrefix.IndexOf("hover:", StringComparison.Ordinal) >= 0 ||
        variantPrefix.IndexOf("focus:", StringComparison.Ordinal) >= 0 ||
        variantPrefix.IndexOf("active:", StringComparison.Ordinal) >= 0;

    private static bool IsNonInteractiveOnlyToken(string tok) =>
        tok is "dir-ltr" or "dir-rtl" or "dir-auto" or
               "pt-safe" or "pr-safe" or "pb-safe" or "pl-safe" or
               "ps-safe" or "pe-safe" or "p-safe" or "px-safe" or "py-safe" or "pb-keyboard";

    private static bool IsTailwindColorCompletion(string tok)
    {
        if (tok.StartsWith("bg-dither", StringComparison.Ordinal) || tok.StartsWith("bg-grain", StringComparison.Ordinal))
        {
            return false;
        }

        if (tok.StartsWith("shimmer-", StringComparison.Ordinal))
        {
            return true;
        }

        if (tok.StartsWith("shadow-inner-", StringComparison.Ordinal))
        {
            string innerTail = tok.Substring("shadow-inner-".Length);
            return innerTail is not ("none" or "sm" or "md" or "lg");
        }

        if (tok.StartsWith("ring-glow-", StringComparison.Ordinal))
        {
            string glowTail = tok.Substring("ring-glow-".Length);
            return glowTail is not ("none" or "sm" or "md" or "lg" or "xl");
        }

        if (tok.StartsWith("bg-", StringComparison.Ordinal) || tok.StartsWith("text-", StringComparison.Ordinal))
        {
            return true;
        }

        if (!tok.StartsWith("border-", StringComparison.Ordinal))
        {
            return false;
        }

        // Border width tokens (`border-0/2/4/8`, `border-t/r/b/l/x/y/s/e[-0/2/4/8]`) are Value, not Color.
        string rest = tok.Substring("border-".Length);
        if (rest is "0" or "2" or "4" or "8")
        {
            return false;
        }

        int dash = rest.IndexOf('-');
        string head = dash >= 0 ? rest.Substring(0, dash) : rest;
        string tail = dash >= 0 ? rest.Substring(dash + 1) : string.Empty;
        if (head is "t" or "r" or "b" or "l" or "x" or "y" or "s" or "e" &&
            tail is "" or "0" or "2" or "4" or "8")
        {
            return false;
        }

        return true;
    }

    private static async Task<LspCompletionList> CompleteTagNamesAsync(
        OpenDocument document,
        string prefix,
        IRoslynWorkspace workspace,
        CancellationToken ct)
    {
        var items = new List<LspCompletionItem>(24);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        for (int i = 0; i < TailwindTokenDescriptions.Primitives.Length; i++)
        {
            RaviaPrimitiveMetadata p = TailwindTokenDescriptions.Primitives[i];
            if (prefix.Length > 0 && !p.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            seen.Add(p.Name);
            items.Add(new LspCompletionItem
            {
                Label = p.Name,
                Kind = LspCompletionItemKind.Class,
                Detail = "Ravia primitive",
                Documentation = new LspMarkupContent { Value = p.Summary },
                SortText = "0_" + p.Name,
            });
        }

        SemanticSnapshot? snapshot = await workspace.GetSemanticSnapshotAsync(document, ct: ct).ConfigureAwait(false);
        if (snapshot is not null)
        {
            foreach (KeyValuePair<string, string> peer in snapshot.PeerRaviaFilesByComponent)
            {
                if (seen.Contains(peer.Key) ||
                    (prefix.Length > 0 && !peer.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                seen.Add(peer.Key);
                items.Add(new LspCompletionItem
                {
                    Label = peer.Key,
                    Kind = LspCompletionItemKind.Class,
                    Detail = "Ravia component (.ravia)",
                    SortText = "1_" + peer.Key,
                });
            }

            for (int i = 0; i < snapshot.ComponentMetadata.Components.Length; i++)
            {
                Ravia.Compiler.Parsing.ComponentDescriptor comp = snapshot.ComponentMetadata.Components[i];
                if (comp.IsExternAliasOnly)
                {
                    continue;
                }

                if (!seen.Contains(comp.Name) &&
                    (prefix.Length == 0 || comp.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                {
                    seen.Add(comp.Name);
                    string fullMeta = string.IsNullOrEmpty(comp.Namespace) ? comp.Name : comp.Namespace + "." + comp.Name;
                    string arityMeta = comp.Arity > 0 ? fullMeta + "`" + comp.Arity : fullMeta;
                    INamedTypeSymbol? compSym = snapshot.SemanticModel.Compilation.GetTypeByMetadataName(arityMeta) ??
                        snapshot.SemanticModel.Compilation.GetTypeByMetadataName(fullMeta);
                    items.Add(new LspCompletionItem
                    {
                        Label = comp.Name,
                        Kind = LspCompletionItemKind.Class,
                        Detail = string.IsNullOrEmpty(comp.Namespace) ? "Ravia component" : $"Ravia component ({comp.Namespace})",
                        Documentation = compSym is not null ? XmlDocFormatter.ToLspMarkup(compSym, ct) : null,
                        SortText = "1_" + comp.Name,
                    });
                }

                for (int f = 0; f < comp.Fragments.Length; f++)
                {
                    string slotName = comp.Fragments[f].Name;
                    if (seen.Contains(slotName) ||
                        (prefix.Length > 0 && !slotName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }

                    seen.Add(slotName);
                    items.Add(new LspCompletionItem
                    {
                        Label = slotName,
                        Kind = LspCompletionItemKind.Property,
                        Detail = $"Fragment slot on <{comp.Name}>",
                        SortText = "2_" + slotName,
                    });
                }
            }
        }

        return new LspCompletionList { Items = items };
    }

    private static async Task<LspCompletionList> CompleteAttributesAsync(
        OpenDocument document,
        string? tagName,
        int tagStart,
        string prefix,
        IRoslynWorkspace workspace,
        CancellationToken ct)
    {
        var items = new List<LspCompletionItem>(20);
        (tagName, SemanticSnapshot? snapshot) = await ThreeTextAtCursor.ResolveAsync(document, tagName, tagStart, workspace, ct).ConfigureAwait(false);
        if (tagName is not null && TailwindTokenDescriptions.TryGetPrimitive(tagName, out RaviaPrimitiveMetadata prim))
        {
            for (int i = 0; i < prim.Attributes.Length; i++)
            {
                string attr = prim.Attributes[i];
                if (prefix.Length > 0 && !attr.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                items.Add(new LspCompletionItem
                {
                    Label = attr,
                    Kind = attr.StartsWith("On", StringComparison.Ordinal)
                        ? LspCompletionItemKind.Event
                        : LspCompletionItemKind.Property,
                    Detail = $"<{prim.Name}> attribute",
                });
            }

            return new LspCompletionList { Items = items };
        }

        // Custom component: look up `[Parameter]` properties via Roslyn.
        if (!string.IsNullOrWhiteSpace(tagName))
        {
            snapshot ??= await workspace.GetSemanticSnapshotAsync(document, ct: ct).ConfigureAwait(false);
            if (snapshot is not null)
            {
                string effectiveNs = snapshot.EffectiveNamespace ?? document.Parsed.Namespace;
                List<INamedTypeSymbol> compTypes = ResolveComponentTypes(
                    snapshot.SemanticModel.Compilation,
                    effectiveNs,
                    document.Parsed.Usings,
                    tagName!);
                if (compTypes.Count > 0)
                {
                    var seenAttrs = new HashSet<string>(StringComparer.Ordinal);
                    bool hasStyleOverride = false;
                    var bindableProps = new HashSet<string>(StringComparer.Ordinal);
                    var changedProps = new HashSet<string>(StringComparer.Ordinal);

                    for (int ctIdx = 0; ctIdx < compTypes.Count; ctIdx++)
                    {
                        INamedTypeSymbol compType = compTypes[ctIdx];

                        // Offer generic type parameter attributes (e.g. TItem).
                        for (int tpIdx = 0; tpIdx < compType.TypeParameters.Length; tpIdx++)
                        {
                            string tpName = compType.TypeParameters[tpIdx].Name;
                            if (seenAttrs.Add(tpName) &&
                                (prefix.Length == 0 || tpName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                            {
                                items.Add(new LspCompletionItem
                                {
                                    Label = tpName,
                                    Kind = LspCompletionItemKind.TypeParameter,
                                    Detail = $"Generic type argument for <{compType.Name}>",
                                });
                            }
                        }

                        // Walk compType + base component hierarchy up to RaviaComponent.
                        for (INamedTypeSymbol? cur = compType;
                             cur is not null &&
                             cur.SpecialType != SpecialType.System_Object &&
                             !string.Equals(cur.Name, "RaviaComponent", StringComparison.Ordinal);
                             cur = cur.BaseType)
                        {
                            foreach (ISymbol member in cur.GetMembers())
                            {
                                if (member is IPropertySymbol prop &&
                                    prop.DeclaredAccessibility == Accessibility.Public &&
                                    prop.GetAttributes().Any(a => a.AttributeClass?.Name is "ParameterAttribute" or "Parameter"))
                                {
                                    if (string.Equals(prop.Name, "Style", StringComparison.Ordinal) &&
                                        string.Equals(prop.Type.Name, "StyleOverride", StringComparison.Ordinal))
                                    {
                                        hasStyleOverride = true;
                                    }

                                    if (prop.Name.EndsWith("Changed", StringComparison.Ordinal) &&
                                        prop.Name.Length > "Changed".Length &&
                                        prop.Type is INamedTypeSymbol { Name: "RaviaCallback", TypeArguments.Length: 1 })
                                    {
                                        changedProps.Add(prop.Name.Substring(0, prop.Name.Length - "Changed".Length));
                                    }
                                    else
                                    {
                                        bindableProps.Add(prop.Name);
                                    }

                                    if (seenAttrs.Add(prop.Name) &&
                                        (prefix.Length == 0 || prop.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                                    {
                                        items.Add(new LspCompletionItem
                                        {
                                            Label = prop.Name,
                                            Kind = LspCompletionItemKind.Property,
                                            Detail = prop.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                                            Documentation = XmlDocFormatter.ToLspMarkup(prop, ct),
                                        });
                                    }
                                }
                            }
                        }
                    }

                    foreach (string bindProp in changedProps)
                    {
                        if (!bindableProps.Contains(bindProp))
                        {
                            continue;
                        }

                        string bindAttr = "@bind-" + bindProp;
                        if (prefix.Length == 0 || bindAttr.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        {
                            items.Add(new LspCompletionItem
                            {
                                Label = bindAttr,
                                Kind = LspCompletionItemKind.Property,
                                Detail = $"Two-way binding to {bindProp} / {bindProp}Changed",
                            });
                        }

                        string afterAttr = bindAttr + ":after";
                        if (prefix.Length == 0 || afterAttr.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        {
                            items.Add(new LspCompletionItem
                            {
                                Label = afterAttr,
                                Kind = LspCompletionItemKind.Event,
                                Detail = $"Synchronous callback invoked after {bindProp} changes",
                            });
                        }

                        string eventAttr = bindAttr + ":event";
                        if (prefix.Length == 0 || eventAttr.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        {
                            items.Add(new LspCompletionItem
                            {
                                Label = eventAttr,
                                Kind = LspCompletionItemKind.Property,
                                Detail = $"Custom RaviaCallback<T> property name for @bind-{bindProp}",
                            });
                        }
                    }

                    if (prefix.Length == 0 || "@ref".StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        items.Add(new LspCompletionItem
                        {
                            Label = "@ref",
                            Kind = LspCompletionItemKind.Property,
                            Detail = $"Capture component instance reference to <{compTypes[0].Name}>",
                        });
                    }

                    if (hasStyleOverride &&
                        (prefix.Length == 0 || "Class".StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                    {
                        items.Add(new LspCompletionItem
                        {
                            Label = "Class",
                            Kind = LspCompletionItemKind.Property,
                            Detail = "Tailwind utility classes (bound to StyleOverride Style)",
                        });
                    }

                    if (!snapshot.ComponentMetadata.IsEmpty &&
                        snapshot.ComponentMetadata.TryResolveComponent(tagName!, effectiveNs, document.Parsed.Usings, out Ravia.Compiler.Parsing.ComponentDescriptor resolvedCompDesc))
                    {
                        StylesheetCompletionHelper.AppendCustomComponentStyleAttributes(items, seenAttrs, prefix, resolvedCompDesc, hasMetadata: true);
                    }
                }
            }
        }

        return new LspCompletionList { Items = items };
    }

    private static async Task<LspCompletionList> CompleteCSharpMembersAsync(
        OpenDocument document,
        int raviaOffset,
        CursorContext ctx,
        IRoslynWorkspace workspace,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(ctx.ReceiverExpression))
        {
            return new LspCompletionList();
        }

        string probeExpr = ctx.ReceiverExpression + ".__ravia_cursor";
        SemanticSnapshot? snapshot = await workspace.GetSemanticSnapshotAsync(
            document,
            probeRaviaOffset: raviaOffset,
            probeExpression: probeExpr,
            ct: ct).ConfigureAwait(false);
        if (snapshot is null || snapshot.Projected.CursorProbeProjectedOffset < 0)
        {
            return new LspCompletionList();
        }

        SyntaxNode root = await snapshot.ProjectedTree.GetRootAsync(ct).ConfigureAwait(false);
        int probePos = Math.Clamp(snapshot.Projected.CursorProbeProjectedOffset - 1, 0, root.FullSpan.End);
        SyntaxToken tok = root.FindToken(probePos);
        MemberAccessExpressionSyntax? memberAccess = tok.Parent?.AncestorsAndSelf().OfType<MemberAccessExpressionSyntax>().FirstOrDefault();
        if (memberAccess is null)
        {
            return new LspCompletionList();
        }

        ITypeSymbol? receiverType = snapshot.SemanticModel.GetTypeInfo(memberAccess.Expression, ct).Type;
        if (receiverType is null || receiverType.TypeKind == TypeKind.Error)
        {
            ISymbol? sym = snapshot.SemanticModel.GetSymbolInfo(memberAccess.Expression, ct).Symbol;
            receiverType = sym as ITypeSymbol;
        }

        if (receiverType is null)
        {
            return new LspCompletionList();
        }

        var items = new List<LspCompletionItem>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (ISymbol member in snapshot.SemanticModel.LookupSymbols(memberAccess.SpanStart, container: receiverType, includeReducedExtensionMethods: true))
        {
            if (member.IsImplicitlyDeclared || member.Name.StartsWith("<", StringComparison.Ordinal))
            {
                continue;
            }

            if (ctx.Prefix.Length > 0 && !member.Name.StartsWith(ctx.Prefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!seen.Add(member.Name))
            {
                continue;
            }

            items.Add(SymbolToCompletionItem(member));
        }

        return new LspCompletionList { Items = items };
    }

    private static async Task<LspCompletionList> CompleteCSharpSymbolsAsync(
        OpenDocument document,
        int raviaOffset,
        string prefix,
        IRoslynWorkspace workspace,
        CancellationToken ct)
    {
        SemanticSnapshot? snapshot = await workspace.GetSemanticSnapshotAsync(
            document,
            probeRaviaOffset: raviaOffset,
            probeExpression: "this",
            ct: ct).ConfigureAwait(false);
        if (snapshot is null)
        {
            return new LspCompletionList();
        }

        int lookupPos = snapshot.Projected.SpanMap.TryMapRaviaToProjected(raviaOffset, out int mapped)
            ? mapped
            : snapshot.Projected.CursorProbeProjectedOffset;
        if (lookupPos < 0)
        {
            return new LspCompletionList();
        }

        return LookupRoslynSymbols(snapshot.SemanticModel, lookupPos, prefix);
    }

    private static async Task<LspCompletionList> TryCompleteProjectedCSharpAsync(
        OpenDocument document,
        int raviaOffset,
        IRoslynWorkspace workspace,
        CancellationToken ct)
    {
        if (!document.Projected.SpanMap.TryMapRaviaToProjected(raviaOffset, out int projOffset))
        {
            return new LspCompletionList();
        }

        SemanticSnapshot? snapshot = await workspace.GetSemanticSnapshotAsync(document, ct: ct).ConfigureAwait(false);
        if (snapshot is null)
        {
            return new LspCompletionList();
        }

        int wordStart = raviaOffset;
        while (wordStart > 0 && (char.IsLetterOrDigit(document.Text[wordStart - 1]) || document.Text[wordStart - 1] == '_'))
        {
            wordStart--;
        }

        string prefix = document.Text.Substring(wordStart, raviaOffset - wordStart);
        return LookupRoslynSymbols(snapshot.SemanticModel, projOffset, prefix);
    }

    private static LspCompletionList LookupRoslynSymbols(SemanticModel model, int position, string prefix)
    {
        var items = new List<LspCompletionItem>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (ISymbol sym in model.LookupSymbols(position))
        {
            if (sym.IsImplicitlyDeclared || sym.Name.StartsWith("__Ravia", StringComparison.Ordinal))
            {
                continue;
            }

            if (prefix.Length > 0 && !sym.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!seen.Add(sym.Name))
            {
                continue;
            }

            items.Add(SymbolToCompletionItem(sym));
            if (items.Count >= 120)
            {
                break;
            }
        }

        return new LspCompletionList { Items = items };
    }

    private static LspCompletionItem SymbolToCompletionItem(ISymbol sym)
    {
        int kind = sym switch
        {
            IMethodSymbol => LspCompletionItemKind.Method,
            IPropertySymbol => LspCompletionItemKind.Property,
            IFieldSymbol => LspCompletionItemKind.Field,
            ILocalSymbol or IParameterSymbol => LspCompletionItemKind.Variable,
            INamedTypeSymbol nt when nt.TypeKind == TypeKind.Struct => LspCompletionItemKind.Struct,
            INamedTypeSymbol nt when nt.TypeKind == TypeKind.Enum => LspCompletionItemKind.Enum,
            INamedTypeSymbol nt when nt.TypeKind == TypeKind.Interface => LspCompletionItemKind.Interface,
            INamedTypeSymbol => LspCompletionItemKind.Class,
            _ => LspCompletionItemKind.Variable,
        };

        return new LspCompletionItem
        {
            Label = sym.Name,
            Kind = kind,
            Detail = sym.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
            Documentation = XmlDocFormatter.ToLspMarkup(sym),
        };
    }

    private static async Task<LspCompletionList> CompleteDirectivesAndCSharpAsync(
        OpenDocument document,
        int offset,
        CursorContext ctx,
        IRoslynWorkspace workspace,
        CancellationToken ct)
    {
        var items = new List<LspCompletionItem>(16);
        LspRange replaceRange = document.Positions.GetRange(ctx.ReplaceStart, ctx.ReplaceLength);
        for (int i = 0; i < RaviaDirectives.Length; i++)
        {
            (string name, string detail) = RaviaDirectives[i];
            if (name.StartsWith(ctx.Prefix, StringComparison.OrdinalIgnoreCase))
            {
                items.Add(new LspCompletionItem
                {
                    Label = name,
                    Kind = LspCompletionItemKind.Keyword,
                    Detail = detail,
                    TextEdit = new LspTextEdit { Range = replaceRange, NewText = name },
                    SortText = "0_" + name,
                });
            }
        }

        LspCompletionList csharp = await CompleteCSharpSymbolsAsync(document, offset, ctx.Prefix, workspace, ct).ConfigureAwait(false);
        if (csharp.Items is not null)
        {
            for (int i = 0; i < csharp.Items.Count; i++)
            {
                items.Add(csharp.Items[i]);
            }
        }

        return new LspCompletionList { IsIncomplete = false, Items = items };
    }

    private static List<INamedTypeSymbol> ResolveComponentTypes(
        Compilation compilation,
        string currentNs,
        Ravia.Compiler.Parsing.EquatableArray<string> usings,
        string tagName)
    {
        var results = new List<INamedTypeSymbol>(2);
        if (tagName.IndexOf('.') >= 0)
        {
            CollectByMetadataNameAllArities(compilation, tagName, results);
            return results;
        }

        if (!string.IsNullOrEmpty(currentNs))
        {
            CollectByMetadataNameAllArities(compilation, currentNs + "." + tagName, results);
            if (results.Count > 0)
            {
                return results;
            }
        }

        for (int i = 0; i < usings.Length; i++)
        {
            string u = usings[i];
            if (!string.IsNullOrWhiteSpace(u))
            {
                CollectByMetadataNameAllArities(compilation, u + "." + tagName, results);
                if (results.Count > 0)
                {
                    return results;
                }
            }
        }

        CollectByMetadataNameAllArities(compilation, tagName, results);
        return results;
    }

    private static void CollectByMetadataNameAllArities(
        Compilation compilation,
        string baseMetadataName,
        List<INamedTypeSymbol> results)
    {
        INamedTypeSymbol? direct = compilation.GetTypeByMetadataName(baseMetadataName);
        if (direct is not null)
        {
            results.Add(direct);
        }

        for (int arity = 1; arity <= 8; arity++)
        {
            INamedTypeSymbol? genericSym = compilation.GetTypeByMetadataName(baseMetadataName + "`" + arity);
            if (genericSym is not null)
            {
                results.Add(genericSym);
            }
        }
    }
}
