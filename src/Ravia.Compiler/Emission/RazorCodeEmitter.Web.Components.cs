using System.Globalization;
using System.Text;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private void EmitWebChildComponent(RazorElementNode el, int indent)
    {
        if (_webChildRecords is null || !_webChildRecords.TryGetValue(el, out WebChildRecord? childRec))
        {
            return;
        }

        string idSuffix = childRec.CallSiteId.ToString(CultureInfo.InvariantCulture);
        string childKeyExpr = childRec.ExplicitKeyExpr is not null || _webKeyScopes.Count > 0
            ? BuildWebStableKeyExpression(childRec.CallSiteId, childRec.ExplicitKeyExpr)
            : "0u";
        string childVar = "__wchild" + idSuffix;
        string childIdVar = "__wchildId" + idSuffix;
        string keyVar = "__wchildKey" + idSuffix;
        string changedVar = "__wchildChanged" + idSuffix;
        string resolvedTagType = childRec.ResolvedTagType;

        AppendWebIndent(indent);
        _webBody.AppendLine("{");
        int inner = indent + 4;

        AppendWebIndent(inner);
        _webBody.Append("uint ").Append(keyVar).Append(" = ").Append(childKeyExpr).AppendLine(";");

        if (childRec.PureDataGeneric is not null)
        {
            EmitWebPureDataGenericChild(el, childRec, idSuffix, keyVar, inner);
            AppendWebIndent(indent);
            _webBody.AppendLine("}");
            return;
        }

        AppendWebIndent(inner);
        _webBody.Append("if (!b.TryGetChild<").Append(resolvedTagType).Append(">(selfId, ")
            .Append(idSuffix).Append("u, ").Append(keyVar).Append(", out ")
            .Append(resolvedTagType).Append("? ").Append(childVar)
            .Append(", out global::Ravia.ComponentId ").Append(childIdVar).AppendLine("))");
        AppendWebIndent(inner);
        _webBody.AppendLine("{");
        EmitWebChildConstruction(childRec, idSuffix, childVar, childIdVar, keyVar, inner + 4);
        AppendWebIndent(inner);
        _webBody.AppendLine("}");

        if (childRec.RefAttr is { } refAttr)
        {
            string target = refAttr.Value.Trim();
            SourceSpan refSpan = refAttr.ValueSpan.Length > 0 ? refAttr.ValueSpan : refAttr.Span;
            AppendWebIndent(inner);
            _webBody.Append(target).Append(" = ").Append(childVar).AppendLine(";");
            if (_webConditionalDepth > 0 && _webLoopDepth == 0)
            {
                if (!_webConditionalRefFlagByTarget.TryGetValue(target, out string? flagVar) || flagVar is null)
                {
                    flagVar = "__wrefVisited_" + _webConditionalRefTrackers.Count.ToString(CultureInfo.InvariantCulture);
                    _webConditionalRefFlagByTarget[target] = flagVar;
                    _webConditionalRefTrackers.Add((target, flagVar, refSpan));
                }

                AppendWebIndent(inner);
                _webBody.Append(flagVar).AppendLine(" = true;");
            }
        }

        AppendWebIndent(inner);
        _webBody.Append("bool ").Append(changedVar).AppendLine(" = false;");

        if (!string.IsNullOrEmpty(childRec.StyleSetupCode))
        {
            _webBody.Append(childRec.StyleSetupCode);
        }

        if (childRec.StyleOverrideExpr is not null)
        {
            string styleValVar = "__wp" + idSuffix + "_style";
            AppendWebIndent(inner);
            _webBody.Append("if (global::Ravia.RaviaParameterComparer.For(")
                .Append(childVar).Append(".Style).HasChanged(").Append(childRec.StyleOverrideExpr)
                .Append(", out var ").Append(styleValVar).AppendLine("))");
            AppendWebIndent(inner);
            _webBody.AppendLine("{");
            AppendWebIndent(inner + 4);
            _webBody.Append(childVar).Append(".Style = ").Append(styleValVar).AppendLine(";");
            AppendWebIndent(inner + 4);
            _webBody.Append(changedVar).AppendLine(" = true;");
            AppendWebIndent(inner);
            _webBody.AppendLine("}");
        }

        if (childRec.ParamExprs is not null)
        {
            for (int i = 0; i < childRec.ParamExprs.Count; i++)
            {
                (string propName, string valueExpr) = childRec.ParamExprs[i];
                string valVar = "__wp" + idSuffix + "_" + i.ToString(CultureInfo.InvariantCulture);

                AppendWebIndent(inner);
                _webBody.Append("if (global::Ravia.RaviaParameterComparer.For(")
                    .Append(childVar).Append('.').Append(propName).Append(").HasChanged(").Append(valueExpr)
                    .Append(", out var ").Append(valVar).AppendLine("))");
                AppendWebIndent(inner);
                _webBody.AppendLine("{");
                AppendWebIndent(inner + 4);
                _webBody.Append(childVar).Append('.').Append(propName).Append(" = ").Append(valVar).AppendLine(";");
                AppendWebIndent(inner + 4);
                _webBody.Append(changedVar).AppendLine(" = true;");
                AppendWebIndent(inner);
                _webBody.AppendLine("}");
            }
        }

        if (childRec.Binds is not null)
        {
            for (int i = 0; i < childRec.Binds.Count; i++)
            {
                WebRecordedBind bp = childRec.Binds[i];
                string bIdx = i.ToString(CultureInfo.InvariantCulture);
                string valVar = "__wp" + idSuffix + "_bv" + bIdx;
                string cbVar = "__wp" + idSuffix + "_bc" + bIdx;
                string cbCtor = $"new global::Ravia.RaviaCallback<{bp.ValueTypeName}>(this, {bp.ThunkName})";

                AppendWebIndent(inner);
                _webBody.Append("if (global::Ravia.RaviaParameterComparer.For(")
                    .Append(childVar).Append('.').Append(bp.PropName).Append(").HasChanged(").Append(bp.Expr)
                    .Append(", out var ").Append(valVar).AppendLine("))");
                AppendWebIndent(inner);
                _webBody.AppendLine("{");
                AppendWebIndent(inner + 4);
                _webBody.Append(childVar).Append('.').Append(bp.PropName).Append(" = ").Append(valVar).AppendLine(";");
                AppendWebIndent(inner + 4);
                _webBody.Append(changedVar).AppendLine(" = true;");
                AppendWebIndent(inner);
                _webBody.AppendLine("}");

                AppendWebIndent(inner);
                _webBody.Append("if (global::Ravia.RaviaParameterComparer.For(")
                    .Append(childVar).Append('.').Append(bp.CallbackPropertyName).Append(").HasChanged(").Append(cbCtor)
                    .Append(", out var ").Append(cbVar).AppendLine("))");
                AppendWebIndent(inner);
                _webBody.AppendLine("{");
                AppendWebIndent(inner + 4);
                _webBody.Append(childVar).Append('.').Append(bp.CallbackPropertyName).Append(" = ").Append(cbVar).AppendLine(";");
                AppendWebIndent(inner + 4);
                _webBody.Append(changedVar).AppendLine(" = true;");
                AppendWebIndent(inner);
                _webBody.AppendLine("}");
            }
        }

        if (childRec.Fragments is not null)
        {
            for (int i = 0; i < childRec.Fragments.Count; i++)
            {
                WebRecordedFragment frag = childRec.Fragments[i];
                string webThunkName = EmitWebLiftedFragmentMethod(frag);
                string fragLocal = "__wp" + idSuffix + "_f" + i.ToString(CultureInfo.InvariantCulture);
                string fragValVar = "__wp" + idSuffix + "_fv" + i.ToString(CultureInfo.InvariantCulture);
                string fragType = frag.Slot.IsTyped
                    ? $"global::Ravia.RenderFragment<{frag.Slot.ContextTypeName}>"
                    : "global::Ravia.RenderFragment";
                string fragCtor = $"new {fragType}(this, selfId, {frag.NativeThunkName}, {keyVar})";

                AppendWebIndent(inner);
                _webBody.Append(fragType).Append(' ').Append(fragLocal).Append(" = ").Append(fragCtor).AppendLine(";");
                AppendWebIndent(inner);
                _webBody.Append("b.RegisterWebFragment(in ").Append(fragLocal).Append(", ").Append(webThunkName).AppendLine(");");

                AppendWebIndent(inner);
                _webBody.Append("if (global::Ravia.RaviaParameterComparer.For(")
                    .Append(childVar).Append('.').Append(frag.Slot.Name).Append(").HasChanged(").Append(fragLocal)
                    .Append(", out var ").Append(fragValVar).AppendLine("))");
                AppendWebIndent(inner);
                _webBody.AppendLine("{");
                AppendWebIndent(inner + 4);
                _webBody.Append(childVar).Append('.').Append(frag.Slot.Name).Append(" = ").Append(fragValVar).AppendLine(";");
                AppendWebIndent(inner + 4);
                _webBody.Append(changedVar).AppendLine(" = true;");
                AppendWebIndent(inner);
                _webBody.AppendLine("}");
            }
        }

        if (_webCapabilities.HasChildClassHint && FindWebAttrValue(el, "Class") is not null)
        {
            AppendWebIndent(inner);
            _webBody.Append("b.SetNextChildClassHint(").Append(BuildWebClassArg(el, basePrefix: null)).AppendLine(");");
        }

        AppendWebIndent(inner);
        _webBody.Append("b.RenderChild(").Append(childVar).Append(", ").Append(childIdVar)
            .Append(", ").Append(changedVar);
        if (childRec.ForceRender)
        {
            _webBody.Append(", forceRender: true");
        }

        _webBody.AppendLine(");");

        AppendWebIndent(indent);
        _webBody.AppendLine("}");
    }

    private void EmitWebChildConstruction(
        WebChildRecord childRec,
        string idSuffix,
        string childVar,
        string childIdVar,
        string keyVar,
        int indent)
    {
        ComponentDiDescriptor di = childRec.HasMetadata ? childRec.Desc.Di : default;
        bool isScoped = di.IsScoped;

        if (!isScoped)
        {
            EmitWebChildNewExpression(childRec.ResolvedTagType, in di.Constructor, idSuffix, childVar, indent, childRec.TypeArgMap);
            AppendWebIndent(indent);
            _webBody.Append(childIdVar).Append(" = b.MountChild(selfId, ").Append(idSuffix)
                .Append("u, ").Append(keyVar).Append(", ").Append(childVar).AppendLine(");");
            return;
        }

        string scopeVar = "__wscope" + idSuffix;
        string mountedVar = "__wmounted" + idSuffix;
        AppendWebIndent(indent);
        _webBody.Append("global::Ravia.RaviaServiceScopeHandle ").Append(scopeVar)
            .AppendLine(" = b.BeginComponentScope(selfId);");
        AppendWebIndent(indent);
        _webBody.Append("bool ").Append(mountedVar).AppendLine(" = false;");
        AppendWebIndent(indent);
        _webBody.AppendLine("try");
        AppendWebIndent(indent);
        _webBody.AppendLine("{");
        AppendWebIndent(indent + 4);
        _webBody.Append("b.PushActiveScope(in ").Append(scopeVar).AppendLine(");");
        AppendWebIndent(indent + 4);
        _webBody.AppendLine("try");
        AppendWebIndent(indent + 4);
        _webBody.AppendLine("{");
        EmitWebChildNewExpression(childRec.ResolvedTagType, in di.Constructor, idSuffix, childVar, indent + 8, childRec.TypeArgMap);
        AppendWebIndent(indent + 4);
        _webBody.AppendLine("}");
        AppendWebIndent(indent + 4);
        _webBody.AppendLine("finally");
        AppendWebIndent(indent + 4);
        _webBody.AppendLine("{");
        AppendWebIndent(indent + 8);
        _webBody.AppendLine("b.PopActiveScope();");
        AppendWebIndent(indent + 4);
        _webBody.AppendLine("}");
        AppendWebIndent(indent + 4);
        _webBody.Append(childIdVar).Append(" = b.MountScopedChild(selfId, ").Append(idSuffix)
            .Append("u, ").Append(keyVar).Append(", ").Append(childVar).Append(", ").Append(scopeVar).AppendLine(");");
        AppendWebIndent(indent + 4);
        _webBody.Append(mountedVar).AppendLine(" = true;");
        AppendWebIndent(indent);
        _webBody.AppendLine("}");
        AppendWebIndent(indent);
        _webBody.AppendLine("finally");
        AppendWebIndent(indent);
        _webBody.AppendLine("{");
        AppendWebIndent(indent + 4);
        _webBody.Append("if (!").Append(mountedVar).AppendLine(")");
        AppendWebIndent(indent + 4);
        _webBody.AppendLine("{");
        AppendWebIndent(indent + 8);
        _webBody.Append(scopeVar).AppendLine(".Dispose();");
        AppendWebIndent(indent + 4);
        _webBody.AppendLine("}");
        AppendWebIndent(indent);
        _webBody.AppendLine("}");
    }

    private void EmitWebChildNewExpression(
        string tagName,
        in ConstructorDiDescriptor ctor,
        string idSuffix,
        string childVar,
        int indent,
        Dictionary<string, string>? typeArgMap)
    {
        if (ctor.Status != DiConstructorStatus.Valid || ctor.Parameters.IsEmpty)
        {
            AppendWebIndent(indent);
            _webBody.Append(childVar).Append(" = new ").Append(tagName).AppendLine("();");
            return;
        }

        AppendWebIndent(indent);
        _webBody.Append(childVar).Append(" = new ").Append(tagName).Append('(');
        for (int i = 0; i < ctor.Parameters.Length; i++)
        {
            if (i > 0)
            {
                _webBody.Append(", ");
            }

            DiConstructorParamDescriptor p = ctor.Parameters[i];
            string pTypeName = typeArgMap is { Count: > 0 }
                ? ComponentMetadataTable.SubstituteTypeParameters(p.TypeName, typeArgMap)
                : p.TypeName;
            string serviceType = StripTrailingNullableForDi(pTypeName);
            if (p.HasDefaultValue)
            {
                string tmpVar = "__wdi_" + idSuffix + "_" + i.ToString(CultureInfo.InvariantCulture);
                string defaultExpr = string.IsNullOrEmpty(p.DefaultValueExpr)
                    ? $"default({pTypeName})"
                    : (typeArgMap is { Count: > 0 }
                        ? ComponentMetadataTable.SubstituteTypeParameters(p.DefaultValueExpr!, typeArgMap)
                        : p.DefaultValueExpr!);
                _webBody.Append("(b.TryGetService<").Append(serviceType).Append(">(out var ")
                    .Append(tmpVar).Append(") ? (").Append(pTypeName).Append(")").Append(tmpVar)
                    .Append(" : (").Append(pTypeName).Append(")(").Append(defaultExpr).Append("))");
            }
            else if (p.IsNullable && p.IsNullableValueType)
            {
                _webBody.Append("b.GetOptionalValueService<").Append(serviceType).Append(">()");
            }
            else if (p.IsNullable)
            {
                _webBody.Append("b.GetOptionalService<").Append(serviceType).Append(">()");
            }
            else
            {
                _webBody.Append("b.GetRequiredService<").Append(serviceType)
                    .Append(">(typeof(").Append(tagName).Append("))");
            }
        }

        _webBody.AppendLine(");");
    }

    private string EmitWebLiftedFragmentMethod(WebRecordedFragment frag)
    {
        int id = _webFragmentCounter++;
        string suffix = id.ToString(CultureInfo.InvariantCulture);
        string thunkName = "__RenderWebFragThunk_" + suffix;
        string bodyName = "__RenderWebFragBody_" + suffix;

        StringBuilder savedBody = _webBody;
        var savedKeyScopes = new List<KeyScopeFrame>(_webKeyScopes);
        int savedCondDepth = _webConditionalDepth;
        int savedLoopDepth = _webLoopDepth;
        var savedTrackers = new List<(string TargetExpr, string FlagVar, SourceSpan Span)>(_webConditionalRefTrackers);
        var savedFlags = new Dictionary<string, string>(_webConditionalRefFlagByTarget, StringComparer.Ordinal);
        var fragBody = new StringBuilder(256);

        _webBody = fragBody;
        _webKeyScopes.Clear();
        _webKeyScopes.Add(new KeyScopeFrame(isExplicitKey: true, "__scopeKey"));
        _webConditionalDepth = 0;
        _webLoopDepth = frag.Slot.IsTyped ? 1 : 0;
        _webConditionalRefTrackers.Clear();
        _webConditionalRefFlagByTarget.Clear();
        List<(string TargetExpr, string FlagVar, SourceSpan Span)> fragTrackers;
        try
        {
            EmitWebNodeList(frag.Children, indent: 8);
            fragTrackers = new List<(string, string, SourceSpan)>(_webConditionalRefTrackers);
        }
        finally
        {
            _webBody = savedBody;
            _webKeyScopes.Clear();
            _webKeyScopes.AddRange(savedKeyScopes);
            _webConditionalDepth = savedCondDepth;
            _webLoopDepth = savedLoopDepth;
            _webConditionalRefTrackers.Clear();
            _webConditionalRefTrackers.AddRange(savedTrackers);
            _webConditionalRefFlagByTarget.Clear();
            foreach (var kv in savedFlags)
            {
                _webConditionalRefFlagByTarget[kv.Key] = kv.Value;
            }
        }

        AppendLineHidden(_webFragmentMethods);
        if (frag.Slot.IsTyped)
        {
            string ctxType = frag.Slot.ContextTypeName!;
            string ctxIdent = frag.ContextIdentifier;
            _webFragmentMethods.Append("    private static void ").Append(thunkName)
                .Append("(object __owner, scoped ref global::Ravia.Web.WebTreeBuilder b, global::Ravia.ComponentId selfId, uint __scopeKey, in ")
                .Append(ctxType).Append(' ').Append(ctxIdent).AppendLine(")");
            _webFragmentMethods.Append("        => ((").Append(SelfTypeName).Append(")__owner).")
                .Append(bodyName).Append("(ref b, selfId, __scopeKey, in ").Append(ctxIdent).AppendLine(");");
            _webFragmentMethods.AppendLine();
            _webFragmentMethods.Append("    private void ").Append(bodyName)
                .Append("(scoped ref global::Ravia.Web.WebTreeBuilder b, global::Ravia.ComponentId selfId, uint __scopeKey, in ")
                .Append(ctxType).Append(' ').Append(ctxIdent).AppendLine(")");
        }
        else
        {
            _webFragmentMethods.Append("    private static void ").Append(thunkName)
                .AppendLine("(object __owner, scoped ref global::Ravia.Web.WebTreeBuilder b, global::Ravia.ComponentId selfId, uint __scopeKey)");
            _webFragmentMethods.Append("        => ((").Append(SelfTypeName).Append(")__owner).")
                .Append(bodyName).AppendLine("(ref b, selfId, __scopeKey);");
            _webFragmentMethods.AppendLine();
            _webFragmentMethods.Append("    private void ").Append(bodyName)
                .AppendLine("(scoped ref global::Ravia.Web.WebTreeBuilder b, global::Ravia.ComponentId selfId, uint __scopeKey)");
        }

        _webFragmentMethods.AppendLine("    {");
        if (!frag.Slot.IsTyped)
        {
            EmitConditionalRefDecls(_webFragmentMethods, fragTrackers);
        }

        _webFragmentMethods.Append(fragBody);
        if (!frag.Slot.IsTyped)
        {
            EmitConditionalRefClearTail(_webFragmentMethods, fragTrackers);
        }

        AppendLineHidden(_webFragmentMethods);
        _webFragmentMethods.AppendLine("    }");
        _webFragmentMethods.AppendLine();
        return thunkName;
    }

    private void EmitWebPureDataGenericChild(RazorElementNode el, WebChildRecord childRec, string idSuffix, string keyVar, int innerIndent)
    {
        WebPureDataGenericRecord pdg = childRec.PureDataGeneric!;
        string helperName = "__RenderWebGenericChild_" + pdg.HelperId.ToString(CultureInfo.InvariantCulture);

        if (!string.IsNullOrEmpty(childRec.StyleSetupCode))
        {
            _webBody.Append(childRec.StyleSetupCode);
        }

        if (_webCapabilities.HasChildClassHint && FindWebAttrValue(el, "Class") is not null)
        {
            AppendWebIndent(innerIndent);
            _webBody.Append("b.SetNextChildClassHint(").Append(BuildWebClassArg(el, basePrefix: null)).AppendLine(");");
        }

        AppendWebIndent(innerIndent);
        _webBody.Append(helperName).Append("(ref b, selfId, ").Append(keyVar);
        if (childRec.StyleOverrideExpr is not null)
        {
            _webBody.Append(", ").Append(childRec.StyleOverrideExpr);
        }

        for (int i = 0; i < pdg.HelperParams.Count; i++)
        {
            _webBody.Append(", ").Append(pdg.HelperParams[i].CallExpr);
        }

        _webBody.AppendLine(");");

        // Emit companion web generic helper method into _webFragmentMethods.
        var helperSb = new StringBuilder(512);
        AppendLineHidden(helperSb);
        helperSb.Append("    private void ").Append(helperName).Append('<');
        for (int i = 0; i < pdg.HelperTypeParams.Count; i++)
        {
            if (i > 0) helperSb.Append(", ");
            helperSb.Append(pdg.HelperTypeParams[i].MethodParam);
        }

        helperSb.Append(">(scoped ref global::Ravia.Web.WebTreeBuilder b, global::Ravia.ComponentId selfId, uint __childKey");
        if (childRec.StyleOverrideExpr is not null)
        {
            helperSb.Append(", global::Ravia.StyleOverride __styleOverride");
        }

        for (int i = 0; i < pdg.HelperParams.Count; i++)
        {
            helperSb.Append(", ").Append(pdg.HelperParams[i].TypeName).Append(' ').Append(pdg.HelperParams[i].ParamName);
        }

        helperSb.AppendLine(")");
        for (int i = 0; i < pdg.HelperTypeParams.Count; i++)
        {
            string? clause = pdg.HelperTypeParams[i].ConstraintClause;
            if (!string.IsNullOrWhiteSpace(clause))
            {
                string subClause = ComponentMetadataTable.SubstituteTypeParameters(clause!, pdg.FullMap);
                helperSb.Append("        ").AppendLine(subClause);
            }
        }

        helperSb.AppendLine("    {");
        helperSb.Append("        if (!b.TryGetChild<").Append(pdg.ClosedTag).Append(">(selfId, ")
            .Append(idSuffix).Append("u, __childKey, out ").Append(pdg.ClosedTag)
            .AppendLine("? __child, out global::Ravia.ComponentId __childId))");
        helperSb.AppendLine("        {");

        StringBuilder savedWebBody = _webBody;
        _webBody = helperSb;
        try
        {
            EmitWebChildConstruction(childRec, idSuffix, "__child", "__childId", "__childKey", indent: 12);
        }
        finally
        {
            _webBody = savedWebBody;
        }

        helperSb.AppendLine("        }");
        helperSb.AppendLine("        bool __childChanged = false;");

        if (childRec.StyleOverrideExpr is not null)
        {
            helperSb.AppendLine("        if (global::Ravia.RaviaParameterComparer.For(__child.Style).HasChanged(__styleOverride, out var __pStyle))");
            helperSb.AppendLine("        {");
            helperSb.AppendLine("            __child.Style = __pStyle;");
            helperSb.AppendLine("            __childChanged = true;");
            helperSb.AppendLine("        }");
        }

        for (int i = 0; i < pdg.HelperParams.Count; i++)
        {
            var hp = pdg.HelperParams[i];
            string pVar = "__pv" + i.ToString(CultureInfo.InvariantCulture);
            helperSb.Append("        if (global::Ravia.RaviaParameterComparer.For(__child.").Append(hp.PropName)
                .Append(").HasChanged(").Append(hp.ParamName).Append(", out var ").Append(pVar).AppendLine("))");
            helperSb.AppendLine("        {");
            helperSb.Append("            __child.").Append(hp.PropName).Append(" = ").Append(pVar).AppendLine(";");
            helperSb.AppendLine("            __childChanged = true;");
            helperSb.AppendLine("        }");
        }

        if (childRec.Binds is not null)
        {
            for (int i = 0; i < childRec.Binds.Count; i++)
            {
                WebRecordedBind bp = childRec.Binds[i];
                string cbCtor = $"new global::Ravia.RaviaCallback<{bp.ValueTypeName}>(this, {bp.ThunkName})";
                string bvVar = "__pbv" + i.ToString(CultureInfo.InvariantCulture);
                string bcVar = "__pbc" + i.ToString(CultureInfo.InvariantCulture);
                helperSb.Append("        if (global::Ravia.RaviaParameterComparer.For(__child.").Append(bp.PropName)
                    .Append(").HasChanged(").Append(bp.Expr).Append(", out var ").Append(bvVar).AppendLine("))");
                helperSb.AppendLine("        {");
                helperSb.Append("            __child.").Append(bp.PropName).Append(" = ").Append(bvVar).AppendLine(";");
                helperSb.AppendLine("            __childChanged = true;");
                helperSb.AppendLine("        }");
                helperSb.Append("        if (global::Ravia.RaviaParameterComparer.For(__child.").Append(bp.CallbackPropertyName)
                    .Append(").HasChanged(").Append(cbCtor).Append(", out var ").Append(bcVar).AppendLine("))");
                helperSb.AppendLine("        {");
                helperSb.Append("            __child.").Append(bp.CallbackPropertyName).Append(" = ").Append(bcVar).AppendLine(";");
                helperSb.AppendLine("            __childChanged = true;");
                helperSb.AppendLine("        }");
            }
        }

        if (childRec.Fragments is not null)
        {
            for (int i = 0; i < childRec.Fragments.Count; i++)
            {
                WebRecordedFragment frag = childRec.Fragments[i];
                string webThunkName = EmitWebLiftedFragmentMethod(frag);
                string fragLocal = "__pfL" + i.ToString(CultureInfo.InvariantCulture);
                string fragValVar = "__pf" + i.ToString(CultureInfo.InvariantCulture);
                string fragType = frag.Slot.IsTyped
                    ? $"global::Ravia.RenderFragment<{frag.Slot.ContextTypeName}>"
                    : "global::Ravia.RenderFragment";
                string fragCtor = $"new {fragType}(this, selfId, {frag.NativeThunkName}, __childKey)";
                helperSb.Append("        ").Append(fragType).Append(' ').Append(fragLocal).Append(" = ").Append(fragCtor).AppendLine(";");
                helperSb.Append("        b.RegisterWebFragment(in ").Append(fragLocal).Append(", ").Append(webThunkName).AppendLine(");");
                helperSb.Append("        if (global::Ravia.RaviaParameterComparer.For(__child.").Append(frag.Slot.Name)
                    .Append(").HasChanged(").Append(fragLocal).Append(", out var ").Append(fragValVar).AppendLine("))");
                helperSb.AppendLine("        {");
                helperSb.Append("            __child.").Append(frag.Slot.Name).Append(" = ").Append(fragValVar).AppendLine(";");
                helperSb.AppendLine("            __childChanged = true;");
                helperSb.AppendLine("        }");
            }
        }

        helperSb.Append("        b.RenderChild(__child, __childId, __childChanged");
        if (childRec.ForceRender)
        {
            helperSb.Append(", forceRender: true");
        }

        helperSb.AppendLine(");");
        helperSb.AppendLine("    }");
        helperSb.AppendLine();
        _webFragmentMethods.Append(helperSb);
    }
}
