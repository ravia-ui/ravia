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

        var passedAttrNames = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < el.Attributes.Length; i++)
        {
            passedAttrNames.Add(el.Attributes[i].Name);
        }

        bool hasMetadata = _components.TryResolveComponent(
            el.TagName,
            _doc.Namespace,
            _doc.Usings,
            passedAttrNames,
            out ComponentDescriptor desc,
            out bool isAmbiguousGeneric,
            out bool isCrossAssemblyAmbiguous);
        if (isCrossAssemblyAmbiguous)
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV003",
                el.Span,
                $"Ambiguous component reference '<{el.TagName}>': multiple referenced assemblies define a matching component with the same name and namespace."));
            return;
        }

        if (isAmbiguousGeneric)
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV047",
                el.Span,
                el.TagName,
                "multiple generic component overloads match; specify explicit type argument attributes (e.g. TItem=\"...\")"));
            return;
        }

        uint callSiteId = ++_callSiteCounter;
        RecordChildComponentDiagnostics(callSiteId, el);
        string? explicitKeyExpr = null;
        string? componentContextIdent = null;
        RazorAttributeNode? classAttr = null;
        RazorAttributeNode? styleAttr = null;
        RazorAttributeNode? refAttr = null;
        var paramAttrs = new List<RazorAttributeNode>();
        var bindParams = new List<BoundComponentBind>();
        var boundBindProps = new HashSet<string>(StringComparer.Ordinal);

        PreScanCustomBindModifiers(el, out Dictionary<string, RazorAttributeNode> bindEventsByProp, out Dictionary<string, RazorAttributeNode> bindAftersByProp);

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "@key", StringComparison.Ordinal))
            {
                explicitKeyExpr = attr.Value;
            }
            else if (string.Equals(attr.Name, "@ref", StringComparison.Ordinal))
            {
                refAttr = attr;
            }
            else if (string.Equals(attr.Name, "Class", StringComparison.Ordinal))
            {
                classAttr = attr;
            }
            else if (string.Equals(attr.Name, "Style", StringComparison.Ordinal))
            {
                styleAttr = attr;
                paramAttrs.Add(attr);
            }
            else if (RazorParser.IsBindModifierAttribute(attr.Name, out _))
            {
                // Pre-scanned above; orphan check runs after loop.
            }
            else if (attr.Name.StartsWith("@bind-", StringComparison.Ordinal))
            {
                string propName = attr.Name.Substring(6);
                if (IsValidCSharpIdentifier(propName))
                {
                    boundBindProps.Add(propName);
                }

                if (TryResolveCustomBindAttribute(el, attr, hasMetadata, desc, bindEventsByProp, bindAftersByProp, out BoundComponentBind boundBind))
                {
                    bindParams.Add(boundBind);
                }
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

        ValidateOrphanCustomBindModifiers(el, boundBindProps, bindEventsByProp, bindAftersByProp);

        // Check for conflicts between @bind-<Prop> and explicit <Prop> or bound callback attributes.
        for (int i = 0; i < bindParams.Count; i++)
        {
            string propName = bindParams[i].PropName;
            string changedName = bindParams[i].Callback.CallbackPropertyName;
            for (int j = 0; j < paramAttrs.Count; j++)
            {
                if (string.Equals(paramAttrs[j].Name, propName, StringComparison.Ordinal) ||
                    string.Equals(paramAttrs[j].Name, changedName, StringComparison.Ordinal))
                {
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV004",
                        paramAttrs[j].Span,
                        $"Component '<{el.TagName}>' cannot specify both '@bind-{propName}' and '{paramAttrs[j].Name}'."));
                }
            }
        }

        bool composeClassWithStyle = false;
        string? composedDynamicStyleExpr = null;
        if (classAttr is not null)
        {
            if (hasMetadata && !desc.HasStyleOverrideParameter)
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV026", classAttr.Span, el.TagName));
                classAttr = null;
            }
            else if (styleAttr is not null)
            {
                if (styleAttr.ValueKind == RazorAttributeValueKind.Expression && !string.IsNullOrWhiteSpace(styleAttr.Value))
                {
                    composeClassWithStyle = true;
                    composedDynamicStyleExpr = styleAttr.Value;
                    for (int i = paramAttrs.Count - 1; i >= 0; i--)
                    {
                        if (string.Equals(paramAttrs[i].Name, "Style", StringComparison.Ordinal))
                        {
                            paramAttrs.RemoveAt(i);
                        }
                    }
                }
                else
                {
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV004",
                        styleAttr.Span,
                        $"'Style' attribute on '<{el.TagName}>' must be a C# expression of type 'StyleOverride' when combined with 'Class'."));
                }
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

        string resolvedTagType = el.TagName;
        Dictionary<string, string>? typeArgMap = null;
        bool usePureDataHelper = false;
        if (hasMetadata && desc.IsGeneric)
        {
            if (!TryResolveGenericChildType(
                el,
                desc,
                paramAttrs,
                bindParams,
                boundFragments,
                refAttr,
                out resolvedTagType,
                out typeArgMap,
                out usePureDataHelper))
            {
                return;
            }

            if (!usePureDataHelper && typeArgMap.Count > 0)
            {
                SubstituteGenericBindings(boundFragments, bindParams, typeArgMap);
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

        if (usePureDataHelper)
        {
            string? helperStyleExpr = null;
            string? helperStyleSetup = null;
            if (classAttr is not null)
            {
                int setupStart = _renderBody.Length;
                EmitCustomComponentClassAndStyle(
                    el.TagName,
                    classAttr,
                    composeClassWithStyle ? composedDynamicStyleExpr : null,
                    inner,
                    out helperStyleExpr);
                if (_emitWeb && _renderBody.Length > setupStart)
                    helperStyleSetup = _renderBody.ToString(setupStart, _renderBody.Length - setupStart);
            }

            EmitPureDataGenericChildHelper(
                el,
                desc,
                callSiteId,
                explicitKeyExpr,
                idSuffix,
                keyVar,
                paramAttrs,
                bindParams,
                boundFragments,
                helperStyleSetup,
                helperStyleExpr,
                typeArgMap ?? new Dictionary<string, string>(StringComparer.Ordinal),
                inner);
            AppendIndent(indent);
            _renderBody.AppendLine("}");
            return;
        }

        AppendIndent(inner);
        _renderBody.Append("if (!b.TryGetChild<").Append(resolvedTagType).Append(">(selfId, ")
            .Append(idSuffix).Append("u, ").Append(keyVar).Append(", out ")
            .Append(resolvedTagType).Append("? ").Append(childVar)
            .Append(", out global::Ravia.ComponentId ").Append(childIdVar).AppendLine("))");
        AppendIndent(inner);
        _renderBody.AppendLine("{");
        if (!EmitChildConstruction(el, hasMetadata, in desc, idSuffix, childVar, childIdVar, keyVar, inner + 4, resolvedTagType, typeArgMap))
        {
            AppendIndent(inner);
            _renderBody.AppendLine("}");
            AppendIndent(indent);
            _renderBody.AppendLine("}");
            return;
        }

        AppendIndent(inner);
        _renderBody.AppendLine("}");

        bool refValid = EmitChildRefCapture(refAttr, el.TagName, childVar, inner);

        AppendIndent(inner);
        _renderBody.Append("bool ").Append(changedVar).AppendLine(" = false;");

        string? styleOverrideExpr = null;
        string? styleSetupCode = null;
        if (classAttr is not null)
        {
            int setupStart = _renderBody.Length;
            EmitCustomComponentClassAndStyle(
                el.TagName,
                classAttr,
                composeClassWithStyle ? composedDynamicStyleExpr : null,
                inner,
                out styleOverrideExpr);
            if (_emitWeb && _renderBody.Length > setupStart)
                styleSetupCode = _renderBody.ToString(setupStart, _renderBody.Length - setupStart);
        }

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

        List<(string Name, string ValueExpr)>? recordedParams = _emitWeb ? new List<(string, string)>(paramAttrs.Count) : null;
        for (int i = 0; i < paramAttrs.Count; i++)
        {
            RazorAttributeNode attr = paramAttrs[i];
            string valVar = "__p" + idSuffix + "_" + i.ToString(CultureInfo.InvariantCulture);
            string? valueExpr = BuildChildParamValueExpr(el.TagName, hasMetadata, desc, attr, typeArgMap, out bool emitExprDirective);
            if (valueExpr is null)
            {
                continue;
            }

            recordedParams?.Add((attr.Name, valueExpr));

            if (emitExprDirective)
            {
                AppendLineDirective(_renderBody, attr.ValueSpan.Length > 0 ? attr.ValueSpan : attr.Span);
            }

            AppendIndent(inner);
            _renderBody.Append("if (global::Ravia.RaviaParameterComparer.For(")
                .Append(childVar).Append('.').Append(attr.Name).Append(").HasChanged(").Append(valueExpr)
                .Append(", out var ").Append(valVar).AppendLine("))");
            if (emitExprDirective)
            {
                AppendLineHidden(_renderBody);
            }

            AppendIndent(inner);
            _renderBody.AppendLine("{");
            AppendIndent(inner + 4);
            _renderBody.Append(childVar).Append('.').Append(attr.Name).Append(" = ").Append(valVar).AppendLine(";");
            AppendIndent(inner + 4);
            _renderBody.Append(changedVar).AppendLine(" = true;");
            AppendIndent(inner);
            _renderBody.AppendLine("}");
        }

        List<WebRecordedBind>? recordedBinds = _emitWeb ? new List<WebRecordedBind>(bindParams.Count) : null;
        for (int i = 0; i < bindParams.Count; i++)
        {
            BoundComponentBind bp = bindParams[i];
            string bIdx = i.ToString(CultureInfo.InvariantCulture);
            string valVar = "__p" + idSuffix + "_bv" + bIdx;
            string cbVar = "__p" + idSuffix + "_bc" + bIdx;
            string thunkName = EmitCustomComponentBindThunk(bp.Expr, bp.Callback.ValueTypeName, bp.Span, bp.AfterMethodPath, bp.AfterSpan);
            recordedBinds?.Add(new WebRecordedBind(bp.PropName, bp.Callback.CallbackPropertyName, bp.Callback.ValueTypeName, bp.Expr, thunkName));
            string cbCtor = $"new global::Ravia.RaviaCallback<{bp.Callback.ValueTypeName}>(this, {thunkName})";

            AppendLineDirective(_renderBody, bp.Span);
            AppendIndent(inner);
            _renderBody.Append("if (global::Ravia.RaviaParameterComparer.For(")
                .Append(childVar).Append('.').Append(bp.PropName).Append(").HasChanged(").Append(bp.Expr)
                .Append(", out var ").Append(valVar).AppendLine("))");
            AppendLineHidden(_renderBody);
            AppendIndent(inner);
            _renderBody.AppendLine("{");
            AppendIndent(inner + 4);
            _renderBody.Append(childVar).Append('.').Append(bp.PropName).Append(" = ").Append(valVar).AppendLine(";");
            AppendIndent(inner + 4);
            _renderBody.Append(changedVar).AppendLine(" = true;");
            AppendIndent(inner);
            _renderBody.AppendLine("}");

            AppendIndent(inner);
            _renderBody.Append("if (global::Ravia.RaviaParameterComparer.For(")
                .Append(childVar).Append('.').Append(bp.Callback.CallbackPropertyName).Append(").HasChanged(").Append(cbCtor)
                .Append(", out var ").Append(cbVar).AppendLine("))");
            AppendIndent(inner);
            _renderBody.AppendLine("{");
            AppendIndent(inner + 4);
            _renderBody.Append(childVar).Append('.').Append(bp.Callback.CallbackPropertyName).Append(" = ").Append(cbVar).AppendLine(";");
            AppendIndent(inner + 4);
            _renderBody.Append(changedVar).AppendLine(" = true;");
            AppendIndent(inner);
            _renderBody.AppendLine("}");
        }

        List<WebRecordedFragment>? recordedFragments = _emitWeb ? new List<WebRecordedFragment>(boundFragments.Count) : null;
        for (int i = 0; i < boundFragments.Count; i++)
        {
            BoundFragmentSlot bound = boundFragments[i];
            string thunkName = EmitLiftedFragmentMethods(bound);
            recordedFragments?.Add(new WebRecordedFragment(bound.Slot, bound.ContextIdentifier, thunkName, bound.Children));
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

        if (_emitWeb)
        {
            RecordWebChildComponent(
                el, callSiteId, resolvedTagType, explicitKeyExpr, hasMetadata, in desc,
                recordedParams, styleSetupCode, styleOverrideExpr, recordedBinds,
                recordedFragments, refValid ? refAttr : null, forceRender, typeArgMap);
        }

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
        var savedNodeExtScopes = new List<NodeExtScopeFrame>(_nodeExtScopes);
        var savedEnclosingKeys = new List<string>(_enclosingElementKeys);
        var savedKeyScopes = new List<KeyScopeFrame>(_keyScopes);
        var savedContextVars = new List<string>(_activeContextVars);
        var savedScopedLocals = new List<string>(_scopedLocalVars);
        var savedLocalVarTypes = new List<(string Name, MemberTypeDescriptor Type)>(_localVarTypes);
        int savedConditionalDepth = _conditionalDepth;
        int savedLoopDepth = _loopDepth;
        var savedRefTrackers = new List<(string TargetExpr, string FlagVar, SourceSpan Span)>(_conditionalRefTrackers);
        var savedRefFlagByTarget = new Dictionary<string, string>(_conditionalRefFlagByTarget, StringComparer.Ordinal);
        List<(string TargetExpr, string FlagVar, SourceSpan Span)> fragRefTrackers;

        var fragBody = new StringBuilder(512);
        try
        {
            _renderBody = fragBody;
            _conditionalDepth = 0;
            _loopDepth = bound.Slot.IsTyped ? 1 : 0;
            _conditionalRefTrackers.Clear();
            _conditionalRefFlagByTarget.Clear();
            _textStyleScopes.Clear();
            _nodeExtScopes.Clear();
            _enclosingElementKeys.Clear();
            _keyScopes.Clear();
            _keyScopes.Add(new KeyScopeFrame(isExplicitKey: true, "__scopeKey"));
            _activeContextVars.Clear();
            _scopedLocalVars.Clear();
            _localVarTypes.Clear();
            if (bound.Slot.IsTyped)
            {
                _activeContextVars.Add(bound.ContextIdentifier);
                _scopedLocalVars.Add(bound.ContextIdentifier);
                if (bound.Slot.ContextTypeName is not null)
                {
                    _localVarTypes.Add((bound.ContextIdentifier, new MemberTypeDescriptor(
                        bound.ContextIdentifier,
                        bound.Slot.ContextTypeName,
                        ComponentMetadataTable.SynthesizeInterfacesForTypeText(bound.Slot.ContextTypeName))));
                }
            }

            EmitNodeList(bound.Children, indent: 8);
            fragRefTrackers = new List<(string TargetExpr, string FlagVar, SourceSpan Span)>(_conditionalRefTrackers);
        }
        finally
        {
            _renderBody = savedBody;
            _conditionalDepth = savedConditionalDepth;
            _loopDepth = savedLoopDepth;
            _conditionalRefTrackers.Clear();
            _conditionalRefTrackers.AddRange(savedRefTrackers);
            _conditionalRefFlagByTarget.Clear();
            foreach (KeyValuePair<string, string> kv in savedRefFlagByTarget)
            {
                _conditionalRefFlagByTarget[kv.Key] = kv.Value;
            }
            _textStyleScopes.Clear();
            _textStyleScopes.AddRange(savedTextScopes);
            _nodeExtScopes.Clear();
            _nodeExtScopes.AddRange(savedNodeExtScopes);
            _enclosingElementKeys.Clear();
            _enclosingElementKeys.AddRange(savedEnclosingKeys);
            _keyScopes.Clear();
            _keyScopes.AddRange(savedKeyScopes);
            _activeContextVars.Clear();
            _activeContextVars.AddRange(savedContextVars);
            _scopedLocalVars.Clear();
            _scopedLocalVars.AddRange(savedScopedLocals);
            _localVarTypes.Clear();
            _localVarTypes.AddRange(savedLocalVarTypes);
        }

        AppendLineHidden(_fragmentMethods);
        if (bound.Slot.IsTyped)
        {
            string ctxType = bound.Slot.ContextTypeName!;
            string ctxIdent = bound.ContextIdentifier;
            _fragmentMethods.Append("    private static void ").Append(thunkName)
                .Append("(object __owner, scoped ref global::Ravia.FrameBuilder b, global::Ravia.ComponentId selfId, uint __scopeKey, in ")
                .Append(ctxType).Append(' ').Append(ctxIdent).AppendLine(")");
            _fragmentMethods.Append("        => ((").Append(SelfTypeName).Append(")__owner).")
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
            _fragmentMethods.Append("        => ((").Append(SelfTypeName).Append(")__owner).")
                .Append(bodyName).AppendLine("(ref b, selfId, __scopeKey);");
            _fragmentMethods.AppendLine();
            _fragmentMethods.Append("    private void ").Append(bodyName)
                .AppendLine("(scoped ref global::Ravia.FrameBuilder b, global::Ravia.ComponentId selfId, uint __scopeKey)");
        }

        _fragmentMethods.AppendLine("    {");
        EmitConditionalRefDecls(_fragmentMethods, fragRefTrackers);
        _fragmentMethods.Append(fragBody);
        EmitConditionalRefClearTail(_fragmentMethods, fragRefTrackers);
        AppendLineHidden(_fragmentMethods);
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
        int segId = HasInheritedNodeExt || HasInheritedTextAlignPhysical ? _styleCounter++ : 0;
        string? extVar = null;
        if (HasInheritedNodeExt)
        {
            extVar = EmitResolvedNodeExtLocal(
                segId,
                new ParsedClassAttribute(new CompiledStyleSpec()),
                dynamicStyleExpr: null,
                keyArg: textKeyExpr,
                indent,
                varSuffix: "_SegExt");
        }

        string? segNodeVar = EmitTextCall(
            styleArg,
            EquatableArray<RazorNode>.FromList(segment),
            textKeyExpr,
            "global::Ravia.InteractionFlags.None",
            0,
            indent,
            styleId: segId,
            extVar: extVar,
            forceCaptureNode: HasInheritedTextAlignPhysical);
        if (HasInheritedTextAlignPhysical)
        {
            EmitInheritedTextAlignPhysicalAttachment(segNodeVar, indent);
        }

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
}
