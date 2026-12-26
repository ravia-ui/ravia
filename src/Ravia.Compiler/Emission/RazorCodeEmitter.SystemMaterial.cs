using System.Globalization;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;
using Ravia.Compiler.WebCss;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private static readonly string[] ValidWindowMaterialNames =
    {
        "None",
        "Glass",
        "Sidebar",
        "Header",
        "Popover",
        "HudWindow",
        "UnderWindowBackground",
    };

    private void EmitSystemMaterial(RazorElementNode el, int indent)
    {
        ParsedClassAttribute? parsedClass = null;
        string? dynamicStyleExpr = null;
        SourceSpan dynamicStyleSpan = default;
        string? explicitKeyExpr = null;
        string? heroKeyExpr = null;
        string? ariaLabelExpr = null;
        string? testIdExpr = null;
        string materialExpr = "global::Ravia.Bridge.WindowMaterial.Sidebar";
        string fallbackColorExpr = "global::Ravia.ColorToken.FromTheme(global::Ravia.ThemeColorId.Surface)";
        PrimitiveStyleSelectorAttrs selectors = default;
        var boundEvents = new List<BoundEvent>();

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "Class", StringComparison.Ordinal))
            {
                parsedClass = ParseClassAttr(attr);
            }
            else if (TryParsePrimitiveStyleSelectorAttr(attr, "SystemMaterial", ref selectors))
            {
            }
            else if (TryParseDynamicStyleAttribute(attr, "SystemMaterial", ref dynamicStyleExpr, ref dynamicStyleSpan))
            {
            }
            else if (string.Equals(attr.Name, "@key", StringComparison.Ordinal))
            {
                explicitKeyExpr = attr.Value;
            }
            else if (TryParseHeroKeyAttribute(attr, ref heroKeyExpr))
            {
            }
            else if (string.Equals(attr.Name, "Material", StringComparison.Ordinal))
            {
                if (attr.ValueKind == RazorAttributeValueKind.Expression)
                {
                    if (RazorLexer.ContainsForbiddenJsInterop(attr.Value, out string jsToken, out _, out _))
                    {
                        _diagnostics.Add(new RazorDiagnosticInfo("RAV002", attr.Span, jsToken));
                    }
                    else
                    {
                        materialExpr = $"(global::Ravia.Bridge.WindowMaterial)({attr.Value})";
                    }
                }
                else if (TryParseWindowMaterialLiteral(attr.Value, out string member))
                {
                    materialExpr = "global::Ravia.Bridge.WindowMaterial." + member;
                }
                else
                {
                    string sug = TailwindSuggestions.FormatDidYouMeanFromList(attr.Value.Trim(), ValidWindowMaterialNames);
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV069",
                        attr.Span,
                        attr.Value,
                        $"unknown WindowMaterial '{attr.Value.Trim()}' (expected None, Glass, Sidebar, Header, Popover, HudWindow, or UnderWindowBackground){sug}"));
                }
            }
            else if (string.Equals(attr.Name, "FallbackColor", StringComparison.Ordinal))
            {
                if (attr.ValueKind == RazorAttributeValueKind.Expression)
                {
                    if (RazorLexer.ContainsForbiddenJsInterop(attr.Value, out string jsToken, out _, out _))
                    {
                        _diagnostics.Add(new RazorDiagnosticInfo("RAV002", attr.Span, jsToken));
                    }
                    else
                    {
                        fallbackColorExpr = $"(global::Ravia.ColorToken)({attr.Value})";
                    }
                }
                else if (TryParseFallbackColorLiteral(attr.Value, _customTheme, out TailwindColor parsedFallback, out string? colorErr))
                {
                    fallbackColorExpr = StyleCodeEmitter.FormatColorToken(parsedFallback);
                }
                else
                {
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV069",
                        attr.Span,
                        attr.Value,
                        colorErr ?? $"invalid FallbackColor '{attr.Value.Trim()}' (expected a theme color like 'surface', a custom @theme color, or '[#RRGGBB]')"));
                }
            }
            else if (TryParseNodeMetadataAttribute(attr, ref ariaLabelExpr, ref testIdExpr))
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
                    $"Unsupported attribute '{attr.Name}' on Ravia primitive '<SystemMaterial>'."));
            }
        }

        parsedClass ??= new ParsedClassAttribute(new CompiledStyleSpec());
        FinalizePrimitiveStyleSelectors("SystemMaterial", parsedClass, ref selectors);
        bool usesStyleProvider = selectors.UsesStyleProvider;
        bool hasTooltipChild = HasDirectTooltipChild(el.Children);
        bool hasGestureEvents = HasAnyGestureEvent(boundEvents);
        int styleId = _styleCounter++;
        string stylePrefix = "Style_N" + styleId.ToString(CultureInfo.InvariantCulture);
        uint baseKey = ++_keyCounter;
        string stableKeyExpr = BuildStableKeyExpression(baseKey, explicitKeyExpr);
        ushort eventSlotId = RegisterBoundEvents(boundEvents, el.Span);
        string interactionFlagsExpr = ComputeInteractionFlagsExpr(
            isButton: false,
            boundEvents,
            parsedClass,
            forceHoverable: hasTooltipChild || selectors.EffectiveTargetHoverOrActive,
            forceFocusable: selectors.EffectiveTargetFocus);

        SeedInheritedStaticTextDefaults(parsedClass, seedAllUnsetBase: dynamicStyleExpr is not null || parsedClass.HasAnyResponsive, usesStyleProvider: usesStyleProvider);
        bool needsNodeVisuals = parsedClass.NeedsNodeAttachment || dynamicStyleExpr is not null || usesStyleProvider || heroKeyExpr is not null;
        bool hasKeyVar = explicitKeyExpr is not null || _keyScopes.Count > 0 || hasTooltipChild || hasGestureEvents;
        bool needsBlock = NeedsStyleBlock(parsedClass, dynamicStyleExpr, usesStyleProvider) || hasKeyVar || ariaLabelExpr is not null || testIdExpr is not null || needsNodeVisuals;

        int innerIndent = BeginOptionalBlock(needsBlock, indent);
        string keyArg = EmitKeyVarIfNeeded(hasKeyVar, styleId, stableKeyExpr, innerIndent);
        EmitElementDiagnostics(el, baseKey, explicitKeyExpr, keyArg, innerIndent);
        string styleVar = "__s" + styleId.ToString(CultureInfo.InvariantCulture);
        string styleArg = EmitStyleResolution(
            styleId,
            stylePrefix,
            parsedClass,
            isButton: false,
            isContainer: true,
            isText: false,
            forceLocalStyleVar: dynamicStyleExpr is not null,
            keyArg,
            innerIndent,
            dynamicStyleExpr,
            dynamicStyleSpan,
            selectors: selectors);
        EmitEventBindingsIfNeeded(eventSlotId, keyArg, boundEvents, innerIndent);

        AppendIndent(innerIndent);
        string? nodeVar = EmitAccessibilityCapturePrefix(ariaLabelExpr: null, styleId, testIdExpr, forceCapture: needsNodeVisuals || hasGestureEvents);
        if (nodeVar is null)
        {
            _renderBody.Append("_ = ");
        }

        _renderBody.Append("b.OpenSystemMaterial(").Append(styleArg)
            .Append(", ").Append(materialExpr)
            .Append(", ").Append(fallbackColorExpr)
            .Append(", selfId.Value, ").Append(keyArg)
            .Append(", ").Append(interactionFlagsExpr)
            .Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture));
        if (ariaLabelExpr is not null)
        {
            _renderBody.Append(", ariaLabel: ").Append(ariaLabelExpr);
        }

        _renderBody.AppendLine(");");
        EmitSetAccessibilityLabelIfNeeded(ariaLabelExpr: null, nodeVar, keyArg, innerIndent, testIdExpr);
        EmitNodeVisualsAttachmentIfNeeded(styleId, parsedClass, dynamicStyleExpr, keyArg, nodeVar, innerIndent, heroKeyExpr, usesStyleProvider: usesStyleProvider);
        EmitGestureRegistrationIfNeeded(boundEvents, gestureEagerExpr: null, nodeVar, keyArg, eventSlotId, innerIndent);

        if (!el.Children.IsEmpty)
        {
            KeyScopeFrame? shadowed = explicitKeyExpr is not null ? PushExplicitKeyScope(keyArg) : null;
            bool pushedText = PushTextStyleScope(stylePrefix, styleVar, parsedClass, hasDynamicStyle: dynamicStyleExpr is not null, usesStyleProvider: usesStyleProvider);
            bool pushedNodeExt = PushNodeExtScope(styleId, parsedClass, dynamicStyleExpr, innerIndent, usesStyleProvider: usesStyleProvider);
            _enclosingElementKeys.Add(keyArg);

            EmitNodeList(el.Children, innerIndent);

            _enclosingElementKeys.RemoveAt(_enclosingElementKeys.Count - 1);
            PopNodeExtScope(pushedNodeExt);
            if (pushedText)
            {
                _textStyleScopes.RemoveAt(_textStyleScopes.Count - 1);
            }

            if (explicitKeyExpr is not null)
            {
                PopExplicitKeyScope(shadowed);
            }
        }

        AppendIndent(innerIndent);
        _renderBody.AppendLine("b.CloseSystemMaterial();");
        EndOptionalBlock(needsBlock, indent);
    }

    private void EmitWebSystemMaterial(RazorElementNode el, int indent)
    {
        WebElementRecord? rec = null;
        _webElementRecords?.TryGetValue(el, out rec);
        uint baseKey = rec is not null && rec.BaseKey != 0u ? rec.BaseKey : ++_webSyntheticKeyCounter;
        ushort eventSlotId = rec?.EventSlotId ?? 0;

        string? explicitKeyExpr = FindWebAttrValue(el, "@key");
        string keyExpr = BuildWebStableKeyExpression(baseKey, explicitKeyExpr);
        string ariaArg = BuildWebOptionalStringArg(el, "AriaLabel");
        string testIdArg = BuildWebOptionalStringArg(el, "TestId");
        string flagsExpr = BuildWebInteractionFlagsExpr(isButton: false, rec?.BoundEvents);
        string? eventMaskExpr = ResolveWebEventMaskExpr(isButton: false, eventSlotId, rec?.BoundEvents);

        string materialExpr = "global::Ravia.Bridge.WindowMaterial.Sidebar";
        string materialCssSuffix = "sidebar";
        bool materialIsDynamic = false;
        string? fallbackCssLiteral = null;
        string? fallbackColorTokenExpr = null;

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "Material", StringComparison.Ordinal))
            {
                if (attr.ValueKind == RazorAttributeValueKind.Expression)
                {
                    materialExpr = $"(global::Ravia.Bridge.WindowMaterial)({attr.Value})";
                    materialIsDynamic = true;
                }
                else if (TryParseWindowMaterialLiteral(attr.Value, out string member))
                {
                    materialExpr = "global::Ravia.Bridge.WindowMaterial." + member;
                    materialCssSuffix = ToMaterialCssSuffix(member);
                }
            }
            else if (string.Equals(attr.Name, "FallbackColor", StringComparison.Ordinal))
            {
                if (attr.ValueKind == RazorAttributeValueKind.Expression)
                {
                    fallbackColorTokenExpr = $"(global::Ravia.ColorToken)({attr.Value})";
                }
                else if (TryParseFallbackColorLiteral(attr.Value, _customTheme, out TailwindColor parsedFallback, out _))
                {
                    fallbackCssLiteral = WebCssRuleEmitter.FormatCssColor(parsedFallback, _customTheme);
                }
            }
        }

        bool styleHook = HasWebM16StyleHook();
        bool needsBlock = explicitKeyExpr is not null || _webKeyScopes.Count > 0 || (rec?.BoundEvents is { Count: > 0 }) || eventMaskExpr is not null || styleHook;
        int inner = indent;
        string keyArg = keyExpr;
        if (needsBlock)
        {
            AppendWebIndent(indent);
            _webBody.AppendLine("{");
            inner = indent + 4;
            string keyVar = "__wk" + baseKey.ToString(CultureInfo.InvariantCulture);
            AppendWebIndent(inner);
            _webBody.Append("uint ").Append(keyVar).Append(" = ").Append(keyExpr).AppendLine(";");
            keyArg = keyVar;
        }

        EmitWebEventBindingsIfNeeded(rec, keyArg, inner);

        string nodeVar = "__wn" + baseKey.ToString(CultureInfo.InvariantCulture);
        if (_webCapabilities.HasSystemMaterialApi)
        {
            string classArg = BuildWebClassArg(el, basePrefix: null);
            AppendWebIndent(inner);
            if (eventMaskExpr is not null || styleHook)
            {
                _webBody.Append("int ").Append(nodeVar).Append(" = ");
            }

            if (fallbackCssLiteral is not null)
            {
                _webBody.Append("b.OpenSystemMaterial(").Append(materialExpr)
                    .Append(", \"").Append(EscapeCSharpString(fallbackCssLiteral)).Append("\"u8")
                    .Append(", selfId.Value, ").Append(keyArg)
                    .Append(", ").Append(classArg)
                    .Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture))
                    .Append(", ").Append(flagsExpr)
                    .Append(", ").Append(ariaArg)
                    .Append(", ").Append(testIdArg).AppendLine(");");
            }
            else
            {
                string tokExpr = fallbackColorTokenExpr ?? "global::Ravia.ColorToken.FromTheme(global::Ravia.ThemeColorId.Surface)";
                _webBody.Append("b.OpenSystemMaterial(").Append(materialExpr)
                    .Append(", ").Append(tokExpr)
                    .Append(", selfId.Value, ").Append(keyArg)
                    .Append(", ").Append(classArg)
                    .Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture))
                    .Append(", ").Append(flagsExpr)
                    .Append(", ").Append(ariaArg)
                    .Append(", ").Append(testIdArg).AppendLine(");");
            }
        }
        else
        {
            string fallbackPrefix = materialIsDynamic
                ? "ravia-system-material"
                : "ravia-system-material ravia-material-" + materialCssSuffix;
            string classArg = BuildWebClassArg(el, fallbackPrefix);
            AppendWebIndent(inner);
            if (eventMaskExpr is not null || styleHook)
            {
                _webBody.Append("int ").Append(nodeVar).Append(" = ");
            }

            _webBody.Append("b.OpenElement(global::Ravia.Web.WebNodeKind.Box, selfId.Value, ").Append(keyArg)
                .Append(", ").Append(classArg)
                .Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture))
                .Append(", ").Append(flagsExpr)
                .Append(", ").Append(ariaArg)
                .Append(", ").Append(testIdArg).AppendLine(");");
        }

        if (eventMaskExpr is not null)
        {
            AppendWebIndent(inner);
            _webBody.Append("b.SetNodeEventMask(").Append(nodeVar).Append(", ").Append(eventMaskExpr).AppendLine(");");
        }

        EmitWebPrimitiveStyleMetadata(el, nodeVar, inner);

        KeyScopeFrame? shadowed = explicitKeyExpr is not null ? PushWebExplicitKeyScope(keyArg) : null;
        EmitWebNodeList(el.Children, inner);
        if (explicitKeyExpr is not null)
        {
            PopWebExplicitKeyScope(shadowed);
        }

        AppendWebIndent(inner);
        _webBody.AppendLine(_webCapabilities.HasSystemMaterialApi ? "b.CloseSystemMaterial();" : "b.CloseElement();");

        if (needsBlock)
        {
            AppendWebIndent(indent);
            _webBody.AppendLine("}");
        }
    }

    private static bool TryParseWindowMaterialLiteral(string raw, out string enumMember)
    {
        enumMember = string.Empty;
        string trimmed = raw.Trim();
        if (trimmed.StartsWith("global::Ravia.Bridge.WindowMaterial.", StringComparison.Ordinal))
        {
            trimmed = trimmed.Substring("global::Ravia.Bridge.WindowMaterial.".Length);
        }
        else if (trimmed.StartsWith("WindowMaterial.", StringComparison.Ordinal))
        {
            trimmed = trimmed.Substring("WindowMaterial.".Length);
        }

        for (int i = 0; i < ValidWindowMaterialNames.Length; i++)
        {
            if (string.Equals(trimmed, ValidWindowMaterialNames[i], StringComparison.Ordinal))
            {
                enumMember = ValidWindowMaterialNames[i];
                return true;
            }
        }

        return false;
    }

    private static string ToMaterialCssSuffix(string enumMember) => enumMember switch
    {
        "None" => "none",
        "Glass" => "glass",
        "Header" => "header",
        "Popover" => "popover",
        "HudWindow" => "hud-window",
        "UnderWindowBackground" => "under-window-background",
        _ => "sidebar",
    };

    private static bool TryParseFallbackColorLiteral(
        string raw,
        CustomThemeModel customTheme,
        out TailwindColor color,
        out string? errorReason)
    {
        string trimmed = raw.Trim();
        if (trimmed.StartsWith("bg-", StringComparison.Ordinal))
        {
            trimmed = trimmed.Substring(3);
        }

        if (trimmed.StartsWith("#", StringComparison.Ordinal))
        {
            trimmed = "[" + trimmed + "]";
        }

        return TailwindColorTable.TryParseColor(trimmed, ColorChannelKind.Background, out color, out errorReason, customTheme);
    }
}
