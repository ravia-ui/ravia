using System.Globalization;
using System.Text;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private readonly List<NodeExtScopeFrame> _nodeExtScopes = new();

    private readonly struct NodeExtScopeFrame
    {
        public readonly string? DynamicVar;
        public readonly string? FontFamily;
        public readonly bool? Italic;
        public readonly bool? Underline;
        public readonly bool? Strikethrough;
        public readonly bool? TabularNums;
        public readonly bool? IgnoreTextScale;
        public readonly string? TextAlign;
        public readonly float? LetterSpacingPx;
        public readonly bool? StaticTextAlignPhysical;
        public readonly string? DynamicTextAlignPhysicalVar;

        public NodeExtScopeFrame(
            string? dynamicVar,
            string? fontFamily,
            bool? italic,
            bool? underline,
            bool? strikethrough,
            bool? tabularNums,
            bool? ignoreTextScale,
            string? textAlign,
            float? letterSpacingPx,
            bool? staticTextAlignPhysical = null,
            string? dynamicTextAlignPhysicalVar = null)
        {
            DynamicVar = dynamicVar;
            FontFamily = fontFamily;
            Italic = italic;
            Underline = underline;
            Strikethrough = strikethrough;
            TabularNums = tabularNums;
            IgnoreTextScale = ignoreTextScale;
            TextAlign = textAlign;
            LetterSpacingPx = letterSpacingPx;
            StaticTextAlignPhysical = staticTextAlignPhysical;
            DynamicTextAlignPhysicalVar = dynamicTextAlignPhysicalVar;
        }

        public bool HasAny =>
            DynamicVar is not null ||
            FontFamily is not null ||
            Italic.HasValue ||
            Underline.HasValue ||
            Strikethrough.HasValue ||
            TabularNums.HasValue ||
            IgnoreTextScale.HasValue ||
            TextAlign is not null ||
            LetterSpacingPx.HasValue;

        public bool HasTextAlignPhysical =>
            StaticTextAlignPhysical.HasValue || DynamicTextAlignPhysicalVar is not null;
    }

    private bool HasInheritedNodeExt => _nodeExtScopes.Count > 0 && _nodeExtScopes[_nodeExtScopes.Count - 1].HasAny;
    private bool HasInheritedTextAlignPhysical => _nodeExtScopes.Count > 0 && _nodeExtScopes[_nodeExtScopes.Count - 1].HasTextAlignPhysical;

    private bool PushNodeExtScope(
        int styleId,
        ParsedClassAttribute parsedClass,
        string? dynamicStyleExpr,
        int indent)
    {
        if (parsedClass.HasAnyPublicClass)
        {
            return PushPublicClassNodeExtScope(styleId, indent);
        }

        bool hasSelf = parsedClass.HasAnyNodeExt || parsedClass.HasAnyTextAlignPhysical || dynamicStyleExpr is not null;
        if (!hasSelf)
        {
            return false;
        }

        NodeExtScopeFrame parent = _nodeExtScopes.Count > 0 ? _nodeExtScopes[_nodeExtScopes.Count - 1] : default;

        // Pure static container typography inheritance (0 runtime locals emitted on container!).
        if (parent.DynamicVar is null &&
            parent.DynamicTextAlignPhysicalVar is null &&
            dynamicStyleExpr is null &&
            !parsedClass.HasConditionals &&
            !parsedClass.IsMultiSegment &&
            !parsedClass.HasAnyResponsive &&
            !parsedClass.HasAnyInteractiveVariant)
        {
            StyleDelta d = parsedClass.Primary.Base;
            _nodeExtScopes.Add(new NodeExtScopeFrame(
                dynamicVar: null,
                fontFamily: d.FontFamily ?? parent.FontFamily,
                italic: d.Italic ?? parent.Italic,
                underline: d.Underline ?? parent.Underline,
                strikethrough: d.Strikethrough ?? parent.Strikethrough,
                tabularNums: d.TabularNums ?? parent.TabularNums,
                ignoreTextScale: d.IgnoreTextScale ?? parent.IgnoreTextScale,
                textAlign: d.TextAlign ?? parent.TextAlign,
                letterSpacingPx: d.LetterSpacingPx ?? parent.LetterSpacingPx,
                staticTextAlignPhysical: d.TextAlignPhysical ?? parent.StaticTextAlignPhysical));
            return true;
        }

        // Dynamic/conditional container typography scope: materialize local NodeExt & TextAlignPhysical vars.
        // Strip CustomAspectRatio so container aspect-[w/h] never leaks into descendant <Text>/<RichText>.
        string extVar = EmitResolvedNodeExtLocal(
            styleId,
            parsedClass,
            dynamicStyleExpr,
            keyArg: "0u",
            indent,
            varSuffix: "_ScopeExt");
        AppendIndent(indent);
        _renderBody.Append(extVar).AppendLine(".SetCustomAspectRatio(null);");
        if (dynamicStyleExpr is not null)
        {
            AppendIndent(indent);
            _renderBody.Append(extVar).AppendLine(".CursorStyle = global::Ravia.CursorStyle.Auto;");
        }
        string? physVar = EmitDynamicTextAlignPhysicalScopeLocal(styleId, parsedClass, dynamicStyleExpr, indent);
        _nodeExtScopes.Add(new NodeExtScopeFrame(extVar, null, null, null, null, null, null, null, null, null, physVar));
        return true;
    }

    private void PopNodeExtScope(bool pushed)
    {
        if (pushed && _nodeExtScopes.Count > 0)
        {
            _nodeExtScopes.RemoveAt(_nodeExtScopes.Count - 1);
        }
    }

    private bool TryEmitNodeExtForText(
        int styleId,
        ParsedClassAttribute parsedClass,
        string? dynamicStyleExpr,
        string keyArg,
        int indent,
        out string? extVar)
    {
        if (!HasInheritedNodeExt && !parsedClass.HasAnyNodeExt && dynamicStyleExpr is null)
        {
            extVar = null;
            return false;
        }

        extVar = EmitResolvedNodeExtLocal(styleId, parsedClass, dynamicStyleExpr, keyArg, indent, varSuffix: string.Empty);
        return true;
    }

    private string EmitResolvedNodeExtLocal(
        int styleId,
        ParsedClassAttribute parsedClass,
        string? dynamicStyleExpr,
        string keyArg,
        int indent,
        string varSuffix)
    {
        string extVar = "__ext" + styleId.ToString(CultureInfo.InvariantCulture) + varSuffix;
        NodeExtScopeFrame parent = _nodeExtScopes.Count > 0 ? _nodeExtScopes[_nodeExtScopes.Count - 1] : default;

        AppendIndent(indent);
        if (parent.DynamicVar is not null)
        {
            _renderBody.Append("global::Ravia.NodeExt ").Append(extVar).Append(" = ").Append(parent.DynamicVar).AppendLine(";");
        }
        else if (parent.HasAny)
        {
            _renderBody.Append("global::Ravia.NodeExt ").Append(extVar).AppendLine(" = default;");
            var inheritedDelta = new StyleDelta
            {
                FontFamily = parent.FontFamily,
                Italic = parent.Italic,
                Underline = parent.Underline,
                Strikethrough = parent.Strikethrough,
                TabularNums = parent.TabularNums,
                IgnoreTextScale = parent.IgnoreTextScale,
                TextAlign = parent.TextAlign,
                LetterSpacingPx = parent.LetterSpacingPx,
            };
            AppendIndent(indent);
            StyleCodeEmitter.AppendNodeExtPatchExpr(_renderBody, inheritedDelta);
            _renderBody.Append(".ApplyTo(ref ").Append(extVar).AppendLine(");");
        }
        else
        {
            _renderBody.Append("global::Ravia.NodeExt ").Append(extVar).AppendLine(" = default;");
        }

        // Apply base & conditional segments.
        for (int i = 0; i < parsedClass.Segments.Count; i++)
        {
            ClassSegment seg = parsedClass.Segments[i];
            if (!seg.IsConditional)
            {
                EmitApplyNodeExtDeltaIfAny(seg.Primary.Base, extVar, guardExpr: null, indent);
            }
            else
            {
                string condExpr = "(" + seg.ConditionExpression + ")";
                EmitApplyNodeExtDeltaIfAny(seg.Primary.Base, extVar, condExpr, indent);
                if (seg.FalseBranch is not null)
                {
                    EmitApplyNodeExtDeltaIfAny(seg.FalseBranch.Base, extVar, "!(" + seg.ConditionExpression + ")", indent);
                }
            }
        }

        // Apply responsive breakpoints in ascending sm..xl order.
        for (int b = 0; b < OrderedBreakpoints.Length; b++)
        {
            (TailwindBreakpoint bp, string bpEnum) = OrderedBreakpoints[b];
            EmitResponsiveNodeExtDeltas(parsedClass, bp, bpEnum, extVar, indent);
        }

        // Apply dynamic Style="@expr" if provided.
        if (dynamicStyleExpr is not null)
        {
            AppendIndent(indent);
            _renderBody.Append("global::Ravia.RaviaStyleMerge.ApplyNodeExt(ref ").Append(extVar)
                .Append(", ").Append(dynamicStyleExpr).AppendLine(");");
        }

        // Apply interactive state variants in hover -> focus -> active order.
        if (!string.Equals(keyArg, "0u", StringComparison.Ordinal))
        {
            EmitInteractiveNodeExtDeltas(parsedClass, "Hover", "IsHovered", extVar, keyArg, indent);
            EmitInteractiveNodeExtDeltas(parsedClass, "Focus", "IsFocused", extVar, keyArg, indent);
            EmitInteractiveNodeExtDeltas(parsedClass, "Active", "IsPressed", extVar, keyArg, indent);
        }

        return extVar;
    }

    private void EmitApplyNodeExtDeltaIfAny(StyleDelta delta, string extVar, string? guardExpr, int indent)
    {
        if (!delta.HasAnyNodeExt)
        {
            return;
        }

        AppendIndent(indent);
        if (guardExpr is not null)
        {
            _renderBody.Append("if (").Append(guardExpr).Append(") { ");
        }

        StyleCodeEmitter.AppendNodeExtPatchExpr(_renderBody, delta);
        _renderBody.Append(".ApplyTo(ref ").Append(extVar).Append(");");
        if (guardExpr is not null)
        {
            _renderBody.Append(" }");
        }

        _renderBody.AppendLine();
    }

    private void EmitResponsiveNodeExtDeltas(
        ParsedClassAttribute parsedClass,
        TailwindBreakpoint bp,
        string bpEnum,
        string extVar,
        int indent)
    {
        for (int i = 0; i < parsedClass.Segments.Count; i++)
        {
            ClassSegment seg = parsedClass.Segments[i];
            StyleDelta? tDelta = seg.Primary.GetBreakpoint(bp)?.Base;
            StyleDelta? fDelta = seg.FalseBranch?.GetBreakpoint(bp)?.Base;
            string bpGuard = $"b.IsBreakpointActive(global::Ravia.ResponsiveBreakpoints.{bpEnum})";
            if (!seg.IsConditional)
            {
                if (tDelta is { HasAnyNodeExt: true })
                {
                    EmitApplyNodeExtDeltaIfAny(tDelta, extVar, bpGuard, indent);
                }
            }
            else
            {
                if (tDelta is { HasAnyNodeExt: true })
                {
                    EmitApplyNodeExtDeltaIfAny(tDelta, extVar, $"{bpGuard} && ({seg.ConditionExpression})", indent);
                }

                if (fDelta is { HasAnyNodeExt: true })
                {
                    EmitApplyNodeExtDeltaIfAny(fDelta, extVar, $"{bpGuard} && !({seg.ConditionExpression})", indent);
                }
            }
        }
    }

    private void EmitInteractiveNodeExtDeltas(
        ParsedClassAttribute parsedClass,
        string stateSuffix,
        string stateCheckMethod,
        string extVar,
        string keyArg,
        int indent)
    {
        string stateGuard = $"b.{stateCheckMethod}(selfId.Value, {keyArg})";
        for (int i = 0; i < parsedClass.Segments.Count; i++)
        {
            ClassSegment seg = parsedClass.Segments[i];
            StyleDelta tDelta = SelectStateDelta(seg.Primary, stateSuffix);
            StyleDelta? fDelta = seg.FalseBranch is not null ? SelectStateDelta(seg.FalseBranch, stateSuffix) : null;
            if (!seg.IsConditional)
            {
                if (tDelta.HasAnyNodeExt)
                {
                    EmitApplyNodeExtDeltaIfAny(tDelta, extVar, stateGuard, indent);
                }
            }
            else
            {
                if (tDelta.HasAnyNodeExt)
                {
                    EmitApplyNodeExtDeltaIfAny(tDelta, extVar, $"{stateGuard} && ({seg.ConditionExpression})", indent);
                }

                if (fDelta is { HasAnyNodeExt: true })
                {
                    EmitApplyNodeExtDeltaIfAny(fDelta, extVar, $"{stateGuard} && !({seg.ConditionExpression})", indent);
                }
            }
        }
    }

    private bool TryParseSelectableAttribute(
        RazorAttributeNode attr,
        string tagName,
        ref string? selectableExpr)
    {
        if (!string.Equals(attr.Name, "Selectable", StringComparison.Ordinal))
        {
            return false;
        }

        selectableExpr = ParseBoolAttr(attr, "Selectable", tagName);
        return true;
    }

    private void EmitSelectableOptOutIfNeeded(string? selectableExpr, string? nodeVar, int indent)
    {
        if (selectableExpr is null || nodeVar is null)
        {
            return;
        }

        if (string.Equals(selectableExpr, "true", StringComparison.Ordinal))
        {
            return;
        }

        AppendIndent(indent);
        if (string.Equals(selectableExpr, "false", StringComparison.Ordinal))
        {
            _renderBody.Append("b.PushSelectionOptOut(").Append(nodeVar).AppendLine(", selfId.Value);");
        }
        else
        {
            _renderBody.Append("if (!(").Append(selectableExpr).Append(")) { b.PushSelectionOptOut(")
                .Append(nodeVar).AppendLine(", selfId.Value); }");
        }
    }

    private void EmitStandaloneSpanDiagnostic(RazorElementNode el)
    {
        _diagnostics.Add(new RazorDiagnosticInfo(
            "RAV036",
            el.Span,
            "<Span>",
            "'<Span>' may only appear inside a '<RichText>' element."));
    }

    private void EmitRichText(RazorElementNode el, int indent)
    {
        ParsedClassAttribute? parsedClass = null;
        string? dynamicStyleExpr = null;
        SourceSpan dynamicStyleSpan = default;
        string? explicitKeyExpr = null;
        string? ariaLabelExpr = null;
        string? testIdExpr = null;
        string? selectableExpr = null;
        string? heroKeyExpr = null;
        var boundEvents = new List<BoundEvent>();

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "Class", StringComparison.Ordinal))
            {
                parsedClass = ParseClassAttr(attr);
            }
            else if (TryParseDynamicStyleAttribute(attr, "RichText", ref dynamicStyleExpr, ref dynamicStyleSpan))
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
            else if (TryParseSelectableAttribute(attr, "RichText", ref selectableExpr))
            {
            }
            else if (TryBindEventAttribute(attr, boundEvents))
            {
            }
            else
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV004",
                    attr.Span,
                    $"Unsupported attribute '{attr.Name}' on Ravia primitive '<RichText>'."));
            }
        }

        parsedClass ??= new ParsedClassAttribute(new CompiledStyleSpec());

        int styleId = _styleCounter++;
        string stylePrefix = "Style_N" + styleId.ToString(CultureInfo.InvariantCulture);
        uint baseKey = ++_keyCounter;
        string stableKeyExpr = BuildStableKeyExpression(baseKey, explicitKeyExpr);
        ushort eventSlotId = RegisterBoundEvents(boundEvents, el.Span);
        string interactionFlagsExpr = ComputeInteractionFlagsExpr(false, boundEvents, parsedClass);

        SeedInheritedStaticTextDefaults(
            parsedClass,
            seedAllUnsetBase: true);
        bool needsTextDynamicFallback = NeedsInheritedDynamicTextFallback(parsedClass);

        AppendIndent(indent);
        _renderBody.AppendLine("{");
        int inner = indent + 4;

        string keyVar = "__k" + styleId.ToString(CultureInfo.InvariantCulture);
        AppendIndent(inner);
        _renderBody.Append("uint ").Append(keyVar).Append(" = ").Append(stableKeyExpr).AppendLine(";");
        EmitElementDiagnostics(el, baseKey, explicitKeyExpr, keyVar, inner);

        string styleArg = EmitStyleResolution(
            styleId,
            stylePrefix,
            parsedClass,
            isButton: false,
            isContainer: false,
            isText: true,
            forceLocalStyleVar: needsTextDynamicFallback || dynamicStyleExpr is not null,
            keyVar,
            inner,
            dynamicStyleExpr,
            dynamicStyleSpan);
        EmitEventBindingsIfNeeded(eventSlotId, keyVar, boundEvents, inner);

        string extArg = "default";
        if ((parsedClass.HasAnyPublicClass
                ? TryEmitInheritedNodeExtForPublicClassText(styleId, inner, out string? extVar)
                : TryEmitNodeExtForText(styleId, parsedClass, dynamicStyleExpr, keyVar, inner, out extVar)) &&
            extVar is not null)
        {
            extArg = "in " + extVar;
        }

        AppendLineDirective(_renderBody, el.Span);
        AppendIndent(inner);
        _renderBody.Append("b.BeginRichText(").Append(styleArg)
            .Append(", ").Append(extArg)
            .Append(", selfId.Value, ").Append(keyVar)
            .Append(", ").Append(interactionFlagsExpr)
            .Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture)).AppendLine(");");
        AppendLineHidden(_renderBody);

        EmitRichTextChildren(el.Children, inner);

        AppendIndent(inner);
        bool needsNodeVisuals = parsedClass.NeedsNodeAttachment || dynamicStyleExpr is not null || HasInheritedTextAlignPhysical;
        bool captureNode = ariaLabelExpr is not null || testIdExpr is not null || selectableExpr is not null || needsNodeVisuals || heroKeyExpr is not null;
        string? nodeVar = null;
        if (captureNode)
        {
            nodeVar = "__n" + styleId.ToString(CultureInfo.InvariantCulture);
            _renderBody.Append("uint ").Append(nodeVar).Append(" = ");
        }

        _renderBody.AppendLine("b.EndRichText();");
        EmitSetAccessibilityLabelIfNeeded(ariaLabelExpr, nodeVar, keyVar, inner, testIdExpr);
        EmitSelectableOptOutIfNeeded(selectableExpr, nodeVar, inner);
        EmitNodeVisualsAttachmentIfNeeded(styleId, parsedClass, dynamicStyleExpr, keyVar, nodeVar, inner, heroKeyExpr, isTextNode: true);

        AppendIndent(indent);
        _renderBody.AppendLine("}");
    }

    private void EmitRichTextChildren(EquatableArray<RazorNode> children, int indent)
    {
        for (int i = 0; i < children.Length; i++)
        {
            switch (children[i])
            {
                case RazorElementNode childEl when string.Equals(childEl.TagName, "Span", StringComparison.Ordinal):
                    EmitRichTextSpan(childEl, indent);
                    break;
                case RazorElementNode invalidEl:
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV036",
                        invalidEl.Span,
                        $"<{invalidEl.TagName}>",
                        "'<RichText>' may only contain '<Span>' elements, text, expressions, or control-flow blocks."));
                    break;
                case RazorTextNode textNode:
                    AppendIndent(indent);
                    _renderBody.Append("_ = b.AddRichTextSpan(\"").Append(EscapeCSharpString(textNode.Text)).AppendLine("\"u8);");
                    break;
                case RazorExpressionNode exprNode:
                    AppendLineDirective(_renderBody, exprNode.ExpressionSpan.Length > 0 ? exprNode.ExpressionSpan : exprNode.Span);
                    AppendIndent(indent);
                    if (exprNode.IsInterpolatedString)
                    {
                        _renderBody.Append("_ = b.AddRichTextSpan(").Append(exprNode.Expression).AppendLine(");");
                    }
                    else
                    {
                        _renderBody.Append("_ = b.AddRichTextSpan($\"{(").Append(exprNode.Expression).AppendLine(")}\");");
                    }

                    AppendLineHidden(_renderBody);
                    break;
                case RazorLineBreakNode:
                    AppendIndent(indent);
                    _renderBody.AppendLine("_ = b.AddRichTextSpan(\"\\n\"u8);");
                    break;
                case RazorIfNode ifNode:
                    EmitRichTextIf(ifNode, indent);
                    break;
                case RazorForEachNode feNode:
                    EmitRichTextForEach(feNode, indent);
                    break;
                case RazorForNode forNode:
                    EmitRichTextFor(forNode, indent);
                    break;
                case RazorSwitchNode swNode:
                    EmitRichTextSwitch(swNode, indent);
                    break;
            }
        }
    }

    private void EmitRichTextSpan(RazorElementNode el, int indent)
    {
        ParsedClassAttribute? parsedClass = null;
        var boundEvents = new List<BoundEvent>();

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "Class", StringComparison.Ordinal))
            {
                parsedClass = ParseClassAttr(attr);
                if (parsedClass.HasAnyPublicClass)
                {
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV036",
                        attr.Span,
                        attr.Value,
                        "'<Span>' inside '<RichText>' does not support public stylesheet classes; apply public classes to the enclosing '<RichText>' or '<Box>' instead."));
                }

                if (parsedClass.HasAnyNonSpanLayoutTokens)
                {
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV036",
                        attr.Span,
                        attr.Value,
                        "'<Span>' supports only inline typography utilities (font-*, text-*, tracking-*, italic, underline, line-through, tabular-nums); box-layout utilities are not allowed."));
                }

                if (parsedClass.HasAnyInteractiveVariant || parsedClass.HasAnyResponsive)
                {
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV036",
                        attr.Span,
                        attr.Value,
                        "'<Span>' does not support responsive or interactive variant prefixes."));
                }
            }
            else if (string.Equals(attr.Name, "OnClick", StringComparison.Ordinal))
            {
                _ = TryBindEventAttribute(attr, boundEvents);
            }
            else
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV036",
                    attr.Span,
                    attr.Name,
                    $"Unsupported attribute '{attr.Name}' on '<Span>'; only 'Class' and 'OnClick' are allowed."));
            }
        }

        for (int i = 0; i < el.Children.Length; i++)
        {
            if (el.Children[i] is not (RazorTextNode or RazorExpressionNode or RazorLineBreakNode))
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV036",
                    el.Children[i].Span,
                    "<Span>",
                    "'<Span>' may only contain inline text or '@expr' interpolations; child elements are not allowed."));
                return;
            }
        }

        parsedClass ??= new ParsedClassAttribute(new CompiledStyleSpec());
        RazorElementNode? prevPrimary = _currentPrimaryElement;
        _currentPrimaryElement = el;
        ushort linkSlotId;
        try
        {
            linkSlotId = RegisterBoundEvents(boundEvents, el.Span);
        }
        finally
        {
            _currentPrimaryElement = prevPrimary;
        }
        BoundEvent? keyedClick = null;
        for (int i = 0; i < boundEvents.Count; i++)
        {
            if (boundEvents[i].IsKeyedLambda)
            {
                keyedClick = boundEvents[i];
                break;
            }
        }

        int spanId = _styleCounter++;
        string spanVar = "__sp" + spanId.ToString(CultureInfo.InvariantCulture);

        AppendIndent(indent);
        _renderBody.Append("global::Ravia.RichTextSpan ").Append(spanVar).Append(" = ");
        if (!parsedClass.HasConditionals && !parsedClass.IsMultiSegment)
        {
            StyleCodeEmitter.AppendRichTextSpanExpr(_renderBody, parsedClass.Primary.Base, linkSlotId);
            _renderBody.AppendLine(";");
        }
        else
        {
            StyleCodeEmitter.AppendRichTextSpanExpr(_renderBody, new StyleDelta(), linkSlotId);
            _renderBody.AppendLine(";");
            for (int i = 0; i < parsedClass.Segments.Count; i++)
            {
                ClassSegment seg = parsedClass.Segments[i];
                if (!seg.IsConditional)
                {
                    EmitApplyRichTextSpanDelta(seg.Primary.Base, spanVar, guardExpr: null, indent);
                }
                else
                {
                    EmitApplyRichTextSpanDelta(seg.Primary.Base, spanVar, "(" + seg.ConditionExpression + ")", indent);
                    if (seg.FalseBranch is not null)
                    {
                        EmitApplyRichTextSpanDelta(seg.FalseBranch.Base, spanVar, "!(" + seg.ConditionExpression + ")", indent);
                    }
                }
            }
        }

        AppendLineDirective(_renderBody, el.Span);
        AppendIndent(indent);
        _renderBody.Append("_ = b.AddRichTextSpan(");
        AppendInlineTextArgument(_renderBody, el.Children);
        _renderBody.Append(", in ").Append(spanVar);
        if (keyedClick.HasValue)
        {
            _renderBody.Append(", ").Append(keyedClick.Value.KeyedArgExpr)
                .Append(", ").Append(keyedClick.Value.KeyedThunkName);
        }

        _renderBody.AppendLine(");");
        AppendLineHidden(_renderBody);
    }

    private void EmitApplyRichTextSpanDelta(StyleDelta d, string spanVar, string? guardExpr, int indent)
    {
        if (!d.TextColor.HasValue && !d.FontSize.HasValue && !d.LetterSpacingPx.HasValue &&
            !d.FontWeight.HasValue && d.FontFamily is null && !d.Italic.HasValue &&
            !d.Underline.HasValue && !d.Strikethrough.HasValue && !d.TabularNums.HasValue)
        {
            return;
        }

        AppendIndent(indent);
        if (guardExpr is not null)
        {
            _renderBody.Append("if (").Append(guardExpr).Append(") { ");
        }

        if (d.TextColor.HasValue)
        {
            _renderBody.Append(spanVar).Append(".Color = ");
            StyleCodeEmitter.AppendColorToken(_renderBody, d.TextColor.Value);
            _renderBody.Append("; ");
        }

        if (d.FontSize.HasValue)
        {
            _renderBody.Append(spanVar).Append(".FontSize = ").Append(StyleCodeEmitter.FormatFloat(d.FontSize.Value)).Append("; ");
        }

        if (d.LetterSpacingPx.HasValue)
        {
            _renderBody.Append(spanVar).Append(".LetterSpacingPx = ").Append(StyleCodeEmitter.FormatFloat(d.LetterSpacingPx.Value)).Append("; ");
        }

        if (d.FontWeight.HasValue)
        {
            _renderBody.Append(spanVar).Append(".FontWeight = ").Append(d.FontWeight.Value.ToString(CultureInfo.InvariantCulture)).Append("; ");
        }

        if (d.FontFamily is not null)
        {
            _renderBody.Append(spanVar).Append(".FontFamilyId = ").Append(StyleCodeEmitter.FormatFontFamilyIdExpr(d.FontFamily)).Append("; ");
        }

        if (d.Italic.HasValue)
        {
            _renderBody.Append(spanVar).Append(".SetItalic(").Append(d.Italic.Value ? "true" : "false").Append("); ");
        }

        if (d.Underline.HasValue)
        {
            _renderBody.Append(spanVar).Append(".SetUnderline(").Append(d.Underline.Value ? "true" : "false").Append("); ");
        }

        if (d.Strikethrough.HasValue)
        {
            _renderBody.Append(spanVar).Append(".SetStrikethrough(").Append(d.Strikethrough.Value ? "true" : "false").Append("); ");
        }

        if (d.TabularNums.HasValue)
        {
            _renderBody.Append(spanVar).Append(".SetTabularNums(").Append(d.TabularNums.Value ? "true" : "false").Append("); ");
        }

        if (guardExpr is not null)
        {
            _renderBody.Append('}');
        }

        _renderBody.AppendLine();
    }

    private void AppendInlineTextArgument(StringBuilder sb, EquatableArray<RazorNode> children)
    {
        if (children.IsEmpty)
        {
            sb.Append("\"\"u8");
        }
        else if (children.Length == 1 && children[0] is RazorTextNode staticText)
        {
            sb.Append('"').Append(EscapeCSharpString(staticText.Text)).Append("\"u8");
        }
        else if (children.Length == 1 && children[0] is RazorExpressionNode singleExpr && singleExpr.IsInterpolatedString)
        {
            sb.Append(singleExpr.Expression);
        }
        else
        {
            sb.Append("$\"");
            for (int i = 0; i < children.Length; i++)
            {
                if (children[i] is RazorTextNode t)
                {
                    sb.Append(EscapeInterpolatedLiteral(t.Text));
                }
                else if (children[i] is RazorLineBreakNode)
                {
                    sb.Append("\\n");
                }
                else if (children[i] is RazorExpressionNode expr)
                {
                    sb.Append("{(").Append(expr.Expression).Append(")}");
                }
            }

            sb.Append('"');
        }
    }

    private void EmitRichTextIf(RazorIfNode node, int indent)
    {
        for (int i = 0; i < node.Branches.Length; i++)
        {
            RazorIfBranch branch = node.Branches[i];
            AppendLineDirective(_renderBody, branch.ExpressionSpan.Length > 0 ? branch.ExpressionSpan : branch.Span);
            AppendIndent(indent);
            _renderBody.Append(i == 0 ? "if (" : "else if (").Append(branch.Condition).AppendLine(")");
            AppendLineHidden(_renderBody);
            AppendIndent(indent);
            _renderBody.AppendLine("{");
            EmitRichTextChildren(branch.Body, indent + 4);
            AppendIndent(indent);
            _renderBody.AppendLine("}");
        }

        if (!node.ElseBody.IsEmpty)
        {
            AppendIndent(indent);
            _renderBody.AppendLine("else");
            AppendIndent(indent);
            _renderBody.AppendLine("{");
            EmitRichTextChildren(node.ElseBody, indent + 4);
            AppendIndent(indent);
            _renderBody.AppendLine("}");
        }
    }

    private void EmitRichTextForEach(RazorForEachNode node, int indent)
    {
        AppendLineDirective(_renderBody, node.Span);
        AppendIndent(indent);
        _renderBody.Append("foreach (").Append(node.Header).AppendLine(")");
        AppendLineHidden(_renderBody);
        AppendIndent(indent);
        _renderBody.AppendLine("{");
        int savedLocalCount = _scopedLocalVars.Count;
        AppendLoopVariableNames(isForEach: true, node.Header, _scopedLocalVars);
        EmitRichTextChildren(node.Body, indent + 4);
        if (_scopedLocalVars.Count > savedLocalCount)
        {
            _scopedLocalVars.RemoveRange(savedLocalCount, _scopedLocalVars.Count - savedLocalCount);
        }

        AppendIndent(indent);
        _renderBody.AppendLine("}");
    }

    private void EmitRichTextFor(RazorForNode node, int indent)
    {
        AppendLineDirective(_renderBody, node.Span);
        AppendIndent(indent);
        _renderBody.Append("for (").Append(node.Header).AppendLine(")");
        AppendLineHidden(_renderBody);
        AppendIndent(indent);
        _renderBody.AppendLine("{");
        int savedLocalCount = _scopedLocalVars.Count;
        AppendLoopVariableNames(isForEach: false, node.Header, _scopedLocalVars);
        EmitRichTextChildren(node.Body, indent + 4);
        if (_scopedLocalVars.Count > savedLocalCount)
        {
            _scopedLocalVars.RemoveRange(savedLocalCount, _scopedLocalVars.Count - savedLocalCount);
        }

        AppendIndent(indent);
        _renderBody.AppendLine("}");
    }

    private void EmitRichTextSwitch(RazorSwitchNode node, int indent)
    {
        AppendLineDirective(_renderBody, node.ExpressionSpan.Length > 0 ? node.ExpressionSpan : node.Span);
        AppendIndent(indent);
        _renderBody.Append("switch (").Append(node.Expression).AppendLine(")");
        AppendLineHidden(_renderBody);
        AppendIndent(indent);
        _renderBody.AppendLine("{");
        for (int i = 0; i < node.Sections.Length; i++)
        {
            RazorSwitchSection sec = node.Sections[i];
            for (int l = 0; l < sec.CaseLabels.Length; l++)
            {
                AppendIndent(indent + 4);
                _renderBody.AppendLine(sec.CaseLabels[l]);
            }

            AppendIndent(indent + 4);
            _renderBody.AppendLine("{");
            EmitRichTextChildren(sec.Body, indent + 8);
            AppendIndent(indent + 8);
            _renderBody.AppendLine("break;");
            AppendIndent(indent + 4);
            _renderBody.AppendLine("}");
        }

        AppendIndent(indent);
        _renderBody.AppendLine("}");
    }

    private void EmitSelectionContainer(RazorElementNode el, bool isOptOut, int indent)
    {
        string tagName = isOptOut ? "SelectionOptOut" : "SelectionArea";
        ParsedClassAttribute? parsedClass = null;
        string? dynamicStyleExpr = null;
        SourceSpan dynamicStyleSpan = default;
        string? explicitKeyExpr = null;
        string? ariaLabelExpr = null;
        string? testIdExpr = null;

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "Class", StringComparison.Ordinal))
            {
                parsedClass = ParseClassAttr(attr);
            }
            else if (TryParseDynamicStyleAttribute(attr, tagName, ref dynamicStyleExpr, ref dynamicStyleSpan))
            {
            }
            else if (string.Equals(attr.Name, "@key", StringComparison.Ordinal))
            {
                explicitKeyExpr = attr.Value;
            }
            else if (TryParseNodeMetadataAttribute(attr, ref ariaLabelExpr, ref testIdExpr))
            {
            }
            else
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV004",
                    attr.Span,
                    $"Unsupported attribute '{attr.Name}' on Ravia primitive '<{tagName}>'."));
            }
        }

        parsedClass ??= new ParsedClassAttribute(new CompiledStyleSpec());
        int styleId = _styleCounter++;
        string stylePrefix = "Style_N" + styleId.ToString(CultureInfo.InvariantCulture);
        uint baseKey = ++_keyCounter;
        string stableKeyExpr = BuildStableKeyExpression(baseKey, explicitKeyExpr);
        SeedInheritedStaticTextDefaults(
            parsedClass,
            seedAllUnsetBase: dynamicStyleExpr is not null || parsedClass.HasAnyResponsive);

        AppendIndent(indent);
        _renderBody.AppendLine("{");
        int inner = indent + 4;

        string keyVar = "__k" + styleId.ToString(CultureInfo.InvariantCulture);
        AppendIndent(inner);
        _renderBody.Append("uint ").Append(keyVar).Append(" = ").Append(stableKeyExpr).AppendLine(";");
        EmitElementDiagnostics(el, baseKey, explicitKeyExpr, keyVar, inner);

        string styleVar = "__s" + styleId.ToString(CultureInfo.InvariantCulture);
        string styleArg = EmitStyleResolution(
            styleId,
            stylePrefix,
            parsedClass,
            isButton: false,
            isContainer: true,
            isText: false,
            forceLocalStyleVar: dynamicStyleExpr is not null,
            keyVar,
            inner,
            dynamicStyleExpr,
            dynamicStyleSpan);

        AppendLineDirective(_renderBody, el.Span);
        AppendIndent(inner);
        bool needsNodeVisuals = parsedClass.NeedsNodeAttachment || dynamicStyleExpr is not null;
        string? nodeVar = EmitAccessibilityCapturePrefix(ariaLabelExpr, styleId, testIdExpr, forceCapture: needsNodeVisuals);
        _renderBody.Append(isOptOut ? "b.BeginSelectionOptOut(" : "b.BeginSelectionArea(")
            .Append(styleArg).Append(", selfId.Value, ").Append(keyVar).AppendLine(");");
        AppendLineHidden(_renderBody);
        EmitSetAccessibilityLabelIfNeeded(ariaLabelExpr, nodeVar, keyVar, inner, testIdExpr);
        EmitNodeVisualsAttachmentIfNeeded(styleId, parsedClass, dynamicStyleExpr, keyVar, nodeVar, inner);

        KeyScopeFrame? shadowed = explicitKeyExpr is not null ? PushExplicitKeyScope(keyVar) : null;
        bool pushedText = PushTextStyleScope(stylePrefix, styleVar, parsedClass, hasDynamicStyle: dynamicStyleExpr is not null);
        bool pushedNodeExt = PushNodeExtScope(styleId, parsedClass, dynamicStyleExpr, inner);
        _enclosingElementKeys.Add(keyVar);
        EmitNodeList(el.Children, inner);
        _enclosingElementKeys.RemoveAt(_enclosingElementKeys.Count - 1);
        PopNodeExtScope(pushedNodeExt);
        if (pushedText) _textStyleScopes.RemoveAt(_textStyleScopes.Count - 1);
        if (explicitKeyExpr is not null) PopExplicitKeyScope(shadowed);

        AppendIndent(inner);
        _renderBody.AppendLine(isOptOut ? "b.EndSelectionOptOut();" : "b.EndSelectionArea();");
        AppendIndent(indent);
        _renderBody.AppendLine("}");
    }
}
