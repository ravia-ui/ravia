using System.Globalization;
using System.Text;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private void EmitChildComponent(RazorElementNode el, int indent)
    {
        if (!IsValidMethodPath(el.TagName))
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV003",
                el.Span,
                $"Invalid component type name '<{el.TagName}>'; custom component tags must be valid C# identifiers or namespace-qualified type names."));
            return;
        }

        bool hasMetadata = _components.TryResolveComponent(el.TagName, _doc.Namespace, _doc.Usings, out ComponentDescriptor desc);

        uint callSiteId = ++_callSiteCounter;
        string? explicitKeyExpr = null;
        string? componentContextIdent = null;
        RazorAttributeNode? classAttr = null;
        var paramAttrs = new List<RazorAttributeNode>();

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "@key", StringComparison.Ordinal))
            {
                explicitKeyExpr = attr.Value;
            }
            else if (string.Equals(attr.Name, "Class", StringComparison.Ordinal))
            {
                classAttr = attr;
            }
            else if (string.Equals(attr.Name, "Context", StringComparison.Ordinal) &&
                     !el.Children.IsEmpty &&
                     hasMetadata &&
                     desc.TryGetFragment("ChildContent", out FragmentSlotDescriptor ccSlot) &&
                     ccSlot.IsTyped)
            {
                string trimmedCtx = attr.Value.Trim();
                if (!IsValidCSharpIdentifier(trimmedCtx))
                {
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV004",
                        attr.Span,
                        $"Invalid 'Context' identifier '{attr.Value}' on '<{el.TagName}>'."));
                }
                else
                {
                    componentContextIdent = trimmedCtx;
                }
            }
            else if (attr.Name.StartsWith("@", StringComparison.Ordinal))
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV004",
                    attr.Span,
                    $"Unsupported directive attribute '{attr.Name}' on component '<{el.TagName}>'."));
            }
            else if (!IsValidCSharpIdentifier(attr.Name))
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV004",
                    attr.Span,
                    $"Invalid parameter name '{attr.Name}' on component '<{el.TagName}>'; parameter names must be valid C# identifiers."));
            }
            else
            {
                paramAttrs.Add(attr);
            }
        }

        string? styleOverrideExpr = null;
        if (classAttr is not null)
        {
            if (hasMetadata && !desc.HasStyleOverrideParameter)
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV026", classAttr.Span, el.TagName));
            }
            else
            {
                styleOverrideExpr = EmitCustomComponentClassOverride(el.TagName, classAttr);
            }
        }

        // Resolve fragment slots (implicit ChildContent or explicit named slots).
        var boundFragments = new List<BoundFragmentSlot>();
        if (!el.Children.IsEmpty)
        {
            CollectChildFragments(el, hasMetadata, desc, componentContextIdent, boundFragments);
        }

        // Check for duplicate assignment between attribute and child slot.
        for (int i = 0; i < boundFragments.Count; i++)
        {
            string slotName = boundFragments[i].Slot.Name;
            for (int j = 0; j < paramAttrs.Count; j++)
            {
                if (string.Equals(paramAttrs[j].Name, slotName, StringComparison.Ordinal))
                {
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV024",
                        paramAttrs[j].Span,
                        el.TagName,
                        $"Fragment parameter '{slotName}' cannot be specified as both an attribute and a child slot."));
                }
            }
        }

        string childKeyExpr = explicitKeyExpr is not null || _keyScopes.Count > 0
            ? BuildStableKeyExpression(callSiteId, explicitKeyExpr)
            : "0u";

        string idSuffix = callSiteId.ToString(CultureInfo.InvariantCulture);
        string childVar = "__child" + idSuffix;
        string childIdVar = "__childId" + idSuffix;
        string keyVar = "__childKey" + idSuffix;
        string changedVar = "__childChanged" + idSuffix;

        AppendIndent(indent);
        _renderBody.AppendLine("{");
        int inner = indent + 4;

        AppendIndent(inner);
        _renderBody.Append("uint ").Append(keyVar).Append(" = ").Append(childKeyExpr).AppendLine(";");
        AppendIndent(inner);
        _renderBody.Append("if (!b.TryGetChild<").Append(el.TagName).Append(">(selfId, ")
            .Append(idSuffix).Append("u, ").Append(keyVar).Append(", out ")
            .Append(el.TagName).Append("? ").Append(childVar)
            .Append(", out global::Ravia.ComponentId ").Append(childIdVar).AppendLine("))");
        AppendIndent(inner);
        _renderBody.AppendLine("{");
        AppendIndent(inner + 4);
        _renderBody.Append(childVar).Append(" = new ").Append(el.TagName).AppendLine("();");
        AppendIndent(inner + 4);
        _renderBody.Append(childIdVar).Append(" = b.MountChild(selfId, ").Append(idSuffix)
            .Append("u, ").Append(keyVar).Append(", ").Append(childVar).AppendLine(");");
        AppendIndent(inner);
        _renderBody.AppendLine("}");

        AppendIndent(inner);
        _renderBody.Append("bool ").Append(changedVar).AppendLine(" = false;");

        if (styleOverrideExpr is not null)
        {
            string styleValVar = "__p" + idSuffix + "_style";
            AppendIndent(inner);
            _renderBody.Append("if (global::Ravia.RaviaParameterComparer.For(")
                .Append(childVar).Append(".Style).HasChanged(").Append(styleOverrideExpr)
                .Append(", out var ").Append(styleValVar).AppendLine("))");
            AppendIndent(inner);
            _renderBody.AppendLine("{");
            AppendIndent(inner + 4);
            _renderBody.Append(childVar).Append(".Style = ").Append(styleValVar).AppendLine(";");
            AppendIndent(inner + 4);
            _renderBody.Append(changedVar).AppendLine(" = true;");
            AppendIndent(inner);
            _renderBody.AppendLine("}");
        }

        for (int i = 0; i < paramAttrs.Count; i++)
        {
            RazorAttributeNode attr = paramAttrs[i];
            string valVar = "__p" + idSuffix + "_" + i.ToString(CultureInfo.InvariantCulture);
            string valueExpr = attr.ValueKind == RazorAttributeValueKind.Expression
                ? attr.Value
                : "\"" + EscapeCSharpString(attr.Value) + "\"";

            AppendIndent(inner);
            _renderBody.Append("if (global::Ravia.RaviaParameterComparer.For(")
                .Append(childVar).Append('.').Append(attr.Name).Append(").HasChanged(").Append(valueExpr)
                .Append(", out var ").Append(valVar).AppendLine("))");
            AppendIndent(inner);
            _renderBody.AppendLine("{");
            AppendIndent(inner + 4);
            _renderBody.Append(childVar).Append('.').Append(attr.Name).Append(" = ").Append(valVar).AppendLine(";");
            AppendIndent(inner + 4);
            _renderBody.Append(changedVar).AppendLine(" = true;");
            AppendIndent(inner);
            _renderBody.AppendLine("}");
        }

        for (int i = 0; i < boundFragments.Count; i++)
        {
            BoundFragmentSlot bound = boundFragments[i];
            string thunkName = EmitLiftedFragmentMethods(bound);
            string fragValVar = "__p" + idSuffix + "_f" + i.ToString(CultureInfo.InvariantCulture);
            string fragType = bound.Slot.IsTyped
                ? $"global::Ravia.RenderFragment<{bound.Slot.ContextTypeName}>"
                : "global::Ravia.RenderFragment";
            string fragCtor = $"new {fragType}(this, selfId, {thunkName}, {keyVar})";

            AppendIndent(inner);
            _renderBody.Append("if (global::Ravia.RaviaParameterComparer.For(")
                .Append(childVar).Append('.').Append(bound.Slot.Name).Append(").HasChanged(").Append(fragCtor)
                .Append(", out var ").Append(fragValVar).AppendLine("))");
            AppendIndent(inner);
            _renderBody.AppendLine("{");
            AppendIndent(inner + 4);
            _renderBody.Append(childVar).Append('.').Append(bound.Slot.Name).Append(" = ").Append(fragValVar).AppendLine(";");
            AppendIndent(inner + 4);
            _renderBody.Append(changedVar).AppendLine(" = true;");
            AppendIndent(inner);
            _renderBody.AppendLine("}");
        }

        // Passing any fragment (or a RenderFragment attribute expression) bypasses child memoization
        // without triggering spurious OnParametersSet() when parent state referenced by the fragment changes.
        bool forceRender = boundFragments.Count > 0 || HasFragmentParamAttribute(hasMetadata, desc, paramAttrs);
        AppendIndent(inner);
        _renderBody.Append("b.RenderChild(").Append(childVar).Append(", ").Append(childIdVar)
            .Append(", ").Append(changedVar);
        if (forceRender)
        {
            _renderBody.Append(", forceRender: true");
        }

        _renderBody.AppendLine(");");

        AppendIndent(indent);
        _renderBody.AppendLine("}");
    }

    private static bool HasFragmentParamAttribute(
        bool hasMetadata,
        ComponentDescriptor desc,
        List<RazorAttributeNode> paramAttrs)
    {
        if (!hasMetadata)
        {
            return false;
        }

        for (int i = 0; i < paramAttrs.Count; i++)
        {
            if (desc.TryGetFragment(paramAttrs[i].Name, out _))
            {
                return true;
            }
        }

        return false;
    }

    private string? EmitCustomComponentClassOverride(string tagName, RazorAttributeNode classAttr)
    {
        SourceSpan valueSpan = classAttr.ValueSpan.Length > 0 ? classAttr.ValueSpan : classAttr.Span;
        ParsedClassAttribute parsed = TailwindParser.ParseClassAttribute(classAttr.Value, valueSpan, _diagnostics);

        if (parsed.Primary.HasAnyVariant || (parsed.FalseBranch is not null && parsed.FalseBranch.HasAnyVariant))
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV025", classAttr.Span, tagName));
            return null;
        }

        int styleId = _styleCounter++;
        string prefix = "StyleOverride_N" + styleId.ToString(CultureInfo.InvariantCulture);

        if (!parsed.IsConditional)
        {
            StyleCodeEmitter.EmitStyleOverrideMethod(_styleMethods, prefix, parsed.Primary.Base);
            string args = parsed.Primary.Base.HasAnySafePadding ? "in b.SafeAreaInsets" : string.Empty;
            return $"{prefix}({args})";
        }

        string trueMethod = prefix + "_T";
        string falseMethod = prefix + "_F";
        StyleCodeEmitter.EmitStyleOverrideMethod(_styleMethods, trueMethod, parsed.Primary.Base);
        StyleCodeEmitter.EmitStyleOverrideMethod(_styleMethods, falseMethod, parsed.FalseBranch!.Base);
        string trueArgs = parsed.Primary.Base.HasAnySafePadding ? "in b.SafeAreaInsets" : string.Empty;
        string falseArgs = parsed.FalseBranch.Base.HasAnySafePadding ? "in b.SafeAreaInsets" : string.Empty;
        return $"(({parsed.ConditionExpression}) ? {trueMethod}({trueArgs}) : {falseMethod}({falseArgs}))";
    }

    private void CollectChildFragments(
        RazorElementNode el,
        bool hasMetadata,
        ComponentDescriptor desc,
        string? componentContextIdent,
        List<BoundFragmentSlot> boundFragments)
    {
        if (!hasMetadata)
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV024",
                el.Children[0].Span,
                el.TagName,
                $"Component '<{el.TagName}>' does not declare any RenderFragment [Parameter] slots (or could not be resolved)."));
            return;
        }

        var namedSlotNodes = new List<(RazorElementNode Element, FragmentSlotDescriptor Slot)>();
        var bareNodes = new List<RazorNode>();
        var seenSlotNames = new HashSet<string>(StringComparer.Ordinal);

        for (int i = 0; i < el.Children.Length; i++)
        {
            RazorNode child = el.Children[i];
            if (child is RazorTextNode text && string.IsNullOrWhiteSpace(text.Text))
            {
                continue;
            }

            if (child is RazorElementNode childEl && desc.TryGetFragment(childEl.TagName, out FragmentSlotDescriptor matchedSlot))
            {
                namedSlotNodes.Add((childEl, matchedSlot));
            }
            else
            {
                bareNodes.Add(child);
            }
        }

        if (namedSlotNodes.Count > 0 && bareNodes.Count > 0)
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV024",
                bareNodes[0].Span,
                el.TagName,
                "Cannot mix named fragment slot elements with bare child content; wrap bare content in '<ChildContent>...</ChildContent>' or use named slots exclusively."));
            return;
        }

        if (namedSlotNodes.Count > 0)
        {
            for (int i = 0; i < namedSlotNodes.Count; i++)
            {
                RazorElementNode slotEl = namedSlotNodes[i].Element;
                FragmentSlotDescriptor slot = namedSlotNodes[i].Slot;

                if (!seenSlotNames.Add(slot.Name))
                {
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV024",
                        slotEl.Span,
                        el.TagName,
                        $"Duplicate fragment slot '<{slot.Name}>'."));
                    continue;
                }

                string contextIdent = "context";
                for (int a = 0; a < slotEl.Attributes.Length; a++)
                {
                    RazorAttributeNode attr = slotEl.Attributes[a];
                    if (string.Equals(attr.Name, "Context", StringComparison.Ordinal))
                    {
                        if (!slot.IsTyped)
                        {
                            _diagnostics.Add(new RazorDiagnosticInfo(
                                "RAV004",
                                attr.Span,
                                $"'Context' attribute is only valid on typed RenderFragment<T> slot '<{slot.Name}>' of '<{el.TagName}>'."));
                        }
                        else
                        {
                            string trimmed = attr.Value.Trim();
                            if (!IsValidCSharpIdentifier(trimmed))
                            {
                                _diagnostics.Add(new RazorDiagnosticInfo(
                                    "RAV004",
                                    attr.Span,
                                    $"Invalid 'Context' identifier '{attr.Value}' on fragment slot '<{slot.Name}>'."));
                            }
                            else
                            {
                                contextIdent = trimmed;
                            }
                        }
                    }
                    else
                    {
                        _diagnostics.Add(new RazorDiagnosticInfo(
                            "RAV004",
                            attr.Span,
                            $"Unsupported attribute '{attr.Name}' on fragment slot '<{slot.Name}>' of '<{el.TagName}>'."));
                    }
                }

                boundFragments.Add(new BoundFragmentSlot(slot, slotEl.Children, contextIdent));
            }

            return;
        }

        // Only bare children present -> implicit ChildContent.
        if (bareNodes.Count == 0)
        {
            return;
        }

        if (!desc.TryGetFragment("ChildContent", out FragmentSlotDescriptor childContentSlot))
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV024",
                bareNodes[0].Span,
                el.TagName,
                $"Component '<{el.TagName}>' does not declare '[Parameter] public RenderFragment ChildContent {{ get; set; }}' (or a matching named fragment slot)."));
            return;
        }

        boundFragments.Add(new BoundFragmentSlot(
            childContentSlot,
            EquatableArray<RazorNode>.FromList(bareNodes),
            componentContextIdent ?? "context"));
    }

    private string EmitLiftedFragmentMethods(BoundFragmentSlot bound)
    {
        int fragId = _fragmentCounter++;
        string suffix = fragId.ToString(CultureInfo.InvariantCulture);
        string thunkName = "__FragThunk_" + suffix;
        string bodyName = "__FragBody_" + suffix;

        // Isolate emitter state stacks so the lifted method cannot reference outer Render() locals.
        StringBuilder savedBody = _renderBody;
        var savedTextScopes = new List<TextStyleScopeFrame>(_textStyleScopes);
        var savedEnclosingKeys = new List<string>(_enclosingElementKeys);
        var savedKeyScopes = new List<KeyScopeFrame>(_keyScopes);
        var savedContextVars = new List<string>(_activeContextVars);

        var fragBody = new StringBuilder(512);
        try
        {
            _renderBody = fragBody;
            _textStyleScopes.Clear();
            _enclosingElementKeys.Clear();
            _keyScopes.Clear();
            _keyScopes.Add(new KeyScopeFrame(isExplicitKey: true, "__scopeKey"));
            _activeContextVars.Clear();
            if (bound.Slot.IsTyped)
            {
                _activeContextVars.Add(bound.ContextIdentifier);
            }

            EmitNodeList(bound.Children, indent: 8);
        }
        finally
        {
            _renderBody = savedBody;
            _textStyleScopes.Clear();
            _textStyleScopes.AddRange(savedTextScopes);
            _enclosingElementKeys.Clear();
            _enclosingElementKeys.AddRange(savedEnclosingKeys);
            _keyScopes.Clear();
            _keyScopes.AddRange(savedKeyScopes);
            _activeContextVars.Clear();
            _activeContextVars.AddRange(savedContextVars);
        }

        if (bound.Slot.IsTyped)
        {
            string ctxType = bound.Slot.ContextTypeName!;
            string ctxIdent = bound.ContextIdentifier;
            _fragmentMethods.Append("    private static void ").Append(thunkName)
                .Append("(object __owner, scoped ref global::Ravia.FrameBuilder b, global::Ravia.ComponentId selfId, uint __scopeKey, in ")
                .Append(ctxType).Append(' ').Append(ctxIdent).AppendLine(")");
            _fragmentMethods.Append("        => ((").Append(_doc.ComponentName).Append(")__owner).")
                .Append(bodyName).Append("(ref b, selfId, __scopeKey, in ").Append(ctxIdent).AppendLine(");");
            _fragmentMethods.AppendLine();
            _fragmentMethods.Append("    private void ").Append(bodyName)
                .Append("(scoped ref global::Ravia.FrameBuilder b, global::Ravia.ComponentId selfId, uint __scopeKey, in ")
                .Append(ctxType).Append(' ').Append(ctxIdent).AppendLine(")");
        }
        else
        {
            _fragmentMethods.Append("    private static void ").Append(thunkName)
                .AppendLine("(object __owner, scoped ref global::Ravia.FrameBuilder b, global::Ravia.ComponentId selfId, uint __scopeKey)");
            _fragmentMethods.Append("        => ((").Append(_doc.ComponentName).Append(")__owner).")
                .Append(bodyName).AppendLine("(ref b, selfId, __scopeKey);");
            _fragmentMethods.AppendLine();
            _fragmentMethods.Append("    private void ").Append(bodyName)
                .AppendLine("(scoped ref global::Ravia.FrameBuilder b, global::Ravia.ComponentId selfId, uint __scopeKey)");
        }

        _fragmentMethods.AppendLine("    {");
        _fragmentMethods.Append(fragBody);
        _fragmentMethods.AppendLine("    }");
        _fragmentMethods.AppendLine();

        return thunkName;
    }

    private void EmitInlineRunWithFragments(EquatableArray<RazorNode> nodes, int start, int length, int indent)
    {
        if (!_hasSelfDescriptor || _selfDescriptor.Fragments.IsEmpty)
        {
            EmitBareTextRun(nodes, start, length, indent);
            return;
        }

        // Fast check: does this run contain any standalone fragment invocation?
        bool hasAnyFragment = false;
        for (int i = 0; i < length; i++)
        {
            if (nodes[start + i] is RazorExpressionNode expr &&
                TryMatchSelfFragmentInvocation(expr, out _, out _))
            {
                hasAnyFragment = true;
                break;
            }
        }

        if (!hasAnyFragment)
        {
            EmitBareTextRun(nodes, start, length, indent);
            return;
        }

        var textSegment = new List<RazorNode>();
        for (int i = 0; i < length; i++)
        {
            RazorNode node = nodes[start + i];
            if (node is RazorExpressionNode expr &&
                TryMatchSelfFragmentInvocation(expr, out FragmentSlotDescriptor slot, out string? argExpr))
            {
                FlushTrimmedTextSegment(textSegment, trimEnd: true, indent);
                EmitSelfFragmentInvocation(slot, argExpr, indent);
            }
            else
            {
                textSegment.Add(node);
            }
        }

        FlushTrimmedTextSegment(textSegment, trimEnd: false, indent);
    }

    private void FlushTrimmedTextSegment(List<RazorNode> segment, bool trimEnd, int indent)
    {
        if (segment.Count == 0)
        {
            return;
        }

        // Trim whitespace adjacent to fragment invocations so `@Header\n@ChildContent` emits no stray " " text nodes.
        while (segment.Count > 0 && segment[0] is RazorTextNode headText && string.IsNullOrWhiteSpace(headText.Text))
        {
            segment.RemoveAt(0);
        }

        while (segment.Count > 0 && segment[segment.Count - 1] is RazorTextNode tailText && string.IsNullOrWhiteSpace(tailText.Text))
        {
            segment.RemoveAt(segment.Count - 1);
        }

        if (segment.Count == 0)
        {
            return;
        }

        if (segment[0] is RazorTextNode firstText)
        {
            string trimmedStart = firstText.Text.TrimStart();
            if (trimmedStart.Length != firstText.Text.Length)
            {
                segment[0] = firstText with { Text = trimmedStart };
            }
        }

        if (trimEnd && segment[segment.Count - 1] is RazorTextNode lastText)
        {
            string trimmedEnd = lastText.Text.TrimEnd();
            if (trimmedEnd.Length != lastText.Text.Length)
            {
                segment[segment.Count - 1] = lastText with { Text = trimmedEnd };
            }
        }

        string styleArg = ResolveInheritedTextStyleArg();
        uint textKey = ++_keyCounter;
        string textKeyExpr = BuildStableKeyExpression(textKey, explicitKeyExpr: null);
        EmitTextCall(styleArg, EquatableArray<RazorNode>.FromList(segment), textKeyExpr, "global::Ravia.InteractionFlags.None", 0, indent);
        segment.Clear();
    }

    private bool TryMatchSelfFragmentInvocation(
        RazorExpressionNode expr,
        out FragmentSlotDescriptor slot,
        out string? argExpr)
    {
        slot = default;
        argExpr = null;

        string trimmed = expr.Expression.Trim();
        if (trimmed.Length == 0)
        {
            return false;
        }

        // Case 1: Untyped fragment `@ChildContent` / `@Header`
        if (IsValidCSharpIdentifier(trimmed))
        {
            if (_selfDescriptor.TryGetFragment(trimmed, out FragmentSlotDescriptor candidate) && !candidate.IsTyped)
            {
                slot = candidate;
                return true;
            }

            return false;
        }

        // Case 2: Typed fragment `@Controls(ctx)` / `@ItemTemplate(item)`
        int openParen = trimmed.IndexOf('(');
        if (openParen <= 0 || trimmed[trimmed.Length - 1] != ')')
        {
            return false;
        }

        string name = trimmed.Substring(0, openParen).Trim();
        if (!IsValidCSharpIdentifier(name))
        {
            return false;
        }

        // Ensure the opening '(' balances cleanly to the final ')', ignoring parens inside string/char literals.
        int depth = 0;
        bool inString = false;
        bool inChar = false;
        bool escaped = false;
        for (int i = openParen; i < trimmed.Length; i++)
        {
            char c = trimmed[i];
            if (escaped)
            {
                escaped = false;
                continue;
            }

            if (inString)
            {
                if (c == '\\') escaped = true;
                else if (c == '"') inString = false;
                continue;
            }

            if (inChar)
            {
                if (c == '\\') escaped = true;
                else if (c == '\'') inChar = false;
                continue;
            }

            if (c == '"')
            {
                inString = true;
                continue;
            }

            if (c == '\'')
            {
                inChar = true;
                continue;
            }

            if (c == '(') depth++;
            else if (c == ')')
            {
                depth--;
                if (depth == 0 && i < trimmed.Length - 1)
                {
                    return false;
                }
            }
        }

        if (depth != 0)
        {
            return false;
        }

        if (_selfDescriptor.TryGetFragment(name, out FragmentSlotDescriptor typedCandidate) && typedCandidate.IsTyped)
        {
            string innerArg = trimmed.Substring(openParen + 1, trimmed.Length - openParen - 2).Trim();
            if (innerArg.Length == 0)
            {
                return false;
            }

            slot = typedCandidate;
            argExpr = innerArg;
            return true;
        }

        return false;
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

    private void EmitContextCommandBindingsIfNeeded(
        ushort eventSlotId,
        string keyArg,
        List<BoundEvent> boundEvents,
        int indent)
    {
        if (eventSlotId == 0 || _activeContextVars.Count == 0 || boundEvents.Count == 0)
        {
            return;
        }

        for (int i = 0; i < boundEvents.Count; i++)
        {
            BoundEvent ev = boundEvents[i];
            if (!IsContextCommandHandler(ev.HandlerName))
            {
                continue;
            }

            AppendIndent(indent);
            _renderBody.Append("b.BindContextCommand(selfId, ")
                .Append(keyArg)
                .Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture))
                .Append(", global::Ravia.UiEventKind.").Append(ev.EventKind)
                .Append(", ").Append(ev.HandlerName).AppendLine(");");
        }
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
