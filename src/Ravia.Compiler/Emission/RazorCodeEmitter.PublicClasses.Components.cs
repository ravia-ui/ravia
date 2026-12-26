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
            int dirStyleId = _styleCounter++;
            string pcId = dirStyleId.ToString(CultureInfo.InvariantCulture);
            int condStart = _renderBody.Length;
            string?[] condVars = HoistPublicClassConditionVars(pcId, parsedCustomClass, indent, emitLineDirectives: false, varPrefix: "__cc");
            string? webCondSetup = _emitWeb && _renderBody.Length > condStart
                ? _renderBody.ToString(condStart, _renderBody.Length - condStart)
                : null;

            int dirStart = _renderBody.Length;
            EmitElementDirectionScopeIfNeeded(dirStyleId, parsedCustomClass, condVars, indent);
            string? webDirSetup = _emitWeb && _webCapabilities.HasM16StyleApi && _renderBody.Length > dirStart
                ? _renderBody.ToString(dirStart, _renderBody.Length - dirStart)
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
                webStyleSetupCode = CombineSetupCode(webCondSetup, webDirSetup);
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
                webStyleSetupCode = CombineSetupCode(CombineSetupCode(webCondSetup, webDirSetup), localSetup);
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

            int dirStyleId = _styleCounter++;
            string pcId = dirStyleId.ToString(CultureInfo.InvariantCulture);
            int case2SetupStart = _renderBody.Length;
            string?[] condVars = HoistPublicClassConditionVars(pcId, parsedCustomClass, indent, emitLineDirectives: false, varPrefix: "__cc");
            string? webCondSetup = _emitWeb && !_webCapabilities.HasM16StyleApi && parsedCustomClass.HasAnyLocalStyleTokens
                ? BuildWebLocalConditionSetup(parsedCustomClass, condVars, indent)
                : null;

            EmitElementDirectionScopeIfNeeded(dirStyleId, parsedCustomClass, condVars, indent);

            string bpExpr = EmitActiveBreakpointExpr(pcId, parsedCustomClass, indent);
            string publicClassArg = EmitPublicClassArg(pcId, parsedCustomClass, condVars, indent);
            string resolvedVar = "__pcCompRes" + pcId;

            if (!parsedCustomClass.HasAnyResponsive)
            {
                int localSetupStart = _renderBody.Length;
                string? localExpr = parsedCustomClass.HasAnyLocalStyleTokens
                    ? EmitParsedStyleOverrideExpression(parsedCustomClass, indent, existingCondVars: condVars)
                    : null;
                if (_emitWeb && !_webCapabilities.HasM16StyleApi)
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
                    .Append(bpExpr).Append(", global::Ravia.StyleScopeChain.Empty, b.IsRtl).ResolveRoot(global::Ravia.StyleOverride.None, in ")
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
                    .Append(bpExpr).Append(", global::Ravia.StyleScopeChain.Empty, b.IsRtl).ResolveRoot(global::Ravia.StyleOverride.None, ref ")
                    .Append(bucketsVar).Append(", ").Append(publicClassArg).AppendLine(", out _);");

                if (_emitWeb && !_webCapabilities.HasM16StyleApi)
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

            if (_emitWeb && _webCapabilities.HasM16StyleApi)
            {
                webStyleSetupCode = _renderBody.Length > case2SetupStart
                    ? _renderBody.ToString(case2SetupStart, _renderBody.Length - case2SetupStart)
                    : null;
                webStyleOverrideExpr = styleOverrideExpr;
            }

            return;
        }

        // Case 3: Pure local Tailwind utilities (existing fast path, 100% Web-safe).
        int stdSetupStart = _renderBody.Length;
        string?[]? dirCondVars = null;
        string? stdWebCondSetup = null;
        string? stdWebDirSetup = null;
        if (parsedCustomClass.HasAnyTextDirection)
        {
            int dirStyleId = _styleCounter++;
            string dirId = dirStyleId.ToString(CultureInfo.InvariantCulture);
            if (parsedCustomClass.HasConditionals)
            {
                dirCondVars = HoistPublicClassConditionVars(dirId, parsedCustomClass, indent, emitLineDirectives: false, varPrefix: "__cc");
                stdWebCondSetup = _emitWeb && _renderBody.Length > stdSetupStart
                    ? _renderBody.ToString(stdSetupStart, _renderBody.Length - stdSetupStart)
                    : null;
            }

            int dirScopeStart = _renderBody.Length;
            EmitElementDirectionScopeIfNeeded(dirStyleId, parsedCustomClass, dirCondVars ?? Array.Empty<string?>(), indent);
            if (_emitWeb && _webCapabilities.HasM16StyleApi && _renderBody.Length > dirScopeStart)
            {
                stdWebDirSetup = _renderBody.ToString(dirScopeStart, _renderBody.Length - dirScopeStart);
            }
        }

        int stdLocalSetupStart = _renderBody.Length;
        string classOverrideExpr = EmitParsedStyleOverrideExpression(parsedCustomClass, indent, existingCondVars: dirCondVars);
        styleOverrideExpr = CombineStyleOverrideExpr(classOverrideExpr, dynamicStyleExpr);
        webStyleOverrideExpr = styleOverrideExpr;
        if (_emitWeb)
        {
            string? stdLocalSetup = _renderBody.Length > stdLocalSetupStart
                ? _renderBody.ToString(stdLocalSetupStart, _renderBody.Length - stdLocalSetupStart)
                : null;
            webStyleSetupCode = CombineSetupCode(CombineSetupCode(stdWebCondSetup, stdWebDirSetup), stdLocalSetup);
        }
    }

    private readonly struct BoundCustomStyleParam
    {
        public readonly string TypeName;
        public readonly string ParamName;
        public readonly string PropName;
        public readonly string ValueExpr;
        public readonly bool EmitExprDirective;
        public readonly SourceSpan Span;

        public BoundCustomStyleParam(
            string typeName,
            string paramName,
            string propName,
            string valueExpr,
            bool emitExprDirective = false,
            SourceSpan span = default)
        {
            TypeName = typeName;
            ParamName = paramName;
            PropName = propName;
            ValueExpr = valueExpr;
            EmitExprDirective = emitExprDirective;
            Span = span;
        }
    }

    private void ValidateAndPrepareCustomComponentStyleSelectors(
        string tagName,
        bool hasMetadata,
        in ComponentDescriptor desc,
        List<RazorAttributeNode> paramAttrs,
        out List<BoundCustomStyleParam>? styleSelectorParams)
    {
        styleSelectorParams = null;

        int variantIdx = -1;
        int styleVariantIdx = -1;
        int unstyledIdx = -1;
        for (int i = 0; i < paramAttrs.Count; i++)
        {
            string name = paramAttrs[i].Name;
            if (string.Equals(name, "Variant", StringComparison.Ordinal))
            {
                variantIdx = i;
            }
            else if (string.Equals(name, "StyleVariant", StringComparison.Ordinal))
            {
                styleVariantIdx = i;
            }
            else if (string.Equals(name, "Unstyled", StringComparison.Ordinal))
            {
                unstyledIdx = i;
            }
        }

        if (variantIdx < 0 && styleVariantIdx < 0 && unstyledIdx < 0)
        {
            return;
        }

        // Gate missing-parameter RAV098 strictly on hasMetadata so unresolved tags produce CS0246, not spurious RAV098.
        if (!hasMetadata)
        {
            return;
        }

        RazorAttributeNode? variantAttr = variantIdx >= 0 ? paramAttrs[variantIdx] : null;
        RazorAttributeNode? styleVariantAttr = styleVariantIdx >= 0 ? paramAttrs[styleVariantIdx] : null;
        RazorAttributeNode? unstyledAttr = unstyledIdx >= 0 ? paramAttrs[unstyledIdx] : null;

        bool removeVariant = false;
        bool removeStyleVariant = false;
        bool removeUnstyled = false;

        bool isUnstyledLiteralTrue = false;
        BoundCustomStyleParam? boundUnstyled = null;

        // 1. Validate and prepare Unstyled.
        if (unstyledAttr is not null)
        {
            removeUnstyled = true;
            if (!desc.HasUnstyledParameter)
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV098",
                    unstyledAttr.Span,
                    tagName,
                    $"component '<{tagName}>' does not declare '[Parameter] public bool Unstyled {{ get; set; }}'"));
            }
            else if (unstyledAttr.ValueKind == RazorAttributeValueKind.Literal)
            {
                string trimmed = unstyledAttr.Value.Trim();
                if (string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase))
                {
                    isUnstyledLiteralTrue = true;
                    boundUnstyled = new BoundCustomStyleParam("bool", "__unstyled", "Unstyled", "true");
                }
                else if (string.Equals(trimmed, "false", StringComparison.OrdinalIgnoreCase))
                {
                    boundUnstyled = new BoundCustomStyleParam("bool", "__unstyled", "Unstyled", "false");
                }
                else
                {
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV098",
                        unstyledAttr.Span,
                        tagName,
                        $"invalid boolean '{unstyledAttr.Value}' for 'Unstyled' on '<{tagName}>'"));
                }
            }
            else
            {
                if (RazorLexer.ContainsForbiddenJsInterop(unstyledAttr.Value, out string jsToken, out _, out _))
                {
                    _diagnostics.Add(new RazorDiagnosticInfo("RAV002", unstyledAttr.Span, jsToken));
                }
                else
                {
                    boundUnstyled = new BoundCustomStyleParam(
                        "bool",
                        "__unstyled",
                        "Unstyled",
                        $"(bool)({unstyledAttr.Value})",
                        emitExprDirective: true,
                        span: unstyledAttr.ValueSpan.Length > 0 ? unstyledAttr.ValueSpan : unstyledAttr.Span);
                }
            }
        }

        // 2. Validate and prepare Variant / StyleVariant while preserving preexisting non-StyleVariantId Variant parameters (e.g. Chip.Variant).
        RazorAttributeNode? chosenStyleVariantAttr = null;
        string? targetStyleVariantProp = null;

        if (desc.HasNonStyleVariantParameter)
        {
            // Domain Variant parameter stays untouched in paramAttrs; only StyleVariant is a style selector.
            if (styleVariantAttr is not null)
            {
                removeStyleVariant = true;
                if (!desc.HasStyleVariantParameter)
                {
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV098",
                        styleVariantAttr.Span,
                        tagName,
                        $"component '<{tagName}>' does not declare '[Parameter] public StyleVariantId StyleVariant {{ get; set; }}'"));
                }
                else
                {
                    chosenStyleVariantAttr = styleVariantAttr;
                    targetStyleVariantProp = "StyleVariant";
                }
            }
        }
        else if (variantAttr is not null && styleVariantAttr is not null)
        {
            removeVariant = true;
            removeStyleVariant = true;
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV098",
                styleVariantAttr.Span,
                tagName,
                $"cannot specify both 'Variant' and 'StyleVariant' as style selectors on '<{tagName}>'"));
        }
        else if (variantAttr is not null)
        {
            removeVariant = true;
            if (desc.HasVariantAsStyleVariantParameter)
            {
                chosenStyleVariantAttr = variantAttr;
                targetStyleVariantProp = "Variant";
            }
            else if (desc.HasStyleVariantParameter)
            {
                chosenStyleVariantAttr = variantAttr;
                targetStyleVariantProp = "StyleVariant";
            }
            else
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV098",
                    variantAttr.Span,
                    tagName,
                    $"component '<{tagName}>' does not declare '[Parameter] public StyleVariantId Variant' or 'StyleVariant'"));
            }
        }
        else if (styleVariantAttr is not null)
        {
            removeStyleVariant = true;
            if (desc.HasStyleVariantParameter)
            {
                chosenStyleVariantAttr = styleVariantAttr;
                targetStyleVariantProp = "StyleVariant";
            }
            else if (desc.HasVariantAsStyleVariantParameter)
            {
                chosenStyleVariantAttr = styleVariantAttr;
                targetStyleVariantProp = "Variant";
            }
            else
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV098",
                    styleVariantAttr.Span,
                    tagName,
                    $"component '<{tagName}>' does not declare '[Parameter] public StyleVariantId StyleVariant' or 'Variant'"));
            }
        }

        BoundCustomStyleParam? boundVariant = null;
        if (chosenStyleVariantAttr is not null && targetStyleVariantProp is not null)
        {
            if (isUnstyledLiteralTrue)
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV098",
                    chosenStyleVariantAttr.Span,
                    tagName,
                    $"cannot combine 'Unstyled=\"true\"' with named style variant '{chosenStyleVariantAttr.Name}' on '<{tagName}>'"));
            }

            if (chosenStyleVariantAttr.ValueKind == RazorAttributeValueKind.Literal)
            {
                string trimmed = chosenStyleVariantAttr.Value.Trim();
                if (!ComponentStyleParser.IsValidSimpleIdentifier(trimmed))
                {
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV098",
                        chosenStyleVariantAttr.Span,
                        tagName,
                        $"invalid style variant identifier '{chosenStyleVariantAttr.Value}' on '<{tagName}>'"));
                }
                else
                {
                    if (!string.IsNullOrEmpty(desc.StyleTargetKey))
                    {
                        ValidateCrossSystemVariantReference(
                            desc.StyleTargetKey!,
                            trimmed,
                            chosenStyleVariantAttr.ValueSpan.Length > 0 ? chosenStyleVariantAttr.ValueSpan : chosenStyleVariantAttr.Span);
                    }

                    boundVariant = new BoundCustomStyleParam(
                        "global::Ravia.StyleVariantId",
                        "__styleVariant",
                        targetStyleVariantProp,
                        FormatStyleVariantIdLiteral(StyleIdentityHash.ForVariant(trimmed)));
                }
            }
            else
            {
                if (RazorLexer.ContainsForbiddenJsInterop(chosenStyleVariantAttr.Value, out string jsToken, out _, out _))
                {
                    _diagnostics.Add(new RazorDiagnosticInfo("RAV002", chosenStyleVariantAttr.Span, jsToken));
                }
                else
                {
                    EnsureToStyleVariantIdHelper();
                    boundVariant = new BoundCustomStyleParam(
                        "global::Ravia.StyleVariantId",
                        "__styleVariant",
                        targetStyleVariantProp,
                        $"__ToStyleVariantId({chosenStyleVariantAttr.Value})",
                        emitExprDirective: true,
                        span: chosenStyleVariantAttr.ValueSpan.Length > 0 ? chosenStyleVariantAttr.ValueSpan : chosenStyleVariantAttr.Span);
                }
            }
        }

        // Remove consumed selector attributes from paramAttrs in descending index order.
        for (int i = paramAttrs.Count - 1; i >= 0; i--)
        {
            if ((removeVariant && i == variantIdx) ||
                (removeStyleVariant && i == styleVariantIdx) ||
                (removeUnstyled && i == unstyledIdx))
            {
                paramAttrs.RemoveAt(i);
            }
        }

        if (boundVariant.HasValue || boundUnstyled.HasValue)
        {
            styleSelectorParams = new List<BoundCustomStyleParam>(2);
            if (boundVariant.HasValue) styleSelectorParams.Add(boundVariant.Value);
            if (boundUnstyled.HasValue) styleSelectorParams.Add(boundUnstyled.Value);
        }
    }

    private void EmitCustomComponentStyleParamAssignments(
        string idSuffix,
        string childVar,
        string changedVar,
        string? styleOverrideExpr,
        List<BoundCustomStyleParam>? styleSelectorParams,
        List<(string Name, string ValueExpr)>? recordedParams,
        int indent)
    {
        if (styleOverrideExpr is not null)
        {
            string styleValVar = "__p" + idSuffix + "_style";
            AppendIndent(indent);
            _renderBody.Append("if (global::Ravia.RaviaParameterComparer.For(")
                .Append(childVar).Append(".Style).HasChanged(").Append(styleOverrideExpr)
                .Append(", out var ").Append(styleValVar).AppendLine("))");
            AppendIndent(indent);
            _renderBody.AppendLine("{");
            AppendIndent(indent + 4);
            _renderBody.Append(childVar).Append(".Style = ").Append(styleValVar).AppendLine(";");
            AppendIndent(indent + 4);
            _renderBody.Append(changedVar).AppendLine(" = true;");
            AppendIndent(indent);
            _renderBody.AppendLine("}");
        }

        if (styleSelectorParams is null)
        {
            return;
        }

        for (int i = 0; i < styleSelectorParams.Count; i++)
        {
            BoundCustomStyleParam sp = styleSelectorParams[i];
            recordedParams?.Add((sp.PropName, sp.ValueExpr));
            string valVar = "__p" + idSuffix + "_ss" + i.ToString(CultureInfo.InvariantCulture);
            if (sp.EmitExprDirective)
            {
                AppendLineDirective(_renderBody, sp.Span);
            }

            AppendIndent(indent);
            _renderBody.Append("if (global::Ravia.RaviaParameterComparer.For(")
                .Append(childVar).Append('.').Append(sp.PropName).Append(").HasChanged(").Append(sp.ValueExpr)
                .Append(", out var ").Append(valVar).AppendLine("))");
            if (sp.EmitExprDirective)
            {
                AppendLineHidden(_renderBody);
            }

            AppendIndent(indent);
            _renderBody.AppendLine("{");
            AppendIndent(indent + 4);
            _renderBody.Append(childVar).Append('.').Append(sp.PropName).Append(" = ").Append(valVar).AppendLine(";");
            AppendIndent(indent + 4);
            _renderBody.Append(changedVar).AppendLine(" = true;");
            AppendIndent(indent);
            _renderBody.AppendLine("}");
        }
    }

    private static List<BoundCustomStyleParam>? CombineGenericStyleParams(
        (string Name, string ValueExpr)? boundPublicClassParam,
        List<BoundCustomStyleParam>? styleSelectorParams)
    {
        if (!boundPublicClassParam.HasValue && styleSelectorParams is null)
        {
            return null;
        }

        var list = new List<BoundCustomStyleParam>(3);
        if (boundPublicClassParam.HasValue)
        {
            list.Add(new BoundCustomStyleParam(
                "global::Ravia.StyleClassId",
                "__publicClass",
                boundPublicClassParam.Value.Name,
                boundPublicClassParam.Value.ValueExpr));
        }

        if (styleSelectorParams is not null)
        {
            for (int i = 0; i < styleSelectorParams.Count; i++)
            {
                list.Add(styleSelectorParams[i]);
            }
        }

        return list;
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
