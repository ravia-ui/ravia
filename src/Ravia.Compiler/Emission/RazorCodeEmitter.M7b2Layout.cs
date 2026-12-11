using System.Globalization;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private bool _emittedTextAlignPhysicalHelpers;

    private void EnsureTextAlignPhysicalHelpersEmitted()
    {
        if (_emittedTextAlignPhysicalHelpers)
        {
            return;
        }

        _emittedTextAlignPhysicalHelpers = true;
        _styleMethods.AppendLine("    private static bool? __RaviaResolveTextAlignPhysical(in global::Ravia.StyleOverride o, bool? current) =>");
        _styleMethods.AppendLine("        (o.LayoutPatch.Mask & global::Ravia.NodeLayoutPatchMask.TextAlignPhysical) != 0 ? o.LayoutPatch.IsTextAlignPhysical : current;");
        _styleMethods.AppendLine("    private static bool? __RaviaResolveTextAlignPhysical(in global::Ravia.Style _, bool? current) => current;");
    }

    private void EmitElementDirectionScopeIfNeeded(
        int styleId,
        ParsedClassAttribute parsedClass,
        string?[] condVars,
        int indent)
    {
        if (!parsedClass.HasAnyTextDirection)
        {
            return;
        }

        string dirScopeVar = "__dir" + styleId.ToString(CultureInfo.InvariantCulture);

        // Pure static single-segment non-responsive fast path: single zero-GC using var.
        if (!parsedClass.HasConditionals &&
            !parsedClass.IsMultiSegment &&
            !parsedClass.HasAnyResponsive &&
            parsedClass.Primary.Base.TextDirection is { } staticDir)
        {
            AppendIndent(indent);
            _renderBody.Append("using var ").Append(dirScopeVar)
                .Append(" = b.PushDirection(global::Ravia.TextDirection.").Append(staticDir).AppendLine(");");
            return;
        }

        string dirValVar = "__dirVal" + styleId.ToString(CultureInfo.InvariantCulture);
        AppendIndent(indent);
        _renderBody.Append("global::Ravia.TextDirection ").Append(dirValVar)
            .AppendLine(" = global::Ravia.TextDirection.Inherit;");

        // 1. Base & conditional segments in left-to-right order.
        for (int i = 0; i < parsedClass.Segments.Count; i++)
        {
            ClassSegment seg = parsedClass.Segments[i];
            if (!seg.IsConditional)
            {
                if (seg.Primary.Base.TextDirection is { } d)
                {
                    AppendIndent(indent);
                    _renderBody.Append(dirValVar).Append(" = global::Ravia.TextDirection.").Append(d).AppendLine(";");
                }
            }
            else
            {
                string cVar = condVars[i]!;
                string? tDir = seg.Primary.Base.TextDirection;
                string? fDir = seg.FalseBranch?.Base.TextDirection;
                if (tDir is not null && fDir is not null)
                {
                    AppendIndent(indent);
                    _renderBody.Append(dirValVar).Append(" = ").Append(cVar)
                        .Append(" ? global::Ravia.TextDirection.").Append(tDir)
                        .Append(" : global::Ravia.TextDirection.").Append(fDir).AppendLine(";");
                }
                else if (tDir is not null)
                {
                    AppendIndent(indent);
                    _renderBody.Append("if (").Append(cVar).Append(") { ")
                        .Append(dirValVar).Append(" = global::Ravia.TextDirection.").Append(tDir).AppendLine("; }");
                }
                else if (fDir is not null)
                {
                    AppendIndent(indent);
                    _renderBody.Append("if (!").Append(cVar).Append(") { ")
                        .Append(dirValVar).Append(" = global::Ravia.TextDirection.").Append(fDir).AppendLine("; }");
                }
            }
        }

        // 2. Responsive breakpoint overrides (sm -> md -> lg -> xl).
        for (int b = 0; b < OrderedBreakpoints.Length; b++)
        {
            (TailwindBreakpoint bp, string bpEnum) = OrderedBreakpoints[b];
            bool anyBpDir = false;
            for (int i = 0; i < parsedClass.Segments.Count; i++)
            {
                ClassSegment seg = parsedClass.Segments[i];
                if (seg.Primary.GetBreakpoint(bp)?.Base.TextDirection is not null ||
                    seg.FalseBranch?.GetBreakpoint(bp)?.Base.TextDirection is not null)
                {
                    anyBpDir = true;
                    break;
                }
            }

            if (!anyBpDir) continue;

            AppendIndent(indent);
            _renderBody.Append("if (b.IsBreakpointActive(global::Ravia.ResponsiveBreakpoints.").Append(bpEnum).AppendLine("))");
            AppendIndent(indent);
            _renderBody.AppendLine("{");
            int inner = indent + 4;
            for (int i = 0; i < parsedClass.Segments.Count; i++)
            {
                ClassSegment seg = parsedClass.Segments[i];
                string? tDir = seg.Primary.GetBreakpoint(bp)?.Base.TextDirection;
                string? fDir = seg.FalseBranch?.GetBreakpoint(bp)?.Base.TextDirection;
                if (!seg.IsConditional)
                {
                    if (tDir is not null)
                    {
                        AppendIndent(inner);
                        _renderBody.Append(dirValVar).Append(" = global::Ravia.TextDirection.").Append(tDir).AppendLine(";");
                    }
                }
                else
                {
                    string cVar = condVars[i]!;
                    if (tDir is not null)
                    {
                        AppendIndent(inner);
                        _renderBody.Append("if (").Append(cVar).Append(") { ")
                            .Append(dirValVar).Append(" = global::Ravia.TextDirection.").Append(tDir).AppendLine("; }");
                    }

                    if (fDir is not null)
                    {
                        AppendIndent(inner);
                        _renderBody.Append("if (!").Append(cVar).Append(") { ")
                            .Append(dirValVar).Append(" = global::Ravia.TextDirection.").Append(fDir).AppendLine("; }");
                    }
                }
            }

            AppendIndent(indent);
            _renderBody.AppendLine("}");
        }

        AppendIndent(indent);
        _renderBody.Append("using var ").Append(dirScopeVar).Append(" = ").Append(dirValVar)
            .Append(" != global::Ravia.TextDirection.Inherit ? b.PushDirection(").Append(dirValVar).AppendLine(") : default;");
    }

    private void EmitNodeLayoutAttachmentIfNeeded(
        int styleId,
        ParsedClassAttribute parsedClass,
        string? dynamicStyleExpr,
        string keyArg,
        string? nodeVar,
        int indent,
        bool isTextNode = false)
    {
        if (nodeVar is null)
        {
            return;
        }

        bool hasInheritedPhys = isTextNode && HasInheritedTextAlignPhysical;
        bool hasClassLayout = parsedClass.HasAnyPerSideBorder || parsedClass.HasAnyTextAlignPhysical;
        if (!hasClassLayout && !hasInheritedPhys && dynamicStyleExpr is null)
        {
            return;
        }

        bool canHavePerSideBorder = parsedClass.HasAnyPerSideBorder || dynamicStyleExpr is not null;
        string patchPrefix = "LayoutPatch_N" + styleId.ToString(CultureInfo.InvariantCulture);

        // 0. Inherited container TextAlignPhysical (applied before text node's own Class so child overrides cleanly).
        if (hasInheritedPhys)
        {
            EmitInheritedTextAlignPhysicalAttachment(nodeVar, indent);
        }

        // 1. Base & conditional Class segments.
        for (int i = 0; i < parsedClass.Segments.Count; i++)
        {
            ClassSegment seg = parsedClass.Segments[i];
            string segPrefix = patchPrefix + (parsedClass.IsMultiSegment ? "_S" + i.ToString(CultureInfo.InvariantCulture) : string.Empty);
            if (!seg.IsConditional)
            {
                EmitNodeLayoutDeltaApply(segPrefix, seg.Primary.Base, seg.Primary.RtlPeer?.Base, nodeVar, canHavePerSideBorder, guardExpr: null, indent);
            }
            else
            {
                string condVar = parsedClass.IsMultiSegment
                    ? $"__c{styleId.ToString(CultureInfo.InvariantCulture)}_{i.ToString(CultureInfo.InvariantCulture)}"
                    : $"__c{styleId.ToString(CultureInfo.InvariantCulture)}";
                EmitNodeLayoutDeltaApply(segPrefix + "_T", seg.Primary.Base, seg.Primary.RtlPeer?.Base, nodeVar, canHavePerSideBorder, condVar, indent);
                if (seg.FalseBranch is not null)
                {
                    EmitNodeLayoutDeltaApply(segPrefix + "_F", seg.FalseBranch.Base, seg.FalseBranch.RtlPeer?.Base, nodeVar, canHavePerSideBorder, "!" + condVar, indent);
                }
            }
        }

        // 2. Responsive breakpoint deltas (sm -> md -> lg -> xl).
        for (int b = 0; b < OrderedBreakpoints.Length; b++)
        {
            (TailwindBreakpoint bp, string bpEnum) = OrderedBreakpoints[b];
            bool anyBp = false;
            for (int i = 0; i < parsedClass.Segments.Count; i++)
            {
                ClassSegment seg = parsedClass.Segments[i];
                if (DeltaNeedsNodeLayoutEmit(seg.Primary.GetBreakpoint(bp)?.Base, canHavePerSideBorder) ||
                    DeltaNeedsNodeLayoutEmit(seg.FalseBranch?.GetBreakpoint(bp)?.Base, canHavePerSideBorder))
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
            int inner = indent + 4;
            for (int i = 0; i < parsedClass.Segments.Count; i++)
            {
                ClassSegment seg = parsedClass.Segments[i];
                StyleDelta? tDelta = seg.Primary.GetBreakpoint(bp)?.Base;
                StyleDelta? tRtl = seg.Primary.RtlPeer?.GetBreakpoint(bp)?.Base;
                StyleDelta? fDelta = seg.FalseBranch?.GetBreakpoint(bp)?.Base;
                StyleDelta? fRtl = seg.FalseBranch?.RtlPeer?.GetBreakpoint(bp)?.Base;
                string segPrefix = patchPrefix + "_" + bpEnum + (parsedClass.IsMultiSegment ? "_S" + i.ToString(CultureInfo.InvariantCulture) : string.Empty);

                if (!seg.IsConditional)
                {
                    EmitNodeLayoutDeltaApply(segPrefix, tDelta, tRtl, nodeVar, canHavePerSideBorder, guardExpr: null, inner);
                }
                else
                {
                    string condVar = parsedClass.IsMultiSegment
                        ? $"__c{styleId.ToString(CultureInfo.InvariantCulture)}_{i.ToString(CultureInfo.InvariantCulture)}"
                        : $"__c{styleId.ToString(CultureInfo.InvariantCulture)}";
                    EmitNodeLayoutDeltaApply(segPrefix + "_T", tDelta, tRtl, nodeVar, canHavePerSideBorder, condVar, inner);
                    EmitNodeLayoutDeltaApply(segPrefix + "_F", fDelta, fRtl, nodeVar, canHavePerSideBorder, "!" + condVar, inner);
                }
            }

            AppendIndent(indent);
            _renderBody.AppendLine("}");
        }

        // 3. Dynamic Style="@expr" escape hatch (applied AFTER Class + responsive, BEFORE hover/focus/active).
        if (dynamicStyleExpr is not null)
        {
            AppendIndent(indent);
            _renderBody.Append("global::Ravia.RaviaStyleMerge.ApplyNodeLayout(ref b, ")
                .Append(nodeVar).Append(", ").Append(dynamicStyleExpr).AppendLine(");");
        }

        // 4. Interactive state variants (Hover -> Focus -> Active, unscoped then sm..xl).
        EmitInteractiveNodeLayoutPass(styleId, patchPrefix, "Hover", "IsHovered", parsedClass, nodeVar, canHavePerSideBorder, keyArg, indent);
        EmitInteractiveNodeLayoutPass(styleId, patchPrefix, "Focus", "IsFocused", parsedClass, nodeVar, canHavePerSideBorder, keyArg, indent);
        EmitInteractiveNodeLayoutPass(styleId, patchPrefix, "Active", "IsPressed", parsedClass, nodeVar, canHavePerSideBorder, keyArg, indent);
    }

    private void EmitInteractiveNodeLayoutPass(
        int styleId,
        string patchPrefix,
        string stateSuffix,
        string checkMethod,
        ParsedClassAttribute parsedClass,
        string nodeVar,
        bool canHavePerSideBorder,
        string keyArg,
        int indent)
    {
        bool hasAny = false;
        for (int i = 0; i < parsedClass.Segments.Count; i++)
        {
            ClassSegment seg = parsedClass.Segments[i];
            if (SpecStateNeedsNodeLayout(seg.Primary, stateSuffix, canHavePerSideBorder) ||
                (seg.FalseBranch is not null && SpecStateNeedsNodeLayout(seg.FalseBranch, stateSuffix, canHavePerSideBorder)))
            {
                hasAny = true;
                break;
            }
        }

        if (!hasAny)
        {
            return;
        }

        AppendIndent(indent);
        _renderBody.Append("if (b.").Append(checkMethod).Append("(selfId.Value, ").Append(keyArg).AppendLine("))");
        AppendIndent(indent);
        _renderBody.AppendLine("{");
        int inner = indent + 4;

        for (int i = 0; i < parsedClass.Segments.Count; i++)
        {
            ClassSegment seg = parsedClass.Segments[i];
            StyleDelta tDelta = SelectStateDelta(seg.Primary, stateSuffix);
            StyleDelta? tRtl = seg.Primary.RtlPeer is not null ? SelectStateDelta(seg.Primary.RtlPeer, stateSuffix) : null;
            StyleDelta? fDelta = seg.FalseBranch is not null ? SelectStateDelta(seg.FalseBranch, stateSuffix) : null;
            StyleDelta? fRtl = seg.FalseBranch?.RtlPeer is not null ? SelectStateDelta(seg.FalseBranch.RtlPeer, stateSuffix) : null;
            string segPrefix = patchPrefix + (parsedClass.IsMultiSegment ? "_S" + i.ToString(CultureInfo.InvariantCulture) : string.Empty) + "_" + stateSuffix;

            if (!seg.IsConditional)
            {
                EmitNodeLayoutDeltaApply(segPrefix, tDelta, tRtl, nodeVar, canHavePerSideBorder, guardExpr: null, inner);
            }
            else
            {
                string condVar = parsedClass.IsMultiSegment
                    ? $"__c{styleId.ToString(CultureInfo.InvariantCulture)}_{i.ToString(CultureInfo.InvariantCulture)}"
                    : $"__c{styleId.ToString(CultureInfo.InvariantCulture)}";
                EmitNodeLayoutDeltaApply(segPrefix + "_T", tDelta, tRtl, nodeVar, canHavePerSideBorder, condVar, inner);
                EmitNodeLayoutDeltaApply(segPrefix + "_F", fDelta, fRtl, nodeVar, canHavePerSideBorder, "!" + condVar, inner);
            }
        }

        for (int b = 0; b < OrderedBreakpoints.Length; b++)
        {
            (TailwindBreakpoint bp, string bpEnum) = OrderedBreakpoints[b];
            bool anyBp = false;
            for (int i = 0; i < parsedClass.Segments.Count; i++)
            {
                ClassSegment seg = parsedClass.Segments[i];
                if (DeltaNeedsNodeLayoutEmit(SelectBucketStateDelta(seg.Primary.GetBreakpoint(bp), stateSuffix), canHavePerSideBorder) ||
                    DeltaNeedsNodeLayoutEmit(SelectBucketStateDelta(seg.FalseBranch?.GetBreakpoint(bp), stateSuffix), canHavePerSideBorder))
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
            int bpInner = inner + 4;
            for (int i = 0; i < parsedClass.Segments.Count; i++)
            {
                ClassSegment seg = parsedClass.Segments[i];
                StyleDelta? tDelta = SelectBucketStateDelta(seg.Primary.GetBreakpoint(bp), stateSuffix);
                StyleDelta? tRtl = SelectBucketStateDelta(seg.Primary.RtlPeer?.GetBreakpoint(bp), stateSuffix);
                StyleDelta? fDelta = SelectBucketStateDelta(seg.FalseBranch?.GetBreakpoint(bp), stateSuffix);
                StyleDelta? fRtl = SelectBucketStateDelta(seg.FalseBranch?.RtlPeer?.GetBreakpoint(bp), stateSuffix);
                string segPrefix = patchPrefix + "_" + bpEnum + (parsedClass.IsMultiSegment ? "_S" + i.ToString(CultureInfo.InvariantCulture) : string.Empty) + "_" + stateSuffix;

                if (!seg.IsConditional)
                {
                    EmitNodeLayoutDeltaApply(segPrefix, tDelta, tRtl, nodeVar, canHavePerSideBorder, guardExpr: null, bpInner);
                }
                else
                {
                    string condVar = parsedClass.IsMultiSegment
                        ? $"__c{styleId.ToString(CultureInfo.InvariantCulture)}_{i.ToString(CultureInfo.InvariantCulture)}"
                        : $"__c{styleId.ToString(CultureInfo.InvariantCulture)}";
                    EmitNodeLayoutDeltaApply(segPrefix + "_T", tDelta, tRtl, nodeVar, canHavePerSideBorder, condVar, bpInner);
                    EmitNodeLayoutDeltaApply(segPrefix + "_F", fDelta, fRtl, nodeVar, canHavePerSideBorder, "!" + condVar, bpInner);
                }
            }

            AppendIndent(inner);
            _renderBody.AppendLine("}");
        }

        AppendIndent(indent);
        _renderBody.AppendLine("}");
    }

    private static bool SpecStateNeedsNodeLayout(CompiledStyleSpec spec, string stateSuffix, bool canHavePerSideBorder)
    {
        if (DeltaNeedsNodeLayoutEmit(SelectStateDelta(spec, stateSuffix), canHavePerSideBorder))
        {
            return true;
        }

        for (int b = 0; b < OrderedBreakpoints.Length; b++)
        {
            if (DeltaNeedsNodeLayoutEmit(SelectBucketStateDelta(spec.GetBreakpoint(OrderedBreakpoints[b].Breakpoint), stateSuffix), canHavePerSideBorder))
            {
                return true;
            }
        }

        return false;
    }

    private static bool DeltaNeedsNodeLayoutEmit(StyleDelta? d, bool canHavePerSideBorder) =>
        d is not null &&
        (d.HasAnyPerSideBorder ||
         d.TextAlignPhysical.HasValue ||
         (canHavePerSideBorder && d.UniformBorderClearsPerSide));

    private void EmitNodeLayoutDeltaApply(
        string methodName,
        StyleDelta? ltrDelta,
        StyleDelta? rtlDelta,
        string nodeVar,
        bool canHavePerSideBorder,
        string? guardExpr,
        int indent)
    {
        if (!DeltaNeedsNodeLayoutEmit(ltrDelta, canHavePerSideBorder))
        {
            return;
        }

        StyleDelta d = ltrDelta!;
        bool clearsPerSide = canHavePerSideBorder && d.UniformBorderClearsPerSide;
        bool hasPatch = d.HasAnyPerSideBorder || d.TextAlignPhysical.HasValue;

        if (guardExpr is not null)
        {
            AppendIndent(indent);
            _renderBody.Append("if (").Append(guardExpr).AppendLine(")");
            AppendIndent(indent);
            _renderBody.AppendLine("{");
            indent += 4;
        }

        if (clearsPerSide)
        {
            AppendIndent(indent);
            _renderBody.Append("b.ClearNodePerSideBorders(").Append(nodeVar).AppendLine(");");
        }

        if (hasPatch)
        {
            bool emitDual = rtlDelta is not null && d.HasLogicalDirectionTokens && d.HasAnyPerSideBorder;
            if (emitDual)
            {
                StyleCodeEmitter.EmitNodeLayoutPatchMethod(_styleMethods, methodName, d, includeDirection: false);
                StyleCodeEmitter.EmitNodeLayoutPatchMethod(_styleMethods, methodName + "_Rtl", rtlDelta!, includeDirection: false);
                AppendIndent(indent);
                _renderBody.Append("b.ApplyNodeLayoutPatch(").Append(nodeVar)
                    .Append(", b.IsRtl ? ").Append(methodName).Append("_Rtl() : ")
                    .Append(methodName).AppendLine("());");
            }
            else if (StyleCodeEmitter.TryFormatStaticNodeLayoutPatchExpr(d, includeDirection: false, out string patchExpr))
            {
                AppendIndent(indent);
                _renderBody.Append("b.ApplyNodeLayoutPatch(").Append(nodeVar)
                    .Append(", ").Append(patchExpr).AppendLine(");");
            }
        }

        if (guardExpr is not null)
        {
            AppendIndent(indent - 4);
            _renderBody.AppendLine("}");
        }
    }

    private void EmitInheritedTextAlignPhysicalAttachment(string? nodeVar, int indent)
    {
        if (nodeVar is null || _nodeExtScopes.Count == 0)
        {
            return;
        }

        NodeExtScopeFrame parent = _nodeExtScopes[_nodeExtScopes.Count - 1];
        if (parent.DynamicTextAlignPhysicalVar is not null)
        {
            AppendIndent(indent);
            _renderBody.Append("if (").Append(parent.DynamicTextAlignPhysicalVar)
                .Append(".HasValue) { b.ApplyNodeLayoutPatch(").Append(nodeVar)
                .Append(", global::Ravia.NodeLayoutPatch.ForTextAlignPhysical(")
                .Append(parent.DynamicTextAlignPhysicalVar).AppendLine(".Value)); }");
        }
        else if (parent.StaticTextAlignPhysical.HasValue)
        {
            AppendIndent(indent);
            _renderBody.Append("b.ApplyNodeLayoutPatch(").Append(nodeVar)
                .Append(", global::Ravia.NodeLayoutPatch.ForTextAlignPhysical(")
                .Append(parent.StaticTextAlignPhysical.Value ? "true" : "false").AppendLine("));");
        }
    }

    private string? EmitDynamicTextAlignPhysicalScopeLocal(
        int styleId,
        ParsedClassAttribute parsedClass,
        string? dynamicStyleExpr,
        int indent)
    {
        NodeExtScopeFrame parent = _nodeExtScopes.Count > 0 ? _nodeExtScopes[_nodeExtScopes.Count - 1] : default;
        if (!parsedClass.HasAnyTextAlignPhysical &&
            dynamicStyleExpr is null &&
            !parent.StaticTextAlignPhysical.HasValue &&
            parent.DynamicTextAlignPhysicalVar is null)
        {
            return null;
        }

        string physVar = "__phys" + styleId.ToString(CultureInfo.InvariantCulture);
        AppendIndent(indent);
        _renderBody.Append("bool? ").Append(physVar).Append(" = ");
        if (parent.DynamicTextAlignPhysicalVar is not null)
        {
            _renderBody.Append(parent.DynamicTextAlignPhysicalVar).AppendLine(";");
        }
        else if (parent.StaticTextAlignPhysical.HasValue)
        {
            _renderBody.AppendLine(parent.StaticTextAlignPhysical.Value ? "true;" : "false;");
        }
        else
        {
            _renderBody.AppendLine("null;");
        }

        for (int i = 0; i < parsedClass.Segments.Count; i++)
        {
            ClassSegment seg = parsedClass.Segments[i];
            if (!seg.IsConditional)
            {
                if (seg.Primary.Base.TextAlignPhysical.HasValue)
                {
                    AppendIndent(indent);
                    _renderBody.Append(physVar).Append(" = ").Append(seg.Primary.Base.TextAlignPhysical.Value ? "true" : "false").AppendLine(";");
                }
            }
            else
            {
                string condExpr = "(" + seg.ConditionExpression + ")";
                if (seg.Primary.Base.TextAlignPhysical.HasValue)
                {
                    AppendIndent(indent);
                    _renderBody.Append("if (").Append(condExpr).Append(") { ").Append(physVar).Append(" = ")
                        .Append(seg.Primary.Base.TextAlignPhysical.Value ? "true" : "false").AppendLine("; }");
                }

                if (seg.FalseBranch?.Base.TextAlignPhysical.HasValue == true)
                {
                    AppendIndent(indent);
                    _renderBody.Append("if (!").Append(condExpr).Append(") { ").Append(physVar).Append(" = ")
                        .Append(seg.FalseBranch.Base.TextAlignPhysical.Value ? "true" : "false").AppendLine("; }");
                }
            }
        }

        for (int b = 0; b < OrderedBreakpoints.Length; b++)
        {
            (TailwindBreakpoint bp, string bpEnum) = OrderedBreakpoints[b];
            for (int i = 0; i < parsedClass.Segments.Count; i++)
            {
                ClassSegment seg = parsedClass.Segments[i];
                bool? tVal = seg.Primary.GetBreakpoint(bp)?.Base.TextAlignPhysical;
                bool? fVal = seg.FalseBranch?.GetBreakpoint(bp)?.Base.TextAlignPhysical;
                if (!tVal.HasValue && !fVal.HasValue) continue;
                AppendIndent(indent);
                _renderBody.Append("if (b.IsBreakpointActive(global::Ravia.ResponsiveBreakpoints.").Append(bpEnum).AppendLine("))");
                AppendIndent(indent);
                _renderBody.AppendLine("{");
                if (!seg.IsConditional && tVal.HasValue)
                {
                    AppendIndent(indent + 4);
                    _renderBody.Append(physVar).Append(" = ").Append(tVal.Value ? "true" : "false").AppendLine(";");
                }
                else if (seg.IsConditional)
                {
                    string condExpr = "(" + seg.ConditionExpression + ")";
                    if (tVal.HasValue)
                    {
                        AppendIndent(indent + 4);
                        _renderBody.Append("if (").Append(condExpr).Append(") { ").Append(physVar).Append(" = ").Append(tVal.Value ? "true" : "false").AppendLine("; }");
                    }

                    if (fVal.HasValue)
                    {
                        AppendIndent(indent + 4);
                        _renderBody.Append("if (!").Append(condExpr).Append(") { ").Append(physVar).Append(" = ").Append(fVal.Value ? "true" : "false").AppendLine("; }");
                    }
                }

                AppendIndent(indent);
                _renderBody.AppendLine("}");
            }
        }

        if (dynamicStyleExpr is not null)
        {
            EnsureTextAlignPhysicalHelpersEmitted();
            AppendIndent(indent);
            _renderBody.Append(physVar).Append(" = __RaviaResolveTextAlignPhysical(")
                .Append(dynamicStyleExpr).Append(", ").Append(physVar).AppendLine(");");
        }

        return physVar;
    }

    private static string FormatDualCallExpr(string methodName, bool hasRtl, string ltrArgs, string rtlArgs) =>
        hasRtl
            ? $"(b.IsRtl ? {methodName}_Rtl({rtlArgs}) : {methodName}({ltrArgs}))"
            : $"{methodName}({ltrArgs})";
}
