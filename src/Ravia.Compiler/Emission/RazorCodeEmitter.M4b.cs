using System.Globalization;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private void EmitIcon(RazorElementNode el, int indent)
    {
        if (!el.Children.IsEmpty)
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV003",
                el.Span,
                "'<Icon>' is a leaf primitive and cannot contain child elements."));
            return;
        }

        ParsedClassAttribute? parsedClass = null;
        string? dynamicStyleExpr = null;
        SourceSpan dynamicStyleSpan = default;
        string? explicitKeyExpr = null;
        string? ariaLabelExpr = null;
        string? testIdExpr = null;
        string? heroKeyExpr = null;
        RazorAttributeNode? nameAttr = null;
        RazorAttributeNode? pathAttr = null;
        RazorAttributeNode? srcAttr = null;
        string viewBoxExpr = "24f";
        string strokeWidthExpr = "0f";
        bool hasExplicitViewBox = false;
        bool hasExplicitStrokeWidth = false;
        var boundEvents = new List<BoundEvent>();

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "Class", StringComparison.Ordinal))
            {
                parsedClass = TailwindParser.ParseClassAttribute(attr.Value, attr.ValueSpan.Length > 0 ? attr.ValueSpan : attr.Span, _diagnostics, _customTheme);
            }
            else if (TryParseDynamicStyleAttribute(attr, "Icon", ref dynamicStyleExpr, ref dynamicStyleSpan))
            {
            }
            else if (string.Equals(attr.Name, "@key", StringComparison.Ordinal))
            {
                explicitKeyExpr = attr.Value;
            }
            else if (TryParseNodeMetadataAttribute(attr, ref ariaLabelExpr, ref testIdExpr))
            {
            }
            else if (TryParseHeroKeyAttribute(attr, ref heroKeyExpr))
            {
            }
            else if (string.Equals(attr.Name, "Name", StringComparison.Ordinal))
            {
                nameAttr = attr;
            }
            else if (string.Equals(attr.Name, "Path", StringComparison.Ordinal))
            {
                pathAttr = attr;
            }
            else if (string.Equals(attr.Name, "Src", StringComparison.Ordinal))
            {
                srcAttr = attr;
            }
            else if (string.Equals(attr.Name, "ViewBox", StringComparison.Ordinal))
            {
                viewBoxExpr = ParseFloatAttr(attr, "ViewBox", "Icon");
                hasExplicitViewBox = true;
            }
            else if (string.Equals(attr.Name, "StrokeWidth", StringComparison.Ordinal))
            {
                strokeWidthExpr = ParseFloatAttr(attr, "StrokeWidth", "Icon");
                hasExplicitStrokeWidth = true;
            }
            else if (TryBindEventAttribute(attr, boundEvents))
            {
            }
            else
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV004",
                    attr.Span,
                    $"Unsupported attribute '{attr.Name}' on Ravia primitive '<Icon>'."));
            }
        }

        int sourceAttrCount = (nameAttr is not null ? 1 : 0) + (pathAttr is not null ? 1 : 0) + (srcAttr is not null ? 1 : 0);
        if (sourceAttrCount == 0)
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV004",
                el.Span,
                "'<Icon>' requires exactly one of 'Name' (built-in RaviaIcon), 'Path' (monochrome SVG path), or 'Src' (embedded asset:// SVG icon)."));
            return;
        }

        if (sourceAttrCount > 1)
        {
            SourceSpan conflictSpan = srcAttr?.Span ?? pathAttr!.Span;
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV004",
                conflictSpan,
                "'<Icon>' cannot combine 'Name', 'Path', and 'Src'; provide exactly one."));
            return;
        }

        string iconArgExpr;
        bool isPathMode = pathAttr is not null;
        bool isSrcMode = srcAttr is not null;
        bool srcIsStaticLiteral = false;
        if (isSrcMode)
        {
            iconArgExpr = ResolveIconSrcAttr(srcAttr!, out srcIsStaticLiteral);
        }
        else if (!isPathMode)
        {
            if (nameAttr!.ValueKind == RazorAttributeValueKind.Expression)
            {
                if (RazorLexer.ContainsForbiddenJsInterop(nameAttr.Value, out string jsToken, out _, out _))
                {
                    _diagnostics.Add(new RazorDiagnosticInfo("RAV002", nameAttr.Span, jsToken));
                }

                iconArgExpr = nameAttr.Value;
            }
            else
            {
                string trimmedName = nameAttr.Value.Trim();
                if (trimmedName.StartsWith("global::Ravia.RaviaIcon.", StringComparison.Ordinal))
                {
                    trimmedName = trimmedName.Substring("global::Ravia.RaviaIcon.".Length);
                }
                else if (trimmedName.StartsWith("Ravia.RaviaIcon.", StringComparison.Ordinal))
                {
                    trimmedName = trimmedName.Substring("Ravia.RaviaIcon.".Length);
                }
                else if (trimmedName.StartsWith("RaviaIcon.", StringComparison.Ordinal))
                {
                    trimmedName = trimmedName.Substring("RaviaIcon.".Length);
                }

                if (!IsValidCSharpIdentifier(trimmedName))
                {
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV004",
                        nameAttr.Span,
                        $"Invalid 'Name' value '{nameAttr.Value}' on '<Icon>'; expected a RaviaIcon member name (e.g., Name=\"Search\" or Name=\"RaviaIcon.Search\") or '@expr'."));
                    return;
                }

                iconArgExpr = "global::Ravia.RaviaIcon." + trimmedName;
            }
        }
        else
        {
            if (pathAttr!.ValueKind == RazorAttributeValueKind.Expression)
            {
                if (RazorLexer.ContainsForbiddenJsInterop(pathAttr.Value, out string jsToken, out _, out _))
                {
                    _diagnostics.Add(new RazorDiagnosticInfo("RAV002", pathAttr.Span, jsToken));
                }

                iconArgExpr = pathAttr.Value;
            }
            else
            {
                iconArgExpr = "\"" + EscapeCSharpString(pathAttr.Value) + "\"u8";
            }
        }

        parsedClass ??= new ParsedClassAttribute(new CompiledStyleSpec());
        int styleId = _styleCounter++;
        string stylePrefix = "Style_N" + styleId.ToString(CultureInfo.InvariantCulture);
        uint baseKey = ++_keyCounter;
        string stableKeyExpr = BuildStableKeyExpression(baseKey, explicitKeyExpr);
        ushort eventSlotId = RegisterBoundEvents(boundEvents, el.Span);
        string baseInteractionExpr = ComputeInteractionFlagsExpr(isButton: false, boundEvents, parsedClass);
        string interactionFlagsExpr = BuildInteractionFlagsWithRippleExpr(styleId, baseInteractionExpr, parsedClass, out string? rippleModeExpr);

        // Inherit ONLY TextColor from parent text scopes (never FontSize/LineHeight/FontWeight/TextNoWrap/TextEllipsis).
        SeedInheritedIconTextColor(parsedClass);
        bool needsIconDynamicColor = NeedsInheritedDynamicIconTextColor(parsedClass);
        bool needsNodeVisuals = parsedClass.NeedsNodeAttachment || dynamicStyleExpr is not null;
        bool hasKeyVar = explicitKeyExpr is not null || _keyScopes.Count > 0;
        bool needsBlock = NeedsStyleBlock(parsedClass, dynamicStyleExpr) ||
                          needsIconDynamicColor || hasKeyVar || ariaLabelExpr is not null || testIdExpr is not null || needsNodeVisuals || heroKeyExpr is not null;

        int innerIndent = BeginOptionalBlock(needsBlock, indent);
        string keyArg = EmitKeyVarIfNeeded(hasKeyVar, styleId, stableKeyExpr, innerIndent);
        EmitElementDiagnostics(el, baseKey, explicitKeyExpr, keyArg, innerIndent);
        string styleArg = EmitStyleResolution(
            styleId,
            stylePrefix,
            parsedClass,
            isButton: false,
            isContainer: false,
            isText: false,
            forceLocalStyleVar: needsIconDynamicColor || dynamicStyleExpr is not null,
            keyArg,
            innerIndent,
            dynamicStyleExpr,
            dynamicStyleSpan,
            inheritTextColorOnly: true);
        EmitEventBindingsIfNeeded(eventSlotId, keyArg, boundEvents, innerIndent);

        string? iconAssetFieldRef = null;
        if (isSrcMode && srcIsStaticLiteral)
        {
            iconAssetFieldRef = "IconSrc_N" + styleId.ToString(CultureInfo.InvariantCulture);
            _staticFields.Append("    private static readonly global::Ravia.RaviaIconAsset ")
                .Append(iconAssetFieldRef).Append(" = ").Append(iconArgExpr).AppendLine(";");
        }

        AppendLineDirective(_renderBody, el.Span);
        AppendIndent(innerIndent);
        string? nodeVar = EmitAccessibilityCapturePrefix(ariaLabelExpr, styleId, testIdExpr, forceCapture: needsNodeVisuals || heroKeyExpr is not null);
        if (isSrcMode)
        {
            string viewBoxOverrideArg = hasExplicitViewBox ? $"(float?)({viewBoxExpr})" : "null";
            string strokeOverrideArg = hasExplicitStrokeWidth ? $"(float?)({strokeWidthExpr})" : "null";
            _renderBody.Append("b.IconAsset(").Append(styleArg)
                .Append(", ").Append(iconAssetFieldRef ?? iconArgExpr)
                .Append(", ").Append(viewBoxOverrideArg)
                .Append(", ").Append(strokeOverrideArg)
                .Append(", selfId.Value, ").Append(keyArg)
                .Append(", ").Append(interactionFlagsExpr)
                .Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture));
        }
        else if (!isPathMode)
        {
            _renderBody.Append("b.Icon(").Append(styleArg)
                .Append(", ").Append(iconArgExpr)
                .Append(", ").Append(strokeWidthExpr)
                .Append(", selfId.Value, ").Append(keyArg)
                .Append(", ").Append(interactionFlagsExpr)
                .Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture));
        }
        else
        {
            _renderBody.Append("b.IconPath(").Append(styleArg)
                .Append(", ").Append(iconArgExpr)
                .Append(", ").Append(viewBoxExpr)
                .Append(", ").Append(strokeWidthExpr)
                .Append(", selfId.Value, ").Append(keyArg)
                .Append(", ").Append(interactionFlagsExpr)
                .Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture));
        }

        if (rippleModeExpr is not null)
        {
            _renderBody.Append(", rippleColorMode: ").Append(rippleModeExpr);
        }

        _renderBody.AppendLine(");");
        AppendLineHidden(_renderBody);
        EmitSetAccessibilityLabelIfNeeded(ariaLabelExpr, nodeVar, keyArg, innerIndent, testIdExpr);
        EmitNodeVisualsAttachmentIfNeeded(styleId, parsedClass, dynamicStyleExpr, keyArg, nodeVar, innerIndent, heroKeyExpr);
        EndOptionalBlock(needsBlock, indent);
    }

    private void EmitTextArea(RazorElementNode el, int indent)
    {
        if (!el.Children.IsEmpty)
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV003",
                el.Span,
                "'<TextArea>' is a leaf control and cannot contain child elements."));
            return;
        }

        ParsedClassAttribute? parsedClass = null;
        string? dynamicStyleExpr = null;
        SourceSpan dynamicStyleSpan = default;
        string? explicitKeyExpr = null;
        string? ariaLabelExpr = null;
        string? testIdExpr = null;
        string valueExpr = "null";
        bool hasControlledValue = false;
        bool hasExplicitValueAttr = false;
        string? bindValueExpr = null;
        SourceSpan bindValueSpan = default;
        string bindEventKind = "Input";
        RazorAttributeNode? placeholderAttr = null;
        string rowsExpr = "4";
        string isReadOnlyExpr = "false";
        var boundEvents = new List<BoundEvent>();

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "Class", StringComparison.Ordinal))
            {
                parsedClass = TailwindParser.ParseClassAttribute(attr.Value, attr.ValueSpan.Length > 0 ? attr.ValueSpan : attr.Span, _diagnostics, _customTheme);
            }
            else if (TryParseDynamicStyleAttribute(attr, "TextArea", ref dynamicStyleExpr, ref dynamicStyleSpan))
            {
            }
            else if (string.Equals(attr.Name, "@key", StringComparison.Ordinal))
            {
                explicitKeyExpr = attr.Value;
            }
            else if (TryParseNodeMetadataAttribute(attr, ref ariaLabelExpr, ref testIdExpr))
            {
            }
            else if (string.Equals(attr.Name, "Value", StringComparison.Ordinal))
            {
                if (bindValueExpr is not null)
                {
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV004",
                        attr.Span,
                        "'<TextArea>' cannot specify both 'Value' and '@bind-Value'."));
                    continue;
                }

                hasExplicitValueAttr = true;
                hasControlledValue = true;
                if (attr.ValueKind == RazorAttributeValueKind.Expression)
                {
                    if (RazorLexer.ContainsForbiddenJsInterop(attr.Value, out string jsToken, out _, out _))
                    {
                        _diagnostics.Add(new RazorDiagnosticInfo("RAV002", attr.Span, jsToken));
                    }

                    valueExpr = attr.Value;
                }
                else
                {
                    valueExpr = "\"" + EscapeCSharpString(attr.Value) + "\"";
                }
            }
            else if (string.Equals(attr.Name, "@bind-Value", StringComparison.Ordinal))
            {
                if (hasExplicitValueAttr)
                {
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV004",
                        attr.Span,
                        "'<TextArea>' cannot specify both 'Value' and '@bind-Value'."));
                    continue;
                }

                if (RazorLexer.ContainsForbiddenJsInterop(attr.Value, out string jsToken, out _, out _))
                {
                    _diagnostics.Add(new RazorDiagnosticInfo("RAV002", attr.Span, jsToken));
                    continue;
                }

                if (ValidateBindExpression(attr.Value, "@bind-Value", "TextArea", attr.Span))
                {
                    bindValueExpr = attr.Value.Trim();
                    bindValueSpan = attr.ValueSpan.Length > 0 ? attr.ValueSpan : attr.Span;
                    valueExpr = bindValueExpr;
                    hasControlledValue = true;
                }
            }
            else if (string.Equals(attr.Name, "@bind-Value:event", StringComparison.Ordinal))
            {
                string evVal = attr.Value.Trim();
                if (string.Equals(evVal, "OnInput", StringComparison.Ordinal))
                {
                    bindEventKind = "Input";
                }
                else if (string.Equals(evVal, "OnChange", StringComparison.Ordinal))
                {
                    bindEventKind = "Change";
                }
                else
                {
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV004",
                        attr.Span,
                        $"Invalid '@bind-Value:event' value '{attr.Value}' on '<TextArea>' (expected 'OnInput' or 'OnChange')."));
                }
            }
            else if (string.Equals(attr.Name, "Placeholder", StringComparison.Ordinal))
            {
                placeholderAttr = attr;
            }
            else if (string.Equals(attr.Name, "Rows", StringComparison.Ordinal))
            {
                rowsExpr = ParseIntAttr(attr, "Rows", "TextArea");
            }
            else if (string.Equals(attr.Name, "ReadOnly", StringComparison.Ordinal))
            {
                isReadOnlyExpr = ParseBoolAttr(attr, "ReadOnly", "TextArea");
            }
            else if (TryBindEventAttribute(attr, boundEvents))
            {
            }
            else
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV004",
                    attr.Span,
                    $"Unsupported attribute '{attr.Name}' on Ravia primitive '<TextArea>'."));
            }
        }

        if (bindValueExpr is not null)
        {
            boundEvents.Add(new BoundEvent(
                bindEventKind,
                handlerName: string.Empty,
                passEvent: false,
                span: bindValueSpan,
                bindAssignExpr: bindValueExpr));
        }

        parsedClass ??= new ParsedClassAttribute(new CompiledStyleSpec());
        int styleId = _styleCounter++;
        string stylePrefix = "Style_N" + styleId.ToString(CultureInfo.InvariantCulture);
        uint baseKey = ++_keyCounter;
        string stableKeyExpr = BuildStableKeyExpression(baseKey, explicitKeyExpr);
        ushort eventSlotId = RegisterBoundEvents(boundEvents, el.Span);
        string interactionFlagsExpr = ComputeInteractionFlagsExpr(false, boundEvents, parsedClass, forceTextInput: true);

        SeedInheritedStaticTextDefaults(parsedClass, seedAllUnsetBase: true);
        bool needsTextDynamicFallback = NeedsInheritedDynamicTextFallback(parsedClass);
        bool needsNodeVisuals = parsedClass.NeedsNodeAttachment || dynamicStyleExpr is not null;
        bool hasKeyVar = explicitKeyExpr is not null || _keyScopes.Count > 0;
        bool needsBlock = NeedsStyleBlock(parsedClass, dynamicStyleExpr) ||
                          needsTextDynamicFallback || hasKeyVar || ariaLabelExpr is not null || testIdExpr is not null || needsNodeVisuals;

        int innerIndent = BeginOptionalBlock(needsBlock, indent);
        string keyArg = EmitKeyVarIfNeeded(hasKeyVar, styleId, stableKeyExpr, innerIndent);
        EmitElementDiagnostics(el, baseKey, explicitKeyExpr, keyArg, innerIndent);
        string styleArg = EmitStyleResolution(
            styleId,
            stylePrefix,
            parsedClass,
            isButton: false,
            isContainer: false,
            isText: true,
            forceLocalStyleVar: needsTextDynamicFallback || dynamicStyleExpr is not null,
            keyArg,
            innerIndent,
            dynamicStyleExpr,
            dynamicStyleSpan);
        EmitEventBindingsIfNeeded(eventSlotId, keyArg, boundEvents, innerIndent);
        string? focusRingArg = BuildDefaultFocusRingArg(styleId, parsedClass);

        AppendLineDirective(_renderBody, el.Span);
        AppendIndent(innerIndent);
        string? nodeVar = EmitAccessibilityCapturePrefix(ariaLabelExpr, styleId, testIdExpr, forceCapture: needsNodeVisuals);
        if (placeholderAttr is { ValueKind: RazorAttributeValueKind.Expression })
        {
            if (RazorLexer.ContainsForbiddenJsInterop(placeholderAttr.Value, out string jsToken, out _, out _))
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV002", placeholderAttr.Span, jsToken));
            }

            _renderBody.Append("b.TextAreaWithPlaceholder(").Append(styleArg)
                .Append(", ").Append(valueExpr)
                .Append(", ").Append(hasControlledValue ? "true" : "false")
                .Append(", ").Append(placeholderAttr.Value);
        }
        else
        {
            string placeholderUtf8 = placeholderAttr is null || placeholderAttr.Value.Length == 0
                ? "default"
                : "\"" + EscapeCSharpString(placeholderAttr.Value) + "\"u8";
            _renderBody.Append("b.TextArea(").Append(styleArg)
                .Append(", ").Append(valueExpr)
                .Append(", ").Append(hasControlledValue ? "true" : "false")
                .Append(", ").Append(placeholderUtf8);
        }

        _renderBody.Append(", ").Append(rowsExpr)
            .Append(", ").Append(isReadOnlyExpr)
            .Append(", selfId.Value, ").Append(keyArg)
            .Append(", ").Append(interactionFlagsExpr)
            .Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture));
        if (focusRingArg is not null)
        {
            _renderBody.Append(", applyDefaultFocusRing: ").Append(focusRingArg);
        }

        if (explicitKeyExpr is not null)
        {
            _renderBody.Append(", userKey: global::Ravia.RaviaKeys.ToUserKey(").Append(explicitKeyExpr).Append(')');
        }

        _renderBody.AppendLine(");");
        AppendLineHidden(_renderBody);
        EmitSetAccessibilityLabelIfNeeded(ariaLabelExpr, nodeVar, keyArg, innerIndent, testIdExpr);
        EmitNodeVisualsAttachmentIfNeeded(styleId, parsedClass, dynamicStyleExpr, keyArg, nodeVar, innerIndent);
        EndOptionalBlock(needsBlock, indent);
    }

    private string EmitZeroArgCallbackThunk(string methodPath, SourceSpan span)
    {
        int cbId = ++_fragmentCounter;
        string thunkName = "__Callback_" + cbId.ToString(CultureInfo.InvariantCulture);
        _fragmentMethods.Append("    private static void ").Append(thunkName).AppendLine("(object __owner)");
        _fragmentMethods.AppendLine("    {");
        AppendLineDirective(_fragmentMethods, span);
        _fragmentMethods.Append("        ((").Append(_doc.ComponentName).Append(")__owner).").Append(methodPath).AppendLine("();");
        AppendLineHidden(_fragmentMethods);
        _fragmentMethods.AppendLine("    }");
        _fragmentMethods.AppendLine();
        return thunkName;
    }

    private bool TryEmitTypedCallbackExpr(
        string tagName,
        RazorAttributeNode attr,
        TypedCallbackDescriptor typedCb,
        out string? valueExpr)
    {
        string rawCb = attr.Value.Trim();
        if (rawCb.IndexOf("=>", StringComparison.Ordinal) >= 0)
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV020", attr.Span, rawCb, attr.Name));
            valueExpr = null;
            return false;
        }

        if (!IsValidMethodPath(rawCb))
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV004",
                attr.Span,
                $"Invalid callback method path '{attr.Value}' for '{attr.Name}' on '<{tagName}>'; specify a named method (e.g., {attr.Name}=\"HandleValue\") or '@expr'."));
            valueExpr = null;
            return false;
        }

        SourceSpan cbSpan = attr.ValueSpan.Length > 0 ? attr.ValueSpan : attr.Span;
        int cbId = ++_fragmentCounter;
        string thunkName = "__TypedCallback_" + cbId.ToString(CultureInfo.InvariantCulture);
        _fragmentMethods.Append("    private static void ").Append(thunkName)
            .Append("(object __owner, ").Append(typedCb.ValueTypeName).AppendLine(" __value)");
        _fragmentMethods.AppendLine("    {");
        AppendLineDirective(_fragmentMethods, cbSpan);
        _fragmentMethods.Append("        ((").Append(_doc.ComponentName).Append(")__owner).")
            .Append(rawCb).AppendLine("(__value);");
        AppendLineHidden(_fragmentMethods);
        _fragmentMethods.AppendLine("    }");
        _fragmentMethods.AppendLine();

        valueExpr = $"new global::Ravia.RaviaCallback<{typedCb.ValueTypeName}>(this, {thunkName})";
        return true;
    }

    private bool TryEmitTypedLiteralParameterExpr(
        string tagName,
        RazorAttributeNode attr,
        LiteralParameterDescriptor litParam,
        out string valueExpr)
    {
        string raw = attr.Value.Trim();
        switch (litParam.Kind)
        {
            case LiteralParameterKind.Bool:
                if (string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase))
                {
                    valueExpr = "true";
                    return true;
                }

                if (string.Equals(raw, "false", StringComparison.OrdinalIgnoreCase))
                {
                    valueExpr = "false";
                    return true;
                }

                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV004",
                    attr.Span,
                    $"Invalid boolean literal '{attr.Value}' for '{attr.Name}' on '<{tagName}>'; expected 'true' or 'false'."));
                valueExpr = string.Empty;
                return false;

            case LiteralParameterKind.Int32:
                if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i32))
                {
                    valueExpr = i32.ToString(CultureInfo.InvariantCulture);
                    return true;
                }

                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV004",
                    attr.Span,
                    $"Invalid integer literal '{attr.Value}' for '{attr.Name}' on '<{tagName}>'."));
                valueExpr = string.Empty;
                return false;

            case LiteralParameterKind.Int64:
                if (long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out long i64))
                {
                    valueExpr = i64.ToString(CultureInfo.InvariantCulture) + "L";
                    return true;
                }

                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV004",
                    attr.Span,
                    $"Invalid 64-bit integer literal '{attr.Value}' for '{attr.Name}' on '<{tagName}>'."));
                valueExpr = string.Empty;
                return false;

            case LiteralParameterKind.Single:
                if (float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float f32) &&
                    !float.IsNaN(f32) && !float.IsInfinity(f32))
                {
                    valueExpr = f32.ToString("R", CultureInfo.InvariantCulture) + "f";
                    return true;
                }

                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV004",
                    attr.Span,
                    $"Invalid floating-point literal '{attr.Value}' for '{attr.Name}' on '<{tagName}>'."));
                valueExpr = string.Empty;
                return false;

            case LiteralParameterKind.Double:
                if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double f64) &&
                    !double.IsNaN(f64) && !double.IsInfinity(f64))
                {
                    valueExpr = f64.ToString("R", CultureInfo.InvariantCulture) + "d";
                    return true;
                }

                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV004",
                    attr.Span,
                    $"Invalid double literal '{attr.Value}' for '{attr.Name}' on '<{tagName}>'."));
                valueExpr = string.Empty;
                return false;

            case LiteralParameterKind.Decimal:
                if (decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal dec))
                {
                    valueExpr = dec.ToString(CultureInfo.InvariantCulture) + "m";
                    return true;
                }

                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV004",
                    attr.Span,
                    $"Invalid decimal literal '{attr.Value}' for '{attr.Name}' on '<{tagName}>'."));
                valueExpr = string.Empty;
                return false;

            case LiteralParameterKind.Enum:
                string enumType = litParam.EnumTypeName ?? string.Empty;
                string memberName = StripEnumPrefix(raw, enumType);
                if (!IsValidCSharpIdentifier(memberName) || string.IsNullOrEmpty(enumType))
                {
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV004",
                        attr.Span,
                        $"Invalid enum literal '{attr.Value}' for '{attr.Name}' on '<{tagName}>'; expected a member name of '{enumType}'."));
                    valueExpr = string.Empty;
                    return false;
                }

                valueExpr = enumType + "." + memberName;
                return true;

            default:
                valueExpr = string.Empty;
                return false;
        }
    }

    internal static string StripEnumPrefix(string raw, string fullyQualifiedEnumType)
    {
        if (string.IsNullOrEmpty(raw) || string.IsNullOrEmpty(fullyQualifiedEnumType))
        {
            return raw;
        }

        string withDot = fullyQualifiedEnumType + ".";
        if (raw.StartsWith(withDot, StringComparison.Ordinal))
        {
            return raw.Substring(withDot.Length);
        }

        if (fullyQualifiedEnumType.StartsWith("global::", StringComparison.Ordinal))
        {
            string noGlobal = fullyQualifiedEnumType.Substring("global::".Length) + ".";
            if (raw.StartsWith(noGlobal, StringComparison.Ordinal))
            {
                return raw.Substring(noGlobal.Length);
            }
        }

        int lastDot = fullyQualifiedEnumType.LastIndexOf('.');
        string shortPrefix = (lastDot >= 0 ? fullyQualifiedEnumType.Substring(lastDot + 1) : fullyQualifiedEnumType) + ".";
        if (raw.StartsWith(shortPrefix, StringComparison.Ordinal))
        {
            return raw.Substring(shortPrefix.Length);
        }

        return raw;
    }

    private bool TryParseScrollViewRefreshAndPagingAttr(
        RazorAttributeNode attr,
        ref string? isRefreshingExpr,
        ref string? pullThresholdExpr,
        ref string? endReachedThresholdExpr)
    {
        if (string.Equals(attr.Name, "IsRefreshing", StringComparison.Ordinal))
        {
            isRefreshingExpr = ParseBoolAttr(attr, "IsRefreshing", "ScrollView");
            return true;
        }

        if (string.Equals(attr.Name, "PullToRefreshThreshold", StringComparison.Ordinal))
        {
            pullThresholdExpr = ParseFloatAttr(attr, "PullToRefreshThreshold", "ScrollView");
            return true;
        }

        if (string.Equals(attr.Name, "EndReachedThreshold", StringComparison.Ordinal))
        {
            endReachedThresholdExpr = ParseFloatAttr(attr, "EndReachedThreshold", "ScrollView");
            return true;
        }

        return false;
    }

    private void AppendScrollViewExtendedArgs(
        string? scrollToEndKeyExpr,
        string? isRefreshingExpr,
        string? pullThresholdExpr,
        string? endReachedThresholdExpr,
        string? controllerExpr,
        string? scrollbarVisibilityExpr,
        List<BoundEvent> boundEvents)
    {
        bool hasRefreshEvent = false;
        bool hasEndReachedEvent = false;
        for (int i = 0; i < boundEvents.Count; i++)
        {
            if (string.Equals(boundEvents[i].EventKind, "ScrollRefresh", StringComparison.Ordinal))
            {
                hasRefreshEvent = true;
            }
            else if (string.Equals(boundEvents[i].EventKind, "ScrollEndReached", StringComparison.Ordinal))
            {
                hasEndReachedEvent = true;
            }
        }

        bool needsExtended = hasRefreshEvent ||
            hasEndReachedEvent ||
            isRefreshingExpr is not null ||
            pullThresholdExpr is not null ||
            endReachedThresholdExpr is not null ||
            controllerExpr is not null ||
            scrollbarVisibilityExpr is not null;

        if (!needsExtended)
        {
            if (scrollToEndKeyExpr is not null)
            {
                _renderBody.Append(", ").Append(scrollToEndKeyExpr);
            }

            return;
        }

        _renderBody.Append(", ").Append(scrollToEndKeyExpr ?? "0")
            .Append(", ").Append(hasRefreshEvent || isRefreshingExpr is not null ? "true" : "false")
            .Append(", ").Append(isRefreshingExpr ?? "false")
            .Append(", ").Append(pullThresholdExpr ?? "global::Ravia.ScrollStateTable.DefaultPullToRefreshThresholdPx")
            .Append(", ").Append(hasEndReachedEvent ? "true" : "false")
            .Append(", ").Append(endReachedThresholdExpr ?? "global::Ravia.ScrollStateTable.DefaultEndReachedThresholdPx");
        if (controllerExpr is not null || scrollbarVisibilityExpr is not null)
        {
            _renderBody.Append(", ").Append(controllerExpr ?? "null");
        }

        if (scrollbarVisibilityExpr is not null)
        {
            _renderBody.Append(", ").Append(scrollbarVisibilityExpr);
        }
    }

    private static string BuildInteractionFlagsWithRippleExpr(
        int styleId,
        string baseFlagsExpr,
        ParsedClassAttribute parsedClass,
        out string? rippleModeExpr)
    {
        rippleModeExpr = BuildRippleColorModeExpr(styleId, parsedClass, out bool isAlwaysActive, out bool isNeverActive);
        if (isNeverActive || rippleModeExpr is null)
        {
            return baseFlagsExpr;
        }

        if (isAlwaysActive)
        {
            return string.Equals(baseFlagsExpr, "global::Ravia.InteractionFlags.None", StringComparison.Ordinal)
                ? "global::Ravia.InteractionFlags.Ripple"
                : baseFlagsExpr + " | global::Ravia.InteractionFlags.Ripple";
        }

        string dynamicRippleFlag = $"({rippleModeExpr} != global::Ravia.RippleColorMode.None ? global::Ravia.InteractionFlags.Ripple : global::Ravia.InteractionFlags.None)";
        return string.Equals(baseFlagsExpr, "global::Ravia.InteractionFlags.None", StringComparison.Ordinal)
            ? dynamicRippleFlag
            : $"({baseFlagsExpr} | {dynamicRippleFlag})";
    }

    private static string? BuildRippleColorModeExpr(
        int styleId,
        ParsedClassAttribute parsedClass,
        out bool isAlwaysActive,
        out bool isNeverActive)
    {
        isAlwaysActive = false;
        isNeverActive = true;
        if (!parsedClass.HasAnyRippleDirective)
        {
            return null;
        }

        // Fold segments left-to-right so later tokens (e.g. `ripple @(off ? "ripple-none" : "")`) override earlier ones.
        string expr = "global::Ravia.RippleColorMode.None";
        bool knownConst = true;
        string constVal = "None";

        for (int i = 0; i < parsedClass.Segments.Count; i++)
        {
            ClassSegment seg = parsedClass.Segments[i];
            if (!seg.IsConditional)
            {
                if (seg.Primary.Base.RippleMode is { } mode)
                {
                    expr = "global::Ravia.RippleColorMode." + mode;
                    knownConst = true;
                    constVal = mode;
                }
            }
            else
            {
                string? tMode = seg.Primary.Base.RippleMode;
                string? fMode = seg.FalseBranch?.Base.RippleMode;
                if (tMode is null && fMode is null)
                {
                    continue;
                }

                string condVar = parsedClass.IsMultiSegment
                    ? $"__c{styleId.ToString(CultureInfo.InvariantCulture)}_{i.ToString(CultureInfo.InvariantCulture)}"
                    : $"__c{styleId.ToString(CultureInfo.InvariantCulture)}";
                string tExpr = tMode is not null ? "global::Ravia.RippleColorMode." + tMode : expr;
                string fExpr = fMode is not null ? "global::Ravia.RippleColorMode." + fMode : expr;
                if (string.Equals(tExpr, fExpr, StringComparison.Ordinal))
                {
                    expr = tExpr;
                    if (tMode is not null)
                    {
                        knownConst = true;
                        constVal = tMode;
                    }
                }
                else
                {
                    expr = $"({condVar} ? {tExpr} : {fExpr})";
                    knownConst = false;
                }
            }
        }

        if (knownConst)
        {
            isNeverActive = string.Equals(constVal, "None", StringComparison.Ordinal);
            isAlwaysActive = !isNeverActive;
            return isNeverActive ? null : expr;
        }

        isNeverActive = false;
        isAlwaysActive = false;
        return expr;
    }

    private void SeedInheritedIconTextColor(ParsedClassAttribute parsedClass)
    {
        if (_textStyleScopes.Count == 0)
        {
            return;
        }

        TextStyleScopeFrame parent = _textStyleScopes[_textStyleScopes.Count - 1];
        if (parent.DynamicTextColorVar is null && parent.StaticTextColor.HasValue)
        {
            parsedClass.Primary.Base.TextColor ??= parent.StaticTextColor;
            if (parsedClass.FalseBranch is not null)
            {
                parsedClass.FalseBranch.Base.TextColor ??= parent.StaticTextColor;
            }
        }
    }

    private bool NeedsInheritedDynamicIconTextColor(ParsedClassAttribute parsedClass)
    {
        if (_textStyleScopes.Count == 0)
        {
            return false;
        }

        TextStyleScopeFrame parent = _textStyleScopes[_textStyleScopes.Count - 1];
        return parent.DynamicTextColorVar is not null &&
               (!parsedClass.Primary.Base.TextColor.HasValue ||
                (parsedClass.IsConditional && !parsedClass.FalseBranch!.Base.TextColor.HasValue));
    }

    private void EmitInheritedDynamicIconTextColorFallback(
        ParsedClassAttribute parsedClass,
        string? condVar,
        string styleVar,
        int indent)
    {
        if (_textStyleScopes.Count == 0)
        {
            return;
        }

        TextStyleScopeFrame parent = _textStyleScopes[_textStyleScopes.Count - 1];
        EmitDynamicTextPropFallback(
            propIsDynamicOnSelf: true,
            parsedClass.Primary.Base.TextColor.HasValue,
            parsedClass.FalseBranch?.Base.TextColor.HasValue ?? false,
            parent.DynamicTextColorVar,
            "TextColor",
            condVar,
            styleVar,
            indent);
    }
}
