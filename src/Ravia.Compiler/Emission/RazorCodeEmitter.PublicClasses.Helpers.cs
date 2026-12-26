using System.Globalization;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private bool _emittedPublicClassFocusHelper;
    private bool _emittedPublicClassDynGradHelper;
    private bool _emittedToStyleVariantIdHelper;
    private bool _emittedToStyleScopeIdHelper;

    private void EnsureToStyleVariantIdHelper()
    {
        if (_emittedToStyleVariantIdHelper)
        {
            return;
        }

        _emittedToStyleVariantIdHelper = true;
        _styleMethods.AppendLine("    private static global::Ravia.StyleVariantId __ToStyleVariantId(global::Ravia.StyleVariantId value) => value;");
        _styleMethods.AppendLine("    private static global::Ravia.StyleVariantId __ToStyleVariantId(string? name) => string.IsNullOrWhiteSpace(name) ? global::Ravia.StyleVariantId.None : global::Ravia.StyleVariantId.FromName(name);");
    }

    private void EnsureToStyleScopeIdHelper()
    {
        if (_emittedToStyleScopeIdHelper)
        {
            return;
        }

        _emittedToStyleScopeIdHelper = true;
        _styleMethods.AppendLine("    private static global::Ravia.StyleScopeId __ToStyleScopeId(global::Ravia.StyleScopeId value) => value;");
        _styleMethods.AppendLine("    private static global::Ravia.StyleScopeId __ToStyleScopeId(string? name) => string.IsNullOrWhiteSpace(name) ? global::Ravia.StyleScopeId.None : global::Ravia.StyleScopeId.FromName(name);");
    }

    private void EnsureStyleFocusHelper()
    {
        if (_emittedPublicClassFocusHelper)
        {
            return;
        }

        _emittedPublicClassFocusHelper = true;
        _styleMethods.AppendLine("    private static bool __HasActiveStyleFocus(");
        _styleMethods.AppendLine("        in global::Ravia.ComponentStyleContext ctx,");
        _styleMethods.AppendLine("        global::Ravia.StyleClassId cls)");
        _styleMethods.AppendLine("    {");
        _styleMethods.AppendLine("        global::Ravia.IStyleProvider? provider = ctx.Provider;");
        _styleMethods.AppendLine("        if (provider is null)");
        _styleMethods.AppendLine("        {");
        _styleMethods.AppendLine("            return false;");
        _styleMethods.AppendLine("        }");
        _styleMethods.AppendLine("        global::Ravia.StyleOverride probe = default;");
        _styleMethods.AppendLine("        global::Ravia.StyleImpact impact = default;");
        _styleMethods.AppendLine("        int maxBp = ctx.Breakpoint == global::Ravia.StyleBreakpointBucket.None");
        _styleMethods.AppendLine("            ? 0");
        _styleMethods.AppendLine("            : global::System.Math.Min((int)ctx.Breakpoint, (int)global::Ravia.StyleBreakpointBucket.Xl);");
        _styleMethods.AppendLine("        if (!ctx.IsUnstyled && ctx.Target.IsValid && provider.HasTarget(ctx.Target))");
        _styleMethods.AppendLine("        {");
        _styleMethods.AppendLine("            for (int bp = 0; bp <= maxBp; bp++)");
        _styleMethods.AppendLine("            {");
        _styleMethods.AppendLine("                var bpBucket = (global::Ravia.StyleBreakpointBucket)bp;");
        _styleMethods.AppendLine("                var baseKey = new global::Ravia.StyleRuleLookupKey(ctx.Target, State: global::Ravia.StyleConditionBucket.Focus, Breakpoint: bpBucket);");
        _styleMethods.AppendLine("                if (provider.TryApplyRule(in baseKey, ref probe, ref impact))");
        _styleMethods.AppendLine("                {");
        _styleMethods.AppendLine("                    return true;");
        _styleMethods.AppendLine("                }");
        _styleMethods.AppendLine("                for (int i = 0; i < ctx.Scopes.Count; i++)");
        _styleMethods.AppendLine("                {");
        _styleMethods.AppendLine("                    var scopeKey = new global::Ravia.StyleRuleLookupKey(ctx.Target, Scope: ctx.Scopes[i], State: global::Ravia.StyleConditionBucket.Focus, Breakpoint: bpBucket);");
        _styleMethods.AppendLine("                    if (provider.TryApplyRule(in scopeKey, ref probe, ref impact))");
        _styleMethods.AppendLine("                    {");
        _styleMethods.AppendLine("                        return true;");
        _styleMethods.AppendLine("                    }");
        _styleMethods.AppendLine("                }");
        _styleMethods.AppendLine("                if (ctx.Variant.IsValid)");
        _styleMethods.AppendLine("                {");
        _styleMethods.AppendLine("                    var varKey = new global::Ravia.StyleRuleLookupKey(ctx.Target, Variant: ctx.Variant, State: global::Ravia.StyleConditionBucket.Focus, Breakpoint: bpBucket);");
        _styleMethods.AppendLine("                    if (provider.TryApplyRule(in varKey, ref probe, ref impact))");
        _styleMethods.AppendLine("                    {");
        _styleMethods.AppendLine("                        return true;");
        _styleMethods.AppendLine("                    }");
        _styleMethods.AppendLine("                    for (int i = 0; i < ctx.Scopes.Count; i++)");
        _styleMethods.AppendLine("                    {");
        _styleMethods.AppendLine("                        var svKey = new global::Ravia.StyleRuleLookupKey(ctx.Target, Scope: ctx.Scopes[i], Variant: ctx.Variant, State: global::Ravia.StyleConditionBucket.Focus, Breakpoint: bpBucket);");
        _styleMethods.AppendLine("                        if (provider.TryApplyRule(in svKey, ref probe, ref impact))");
        _styleMethods.AppendLine("                        {");
        _styleMethods.AppendLine("                            return true;");
        _styleMethods.AppendLine("                        }");
        _styleMethods.AppendLine("                    }");
        _styleMethods.AppendLine("                }");
        _styleMethods.AppendLine("            }");
        _styleMethods.AppendLine("        }");
        _styleMethods.AppendLine("        if (cls.IsValid && provider.HasPublicClass(cls))");
        _styleMethods.AppendLine("        {");
        _styleMethods.AppendLine("            for (int bp = 0; bp <= maxBp; bp++)");
        _styleMethods.AppendLine("            {");
        _styleMethods.AppendLine("                if (provider.TryApplyPublicClass(cls, global::Ravia.StyleConditionBucket.Focus, (global::Ravia.StyleBreakpointBucket)bp, ref probe, ref impact))");
        _styleMethods.AppendLine("                {");
        _styleMethods.AppendLine("                    return true;");
        _styleMethods.AppendLine("                }");
        _styleMethods.AppendLine("            }");
        _styleMethods.AppendLine("        }");
        _styleMethods.AppendLine("        return false;");
        _styleMethods.AppendLine("    }");
        _styleMethods.AppendLine();
        _styleMethods.AppendLine("    private static bool __HasActiveStyleFocus(");
        _styleMethods.AppendLine("        in global::Ravia.ComponentStyleContext ctx,");
        _styleMethods.AppendLine("        scoped global::System.ReadOnlySpan<global::Ravia.StyleClassId> classes)");
        _styleMethods.AppendLine("    {");
        _styleMethods.AppendLine("        if (__HasActiveStyleFocus(in ctx, global::Ravia.StyleClassId.None))");
        _styleMethods.AppendLine("        {");
        _styleMethods.AppendLine("            return true;");
        _styleMethods.AppendLine("        }");
        _styleMethods.AppendLine("        global::Ravia.IStyleProvider? provider = ctx.Provider;");
        _styleMethods.AppendLine("        if (provider is null)");
        _styleMethods.AppendLine("        {");
        _styleMethods.AppendLine("            return false;");
        _styleMethods.AppendLine("        }");
        _styleMethods.AppendLine("        global::Ravia.StyleOverride probe = default;");
        _styleMethods.AppendLine("        global::Ravia.StyleImpact impact = default;");
        _styleMethods.AppendLine("        int maxBp = ctx.Breakpoint == global::Ravia.StyleBreakpointBucket.None");
        _styleMethods.AppendLine("            ? 0");
        _styleMethods.AppendLine("            : global::System.Math.Min((int)ctx.Breakpoint, (int)global::Ravia.StyleBreakpointBucket.Xl);");
        _styleMethods.AppendLine("        for (int i = 0; i < classes.Length; i++)");
        _styleMethods.AppendLine("        {");
        _styleMethods.AppendLine("            global::Ravia.StyleClassId cls = classes[i];");
        _styleMethods.AppendLine("            if (!cls.IsValid || !provider.HasPublicClass(cls)) continue;");
        _styleMethods.AppendLine("            for (int bp = 0; bp <= maxBp; bp++)");
        _styleMethods.AppendLine("            {");
        _styleMethods.AppendLine("                if (provider.TryApplyPublicClass(cls, global::Ravia.StyleConditionBucket.Focus, (global::Ravia.StyleBreakpointBucket)bp, ref probe, ref impact))");
        _styleMethods.AppendLine("                {");
        _styleMethods.AppendLine("                    return true;");
        _styleMethods.AppendLine("                }");
        _styleMethods.AppendLine("            }");
        _styleMethods.AppendLine("        }");
        _styleMethods.AppendLine("        return false;");
        _styleMethods.AppendLine("    }");
    }

    private void EnsurePublicClassDynStyleHelper()
    {
        if (_emittedPublicClassDynHelper)
        {
            return;
        }

        _emittedPublicClassDynHelper = true;
        _styleMethods.AppendLine("    private readonly struct __PcEmptyLocalBuckets : global::Ravia.ILocalStyleBuckets");
        _styleMethods.AppendLine("    {");
        _styleMethods.AppendLine("        public void ApplyLocalBucket(global::Ravia.StyleConditionBucket condition, global::Ravia.StyleBreakpointBucket breakpoint, ref global::Ravia.StyleOverride target) { }");
        _styleMethods.AppendLine("    }");
        _styleMethods.AppendLine();

        EmitDynStyleHelperPair("global::Ravia.StyleClassId publicClasses");
        _styleMethods.AppendLine();
        EmitDynStyleHelperPair("scoped global::System.ReadOnlySpan<global::Ravia.StyleClassId> publicClasses");
    }

    private void EmitDynStyleHelperPair(string publicClassParam)
    {
        // StyleOverride overload: Base+Responsive -> dynStyle -> active states (Hover/Focus/Active/Disabled).
        _styleMethods.AppendLine("    private static global::Ravia.Style __ResolvePublicClassWithDyn<TLocal>(");
        _styleMethods.AppendLine("        scoped ref global::Ravia.FrameBuilder b,");
        _styleMethods.AppendLine("        in global::Ravia.ComponentStyleContext ctx,");
        _styleMethods.AppendLine("        in global::Ravia.Style baseStyle,");
        _styleMethods.AppendLine("        ref TLocal localBuckets,");
        _styleMethods.Append("        ").Append(publicClassParam).AppendLine(",");
        _styleMethods.AppendLine("        in global::Ravia.StyleOverride dynStyle,");
        _styleMethods.AppendLine("        bool hasMotion,");
        _styleMethods.AppendLine("        out global::Ravia.StyleOverride resolved)");
        _styleMethods.AppendLine("        where TLocal : struct, global::Ravia.ILocalStyleBuckets");
        _styleMethods.AppendLine("    {");
        _styleMethods.AppendLine("        var baseCtx = new global::Ravia.ComponentStyleContext(ctx.Provider, ctx.Target, ctx.Variant, ctx.IsUnstyled, global::Ravia.StyleConditionFlags.None, ctx.Breakpoint, in ctx.Scopes, ctx.IsRtl);");
        _styleMethods.AppendLine("        global::Ravia.StyleOverride acc = baseCtx.ResolveRoot(global::Ravia.StyleOverride.None, ref localBuckets, publicClasses, out _);");
        _styleMethods.AppendLine("        acc = global::Ravia.StyleOverride.Merge(in acc, in dynStyle);");
        _styleMethods.AppendLine("        if (ctx.ActiveConditions != global::Ravia.StyleConditionFlags.None)");
        _styleMethods.AppendLine("        {");
        _styleMethods.AppendLine("            acc = ctx.ResolveActiveStates(in acc, ref localBuckets, publicClasses, out _);");
        _styleMethods.AppendLine("        }");
        _styleMethods.AppendLine("        resolved = acc;");
        _styleMethods.AppendLine("        return hasMotion ? resolved.Apply(in baseStyle) : b.BuildStyle(in baseStyle, in resolved);");
        _styleMethods.AppendLine("    }");
        _styleMethods.AppendLine();

        // Ravia.Style overload: Base+Responsive side channels preserved -> dynStyle replaces Style -> active states override Style and side channels.
        _styleMethods.AppendLine("    private static global::Ravia.Style __ResolvePublicClassWithDyn<TLocal>(");
        _styleMethods.AppendLine("        scoped ref global::Ravia.FrameBuilder b,");
        _styleMethods.AppendLine("        in global::Ravia.ComponentStyleContext ctx,");
        _styleMethods.AppendLine("        in global::Ravia.Style baseStyle,");
        _styleMethods.AppendLine("        ref TLocal localBuckets,");
        _styleMethods.Append("        ").Append(publicClassParam).AppendLine(",");
        _styleMethods.AppendLine("        in global::Ravia.Style dynStyle,");
        _styleMethods.AppendLine("        bool hasMotion,");
        _styleMethods.AppendLine("        out global::Ravia.StyleOverride resolved)");
        _styleMethods.AppendLine("        where TLocal : struct, global::Ravia.ILocalStyleBuckets");
        _styleMethods.AppendLine("    {");
        _styleMethods.AppendLine("        _ = baseStyle;");
        _styleMethods.AppendLine("        var baseCtx = new global::Ravia.ComponentStyleContext(ctx.Provider, ctx.Target, ctx.Variant, ctx.IsUnstyled, global::Ravia.StyleConditionFlags.None, ctx.Breakpoint, in ctx.Scopes, ctx.IsRtl);");
        _styleMethods.AppendLine("        global::Ravia.StyleOverride baseAcc = baseCtx.ResolveRoot(global::Ravia.StyleOverride.None, ref localBuckets, publicClasses, out _);");
        _styleMethods.AppendLine("        global::Ravia.Style result = dynStyle;");
        _styleMethods.AppendLine("        if (ctx.ActiveConditions != global::Ravia.StyleConditionFlags.None)");
        _styleMethods.AppendLine("        {");
        _styleMethods.AppendLine("            global::Ravia.StyleOverride stateAcc = ctx.ResolveActiveStates(global::Ravia.StyleOverride.None, ref localBuckets, publicClasses, out _);");
        _styleMethods.AppendLine("            stateAcc.ApplyTo(ref result);");
        _styleMethods.AppendLine("            resolved = global::Ravia.StyleOverride.Merge(in baseAcc, in stateAcc);");
        _styleMethods.AppendLine("        }");
        _styleMethods.AppendLine("        else");
        _styleMethods.AppendLine("        {");
        _styleMethods.AppendLine("            resolved = baseAcc;");
        _styleMethods.AppendLine("        }");
        _styleMethods.AppendLine("        if (!hasMotion && resolved.HasVisualEffect)");
        _styleMethods.AppendLine("        {");
        _styleMethods.AppendLine("            global::Ravia.VisualEffect fx = global::Ravia.VisualEffect.Identity;");
        _styleMethods.AppendLine("            resolved.ApplyVisualEffectTo(ref fx);");
        _styleMethods.AppendLine("            b.AttachVisualEffect(ref result, in fx);");
        _styleMethods.AppendLine("        }");
        _styleMethods.AppendLine("        return result;");
        _styleMethods.AppendLine("    }");
    }

    private void EnsurePublicClassDynGradientHelper()
    {
        if (_emittedPublicClassDynGradHelper)
        {
            return;
        }

        _emittedPublicClassDynGradHelper = true;
        _styleMethods.AppendLine("    private static void __ApplyDynGradient(");
        _styleMethods.AppendLine("        in global::Ravia.StyleOverride dyn,");
        _styleMethods.AppendLine("        ref byte gk, ref float ga,");
        _styleMethods.AppendLine("        ref global::Ravia.ColorToken gf, ref global::Ravia.ColorToken gv, ref global::Ravia.ColorToken gt,");
        _styleMethods.AppendLine("        ref bool hasGf, ref bool hasGv, ref bool hasGt,");
        _styleMethods.AppendLine("        ref float gfp, ref float gvp, ref float gtp, ref bool gClr)");
        _styleMethods.AppendLine("    {");
        _styleMethods.AppendLine("        if (!dyn.HasGradient) return;");
        _styleMethods.AppendLine("        if (dyn.GradientCleared) { gClr = true; gk = 0; return; }");
        _styleMethods.AppendLine("        if (!dyn.Gradient.IsActive) return;");
        _styleMethods.AppendLine("        global::Ravia.GradientSpec g = dyn.Gradient;");
        _styleMethods.AppendLine("        gClr = false;");
        _styleMethods.AppendLine("        gk = (byte)g.Kind;");
        _styleMethods.AppendLine("        ga = g.Param0 * (180f / global::System.MathF.PI);");
        _styleMethods.AppendLine("        gf = g.Stop0; hasGf = true; gfp = g.Stop0PosU16 / 65535f;");
        _styleMethods.AppendLine("        if (g.StopCount == 3) { gv = g.Stop1; hasGv = true; gvp = g.Stop1PosU16 / 65535f; gt = g.Stop2; hasGt = true; gtp = g.Stop2PosU16 / 65535f; }");
        _styleMethods.AppendLine("        else { hasGv = false; gt = g.Stop1; hasGt = true; gtp = g.Stop1PosU16 / 65535f; }");
        _styleMethods.AppendLine("    }");
        _styleMethods.AppendLine();
        _styleMethods.AppendLine("    private static void __ApplyDynGradient(");
        _styleMethods.AppendLine("        in global::Ravia.Style dyn,");
        _styleMethods.AppendLine("        ref byte gk, ref float ga,");
        _styleMethods.AppendLine("        ref global::Ravia.ColorToken gf, ref global::Ravia.ColorToken gv, ref global::Ravia.ColorToken gt,");
        _styleMethods.AppendLine("        ref bool hasGf, ref bool hasGv, ref bool hasGt,");
        _styleMethods.AppendLine("        ref float gfp, ref float gvp, ref float gtp, ref bool gClr) { _ = dyn; }");
    }

    private void EmitPublicClassSplitGradientIfNeeded(
        int styleId,
        ParsedClassAttribute parsedClass,
        string keyArg,
        string nodeVar,
        bool hasDynamicStyle,
        int indent)
    {
        if (!parsedClass.HasSplitLocalGradient)
        {
            return;
        }

        string id = styleId.ToString(CultureInfo.InvariantCulture);
        string resolvedVar = "__pcResolved" + id;
        string gkVar = "__pcgk" + id;
        string gaVar = "__pcga" + id;
        string gfVar = "__pcgf" + id;
        string gvVar = "__pcgv" + id;
        string gtVar = "__pcgt" + id;
        string hasGfVar = "__pchasGf" + id;
        string hasGvVar = "__pchasGv" + id;
        string hasGtVar = "__pchasGt" + id;
        string gfpVar = "__pcgfp" + id;
        string gvpVar = "__pcgvp" + id;
        string gtpVar = "__pcgtp" + id;
        string gClrVar = "__pcgClr" + id;
        string gSpecVar = "__pcgSpec" + id;

        // Reconstruct deterministic hoisted condition variable names created in EmitPublicClassStyleResolution.
        var condVars = new string?[parsedClass.Segments.Count];
        if (!parsedClass.IsMultiSegment && parsedClass.IsConditional)
        {
            condVars[0] = "__c" + id;
        }
        else if (parsedClass.IsMultiSegment)
        {
            for (int i = 0; i < parsedClass.Segments.Count; i++)
            {
                if (parsedClass.Segments[i].IsConditional)
                {
                    condVars[i] = $"__c{id}_{i.ToString(CultureInfo.InvariantCulture)}";
                }
            }
        }

        AppendIndent(indent);
        _renderBody.Append("byte ").Append(gkVar).AppendLine(" = 0;");
        AppendIndent(indent);
        _renderBody.Append("float ").Append(gaVar).AppendLine(" = 90f;");
        AppendIndent(indent);
        _renderBody.Append("global::Ravia.ColorToken ").Append(gfVar).Append(" = default, ").Append(gvVar).Append(" = default, ").Append(gtVar).AppendLine(" = default;");
        AppendIndent(indent);
        _renderBody.Append("bool ").Append(hasGfVar).Append(" = false, ").Append(hasGvVar).Append(" = false, ").Append(hasGtVar).Append(" = false, ").Append(gClrVar).AppendLine(" = false;");
        AppendIndent(indent);
        _renderBody.Append("float ").Append(gfpVar).Append(" = 0f, ").Append(gvpVar).Append(" = 0.5f, ").Append(gtpVar).AppendLine(" = 1f;");

        // Seed from resolved public-class gradient if active so local split utilities (e.g. hover:to-*) compose on top.
        AppendIndent(indent);
        _renderBody.Append("if (").Append(resolvedVar).Append(".HasGradient && !").Append(resolvedVar).Append(".GradientCleared && ").Append(resolvedVar).AppendLine(".Gradient.IsActive)");
        AppendIndent(indent);
        _renderBody.AppendLine("{");
        string seedVar = "__pcSeedG" + id;
        AppendIndent(indent + 4);
        _renderBody.Append("global::Ravia.GradientSpec ").Append(seedVar).Append(" = ").Append(resolvedVar).AppendLine(".Gradient;");
        AppendIndent(indent + 4);
        _renderBody.Append(gkVar).Append(" = (byte)").Append(seedVar).Append(".Kind; ")
            .Append(gaVar).Append(" = ").Append(seedVar).AppendLine(".Param0 * (180f / global::System.MathF.PI);");
        AppendIndent(indent + 4);
        _renderBody.Append(gfVar).Append(" = ").Append(seedVar).Append(".Stop0; ").Append(hasGfVar).Append(" = true; ")
            .Append(gfpVar).Append(" = ").Append(seedVar).AppendLine(".Stop0PosU16 / 65535f;");
        AppendIndent(indent + 4);
        _renderBody.Append("if (").Append(seedVar).Append(".StopCount == 3) { ")
            .Append(gvVar).Append(" = ").Append(seedVar).Append(".Stop1; ").Append(hasGvVar).Append(" = true; ")
            .Append(gvpVar).Append(" = ").Append(seedVar).Append(".Stop1PosU16 / 65535f; ")
            .Append(gtVar).Append(" = ").Append(seedVar).Append(".Stop2; ").Append(hasGtVar).Append(" = true; ")
            .Append(gtpVar).Append(" = ").Append(seedVar).AppendLine(".Stop2PosU16 / 65535f; }");
        AppendIndent(indent + 4);
        _renderBody.Append("else { ")
            .Append(gtVar).Append(" = ").Append(seedVar).Append(".Stop1; ").Append(hasGtVar).Append(" = true; ")
            .Append(gtpVar).Append(" = ").Append(seedVar).AppendLine(".Stop1PosU16 / 65535f; }");
        AppendIndent(indent);
        _renderBody.AppendLine("}");

        // 1. Base local segments
        for (int i = 0; i < parsedClass.Segments.Count; i++)
        {
            ClassSegment seg = parsedClass.Segments[i];
            if (!seg.IsConditional)
            {
                if (seg.Primary.Base.HasAnyGradient)
                {
                    EmitGradientOnlyDeltaAssignments(seg.Primary.Base, gkVar, gaVar, gfVar, gvVar, gtVar, hasGfVar, hasGvVar, hasGtVar, gfpVar, gvpVar, gtpVar, gClrVar, indent);
                }
            }
            else
            {
                EmitConditionalGradientDelta(seg.Primary.Base, seg.FalseBranch?.Base, condVars[i]!, gkVar, gaVar, gfVar, gvVar, gtVar, hasGfVar, hasGvVar, hasGtVar, gfpVar, gvpVar, gtpVar, gClrVar, indent);
            }
        }

        // 2. Responsive base deltas (sm -> md -> lg -> xl)
        for (int bIdx = 0; bIdx < OrderedBreakpoints.Length; bIdx++)
        {
            (TailwindBreakpoint bp, string bpEnum) = OrderedBreakpoints[bIdx];
            bool anyBp = false;
            for (int i = 0; i < parsedClass.Segments.Count; i++)
            {
                if ((parsedClass.Segments[i].Primary.GetBreakpoint(bp)?.Base.HasAnyGradient ?? false) ||
                    (parsedClass.Segments[i].FalseBranch?.GetBreakpoint(bp)?.Base.HasAnyGradient ?? false))
                {
                    anyBp = true;
                    break;
                }
            }

            if (!anyBp) continue;
            AppendIndent(indent);
            _renderBody.Append("if (b.IsBreakpointActive(global::Ravia.ResponsiveBreakpoints.").Append(bpEnum).AppendLine("))");
            AppendIndent(indent);
            _renderBody.AppendLine("{");
            for (int i = 0; i < parsedClass.Segments.Count; i++)
            {
                ClassSegment seg = parsedClass.Segments[i];
                StyleDelta? td = seg.Primary.GetBreakpoint(bp)?.Base;
                StyleDelta? fd = seg.FalseBranch?.GetBreakpoint(bp)?.Base;
                if (!seg.IsConditional)
                {
                    if (td is { HasAnyGradient: true })
                    {
                        EmitGradientOnlyDeltaAssignments(td, gkVar, gaVar, gfVar, gvVar, gtVar, hasGfVar, hasGvVar, hasGtVar, gfpVar, gvpVar, gtpVar, gClrVar, indent + 4);
                    }
                }
                else
                {
                    EmitConditionalGradientDelta(td, fd, condVars[i]!, gkVar, gaVar, gfVar, gvVar, gtVar, hasGfVar, hasGvVar, hasGtVar, gfpVar, gvpVar, gtpVar, gClrVar, indent + 4);
                }
            }

            AppendIndent(indent);
            _renderBody.AppendLine("}");
        }

        // 3. Dynamic Style="@expr" gradient (if any) applies after Base+Responsive and before interactive states (R4).
        if (hasDynamicStyle)
        {
            EnsurePublicClassDynGradientHelper();
            AppendIndent(indent);
            _renderBody.Append("__ApplyDynGradient(in __pcDyn").Append(id)
                .Append(", ref ").Append(gkVar).Append(", ref ").Append(gaVar)
                .Append(", ref ").Append(gfVar).Append(", ref ").Append(gvVar).Append(", ref ").Append(gtVar)
                .Append(", ref ").Append(hasGfVar).Append(", ref ").Append(hasGvVar).Append(", ref ").Append(hasGtVar)
                .Append(", ref ").Append(gfpVar).Append(", ref ").Append(gvpVar).Append(", ref ").Append(gtpVar)
                .Append(", ref ").Append(gClrVar).AppendLine(");");
        }

        // 4. Interactive local gradient variants (hover -> focus -> active, unscoped then sm..xl)
        EmitInteractiveGradientPass("Hover", "IsHovered", parsedClass, condVars, keyArg, gkVar, gaVar, gfVar, gvVar, gtVar, hasGfVar, hasGvVar, hasGtVar, gfpVar, gvpVar, gtpVar, gClrVar, indent);
        EmitInteractiveGradientPass("Focus", "IsFocused", parsedClass, condVars, keyArg, gkVar, gaVar, gfVar, gvVar, gtVar, hasGfVar, hasGvVar, hasGtVar, gfpVar, gvpVar, gtpVar, gClrVar, indent);
        EmitInteractiveGradientPass("Active", "IsPressed", parsedClass, condVars, keyArg, gkVar, gaVar, gfVar, gvVar, gtVar, hasGfVar, hasGvVar, hasGtVar, gfpVar, gvpVar, gtpVar, gClrVar, indent);

        // 5. Materialize GradientSpec and attach ONLY the gradient channel (preserving CursorStyle & CustomAspectRatio).
        AppendIndent(indent);
        _renderBody.Append("global::Ravia.GradientSpec ").Append(gSpecVar).AppendLine(" = global::Ravia.GradientSpec.None;");
        AppendIndent(indent);
        _renderBody.Append("if (!").Append(gClrVar).Append(" && ").Append(gkVar).Append(" != 0 && (")
            .Append(hasGfVar).Append(" || ").Append(hasGvVar).Append(" || ").Append(hasGtVar).AppendLine("))");
        AppendIndent(indent);
        _renderBody.AppendLine("{");
        string gc0Var = "__pcgc0_" + id;
        string gc2Var = "__pcgc2_" + id;
        AppendIndent(indent + 4);
        _renderBody.Append("var ").Append(gc0Var).Append(" = ").Append(hasGfVar).Append(" ? ").Append(gfVar).AppendLine(" : global::Ravia.ColorToken.Transparent;");
        AppendIndent(indent + 4);
        _renderBody.Append("var ").Append(gc2Var).Append(" = ").Append(hasGtVar).Append(" ? ").Append(gtVar).AppendLine(" : global::Ravia.ColorToken.Transparent;");
        AppendIndent(indent + 4);
        _renderBody.Append("if (").Append(gkVar).Append(" == 1) { ")
            .Append(gSpecVar).Append(" = ").Append(hasGvVar)
            .Append(" ? global::Ravia.GradientSpec.Linear(").Append(gaVar).Append(", ").Append(gc0Var).Append(", ").Append(gvVar).Append(", ").Append(gc2Var).Append(", ").Append(gfpVar).Append(", ").Append(gvpVar).Append(", ").Append(gtpVar).Append(")")
            .Append(" : global::Ravia.GradientSpec.Linear(").Append(gaVar).Append(", ").Append(gc0Var).Append(", ").Append(gc2Var).Append(", ").Append(gfpVar).Append(", ").Append(gtpVar).AppendLine("); }");
        AppendIndent(indent + 4);
        _renderBody.Append("else if (").Append(gkVar).Append(" == 2) { ")
            .Append(gSpecVar).Append(" = ").Append(hasGvVar)
            .Append(" ? global::Ravia.GradientSpec.Radial(").Append(gc0Var).Append(", ").Append(gvVar).Append(", ").Append(gc2Var).Append(", 0.5f, 0.5f, 0f, 0f, ").Append(gfpVar).Append(", ").Append(gvpVar).Append(", ").Append(gtpVar).Append(")")
            .Append(" : global::Ravia.GradientSpec.Radial(").Append(gc0Var).Append(", ").Append(gc2Var).Append(", 0.5f, 0.5f, 0f, 0f, ").Append(gfpVar).Append(", ").Append(gtpVar).AppendLine("); }");
        AppendIndent(indent);
        _renderBody.AppendLine("}");

        AppendIndent(indent);
        _renderBody.Append("b.AttachNodeVisuals(").Append(nodeVar)
            .Append(", 0f, false, in ").Append(gSpecVar)
            .Append(", ").Append(gSpecVar).Append(".IsActive, ")
            .Append(gClrVar).AppendLine(", default, false);");
    }

    private void EmitInteractiveGradientPass(
        string stateName,
        string builderCheckMethod,
        ParsedClassAttribute parsedClass,
        string?[] condVars,
        string keyArg,
        string gkVar,
        string gaVar,
        string gfVar,
        string gvVar,
        string gtVar,
        string hasGfVar,
        string hasGvVar,
        string hasGtVar,
        string gfpVar,
        string gvpVar,
        string gtpVar,
        string gClrVar,
        int indent)
    {
        bool any = false;
        for (int i = 0; i < parsedClass.Segments.Count; i++)
        {
            ClassSegment seg = parsedClass.Segments[i];
            if (HasInteractiveGradient(seg.Primary, stateName) ||
                (seg.FalseBranch is not null && HasInteractiveGradient(seg.FalseBranch, stateName)))
            {
                any = true;
                break;
            }
        }

        if (!any) return;

        AppendIndent(indent);
        _renderBody.Append("if (b.").Append(builderCheckMethod).Append("(selfId.Value, ").Append(keyArg).AppendLine("))");
        AppendIndent(indent);
        _renderBody.AppendLine("{");
        int inner = indent + 4;

        for (int i = 0; i < parsedClass.Segments.Count; i++)
        {
            ClassSegment seg = parsedClass.Segments[i];
            StyleDelta td = GetStateDelta(seg.Primary, stateName);
            StyleDelta? fd = seg.FalseBranch is not null ? GetStateDelta(seg.FalseBranch, stateName) : null;
            if (!seg.IsConditional)
            {
                if (td.HasAnyGradient)
                {
                    EmitGradientOnlyDeltaAssignments(td, gkVar, gaVar, gfVar, gvVar, gtVar, hasGfVar, hasGvVar, hasGtVar, gfpVar, gvpVar, gtpVar, gClrVar, inner);
                }
            }
            else
            {
                EmitConditionalGradientDelta(td, fd, condVars[i]!, gkVar, gaVar, gfVar, gvVar, gtVar, hasGfVar, hasGvVar, hasGtVar, gfpVar, gvpVar, gtpVar, gClrVar, inner);
            }
        }

        for (int bIdx = 0; bIdx < OrderedBreakpoints.Length; bIdx++)
        {
            (TailwindBreakpoint bp, string bpEnum) = OrderedBreakpoints[bIdx];
            bool anyBp = false;
            for (int i = 0; i < parsedClass.Segments.Count; i++)
            {
                ResponsiveBucket? tb = parsedClass.Segments[i].Primary.GetBreakpoint(bp);
                ResponsiveBucket? fb = parsedClass.Segments[i].FalseBranch?.GetBreakpoint(bp);
                if ((tb is not null && GetBucketStateDelta(tb, stateName).HasAnyGradient) ||
                    (fb is not null && GetBucketStateDelta(fb, stateName).HasAnyGradient))
                {
                    anyBp = true;
                    break;
                }
            }

            if (!anyBp) continue;
            AppendIndent(inner);
            _renderBody.Append("if (b.IsBreakpointActive(global::Ravia.ResponsiveBreakpoints.").Append(bpEnum).AppendLine("))");
            AppendIndent(inner);
            _renderBody.AppendLine("{");
            for (int i = 0; i < parsedClass.Segments.Count; i++)
            {
                ClassSegment seg = parsedClass.Segments[i];
                StyleDelta? td = seg.Primary.GetBreakpoint(bp) is { } tb ? GetBucketStateDelta(tb, stateName) : null;
                StyleDelta? fd = seg.FalseBranch?.GetBreakpoint(bp) is { } fb ? GetBucketStateDelta(fb, stateName) : null;
                if (!seg.IsConditional)
                {
                    if (td is { HasAnyGradient: true })
                    {
                        EmitGradientOnlyDeltaAssignments(td, gkVar, gaVar, gfVar, gvVar, gtVar, hasGfVar, hasGvVar, hasGtVar, gfpVar, gvpVar, gtpVar, gClrVar, inner + 4);
                    }
                }
                else
                {
                    EmitConditionalGradientDelta(td, fd, condVars[i]!, gkVar, gaVar, gfVar, gvVar, gtVar, hasGfVar, hasGvVar, hasGtVar, gfpVar, gvpVar, gtpVar, gClrVar, inner + 4);
                }
            }

            AppendIndent(inner);
            _renderBody.AppendLine("}");
        }

        AppendIndent(indent);
        _renderBody.AppendLine("}");
    }

    private static bool HasInteractiveGradient(CompiledStyleSpec spec, string stateName)
    {
        if (GetStateDelta(spec, stateName).HasAnyGradient) return true;
        for (int bIdx = 0; bIdx < OrderedBreakpoints.Length; bIdx++)
        {
            if (spec.GetBreakpoint(OrderedBreakpoints[bIdx].Breakpoint) is { } bucket &&
                GetBucketStateDelta(bucket, stateName).HasAnyGradient)
            {
                return true;
            }
        }

        return false;
    }

    private void EmitConditionalGradientDelta(
        StyleDelta? trueDelta,
        StyleDelta? falseDelta,
        string condVar,
        string gkVar,
        string gaVar,
        string gfVar,
        string gvVar,
        string gtVar,
        string hasGfVar,
        string hasGvVar,
        string hasGtVar,
        string gfpVar,
        string gvpVar,
        string gtpVar,
        string gClrVar,
        int indent)
    {
        bool hasTrue = trueDelta is { HasAnyGradient: true };
        bool hasFalse = falseDelta is { HasAnyGradient: true };
        if (!hasTrue && !hasFalse) return;

        if (hasTrue)
        {
            AppendIndent(indent);
            _renderBody.Append("if (").Append(condVar).AppendLine(")");
            AppendIndent(indent);
            _renderBody.AppendLine("{");
            EmitGradientOnlyDeltaAssignments(trueDelta!, gkVar, gaVar, gfVar, gvVar, gtVar, hasGfVar, hasGvVar, hasGtVar, gfpVar, gvpVar, gtpVar, gClrVar, indent + 4);
            AppendIndent(indent);
            _renderBody.AppendLine("}");
        }

        if (hasFalse)
        {
            AppendIndent(indent);
            _renderBody.Append(hasTrue ? "else" : $"if (!{condVar})").AppendLine();
            AppendIndent(indent);
            _renderBody.AppendLine("{");
            EmitGradientOnlyDeltaAssignments(falseDelta!, gkVar, gaVar, gfVar, gvVar, gtVar, hasGfVar, hasGvVar, hasGtVar, gfpVar, gvpVar, gtpVar, gClrVar, indent + 4);
            AppendIndent(indent);
            _renderBody.AppendLine("}");
        }
    }

    private void EmitGradientOnlyDeltaAssignments(
        StyleDelta d,
        string gkVar,
        string gaVar,
        string gfVar,
        string gvVar,
        string gtVar,
        string hasGfVar,
        string hasGvVar,
        string hasGtVar,
        string gfpVar,
        string gvpVar,
        string gtpVar,
        string gClrVar,
        int indent)
    {
        if (d.GradientCleared)
        {
            AppendIndent(indent);
            _renderBody.Append(gClrVar).Append(" = true; ").Append(gkVar).AppendLine(" = 0;");
        }
        else if (d.GradientKind.HasValue && d.GradientKind.Value != 0)
        {
            AppendIndent(indent);
            _renderBody.Append(gkVar).Append(" = ").Append(d.GradientKind.Value.ToString(CultureInfo.InvariantCulture))
                .Append("; ").Append(gClrVar).AppendLine(" = false;");
            if (d.GradientAngleDeg.HasValue)
            {
                AppendIndent(indent);
                _renderBody.Append(gaVar).Append(" = ").Append(StyleCodeEmitter.FormatFloat(d.GradientAngleDeg.Value)).AppendLine(";");
            }
        }

        if (d.GradientFrom.HasValue)
        {
            AppendIndent(indent);
            _renderBody.Append(gfVar).Append(" = ");
            StyleCodeEmitter.AppendColorToken(_renderBody, d.GradientFrom.Value);
            _renderBody.Append("; ").Append(hasGfVar).AppendLine(" = true;");
        }

        if (d.GradientVia.HasValue)
        {
            AppendIndent(indent);
            _renderBody.Append(gvVar).Append(" = ");
            StyleCodeEmitter.AppendColorToken(_renderBody, d.GradientVia.Value);
            _renderBody.Append("; ").Append(hasGvVar).AppendLine(" = true;");
        }

        if (d.GradientTo.HasValue)
        {
            AppendIndent(indent);
            _renderBody.Append(gtVar).Append(" = ");
            StyleCodeEmitter.AppendColorToken(_renderBody, d.GradientTo.Value);
            _renderBody.Append("; ").Append(hasGtVar).AppendLine(" = true;");
        }

        if (d.GradientFromPos.HasValue)
        {
            AppendIndent(indent);
            _renderBody.Append(gfpVar).Append(" = ").Append(StyleCodeEmitter.FormatFloat(d.GradientFromPos.Value)).AppendLine(";");
        }

        if (d.GradientViaPos.HasValue)
        {
            AppendIndent(indent);
            _renderBody.Append(gvpVar).Append(" = ").Append(StyleCodeEmitter.FormatFloat(d.GradientViaPos.Value)).AppendLine(";");
        }

        if (d.GradientToPos.HasValue)
        {
            AppendIndent(indent);
            _renderBody.Append(gtpVar).Append(" = ").Append(StyleCodeEmitter.FormatFloat(d.GradientToPos.Value)).AppendLine(";");
        }
    }
}
