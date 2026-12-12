using System.Globalization;
using Ravia.Compiler.Parsing;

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

        AppendWebIndent(indent);
        _webBody.AppendLine("{");
        int inner = indent + 4;
        string keyVar = "__wk" + baseKey.ToString(CultureInfo.InvariantCulture);
        AppendWebIndent(inner);
        _webBody.Append("uint ").Append(keyVar).Append(" = ").Append(keyExpr).AppendLine(";");
        EmitWebEventBindingsIfNeeded(rec, keyVar, inner);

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
        string classArg = BuildWebClassArg(el, basePrefix: "overflow-auto flex flex-col");

        AppendWebIndent(indent);
        _webBody.Append("b.OpenElement(global::Ravia.Web.WebNodeKind.ScrollView, selfId.Value, ").Append(keyExpr)
            .Append(", ").Append(classArg).Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture))
            .AppendLine(", global::Ravia.InteractionFlags.Scrollable);");
        EmitWebNodeList(el.Children, indent);
        AppendWebIndent(indent);
        _webBody.AppendLine("b.CloseElement();");
    }

    private void EmitWebVirtualize(RazorElementNode el, int indent)
    {
        WebElementRecord? rec = null;
        _webElementRecords?.TryGetValue(el, out rec);
        uint baseKey = rec is not null && rec.BaseKey != 0u ? rec.BaseKey : ++_webSyntheticKeyCounter;
        string keyExpr = BuildWebStableKeyExpression(baseKey, FindWebAttrValue(el, "@key"));
        string classArg = BuildWebClassArg(el, basePrefix: "overflow-y-auto flex flex-col");
        string? countExpr = FindWebAttrValue(el, "ItemCount");
        string? itemsExpr = FindWebAttrValue(el, "Items");
        string contextIdent = FindWebAttrValue(el, "Context")?.Trim() ?? "context";

        AppendWebIndent(indent);
        _webBody.Append("b.OpenElement(global::Ravia.Web.WebNodeKind.ScrollView, selfId.Value, ").Append(keyExpr)
            .Append(", ").Append(classArg).AppendLine(", 0, global::Ravia.InteractionFlags.Scrollable);");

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
    }

    private void EmitWebPopover(RazorElementNode el, int indent)
    {
        WebElementRecord? rec = null;
        _webElementRecords?.TryGetValue(el, out rec);
        uint baseKey = rec is not null && rec.BaseKey != 0u ? rec.BaseKey : ++_webSyntheticKeyCounter;
        ushort eventSlotId = rec?.EventSlotId ?? 0;
        string keyExpr = BuildWebStableKeyExpression(baseKey, FindWebAttrValue(el, "@key"));
        string classArg = BuildWebClassArg(el, basePrefix: "ravia-popover");
        string openExpr = BuildWebBoolAttrExpr(el, "Open", "false");
        string placementExpr = BuildWebOverlayPlacementExpr(el, "global::Ravia.OverlayPlacement.BottomStart");
        string offsetExpr = BuildWebShortAttrExpr(el, "Offset", "(short)6");

        AppendWebIndent(indent);
        _webBody.Append("if (").Append(openExpr).AppendLine(")");
        AppendWebIndent(indent);
        _webBody.AppendLine("{");
        int inner = indent + 4;
        AppendWebIndent(inner);
        _webBody.Append("b.OpenOverlay(global::Ravia.Web.WebNodeKind.Popover, selfId.Value, ").Append(keyExpr)
            .Append(", ").Append(classArg)
            .Append(", ").Append(placementExpr)
            .Append(", ").Append(offsetExpr)
            .Append(", isOpen: true, isTooltip: false, eventSlotId: ")
            .Append(eventSlotId.ToString(CultureInfo.InvariantCulture)).AppendLine(");");
        _webConditionalDepth++;
        try
        {
            EmitWebNodeList(el.Children, inner);
        }
        finally
        {
            _webConditionalDepth--;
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

        AppendWebIndent(indent);
        _webBody.Append("b.OpenOverlay(global::Ravia.Web.WebNodeKind.Tooltip, selfId.Value, ").Append(keyExpr)
            .Append(", ").Append(classArg)
            .Append(", ").Append(placementExpr)
            .Append(", ").Append(offsetExpr)
            .AppendLine(", isOpen: true, isTooltip: true, eventSlotId: 0);");
        EmitWebNodeList(el.Children, indent);
        AppendWebIndent(indent);
        _webBody.AppendLine("b.CloseOverlay();");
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

        AppendWebIndent(indent);
        _webBody.Append("b.VideoSurface(selfId.Value, ").Append(keyExpr).Append(", ").Append(classArg)
            .Append(", ").Append(srcArg)
            .Append(", showControls: true, autoPlay: ").Append(autoPlayExpr)
            .Append(", muted: ").Append(mutedExpr)
            .Append(", loop: ").Append(loopExpr)
            .Append(", eventSlotId: ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture)).AppendLine(");");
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

        AppendWebIndent(indent);
        _webBody.Append("b.GpuViewport(selfId.Value, ").Append(keyExpr).Append(", ").Append(classArg)
            .Append(", ").Append(vpIdArg).Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture)).AppendLine(");");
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

        AppendWebIndent(indent);
        _webBody.Append("b.NativeHost(selfId.Value, ").Append(keyExpr).Append(", ").Append(classArg)
            .Append(", ").Append(viewKindArg).Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture)).AppendLine(");");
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
