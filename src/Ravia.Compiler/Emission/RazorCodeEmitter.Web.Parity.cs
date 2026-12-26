using System.Globalization;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private void EmitWebRichText(RazorElementNode el, int indent)
    {
        WebElementRecord? rec = null;
        _webElementRecords?.TryGetValue(el, out rec);
        uint baseKey = rec is not null && rec.BaseKey != 0u ? rec.BaseKey : ++_webSyntheticKeyCounter;
        ushort eventSlotId = rec?.EventSlotId ?? 0;
        string keyExpr = BuildWebStableKeyExpression(baseKey, FindWebAttrValue(el, "@key"));
        string classArg = BuildWebClassArg(el, basePrefix: "ravia-richtext");

        if (!_webCapabilities.HasDomParityApi)
        {
            AppendWebIndent(indent);
            _webBody.Append("b.OpenElement(global::Ravia.Web.WebNodeKind.RichText, selfId.Value, ")
                .Append(keyExpr).Append(", ").Append(classArg).AppendLine(");");

            for (int i = 0; i < el.Children.Length; i++)
            {
                if (el.Children[i] is RazorElementNode spanEl && string.Equals(spanEl.TagName, "Span", StringComparison.Ordinal))
                {
                    uint spanKey = ++_webSyntheticKeyCounter;
                    string spanKeyExpr = BuildWebStableKeyExpression(spanKey, FindWebAttrValue(spanEl, "@key"));
                    string spanClass = BuildWebClassArg(spanEl, basePrefix: null);
                    AppendWebIndent(indent);
                    _webBody.Append("b.Text(selfId.Value, ").Append(spanKeyExpr).Append(", ").Append(spanClass).Append(", ");
                    AppendWebTextPayload(_webBody, spanEl.Children);
                    _webBody.AppendLine(");");
                }
                else if (el.Children[i] is RazorTextNode or RazorExpressionNode)
                {
                    uint segKey = ++_webSyntheticKeyCounter;
                    string segKeyExpr = BuildWebStableKeyExpression(segKey, explicitKeyExpr: null);
                    AppendWebIndent(indent);
                    _webBody.Append("b.TextSpan(selfId.Value, ").Append(segKeyExpr).Append(", ");
                    AppendWebTextPayload(_webBody, new[] { el.Children[i] });
                    _webBody.AppendLine(");");
                }
            }

            AppendWebIndent(indent);
            _webBody.AppendLine("b.CloseElement();");
            return;
        }

        string selectableExpr = BuildWebBoolAttrExpr(el, "Selectable", "true");
        string flagsExpr = BuildWebInteractionFlagsExpr(isButton: false, rec?.BoundEvents);
        string ariaArg = BuildWebOptionalStringArg(el, "AriaLabel");
        string testIdArg = BuildWebOptionalStringArg(el, "TestId");
        string? eventMaskExpr = ResolveWebEventMaskExpr(isButton: false, eventSlotId, rec?.BoundEvents);
        string nodeVar = "__wrt" + baseKey.ToString(CultureInfo.InvariantCulture);
        bool styleHook = HasWebM16StyleHook();

        bool needsBlock = (rec?.BoundEvents is { Count: > 0 }) || eventMaskExpr is not null || styleHook;
        int inner = indent;
        string keyArg = keyExpr;
        if (needsBlock)
        {
            AppendWebIndent(indent);
            _webBody.AppendLine("{");
            inner = indent + 4;
            string keyVar = "__wk" + baseKey.ToString(CultureInfo.InvariantCulture);
            AppendWebIndent(inner);
            _webBody.Append("uint ").Append(keyVar).Append(" = ").Append(keyExpr).AppendLine(";");
            keyArg = keyVar;
            EmitWebEventBindingsIfNeeded(rec, keyArg, inner);
        }

        AppendWebIndent(inner);
        if (eventMaskExpr is not null || styleHook)
        {
            _webBody.Append("int ").Append(nodeVar).Append(" = ");
        }
        else
        {
            _webBody.Append("_ = ");
        }

        _webBody.Append("b.OpenRichText(selfId.Value, ").Append(keyArg)
            .Append(", ").Append(classArg)
            .Append(", ").Append(selectableExpr)
            .Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture))
            .Append(", ").Append(flagsExpr)
            .Append(", ").Append(ariaArg)
            .Append(", ").Append(testIdArg).AppendLine(");");
        if (eventMaskExpr is not null)
        {
            AppendWebIndent(inner);
            _webBody.Append("b.SetNodeEventMask(").Append(nodeVar).Append(", ").Append(eventMaskExpr).AppendLine(");");
        }

        EmitWebPrimitiveStyleMetadata(el, nodeVar, inner);

        EmitWebRichTextChildren(el.Children, inner);

        AppendWebIndent(inner);
        _webBody.AppendLine("b.CloseRichText();");
        if (needsBlock)
        {
            AppendWebIndent(indent);
            _webBody.AppendLine("}");
        }
    }

    private void EmitWebRichTextChildren(EquatableArray<RazorNode> children, int indent)
    {
        for (int i = 0; i < children.Length; i++)
        {
            switch (children[i])
            {
                case RazorElementNode spanEl when string.Equals(spanEl.TagName, "Span", StringComparison.Ordinal):
                    EmitWebRichTextSpan(spanEl, indent);
                    break;

                case RazorLineBreakNode:
                    {
                        uint brKey = ++_webSyntheticKeyCounter;
                        string brKeyExpr = BuildWebStableKeyExpression(brKey, explicitKeyExpr: null);
                        AppendWebIndent(indent);
                        _webBody.Append("b.LineBreak(selfId.Value, ").Append(brKeyExpr).AppendLine(");");
                        break;
                    }

                case RazorTextNode textNode when textNode.Text.IndexOf('\n') >= 0:
                    EmitWebRichTextSplitNewlines(textNode.Text, indent);
                    break;

                case RazorTextNode or RazorExpressionNode:
                    {
                        uint segKey = ++_webSyntheticKeyCounter;
                        string segKeyExpr = BuildWebStableKeyExpression(segKey, explicitKeyExpr: null);
                        AppendWebIndent(indent);
                        _webBody.Append("b.TextSpan(selfId.Value, ").Append(segKeyExpr).Append(", ");
                        AppendWebTextPayload(_webBody, new[] { children[i] });
                        _webBody.AppendLine(");");
                        break;
                    }

                case RazorIfNode ifNode:
                    EmitWebRichTextIf(ifNode, indent);
                    break;

                case RazorForEachNode feNode:
                    EmitWebRichTextLoop(isForEach: true, feNode.Header, feNode.Body, indent);
                    break;

                case RazorForNode forNode:
                    EmitWebRichTextLoop(isForEach: false, forNode.Header, forNode.Body, indent);
                    break;

                case RazorSwitchNode swNode:
                    EmitWebRichTextSwitch(swNode, indent);
                    break;
            }
        }
    }

    private void EmitWebRichTextSplitNewlines(string text, int indent)
    {
        int pos = 0;
        while (pos <= text.Length)
        {
            int nl = text.IndexOf('\n', pos);
            int segEnd = nl >= 0 ? nl : text.Length;
            if (segEnd > pos)
            {
                string part = text.Substring(pos, segEnd - pos);
                uint segKey = ++_webSyntheticKeyCounter;
                string segKeyExpr = BuildWebStableKeyExpression(segKey, explicitKeyExpr: null);
                AppendWebIndent(indent);
                _webBody.Append("b.TextSpan(selfId.Value, ").Append(segKeyExpr).Append(", \"")
                    .Append(EscapeCSharpString(part)).AppendLine("\"u8);");
            }

            if (nl < 0)
            {
                break;
            }

            uint brKey = ++_webSyntheticKeyCounter;
            string brKeyExpr = BuildWebStableKeyExpression(brKey, explicitKeyExpr: null);
            AppendWebIndent(indent);
            _webBody.Append("b.LineBreak(selfId.Value, ").Append(brKeyExpr).AppendLine(");");
            pos = nl + 1;
        }
    }

    private void EmitWebRichTextSpan(RazorElementNode spanEl, int indent)
    {
        WebElementRecord? spanRec = null;
        _webElementRecords?.TryGetValue(spanEl, out spanRec);
        uint spanKey = spanRec is not null && spanRec.BaseKey != 0u ? spanRec.BaseKey : ++_webSyntheticKeyCounter;
        ushort spanSlotId = spanRec?.EventSlotId ?? 0;
        bool isInteractive = spanSlotId != 0;
        string spanKeyExpr = BuildWebStableKeyExpression(spanKey, FindWebAttrValue(spanEl, "@key"));
        string spanClass = BuildWebClassArg(spanEl, isInteractive ? "ravia-richtext-link" : null);

        bool needsBlock = spanRec?.BoundEvents is { Count: > 0 };
        int inner = indent;
        string keyArg = spanKeyExpr;
        if (needsBlock)
        {
            AppendWebIndent(indent);
            _webBody.AppendLine("{");
            inner = indent + 4;
            string keyVar = "__wsk" + spanKey.ToString(CultureInfo.InvariantCulture);
            AppendWebIndent(inner);
            _webBody.Append("uint ").Append(keyVar).Append(" = ").Append(spanKeyExpr).AppendLine(";");
            keyArg = keyVar;
            EmitWebEventBindingsIfNeeded(spanRec, keyArg, inner);
        }

        if (HasSpanLineBreaks(spanEl.Children))
        {
            EmitWebRichTextSpanWithBreaks(spanEl.Children, spanRec, spanKey, keyArg, spanClass, spanSlotId, isInteractive, inner);
        }
        else
        {
            AppendWebIndent(inner);
            _webBody.Append("_ = b.RichTextSpan(selfId.Value, ").Append(keyArg).Append(", ").Append(spanClass).Append(", ");
            AppendWebTextPayload(_webBody, spanEl.Children);
            _webBody.Append(", ").Append(spanSlotId.ToString(CultureInfo.InvariantCulture))
                .Append(", ").Append(isInteractive ? "true" : "false").AppendLine(");");
        }

        if (needsBlock)
        {
            AppendWebIndent(indent);
            _webBody.AppendLine("}");
        }
    }

    private static bool HasSpanLineBreaks(EquatableArray<RazorNode> children)
    {
        for (int i = 0; i < children.Length; i++)
        {
            if (children[i] is RazorLineBreakNode)
            {
                return true;
            }

            if (children[i] is RazorTextNode t && t.Text.IndexOf('\n') >= 0)
            {
                return true;
            }
        }

        return false;
    }

    private void EmitWebRichTextSpanWithBreaks(
        EquatableArray<RazorNode> children,
        WebElementRecord? spanRec,
        uint spanKey,
        string baseKeyArg,
        string spanClass,
        ushort spanSlotId,
        bool isInteractive,
        int indent)
    {
        var segment = new List<RazorNode>();
        int partIdx = 0;

        void FlushSegment()
        {
            if (segment.Count == 0)
            {
                return;
            }

            string partKeyArg = baseKeyArg;
            if (partIdx > 0)
            {
                string combinedExpr = $"global::Ravia.RaviaKeys.Combine({baseKeyArg}, {(uint)(partIdx + 1)}u)";
                if (spanRec?.BoundEvents is { Count: > 0 })
                {
                    string partKeyVar = $"__wsk{spanKey.ToString(CultureInfo.InvariantCulture)}_{partIdx.ToString(CultureInfo.InvariantCulture)}";
                    AppendWebIndent(indent);
                    _webBody.Append("uint ").Append(partKeyVar).Append(" = ").Append(combinedExpr).AppendLine(";");
                    EmitWebEventBindingsIfNeeded(spanRec, partKeyVar, indent);
                    partKeyArg = partKeyVar;
                }
                else
                {
                    partKeyArg = combinedExpr;
                }
            }

            partIdx++;
            AppendWebIndent(indent);
            _webBody.Append("_ = b.RichTextSpan(selfId.Value, ").Append(partKeyArg).Append(", ").Append(spanClass).Append(", ");
            AppendWebTextPayload(_webBody, segment);
            _webBody.Append(", ").Append(spanSlotId.ToString(CultureInfo.InvariantCulture))
                .Append(", ").Append(isInteractive ? "true" : "false").AppendLine(");");
            segment.Clear();
        }

        void EmitBreak()
        {
            uint brKey = ++_webSyntheticKeyCounter;
            string brKeyExpr = BuildWebStableKeyExpression(brKey, explicitKeyExpr: null);
            AppendWebIndent(indent);
            _webBody.Append("b.LineBreak(selfId.Value, ").Append(brKeyExpr).AppendLine(");");
        }

        for (int i = 0; i < children.Length; i++)
        {
            if (children[i] is RazorLineBreakNode)
            {
                FlushSegment();
                EmitBreak();
            }
            else if (children[i] is RazorTextNode t && t.Text.IndexOf('\n') >= 0)
            {
                int pos = 0;
                while (pos <= t.Text.Length)
                {
                    int nl = t.Text.IndexOf('\n', pos);
                    int end = nl >= 0 ? nl : t.Text.Length;
                    if (end > pos)
                    {
                        segment.Add(new RazorTextNode(t.Text.Substring(pos, end - pos), t.Span));
                    }

                    if (nl < 0)
                    {
                        break;
                    }

                    FlushSegment();
                    EmitBreak();
                    pos = nl + 1;
                }
            }
            else
            {
                segment.Add(children[i]);
            }
        }

        FlushSegment();
    }

    private void EmitWebRichTextIf(RazorIfNode ifNode, int indent)
    {
        for (int i = 0; i < ifNode.Branches.Length; i++)
        {
            RazorIfBranch branch = ifNode.Branches[i];
            AppendWebIndent(indent);
            _webBody.Append(i == 0 ? "if (" : "else if (").Append(branch.Condition).AppendLine(")");
            AppendWebIndent(indent);
            _webBody.AppendLine("{");
            EmitWebRichTextChildren(branch.Body, indent + 4);
            AppendWebIndent(indent);
            _webBody.AppendLine("}");
        }

        if (ifNode.HasElse)
        {
            AppendWebIndent(indent);
            _webBody.AppendLine("else");
            AppendWebIndent(indent);
            _webBody.AppendLine("{");
            EmitWebRichTextChildren(ifNode.ElseBody, indent + 4);
            AppendWebIndent(indent);
            _webBody.AppendLine("}");
        }
    }

    private void EmitWebRichTextLoop(bool isForEach, string header, EquatableArray<RazorNode> body, int indent)
    {
        int loopId = _webLoopCounter++;
        string iterVar = "__ravia_wrtiter_" + loopId.ToString(CultureInfo.InvariantCulture);
        AppendWebIndent(indent);
        _webBody.Append("int ").Append(iterVar).AppendLine(" = 0;");
        AppendWebIndent(indent);
        _webBody.Append(isForEach ? "foreach (" : "for (").Append(header).AppendLine(")");
        AppendWebIndent(indent);
        _webBody.AppendLine("{");
        _webKeyScopes.Add(new KeyScopeFrame(isExplicitKey: false, iterVar));
        _webLoopDepth++;
        try
        {
            EmitWebRichTextChildren(body, indent + 4);
        }
        finally
        {
            _webLoopDepth--;
            _webKeyScopes.RemoveAt(_webKeyScopes.Count - 1);
        }

        AppendWebIndent(indent + 4);
        _webBody.Append(iterVar).AppendLine("++;");
        AppendWebIndent(indent);
        _webBody.AppendLine("}");
    }

    private void EmitWebRichTextSwitch(RazorSwitchNode swNode, int indent)
    {
        AppendWebIndent(indent);
        _webBody.Append("switch (").Append(swNode.Expression).AppendLine(")");
        AppendWebIndent(indent);
        _webBody.AppendLine("{");
        for (int i = 0; i < swNode.Sections.Length; i++)
        {
            RazorSwitchSection sec = swNode.Sections[i];
            for (int j = 0; j < sec.CaseLabels.Length; j++)
            {
                AppendWebIndent(indent + 4);
                _webBody.AppendLine(sec.CaseLabels[j]);
            }

            AppendWebIndent(indent + 4);
            _webBody.AppendLine("{");
            EmitWebRichTextChildren(sec.Body, indent + 8);
            AppendWebIndent(indent + 8);
            _webBody.AppendLine("break;");
            AppendWebIndent(indent + 4);
            _webBody.AppendLine("}");
        }

        AppendWebIndent(indent);
        _webBody.AppendLine("}");
    }

    private void EmitWebSelectionContainer(RazorElementNode el, bool isOptOut, int indent)
    {
        WebElementRecord? rec = null;
        _webElementRecords?.TryGetValue(el, out rec);
        uint baseKey = rec is not null && rec.BaseKey != 0u ? rec.BaseKey : ++_webSyntheticKeyCounter;
        ushort eventSlotId = rec?.EventSlotId ?? 0;
        string keyExpr = BuildWebStableKeyExpression(baseKey, FindWebAttrValue(el, "@key"));
        string classArg = BuildWebClassArg(el, isOptOut ? "select-none" : "select-text");

        string nodeVar = "__wsa" + baseKey.ToString(CultureInfo.InvariantCulture);

        if (!_webCapabilities.HasDomParityApi)
        {
            AppendWebIndent(indent);
            _webBody.Append("int ").Append(nodeVar)
                .Append(" = b.OpenElement(global::Ravia.Web.WebNodeKind.Box, selfId.Value, ")
                .Append(keyExpr).Append(", ").Append(classArg).AppendLine(");");
            if (HasWebM16StyleHook())
            {
                EmitWebNodeDirectionIfNeeded(el, nodeVar, indent, checkNodeCount: false);
            }

            EmitWebNodeList(el.Children, indent);
            AppendWebIndent(indent);
            _webBody.AppendLine("b.CloseElement();");
            return;
        }

        string ariaArg = BuildWebOptionalStringArg(el, "AriaLabel");
        string testIdArg = BuildWebOptionalStringArg(el, "TestId");
        string? eventMaskExpr = ResolveWebEventMaskExpr(isButton: false, eventSlotId, rec?.BoundEvents);
        bool captureNode = eventMaskExpr is not null || HasWebM16StyleHook();

        bool needsBlock = (rec?.BoundEvents is { Count: > 0 }) || captureNode;
        int inner = indent;
        string keyArg = keyExpr;
        if (needsBlock)
        {
            AppendWebIndent(indent);
            _webBody.AppendLine("{");
            inner = indent + 4;
            string keyVar = "__wk" + baseKey.ToString(CultureInfo.InvariantCulture);
            AppendWebIndent(inner);
            _webBody.Append("uint ").Append(keyVar).Append(" = ").Append(keyExpr).AppendLine(";");
            keyArg = keyVar;
            EmitWebEventBindingsIfNeeded(rec, keyArg, inner);
        }

        AppendWebIndent(inner);
        if (captureNode)
        {
            _webBody.Append("int ").Append(nodeVar).Append(" = ");
        }
        else
        {
            _webBody.Append("_ = ");
        }

        _webBody.Append("b.OpenSelectionArea(selfId.Value, ").Append(keyArg)
            .Append(", ").Append(classArg)
            .Append(", ").Append(isOptOut ? "true" : "false")
            .Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture))
            .Append(", ").Append(ariaArg)
            .Append(", ").Append(testIdArg).AppendLine(");");
        if (eventMaskExpr is not null)
        {
            AppendWebIndent(inner);
            _webBody.Append("b.SetNodeEventMask(").Append(nodeVar).Append(", ").Append(eventMaskExpr).AppendLine(");");
        }

        if (HasWebM16StyleHook())
        {
            EmitWebNodeDirectionIfNeeded(el, nodeVar, inner, checkNodeCount: false);
        }

        EmitWebNodeList(el.Children, inner);
        AppendWebIndent(inner);
        _webBody.AppendLine("b.CloseSelectionArea();");
        if (needsBlock)
        {
            AppendWebIndent(indent);
            _webBody.AppendLine("}");
        }
    }

    private void EmitWebDraggable(RazorElementNode el, int indent)
    {
        if (!_webCapabilities.HasDomParityApi)
        {
            EmitWebPassthroughContainer(el, indent);
            return;
        }

        RazorAttributeNode? payloadAttr = FindWebAttr(el, "Payload");
        if (payloadAttr is null)
        {
            EmitWebPassthroughContainer(el, indent);
            return;
        }

        WebElementRecord? rec = null;
        _webElementRecords?.TryGetValue(el, out rec);
        uint baseKey = rec is not null && rec.BaseKey != 0u ? rec.BaseKey : ++_webSyntheticKeyCounter;
        ushort eventSlotId = rec?.EventSlotId ?? 0;
        string? explicitKeyExpr = FindWebAttrValue(el, "@key");
        string keyExpr = BuildWebStableKeyExpression(baseKey, explicitKeyExpr);
        string classArg = BuildWebClassArg(el, basePrefix: null);
        string ariaArg = BuildWebOptionalStringArg(el, "AriaLabel");
        string testIdArg = BuildWebOptionalStringArg(el, "TestId");
        string flagsExpr = BuildWebInteractionFlagsExpr(isButton: false, rec?.BoundEvents);
        string dataExpr = payloadAttr.ValueKind == RazorAttributeValueKind.Expression
            ? payloadAttr.Value
            : "\"" + EscapeCSharpString(payloadAttr.Value) + "\"";
        string triggerExpr = BuildWebDragTriggerExpr(el);

        AppendWebIndent(indent);
        _webBody.AppendLine("{");
        int inner = indent + 4;
        string suffix = baseKey.ToString(CultureInfo.InvariantCulture);
        string keyVar = "__wdk" + suffix;
        string dataVar = "__wdragData" + suffix;
        string nodeVar = "__wdn" + suffix;
        string? eventMaskExpr = BuildWebEventMaskExpr(isButton: false, rec?.BoundEvents);
        bool captureNode = eventMaskExpr is not null || HasWebM16StyleHook();
        AppendWebIndent(inner);
        _webBody.Append("uint ").Append(keyVar).Append(" = ").Append(keyExpr).AppendLine(";");
        EmitWebEventBindingsIfNeeded(rec, keyVar, inner);
        AppendWebIndent(inner);
        _webBody.Append("var ").Append(dataVar).Append(" = ").Append(dataExpr).AppendLine(";");
        AppendWebIndent(inner);
        if (captureNode)
        {
            _webBody.Append("int ").Append(nodeVar).Append(" = ");
        }
        else
        {
            _webBody.Append("_ = ");
        }

        _webBody.Append("b.BeginDraggable(selfId.Value, ").Append(keyVar)
            .Append(", ").Append(classArg)
            .Append(", in ").Append(dataVar)
            .Append(", ").Append(triggerExpr)
            .Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture))
            .Append(", ").Append(flagsExpr)
            .Append(", ").Append(ariaArg)
            .Append(", ").Append(testIdArg).AppendLine(");");
        if (eventMaskExpr is not null)
        {
            AppendWebIndent(inner);
            _webBody.Append("b.SetNodeEventMask(").Append(nodeVar).Append(", ").Append(eventMaskExpr).AppendLine(");");
        }

        if (HasWebM16StyleHook())
        {
            EmitWebNodeDirectionIfNeeded(el, nodeVar, inner, checkNodeCount: false);
        }

        KeyScopeFrame? shadowed = explicitKeyExpr is not null ? PushWebExplicitKeyScope(keyVar) : null;
        EmitWebNodeList(el.Children, inner);
        if (explicitKeyExpr is not null)
        {
            PopWebExplicitKeyScope(shadowed);
        }

        AppendWebIndent(inner);
        _webBody.AppendLine("b.EndDraggable();");
        AppendWebIndent(indent);
        _webBody.AppendLine("}");
    }

    private void EmitWebDropTarget(RazorElementNode el, int indent)
    {
        if (!_webCapabilities.HasDomParityApi)
        {
            EmitWebPassthroughContainer(el, indent);
            return;
        }

        string? payloadType = FindWebAttrValue(el, "TPayload")?.Trim();
        if (string.IsNullOrWhiteSpace(payloadType))
        {
            EmitWebPassthroughContainer(el, indent);
            return;
        }

        WebElementRecord? rec = null;
        _webElementRecords?.TryGetValue(el, out rec);
        uint baseKey = rec is not null && rec.BaseKey != 0u ? rec.BaseKey : ++_webSyntheticKeyCounter;
        ushort eventSlotId = rec?.EventSlotId ?? 0;
        string? explicitKeyExpr = FindWebAttrValue(el, "@key");
        string keyExpr = BuildWebStableKeyExpression(baseKey, explicitKeyExpr);
        string classArg = BuildWebClassArg(el, basePrefix: null);
        string ariaArg = BuildWebOptionalStringArg(el, "AriaLabel");
        string testIdArg = BuildWebOptionalStringArg(el, "TestId");
        string flagsExpr = BuildWebInteractionFlagsExpr(isButton: false, rec?.BoundEvents);
        bool hasCanAccept = FindWebAttr(el, "CanAccept") is not null;

        AppendWebIndent(indent);
        _webBody.AppendLine("{");
        int inner = indent + 4;
        string keyVar = "__wdtk" + baseKey.ToString(CultureInfo.InvariantCulture);
        string nodeVar = "__wdtn" + baseKey.ToString(CultureInfo.InvariantCulture);
        string? eventMaskExpr = BuildWebEventMaskExpr(isButton: false, rec?.BoundEvents);
        bool captureNode = eventMaskExpr is not null || HasWebM16StyleHook();
        AppendWebIndent(inner);
        _webBody.Append("uint ").Append(keyVar).Append(" = ").Append(keyExpr).AppendLine(";");
        EmitWebEventBindingsIfNeeded(rec, keyVar, inner);
        AppendWebIndent(inner);
        if (captureNode)
        {
            _webBody.Append("int ").Append(nodeVar).Append(" = ");
        }
        else
        {
            _webBody.Append("_ = ");
        }

        _webBody.Append("b.BeginDropTarget<").Append(payloadType).Append(">(selfId.Value, ").Append(keyVar)
            .Append(", ").Append(classArg)
            .Append(", ").Append(hasCanAccept ? "true" : "false")
            .Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture))
            .Append(", ").Append(flagsExpr)
            .Append(", ").Append(ariaArg)
            .Append(", ").Append(testIdArg).AppendLine(");");
        if (eventMaskExpr is not null)
        {
            AppendWebIndent(inner);
            _webBody.Append("b.SetNodeEventMask(").Append(nodeVar).Append(", ").Append(eventMaskExpr).AppendLine(");");
        }

        if (HasWebM16StyleHook())
        {
            EmitWebNodeDirectionIfNeeded(el, nodeVar, inner, checkNodeCount: false);
        }

        KeyScopeFrame? shadowed = explicitKeyExpr is not null ? PushWebExplicitKeyScope(keyVar) : null;
        EmitWebNodeList(el.Children, inner);
        if (explicitKeyExpr is not null)
        {
            PopWebExplicitKeyScope(shadowed);
        }

        AppendWebIndent(inner);
        _webBody.AppendLine("b.EndDropTarget();");
        AppendWebIndent(indent);
        _webBody.AppendLine("}");
    }

    private static string BuildWebDragTriggerExpr(RazorElementNode el)
    {
        RazorAttributeNode? attr = FindWebAttr(el, "Trigger");
        if (attr is null) return "global::Ravia.DragTrigger.PointerMove";
        if (attr.ValueKind == RazorAttributeValueKind.Expression) return $"(global::Ravia.DragTrigger)({attr.Value})";
        return string.Equals(attr.Value.Trim(), "LongPress", StringComparison.OrdinalIgnoreCase)
            ? "global::Ravia.DragTrigger.LongPress"
            : "global::Ravia.DragTrigger.PointerMove";
    }
}
