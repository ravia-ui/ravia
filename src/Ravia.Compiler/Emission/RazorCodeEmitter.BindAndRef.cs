using System.Globalization;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private readonly List<(string TargetExpr, string FlagVar, SourceSpan Span)> _conditionalRefTrackers = new();
    private readonly Dictionary<string, string> _conditionalRefFlagByTarget = new(StringComparer.Ordinal);
    private int _conditionalDepth;
    private int _loopDepth;

    private readonly struct BoundEvent
    {
        public readonly string EventKind;
        public readonly string HandlerName;
        public readonly bool PassEvent;
        public readonly SourceSpan Span;
        public readonly bool IsKeyedLambda;
        public readonly string? KeyedArgExpr;
        public readonly string? KeyedThunkName;
        public readonly string? BindAssignExpr;
        public readonly string? BindAfterExpr;
        public readonly SourceSpan BindAfterSpan;

        public BoundEvent(
            string eventKind,
            string handlerName,
            bool passEvent,
            SourceSpan span = default,
            bool isKeyedLambda = false,
            string? keyedArgExpr = null,
            string? keyedThunkName = null,
            string? bindAssignExpr = null,
            string? bindAfterExpr = null,
            SourceSpan bindAfterSpan = default)
        {
            EventKind = eventKind;
            HandlerName = handlerName;
            PassEvent = passEvent;
            Span = span;
            IsKeyedLambda = isKeyedLambda;
            KeyedArgExpr = keyedArgExpr;
            KeyedThunkName = keyedThunkName;
            BindAssignExpr = bindAssignExpr;
            BindAfterExpr = bindAfterExpr;
            BindAfterSpan = bindAfterSpan;
        }
    }

    private readonly struct EventDispatchCase
    {
        public readonly ushort SlotId;
        public readonly string EventKind;
        public readonly string HandlerName;
        public readonly bool PassEvent;
        public readonly bool IsContextCommand;
        public readonly bool IsKeyedLambda;
        public readonly string? BindAssignExpr;
        public readonly SourceSpan Span;
        public readonly SourceSpan BindSpan;
        public readonly string? BindAfterExpr;
        public readonly SourceSpan BindAfterSpan;

        public EventDispatchCase(
            ushort slotId,
            string eventKind,
            string handlerName,
            bool passEvent,
            bool isContextCommand = false,
            bool isKeyedLambda = false,
            string? bindAssignExpr = null,
            SourceSpan span = default,
            SourceSpan bindSpan = default,
            string? bindAfterExpr = null,
            SourceSpan bindAfterSpan = default)
        {
            SlotId = slotId;
            EventKind = eventKind;
            HandlerName = handlerName;
            PassEvent = passEvent;
            IsContextCommand = isContextCommand;
            IsKeyedLambda = isKeyedLambda;
            BindAssignExpr = bindAssignExpr;
            Span = span;
            BindSpan = bindSpan;
            BindAfterExpr = bindAfterExpr;
            BindAfterSpan = bindAfterSpan;
        }
    }

    internal readonly struct BoundComponentBind
    {
        public readonly string PropName;
        public readonly BindableCallbackDescriptor Callback;
        public readonly string Expr;
        public readonly SourceSpan Span;
        public readonly string? AfterMethodPath;
        public readonly SourceSpan AfterSpan;

        public BoundComponentBind(
            string propName,
            BindableCallbackDescriptor callback,
            string expr,
            SourceSpan span,
            string? afterMethodPath = null,
            SourceSpan afterSpan = default)
        {
            PropName = propName;
            Callback = callback;
            Expr = expr;
            Span = span;
            AfterMethodPath = afterMethodPath;
            AfterSpan = afterSpan;
        }
    }

    private ushort RegisterBoundEvents(List<BoundEvent> boundEvents, SourceSpan span)
    {
        if (boundEvents.Count == 0)
        {
            return 0;
        }

        if (_eventSlotCounter >= ushort.MaxValue)
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV003", span, "Component exceeded maximum of 65,535 event handler slots."));
            return 0;
        }

        ushort eventSlotId = (ushort)(++_eventSlotCounter);

        // Merge any synthetic @bind assignment (plus @bind:after) with an explicit handler of the same EventKind into one switch case.
        BoundEvent? bindEvent = null;
        for (int i = 0; i < boundEvents.Count; i++)
        {
            if (boundEvents[i].BindAssignExpr is not null)
            {
                bindEvent = boundEvents[i];
                break;
            }
        }

        bool bindMerged = false;
        for (int i = 0; i < boundEvents.Count; i++)
        {
            BoundEvent ev = boundEvents[i];
            if (ev.BindAssignExpr is not null)
            {
                continue;
            }

            bool isContextCmd = !ev.IsKeyedLambda && IsContextCommandHandler(ev.HandlerName);
            string? mergedBindExpr = null;
            SourceSpan mergedBindSpan = default;
            string? mergedBindAfterExpr = null;
            SourceSpan mergedBindAfterSpan = default;
            if (bindEvent.HasValue &&
                !bindMerged &&
                string.Equals(bindEvent.Value.EventKind, ev.EventKind, StringComparison.Ordinal))
            {
                mergedBindExpr = bindEvent.Value.BindAssignExpr;
                mergedBindSpan = bindEvent.Value.Span;
                mergedBindAfterExpr = bindEvent.Value.BindAfterExpr;
                mergedBindAfterSpan = bindEvent.Value.BindAfterSpan;
                bindMerged = true;
            }

            _eventCases.Add(new EventDispatchCase(
                eventSlotId,
                ev.EventKind,
                ev.HandlerName,
                ev.PassEvent,
                isContextCmd,
                ev.IsKeyedLambda,
                mergedBindExpr,
                ev.Span,
                mergedBindSpan,
                mergedBindAfterExpr,
                mergedBindAfterSpan));
        }

        if (bindEvent.HasValue && !bindMerged)
        {
            _eventCases.Add(new EventDispatchCase(
                eventSlotId,
                bindEvent.Value.EventKind,
                handlerName: string.Empty,
                passEvent: false,
                isContextCommand: false,
                isKeyedLambda: false,
                bindAssignExpr: bindEvent.Value.BindAssignExpr,
                span: default,
                bindSpan: bindEvent.Value.Span,
                bindAfterExpr: bindEvent.Value.BindAfterExpr,
                bindAfterSpan: bindEvent.Value.BindAfterSpan));
        }

        if (_emitWeb && _currentPrimaryElement is not null)
        {
            RecordWebEventBinding(_currentPrimaryElement, eventSlotId, boundEvents);
        }

        return eventSlotId;
    }

    private static bool IsBuiltInPrimitiveTagForRefGuard(string tagName) => tagName is
        "Row" or "Col" or "Column" or "Box" or "Text" or "Button" or "RichText" or "Span" or
        "SelectionArea" or "SelectionOptOut" or "ScrollView" or "Virtualize" or "TextInput" or
        "TextArea" or "Icon" or "Popover" or "Tooltip" or "Image" or "SvgImage" or "GpuViewport" or
        "VideoSurface" or "NativeHost" or "SystemMaterial" or "CascadingValue" or "LayoutBox" or "Canvas" or
        "Draggable" or "DropTarget" or "ShortcutScope" or "Feedback";

    private static bool HasRefAttribute(RazorElementNode el)
    {
        for (int i = 0; i < el.Attributes.Length; i++)
        {
            if (string.Equals(el.Attributes[i].Name, "@ref", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private void RejectRefAttributeOnPrimitive(RazorElementNode el)
    {
        for (int i = 0; i < el.Attributes.Length; i++)
        {
            if (string.Equals(el.Attributes[i].Name, "@ref", StringComparison.Ordinal))
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV049",
                    el.Attributes[i].Span,
                    el.TagName,
                    "'@ref' is only supported on custom RaviaComponent elements, not built-in primitive elements"));
            }
        }
    }

    private bool ValidateRefExpression(string expr, string tagName, SourceSpan span)
    {
        string trimmed = expr.Trim();
        if (trimmed.Length == 0)
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV049", span, tagName, "'@ref' requires a non-empty assignable field or property expression"));
            return false;
        }

        ExpressionSyntax parsed = SyntaxFactory.ParseExpression(trimmed);
        if (parsed.ContainsDiagnostics || !IsAssignableBindTarget(parsed))
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV049", span, tagName, $"'{trimmed}' is not an assignable field, property, or indexer target"));
            return false;
        }

        if (ContainsScopedIdentifier(parsed, _scopedLocalVars, out string matchedLocal))
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV049", span, tagName, $"cannot assign '@ref' to loop or context local '{matchedLocal}'"));
            return false;
        }

        if (ContainsScopedIdentifier(parsed, _activeContextVars, out string matchedCtx))
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV049", span, tagName, $"cannot assign '@ref' to fragment context local '{matchedCtx}'"));
            return false;
        }

        return true;
    }

    private bool EmitChildRefCapture(RazorAttributeNode? refAttr, string tagName, string childVar, int innerIndent)
    {
        if (refAttr is null)
        {
            return false;
        }

        if (!ValidateRefExpression(refAttr.Value, tagName, refAttr.Span))
        {
            return false;
        }

        string target = refAttr.Value.Trim();
        SourceSpan refSpan = refAttr.ValueSpan.Length > 0 ? refAttr.ValueSpan : refAttr.Span;
        AppendLineDirective(_renderBody, refSpan);
        AppendIndent(innerIndent);
        _renderBody.Append(target).Append(" = ").Append(childVar).AppendLine(";");
        AppendLineHidden(_renderBody);

        // Option 2A: auto-clear conditional refs inside Render() or untyped RenderFragment bodies (never inside loops or typed item templates).
        if (_conditionalDepth > 0 && _loopDepth == 0)
        {
            if (!_conditionalRefFlagByTarget.TryGetValue(target, out string? flagVar) || flagVar is null)
            {
                flagVar = "__refVisited_" + _conditionalRefTrackers.Count.ToString(CultureInfo.InvariantCulture);
                _conditionalRefFlagByTarget[target] = flagVar;
                _conditionalRefTrackers.Add((target, flagVar, refSpan));
            }

            AppendIndent(innerIndent);
            _renderBody.Append(flagVar).AppendLine(" = true;");
        }

        return true;
    }

    private void EmitConditionalRefDecls(System.Text.StringBuilder sb) =>
        EmitConditionalRefDecls(sb, _conditionalRefTrackers);

    private static void EmitConditionalRefDecls(
        System.Text.StringBuilder sb,
        List<(string TargetExpr, string FlagVar, SourceSpan Span)> trackers)
    {
        for (int i = 0; i < trackers.Count; i++)
        {
            sb.Append("        bool ").Append(trackers[i].FlagVar).AppendLine(" = false;");
        }
    }

    private void EmitConditionalRefClearTail(System.Text.StringBuilder sb) =>
        EmitConditionalRefClearTail(sb, _conditionalRefTrackers);

    private void EmitConditionalRefClearTail(
        System.Text.StringBuilder sb,
        List<(string TargetExpr, string FlagVar, SourceSpan Span)> trackers)
    {
        for (int i = 0; i < trackers.Count; i++)
        {
            var tracker = trackers[i];
            sb.Append("        if (!").Append(tracker.FlagVar).AppendLine(")");
            sb.AppendLine("        {");
            AppendLineDirective(sb, tracker.Span);
            sb.Append("            ").Append(tracker.TargetExpr).AppendLine(" = default!;");
            AppendLineHidden(sb);
            sb.AppendLine("        }");
        }
    }

    private bool ValidateBindAfterHandler(
        string rawAfter,
        string attrName,
        string tagName,
        SourceSpan span,
        out string methodPath)
    {
        methodPath = string.Empty;
        string trimmed = rawAfter.Trim();
        if (trimmed.Length == 0)
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV027", span, attrName, tagName));
            return false;
        }

        if (RazorLexer.ContainsForbiddenJsInterop(trimmed, out string jsToken, out _, out _))
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV002", span, jsToken));
            return false;
        }

        if (trimmed.IndexOf("=>", StringComparison.Ordinal) >= 0)
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV020", span, trimmed, attrName));
            return false;
        }

        string lookup = trimmed.StartsWith("this.", StringComparison.Ordinal)
            ? trimmed.Substring(5)
            : trimmed;
        if (!IsValidMethodPath(lookup))
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV027", span, $"{attrName} (expected synchronous zero-argument method name, got '{trimmed}')", tagName));
            return false;
        }

        if (_hasSelfDescriptor && _selfDescriptor.IsAsyncOrNonVoidZeroArgMethod(lookup))
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV027", span, $"{attrName} ('{trimmed}' must return void; async Task/ValueTask handlers are not supported)", tagName));
            return false;
        }

        methodPath = trimmed;
        return true;
    }

    private void PreScanCustomBindModifiers(
        RazorElementNode el,
        out Dictionary<string, RazorAttributeNode> bindEventsByProp,
        out Dictionary<string, RazorAttributeNode> bindAftersByProp)
    {
        bindEventsByProp = new Dictionary<string, RazorAttributeNode>(StringComparer.Ordinal);
        bindAftersByProp = new Dictionary<string, RazorAttributeNode>(StringComparer.Ordinal);
        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (!RazorParser.IsBindModifierAttribute(attr.Name, out string modKind))
            {
                continue;
            }

            int colonIdx = attr.Name.IndexOf(':');
            if (colonIdx <= 6)
            {
                continue;
            }

            string propName = attr.Name.Substring(6, colonIdx - 6);
            if (!IsValidCSharpIdentifier(propName))
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV027", attr.Span, attr.Name, el.TagName));
                continue;
            }

            if (string.Equals(modKind, "event", StringComparison.Ordinal))
            {
                bindEventsByProp[propName] = attr;
            }
            else if (string.Equals(modKind, "after", StringComparison.Ordinal))
            {
                bindAftersByProp[propName] = attr;
            }
        }
    }

    private void ValidateOrphanCustomBindModifiers(
        RazorElementNode el,
        HashSet<string> boundPropNames,
        Dictionary<string, RazorAttributeNode> bindEventsByProp,
        Dictionary<string, RazorAttributeNode> bindAftersByProp)
    {
        foreach (KeyValuePair<string, RazorAttributeNode> kvp in bindEventsByProp)
        {
            if (!boundPropNames.Contains(kvp.Key))
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV027", kvp.Value.Span, kvp.Value.Name, el.TagName));
            }
        }

        foreach (KeyValuePair<string, RazorAttributeNode> kvp in bindAftersByProp)
        {
            if (!boundPropNames.Contains(kvp.Key))
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV027", kvp.Value.Span, kvp.Value.Name, el.TagName));
            }
        }
    }

    private bool TryResolveCustomBindAttribute(
        RazorElementNode el,
        RazorAttributeNode attr,
        bool hasMetadata,
        ComponentDescriptor desc,
        Dictionary<string, RazorAttributeNode> bindEventsByProp,
        Dictionary<string, RazorAttributeNode> bindAftersByProp,
        out BoundComponentBind result)
    {
        result = default;
        string propName = attr.Name.Substring(6);
        if (propName.IndexOf(':') >= 0 || !IsValidCSharpIdentifier(propName))
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV027", attr.Span, attr.Name, el.TagName));
            return false;
        }

        if (RazorLexer.ContainsForbiddenJsInterop(attr.Value, out string jsToken, out _, out _))
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV002", attr.Span, jsToken));
            return false;
        }

        if (!ValidateBindExpression(attr.Value, attr.Name, el.TagName, attr.Span))
        {
            return false;
        }

        BindableCallbackDescriptor bindDesc;
        if (bindEventsByProp.TryGetValue(propName, out RazorAttributeNode? eventAttr) && eventAttr is not null)
        {
            string eventProp = eventAttr.Value.Trim();
            if (!hasMetadata ||
                !IsValidCSharpIdentifier(eventProp) ||
                !desc.TryGetTypedCallback(eventProp, out TypedCallbackDescriptor customCb))
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV027", eventAttr.Span, eventAttr.Name, el.TagName));
                return false;
            }

            bindDesc = new BindableCallbackDescriptor(propName, customCb.ValueTypeName, eventProp);
        }
        else if (!hasMetadata || !desc.TryGetBindableCallback(propName, out bindDesc))
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV027", attr.Span, attr.Name, el.TagName));
            return false;
        }

        string? afterPath = null;
        SourceSpan afterSpan = default;
        if (bindAftersByProp.TryGetValue(propName, out RazorAttributeNode? afterAttr) && afterAttr is not null)
        {
            if (!ValidateBindAfterHandler(afterAttr.Value, afterAttr.Name, el.TagName, afterAttr.Span, out afterPath))
            {
                return false;
            }

            afterSpan = afterAttr.ValueSpan.Length > 0 ? afterAttr.ValueSpan : afterAttr.Span;
        }

        SourceSpan bindSpan = attr.ValueSpan.Length > 0 ? attr.ValueSpan : attr.Span;
        result = new BoundComponentBind(propName, bindDesc, attr.Value.Trim(), bindSpan, afterPath, afterSpan);
        return true;
    }

    private string EmitCustomComponentBindThunk(
        string bindExpr,
        string valueTypeName,
        SourceSpan span,
        string? afterMethodPath = null,
        SourceSpan afterSpan = default)
    {
        int bindId = _bindCounter++;
        string thunkName = "__RaviaBind_" + bindId.ToString(CultureInfo.InvariantCulture);
        string bodyName = "__RaviaBindBody_" + bindId.ToString(CultureInfo.InvariantCulture);
        string trimmedExpr = bindExpr.Trim();

        AppendLineHidden(_bindMethods);
        _bindMethods.Append("    private static void ").Append(thunkName)
            .Append("(object __owner, ").Append(valueTypeName).Append(" __value) => ((")
            .Append(SelfTypeName).Append(")__owner).").Append(bodyName).AppendLine("(__value);");
        _bindMethods.Append("    private void ").Append(bodyName)
            .Append('(').Append(valueTypeName).AppendLine(" __value)");
        _bindMethods.AppendLine("    {");
        AppendLineDirective(_bindMethods, span);
        _bindMethods.Append("        ").Append(trimmedExpr).AppendLine(" = __value;");
        _bindMethods.AppendLine("        StateHasChanged();");
        if (!string.IsNullOrEmpty(afterMethodPath))
        {
            AppendLineDirective(_bindMethods, afterSpan.Length > 0 ? afterSpan : span);
            _bindMethods.Append("        ").Append(afterMethodPath).AppendLine("();");
        }

        AppendLineHidden(_bindMethods);
        _bindMethods.AppendLine("    }");
        return thunkName;
    }

    private bool TryParseKeyedEventLambdaMulti(
        string raw,
        string attrName,
        SourceSpan attrSpan,
        out string targetPath,
        out string argExpr,
        out string thunkName)
    {
        targetPath = string.Empty;
        argExpr = string.Empty;
        thunkName = string.Empty;

        string trimmed = raw.Trim();
        int arrowIdx = trimmed.IndexOf("=>", StringComparison.Ordinal);
        if (arrowIdx < 0)
        {
            return false;
        }

        string paramPart = trimmed.Substring(0, arrowIdx).Trim();
        string bodyPart = trimmed.Substring(arrowIdx + 2).Trim();

        string? eventParamIdent = null;
        if (paramPart.StartsWith("(", StringComparison.Ordinal) && paramPart.EndsWith(")", StringComparison.Ordinal))
        {
            string innerParam = paramPart.Substring(1, paramPart.Length - 2).Trim();
            if (innerParam.Length > 0)
            {
                if (!IsValidCSharpIdentifier(innerParam))
                {
                    _diagnostics.Add(new RazorDiagnosticInfo("RAV028", attrSpan, raw, attrName));
                    return true;
                }

                eventParamIdent = innerParam;
            }
        }
        else if (IsValidCSharpIdentifier(paramPart))
        {
            eventParamIdent = paramPart;
        }
        else
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV028", attrSpan, raw, attrName));
            return true;
        }

        if (bodyPart.Length == 0 || bodyPart[0] == '{' || !bodyPart.EndsWith(")", StringComparison.Ordinal))
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV028", attrSpan, raw, attrName));
            return true;
        }

        int openParen = bodyPart.IndexOf('(');
        if (openParen <= 0 || FindMatchingCloseParen(bodyPart, openParen) != bodyPart.Length - 1)
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV028", attrSpan, raw, attrName));
            return true;
        }

        string rawTarget = bodyPart.Substring(0, openParen).Trim();
        if (!TryParseKeyedTargetPath(rawTarget, out string lookupPath, out string emitPath))
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV028", attrSpan, raw, attrName));
            return true;
        }

        string argsInner = bodyPart.Substring(openParen + 1, bodyPart.Length - openParen - 2);
        List<string> args = SplitTopLevelArgs(argsInner, out bool argsBalanced);
        if (!argsBalanced || args.Count == 0 || args.Count > 4)
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV028", attrSpan, raw, attrName));
            return true;
        }

        bool takesEvent = false;
        int capturedCount = args.Count;
        if (eventParamIdent is not null)
        {
            if (args.Count >= 2 && string.Equals(args[args.Count - 1].Trim(), eventParamIdent, StringComparison.Ordinal))
            {
                takesEvent = true;
                capturedCount = args.Count - 1;
            }
            else
            {
                // Lambda declared an event param `(e) => ...` without passing `e` as the final argument.
                _diagnostics.Add(new RazorDiagnosticInfo("RAV028", attrSpan, raw, attrName));
                return true;
            }
        }

        if (capturedCount is < 1 or > 3)
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV028", attrSpan, raw, attrName));
            return true;
        }

        var capturedArgs = new string[capturedCount];
        for (int i = 0; i < capturedCount; i++)
        {
            string a = args[i].Trim();
            if (a.Length == 0 || (eventParamIdent is not null && string.Equals(a, eventParamIdent, StringComparison.Ordinal)))
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV028", attrSpan, raw, attrName));
                return true;
            }

            if (RazorLexer.ContainsForbiddenJsInterop(a, out string jsToken, out _, out _))
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV002", attrSpan, jsToken));
                return true;
            }

            capturedArgs[i] = a;
        }

        if (!_hasSelfDescriptor ||
            !_selfDescriptor.TryGetKeyedMethod(lookupPath, capturedCount, takesEvent, out KeyedMethodDescriptor methodDesc) ||
            methodDesc.Status != KeyedMethodStatus.Valid)
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV028", attrSpan, raw, attrName));
            return true;
        }

        int keyedId = _keyedCounter++;
        string generatedThunk = "__RaviaKeyed_" + keyedId.ToString(CultureInfo.InvariantCulture);

        AppendLineHidden(_keyedMethods);
        if (capturedCount == 1)
        {
            _keyedMethods.Append("    private static void ").Append(generatedThunk)
                .Append("(object __owner, ").Append(methodDesc.ArgTypeName)
                .AppendLine(" __arg, in global::Ravia.UiEvent e)");
            _keyedMethods.AppendLine("    {");
            AppendLineDirective(_keyedMethods, attrSpan);
            _keyedMethods.Append("        ((").Append(SelfTypeName).Append(")__owner).").Append(emitPath)
                .Append("(__arg");
            if (takesEvent)
            {
                _keyedMethods.Append(methodDesc.IsInEvent ? ", in e" : ", e");
            }

            _keyedMethods.AppendLine(");");
            AppendLineHidden(_keyedMethods);
            _keyedMethods.AppendLine("    }");
            argExpr = capturedArgs[0];
        }
        else
        {
            string t0 = methodDesc.ArgTypeNames[0];
            string t1 = methodDesc.ArgTypeNames[1];
            string tupleType = capturedCount == 2
                ? $"global::System.ValueTuple<{t0}, {t1}>"
                : $"global::System.ValueTuple<{t0}, {t1}, {methodDesc.ArgTypeNames[2]}>";
            _keyedMethods.Append("    private static void ").Append(generatedThunk)
                .Append("(object __owner, ").Append(tupleType)
                .AppendLine(" __arg, in global::Ravia.UiEvent e)");
            _keyedMethods.AppendLine("    {");
            AppendLineDirective(_keyedMethods, attrSpan);
            _keyedMethods.Append("        ((").Append(SelfTypeName).Append(")__owner).").Append(emitPath)
                .Append("(__arg.Item1, __arg.Item2");
            if (capturedCount == 3)
            {
                _keyedMethods.Append(", __arg.Item3");
            }

            if (takesEvent)
            {
                _keyedMethods.Append(methodDesc.IsInEvent ? ", in e" : ", e");
            }

            _keyedMethods.AppendLine(");");
            AppendLineHidden(_keyedMethods);
            _keyedMethods.AppendLine("    }");

            argExpr = capturedCount == 2
                ? $"new {tupleType}({capturedArgs[0]}, {capturedArgs[1]})"
                : $"new {tupleType}({capturedArgs[0]}, {capturedArgs[1]}, {capturedArgs[2]})";
        }

        targetPath = lookupPath;
        thunkName = generatedThunk;
        return true;
    }

    private string EmitZeroArgCallbackThunk(string methodPath, SourceSpan span)
    {
        int cbId = ++_fragmentCounter;
        string thunkName = "__Callback_" + cbId.ToString(CultureInfo.InvariantCulture);
        _fragmentMethods.Append("    private static void ").Append(thunkName).AppendLine("(object __owner)");
        _fragmentMethods.AppendLine("    {");
        AppendLineDirective(_fragmentMethods, span);
        _fragmentMethods.Append("        ((").Append(SelfTypeName).Append(")__owner).").Append(methodPath).AppendLine("();");
        AppendLineHidden(_fragmentMethods);
        _fragmentMethods.AppendLine("    }");
        _fragmentMethods.AppendLine();
        return thunkName;
    }

    private bool TryEmitTypedCallbackExpr(
        string tagName,
        RazorAttributeNode attr,
        TypedCallbackDescriptor typedCb,
        out string? valueExpr)
    {
        string rawCb = attr.Value.Trim();
        if (rawCb.IndexOf("=>", StringComparison.Ordinal) >= 0)
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV020", attr.Span, rawCb, attr.Name));
            valueExpr = null;
            return false;
        }

        if (!IsValidMethodPath(rawCb))
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV004",
                attr.Span,
                $"Invalid callback method path '{attr.Value}' for '{attr.Name}' on '<{tagName}>'; specify a named method (e.g., {attr.Name}=\"HandleValue\") or '@expr'."));
            valueExpr = null;
            return false;
        }

        SourceSpan cbSpan = attr.ValueSpan.Length > 0 ? attr.ValueSpan : attr.Span;
        int cbId = ++_fragmentCounter;
        string thunkName = "__TypedCallback_" + cbId.ToString(CultureInfo.InvariantCulture);
        _fragmentMethods.Append("    private static void ").Append(thunkName)
            .Append("(object __owner, ").Append(typedCb.ValueTypeName).AppendLine(" __value)");
        _fragmentMethods.AppendLine("    {");
        AppendLineDirective(_fragmentMethods, cbSpan);
        _fragmentMethods.Append("        ((").Append(SelfTypeName).Append(")__owner).")
            .Append(rawCb).AppendLine("(__value);");
        AppendLineHidden(_fragmentMethods);
        _fragmentMethods.AppendLine("    }");
        _fragmentMethods.AppendLine();

        valueExpr = $"new global::Ravia.RaviaCallback<{typedCb.ValueTypeName}>(this, {thunkName})";
        return true;
    }

    private void EmitSelfFragmentInvocation(FragmentSlotDescriptor slot, string? argExpr, int indent)
    {
        string? itemKeyExpr = _keyScopes.Count > 0
            ? BuildStableKeyExpression(++_keyCounter, explicitKeyExpr: null)
            : null;

        if (!slot.IsTyped)
        {
            AppendIndent(indent);
            _renderBody.Append(slot.Name).Append(".Invoke(ref b");
            if (itemKeyExpr is not null)
            {
                _renderBody.Append(", ").Append(itemKeyExpr);
            }

            _renderBody.AppendLine(");");
            return;
        }

        int tempId = _styleCounter++;
        string ctxVar = "__fctx" + tempId.ToString(CultureInfo.InvariantCulture);
        AppendIndent(indent);
        _renderBody.AppendLine("{");
        AppendIndent(indent + 4);
        _renderBody.Append("var ").Append(ctxVar).Append(" = ").Append(argExpr).AppendLine(";");
        AppendIndent(indent + 4);
        _renderBody.Append(slot.Name).Append(".Invoke(ref b, in ").Append(ctxVar);
        if (itemKeyExpr is not null)
        {
            _renderBody.Append(", ").Append(itemKeyExpr);
        }

        _renderBody.AppendLine(");");
        AppendIndent(indent);
        _renderBody.AppendLine("}");
    }

    private bool IsContextCommandHandler(string handlerName)
    {
        if (_activeContextVars.Count == 0)
        {
            return false;
        }

        int dot = handlerName.IndexOf('.');
        if (dot <= 0)
        {
            return false;
        }

        string rootIdent = handlerName.Substring(0, dot);
        for (int i = 0; i < _activeContextVars.Count; i++)
        {
            if (string.Equals(_activeContextVars[i], rootIdent, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private readonly struct BoundFragmentSlot
    {
        public readonly FragmentSlotDescriptor Slot;
        public readonly EquatableArray<RazorNode> Children;
        public readonly string ContextIdentifier;

        public BoundFragmentSlot(
            FragmentSlotDescriptor slot,
            EquatableArray<RazorNode> children,
            string contextIdentifier)
        {
            Slot = slot;
            Children = children;
            ContextIdentifier = contextIdentifier;
        }
    }
}
