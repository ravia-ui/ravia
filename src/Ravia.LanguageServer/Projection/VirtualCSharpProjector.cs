using System.Text;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.LanguageServer.Projection;

internal sealed class ProjectedDocument
{
    public required string ProjectedCode { get; init; }
    public required ProjectedSpanMap SpanMap { get; init; }
    public int CursorProbeProjectedOffset { get; init; } = -1;
}

/// <summary>
/// Projects a parsed <see cref="RazorDocumentModel"/> into a valid C# partial class with exact
/// bidirectional character span mappings (<see cref="ProjectedSpanMap"/>) for Roslyn semantic analysis.
/// </summary>
internal sealed class VirtualCSharpProjector
{
    private static readonly HashSet<string> PrimitiveTags = new(StringComparer.Ordinal)
    {
        "Row", "Col", "Column", "Box", "Text", "Button",
        "ScrollView", "Virtualize", "TextInput", "Popover", "Tooltip", "Image",
        "Video", "MapView", "MapMarker", "GpuViewport", "NativeHost", "Br", "br",
    };

    private static readonly HashSet<string> EventAttributes = new(StringComparer.Ordinal)
    {
        "OnClick", "OnPointerEnter", "OnPointerLeave", "OnPointerDown", "OnPointerMove", "OnPointerUp",
        "OnFocus", "OnBlur", "OnKeyDown", "OnScroll", "OnInput", "OnChange", "OnSubmit",
        "OnClose", "OnLoad", "OnError", "OnStateChanged", "OnTimeUpdated", "OnEnded",
    };

    private readonly RazorDocumentModel _doc;
    private readonly string _rawSource;
    private readonly int _probeRaviaOffset;
    private readonly string? _probeExpression;
    private readonly StringBuilder _sb = new(2048);
    private readonly List<SpanMapping> _mappings = new(64);
    private int _cursorProbeProjectedOffset = -1;
    private bool _probeEmitted;
    private int _tempCounter;

    private VirtualCSharpProjector(
        RazorDocumentModel doc,
        string rawSource,
        int probeRaviaOffset,
        string? probeExpression)
    {
        _doc = doc;
        _rawSource = rawSource;
        _probeRaviaOffset = probeRaviaOffset;
        _probeExpression = probeExpression;
    }

    public static ProjectedDocument Project(
        RazorDocumentModel doc,
        string rawSource,
        int probeRaviaOffset = -1,
        string? probeExpression = null)
    {
        var projector = new VirtualCSharpProjector(doc, rawSource, probeRaviaOffset, probeExpression);
        return projector.Build();
    }

    private ProjectedDocument Build()
    {
        _sb.AppendLine("#nullable enable");
        _sb.AppendLine("#pragma warning disable CS0168, CS0219, CS8600, CS8602, CS8604");
        _sb.Append("namespace ").Append(_doc.Namespace).AppendLine(";");
        _sb.AppendLine();

        var seenUsings = new HashSet<string>(StringComparer.Ordinal);
        bool hasRavia = false;
        for (int i = 0; i < _doc.Usings.Length; i++)
        {
            string u = _doc.Usings[i];
            if (seenUsings.Add(u))
            {
                if (string.Equals(u, "Ravia", StringComparison.Ordinal) ||
                    string.Equals(u, "global::Ravia", StringComparison.Ordinal))
                {
                    hasRavia = true;
                }

                _sb.Append("using ").Append(u).AppendLine(";");
            }
        }

        if (!hasRavia)
        {
            _sb.AppendLine("using Ravia;");
        }

        _sb.AppendLine();
        _sb.Append("public partial class ").Append(_doc.ComponentName).AppendLine(" : global::Ravia.RaviaComponent");
        _sb.AppendLine("{");
        _sb.AppendLine("    private delegate void __RaviaInHandler(in global::Ravia.UiEvent e);");
        _sb.AppendLine("    private static void __RaviaBind(global::System.Action _) { }");
        _sb.AppendLine("    private static void __RaviaBind(__RaviaInHandler _) { }");
        _sb.AppendLine("    private static void __RaviaBind(global::System.Action<global::Ravia.UiEvent> _) { }");
        _sb.AppendLine();
        _sb.AppendLine("    private void __RaviaIdeRender(scoped ref global::Ravia.FrameBuilder b, global::Ravia.ComponentId selfId)");
        _sb.AppendLine("    {");
        _sb.AppendLine("        global::Ravia.UiEvent e = default;");
        _sb.AppendLine("        _ = b;");
        _sb.AppendLine("        _ = selfId;");
        _sb.AppendLine("        _ = e;");

        ProjectNodeList(_doc.RootNodes, indent: 8);
        if (_probeExpression is not null && !_probeEmitted)
        {
            EmitCursorProbe(indent: 8);
        }

        _sb.AppendLine("    }");

        for (int i = 0; i < _doc.CodeBlocks.Length; i++)
        {
            RazorCodeBlock block = _doc.CodeBlocks[i];
            if (string.IsNullOrEmpty(block.Code))
            {
                continue;
            }

            _sb.AppendLine();
            int projStart = _sb.Length;
            _sb.Append(block.Code);
            if (block.StartOffset >= 0)
            {
                _mappings.Add(new SpanMapping(block.StartOffset, projStart, block.Code.Length));
            }

            _sb.AppendLine();
        }

        _sb.AppendLine("}");
        _sb.AppendLine("#pragma warning restore CS0168, CS0219, CS8600, CS8602, CS8604");

        return new ProjectedDocument
        {
            ProjectedCode = _sb.ToString(),
            SpanMap = new ProjectedSpanMap(_mappings),
            CursorProbeProjectedOffset = _cursorProbeProjectedOffset,
        };
    }

    private void ProjectNodeList(EquatableArray<RazorNode> nodes, int indent)
    {
        for (int i = 0; i < nodes.Length; i++)
        {
            ProjectNode(nodes[i], indent);
        }
    }

    private void ProjectNode(RazorNode node, int indent)
    {
        switch (node)
        {
            case RazorElementNode el:
                ProjectElement(el, indent);
                break;

            case RazorExpressionNode expr:
                AppendIndent(indent);
                _sb.Append("_ = (");
                AppendMapped(expr.Expression, expr.ExpressionSpan);
                _sb.AppendLine(");");
                break;

            case RazorIfNode ifNode:
                for (int i = 0; i < ifNode.Branches.Length; i++)
                {
                    RazorIfBranch br = ifNode.Branches[i];
                    AppendIndent(indent);
                    _sb.Append(i == 0 ? "if (" : "else if (");
                    AppendMapped(br.Condition, br.ExpressionSpan);
                    _sb.AppendLine(")");
                    AppendIndent(indent);
                    _sb.AppendLine("{");
                    ProjectNodeList(br.Body, indent + 4);
                    MaybeEmitScopedCursorProbe(br.Span, indent + 4);
                    AppendIndent(indent);
                    _sb.AppendLine("}");
                }

                if (ifNode.HasElse)
                {
                    AppendIndent(indent);
                    _sb.AppendLine("else");
                    AppendIndent(indent);
                    _sb.AppendLine("{");
                    ProjectNodeList(ifNode.ElseBody, indent + 4);
                    MaybeEmitScopedCursorProbe(ifNode.Span, indent + 4);
                    AppendIndent(indent);
                    _sb.AppendLine("}");
                }

                break;

            case RazorForEachNode fe:
                AppendIndent(indent);
                _sb.Append("foreach (");
                AppendMapped(fe.Header, fe.ExpressionSpan);
                _sb.AppendLine(")");
                AppendIndent(indent);
                _sb.AppendLine("{");
                ProjectNodeList(fe.Body, indent + 4);
                MaybeEmitScopedCursorProbe(fe.Span, indent + 4);
                AppendIndent(indent);
                _sb.AppendLine("}");
                break;

            case RazorForNode forNode:
                AppendIndent(indent);
                _sb.Append("for (");
                AppendMapped(forNode.Header, forNode.ExpressionSpan);
                _sb.AppendLine(")");
                AppendIndent(indent);
                _sb.AppendLine("{");
                ProjectNodeList(forNode.Body, indent + 4);
                MaybeEmitScopedCursorProbe(forNode.Span, indent + 4);
                AppendIndent(indent);
                _sb.AppendLine("}");
                break;

            case RazorSwitchNode sw:
                AppendIndent(indent);
                _sb.Append("switch (");
                AppendMapped(sw.Expression, sw.ExpressionSpan);
                _sb.AppendLine(")");
                AppendIndent(indent);
                _sb.AppendLine("{");
                for (int i = 0; i < sw.Sections.Length; i++)
                {
                    RazorSwitchSection sec = sw.Sections[i];
                    for (int j = 0; j < sec.CaseLabels.Length; j++)
                    {
                        AppendIndent(indent + 4);
                        _sb.AppendLine(sec.CaseLabels[j]);
                    }

                    AppendIndent(indent + 4);
                    _sb.AppendLine("{");
                    ProjectNodeList(sec.Body, indent + 8);
                    MaybeEmitScopedCursorProbe(sec.Span, indent + 8);
                    AppendIndent(indent + 8);
                    _sb.AppendLine("break;");
                    AppendIndent(indent + 4);
                    _sb.AppendLine("}");
                }

                AppendIndent(indent);
                _sb.AppendLine("}");
                break;
        }
    }

    private void ProjectElement(RazorElementNode el, int indent)
    {
        // Special handling for `<Virtualize Items="@_items" Context="row">`: introduce scoped C# iteration variable!
        if (string.Equals(el.TagName, "Virtualize", StringComparison.Ordinal))
        {
            ProjectVirtualize(el, indent);
            return;
        }

        bool isCustomComponent = !PrimitiveTags.Contains(el.TagName) &&
            el.TagName.Length > 0 &&
            (char.IsUpper(el.TagName[0]) || el.TagName.IndexOf('.') >= 0);

        string? compVar = null;
        if (isCustomComponent)
        {
            compVar = "__comp" + (++_tempCounter).ToString(System.Globalization.CultureInfo.InvariantCulture);
            AppendIndent(indent);
            _sb.Append("global::System.Type ").Append(compVar).Append("_t = typeof(");
            SourceSpan tagNameSpan = FindTagNameSpan(el);
            AppendMapped(el.TagName, tagNameSpan);
            _sb.AppendLine(");");
            AppendIndent(indent);
            _sb.Append(el.TagName).Append(' ').Append(compVar).AppendLine(" = default!;");
        }

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            ProjectAttribute(el.Attributes[i], el.TagName, compVar, indent);
        }

        ProjectNodeList(el.Children, indent);
        MaybeEmitScopedCursorProbe(el.Span, indent);
    }

    private void ProjectVirtualize(RazorElementNode el, int indent)
    {
        RazorAttributeNode? itemsAttr = null;
        string contextVar = "context";
        SourceSpan contextSpan = default;

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "Items", StringComparison.Ordinal))
            {
                itemsAttr = attr;
            }
            else if (string.Equals(attr.Name, "Context", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(attr.Value))
            {
                contextVar = attr.Value.Trim();
                contextSpan = attr.ValueSpan;
            }
            else
            {
                ProjectAttribute(attr, el.TagName, compVar: null, indent);
            }
        }

        if (itemsAttr is not null && !string.IsNullOrWhiteSpace(itemsAttr.Value))
        {
            AppendIndent(indent);
            _sb.Append("foreach (var ");
            AppendMapped(contextVar, contextSpan);
            _sb.Append(" in ");
            AppendMapped(itemsAttr.Value, itemsAttr.ValueSpan);
            _sb.AppendLine(")");
            AppendIndent(indent);
            _sb.AppendLine("{");
            ProjectNodeList(el.Children, indent + 4);
            MaybeEmitScopedCursorProbe(el.Span, indent + 4);
            AppendIndent(indent);
            _sb.AppendLine("}");
        }
        else
        {
            ProjectNodeList(el.Children, indent);
            MaybeEmitScopedCursorProbe(el.Span, indent);
        }
    }

    private void ProjectAttribute(RazorAttributeNode attr, string tagName, string? compVar, int indent)
    {
        if (string.Equals(attr.Name, "Class", StringComparison.Ordinal))
        {
            if (attr.Value.IndexOf('@') >= 0)
            {
                var diags = new List<RazorDiagnosticInfo>();
                ParsedClassAttribute parsed = TailwindParser.ParseClassAttribute(
                    attr.Value,
                    attr.ValueSpan.Length > 0 ? attr.ValueSpan : attr.Span,
                    diags);
                if (parsed.IsConditional && !string.IsNullOrWhiteSpace(parsed.ConditionExpression))
                {
                    AppendIndent(indent);
                    _sb.Append("_ = (");
                    AppendMapped(parsed.ConditionExpression!, parsed.ConditionSpan);
                    _sb.AppendLine(");");
                }
            }

            return;
        }

        if (EventAttributes.Contains(attr.Name))
        {
            string raw = attr.Value.Trim();
            if (raw.Length == 0)
            {
                return;
            }

            if (raw.EndsWith("(e)", StringComparison.Ordinal))
            {
                string methodName = raw.Substring(0, raw.Length - 3).Trim();
                SourceSpan methodSpan = attr.ValueSpan.Length > 0
                    ? new SourceSpan(attr.ValueSpan.StartOffset, Math.Min(methodName.Length, attr.ValueSpan.Length), attr.ValueSpan.Line, attr.ValueSpan.Column)
                    : default;
                AppendIndent(indent);
                AppendMapped(methodName, methodSpan);
                _sb.AppendLine("(in e);");
            }
            else
            {
                AppendIndent(indent);
                _sb.Append("__RaviaBind(");
                AppendMapped(raw, attr.ValueSpan);
                _sb.AppendLine(");");
            }

            return;
        }

        if (compVar is not null && !attr.Name.StartsWith("@", StringComparison.Ordinal))
        {
            AppendIndent(indent);
            _sb.Append(compVar).Append('.');
            SourceSpan nameSpan = new SourceSpan(attr.Span.StartOffset, attr.Name.Length, attr.Span.Line, attr.Span.Column);
            AppendMapped(attr.Name, nameSpan);
            _sb.Append(" = ");
            if (attr.ValueKind == RazorAttributeValueKind.Expression)
            {
                _sb.Append('(');
                AppendMapped(attr.Value, attr.ValueSpan);
                _sb.AppendLine(");");
            }
            else
            {
                _sb.Append('"').Append(attr.Value.Replace("\\", "\\\\").Replace("\"", "\\\"")).AppendLine("\";");
            }

            return;
        }

        if (string.Equals(tagName, "GpuViewport", StringComparison.Ordinal) &&
            string.Equals(attr.Name, "Viewport", StringComparison.Ordinal) &&
            attr.ValueKind == RazorAttributeValueKind.Expression &&
            !string.IsNullOrWhiteSpace(attr.Value))
        {
            AppendIndent(indent);
            _sb.Append("global::Ravia.IGpuViewport? __vp")
                .Append((++_tempCounter).ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Append(" = (");
            AppendMapped(attr.Value, attr.ValueSpan);
            _sb.AppendLine(");");
            return;
        }

        if (string.Equals(tagName, "Video", StringComparison.Ordinal) &&
            string.Equals(attr.Name, "Controller", StringComparison.Ordinal) &&
            attr.ValueKind == RazorAttributeValueKind.Expression &&
            !string.IsNullOrWhiteSpace(attr.Value))
        {
            AppendIndent(indent);
            _sb.Append("global::Ravia.IVideoController? __vc")
                .Append((++_tempCounter).ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Append(" = (");
            AppendMapped(attr.Value, attr.ValueSpan);
            _sb.AppendLine(");");
            return;
        }

        if (string.Equals(tagName, "NativeHost", StringComparison.Ordinal) &&
            string.Equals(attr.Name, "Host", StringComparison.Ordinal) &&
            attr.ValueKind == RazorAttributeValueKind.Expression &&
            !string.IsNullOrWhiteSpace(attr.Value))
        {
            AppendIndent(indent);
            _sb.Append("global::Ravia.INativeHostSurface? __nh")
                .Append((++_tempCounter).ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Append(" = (");
            AppendMapped(attr.Value, attr.ValueSpan);
            _sb.AppendLine(");");
            return;
        }

        if (attr.ValueKind == RazorAttributeValueKind.Expression && !string.IsNullOrWhiteSpace(attr.Value))
        {
            AppendIndent(indent);
            _sb.Append("_ = (");
            AppendMapped(attr.Value, attr.ValueSpan);
            _sb.AppendLine(");");
        }
    }

    private SourceSpan FindTagNameSpan(RazorElementNode el)
    {
        if (el.Span.StartOffset >= 0 && el.Span.StartOffset + 1 < _rawSource.Length && _rawSource[el.Span.StartOffset] == '<')
        {
            return new SourceSpan(el.Span.StartOffset + 1, el.TagName.Length, el.Span.Line, el.Span.Column + 1);
        }

        return default;
    }

    private void MaybeEmitScopedCursorProbe(SourceSpan scopeSpan, int indent)
    {
        if (_probeExpression is null || _probeEmitted || _probeRaviaOffset < 0)
        {
            return;
        }

        if (_probeRaviaOffset >= scopeSpan.StartOffset &&
            _probeRaviaOffset <= scopeSpan.StartOffset + scopeSpan.Length)
        {
            EmitCursorProbe(indent);
        }
    }

    private void EmitCursorProbe(int indent)
    {
        if (_probeExpression is null || _probeEmitted)
        {
            return;
        }

        _probeEmitted = true;
        AppendIndent(indent);
        _sb.Append("_ = ");
        _sb.Append(_probeExpression);
        _cursorProbeProjectedOffset = _sb.Length;
        _sb.AppendLine(";");
    }

    private void AppendMapped(string code, SourceSpan raviaSpan)
    {
        int projStart = _sb.Length;
        _sb.Append(code);
        if (raviaSpan.Length > 0 && raviaSpan.StartOffset >= 0)
        {
            _mappings.Add(new SpanMapping(raviaSpan.StartOffset, projStart, Math.Min(code.Length, raviaSpan.Length)));
        }
    }

    private void AppendIndent(int spaces)
    {
        for (int i = 0; i < spaces; i++)
        {
            _sb.Append(' ');
        }
    }
}
