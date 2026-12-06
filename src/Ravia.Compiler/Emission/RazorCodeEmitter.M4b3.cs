using System.Globalization;
using System.Text;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private static readonly HashSet<string> ValidAutofillMembers = new(StringComparer.Ordinal)
    {
        "None",
        "OneTimeCode",
        "Email",
        "Password",
        "NewPassword",
        "Username",
        "Phone",
        "Name",
        "PostalCode",
        "StreetAddress",
        "Url",
    };

    private void EmitClassAttributes(StringBuilder sb)
    {
        if (_doc.Attributes.IsEmpty)
        {
            return;
        }

        for (int i = 0; i < _doc.Attributes.Length; i++)
        {
            RazorAttributeDirective attr = _doc.Attributes[i];
            if (string.IsNullOrWhiteSpace(attr.AttributeList))
            {
                continue;
            }

            AppendLineDirective(sb, attr.Span);
            sb.AppendLine(attr.AttributeList);
        }

        AppendLineHidden(sb);
    }

    private void EmitClassDeclarationHeader(StringBuilder sb)
    {
        bool hasCustomBase = _hasSelfDescriptor && _selfDescriptor.HasCustomBaseClass;
        sb.Append("public partial class ").Append(_doc.ComponentName);

        bool emittedColon = false;
        if (!hasCustomBase)
        {
            sb.Append(" : global::Ravia.RaviaComponent");
            emittedColon = true;
        }

        if (!_doc.Implements.IsEmpty)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < _doc.Implements.Length; i++)
            {
                string iface = _doc.Implements[i].InterfaceName;
                if (string.IsNullOrWhiteSpace(iface) || !seen.Add(iface))
                {
                    continue;
                }

                sb.Append(emittedColon ? ", " : " : ");
                sb.Append(iface);
                emittedColon = true;
            }
        }

        sb.AppendLine();
    }

    private void EmitAcceptsContextMenuIfNeeded(StringBuilder sb)
    {
        if (_eventCases.Count == 0)
        {
            return;
        }

        List<ushort>? slots = null;
        for (int i = 0; i < _eventCases.Count; i++)
        {
            EventDispatchCase c = _eventCases[i];
            if (!string.Equals(c.EventKind, "ContextMenu", StringComparison.Ordinal))
            {
                continue;
            }

            slots ??= new List<ushort>(4);
            if (!slots.Contains(c.SlotId))
            {
                slots.Add(c.SlotId);
            }
        }

        if (slots is null || slots.Count == 0)
        {
            return;
        }

        sb.AppendLine();
        AppendLineHidden(sb);
        sb.AppendLine("    /// <inheritdoc />");
        sb.Append("    public override bool AcceptsContextMenu(int slotId) => slotId is ");
        for (int i = 0; i < slots.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(" or ");
            }

            sb.Append(slots[i].ToString(CultureInfo.InvariantCulture));
        }

        sb.AppendLine(";");
    }

    private void EmitAcceptsWheelIfNeeded(StringBuilder sb)
    {
        if (_eventCases.Count == 0)
        {
            return;
        }

        List<ushort>? slots = null;
        for (int i = 0; i < _eventCases.Count; i++)
        {
            EventDispatchCase c = _eventCases[i];
            if (!string.Equals(c.EventKind, "Wheel", StringComparison.Ordinal))
            {
                continue;
            }

            slots ??= new List<ushort>(4);
            if (!slots.Contains(c.SlotId))
            {
                slots.Add(c.SlotId);
            }
        }

        if (slots is null || slots.Count == 0)
        {
            return;
        }

        sb.AppendLine();
        AppendLineHidden(sb);
        sb.AppendLine("    /// <inheritdoc />");
        sb.Append("    public override bool AcceptsWheel(int slotId) => slotId is ");
        for (int i = 0; i < slots.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(" or ");
            }

            sb.Append(slots[i].ToString(CultureInfo.InvariantCulture));
        }

        sb.AppendLine(";");
    }

    private string? ParseAutofillAttr(RazorAttributeNode attr)
    {
        if (attr.ValueKind == RazorAttributeValueKind.Expression)
        {
            string expr = attr.Value.Trim();
            if (expr.Length == 0)
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV004", attr.Span, "'Autofill' expression on '<TextInput>' cannot be empty."));
                return null;
            }

            if (RazorLexer.ContainsForbiddenJsInterop(expr, out string jsToken, out _, out _))
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV002", attr.Span, jsToken));
                return null;
            }

            return expr;
        }

        string trimmed = attr.Value.Trim();
        if (trimmed.StartsWith("global::Ravia.AutofillContentType.", StringComparison.Ordinal))
        {
            trimmed = trimmed.Substring("global::Ravia.AutofillContentType.".Length);
        }
        else if (trimmed.StartsWith("Ravia.AutofillContentType.", StringComparison.Ordinal))
        {
            trimmed = trimmed.Substring("Ravia.AutofillContentType.".Length);
        }
        else if (trimmed.StartsWith("AutofillContentType.", StringComparison.Ordinal))
        {
            trimmed = trimmed.Substring("AutofillContentType.".Length);
        }

        if (!ValidAutofillMembers.Contains(trimmed))
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV004",
                attr.Span,
                $"Invalid 'Autofill' value '{attr.Value}' on '<TextInput>' (expected an AutofillContentType member such as 'OneTimeCode', 'Email', 'Password', or 'Username')."));
            return null;
        }

        return string.Equals(trimmed, "None", StringComparison.Ordinal)
            ? null
            : "global::Ravia.AutofillContentType." + trimmed;
    }
}
