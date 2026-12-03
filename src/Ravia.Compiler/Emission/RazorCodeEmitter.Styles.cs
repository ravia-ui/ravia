using System.Globalization;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private static readonly (TailwindBreakpoint Breakpoint, string EnumName)[] OrderedBreakpoints =
    {
        (TailwindBreakpoint.Sm, "Sm"),
        (TailwindBreakpoint.Md, "Md"),
        (TailwindBreakpoint.Lg, "Lg"),
        (TailwindBreakpoint.Xl, "Xl"),
    };

    private static string? BuildDefaultFocusRingArg(int styleId, ParsedClassAttribute parsedClass)
    {
        if (!parsedClass.HasAnyFocus)
        {
            return null;
        }

        // Pure unconditional base focus: always disable default focus ring.
        for (int i = 0; i < parsedClass.Segments.Count; i++)
        {
            ClassSegment seg = parsedClass.Segments[i];
            if (!seg.IsConditional && seg.Primary.HasFocus)
            {
                return "false";
            }

            if (seg.IsConditional && seg.Primary.HasFocus && seg.FalseBranch!.HasFocus)
            {
                return "false";
            }
        }

        // Build exact runtime boolean expression for whether any active focus:* variant applies.
        var focusTerms = new List<string>(4);
        for (int i = 0; i < parsedClass.Segments.Count; i++)
        {
            ClassSegment seg = parsedClass.Segments[i];
            string condVar = parsedClass.IsMultiSegment
                ? $"__c{styleId.ToString(CultureInfo.InvariantCulture)}_{i.ToString(CultureInfo.InvariantCulture)}"
                : $"__c{styleId.ToString(CultureInfo.InvariantCulture)}";

            AppendFocusTermsForSpec(focusTerms, seg.Primary, seg.IsConditional ? condVar : null);
            if (seg.FalseBranch is not null)
            {
                AppendFocusTermsForSpec(focusTerms, seg.FalseBranch, "!" + condVar);
            }
        }

        if (focusTerms.Count == 0)
        {
            return null;
        }

        if (focusTerms.Count == 1)
        {
            string only = focusTerms[0];
            if (only.StartsWith("!", StringComparison.Ordinal) && !only.Contains(' '))
            {
                return only.Substring(1);
            }

            if (!only.Contains(' ') && !only.Contains('('))
            {
                return "!" + only;
            }

            return "!(" + only + ")";
        }

        return "!(" + string.Join(" || ", focusTerms) + ")";
    }

    private static void AppendFocusTermsForSpec(List<string> terms, CompiledStyleSpec spec, string? condGuard)
    {
        if (spec.HasFocus)
        {
            terms.Add(condGuard ?? "true");
            return;
        }

        for (int b = 0; b < OrderedBreakpoints.Length; b++)
        {
            (TailwindBreakpoint bp, string enumName) = OrderedBreakpoints[b];
            if (spec.GetBreakpoint(bp)?.HasFocus == true)
            {
                string bpCheck = $"b.IsBreakpointActive(global::Ravia.ResponsiveBreakpoints.{enumName})";
                terms.Add(condGuard is null ? bpCheck : $"({condGuard} && {bpCheck})");
            }
        }
    }

    private static bool NeedsStyleBlock(ParsedClassAttribute parsedClass, string? dynamicStyleExpr) =>
        parsedClass.HasConditionals ||
        parsedClass.IsMultiSegment ||
        parsedClass.HasAnyResponsive ||
        parsedClass.HasAnyInteractiveVariant ||
        parsedClass.HasAnyMotion ||
        dynamicStyleExpr is not null;

    private string EmitStyleResolution(
        int styleId,
        string prefix,
        ParsedClassAttribute parsedClass,
        bool isButton,
        bool isContainer,
        bool isText,
        bool forceLocalStyleVar,
        string keyArg,
        int indent,
        string? dynamicStyleExpr = null,
        SourceSpan dynamicStyleSpan = default,
        string? initialDirection = null,
        bool inheritTextColorOnly = false)
    {
        string styleVar = "__s" + styleId.ToString(CultureInfo.InvariantCulture);
        bool hasDynamicStyle = dynamicStyleExpr is not null;
        bool needsMotion = parsedClass.HasAnyMotion || hasDynamicStyle;

        // Fast path: pure static, single segment, no responsive, no interactive, no motion, no dynamic Style="@expr".
        if (!parsedClass.HasConditionals &&
            !parsedClass.IsMultiSegment &&
            !parsedClass.HasAnyResponsive &&
            !parsedClass.HasAnyInteractiveVariant &&
            !needsMotion &&
            !forceLocalStyleVar)
        {
            StyleCodeEmitter.EmitBaseStyleMethod(_styleMethods, prefix, parsedClass.Primary.Base, isButton);
            string baseCallArgs = parsedClass.Primary.Base.HasAnySafePadding ? "in b.SafeAreaInsets" : string.Empty;
            return prefix + "(" + baseCallArgs + ")";
        }

        // 1. Seed base style (including all 6 inherited text properties before dynamic/responsive/Style overrides).
        var condVars = new string?[parsedClass.Segments.Count];

        if (!parsedClass.IsMultiSegment && !parsedClass.IsConditional)
        {
            // Single static segment with responsive, interactive, dynamic Style, or text fallback.
            StyleCodeEmitter.EmitBaseStyleMethod(_styleMethods, prefix, parsedClass.Primary.Base, isButton);
            string baseCallArgs = parsedClass.Primary.Base.HasAnySafePadding ? "in b.SafeAreaInsets" : string.Empty;
            AppendIndent(indent);
            _renderBody.Append("global::Ravia.Style ").Append(styleVar).Append(" = ")
                .Append(prefix).Append('(').Append(baseCallArgs).AppendLine(");");
            if (isContainer || isText)
            {
                EmitInheritedDynamicTextFallbacks(parsedClass, condVar: null, styleVar, indent, applyToAllUnsetBase: isText || hasDynamicStyle || parsedClass.HasAnyResponsive);
            }
            else if (inheritTextColorOnly)
            {
                EmitInheritedDynamicIconTextColorFallback(parsedClass, condVar: null, styleVar, indent);
            }
        }
        else if (!parsedClass.IsMultiSegment && parsedClass.IsConditional)
        {
            // Single conditional segment (classic 2-method fast path).
            CompiledStyleSpec trueSpec = parsedClass.Primary;
            CompiledStyleSpec falseSpec = parsedClass.FalseBranch!;
            string condVar = "__c" + styleId.ToString(CultureInfo.InvariantCulture);
            condVars[0] = condVar;
            string trueMethod = prefix + "_T";
            string falseMethod = prefix + "_F";

            StyleCodeEmitter.EmitBaseStyleMethod(_styleMethods, trueMethod, trueSpec.Base, isButton);
            StyleCodeEmitter.EmitBaseStyleMethod(_styleMethods, falseMethod, falseSpec.Base, isButton);
            string trueArgs = trueSpec.Base.HasAnySafePadding ? "in b.SafeAreaInsets" : string.Empty;
            string falseArgs = falseSpec.Base.HasAnySafePadding ? "in b.SafeAreaInsets" : string.Empty;

            AppendLineDirective(_renderBody, parsedClass.ConditionSpan);
            AppendIndent(indent);
            _renderBody.Append("bool ").Append(condVar).Append(" = (").Append(parsedClass.ConditionExpression).AppendLine(");");
            AppendLineHidden(_renderBody);

            AppendIndent(indent);
            _renderBody.Append("global::Ravia.Style ").Append(styleVar).Append(" = ")
                .Append(condVar).Append(" ? ").Append(trueMethod).Append('(').Append(trueArgs).Append(") : ")
                .Append(falseMethod).Append('(').Append(falseArgs).AppendLine(");");
            if (isContainer || isText)
            {
                EmitInheritedDynamicTextFallbacks(parsedClass, condVar, styleVar, indent, applyToAllUnsetBase: isText || hasDynamicStyle || parsedClass.HasAnyResponsive);
            }
            else if (inheritTextColorOnly)
            {
                EmitInheritedDynamicIconTextColorFallback(parsedClass, condVar, styleVar, indent);
            }
        }
        else
        {
            // Multi-segment path (2+ ternaries interleaved with static tokens): linear O(N) delta methods.
            AppendIndent(indent);
            _renderBody.Append("global::Ravia.Style ").Append(styleVar).Append(" = ")
                .Append(isButton ? "global::Ravia.FrameBuilder.ButtonDefaultStyle" : "global::Ravia.Style.Default")
                .AppendLine(";");
            if (initialDirection is not null)
            {
                AppendIndent(indent);
                _renderBody.Append(styleVar).Append(".Direction = global::Ravia.FlexDirection.").Append(initialDirection).AppendLine(";");
            }

            if (isContainer || isText)
            {
                EmitFullInheritedTextSeed(styleVar, indent);
            }
            else if (inheritTextColorOnly && _textStyleScopes.Count > 0)
            {
                TextStyleScopeFrame parent = _textStyleScopes[_textStyleScopes.Count - 1];
                if (parent.DynamicTextColorVar is not null)
                {
                    AppendIndent(indent);
                    _renderBody.Append(styleVar).Append(".TextColor = ").Append(parent.DynamicTextColorVar).AppendLine(".TextColor;");
                }
                else if (parent.StaticTextColor.HasValue)
                {
                    AppendIndent(indent);
                    _renderBody.Append(styleVar).Append(".TextColor = ");
                    TailwindColor tc = parent.StaticTextColor.Value;
                    if (tc.IsLiteral)
                    {
                        _renderBody.Append("global::Ravia.ColorToken.FromHexRgba(0x")
                            .Append(tc.LiteralRgba8.ToString("X8", CultureInfo.InvariantCulture))
                            .AppendLine("u);");
                    }
                    else
                    {
                        _renderBody.Append("global::Ravia.ColorToken.FromTheme(global::Ravia.ThemeColorId.")
                            .Append(tc.ThemeEnumMember)
                            .AppendLine(");");
                    }
                }
            }

            for (int i = 0; i < parsedClass.Segments.Count; i++)
            {
                ClassSegment seg = parsedClass.Segments[i];
                string segPrefix = prefix + "_S" + i.ToString(CultureInfo.InvariantCulture);
                if (!seg.IsConditional)
                {
                    EmitStyleDeltaApplication(segPrefix, seg.Primary.Base, styleVar, guardExpr: null, indent);
                }
                else
                {
                    string cVar = $"__c{styleId.ToString(CultureInfo.InvariantCulture)}_{i.ToString(CultureInfo.InvariantCulture)}";
                    condVars[i] = cVar;
                    AppendLineDirective(_renderBody, seg.ConditionSpan);
                    AppendIndent(indent);
                    _renderBody.Append("bool ").Append(cVar).Append(" = (").Append(seg.ConditionExpression).AppendLine(");");
                    AppendLineHidden(_renderBody);
                    EmitConditionalDeltaApplication(segPrefix, seg.Primary.Base, seg.FalseBranch!.Base, cVar, styleVar, indent);
                }
            }
        }

        string? fxVar = null;
        string? hasFxVar = null;
        if (needsMotion)
        {
            fxVar = "__fx" + styleId.ToString(CultureInfo.InvariantCulture);
            hasFxVar = "__hasFx" + styleId.ToString(CultureInfo.InvariantCulture);
            AppendIndent(indent);
            _renderBody.Append("global::Ravia.VisualEffect ").Append(fxVar).AppendLine(" = global::Ravia.VisualEffect.Identity;");
            AppendIndent(indent);
            _renderBody.Append("bool ").Append(hasFxVar).AppendLine(" = false;");
            EmitBaseVisualEffectResolution(prefix, parsedClass, condVars, fxVar, hasFxVar, indent);
        }

        // 2. Responsive breakpoint base deltas in ascending width order: sm (640) -> md (768) -> lg (1024) -> xl (1280).
        for (int b = 0; b < OrderedBreakpoints.Length; b++)
        {
            (TailwindBreakpoint bp, string bpEnum) = OrderedBreakpoints[b];
            EmitResponsiveBaseDeltas(prefix, parsedClass, condVars, bp, bpEnum, styleVar, fxVar, hasFxVar, indent);
        }

        // 3. Dynamic Style="@expr" escape hatch (applied AFTER Class + responsive, BEFORE hover/focus/active).
        if (hasDynamicStyle)
        {
            AppendLineDirective(_renderBody, dynamicStyleSpan);
            AppendIndent(indent);
            _renderBody.Append("global::Ravia.RaviaStyleMerge.Apply(ref ").Append(styleVar)
                .Append(", ref ").Append(fxVar!)
                .Append(", ref ").Append(hasFxVar!)
                .Append(", ").Append(dynamicStyleExpr).AppendLine(");");
            AppendLineHidden(_renderBody);
        }

        // 4. Interactive state variants in strict hover -> focus -> active order (unscoped, then sm..xl scoped).
        EmitInteractiveVariantPass("Hover", "IsHovered", prefix, parsedClass, condVars, styleVar, fxVar, hasFxVar, keyArg, indent);
        EmitInteractiveVariantPass("Focus", "IsFocused", prefix, parsedClass, condVars, styleVar, fxVar, hasFxVar, keyArg, indent);
        EmitInteractiveVariantPass("Active", "IsPressed", prefix, parsedClass, condVars, styleVar, fxVar, hasFxVar, keyArg, indent);

        // 5. Declarative Tailwind transitions, preset looping animations, and VisualEffect side-table attachment.
        if (needsMotion)
        {
            EmitMotionDirectives(styleId, parsedClass, condVars, styleVar, fxVar!, hasFxVar!, keyArg, indent);
            AppendIndent(indent);
            _renderBody.Append("if (").Append(hasFxVar!).Append(") { b.AttachVisualEffect(ref ")
                .Append(styleVar).Append(", in ").Append(fxVar!).AppendLine("); }");
        }

        return "in " + styleVar;
    }

    private void EmitResponsiveBaseDeltas(
        string prefix,
        ParsedClassAttribute parsedClass,
        string?[] condVars,
        TailwindBreakpoint bp,
        string bpEnum,
        string styleVar,
        string? fxVar,
        string? hasFxVar,
        int indent)
    {
        bool any = false;
        for (int i = 0; i < parsedClass.Segments.Count; i++)
        {
            ClassSegment seg = parsedClass.Segments[i];
            if ((seg.Primary.GetBreakpoint(bp)?.HasBase ?? false) ||
                (seg.FalseBranch?.GetBreakpoint(bp)?.HasBase ?? false))
            {
                any = true;
                break;
            }
        }

        if (!any)
        {
            return;
        }

        AppendIndent(indent);
        _renderBody.Append("if (b.IsBreakpointActive(global::Ravia.ResponsiveBreakpoints.").Append(bpEnum).AppendLine("))");
        AppendIndent(indent);
        _renderBody.AppendLine("{");
        int inner = indent + 4;

        for (int i = 0; i < parsedClass.Segments.Count; i++)
        {
            ClassSegment seg = parsedClass.Segments[i];
            StyleDelta? tDelta = seg.Primary.GetBreakpoint(bp)?.Base;
            StyleDelta? fDelta = seg.FalseBranch?.GetBreakpoint(bp)?.Base;
            string segPrefix = prefix + "_" + bpEnum + (parsedClass.IsMultiSegment ? "_S" + i.ToString(CultureInfo.InvariantCulture) : string.Empty);

            if (!seg.IsConditional)
            {
                if (tDelta is { HasAnyStyleChanges: true })
                {
                    EmitStyleDeltaApplication(segPrefix, tDelta, styleVar, guardExpr: null, inner);
                }

                if (fxVar is not null && tDelta is { HasAnyVisualEffect: true })
                {
                    EmitVisualEffectDeltaApplication(segPrefix + "_Fx", tDelta, fxVar, hasFxVar!, guardExpr: null, inner);
                }
            }
            else if ((tDelta?.HasAnyChanges ?? false) || (fDelta?.HasAnyChanges ?? false))
            {
                EmitConditionalDeltaApplication(segPrefix, tDelta, fDelta, condVars[i]!, styleVar, inner);
                if (fxVar is not null)
                {
                    EmitConditionalVisualEffectDelta(segPrefix + "_Fx", tDelta, fDelta, condVars[i]!, fxVar, hasFxVar!, inner);
                }
            }
        }

        AppendIndent(indent);
        _renderBody.AppendLine("}");
    }

    private void EmitInteractiveVariantPass(
        string stateSuffix,
        string checkMethod,
        string prefix,
        ParsedClassAttribute parsedClass,
        string?[] condVars,
        string styleVar,
        string? fxVar,
        string? hasFxVar,
        string keyArg,
        int indent)
    {
        bool hasAnyState = false;
        for (int i = 0; i < parsedClass.Segments.Count; i++)
        {
            ClassSegment seg = parsedClass.Segments[i];
            if (SpecHasState(seg.Primary, stateSuffix) || (seg.FalseBranch is not null && SpecHasState(seg.FalseBranch, stateSuffix)))
            {
                hasAnyState = true;
                break;
            }
        }

        if (!hasAnyState)
        {
            return;
        }

        AppendIndent(indent);
        _renderBody.Append("if (b.").Append(checkMethod).Append("(selfId.Value, ").Append(keyArg).AppendLine("))");
        AppendIndent(indent);
        _renderBody.AppendLine("{");
        int inner = indent + 4;

        // First: non-breakpoint state variants across segments.
        for (int i = 0; i < parsedClass.Segments.Count; i++)
        {
            ClassSegment seg = parsedClass.Segments[i];
            StyleDelta tDelta = SelectStateDelta(seg.Primary, stateSuffix);
            StyleDelta? fDelta = seg.FalseBranch is not null ? SelectStateDelta(seg.FalseBranch, stateSuffix) : null;
            string segPrefix = prefix + (parsedClass.IsMultiSegment ? "_S" + i.ToString(CultureInfo.InvariantCulture) : string.Empty) + "_" + stateSuffix;

            if (!seg.IsConditional)
            {
                if (tDelta.HasAnyStyleChanges)
                {
                    EmitStyleDeltaApplication(segPrefix, tDelta, styleVar, guardExpr: null, inner);
                }

                if (fxVar is not null && tDelta.HasAnyVisualEffect)
                {
                    EmitVisualEffectDeltaApplication(segPrefix + "_Fx", tDelta, fxVar, hasFxVar!, guardExpr: null, inner);
                }
            }
            else if (tDelta.HasAnyChanges || (fDelta?.HasAnyChanges ?? false))
            {
                if (!parsedClass.IsMultiSegment)
                {
                    EmitConditionalDeltaApplication(prefix, tDelta, fDelta, condVars[i]!, styleVar, inner, "_" + stateSuffix);
                    if (fxVar is not null)
                    {
                        EmitConditionalVisualEffectDelta(prefix + "_Fx", tDelta, fDelta, condVars[i]!, fxVar, hasFxVar!, inner, "_" + stateSuffix);
                    }
                }
                else
                {
                    EmitConditionalDeltaApplication(segPrefix, tDelta, fDelta, condVars[i]!, styleVar, inner);
                    if (fxVar is not null)
                    {
                        EmitConditionalVisualEffectDelta(segPrefix + "_Fx", tDelta, fDelta, condVars[i]!, fxVar, hasFxVar!, inner);
                    }
                }
            }
        }

        // Second: responsive-scoped state variants in ascending sm -> md -> lg -> xl order.
        for (int b = 0; b < OrderedBreakpoints.Length; b++)
        {
            (TailwindBreakpoint bp, string bpEnum) = OrderedBreakpoints[b];
            bool anyBpState = false;
            for (int i = 0; i < parsedClass.Segments.Count; i++)
            {
                ClassSegment seg = parsedClass.Segments[i];
                if (BucketHasState(seg.Primary.GetBreakpoint(bp), stateSuffix) ||
                    BucketHasState(seg.FalseBranch?.GetBreakpoint(bp), stateSuffix))
                {
                    anyBpState = true;
                    break;
                }
            }

            if (!anyBpState)
            {
                continue;
            }

            AppendIndent(inner);
            _renderBody.Append("if (b.IsBreakpointActive(global::Ravia.ResponsiveBreakpoints.").Append(bpEnum).AppendLine("))");
            AppendIndent(inner);
            _renderBody.AppendLine("{");
            int bpInner = inner + 4;

            for (int i = 0; i < parsedClass.Segments.Count; i++)
            {
                ClassSegment seg = parsedClass.Segments[i];
                StyleDelta? tDelta = SelectBucketStateDelta(seg.Primary.GetBreakpoint(bp), stateSuffix);
                StyleDelta? fDelta = SelectBucketStateDelta(seg.FalseBranch?.GetBreakpoint(bp), stateSuffix);
                string segPrefix = prefix + "_" + bpEnum + (parsedClass.IsMultiSegment ? "_S" + i.ToString(CultureInfo.InvariantCulture) : string.Empty) + "_" + stateSuffix;

                if (!seg.IsConditional)
                {
                    if (tDelta is { HasAnyStyleChanges: true })
                    {
                        EmitStyleDeltaApplication(segPrefix, tDelta, styleVar, guardExpr: null, bpInner);
                    }

                    if (fxVar is not null && tDelta is { HasAnyVisualEffect: true })
                    {
                        EmitVisualEffectDeltaApplication(segPrefix + "_Fx", tDelta, fxVar, hasFxVar!, guardExpr: null, bpInner);
                    }
                }
                else if ((tDelta?.HasAnyChanges ?? false) || (fDelta?.HasAnyChanges ?? false))
                {
                    EmitConditionalDeltaApplication(segPrefix, tDelta, fDelta, condVars[i]!, styleVar, bpInner);
                    if (fxVar is not null)
                    {
                        EmitConditionalVisualEffectDelta(segPrefix + "_Fx", tDelta, fDelta, condVars[i]!, fxVar, hasFxVar!, bpInner);
                    }
                }
            }

            AppendIndent(inner);
            _renderBody.AppendLine("}");
        }

        AppendIndent(indent);
        _renderBody.AppendLine("}");
    }

    private void EmitStyleDeltaApplication(
        string methodName,
        StyleDelta delta,
        string styleVar,
        string? guardExpr,
        int indent)
    {
        if (!delta.HasAnyStyleChanges)
        {
            return;
        }

        StyleCodeEmitter.EmitVariantStyleMethod(_styleMethods, methodName, delta);
        string callArgs = delta.HasAnySafePadding ? $"in {styleVar}, in b.SafeAreaInsets" : $"in {styleVar}";
        AppendIndent(indent);
        if (guardExpr is not null)
        {
            _renderBody.Append("if (").Append(guardExpr).Append(") { ");
        }

        _renderBody.Append(styleVar).Append(" = ").Append(methodName).Append('(').Append(callArgs).Append(");");
        if (guardExpr is not null)
        {
            _renderBody.Append(" }");
        }

        _renderBody.AppendLine();
    }

    private void EmitConditionalDeltaApplication(
        string methodPrefix,
        StyleDelta? trueDelta,
        StyleDelta? falseDelta,
        string condVar,
        string styleVar,
        int indent,
        string methodSuffix = "")
    {
        bool hasTrue = trueDelta is { HasAnyStyleChanges: true };
        bool hasFalse = falseDelta is { HasAnyStyleChanges: true };
        if (!hasTrue && !hasFalse)
        {
            return;
        }

        string tName = methodPrefix + "_T" + methodSuffix;
        string fName = methodPrefix + "_F" + methodSuffix;
        if (hasTrue && hasFalse)
        {
            StyleCodeEmitter.EmitVariantStyleMethod(_styleMethods, tName, trueDelta!);
            StyleCodeEmitter.EmitVariantStyleMethod(_styleMethods, fName, falseDelta!);
            string tArgs = trueDelta!.HasAnySafePadding ? $"in {styleVar}, in b.SafeAreaInsets" : $"in {styleVar}";
            string fArgs = falseDelta!.HasAnySafePadding ? $"in {styleVar}, in b.SafeAreaInsets" : $"in {styleVar}";
            AppendIndent(indent);
            _renderBody.Append(styleVar).Append(" = ").Append(condVar).Append(" ? ")
                .Append(tName).Append('(').Append(tArgs).Append(") : ")
                .Append(fName).Append('(').Append(fArgs).AppendLine(");");
        }
        else if (hasTrue)
        {
            EmitStyleDeltaApplication(tName, trueDelta!, styleVar, condVar, indent);
        }
        else
        {
            EmitStyleDeltaApplication(fName, falseDelta!, styleVar, "!" + condVar, indent);
        }
    }

    private static bool SpecHasState(CompiledStyleSpec spec, string stateSuffix)
    {
        if (SelectStateDelta(spec, stateSuffix).HasAnyChanges)
        {
            return true;
        }

        for (int b = 0; b < OrderedBreakpoints.Length; b++)
        {
            if (BucketHasState(spec.GetBreakpoint(OrderedBreakpoints[b].Breakpoint), stateSuffix))
            {
                return true;
            }
        }

        return false;
    }

    private static bool BucketHasState(ResponsiveBucket? bucket, string stateSuffix) =>
        SelectBucketStateDelta(bucket, stateSuffix) is { HasAnyChanges: true };

    private static StyleDelta SelectStateDelta(CompiledStyleSpec spec, string stateSuffix) => stateSuffix switch
    {
        "Hover" => spec.Hover,
        "Focus" => spec.Focus,
        _ => spec.Active,
    };

    private static StyleDelta? SelectBucketStateDelta(ResponsiveBucket? bucket, string stateSuffix)
    {
        if (bucket is null) return null;
        return stateSuffix switch
        {
            "Hover" => bucket.Hover,
            "Focus" => bucket.Focus,
            _ => bucket.Active,
        };
    }

    private void EmitCustomComponentClassAndStyle(
        string tagName,
        RazorAttributeNode? classAttr,
        string? dynamicStyleExpr,
        int indent,
        out string? styleOverrideExpr)
    {
        styleOverrideExpr = null;
        string? classOverrideExpr = null;

        if (classAttr is not null)
        {
            SourceSpan valueSpan = classAttr.ValueSpan.Length > 0 ? classAttr.ValueSpan : classAttr.Span;
            ParsedClassAttribute parsed = TailwindParser.ParseClassAttribute(classAttr.Value, valueSpan, _diagnostics);
            if (parsed.HasAnyInteractiveVariant)
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV025", classAttr.Span, tagName));
                return;
            }

            if (parsed.HasAnyMotionDirective || parsed.HasAnyRippleDirective)
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV029", classAttr.Span, tagName));
                return;
            }

            classOverrideExpr = EmitParsedStyleOverrideExpression(parsed, indent);
        }

        if (classOverrideExpr is not null && dynamicStyleExpr is not null)
        {
            styleOverrideExpr = $"global::Ravia.StyleOverride.Merge({classOverrideExpr}, {dynamicStyleExpr})";
        }
        else if (classOverrideExpr is not null)
        {
            styleOverrideExpr = classOverrideExpr;
        }
        else if (dynamicStyleExpr is not null)
        {
            styleOverrideExpr = dynamicStyleExpr;
        }
    }

    private string EmitParsedStyleOverrideExpression(ParsedClassAttribute parsed, int indent)
    {
        int styleId = _styleCounter++;
        string prefix = "StyleOverride_N" + styleId.ToString(CultureInfo.InvariantCulture);

        // Simple static non-responsive single-call fast path.
        if (!parsed.HasConditionals && !parsed.IsMultiSegment && !parsed.HasAnyResponsive)
        {
            StyleCodeEmitter.EmitStyleOverrideMethod(_styleMethods, prefix, parsed.Primary.Base);
            string args = parsed.Primary.Base.HasAnySafePadding ? "in b.SafeAreaInsets" : string.Empty;
            return $"{prefix}({args})";
        }

        // Single-conditional non-responsive fast path.
        if (!parsed.IsMultiSegment && parsed.IsConditional && !parsed.HasAnyResponsive)
        {
            string trueMethod = prefix + "_T";
            string falseMethod = prefix + "_F";
            StyleCodeEmitter.EmitStyleOverrideMethod(_styleMethods, trueMethod, parsed.Primary.Base);
            StyleCodeEmitter.EmitStyleOverrideMethod(_styleMethods, falseMethod, parsed.FalseBranch!.Base);
            string trueArgs = parsed.Primary.Base.HasAnySafePadding ? "in b.SafeAreaInsets" : string.Empty;
            string falseArgs = parsed.FalseBranch.Base.HasAnySafePadding ? "in b.SafeAreaInsets" : string.Empty;
            return $"(({parsed.ConditionExpression}) ? {trueMethod}({trueArgs}) : {falseMethod}({falseArgs}))";
        }

        // General multi-segment and/or responsive custom-component StyleOverride composition.
        string ovVar = "__so" + styleId.ToString(CultureInfo.InvariantCulture);
        AppendIndent(indent);
        _renderBody.Append("global::Ravia.StyleOverride ").Append(ovVar).AppendLine(" = global::Ravia.StyleOverride.None;");

        var condVars = new string?[parsed.Segments.Count];
        for (int i = 0; i < parsed.Segments.Count; i++)
        {
            ClassSegment seg = parsed.Segments[i];
            string segPrefix = prefix + "_S" + i.ToString(CultureInfo.InvariantCulture);
            if (!seg.IsConditional)
            {
                if (seg.Primary.Base.HasAnyChanges)
                {
                    StyleCodeEmitter.EmitStyleOverrideMethod(_styleMethods, segPrefix, seg.Primary.Base);
                    string args = seg.Primary.Base.HasAnySafePadding ? "in b.SafeAreaInsets" : string.Empty;
                    AppendIndent(indent);
                    _renderBody.Append(ovVar).Append(" = global::Ravia.StyleOverride.Merge(").Append(ovVar)
                        .Append(", ").Append(segPrefix).Append('(').Append(args).AppendLine("));");
                }
            }
            else
            {
                string cVar = "__soc" + styleId.ToString(CultureInfo.InvariantCulture) + "_" + i.ToString(CultureInfo.InvariantCulture);
                condVars[i] = cVar;
                AppendIndent(indent);
                _renderBody.Append("bool ").Append(cVar).Append(" = (").Append(seg.ConditionExpression).AppendLine(");");
                EmitConditionalOverrideDelta(ovVar, cVar, segPrefix, seg.Primary.Base, seg.FalseBranch!.Base, indent);
            }
        }

        EmitResponsiveStyleOverrides(ovVar, prefix, parsed, condVars, TailwindBreakpoint.Sm, "Sm", indent);
        EmitResponsiveStyleOverrides(ovVar, prefix, parsed, condVars, TailwindBreakpoint.Md, "Md", indent);
        EmitResponsiveStyleOverrides(ovVar, prefix, parsed, condVars, TailwindBreakpoint.Lg, "Lg", indent);
        EmitResponsiveStyleOverrides(ovVar, prefix, parsed, condVars, TailwindBreakpoint.Xl, "Xl", indent);

        return ovVar;
    }

    private void EmitResponsiveStyleOverrides(
        string ovVar,
        string prefix,
        ParsedClassAttribute parsed,
        string?[] condVars,
        TailwindBreakpoint bp,
        string bpEnumMember,
        int indent)
    {
        bool any = false;
        for (int i = 0; i < parsed.Segments.Count; i++)
        {
            ClassSegment seg = parsed.Segments[i];
            if ((seg.Primary.GetBreakpoint(bp)?.HasBase ?? false) ||
                (seg.FalseBranch?.GetBreakpoint(bp)?.HasBase ?? false))
            {
                any = true;
                break;
            }
        }

        if (!any)
        {
            return;
        }

        AppendIndent(indent);
        _renderBody.Append("if (b.IsBreakpointActive(global::Ravia.ResponsiveBreakpoints.").Append(bpEnumMember).AppendLine("))");
        AppendIndent(indent);
        _renderBody.AppendLine("{");
        int inner = indent + 4;

        for (int i = 0; i < parsed.Segments.Count; i++)
        {
            ClassSegment seg = parsed.Segments[i];
            string segPrefix = prefix + "_" + bpEnumMember + "_S" + i.ToString(CultureInfo.InvariantCulture);
            StyleDelta? tDelta = seg.Primary.GetBreakpoint(bp)?.Base;
            StyleDelta? fDelta = seg.FalseBranch?.GetBreakpoint(bp)?.Base;

            if (!seg.IsConditional)
            {
                if (tDelta is { HasAnyChanges: true })
                {
                    StyleCodeEmitter.EmitStyleOverrideMethod(_styleMethods, segPrefix, tDelta);
                    string args = tDelta.HasAnySafePadding ? "in b.SafeAreaInsets" : string.Empty;
                    AppendIndent(inner);
                    _renderBody.Append(ovVar).Append(" = global::Ravia.StyleOverride.Merge(").Append(ovVar)
                        .Append(", ").Append(segPrefix).Append('(').Append(args).AppendLine("));");
                }
            }
            else if ((tDelta?.HasAnyChanges ?? false) || (fDelta?.HasAnyChanges ?? false))
            {
                EmitConditionalOverrideDelta(ovVar, condVars[i]!, segPrefix, tDelta, fDelta, inner);
            }
        }

        AppendIndent(indent);
        _renderBody.AppendLine("}");
    }

    private void EmitConditionalOverrideDelta(
        string ovVar,
        string condVar,
        string methodPrefix,
        StyleDelta? trueDelta,
        StyleDelta? falseDelta,
        int indent)
    {
        bool hasTrue = trueDelta is { HasAnyChanges: true };
        bool hasFalse = falseDelta is { HasAnyChanges: true };
        if (!hasTrue && !hasFalse)
        {
            return;
        }

        if (hasTrue) StyleCodeEmitter.EmitStyleOverrideMethod(_styleMethods, methodPrefix + "_T", trueDelta!);
        if (hasFalse) StyleCodeEmitter.EmitStyleOverrideMethod(_styleMethods, methodPrefix + "_F", falseDelta!);
        string tArgs = hasTrue && trueDelta!.HasAnySafePadding ? "in b.SafeAreaInsets" : string.Empty;
        string fArgs = hasFalse && falseDelta!.HasAnySafePadding ? "in b.SafeAreaInsets" : string.Empty;

        AppendIndent(indent);
        if (hasTrue && hasFalse)
        {
            _renderBody.Append(ovVar).Append(" = global::Ravia.StyleOverride.Merge(").Append(ovVar)
                .Append(", ").Append(condVar).Append(" ? ").Append(methodPrefix).Append("_T(").Append(tArgs)
                .Append(") : ").Append(methodPrefix).Append("_F(").Append(fArgs).AppendLine("));");
        }
        else if (hasTrue)
        {
            _renderBody.Append("if (").Append(condVar).Append(") { ").Append(ovVar)
                .Append(" = global::Ravia.StyleOverride.Merge(").Append(ovVar)
                .Append(", ").Append(methodPrefix).Append("_T(").Append(tArgs).AppendLine(")); }");
        }
        else
        {
            _renderBody.Append("if (!").Append(condVar).Append(") { ").Append(ovVar)
                .Append(" = global::Ravia.StyleOverride.Merge(").Append(ovVar)
                .Append(", ").Append(methodPrefix).Append("_F(").Append(fArgs).AppendLine(")); }");
        }
    }
}
