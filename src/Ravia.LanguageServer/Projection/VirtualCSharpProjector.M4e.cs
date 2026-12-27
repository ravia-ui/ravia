using Ravia.Compiler.Parsing;

namespace Ravia.LanguageServer.Projection;

internal sealed partial class VirtualCSharpProjector
{
    private void EmitProjectedInjectProperties()
    {
        if (_doc.Injects.IsEmpty)
        {
            return;
        }

        for (int i = 0; i < _doc.Injects.Length; i++)
        {
            RazorInjectDirective dir = _doc.Injects[i];
            if (string.IsNullOrWhiteSpace(dir.TypeName) || string.IsNullOrWhiteSpace(dir.PropertyName))
            {
                continue;
            }

            bool mapType = SpanMatchesRawSource(dir.TypeSpan, dir.TypeName);
            bool mapName = SpanMatchesRawSource(dir.NameSpan, dir.PropertyName);

            _sb.AppendLine(dir.IsNullable
                ? "    [global::Ravia.InjectAttribute(Optional = true)]"
                : "    [global::Ravia.InjectAttribute]");
            _sb.Append("    protected ");
            if (mapType)
            {
                AppendMapped(dir.TypeName, dir.TypeSpan);
            }
            else
            {
                _sb.Append(dir.TypeName);
            }

            _sb.Append(' ');
            if (mapName)
            {
                AppendMapped(dir.PropertyName, dir.NameSpan);
            }
            else
            {
                _sb.Append(dir.PropertyName);
            }

            _sb.AppendLine(" { get; set; } = default!;");
        }

        _sb.AppendLine();
    }

    private bool SpanMatchesRawSource(SourceSpan span, string expected)
    {
        if (span.StartOffset < 0 || span.Length <= 0 ||
            span.StartOffset + span.Length > _rawSource.Length)
        {
            return false;
        }

        return _rawSource.AsSpan(span.StartOffset, span.Length).SequenceEqual(expected.AsSpan());
    }

    private bool TryProjectSystemMaterialAttribute(string tagName, RazorAttributeNode attr, int indent)
    {
        if (!string.Equals(tagName, "SystemMaterial", StringComparison.Ordinal))
        {
            return false;
        }

        if (string.Equals(attr.Name, "Material", StringComparison.Ordinal))
        {
            if (attr.ValueKind == RazorAttributeValueKind.Expression && !string.IsNullOrWhiteSpace(attr.Value))
            {
                AppendIndent(indent);
                _sb.Append("global::Ravia.Bridge.WindowMaterial __sm")
                    .Append((++_tempCounter).ToString(System.Globalization.CultureInfo.InvariantCulture))
                    .Append(" = (");
                AppendMapped(attr.Value, attr.ValueSpan);
                _sb.AppendLine(");");
            }

            return true;
        }

        if (string.Equals(attr.Name, "FallbackColor", StringComparison.Ordinal))
        {
            if (attr.ValueKind == RazorAttributeValueKind.Expression && !string.IsNullOrWhiteSpace(attr.Value))
            {
                AppendIndent(indent);
                _sb.Append("global::Ravia.ColorToken __smf")
                    .Append((++_tempCounter).ToString(System.Globalization.CultureInfo.InvariantCulture))
                    .Append(" = (");
                AppendMapped(attr.Value, attr.ValueSpan);
                _sb.AppendLine(");");
            }

            return true;
        }

        return false;
    }

    private void ProjectStyleScope(RazorElementNode el, int indent)
    {
        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "Name", StringComparison.Ordinal))
            {
                if (attr.ValueKind == RazorAttributeValueKind.Expression && !string.IsNullOrWhiteSpace(attr.Value))
                {
                    AppendIndent(indent);
                    _sb.Append("_ = (");
                    AppendMapped(attr.Value, attr.ValueSpan);
                    _sb.AppendLine(");");
                }
            }
            else if (string.Equals(attr.Name, "ScopeId", StringComparison.Ordinal))
            {
                if (attr.ValueKind == RazorAttributeValueKind.Expression && !string.IsNullOrWhiteSpace(attr.Value))
                {
                    AppendIndent(indent);
                    _sb.Append("global::Ravia.StyleScopeId __ssi")
                        .Append((++_tempCounter).ToString(System.Globalization.CultureInfo.InvariantCulture))
                        .Append(" = (");
                    AppendMapped(attr.Value, attr.ValueSpan);
                    _sb.AppendLine(");");
                }
            }
            else if (string.Equals(attr.Name, "@key", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(attr.Value))
            {
                AppendIndent(indent);
                _sb.Append("_ = (");
                AppendMapped(attr.Value, attr.ValueSpan);
                _sb.AppendLine(");");
            }
            else if (attr.ValueKind == RazorAttributeValueKind.Expression && !string.IsNullOrWhiteSpace(attr.Value))
            {
                AppendIndent(indent);
                _sb.Append("_ = (");
                AppendMapped(attr.Value, attr.ValueSpan);
                _sb.AppendLine(");");
            }
        }

        for (int i = 0; i < el.Children.Length; i++)
        {
            if (el.Children[i] is RazorElementNode childEl &&
                string.Equals(childEl.TagName, "ChildContent", StringComparison.Ordinal))
            {
                ProjectNodeList(childEl.Children, indent);
            }
            else
            {
                ProjectNode(el.Children[i], indent);
            }
        }

        MaybeEmitScopedCursorProbe(el.Span.StartOffset, ComputeElementEndOffset(el), indent);
    }

    private bool TryProjectM16StyleSelectorAttribute(
        RazorAttributeNode attr,
        string tagName,
        string? compVar,
        bool hasCompMetadata,
        ComponentDescriptor compDesc,
        int indent)
    {
        bool isStyleVariantAttr = string.Equals(attr.Name, "StyleVariant", StringComparison.Ordinal);
        bool isVariantAttr = string.Equals(attr.Name, "Variant", StringComparison.Ordinal);
        bool isUnstyledAttr = string.Equals(attr.Name, "Unstyled", StringComparison.Ordinal);

        if (!isStyleVariantAttr && !isVariantAttr && !isUnstyledAttr)
        {
            return false;
        }

        // Built-in primitives: always handle Variant / StyleVariant / Unstyled cleanly.
        if (compVar is null)
        {
            if (attr.ValueKind == RazorAttributeValueKind.Expression && !string.IsNullOrWhiteSpace(attr.Value))
            {
                AppendIndent(indent);
                if (isUnstyledAttr)
                {
                    _sb.Append("bool __un")
                        .Append((++_tempCounter).ToString(System.Globalization.CultureInfo.InvariantCulture))
                        .Append(" = (");
                }
                else
                {
                    _sb.Append("_ = (");
                }

                AppendMapped(attr.Value, attr.ValueSpan);
                _sb.AppendLine(");");
            }

            return true;
        }

        // Custom components: preserve non-style Variant parameters (e.g., Chip.Variant = ChipVariant.Outlined).
        if (isVariantAttr)
        {
            bool isStyleSelectorVariant = hasCompMetadata &&
                !compDesc.HasNonStyleVariantParameter &&
                (compDesc.HasVariantAsStyleVariantParameter || compDesc.HasStyleVariantParameter || compDesc.StyleTargetKey is not null);
            if (!isStyleSelectorVariant)
            {
                return false;
            }

            if (attr.ValueKind == RazorAttributeValueKind.Expression && !string.IsNullOrWhiteSpace(attr.Value))
            {
                AppendIndent(indent);
                _sb.Append("_ = (");
                AppendMapped(attr.Value, attr.ValueSpan);
                _sb.AppendLine(");");
            }

            return true;
        }

        if (isStyleVariantAttr)
        {
            if (hasCompMetadata && !compDesc.HasStyleVariantParameter && !compDesc.HasVariantAsStyleVariantParameter && compDesc.StyleTargetKey is null)
            {
                return false;
            }

            if (attr.ValueKind == RazorAttributeValueKind.Expression && !string.IsNullOrWhiteSpace(attr.Value))
            {
                AppendIndent(indent);
                _sb.Append("_ = (");
                AppendMapped(attr.Value, attr.ValueSpan);
                _sb.AppendLine(");");
            }

            return true;
        }

        // Unstyled on custom components: allow both literal "true"/"false" and @boolExpr without CS0029/CS0117.
        if (hasCompMetadata && !compDesc.HasUnstyledParameter && compDesc.StyleTargetKey is null)
        {
            return false;
        }

        if (attr.ValueKind == RazorAttributeValueKind.Expression && !string.IsNullOrWhiteSpace(attr.Value))
        {
            AppendIndent(indent);
            _sb.Append("bool __un")
                .Append((++_tempCounter).ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Append(" = (");
            AppendMapped(attr.Value, attr.ValueSpan);
            _sb.AppendLine(");");
        }

        _ = tagName;
        return true;
    }
}
