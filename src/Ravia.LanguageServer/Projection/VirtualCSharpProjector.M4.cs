using System.Globalization;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.LanguageServer.Projection;

internal sealed partial class VirtualCSharpProjector
{
    private void ProjectDropTarget(RazorElementNode el, int indent)
    {
        string? payloadType = null;
        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "TPayload", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(attr.Value))
            {
                payloadType = attr.Value.Trim();
                AppendIndent(indent);
                _sb.Append("global::System.Type __dt")
                    .Append((++_tempCounter).ToString(CultureInfo.InvariantCulture))
                    .Append(" = typeof(");
                AppendMapped(payloadType, attr.ValueSpan);
                _sb.AppendLine(");");
                break;
            }
        }

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "TPayload", StringComparison.Ordinal))
            {
                continue;
            }

            if (attr.Name is "CanAccept" or "OnDrop" or "OnDragEnter" or "OnDragOver")
            {
                string raw = attr.Value.Trim();
                if (!string.IsNullOrWhiteSpace(raw) && raw.IndexOf("=>", StringComparison.Ordinal) < 0 && payloadType is not null)
                {
                    int n = ++_tempCounter;
                    AppendIndent(indent);
                    _sb.Append("var __dh").Append(n.ToString(CultureInfo.InvariantCulture))
                        .Append(" = ");
                    AppendMapped(raw, attr.ValueSpan);
                    _sb.AppendLine(";");
                }

                continue;
            }

            ProjectAttribute(attr, el.TagName, compVar: null, indent);
        }

        ProjectNodeList(el.Children, indent);
        MaybeEmitScopedCursorProbe(el.Span.StartOffset, ComputeElementEndOffset(el), indent);
    }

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
        int indent,
        RazorElementNode? ownerElement = null,
        Dictionary<string, string>? typeArgMap = null)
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

        // Built-in <TextInput Autofill="OneTimeCode" /> or <TextInput Autofill="AutofillContentType.OneTimeCode" /> literal enum projection.
        if (compVar is null &&
            string.Equals(tagName, "TextInput", StringComparison.Ordinal) &&
            string.Equals(attr.Name, "Autofill", StringComparison.Ordinal) &&
            attr.ValueKind == RazorAttributeValueKind.Literal &&
            !string.IsNullOrWhiteSpace(attr.Value))
        {
            string rawName = attr.Value.Trim();
            int prefixLen = 0;
            if (rawName.StartsWith("global::Ravia.AutofillContentType.", StringComparison.Ordinal))
            {
                prefixLen = "global::Ravia.AutofillContentType.".Length;
            }
            else if (rawName.StartsWith("Ravia.AutofillContentType.", StringComparison.Ordinal))
            {
                prefixLen = "Ravia.AutofillContentType.".Length;
            }
            else if (rawName.StartsWith("AutofillContentType.", StringComparison.Ordinal))
            {
                prefixLen = "AutofillContentType.".Length;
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
            _sb.Append("_ = global::Ravia.AutofillContentType.");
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
            if (compDesc.IsGeneric && (typeArgMap is null || typeArgMap.Count < compDesc.TypeParameters.Length))
            {
                _sb.Append("__RaviaBind(").Append(compVar).Append('.').Append(attr.Name).Append(", ");
                AppendMapped(attr.Value.Trim(), attr.ValueSpan);
                _sb.AppendLine(");");
            }
            else
            {
                string valType = typeArgMap is { Count: > 0 }
                    ? ComponentMetadataTable.SubstituteTypeParameters(typedCb.ValueTypeName, typeArgMap)
                    : typedCb.ValueTypeName;
                _sb.Append("__RaviaBind((global::System.Action<").Append(valType).Append(">)");
                AppendMapped(attr.Value.Trim(), attr.ValueSpan);
                _sb.AppendLine(");");
            }

            return true;
        }

        // Typed primitive & enum literal attributes on custom components (e.g. Min="0", Loop="true", Presentation="Auto").
        if (compVar is not null &&
            hasCompMetadata &&
            attr.ValueKind == RazorAttributeValueKind.Literal &&
            compDesc.TryGetLiteralParameter(attr.Name, out LiteralParameterDescriptor litParam) &&
            !string.IsNullOrWhiteSpace(attr.Value))
        {
            return ProjectTypedLiteralParameter(compVar, attr, litParam, indent);
        }

        // Built-in <Canvas OnPaint="MethodName" />: type-check both (ref CanvasDrawContext) and (ref CanvasDrawContext, float, float).
        if (compVar is null &&
            string.Equals(tagName, "Canvas", StringComparison.Ordinal) &&
            string.Equals(attr.Name, "OnPaint", StringComparison.Ordinal) &&
            !string.IsNullOrWhiteSpace(attr.Value))
        {
            string raw = attr.Value.Trim();
            if (raw.IndexOf("=>", StringComparison.Ordinal) < 0)
            {
                AppendIndent(indent);
                _sb.Append("__RaviaPaint(");
                AppendMapped(raw, attr.ValueSpan);
                _sb.AppendLine(");");
            }

            return true;
        }

        // Built-in <Draggable Trigger="PointerMove|LongPress" /> literal enum projection.
        if (compVar is null &&
            string.Equals(tagName, "Draggable", StringComparison.Ordinal) &&
            string.Equals(attr.Name, "Trigger", StringComparison.Ordinal) &&
            attr.ValueKind == RazorAttributeValueKind.Literal &&
            !string.IsNullOrWhiteSpace(attr.Value))
        {
            AppendIndent(indent);
            _sb.Append("_ = global::Ravia.DragTrigger.");
            AppendMapped(attr.Value.Trim(), attr.ValueSpan);
            _sb.AppendLine(";");
            return true;
        }

        // Built-in <ShortcutScope Bindings="@expr" /> type-checked against IShortcutHandler?.
        if (compVar is null &&
            string.Equals(tagName, "ShortcutScope", StringComparison.Ordinal) &&
            string.Equals(attr.Name, "Bindings", StringComparison.Ordinal) &&
            attr.ValueKind == RazorAttributeValueKind.Expression &&
            !string.IsNullOrWhiteSpace(attr.Value))
        {
            AppendIndent(indent);
            _sb.Append("global::Ravia.IShortcutHandler? __sc")
                .Append((++_tempCounter).ToString(CultureInfo.InvariantCulture))
                .Append(" = (");
            AppendMapped(attr.Value, attr.ValueSpan);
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
                if (ownerElement is null || !ElementHasCustomBindEvent(ownerElement, propName))
                {
                    AppendIndent(indent);
                    _sb.Append("_ = ").Append(compVar).Append('.').Append(propName).AppendLine("Changed;");
                }

                return true;
            }

            return true;
        }

        return false;
    }

    private bool ProjectTypedLiteralParameter(
        string compVar,
        RazorAttributeNode attr,
        LiteralParameterDescriptor litParam,
        int indent)
    {
        string raw = attr.Value.Trim();
        SourceSpan nameSpan = attr.Span.StartOffset >= 0
            ? new SourceSpan(attr.Span.StartOffset, attr.Name.Length, attr.Span.Line, attr.Span.Column)
            : attr.Span;

        if (litParam.Kind == LiteralParameterKind.Enum)
        {
            string enumType = litParam.EnumTypeName ?? string.Empty;
            if (string.IsNullOrEmpty(enumType))
            {
                return false;
            }

            string memberName = Ravia.Compiler.Emission.RazorCodeEmitter.StripEnumPrefix(raw, enumType);
            if (!IsValidEnumMemberIdentifier(memberName))
            {
                return false;
            }

            int leadingWs = attr.Value.Length - attr.Value.TrimStart().Length;
            int prefixLen = leadingWs + (raw.Length - memberName.Length);
            SourceSpan memberSpan = attr.ValueSpan.Length >= prefixLen + memberName.Length
                ? new SourceSpan(
                    attr.ValueSpan.StartOffset + prefixLen,
                    memberName.Length,
                    attr.ValueSpan.Line,
                    attr.ValueSpan.Column + prefixLen)
                : attr.ValueSpan;
            AppendIndent(indent);
            _sb.Append(compVar).Append('.');
            AppendMapped(attr.Name, nameSpan);
            _sb.Append(" = ").Append(enumType).Append('.');
            AppendMapped(memberName, memberSpan);
            _sb.AppendLine(";");
            return true;
        }

        string? projectedLiteral = litParam.Kind switch
        {
            LiteralParameterKind.Bool when string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase) => "true",
            LiteralParameterKind.Bool when string.Equals(raw, "false", StringComparison.OrdinalIgnoreCase) => "false",
            LiteralParameterKind.Int32 when int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i32)
                => i32.ToString(CultureInfo.InvariantCulture),
            LiteralParameterKind.Int64 when long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out long i64)
                => i64.ToString(CultureInfo.InvariantCulture) + "L",
            LiteralParameterKind.Single when float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float f32) &&
                !float.IsNaN(f32) && !float.IsInfinity(f32)
                => f32.ToString("R", CultureInfo.InvariantCulture) + "f",
            LiteralParameterKind.Double when double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double f64) &&
                !double.IsNaN(f64) && !double.IsInfinity(f64)
                => f64.ToString("R", CultureInfo.InvariantCulture) + "d",
            LiteralParameterKind.Decimal when decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal dec)
                => dec.ToString(CultureInfo.InvariantCulture) + "m",
            _ => null,
        };

        if (projectedLiteral is null)
        {
            return false;
        }

        AppendIndent(indent);
        _sb.Append(compVar).Append('.');
        AppendMapped(attr.Name, nameSpan);
        _sb.Append(" = ").Append(projectedLiteral).AppendLine(";");
        return true;
    }

    private static bool IsValidEnumMemberIdentifier(string s)
    {
        if (string.IsNullOrEmpty(s))
        {
            return false;
        }

        if (!(char.IsLetter(s[0]) || s[0] == '_'))
        {
            return false;
        }

        for (int i = 1; i < s.Length; i++)
        {
            if (!(char.IsLetterOrDigit(s[i]) || s[i] == '_'))
            {
                return false;
            }
        }

        return true;
    }
}
