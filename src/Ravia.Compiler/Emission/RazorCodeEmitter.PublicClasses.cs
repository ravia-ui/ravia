using System.Globalization;
using System.Text;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private StylesheetPublicClassCatalog _publicClasses;
    private bool _emittedPublicClassDynHelper;
    private HashSet<int>? _emittedPublicClassBufSizes;

    private ParsedClassAttribute ParseClassAttr(RazorAttributeNode attr)
    {
        SourceSpan span = attr.ValueSpan.Length > 0 ? attr.ValueSpan : attr.Span;
        ParsedClassAttribute parsed = TailwindParser.ParseClassAttribute(
            attr.Value,
            span,
            _diagnostics,
            _customTheme,
            _publicClasses);
        parsed.AttributeSpan = attr.Span;
        return parsed;
    }

    private string EmitStyledPrimitiveResolution(
        int styleId,
        string prefix,
        ParsedClassAttribute parsedClass,
        in PrimitiveStyleSelectorAttrs selectors,
        bool isButton,
        bool isContainer,
        bool isText,
        string keyArg,
        int indent,
        string? dynamicStyleExpr,
        SourceSpan dynamicStyleSpan,
        string? initialDirection,
        bool inheritTextColorOnly)
    {
        string id = styleId.ToString(CultureInfo.InvariantCulture);
        string styleVar = "__s" + id;
        string baseVar = "__pcBase" + id;
        string resolvedVar = "__pcResolved" + id;

        // R8: Primitive elements do not carry a runtime Disabled state flag, so public-class disabled: rules can never apply.
        if (parsedClass.HasAnyPublicClassDisabled)
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV098",
                parsedClass.AttributeSpan,
                "Class",
                "Public stylesheet class contains 'disabled:' rules, which cannot be applied on primitive elements. Move 'disabled:' rules onto a styled component target or remove them from the public class."));
        }

        // 1. Hoist conditional booleans once and push any dir-* scope before resolving styles.
        string?[] condVars = HoistPublicClassConditionVars(id, parsedClass, indent, emitLineDirectives: true);
        EmitElementDirectionScopeIfNeeded(styleId, parsedClass, condVars, indent);

        // 2. Seed structural base Style + inherited text/icon scope defaults BEFORE ResolveRoot
        //    so ancestor defaults never overwrite public-class typography.
        AppendIndent(indent);
        _renderBody.Append("global::Ravia.Style ").Append(baseVar).Append(" = ")
            .Append(isButton ? "global::Ravia.FrameBuilder.ButtonDefaultStyle" : "global::Ravia.Style.Default")
            .AppendLine(";");
        if (initialDirection is not null)
        {
            AppendIndent(indent);
            _renderBody.Append(baseVar).Append(".Direction = global::Ravia.FlexDirection.").Append(initialDirection).AppendLine(";");
        }

        if (isContainer || isText)
        {
            EmitFullInheritedTextSeed(baseVar, indent);
        }
        else if (inheritTextColorOnly && _textStyleScopes.Count > 0)
        {
            TextStyleScopeFrame parent = _textStyleScopes[_textStyleScopes.Count - 1];
            if (parent.DynamicTextColorVar is not null)
            {
                AppendIndent(indent);
                _renderBody.Append(baseVar).Append(".TextColor = ").Append(parent.DynamicTextColorVar).AppendLine(".TextColor;");
            }
            else if (parent.StaticTextColor.HasValue)
            {
                AppendIndent(indent);
                _renderBody.Append(baseVar).Append(".TextColor = ");
                StyleCodeEmitter.AppendColorToken(_renderBody, parent.StaticTextColor.Value);
                _renderBody.AppendLine(";");
            }
        }

        // 3. Gather active interactive flags and responsive breakpoint bucket only when needed (0 B GC).
        string condFlagsExpr = EmitActiveConditionFlagsExpr(id, parsedClass, in selectors, keyArg, indent);
        string bpExpr = EmitActiveBreakpointExpr(id, parsedClass, in selectors, indent);

        string targetExpr = selectors.TargetHash != 0UL
            ? FormatStyleTargetIdLiteral(selectors.TargetHash)
            : "global::Ravia.StyleTargetId.None";
        string variantExpr = selectors.VariantExpr ?? "global::Ravia.StyleVariantId.None";
        string unstyledExpr = selectors.UnstyledExpr ?? "false";

        if (selectors.VariantNeedsDirective)
        {
            string varLocal = "__pcVar" + id;
            AppendLineDirective(_renderBody, selectors.VariantSpan);
            AppendIndent(indent);
            _renderBody.Append("global::Ravia.StyleVariantId ").Append(varLocal).Append(" = ").Append(variantExpr).AppendLine(";");
            AppendLineHidden(_renderBody);
            variantExpr = varLocal;
        }

        if (selectors.UnstyledNeedsDirective)
        {
            string unsLocal = "__pcUns" + id;
            AppendLineDirective(_renderBody, selectors.UnstyledSpan);
            AppendIndent(indent);
            _renderBody.Append("bool ").Append(unsLocal).Append(" = ").Append(unstyledExpr).AppendLine(";");
            AppendLineHidden(_renderBody);
            unstyledExpr = unsLocal;
        }

        string ctxVar = "__pcCtx" + id;
        AppendIndent(indent);
        _renderBody.Append("global::Ravia.ComponentStyleContext ").Append(ctxVar)
            .Append(" = b.GetComponentStyle(").Append(targetExpr)
            .Append(", ").Append(variantExpr)
            .Append(", ").Append(unstyledExpr)
            .Append(", ").Append(condFlagsExpr)
            .Append(", ").Append(bpExpr).AppendLine(");");

        // 4. Collect active public class IDs without stackalloc (0 B GC) and resolve against local overrides/buckets.
        string publicClassArg = parsedClass.HasAnyPublicClass
            ? EmitPublicClassArg(id, parsedClass, condVars, indent)
            : "global::Ravia.StyleClassId.None";

        // R3 + Critical #3: Check active provider, target (base/scope/variant/scoped-variant), public classes, & breakpoint
        // at runtime for focus rules before deciding default focus ring suppression.
        if (parsedClass.HasAnyPublicClassFocus || selectors.HasTargetFocusHint)
        {
            EnsureStyleFocusHelper();
            AppendIndent(indent);
            _renderBody.Append("bool __pcHasFocus").Append(id)
                .Append(" = __HasActiveStyleFocus(in ").Append(ctxVar)
                .Append(", ").Append(publicClassArg).AppendLine(");");
        }

        // 5. Merge dynamic Style="@expr" BEFORE interactive states (R4) and resolve split local gradients piecewise (R5).
        bool hasDynamicStyle = dynamicStyleExpr is not null;
        bool hasMotion = parsedClass.HasAnyMotionDirective;
        bool omitLocalGradient = parsedClass.HasSplitLocalGradient;
        if (hasDynamicStyle)
        {
            EnsurePublicClassDynStyleHelper();
            string bucketsVar;
            if (parsedClass.HasAnyLocalStyleTokens)
            {
                string structName = "LocalStyleBuckets_" + id;
                bucketsVar = "__pcBuckets" + id;
                EmitLocalStyleBucketsStruct(structName, prefix, parsedClass, condVars, omitLocalGradient, out string ctorArgs);
                AppendIndent(indent);
                _renderBody.Append(structName).Append(' ').Append(bucketsVar).Append(" = new ").Append(structName)
                    .Append('(').Append(ctorArgs).AppendLine(");");
            }
            else
            {
                bucketsVar = "__pcEmptyBuckets" + id;
                AppendIndent(indent);
                _renderBody.Append("__PcEmptyLocalBuckets ").Append(bucketsVar).AppendLine(" = default;");
            }

            string dynVar = "__pcDyn" + id;
            AppendLineDirective(_renderBody, dynamicStyleSpan);
            AppendIndent(indent);
            _renderBody.Append("var ").Append(dynVar).Append(" = (").Append(dynamicStyleExpr).AppendLine(");");
            AppendLineHidden(_renderBody);
            AppendIndent(indent);
            _renderBody.Append("global::Ravia.Style ").Append(styleVar)
                .Append(" = __ResolvePublicClassWithDyn(ref b, in ").Append(ctxVar)
                .Append(", in ").Append(baseVar)
                .Append(", ref ").Append(bucketsVar)
                .Append(", ").Append(publicClassArg)
                .Append(", in ").Append(dynVar)
                .Append(", hasMotion: ").Append(hasMotion ? "true" : "false")
                .Append(", out global::Ravia.StyleOverride ").Append(resolvedVar).AppendLine(");");
        }
        else
        {
            if (!parsedClass.HasAnyInteractiveVariant && !parsedClass.HasAnyResponsive)
            {
                string localOvVar = "__pcLocal" + id;
                string localOvExpr = parsedClass.HasAnyLocalStyleTokens
                    ? EmitParsedStyleOverrideExpression(parsedClass, indent, existingCondVars: condVars, omitGradient: omitLocalGradient)
                    : "global::Ravia.StyleOverride.None";
                AppendIndent(indent);
                _renderBody.Append("global::Ravia.StyleOverride ").Append(localOvVar).Append(" = ").Append(localOvExpr).AppendLine(";");
                AppendIndent(indent);
                _renderBody.Append("global::Ravia.StyleOverride ").Append(resolvedVar).Append(" = ")
                    .Append(ctxVar).Append(".ResolveRoot(global::Ravia.StyleOverride.None, in ").Append(localOvVar)
                    .Append(", ").Append(publicClassArg).AppendLine(", out _);");
            }
            else
            {
                string structName = "LocalStyleBuckets_" + id;
                string bucketsVar = "__pcBuckets" + id;
                EmitLocalStyleBucketsStruct(structName, prefix, parsedClass, condVars, omitLocalGradient, out string ctorArgs);
                AppendIndent(indent);
                _renderBody.Append(structName).Append(' ').Append(bucketsVar).Append(" = new ").Append(structName)
                    .Append('(').Append(ctorArgs).AppendLine(");");
                AppendIndent(indent);
                _renderBody.Append("global::Ravia.StyleOverride ").Append(resolvedVar).Append(" = ")
                    .Append(ctxVar).Append(".ResolveRoot(global::Ravia.StyleOverride.None, ref ").Append(bucketsVar)
                    .Append(", ").Append(publicClassArg).AppendLine(", out _);");
            }

            if (hasMotion)
            {
                // Motion attaches the final VisualEffect once below, avoiding a wasted arena VisualEffect slot.
                AppendIndent(indent);
                _renderBody.Append("global::Ravia.Style ").Append(styleVar).Append(" = ")
                    .Append(resolvedVar).Append(".Apply(in ").Append(baseVar).AppendLine(");");
            }
            else
            {
                AppendIndent(indent);
                _renderBody.Append("global::Ravia.Style ").Append(styleVar).Append(" = b.BuildStyle(in ")
                    .Append(baseVar).Append(", in ").Append(resolvedVar).AppendLine(");");
            }
        }

        if (hasMotion)
        {
            string fxVar = "__fx" + id;
            string hasFxVar = "__hasFx" + id;
            AppendIndent(indent);
            _renderBody.Append("global::Ravia.VisualEffect ").Append(fxVar).AppendLine(" = global::Ravia.VisualEffect.Identity;");
            AppendIndent(indent);
            _renderBody.Append("bool ").Append(hasFxVar).AppendLine(" = false;");
            AppendIndent(indent);
            _renderBody.Append("if (").Append(resolvedVar).Append(".HasVisualEffect) { ")
                .Append(resolvedVar).Append(".ApplyVisualEffectTo(ref ").Append(fxVar).Append("); ")
                .Append(hasFxVar).AppendLine(" = true; }");

            EmitMotionDirectives(styleId, parsedClass, condVars, styleVar, fxVar, hasFxVar, keyArg, indent);

            AppendIndent(indent);
            _renderBody.Append("if (").Append(hasFxVar).Append(") { b.AttachVisualEffect(ref ")
                .Append(styleVar).Append(", in ").Append(fxVar).AppendLine("); }");
        }

        return "in " + styleVar;
    }

    private void EmitPublicClassNodeChannels(
        int styleId,
        ParsedClassAttribute parsedClass,
        string keyArg,
        string nodeVar,
        int indent,
        string? heroKeyExpr,
        bool isTextNode,
        bool hasDynamicStyle)
    {
        EmitHeroKeyRegistrationIfNeeded(heroKeyExpr, nodeVar, indent);

        // Apply inherited physical text alignment BEFORE ApplyStyleChannels so explicit public-class/local
        // text-left/text-right overrides win cleanly.
        if (isTextNode && HasInheritedTextAlignPhysical)
        {
            EmitInheritedTextAlignPhysicalAttachment(nodeVar, indent);
        }

        // __pcResolvedN already holds public-class -> local-class -> dynamic StyleOverride channels
        // (NodeExt incl. CursorStyle, Gradient, Effects, LayoutPatch, FxPatch) in exact cascade order.
        AppendIndent(indent);
        _renderBody.Append("b.ApplyStyleChannels(").Append(nodeVar)
            .Append(", in __pcResolved").Append(styleId.ToString(CultureInfo.InvariantCulture)).AppendLine(");");

        // R5: Compose split local gradients piecewise (Base -> sm..xl -> dyn -> Hover/Focus/Active).
        EmitPublicClassSplitGradientIfNeeded(styleId, parsedClass, keyArg, nodeVar, hasDynamicStyle, indent);

        if (parsedClass.HasAnyLayoutTransition)
        {
            EmitFlipLayoutRegistrationIfNeeded(styleId, parsedClass, keyArg, nodeVar, indent);
        }
    }

    private bool TryEmitInheritedNodeExtForPublicClassText(int styleId, int indent, out string? extVar)
    {
        if (!HasInheritedNodeExt)
        {
            extVar = null;
            return false;
        }

        extVar = "__ext" + styleId.ToString(CultureInfo.InvariantCulture);
        EmitSeededInheritedNodeExtLocal(extVar, indent);
        return true;
    }

    private bool PushPublicClassNodeExtScope(int styleId, int indent)
    {
        string id = styleId.ToString(CultureInfo.InvariantCulture);
        string extVar = "__ext" + id + "_ScopeExt";
        EmitSeededInheritedNodeExtLocal(extVar, indent);

        AppendIndent(indent);
        _renderBody.Append("if (__pcResolved").Append(id).Append(".HasNodeExt) { __pcResolved").Append(id)
            .Append(".ApplyNodeExtTo(ref ").Append(extVar).AppendLine("); }");
        AppendIndent(indent);
        _renderBody.Append(extVar).AppendLine(".SetCustomAspectRatio(null);");
        AppendIndent(indent);
        _renderBody.Append(extVar).AppendLine(".CursorStyle = global::Ravia.CursorStyle.Auto;");

        string physVar = "__tap" + id + "_Scope";
        NodeExtScopeFrame parent = _nodeExtScopes.Count > 0 ? _nodeExtScopes[_nodeExtScopes.Count - 1] : default;
        string initialPhys = parent.DynamicTextAlignPhysicalVar is not null
            ? parent.DynamicTextAlignPhysicalVar
            : parent.StaticTextAlignPhysical.HasValue
                ? (parent.StaticTextAlignPhysical.Value ? "true" : "false")
                : "null";
        AppendIndent(indent);
        _renderBody.Append("bool? ").Append(physVar).Append(" = ").Append(initialPhys).AppendLine(";");
        AppendIndent(indent);
        _renderBody.Append("if ((__pcResolved").Append(id).Append(".LayoutPatch.Mask & global::Ravia.NodeLayoutPatchMask.TextAlignPhysical) != 0) ")
            .Append(physVar).Append(" = ((global::Ravia.NodeLayoutFlags)__pcResolved").Append(id)
            .AppendLine(".LayoutPatch.Flags & global::Ravia.NodeLayoutFlags.TextAlignPhysical) != 0;");

        _nodeExtScopes.Add(new NodeExtScopeFrame(extVar, null, null, null, null, null, null, null, null, null, physVar));
        return true;
    }

    private void EmitSeededInheritedNodeExtLocal(string extVar, int indent)
    {
        NodeExtScopeFrame parent = _nodeExtScopes.Count > 0 ? _nodeExtScopes[_nodeExtScopes.Count - 1] : default;
        AppendIndent(indent);
        if (parent.DynamicVar is not null)
        {
            _renderBody.Append("global::Ravia.NodeExt ").Append(extVar).Append(" = ").Append(parent.DynamicVar).AppendLine(";");
        }
        else if (parent.HasAny)
        {
            _renderBody.Append("global::Ravia.NodeExt ").Append(extVar).AppendLine(" = default;");
            var inheritedDelta = new StyleDelta
            {
                FontFamily = parent.FontFamily,
                Italic = parent.Italic,
                Underline = parent.Underline,
                Strikethrough = parent.Strikethrough,
                TabularNums = parent.TabularNums,
                IgnoreTextScale = parent.IgnoreTextScale,
                TextAlign = parent.TextAlign,
                LetterSpacingPx = parent.LetterSpacingPx,
            };
            AppendIndent(indent);
            StyleCodeEmitter.AppendNodeExtPatchExpr(_renderBody, inheritedDelta);
            _renderBody.Append(".ApplyTo(ref ").Append(extVar).AppendLine(");");
        }
        else
        {
            _renderBody.Append("global::Ravia.NodeExt ").Append(extVar).AppendLine(" = default;");
        }
    }

    private string?[] HoistPublicClassConditionVars(
        string id,
        ParsedClassAttribute parsedClass,
        int indent,
        bool emitLineDirectives,
        string varPrefix = "__c")
    {
        var condVars = new string?[parsedClass.Segments.Count];
        if (!parsedClass.IsMultiSegment && parsedClass.IsConditional)
        {
            string condVar = varPrefix + id;
            condVars[0] = condVar;
            if (emitLineDirectives) AppendLineDirective(_renderBody, parsedClass.ConditionSpan);
            AppendIndent(indent);
            _renderBody.Append("bool ").Append(condVar).Append(" = (").Append(parsedClass.ConditionExpression).AppendLine(");");
            if (emitLineDirectives) AppendLineHidden(_renderBody);
        }
        else if (parsedClass.IsMultiSegment)
        {
            for (int i = 0; i < parsedClass.Segments.Count; i++)
            {
                ClassSegment seg = parsedClass.Segments[i];
                if (!seg.IsConditional) continue;
                string cVar = $"{varPrefix}{id}_{i.ToString(CultureInfo.InvariantCulture)}";
                condVars[i] = cVar;
                if (emitLineDirectives) AppendLineDirective(_renderBody, seg.ConditionSpan);
                AppendIndent(indent);
                _renderBody.Append("bool ").Append(cVar).Append(" = (").Append(seg.ConditionExpression).AppendLine(");");
                if (emitLineDirectives) AppendLineHidden(_renderBody);
            }
        }

        return condVars;
    }

    private string EmitActiveConditionFlagsExpr(
        string id,
        ParsedClassAttribute parsedClass,
        in PrimitiveStyleSelectorAttrs selectors,
        string keyArg,
        int indent)
    {
        bool needsTargetCond = !selectors.IsUnstyledLiteralTrue &&
            (selectors.EffectiveTargetHoverOrActive ||
             selectors.EffectiveTargetFocus ||
             (!_publicClasses.HasStylesheets && selectors.UsesStyleProvider));
        bool needsCond = parsedClass.HasAnyInteractiveVariant ||
                         parsedClass.HasAnyPublicClassHoverOrActive ||
                         parsedClass.HasAnyPublicClassFocus ||
                         needsTargetCond;
        if (!needsCond)
        {
            return "global::Ravia.StyleConditionFlags.None";
        }

        string varName = "__pcCond" + id;
        AppendIndent(indent);
        _renderBody.Append("global::Ravia.StyleConditionFlags ").Append(varName).AppendLine(" = global::Ravia.StyleConditionFlags.None;");
        AppendIndent(indent);
        _renderBody.Append("if (b.IsHovered(selfId.Value, ").Append(keyArg).Append(")) ").Append(varName).AppendLine(" |= global::Ravia.StyleConditionFlags.Hover;");
        AppendIndent(indent);
        _renderBody.Append("if (b.IsFocused(selfId.Value, ").Append(keyArg).Append(")) ").Append(varName).AppendLine(" |= global::Ravia.StyleConditionFlags.Focus;");
        AppendIndent(indent);
        _renderBody.Append("if (b.IsPressed(selfId.Value, ").Append(keyArg).Append(")) ").Append(varName).AppendLine(" |= global::Ravia.StyleConditionFlags.Active;");
        return varName;
    }

    private string EmitActiveBreakpointExpr(string id, ParsedClassAttribute parsedClass, int indent)
    {
        PrimitiveStyleSelectorAttrs empty = default;
        return EmitActiveBreakpointExpr(id, parsedClass, in empty, indent);
    }

    private string EmitActiveBreakpointExpr(
        string id,
        ParsedClassAttribute parsedClass,
        in PrimitiveStyleSelectorAttrs selectors,
        int indent)
    {
        bool needsLocalOrPublicBp = parsedClass.HasAnyResponsive || parsedClass.HasAnyPublicClassResponsive;
        bool needsTargetBp = !selectors.IsUnstyledLiteralTrue &&
            (selectors.TargetHints.HasResponsive ||
             (!_publicClasses.HasStylesheets && selectors.UsesStyleProvider));

        if (!needsLocalOrPublicBp && !needsTargetBp)
        {
            return "global::Ravia.StyleBreakpointBucket.None";
        }

        if (!needsLocalOrPublicBp && !_publicClasses.HasStylesheets)
        {
            return "(b.ActiveStyleProvider is not null ? b.GetActiveBreakpointBucket() : global::Ravia.StyleBreakpointBucket.None)";
        }

        string varName = "__pcBp" + id;
        AppendIndent(indent);
        _renderBody.Append("global::Ravia.StyleBreakpointBucket ").Append(varName).AppendLine(" =");
        AppendIndent(indent + 4);
        _renderBody.AppendLine("b.IsBreakpointActive(global::Ravia.ResponsiveBreakpoints.Xl) ? global::Ravia.StyleBreakpointBucket.Xl :");
        AppendIndent(indent + 4);
        _renderBody.AppendLine("b.IsBreakpointActive(global::Ravia.ResponsiveBreakpoints.Lg) ? global::Ravia.StyleBreakpointBucket.Lg :");
        AppendIndent(indent + 4);
        _renderBody.AppendLine("b.IsBreakpointActive(global::Ravia.ResponsiveBreakpoints.Md) ? global::Ravia.StyleBreakpointBucket.Md :");
        AppendIndent(indent + 4);
        _renderBody.AppendLine("b.IsBreakpointActive(global::Ravia.ResponsiveBreakpoints.Sm) ? global::Ravia.StyleBreakpointBucket.Sm :");
        AppendIndent(indent + 4);
        _renderBody.AppendLine("global::Ravia.StyleBreakpointBucket.None;");
        return varName;
    }

    private string EmitPublicClassArg(string id, ParsedClassAttribute parsedClass, string?[] condVars, int indent)
    {
        // Fast path: single unconditional or single conditional public class (0 buffer, 0 stackalloc).
        if (TryBuildSinglePublicClassExpr(parsedClass, condVars, out string? singleExpr) && singleExpr is not null)
        {
            return singleExpr;
        }

        if (!parsedClass.HasConditionals && !parsedClass.IsMultiSegment)
        {
            List<PublicClassRef> list = parsedClass.Primary.PublicClasses!;
            string spanVar = "__pcSpan" + id;
            AppendIndent(indent);
            _renderBody.Append("global::System.ReadOnlySpan<global::Ravia.StyleClassId> ").Append(spanVar).Append(" = [");
            for (int i = 0; i < list.Count; i++)
            {
                if (i > 0) _renderBody.Append(", ");
                _renderBody.Append(FormatStyleClassIdLiteral(list[i].Hash));
            }

            _renderBody.AppendLine("];");
            return spanVar;
        }

        // Loop-safe fixed-size [InlineArray] buffer (0 B GC, constant stack frame in @foreach/@for, zero CA2014).
        int maxCount = 0;
        for (int i = 0; i < parsedClass.Segments.Count; i++)
        {
            ClassSegment seg = parsedClass.Segments[i];
            int tCount = seg.Primary.PublicClasses?.Count ?? 0;
            int fCount = seg.FalseBranch?.PublicClasses?.Count ?? 0;
            maxCount += Math.Max(tCount, fCount);
        }

        int bufSize = Math.Max(1, maxCount);
        string inlineType = EnsurePublicClassInlineBuf(bufSize);
        string arrVar = "__pcArr" + id;
        string bufVar = "__pcBuf" + id;
        string lenVar = "__pcLen" + id;
        AppendIndent(indent);
        _renderBody.Append(inlineType).Append(' ').Append(arrVar).AppendLine(" = default;");
        AppendIndent(indent);
        _renderBody.Append("global::System.Span<global::Ravia.StyleClassId> ").Append(bufVar)
            .Append(" = ").Append(arrVar).AppendLine(";");
        AppendIndent(indent);
        _renderBody.Append("int ").Append(lenVar).AppendLine(" = 0;");

        for (int i = 0; i < parsedClass.Segments.Count; i++)
        {
            ClassSegment seg = parsedClass.Segments[i];
            if (!seg.IsConditional)
            {
                EmitAppendPublicClasses(seg.Primary.PublicClasses, bufVar, lenVar, indent);
            }
            else
            {
                bool hasT = seg.Primary.HasPublicClasses;
                bool hasF = seg.FalseBranch?.HasPublicClasses ?? false;
                if (hasT)
                {
                    AppendIndent(indent);
                    _renderBody.Append("if (").Append(condVars[i]!).AppendLine(")");
                    AppendIndent(indent);
                    _renderBody.AppendLine("{");
                    EmitAppendPublicClasses(seg.Primary.PublicClasses, bufVar, lenVar, indent + 4);
                    AppendIndent(indent);
                    _renderBody.AppendLine("}");
                }

                if (hasF)
                {
                    AppendIndent(indent);
                    _renderBody.Append(hasT ? "else" : $"if (!{condVars[i]!})").AppendLine();
                    AppendIndent(indent);
                    _renderBody.AppendLine("{");
                    EmitAppendPublicClasses(seg.FalseBranch!.PublicClasses, bufVar, lenVar, indent + 4);
                    AppendIndent(indent);
                    _renderBody.AppendLine("}");
                }
            }
        }

        return $"(global::System.ReadOnlySpan<global::Ravia.StyleClassId>){bufVar}.Slice(0, {lenVar})";
    }

    private void EmitAppendPublicClasses(List<PublicClassRef>? list, string bufVar, string lenVar, int indent)
    {
        if (list is null) return;
        for (int i = 0; i < list.Count; i++)
        {
            AppendIndent(indent);
            _renderBody.Append(bufVar).Append('[').Append(lenVar).Append("++] = ")
                .Append(FormatStyleClassIdLiteral(list[i].Hash)).AppendLine(";");
        }
    }

    private string EnsurePublicClassInlineBuf(int size)
    {
        string typeName = "__PcInlineBuf_" + size.ToString(CultureInfo.InvariantCulture);
        _emittedPublicClassBufSizes ??= new HashSet<int>();
        if (_emittedPublicClassBufSizes.Add(size))
        {
            _styleMethods.Append("    [global::System.Runtime.CompilerServices.InlineArray(")
                .Append(size.ToString(CultureInfo.InvariantCulture)).AppendLine(")]");
            _styleMethods.Append("    private struct ").AppendLine(typeName);
            _styleMethods.AppendLine("    {");
            _styleMethods.AppendLine("        private global::Ravia.StyleClassId _e0;");
            _styleMethods.AppendLine("    }");
        }

        return typeName;
    }

    private void EmitLocalStyleBucketsStruct(
        string structName,
        string prefix,
        ParsedClassAttribute parsedClass,
        string?[] condVars,
        bool omitGradient,
        out string ctorArgs)
    {
        bool anySafe = false;
        bool anyLogical = false;
        foreach (CompiledStyleSpec spec in parsedClass.AllSpecs())
        {
            if (spec.RtlPeer is not null) anyLogical = true;
            foreach (StyleDelta d in spec.AllDeltas())
            {
                if (d.HasAnySafePadding) anySafe = true;
            }
        }

        var condIndices = new List<int>();
        for (int i = 0; i < condVars.Length; i++)
        {
            if (condVars[i] is not null && SegmentHasLocalStyleChanges(parsedClass.Segments[i]))
            {
                condIndices.Add(i);
            }
        }

        var ctorParams = new List<string>();
        var ctorCallArgs = new List<string>();
        var sb = _styleMethods;

        sb.Append("    private readonly struct ").Append(structName).AppendLine(" : global::Ravia.ILocalStyleBuckets");
        sb.AppendLine("    {");
        if (anyLogical)
        {
            sb.AppendLine("        private readonly bool _isRtl;");
            ctorParams.Add("bool isRtl");
            ctorCallArgs.Add("b.IsRtl");
        }

        if (anySafe)
        {
            sb.AppendLine("        private readonly global::Ravia.SafeAreaInsets _safe;");
            ctorParams.Add("in global::Ravia.SafeAreaInsets safe");
            ctorCallArgs.Add("in b.SafeAreaInsets");
        }

        for (int i = 0; i < condIndices.Count; i++)
        {
            int idx = condIndices[i];
            sb.Append("        private readonly bool _c").Append(idx.ToString(CultureInfo.InvariantCulture)).AppendLine(";");
            ctorParams.Add("bool c" + idx.ToString(CultureInfo.InvariantCulture));
            ctorCallArgs.Add(condVars[idx]!);
        }

        if (ctorParams.Count > 0)
        {
            sb.Append("        public ").Append(structName).Append('(').Append(string.Join(", ", ctorParams)).AppendLine(")");
            sb.AppendLine("        {");
            if (anyLogical) sb.AppendLine("            _isRtl = isRtl;");
            if (anySafe) sb.AppendLine("            _safe = safe;");
            for (int i = 0; i < condIndices.Count; i++)
            {
                int idx = condIndices[i];
                sb.Append("            _c").Append(idx.ToString(CultureInfo.InvariantCulture))
                    .Append(" = c").Append(idx.ToString(CultureInfo.InvariantCulture)).AppendLine(";");
            }

            sb.AppendLine("        }");
        }

        sb.AppendLine("        public void ApplyLocalBucket(global::Ravia.StyleConditionBucket condition, global::Ravia.StyleBreakpointBucket breakpoint, ref global::Ravia.StyleOverride target)");
        sb.AppendLine("        {");

        var bucketBodies = new StringBuilder(512);
        (TailwindBreakpoint? Bp, string BpEnum)[] allBps =
        {
            (null, "None"),
            (TailwindBreakpoint.Sm, "Sm"),
            (TailwindBreakpoint.Md, "Md"),
            (TailwindBreakpoint.Lg, "Lg"),
            (TailwindBreakpoint.Xl, "Xl"),
        };
        (string CondName, Func<CompiledStyleSpec, TailwindBreakpoint?, StyleDelta?> Getter)[] allConds =
        {
            ("Base", static (s, bp) => bp.HasValue ? s.GetBreakpoint(bp.Value)?.Base : s.Base),
            ("Hover", static (s, bp) => bp.HasValue ? s.GetBreakpoint(bp.Value)?.Hover : s.Hover),
            ("Focus", static (s, bp) => bp.HasValue ? s.GetBreakpoint(bp.Value)?.Focus : s.Focus),
            ("Active", static (s, bp) => bp.HasValue ? s.GetBreakpoint(bp.Value)?.Active : s.Active),
        };

        for (int bIdx = 0; bIdx < allBps.Length; bIdx++)
        {
            (TailwindBreakpoint? bp, string bpEnum) = allBps[bIdx];
            for (int cIdx = 0; cIdx < allConds.Length; cIdx++)
            {
                (string condEnum, Func<CompiledStyleSpec, TailwindBreakpoint?, StyleDelta?> getter) = allConds[cIdx];
                var calls = new List<(string? CondGuard, string CallExpr)>();
                for (int s = 0; s < parsedClass.Segments.Count; s++)
                {
                    ClassSegment seg = parsedClass.Segments[s];
                    string mPrefix = $"{prefix}_LB_{bpEnum}_{condEnum}_S{s.ToString(CultureInfo.InvariantCulture)}";
                    if (!seg.IsConditional)
                    {
                        StyleDelta? ltr = getter(seg.Primary, bp);
                        if (ltr is { HasAnyChanges: true })
                        {
                            StyleDelta? rtl = seg.Primary.RtlPeer is not null ? getter(seg.Primary.RtlPeer, bp) : null;
                            bool dual = rtl is not null && ltr.HasLogicalDirectionTokens;
                            StyleCodeEmitter.EmitStyleOverrideMethodPair(bucketBodies, mPrefix, ltr, dual ? rtl : null, omitGradient);
                            calls.Add((null, FormatLocalBucketCall(mPrefix, dual, ltr.HasAnySafePadding, dual && rtl!.HasAnySafePadding)));
                        }
                    }
                    else
                    {
                        StyleDelta? tLtr = getter(seg.Primary, bp);
                        if (tLtr is { HasAnyChanges: true })
                        {
                            StyleDelta? tRtl = seg.Primary.RtlPeer is not null ? getter(seg.Primary.RtlPeer, bp) : null;
                            bool dual = tRtl is not null && tLtr.HasLogicalDirectionTokens;
                            StyleCodeEmitter.EmitStyleOverrideMethodPair(bucketBodies, mPrefix + "_T", tLtr, dual ? tRtl : null, omitGradient);
                            calls.Add(("_c" + s.ToString(CultureInfo.InvariantCulture), FormatLocalBucketCall(mPrefix + "_T", dual, tLtr.HasAnySafePadding, dual && tRtl!.HasAnySafePadding)));
                        }

                        StyleDelta? fLtr = seg.FalseBranch is not null ? getter(seg.FalseBranch, bp) : null;
                        if (fLtr is { HasAnyChanges: true })
                        {
                            StyleDelta? fRtl = seg.FalseBranch!.RtlPeer is not null ? getter(seg.FalseBranch.RtlPeer, bp) : null;
                            bool dual = fRtl is not null && fLtr.HasLogicalDirectionTokens;
                            StyleCodeEmitter.EmitStyleOverrideMethodPair(bucketBodies, mPrefix + "_F", fLtr, dual ? fRtl : null, omitGradient);
                            calls.Add(("!_c" + s.ToString(CultureInfo.InvariantCulture), FormatLocalBucketCall(mPrefix + "_F", dual, fLtr.HasAnySafePadding, dual && fRtl!.HasAnySafePadding)));
                        }
                    }
                }

                if (calls.Count == 0) continue;
                sb.Append("            if (condition == global::Ravia.StyleConditionBucket.").Append(condEnum)
                    .Append(" && breakpoint == global::Ravia.StyleBreakpointBucket.").Append(bpEnum).AppendLine(")");
                sb.AppendLine("            {");
                for (int k = 0; k < calls.Count; k++)
                {
                    (string? guard, string expr) = calls[k];
                    sb.Append("                ");
                    if (guard is not null) sb.Append("if (").Append(guard).Append(") ");
                    sb.Append("target = global::Ravia.StyleOverride.Merge(in target, ").Append(expr).AppendLine(");");
                }

                sb.AppendLine("                return;");
                sb.AppendLine("            }");
            }
        }

        sb.AppendLine("        }");
        if (bucketBodies.Length > 0)
        {
            sb.AppendLine();
            sb.Append(bucketBodies);
        }

        sb.AppendLine("    }");
        ctorArgs = string.Join(", ", ctorCallArgs);
    }

    private static bool SegmentHasLocalStyleChanges(ClassSegment seg)
    {
        foreach (StyleDelta d in seg.Primary.AllDeltas())
        {
            if (d.HasAnyChanges) return true;
        }

        if (seg.FalseBranch is not null)
        {
            foreach (StyleDelta d in seg.FalseBranch.AllDeltas())
            {
                if (d.HasAnyChanges) return true;
            }
        }

        return false;
    }

    private static string FormatLocalBucketCall(string methodName, bool hasRtl, bool ltrSafe, bool rtlSafe)
    {
        string ltrArgs = ltrSafe ? "in _safe" : string.Empty;
        if (!hasRtl) return $"{methodName}({ltrArgs})";
        string rtlArgs = rtlSafe ? "in _safe" : string.Empty;
        return $"(_isRtl ? {methodName}_Rtl({rtlArgs}) : {methodName}({ltrArgs}))";
    }

    private static string FormatStyleClassIdLiteral(ulong hash) =>
        $"new global::Ravia.StyleClassId(0x{hash.ToString("X16", CultureInfo.InvariantCulture)}UL)";
}
