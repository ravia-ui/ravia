using System.Globalization;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private struct ImageCropAttributes
    {
        public string? FocalXExpr;
        public string? FocalYExpr;
        public string? ZoomExpr;
        public string? CropExpr;
        public SourceSpan CropSpan;
        public SourceSpan FocalOrZoomSpan;

        public readonly bool HasFocalOrZoom =>
            FocalXExpr is not null || FocalYExpr is not null || ZoomExpr is not null;

        public readonly bool HasAny => CropExpr is not null || HasFocalOrZoom;
    }

    private bool TryParseImageCropAttribute(
        RazorAttributeNode attr,
        string tagName,
        ref ImageCropAttributes crop)
    {
        switch (attr.Name)
        {
            case "FocalX":
                crop.FocalXExpr = ParseCropFloatAttr(attr, tagName, "FocalX");
                if (crop.FocalOrZoomSpan.Length == 0) crop.FocalOrZoomSpan = attr.Span;
                return true;
            case "FocalY":
                crop.FocalYExpr = ParseCropFloatAttr(attr, tagName, "FocalY");
                if (crop.FocalOrZoomSpan.Length == 0) crop.FocalOrZoomSpan = attr.Span;
                return true;
            case "Zoom":
                crop.ZoomExpr = ParseCropFloatAttr(attr, tagName, "Zoom");
                if (crop.FocalOrZoomSpan.Length == 0) crop.FocalOrZoomSpan = attr.Span;
                return true;
            case "Crop":
                if (attr.ValueKind != RazorAttributeValueKind.Expression)
                {
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV004",
                        attr.Span,
                        $"'Crop' attribute on '<{tagName}>' must be a C# expression of type 'ImageCrop' (e.g., Crop=\"@myCrop\")."));
                    return true;
                }

                crop.CropExpr = $"(global::Ravia.ImageCrop)({attr.Value})";
                crop.CropSpan = attr.Span;
                return true;
            default:
                return false;
        }
    }

    private void ValidateImageCropAttributes(in ImageCropAttributes crop, string tagName)
    {
        if (crop.CropExpr is not null && crop.HasFocalOrZoom)
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV004",
                crop.CropSpan.Length > 0 ? crop.CropSpan : crop.FocalOrZoomSpan,
                $"'<{tagName}>' cannot combine 'Crop' with 'FocalX', 'FocalY', or 'Zoom'; specify either 'Crop' or individual focal/zoom attributes."));
        }
    }

    private void EmitImageCropAttachmentIfNeeded(
        in ImageCropAttributes crop,
        int styleId,
        string? nodeVar,
        int indent)
    {
        if (!crop.HasAny || nodeVar is null)
        {
            return;
        }

        string cropVar = "__crop" + styleId.ToString(CultureInfo.InvariantCulture);
        AppendIndent(indent);
        if (crop.CropExpr is not null)
        {
            _renderBody.Append("global::Ravia.ImageCrop ").Append(cropVar)
                .Append(" = ").Append(crop.CropExpr).AppendLine(";");
        }
        else
        {
            string fx = crop.FocalXExpr ?? "0.5f";
            string fy = crop.FocalYExpr ?? "0.5f";
            string zoom = crop.ZoomExpr ?? "1f";
            _renderBody.Append("global::Ravia.ImageCrop ").Append(cropVar)
                .Append(" = global::Ravia.ImageCrop.FromFocal(")
                .Append(fx).Append(", ").Append(fy).Append(", ").Append(zoom).AppendLine(");");
        }

        AppendIndent(indent);
        _renderBody.Append("_ = b.TryAttachImageCrop(").Append(nodeVar)
            .Append(", in ").Append(cropVar).AppendLine(");");
    }

    private string ParseCropFloatAttr(RazorAttributeNode attr, string tagName, string attrName)
    {
        if (attr.ValueKind == RazorAttributeValueKind.Expression)
        {
            return $"(float)({attr.Value})";
        }

        string raw = attr.Value.Trim();
        if (float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) &&
            !float.IsNaN(parsed) && !float.IsInfinity(parsed))
        {
            return StyleCodeEmitter.FormatFloat(parsed);
        }

        _diagnostics.Add(new RazorDiagnosticInfo(
            "RAV004",
            attr.Span,
            $"Invalid '{attrName}' value '{attr.Value}' on '<{tagName}>'; expected a finite number or '@expr'."));
        return "0.5f";
    }

    private void EmitSvgImage(RazorElementNode el, int indent)
    {
        if (!el.Children.IsEmpty)
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV003",
                el.Span,
                "'<SvgImage>' is a leaf control and cannot contain child elements."));
            return;
        }

        ParsedClassAttribute? parsedClass = null;
        string? dynamicStyleExpr = null;
        SourceSpan dynamicStyleSpan = default;
        string? explicitKeyExpr = null;
        string? srcExpr = null;
        bool srcIsStaticLiteral = false;
        RazorAttributeNode? svgAttr = null;
        RazorAttributeNode? cacheKeyAttr = null;
        string? altExpr = null;
        string? ariaLabelExpr = null;
        string? testIdExpr = null;
        string? heroKeyExpr = null;
        string fitExpr = "null";
        string placeholderExpr = "default(global::Ravia.ColorToken)";
        ImageCropAttributes cropAttrs = default;
        ImageDecodeAttributes decodeAttrs = default;
        PrimitiveStyleSelectorAttrs selectors = default;
        var boundEvents = new List<BoundEvent>();

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "Class", StringComparison.Ordinal))
            {
                parsedClass = ParseClassAttr(attr);
            }
            else if (TryParsePrimitiveStyleSelectorAttr(attr, "SvgImage", ref selectors))
            {
            }
            else if (TryParseDynamicStyleAttribute(attr, "SvgImage", ref dynamicStyleExpr, ref dynamicStyleSpan))
            {
            }
            else if (string.Equals(attr.Name, "@key", StringComparison.Ordinal))
            {
                explicitKeyExpr = attr.Value;
            }
            else if (string.Equals(attr.Name, "Src", StringComparison.Ordinal))
            {
                if (attr.ValueKind == RazorAttributeValueKind.Expression)
                {
                    srcExpr = $"(global::Ravia.ImageSource)({attr.Value})";
                    srcIsStaticLiteral = false;
                }
                else
                {
                    srcExpr = ResolveImageSrcLiteral(attr);
                    srcIsStaticLiteral = true;
                }
            }
            else if (string.Equals(attr.Name, "Svg", StringComparison.Ordinal))
            {
                svgAttr = attr;
            }
            else if (string.Equals(attr.Name, "CacheKey", StringComparison.Ordinal))
            {
                cacheKeyAttr = attr;
            }
            else if (string.Equals(attr.Name, "Fit", StringComparison.Ordinal))
            {
                fitExpr = ParseImageFitAttr(attr);
            }
            else if (string.Equals(attr.Name, "Alt", StringComparison.Ordinal))
            {
                altExpr = ParseStringAccessibilityAttr(attr);
            }
            else if (TryParseNodeMetadataAttribute(attr, ref ariaLabelExpr, ref testIdExpr))
            {
            }
            else if (TryParseHeroKeyAttribute(attr, ref heroKeyExpr))
            {
            }
            else if (string.Equals(attr.Name, "Placeholder", StringComparison.Ordinal))
            {
                placeholderExpr = ParsePlaceholderColorAttr(attr);
            }
            else if (TryParseImageCropAttribute(attr, "SvgImage", ref cropAttrs))
            {
            }
            else if (TryParseImageDecodeAttribute(attr, "SvgImage", ref decodeAttrs))
            {
            }
            else if (TryBindEventAttribute(attr, boundEvents))
            {
            }
            else
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV004",
                    attr.Span,
                    $"Unsupported attribute '{attr.Name}' on Ravia primitive '<SvgImage>'."));
            }
        }

        ValidateImageCropAttributes(in cropAttrs, "SvgImage");

        bool hasSrc = srcExpr is not null;
        bool hasSvg = svgAttr is not null;
        if (hasSrc && hasSvg)
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV004",
                el.Span,
                "'<SvgImage>' cannot specify both 'Src' and 'Svg'; provide exactly one source."));
            return;
        }

        if (!hasSrc && !hasSvg)
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV004",
                el.Span,
                "Missing required 'Src' or 'Svg' attribute on '<SvgImage>'."));
            return;
        }

        if (svgAttr is not null)
        {
            if (svgAttr.ValueKind == RazorAttributeValueKind.Expression)
            {
                if (cacheKeyAttr is null || string.IsNullOrWhiteSpace(cacheKeyAttr.Value))
                {
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV004",
                        svgAttr.Span,
                        "Dynamic '<SvgImage Svg=\"@expr\" />' requires an explicit 'CacheKey' attribute so SVG textures cache stably across frames."));
                    return;
                }

                string keyExpr = cacheKeyAttr.ValueKind == RazorAttributeValueKind.Expression
                    ? $"(string)({cacheKeyAttr.Value})"
                    : $"\"{EscapeCSharpString(cacheKeyAttr.Value)}\"";
                srcExpr = $"global::Ravia.ImageSource.FromSvgMarkup({keyExpr}, (string)({svgAttr.Value}))";
                srcIsStaticLiteral = false;
            }
            else
            {
                bool cacheKeyIsDynamic = cacheKeyAttr is not null && cacheKeyAttr.ValueKind == RazorAttributeValueKind.Expression;
                if (cacheKeyIsDynamic)
                {
                    string keyExpr = $"(string)({cacheKeyAttr!.Value})";
                    srcExpr = $"global::Ravia.ImageSource.FromSvgMarkup({keyExpr}, \"{EscapeCSharpString(svgAttr.Value)}\")";
                    srcIsStaticLiteral = false;
                }
                else
                {
                    string literalKey = cacheKeyAttr is not null && !string.IsNullOrWhiteSpace(cacheKeyAttr.Value)
                        ? cacheKeyAttr.Value
                        : BuildStaticSvgCacheKey(_doc.ComponentName, svgAttr.Value);
                    srcExpr = $"global::Ravia.ImageSource.FromSvgMarkup(\"{EscapeCSharpString(literalKey)}\", \"{EscapeCSharpString(svgAttr.Value)}\")";
                    srcIsStaticLiteral = true;
                }
            }
        }

        parsedClass ??= new ParsedClassAttribute(new CompiledStyleSpec());
        FinalizePrimitiveStyleSelectors("SvgImage", parsedClass, ref selectors);
        bool usesStyleProvider = selectors.UsesStyleProvider;

        int styleId = _styleCounter++;
        string stylePrefix = "Style_N" + styleId.ToString(CultureInfo.InvariantCulture);
        uint baseKey = ++_keyCounter;
        string stableKeyExpr = BuildStableKeyExpression(baseKey, explicitKeyExpr);
        ushort eventSlotId = RegisterBoundEvents(boundEvents, el.Span);
        string interactionFlagsExpr = ComputeInteractionFlagsExpr(
            isButton: false,
            boundEvents,
            parsedClass,
            forceHoverable: selectors.EffectiveTargetHoverOrActive,
            forceFocusable: selectors.EffectiveTargetFocus);

        bool hasKeyVar = explicitKeyExpr is not null || _keyScopes.Count > 0;
        int innerIndent = BeginOptionalBlock(needsBlock: true, indent);
        string keyArg = EmitKeyVarIfNeeded(hasKeyVar, styleId, stableKeyExpr, innerIndent);
        EmitElementDiagnostics(el, baseKey, explicitKeyExpr, keyArg, innerIndent);
        string styleArg = EmitStyleResolution(
            styleId,
            stylePrefix,
            parsedClass,
            isButton: false,
            isContainer: false,
            isText: false,
            forceLocalStyleVar: dynamicStyleExpr is not null,
            keyArg,
            innerIndent,
            dynamicStyleExpr,
            dynamicStyleSpan,
            selectors: selectors);
        EmitEventBindingsIfNeeded(eventSlotId, keyArg, boundEvents, innerIndent);

        string srcRef;
        if (srcIsStaticLiteral)
        {
            string svgMemberName = "SvgSrc_N" + styleId.ToString(CultureInfo.InvariantCulture);
            if (IsGenericComponent)
            {
                _styleMethods.Append("    private static global::Ravia.ImageSource ")
                    .Append(svgMemberName).Append("() => ").Append(srcExpr).AppendLine(";");
                srcRef = "__svgSrc" + styleId.ToString(CultureInfo.InvariantCulture);
                AppendIndent(innerIndent);
                _renderBody.Append("global::Ravia.ImageSource ").Append(srcRef)
                    .Append(" = ").Append(svgMemberName).AppendLine("();");
            }
            else
            {
                srcRef = svgMemberName;
                _staticFields.Append("    private static readonly global::Ravia.ImageSource ")
                    .Append(srcRef).Append(" = ").Append(srcExpr).AppendLine(";");
            }
        }
        else
        {
            srcRef = "__svgSrc" + styleId.ToString(CultureInfo.InvariantCulture);
            AppendIndent(innerIndent);
            _renderBody.Append("global::Ravia.ImageSource ").Append(srcRef).Append(" = ").Append(srcExpr).AppendLine(";");
        }

        string? decodeVar = EmitImageDecodeConstraintIfNeeded(in decodeAttrs, styleId, innerIndent);

        bool needsVisuals = parsedClass.NeedsNodeAttachment || dynamicStyleExpr is not null || usesStyleProvider;
        string? effectiveAltExpr = ariaLabelExpr ?? altExpr;
        AppendIndent(innerIndent);
        string? nodeVar = EmitAccessibilityCapturePrefix(
            ariaLabelExpr: null,
            styleId,
            testIdExpr,
            forceCapture: cropAttrs.HasAny || needsVisuals || heroKeyExpr is not null);
        if (nodeVar is null)
        {
            _renderBody.Append("_ = ");
        }

        _renderBody.Append("b.Image(").Append(styleArg)
            .Append(", in ").Append(srcRef);
        if (decodeVar is not null)
        {
            _renderBody.Append(", in ").Append(decodeVar);
        }

        _renderBody.Append(", fitOverride: ").Append(fitExpr)
            .Append(", placeholderBackground: ").Append(placeholderExpr)
            .Append(", componentId: selfId.Value, stableKey: ").Append(keyArg)
            .Append(", interaction: ").Append(interactionFlagsExpr)
            .Append(", eventSlotId: ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture));
        if (effectiveAltExpr is not null)
        {
            _renderBody.Append(", altText: ").Append(effectiveAltExpr);
        }

        _renderBody.AppendLine(");");
        EmitSetAccessibilityLabelIfNeeded(ariaLabelExpr: null, nodeVar, keyArg, innerIndent, testIdExpr);
        EmitImageCropAttachmentIfNeeded(in cropAttrs, styleId, nodeVar, innerIndent);
        EmitNodeVisualsAttachmentIfNeeded(styleId, parsedClass, dynamicStyleExpr, keyArg, nodeVar, innerIndent, heroKeyExpr, usesStyleProvider: usesStyleProvider);

        EndOptionalBlock(needsBlock: true, indent);
    }

    private static string BuildStaticSvgCacheKey(string componentName, string svgMarkup)
    {
        uint hash = 2166136261u;
        for (int i = 0; i < svgMarkup.Length; i++)
        {
            hash ^= svgMarkup[i];
            hash *= 16777619u;
        }

        return $"svg:lit:{componentName}:{hash:X8}";
    }

    private void EmitNodeVisualsAttachmentIfNeeded(
        int styleId,
        ParsedClassAttribute parsedClass,
        string? dynamicStyleExpr,
        string keyArg,
        string? nodeVar,
        int indent,
        string? heroKeyExpr = null,
        bool isTextNode = false,
        bool usesStyleProvider = false)
    {
        if (nodeVar is null)
        {
            return;
        }

        if (usesStyleProvider || parsedClass.HasAnyPublicClass)
        {
            EmitPublicClassNodeChannels(styleId, parsedClass, keyArg, nodeVar, indent, heroKeyExpr, isTextNode, hasDynamicStyle: dynamicStyleExpr is not null);
            return;
        }

        EmitHeroKeyRegistrationIfNeeded(heroKeyExpr, nodeVar, indent);
        EmitNodeEffectsAttachmentIfNeeded(styleId, parsedClass, dynamicStyleExpr, keyArg, nodeVar, indent);
        EmitNodeLayoutAttachmentIfNeeded(styleId, parsedClass, dynamicStyleExpr, keyArg, nodeVar, indent, isTextNode);
        EmitNodeFxAttachmentIfNeeded(styleId, parsedClass, dynamicStyleExpr, keyArg, nodeVar, indent);

        if (parsedClass.HasAnyLayoutTransition)
        {
            EmitFlipLayoutRegistrationIfNeeded(styleId, parsedClass, keyArg, nodeVar, indent);
        }

        bool hasClassVisuals = parsedClass.HasAnyNodeVisuals;
        if (!hasClassVisuals && dynamicStyleExpr is null)
        {
            return;
        }

        // Fast path: no Class visuals, only dynamic Style="@expr".
        if (!hasClassVisuals)
        {
            AppendIndent(indent);
            _renderBody.Append("global::Ravia.RaviaStyleMerge.ApplyNodeVisuals(ref b, ")
                .Append(nodeVar).Append(", ").Append(dynamicStyleExpr).AppendLine(", applyEffects: false);");
            return;
        }

        // Fast path: single static segment with no responsive/interactive variants.
        if (!parsedClass.HasConditionals &&
            !parsedClass.IsMultiSegment &&
            !parsedClass.HasAnyResponsive &&
            !parsedClass.HasAnyInteractiveVariant)
        {
            StyleDelta d = parsedClass.Primary.Base;
            bool hasAr = d.CustomAspectRatio.HasValue;
            string arExpr = hasAr ? StyleCodeEmitter.FormatFloat(d.CustomAspectRatio!.Value) : "0f";
            bool hasGrad = StyleCodeEmitter.TryFormatGradientSpecExpr(d, out string gradExpr);
            bool hasCursor = d.CursorStyle is not null;
            string cursorExpr = hasCursor ? $"global::Ravia.CursorStyle.{d.CursorStyle}" : "global::Ravia.CursorStyle.Auto";
            string idStr = styleId.ToString(CultureInfo.InvariantCulture);

            if (hasAr || hasGrad || d.GradientCleared || hasCursor)
            {
                string gVar = "__grad" + idStr;
                AppendIndent(indent);
                _renderBody.Append("global::Ravia.GradientSpec ").Append(gVar)
                    .Append(" = ").Append(hasGrad ? gradExpr : "global::Ravia.GradientSpec.None").AppendLine(";");
                AppendIndent(indent);
                _renderBody.Append("b.AttachNodeVisuals(").Append(nodeVar)
                    .Append(", ").Append(arExpr)
                    .Append(", ").Append(hasAr ? "true" : "false")
                    .Append(", in ").Append(gVar)
                    .Append(", ").Append(hasGrad ? "true" : "false")
                    .Append(", ").Append(d.GradientCleared ? "true" : "false")
                    .Append(", ").Append(cursorExpr)
                    .Append(", ").Append(hasCursor ? "true" : "false")
                    .AppendLine(");");
            }

            if (dynamicStyleExpr is not null)
            {
                AppendIndent(indent);
                _renderBody.Append("global::Ravia.RaviaStyleMerge.ApplyNodeVisuals(ref b, ")
                    .Append(nodeVar).Append(", ").Append(dynamicStyleExpr).AppendLine(", applyEffects: false);");
            }

            return;
        }

        // General path: compose Class segments + responsive + interactive variants in CSS cascade order.
        string id = styleId.ToString(CultureInfo.InvariantCulture);
        string arVar = "__ar" + id;
        string hasArVar = "__hasAr" + id;
        string gkVar = "__gk" + id;
        string gaVar = "__ga" + id;
        string gfVar = "__gf" + id;
        string gvVar = "__gv" + id;
        string gtVar = "__gt" + id;
        string hasGfVar = "__hasGf" + id;
        string hasGvVar = "__hasGv" + id;
        string hasGtVar = "__hasGt" + id;
        string gfpVar = "__gfp" + id;
        string gvpVar = "__gvp" + id;
        string gtpVar = "__gtp" + id;
        string gClrVar = "__gClr" + id;
        string gSpecVar = "__gSpec" + id;
        string curVar = "__cur" + id;
        string hasCurVar = "__hasCur" + id;

        AppendIndent(indent);
        _renderBody.Append("float ").Append(arVar).Append(" = 0f; bool ").Append(hasArVar).AppendLine(" = false;");
        AppendIndent(indent);
        _renderBody.Append("global::Ravia.CursorStyle ").Append(curVar).Append(" = global::Ravia.CursorStyle.Auto; bool ").Append(hasCurVar).AppendLine(" = false;");
        AppendIndent(indent);
        _renderBody.Append("byte ").Append(gkVar).Append(" = 0; float ").Append(gaVar).Append(" = 90f; bool ").Append(gClrVar).AppendLine(" = false;");
        AppendIndent(indent);
        _renderBody.Append("global::Ravia.ColorToken ").Append(gfVar).Append(" = default, ").Append(gvVar).Append(" = default, ").Append(gtVar).AppendLine(" = default;");
        AppendIndent(indent);
        _renderBody.Append("bool ").Append(hasGfVar).Append(" = false, ").Append(hasGvVar).Append(" = false, ").Append(hasGtVar).AppendLine(" = false;");
        AppendIndent(indent);
        _renderBody.Append("float ").Append(gfpVar).Append(" = 0f, ").Append(gvpVar).Append(" = 0.5f, ").Append(gtpVar).AppendLine(" = 1f;");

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
                EmitVisualsDeltaAssignments(seg.Primary.Base, arVar, hasArVar, gkVar, gaVar, gfVar, gvVar, gtVar, hasGfVar, hasGvVar, hasGtVar, gfpVar, gvpVar, gtpVar, gClrVar, curVar, hasCurVar, indent);
            }
            else
            {
                EmitConditionalVisualsDelta(seg.Primary.Base, seg.FalseBranch!.Base, condVars[i]!, arVar, hasArVar, gkVar, gaVar, gfVar, gvVar, gtVar, hasGfVar, hasGvVar, hasGtVar, gfpVar, gvpVar, gtpVar, gClrVar, curVar, hasCurVar, indent);
            }
        }

        // 2. Responsive base deltas
        for (int bIdx = 0; bIdx < OrderedBreakpoints.Length; bIdx++)
        {
            (TailwindBreakpoint bp, string bpEnum) = OrderedBreakpoints[bIdx];
            bool anyBp = false;
            for (int i = 0; i < parsedClass.Segments.Count; i++)
            {
                if ((parsedClass.Segments[i].Primary.GetBreakpoint(bp)?.Base.HasAnyNodeVisuals ?? false) ||
                    (parsedClass.Segments[i].FalseBranch?.GetBreakpoint(bp)?.Base.HasAnyNodeVisuals ?? false))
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
                    if (td is { HasAnyNodeVisuals: true })
                    {
                        EmitVisualsDeltaAssignments(td, arVar, hasArVar, gkVar, gaVar, gfVar, gvVar, gtVar, hasGfVar, hasGvVar, hasGtVar, gfpVar, gvpVar, gtpVar, gClrVar, curVar, hasCurVar, indent + 4);
                    }
                }
                else
                {
                    EmitConditionalVisualsDelta(td, fd, condVars[i]!, arVar, hasArVar, gkVar, gaVar, gfVar, gvVar, gtVar, hasGfVar, hasGvVar, hasGtVar, gfpVar, gvpVar, gtpVar, gClrVar, curVar, hasCurVar, indent + 4);
                }
            }

            AppendIndent(indent);
            _renderBody.AppendLine("}");
        }

        // 3. Interactive variants (hover -> focus -> active, unscoped then sm..xl)
        EmitInteractiveVisualsPass("Hover", "IsHovered", parsedClass, condVars, keyArg, arVar, hasArVar, gkVar, gaVar, gfVar, gvVar, gtVar, hasGfVar, hasGvVar, hasGtVar, gfpVar, gvpVar, gtpVar, gClrVar, curVar, hasCurVar, indent);
        EmitInteractiveVisualsPass("Focus", "IsFocused", parsedClass, condVars, keyArg, arVar, hasArVar, gkVar, gaVar, gfVar, gvVar, gtVar, hasGfVar, hasGvVar, hasGtVar, gfpVar, gvpVar, gtpVar, gClrVar, curVar, hasCurVar, indent);
        EmitInteractiveVisualsPass("Active", "IsPressed", parsedClass, condVars, keyArg, arVar, hasArVar, gkVar, gaVar, gfVar, gvVar, gtVar, hasGfVar, hasGvVar, hasGtVar, gfpVar, gvpVar, gtpVar, gClrVar, curVar, hasCurVar, indent);

        // 4. Materialize GradientSpec and attach
        AppendIndent(indent);
        _renderBody.Append("global::Ravia.GradientSpec ").Append(gSpecVar).AppendLine(" = global::Ravia.GradientSpec.None;");
        AppendIndent(indent);
        _renderBody.Append("if (!").Append(gClrVar).Append(" && ").Append(gkVar).Append(" != 0 && (")
            .Append(hasGfVar).Append(" || ").Append(hasGvVar).Append(" || ").Append(hasGtVar).AppendLine("))");
        AppendIndent(indent);
        _renderBody.AppendLine("{");
        string gc0Var = "__gc0_" + id;
        string gc2Var = "__gc2_" + id;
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
            .Append(", ").Append(arVar)
            .Append(", ").Append(hasArVar)
            .Append(", in ").Append(gSpecVar)
            .Append(", ").Append(gSpecVar).Append(".IsActive")
            .Append(", ").Append(gClrVar)
            .Append(", ").Append(curVar)
            .Append(", ").Append(hasCurVar).AppendLine(");");

        if (dynamicStyleExpr is not null)
        {
            AppendIndent(indent);
            _renderBody.Append("global::Ravia.RaviaStyleMerge.ApplyNodeVisuals(ref b, ")
                .Append(nodeVar).Append(", ").Append(dynamicStyleExpr).AppendLine(", applyEffects: false);");
        }
    }

    private void EmitInteractiveVisualsPass(
        string stateName,
        string builderCheckMethod,
        ParsedClassAttribute parsedClass,
        string?[] condVars,
        string keyArg,
        string arVar,
        string hasArVar,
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
        string curVar,
        string hasCurVar,
        int indent)
    {
        bool any = false;
        for (int i = 0; i < parsedClass.Segments.Count; i++)
        {
            ClassSegment seg = parsedClass.Segments[i];
            if (HasInteractiveVisuals(seg.Primary, stateName) ||
                (seg.FalseBranch is not null && HasInteractiveVisuals(seg.FalseBranch, stateName)))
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
                if (td.HasAnyNodeVisuals)
                {
                    EmitVisualsDeltaAssignments(td, arVar, hasArVar, gkVar, gaVar, gfVar, gvVar, gtVar, hasGfVar, hasGvVar, hasGtVar, gfpVar, gvpVar, gtpVar, gClrVar, curVar, hasCurVar, inner);
                }
            }
            else
            {
                EmitConditionalVisualsDelta(td, fd, condVars[i]!, arVar, hasArVar, gkVar, gaVar, gfVar, gvVar, gtVar, hasGfVar, hasGvVar, hasGtVar, gfpVar, gvpVar, gtpVar, gClrVar, curVar, hasCurVar, inner);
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
                if ((tb is not null && GetBucketStateDelta(tb, stateName).HasAnyNodeVisuals) ||
                    (fb is not null && GetBucketStateDelta(fb, stateName).HasAnyNodeVisuals))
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
                    if (td is { HasAnyNodeVisuals: true })
                    {
                        EmitVisualsDeltaAssignments(td, arVar, hasArVar, gkVar, gaVar, gfVar, gvVar, gtVar, hasGfVar, hasGvVar, hasGtVar, gfpVar, gvpVar, gtpVar, gClrVar, curVar, hasCurVar, inner + 4);
                    }
                }
                else
                {
                    EmitConditionalVisualsDelta(td, fd, condVars[i]!, arVar, hasArVar, gkVar, gaVar, gfVar, gvVar, gtVar, hasGfVar, hasGvVar, hasGtVar, gfpVar, gvpVar, gtpVar, gClrVar, curVar, hasCurVar, inner + 4);
                }
            }

            AppendIndent(inner);
            _renderBody.AppendLine("}");
        }

        AppendIndent(indent);
        _renderBody.AppendLine("}");
    }

    private static bool HasInteractiveVisuals(CompiledStyleSpec spec, string stateName)
    {
        if (GetStateDelta(spec, stateName).HasAnyNodeVisuals) return true;
        for (int bIdx = 0; bIdx < OrderedBreakpoints.Length; bIdx++)
        {
            if (spec.GetBreakpoint(OrderedBreakpoints[bIdx].Breakpoint) is { } bucket &&
                GetBucketStateDelta(bucket, stateName).HasAnyNodeVisuals)
            {
                return true;
            }
        }

        return false;
    }

    private static StyleDelta GetStateDelta(CompiledStyleSpec spec, string stateName) => stateName switch
    {
        "Hover" => spec.Hover,
        "Focus" => spec.Focus,
        _ => spec.Active,
    };

    private static StyleDelta GetBucketStateDelta(ResponsiveBucket bucket, string stateName) => stateName switch
    {
        "Hover" => bucket.Hover,
        "Focus" => bucket.Focus,
        _ => bucket.Active,
    };

    private void EmitConditionalVisualsDelta(
        StyleDelta? trueDelta,
        StyleDelta? falseDelta,
        string condVar,
        string arVar,
        string hasArVar,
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
        string curVar,
        string hasCurVar,
        int indent)
    {
        bool hasTrue = trueDelta is { HasAnyNodeVisuals: true };
        bool hasFalse = falseDelta is { HasAnyNodeVisuals: true };
        if (!hasTrue && !hasFalse) return;

        if (hasTrue)
        {
            AppendIndent(indent);
            _renderBody.Append("if (").Append(condVar).AppendLine(")");
            AppendIndent(indent);
            _renderBody.AppendLine("{");
            EmitVisualsDeltaAssignments(trueDelta!, arVar, hasArVar, gkVar, gaVar, gfVar, gvVar, gtVar, hasGfVar, hasGvVar, hasGtVar, gfpVar, gvpVar, gtpVar, gClrVar, curVar, hasCurVar, indent + 4);
            AppendIndent(indent);
            _renderBody.AppendLine("}");
        }

        if (hasFalse)
        {
            AppendIndent(indent);
            _renderBody.Append(hasTrue ? "else" : $"if (!{condVar})").AppendLine();
            AppendIndent(indent);
            _renderBody.AppendLine("{");
            EmitVisualsDeltaAssignments(falseDelta!, arVar, hasArVar, gkVar, gaVar, gfVar, gvVar, gtVar, hasGfVar, hasGvVar, hasGtVar, gfpVar, gvpVar, gtpVar, gClrVar, curVar, hasCurVar, indent + 4);
            AppendIndent(indent);
            _renderBody.AppendLine("}");
        }
    }

    private void EmitVisualsDeltaAssignments(
        StyleDelta d,
        string arVar,
        string hasArVar,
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
        string curVar,
        string hasCurVar,
        int indent)
    {
        if (d.CursorStyle is not null)
        {
            AppendIndent(indent);
            _renderBody.Append(curVar).Append(" = global::Ravia.CursorStyle.").Append(d.CursorStyle)
                .Append("; ").Append(hasCurVar).AppendLine(" = true;");
        }
        if (d.CustomAspectRatio.HasValue)
        {
            AppendIndent(indent);
            _renderBody.Append(arVar).Append(" = ").Append(StyleCodeEmitter.FormatFloat(d.CustomAspectRatio.Value))
                .Append("; ").Append(hasArVar).AppendLine(" = true;");
        }
        else if (d.CustomAspectRatioCleared)
        {
            AppendIndent(indent);
            _renderBody.Append(arVar).Append(" = 0f; ").Append(hasArVar).AppendLine(" = false;");
        }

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
