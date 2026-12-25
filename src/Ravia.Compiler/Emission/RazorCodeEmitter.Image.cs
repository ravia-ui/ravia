using System.Globalization;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private void EmitImage(RazorElementNode el, int indent)
    {
        if (!el.Children.IsEmpty)
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV003",
                el.Span,
                "'<Image>' is a leaf control and cannot contain child elements."));
            return;
        }

        ParsedClassAttribute? parsedClass = null;
        string? dynamicStyleExpr = null;
        SourceSpan dynamicStyleSpan = default;
        string? explicitKeyExpr = null;
        string? srcExpr = null;
        string? altExpr = null;
        string? ariaLabelExpr = null;
        string? testIdExpr = null;
        string? heroKeyExpr = null;
        bool srcIsStaticLiteral = false;
        string fitExpr = "null";
        string placeholderExpr = "default(global::Ravia.ColorToken)";
        string? gaplessExpr = null;
        string? thumbHashExpr = null;
        string? blurHashExpr = null;
        string? transitionMsExpr = null;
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
            else if (TryParsePrimitiveStyleSelectorAttr(attr, "Image", ref selectors))
            {
            }
            else if (TryParseDynamicStyleAttribute(attr, "Image", ref dynamicStyleExpr, ref dynamicStyleSpan))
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
            else if (string.Equals(attr.Name, "Gapless", StringComparison.Ordinal))
            {
                gaplessExpr = ParseBoolAttr(attr, "Gapless", "Image");
            }
            else if (string.Equals(attr.Name, "ThumbHash", StringComparison.Ordinal))
            {
                thumbHashExpr = ParseStringAccessibilityAttr(attr);
            }
            else if (string.Equals(attr.Name, "BlurHash", StringComparison.Ordinal))
            {
                blurHashExpr = ParseStringAccessibilityAttr(attr);
            }
            else if (string.Equals(attr.Name, "TransitionMs", StringComparison.Ordinal))
            {
                transitionMsExpr = ParseImageTransitionMsAttr(attr);
            }
            else if (TryParseImageCropAttribute(attr, "Image", ref cropAttrs))
            {
            }
            else if (TryParseImageDecodeAttribute(attr, "Image", ref decodeAttrs))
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
                    $"Unsupported attribute '{attr.Name}' on Ravia primitive '<Image>'."));
            }
        }

        ValidateImageCropAttributes(in cropAttrs, "Image");

        if (srcExpr is null)
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV004",
                el.Span,
                "Missing required 'Src' attribute on '<Image>'."));
            return;
        }

        parsedClass ??= new ParsedClassAttribute(new CompiledStyleSpec());
        FinalizePrimitiveStyleSelectors("Image", parsedClass, ref selectors);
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
            string imgMemberName = "ImageSrc_N" + styleId.ToString(CultureInfo.InvariantCulture);
            if (IsGenericComponent)
            {
                _styleMethods.Append("    private static global::Ravia.ImageSource ")
                    .Append(imgMemberName).Append("() => ").Append(srcExpr).AppendLine(";");
                srcRef = "__imgSrc" + styleId.ToString(CultureInfo.InvariantCulture);
                AppendIndent(innerIndent);
                _renderBody.Append("global::Ravia.ImageSource ").Append(srcRef)
                    .Append(" = ").Append(imgMemberName).AppendLine("();");
            }
            else
            {
                // Cache literal ImageSource once per component type so typeof(T).Assembly is never
                // re-evaluated in Render() (guarantees 0 B GC per frame under NativeAOT).
                srcRef = imgMemberName;
                _staticFields.Append("    private static readonly global::Ravia.ImageSource ")
                    .Append(srcRef).Append(" = ").Append(srcExpr).AppendLine(";");
            }
        }
        else
        {
            srcRef = "__imgSrc" + styleId.ToString(CultureInfo.InvariantCulture);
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

        if (gaplessExpr is not null)
        {
            _renderBody.Append(", gapless: ").Append(gaplessExpr);
        }

        if (thumbHashExpr is not null)
        {
            _renderBody.Append(", thumbHash: ").Append(thumbHashExpr);
        }

        if (blurHashExpr is not null)
        {
            _renderBody.Append(", blurHash: ").Append(blurHashExpr);
        }

        if (transitionMsExpr is not null)
        {
            _renderBody.Append(", transitionMs: ").Append(transitionMsExpr);
        }

        _renderBody.AppendLine(");");
        EmitSetAccessibilityLabelIfNeeded(ariaLabelExpr: null, nodeVar, keyArg, innerIndent, testIdExpr);
        EmitImageCropAttachmentIfNeeded(in cropAttrs, styleId, nodeVar, innerIndent);
        EmitNodeVisualsAttachmentIfNeeded(styleId, parsedClass, dynamicStyleExpr, keyArg, nodeVar, innerIndent, heroKeyExpr, usesStyleProvider: usesStyleProvider);

        EndOptionalBlock(needsBlock: true, indent);
    }

    private struct ImageDecodeAttributes
    {
        public string? DecodeWidthExpr;
        public string? DecodeHeightExpr;
        public string? MaxDecodeEdgeExpr;
        public bool HasAny => DecodeWidthExpr is not null || DecodeHeightExpr is not null || MaxDecodeEdgeExpr is not null;
    }

    private bool TryParseImageDecodeAttribute(RazorAttributeNode attr, string tagName, ref ImageDecodeAttributes decodeAttrs)
    {
        if (string.Equals(attr.Name, "DecodeWidth", StringComparison.Ordinal))
        {
            decodeAttrs.DecodeWidthExpr = ParsePositiveDecodeDimAttr(attr, "DecodeWidth", tagName);
            return true;
        }

        if (string.Equals(attr.Name, "DecodeHeight", StringComparison.Ordinal))
        {
            decodeAttrs.DecodeHeightExpr = ParsePositiveDecodeDimAttr(attr, "DecodeHeight", tagName);
            return true;
        }

        if (string.Equals(attr.Name, "MaxDecodeEdge", StringComparison.Ordinal))
        {
            decodeAttrs.MaxDecodeEdgeExpr = ParsePositiveDecodeDimAttr(attr, "MaxDecodeEdge", tagName);
            return true;
        }

        return false;
    }

    private string ParsePositiveDecodeDimAttr(RazorAttributeNode attr, string attrName, string tagName)
    {
        if (attr.ValueKind == RazorAttributeValueKind.Expression)
        {
            string expr = attr.Value.Trim();
            if (expr.Length == 0)
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV004", attr.Span, $"Attribute '{attrName}' on '<{tagName}>' cannot be empty."));
                return "0";
            }

            if (RazorLexer.ContainsForbiddenJsInterop(expr, out string jsToken, out _, out _))
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV002", attr.Span, jsToken));
            }

            return $"(int)({expr})";
        }

        if (int.TryParse(attr.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) &&
            value >= 1 &&
            value <= 16384)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        _diagnostics.Add(new RazorDiagnosticInfo(
            "RAV004",
            attr.Span,
            $"Invalid '{attrName}' value '{attr.Value}' on '<{tagName}>' (expected integer in range 1..16384)."));
        return "0";
    }

    private string ParseImageTransitionMsAttr(RazorAttributeNode attr)
    {
        if (attr.ValueKind == RazorAttributeValueKind.Expression)
        {
            string expr = attr.Value.Trim();
            if (expr.Length == 0)
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV004", attr.Span, "Attribute 'TransitionMs' on '<Image>' cannot be empty."));
                return "0";
            }

            if (RazorLexer.ContainsForbiddenJsInterop(expr, out string jsToken, out _, out _))
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV002", attr.Span, jsToken));
            }

            return $"(int)({expr})";
        }

        if (int.TryParse(attr.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) &&
            value >= 0 &&
            value <= 10_000)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        _diagnostics.Add(new RazorDiagnosticInfo(
            "RAV004",
            attr.Span,
            $"Invalid 'TransitionMs' value '{attr.Value}' on '<Image>' (expected integer in range 0..10000)."));
        return "0";
    }

    private string? EmitImageDecodeConstraintIfNeeded(in ImageDecodeAttributes decodeAttrs, int styleId, int indent)
    {
        if (!decodeAttrs.HasAny)
        {
            return null;
        }

        string varName = "__imgDec" + styleId.ToString(CultureInfo.InvariantCulture);
        AppendIndent(indent);
        _renderBody.Append("global::Ravia.ImageDecodeConstraint ").Append(varName)
            .Append(" = new global::Ravia.ImageDecodeConstraint(")
            .Append(decodeAttrs.DecodeWidthExpr ?? "0").Append(", ")
            .Append(decodeAttrs.DecodeHeightExpr ?? "0").Append(", ")
            .Append(decodeAttrs.MaxDecodeEdgeExpr ?? "0").AppendLine(");");
        return varName;
    }

    internal static string NormalizeAssetPath(string path)
    {
        string normalized = path.Replace('\\', '/');
        while (normalized.StartsWith("./", StringComparison.Ordinal))
        {
            normalized = normalized.Substring(2);
        }

        return normalized.TrimStart('/');
    }

    private string ResolveImageSrcLiteral(RazorAttributeNode attr)
    {
        string raw = attr.Value.Trim();
        if (raw.Length == 0)
        {
            return "global::Ravia.ImageSource.None";
        }

        if (raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            return $"global::Ravia.ImageSource.FromUri(\"{EscapeCSharpString(raw)}\")";
        }

        if (raw.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            string filePath = raw.Substring("file://".Length);
            if (filePath.Length >= 3 && filePath[0] == '/' && filePath[2] == ':' && IsAsciiLetter(filePath[1]))
            {
                filePath = filePath.Substring(1);
            }

            return $"global::Ravia.ImageSource.FromFile(\"{EscapeCSharpString(filePath)}\")";
        }

        if (raw.StartsWith("asset://", StringComparison.OrdinalIgnoreCase))
        {
            string normalized = NormalizeAssetPath(raw.Substring("asset://".Length));
            return EmitEmbeddedAssetOrDiagnostic(normalized, attr.Span);
        }

        if (IsRootedFilesystemPath(raw))
        {
            return $"global::Ravia.ImageSource.FromFile(\"{EscapeCSharpString(raw)}\")";
        }

        string candidate = NormalizeAssetPath(raw);
        if (HasDeclaredAsset(candidate))
        {
            return $"global::Ravia.ImageSource.FromEmbedded(typeof({SelfTypeName}).Assembly, \"{EscapeCSharpString(candidate)}\")";
        }

        if (!_assets.IsEmpty || !_assetPackages.IsEmpty)
        {
            return EmitEmbeddedAssetOrDiagnostic(candidate, attr.Span);
        }

        return $"global::Ravia.ImageSource.FromFile(\"{EscapeCSharpString(raw)}\")";
    }

    private static bool IsRootedFilesystemPath(string path) =>
        path.StartsWith("/", StringComparison.Ordinal) ||
        path.StartsWith("\\", StringComparison.Ordinal) ||
        (path.Length >= 3 && IsAsciiLetter(path[0]) && path[1] == ':' && (path[2] == '\\' || path[2] == '/'));

    private static bool IsAsciiLetter(char c) =>
        (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');

    private string ParseImageFitAttr(RazorAttributeNode attr)
    {
        if (attr.ValueKind == RazorAttributeValueKind.Expression)
        {
            return $"(global::Ravia.ImageFit?)({attr.Value})";
        }

        string trimmed = attr.Value.Trim();
        if (trimmed.StartsWith("ImageFit.", StringComparison.Ordinal))
        {
            trimmed = trimmed.Substring("ImageFit.".Length);
        }

        return trimmed switch
        {
            "Fill" => "(global::Ravia.ImageFit?)global::Ravia.ImageFit.Fill",
            "Cover" => "(global::Ravia.ImageFit?)global::Ravia.ImageFit.Cover",
            "Contain" => "(global::Ravia.ImageFit?)global::Ravia.ImageFit.Contain",
            "None" => "(global::Ravia.ImageFit?)global::Ravia.ImageFit.None",
            _ => EmitInvalidImageFit(attr),
        };
    }

    private string EmitInvalidImageFit(RazorAttributeNode attr)
    {
        _diagnostics.Add(new RazorDiagnosticInfo(
            "RAV004",
            attr.Span,
            $"Invalid 'Fit' value '{attr.Value}' on '<Image>'; expected Fill, Cover, Contain, or None."));
        return "null";
    }

    private string ParsePlaceholderColorAttr(RazorAttributeNode attr)
    {
        if (attr.ValueKind == RazorAttributeValueKind.Expression)
        {
            return attr.Value;
        }

        string token = attr.Value.Trim();
        if (token.StartsWith("bg-", StringComparison.Ordinal))
        {
            string colorPart = token.Substring(3);
            if (TailwindColorTable.TryParseColor(colorPart, ColorChannelKind.Background, out TailwindColor color, out string? malformed, _customTheme))
            {
                return StyleCodeEmitter.FormatColorToken(color);
            }

            if (malformed is not null)
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV012", attr.Span, token, malformed));
                return "default(global::Ravia.ColorToken)";
            }
        }

        string suggestion = TailwindSuggestions.FormatDidYouMean(token);
        _diagnostics.Add(new RazorDiagnosticInfo("RAV010", attr.Span, token, suggestion));
        return "default(global::Ravia.ColorToken)";
    }
}
