using System.Globalization;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private bool TryParseHeroKeyAttribute(RazorAttributeNode attr, ref string? heroKeyExpr)
    {
        if (!string.Equals(attr.Name, "HeroKey", StringComparison.Ordinal))
        {
            return false;
        }

        if (attr.ValueKind == RazorAttributeValueKind.Expression)
        {
            if (RazorLexer.ContainsForbiddenJsInterop(attr.Value, out string jsToken, out _, out _))
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV002", attr.Span, jsToken));
                return true;
            }

            heroKeyExpr = $"(global::Ravia.HeroKey)({attr.Value})";
        }
        else
        {
            string trimmed = attr.Value.Trim();
            heroKeyExpr = StyleCodeEmitter.FormatHeroKeyLiteralExpr(trimmed);
        }

        return true;
    }

    private void EmitHeroKeyRegistrationIfNeeded(string? heroKeyExpr, string? nodeVar, int indent)
    {
        if (heroKeyExpr is null || nodeVar is null)
        {
            return;
        }

        AppendIndent(indent);
        _renderBody.Append("b.RegisterHeroTarget(selfId, ")
            .Append(heroKeyExpr)
            .Append(", ")
            .Append(nodeVar)
            .AppendLine(");");
    }

    private void EmitNodeEffectsAttachmentIfNeeded(
        int styleId,
        ParsedClassAttribute parsedClass,
        string? dynamicStyleExpr,
        string keyArg,
        string? nodeVar,
        int indent)
    {
        if (nodeVar is null || (!parsedClass.HasAnyNodeEffects && dynamicStyleExpr is null))
        {
            return;
        }

        if (!parsedClass.HasAnyNodeEffects)
        {
            AppendIndent(indent);
            _renderBody.Append("global::Ravia.RaviaStyleMerge.ApplyNodeEffects(ref b, ")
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
            if (StyleCodeEmitter.TryFormatStaticNodeEffectPatchExpr(parsedClass.Primary.Base, out string patchExpr))
            {
                string pVar = "__fxp" + id;
                AppendIndent(indent);
                _renderBody.Append("global::Ravia.NodeEffectPatch ").Append(pVar)
                    .Append(" = ").Append(patchExpr).AppendLine(";");
                AppendIndent(indent);
                _renderBody.Append("b.ApplyNodeEffectPatch(").Append(nodeVar)
                    .Append(", in ").Append(pVar).AppendLine(");");
            }

            if (dynamicStyleExpr is not null)
            {
                AppendIndent(indent);
                _renderBody.Append("global::Ravia.RaviaStyleMerge.ApplyNodeEffects(ref b, ")
                    .Append(nodeVar).Append(", ").Append(dynamicStyleExpr).AppendLine(");");
            }

            return;
        }

        // General path: compose Class segments + responsive + interactive variants in exact CSS cascade order.
        bool anyBlur = false;
        bool anyRing = false;
        foreach (CompiledStyleSpec spec in parsedClass.AllSpecs())
        {
            foreach (StyleDelta delta in spec.AllDeltas())
            {
                if (delta.HasAnyBlurEffects) anyBlur = true;
                if (delta.HasAnyRing) anyRing = true;
            }
        }

        string maskVar = "__efM" + id;
        string bbVar = "__efBb" + id;
        string bsVar = "__efBs" + id;
        string fbVar = "__efFb" + id;
        string rsVar = "__efRs" + id;
        string rcVar = "__efRc" + id;
        string rSetVar = "__efRSet" + id;
        string patchVar = "__fxp" + id;

        AppendIndent(indent);
        _renderBody.Append("global::Ravia.NodeEffectPatchMask ").Append(maskVar)
            .AppendLine(" = global::Ravia.NodeEffectPatchMask.None;");
        if (anyBlur)
        {
            AppendIndent(indent);
            _renderBody.Append("float ").Append(bbVar).Append(" = 0f, ")
                .Append(bsVar).Append(" = 1f, ")
                .Append(fbVar).AppendLine(" = 0f;");
        }

        if (anyRing)
        {
            AppendIndent(indent);
            _renderBody.Append("float ").Append(rsVar).Append(" = 0f; bool ")
                .Append(rSetVar).AppendLine(" = false;");
            AppendIndent(indent);
            _renderBody.Append("global::Ravia.ColorToken ").Append(rcVar)
                .AppendLine(" = default(global::Ravia.ColorToken);");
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

        // 1. Base segments
        for (int i = 0; i < parsedClass.Segments.Count; i++)
        {
            ClassSegment seg = parsedClass.Segments[i];
            if (!seg.IsConditional)
            {
                EmitEffectsDeltaAssignments(seg.Primary.Base, maskVar, bbVar, bsVar, fbVar, rsVar, rcVar, rSetVar, indent);
            }
            else
            {
                EmitConditionalEffectsDelta(seg.Primary.Base, seg.FalseBranch!.Base, condVars[i]!, maskVar, bbVar, bsVar, fbVar, rsVar, rcVar, rSetVar, indent);
            }
        }

        // 2. Responsive base deltas (sm -> md -> lg -> xl)
        for (int bIdx = 0; bIdx < OrderedBreakpoints.Length; bIdx++)
        {
            (TailwindBreakpoint bp, string bpEnum) = OrderedBreakpoints[bIdx];
            bool anyBp = false;
            for (int i = 0; i < parsedClass.Segments.Count; i++)
            {
                if ((parsedClass.Segments[i].Primary.GetBreakpoint(bp)?.Base.HasAnyNodeEffects ?? false) ||
                    (parsedClass.Segments[i].FalseBranch?.GetBreakpoint(bp)?.Base.HasAnyNodeEffects ?? false))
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
                    if (td is { HasAnyNodeEffects: true })
                    {
                        EmitEffectsDeltaAssignments(td, maskVar, bbVar, bsVar, fbVar, rsVar, rcVar, rSetVar, indent + 4);
                    }
                }
                else
                {
                    EmitConditionalEffectsDelta(td, fd, condVars[i]!, maskVar, bbVar, bsVar, fbVar, rsVar, rcVar, rSetVar, indent + 4);
                }
            }

            AppendIndent(indent);
            _renderBody.AppendLine("}");
        }

        // 3. Dynamic Style="@expr" effects (applied AFTER Class + responsive, BEFORE hover/focus/active).
        if (dynamicStyleExpr is not null)
        {
            EmitFlushNodeEffectPatch(nodeVar, patchVar, maskVar, anyBlur, bbVar, bsVar, fbVar, anyRing, rsVar, rcVar, rSetVar, indent);
            AppendIndent(indent);
            _renderBody.Append("global::Ravia.RaviaStyleMerge.ApplyNodeEffects(ref b, ")
                .Append(nodeVar).Append(", ").Append(dynamicStyleExpr).AppendLine(");");

            bool anyInteractiveEffects = false;
            for (int i = 0; i < parsedClass.Segments.Count; i++)
            {
                ClassSegment seg = parsedClass.Segments[i];
                if (SpecHasStateEffects(seg.Primary, "Hover") ||
                    SpecHasStateEffects(seg.Primary, "Focus") ||
                    SpecHasStateEffects(seg.Primary, "Active") ||
                    (seg.FalseBranch is not null &&
                     (SpecHasStateEffects(seg.FalseBranch, "Hover") ||
                      SpecHasStateEffects(seg.FalseBranch, "Focus") ||
                      SpecHasStateEffects(seg.FalseBranch, "Active"))))
                {
                    anyInteractiveEffects = true;
                    break;
                }
            }

            if (!anyInteractiveEffects)
            {
                return;
            }

            AppendIndent(indent);
            _renderBody.Append(maskVar).AppendLine(" = global::Ravia.NodeEffectPatchMask.None;");
        }

        // 4. Interactive variants (hover -> focus -> active, unscoped then sm..xl)
        EmitInteractiveEffectsPass("Hover", "IsHovered", parsedClass, condVars, keyArg, maskVar, bbVar, bsVar, fbVar, rsVar, rcVar, rSetVar, indent);
        EmitInteractiveEffectsPass("Focus", "IsFocused", parsedClass, condVars, keyArg, maskVar, bbVar, bsVar, fbVar, rsVar, rcVar, rSetVar, indent);
        EmitInteractiveEffectsPass("Active", "IsPressed", parsedClass, condVars, keyArg, maskVar, bbVar, bsVar, fbVar, rsVar, rcVar, rSetVar, indent);

        // 5. Materialize and apply NodeEffectPatch if any effect mask bit is active
        string finalPatchVar = dynamicStyleExpr is not null ? "__fxpI" + id : patchVar;
        EmitFlushNodeEffectPatch(nodeVar, finalPatchVar, maskVar, anyBlur, bbVar, bsVar, fbVar, anyRing, rsVar, rcVar, rSetVar, indent);
    }

    private void EmitFlushNodeEffectPatch(
        string nodeVar,
        string patchVar,
        string maskVar,
        bool anyBlur,
        string bbVar,
        string bsVar,
        string fbVar,
        bool anyRing,
        string rsVar,
        string rcVar,
        string rSetVar,
        int indent)
    {
        AppendIndent(indent);
        _renderBody.Append("if (").Append(maskVar).AppendLine(" != global::Ravia.NodeEffectPatchMask.None)");
        AppendIndent(indent);
        _renderBody.AppendLine("{");
        AppendIndent(indent + 4);
        string ringArg = anyRing
            ? $"((({maskVar} & global::Ravia.NodeEffectPatchMask.RingShadow) != 0 && {rSetVar} && {rsVar} > 0f) || ({maskVar} & global::Ravia.NodeEffectPatchMask.RingColor) != 0 ? new global::Ravia.ExtraShadow(0f, 0f, 0f, (({maskVar} & global::Ravia.NodeEffectPatchMask.RingShadow) != 0 && {rSetVar}) ? {rsVar} : 0f, (({maskVar} & global::Ravia.NodeEffectPatchMask.RingColor) != 0) ? {rcVar} : default(global::Ravia.ColorToken)) : default(global::Ravia.ExtraShadow))"
            : "default(global::Ravia.ExtraShadow)";
        _renderBody.Append("global::Ravia.NodeEffectPatch ").Append(patchVar)
            .Append(" = new global::Ravia.NodeEffectPatch(").Append(maskVar)
            .Append(", backdropBlurPx: ").Append(anyBlur ? bbVar : "0f")
            .Append(", backdropSaturation: ").Append(anyBlur ? bsVar : "1f")
            .Append(", backdropFallbackColor: default(global::Ravia.ColorToken)")
            .Append(", backdropFallbackSolid: false")
            .Append(", foregroundBlurPx: ").Append(anyBlur ? fbVar : "0f")
            .Append(", extraShadowCount: 0, extraShadow0: default, extraShadow1: default, extraShadow2: default")
            .Append(", ringShadow: ").Append(ringArg)
            .AppendLine(");");
        AppendIndent(indent + 4);
        _renderBody.Append("b.ApplyNodeEffectPatch(").Append(nodeVar)
            .Append(", in ").Append(patchVar).AppendLine(");");
        AppendIndent(indent);
        _renderBody.AppendLine("}");
    }

    private void EmitInteractiveEffectsPass(
        string stateSuffix,
        string checkMethod,
        ParsedClassAttribute parsedClass,
        string?[] condVars,
        string keyArg,
        string maskVar,
        string bbVar,
        string bsVar,
        string fbVar,
        string rsVar,
        string rcVar,
        string rSetVar,
        int indent)
    {
        bool any = false;
        for (int i = 0; i < parsedClass.Segments.Count; i++)
        {
            ClassSegment seg = parsedClass.Segments[i];
            if (SpecHasStateEffects(seg.Primary, stateSuffix) ||
                (seg.FalseBranch is not null && SpecHasStateEffects(seg.FalseBranch, stateSuffix)))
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
                if (td.HasAnyNodeEffects)
                {
                    EmitEffectsDeltaAssignments(td, maskVar, bbVar, bsVar, fbVar, rsVar, rcVar, rSetVar, inner);
                }
            }
            else
            {
                EmitConditionalEffectsDelta(td, fd, condVars[i]!, maskVar, bbVar, bsVar, fbVar, rsVar, rcVar, rSetVar, inner);
            }
        }

        for (int bIdx = 0; bIdx < OrderedBreakpoints.Length; bIdx++)
        {
            (TailwindBreakpoint bp, string bpEnum) = OrderedBreakpoints[bIdx];
            bool anyBp = false;
            for (int i = 0; i < parsedClass.Segments.Count; i++)
            {
                ClassSegment seg = parsedClass.Segments[i];
                if (BucketStateHasEffects(seg.Primary.GetBreakpoint(bp), stateSuffix) ||
                    BucketStateHasEffects(seg.FalseBranch?.GetBreakpoint(bp), stateSuffix))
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
                    if (td is { HasAnyNodeEffects: true })
                    {
                        EmitEffectsDeltaAssignments(td, maskVar, bbVar, bsVar, fbVar, rsVar, rcVar, rSetVar, inner + 4);
                    }
                }
                else
                {
                    EmitConditionalEffectsDelta(td, fd, condVars[i]!, maskVar, bbVar, bsVar, fbVar, rsVar, rcVar, rSetVar, inner + 4);
                }
            }

            AppendIndent(inner);
            _renderBody.AppendLine("}");
        }

        AppendIndent(indent);
        _renderBody.AppendLine("}");
    }

    private void EmitConditionalEffectsDelta(
        StyleDelta? td,
        StyleDelta? fd,
        string condVar,
        string maskVar,
        string bbVar,
        string bsVar,
        string fbVar,
        string rsVar,
        string rcVar,
        string rSetVar,
        int indent)
    {
        bool hasT = td is { HasAnyNodeEffects: true };
        bool hasF = fd is { HasAnyNodeEffects: true };
        if (!hasT && !hasF) return;

        if (hasT && hasF)
        {
            AppendIndent(indent);
            _renderBody.Append("if (").Append(condVar).AppendLine(")");
            AppendIndent(indent);
            _renderBody.AppendLine("{");
            EmitEffectsDeltaAssignments(td!, maskVar, bbVar, bsVar, fbVar, rsVar, rcVar, rSetVar, indent + 4);
            AppendIndent(indent);
            _renderBody.AppendLine("}");
            AppendIndent(indent);
            _renderBody.AppendLine("else");
            AppendIndent(indent);
            _renderBody.AppendLine("{");
            EmitEffectsDeltaAssignments(fd!, maskVar, bbVar, bsVar, fbVar, rsVar, rcVar, rSetVar, indent + 4);
            AppendIndent(indent);
            _renderBody.AppendLine("}");
        }
        else if (hasT)
        {
            AppendIndent(indent);
            _renderBody.Append("if (").Append(condVar).AppendLine(")");
            AppendIndent(indent);
            _renderBody.AppendLine("{");
            EmitEffectsDeltaAssignments(td!, maskVar, bbVar, bsVar, fbVar, rsVar, rcVar, rSetVar, indent + 4);
            AppendIndent(indent);
            _renderBody.AppendLine("}");
        }
        else
        {
            AppendIndent(indent);
            _renderBody.Append("if (!").Append(condVar).AppendLine(")");
            AppendIndent(indent);
            _renderBody.AppendLine("{");
            EmitEffectsDeltaAssignments(fd!, maskVar, bbVar, bsVar, fbVar, rsVar, rcVar, rSetVar, indent + 4);
            AppendIndent(indent);
            _renderBody.AppendLine("}");
        }
    }

    private void EmitEffectsDeltaAssignments(
        StyleDelta d,
        string maskVar,
        string bbVar,
        string bsVar,
        string fbVar,
        string rsVar,
        string rcVar,
        string rSetVar,
        int indent)
    {
        if (d.BackdropCleared)
        {
            AppendIndent(indent);
            _renderBody.Append(maskVar).Append(" = (").Append(maskVar)
                .AppendLine(" & ~(global::Ravia.NodeEffectPatchMask.BackdropBlur | global::Ravia.NodeEffectPatchMask.BackdropSaturation)) | global::Ravia.NodeEffectPatchMask.ClearBackdrop;");
            AppendIndent(indent);
            _renderBody.Append(bbVar).Append(" = 0f; ").Append(bsVar).AppendLine(" = 1f;");
        }

        if (d.BackdropBlurPx.HasValue && (!d.BackdropCleared || d.BackdropBlurPx.Value > 0f))
        {
            AppendIndent(indent);
            _renderBody.Append(bbVar).Append(" = ").Append(StyleCodeEmitter.FormatFloat(d.BackdropBlurPx.Value)).AppendLine(";");
            AppendIndent(indent);
            _renderBody.Append(maskVar).AppendLine(" = (" + maskVar + " & ~global::Ravia.NodeEffectPatchMask.ClearBackdrop) | global::Ravia.NodeEffectPatchMask.BackdropBlur;");
        }

        if (d.BackdropSaturation.HasValue && !d.BackdropCleared)
        {
            AppendIndent(indent);
            _renderBody.Append(bsVar).Append(" = ").Append(StyleCodeEmitter.FormatFloat(d.BackdropSaturation.Value)).AppendLine(";");
            AppendIndent(indent);
            _renderBody.Append(maskVar).AppendLine(" = (" + maskVar + " & ~global::Ravia.NodeEffectPatchMask.ClearBackdrop) | global::Ravia.NodeEffectPatchMask.BackdropSaturation;");
        }

        if (d.ForegroundBlurPx.HasValue)
        {
            AppendIndent(indent);
            _renderBody.Append(fbVar).Append(" = ").Append(StyleCodeEmitter.FormatFloat(d.ForegroundBlurPx.Value)).AppendLine(";");
            AppendIndent(indent);
            if (d.ForegroundBlurPx.Value <= 0f)
            {
                _renderBody.Append(maskVar).AppendLine(" = (" + maskVar + " & ~global::Ravia.NodeEffectPatchMask.ForegroundBlur) | global::Ravia.NodeEffectPatchMask.ClearForegroundBlur;");
            }
            else
            {
                _renderBody.Append(maskVar).AppendLine(" = (" + maskVar + " & ~global::Ravia.NodeEffectPatchMask.ClearForegroundBlur) | global::Ravia.NodeEffectPatchMask.ForegroundBlur;");
            }
        }

        if (d.ShadowCleared)
        {
            AppendIndent(indent);
            _renderBody.Append(maskVar).AppendLine(" |= global::Ravia.NodeEffectPatchMask.ClearExtraShadows;");
        }

        if (d.RingCleared)
        {
            AppendIndent(indent);
            _renderBody.Append(rsVar).Append(" = 0f; ").Append(rSetVar).AppendLine(" = false;");
            AppendIndent(indent);
            _renderBody.Append(rcVar).AppendLine(" = global::Ravia.ColorToken.Transparent;");
            AppendIndent(indent);
            _renderBody.Append(maskVar).AppendLine(" |= global::Ravia.NodeEffectPatchMask.RingShadow | global::Ravia.NodeEffectPatchMask.RingColor;");
        }
        else
        {
            if (d.RingSpread.HasValue)
            {
                AppendIndent(indent);
                _renderBody.Append(rsVar).Append(" = ").Append(StyleCodeEmitter.FormatFloat(d.RingSpread.Value))
                    .Append("; ").Append(rSetVar).AppendLine(" = true;");
                AppendIndent(indent);
                _renderBody.Append(maskVar).AppendLine(" |= global::Ravia.NodeEffectPatchMask.RingShadow;");
            }

            if (d.RingColor.HasValue)
            {
                AppendIndent(indent);
                _renderBody.Append(rcVar).Append(" = ");
                StyleCodeEmitter.AppendColorToken(_renderBody, d.RingColor.Value);
                _renderBody.AppendLine(";");
                AppendIndent(indent);
                _renderBody.Append(maskVar).AppendLine(" |= global::Ravia.NodeEffectPatchMask.RingColor;");
            }
        }
    }

    private static bool SpecHasStateEffects(CompiledStyleSpec spec, string stateSuffix)
    {
        if (SelectStateDelta(spec, stateSuffix).HasAnyNodeEffects)
        {
            return true;
        }

        for (int b = 0; b < OrderedBreakpoints.Length; b++)
        {
            if (BucketStateHasEffects(spec.GetBreakpoint(OrderedBreakpoints[b].Breakpoint), stateSuffix))
            {
                return true;
            }
        }

        return false;
    }

    private static bool BucketStateHasEffects(ResponsiveBucket? bucket, string stateSuffix) =>
        SelectBucketState(bucket, stateSuffix)?.HasAnyNodeEffects ?? false;

    private static StyleDelta? SelectBucketState(ResponsiveBucket? bucket, string stateSuffix)
    {
        if (bucket is null)
        {
            return null;
        }

        return stateSuffix switch
        {
            "Hover" => bucket.Hover,
            "Focus" => bucket.Focus,
            "Active" => bucket.Active,
            _ => null,
        };
    }
}
