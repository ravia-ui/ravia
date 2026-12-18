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
}
