using System.Globalization;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.LanguageServer.Projection;

internal sealed partial class VirtualCSharpProjector
{
    private void ProjectLayoutBox(RazorElementNode el, int indent)
    {
        string contextVar = "bounds";
        SourceSpan contextSpan = default;

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "Context", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(attr.Value))
            {
                contextVar = attr.Value.Trim();
                contextSpan = attr.ValueSpan;
            }
            else
            {
                ProjectAttribute(attr, el.TagName, compVar: null, indent);
            }
        }

        AppendIndent(indent);
        _sb.AppendLine("{");
        AppendIndent(indent + 4);
        _sb.Append("global::Ravia.LayoutBox ");
        AppendMapped(contextVar, contextSpan);
        _sb.AppendLine(" = default;");
        AppendIndent(indent + 4);
        _sb.Append("_ = ").Append(contextVar).AppendLine(";");
        ProjectNodeList(el.Children, indent + 4);
        MaybeEmitScopedCursorProbe(el.Span.StartOffset, ComputeElementEndOffset(el), indent + 4);
        AppendIndent(indent);
        _sb.AppendLine("}");
    }

    private void ProjectCascadingValue(RazorElementNode el, int indent)
    {
        string? explicitType = null;
        RazorAttributeNode? valueAttr = null;

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "TValue", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(attr.Value))
            {
                explicitType = attr.Value.Trim();
            }
            else if (string.Equals(attr.Name, "Value", StringComparison.Ordinal))
            {
                valueAttr = attr;
            }
            else
            {
                ProjectAttribute(attr, el.TagName, compVar: null, indent);
            }
        }

        if (valueAttr is not null && !string.IsNullOrWhiteSpace(valueAttr.Value))
        {
            AppendIndent(indent);
            _sb.Append(explicitType ?? "var").Append(" __cv")
                .Append((++_tempCounter).ToString(CultureInfo.InvariantCulture))
                .Append(" = ");
            if (valueAttr.ValueKind == RazorAttributeValueKind.Expression)
            {
                _sb.Append('(');
                AppendMapped(valueAttr.Value, valueAttr.ValueSpan);
                _sb.AppendLine(");");
            }
            else
            {
                _sb.Append('"').Append(valueAttr.Value.Replace("\\", "\\\\").Replace("\"", "\\\"")).AppendLine("\";");
            }
        }

        ProjectNodeList(el.Children, indent);
        MaybeEmitScopedCursorProbe(el.Span.StartOffset, ComputeElementEndOffset(el), indent);
    }

    private void ProjectClassAttributeConditions(RazorAttributeNode attr, int indent)
    {
        if (attr.Value.IndexOf('@') < 0)
        {
            return;
        }

        var diags = new List<RazorDiagnosticInfo>();
        ParsedClassAttribute parsed = TailwindParser.ParseClassAttribute(
            attr.Value,
            attr.ValueSpan.Length > 0 ? attr.ValueSpan : attr.Span,
            diags);

        for (int i = 0; i < parsed.Segments.Count; i++)
        {
            ClassSegment seg = parsed.Segments[i];
            if (seg.IsConditional && !string.IsNullOrWhiteSpace(seg.ConditionExpression))
            {
                AppendIndent(indent);
                _sb.Append("_ = (");
                AppendMapped(seg.ConditionExpression!, seg.ConditionSpan);
                _sb.AppendLine(");");
            }
        }
    }

    private bool TryProjectM4Attribute(
        RazorAttributeNode attr,
        string tagName,
        string? compVar,
        bool hasCompMetadata,
        ComponentDescriptor compDesc,
        int indent)
    {
        // Built-in <Icon Name="Search" /> or <Icon Name="RaviaIcon.Search" /> literal enum projection.
        if (compVar is null &&
            string.Equals(tagName, "Icon", StringComparison.Ordinal) &&
            string.Equals(attr.Name, "Name", StringComparison.Ordinal) &&
            attr.ValueKind == RazorAttributeValueKind.Literal &&
            !string.IsNullOrWhiteSpace(attr.Value))
        {
            string rawName = attr.Value.Trim();
            int prefixLen = 0;
            if (rawName.StartsWith("global::Ravia.RaviaIcon.", StringComparison.Ordinal))
            {
                prefixLen = "global::Ravia.RaviaIcon.".Length;
            }
            else if (rawName.StartsWith("Ravia.RaviaIcon.", StringComparison.Ordinal))
            {
                prefixLen = "Ravia.RaviaIcon.".Length;
            }
            else if (rawName.StartsWith("RaviaIcon.", StringComparison.Ordinal))
            {
                prefixLen = "RaviaIcon.".Length;
            }

            string memberName = rawName.Substring(prefixLen);
            SourceSpan memberSpan = attr.ValueSpan.Length > prefixLen
                ? new SourceSpan(
                    attr.ValueSpan.StartOffset + prefixLen,
                    memberName.Length,
                    attr.ValueSpan.Line,
                    attr.ValueSpan.Column + prefixLen)
                : attr.ValueSpan;
            AppendIndent(indent);
            _sb.Append("_ = global::Ravia.RaviaIcon.");
            AppendMapped(memberName, memberSpan);
            _sb.AppendLine(";");
            return true;
        }

        // [Parameter] RaviaCallback literal method-name binding on custom components (e.g. OnExitComplete="HandleClosed").
        if (compVar is not null &&
            hasCompMetadata &&
            attr.ValueKind == RazorAttributeValueKind.Literal &&
            compDesc.HasCallbackProperty(attr.Name) &&
            !string.IsNullOrWhiteSpace(attr.Value))
        {
            AppendIndent(indent);
            _sb.Append("_ = ").Append(compVar).Append('.');
            AppendMapped(attr.Name, attr.Span);
            _sb.AppendLine(";");
            AppendIndent(indent);
            _sb.Append("__RaviaBind((global::System.Action)");
            AppendMapped(attr.Value.Trim(), attr.ValueSpan);
            _sb.AppendLine(");");
            return true;
        }

        // [Parameter] RaviaCallback<T> literal method-name binding on custom components (e.g. OnSelect="HandleSelect").
        if (compVar is not null &&
            hasCompMetadata &&
            attr.ValueKind == RazorAttributeValueKind.Literal &&
            compDesc.TryGetTypedCallback(attr.Name, out TypedCallbackDescriptor typedCb) &&
            !string.IsNullOrWhiteSpace(attr.Value))
        {
            AppendIndent(indent);
            _sb.Append("_ = ").Append(compVar).Append('.');
            AppendMapped(attr.Name, attr.Span);
            _sb.AppendLine(";");
            AppendIndent(indent);
            _sb.Append("__RaviaBind((global::System.Action<").Append(typedCb.ValueTypeName).Append(">)");
            AppendMapped(attr.Value.Trim(), attr.ValueSpan);
            _sb.AppendLine(");");
            return true;
        }

        // Dynamic Style="@expr" on primitives: type-check against StyleOverride / Style.
        if (compVar is null &&
            string.Equals(attr.Name, "Style", StringComparison.Ordinal) &&
            attr.ValueKind == RazorAttributeValueKind.Expression &&
            !string.IsNullOrWhiteSpace(attr.Value))
        {
            AppendIndent(indent);
            _sb.Append("__RaviaStyleCheck(");
            AppendMapped(attr.Value, attr.ValueSpan);
            _sb.AppendLine(");");
            return true;
        }

        // Captured-key event lambdas: OnClick="() => Select(item.Id)" or OnClick="e => Select(item.Id, e)".
        if (compVar is null &&
            EventAttributes.Contains(attr.Name) &&
            attr.Value.IndexOf("=>", StringComparison.Ordinal) >= 0)
        {
            string raw = attr.Value.Trim();
            int arrowIdx = raw.IndexOf("=>", StringComparison.Ordinal);
            string paramPart = raw.Substring(0, arrowIdx).Trim();
            bool hasEventParam = !(paramPart == "()");

            AppendIndent(indent);
            _sb.Append(hasEventParam
                ? "_ = (global::System.Action<global::Ravia.UiEvent>)("
                : "_ = (global::System.Action)(");
            AppendMapped(raw, attr.ValueSpan);
            _sb.AppendLine(");");
            return true;
        }

        // Two-way @bind-* attributes.
        if (attr.Name.StartsWith("@bind-", StringComparison.Ordinal))
        {
            if (attr.Name.IndexOf(':') >= 0)
            {
                return true;
            }

            string propName = attr.Name.Substring(6);
            string expr = attr.Value.Trim();
            if (expr.Length == 0)
            {
                return true;
            }

            if (compVar is null &&
                (string.Equals(tagName, "TextInput", StringComparison.Ordinal) ||
                 string.Equals(tagName, "TextArea", StringComparison.Ordinal)) &&
                string.Equals(propName, "Value", StringComparison.Ordinal))
            {
                string tmp = "__bv" + (++_tempCounter).ToString(CultureInfo.InvariantCulture);
                AppendIndent(indent);
                _sb.Append("string ").Append(tmp).Append(" = (");
                AppendMapped(expr, attr.ValueSpan);
                _sb.AppendLine(");");
                AppendIndent(indent);
                _sb.Append(expr).Append(" = ").Append(tmp).AppendLine(";");
                return true;
            }

            if (compVar is not null && propName.Length > 0)
            {
                SourceSpan propSpan = attr.Span.StartOffset >= 0
                    ? new SourceSpan(attr.Span.StartOffset + 6, propName.Length, attr.Span.Line, attr.Span.Column + 6)
                    : default;
                AppendIndent(indent);
                _sb.Append(compVar).Append('.');
                AppendMapped(propName, propSpan);
                _sb.Append(" = (");
                AppendMapped(expr, attr.ValueSpan);
                _sb.AppendLine(");");
                AppendIndent(indent);
                _sb.Append(expr).Append(" = ").Append(compVar).Append('.').Append(propName).AppendLine(";");
                AppendIndent(indent);
                _sb.Append("_ = ").Append(compVar).Append('.').Append(propName).AppendLine("Changed;");
                return true;
            }

            return true;
        }

        return false;
    }
}
