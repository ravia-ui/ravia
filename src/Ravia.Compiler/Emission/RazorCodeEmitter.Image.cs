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
        bool srcIsStaticLiteral = false;
        string fitExpr = "null";
        string placeholderExpr = "default(global::Ravia.ColorToken)";
        var boundEvents = new List<BoundEvent>();

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "Class", StringComparison.Ordinal))
            {
                parsedClass = TailwindParser.ParseClassAttribute(attr.Value, attr.ValueSpan.Length > 0 ? attr.ValueSpan : attr.Span, _diagnostics);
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
            else if (string.Equals(attr.Name, "Placeholder", StringComparison.Ordinal))
            {
                placeholderExpr = ParsePlaceholderColorAttr(attr);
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

        if (srcExpr is null)
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV004",
                el.Span,
                "Missing required 'Src' attribute on '<Image>'."));
            return;
        }

        parsedClass ??= new ParsedClassAttribute(new CompiledStyleSpec());

        int styleId = _styleCounter++;
        string stylePrefix = "Style_N" + styleId.ToString(CultureInfo.InvariantCulture);
        uint baseKey = ++_keyCounter;
        string stableKeyExpr = BuildStableKeyExpression(baseKey, explicitKeyExpr);
        ushort eventSlotId = RegisterBoundEvents(boundEvents, el.Span);
        string interactionFlagsExpr = ComputeInteractionFlagsExpr(isButton: false, boundEvents, parsedClass);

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
            dynamicStyleSpan);
        EmitEventBindingsIfNeeded(eventSlotId, keyArg, boundEvents, innerIndent);

        string srcRef;
        if (srcIsStaticLiteral)
        {
            // Cache literal ImageSource once per component type so typeof(T).Assembly is never
            // re-evaluated in Render() (guarantees 0 B GC per frame under NativeAOT).
            srcRef = "ImageSrc_N" + styleId.ToString(CultureInfo.InvariantCulture);
            _staticFields.Append("    private static readonly global::Ravia.ImageSource ")
                .Append(srcRef).Append(" = ").Append(srcExpr).AppendLine(";");
        }
        else
        {
            srcRef = "__imgSrc" + styleId.ToString(CultureInfo.InvariantCulture);
            AppendIndent(innerIndent);
            _renderBody.Append("global::Ravia.ImageSource ").Append(srcRef).Append(" = ").Append(srcExpr).AppendLine(";");
        }

        string? effectiveAltExpr = ariaLabelExpr ?? altExpr;
        AppendIndent(innerIndent);
        string? nodeVar = EmitAccessibilityCapturePrefix(ariaLabelExpr: null, styleId, testIdExpr);
        if (nodeVar is null)
        {
            _renderBody.Append("_ = ");
        }

        _renderBody.Append("b.Image(").Append(styleArg)
            .Append(", in ").Append(srcRef)
            .Append(", fitOverride: ").Append(fitExpr)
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

        EndOptionalBlock(needsBlock: true, indent);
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
            return $"global::Ravia.ImageSource.FromEmbedded(typeof({_doc.ComponentName}).Assembly, \"{EscapeCSharpString(candidate)}\")";
        }

        if (!_assets.IsEmpty)
        {
            return EmitEmbeddedAssetOrDiagnostic(candidate, attr.Span);
        }

        return $"global::Ravia.ImageSource.FromFile(\"{EscapeCSharpString(raw)}\")";
    }

    private string EmitEmbeddedAssetOrDiagnostic(string normalized, SourceSpan span)
    {
        if (HasDeclaredAsset(normalized))
        {
            return $"global::Ravia.ImageSource.FromEmbedded(typeof({_doc.ComponentName}).Assembly, \"{EscapeCSharpString(normalized)}\")";
        }

        string[] candidates = new string[_assets.Length];
        for (int i = 0; i < _assets.Length; i++)
        {
            candidates[i] = _assets[i];
        }

        string suggestion = TailwindSuggestions.FormatDidYouMeanFromList(normalized, candidates);
        _diagnostics.Add(new RazorDiagnosticInfo("RAV021", span, normalized, suggestion));
        return "global::Ravia.ImageSource.None";
    }

    private bool HasDeclaredAsset(string normalized)
    {
        for (int i = 0; i < _assets.Length; i++)
        {
            if (string.Equals(_assets[i], normalized, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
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
            if (TailwindColorTable.TryParseColor(colorPart, ColorChannelKind.Background, out TailwindColor color, out string? malformed))
            {
                return color.IsLiteral
                    ? $"global::Ravia.ColorToken.FromHexRgba(0x{color.LiteralRgba8.ToString("X8", CultureInfo.InvariantCulture)}u)"
                    : $"global::Ravia.ColorToken.FromTheme(global::Ravia.ThemeColorId.{color.ThemeEnumMember})";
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
