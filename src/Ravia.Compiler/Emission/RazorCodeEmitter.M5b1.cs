using System.Globalization;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private static bool TryMapM5b1EventAttribute(string attrName, out string? eventKind)
    {
        eventKind = attrName switch
        {
            "OnKeyUp" => "KeyUp",
            "OnPinchStart" => "PinchStart",
            "OnPinchUpdate" => "PinchUpdate",
            "OnPinchEnd" => "PinchEnd",
            "OnPanStart" => "PanStart",
            "OnPanUpdate" => "PanUpdate",
            "OnPanEnd" => "PanEnd",
            "OnSecondaryPanStart" => "SecondaryPanStart",
            "OnSecondaryPanUpdate" => "SecondaryPanUpdate",
            "OnSecondaryPanEnd" => "SecondaryPanEnd",
            "OnDoubleTap" => "DoubleTap",
            "OnLongPress" => "LongPress",
            "OnDragStart" => "DragStart",
            "OnDragEnd" => "DragEnd",
            "OnDragLeave" => "DragLeave",
            "OnWheel" => "Wheel",
            _ => null,
        };
        return eventKind is not null;
    }

    private bool TryParseGestureEagerAttribute(RazorAttributeNode attr, string tagName, ref string? gestureEagerExpr)
    {
        if (!string.Equals(attr.Name, "GestureEager", StringComparison.Ordinal))
        {
            return false;
        }

        if (attr.ValueKind == RazorAttributeValueKind.Expression)
        {
            gestureEagerExpr = $"(bool)({attr.Value})";
            return true;
        }

        string trimmed = attr.Value.Trim();
        if (string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase))
        {
            gestureEagerExpr = "true";
            return true;
        }

        if (string.Equals(trimmed, "false", StringComparison.OrdinalIgnoreCase))
        {
            gestureEagerExpr = "false";
            return true;
        }

        _diagnostics.Add(new RazorDiagnosticInfo(
            "RAV004",
            attr.Span,
            $"Invalid 'GestureEager' value '{attr.Value}' on '<{tagName}>'; expected 'true', 'false', or '@boolExpr'."));
        return true;
    }

    private static bool HasAnyGestureEvent(List<BoundEvent> boundEvents)
    {
        for (int i = 0; i < boundEvents.Count; i++)
        {
            switch (boundEvents[i].EventKind)
            {
                case "PinchStart":
                case "PinchUpdate":
                case "PinchEnd":
                case "PanStart":
                case "PanUpdate":
                case "PanEnd":
                case "SecondaryPanStart":
                case "SecondaryPanUpdate":
                case "SecondaryPanEnd":
                case "DoubleTap":
                case "LongPress":
                    return true;
            }
        }

        return false;
    }

    private void EmitGestureRegistrationIfNeeded(
        List<BoundEvent> boundEvents,
        string? gestureEagerExpr,
        string? nodeVar,
        string keyArg,
        ushort eventSlotId,
        int indent)
    {
        if (nodeVar is null || eventSlotId == 0)
        {
            return;
        }

        bool hasPinch = false;
        bool hasPan = false;
        bool hasDoubleTap = false;
        bool hasLongPress = false;
        bool hasSecondaryPan = false;
        for (int i = 0; i < boundEvents.Count; i++)
        {
            switch (boundEvents[i].EventKind)
            {
                case "PinchStart":
                case "PinchUpdate":
                case "PinchEnd":
                    hasPinch = true;
                    break;
                case "PanStart":
                case "PanUpdate":
                case "PanEnd":
                    hasPan = true;
                    break;
                case "DoubleTap":
                    hasDoubleTap = true;
                    break;
                case "LongPress":
                    hasLongPress = true;
                    break;
                case "SecondaryPanStart":
                case "SecondaryPanUpdate":
                case "SecondaryPanEnd":
                    hasSecondaryPan = true;
                    break;
            }
        }

        if (!hasPinch && !hasPan && !hasDoubleTap && !hasLongPress && !hasSecondaryPan)
        {
            return;
        }

        var parts = new List<string>(6);
        if (hasPinch) parts.Add("global::Ravia.GestureCapabilities.Pinch");
        if (hasPan) parts.Add("global::Ravia.GestureCapabilities.Pan");
        if (hasDoubleTap) parts.Add("global::Ravia.GestureCapabilities.DoubleTap");
        if (hasLongPress) parts.Add("global::Ravia.GestureCapabilities.LongPress");
        if (hasSecondaryPan) parts.Add("global::Ravia.GestureCapabilities.SecondaryPan");
        string baseCaps = string.Join(" | ", parts);

        string capsExpr = baseCaps;
        if (hasPan && gestureEagerExpr is not null)
        {
            if (string.Equals(gestureEagerExpr, "true", StringComparison.Ordinal))
            {
                capsExpr = baseCaps + " | global::Ravia.GestureCapabilities.PanEager";
            }
            else if (!string.Equals(gestureEagerExpr, "false", StringComparison.Ordinal))
            {
                capsExpr = $"({baseCaps}) | (({gestureEagerExpr}) ? global::Ravia.GestureCapabilities.PanEager : global::Ravia.GestureCapabilities.None)";
            }
        }

        AppendIndent(indent);
        _renderBody.Append("b.RegisterGestureTarget(selfId.Value, ").Append(keyArg)
            .Append(", ").Append(nodeVar)
            .Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture))
            .Append(", ").Append(capsExpr).AppendLine(");");
    }

    private void EmitCanvas(RazorElementNode el, int indent)
    {
        ParsedClassAttribute? parsedClass = null;
        string? dynamicStyleExpr = null;
        SourceSpan dynamicStyleSpan = default;
        string? explicitKeyExpr = null;
        string? ariaLabelExpr = null;
        string? testIdExpr = null;
        string? heroKeyExpr = null;
        string? gestureEagerExpr = null;
        string? onPaintMethod = null;
        SourceSpan onPaintSpan = default;
        PrimitiveStyleSelectorAttrs selectors = default;
        var boundEvents = new List<BoundEvent>();

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "Class", StringComparison.Ordinal))
            {
                parsedClass = ParseClassAttr(attr);
            }
            else if (TryParsePrimitiveStyleSelectorAttr(attr, "Canvas", ref selectors))
            {
            }
            else if (TryParseDynamicStyleAttribute(attr, "Canvas", ref dynamicStyleExpr, ref dynamicStyleSpan))
            {
            }
            else if (string.Equals(attr.Name, "@key", StringComparison.Ordinal))
            {
                explicitKeyExpr = attr.Value;
            }
            else if (TryParseNodeMetadataAttribute(attr, ref ariaLabelExpr, ref testIdExpr))
            {
            }
            else if (TryParseHeroKeyAttribute(attr, ref heroKeyExpr))
            {
            }
            else if (TryParseGestureEagerAttribute(attr, "Canvas", ref gestureEagerExpr))
            {
            }
            else if (string.Equals(attr.Name, "OnPaint", StringComparison.Ordinal))
            {
                string raw = attr.Value.Trim();
                if (raw.IndexOf("=>", StringComparison.Ordinal) >= 0)
                {
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV004",
                        attr.Span,
                        "'<Canvas OnPaint=\"...\">' does not support inline lambdas because 'CanvasDrawContext' is a zero-GC ref struct; pass a method group name (e.g., OnPaint=\"PaintCanvas\")."));
                }
                else if (IsValidMethodPath(raw))
                {
                    if (RazorLexer.ContainsForbiddenJsInterop(raw, out string jsTok, out _, out _))
                    {
                        _diagnostics.Add(new RazorDiagnosticInfo("RAV002", attr.Span, jsTok));
                    }
                    else
                    {
                        onPaintMethod = raw;
                        onPaintSpan = attr.Span;
                    }
                }
                else
                {
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV004",
                        attr.Span,
                        $"Invalid 'OnPaint' handler '{attr.Value}' on '<Canvas>'; expected a method name taking '(ref CanvasDrawContext ctx, float width, float height)'."));
                }
            }
            else if (TryBindEventAttribute(attr, boundEvents))
            {
            }
            else
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV004",
                    attr.Span,
                    $"Unsupported attribute '{attr.Name}' on Ravia primitive '<Canvas>'."));
            }
        }

        if (onPaintMethod is null)
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV004",
                el.Span,
                "Missing required 'OnPaint' method attribute on '<Canvas>'."));
            return;
        }

        parsedClass ??= new ParsedClassAttribute(new CompiledStyleSpec());
        FinalizePrimitiveStyleSelectors("Canvas", parsedClass, ref selectors);
        bool usesStyleProvider = selectors.UsesStyleProvider;
        int styleId = _styleCounter++;
        string stylePrefix = "Style_N" + styleId.ToString(CultureInfo.InvariantCulture);
        uint baseKey = ++_keyCounter;
        string stableKeyExpr = BuildStableKeyExpression(baseKey, explicitKeyExpr);
        ushort eventSlotId = RegisterBoundEvents(boundEvents, el.Span);
        string interactionFlagsExpr = ComputeInteractionFlagsExpr(
            isButton: false,
            boundEvents,
            parsedClass,
            forceHoverable: selectors.EffectiveTargetHoverOrActive,
            forceFocusable: selectors.EffectiveTargetFocus);

        AppendIndent(indent);
        _renderBody.AppendLine("{");
        int innerIndent = indent + 4;

        string keyVar = "__k" + styleId.ToString(CultureInfo.InvariantCulture);
        AppendIndent(innerIndent);
        _renderBody.Append("uint ").Append(keyVar).Append(" = ").Append(stableKeyExpr).AppendLine(";");
        EmitElementDiagnostics(el, baseKey, explicitKeyExpr, keyVar, innerIndent);

        string styleVar = "__s" + styleId.ToString(CultureInfo.InvariantCulture);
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
            dynamicStyleSpan: dynamicStyleSpan,
            selectors: selectors);
        EmitEventBindingsIfNeeded(eventSlotId, keyVar, boundEvents, innerIndent);

        string idStr = styleId.ToString(CultureInfo.InvariantCulture);
        string ctxVar = "__ctx" + idStr;
        string nodeVar = "__n" + idStr;
        string wVar = "__cw" + idStr;
        string hVar = "__ch" + idStr;

        AppendLineDirective(_renderBody, el.Span);
        AppendIndent(innerIndent);
        _renderBody.Append("var ").Append(ctxVar)
            .Append(" = b.BeginCanvas(").Append(styleArg)
            .Append(", out uint ").Append(nodeVar)
            .Append(", out float ").Append(wVar)
            .Append(", out float ").Append(hVar)
            .Append(", selfId.Value, ").Append(keyVar)
            .Append(", ").Append(interactionFlagsExpr)
            .Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture))
            .AppendLine(");");
        AppendLineHidden(_renderBody);

        AppendIndent(innerIndent);
        _renderBody.Append("if (").Append(nodeVar).AppendLine(" != global::Ravia.ElementNode.NoneIndex)");
        AppendIndent(innerIndent);
        _renderBody.AppendLine("{");
        AppendLineDirective(_renderBody, onPaintSpan);
        AppendIndent(innerIndent + 4);
        string paintCallArgs = EventHandlerSignatureTable.ResolveCanvasPaintCallArgs(
            _doc.Namespace,
            _doc.ComponentName,
            onPaintMethod,
            _localMethods,
            _partialMethods,
            ctxVar,
            wVar,
            hVar,
            _doc.TypeParams.Length);
        _renderBody.Append(onPaintMethod).Append(paintCallArgs).AppendLine(";");
        AppendLineHidden(_renderBody);
        AppendIndent(innerIndent + 4);
        _renderBody.Append("b.CommitCanvasCommands(").Append(nodeVar).Append(", ").Append(ctxVar).AppendLine(");");
        AppendIndent(innerIndent);
        _renderBody.AppendLine("}");

        EmitSetAccessibilityLabelIfNeeded(ariaLabelExpr, nodeVar, keyVar, innerIndent, testIdExpr);
        EmitNodeVisualsAttachmentIfNeeded(styleId, parsedClass, dynamicStyleExpr, keyVar, nodeVar, innerIndent, heroKeyExpr, usesStyleProvider: usesStyleProvider);
        EmitGestureRegistrationIfNeeded(boundEvents, gestureEagerExpr, nodeVar, keyVar, eventSlotId, innerIndent);

        if (!el.Children.IsEmpty)
        {
            KeyScopeFrame? shadowed = explicitKeyExpr is not null ? PushExplicitKeyScope(keyVar) : null;
            bool pushedTextScope = PushTextStyleScope(stylePrefix, styleVar, parsedClass, hasDynamicStyle: dynamicStyleExpr is not null, usesStyleProvider: usesStyleProvider);
            bool pushedNodeExtScope = PushNodeExtScope(styleId, parsedClass, dynamicStyleExpr, innerIndent, usesStyleProvider: usesStyleProvider);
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
        _renderBody.AppendLine("b.EndCanvas();");
        AppendIndent(indent);
        _renderBody.AppendLine("}");
    }

    private void EmitShortcutScope(RazorElementNode el, int indent)
    {
        ParsedClassAttribute? parsedClass = null;
        string? dynamicStyleExpr = null;
        SourceSpan dynamicStyleSpan = default;
        string? explicitKeyExpr = null;
        string? ariaLabelExpr = null;
        string? testIdExpr = null;
        string? shortcutsExpr = null;
        string activeExpr = "true";
        var boundEvents = new List<BoundEvent>();

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "Class", StringComparison.Ordinal))
            {
                parsedClass = ParseClassAttr(attr);
            }
            else if (TryParseDynamicStyleAttribute(attr, "ShortcutScope", ref dynamicStyleExpr, ref dynamicStyleSpan))
            {
            }
            else if (string.Equals(attr.Name, "@key", StringComparison.Ordinal))
            {
                explicitKeyExpr = attr.Value;
            }
            else if (TryParseNodeMetadataAttribute(attr, ref ariaLabelExpr, ref testIdExpr))
            {
            }
            else if (string.Equals(attr.Name, "Bindings", StringComparison.Ordinal))
            {
                if (attr.ValueKind != RazorAttributeValueKind.Expression)
                {
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV004",
                        attr.Span,
                        "'Bindings' attribute on '<ShortcutScope>' must be a C# expression implementing 'IShortcutHandler' (e.g., Bindings=\"@_shortcuts\")."));
                }
                else
                {
                    shortcutsExpr = $"(global::Ravia.IShortcutHandler?)({attr.Value})";
                }
            }
            else if (string.Equals(attr.Name, "Active", StringComparison.Ordinal))
            {
                if (attr.ValueKind == RazorAttributeValueKind.Expression)
                {
                    activeExpr = $"(bool)({attr.Value})";
                }
                else if (string.Equals(attr.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase))
                {
                    activeExpr = "true";
                }
                else if (string.Equals(attr.Value.Trim(), "false", StringComparison.OrdinalIgnoreCase))
                {
                    activeExpr = "false";
                }
                else
                {
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV004",
                        attr.Span,
                        $"Invalid 'Active' value '{attr.Value}' on '<ShortcutScope>'; expected 'true', 'false', or '@boolExpr'."));
                }
            }
            else if (TryBindEventAttribute(attr, boundEvents))
            {
            }
            else
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV004",
                    attr.Span,
                    $"Unsupported attribute '{attr.Name}' on Ravia primitive '<ShortcutScope>'."));
            }
        }

        if (shortcutsExpr is null)
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV004",
                el.Span,
                "Missing required 'Bindings' attribute on '<ShortcutScope>'."));
            return;
        }

        parsedClass ??= new ParsedClassAttribute(new CompiledStyleSpec());
        int styleId = _styleCounter++;
        string stylePrefix = "Style_N" + styleId.ToString(CultureInfo.InvariantCulture);
        uint baseKey = ++_keyCounter;
        string stableKeyExpr = BuildStableKeyExpression(baseKey, explicitKeyExpr);
        ushort eventSlotId = RegisterBoundEvents(boundEvents, el.Span);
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
            .Append(" = b.BeginShortcutScope(").Append(styleArg)
            .Append(", ").Append(shortcutsExpr)
            .Append(", ").Append(activeExpr)
            .Append(", selfId.Value, ").Append(keyVar)
            .Append(", ").Append(interactionFlagsExpr)
            .Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture))
            .AppendLine(");");
        AppendLineHidden(_renderBody);

        EmitSetAccessibilityLabelIfNeeded(ariaLabelExpr, nodeVar, keyVar, innerIndent, testIdExpr);
        EmitNodeVisualsAttachmentIfNeeded(styleId, parsedClass, dynamicStyleExpr, keyVar, nodeVar, innerIndent);
        EmitGestureRegistrationIfNeeded(boundEvents, gestureEagerExpr: null, nodeVar, keyVar, eventSlotId, innerIndent);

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
        _renderBody.AppendLine("b.EndShortcutScope();");
        AppendIndent(indent);
        _renderBody.AppendLine("}");
    }
}
