using System.Text;
using Ravia.Compiler.Emission;
using Ravia.Compiler.Parsing;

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
internal sealed partial class VirtualCSharpProjector
{
    private static readonly HashSet<string> PrimitiveTags = new(StringComparer.Ordinal)
    {
        "Row", "Col", "Column", "Box", "Text", "RichText", "Span", "SelectionArea", "SelectionOptOut", "Button",
        "ScrollView", "Virtualize", "TextInput", "TextArea", "Icon", "Popover", "Tooltip", "Image", "SvgImage",
        "VideoSurface", "GpuViewport", "NativeHost", "SystemMaterial", "Br", "br",
        "CascadingValue", "LayoutBox", "Canvas", "Draggable", "DropTarget", "Feedback", "ShortcutScope",
    };

    private static readonly HashSet<string> EventAttributes = new(StringComparer.Ordinal)
    {
        "OnClick", "OnContextMenu", "OnPointerEnter", "OnPointerLeave", "OnPointerDown", "OnPointerMove", "OnPointerUp",
        "OnFocus", "OnBlur", "OnKeyDown", "OnKeyUp", "OnScroll", "OnWheel", "OnInput", "OnChange", "OnSubmit",
        "OnClose", "OnLoad", "OnError", "OnStateChanged", "OnTimeUpdated", "OnEnded",
        "OnRefresh", "OnEndReached",
        "OnPinchStart", "OnPinchUpdate", "OnPinchEnd",
        "OnPanStart", "OnPanUpdate", "OnPanEnd",
        "OnSecondaryPanStart", "OnSecondaryPanUpdate", "OnSecondaryPanEnd",
        "OnDoubleTap", "OnLongPress",
        "OnDragStart", "OnDragEnd", "OnDragLeave",
    };

    private readonly RazorDocumentModel _doc;
    private readonly string _rawSource;
    private readonly int _probeRaviaOffset;
    private readonly string? _probeExpression;
    private readonly ComponentMetadataTable _components;
    private readonly IReadOnlySet<string>? _resolvedCustomConstraints;
    private readonly StringBuilder _sb = new(2048);
    private readonly List<SpanMapping> _mappings = new(64);
    private int _cursorProbeProjectedOffset = -1;
    private bool _probeEmitted;
    private int _tempCounter;

    private VirtualCSharpProjector(
        RazorDocumentModel doc,
        string rawSource,
        int probeRaviaOffset,
        string? probeExpression,
        ComponentMetadataTable components,
        IReadOnlySet<string>? resolvedCustomConstraints)
    {
        // The compiler's own diagnostics cover mistakes in 3D text; here only the meaning of the tag matters.
        _doc = ThreeTextRewriter.Rewrite(doc, components, []);
        _rawSource = rawSource;
        _probeRaviaOffset = probeRaviaOffset;
        _probeExpression = probeExpression;
        _components = components;
        _resolvedCustomConstraints = resolvedCustomConstraints;
    }

    public static ProjectedDocument Project(
        RazorDocumentModel doc,
        string rawSource,
        int probeRaviaOffset = -1,
        string? probeExpression = null,
        ComponentMetadataTable components = default,
        IReadOnlySet<string>? resolvedCustomConstraints = null)
    {
        var projector = new VirtualCSharpProjector(doc, rawSource, probeRaviaOffset, probeExpression, components, resolvedCustomConstraints);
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
        if (!_doc.Attributes.IsEmpty)
        {
            for (int i = 0; i < _doc.Attributes.Length; i++)
            {
                RazorAttributeDirective attr = _doc.Attributes[i];
                if (string.IsNullOrWhiteSpace(attr.AttributeList))
                {
                    continue;
                }

                AppendMapped(attr.AttributeList, attr.ContentSpan);
                _sb.AppendLine();
            }
        }

        EmitProjectedClassHeader();
        _sb.AppendLine("{");
        _sb.AppendLine("    private delegate void __RaviaInHandler(in global::Ravia.UiEvent e);");
        _sb.AppendLine("    private delegate void __RaviaPaint1Handler(ref global::Ravia.CanvasDrawContext ctx);");
        _sb.AppendLine("    private delegate void __RaviaPaint3Handler(ref global::Ravia.CanvasDrawContext ctx, float width, float height);");
        _sb.AppendLine("    private static void __RaviaPaint(__RaviaPaint1Handler _) { }");
        _sb.AppendLine("    private static void __RaviaPaint(__RaviaPaint3Handler _) { }");
        _sb.AppendLine("    private static void __RaviaBind(global::System.Action _) { }");
        _sb.AppendLine("    private static void __RaviaBind<__T>(global::System.Action<__T> _) { }");
        _sb.AppendLine("    private static void __RaviaBind<__T>(global::Ravia.RaviaCallback<__T> _, global::System.Action<__T> __h) { }");
        _sb.AppendLine("    private static void __RaviaBind(__RaviaInHandler _) { }");
        _sb.AppendLine("    private static void __RaviaBind(global::System.Action<global::Ravia.UiEvent> _) { }");
        _sb.AppendLine("    private static void __RaviaBind(global::Ravia.UiCommand _) { }");
        _sb.AppendLine("    private static void __RaviaStyleCheck(global::Ravia.StyleOverride _) { }");
        _sb.AppendLine("    private static void __RaviaStyleCheck(global::Ravia.Style _) { }");
        _sb.AppendLine("    private static T __RaviaFragmentContext<T>(global::Ravia.RenderFragment<T> _) => default!;");
        _sb.AppendLine();
        EmitProjectedInjectProperties();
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
        EmitPageRoutingBindings();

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

        if (string.Equals(el.TagName, "LayoutBox", StringComparison.Ordinal))
        {
            ProjectLayoutBox(el, indent);
            return;
        }

        if (string.Equals(el.TagName, "CascadingValue", StringComparison.Ordinal))
        {
            ProjectCascadingValue(el, indent);
            return;
        }

        if (string.Equals(el.TagName, "StyleScope", StringComparison.Ordinal) ||
            string.Equals(el.TagName, "Ravia.StyleScope", StringComparison.Ordinal))
        {
            ProjectStyleScope(el, indent);
            return;
        }

        if (string.Equals(el.TagName, "DropTarget", StringComparison.Ordinal))
        {
            ProjectDropTarget(el, indent);
            return;
        }

        bool isCustomComponent = !PrimitiveTags.Contains(el.TagName) &&
            el.TagName.Length > 0 &&
            (char.IsUpper(el.TagName[0]) || el.TagName.IndexOf('.') >= 0);

        string? compVar = null;
        bool hasMetadata = false;
        ComponentDescriptor compDesc = default;
        HashSet<string>? explicitTypeParamNames = null;
        Dictionary<string, string>? typeArgMap = null;
        HashSet<string>? consumedByHelperAttrs = null;
        if (isCustomComponent)
        {
            ProjectCustomComponentHeader(el, out compVar, out hasMetadata, out compDesc, out explicitTypeParamNames, out typeArgMap, out consumedByHelperAttrs, indent);
        }

        string? implicitContextVar = null;
        SourceSpan implicitContextSpan = default;
        bool supportsTypedChildContent = !hasMetadata ||
            (compDesc.TryGetFragment("ChildContent", out FragmentSlotDescriptor ccMeta) && ccMeta.IsTyped);
        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (consumedByHelperAttrs is not null && consumedByHelperAttrs.Contains(attr.Name))
            {
                continue;
            }

            if (TryProjectM7b2Attribute(attr, el, compVar, explicitTypeParamNames, indent))
            {
                continue;
            }

            if (isCustomComponent &&
                supportsTypedChildContent &&
                string.Equals(attr.Name, "Context", StringComparison.Ordinal) &&
                !el.Children.IsEmpty &&
                !string.IsNullOrWhiteSpace(attr.Value))
            {
                implicitContextVar = attr.Value.Trim();
                implicitContextSpan = attr.ValueSpan;
                continue;
            }

            ProjectAttribute(attr, el.TagName, compVar, hasMetadata, compDesc, indent, el, typeArgMap);
        }

        if (isCustomComponent && compVar is not null && !el.Children.IsEmpty)
        {
            ProjectCustomComponentChildren(el, compVar, hasMetadata, compDesc, implicitContextVar, implicitContextSpan, indent);
        }
        else
        {
            ProjectNodeList(el.Children, indent);
        }

        MaybeEmitScopedCursorProbe(el.Span.StartOffset, ComputeElementEndOffset(el), indent);
    }

    private void ProjectCustomComponentChildren(
        RazorElementNode el,
        string compVar,
        bool hasMetadata,
        ComponentDescriptor compDesc,
        string? implicitContextVar,
        SourceSpan implicitContextSpan,
        int indent)
    {
        bool anyNamedSlot = false;
        for (int i = 0; i < el.Children.Length; i++)
        {
            if (el.Children[i] is RazorElementNode childEl && IsProjectedNamedFragmentSlot(childEl, hasMetadata, compDesc))
            {
                anyNamedSlot = true;
                break;
            }
        }

        if (anyNamedSlot)
        {
            for (int i = 0; i < el.Children.Length; i++)
            {
                RazorNode child = el.Children[i];
                if (child is RazorElementNode slotEl && IsProjectedNamedFragmentSlot(slotEl, hasMetadata, compDesc))
                {
                    ProjectNamedFragmentSlot(compVar, slotEl, hasMetadata, compDesc, indent);
                }
                else
                {
                    ProjectNode(child, indent);
                }
            }

            return;
        }

        // Implicit ChildContent (possibly typed via Context="..." or ComponentMetadataTable).
        bool typedChildContent = implicitContextVar is not null ||
            (hasMetadata && compDesc.TryGetFragment("ChildContent", out FragmentSlotDescriptor ccSlot) && ccSlot.IsTyped);
        if (typedChildContent)
        {
            string ctxVar = implicitContextVar ?? "context";
            AppendIndent(indent);
            _sb.AppendLine("{");
            AppendIndent(indent + 4);
            _sb.Append("var ");
            AppendMapped(ctxVar, implicitContextSpan);
            _sb.Append(" = __RaviaFragmentContext(").Append(compVar).AppendLine(".ChildContent);");
            AppendIndent(indent + 4);
            _sb.Append("_ = ").Append(ctxVar).AppendLine(";");
            ProjectNodeList(el.Children, indent + 4);
            MaybeEmitScopedCursorProbe(el.Span.StartOffset, ComputeElementEndOffset(el), indent + 4);
            AppendIndent(indent);
            _sb.AppendLine("}");
            return;
        }

        ProjectNodeList(el.Children, indent);
    }

    private static bool IsProjectedNamedFragmentSlot(
        RazorElementNode childEl,
        bool hasMetadata,
        ComponentDescriptor compDesc)
    {
        if (hasMetadata)
        {
            return compDesc.TryGetFragment(childEl.TagName, out _);
        }

        // Heuristic when no metadata table is attached: a non-primitive child with a Context attribute is a typed named slot.
        if (PrimitiveTags.Contains(childEl.TagName))
        {
            return false;
        }

        for (int i = 0; i < childEl.Attributes.Length; i++)
        {
            if (string.Equals(childEl.Attributes[i].Name, "Context", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private void ProjectNamedFragmentSlot(
        string compVar,
        RazorElementNode slotEl,
        bool hasMetadata,
        ComponentDescriptor compDesc,
        int indent)
    {
        bool isTyped = hasMetadata && compDesc.TryGetFragment(slotEl.TagName, out FragmentSlotDescriptor slotDesc) && slotDesc.IsTyped;
        string? contextVar = null;
        SourceSpan contextSpan = default;

        for (int i = 0; i < slotEl.Attributes.Length; i++)
        {
            RazorAttributeNode attr = slotEl.Attributes[i];
            if (string.Equals(attr.Name, "Context", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(attr.Value))
            {
                contextVar = attr.Value.Trim();
                contextSpan = attr.ValueSpan;
                isTyped = true;
            }
        }

        SourceSpan slotNameSpan = FindTagNameSpan(slotEl);
        AppendIndent(indent);
        _sb.AppendLine("{");
        if (isTyped)
        {
            string ctxName = contextVar ?? "context";
            AppendIndent(indent + 4);
            _sb.Append("var ");
            AppendMapped(ctxName, contextSpan);
            _sb.Append(" = __RaviaFragmentContext(").Append(compVar).Append('.');
            AppendMapped(slotEl.TagName, slotNameSpan);
            _sb.AppendLine(");");
            AppendIndent(indent + 4);
            _sb.Append("_ = ").Append(ctxName).AppendLine(";");
        }
        else
        {
            AppendIndent(indent + 4);
            _sb.Append("_ = ").Append(compVar).Append('.');
            AppendMapped(slotEl.TagName, slotNameSpan);
            _sb.AppendLine(";");
        }

        ProjectNodeList(slotEl.Children, indent + 4);
        MaybeEmitScopedCursorProbe(slotEl.Span.StartOffset, ComputeElementEndOffset(slotEl), indent + 4);
        AppendIndent(indent);
        _sb.AppendLine("}");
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
            MaybeEmitScopedCursorProbe(el.Span.StartOffset, ComputeElementEndOffset(el), indent + 4);
            AppendIndent(indent);
            _sb.AppendLine("}");
        }
        else
        {
            ProjectNodeList(el.Children, indent);
            MaybeEmitScopedCursorProbe(el.Span.StartOffset, ComputeElementEndOffset(el), indent);
        }
    }

    private void ProjectAttribute(
        RazorAttributeNode attr,
        string tagName,
        string? compVar,
        int indent) =>
        ProjectAttribute(attr, tagName, compVar, hasCompMetadata: false, compDesc: default, indent);

    private void ProjectAttribute(
        RazorAttributeNode attr,
        string tagName,
        string? compVar,
        bool hasCompMetadata,
        ComponentDescriptor compDesc,
        int indent,
        RazorElementNode? ownerElement = null,
        Dictionary<string, string>? typeArgMap = null)
    {
        if (string.Equals(attr.Name, "Class", StringComparison.Ordinal))
        {
            ProjectClassAttributeConditions(attr, indent);
            return;
        }

        if (TryProjectM16StyleSelectorAttribute(attr, tagName, compVar, hasCompMetadata, compDesc, indent))
        {
            return;
        }

        if (TryProjectM4Attribute(attr, tagName, compVar, hasCompMetadata, compDesc, indent, ownerElement, typeArgMap))
        {
            return;
        }

        if (compVar is null && EventAttributes.Contains(attr.Name))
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

        if (string.Equals(tagName, "ScrollView", StringComparison.Ordinal) &&
            string.Equals(attr.Name, "Controller", StringComparison.Ordinal) &&
            attr.ValueKind == RazorAttributeValueKind.Expression &&
            !string.IsNullOrWhiteSpace(attr.Value))
        {
            AppendIndent(indent);
            _sb.Append("global::Ravia.RaviaScrollController? __scv")
                .Append((++_tempCounter).ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Append(" = (");
            AppendMapped(attr.Value, attr.ValueSpan);
            _sb.AppendLine(");");
            return;
        }

        if (string.Equals(tagName, "ScrollView", StringComparison.Ordinal) &&
            string.Equals(attr.Name, "ScrollbarVisibility", StringComparison.Ordinal) &&
            attr.ValueKind == RazorAttributeValueKind.Expression &&
            !string.IsNullOrWhiteSpace(attr.Value))
        {
            AppendIndent(indent);
            _sb.Append("global::Ravia.ScrollbarVisibility __sbv")
                .Append((++_tempCounter).ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Append(" = (");
            AppendMapped(attr.Value, attr.ValueSpan);
            _sb.AppendLine(");");
            return;
        }

        if (string.Equals(tagName, "Image", StringComparison.Ordinal) &&
            string.Equals(attr.Name, "Gapless", StringComparison.Ordinal) &&
            attr.ValueKind == RazorAttributeValueKind.Expression &&
            !string.IsNullOrWhiteSpace(attr.Value))
        {
            AppendIndent(indent);
            _sb.Append("bool __gapless")
                .Append((++_tempCounter).ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Append(" = (");
            AppendMapped(attr.Value, attr.ValueSpan);
            _sb.AppendLine(");");
            return;
        }

        if (string.Equals(tagName, "VideoSurface", StringComparison.Ordinal) &&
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

        if (TryProjectSystemMaterialAttribute(tagName, attr, indent))
        {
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

    /// <summary>The tag as it stands in the file: a short 3D <c>&lt;Text&gt;</c> has its full name only in the document.</summary>
    private string WrittenTagName(RazorElementNode el)
    {
        int start = el.Span.StartOffset + 1;
        return string.Equals(el.TagName, ThreeTextRewriter.TextTag, StringComparison.Ordinal) &&
            string.CompareOrdinal(_rawSource, start, el.TagName, 0, el.TagName.Length) != 0
            ? ThreeTextRewriter.ShortTag
            : el.TagName;
    }

    private SourceSpan FindTagNameSpan(RazorElementNode el)
    {
        if (el.Span.StartOffset >= 0 && el.Span.StartOffset + 1 < _rawSource.Length && _rawSource[el.Span.StartOffset] == '<')
        {
            return new SourceSpan(el.Span.StartOffset + 1, WrittenTagName(el).Length, el.Span.Line, el.Span.Column + 1);
        }

        return default;
    }

    private void MaybeEmitScopedCursorProbe(SourceSpan scopeSpan, int indent) =>
        MaybeEmitScopedCursorProbe(scopeSpan.StartOffset, scopeSpan.StartOffset + scopeSpan.Length, indent);

    private void MaybeEmitScopedCursorProbe(int scopeStart, int scopeEnd, int indent)
    {
        if (_probeExpression is null || _probeEmitted || _probeRaviaOffset < 0)
        {
            return;
        }

        if (_probeRaviaOffset >= scopeStart && _probeRaviaOffset <= scopeEnd)
        {
            EmitCursorProbe(indent);
        }
    }

    private int ComputeElementEndOffset(RazorElementNode el)
    {
        int end = el.Span.StartOffset + el.Span.Length;
        for (int i = 0; i < el.Children.Length; i++)
        {
            int childEnd = ComputeNodeEndOffset(el.Children[i]);
            if (childEnd > end)
            {
                end = childEnd;
            }
        }

        if (!el.IsSelfClosing && end >= 0 && end < _rawSource.Length)
        {
            string closeTag = "</" + WrittenTagName(el) + ">";
            int closeIdx = _rawSource.IndexOf(closeTag, end, StringComparison.Ordinal);
            if (closeIdx >= 0)
            {
                end = closeIdx + closeTag.Length;
            }
        }

        return end;
    }

    private int ComputeNodeEndOffset(RazorNode node)
    {
        int end = node.Span.StartOffset + node.Span.Length;
        switch (node)
        {
            case RazorElementNode el:
                return ComputeElementEndOffset(el);
            case RazorIfNode ifNode:
                for (int i = 0; i < ifNode.Branches.Length; i++)
                {
                    int bEnd = ifNode.Branches[i].Span.StartOffset + ifNode.Branches[i].Span.Length;
                    if (bEnd > end) end = bEnd;
                }

                for (int i = 0; i < ifNode.ElseBody.Length; i++)
                {
                    int eEnd = ComputeNodeEndOffset(ifNode.ElseBody[i]);
                    if (eEnd > end) end = eEnd;
                }

                break;
            case RazorForEachNode fe:
                for (int i = 0; i < fe.Body.Length; i++)
                {
                    int cEnd = ComputeNodeEndOffset(fe.Body[i]);
                    if (cEnd > end) end = cEnd;
                }

                break;
            case RazorForNode fn:
                for (int i = 0; i < fn.Body.Length; i++)
                {
                    int cEnd = ComputeNodeEndOffset(fn.Body[i]);
                    if (cEnd > end) end = cEnd;
                }

                break;
            case RazorSwitchNode sw:
                for (int i = 0; i < sw.Sections.Length; i++)
                {
                    int sEnd = sw.Sections[i].Span.StartOffset + sw.Sections[i].Span.Length;
                    if (sEnd > end) end = sEnd;
                }

                break;
        }

        return end;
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
        if (raviaSpan.Length == ThreeTextRewriter.ShortTag.Length && string.Equals(code, ThreeTextRewriter.TextTag, StringComparison.Ordinal))
        {
            // A short tag stands for the last part of the full name.
            projStart += code.Length - raviaSpan.Length;
        }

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
