using System.Globalization;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private bool TryParseAriaLabelAttribute(RazorAttributeNode attr, ref string? ariaLabelExpr)
    {
        if (!string.Equals(attr.Name, "AriaLabel", StringComparison.Ordinal))
        {
            return false;
        }

        ariaLabelExpr = ParseStringAccessibilityAttr(attr);
        return true;
    }

    private string? ParseStringAccessibilityAttr(RazorAttributeNode attr)
    {
        if (attr.ValueKind == RazorAttributeValueKind.Expression)
        {
            string trimmed = attr.Value.Trim();
            if (trimmed.Length == 0)
            {
                return null;
            }

            if (RazorLexer.ContainsForbiddenJsInterop(trimmed, out string jsToken, out _, out _))
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV002", attr.Span, jsToken));
                return null;
            }

            return "(" + trimmed + ")";
        }

        if (attr.Value.Length == 0)
        {
            return null;
        }

        return "\"" + EscapeCSharpString(attr.Value) + "\"";
    }

    private string? EmitAccessibilityCapturePrefix(string? ariaLabelExpr, int styleId)
    {
        if (ariaLabelExpr is null)
        {
            return null;
        }

        string nodeVar = "__a11y" + styleId.ToString(CultureInfo.InvariantCulture);
        _renderBody.Append("uint ").Append(nodeVar).Append(" = ");
        return nodeVar;
    }

    private void EmitSetAccessibilityLabelIfNeeded(
        string? ariaLabelExpr,
        string? nodeVar,
        string keyArg,
        int indent)
    {
        if (ariaLabelExpr is null || nodeVar is null)
        {
            return;
        }

        AppendIndent(indent);
        _renderBody.Append("b.SetAccessibilityLabel(").Append(nodeVar)
            .Append(", selfId.Value, ").Append(keyArg)
            .Append(", ").Append(ariaLabelExpr).AppendLine(");");
    }
}
