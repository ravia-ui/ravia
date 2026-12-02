using System.Globalization;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private void EmitScrollView(RazorElementNode el, int indent)
    {
        ParsedClassAttribute? parsedClass = null;
        string? explicitKeyExpr = null;
        string? ariaLabelExpr = null;
        string directionExpr = "global::Ravia.ScrollDirection.Vertical";
        string showScrollbarExpr = "true";
        string? scrollToEndKeyExpr = null;
        var boundEvents = new List<BoundEvent>();

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "Class", StringComparison.Ordinal))
            {
                parsedClass = TailwindParser.ParseClassAttribute(attr.Value, attr.ValueSpan.Length > 0 ? attr.ValueSpan : attr.Span, _diagnostics);
            }
            else if (string.Equals(attr.Name, "@key", StringComparison.Ordinal))
            {
                explicitKeyExpr = attr.Value;
            }
            else if (TryParseAriaLabelAttribute(attr, ref ariaLabelExpr))
            {
            }
            else if (string.Equals(attr.Name, "Direction", StringComparison.Ordinal))
            {
                directionExpr = ParseScrollDirectionAttr(attr);
            }
            else if (string.Equals(attr.Name, "ShowScrollbar", StringComparison.Ordinal))
            {
                showScrollbarExpr = ParseBoolAttr(attr, "ShowScrollbar", "ScrollView");
            }
            else if (string.Equals(attr.Name, "ScrollToEndKey", StringComparison.Ordinal))
            {
                scrollToEndKeyExpr = ParseIntAttr(attr, "ScrollToEndKey", "ScrollView");
            }
            else if (TryBindEventAttribute(attr, boundEvents))
            {
            }
            else
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV004",
                    attr.Span,
                    $"Unsupported attribute '{attr.Name}' on Ravia primitive '<ScrollView>'."));
            }
        }

        parsedClass ??= new ParsedClassAttribute(new CompiledStyleSpec());
        bool hasTooltipChild = HasDirectTooltipChild(el.Children);
        int styleId = _styleCounter++;
        string stylePrefix = "Style_N" + styleId.ToString(CultureInfo.InvariantCulture);
        uint baseKey = ++_keyCounter;
        string stableKeyExpr = BuildStableKeyExpression(baseKey, explicitKeyExpr);
        ushort eventSlotId = RegisterBoundEvents(boundEvents, el.Span);
        string interactionFlagsExpr = ComputeInteractionFlagsExpr(false, boundEvents, parsedClass, forceHoverable: hasTooltipChild, forceScrollable: true);

        SeedInheritedStaticTextDefaults(parsedClass, seedAllUnsetBase: false);
        bool hasKeyVar = explicitKeyExpr is not null || _keyScopes.Count > 0 || hasTooltipChild;
        bool needsBlock = parsedClass.IsConditional || parsedClass.Primary.HasAnyVariant ||
                          (parsedClass.FalseBranch is not null && parsedClass.FalseBranch.HasAnyVariant) ||
                          hasKeyVar || ariaLabelExpr is not null;

        int innerIndent = BeginOptionalBlock(needsBlock, indent);
        string keyArg = EmitKeyVarIfNeeded(hasKeyVar, styleId, stableKeyExpr, innerIndent);
        string styleVar = "__s" + styleId.ToString(CultureInfo.InvariantCulture);
        string styleArg = EmitStyleResolution(styleId, stylePrefix, parsedClass, isButton: false, isContainer: true, isText: false, forceLocalStyleVar: false, keyArg, innerIndent);
        EmitContextCommandBindingsIfNeeded(eventSlotId, keyArg, boundEvents, innerIndent);

        AppendIndent(innerIndent);
        string? nodeVar = EmitAccessibilityCapturePrefix(ariaLabelExpr, styleId);
        _renderBody.Append("b.OpenScrollView(").Append(styleArg)
            .Append(", ").Append(directionExpr)
            .Append(", ").Append(showScrollbarExpr)
            .Append(", selfId.Value, ").Append(keyArg)
            .Append(", ").Append(interactionFlagsExpr)
            .Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture));
        if (scrollToEndKeyExpr is not null)
        {
            _renderBody.Append(", ").Append(scrollToEndKeyExpr);
        }

        _renderBody.AppendLine(");");
        EmitSetAccessibilityLabelIfNeeded(ariaLabelExpr, nodeVar, keyArg, innerIndent);

        KeyScopeFrame? shadowed = explicitKeyExpr is not null ? PushExplicitKeyScope(keyArg) : null;
        bool pushedText = PushTextStyleScope(stylePrefix, styleVar, parsedClass);
        _enclosingElementKeys.Add(keyArg);
        EmitNodeList(el.Children, innerIndent);
        _enclosingElementKeys.RemoveAt(_enclosingElementKeys.Count - 1);
        if (pushedText) _textStyleScopes.RemoveAt(_textStyleScopes.Count - 1);
        if (explicitKeyExpr is not null) PopExplicitKeyScope(shadowed);

        AppendIndent(innerIndent);
        _renderBody.AppendLine("b.CloseScrollView();");
        EndOptionalBlock(needsBlock, indent);
    }

    private void EmitVirtualize(RazorElementNode el, int indent)
    {
        string? itemsExpr = null;
        string itemSizeExpr = "40f";
        string overscanExpr = "3";
        string resetKeyExpr = "0";
        string contextIdent = "context";
        string? explicitKeyExpr = null;

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "Items", StringComparison.Ordinal))
            {
                string trimmed = attr.Value.Trim();
                if (trimmed.Length == 0)
                {
                    _diagnostics.Add(new RazorDiagnosticInfo("RAV004", attr.Span, "'<Virtualize>' attribute 'Items' cannot be empty."));
                }
                else
                {
                    if (RazorLexer.ContainsForbiddenJsInterop(trimmed, out string jsToken, out _, out _))
                    {
                        _diagnostics.Add(new RazorDiagnosticInfo("RAV002", attr.Span, jsToken));
                    }

                    itemsExpr = trimmed;
                }
            }
            else if (string.Equals(attr.Name, "ItemSize", StringComparison.Ordinal))
            {
                itemSizeExpr = ParseFloatAttr(attr, "ItemSize", "Virtualize");
            }
            else if (string.Equals(attr.Name, "Overscan", StringComparison.Ordinal))
            {
                overscanExpr = ParseIntAttr(attr, "Overscan", "Virtualize");
            }
            else if (string.Equals(attr.Name, "ResetKey", StringComparison.Ordinal))
            {
                string trimmed = attr.Value.Trim();
                if (trimmed.Length == 0)
                {
                    _diagnostics.Add(new RazorDiagnosticInfo("RAV004", attr.Span, "'ResetKey' on '<Virtualize>' cannot be empty."));
                }
                else
                {
                    if (RazorLexer.ContainsForbiddenJsInterop(trimmed, out string jsToken, out _, out _))
                    {
                        _diagnostics.Add(new RazorDiagnosticInfo("RAV002", attr.Span, jsToken));
                    }

                    resetKeyExpr = $"global::System.HashCode.Combine({trimmed})";
                }
            }
            else if (string.Equals(attr.Name, "Context", StringComparison.Ordinal))
            {
                string trimmed = attr.Value.Trim();
                if (!IsValidCSharpIdentifier(trimmed))
                {
                    _diagnostics.Add(new RazorDiagnosticInfo("RAV004", attr.Span, $"Invalid 'Context' identifier '{attr.Value}' on '<Virtualize>'."));
                }
                else
                {
                    contextIdent = trimmed;
                }
            }
            else if (string.Equals(attr.Name, "@key", StringComparison.Ordinal))
            {
                explicitKeyExpr = attr.Value;
            }
            else
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV004",
                    attr.Span,
                    $"Unsupported attribute '{attr.Name}' on Ravia primitive '<Virtualize>'."));
            }
        }

        if (itemsExpr is null)
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV004", el.Span, "'<Virtualize>' requires an 'Items' attribute."));
            return;
        }

        int vId = _loopCounter++;
        uint baseKey = ++_keyCounter;
        string stableKeyExpr = BuildStableKeyExpression(baseKey, explicitKeyExpr);
        string itemsVar = "__vitems_" + vId.ToString(CultureInfo.InvariantCulture);
        string countVar = "__vcount_" + vId.ToString(CultureInfo.InvariantCulture);
        string winVar = "__vw_" + vId.ToString(CultureInfo.InvariantCulture);
        string iterVar = "__vi_" + vId.ToString(CultureInfo.InvariantCulture);

        AppendIndent(indent);
        _renderBody.AppendLine("{");
        int inner = indent + 4;

        AppendIndent(inner);
        _renderBody.Append("var ").Append(itemsVar).Append(" = ").Append(itemsExpr).AppendLine(";");
        AppendIndent(inner);
        _renderBody.Append("int ").Append(countVar).Append(" = global::Ravia.RaviaVirtualize.Count(").Append(itemsVar).AppendLine(");");
        AppendIndent(inner);
        _renderBody.Append("global::Ravia.VirtualizeWindow ").Append(winVar).Append(" = b.BeginVirtualize(selfId.Value, ")
            .Append(stableKeyExpr).Append(", ").Append(countVar)
            .Append(", ").Append(itemSizeExpr)
            .Append(", ").Append(overscanExpr)
            .Append(", ").Append(resetKeyExpr).AppendLine(");");

        AppendIndent(inner);
        _renderBody.Append("for (int ").Append(iterVar).Append(" = ").Append(winVar).Append(".StartIndex; ")
            .Append(iterVar).Append(" < ").Append(winVar).Append(".EndIndex; ")
            .Append(iterVar).AppendLine("++)");
        AppendIndent(inner);
        _renderBody.AppendLine("{");

        AppendIndent(inner + 4);
        _renderBody.Append("var ").Append(contextIdent).Append(" = ").Append(itemsVar).Append('[').Append(iterVar).AppendLine("];");
        AppendIndent(inner + 4);
        _renderBody.Append("b.BeginVirtualizeItem(").Append(winVar).Append(".SlotIndex, ").Append(iterVar).AppendLine(");");

        // Temporarily clear enclosing element key stack across the anonymous BeginVirtualizeItem wrapper
        // so a direct `<Tooltip>` under `<Virtualize>` diagnoses orphan RAV004 cleanly.
        List<string>? savedKeys = null;
        if (_enclosingElementKeys.Count > 0)
        {
            savedKeys = new List<string>(_enclosingElementKeys);
            _enclosingElementKeys.Clear();
        }

        _keyScopes.Add(new KeyScopeFrame(isExplicitKey: false, iterVar));
        EmitNodeList(el.Children, inner + 4);
        _keyScopes.RemoveAt(_keyScopes.Count - 1);

        if (savedKeys is not null)
        {
            _enclosingElementKeys.AddRange(savedKeys);
        }

        AppendIndent(inner + 4);
        _renderBody.AppendLine("b.EndVirtualizeItem();");

        AppendIndent(inner);
        _renderBody.AppendLine("}");

        AppendIndent(inner);
        _renderBody.Append("b.EndVirtualize(in ").Append(winVar).AppendLine(");");

        AppendIndent(indent);
        _renderBody.AppendLine("}");
    }

    private void EmitTextInput(RazorElementNode el, int indent)
    {
        if (!el.Children.IsEmpty)
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV003",
                el.Span,
                "'<TextInput>' is a leaf control and cannot contain child elements."));
            return;
        }

        ParsedClassAttribute? parsedClass = null;
        string? explicitKeyExpr = null;
        string? ariaLabelExpr = null;
        string valueExpr = "null";
        bool hasControlledValue = false;
        RazorAttributeNode? placeholderAttr = null;
        string isPasswordExpr = "false";
        string isReadOnlyExpr = "false";
        var boundEvents = new List<BoundEvent>();

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "Class", StringComparison.Ordinal))
            {
                parsedClass = TailwindParser.ParseClassAttribute(attr.Value, attr.ValueSpan.Length > 0 ? attr.ValueSpan : attr.Span, _diagnostics);
            }
            else if (string.Equals(attr.Name, "@key", StringComparison.Ordinal))
            {
                explicitKeyExpr = attr.Value;
            }
            else if (TryParseAriaLabelAttribute(attr, ref ariaLabelExpr))
            {
            }
            else if (string.Equals(attr.Name, "Value", StringComparison.Ordinal))
            {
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
            else if (string.Equals(attr.Name, "Placeholder", StringComparison.Ordinal))
            {
                placeholderAttr = attr;
            }
            else if (string.Equals(attr.Name, "IsPassword", StringComparison.Ordinal))
            {
                isPasswordExpr = ParseBoolAttr(attr, "IsPassword", "TextInput");
            }
            else if (string.Equals(attr.Name, "ReadOnly", StringComparison.Ordinal))
            {
                isReadOnlyExpr = ParseBoolAttr(attr, "ReadOnly", "TextInput");
            }
            else if (TryBindEventAttribute(attr, boundEvents))
            {
            }
            else
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV004",
                    attr.Span,
                    $"Unsupported attribute '{attr.Name}' on Ravia primitive '<TextInput>'."));
            }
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
        bool hasKeyVar = explicitKeyExpr is not null || _keyScopes.Count > 0;
        bool needsBlock = parsedClass.IsConditional || parsedClass.Primary.HasAnyVariant ||
                          (parsedClass.FalseBranch is not null && parsedClass.FalseBranch.HasAnyVariant) ||
                          needsTextDynamicFallback || hasKeyVar || ariaLabelExpr is not null;

        int innerIndent = BeginOptionalBlock(needsBlock, indent);
        string keyArg = EmitKeyVarIfNeeded(hasKeyVar, styleId, stableKeyExpr, innerIndent);
        string styleArg = EmitStyleResolution(styleId, stylePrefix, parsedClass, isButton: false, isContainer: false, isText: true, needsTextDynamicFallback, keyArg, innerIndent);
        EmitContextCommandBindingsIfNeeded(eventSlotId, keyArg, boundEvents, innerIndent);
        string? focusRingArg = BuildDefaultFocusRingArg(styleId, parsedClass);

        AppendIndent(innerIndent);
        string? nodeVar = EmitAccessibilityCapturePrefix(ariaLabelExpr, styleId);
        if (placeholderAttr is { ValueKind: RazorAttributeValueKind.Expression })
        {
            if (RazorLexer.ContainsForbiddenJsInterop(placeholderAttr.Value, out string jsToken, out _, out _))
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV002", placeholderAttr.Span, jsToken));
            }

            _renderBody.Append("b.TextInputWithPlaceholder(").Append(styleArg)
                .Append(", ").Append(valueExpr)
                .Append(", ").Append(hasControlledValue ? "true" : "false")
                .Append(", ").Append(placeholderAttr.Value);
        }
        else
        {
            string placeholderUtf8 = placeholderAttr is null || placeholderAttr.Value.Length == 0
                ? "default"
                : "\"" + EscapeCSharpString(placeholderAttr.Value) + "\"u8";
            _renderBody.Append("b.TextInput(").Append(styleArg)
                .Append(", ").Append(valueExpr)
                .Append(", ").Append(hasControlledValue ? "true" : "false")
                .Append(", ").Append(placeholderUtf8);
        }

        _renderBody.Append(", ").Append(isPasswordExpr)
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
        EmitSetAccessibilityLabelIfNeeded(ariaLabelExpr, nodeVar, keyArg, innerIndent);
        EndOptionalBlock(needsBlock, indent);
    }

    private void EmitPopover(RazorElementNode el, int indent)
    {
        ParsedClassAttribute? parsedClass = null;
        string? explicitKeyExpr = null;
        string? ariaLabelExpr = null;
        string? openExpr = null;
        string placementExpr = "global::Ravia.OverlayPlacement.BottomStart";
        string offsetExpr = "(short)6";
        string dismissOutsideExpr = "true";
        string trapFocusExpr = "false";
        var boundEvents = new List<BoundEvent>();

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "Class", StringComparison.Ordinal))
            {
                parsedClass = TailwindParser.ParseClassAttribute(attr.Value, attr.ValueSpan.Length > 0 ? attr.ValueSpan : attr.Span, _diagnostics);
            }
            else if (string.Equals(attr.Name, "@key", StringComparison.Ordinal))
            {
                explicitKeyExpr = attr.Value;
            }
            else if (TryParseAriaLabelAttribute(attr, ref ariaLabelExpr))
            {
            }
            else if (string.Equals(attr.Name, "Open", StringComparison.Ordinal))
            {
                openExpr = ParseBoolAttr(attr, "Open", "Popover");
            }
            else if (string.Equals(attr.Name, "Placement", StringComparison.Ordinal))
            {
                placementExpr = ParseOverlayPlacementAttr(attr, "Popover");
            }
            else if (string.Equals(attr.Name, "Offset", StringComparison.Ordinal))
            {
                offsetExpr = ParseShortAttr(attr, "Offset", "Popover");
            }
            else if (string.Equals(attr.Name, "CloseOnOutsideClick", StringComparison.Ordinal))
            {
                dismissOutsideExpr = ParseBoolAttr(attr, "CloseOnOutsideClick", "Popover");
            }
            else if (string.Equals(attr.Name, "TrapFocus", StringComparison.Ordinal))
            {
                trapFocusExpr = ParseBoolAttr(attr, "TrapFocus", "Popover");
            }
            else if (TryBindEventAttribute(attr, boundEvents))
            {
            }
            else
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV004",
                    attr.Span,
                    $"Unsupported attribute '{attr.Name}' on Ravia primitive '<Popover>'."));
            }
        }

        if (openExpr is null)
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV004", el.Span, "'<Popover>' requires an 'Open' attribute."));
            return;
        }

        parsedClass ??= new ParsedClassAttribute(new CompiledStyleSpec());
        bool hasTooltipChild = HasDirectTooltipChild(el.Children);
        int styleId = _styleCounter++;
        string stylePrefix = "Style_N" + styleId.ToString(CultureInfo.InvariantCulture);
        uint baseKey = ++_keyCounter;
        string stableKeyExpr = BuildStableKeyExpression(baseKey, explicitKeyExpr);
        ushort eventSlotId = RegisterBoundEvents(boundEvents, el.Span);
        string interactionFlagsExpr = ComputeInteractionFlagsExpr(false, boundEvents, parsedClass, forceHoverable: hasTooltipChild);

        SeedInheritedStaticTextDefaults(parsedClass, seedAllUnsetBase: false);

        AppendIndent(indent);
        _renderBody.Append("if (").Append(openExpr).AppendLine(")");
        AppendIndent(indent);
        _renderBody.AppendLine("{");
        int innerIndent = indent + 4;

        bool hasKeyVar = explicitKeyExpr is not null || _keyScopes.Count > 0 || hasTooltipChild;
        string keyArg = EmitKeyVarIfNeeded(hasKeyVar, styleId, stableKeyExpr, innerIndent);
        string styleVar = "__s" + styleId.ToString(CultureInfo.InvariantCulture);
        string styleArg = EmitStyleResolution(styleId, stylePrefix, parsedClass, isButton: false, isContainer: true, isText: false, forceLocalStyleVar: false, keyArg, innerIndent);
        EmitContextCommandBindingsIfNeeded(eventSlotId, keyArg, boundEvents, innerIndent);

        AppendIndent(innerIndent);
        string? nodeVar = EmitAccessibilityCapturePrefix(ariaLabelExpr, styleId);
        _renderBody.Append("b.OpenOverlay(").Append(styleArg)
            .Append(", ").Append(placementExpr)
            .Append(", ").Append(offsetExpr)
            .Append(", ").Append(dismissOutsideExpr)
            .Append(", ").Append(trapFocusExpr)
            .Append(", true, selfId.Value, ").Append(keyArg)
            .Append(", ").Append(interactionFlagsExpr)
            .Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture)).AppendLine(");");
        EmitSetAccessibilityLabelIfNeeded(ariaLabelExpr, nodeVar, keyArg, innerIndent);

        KeyScopeFrame? shadowed = explicitKeyExpr is not null ? PushExplicitKeyScope(keyArg) : null;
        bool pushedText = PushTextStyleScope(stylePrefix, styleVar, parsedClass);
        _enclosingElementKeys.Add(keyArg);
        EmitNodeList(el.Children, innerIndent);
        _enclosingElementKeys.RemoveAt(_enclosingElementKeys.Count - 1);
        if (pushedText) _textStyleScopes.RemoveAt(_textStyleScopes.Count - 1);
        if (explicitKeyExpr is not null) PopExplicitKeyScope(shadowed);

        AppendIndent(innerIndent);
        _renderBody.AppendLine("b.CloseOverlay();");
        AppendIndent(indent);
        _renderBody.AppendLine("}");
    }

    private void EmitTooltip(RazorElementNode el, int indent)
    {
        if (_enclosingElementKeys.Count == 0)
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV004",
                el.Span,
                "'<Tooltip>' must be nested inside a parent Ravia element to anchor and trigger on hover/focus."));
            return;
        }

        string parentKeyExpr = _enclosingElementKeys[_enclosingElementKeys.Count - 1];
        ParsedClassAttribute? parsedClass = null;
        string? explicitKeyExpr = null;
        string? ariaLabelExpr = null;
        string placementExpr = "global::Ravia.OverlayPlacement.TopCenter";
        string offsetExpr = "(short)6";

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "Class", StringComparison.Ordinal))
            {
                parsedClass = TailwindParser.ParseClassAttribute(attr.Value, attr.ValueSpan.Length > 0 ? attr.ValueSpan : attr.Span, _diagnostics);
            }
            else if (string.Equals(attr.Name, "@key", StringComparison.Ordinal))
            {
                explicitKeyExpr = attr.Value;
            }
            else if (TryParseAriaLabelAttribute(attr, ref ariaLabelExpr))
            {
            }
            else if (string.Equals(attr.Name, "Placement", StringComparison.Ordinal))
            {
                placementExpr = ParseOverlayPlacementAttr(attr, "Tooltip");
            }
            else if (string.Equals(attr.Name, "Offset", StringComparison.Ordinal))
            {
                offsetExpr = ParseShortAttr(attr, "Offset", "Tooltip");
            }
            else
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV004",
                    attr.Span,
                    $"Unsupported attribute '{attr.Name}' on Ravia primitive '<Tooltip>'."));
            }
        }

        parsedClass ??= new ParsedClassAttribute(new CompiledStyleSpec());
        int styleId = _styleCounter++;
        string stylePrefix = "Style_N" + styleId.ToString(CultureInfo.InvariantCulture);
        uint baseKey = ++_keyCounter;
        string stableKeyExpr = BuildStableKeyExpression(baseKey, explicitKeyExpr);
        SeedInheritedStaticTextDefaults(parsedClass, seedAllUnsetBase: false);

        AppendIndent(indent);
        _renderBody.Append("if (b.IsHovered(selfId.Value, ").Append(parentKeyExpr)
            .Append(") || b.IsFocused(selfId.Value, ").Append(parentKeyExpr).AppendLine("))");
        AppendIndent(indent);
        _renderBody.AppendLine("{");
        int innerIndent = indent + 4;

        bool hasKeyVar = explicitKeyExpr is not null || _keyScopes.Count > 0;
        string keyArg = EmitKeyVarIfNeeded(hasKeyVar, styleId, stableKeyExpr, innerIndent);
        string styleVar = "__s" + styleId.ToString(CultureInfo.InvariantCulture);
        string styleArg = EmitStyleResolution(styleId, stylePrefix, parsedClass, isButton: false, isContainer: true, isText: false, forceLocalStyleVar: false, keyArg, innerIndent);

        AppendIndent(innerIndent);
        string? nodeVar = EmitAccessibilityCapturePrefix(ariaLabelExpr, styleId);
        _renderBody.Append("b.OpenOverlay(").Append(styleArg)
            .Append(", ").Append(placementExpr)
            .Append(", ").Append(offsetExpr)
            .Append(", false, false, false, selfId.Value, ").Append(keyArg)
            .AppendLine(", global::Ravia.InteractionFlags.None, 0);");
        EmitSetAccessibilityLabelIfNeeded(ariaLabelExpr, nodeVar, keyArg, innerIndent);

        bool pushedText = PushTextStyleScope(stylePrefix, styleVar, parsedClass);
        EmitNodeList(el.Children, innerIndent);
        if (pushedText) _textStyleScopes.RemoveAt(_textStyleScopes.Count - 1);

        AppendIndent(innerIndent);
        _renderBody.AppendLine("b.CloseOverlay();");
        AppendIndent(indent);
        _renderBody.AppendLine("}");
    }

    private bool TryBindEventAttribute(RazorAttributeNode attr, List<BoundEvent> boundEvents)
    {
        if (!EventAttributeToKind.TryGetValue(attr.Name, out string? eventKind))
        {
            return false;
        }

        if (TryParseEventHandler(attr.Value, out string handlerName, out bool passEvent))
        {
            if (RazorLexer.ContainsForbiddenJsInterop(handlerName, out string jsToken, out _, out _))
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV002", attr.Span, jsToken));
            }
            else
            {
                boundEvents.Add(new BoundEvent(eventKind, handlerName, passEvent));
            }
        }
        else
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV020", attr.Span, attr.Value, attr.Name));
        }

        return true;
    }

    private ushort RegisterBoundEvents(List<BoundEvent> boundEvents, SourceSpan span)
    {
        if (boundEvents.Count == 0)
        {
            return 0;
        }

        if (_eventSlotCounter >= ushort.MaxValue)
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV003", span, "Component exceeded maximum of 65,535 event handler slots."));
            return 0;
        }

        ushort eventSlotId = (ushort)(++_eventSlotCounter);
        for (int i = 0; i < boundEvents.Count; i++)
        {
            bool isContextCmd = IsContextCommandHandler(boundEvents[i].HandlerName);
            _eventCases.Add(new EventDispatchCase(
                eventSlotId,
                boundEvents[i].EventKind,
                boundEvents[i].HandlerName,
                boundEvents[i].PassEvent,
                isContextCmd));
        }

        return eventSlotId;
    }

    private int BeginOptionalBlock(bool needsBlock, int indent)
    {
        if (!needsBlock) return indent;
        AppendIndent(indent);
        _renderBody.AppendLine("{");
        return indent + 4;
    }

    private void EndOptionalBlock(bool needsBlock, int indent)
    {
        if (!needsBlock) return;
        AppendIndent(indent);
        _renderBody.AppendLine("}");
    }

    private string EmitKeyVarIfNeeded(bool hasKeyVar, int styleId, string stableKeyExpr, int indent)
    {
        if (!hasKeyVar) return stableKeyExpr;
        string keyVar = "__k" + styleId.ToString(CultureInfo.InvariantCulture);
        AppendIndent(indent);
        _renderBody.Append("uint ").Append(keyVar).Append(" = ").Append(stableKeyExpr).AppendLine(";");
        return keyVar;
    }

    private string ParseBoolAttr(RazorAttributeNode attr, string attrName, string tagName)
    {
        if (attr.ValueKind == RazorAttributeValueKind.Expression)
        {
            if (RazorLexer.ContainsForbiddenJsInterop(attr.Value, out string jsToken, out _, out _))
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV002", attr.Span, jsToken));
            }

            return attr.Value;
        }

        if (string.Equals(attr.Value, "true", StringComparison.OrdinalIgnoreCase)) return "true";
        if (string.Equals(attr.Value, "false", StringComparison.OrdinalIgnoreCase)) return "false";

        _diagnostics.Add(new RazorDiagnosticInfo("RAV004", attr.Span, $"Invalid boolean '{attr.Value}' for '{attrName}' on '<{tagName}>'."));
        return "false";
    }

    private string ParseFloatAttr(RazorAttributeNode attr, string attrName, string tagName)
    {
        if (attr.ValueKind == RazorAttributeValueKind.Expression)
        {
            return attr.Value;
        }

        if (float.TryParse(attr.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) &&
            !float.IsNaN(f) && !float.IsInfinity(f) && f > 0f)
        {
            return StyleCodeEmitter.FormatFloat(f);
        }

        _diagnostics.Add(new RazorDiagnosticInfo("RAV004", attr.Span, $"Invalid positive number '{attr.Value}' for '{attrName}' on '<{tagName}>'."));
        return "40f";
    }

    private string ParseIntAttr(RazorAttributeNode attr, string attrName, string tagName)
    {
        if (attr.ValueKind == RazorAttributeValueKind.Expression)
        {
            return attr.Value;
        }

        if (int.TryParse(attr.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) && v >= 0)
        {
            return v.ToString(CultureInfo.InvariantCulture);
        }

        _diagnostics.Add(new RazorDiagnosticInfo("RAV004", attr.Span, $"Invalid non-negative integer '{attr.Value}' for '{attrName}' on '<{tagName}>'."));
        return "3";
    }

    private string ParseShortAttr(RazorAttributeNode attr, string attrName, string tagName)
    {
        if (attr.ValueKind == RazorAttributeValueKind.Expression)
        {
            return $"(short)({attr.Value})";
        }

        if (short.TryParse(attr.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out short v))
        {
            return $"(short){v.ToString(CultureInfo.InvariantCulture)}";
        }

        _diagnostics.Add(new RazorDiagnosticInfo("RAV004", attr.Span, $"Invalid integer '{attr.Value}' for '{attrName}' on '<{tagName}>'."));
        return "(short)6";
    }

    private string ParseScrollDirectionAttr(RazorAttributeNode attr)
    {
        if (attr.ValueKind == RazorAttributeValueKind.Expression)
        {
            return attr.Value;
        }

        return attr.Value switch
        {
            "Vertical" => "global::Ravia.ScrollDirection.Vertical",
            "Horizontal" => "global::Ravia.ScrollDirection.Horizontal",
            "Both" => "global::Ravia.ScrollDirection.Both",
            _ => ReportBadEnum(attr, "Direction", "ScrollView", "Vertical, Horizontal, Both", "global::Ravia.ScrollDirection.Vertical"),
        };
    }

    private string ParseOverlayPlacementAttr(RazorAttributeNode attr, string tagName)
    {
        if (attr.ValueKind == RazorAttributeValueKind.Expression)
        {
            return attr.Value;
        }

        return attr.Value switch
        {
            "BottomStart" or "Bottom" => "global::Ravia.OverlayPlacement.BottomStart",
            "BottomCenter" => "global::Ravia.OverlayPlacement.BottomCenter",
            "BottomEnd" => "global::Ravia.OverlayPlacement.BottomEnd",
            "TopStart" or "Top" => "global::Ravia.OverlayPlacement.TopStart",
            "TopCenter" => "global::Ravia.OverlayPlacement.TopCenter",
            "TopEnd" => "global::Ravia.OverlayPlacement.TopEnd",
            "LeftCenter" or "Left" => "global::Ravia.OverlayPlacement.LeftCenter",
            "RightCenter" or "Right" => "global::Ravia.OverlayPlacement.RightCenter",
            "ViewportCenter" => "global::Ravia.OverlayPlacement.ViewportCenter",
            _ => ReportBadEnum(attr, "Placement", tagName, "BottomStart, BottomCenter, BottomEnd, TopStart, TopCenter, TopEnd, LeftCenter, RightCenter, ViewportCenter", "global::Ravia.OverlayPlacement.BottomStart"),
        };
    }

    private string ReportBadEnum(RazorAttributeNode attr, string attrName, string tagName, string allowed, string fallback)
    {
        _diagnostics.Add(new RazorDiagnosticInfo(
            "RAV004",
            attr.Span,
            $"Invalid '{attrName}' value '{attr.Value}' on '<{tagName}>' (expected one of: {allowed})."));
        return fallback;
    }
}
