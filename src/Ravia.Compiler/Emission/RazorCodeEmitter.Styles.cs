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

    private static string? BuildDefaultFocusRingArg(int styleId, ParsedClassAttribute parsedClass, bool hasTargetFocusHint = false)
    {
        if (!parsedClass.HasAnyFocus && !hasTargetFocusHint)
        {
            return null;
        }

        // Pure unconditional local base focus: always disable default focus ring.
        // Public-class and target focus are checked at runtime against the active provider, scopes, variant, & breakpoint.
        for (int i = 0; i < parsedClass.Segments.Count; i++)
        {
            ClassSegment seg = parsedClass.Segments[i];
            if (!seg.IsConditional && seg.Primary.HasFocus)
            {
                return "false";
            }

            if (seg.IsConditional &&
                seg.Primary.HasFocus &&
                seg.FalseBranch!.HasFocus)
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

        if (parsedClass.HasAnyPublicClassFocus || hasTargetFocusHint)
        {
            focusTerms.Add("__pcHasFocus" + styleId.ToString(CultureInfo.InvariantCulture));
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

    private static bool NeedsStyleBlock(ParsedClassAttribute parsedClass, string? dynamicStyleExpr, bool usesStyleProvider = false) =>
        parsedClass.HasConditionals ||
        parsedClass.IsMultiSegment ||
        parsedClass.HasAnyResponsive ||
        parsedClass.HasAnyInteractiveVariant ||
        parsedClass.HasAnyMotion ||
        parsedClass.HasAnyTextDirection ||
        parsedClass.HasAnyPublicClass ||
        usesStyleProvider ||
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
        bool inheritTextColorOnly = false,
        PrimitiveStyleSelectorAttrs selectors = default)
    {
        if (selectors.UsesStyleProvider || parsedClass.HasAnyPublicClass)
        {
            return EmitStyledPrimitiveResolution(
                styleId,
                prefix,
                parsedClass,
                in selectors,
                isButton,
                isContainer,
                isText,
                keyArg,
                indent,
                dynamicStyleExpr,
                dynamicStyleSpan,
                initialDirection,
                inheritTextColorOnly);
        }
        string styleVar = "__s" + styleId.ToString(CultureInfo.InvariantCulture);
        bool hasDynamicStyle = dynamicStyleExpr is not null;
        bool needsMotion = parsedClass.HasAnyMotion || hasDynamicStyle;

        // Fast path: pure static, single segment, no responsive, no interactive, no motion, no dir-*, no dynamic Style="@expr".
        if (!parsedClass.HasConditionals &&
            !parsedClass.IsMultiSegment &&
            !parsedClass.HasAnyResponsive &&
            !parsedClass.HasAnyInteractiveVariant &&
            !needsMotion &&
            !parsedClass.HasAnyTextDirection &&
            !forceLocalStyleVar)
        {
            StyleDelta ltrBase = parsedClass.Primary.Base;
            StyleDelta? rtlBase = parsedClass.Primary.RtlPeer?.Base;
            StyleCodeEmitter.EmitBaseStyleMethodPair(_styleMethods, prefix, ltrBase, rtlBase, isButton);
            string ltrArgs = ltrBase.HasAnySafePadding ? "in b.SafeAreaInsets" : string.Empty;
            string rtlArgs = rtlBase?.HasAnySafePadding == true ? "in b.SafeAreaInsets" : string.Empty;
            return FormatDualCallExpr(prefix, rtlBase is not null, ltrArgs, rtlArgs);
        }

        // 0. Hoist conditional boolean locals BEFORE dir-* PushDirection scope so all 19 styled primitives
        //    resolve conditional dir-* cleanly with zero __cN ordering bugs.
        var condVars = new string?[parsedClass.Segments.Count];
        if (!parsedClass.IsMultiSegment && parsedClass.IsConditional)
        {
            string condVar = "__c" + styleId.ToString(CultureInfo.InvariantCulture);
            condVars[0] = condVar;
            AppendLineDirective(_renderBody, parsedClass.ConditionSpan);
            AppendIndent(indent);
            _renderBody.Append("bool ").Append(condVar).Append(" = (").Append(parsedClass.ConditionExpression).AppendLine(");");
            AppendLineHidden(_renderBody);
        }
        else if (parsedClass.IsMultiSegment)
        {
            for (int i = 0; i < parsedClass.Segments.Count; i++)
            {
                ClassSegment seg = parsedClass.Segments[i];
                if (!seg.IsConditional) continue;
                string cVar = $"__c{styleId.ToString(CultureInfo.InvariantCulture)}_{i.ToString(CultureInfo.InvariantCulture)}";
                condVars[i] = cVar;
                AppendLineDirective(_renderBody, seg.ConditionSpan);
                AppendIndent(indent);
                _renderBody.Append("bool ").Append(cVar).Append(" = (").Append(seg.ConditionExpression).AppendLine(");");
                AppendLineHidden(_renderBody);
            }
        }

        EmitElementDirectionScopeIfNeeded(styleId, parsedClass, condVars, indent);

        // 1. Seed base style (including all 6 inherited text properties before dynamic/responsive/Style overrides).
        if (!parsedClass.IsMultiSegment && !parsedClass.IsConditional)
        {
            // Single static segment with responsive, interactive, dir-*, dynamic Style, or text fallback.
            StyleDelta ltrBase = parsedClass.Primary.Base;
            StyleDelta? rtlBase = parsedClass.Primary.RtlPeer?.Base;
            StyleCodeEmitter.EmitBaseStyleMethodPair(_styleMethods, prefix, ltrBase, rtlBase, isButton);
            string ltrArgs = ltrBase.HasAnySafePadding ? "in b.SafeAreaInsets" : string.Empty;
            string rtlArgs = rtlBase?.HasAnySafePadding == true ? "in b.SafeAreaInsets" : string.Empty;
            AppendIndent(indent);
            _renderBody.Append("global::Ravia.Style ").Append(styleVar).Append(" = ")
                .Append(FormatDualCallExpr(prefix, rtlBase is not null, ltrArgs, rtlArgs)).AppendLine(";");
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
            // Single conditional segment (classic 2-method fast path, dual LTR/RTL when logical tokens exist).
            CompiledStyleSpec trueSpec = parsedClass.Primary;
            CompiledStyleSpec falseSpec = parsedClass.FalseBranch!;
            string condVar = condVars[0]!;
            string trueMethod = prefix + "_T";
            string falseMethod = prefix + "_F";

            StyleCodeEmitter.EmitBaseStyleMethodPair(_styleMethods, trueMethod, trueSpec.Base, trueSpec.RtlPeer?.Base, isButton);
            StyleCodeEmitter.EmitBaseStyleMethodPair(_styleMethods, falseMethod, falseSpec.Base, falseSpec.RtlPeer?.Base, isButton);
            string trueLtrArgs = trueSpec.Base.HasAnySafePadding ? "in b.SafeAreaInsets" : string.Empty;
            string trueRtlArgs = trueSpec.RtlPeer?.Base.HasAnySafePadding == true ? "in b.SafeAreaInsets" : string.Empty;
            string falseLtrArgs = falseSpec.Base.HasAnySafePadding ? "in b.SafeAreaInsets" : string.Empty;
            string falseRtlArgs = falseSpec.RtlPeer?.Base.HasAnySafePadding == true ? "in b.SafeAreaInsets" : string.Empty;

            AppendIndent(indent);
            _renderBody.Append("global::Ravia.Style ").Append(styleVar).Append(" = ")
                .Append(condVar).Append(" ? ")
                .Append(FormatDualCallExpr(trueMethod, trueSpec.RtlPeer is not null, trueLtrArgs, trueRtlArgs))
                .Append(" : ")
                .Append(FormatDualCallExpr(falseMethod, falseSpec.RtlPeer is not null, falseLtrArgs, falseRtlArgs))
                .AppendLine(";");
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
                    StyleCodeEmitter.AppendColorToken(_renderBody, parent.StaticTextColor.Value);
                    _renderBody.AppendLine(";");
                }
            }

            for (int i = 0; i < parsedClass.Segments.Count; i++)
            {
                ClassSegment seg = parsedClass.Segments[i];
                string segPrefix = prefix + "_S" + i.ToString(CultureInfo.InvariantCulture);
                if (!seg.IsConditional)
                {
                    EmitStyleDeltaApplication(segPrefix, seg.Primary.Base, styleVar, guardExpr: null, indent, seg.Primary.RtlPeer?.Base);
                }
                else
                {
                    EmitConditionalDeltaApplication(segPrefix, seg.Primary.Base, seg.FalseBranch!.Base, condVars[i]!, styleVar, indent, string.Empty, seg.Primary.RtlPeer?.Base, seg.FalseBranch.RtlPeer?.Base);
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
            StyleDelta? tRtl = seg.Primary.RtlPeer?.GetBreakpoint(bp)?.Base;
            StyleDelta? fDelta = seg.FalseBranch?.GetBreakpoint(bp)?.Base;
            StyleDelta? fRtl = seg.FalseBranch?.RtlPeer?.GetBreakpoint(bp)?.Base;
            string segPrefix = prefix + "_" + bpEnum + (parsedClass.IsMultiSegment ? "_S" + i.ToString(CultureInfo.InvariantCulture) : string.Empty);

            if (!seg.IsConditional)
            {
                if (tDelta is { HasAnyStyleChanges: true })
                {
                    EmitStyleDeltaApplication(segPrefix, tDelta, styleVar, guardExpr: null, inner, tRtl);
                }

                if (fxVar is not null && tDelta is { HasAnyVisualEffect: true })
                {
                    EmitVisualEffectDeltaApplication(segPrefix + "_Fx", tDelta, fxVar, hasFxVar!, guardExpr: null, inner);
                }
            }
            else if ((tDelta?.HasAnyChanges ?? false) || (fDelta?.HasAnyChanges ?? false))
            {
                EmitConditionalDeltaApplication(segPrefix, tDelta, fDelta, condVars[i]!, styleVar, inner, string.Empty, tRtl, fRtl);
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
            StyleDelta? tRtl = seg.Primary.RtlPeer is not null ? SelectStateDelta(seg.Primary.RtlPeer, stateSuffix) : null;
            StyleDelta? fDelta = seg.FalseBranch is not null ? SelectStateDelta(seg.FalseBranch, stateSuffix) : null;
            StyleDelta? fRtl = seg.FalseBranch?.RtlPeer is not null ? SelectStateDelta(seg.FalseBranch.RtlPeer, stateSuffix) : null;
            string segPrefix = prefix + (parsedClass.IsMultiSegment ? "_S" + i.ToString(CultureInfo.InvariantCulture) : string.Empty) + "_" + stateSuffix;

            if (!seg.IsConditional)
            {
                if (tDelta.HasAnyStyleChanges)
                {
                    EmitStyleDeltaApplication(segPrefix, tDelta, styleVar, guardExpr: null, inner, tRtl);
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
                    EmitConditionalDeltaApplication(prefix, tDelta, fDelta, condVars[i]!, styleVar, inner, "_" + stateSuffix, tRtl, fRtl);
                    if (fxVar is not null)
                    {
                        EmitConditionalVisualEffectDelta(prefix + "_Fx", tDelta, fDelta, condVars[i]!, fxVar, hasFxVar!, inner, "_" + stateSuffix);
                    }
                }
                else
                {
                    EmitConditionalDeltaApplication(segPrefix, tDelta, fDelta, condVars[i]!, styleVar, inner, string.Empty, tRtl, fRtl);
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
                StyleDelta? tRtl = SelectBucketStateDelta(seg.Primary.RtlPeer?.GetBreakpoint(bp), stateSuffix);
                StyleDelta? fDelta = SelectBucketStateDelta(seg.FalseBranch?.GetBreakpoint(bp), stateSuffix);
                StyleDelta? fRtl = SelectBucketStateDelta(seg.FalseBranch?.RtlPeer?.GetBreakpoint(bp), stateSuffix);
                string segPrefix = prefix + "_" + bpEnum + (parsedClass.IsMultiSegment ? "_S" + i.ToString(CultureInfo.InvariantCulture) : string.Empty) + "_" + stateSuffix;

                if (!seg.IsConditional)
                {
                    if (tDelta is { HasAnyStyleChanges: true })
                    {
                        EmitStyleDeltaApplication(segPrefix, tDelta, styleVar, guardExpr: null, bpInner, tRtl);
                    }

                    if (fxVar is not null && tDelta is { HasAnyVisualEffect: true })
                    {
                        EmitVisualEffectDeltaApplication(segPrefix + "_Fx", tDelta, fxVar, hasFxVar!, guardExpr: null, bpInner);
                    }
                }
                else if ((tDelta?.HasAnyChanges ?? false) || (fDelta?.HasAnyChanges ?? false))
                {
                    EmitConditionalDeltaApplication(segPrefix, tDelta, fDelta, condVars[i]!, styleVar, bpInner, string.Empty, tRtl, fRtl);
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
        int indent,
        StyleDelta? rtlDelta = null)
    {
        if (!delta.HasAnyStyleChanges)
        {
            return;
        }

        bool emitDual = rtlDelta is not null && delta.HasLogicalDirectionTokens;
        StyleCodeEmitter.EmitVariantStyleMethodPair(_styleMethods, methodName, delta, emitDual ? rtlDelta : null);
        string ltrArgs = delta.HasAnySafePadding ? $"in {styleVar}, in b.SafeAreaInsets" : $"in {styleVar}";
        string rtlArgs = emitDual && rtlDelta!.HasAnySafePadding ? $"in {styleVar}, in b.SafeAreaInsets" : $"in {styleVar}";
        AppendIndent(indent);
        if (guardExpr is not null)
        {
            _renderBody.Append("if (").Append(guardExpr).Append(") { ");
        }

        _renderBody.Append(styleVar).Append(" = ").Append(FormatDualCallExpr(methodName, emitDual, ltrArgs, rtlArgs)).Append(';');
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
        string methodSuffix = "",
        StyleDelta? trueRtlDelta = null,
        StyleDelta? falseRtlDelta = null)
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
            bool tDual = trueRtlDelta is not null && trueDelta!.HasLogicalDirectionTokens;
            bool fDual = falseRtlDelta is not null && falseDelta!.HasLogicalDirectionTokens;
            StyleCodeEmitter.EmitVariantStyleMethodPair(_styleMethods, tName, trueDelta!, tDual ? trueRtlDelta : null);
            StyleCodeEmitter.EmitVariantStyleMethodPair(_styleMethods, fName, falseDelta!, fDual ? falseRtlDelta : null);
            string tLtrArgs = trueDelta!.HasAnySafePadding ? $"in {styleVar}, in b.SafeAreaInsets" : $"in {styleVar}";
            string tRtlArgs = tDual && trueRtlDelta!.HasAnySafePadding ? $"in {styleVar}, in b.SafeAreaInsets" : $"in {styleVar}";
            string fLtrArgs = falseDelta!.HasAnySafePadding ? $"in {styleVar}, in b.SafeAreaInsets" : $"in {styleVar}";
            string fRtlArgs = fDual && falseRtlDelta!.HasAnySafePadding ? $"in {styleVar}, in b.SafeAreaInsets" : $"in {styleVar}";
            AppendIndent(indent);
            _renderBody.Append(styleVar).Append(" = ").Append(condVar).Append(" ? ")
                .Append(FormatDualCallExpr(tName, tDual, tLtrArgs, tRtlArgs)).Append(" : ")
                .Append(FormatDualCallExpr(fName, fDual, fLtrArgs, fRtlArgs)).AppendLine(";");
        }
        else if (hasTrue)
        {
            EmitStyleDeltaApplication(tName, trueDelta!, styleVar, condVar, indent, trueRtlDelta);
        }
        else
        {
            EmitStyleDeltaApplication(fName, falseDelta!, styleVar, "!" + condVar, indent, falseRtlDelta);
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

    private string EmitParsedStyleOverrideExpression(
        ParsedClassAttribute parsed,
        int indent,
        string?[]? existingCondVars = null,
        bool omitGradient = false)
    {
        int styleId = _styleCounter++;
        string prefix = "StyleOverride_N" + styleId.ToString(CultureInfo.InvariantCulture);

        // Simple static non-responsive single-call fast path.
        if (!parsed.HasConditionals && !parsed.IsMultiSegment && !parsed.HasAnyResponsive)
        {
            StyleDelta ltr = parsed.Primary.Base;
            StyleDelta? rtl = parsed.Primary.RtlPeer?.Base;
            StyleCodeEmitter.EmitStyleOverrideMethodPair(_styleMethods, prefix, ltr, rtl, omitGradient);
            string ltrArgs = ltr.HasAnySafePadding ? "in b.SafeAreaInsets" : string.Empty;
            string rtlArgs = rtl?.HasAnySafePadding == true ? "in b.SafeAreaInsets" : string.Empty;
            return FormatDualCallExpr(prefix, rtl is not null, ltrArgs, rtlArgs);
        }

        // Single-conditional non-responsive fast path.
        if (!parsed.IsMultiSegment && parsed.IsConditional && !parsed.HasAnyResponsive)
        {
            string trueMethod = prefix + "_T";
            string falseMethod = prefix + "_F";
            StyleDelta tLtr = parsed.Primary.Base;
            StyleDelta? tRtl = parsed.Primary.RtlPeer?.Base;
            StyleDelta fLtr = parsed.FalseBranch!.Base;
            StyleDelta? fRtl = parsed.FalseBranch.RtlPeer?.Base;
            StyleCodeEmitter.EmitStyleOverrideMethodPair(_styleMethods, trueMethod, tLtr, tRtl, omitGradient);
            StyleCodeEmitter.EmitStyleOverrideMethodPair(_styleMethods, falseMethod, fLtr, fRtl, omitGradient);
            string tLtrArgs = tLtr.HasAnySafePadding ? "in b.SafeAreaInsets" : string.Empty;
            string tRtlArgs = tRtl?.HasAnySafePadding == true ? "in b.SafeAreaInsets" : string.Empty;
            string fLtrArgs = fLtr.HasAnySafePadding ? "in b.SafeAreaInsets" : string.Empty;
            string fRtlArgs = fRtl?.HasAnySafePadding == true ? "in b.SafeAreaInsets" : string.Empty;
            string condExpr = existingCondVars is { Length: > 0 } && existingCondVars[0] is not null
                ? existingCondVars[0]!
                : parsed.ConditionExpression!;
            return $"(({condExpr}) ? {FormatDualCallExpr(trueMethod, tRtl is not null, tLtrArgs, tRtlArgs)} : {FormatDualCallExpr(falseMethod, fRtl is not null, fLtrArgs, fRtlArgs)})";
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
                    StyleDelta? rtl = seg.Primary.RtlPeer?.Base;
                    bool dual = rtl is not null && seg.Primary.Base.HasLogicalDirectionTokens;
                    StyleCodeEmitter.EmitStyleOverrideMethodPair(_styleMethods, segPrefix, seg.Primary.Base, dual ? rtl : null, omitGradient);
                    string ltrArgs = seg.Primary.Base.HasAnySafePadding ? "in b.SafeAreaInsets" : string.Empty;
                    string rtlArgs = dual && rtl!.HasAnySafePadding ? "in b.SafeAreaInsets" : string.Empty;
                    AppendIndent(indent);
                    _renderBody.Append(ovVar).Append(" = global::Ravia.StyleOverride.Merge(").Append(ovVar)
                        .Append(", ").Append(FormatDualCallExpr(segPrefix, dual, ltrArgs, rtlArgs)).AppendLine(");");
                }
            }
            else if (SegmentHasLocalStyleChanges(seg))
            {
                string cVar;
                if (existingCondVars is not null && i < existingCondVars.Length && existingCondVars[i] is not null)
                {
                    cVar = existingCondVars[i]!;
                }
                else
                {
                    cVar = "__soc" + styleId.ToString(CultureInfo.InvariantCulture) + "_" + i.ToString(CultureInfo.InvariantCulture);
                    AppendIndent(indent);
                    _renderBody.Append("bool ").Append(cVar).Append(" = (").Append(seg.ConditionExpression).AppendLine(");");
                }

                condVars[i] = cVar;
                EmitConditionalOverrideDelta(ovVar, cVar, segPrefix, seg.Primary.Base, seg.FalseBranch!.Base, indent, seg.Primary.RtlPeer?.Base, seg.FalseBranch.RtlPeer?.Base, omitGradient);
            }
        }

        EmitResponsiveStyleOverrides(ovVar, prefix, parsed, condVars, TailwindBreakpoint.Sm, "Sm", indent, omitGradient);
        EmitResponsiveStyleOverrides(ovVar, prefix, parsed, condVars, TailwindBreakpoint.Md, "Md", indent, omitGradient);
        EmitResponsiveStyleOverrides(ovVar, prefix, parsed, condVars, TailwindBreakpoint.Lg, "Lg", indent, omitGradient);
        EmitResponsiveStyleOverrides(ovVar, prefix, parsed, condVars, TailwindBreakpoint.Xl, "Xl", indent, omitGradient);

        return ovVar;
    }

    private void EmitResponsiveStyleOverrides(
        string ovVar,
        string prefix,
        ParsedClassAttribute parsed,
        string?[] condVars,
        TailwindBreakpoint bp,
        string bpEnumMember,
        int indent,
        bool omitGradient = false)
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
            StyleDelta? tRtl = seg.Primary.RtlPeer?.GetBreakpoint(bp)?.Base;
            StyleDelta? fDelta = seg.FalseBranch?.GetBreakpoint(bp)?.Base;
            StyleDelta? fRtl = seg.FalseBranch?.RtlPeer?.GetBreakpoint(bp)?.Base;

            if (!seg.IsConditional)
            {
                if (tDelta is { HasAnyChanges: true })
                {
                    bool dual = tRtl is not null && tDelta.HasLogicalDirectionTokens;
                    StyleCodeEmitter.EmitStyleOverrideMethodPair(_styleMethods, segPrefix, tDelta, dual ? tRtl : null, omitGradient);
                    string ltrArgs = tDelta.HasAnySafePadding ? "in b.SafeAreaInsets" : string.Empty;
                    string rtlArgs = dual && tRtl!.HasAnySafePadding ? "in b.SafeAreaInsets" : string.Empty;
                    AppendIndent(inner);
                    _renderBody.Append(ovVar).Append(" = global::Ravia.StyleOverride.Merge(").Append(ovVar)
                        .Append(", ").Append(FormatDualCallExpr(segPrefix, dual, ltrArgs, rtlArgs)).AppendLine(");");
                }
            }
            else if ((tDelta?.HasAnyChanges ?? false) || (fDelta?.HasAnyChanges ?? false))
            {
                EmitConditionalOverrideDelta(ovVar, condVars[i]!, segPrefix, tDelta, fDelta, inner, tRtl, fRtl, omitGradient);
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
        int indent,
        StyleDelta? trueRtlDelta = null,
        StyleDelta? falseRtlDelta = null,
        bool omitGradient = false)
    {
        bool hasTrue = trueDelta is { HasAnyChanges: true };
        bool hasFalse = falseDelta is { HasAnyChanges: true };
        if (!hasTrue && !hasFalse)
        {
            return;
        }

        bool tDual = hasTrue && trueRtlDelta is not null && trueDelta!.HasLogicalDirectionTokens;
        bool fDual = hasFalse && falseRtlDelta is not null && falseDelta!.HasLogicalDirectionTokens;
        if (hasTrue) StyleCodeEmitter.EmitStyleOverrideMethodPair(_styleMethods, methodPrefix + "_T", trueDelta!, tDual ? trueRtlDelta : null, omitGradient);
        if (hasFalse) StyleCodeEmitter.EmitStyleOverrideMethodPair(_styleMethods, methodPrefix + "_F", falseDelta!, fDual ? falseRtlDelta : null, omitGradient);
        string tLtrArgs = hasTrue && trueDelta!.HasAnySafePadding ? "in b.SafeAreaInsets" : string.Empty;
        string tRtlArgs = tDual && trueRtlDelta!.HasAnySafePadding ? "in b.SafeAreaInsets" : string.Empty;
        string fLtrArgs = hasFalse && falseDelta!.HasAnySafePadding ? "in b.SafeAreaInsets" : string.Empty;
        string fRtlArgs = fDual && falseRtlDelta!.HasAnySafePadding ? "in b.SafeAreaInsets" : string.Empty;
        string tCall = hasTrue ? FormatDualCallExpr(methodPrefix + "_T", tDual, tLtrArgs, tRtlArgs) : string.Empty;
        string fCall = hasFalse ? FormatDualCallExpr(methodPrefix + "_F", fDual, fLtrArgs, fRtlArgs) : string.Empty;

        AppendIndent(indent);
        if (hasTrue && hasFalse)
        {
            _renderBody.Append(ovVar).Append(" = global::Ravia.StyleOverride.Merge(").Append(ovVar)
                .Append(", ").Append(condVar).Append(" ? ").Append(tCall)
                .Append(" : ").Append(fCall).AppendLine(");");
        }
        else if (hasTrue)
        {
            _renderBody.Append("if (").Append(condVar).Append(") { ").Append(ovVar)
                .Append(" = global::Ravia.StyleOverride.Merge(").Append(ovVar)
                .Append(", ").Append(tCall).AppendLine("); }");
        }
        else
        {
            _renderBody.Append("if (!").Append(condVar).Append(") { ").Append(ovVar)
                .Append(" = global::Ravia.StyleOverride.Merge(").Append(ovVar)
                .Append(", ").Append(fCall).AppendLine("); }");
        }
    }
}
