using System.Globalization;
using System.Text;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private readonly List<DropDispatchCase> _dropEventCases = new();

    private readonly struct DropDispatchCase
    {
        public readonly ushort SlotId;
        public readonly string EventKind;
        public readonly string PayloadType;
        public readonly string HandlerName;
        public readonly bool IsCanAccept;
        public readonly SourceSpan Span;

        public DropDispatchCase(
            ushort slotId,
            string eventKind,
            string payloadType,
            string handlerName,
            bool isCanAccept,
            SourceSpan span)
        {
            SlotId = slotId;
            EventKind = eventKind;
            PayloadType = payloadType;
            HandlerName = handlerName;
            IsCanAccept = isCanAccept;
            Span = span;
        }
    }

    private void EmitDropEventCases(StringBuilder sb)
    {
        for (int i = 0; i < _dropEventCases.Count; i++)
        {
            DropDispatchCase c = _dropEventCases[i];
            sb.Append("            case ").Append(c.SlotId.ToString(CultureInfo.InvariantCulture))
                .Append(" when e.Kind == global::Ravia.UiEventKind.").Append(c.EventKind).AppendLine(":");
            sb.AppendLine("            {");
            sb.Append("                if (TryGetActiveDragPayload<").Append(c.PayloadType).AppendLine(">(out var __dp))");
            sb.AppendLine("                {");
            string callArgs = EventHandlerSignatureTable.ResolveDropCallArgs(
                c.HandlerName,
                "__dp",
                "__da",
                _doc.Namespace,
                _doc.ComponentName,
                _partialMethods,
                _localMethods,
                out bool usesArgs,
                _doc.TypeParams.Length);
            if (usesArgs)
            {
                sb.AppendLine("                    var __da = CurrentDropArgs;");
            }

            AppendLineDirective(sb, c.Span);
            if (c.IsCanAccept)
            {
                sb.Append("                    SetDragCanAcceptResult(").Append(c.HandlerName).Append(callArgs).AppendLine(");");
            }
            else
            {
                sb.Append("                    ").Append(c.HandlerName).Append(callArgs).AppendLine(";");
            }

            AppendLineHidden(sb);
            sb.AppendLine("                }");
            sb.AppendLine("                break;");
            sb.AppendLine("            }");
        }
    }

    private void EmitStandaloneFeedbackDiagnostic(RazorElementNode el)
    {
        _diagnostics.Add(new RazorDiagnosticInfo(
            "RAV004",
            el.Span,
            "'<Feedback>' may only appear as a direct child inside '<Draggable>'."));
    }

    private void EmitDraggable(RazorElementNode el, int indent)
    {
        ParsedClassAttribute? parsedClass = null;
        string? dynamicStyleExpr = null;
        SourceSpan dynamicStyleSpan = default;
        string? explicitKeyExpr = null;
        string? ariaLabelExpr = null;
        string? testIdExpr = null;
        string? dataExpr = null;
        string triggerExpr = "global::Ravia.DragTrigger.PointerMove";
        var boundEvents = new List<BoundEvent>();

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "Class", StringComparison.Ordinal))
            {
                parsedClass = TailwindParser.ParseClassAttribute(attr.Value, attr.ValueSpan.Length > 0 ? attr.ValueSpan : attr.Span, _diagnostics, _customTheme);
            }
            else if (TryParseDynamicStyleAttribute(attr, "Draggable", ref dynamicStyleExpr, ref dynamicStyleSpan))
            {
            }
            else if (string.Equals(attr.Name, "@key", StringComparison.Ordinal))
            {
                explicitKeyExpr = attr.Value;
            }
            else if (TryParseNodeMetadataAttribute(attr, ref ariaLabelExpr, ref testIdExpr))
            {
            }
            else if (string.Equals(attr.Name, "Payload", StringComparison.Ordinal))
            {
                dataExpr = attr.ValueKind == RazorAttributeValueKind.Expression
                    ? attr.Value
                    : "\"" + EscapeCSharpString(attr.Value) + "\"";
            }
            else if (string.Equals(attr.Name, "Trigger", StringComparison.Ordinal))
            {
                if (attr.ValueKind == RazorAttributeValueKind.Expression)
                {
                    triggerExpr = $"(global::Ravia.DragTrigger)({attr.Value})";
                }
                else
                {
                    string raw = attr.Value.Trim();
                    if (string.Equals(raw, "PointerMove", StringComparison.OrdinalIgnoreCase))
                    {
                        triggerExpr = "global::Ravia.DragTrigger.PointerMove";
                    }
                    else if (string.Equals(raw, "LongPress", StringComparison.OrdinalIgnoreCase))
                    {
                        triggerExpr = "global::Ravia.DragTrigger.LongPress";
                    }
                    else
                    {
                        _diagnostics.Add(new RazorDiagnosticInfo(
                            "RAV004",
                            attr.Span,
                            $"Invalid 'Trigger' value '{attr.Value}' on '<Draggable>'; expected 'PointerMove', 'LongPress', or '@DragTriggerExpr'."));
                    }
                }
            }
            else if (IsGestureEventAttributeName(attr.Name))
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV004",
                    attr.Span,
                    $"Gesture event '{attr.Name}' is not supported directly on '<Draggable>'; attach gesture handlers on a child or ancestor container."));
            }
            else if (TryBindEventAttribute(attr, boundEvents))
            {
            }
            else
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV004",
                    attr.Span,
                    $"Unsupported attribute '{attr.Name}' on Ravia primitive '<Draggable>'."));
            }
        }

        if (string.IsNullOrWhiteSpace(dataExpr))
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV004",
                el.Span,
                "Missing required 'Payload' attribute on '<Draggable>'."));
            return;
        }

        RazorElementNode? feedbackChild = null;
        var bodyChildren = new List<RazorNode>(el.Children.Length);
        for (int i = 0; i < el.Children.Length; i++)
        {
            if (el.Children[i] is RazorElementNode childEl && string.Equals(childEl.TagName, "Feedback", StringComparison.Ordinal))
            {
                if (feedbackChild is not null)
                {
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV004",
                        childEl.Span,
                        "'<Draggable>' may contain at most one '<Feedback>' child element."));
                }
                else
                {
                    feedbackChild = childEl;
                }
            }
            else
            {
                bodyChildren.Add(el.Children[i]);
            }
        }

        parsedClass ??= new ParsedClassAttribute(new CompiledStyleSpec());
        int styleId = _styleCounter++;
        string stylePrefix = "Style_N" + styleId.ToString(CultureInfo.InvariantCulture);
        uint baseKey = ++_keyCounter;
        string stableKeyExpr = BuildStableKeyExpression(baseKey, explicitKeyExpr);
        ushort eventSlotId = RegisterBoundEvents(boundEvents, el.Span);
        if (_emitWeb && eventSlotId != 0)
        {
            RecordWebEventBinding(el, eventSlotId, boundEvents);
        }

        string interactionFlagsExpr = ComputeInteractionFlagsExpr(isButton: false, boundEvents, parsedClass);

        AppendIndent(indent);
        _renderBody.AppendLine("{");
        int innerIndent = indent + 4;

        string idStr = styleId.ToString(CultureInfo.InvariantCulture);
        string keyVar = "__k" + idStr;
        string dataVar = "__dragData" + idStr;
        string nodeVar = "__n" + idStr;

        AppendIndent(innerIndent);
        _renderBody.Append("uint ").Append(keyVar).Append(" = ").Append(stableKeyExpr).AppendLine(";");
        EmitElementDiagnostics(el, baseKey, explicitKeyExpr, keyVar, innerIndent);

        string styleVar = "__s" + idStr;
        string styleArg = EmitStyleResolution(
            styleId,
            stylePrefix,
            parsedClass,
            isButton: false,
            isContainer: true,
            isText: false,
            dynamicStyleExpr is not null,
            keyArg: keyVar,
            indent: innerIndent,
            dynamicStyleExpr: dynamicStyleExpr,
            dynamicStyleSpan: dynamicStyleSpan);
        EmitEventBindingsIfNeeded(eventSlotId, keyVar, boundEvents, innerIndent);

        AppendIndent(innerIndent);
        _renderBody.Append("var ").Append(dataVar).Append(" = ").Append(dataExpr).AppendLine(";");
        AppendLineDirective(_renderBody, el.Span);
        AppendIndent(innerIndent);
        _renderBody.Append("uint ").Append(nodeVar)
            .Append(" = b.BeginDraggable(").Append(styleArg)
            .Append(", in ").Append(dataVar)
            .Append(", ").Append(triggerExpr)
            .Append(", selfId.Value, ").Append(keyVar)
            .Append(", ").Append(interactionFlagsExpr)
            .Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture))
            .AppendLine(");");
        AppendLineHidden(_renderBody);

        EmitSetAccessibilityLabelIfNeeded(ariaLabelExpr, nodeVar, keyVar, innerIndent, testIdExpr);
        EmitNodeVisualsAttachmentIfNeeded(styleId, parsedClass, dynamicStyleExpr, keyVar, nodeVar, innerIndent);

        KeyScopeFrame? shadowed = explicitKeyExpr is not null ? PushExplicitKeyScope(keyVar) : null;
        bool pushedTextScope = PushTextStyleScope(stylePrefix, styleVar, parsedClass, hasDynamicStyle: dynamicStyleExpr is not null);
        bool pushedNodeExtScope = PushNodeExtScope(styleId, parsedClass, dynamicStyleExpr, innerIndent);
        _enclosingElementKeys.Add(keyVar);
        if (bodyChildren.Count > 0)
        {
            EmitNodeList(EquatableArray<RazorNode>.FromList(bodyChildren), innerIndent);
        }

        if (feedbackChild is not null && !feedbackChild.Children.IsEmpty)
        {
            string ghostKeyVar = "__dragGhostKey" + idStr;
            string suppressVar = "__dragSuppress" + idStr;
            AppendIndent(innerIndent);
            _renderBody.Append("if (b.IsActiveDragSource(selfId.Value, ").Append(keyVar).AppendLine("))");
            AppendIndent(innerIndent);
            _renderBody.AppendLine("{");
            AppendIndent(innerIndent + 4);
            _renderBody.Append("uint ").Append(ghostKeyVar).Append(" = global::Ravia.RaviaKeys.Combine(")
                .Append(keyVar).AppendLine(", 0xD4A6F3EBu);");
            AppendIndent(innerIndent + 4);
            _renderBody.Append("using var ").Append(suppressVar).AppendLine(" = b.PushSuppressInteraction();");
            AppendIndent(innerIndent + 4);
            _renderBody.Append("_ = b.BeginDragFeedbackOverlay(selfId.Value, ").Append(ghostKeyVar).AppendLine(");");
            KeyScopeFrame? ghostScope = PushExplicitKeyScope(ghostKeyVar);
            EmitNodeList(feedbackChild.Children, innerIndent + 4);
            PopExplicitKeyScope(ghostScope);
            AppendIndent(innerIndent + 4);
            _renderBody.AppendLine("b.EndDragFeedbackOverlay();");
            AppendIndent(innerIndent);
            _renderBody.AppendLine("}");
        }
        else if (feedbackChild is null && bodyChildren.Count > 0)
        {
            string ghostKeyVar = "__dragGhostKey" + idStr;
            string suppressVar = "__dragSuppress" + idStr;
            AppendIndent(innerIndent);
            _renderBody.Append("if (b.IsActiveDragSource(selfId.Value, ").Append(keyVar).AppendLine("))");
            AppendIndent(innerIndent);
            _renderBody.AppendLine("{");
            AppendIndent(innerIndent + 4);
            _renderBody.Append("uint ").Append(ghostKeyVar).Append(" = global::Ravia.RaviaKeys.Combine(")
                .Append(keyVar).AppendLine(", 0xD4A6F3EBu);");
            AppendIndent(innerIndent + 4);
            _renderBody.Append("using var ").Append(suppressVar).AppendLine(" = b.PushSuppressInteraction();");
            AppendIndent(innerIndent + 4);
            _renderBody.Append("_ = b.BeginDragFeedbackOverlay(").Append(styleArg)
                .Append(", selfId.Value, ").Append(ghostKeyVar).AppendLine(");");
            KeyScopeFrame? ghostScope = PushExplicitKeyScope(ghostKeyVar);
            EmitNodeList(EquatableArray<RazorNode>.FromList(bodyChildren), innerIndent + 4);
            PopExplicitKeyScope(ghostScope);
            AppendIndent(innerIndent + 4);
            _renderBody.AppendLine("b.EndDragFeedbackOverlay();");
            AppendIndent(innerIndent);
            _renderBody.AppendLine("}");
        }

        _enclosingElementKeys.RemoveAt(_enclosingElementKeys.Count - 1);
        PopNodeExtScope(pushedNodeExtScope);
        if (pushedTextScope)
        {
            _textStyleScopes.RemoveAt(_textStyleScopes.Count - 1);
        }

        if (explicitKeyExpr is not null)
        {
            PopExplicitKeyScope(shadowed);
        }

        AppendIndent(innerIndent);
        _renderBody.AppendLine("b.EndDraggable();");
        AppendIndent(indent);
        _renderBody.AppendLine("}");
    }

    private void EmitDropTarget(RazorElementNode el, int indent)
    {
        ParsedClassAttribute? parsedClass = null;
        string? dynamicStyleExpr = null;
        SourceSpan dynamicStyleSpan = default;
        string? explicitKeyExpr = null;
        string? ariaLabelExpr = null;
        string? testIdExpr = null;
        string? payloadType = null;
        string? canAcceptMethod = null;
        SourceSpan canAcceptSpan = default;
        string? onDropMethod = null;
        SourceSpan onDropSpan = default;
        string? onDragEnterMethod = null;
        SourceSpan onDragEnterSpan = default;
        string? onDragOverMethod = null;
        SourceSpan onDragOverSpan = default;
        var boundEvents = new List<BoundEvent>();

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "Class", StringComparison.Ordinal))
            {
                parsedClass = TailwindParser.ParseClassAttribute(attr.Value, attr.ValueSpan.Length > 0 ? attr.ValueSpan : attr.Span, _diagnostics, _customTheme);
            }
            else if (TryParseDynamicStyleAttribute(attr, "DropTarget", ref dynamicStyleExpr, ref dynamicStyleSpan))
            {
            }
            else if (string.Equals(attr.Name, "@key", StringComparison.Ordinal))
            {
                explicitKeyExpr = attr.Value;
            }
            else if (TryParseNodeMetadataAttribute(attr, ref ariaLabelExpr, ref testIdExpr))
            {
            }
            else if (string.Equals(attr.Name, "TPayload", StringComparison.Ordinal))
            {
                string raw = attr.Value.Trim();
                if (raw.Length == 0 || RazorLexer.ContainsForbiddenJsInterop(raw, out _, out _, out _))
                {
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV004",
                        attr.Span,
                        $"Invalid 'TPayload' value '{attr.Value}' on '<DropTarget>'; expected a C# type name."));
                }
                else
                {
                    payloadType = raw;
                }
            }
            else if (string.Equals(attr.Name, "CanAccept", StringComparison.Ordinal))
            {
                ParseDropHandlerAttribute(attr, "CanAccept", out canAcceptMethod, out canAcceptSpan);
            }
            else if (string.Equals(attr.Name, "OnDrop", StringComparison.Ordinal))
            {
                ParseDropHandlerAttribute(attr, "OnDrop", out onDropMethod, out onDropSpan);
            }
            else if (string.Equals(attr.Name, "OnDragEnter", StringComparison.Ordinal))
            {
                ParseDropHandlerAttribute(attr, "OnDragEnter", out onDragEnterMethod, out onDragEnterSpan);
            }
            else if (string.Equals(attr.Name, "OnDragOver", StringComparison.Ordinal))
            {
                ParseDropHandlerAttribute(attr, "OnDragOver", out onDragOverMethod, out onDragOverSpan);
            }
            else if (IsGestureEventAttributeName(attr.Name))
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV004",
                    attr.Span,
                    $"Gesture event '{attr.Name}' is not supported directly on '<DropTarget>'; attach gesture handlers on a child or ancestor container."));
            }
            else if (TryBindEventAttribute(attr, boundEvents))
            {
            }
            else
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV004",
                    attr.Span,
                    $"Unsupported attribute '{attr.Name}' on Ravia primitive '<DropTarget>'."));
            }
        }

        if (string.IsNullOrWhiteSpace(payloadType))
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV004",
                el.Span,
                "Missing required 'TPayload' attribute on '<DropTarget>' (e.g., TPayload=\"MyCard\")."));
            return;
        }

        parsedClass ??= new ParsedClassAttribute(new CompiledStyleSpec());
        int styleId = _styleCounter++;
        string stylePrefix = "Style_N" + styleId.ToString(CultureInfo.InvariantCulture);
        uint baseKey = ++_keyCounter;
        string stableKeyExpr = BuildStableKeyExpression(baseKey, explicitKeyExpr);

        bool hasDropHandlers = canAcceptMethod is not null || onDropMethod is not null ||
            onDragEnterMethod is not null || onDragOverMethod is not null;
        ushort eventSlotId = 0;
        if (boundEvents.Count > 0)
        {
            eventSlotId = RegisterBoundEvents(boundEvents, el.Span);
        }
        else if (hasDropHandlers)
        {
            if (_eventSlotCounter >= ushort.MaxValue)
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV003", el.Span, "Component exceeded maximum of 65,535 event handler slots."));
            }
            else
            {
                eventSlotId = (ushort)(++_eventSlotCounter);
            }
        }

        if (eventSlotId != 0)
        {
            if (_emitWeb)
            {
                RecordWebEventBinding(el, eventSlotId, boundEvents);
            }

            if (canAcceptMethod is not null)
            {
                _dropEventCases.Add(new DropDispatchCase(eventSlotId, "DragCanAccept", payloadType!, canAcceptMethod, isCanAccept: true, canAcceptSpan));
            }

            if (onDropMethod is not null)
            {
                _dropEventCases.Add(new DropDispatchCase(eventSlotId, "Drop", payloadType!, onDropMethod, isCanAccept: false, onDropSpan));
            }

            if (onDragEnterMethod is not null)
            {
                _dropEventCases.Add(new DropDispatchCase(eventSlotId, "DragEnter", payloadType!, onDragEnterMethod, isCanAccept: false, onDragEnterSpan));
            }

            if (onDragOverMethod is not null)
            {
                _dropEventCases.Add(new DropDispatchCase(eventSlotId, "DragOver", payloadType!, onDragOverMethod, isCanAccept: false, onDragOverSpan));
            }
        }

        string interactionFlagsExpr = ComputeInteractionFlagsExpr(isButton: false, boundEvents, parsedClass);

        AppendIndent(indent);
        _renderBody.AppendLine("{");
        int innerIndent = indent + 4;

        string idStr = styleId.ToString(CultureInfo.InvariantCulture);
        string keyVar = "__k" + idStr;
        string nodeVar = "__n" + idStr;

        AppendIndent(innerIndent);
        _renderBody.Append("uint ").Append(keyVar).Append(" = ").Append(stableKeyExpr).AppendLine(";");
        EmitElementDiagnostics(el, baseKey, explicitKeyExpr, keyVar, innerIndent);

        string styleVar = "__s" + idStr;
        string styleArg = EmitStyleResolution(
            styleId,
            stylePrefix,
            parsedClass,
            isButton: false,
            isContainer: true,
            isText: false,
            dynamicStyleExpr is not null,
            keyArg: keyVar,
            indent: innerIndent,
            dynamicStyleExpr: dynamicStyleExpr,
            dynamicStyleSpan: dynamicStyleSpan);
        EmitEventBindingsIfNeeded(eventSlotId, keyVar, boundEvents, innerIndent);

        AppendLineDirective(_renderBody, el.Span);
        AppendIndent(innerIndent);
        _renderBody.Append("uint ").Append(nodeVar)
            .Append(" = b.BeginDropTarget<").Append(payloadType).Append(">(").Append(styleArg)
            .Append(", hasCanAccept: ").Append(canAcceptMethod is not null ? "true" : "false")
            .Append(", selfId.Value, ").Append(keyVar)
            .Append(", ").Append(interactionFlagsExpr)
            .Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture))
            .AppendLine(");");
        AppendLineHidden(_renderBody);

        EmitSetAccessibilityLabelIfNeeded(ariaLabelExpr, nodeVar, keyVar, innerIndent, testIdExpr);
        EmitNodeVisualsAttachmentIfNeeded(styleId, parsedClass, dynamicStyleExpr, keyVar, nodeVar, innerIndent);

        if (!el.Children.IsEmpty)
        {
            KeyScopeFrame? shadowed = explicitKeyExpr is not null ? PushExplicitKeyScope(keyVar) : null;
            bool pushedTextScope = PushTextStyleScope(stylePrefix, styleVar, parsedClass, hasDynamicStyle: dynamicStyleExpr is not null);
            bool pushedNodeExtScope = PushNodeExtScope(styleId, parsedClass, dynamicStyleExpr, innerIndent);
            _enclosingElementKeys.Add(keyVar);
            EmitNodeList(el.Children, innerIndent);
            _enclosingElementKeys.RemoveAt(_enclosingElementKeys.Count - 1);
            PopNodeExtScope(pushedNodeExtScope);
            if (pushedTextScope)
            {
                _textStyleScopes.RemoveAt(_textStyleScopes.Count - 1);
            }

            if (explicitKeyExpr is not null)
            {
                PopExplicitKeyScope(shadowed);
            }
        }

        AppendIndent(innerIndent);
        _renderBody.AppendLine("b.EndDropTarget();");
        AppendIndent(indent);
        _renderBody.AppendLine("}");
    }

    private static bool IsGestureEventAttributeName(string name) => name is
        "OnPinchStart" or "OnPinchUpdate" or "OnPinchEnd" or
        "OnPanStart" or "OnPanUpdate" or "OnPanEnd" or
        "OnSecondaryPanStart" or "OnSecondaryPanUpdate" or "OnSecondaryPanEnd" or
        "OnDoubleTap" or "OnLongPress";

    private void ParseDropHandlerAttribute(
        RazorAttributeNode attr,
        string attrName,
        out string? methodName,
        out SourceSpan span)
    {
        methodName = null;
        span = attr.Span;
        string raw = attr.Value.Trim();
        if (raw.IndexOf("=>", StringComparison.Ordinal) >= 0)
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV004",
                attr.Span,
                $"'<DropTarget {attrName}=\"...\">' does not support inline lambdas (zero-GC dispatch); pass a method name (e.g., {attrName}=\"HandleDrop\")."));
            return;
        }

        if (!IsValidMethodPath(raw))
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV004",
                attr.Span,
                $"Invalid '{attrName}' handler '{attr.Value}' on '<DropTarget>'; expected a method name."));
            return;
        }

        if (RazorLexer.ContainsForbiddenJsInterop(raw, out string jsTok, out _, out _))
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV002", attr.Span, jsTok));
            return;
        }

        methodName = raw;
    }
}
