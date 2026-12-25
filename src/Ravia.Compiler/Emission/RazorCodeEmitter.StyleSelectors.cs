using System.Globalization;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private int _styleScopeDepth;
    private int _styleScopeCounter;

    private struct PrimitiveStyleSelectorAttrs
    {
        public string CanonicalPrimitiveName;
        public string CanonicalTargetKey;
        public ulong TargetHash;
        public RazorAttributeNode? VariantAttr;
        public string? VariantLiteralName;
        public string? VariantExpr;
        public bool VariantNeedsDirective;
        public SourceSpan VariantSpan;
        public RazorAttributeNode? UnstyledAttr;
        public string? UnstyledExpr;
        public bool UnstyledNeedsDirective;
        public SourceSpan UnstyledSpan;
        public bool IsUnstyledLiteralTrue;
        public TargetStyleHints TargetHints;
        public bool UsesStyleProvider;
        public bool HasTargetFocusHint;
        public bool EffectiveTargetHoverOrActive;
        public bool EffectiveTargetFocus;

        public readonly bool HasVariant => VariantAttr is not null;
        public readonly bool HasUnstyled => UnstyledAttr is not null;
    }

    private bool TryParsePrimitiveStyleSelectorAttr(
        RazorAttributeNode attr,
        string tagName,
        ref PrimitiveStyleSelectorAttrs selectors)
    {
        if (string.Equals(attr.Name, "Variant", StringComparison.Ordinal))
        {
            selectors.VariantAttr = attr;
            return true;
        }

        if (string.Equals(attr.Name, "StyleVariant", StringComparison.Ordinal))
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV098",
                attr.Span,
                tagName,
                $"built-in primitive '<{tagName}>' reserves 'Variant' for style variants; use 'Variant' instead of 'StyleVariant'"));
            return true;
        }

        if (string.Equals(attr.Name, "Unstyled", StringComparison.Ordinal))
        {
            selectors.UnstyledAttr = attr;
            return true;
        }

        return false;
    }

    private void FinalizePrimitiveStyleSelectors(
        string tagName,
        ParsedClassAttribute parsedClass,
        ref PrimitiveStyleSelectorAttrs selectors)
    {
        string canon = string.Equals(tagName, "Column", StringComparison.Ordinal) ? "Col" : tagName;
        selectors.CanonicalPrimitiveName = canon;
        selectors.CanonicalTargetKey = "ravia/" + canon;
        selectors.TargetHash = StyleIdentityHash.ForPrimitiveTarget(canon);

        // Parse Unstyled first so Variant conflict validation sees literal Unstyled="true".
        if (selectors.UnstyledAttr is { } unstyledAttr)
        {
            if (unstyledAttr.ValueKind == RazorAttributeValueKind.Literal)
            {
                string trimmed = unstyledAttr.Value.Trim();
                if (string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase))
                {
                    selectors.UnstyledExpr = "true";
                    selectors.IsUnstyledLiteralTrue = true;
                }
                else if (string.Equals(trimmed, "false", StringComparison.OrdinalIgnoreCase))
                {
                    selectors.UnstyledExpr = "false";
                }
                else
                {
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV098",
                        unstyledAttr.Span,
                        tagName,
                        $"invalid boolean '{unstyledAttr.Value}' for 'Unstyled' on '<{tagName}>' (expected 'true', 'false', or '@expr')"));
                    selectors.UnstyledExpr = "false";
                }
            }
            else
            {
                if (RazorLexer.ContainsForbiddenJsInterop(unstyledAttr.Value, out string jsToken, out _, out _))
                {
                    _diagnostics.Add(new RazorDiagnosticInfo("RAV002", unstyledAttr.Span, jsToken));
                    selectors.UnstyledExpr = "false";
                }
                else
                {
                    selectors.UnstyledExpr = $"(bool)({unstyledAttr.Value})";
                    selectors.UnstyledNeedsDirective = true;
                    selectors.UnstyledSpan = unstyledAttr.ValueSpan.Length > 0 ? unstyledAttr.ValueSpan : unstyledAttr.Span;
                }
            }
        }

        if (selectors.VariantAttr is { } variantAttr)
        {
            if (selectors.IsUnstyledLiteralTrue)
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV098",
                    variantAttr.Span,
                    tagName,
                    "cannot combine 'Unstyled=\"true\"' with named style variant 'Variant'"));
            }

            if (variantAttr.ValueKind == RazorAttributeValueKind.Literal)
            {
                string trimmed = variantAttr.Value.Trim();
                if (!ComponentStyleParser.IsValidSimpleIdentifier(trimmed))
                {
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV098",
                        variantAttr.Span,
                        tagName,
                        $"invalid style variant identifier '{variantAttr.Value}' on '<{tagName}>'"));
                    selectors.VariantExpr = "global::Ravia.StyleVariantId.None";
                }
                else
                {
                    ValidateCrossSystemVariantReference(
                        selectors.CanonicalTargetKey,
                        trimmed,
                        variantAttr.ValueSpan.Length > 0 ? variantAttr.ValueSpan : variantAttr.Span);
                    selectors.VariantLiteralName = trimmed;
                    selectors.VariantExpr = FormatStyleVariantIdLiteral(StyleIdentityHash.ForVariant(trimmed));
                }
            }
            else
            {
                if (RazorLexer.ContainsForbiddenJsInterop(variantAttr.Value, out string jsToken, out _, out _))
                {
                    _diagnostics.Add(new RazorDiagnosticInfo("RAV002", variantAttr.Span, jsToken));
                    selectors.VariantExpr = "global::Ravia.StyleVariantId.None";
                }
                else
                {
                    EnsureToStyleVariantIdHelper();
                    selectors.VariantExpr = $"__ToStyleVariantId({variantAttr.Value})";
                    selectors.VariantNeedsDirective = true;
                    selectors.VariantSpan = variantAttr.ValueSpan.Length > 0 ? variantAttr.ValueSpan : variantAttr.Span;
                }
            }
        }

        _ = _publicClasses.TryGetTargetHints(selectors.CanonicalTargetKey, out selectors.TargetHints);
        selectors.UsesStyleProvider =
            parsedClass.HasAnyPublicClass ||
            selectors.HasVariant ||
            selectors.HasUnstyled ||
            _styleScopeDepth > 0 ||
            (_publicClasses.HasStylesheets && selectors.TargetHints.HasAnyRules);

        bool effHoverOrActive = false;
        bool effFocus = false;
        if (selectors.UsesStyleProvider && !selectors.IsUnstyledLiteralTrue)
        {
            effHoverOrActive = selectors.TargetHints.HasBaseHover || selectors.TargetHints.HasBaseActive;
            effFocus = selectors.TargetHints.HasBaseFocus;

            if (selectors.VariantLiteralName is not null)
            {
                if (_publicClasses.TryGetVariant(selectors.CanonicalTargetKey, selectors.VariantLiteralName, out TargetVariantCatalogEntry vEntry))
                {
                    effHoverOrActive |= vEntry.HasHoverOrActive;
                    effFocus |= vEntry.HasFocus;
                }
            }
            else if (selectors.HasVariant)
            {
                effHoverOrActive |= selectors.TargetHints.HasVariantHover || selectors.TargetHints.HasVariantActive;
                effFocus |= selectors.TargetHints.HasVariantFocus;
            }
        }

        selectors.EffectiveTargetHoverOrActive = effHoverOrActive;
        selectors.EffectiveTargetFocus = effFocus;
        selectors.HasTargetFocusHint =
            selectors.UsesStyleProvider &&
            !selectors.IsUnstyledLiteralTrue &&
            ((!_publicClasses.HasStylesheets && (selectors.HasVariant || _styleScopeDepth > 0)) ||
             effFocus);
    }

    private void ValidateCrossSystemVariantReference(string canonicalTarget, string variantName, SourceSpan span)
    {
        if (!_publicClasses.HasStylesheets)
        {
            return;
        }

        if (_publicClasses.TryGetVariant(canonicalTarget, variantName, out TargetVariantCatalogEntry entry))
        {
            if (entry.IsCompleteAcrossAllSystems)
            {
                return;
            }

            string missingList = FormatMissingSystemsList(entry.MissingSystems);
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV096",
                span,
                canonicalTarget + "." + variantName,
                $"variant '{variantName}' on target '{canonicalTarget}' is missing in selectable design system(s): {missingList}"));
            return;
        }

        string allSystems = FormatMissingSystemsList(_publicClasses.SelectableSystemNames);
        string? suggestion = _publicClasses.SuggestVariant(canonicalTarget, variantName);
        string hint = suggestion is not null ? $"; did you mean '{suggestion}'?" : string.Empty;
        _diagnostics.Add(new RazorDiagnosticInfo(
            "RAV096",
            span,
            canonicalTarget + "." + variantName,
            $"variant '{variantName}' on target '{canonicalTarget}' is missing in selectable design system(s): {allSystems}{hint}"));
    }

    private void ValidateCrossSystemScopeReference(string scopeName, SourceSpan span)
    {
        if (!_publicClasses.HasStylesheets)
        {
            return;
        }

        if (_publicClasses.TryGetScope(scopeName, out ScopeCatalogEntry entry))
        {
            if (entry.IsCompleteAcrossAllSystems)
            {
                return;
            }

            string missingList = FormatMissingSystemsList(entry.MissingSystems);
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV096",
                span,
                scopeName,
                $"scope '{scopeName}' referenced by '<StyleScope>' is missing in selectable design system(s): {missingList}"));
            return;
        }

        string allSystems = FormatMissingSystemsList(_publicClasses.SelectableSystemNames);
        string? suggestion = _publicClasses.SuggestScope(scopeName);
        string hint = suggestion is not null ? $"; did you mean '{suggestion}'?" : string.Empty;
        _diagnostics.Add(new RazorDiagnosticInfo(
            "RAV096",
            span,
            scopeName,
            $"scope '{scopeName}' referenced by '<StyleScope>' is missing in selectable design system(s): {allSystems}{hint}"));
    }

    private static string FormatMissingSystemsList(EquatableArray<string> systems)
    {
        if (systems.IsEmpty)
        {
            return "Default";
        }

        var parts = new string[systems.Length];
        for (int i = 0; i < systems.Length; i++)
        {
            parts[i] = systems[i];
        }

        return string.Join(", ", parts);
    }

    private void EmitStyleScope(RazorElementNode el, int indent)
    {
        RazorAttributeNode? nameAttr = null;
        RazorAttributeNode? scopeIdAttr = null;
        string? explicitKeyExpr = null;

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "Name", StringComparison.Ordinal))
            {
                nameAttr = attr;
            }
            else if (string.Equals(attr.Name, "ScopeId", StringComparison.Ordinal))
            {
                scopeIdAttr = attr;
            }
            else if (string.Equals(attr.Name, "@key", StringComparison.Ordinal))
            {
                explicitKeyExpr = attr.Value;
            }
            else
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV098",
                    attr.Span,
                    el.TagName,
                    $"unsupported attribute '{attr.Name}' on '<StyleScope>' (only 'Name', 'ScopeId', and '@key' are allowed)"));
            }
        }

        string scopeExpr = "global::Ravia.StyleScopeId.None";
        bool needsExprDirective = false;
        SourceSpan exprSpan = default;

        if (nameAttr is not null && scopeIdAttr is not null)
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV098",
                scopeIdAttr.Span,
                el.TagName,
                "'<StyleScope>' cannot specify both 'Name' and 'ScopeId'; provide exactly one"));
        }
        else if (nameAttr is null && scopeIdAttr is null)
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV098",
                el.Span,
                el.TagName,
                "'<StyleScope>' requires either a 'Name' or 'ScopeId' attribute"));
        }
        else if (nameAttr is not null)
        {
            if (nameAttr.ValueKind == RazorAttributeValueKind.Literal)
            {
                string trimmed = nameAttr.Value.Trim();
                if (!ComponentStyleParser.IsValidSimpleIdentifier(trimmed))
                {
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV098",
                        nameAttr.Span,
                        el.TagName,
                        $"invalid scope identifier '{nameAttr.Value}' in '<StyleScope Name=\"{nameAttr.Value}\">'"));
                }
                else
                {
                    ValidateCrossSystemScopeReference(
                        trimmed,
                        nameAttr.ValueSpan.Length > 0 ? nameAttr.ValueSpan : nameAttr.Span);
                    scopeExpr = FormatStyleScopeIdLiteral(StyleIdentityHash.ForScope(trimmed));
                }
            }
            else
            {
                if (RazorLexer.ContainsForbiddenJsInterop(nameAttr.Value, out string jsToken, out _, out _))
                {
                    _diagnostics.Add(new RazorDiagnosticInfo("RAV002", nameAttr.Span, jsToken));
                }
                else
                {
                    EnsureToStyleScopeIdHelper();
                    scopeExpr = $"__ToStyleScopeId({nameAttr.Value})";
                    needsExprDirective = true;
                    exprSpan = nameAttr.ValueSpan.Length > 0 ? nameAttr.ValueSpan : nameAttr.Span;
                }
            }
        }
        else if (scopeIdAttr is not null)
        {
            if (scopeIdAttr.ValueKind != RazorAttributeValueKind.Expression)
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV098",
                    scopeIdAttr.Span,
                    el.TagName,
                    "'ScopeId' on '<StyleScope>' must be a C# expression of type 'StyleScopeId' (use 'Name=\"...\"' for literal scope names)"));
            }
            else if (RazorLexer.ContainsForbiddenJsInterop(scopeIdAttr.Value, out string jsToken, out _, out _))
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV002", scopeIdAttr.Span, jsToken));
            }
            else
            {
                scopeExpr = $"(global::Ravia.StyleScopeId)({scopeIdAttr.Value})";
                needsExprDirective = true;
                exprSpan = scopeIdAttr.ValueSpan.Length > 0 ? scopeIdAttr.ValueSpan : scopeIdAttr.Span;
            }
        }

        EquatableArray<RazorNode> scopeChildren = ResolveStyleScopeChildren(el, reportDiagnostics: true);
        int ssId = _styleScopeCounter++;
        string ssSuffix = ssId.ToString(CultureInfo.InvariantCulture);

        AppendIndent(indent);
        _renderBody.AppendLine("{");
        int inner = indent + 4;

        KeyScopeFrame? shadowedKeyScope = null;
        if (explicitKeyExpr is not null)
        {
            uint baseKey = ++_keyCounter;
            string stableKeyExpr = BuildStableKeyExpression(baseKey, explicitKeyExpr);
            string keyVar = "__ssk" + ssSuffix;
            AppendIndent(inner);
            _renderBody.Append("uint ").Append(keyVar).Append(" = ").Append(stableKeyExpr).AppendLine(";");
            shadowedKeyScope = PushExplicitKeyScope(keyVar);
        }

        if (needsExprDirective)
        {
            AppendLineDirective(_renderBody, exprSpan);
        }
        else
        {
            AppendLineDirective(_renderBody, el.Span);
        }

        AppendIndent(inner);
        _renderBody.Append("using global::Ravia.StyleScopeHandle __ss").Append(ssSuffix)
            .Append(" = b.PushStyleScope(").Append(scopeExpr).AppendLine(");");
        AppendLineHidden(_renderBody);

        _styleScopeDepth++;
        try
        {
            EmitNodeList(scopeChildren, inner);
        }
        finally
        {
            _styleScopeDepth--;
            if (explicitKeyExpr is not null)
            {
                PopExplicitKeyScope(shadowedKeyScope);
            }
        }

        AppendIndent(indent);
        _renderBody.AppendLine("}");
    }

    private void EmitWebStyleScope(RazorElementNode el, int indent)
    {
        EquatableArray<RazorNode> scopeChildren = ResolveStyleScopeChildren(el, reportDiagnostics: false);
        string? explicitKeyExpr = FindWebAttrValue(el, "@key");
        if (explicitKeyExpr is null)
        {
            EmitWebNodeList(scopeChildren, indent);
            return;
        }

        WebElementRecord? rec = null;
        _webElementRecords?.TryGetValue(el, out rec);
        uint baseKey = rec is not null && rec.BaseKey != 0u ? rec.BaseKey : ++_webSyntheticKeyCounter;
        string keyExpr = BuildWebStableKeyExpression(baseKey, explicitKeyExpr);
        string keyVar = "__wsk" + (_webSyntheticKeyCounter++).ToString(CultureInfo.InvariantCulture);

        AppendWebIndent(indent);
        _webBody.AppendLine("{");
        int inner = indent + 4;
        AppendWebIndent(inner);
        _webBody.Append("uint ").Append(keyVar).Append(" = ").Append(keyExpr).AppendLine(";");
        KeyScopeFrame? shadowed = PushWebExplicitKeyScope(keyVar);
        try
        {
            EmitWebNodeList(scopeChildren, inner);
        }
        finally
        {
            PopWebExplicitKeyScope(shadowed);
        }

        AppendWebIndent(indent);
        _webBody.AppendLine("}");
    }

    private static EquatableArray<RazorNode> UnwrapSingleChildContentForTooltipScan(EquatableArray<RazorNode> children)
    {
        RazorElementNode? single = null;
        for (int i = 0; i < children.Length; i++)
        {
            if (children[i] is RazorTextNode txt && string.IsNullOrWhiteSpace(txt.Text))
            {
                continue;
            }

            if (children[i] is RazorElementNode el &&
                string.Equals(el.TagName, "ChildContent", StringComparison.Ordinal) &&
                single is null)
            {
                single = el;
            }
            else
            {
                return children;
            }
        }

        return single is not null ? single.Children : children;
    }

    private EquatableArray<RazorNode> ResolveStyleScopeChildren(RazorElementNode el, bool reportDiagnostics)
    {
        if (el.Children.IsEmpty)
        {
            return el.Children;
        }

        RazorElementNode? singleChildContent = null;
        int nonWhitespaceCount = 0;
        bool sawAnyChildContent = false;
        RazorElementNode? firstChildContent = null;

        for (int i = 0; i < el.Children.Length; i++)
        {
            RazorNode child = el.Children[i];
            if (child is RazorTextNode txt && string.IsNullOrWhiteSpace(txt.Text))
            {
                continue;
            }

            nonWhitespaceCount++;
            if (child is RazorElementNode childEl && string.Equals(childEl.TagName, "ChildContent", StringComparison.Ordinal))
            {
                sawAnyChildContent = true;
                firstChildContent ??= childEl;
                singleChildContent = childEl;
            }
        }

        if (!sawAnyChildContent)
        {
            return el.Children;
        }

        if (nonWhitespaceCount == 1 && singleChildContent is not null)
        {
            if (reportDiagnostics && !singleChildContent.Attributes.IsEmpty)
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV098",
                    singleChildContent.Attributes[0].Span,
                    el.TagName,
                    "'<ChildContent>' inside '<StyleScope>' cannot declare attributes"));
            }

            return singleChildContent.Children;
        }

        if (reportDiagnostics)
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV098",
                firstChildContent!.Span,
                el.TagName,
                "'<StyleScope>' cannot mix '<ChildContent>' with sibling child content or duplicate '<ChildContent>' wrappers"));
        }

        return EquatableArray<RazorNode>.Empty;
    }

    private static string FormatStyleTargetIdLiteral(ulong hash) =>
        $"new global::Ravia.StyleTargetId(0x{hash.ToString("X16", CultureInfo.InvariantCulture)}UL)";

    private static string FormatStyleVariantIdLiteral(ulong hash) =>
        $"new global::Ravia.StyleVariantId(0x{hash.ToString("X16", CultureInfo.InvariantCulture)}UL)";

    private static string FormatStyleScopeIdLiteral(ulong hash) =>
        $"new global::Ravia.StyleScopeId(0x{hash.ToString("X16", CultureInfo.InvariantCulture)}UL)";
}
