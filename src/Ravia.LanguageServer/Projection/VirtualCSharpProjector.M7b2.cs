using System.Globalization;
using System.Text;
using Ravia.Compiler.Emission;
using Ravia.Compiler.Parsing;

namespace Ravia.LanguageServer.Projection;

internal sealed partial class VirtualCSharpProjector
{
    private void EmitProjectedClassHeader()
    {
        bool omitDefaultBase = _doc.Inherits is not null ||
            (_components.TryResolveSelf(_doc.Namespace, _doc.ComponentName, _doc.TypeParams.Length, out ComponentDescriptor selfDesc) &&
             selfDesc.HasCustomBaseClass);

        _sb.Append("public partial class ").Append(_doc.ComponentName);
        if (!_doc.TypeParams.IsEmpty)
        {
            _sb.Append('<');
            for (int i = 0; i < _doc.TypeParams.Length; i++)
            {
                if (i > 0) _sb.Append(", ");
                RazorTypeParamDirective tp = _doc.TypeParams[i];
                AppendMapped(tp.Name, tp.NameSpan);
            }

            _sb.Append('>');
        }

        bool emittedColon = false;
        if (_doc.Inherits is not null)
        {
            _sb.Append(" : ");
            AppendMapped(_doc.Inherits.BaseTypeName, _doc.Inherits.TypeSpan);
            emittedColon = true;
        }
        else if (!omitDefaultBase)
        {
            _sb.Append(" : global::Ravia.RaviaComponent");
            emittedColon = true;
        }

        if (!_doc.Implements.IsEmpty)
        {
            var seenImpl = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < _doc.Implements.Length; i++)
            {
                RazorImplementsDirective impl = _doc.Implements[i];
                if (string.IsNullOrWhiteSpace(impl.InterfaceName) || !seenImpl.Add(impl.InterfaceName))
                {
                    continue;
                }

                _sb.Append(emittedColon ? ", " : " : ");
                AppendMapped(impl.InterfaceName, impl.TypeSpan);
                emittedColon = true;
            }
        }

        _sb.AppendLine();

        for (int i = 0; i < _doc.TypeParams.Length; i++)
        {
            RazorTypeParamDirective tp = _doc.TypeParams[i];
            if (!string.IsNullOrWhiteSpace(tp.ConstraintClause))
            {
                _sb.Append("    ");
                AppendMapped(tp.ConstraintClause!, tp.ConstraintSpan);
                _sb.AppendLine();
            }
        }
    }

    private void ProjectCustomComponentHeader(
        RazorElementNode el,
        out string? compVar,
        out bool hasMetadata,
        out ComponentDescriptor compDesc,
        out HashSet<string>? explicitTypeParamNames,
        out Dictionary<string, string>? typeArgMap,
        out HashSet<string>? consumedByHelperAttrs,
        int indent)
    {
        var passedAttrNames = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < el.Attributes.Length; i++)
        {
            passedAttrNames.Add(el.Attributes[i].Name);
        }

        hasMetadata = _components.TryResolveComponent(
            el.TagName,
            _doc.Namespace,
            _doc.Usings,
            passedAttrNames,
            out compDesc,
            out _);

        compVar = "__comp" + (++_tempCounter).ToString(CultureInfo.InvariantCulture);
        SourceSpan tagNameSpan = FindTagNameSpan(el);
        explicitTypeParamNames = null;
        typeArgMap = null;
        consumedByHelperAttrs = null;

        if (!hasMetadata || !compDesc.IsGeneric)
        {
            AppendIndent(indent);
            _sb.Append("global::System.Type ").Append(compVar).Append("_t = typeof(");
            string typeName = hasMetadata ? ThreeTextRewriter.TypeName(el.TagName, in compDesc) : el.TagName;
            _sb.Append(typeName, 0, typeName.Length - el.TagName.Length);
            AppendMapped(el.TagName, tagNameSpan);
            _sb.AppendLine(");");
            AppendIndent(indent);
            _sb.Append(typeName).Append(' ').Append(compVar).AppendLine(" = default!;");
            return;
        }

        explicitTypeParamNames = new HashSet<string>(StringComparer.Ordinal);
        typeArgMap = new Dictionary<string, string>(compDesc.TypeParameters.Length, StringComparer.Ordinal);
        var childTypeParamSet = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < compDesc.TypeParameters.Length; i++)
        {
            childTypeParamSet.Add(compDesc.TypeParameters[i].Name);
        }

        // 1. Explicit T* attributes.
        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (childTypeParamSet.Contains(attr.Name))
            {
                explicitTypeParamNames.Add(attr.Name);
                string val = attr.Value.Trim();
                if (val.Length > 0)
                {
                    typeArgMap[attr.Name] = val;
                }
            }
        }

        // 2. Compile-time inference from parent component self members / @code / @inject / @ref.
        if (typeArgMap.Count < compDesc.TypeParameters.Length)
        {
            ComponentDescriptor selfDesc = _components.TryResolveSelf(_doc.Namespace, _doc.ComponentName, _doc.TypeParams.Length, out ComponentDescriptor resolvedSelf)
                ? resolvedSelf
                : ComponentMetadataTable.ExtractSelfDescriptor(_doc);
            InferProjectedGenericTypeArgs(el, compDesc, selfDesc, childTypeParamSet, typeArgMap);
        }

        bool allResolved = typeArgMap.Count == compDesc.TypeParameters.Length;
        if (allResolved)
        {
            var sbArgs = new StringBuilder(32);
            sbArgs.Append('<');
            for (int i = 0; i < compDesc.TypeParameters.Length; i++)
            {
                if (i > 0) sbArgs.Append(", ");
                sbArgs.Append(typeArgMap[compDesc.TypeParameters[i].Name]);
            }

            sbArgs.Append('>');
            string genericArgs = sbArgs.ToString();
            AppendIndent(indent);
            _sb.Append("global::System.Type ").Append(compVar).Append("_t = typeof(");
            AppendMapped(el.TagName, tagNameSpan);
            _sb.Append(genericArgs).AppendLine(");");
            AppendIndent(indent);
            _sb.Append(el.TagName).Append(genericArgs).Append(' ').Append(compVar).AppendLine(" = default!;");
            return;
        }

        // Open generic typeof(Tag<>) avoids CS0305 even when args are inferred by Roslyn or still being typed.
        string openSuffix = "<" + new string(',', compDesc.TypeParameters.Length - 1) + ">";
        AppendIndent(indent);
        _sb.Append("global::System.Type ").Append(compVar).Append("_t = typeof(");
        AppendMapped(el.TagName, tagNameSpan);
        _sb.Append(openSuffix).AppendLine(");");

        // 3. Roslyn C# local generic helper inference for expressions not statically known in SelfMemberTypes
        //    (e.g. `@GetTagValue()`, `@_vm.Products`, `@foreach` / fragment locals) — avoids fabricating Tag<string>!
        if (TryProjectGenericHelperInference(el, compDesc, compVar, typeArgMap, out consumedByHelperAttrs, indent))
        {
            return;
        }

        // Uncovered TParams on an incomplete tag while typing: leave compVar null so expression attributes
        // project cleanly as `_ = (<MappedAttrExpr>);` without spurious CS0029 / CS0311 on a bogus Tag<string>.
        compVar = null;
    }

    private bool TryProjectGenericHelperInference(
        RazorElementNode el,
        ComponentDescriptor compDesc,
        string compVar,
        Dictionary<string, string> typeArgMap,
        out HashSet<string>? consumedAttrNames,
        int indent)
    {
        consumedAttrNames = null;

        var unresolved = new List<ComponentTypeParamDescriptor>(compDesc.TypeParameters.Length);
        var unresolvedSet = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < compDesc.TypeParameters.Length; i++)
        {
            ComponentTypeParamDescriptor tp = compDesc.TypeParameters[i];
            if (!typeArgMap.ContainsKey(tp.Name))
            {
                unresolved.Add(tp);
                unresolvedSet.Add(tp.Name);
            }
        }

        if (unresolved.Count == 0)
        {
            return false;
        }

        // Collect passed expression attributes whose parameter type template references any unresolved TParam.
        var coveringAttrs = new List<(RazorAttributeNode Attr, string PropName, string TypeTemplate, bool IsBind)>(4);
        var coveredTParams = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            bool isBind = attr.Name.StartsWith("@bind-", StringComparison.Ordinal) && attr.Name.IndexOf(':') < 0;
            if (!isBind && attr.ValueKind != RazorAttributeValueKind.Expression)
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(attr.Value))
            {
                continue;
            }

            string propName = isBind ? attr.Name.Substring(6) : attr.Name;
            if (!compDesc.TryGetGenericParameter(propName, out ComponentGenericParamDescriptor gp))
            {
                continue;
            }

            bool referencesAny = false;
            for (int u = 0; u < unresolved.Count; u++)
            {
                if (ContainsTypeToken(gp.TypeTemplate, unresolved[u].Name))
                {
                    coveredTParams.Add(unresolved[u].Name);
                    referencesAny = true;
                }
            }

            if (referencesAny)
            {
                coveringAttrs.Add((attr, propName, gp.TypeTemplate, isBind));
            }
        }

        if (coveredTParams.Count < unresolved.Count || coveringAttrs.Count == 0)
        {
            return false;
        }

        // Alpha-rename any unresolved TParam colliding with enclosing component's @typeparam names.
        var enclosingTParams = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < _doc.TypeParams.Length; i++)
        {
            enclosingTParams.Add(_doc.TypeParams[i].Name);
        }

        var fullMap = new Dictionary<string, string>(compDesc.TypeParameters.Length, StringComparer.Ordinal);
        foreach (KeyValuePair<string, string> kvp in typeArgMap)
        {
            fullMap[kvp.Key] = kvp.Value;
        }

        var helperTypeParams = new List<(string MethodParam, string? ConstraintClause)>(unresolved.Count);
        for (int i = 0; i < unresolved.Count; i++)
        {
            ComponentTypeParamDescriptor tp = unresolved[i];
            string methodParam = enclosingTParams.Contains(tp.Name) ? "__T_" + tp.Name : tp.Name;
            fullMap[tp.Name] = methodParam;
            helperTypeParams.Add((methodParam, tp.ConstraintClause));
        }

        var sbClosed = new StringBuilder(el.TagName.Length + 24);
        sbClosed.Append(el.TagName).Append('<');
        for (int i = 0; i < compDesc.TypeParameters.Length; i++)
        {
            if (i > 0) sbClosed.Append(", ");
            sbClosed.Append(fullMap[compDesc.TypeParameters[i].Name]);
        }

        sbClosed.Append('>');
        string closedReturnType = sbClosed.ToString();

        string helperName = "__ravia_g" + (++_tempCounter).ToString(CultureInfo.InvariantCulture);
        AppendIndent(indent);
        _sb.Append(closedReturnType).Append(' ').Append(helperName).Append('<');
        for (int i = 0; i < helperTypeParams.Count; i++)
        {
            if (i > 0) _sb.Append(", ");
            _sb.Append(helperTypeParams[i].MethodParam);
        }

        _sb.Append(">(");
        for (int i = 0; i < coveringAttrs.Count; i++)
        {
            if (i > 0) _sb.Append(", ");
            string pType = ComponentMetadataTable.SubstituteTypeParameters(coveringAttrs[i].TypeTemplate, fullMap);
            _sb.Append(pType).Append(" __p").Append(i.ToString(CultureInfo.InvariantCulture));
        }

        _sb.Append(')');
        for (int i = 0; i < helperTypeParams.Count; i++)
        {
            string? clause = helperTypeParams[i].ConstraintClause;
            if (!string.IsNullOrWhiteSpace(clause))
            {
                _sb.Append(' ').Append(ComponentMetadataTable.SubstituteTypeParameters(clause!, fullMap));
            }
        }

        _sb.AppendLine();
        AppendIndent(indent);
        _sb.AppendLine("{");
        AppendIndent(indent + 4);
        _sb.Append(closedReturnType).AppendLine(" __c = default!;");
        consumedAttrNames = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < coveringAttrs.Count; i++)
        {
            (RazorAttributeNode attr, string propName, _, bool isBind) = coveringAttrs[i];
            if (!isBind)
            {
                consumedAttrNames.Add(attr.Name);
                SourceSpan nameSpan = new SourceSpan(attr.Span.StartOffset, attr.Name.Length, attr.Span.Line, attr.Span.Column);
                AppendIndent(indent + 4);
                _sb.Append("_ = __c.");
                AppendMapped(propName, nameSpan);
                _sb.AppendLine(";");
            }
        }

        AppendIndent(indent + 4);
        _sb.AppendLine("return __c;");
        AppendIndent(indent);
        _sb.AppendLine("}");

        AppendIndent(indent);
        _sb.Append("var ").Append(compVar).Append(" = ").Append(helperName).Append('(');
        for (int i = 0; i < coveringAttrs.Count; i++)
        {
            if (i > 0) _sb.Append(", ");
            RazorAttributeNode attr = coveringAttrs[i].Attr;
            _sb.Append('(');
            if (!coveringAttrs[i].IsBind)
            {
                AppendMapped(attr.Value, attr.ValueSpan);
            }
            else
            {
                _sb.Append(attr.Value.Trim());
            }

            _sb.Append(')');
        }

        _sb.AppendLine(");");
        return true;
    }

    private static bool ContainsTypeToken(string text, string token)
    {
        if (token.Length == 0 || text.Length < token.Length)
        {
            return false;
        }

        int idx = 0;
        while ((idx = text.IndexOf(token, idx, StringComparison.Ordinal)) >= 0)
        {
            bool leftOk = idx == 0 || !(char.IsLetterOrDigit(text[idx - 1]) || text[idx - 1] == '_' || text[idx - 1] == '.');
            int end = idx + token.Length;
            bool rightOk = end == text.Length || !(char.IsLetterOrDigit(text[end]) || text[end] == '_');
            if (leftOk && rightOk)
            {
                return true;
            }

            idx = end;
        }

        return false;
    }

    private static void InferProjectedGenericTypeArgs(
        RazorElementNode el,
        ComponentDescriptor compDesc,
        ComponentDescriptor selfDesc,
        HashSet<string> childTypeParamSet,
        Dictionary<string, string> bindings)
    {
        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "@ref", StringComparison.Ordinal))
            {
                string expr = attr.Value.Trim();
                if (expr.StartsWith("this.", StringComparison.Ordinal)) expr = expr.Substring(5);
                if (selfDesc.TryGetSelfMemberType(expr, out MemberTypeDescriptor refMember))
                {
                    string stripped = ComponentMetadataTable.StripTrailingNullable(refMember.TypeName);
                    if (ComponentMetadataTable.TrySplitGenericType(stripped, out string head, out List<string> args) &&
                        string.Equals(ComponentMetadataTable.GetSimpleTypeName(head), compDesc.Name, StringComparison.Ordinal) &&
                        args.Count == compDesc.TypeParameters.Length)
                    {
                        for (int k = 0; k < compDesc.TypeParameters.Length; k++)
                        {
                            string tpName = compDesc.TypeParameters[k].Name;
                            if (!bindings.ContainsKey(tpName))
                            {
                                bindings[tpName] = args[k];
                            }
                        }
                    }
                }

                continue;
            }

            string propName = attr.Name.StartsWith("@bind-", StringComparison.Ordinal) && attr.Name.IndexOf(':') < 0
                ? attr.Name.Substring(6)
                : attr.Name;

            if (!compDesc.TryGetGenericParameter(propName, out ComponentGenericParamDescriptor gp))
            {
                continue;
            }

            if (attr.ValueKind == RazorAttributeValueKind.Expression)
            {
                string expr = attr.Value.Trim();
                if (expr.StartsWith("this.", StringComparison.Ordinal)) expr = expr.Substring(5);
                if (selfDesc.TryGetSelfMemberType(expr, out MemberTypeDescriptor m))
                {
                    _ = ComponentMetadataTable.TryUnifyTypeTemplate(
                        gp.TypeTemplate,
                        m.TypeName,
                        m.ImplementedInterfaces,
                        childTypeParamSet,
                        bindings);
                }
            }
        }
    }

    private bool TryProjectM7b2Attribute(
        RazorAttributeNode attr,
        RazorElementNode el,
        string? compVar,
        HashSet<string>? explicitTypeParamNames,
        int indent)
    {
        if (explicitTypeParamNames is not null && explicitTypeParamNames.Contains(attr.Name))
        {
            string typeArg = attr.Value.Trim();
            if (typeArg.Length > 0)
            {
                AppendIndent(indent);
                _sb.Append("global::System.Type __tp")
                    .Append((++_tempCounter).ToString(CultureInfo.InvariantCulture))
                    .Append(" = typeof(");
                AppendMapped(typeArg, attr.ValueSpan);
                _sb.AppendLine(");");
            }

            return true;
        }

        if (string.Equals(attr.Name, "@ref", StringComparison.Ordinal))
        {
            string target = attr.Value.Trim();
            if (compVar is not null && target.Length > 0)
            {
                AppendIndent(indent);
                AppendMapped(target, attr.ValueSpan);
                _sb.Append(" = ").Append(compVar).AppendLine(";");
            }

            return true;
        }

        if (RazorParser.IsBindModifierAttribute(attr.Name, out string modKind))
        {
            string raw = attr.Value.Trim();
            if (string.Equals(modKind, "after", StringComparison.Ordinal) && raw.Length > 0)
            {
                AppendIndent(indent);
                _sb.Append("__RaviaBind((global::System.Action)");
                AppendMapped(raw, attr.ValueSpan);
                _sb.AppendLine(");");
            }
            else if (string.Equals(modKind, "event", StringComparison.Ordinal) && compVar is not null && raw.Length > 0)
            {
                AppendIndent(indent);
                _sb.Append("_ = ").Append(compVar).Append('.');
                AppendMapped(raw, attr.ValueSpan);
                _sb.AppendLine(";");
            }

            return true;
        }

        return false;
    }

    private static bool ElementHasCustomBindEvent(RazorElementNode el, string propName)
    {
        string expected = "@bind-" + propName + ":event";
        for (int i = 0; i < el.Attributes.Length; i++)
        {
            if (string.Equals(el.Attributes[i].Name, expected, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
