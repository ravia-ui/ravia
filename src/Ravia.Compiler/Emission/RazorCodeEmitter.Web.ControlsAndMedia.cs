using System.Globalization;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private void EmitWebTextInput(RazorElementNode el, bool isMultiLine, int indent)
    {
        WebElementRecord? rec = null;
        _webElementRecords?.TryGetValue(el, out rec);
        uint baseKey = rec is not null && rec.BaseKey != 0u ? rec.BaseKey : ++_webSyntheticKeyCounter;
        ushort eventSlotId = rec?.EventSlotId ?? 0;

        string? explicitKeyExpr = FindWebAttrValue(el, "@key");
        string keyExpr = BuildWebStableKeyExpression(baseKey, explicitKeyExpr);
        string classArg = BuildWebClassArg(el, isMultiLine ? "ravia-textarea" : "ravia-input");
        string placeholderArg = BuildWebOptionalStringArg(el, "Placeholder");
        string ariaArg = BuildWebOptionalStringArg(el, "AriaLabel");
        string testIdArg = BuildWebOptionalStringArg(el, "TestId");
        string isPasswordExpr = isMultiLine ? "false" : BuildWebBoolAttrExpr(el, "IsPassword", "false");
        string isReadOnlyExpr = BuildWebBoolAttrExpr(el, "ReadOnly", "false");

        string valueExpr = "null";
        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "@bind-Value", StringComparison.Ordinal))
            {
                valueExpr = attr.Value.Trim();
                break;
            }

            if (string.Equals(attr.Name, "Value", StringComparison.Ordinal))
            {
                valueExpr = attr.ValueKind == RazorAttributeValueKind.Expression
                    ? attr.Value
                    : "\"" + EscapeCSharpString(attr.Value) + "\"";
                break;
            }
        }

        string? eventMaskExpr = ResolveWebEventMaskExpr(isButton: false, eventSlotId, rec?.BoundEvents);
        string nodeVar = "__wti" + baseKey.ToString(CultureInfo.InvariantCulture);
        bool styleHook = HasWebM16StyleHook();

        AppendWebIndent(indent);
        _webBody.AppendLine("{");
        int inner = indent + 4;
        string keyVar = "__wk" + baseKey.ToString(CultureInfo.InvariantCulture);
        AppendWebIndent(inner);
        _webBody.Append("uint ").Append(keyVar).Append(" = ").Append(keyExpr).AppendLine(";");
        EmitWebEventBindingsIfNeeded(rec, keyVar, inner);

        if (eventMaskExpr is not null || styleHook)
        {
            AppendWebIndent(inner);
            _webBody.Append("int ").Append(nodeVar).AppendLine(" = b.Tree.NodeCount;");
        }

        AppendWebIndent(inner);
        _webBody.Append("b.TextInput(selfId.Value, ").Append(keyVar).Append(", ").Append(classArg)
            .Append(", ").Append(valueExpr)
            .Append(", ").Append(placeholderArg)
            .Append(", ").Append(isMultiLine ? "true" : "false")
            .Append(", ").Append(isPasswordExpr)
            .Append(", ").Append(isReadOnlyExpr)
            .Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture))
            .Append(", global::Ravia.InteractionFlags.Clickable | global::Ravia.InteractionFlags.Focusable | global::Ravia.InteractionFlags.KeyInput")
            .Append(", ").Append(ariaArg)
            .Append(", ").Append(testIdArg).AppendLine(");");
        if (eventMaskExpr is not null)
        {
            AppendWebIndent(inner);
            _webBody.Append("if (b.Tree.NodeCount > ").Append(nodeVar).Append(") b.SetNodeEventMask(").Append(nodeVar).Append(", ").Append(eventMaskExpr).AppendLine(");");
        }

        EmitWebPrimitiveStyleMetadata(el, nodeVar, inner, checkNodeCount: true);

        AppendWebIndent(indent);
        _webBody.AppendLine("}");
    }

    private void EmitWebScrollView(RazorElementNode el, int indent)
    {
        WebElementRecord? rec = null;
        _webElementRecords?.TryGetValue(el, out rec);
        uint baseKey = rec is not null && rec.BaseKey != 0u ? rec.BaseKey : ++_webSyntheticKeyCounter;
        ushort eventSlotId = rec?.EventSlotId ?? 0;
        string? explicitKeyExpr = FindWebAttrValue(el, "@key");
        string keyExpr = BuildWebStableKeyExpression(baseKey, explicitKeyExpr);
        string classArg = BuildWebClassArg(el, basePrefix: "ravia-scroll");

        if (!_webCapabilities.HasDomParityApi)
        {
            AppendWebIndent(indent);
            _webBody.Append("b.OpenElement(global::Ravia.Web.WebNodeKind.ScrollView, selfId.Value, ").Append(keyExpr)
                .Append(", ").Append(classArg).Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture))
                .AppendLine(", global::Ravia.InteractionFlags.Scrollable);");
            EmitWebNodeList(el.Children, indent);
            AppendWebIndent(indent);
            _webBody.AppendLine("b.CloseElement();");
            return;
        }

        string directionExpr = BuildWebScrollDirectionExpr(el);
        string scrollToEndKeyExpr = BuildWebIntAttrExpr(el, "ScrollToEndKey", "0");
        string controllerExpr = BuildWebExpressionOrNullAttr(el, "Controller");
        string ariaArg = BuildWebOptionalStringArg(el, "AriaLabel");
        string testIdArg = BuildWebOptionalStringArg(el, "TestId");
        string endReachedThreshExpr = BuildWebFloatArg(FindWebAttr(el, "EndReachedThreshold"), "120f");
        bool hasEndReached = FindWebAttr(el, "OnEndReached") is not null;
        ExtractWebScrollStyleHints(el, out float gapRow, out float gapColumn, out float initW, out float initH, out bool anchorBottom);
        string? extraEventMask = BuildWebEventMaskExpr(isButton: false, rec?.BoundEvents);

        AppendWebIndent(indent);
        _webBody.AppendLine("{");
        int inner = indent + 4;
        string keyVar = "__wk" + baseKey.ToString(CultureInfo.InvariantCulture);
        string nodeVar = "__wsn" + baseKey.ToString(CultureInfo.InvariantCulture);
        AppendWebIndent(inner);
        _webBody.Append("uint ").Append(keyVar).Append(" = ").Append(keyExpr).AppendLine(";");
        EmitWebEventBindingsIfNeeded(rec, keyVar, inner);

        AppendWebIndent(inner);
        bool styleHook = HasWebM16StyleHook();
        if (extraEventMask is not null || styleHook)
        {
            _webBody.Append("int ").Append(nodeVar).Append(" = ");
        }
        else
        {
            _webBody.Append("_ = ");
        }

        _webBody.Append("b.OpenScrollView(selfId.Value, ").Append(keyVar)
            .Append(", ").Append(classArg)
            .Append(", ").Append(directionExpr)
            .Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture))
            .Append(", ").Append(scrollToEndKeyExpr)
            .Append(", ").Append(anchorBottom ? "true" : "false")
            .Append(", ").Append(controllerExpr)
            .Append(", ").Append(ariaArg)
            .Append(", ").Append(testIdArg)
            .Append(", ").Append(gapRow.ToString("R", CultureInfo.InvariantCulture)).Append('f')
            .Append(", ").Append(gapColumn.ToString("R", CultureInfo.InvariantCulture)).Append('f')
            .Append(", ").Append(initW.ToString("R", CultureInfo.InvariantCulture)).Append('f')
            .Append(", ").Append(initH.ToString("R", CultureInfo.InvariantCulture)).Append('f')
            .Append(", ").Append(hasEndReached ? "true" : "false")
            .Append(", ").Append(endReachedThreshExpr).AppendLine(");");

        if (extraEventMask is not null)
        {
            AppendWebIndent(inner);
            _webBody.Append("b.SetNodeEventMask(").Append(nodeVar).Append(", ").Append(extraEventMask).AppendLine(");");
        }

        EmitWebPrimitiveStyleMetadata(el, nodeVar, inner);

        KeyScopeFrame? shadowed = explicitKeyExpr is not null ? PushWebExplicitKeyScope(keyVar) : null;
        EmitWebNodeList(el.Children, inner);
        if (explicitKeyExpr is not null)
        {
            PopWebExplicitKeyScope(shadowed);
        }

        AppendWebIndent(inner);
        _webBody.AppendLine("b.CloseScrollView();");
        AppendWebIndent(indent);
        _webBody.AppendLine("}");
    }

    private void EmitWebVirtualize(RazorElementNode el, int indent)
    {
        WebElementRecord? rec = null;
        _webElementRecords?.TryGetValue(el, out rec);
        uint baseKey = rec is not null && rec.BaseKey != 0u ? rec.BaseKey : ++_webSyntheticKeyCounter;
        string keyExpr = BuildWebStableKeyExpression(baseKey, FindWebAttrValue(el, "@key"));
        string? countExpr = FindWebAttrValue(el, "ItemCount");
        string? itemsExpr = FindWebAttrValue(el, "Items");
        string contextIdent = FindWebAttrValue(el, "Context")?.Trim() ?? "context";

        if (!_webCapabilities.HasDomParityApi)
        {
            string classArg = BuildWebClassArg(el, basePrefix: "ravia-virtualize");
            string nodeVar = "__wvnode" + baseKey.ToString(CultureInfo.InvariantCulture);
            AppendWebIndent(indent);
            _webBody.Append("int ").Append(nodeVar)
                .Append(" = b.OpenElement(global::Ravia.Web.WebNodeKind.ScrollView, selfId.Value, ").Append(keyExpr)
                .Append(", ").Append(classArg).AppendLine(", 0, global::Ravia.InteractionFlags.Scrollable);");
            if (HasWebM16StyleHook())
            {
                EmitWebNodeDirectionIfNeeded(el, nodeVar, indent, checkNodeCount: false);
            }

            if (countExpr is not null)
            {
                int loopId = _webLoopCounter++;
                string idxVar = "__wvi_" + loopId.ToString(CultureInfo.InvariantCulture);
                AppendWebIndent(indent);
                _webBody.Append("for (int ").Append(idxVar).Append(" = 0; ").Append(idxVar).Append(" < (").Append(countExpr).Append("); ").Append(idxVar).AppendLine("++)");
                AppendWebIndent(indent);
                _webBody.AppendLine("{");
                AppendWebIndent(indent + 4);
                _webBody.Append("int ").Append(contextIdent).Append(" = ").Append(idxVar).AppendLine(";");
                _webKeyScopes.Add(new KeyScopeFrame(isExplicitKey: false, idxVar));
                _webLoopDepth++;
                try
                {
                    EmitWebNodeList(el.Children, indent + 4);
                }
                finally
                {
                    _webLoopDepth--;
                    _webKeyScopes.RemoveAt(_webKeyScopes.Count - 1);
                }

                AppendWebIndent(indent);
                _webBody.AppendLine("}");
            }
            else if (itemsExpr is not null)
            {
                EmitWebLoop(isForEach: true, $"var {contextIdent} in ({itemsExpr})", el.Children, indent);
            }

            AppendWebIndent(indent);
            _webBody.AppendLine("b.CloseElement();");
            return;
        }

        if (itemsExpr is null && countExpr is null)
        {
            return;
        }

        int vId = _webLoopCounter++;
        string suffix = vId.ToString(CultureInfo.InvariantCulture);
        string itemSizeExpr = BuildWebFloatArg(FindWebAttr(el, "ItemSize"), "40f");
        string overscanExpr = BuildWebIntAttrExpr(el, "Overscan", "3");
        string resetKeyRaw = FindWebAttrValue(el, "ResetKey")?.Trim() ?? string.Empty;
        string resetKeyExpr = resetKeyRaw.Length > 0 ? $"global::System.HashCode.Combine({resetKeyRaw})" : "0";
        string orientationExpr = BuildWebOrientationExpr(el);
        string ensureIdxExpr = BuildWebIntAttrExpr(el, "EnsureVisibleIndex", "-1");
        string ensureMarginExpr = BuildWebFloatArg(FindWebAttr(el, "EnsureVisibleMargin"), "0f");
        string ensureKeyExpr = BuildWebIntAttrExpr(el, "EnsureVisibleKey", "0");

        string itemsVar = "__wvitems_" + suffix;
        string countVar = "__wvcount_" + suffix;
        string winVar = "__wvw_" + suffix;
        string iterVar = "__wvi_" + suffix;

        AppendWebIndent(indent);
        _webBody.AppendLine("{");
        int inner = indent + 4;
        if (itemsExpr is not null)
        {
            AppendWebIndent(inner);
            _webBody.Append("var ").Append(itemsVar).Append(" = ").Append(itemsExpr.Trim()).AppendLine(";");
            AppendWebIndent(inner);
            _webBody.Append("int ").Append(countVar).Append(" = global::Ravia.RaviaVirtualize.Count(").Append(itemsVar).AppendLine(");");
        }
        else
        {
            AppendWebIndent(inner);
            _webBody.Append("int ").Append(countVar).Append(" = (int)(").Append(countExpr!).AppendLine(");");
        }

        AppendWebIndent(inner);
        _webBody.Append("global::Ravia.VirtualizeWindow ").Append(winVar)
            .Append(" = b.BeginVirtualize(selfId.Value, ").Append(keyExpr)
            .Append(", ").Append(countVar)
            .Append(", ").Append(itemSizeExpr)
            .Append(", ").Append(overscanExpr)
            .Append(", ").Append(resetKeyExpr)
            .Append(", ").Append(orientationExpr)
            .Append(", ").Append(ensureIdxExpr)
            .Append(", ").Append(ensureMarginExpr)
            .Append(", ").Append(ensureKeyExpr).AppendLine(");");

        AppendWebIndent(inner);
        _webBody.Append("for (int ").Append(iterVar).Append(" = ").Append(winVar).Append(".StartIndex; ")
            .Append(iterVar).Append(" < ").Append(winVar).Append(".EndIndex; ")
            .Append(iterVar).AppendLine("++)");
        AppendWebIndent(inner);
        _webBody.AppendLine("{");

        AppendWebIndent(inner + 4);
        if (itemsExpr is not null)
        {
            _webBody.Append("var ").Append(contextIdent).Append(" = ").Append(itemsVar).Append('[').Append(iterVar).AppendLine("];");
        }
        else
        {
            _webBody.Append("int ").Append(contextIdent).Append(" = ").Append(iterVar).AppendLine(";");
        }

        AppendWebIndent(inner + 4);
        _webBody.Append("b.BeginVirtualizeItem(").Append(winVar).Append(".SlotIndex, ").Append(iterVar).Append(", ").Append(winVar).AppendLine(".Orientation);");

        _webKeyScopes.Add(new KeyScopeFrame(isExplicitKey: false, iterVar));
        _webLoopDepth++;
        try
        {
            EmitWebNodeList(el.Children, inner + 4);
        }
        finally
        {
            _webLoopDepth--;
            _webKeyScopes.RemoveAt(_webKeyScopes.Count - 1);
        }

        AppendWebIndent(inner + 4);
        _webBody.AppendLine("b.EndVirtualizeItem();");
        AppendWebIndent(inner);
        _webBody.AppendLine("}");
        AppendWebIndent(inner);
        _webBody.Append("b.EndVirtualize(in ").Append(winVar).AppendLine(");");
        AppendWebIndent(indent);
        _webBody.AppendLine("}");
    }

    private void EmitWebPopover(RazorElementNode el, int indent)
    {
        WebElementRecord? rec = null;
        _webElementRecords?.TryGetValue(el, out rec);
        uint baseKey = rec is not null && rec.BaseKey != 0u ? rec.BaseKey : ++_webSyntheticKeyCounter;
        ushort eventSlotId = rec?.EventSlotId ?? 0;
        string? explicitKeyExpr = FindWebAttrValue(el, "@key");
        string keyExpr = BuildWebStableKeyExpression(baseKey, explicitKeyExpr);
        string classArg = BuildWebClassArg(el, basePrefix: "ravia-popover");
        string openExpr = BuildWebBoolAttrExpr(el, "Open", "false");
        string placementExpr = BuildWebOverlayPlacementExpr(el, "global::Ravia.OverlayPlacement.BottomStart");
        string offsetExpr = BuildWebShortAttrExpr(el, "Offset", "(short)6");

        AppendWebIndent(indent);
        _webBody.Append("if (").Append(openExpr).AppendLine(")");
        AppendWebIndent(indent);
        _webBody.AppendLine("{");
        int inner = indent + 4;
        bool hoistKey = explicitKeyExpr is not null || (rec?.BoundEvents is { Count: > 0 });
        string keyArg = keyExpr;
        if (hoistKey)
        {
            string keyVar = "__wk" + baseKey.ToString(CultureInfo.InvariantCulture);
            AppendWebIndent(inner);
            _webBody.Append("uint ").Append(keyVar).Append(" = ").Append(keyExpr).AppendLine(";");
            keyArg = keyVar;
            EmitWebEventBindingsIfNeeded(rec, keyArg, inner);
        }

        if (_webCapabilities.HasDomParityApi)
        {
            RazorAttributeNode? dismissAttr = FindWebAttr(el, "CloseOnOutsideClick") ?? FindWebAttr(el, "DismissOnOutsideClick");
            string dismissOutsideExpr = dismissAttr is not null
                ? (dismissAttr.ValueKind == RazorAttributeValueKind.Expression
                    ? dismissAttr.Value
                    : (string.Equals(dismissAttr.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase) ? "true" : "false"))
                : (eventSlotId != 0 ? "true" : "false");
            string trapFocusExpr = BuildWebBoolAttrExpr(el, "TrapFocus", "false");
            string ariaArg = BuildWebOptionalStringArg(el, "AriaLabel");
            string testIdArg = BuildWebOptionalStringArg(el, "TestId");
            string? extraMask = BuildWebEventMaskExpr(isButton: false, rec?.BoundEvents);
            string popNodeVar = "__wpn" + baseKey.ToString(CultureInfo.InvariantCulture);
            bool styleHook = HasWebM16StyleHook();
            AppendWebIndent(inner);
            if (extraMask is not null || styleHook)
            {
                _webBody.Append("int ").Append(popNodeVar).Append(" = ");
            }
            else
            {
                _webBody.Append("_ = ");
            }

            _webBody.Append("b.OpenOverlay(global::Ravia.Web.WebNodeKind.Popover, selfId.Value, ").Append(keyArg)
                .Append(", ").Append(classArg)
                .Append(", ").Append(placementExpr)
                .Append(", ").Append(offsetExpr)
                .Append(", isOpen: true, isTooltip: false, eventSlotId: ")
                .Append(eventSlotId.ToString(CultureInfo.InvariantCulture))
                .Append(", closeOnOutsideClick: ").Append(dismissOutsideExpr)
                .Append(", trapFocus: ").Append(trapFocusExpr)
                .Append(", ariaLabel: ").Append(ariaArg)
                .Append(", testId: ").Append(testIdArg).AppendLine(");");
            if (extraMask is not null)
            {
                AppendWebIndent(inner);
                _webBody.Append("b.SetNodeEventMask(").Append(popNodeVar).Append(", ").Append(extraMask).AppendLine(");");
            }

            EmitWebPrimitiveStyleMetadata(el, popNodeVar, inner);
        }
        else
        {
            AppendWebIndent(inner);
            _webBody.Append("b.OpenOverlay(global::Ravia.Web.WebNodeKind.Popover, selfId.Value, ").Append(keyArg)
                .Append(", ").Append(classArg)
                .Append(", ").Append(placementExpr)
                .Append(", ").Append(offsetExpr)
                .Append(", isOpen: true, isTooltip: false, eventSlotId: ")
                .Append(eventSlotId.ToString(CultureInfo.InvariantCulture)).AppendLine(");");
        }

        KeyScopeFrame? shadowed = explicitKeyExpr is not null ? PushWebExplicitKeyScope(keyArg) : null;
        _webConditionalDepth++;
        try
        {
            EmitWebNodeList(el.Children, inner);
        }
        finally
        {
            _webConditionalDepth--;
            if (explicitKeyExpr is not null)
            {
                PopWebExplicitKeyScope(shadowed);
            }
        }

        AppendWebIndent(inner);
        _webBody.AppendLine("b.CloseOverlay();");
        AppendWebIndent(indent);
        _webBody.AppendLine("}");
    }

    private void EmitWebTooltip(RazorElementNode el, int indent)
    {
        // IMPORTANT: On Ravia.Web, <Tooltip> ALWAYS emits in the DOM with pure CSS
        // `:is(:hover, :focus-visible)` visibility and CSS Anchor Positioning — NEVER gated on C# b.IsHovered(...).
        WebElementRecord? rec = null;
        _webElementRecords?.TryGetValue(el, out rec);
        uint baseKey = rec is not null && rec.BaseKey != 0u ? rec.BaseKey : ++_webSyntheticKeyCounter;
        string keyExpr = BuildWebStableKeyExpression(baseKey, FindWebAttrValue(el, "@key"));
        string classArg = BuildWebClassArg(el, basePrefix: "ravia-tooltip");
        string placementExpr = BuildWebOverlayPlacementExpr(el, "global::Ravia.OverlayPlacement.TopCenter");
        string offsetExpr = BuildWebShortAttrExpr(el, "Offset", "(short)6");
        string ariaArg = BuildWebOptionalStringArg(el, "AriaLabel");
        string testIdArg = BuildWebOptionalStringArg(el, "TestId");
        bool styleHook = HasWebM16StyleHook() && _webCapabilities.HasDomParityApi;
        string tipNodeVar = "__wtt" + baseKey.ToString(CultureInfo.InvariantCulture);
        int inner = indent;
        if (styleHook)
        {
            AppendWebIndent(indent);
            _webBody.AppendLine("{");
            inner = indent + 4;
        }

        AppendWebIndent(inner);
        if (_webCapabilities.HasDomParityApi && (ariaArg != "null" || testIdArg != "null" || styleHook))
        {
            _webBody.Append(styleHook ? $"int {tipNodeVar} = " : "_ = ")
                .Append("b.OpenOverlay(global::Ravia.Web.WebNodeKind.Tooltip, selfId.Value, ").Append(keyExpr)
                .Append(", ").Append(classArg)
                .Append(", ").Append(placementExpr)
                .Append(", ").Append(offsetExpr)
                .Append(", isOpen: true, isTooltip: true, eventSlotId: 0, closeOnOutsideClick: false, trapFocus: false, ariaLabel: ")
                .Append(ariaArg).Append(", testId: ").Append(testIdArg).AppendLine(");");
            if (styleHook)
            {
                EmitWebPrimitiveStyleMetadata(el, tipNodeVar, inner);
            }
        }
        else
        {
            _webBody.Append("b.OpenOverlay(global::Ravia.Web.WebNodeKind.Tooltip, selfId.Value, ").Append(keyExpr)
                .Append(", ").Append(classArg)
                .Append(", ").Append(placementExpr)
                .Append(", ").Append(offsetExpr)
                .AppendLine(", isOpen: true, isTooltip: true, eventSlotId: 0);");
        }

        EmitWebNodeList(el.Children, inner);
        AppendWebIndent(inner);
        _webBody.AppendLine("b.CloseOverlay();");
        if (styleHook)
        {
            AppendWebIndent(indent);
            _webBody.AppendLine("}");
        }
    }

    private void ExtractWebScrollStyleHints(
        RazorElementNode el,
        out float gapRow,
        out float gapColumn,
        out float initW,
        out float initH,
        out bool anchorBottom)
    {
        gapRow = 0f;
        gapColumn = 0f;
        initW = 0f;
        initH = 0f;
        anchorBottom = false;

        RazorAttributeNode? classAttr = FindWebAttr(el, "Class");
        if (classAttr is null || classAttr.ValueKind == RazorAttributeValueKind.Expression || string.IsNullOrWhiteSpace(classAttr.Value))
        {
            return;
        }

        var sink = new List<RazorDiagnosticInfo>();
        ParsedClassAttribute parsed = TailwindParser.ParseClassAttribute(classAttr.Value, default, sink, _customTheme);
        StyleDelta d = parsed.Primary.Base;
        if (d.GapRow is float gr && !float.IsNaN(gr) && !float.IsInfinity(gr) && gr > 0f) gapRow = gr;
        if (d.GapColumn is float gc && !float.IsNaN(gc) && !float.IsInfinity(gc) && gc > 0f) gapColumn = gc;
        if (d.Width is { Kind: TailwindDimensionKind.Pixels, Value: > 0f } w) initW = w.Value;
        if (d.Height is { Kind: TailwindDimensionKind.Pixels, Value: > 0f } h) initH = h.Value;
        anchorBottom = string.Equals(d.Direction, "ColumnReverse", StringComparison.Ordinal);
    }

    private static string BuildWebScrollDirectionExpr(RazorElementNode el)
    {
        RazorAttributeNode? attr = FindWebAttr(el, "Direction");
        if (attr is null) return "global::Ravia.ScrollDirection.Vertical";
        if (attr.ValueKind == RazorAttributeValueKind.Expression) return $"(global::Ravia.ScrollDirection)({attr.Value})";
        string raw = attr.Value.Trim();
        if (raw.StartsWith("global::Ravia.ScrollDirection.", StringComparison.Ordinal)) return raw;
        if (raw.StartsWith("ScrollDirection.", StringComparison.Ordinal)) return "global::Ravia." + raw;
        return "global::Ravia.ScrollDirection." + raw;
    }

    private static string BuildWebOrientationExpr(RazorElementNode el)
    {
        RazorAttributeNode? attr = FindWebAttr(el, "Orientation");
        if (attr is null) return "global::Ravia.Orientation.Vertical";
        if (attr.ValueKind == RazorAttributeValueKind.Expression) return $"(global::Ravia.Orientation)({attr.Value})";
        string raw = attr.Value.Trim();
        if (raw.StartsWith("global::Ravia.Orientation.", StringComparison.Ordinal)) return raw;
        if (raw.StartsWith("Orientation.", StringComparison.Ordinal)) return "global::Ravia." + raw;
        return "global::Ravia.Orientation." + raw;
    }

    private static string BuildWebIntAttrExpr(RazorElementNode el, string name, string defaultLiteral)
    {
        RazorAttributeNode? attr = FindWebAttr(el, name);
        if (attr is null) return defaultLiteral;
        if (attr.ValueKind == RazorAttributeValueKind.Expression) return $"(int)({attr.Value})";
        return int.TryParse(attr.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)
            ? v.ToString(CultureInfo.InvariantCulture)
            : defaultLiteral;
    }

    private static string BuildWebExpressionOrNullAttr(RazorElementNode el, string name)
    {
        RazorAttributeNode? attr = FindWebAttr(el, name);
        if (attr is null || string.IsNullOrWhiteSpace(attr.Value)) return "null";
        return attr.Value.Trim();
    }

    private void EmitWebVideoSurface(RazorElementNode el, int indent)
    {
        WebElementRecord? rec = null;
        _webElementRecords?.TryGetValue(el, out rec);
        uint baseKey = rec is not null && rec.BaseKey != 0u ? rec.BaseKey : ++_webSyntheticKeyCounter;
        ushort eventSlotId = rec?.EventSlotId ?? 0;
        string keyExpr = BuildWebStableKeyExpression(baseKey, FindWebAttrValue(el, "@key"));
        string classArg = BuildWebClassArg(el, basePrefix: "ravia-video");
        string srcArg = BuildWebOptionalStringArg(el, "Source");
        string autoPlayExpr = BuildWebBoolAttrExpr(el, "AutoPlay", "false");
        string mutedExpr = BuildWebBoolAttrExpr(el, "Muted", "false");
        string loopExpr = BuildWebBoolAttrExpr(el, "Loop", "false");

        bool styleHook = HasWebM16StyleHook();
        string nodeVar = "__wvs" + baseKey.ToString(CultureInfo.InvariantCulture);
        int inner = indent;
        if (styleHook)
        {
            AppendWebIndent(indent);
            _webBody.AppendLine("{");
            inner = indent + 4;
            AppendWebIndent(inner);
            _webBody.Append("int ").Append(nodeVar).AppendLine(" = b.Tree.NodeCount;");
        }

        AppendWebIndent(inner);
        _webBody.Append("b.VideoSurface(selfId.Value, ").Append(keyExpr).Append(", ").Append(classArg)
            .Append(", ").Append(srcArg)
            .Append(", showControls: true, autoPlay: ").Append(autoPlayExpr)
            .Append(", muted: ").Append(mutedExpr)
            .Append(", loop: ").Append(loopExpr)
            .Append(", eventSlotId: ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture)).AppendLine(");");
        EmitWebPrimitiveStyleMetadata(el, nodeVar, inner, checkNodeCount: true);
        if (styleHook)
        {
            AppendWebIndent(indent);
            _webBody.AppendLine("}");
        }
    }

    private void EmitWebGpuViewport(RazorElementNode el, int indent)
    {
        WebElementRecord? rec = null;
        _webElementRecords?.TryGetValue(el, out rec);
        uint baseKey = rec is not null && rec.BaseKey != 0u ? rec.BaseKey : ++_webSyntheticKeyCounter;
        ushort eventSlotId = rec?.EventSlotId ?? 0;
        string keyExpr = BuildWebStableKeyExpression(baseKey, FindWebAttrValue(el, "@key"));
        string classArg = BuildWebClassArg(el, basePrefix: "ravia-gpu-viewport");
        string vpIdArg = BuildWebOptionalStringArg(el, "ViewportId");
        bool styleHook = HasWebM16StyleHook();
        string nodeVar = "__wgv" + baseKey.ToString(CultureInfo.InvariantCulture);
        int inner = indent;
        if (styleHook)
        {
            AppendWebIndent(indent);
            _webBody.AppendLine("{");
            inner = indent + 4;
            AppendWebIndent(inner);
            _webBody.Append("int ").Append(nodeVar).AppendLine(" = b.Tree.NodeCount;");
        }

        AppendWebIndent(inner);
        _webBody.Append("b.GpuViewport(selfId.Value, ").Append(keyExpr).Append(", ").Append(classArg)
            .Append(", ").Append(vpIdArg).Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture)).AppendLine(");");
        EmitWebPrimitiveStyleMetadata(el, nodeVar, inner, checkNodeCount: true);
        if (styleHook)
        {
            AppendWebIndent(indent);
            _webBody.AppendLine("}");
        }
    }

    private void EmitWebNativeHost(RazorElementNode el, int indent)
    {
        WebElementRecord? rec = null;
        _webElementRecords?.TryGetValue(el, out rec);
        uint baseKey = rec is not null && rec.BaseKey != 0u ? rec.BaseKey : ++_webSyntheticKeyCounter;
        ushort eventSlotId = rec?.EventSlotId ?? 0;
        string keyExpr = BuildWebStableKeyExpression(baseKey, FindWebAttrValue(el, "@key"));
        string classArg = BuildWebClassArg(el, basePrefix: "ravia-native-host");
        string viewKindArg = BuildWebOptionalStringArg(el, "ViewKind");
        bool styleHook = HasWebM16StyleHook();
        string nodeVar = "__wnh" + baseKey.ToString(CultureInfo.InvariantCulture);
        int inner = indent;
        if (styleHook)
        {
            AppendWebIndent(indent);
            _webBody.AppendLine("{");
            inner = indent + 4;
            AppendWebIndent(inner);
            _webBody.Append("int ").Append(nodeVar).AppendLine(" = b.Tree.NodeCount;");
        }

        AppendWebIndent(inner);
        _webBody.Append("b.NativeHost(selfId.Value, ").Append(keyExpr).Append(", ").Append(classArg)
            .Append(", ").Append(viewKindArg).Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture)).AppendLine(");");
        EmitWebPrimitiveStyleMetadata(el, nodeVar, inner, checkNodeCount: true);
        if (styleHook)
        {
            AppendWebIndent(indent);
            _webBody.AppendLine("}");
        }
    }

    private void EmitWebCascadingValue(RazorElementNode el, int indent)
    {
        string? valueExpr = null;
        string? explicitType = null;
        string nameExpr = "null";
        string isFixedExpr = "false";
        string? explicitKeyExpr = null;

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "Value", StringComparison.Ordinal))
            {
                valueExpr = attr.ValueKind == RazorAttributeValueKind.Expression
                    ? attr.Value
                    : "\"" + EscapeCSharpString(attr.Value) + "\"";
            }
            else if (string.Equals(attr.Name, "TValue", StringComparison.Ordinal))
            {
                explicitType = attr.Value.Trim();
            }
            else if (string.Equals(attr.Name, "Name", StringComparison.Ordinal))
            {
                nameExpr = attr.ValueKind == RazorAttributeValueKind.Expression
                    ? attr.Value
                    : "\"" + EscapeCSharpString(attr.Value) + "\"";
            }
            else if (string.Equals(attr.Name, "IsFixed", StringComparison.Ordinal))
            {
                isFixedExpr = BuildWebBoolAttrExpr(el, "IsFixed", "false");
            }
            else if (string.Equals(attr.Name, "@key", StringComparison.Ordinal))
            {
                explicitKeyExpr = attr.Value;
            }
        }

        if (valueExpr is null)
        {
            return;
        }

        uint callSiteId = ++_webCascadeCounter;
        string keyExpr = explicitKeyExpr is not null || _webKeyScopes.Count > 0
            ? BuildWebStableKeyExpression(callSiteId, explicitKeyExpr)
            : "0u";
        string suffix = callSiteId.ToString(CultureInfo.InvariantCulture);

        AppendWebIndent(indent);
        _webBody.AppendLine("{");
        int inner = indent + 4;
        AppendWebIndent(inner);
        _webBody.Append(string.IsNullOrWhiteSpace(explicitType) ? "var" : explicitType).Append(" __wcvVal").Append(suffix)
            .Append(" = (").Append(valueExpr).AppendLine(");");
        AppendWebIndent(inner);
        _webBody.Append("using var __wcvScope").Append(suffix)
            .Append(" = b.PushCascadingValue(selfId, ").Append(suffix).Append("u, ").Append(keyExpr)
            .Append(", in __wcvVal").Append(suffix)
            .Append(", name: ").Append(nameExpr)
            .Append(", isFixed: ").Append(isFixedExpr).AppendLine(");");

        EmitWebNodeList(el.Children, inner);

        AppendWebIndent(indent);
        _webBody.AppendLine("}");
    }

    private static string BuildWebOverlayPlacementExpr(RazorElementNode el, string defaultExpr)
    {
        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "Placement", StringComparison.Ordinal))
            {
                return attr.ValueKind == RazorAttributeValueKind.Expression
                    ? attr.Value
                    : "global::Ravia.OverlayPlacement." + attr.Value.Trim();
            }
        }

        return defaultExpr;
    }

    private static string BuildWebShortAttrExpr(RazorElementNode el, string name, string defaultExpr)
    {
        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, name, StringComparison.Ordinal))
            {
                if (attr.ValueKind == RazorAttributeValueKind.Expression)
                {
                    return $"(short)({attr.Value})";
                }

                return $"(short)({attr.Value.Trim()})";
            }
        }

        return defaultExpr;
    }
}
