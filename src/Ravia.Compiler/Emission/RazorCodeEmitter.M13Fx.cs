using System.Globalization;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private bool _emittedDynamicFxHelpers;

    private void EnsureDynamicFxHelpersEmitted()
    {
        if (_emittedDynamicFxHelpers)
        {
            return;
        }

        _emittedDynamicFxHelpers = true;
        _styleMethods.AppendLine("    private static void __RaviaApplyDynamicFx(scoped ref global::Ravia.FrameBuilder b, uint nodeIndex, in global::Ravia.StyleOverride o)");
        _styleMethods.AppendLine("    {");
        _styleMethods.AppendLine("        if (nodeIndex == global::Ravia.ElementNode.NoneIndex) return;");
        _styleMethods.AppendLine("        if ((o.Effects.Mask & global::Ravia.NodeEffectPatchMask.ClearBackdrop) != 0 &&");
        _styleMethods.AppendLine("            (o.FxPatch.Mask & global::Ravia.NodeFxPatchMask.BackdropGlass) == 0)");
        _styleMethods.AppendLine("        {");
        _styleMethods.AppendLine("            var clr = new global::Ravia.NodeFxPatch(global::Ravia.NodeFxPatchMask.ClearBackdropGlass);");
        _styleMethods.AppendLine("            b.ApplyNodeFxPatch(nodeIndex, in clr);");
        _styleMethods.AppendLine("        }");
        _styleMethods.AppendLine("        if (o.HasFxPatch) b.ApplyStyleOverrideFx(nodeIndex, in o);");
        _styleMethods.AppendLine("    }");
        _styleMethods.AppendLine("    private static void __RaviaApplyDynamicFx(scoped ref global::Ravia.FrameBuilder _, uint __, in global::Ravia.Style ___) { }");
    }

    private void EmitNodeFxAttachmentIfNeeded(
        int styleId,
        ParsedClassAttribute parsedClass,
        string? dynamicStyleExpr,
        string keyArg,
        string? nodeVar,
        int indent)
    {
        if (nodeVar is null || (!parsedClass.HasAnyNodeFx && dynamicStyleExpr is null))
        {
            return;
        }

        if (!parsedClass.HasAnyNodeFx)
        {
            EnsureDynamicFxHelpersEmitted();
            AppendIndent(indent);
            _renderBody.Append("__RaviaApplyDynamicFx(ref b, ")
                .Append(nodeVar).Append(", ").Append(dynamicStyleExpr).AppendLine(");");
            return;
        }

        string id = styleId.ToString(CultureInfo.InvariantCulture);

        // Fast path: single static segment with no responsive/interactive variants.
        if (!parsedClass.HasConditionals &&
            !parsedClass.IsMultiSegment &&
            !parsedClass.HasAnyResponsive &&
            !parsedClass.HasAnyInteractiveVariant)
        {
            string methodName = "FxPatch_N" + id;
            StyleCodeEmitter.EmitNodeFxPatchMethod(_styleMethods, methodName, parsedClass.Primary.Base);
            string pVar = "__m13fx" + id;
            AppendIndent(indent);
            _renderBody.Append("global::Ravia.NodeFxPatch ").Append(pVar)
                .Append(" = ").Append(methodName).AppendLine("();");
            AppendIndent(indent);
            _renderBody.Append("b.ApplyNodeFxPatch(").Append(nodeVar)
                .Append(", in ").Append(pVar).AppendLine(");");

            if (dynamicStyleExpr is not null)
            {
                EnsureDynamicFxHelpersEmitted();
                AppendIndent(indent);
                _renderBody.Append("__RaviaApplyDynamicFx(ref b, ")
                    .Append(nodeVar).Append(", ").Append(dynamicStyleExpr).AppendLine(");");
            }

            return;
        }

        // General path: compose Class segments + responsive + dynamic Style + interactive variants in exact CSS cascade order.
        bool anyGlass = false, anyInner = false, anyGrain = false, anyShimmer = false, anyRingGlow = false;
        foreach (CompiledStyleSpec spec in parsedClass.AllSpecs())
        {
            foreach (StyleDelta delta in spec.AllDeltas())
            {
                if (delta.HasAnyBackdropGlass) anyGlass = true;
                if (delta.HasAnyInnerShadow) anyInner = true;
                if (delta.GrainIntensity.HasValue || delta.GrainCleared) anyGrain = true;
                if (delta.HasAnyShimmer) anyShimmer = true;
                if (delta.HasAnyRingGlow) anyRingGlow = true;
            }
        }

        string maskVar = "__fxM" + id;
        string gkVar = "__fxGk" + id, gfVar = "__fxGf" + id;
        string gp0 = "__fxG0" + id, gp1 = "__fxG1" + id, gp2 = "__fxG2" + id, gp3 = "__fxG3" + id;
        string inOx = "__fxIx" + id, inOy = "__fxIy" + id, inBl = "__fxIb" + id, inSp = "__fxIs" + id, inCol = "__fxIc" + id;
        string grVar = "__fxGr" + id;
        string shSp = "__fxSs" + id, shAn = "__fxSa" + id, shCol = "__fxSc" + id;
        string rgRad = "__fxRr" + id, rgInt = "__fxRi" + id, rgCol = "__fxRc" + id;

        AppendIndent(indent);
        _renderBody.Append("global::Ravia.NodeFxPatchMask ").Append(maskVar).AppendLine(" = global::Ravia.NodeFxPatchMask.None;");
        if (anyGlass)
        {
            AppendIndent(indent);
            _renderBody.Append("global::Ravia.GpuFxKind ").Append(gkVar).Append(" = global::Ravia.GpuFxKind.None; ")
                .Append("global::Ravia.GpuFxFlags ").Append(gfVar).AppendLine(" = global::Ravia.GpuFxFlags.None;");
            AppendIndent(indent);
            _renderBody.Append("float ").Append(gp0).Append(" = 0f, ").Append(gp1).Append(" = 0f, ")
                .Append(gp2).Append(" = 0f, ").Append(gp3).AppendLine(" = 0f;");
        }

        if (anyInner)
        {
            AppendIndent(indent);
            _renderBody.Append("float ").Append(inOx).Append(" = 0f, ").Append(inOy).Append(" = 2f, ")
                .Append(inBl).Append(" = 6f, ").Append(inSp).AppendLine(" = 0f;");
            AppendIndent(indent);
            _renderBody.Append("global::Ravia.ColorToken ").Append(inCol)
                .AppendLine(" = global::Ravia.ColorToken.FromTheme(global::Ravia.ThemeColorId.Shadow);");
        }

        if (anyGrain)
        {
            AppendIndent(indent);
            _renderBody.Append("float ").Append(grVar).AppendLine(" = 0f;");
        }

        if (anyShimmer)
        {
            AppendIndent(indent);
            _renderBody.Append("float ").Append(shSp).Append(" = 1f, ").Append(shAn).Append(" = ")
                .Append(StyleCodeEmitter.FormatFloat(TailwindParser.DefaultShimmerAngleRad)).AppendLine(";");
            AppendIndent(indent);
            _renderBody.Append("global::Ravia.ColorToken ").Append(shCol)
                .Append(" = global::Ravia.ColorToken.FromHexRgba(0x")
                .Append(TailwindParser.DefaultShimmerColorRgba8.ToString("X8", CultureInfo.InvariantCulture)).AppendLine("u);");
        }

        if (anyRingGlow)
        {
            AppendIndent(indent);
            _renderBody.Append("float ").Append(rgRad).Append(" = 8f, ").Append(rgInt).AppendLine(" = 1f;");
            AppendIndent(indent);
            _renderBody.Append("global::Ravia.ColorToken ").Append(rgCol)
                .AppendLine(" = global::Ravia.ColorToken.FromTheme(global::Ravia.ThemeColorId.FocusRing);");
        }

        string?[] condVars = new string?[parsedClass.Segments.Count];
        for (int i = 0; i < parsedClass.Segments.Count; i++)
        {
            if (parsedClass.Segments[i].IsConditional)
            {
                condVars[i] = parsedClass.IsMultiSegment
                    ? $"__c{id}_{i.ToString(CultureInfo.InvariantCulture)}"
                    : $"__c{id}";
            }
        }

        var v = new FxEmitVars(maskVar, anyGlass, gkVar, gfVar, gp0, gp1, gp2, gp3, anyInner, inOx, inOy, inBl, inSp, inCol, anyGrain, grVar, anyShimmer, shSp, shAn, shCol, anyRingGlow, rgRad, rgInt, rgCol);

        // 1. Base segments
        for (int i = 0; i < parsedClass.Segments.Count; i++)
        {
            ClassSegment seg = parsedClass.Segments[i];
            if (!seg.IsConditional)
            {
                EmitFxDeltaAssignments(seg.Primary.Base, in v, indent);
            }
            else
            {
                EmitConditionalFxDelta(seg.Primary.Base, seg.FalseBranch!.Base, condVars[i]!, in v, indent);
            }
        }

        // 2. Responsive base deltas (sm -> md -> lg -> xl)
        for (int bIdx = 0; bIdx < OrderedBreakpoints.Length; bIdx++)
        {
            (TailwindBreakpoint bp, string bpEnum) = OrderedBreakpoints[bIdx];
            bool anyBp = false;
            for (int i = 0; i < parsedClass.Segments.Count; i++)
            {
                if ((parsedClass.Segments[i].Primary.GetBreakpoint(bp)?.Base.HasAnyNodeFx ?? false) ||
                    (parsedClass.Segments[i].FalseBranch?.GetBreakpoint(bp)?.Base.HasAnyNodeFx ?? false))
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
                    if (td is { HasAnyNodeFx: true }) EmitFxDeltaAssignments(td, in v, indent + 4);
                }
                else
                {
                    EmitConditionalFxDelta(td, fd, condVars[i]!, in v, indent + 4);
                }
            }

            AppendIndent(indent);
            _renderBody.AppendLine("}");
        }

        // 3. Dynamic Style="@expr" (AFTER Class + responsive, BEFORE hover/focus/active)
        if (dynamicStyleExpr is not null)
        {
            EmitFlushNodeFxPatch(nodeVar, "__m13fx" + id, in v, indent);
            EnsureDynamicFxHelpersEmitted();
            AppendIndent(indent);
            _renderBody.Append("__RaviaApplyDynamicFx(ref b, ")
                .Append(nodeVar).Append(", ").Append(dynamicStyleExpr).AppendLine(");");

            bool anyInteractiveFx = false;
            for (int i = 0; i < parsedClass.Segments.Count; i++)
            {
                ClassSegment seg = parsedClass.Segments[i];
                if (SpecHasStateFx(seg.Primary, "Hover") || SpecHasStateFx(seg.Primary, "Focus") || SpecHasStateFx(seg.Primary, "Active") ||
                    (seg.FalseBranch is not null && (SpecHasStateFx(seg.FalseBranch, "Hover") || SpecHasStateFx(seg.FalseBranch, "Focus") || SpecHasStateFx(seg.FalseBranch, "Active"))))
                {
                    anyInteractiveFx = true;
                    break;
                }
            }

            if (!anyInteractiveFx) return;
            AppendIndent(indent);
            _renderBody.Append(maskVar).AppendLine(" = global::Ravia.NodeFxPatchMask.None;");
        }

        // 4. Interactive variants (hover -> focus -> active, unscoped then sm..xl)
        EmitInteractiveFxPass("Hover", "IsHovered", parsedClass, condVars, keyArg, in v, indent);
        EmitInteractiveFxPass("Focus", "IsFocused", parsedClass, condVars, keyArg, in v, indent);
        EmitInteractiveFxPass("Active", "IsPressed", parsedClass, condVars, keyArg, in v, indent);

        // 5. Flush final NodeFxPatch
        string finalPatchVar = dynamicStyleExpr is not null ? "__m13fxI" + id : "__m13fx" + id;
        EmitFlushNodeFxPatch(nodeVar, finalPatchVar, in v, indent);
    }

    private readonly struct FxEmitVars
    {
        public readonly string Mask, Gk, Gf, G0, G1, G2, G3, Ix, Iy, Ib, Is, Ic, Gr, Ss, Sa, Sc, Rr, Ri, Rc;
        public readonly bool AnyGlass, AnyInner, AnyGrain, AnyShimmer, AnyRingGlow;

        public FxEmitVars(
            string mask, bool anyGlass, string gk, string gf, string g0, string g1, string g2, string g3,
            bool anyInner, string ix, string iy, string ib, string @is, string ic,
            bool anyGrain, string gr, bool anyShimmer, string ss, string sa, string sc,
            bool anyRingGlow, string rr, string ri, string rc)
        {
            Mask = mask; AnyGlass = anyGlass; Gk = gk; Gf = gf; G0 = g0; G1 = g1; G2 = g2; G3 = g3;
            AnyInner = anyInner; Ix = ix; Iy = iy; Ib = ib; Is = @is; Ic = ic;
            AnyGrain = anyGrain; Gr = gr; AnyShimmer = anyShimmer; Ss = ss; Sa = sa; Sc = sc;
            AnyRingGlow = anyRingGlow; Rr = rr; Ri = ri; Rc = rc;
        }
    }

    private void EmitFlushNodeFxPatch(string nodeVar, string patchVar, in FxEmitVars v, int indent)
    {
        AppendIndent(indent);
        _renderBody.Append("if (").Append(v.Mask).AppendLine(" != global::Ravia.NodeFxPatchMask.None)");
        AppendIndent(indent);
        _renderBody.AppendLine("{");
        AppendIndent(indent + 4);
        _renderBody.Append("global::Ravia.NodeFxPatch ").Append(patchVar)
            .Append(" = new global::Ravia.NodeFxPatch(").Append(v.Mask);
        if (v.AnyGlass)
        {
            _renderBody.Append(", backdropFxKind: ").Append(v.Gk)
                .Append(", backdropFxFlags: ").Append(v.Gf)
                .Append(", glassParam0: ").Append(v.G0)
                .Append(", glassParam1: ").Append(v.G1)
                .Append(", glassParam2: ").Append(v.G2)
                .Append(", glassParam3: ").Append(v.G3);
        }

        if (v.AnyInner)
        {
            _renderBody.Append(", innerShadow: new global::Ravia.InnerShadow(")
                .Append(v.Ix).Append(", ").Append(v.Iy).Append(", ").Append(v.Ib).Append(", ").Append(v.Is).Append(", ").Append(v.Ic).Append(')');
        }

        if (v.AnyGrain) _renderBody.Append(", grainIntensity: ").Append(v.Gr);
        if (v.AnyShimmer)
        {
            _renderBody.Append(", shimmerSpeed: ").Append(v.Ss)
                .Append(", shimmerAngleRad: ").Append(v.Sa)
                .Append(", shimmerColor: ").Append(v.Sc);
        }

        if (v.AnyRingGlow)
        {
            _renderBody.Append(", ringGlowRadiusPx: ").Append(v.Rr)
                .Append(", ringGlowIntensity: ").Append(v.Ri)
                .Append(", ringGlowColor: ").Append(v.Rc);
        }

        _renderBody.AppendLine(");");
        AppendIndent(indent + 4);
        _renderBody.Append("b.ApplyNodeFxPatch(").Append(nodeVar).Append(", in ").Append(patchVar).AppendLine(");");
        AppendIndent(indent);
        _renderBody.AppendLine("}");
    }

    private void EmitInteractiveFxPass(
        string stateSuffix,
        string checkMethod,
        ParsedClassAttribute parsedClass,
        string?[] condVars,
        string keyArg,
        in FxEmitVars v,
        int indent)
    {
        bool any = false;
        for (int i = 0; i < parsedClass.Segments.Count; i++)
        {
            ClassSegment seg = parsedClass.Segments[i];
            if (SpecHasStateFx(seg.Primary, stateSuffix) ||
                (seg.FalseBranch is not null && SpecHasStateFx(seg.FalseBranch, stateSuffix)))
            {
                any = true;
                break;
            }
        }

        if (!any) return;

        AppendIndent(indent);
        _renderBody.Append("if (b.").Append(checkMethod).Append("(selfId.Value, ").Append(keyArg).AppendLine("))");
        AppendIndent(indent);
        _renderBody.AppendLine("{");
        int inner = indent + 4;

        for (int i = 0; i < parsedClass.Segments.Count; i++)
        {
            ClassSegment seg = parsedClass.Segments[i];
            StyleDelta td = SelectStateDelta(seg.Primary, stateSuffix);
            StyleDelta? fd = seg.FalseBranch is not null ? SelectStateDelta(seg.FalseBranch, stateSuffix) : null;
            if (!seg.IsConditional)
            {
                if (td.HasAnyNodeFx) EmitFxDeltaAssignments(td, in v, inner);
            }
            else
            {
                EmitConditionalFxDelta(td, fd, condVars[i]!, in v, inner);
            }
        }

        for (int bIdx = 0; bIdx < OrderedBreakpoints.Length; bIdx++)
        {
            (TailwindBreakpoint bp, string bpEnum) = OrderedBreakpoints[bIdx];
            bool anyBp = false;
            for (int i = 0; i < parsedClass.Segments.Count; i++)
            {
                ClassSegment seg = parsedClass.Segments[i];
                if ((SelectBucketState(seg.Primary.GetBreakpoint(bp), stateSuffix)?.HasAnyNodeFx ?? false) ||
                    (SelectBucketState(seg.FalseBranch?.GetBreakpoint(bp), stateSuffix)?.HasAnyNodeFx ?? false))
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
                StyleDelta? td = SelectBucketState(seg.Primary.GetBreakpoint(bp), stateSuffix);
                StyleDelta? fd = SelectBucketState(seg.FalseBranch?.GetBreakpoint(bp), stateSuffix);
                if (!seg.IsConditional)
                {
                    if (td is { HasAnyNodeFx: true }) EmitFxDeltaAssignments(td, in v, inner + 4);
                }
                else
                {
                    EmitConditionalFxDelta(td, fd, condVars[i]!, in v, inner + 4);
                }
            }

            AppendIndent(inner);
            _renderBody.AppendLine("}");
        }

        AppendIndent(indent);
        _renderBody.AppendLine("}");
    }

    private void EmitConditionalFxDelta(StyleDelta? td, StyleDelta? fd, string condVar, in FxEmitVars v, int indent)
    {
        bool hasT = td is { HasAnyNodeFx: true };
        bool hasF = fd is { HasAnyNodeFx: true };
        if (!hasT && !hasF) return;

        if (hasT)
        {
            AppendIndent(indent);
            _renderBody.Append("if (").Append(condVar).AppendLine(")");
            AppendIndent(indent);
            _renderBody.AppendLine("{");
            EmitFxDeltaAssignments(td!, in v, indent + 4);
            AppendIndent(indent);
            _renderBody.AppendLine("}");
        }

        if (hasF)
        {
            AppendIndent(indent);
            _renderBody.Append(hasT ? "else" : $"if (!{condVar})").AppendLine();
            AppendIndent(indent);
            _renderBody.AppendLine("{");
            EmitFxDeltaAssignments(fd!, in v, indent + 4);
            AppendIndent(indent);
            _renderBody.AppendLine("}");
        }
    }

    private void EmitFxDeltaAssignments(StyleDelta d, in FxEmitVars v, int indent)
    {
        if (d.BackdropGlassCleared)
        {
            AppendIndent(indent);
            _renderBody.Append(v.Mask).Append(" = (").Append(v.Mask)
                .AppendLine(" & ~global::Ravia.NodeFxPatchMask.BackdropGlass) | global::Ravia.NodeFxPatchMask.ClearBackdropGlass;");
            AppendIndent(indent);
            _renderBody.Append(v.Gk).Append(" = global::Ravia.GpuFxKind.None; ").Append(v.Gf).AppendLine(" = global::Ravia.GpuFxFlags.None;");
        }
        else if (d.BackdropFxKind is not null)
        {
            AppendIndent(indent);
            _renderBody.Append(v.Gk).Append(" = global::Ravia.GpuFxKind.").Append(d.BackdropFxKind)
                .Append("; ").Append(v.Gf).Append(" = (global::Ravia.GpuFxFlags)0x")
                .Append(d.BackdropFxFlags.ToString("X", CultureInfo.InvariantCulture)).AppendLine(";");
            AppendIndent(indent);
            _renderBody.Append(v.G0).Append(" = ").Append(StyleCodeEmitter.FormatFloat(d.GlassParam0 ?? 0f))
                .Append("; ").Append(v.G1).Append(" = ").Append(StyleCodeEmitter.FormatFloat(d.GlassParam1 ?? 0f))
                .Append("; ").Append(v.G2).Append(" = ").Append(StyleCodeEmitter.FormatFloat(d.GlassParam2 ?? 0f))
                .Append("; ").Append(v.G3).Append(" = ").Append(StyleCodeEmitter.FormatFloat(d.GlassParam3 ?? 0f)).AppendLine(";");
            AppendIndent(indent);
            _renderBody.Append(v.Mask).Append(" = (").Append(v.Mask)
                .AppendLine(" & ~global::Ravia.NodeFxPatchMask.ClearBackdropGlass) | global::Ravia.NodeFxPatchMask.BackdropGlass;");
        }

        if (d.InnerShadowCleared)
        {
            AppendIndent(indent);
            _renderBody.Append(v.Mask).Append(" = (").Append(v.Mask)
                .AppendLine(" & ~global::Ravia.NodeFxPatchMask.InnerShadow) | global::Ravia.NodeFxPatchMask.ClearInnerShadow;");
        }
        else if (d.HasInnerShadowPreset || d.InnerShadowColor.HasValue)
        {
            if (d.HasInnerShadowPreset)
            {
                AppendIndent(indent);
                _renderBody.Append(v.Ix).Append(" = ").Append(StyleCodeEmitter.FormatFloat(d.InnerShadowOffsetX ?? 0f))
                    .Append("; ").Append(v.Iy).Append(" = ").Append(StyleCodeEmitter.FormatFloat(d.InnerShadowOffsetY ?? 2f))
                    .Append("; ").Append(v.Ib).Append(" = ").Append(StyleCodeEmitter.FormatFloat(d.InnerShadowBlur ?? 6f))
                    .Append("; ").Append(v.Is).Append(" = ").Append(StyleCodeEmitter.FormatFloat(d.InnerShadowSpread ?? 0f)).AppendLine(";");
            }

            if (d.InnerShadowColor.HasValue)
            {
                AppendIndent(indent);
                _renderBody.Append(v.Ic).Append(" = ");
                StyleCodeEmitter.AppendColorToken(_renderBody, d.InnerShadowColor.Value);
                _renderBody.AppendLine(";");
            }

            AppendIndent(indent);
            _renderBody.Append(v.Mask).Append(" = (").Append(v.Mask)
                .AppendLine(" & ~global::Ravia.NodeFxPatchMask.ClearInnerShadow) | global::Ravia.NodeFxPatchMask.InnerShadow;");
        }

        if (d.DitherEnabled.HasValue)
        {
            AppendIndent(indent);
            _renderBody.Append(v.Mask).Append(" = (").Append(v.Mask).Append(d.DitherEnabled.Value
                ? " & ~global::Ravia.NodeFxPatchMask.ClearDither) | global::Ravia.NodeFxPatchMask.Dither;"
                : " & ~global::Ravia.NodeFxPatchMask.Dither) | global::Ravia.NodeFxPatchMask.ClearDither;").AppendLine();
        }

        if (d.GrainCleared)
        {
            AppendIndent(indent);
            _renderBody.Append(v.Gr).AppendLine(" = 0f;");
            AppendIndent(indent);
            _renderBody.Append(v.Mask).Append(" = (").Append(v.Mask)
                .AppendLine(" & ~global::Ravia.NodeFxPatchMask.Grain) | global::Ravia.NodeFxPatchMask.ClearGrain;");
        }
        else if (d.GrainIntensity.HasValue)
        {
            AppendIndent(indent);
            _renderBody.Append(v.Gr).Append(" = ").Append(StyleCodeEmitter.FormatFloat(d.GrainIntensity.Value)).AppendLine(";");
            AppendIndent(indent);
            _renderBody.Append(v.Mask).Append(" = (").Append(v.Mask)
                .AppendLine(" & ~global::Ravia.NodeFxPatchMask.ClearGrain) | global::Ravia.NodeFxPatchMask.Grain;");
        }

        if (d.ShimmerCleared)
        {
            AppendIndent(indent);
            _renderBody.Append(v.Mask).Append(" = (").Append(v.Mask)
                .AppendLine(" & ~global::Ravia.NodeFxPatchMask.Shimmer) | global::Ravia.NodeFxPatchMask.ClearShimmer;");
        }
        else if (d.HasShimmerPreset || d.ShimmerColor.HasValue)
        {
            if (d.HasShimmerPreset)
            {
                AppendIndent(indent);
                _renderBody.Append(v.Ss).Append(" = ").Append(StyleCodeEmitter.FormatFloat(d.ShimmerSpeed ?? 1f))
                    .Append("; ").Append(v.Sa).Append(" = ").Append(StyleCodeEmitter.FormatFloat(d.ShimmerAngleRad ?? TailwindParser.DefaultShimmerAngleRad)).AppendLine(";");
            }

            if (d.ShimmerColor.HasValue)
            {
                AppendIndent(indent);
                _renderBody.Append(v.Sc).Append(" = ");
                StyleCodeEmitter.AppendColorToken(_renderBody, d.ShimmerColor.Value);
                _renderBody.AppendLine(";");
            }

            AppendIndent(indent);
            _renderBody.Append(v.Mask).Append(" = (").Append(v.Mask)
                .AppendLine(" & ~global::Ravia.NodeFxPatchMask.ClearShimmer) | global::Ravia.NodeFxPatchMask.Shimmer;");
        }

        if (d.RingGlowCleared)
        {
            AppendIndent(indent);
            _renderBody.Append(v.Mask).Append(" = (").Append(v.Mask)
                .AppendLine(" & ~global::Ravia.NodeFxPatchMask.RingGlow) | global::Ravia.NodeFxPatchMask.ClearRingGlow;");
        }
        else if (d.HasRingGlowPreset || d.RingGlowColor.HasValue)
        {
            if (d.HasRingGlowPreset)
            {
                AppendIndent(indent);
                _renderBody.Append(v.Rr).Append(" = ").Append(StyleCodeEmitter.FormatFloat(d.RingGlowRadiusPx ?? 8f))
                    .Append("; ").Append(v.Ri).Append(" = ").Append(StyleCodeEmitter.FormatFloat(d.RingGlowIntensity ?? 1f)).AppendLine(";");
            }

            if (d.RingGlowColor.HasValue)
            {
                AppendIndent(indent);
                _renderBody.Append(v.Rc).Append(" = ");
                StyleCodeEmitter.AppendColorToken(_renderBody, d.RingGlowColor.Value);
                _renderBody.AppendLine(";");
            }

            AppendIndent(indent);
            _renderBody.Append(v.Mask).Append(" = (").Append(v.Mask)
                .AppendLine(" & ~global::Ravia.NodeFxPatchMask.ClearRingGlow) | global::Ravia.NodeFxPatchMask.RingGlow;");
        }
    }

    private static bool SpecHasStateFx(CompiledStyleSpec spec, string stateSuffix)
    {
        if (SelectStateDelta(spec, stateSuffix).HasAnyNodeFx) return true;
        for (int b = 0; b < OrderedBreakpoints.Length; b++)
        {
            if (SelectBucketState(spec.GetBreakpoint(OrderedBreakpoints[b].Breakpoint), stateSuffix)?.HasAnyNodeFx ?? false)
            {
                return true;
            }
        }

        return false;
    }
}
