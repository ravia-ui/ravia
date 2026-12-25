using System.Globalization;
using System.Text;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private void ValidateAndPrepareCustomComponentClass(
        string tagName,
        bool hasMetadata,
        in ComponentDescriptor desc,
        ref RazorAttributeNode? classAttr,
        RazorAttributeNode? styleAttr,
        List<RazorAttributeNode> paramAttrs,
        out bool composeClassWithStyle,
        out string? composedDynamicStyleExpr,
        out ParsedClassAttribute? parsedCustomClass)
    {
        composeClassWithStyle = false;
        composedDynamicStyleExpr = null;
        parsedCustomClass = null;
        if (classAttr is null)
        {
            return;
        }

        parsedCustomClass = ParseClassAttr(classAttr);

        // Diagnose duplicate PublicClass when Class also carries a public stylesheet class.
        if (parsedCustomClass.HasAnyPublicClass)
        {
            for (int i = 0; i < paramAttrs.Count; i++)
            {
                if (string.Equals(paramAttrs[i].Name, "PublicClass", StringComparison.Ordinal))
                {
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV098",
                        paramAttrs[i].Span,
                        tagName,
                        $"Component '<{tagName}>' cannot specify both an explicit 'PublicClass' attribute and a public stylesheet class inside 'Class'."));
                    classAttr = null;
                    parsedCustomClass = null;
                    return;
                }
            }
        }

        if (hasMetadata && !desc.HasStyleOverrideParameter)
        {
            if (desc.HasStylePublicClassParameter &&
                parsedCustomClass.HasAnyPublicClass &&
                !parsedCustomClass.HasAnyLocalStyleTokens &&
                styleAttr is null)
            {
                if (!TryBuildSinglePublicClassExpr(parsedCustomClass, condVars: null, out _))
                {
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV098",
                        classAttr.Span,
                        tagName,
                        $"Component '<{tagName}>' exposes only a single 'PublicClass' parameter without 'Style'; multiple public classes require '[Parameter] public StyleOverride Style {{ get; set; }}'."));
                    classAttr = null;
                    parsedCustomClass = null;
                }

                return;
            }

            _diagnostics.Add(new RazorDiagnosticInfo("RAV026", classAttr.Span, tagName));
            classAttr = null;
            parsedCustomClass = null;
            return;
        }

        if (styleAttr is not null)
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
                    $"'Style' attribute on '<{tagName}>' must be a C# expression of type 'StyleOverride' when combined with 'Class'."));
            }
        }
    }

    private void EmitCustomComponentClassAndPublicClass(
        string tagName,
        bool hasMetadata,
        in ComponentDescriptor desc,
        RazorAttributeNode? classAttr,
        ParsedClassAttribute? parsedCustomClass,
        string? dynamicStyleExpr,
        string idSuffix,
        string? childVar,
        string? changedVar,
        int indent,
        out string? styleOverrideExpr,
        out string? webStyleSetupCode,
        out string? webStyleOverrideExpr,
        out (string Name, string ValueExpr)? boundPublicClassParam)
    {
        styleOverrideExpr = null;
        webStyleSetupCode = null;
        webStyleOverrideExpr = null;
        boundPublicClassParam = null;

        if (classAttr is null || parsedCustomClass is null)
        {
            return;
        }

        if (parsedCustomClass.HasAnyInteractiveVariant)
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV025", classAttr.Span, tagName));
            return;
        }

        if (parsedCustomClass.HasAnyMotionDirective || parsedCustomClass.HasAnyRippleDirective)
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV029", classAttr.Span, tagName));
            return;
        }

        // Case 1: Component exposes [Parameter] StyleClassId PublicClass and Class carries a single public class expression.
        if (parsedCustomClass.HasAnyPublicClass &&
            hasMetadata &&
            desc.HasStylePublicClassParameter &&
            TryBuildSinglePublicClassExpr(parsedCustomClass, condVars: null, out _))
        {
            string pcId = (_styleCounter++).ToString(CultureInfo.InvariantCulture);
            int condStart = _renderBody.Length;
            string?[] condVars = HoistPublicClassConditionVars(pcId, parsedCustomClass, indent, emitLineDirectives: false, varPrefix: "__cc");
            string? webCondSetup = _emitWeb && _renderBody.Length > condStart
                ? _renderBody.ToString(condStart, _renderBody.Length - condStart)
                : null;

            _ = TryBuildSinglePublicClassExpr(parsedCustomClass, condVars, out string? pcExpr);
            if (childVar is not null && changedVar is not null)
            {
                string pcValVar = "__p" + idSuffix + "_pubcls";
                AppendIndent(indent);
                _renderBody.Append("if (global::Ravia.RaviaParameterComparer.For(")
                    .Append(childVar).Append(".PublicClass).HasChanged(").Append(pcExpr!)
                    .Append(", out var ").Append(pcValVar).AppendLine("))");
                AppendIndent(indent);
                _renderBody.AppendLine("{");
                AppendIndent(indent + 4);
                _renderBody.Append(childVar).Append(".PublicClass = ").Append(pcValVar).AppendLine(";");
                AppendIndent(indent + 4);
                _renderBody.Append(changedVar).AppendLine(" = true;");
                AppendIndent(indent);
                _renderBody.AppendLine("}");
            }

            boundPublicClassParam = ("PublicClass", pcExpr!);

            if (!parsedCustomClass.HasAnyLocalStyleTokens && dynamicStyleExpr is null)
            {
                webStyleSetupCode = webCondSetup;
                return;
            }

            int setupStart = _renderBody.Length;
            string? localExpr = parsedCustomClass.HasAnyLocalStyleTokens
                ? EmitParsedStyleOverrideExpression(parsedCustomClass, indent, existingCondVars: condVars)
                : null;
            styleOverrideExpr = CombineStyleOverrideExpr(localExpr, dynamicStyleExpr);
            webStyleOverrideExpr = styleOverrideExpr;
            if (_emitWeb)
            {
                string? localSetup = _renderBody.Length > setupStart
                    ? _renderBody.ToString(setupStart, _renderBody.Length - setupStart)
                    : null;
                webStyleSetupCode = CombineSetupCode(webCondSetup, localSetup);
            }

            return;
        }

        // Case 2: No PublicClass parameter (or multiple public classes) -> resolve public classes via b.ActiveStyleProvider into Style.
        if (parsedCustomClass.HasAnyPublicClass)
        {
            // R8: Case 2 resolves with StyleConditionFlags.None, so public classes with interactive state rules
            // cannot apply hover/focus/active/disabled on a Style-only component target.
            if (parsedCustomClass.HasAnyPublicClassInteractiveState)
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV025", classAttr.Span, tagName));
                return;
            }

            string pcId = (_styleCounter++).ToString(CultureInfo.InvariantCulture);
            string?[] condVars = HoistPublicClassConditionVars(pcId, parsedCustomClass, indent, emitLineDirectives: false, varPrefix: "__cc");
            string? webCondSetup = _emitWeb && parsedCustomClass.HasAnyLocalStyleTokens
                ? BuildWebLocalConditionSetup(parsedCustomClass, condVars, indent)
                : null;

            string bpExpr = EmitActiveBreakpointExpr(pcId, parsedCustomClass, indent);
            string publicClassArg = EmitPublicClassArg(pcId, parsedCustomClass, condVars, indent);
            string resolvedVar = "__pcCompRes" + pcId;

            if (!parsedCustomClass.HasAnyResponsive)
            {
                int localSetupStart = _renderBody.Length;
                string? localExpr = parsedCustomClass.HasAnyLocalStyleTokens
                    ? EmitParsedStyleOverrideExpression(parsedCustomClass, indent, existingCondVars: condVars)
                    : null;
                if (_emitWeb)
                {
                    if (parsedCustomClass.HasAnyLocalStyleTokens)
                    {
                        string? localSetup = _renderBody.Length > localSetupStart
                            ? _renderBody.ToString(localSetupStart, _renderBody.Length - localSetupStart)
                            : null;
                        webStyleSetupCode = CombineSetupCode(webCondSetup, localSetup);
                        webStyleOverrideExpr = CombineStyleOverrideExpr(localExpr, dynamicStyleExpr);
                    }
                    else
                    {
                        webStyleSetupCode = null;
                        webStyleOverrideExpr = dynamicStyleExpr;
                    }
                }

                string localVar = "__pcCompLocal" + pcId;
                AppendIndent(indent);
                _renderBody.Append("global::Ravia.StyleOverride ").Append(localVar).Append(" = ")
                    .Append(localExpr ?? "global::Ravia.StyleOverride.None").AppendLine(";");
                AppendIndent(indent);
                _renderBody.Append("global::Ravia.StyleOverride ").Append(resolvedVar)
                    .Append(" = new global::Ravia.ComponentStyleContext(b.ActiveStyleProvider, global::Ravia.StyleTargetId.None, global::Ravia.StyleVariantId.None, isUnstyled: false, global::Ravia.StyleConditionFlags.None, ")
                    .Append(bpExpr).Append(", global::Ravia.StyleScopeChain.Empty).ResolveRoot(global::Ravia.StyleOverride.None, in ")
                    .Append(localVar).Append(", ").Append(publicClassArg).AppendLine(", out _);");
            }
            else
            {
                // Preserve exact responsive breakpoint precedence: local sm..xl buckets apply at the end of
                // each corresponding breakpoint bucket AFTER public-class rules of that breakpoint.
                string structName = "LocalStyleBuckets_Comp_" + pcId;
                string bucketsVar = "__pcCompBuckets" + pcId;
                EmitLocalStyleBucketsStruct(structName, "CompStyle_N" + pcId, parsedCustomClass, condVars, omitGradient: false, out string ctorArgs);
                AppendIndent(indent);
                _renderBody.Append(structName).Append(' ').Append(bucketsVar).Append(" = new ").Append(structName)
                    .Append('(').Append(ctorArgs).AppendLine(");");
                AppendIndent(indent);
                _renderBody.Append("global::Ravia.StyleOverride ").Append(resolvedVar)
                    .Append(" = new global::Ravia.ComponentStyleContext(b.ActiveStyleProvider, global::Ravia.StyleTargetId.None, global::Ravia.StyleVariantId.None, isUnstyled: false, global::Ravia.StyleConditionFlags.None, ")
                    .Append(bpExpr).Append(", global::Ravia.StyleScopeChain.Empty).ResolveRoot(global::Ravia.StyleOverride.None, ref ")
                    .Append(bucketsVar).Append(", ").Append(publicClassArg).AppendLine(", out _);");

                if (_emitWeb)
                {
                    if (parsedCustomClass.HasAnyLocalStyleTokens)
                    {
                        StringBuilder savedRender = _renderBody;
                        var webScratch = new StringBuilder(256);
                        string? webLocalExpr;
                        try
                        {
                            _renderBody = webScratch;
                            webLocalExpr = EmitParsedStyleOverrideExpression(parsedCustomClass, indent, existingCondVars: condVars);
                        }
                        finally
                        {
                            _renderBody = savedRender;
                        }

                        webStyleSetupCode = CombineSetupCode(webCondSetup, webScratch.Length > 0 ? webScratch.ToString() : null);
                        webStyleOverrideExpr = CombineStyleOverrideExpr(webLocalExpr, dynamicStyleExpr);
                    }
                    else
                    {
                        webStyleSetupCode = null;
                        webStyleOverrideExpr = dynamicStyleExpr;
                    }
                }
            }

            // Merge dynamic Style="@expr" AFTER ResolveRoot so StyleOrigin.LocalStyle wins across all breakpoints.
            styleOverrideExpr = dynamicStyleExpr is not null
                ? $"global::Ravia.StyleOverride.Merge(in {resolvedVar}, {dynamicStyleExpr})"
                : resolvedVar;
            return;
        }

        // Case 3: Pure local Tailwind utilities (existing fast path, 100% Web-safe).
        int stdSetupStart = _renderBody.Length;
        string classOverrideExpr = EmitParsedStyleOverrideExpression(parsedCustomClass, indent);
        styleOverrideExpr = CombineStyleOverrideExpr(classOverrideExpr, dynamicStyleExpr);
        webStyleOverrideExpr = styleOverrideExpr;
        if (_emitWeb && _renderBody.Length > stdSetupStart)
        {
            webStyleSetupCode = _renderBody.ToString(stdSetupStart, _renderBody.Length - stdSetupStart);
        }
    }

    private static string? BuildWebLocalConditionSetup(
        ParsedClassAttribute parsed,
        string?[] condVars,
        int indent)
    {
        StringBuilder? sb = null;
        string indentStr = new string(' ', indent);
        for (int i = 0; i < parsed.Segments.Count; i++)
        {
            ClassSegment seg = parsed.Segments[i];
            if (!seg.IsConditional || condVars[i] is null || !SegmentHasLocalStyleChanges(seg))
            {
                continue;
            }

            sb ??= new StringBuilder(64);
            sb.Append(indentStr).Append("bool ").Append(condVars[i]!)
                .Append(" = (").Append(seg.ConditionExpression).AppendLine(");");
        }

        return sb?.ToString();
    }

    private static string? CombineSetupCode(string? first, string? second)
    {
        if (string.IsNullOrEmpty(first)) return second;
        if (string.IsNullOrEmpty(second)) return first;
        return first + second;
    }

    private static string? CombineStyleOverrideExpr(string? classOverrideExpr, string? dynamicStyleExpr)
    {
        if (classOverrideExpr is not null && dynamicStyleExpr is not null)
        {
            return $"global::Ravia.StyleOverride.Merge({classOverrideExpr}, {dynamicStyleExpr})";
        }

        return classOverrideExpr ?? dynamicStyleExpr;
    }

    private static bool TryBuildSinglePublicClassExpr(
        ParsedClassAttribute parsed,
        string?[]? condVars,
        out string? expr)
    {
        expr = null;
        if (parsed.IsMultiSegment)
        {
            return false;
        }

        if (!parsed.IsConditional)
        {
            if (parsed.Primary.PublicClasses is { Count: 1 } list)
            {
                expr = FormatStyleClassIdLiteral(list[0].Hash);
                return true;
            }

            return false;
        }

        int tCount = parsed.Primary.PublicClasses?.Count ?? 0;
        int fCount = parsed.FalseBranch?.PublicClasses?.Count ?? 0;
        if (tCount <= 1 && fCount <= 1 && (tCount == 1 || fCount == 1))
        {
            string condExpr = condVars is { Length: > 0 } && condVars[0] is not null
                ? condVars[0]!
                : parsed.ConditionExpression!;
            string tExpr = tCount == 1 ? FormatStyleClassIdLiteral(parsed.Primary.PublicClasses![0].Hash) : "global::Ravia.StyleClassId.None";
            string fExpr = fCount == 1 ? FormatStyleClassIdLiteral(parsed.FalseBranch!.PublicClasses![0].Hash) : "global::Ravia.StyleClassId.None";
            expr = $"(({condExpr}) ? {tExpr} : {fExpr})";
            return true;
        }

        return false;
    }
}
