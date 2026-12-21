using System.Globalization;
using System.Text;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private const int MaxGeneratedEventSlot = 65534;

    private bool TryAllocateEventSlot(SourceSpan span, out ushort slotId)
    {
        if (_eventSlotCounter >= MaxGeneratedEventSlot)
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV003",
                span,
                "Component exceeded maximum of 65,534 event handler slots."));
            slotId = 0;
            return false;
        }

        slotId = (ushort)(++_eventSlotCounter);
        return true;
    }

    private void EmitDispatchEventIfNeeded(StringBuilder sb)
    {
        if (_eventCases.Count == 0 && _dropEventCases.Count == 0)
        {
            return;
        }

        sb.AppendLine();
        AppendLineHidden(sb);
        sb.AppendLine("    /// <inheritdoc />");
        sb.AppendLine("    public override void DispatchEvent(int slotId, in global::Ravia.UiEvent e)");
        sb.AppendLine("    {");
        sb.AppendLine("        switch (slotId)");
        sb.AppendLine("        {");
        sb.AppendLine("            case global::Ravia.ElementNode.SimpleEventSlot:");
        sb.AppendLine("                base.DispatchEvent(slotId, in e);");
        sb.AppendLine("                break;");
        for (int i = 0; i < _eventCases.Count; i++)
        {
            EventDispatchCase c = _eventCases[i];
            sb.Append("            case ").Append(c.SlotId.ToString(CultureInfo.InvariantCulture))
                .Append(" when e.Kind == global::Ravia.UiEventKind.").Append(c.EventKind).AppendLine(":");
            if (!string.IsNullOrEmpty(c.BindAssignExpr))
            {
                AppendLineDirective(sb, c.BindSpan);
                sb.Append("                ").Append(c.BindAssignExpr).AppendLine(" = GetInputText(in e);");
                sb.AppendLine("                StateHasChanged();");
                if (!string.IsNullOrEmpty(c.BindAfterExpr))
                {
                    AppendLineDirective(sb, c.BindAfterSpan.Length > 0 ? c.BindAfterSpan : c.BindSpan);
                    sb.Append("                ").Append(c.BindAfterExpr).AppendLine("();");
                }

                AppendLineHidden(sb);
            }

            if (c.IsKeyedLambda)
            {
                sb.AppendLine("                _ = InvokeKeyedEvent(slotId, in e);");
            }
            else if (c.IsContextCommand)
            {
                sb.AppendLine("                _ = InvokeContextCommand(slotId, in e);");
            }
            else if (!string.IsNullOrEmpty(c.HandlerName))
            {
                string callArgs = EventHandlerSignatureTable.ResolveCallArgs(
                    c.HandlerName,
                    c.PassEvent,
                    _doc.Namespace,
                    _doc.ComponentName,
                    _partialMethods,
                    _localMethods,
                    _doc.TypeParams.Length);
                AppendLineDirective(sb, c.Span);
                sb.Append("                ").Append(c.HandlerName).Append(callArgs).AppendLine(";");
                AppendLineHidden(sb);
            }

            sb.AppendLine("                break;");
        }

        EmitDropEventCases(sb);
        sb.AppendLine("        }");
        sb.AppendLine("    }");
    }
}
