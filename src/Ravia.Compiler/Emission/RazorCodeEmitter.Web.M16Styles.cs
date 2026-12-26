using System.Globalization;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private void EmitWebStyleScope(RazorElementNode el, int indent)
    {
        EquatableArray<RazorNode> scopeChildren = ResolveStyleScopeChildren(el, reportDiagnostics: false);
        string? explicitKeyExpr = FindWebAttrValue(el, "@key");

        if (!_webCapabilities.HasM16StyleApi)
        {
            if (explicitKeyExpr is null)
            {
                EmitWebNodeList(scopeChildren, indent);
                return;
            }

            WebElementRecord? legacyRec = null;
            _webElementRecords?.TryGetValue(el, out legacyRec);
            uint legacyBase = legacyRec is not null && legacyRec.BaseKey != 0u ? legacyRec.BaseKey : ++_webSyntheticKeyCounter;
            string legacyKeyExpr = BuildWebStableKeyExpression(legacyBase, explicitKeyExpr);
            string legacyKeyVar = "__wsk" + (_webSyntheticKeyCounter++).ToString(CultureInfo.InvariantCulture);

            AppendWebIndent(indent);
            _webBody.AppendLine("{");
            int legacyInner = indent + 4;
            AppendWebIndent(legacyInner);
            _webBody.Append("uint ").Append(legacyKeyVar).Append(" = ").Append(legacyKeyExpr).AppendLine(";");
            KeyScopeFrame? legacyShadowed = PushWebExplicitKeyScope(legacyKeyVar);
            try
            {
                EmitWebNodeList(scopeChildren, legacyInner);
            }
            finally
            {
                PopWebExplicitKeyScope(legacyShadowed);
            }

            AppendWebIndent(indent);
            _webBody.AppendLine("}");
            return;
        }

        RazorAttributeNode? nameAttr = FindWebAttr(el, "Name");
        RazorAttributeNode? scopeIdAttr = FindWebAttr(el, "ScopeId");

        string pushCallExpr;
        if (nameAttr is not null && scopeIdAttr is null)
        {
            if (nameAttr.ValueKind == RazorAttributeValueKind.Literal)
            {
                string trimmed = nameAttr.Value.Trim();
                if (ComponentStyleParser.IsValidSimpleIdentifier(trimmed))
                {
                    ulong hash = StyleIdentityHash.ForScope(trimmed);
                    pushCallExpr = $"b.PushStyleScope(\"{EscapeCSharpString(trimmed)}\"u8, {FormatStyleScopeIdLiteral(hash)})";
                }
                else
                {
                    pushCallExpr = "b.PushStyleScope(global::Ravia.StyleScopeId.None)";
                }
            }
            else if (RazorLexer.ContainsForbiddenJsInterop(nameAttr.Value, out _, out _, out _))
            {
                pushCallExpr = "b.PushStyleScope(global::Ravia.StyleScopeId.None)";
            }
            else
            {
                pushCallExpr = $"b.PushStyleScope((string?)({nameAttr.Value}))";
            }
        }
        else if (scopeIdAttr is not null && nameAttr is null)
        {
            if (scopeIdAttr.ValueKind == RazorAttributeValueKind.Expression &&
                !RazorLexer.ContainsForbiddenJsInterop(scopeIdAttr.Value, out _, out _, out _))
            {
                pushCallExpr = $"b.PushStyleScope((global::Ravia.StyleScopeId)({scopeIdAttr.Value}))";
            }
            else
            {
                pushCallExpr = "b.PushStyleScope(global::Ravia.StyleScopeId.None)";
            }
        }
        else
        {
            pushCallExpr = "b.PushStyleScope(global::Ravia.StyleScopeId.None)";
        }

        int wssId = _webStyleScopeCounter++;
        string suffix = wssId.ToString(CultureInfo.InvariantCulture);

        AppendWebIndent(indent);
        _webBody.AppendLine("{");
        int inner = indent + 4;

        KeyScopeFrame? shadowed = null;
        if (explicitKeyExpr is not null)
        {
            WebElementRecord? rec = null;
            _webElementRecords?.TryGetValue(el, out rec);
            uint baseKey = rec is not null && rec.BaseKey != 0u ? rec.BaseKey : ++_webSyntheticKeyCounter;
            string keyExpr = BuildWebStableKeyExpression(baseKey, explicitKeyExpr);
            string keyVar = "__wsk" + suffix;
            AppendWebIndent(inner);
            _webBody.Append("uint ").Append(keyVar).Append(" = ").Append(keyExpr).AppendLine(";");
            shadowed = PushWebExplicitKeyScope(keyVar);
        }

        AppendWebIndent(inner);
        _webBody.Append("using global::Ravia.Web.WebStyleScopeHandle __wss").Append(suffix)
            .Append(" = ").Append(pushCallExpr).AppendLine(";");
        try
        {
            EmitWebNodeList(scopeChildren, inner);
        }
        finally
        {
            if (explicitKeyExpr is not null)
            {
                PopWebExplicitKeyScope(shadowed);
            }
        }

        AppendWebIndent(indent);
        _webBody.AppendLine("}");
    }

    private bool HasWebM16StyleHook() => _webCapabilities.HasM16StyleApi;

    /// <summary>
    /// Emits Option A zero-GC style metadata attachment for built-in Web primitives:
    /// explicit <c>Variant</c>/<c>Unstyled</c> attributes call <c>b.SetNodeStyleMetadata(...)</c> directly,
    /// while plain primitives use a cheap <c>if (b.HasActiveStyleContext)</c> guard so precompiled
    /// <c>.ravia</c> libraries and programmatic-provider fixtures work inside <c>&lt;StyleScope&gt;</c>
    /// with 0 extra DOM attributes when unstyled.
    /// </summary>
    private void EmitWebPrimitiveStyleMetadata(RazorElementNode el, string nodeVar, int indent, bool checkNodeCount = false)
    {
        if (!_webCapabilities.HasM16StyleApi)
        {
            return;
        }

        string canon = string.Equals(el.TagName, "Column", StringComparison.Ordinal) ? "Col" : el.TagName;
        string targetLiteral = $"\"ravia/{EscapeCSharpString(canon)}\"u8";

        RazorAttributeNode? variantAttr = FindWebAttr(el, "Variant");
        RazorAttributeNode? unstyledAttr = FindWebAttr(el, "Unstyled");
        bool hasExplicitSelector = variantAttr is not null || unstyledAttr is not null;

        string variantArg = "default(global::System.ReadOnlySpan<byte>)";
        if (variantAttr is not null)
        {
            if (variantAttr.ValueKind == RazorAttributeValueKind.Literal)
            {
                string trimmed = variantAttr.Value.Trim();
                if (ComponentStyleParser.IsValidSimpleIdentifier(trimmed))
                {
                    variantArg = $"\"{EscapeCSharpString(trimmed)}\"u8";
                }
            }
            else if (!RazorLexer.ContainsForbiddenJsInterop(variantAttr.Value, out _, out _, out _))
            {
                variantArg = $"({variantAttr.Value})";
            }
        }

        string unstyledArg = "false";
        if (unstyledAttr is not null)
        {
            if (unstyledAttr.ValueKind == RazorAttributeValueKind.Literal)
            {
                unstyledArg = string.Equals(unstyledAttr.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase)
                    ? "true"
                    : "false";
            }
            else if (!RazorLexer.ContainsForbiddenJsInterop(unstyledAttr.Value, out _, out _, out _))
            {
                unstyledArg = $"(bool)({unstyledAttr.Value})";
            }
        }

        AppendWebIndent(indent);
        if (hasExplicitSelector)
        {
            if (checkNodeCount)
            {
                _webBody.Append("if (b.Tree.NodeCount > ").Append(nodeVar).Append(") ");
            }

            _webBody.Append("b.SetNodeStyleMetadata(").Append(nodeVar)
                .Append(", ").Append(targetLiteral)
                .Append(", ").Append(variantArg)
                .Append(", ").Append(unstyledArg).AppendLine(");");
        }
        else
        {
            if (checkNodeCount)
            {
                _webBody.Append("if (b.HasActiveStyleContext && b.Tree.NodeCount > ").Append(nodeVar).Append(") ");
            }
            else
            {
                _webBody.Append("if (b.HasActiveStyleContext) ");
            }

            _webBody.Append("b.SetNodeStyleMetadata(").Append(nodeVar)
                .Append(", ").Append(targetLiteral).AppendLine(");");
        }

        EmitWebNodeDirectionIfNeeded(el, nodeVar, indent, checkNodeCount);
    }

    /// <summary>
    /// Emits <c>b.SetNodeDirection(...)</c> whenever a Tier-1 element carries <c>dir-rtl</c> or <c>dir-ltr</c>
    /// in its <c>Class</c> attribute (static, conditional, or responsive) so the rendered DOM receives a real
    /// HTML <c>dir</c> attribute that browser CSS <c>:where(:dir(rtl|ltr))</c> matches.
    /// <c>dir-auto</c> is intentionally excluded because Ravia <c>Auto</c> is text-only (<c>unicode-bidi: plaintext</c>)
    /// and never flips layout direction.
    /// </summary>
    private void EmitWebNodeDirectionIfNeeded(RazorElementNode el, string nodeVar, int indent, bool checkNodeCount)
    {
        RazorAttributeNode? classAttr = FindWebAttr(el, "Class");
        if (classAttr is null || string.IsNullOrWhiteSpace(classAttr.Value))
        {
            return;
        }

        var sink = new List<RazorDiagnosticInfo>();
        ParsedClassAttribute parsed = TailwindParser.ParseClassAttribute(classAttr.Value, default, sink, _customTheme);
        if (!parsed.HasAnyTextDirection || !HasExplicitLtrOrRtlDirection(in parsed))
        {
            return;
        }

        if (!parsed.HasConditionals && !parsed.HasAnyResponsive && !parsed.IsMultiSegment &&
            parsed.Primary.Base.TextDirection is { } staticDir)
        {
            if (staticDir is not ("Ltr" or "Rtl"))
            {
                return;
            }

            AppendWebIndent(indent);
            if (checkNodeCount)
            {
                _webBody.Append("if (b.Tree.NodeCount > ").Append(nodeVar).Append(") ");
            }

            _webBody.Append("b.SetNodeDirection(").Append(nodeVar)
                .Append(", global::Ravia.TextDirection.").Append(staticDir).AppendLine(");");
            return;
        }

        string dirVar = "__wdir" + (_webSyntheticKeyCounter++).ToString(CultureInfo.InvariantCulture);
        AppendWebIndent(indent);
        _webBody.Append("global::Ravia.TextDirection ").Append(dirVar).AppendLine(" = global::Ravia.TextDirection.Inherit;");

        string?[] condVars = new string?[parsed.Segments.Count];
        for (int i = 0; i < parsed.Segments.Count; i++)
        {
            ClassSegment seg = parsed.Segments[i];
            if (!seg.IsConditional)
            {
                if (seg.Primary.Base.TextDirection is { } d)
                {
                    AppendWebIndent(indent);
                    _webBody.Append(dirVar).Append(" = global::Ravia.TextDirection.").Append(d).AppendLine(";");
                }
            }
            else if (seg.ConditionExpression is not null && !RazorLexer.ContainsForbiddenJsInterop(seg.ConditionExpression, out _, out _, out _))
            {
                string condVar = "__wdirCond" + (_webSyntheticKeyCounter++).ToString(CultureInfo.InvariantCulture);
                condVars[i] = condVar;
                AppendWebIndent(indent);
                _webBody.Append("bool ").Append(condVar).Append(" = (bool)(").Append(seg.ConditionExpression).AppendLine(");");
                string? tDir = seg.Primary.Base.TextDirection;
                string? fDir = seg.FalseBranch?.Base.TextDirection;
                if (tDir is not null && fDir is not null)
                {
                    AppendWebIndent(indent);
                    _webBody.Append(dirVar).Append(" = ").Append(condVar)
                        .Append(" ? global::Ravia.TextDirection.").Append(tDir)
                        .Append(" : global::Ravia.TextDirection.").Append(fDir).AppendLine(";");
                }
                else if (tDir is not null)
                {
                    AppendWebIndent(indent);
                    _webBody.Append("if (").Append(condVar).Append(") { ")
                        .Append(dirVar).Append(" = global::Ravia.TextDirection.").Append(tDir).AppendLine("; }");
                }
                else if (fDir is not null)
                {
                    AppendWebIndent(indent);
                    _webBody.Append("if (!").Append(condVar).Append(") { ")
                        .Append(dirVar).Append(" = global::Ravia.TextDirection.").Append(fDir).AppendLine("; }");
                }
            }
        }

        if (parsed.HasAnyResponsive)
        {
            string bpVar = "__wdirBp" + (_webSyntheticKeyCounter++).ToString(CultureInfo.InvariantCulture);
            AppendWebIndent(indent);
            _webBody.Append("global::Ravia.StyleBreakpointBucket ").Append(bpVar).AppendLine(" = b.GetActiveBreakpointBucket();");
            TailwindBreakpoint[] bps = [TailwindBreakpoint.Sm, TailwindBreakpoint.Md, TailwindBreakpoint.Lg, TailwindBreakpoint.Xl];
            for (int bIdx = 0; bIdx < bps.Length; bIdx++)
            {
                TailwindBreakpoint bp = bps[bIdx];
                string bpEnum = bp switch
                {
                    TailwindBreakpoint.Sm => "Sm",
                    TailwindBreakpoint.Md => "Md",
                    TailwindBreakpoint.Lg => "Lg",
                    _ => "Xl",
                };
                for (int i = 0; i < parsed.Segments.Count; i++)
                {
                    ClassSegment seg = parsed.Segments[i];
                    string? tDir = seg.Primary.GetBreakpoint(bp)?.Base.TextDirection;
                    string? fDir = seg.FalseBranch?.GetBreakpoint(bp)?.Base.TextDirection;
                    if (tDir is null && fDir is null) continue;

                    if (!seg.IsConditional)
                    {
                        if (tDir is not null)
                        {
                            AppendWebIndent(indent);
                            _webBody.Append("if (").Append(bpVar).Append(" >= global::Ravia.StyleBreakpointBucket.").Append(bpEnum)
                                .Append(") { ").Append(dirVar).Append(" = global::Ravia.TextDirection.").Append(tDir).AppendLine("; }");
                        }
                    }
                    else if (condVars[i] is { } cv)
                    {
                        if (tDir is not null)
                        {
                            AppendWebIndent(indent);
                            _webBody.Append("if (").Append(bpVar).Append(" >= global::Ravia.StyleBreakpointBucket.").Append(bpEnum)
                                .Append(" && ").Append(cv).Append(") { ").Append(dirVar).Append(" = global::Ravia.TextDirection.").Append(tDir).AppendLine("; }");
                        }

                        if (fDir is not null)
                        {
                            AppendWebIndent(indent);
                            _webBody.Append("if (").Append(bpVar).Append(" >= global::Ravia.StyleBreakpointBucket.").Append(bpEnum)
                                .Append(" && !").Append(cv).Append(") { ").Append(dirVar).Append(" = global::Ravia.TextDirection.").Append(fDir).AppendLine("; }");
                        }
                    }
                }
            }
        }

        AppendWebIndent(indent);
        _webBody.Append("if (").Append(dirVar)
            .Append(" is global::Ravia.TextDirection.Ltr or global::Ravia.TextDirection.Rtl");
        if (checkNodeCount)
        {
            _webBody.Append(" && b.Tree.NodeCount > ").Append(nodeVar);
        }

        _webBody.Append(") b.SetNodeDirection(").Append(nodeVar).Append(", ").Append(dirVar).AppendLine(");");
    }

    private static bool HasExplicitLtrOrRtlDirection(in ParsedClassAttribute parsed)
    {
        for (int i = 0; i < parsed.Segments.Count; i++)
        {
            ClassSegment seg = parsed.Segments[i];
            if (HasExplicitLtrOrRtlInBucket(seg.Primary) ||
                (seg.FalseBranch is { } fb && HasExplicitLtrOrRtlInBucket(fb)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasExplicitLtrOrRtlInBucket(CompiledStyleSpec set)
    {
        if (set.Base.TextDirection is "Ltr" or "Rtl")
        {
            return true;
        }

        TailwindBreakpoint[] bps = [TailwindBreakpoint.Sm, TailwindBreakpoint.Md, TailwindBreakpoint.Lg, TailwindBreakpoint.Xl];
        for (int i = 0; i < bps.Length; i++)
        {
            if (set.GetBreakpoint(bps[i])?.Base.TextDirection is "Ltr" or "Rtl")
            {
                return true;
            }
        }

        return false;
    }
}
