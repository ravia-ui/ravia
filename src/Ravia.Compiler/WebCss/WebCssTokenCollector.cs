using System.Collections.Immutable;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.WebCss;

/// <summary>
/// Span-free, value-equatable set of unique raw CSS/Tailwind utility tokens extracted from a single
/// <see cref="RazorDocumentModel"/>. Excludes file paths, source spans, inner text, and <c>@code</c>
/// blocks so Roslyn incremental caching keeps <c>RaviaWebCssEmit</c> cached on unrelated edits.
/// </summary>
internal readonly struct WebCssDocumentTokens : IEquatable<WebCssDocumentTokens>
{
    public static WebCssDocumentTokens Empty => default;

    public readonly EquatableArray<string> Tokens;

    public WebCssDocumentTokens(EquatableArray<string> tokens)
    {
        Tokens = tokens;
    }

    public bool IsEmpty => Tokens.IsEmpty;

    public bool Equals(WebCssDocumentTokens other) => Tokens.Equals(other.Tokens);

    public override bool Equals(object? obj) => obj is WebCssDocumentTokens other && Equals(other);

    public override int GetHashCode() => Tokens.GetHashCode();
}

/// <summary>
/// Extracts unique CSS/Tailwind utility tokens across <c>.ravia</c>/<c>.razor</c> syntax trees,
/// covering static <c>Class</c> literals, interleaved <c>@(cond ? "a" : "b")</c> ternaries,
/// <c>ActiveClass</c> (both literal and expression forms), and implicit primitive base tokens.
/// </summary>
internal static class WebCssTokenCollector
{
    /// <summary>
    /// Internal span-free sentinel indicating that at least one <c>&lt;SystemMaterial&gt;</c> element exists in
    /// the project so <c>WebCssStylesheetEmitter</c> emits <c>--ravia-bg-solid</c>/<c>--ravia-bg-current</c> on
    /// <c>bg-*</c> rules for hue-preserving reduced-transparency fallbacks even without <c>backdrop-glass*</c>.
    /// </summary>
    internal const string SystemMaterialGlassMarker = "__ravia_internal_system_material__";

    public static WebCssDocumentTokens CollectFromDocument(RazorDocumentModel doc)
    {
        if (doc.RootNodes.IsEmpty)
        {
            return WebCssDocumentTokens.Empty;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        VisitNodeList(doc.RootNodes, seen);
        if (seen.Count == 0)
        {
            return WebCssDocumentTokens.Empty;
        }

        var sorted = new List<string>(seen.Count);
        foreach (string tok in seen)
        {
            sorted.Add(tok);
        }

        sorted.Sort(StringComparer.Ordinal);
        return new WebCssDocumentTokens(EquatableArray<string>.FromList(sorted));
    }

    /// <summary>
    /// Folds per-document token sets into a single sorted, deduplicated <see cref="EquatableArray{T}"/>
    /// immediately after <c>.Collect()</c> so downstream incremental steps compare by value rather than
    /// <see cref="ImmutableArray{T}"/> reference identity.
    /// </summary>
    public static EquatableArray<string> MergeProjectTokens(ImmutableArray<WebCssDocumentTokens> docs)
    {
        if (docs.IsDefaultOrEmpty)
        {
            return EquatableArray<string>.Empty;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < docs.Length; i++)
        {
            EquatableArray<string> tokens = docs[i].Tokens;
            for (int j = 0; j < tokens.Length; j++)
            {
                seen.Add(tokens[j]);
            }
        }

        if (seen.Count == 0)
        {
            return EquatableArray<string>.Empty;
        }

        var sorted = new List<string>(seen.Count);
        foreach (string tok in seen)
        {
            sorted.Add(tok);
        }

        sorted.Sort(StringComparer.Ordinal);
        return EquatableArray<string>.FromList(sorted);
    }

    private static void VisitNodeList(EquatableArray<RazorNode> nodes, HashSet<string> seen)
    {
        for (int i = 0; i < nodes.Length; i++)
        {
            VisitNode(nodes[i], seen);
        }
    }

    private static void VisitNode(RazorNode node, HashSet<string> seen)
    {
        switch (node)
        {
            case RazorElementNode el:
                CollectElementTokens(el, seen);
                VisitNodeList(el.Children, seen);
                break;

            case RazorIfNode ifNode:
                for (int i = 0; i < ifNode.Branches.Length; i++)
                {
                    VisitNodeList(ifNode.Branches[i].Body, seen);
                }

                if (ifNode.HasElse)
                {
                    VisitNodeList(ifNode.ElseBody, seen);
                }

                break;

            case RazorForEachNode fe:
                VisitNodeList(fe.Body, seen);
                break;

            case RazorForNode f:
                VisitNodeList(f.Body, seen);
                break;

            case RazorSwitchNode sw:
                for (int i = 0; i < sw.Sections.Length; i++)
                {
                    VisitNodeList(sw.Sections[i].Body, seen);
                }

                break;
        }
    }

    internal const string StructuralRowMarker = "__ravia_struct_row__";
    internal const string StructuralColMarker = "__ravia_struct_col__";
    internal const string StructuralBtnMarker = "__ravia_struct_btn__";
    internal const string StructuralScrollMarker = "__ravia_struct_scroll__";
    internal const string StructuralVirtualizeMarker = "__ravia_struct_virtualize__";

    internal static bool IsInternalMarker(string token) =>
        string.Equals(token, SystemMaterialGlassMarker, StringComparison.Ordinal) ||
        string.Equals(token, StructuralRowMarker, StringComparison.Ordinal) ||
        string.Equals(token, StructuralColMarker, StringComparison.Ordinal) ||
        string.Equals(token, StructuralBtnMarker, StringComparison.Ordinal) ||
        string.Equals(token, StructuralScrollMarker, StringComparison.Ordinal) ||
        string.Equals(token, StructuralVirtualizeMarker, StringComparison.Ordinal);

    private static void CollectElementTokens(RazorElementNode el, HashSet<string> seen)
    {
        switch (el.TagName)
        {
            case "Row":
                seen.Add(StructuralRowMarker);
                break;
            case "Col":
            case "Column":
                seen.Add(StructuralColMarker);
                break;
            case "Button":
                seen.Add(StructuralBtnMarker);
                break;
            case "ScrollView":
                seen.Add(StructuralScrollMarker);
                break;
            case "Virtualize":
                seen.Add(StructuralVirtualizeMarker);
                break;
            case "SelectionArea":
                seen.Add("select-text");
                break;
            case "SelectionOptOut":
                seen.Add("select-none");
                break;
            case "SystemMaterial":
                seen.Add(SystemMaterialGlassMarker);
                break;
        }

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "Class", StringComparison.Ordinal) ||
                string.Equals(attr.Name, "ActiveClass", StringComparison.Ordinal))
            {
                ExtractAttributeTokens(attr, seen);
            }
        }
    }

    internal static void ExtractAttributeTokens(RazorAttributeNode attr, HashSet<string> seen)
    {
        string raw = attr.Value;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        if (attr.ValueKind == RazorAttributeValueKind.Expression)
        {
            ExtractExpressionTokens(raw.Trim(), seen);
            return;
        }

        ExtractLiteralOrMixedTokens(raw, seen);
    }

    private static void ExtractExpressionTokens(string expr, HashSet<string> seen)
    {
        if (expr.Length == 0)
        {
            return;
        }

        if (TailwindParser.TryParseConditionalLiterals(expr, out _, out string trueTokens, out string falseTokens))
        {
            AddWhitespaceSplitTokens(trueTokens, seen);
            AddWhitespaceSplitTokens(falseTokens, seen);
            return;
        }

        if (expr.Length >= 2 && expr[0] == '"' && expr[expr.Length - 1] == '"')
        {
            string inner = expr.Substring(1, expr.Length - 2);
            AddWhitespaceSplitTokens(inner, seen);
        }
    }

    private static void ExtractLiteralOrMixedTokens(string raw, HashSet<string> seen)
    {
        int cursor = 0;
        while (cursor < raw.Length)
        {
            int atIdx = raw.IndexOf('@', cursor);
            if (atIdx < 0)
            {
                AddWhitespaceSplitTokens(raw.Substring(cursor), seen);
                break;
            }

            if (atIdx > cursor)
            {
                AddWhitespaceSplitTokens(raw.Substring(cursor, atIdx - cursor), seen);
            }

            if (atIdx + 1 < raw.Length && raw[atIdx + 1] == '(')
            {
                var scanner = new RazorLexer(raw.Substring(atIdx + 1));
                if (scanner.TryReadBalancedCSharp('(', ')', out string innerExpr, out _))
                {
                    ExtractExpressionTokens(innerExpr.Trim(), seen);
                    cursor = atIdx + 1 + scanner.Position;
                    continue;
                }
            }

            cursor = atIdx + 1;
        }
    }

    internal static void AddWhitespaceSplitTokens(string segment, HashSet<string> seen)
    {
        int i = 0;
        int len = segment.Length;
        while (i < len)
        {
            while (i < len && char.IsWhiteSpace(segment[i]))
            {
                i++;
            }

            int start = i;
            while (i < len && !char.IsWhiteSpace(segment[i]))
            {
                i++;
            }

            if (i > start)
            {
                seen.Add(segment.Substring(start, i - start));
            }
        }
    }
}
