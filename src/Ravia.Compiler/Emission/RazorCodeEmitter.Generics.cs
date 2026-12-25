using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private readonly StringBuilder _genericChildHelpers = new();
    private readonly List<(string Name, MemberTypeDescriptor Type)> _localVarTypes = new();
    private int _genericHelperCounter;
    private string? _cachedSelfTypeName;

    private bool IsGenericComponent => !_doc.TypeParams.IsEmpty;

    private string SelfTypeName
    {
        get
        {
            if (_cachedSelfTypeName is not null)
            {
                return _cachedSelfTypeName;
            }

            if (_doc.TypeParams.IsEmpty)
            {
                _cachedSelfTypeName = _doc.ComponentName;
                return _cachedSelfTypeName;
            }

            var sb = new StringBuilder(_doc.ComponentName.Length + 24);
            sb.Append(_doc.ComponentName).Append('<');
            for (int i = 0; i < _doc.TypeParams.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(_doc.TypeParams[i].Name);
            }

            sb.Append('>');
            _cachedSelfTypeName = sb.ToString();
            return _cachedSelfTypeName;
        }
    }

    private void ValidateSelfInheritsDiagnostic()
    {
        if (_doc.Inherits is not null &&
            _hasSelfDescriptor &&
            !string.IsNullOrEmpty(_selfDescriptor.InheritsError))
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV048",
                _doc.Inherits.Span,
                _doc.Inherits.BaseTypeName,
                _selfDescriptor.InheritsError!));
        }
    }

    private void EmitGenericClassHeaderCore(StringBuilder sb)
    {
        bool hasCustomBase = _hasSelfDescriptor && _selfDescriptor.HasCustomBaseClass;
        sb.Append("public partial class ").Append(SelfTypeName);

        bool emittedColon = false;
        if (_doc.Inherits is not null)
        {
            sb.Append(" : ").Append(_doc.Inherits.BaseTypeName);
            emittedColon = true;
        }
        else if (!hasCustomBase)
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

        if (_emitWeb)
        {
            sb.Append(emittedColon ? ", " : " : ");
            sb.Append("global::Ravia.Web.IRaviaWebRenderable");
        }

        sb.AppendLine();

        for (int i = 0; i < _doc.TypeParams.Length; i++)
        {
            RazorTypeParamDirective tp = _doc.TypeParams[i];
            if (!string.IsNullOrWhiteSpace(tp.ConstraintClause))
            {
                AppendLineDirective(sb, tp.ConstraintSpan.Length > 0 ? tp.ConstraintSpan : tp.Span);
                sb.Append("    ").AppendLine(tp.ConstraintClause);
                AppendLineHidden(sb);
            }
        }
    }

    private void PushForEachLocalVarType(string header)
    {
        // Parse `foreach (TypeName ident in expr)` to feed compile-time generic child inference.
        int inIdx = FindTopLevelInKeyword(header);
        if (inIdx <= 0)
        {
            return;
        }

        string declPart = header.Substring(0, inIdx).Trim();
        string collExpr = header.Substring(inIdx + 4).Trim();
        int lastSpace = declPart.LastIndexOfAny(new[] { ' ', '\t' });
        if (lastSpace <= 0)
        {
            return;
        }

        string typeText = declPart.Substring(0, lastSpace).Trim();
        string varName = declPart.Substring(lastSpace + 1).Trim();
        if (!IsValidCSharpIdentifier(varName))
        {
            return;
        }

        if (!string.Equals(typeText, "var", StringComparison.Ordinal))
        {
            _localVarTypes.Add((varName, new MemberTypeDescriptor(varName, typeText, ComponentMetadataTable.SynthesizeInterfacesForTypeText(typeText))));
            return;
        }

        if (TryInferExpressionTypeText(collExpr, out string collType, out EquatableArray<string> collIfaces) &&
            TryExtractCollectionElementType(collType, collIfaces, out string elemType))
        {
            _localVarTypes.Add((varName, new MemberTypeDescriptor(varName, elemType, ComponentMetadataTable.SynthesizeInterfacesForTypeText(elemType))));
        }
    }

    private void PushVirtualizeLocalVarType(string contextIdent, string itemsExpr)
    {
        if (TryInferExpressionTypeText(itemsExpr, out string collType, out EquatableArray<string> collIfaces) &&
            TryExtractCollectionElementType(collType, collIfaces, out string elemType))
        {
            _localVarTypes.Add((contextIdent, new MemberTypeDescriptor(contextIdent, elemType, ComponentMetadataTable.SynthesizeInterfacesForTypeText(elemType))));
        }
    }

    private static int FindTopLevelInKeyword(string header)
    {
        int depth = 0;
        for (int i = 0; i <= header.Length - 4; i++)
        {
            char c = header[i];
            if (c is '<' or '(' or '[') depth++;
            else if (c is '>' or ')' or ']') depth--;
            else if (depth == 0 &&
                     char.IsWhiteSpace(c) &&
                     header[i + 1] == 'i' &&
                     header[i + 2] == 'n' &&
                     char.IsWhiteSpace(header[i + 3]))
            {
                return i;
            }
        }

        return -1;
    }

    private static bool TryExtractCollectionElementType(
        string collType,
        EquatableArray<string> collIfaces,
        out string elemType)
    {
        if (TryExtractElementFromSingleType(collType, out elemType))
        {
            return true;
        }

        for (int i = 0; i < collIfaces.Length; i++)
        {
            if (TryExtractElementFromSingleType(collIfaces[i], out elemType))
            {
                return true;
            }
        }

        elemType = string.Empty;
        return false;
    }

    private static bool TryExtractElementFromSingleType(string typeText, out string elemType)
    {
        string t = ComponentMetadataTable.StripTrailingNullable(typeText);
        if (t.EndsWith("[]", StringComparison.Ordinal))
        {
            elemType = t.Substring(0, t.Length - 2).Trim();
            return elemType.Length > 0;
        }

        if (ComponentMetadataTable.TrySplitGenericType(t, out string head, out List<string> args) &&
            args.Count == 1)
        {
            string simple = ComponentMetadataTable.GetSimpleTypeName(head);
            if (simple is "IEnumerable" or "IReadOnlyList" or "IList" or "ICollection" or
                "IReadOnlyCollection" or "List" or "HashSet" or "ISet" or "ObservableCollection" or
                "ImmutableArray" or "ImmutableList" or "ReadOnlyCollection" or "Queue" or "Stack")
            {
                elemType = args[0];
                return true;
            }
        }

        elemType = string.Empty;
        return false;
    }

    private bool TryResolveGenericChildType(
        RazorElementNode el,
        ComponentDescriptor desc,
        List<RazorAttributeNode> paramAttrs,
        List<BoundComponentBind> bindParams,
        List<BoundFragmentSlot> boundFragments,
        RazorAttributeNode? refAttr,
        out string resolvedTagType,
        out Dictionary<string, string> typeArgMap,
        out bool usePureDataHelperFallback)
    {
        typeArgMap = new Dictionary<string, string>(desc.TypeParameters.Length, StringComparer.Ordinal);
        usePureDataHelperFallback = false;
        resolvedTagType = el.TagName;

        var childTypeParamSet = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < desc.TypeParameters.Length; i++)
        {
            childTypeParamSet.Add(desc.TypeParameters[i].Name);
        }

        // 1. Extract explicit T* type-argument attributes (removing them from parameter assignment list).
        for (int i = paramAttrs.Count - 1; i >= 0; i--)
        {
            RazorAttributeNode attr = paramAttrs[i];
            if (!childTypeParamSet.Contains(attr.Name))
            {
                continue;
            }

            string rawTypeArg = attr.Value.Trim();
            if (rawTypeArg.Length == 0)
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV047",
                    attr.Span,
                    el.TagName,
                    $"explicit type argument '{attr.Name}' cannot be empty"));
                return false;
            }

            typeArgMap[attr.Name] = rawTypeArg;
            paramAttrs.RemoveAt(i);
        }

        // 2. Compile-time unification for any omitted type parameters.
        if (typeArgMap.Count < desc.TypeParameters.Length)
        {
            // 2a. Unify from passed parameter attributes.
            for (int i = 0; i < paramAttrs.Count; i++)
            {
                RazorAttributeNode attr = paramAttrs[i];
                if (!desc.TryGetGenericParameter(attr.Name, out ComponentGenericParamDescriptor gp))
                {
                    continue;
                }

                if (TryInferAttributeValueType(attr, desc, out string actualType, out EquatableArray<string> actualIfaces))
                {
                    _ = ComponentMetadataTable.TryUnifyTypeTemplate(
                        gp.TypeTemplate,
                        actualType,
                        actualIfaces,
                        childTypeParamSet,
                        typeArgMap);
                }
            }

            // 2b. Unify from @bind-<Prop> target expressions.
            for (int i = 0; i < bindParams.Count; i++)
            {
                BoundComponentBind bp = bindParams[i];
                string template = desc.TryGetGenericParameter(bp.PropName, out ComponentGenericParamDescriptor gp)
                    ? gp.TypeTemplate
                    : bp.Callback.ValueTypeName;
                if (TryInferExpressionTypeText(bp.Expr, out string actualType, out EquatableArray<string> actualIfaces))
                {
                    _ = ComponentMetadataTable.TryUnifyTypeTemplate(
                        template,
                        actualType,
                        actualIfaces,
                        childTypeParamSet,
                        typeArgMap);
                }
            }

            // 2c. Unify from @ref target field/property type (e.g., M7b2GenericPicker<string>? _picker).
            if (refAttr is not null &&
                TryInferExpressionTypeText(refAttr.Value.Trim(), out string refType, out _))
            {
                string strippedRef = ComponentMetadataTable.StripTrailingNullable(refType);
                if (ComponentMetadataTable.TrySplitGenericType(strippedRef, out string refHead, out List<string> refArgs) &&
                    string.Equals(ComponentMetadataTable.GetSimpleTypeName(refHead), desc.Name, StringComparison.Ordinal) &&
                    refArgs.Count == desc.TypeParameters.Length)
                {
                    for (int k = 0; k < desc.TypeParameters.Length; k++)
                    {
                        string tpName = desc.TypeParameters[k].Name;
                        if (!typeArgMap.ContainsKey(tpName))
                        {
                            typeArgMap[tpName] = refArgs[k];
                        }
                    }
                }
            }
        }

        // 3. If all type parameters resolved concretely, build concrete closed tag type.
        if (typeArgMap.Count == desc.TypeParameters.Length)
        {
            var sb = new StringBuilder(el.TagName.Length + 32);
            sb.Append(el.TagName).Append('<');
            for (int i = 0; i < desc.TypeParameters.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(typeArgMap[desc.TypeParameters[i].Name]);
            }

            sb.Append('>');
            resolvedTagType = sb.ToString();
            return true;
        }

        // 4. Narrowed Option 1B: pure-data helper fallback strictly when NO unresolved TParam is referenced by
        //    typed RenderFragment<T>, @bind-*, literal/lambda RaviaCallback<T>, or @ref.
        var unresolved = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < desc.TypeParameters.Length; i++)
        {
            string name = desc.TypeParameters[i].Name;
            if (!typeArgMap.ContainsKey(name))
            {
                unresolved.Add(name);
            }
        }

        if (CanUsePureDataGenericHelper(desc, paramAttrs, bindParams, boundFragments, refAttr, unresolved))
        {
            usePureDataHelperFallback = true;
            return true;
        }

        string missingList = string.Join(", ", unresolved);
        _diagnostics.Add(new RazorDiagnosticInfo(
            "RAV047",
            el.Span,
            el.TagName,
            $"unable to infer type argument(s) '{missingList}'; specify explicit attribute(s) such as {desc.TypeParameters[0].Name}=\"...\""));
        return false;
    }

    private static bool CanUsePureDataGenericHelper(
        ComponentDescriptor desc,
        List<RazorAttributeNode> paramAttrs,
        List<BoundComponentBind> bindParams,
        List<BoundFragmentSlot> boundFragments,
        RazorAttributeNode? refAttr,
        HashSet<string> unresolved)
    {
        if (refAttr is not null)
        {
            return false;
        }

        for (int i = 0; i < boundFragments.Count; i++)
        {
            if (boundFragments[i].Slot.IsTyped &&
                ComponentMetadataTable.ContainsAnyTypeParameter(boundFragments[i].Slot.ContextTypeName, unresolved))
            {
                return false;
            }
        }

        for (int i = 0; i < bindParams.Count; i++)
        {
            if (ComponentMetadataTable.ContainsAnyTypeParameter(bindParams[i].Callback.ValueTypeName, unresolved))
            {
                return false;
            }
        }

        var coveredByParams = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < paramAttrs.Count; i++)
        {
            RazorAttributeNode attr = paramAttrs[i];
            if (desc.TryGetFragment(attr.Name, out FragmentSlotDescriptor fragSlot) &&
                fragSlot.IsTyped &&
                ComponentMetadataTable.ContainsAnyTypeParameter(fragSlot.ContextTypeName, unresolved))
            {
                return false;
            }

            if (attr.ValueKind == RazorAttributeValueKind.Literal &&
                desc.TryGetTypedCallback(attr.Name, out TypedCallbackDescriptor cb) &&
                ComponentMetadataTable.ContainsAnyTypeParameter(cb.ValueTypeName, unresolved))
            {
                return false;
            }

            if (desc.TryGetGenericParameter(attr.Name, out ComponentGenericParamDescriptor gp))
            {
                foreach (string u in unresolved)
                {
                    if (ComponentMetadataTable.ContainsAnyTypeParameter(gp.TypeTemplate, new[] { u }))
                    {
                        coveredByParams.Add(u);
                    }
                }
            }
        }

        return coveredByParams.Count == unresolved.Count;
    }

    private void EmitPureDataGenericChildHelper(
        RazorElementNode el,
        ComponentDescriptor desc,
        uint callSiteId,
        string? explicitKeyExpr,
        string idSuffix,
        string keyVar,
        List<RazorAttributeNode> paramAttrs,
        List<BoundComponentBind> bindParams,
        List<BoundFragmentSlot> boundFragments,
        string? styleSetupCode,
        string? styleOverrideExpr,
        string? webStyleOverrideExpr,
        List<BoundCustomStyleParam>? boundStyleParams,
        Dictionary<string, string> partialTypeArgMap,
        int innerIndent)
    {
        int helperId = _genericHelperCounter++;
        string helperName = "__RenderGenericChild_" + helperId.ToString(CultureInfo.InvariantCulture);

        // Alpha-rename any unresolved child type params that collide with parent @typeparam names.
        var parentTypeParamNames = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < _doc.TypeParams.Length; i++)
        {
            parentTypeParamNames.Add(_doc.TypeParams[i].Name);
        }

        var fullMap = new Dictionary<string, string>(partialTypeArgMap, StringComparer.Ordinal);
        var helperTypeParams = new List<(string MethodParam, string? ConstraintClause)>(desc.TypeParameters.Length);
        for (int i = 0; i < desc.TypeParameters.Length; i++)
        {
            ComponentTypeParamDescriptor tp = desc.TypeParameters[i];
            if (fullMap.ContainsKey(tp.Name))
            {
                continue;
            }

            string methodTp = parentTypeParamNames.Contains(tp.Name)
                ? "__T_" + tp.Name
                : tp.Name;
            fullMap[tp.Name] = methodTp;
            helperTypeParams.Add((methodTp, tp.ConstraintClause));
        }

        var closedTagSb = new StringBuilder(el.TagName.Length + 32);
        closedTagSb.Append(el.TagName).Append('<');
        for (int i = 0; i < desc.TypeParameters.Length; i++)
        {
            if (i > 0) closedTagSb.Append(", ");
            closedTagSb.Append(fullMap[desc.TypeParameters[i].Name]);
        }

        closedTagSb.Append('>');
        string closedTag = closedTagSb.ToString();

        // Build call-site arguments and helper parameter list.
        var helperParams = new List<(string TypeName, string ParamName, string CallExpr, string PropName, SourceSpan Span, bool EmitDirective)>(paramAttrs.Count);
        for (int i = 0; i < paramAttrs.Count; i++)
        {
            RazorAttributeNode attr = paramAttrs[i];
            string rawTemplate = desc.TryGetGenericParameter(attr.Name, out ComponentGenericParamDescriptor gp)
                ? gp.TypeTemplate
                : "object?";
            string paramType = ComponentMetadataTable.SubstituteTypeParameters(rawTemplate, fullMap);
            string? callExpr = BuildChildParamValueExpr(el.TagName, true, desc, attr, fullMap, out bool emitDir);
            if (callExpr is null)
            {
                continue;
            }

            helperParams.Add((paramType, "__arg" + i.ToString(CultureInfo.InvariantCulture), callExpr, attr.Name, attr.ValueSpan.Length > 0 ? attr.ValueSpan : attr.Span, emitDir));
        }

        // Emit call at Render call site (csc infers <T...>).
        AppendIndent(innerIndent);
        _renderBody.Append(helperName).Append("(ref b, selfId, ").Append(keyVar);
        if (styleOverrideExpr is not null)
        {
            _renderBody.Append(", ").Append(styleOverrideExpr);
        }

        if (boundStyleParams is not null)
        {
            for (int i = 0; i < boundStyleParams.Count; i++)
            {
                _renderBody.Append(", ").Append(boundStyleParams[i].ValueExpr);
            }
        }

        for (int i = 0; i < helperParams.Count; i++)
        {
            _renderBody.Append(", ").Append(helperParams[i].CallExpr);
        }

        _renderBody.AppendLine(");");

        // Emit helper method body into _genericChildHelpers.
        AppendLineHidden(_genericChildHelpers);
        _genericChildHelpers.Append("    private void ").Append(helperName).Append('<');
        for (int i = 0; i < helperTypeParams.Count; i++)
        {
            if (i > 0) _genericChildHelpers.Append(", ");
            _genericChildHelpers.Append(helperTypeParams[i].MethodParam);
        }

        _genericChildHelpers.Append(">(scoped ref global::Ravia.FrameBuilder b, global::Ravia.ComponentId selfId, uint __childKey");
        if (styleOverrideExpr is not null)
        {
            _genericChildHelpers.Append(", global::Ravia.StyleOverride __styleOverride");
        }

        if (boundStyleParams is not null)
        {
            for (int i = 0; i < boundStyleParams.Count; i++)
            {
                _genericChildHelpers.Append(", ").Append(boundStyleParams[i].TypeName).Append(' ').Append(boundStyleParams[i].ParamName);
            }
        }

        for (int i = 0; i < helperParams.Count; i++)
        {
            _genericChildHelpers.Append(", ").Append(helperParams[i].TypeName).Append(' ').Append(helperParams[i].ParamName);
        }

        _genericChildHelpers.AppendLine(")");
        for (int i = 0; i < helperTypeParams.Count; i++)
        {
            string? clause = helperTypeParams[i].ConstraintClause;
            if (!string.IsNullOrWhiteSpace(clause))
            {
                string subClause = ComponentMetadataTable.SubstituteTypeParameters(clause!, fullMap);
                _genericChildHelpers.Append("        ").AppendLine(subClause);
            }
        }

        _genericChildHelpers.AppendLine("    {");
        _genericChildHelpers.Append("        if (!b.TryGetChild<").Append(closedTag).Append(">(selfId, ")
            .Append(idSuffix).Append("u, __childKey, out ").Append(closedTag)
            .AppendLine("? __child, out global::Ravia.ComponentId __childId))");
        _genericChildHelpers.AppendLine("        {");

        // Emit child construction inside helper using saved _renderBody swap.
        StringBuilder savedRender = _renderBody;
        _renderBody = _genericChildHelpers;
        try
        {
            EmitChildConstruction(el, hasMetadata: true, in desc, idSuffix, "__child", "__childId", "__childKey", indent: 12, resolvedTagType: closedTag, typeArgMap: fullMap);
        }
        finally
        {
            _renderBody = savedRender;
        }

        _genericChildHelpers.AppendLine("        }");
        _genericChildHelpers.AppendLine("        bool __childChanged = false;");

        if (styleOverrideExpr is not null)
        {
            _genericChildHelpers.AppendLine("        if (global::Ravia.RaviaParameterComparer.For(__child.Style).HasChanged(__styleOverride, out var __pStyle))");
            _genericChildHelpers.AppendLine("        {");
            _genericChildHelpers.AppendLine("            __child.Style = __pStyle;");
            _genericChildHelpers.AppendLine("            __childChanged = true;");
            _genericChildHelpers.AppendLine("        }");
        }

        if (boundStyleParams is not null)
        {
            for (int i = 0; i < boundStyleParams.Count; i++)
            {
                BoundCustomStyleParam sp = boundStyleParams[i];
                string spVar = "__pSp" + i.ToString(CultureInfo.InvariantCulture);
                _genericChildHelpers.Append("        if (global::Ravia.RaviaParameterComparer.For(__child.").Append(sp.PropName)
                    .Append(").HasChanged(").Append(sp.ParamName).Append(", out var ").Append(spVar).AppendLine("))");
                _genericChildHelpers.AppendLine("        {");
                _genericChildHelpers.Append("            __child.").Append(sp.PropName).Append(" = ").Append(spVar).AppendLine(";");
                _genericChildHelpers.AppendLine("            __childChanged = true;");
                _genericChildHelpers.AppendLine("        }");
            }
        }

        for (int i = 0; i < helperParams.Count; i++)
        {
            var hp = helperParams[i];
            string pVar = "__pv" + i.ToString(CultureInfo.InvariantCulture);
            _genericChildHelpers.Append("        if (global::Ravia.RaviaParameterComparer.For(__child.").Append(hp.PropName)
                .Append(").HasChanged(").Append(hp.ParamName).Append(", out var ").Append(pVar).AppendLine("))");
            _genericChildHelpers.AppendLine("        {");
            _genericChildHelpers.Append("            __child.").Append(hp.PropName).Append(" = ").Append(pVar).AppendLine(";");
            _genericChildHelpers.AppendLine("            __childChanged = true;");
            _genericChildHelpers.AppendLine("        }");
        }

        List<WebRecordedBind>? webBinds = _emitWeb && bindParams.Count > 0 ? new List<WebRecordedBind>(bindParams.Count) : null;
        for (int i = 0; i < bindParams.Count; i++)
        {
            BoundComponentBind bp = bindParams[i];
            string subValType = ComponentMetadataTable.SubstituteTypeParameters(bp.Callback.ValueTypeName, fullMap);
            string thunkName = EmitCustomComponentBindThunk(bp.Expr, subValType, bp.Span, bp.AfterMethodPath, bp.AfterSpan);
            webBinds?.Add(new WebRecordedBind(bp.PropName, bp.Callback.CallbackPropertyName, subValType, bp.Expr, thunkName));
            string cbCtor = $"new global::Ravia.RaviaCallback<{subValType}>(this, {thunkName})";
            string bvVar = "__pbv" + i.ToString(CultureInfo.InvariantCulture);
            string bcVar = "__pbc" + i.ToString(CultureInfo.InvariantCulture);
            _genericChildHelpers.Append("        if (global::Ravia.RaviaParameterComparer.For(__child.").Append(bp.PropName)
                .Append(").HasChanged(").Append(bp.Expr).Append(", out var ").Append(bvVar).AppendLine("))");
            _genericChildHelpers.AppendLine("        {");
            _genericChildHelpers.Append("            __child.").Append(bp.PropName).Append(" = ").Append(bvVar).AppendLine(";");
            _genericChildHelpers.AppendLine("            __childChanged = true;");
            _genericChildHelpers.AppendLine("        }");
            _genericChildHelpers.Append("        if (global::Ravia.RaviaParameterComparer.For(__child.").Append(bp.Callback.CallbackPropertyName)
                .Append(").HasChanged(").Append(cbCtor).Append(", out var ").Append(bcVar).AppendLine("))");
            _genericChildHelpers.AppendLine("        {");
            _genericChildHelpers.Append("            __child.").Append(bp.Callback.CallbackPropertyName).Append(" = ").Append(bcVar).AppendLine(";");
            _genericChildHelpers.AppendLine("            __childChanged = true;");
            _genericChildHelpers.AppendLine("        }");
        }

        List<WebRecordedFragment>? webFragments = _emitWeb && boundFragments.Count > 0 ? new List<WebRecordedFragment>(boundFragments.Count) : null;
        for (int i = 0; i < boundFragments.Count; i++)
        {
            BoundFragmentSlot bound = boundFragments[i];
            FragmentSlotDescriptor subSlot = bound.Slot.IsTyped && bound.Slot.ContextTypeName is not null
                ? new FragmentSlotDescriptor(bound.Slot.Name, true, ComponentMetadataTable.SubstituteTypeParameters(bound.Slot.ContextTypeName, fullMap))
                : bound.Slot;
            var subBound = new BoundFragmentSlot(subSlot, bound.Children, bound.ContextIdentifier);
            string thunkName = EmitLiftedFragmentMethods(subBound);
            webFragments?.Add(new WebRecordedFragment(subSlot, bound.ContextIdentifier, thunkName, bound.Children));
            string fragType = subSlot.IsTyped ? $"global::Ravia.RenderFragment<{subSlot.ContextTypeName}>" : "global::Ravia.RenderFragment";
            string fragCtor = $"new {fragType}(this, selfId, {thunkName}, __childKey)";
            string fvVar = "__pf" + i.ToString(CultureInfo.InvariantCulture);
            _genericChildHelpers.Append("        if (global::Ravia.RaviaParameterComparer.For(__child.").Append(subSlot.Name)
                .Append(").HasChanged(").Append(fragCtor).Append(", out var ").Append(fvVar).AppendLine("))");
            _genericChildHelpers.AppendLine("        {");
            _genericChildHelpers.Append("            __child.").Append(subSlot.Name).Append(" = ").Append(fvVar).AppendLine(";");
            _genericChildHelpers.AppendLine("            __childChanged = true;");
            _genericChildHelpers.AppendLine("        }");
        }

        bool forceRender = boundFragments.Count > 0 || HasFragmentParamAttribute(true, desc, paramAttrs);
        _genericChildHelpers.Append("        b.RenderChild(__child, __childId, __childChanged");
        if (forceRender)
        {
            _genericChildHelpers.Append(", forceRender: true");
        }

        _genericChildHelpers.AppendLine(");");
        _genericChildHelpers.AppendLine("    }");
        _genericChildHelpers.AppendLine();

        if (_emitWeb)
        {
            var webHelperParams = new List<(string TypeName, string ParamName, string CallExpr, string PropName)>(
                helperParams.Count + (boundStyleParams?.Count ?? 0));
            if (boundStyleParams is not null)
            {
                for (int i = 0; i < boundStyleParams.Count; i++)
                {
                    BoundCustomStyleParam sp = boundStyleParams[i];
                    webHelperParams.Add((sp.TypeName, sp.ParamName, sp.ValueExpr, sp.PropName));
                }
            }

            for (int i = 0; i < helperParams.Count; i++)
            {
                var hp = helperParams[i];
                webHelperParams.Add((hp.TypeName, hp.ParamName, hp.CallExpr, hp.PropName));
            }

            RecordWebPureDataGenericChild(
                el, callSiteId, explicitKeyExpr, in desc, styleSetupCode, webStyleOverrideExpr,
                helperId, closedTag, helperTypeParams, webHelperParams, fullMap, webBinds, webFragments, forceRender);
        }
    }

    private static void SubstituteGenericBindings(
        List<BoundFragmentSlot> boundFragments,
        List<BoundComponentBind> bindParams,
        Dictionary<string, string> typeArgMap)
    {
        for (int i = 0; i < boundFragments.Count; i++)
        {
            BoundFragmentSlot bf = boundFragments[i];
            if (bf.Slot.IsTyped && bf.Slot.ContextTypeName is not null)
            {
                string subCtx = ComponentMetadataTable.SubstituteTypeParameters(bf.Slot.ContextTypeName, typeArgMap);
                boundFragments[i] = new BoundFragmentSlot(
                    new FragmentSlotDescriptor(bf.Slot.Name, true, subCtx),
                    bf.Children,
                    bf.ContextIdentifier);
            }
        }

        for (int i = 0; i < bindParams.Count; i++)
        {
            BoundComponentBind bp = bindParams[i];
            string subVal = ComponentMetadataTable.SubstituteTypeParameters(bp.Callback.ValueTypeName, typeArgMap);
            bindParams[i] = new BoundComponentBind(
                bp.PropName,
                new BindableCallbackDescriptor(bp.Callback.PropertyName, subVal, bp.Callback.CallbackPropertyName),
                bp.Expr,
                bp.Span,
                bp.AfterMethodPath,
                bp.AfterSpan);
        }
    }

    private string? BuildChildParamValueExpr(
        string tagName,
        bool hasMetadata,
        ComponentDescriptor desc,
        RazorAttributeNode attr,
        Dictionary<string, string>? typeArgMap,
        out bool emitExprDirective)
    {
        emitExprDirective = attr.ValueKind == RazorAttributeValueKind.Expression;

        if (attr.ValueKind == RazorAttributeValueKind.Literal &&
            hasMetadata &&
            desc.HasCallbackProperty(attr.Name))
        {
            string rawCb = attr.Value.Trim();
            if (rawCb.IndexOf("=>", StringComparison.Ordinal) >= 0)
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV020", attr.Span, rawCb, attr.Name));
                return null;
            }

            if (!IsValidMethodPath(rawCb))
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV004",
                    attr.Span,
                    $"Invalid callback method path '{attr.Value}' for '{attr.Name}' on '<{tagName}>'; specify a named method (e.g., {attr.Name}=\"HandleDone\") or '@expr'."));
                return null;
            }

            SourceSpan cbSpan = attr.ValueSpan.Length > 0 ? attr.ValueSpan : attr.Span;
            string thunkName = EmitZeroArgCallbackThunk(rawCb, cbSpan);
            return $"new global::Ravia.RaviaCallback(this, {thunkName})";
        }

        if (attr.ValueKind == RazorAttributeValueKind.Literal &&
            hasMetadata &&
            desc.TryGetTypedCallback(attr.Name, out TypedCallbackDescriptor typedCb))
        {
            if (typeArgMap is not null && typeArgMap.Count > 0)
            {
                typedCb = new TypedCallbackDescriptor(
                    typedCb.PropertyName,
                    ComponentMetadataTable.SubstituteTypeParameters(typedCb.ValueTypeName, typeArgMap));
            }

            return TryEmitTypedCallbackExpr(tagName, attr, typedCb, out string? typedExpr) ? typedExpr : null;
        }

        if (attr.ValueKind == RazorAttributeValueKind.Literal &&
            hasMetadata &&
            desc.TryGetLiteralParameter(attr.Name, out LiteralParameterDescriptor litParam))
        {
            return TryEmitTypedLiteralParameterExpr(tagName, attr, litParam, out string litExpr) ? litExpr : null;
        }

        return attr.ValueKind == RazorAttributeValueKind.Expression
            ? attr.Value
            : "\"" + EscapeCSharpString(attr.Value) + "\"";
    }

    private bool TryInferAttributeValueType(
        RazorAttributeNode attr,
        ComponentDescriptor childDesc,
        out string typeName,
        out EquatableArray<string> interfaces)
    {
        if (attr.ValueKind == RazorAttributeValueKind.Literal)
        {
            interfaces = EquatableArray<string>.Empty;
            if (childDesc.TryGetLiteralParameter(attr.Name, out LiteralParameterDescriptor lit))
            {
                typeName = lit.Kind switch
                {
                    LiteralParameterKind.Bool => "global::System.Boolean",
                    LiteralParameterKind.Int32 => "global::System.Int32",
                    LiteralParameterKind.Int64 => "global::System.Int64",
                    LiteralParameterKind.Single => "global::System.Single",
                    LiteralParameterKind.Double => "global::System.Double",
                    LiteralParameterKind.Decimal => "global::System.Decimal",
                    LiteralParameterKind.Enum => lit.EnumTypeName ?? "global::System.String",
                    _ => "global::System.String",
                };
                return true;
            }

            typeName = "global::System.String";
            return true;
        }

        return TryInferExpressionTypeText(attr.Value.Trim(), out typeName, out interfaces);
    }

    private bool TryInferExpressionTypeText(
        string exprText,
        out string typeName,
        out EquatableArray<string> interfaces)
    {
        typeName = string.Empty;
        interfaces = EquatableArray<string>.Empty;
        string trimmed = exprText.Trim();
        if (trimmed.Length == 0)
        {
            return false;
        }

        if (trimmed.StartsWith("this.", StringComparison.Ordinal))
        {
            trimmed = trimmed.Substring(5);
        }

        // 1. Check innermost local loop/fragment context variables first.
        if (IsValidCSharpIdentifier(trimmed))
        {
            for (int i = _localVarTypes.Count - 1; i >= 0; i--)
            {
                if (string.Equals(_localVarTypes[i].Name, trimmed, StringComparison.Ordinal))
                {
                    typeName = _localVarTypes[i].Type.TypeName;
                    interfaces = _localVarTypes[i].Type.ImplementedInterfaces;
                    return true;
                }
            }

            if (_hasSelfDescriptor && _selfDescriptor.TryGetSelfMemberType(trimmed, out MemberTypeDescriptor member))
            {
                typeName = member.TypeName;
                interfaces = member.ImplementedInterfaces;
                return true;
            }
        }

        // 2. Parse simple Roslyn expression shapes: literals, indexers, default(T), new T(...), new T[] {...}, Array.Empty<T>().
        ExpressionSyntax parsed = SyntaxFactory.ParseExpression(trimmed);
        if (parsed is ParenthesizedExpressionSyntax p)
        {
            return TryInferExpressionTypeText(p.Expression.ToString(), out typeName, out interfaces);
        }

        if (parsed is LiteralExpressionSyntax lit)
        {
            switch (lit.Kind())
            {
                case SyntaxKind.StringLiteralExpression:
                    typeName = "global::System.String";
                    return true;
                case SyntaxKind.CharacterLiteralExpression:
                    typeName = "global::System.Char";
                    return true;
                case SyntaxKind.TrueLiteralExpression:
                case SyntaxKind.FalseLiteralExpression:
                    typeName = "global::System.Boolean";
                    return true;
                case SyntaxKind.NumericLiteralExpression:
                    typeName = lit.Token.Value switch
                    {
                        int => "global::System.Int32",
                        long => "global::System.Int64",
                        uint => "global::System.UInt32",
                        ulong => "global::System.UInt64",
                        float => "global::System.Single",
                        double => "global::System.Double",
                        decimal => "global::System.Decimal",
                        _ => "global::System.Int32",
                    };
                    return true;
            }
        }

        if (parsed is DefaultExpressionSyntax defExpr)
        {
            typeName = defExpr.Type.ToString().Trim();
            if (typeName.Length == 0) return false;
            interfaces = ComponentMetadataTable.SynthesizeInterfacesForTypeText(typeName);
            return true;
        }

        if (parsed is ObjectCreationExpressionSyntax objCreate)
        {
            typeName = objCreate.Type.ToString().Trim();
            if (typeName.Length == 0) return false;
            interfaces = ComponentMetadataTable.SynthesizeInterfacesForTypeText(typeName);
            return true;
        }

        if (parsed is ArrayCreationExpressionSyntax arrCreate)
        {
            string elemTypeText = arrCreate.Type.ElementType.ToString().Trim();
            if (elemTypeText.Length == 0) return false;
            var sbArr = new StringBuilder(elemTypeText);
            for (int r = 0; r < arrCreate.Type.RankSpecifiers.Count; r++)
            {
                int rank = arrCreate.Type.RankSpecifiers[r].Rank;
                sbArr.Append('[');
                if (rank > 1) sbArr.Append(',', rank - 1);
                sbArr.Append(']');
            }

            typeName = sbArr.ToString();
            interfaces = ComponentMetadataTable.SynthesizeInterfacesForTypeText(typeName);
            return true;
        }

        if (parsed is ElementAccessExpressionSyntax elemAccess &&
            TryInferExpressionTypeText(elemAccess.Expression.ToString(), out string collType, out EquatableArray<string> collIfaces) &&
            TryExtractCollectionElementType(collType, collIfaces, out string elemType))
        {
            typeName = elemType;
            interfaces = ComponentMetadataTable.SynthesizeInterfacesForTypeText(typeName);
            return true;
        }

        if (parsed is InvocationExpressionSyntax inv &&
            inv.Expression is MemberAccessExpressionSyntax ma &&
            ma.Name is GenericNameSyntax gName &&
            string.Equals(gName.Identifier.ValueText, "Empty", StringComparison.Ordinal) &&
            gName.TypeArgumentList.Arguments.Count == 1 &&
            ma.Expression.ToString().Trim() is "Array" or "System.Array" or "global::System.Array")
        {
            string elem = gName.TypeArgumentList.Arguments[0].ToString().Trim();
            typeName = elem + "[]";
            interfaces = ComponentMetadataTable.SynthesizeInterfacesForTypeText(typeName);
            return true;
        }

        return false;
    }
}
