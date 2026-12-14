using System.Globalization;
using System.Text;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private void EmitWebPrimitive(RazorElementNode el, int indent)
    {
        WebElementRecord? rec = null;
        _webElementRecords?.TryGetValue(el, out rec);
        uint baseKey = rec is not null && rec.BaseKey != 0u ? rec.BaseKey : ++_webSyntheticKeyCounter;
        ushort eventSlotId = rec?.EventSlotId ?? 0;

        string? explicitKeyExpr = FindWebAttrValue(el, "@key");
        string keyExpr = BuildWebStableKeyExpression(baseKey, explicitKeyExpr);
        bool isButton = string.Equals(el.TagName, "Button", StringComparison.Ordinal);
        bool isText = string.Equals(el.TagName, "Text", StringComparison.Ordinal);
        string? baseClassPrefix = el.TagName switch
        {
            "Row" => "flex flex-row",
            "Col" or "Column" => "flex flex-col",
            "Button" => "inline-flex items-center justify-center",
            _ => null,
        };

        string classArg = BuildWebClassArg(el, baseClassPrefix);
        string ariaArg = BuildWebOptionalStringArg(el, "AriaLabel");
        string testIdArg = BuildWebOptionalStringArg(el, "TestId");
        string flagsExpr = BuildWebInteractionFlagsExpr(isButton, rec?.BoundEvents);

        bool needsBlock = explicitKeyExpr is not null || _webKeyScopes.Count > 0 || (rec?.BoundEvents is { Count: > 0 });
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

        if (isText)
        {
            AppendWebIndent(inner);
            _webBody.Append("b.Text(selfId.Value, ").Append(keyArg).Append(", ").Append(classArg).Append(", ");
            AppendWebTextPayload(_webBody, el.Children);
            _webBody.Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture))
                .Append(", ").Append(flagsExpr)
                .Append(", ").Append(ariaArg)
                .Append(", ").Append(testIdArg).AppendLine(");");
        }
        else
        {
            string kindExpr = el.TagName switch
            {
                "Row" => "global::Ravia.Web.WebNodeKind.Row",
                "Col" or "Column" => "global::Ravia.Web.WebNodeKind.Col",
                "Button" => "global::Ravia.Web.WebNodeKind.Button",
                _ => "global::Ravia.Web.WebNodeKind.Box",
            };

            AppendWebIndent(inner);
            _webBody.Append("b.OpenElement(").Append(kindExpr).Append(", selfId.Value, ").Append(keyArg)
                .Append(", ").Append(classArg)
                .Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture))
                .Append(", ").Append(flagsExpr)
                .Append(", ").Append(ariaArg)
                .Append(", ").Append(testIdArg).AppendLine(");");

            KeyScopeFrame? shadowed = explicitKeyExpr is not null ? PushWebExplicitKeyScope(keyArg) : null;
            EmitWebNodeList(el.Children, inner);
            if (explicitKeyExpr is not null)
            {
                PopWebExplicitKeyScope(shadowed);
            }

            AppendWebIndent(inner);
            _webBody.AppendLine("b.CloseElement();");
        }

        if (needsBlock)
        {
            AppendWebIndent(indent);
            _webBody.AppendLine("}");
        }
    }

    private void EmitWebRichText(RazorElementNode el, int indent)
    {
        WebElementRecord? rec = null;
        _webElementRecords?.TryGetValue(el, out rec);
        uint baseKey = rec is not null && rec.BaseKey != 0u ? rec.BaseKey : ++_webSyntheticKeyCounter;
        string keyExpr = BuildWebStableKeyExpression(baseKey, FindWebAttrValue(el, "@key"));
        string classArg = BuildWebClassArg(el, basePrefix: "ravia-richtext");

        AppendWebIndent(indent);
        _webBody.Append("b.OpenElement(global::Ravia.Web.WebNodeKind.RichText, selfId.Value, ")
            .Append(keyExpr).Append(", ").Append(classArg).AppendLine(");");

        for (int i = 0; i < el.Children.Length; i++)
        {
            if (el.Children[i] is RazorElementNode spanEl && string.Equals(spanEl.TagName, "Span", StringComparison.Ordinal))
            {
                uint spanKey = ++_webSyntheticKeyCounter;
                string spanKeyExpr = BuildWebStableKeyExpression(spanKey, FindWebAttrValue(spanEl, "@key"));
                string spanClass = BuildWebClassArg(spanEl, basePrefix: null);
                AppendWebIndent(indent);
                _webBody.Append("b.Text(selfId.Value, ").Append(spanKeyExpr).Append(", ").Append(spanClass).Append(", ");
                AppendWebTextPayload(_webBody, spanEl.Children);
                _webBody.AppendLine(");");
            }
            else if (el.Children[i] is RazorTextNode or RazorExpressionNode)
            {
                uint segKey = ++_webSyntheticKeyCounter;
                string segKeyExpr = BuildWebStableKeyExpression(segKey, explicitKeyExpr: null);
                AppendWebIndent(indent);
                _webBody.Append("b.TextSpan(selfId.Value, ").Append(segKeyExpr).Append(", ");
                AppendWebTextPayload(_webBody, new[] { el.Children[i] });
                _webBody.AppendLine(");");
            }
        }

        AppendWebIndent(indent);
        _webBody.AppendLine("b.CloseElement();");
    }

    private void EmitWebSelectionContainer(RazorElementNode el, bool isOptOut, int indent)
    {
        WebElementRecord? rec = null;
        _webElementRecords?.TryGetValue(el, out rec);
        uint baseKey = rec is not null && rec.BaseKey != 0u ? rec.BaseKey : ++_webSyntheticKeyCounter;
        string keyExpr = BuildWebStableKeyExpression(baseKey, FindWebAttrValue(el, "@key"));
        string classArg = BuildWebClassArg(el, isOptOut ? "select-none" : "select-text");

        AppendWebIndent(indent);
        _webBody.Append("b.OpenElement(global::Ravia.Web.WebNodeKind.Box, selfId.Value, ")
            .Append(keyExpr).Append(", ").Append(classArg).AppendLine(");");
        EmitWebNodeList(el.Children, indent);
        AppendWebIndent(indent);
        _webBody.AppendLine("b.CloseElement();");
    }

    private void EmitWebIcon(RazorElementNode el, int indent)
    {
        WebElementRecord? rec = null;
        _webElementRecords?.TryGetValue(el, out rec);
        uint baseKey = rec is not null && rec.BaseKey != 0u ? rec.BaseKey : ++_webSyntheticKeyCounter;
        ushort eventSlotId = rec?.EventSlotId ?? 0;
        string? explicitKeyExpr = FindWebAttrValue(el, "@key");
        string keyExpr = BuildWebStableKeyExpression(baseKey, explicitKeyExpr);
        string classArg = BuildWebClassArg(el, basePrefix: "ravia-icon");
        string ariaArg = BuildWebOptionalStringArg(el, "AriaLabel");
        string testIdArg = BuildWebOptionalStringArg(el, "TestId");

        bool needsBlock = explicitKeyExpr is not null || _webKeyScopes.Count > 0 || (rec?.BoundEvents is { Count: > 0 });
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

        RazorAttributeNode? nameAttr = null;
        RazorAttributeNode? srcAttr = null;
        RazorAttributeNode? pathAttr = null;
        string viewBoxExpr = "24f";
        string strokeWidthExpr = "0f";

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "Name", StringComparison.Ordinal)) nameAttr = attr;
            else if (string.Equals(attr.Name, "Src", StringComparison.Ordinal)) srcAttr = attr;
            else if (string.Equals(attr.Name, "Path", StringComparison.Ordinal)) pathAttr = attr;
            else if (string.Equals(attr.Name, "ViewBox", StringComparison.Ordinal))
            {
                viewBoxExpr = attr.ValueKind == RazorAttributeValueKind.Expression
                    ? $"(float)({attr.Value})"
                    : (float.TryParse(attr.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float vb)
                        ? vb.ToString("R", CultureInfo.InvariantCulture) + "f"
                        : "24f");
            }
            else if (string.Equals(attr.Name, "StrokeWidth", StringComparison.Ordinal))
            {
                strokeWidthExpr = attr.ValueKind == RazorAttributeValueKind.Expression
                    ? $"(float)({attr.Value})"
                    : (float.TryParse(attr.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float sw)
                        ? sw.ToString("R", CultureInfo.InvariantCulture) + "f"
                        : "0f");
            }
        }

        if (srcAttr is not null && _webCapabilities.HasIconAssetApi)
        {
            if (srcAttr.ValueKind == RazorAttributeValueKind.Expression)
            {
                AppendWebIndent(inner);
                _webBody.Append("b.IconAsset(selfId.Value, ").Append(keyArg).Append(", ").Append(classArg)
                    .Append(", (global::Ravia.RaviaIconAsset?)(").Append(srcAttr.Value).Append("), ")
                    .Append(eventSlotId.ToString(CultureInfo.InvariantCulture))
                    .Append(", ").Append(ariaArg)
                    .Append(", ").Append(testIdArg).AppendLine(");");
            }
            else
            {
                string resolvedUrl = ResolveWebStaticAssetLiteral(srcAttr.Value);
                AppendWebIndent(inner);
                _webBody.Append("b.IconSrc(selfId.Value, ").Append(keyArg).Append(", ").Append(classArg)
                    .Append(", \"").Append(EscapeCSharpString(resolvedUrl)).Append("\"u8, ")
                    .Append(eventSlotId.ToString(CultureInfo.InvariantCulture))
                    .Append(", ").Append(ariaArg)
                    .Append(", ").Append(testIdArg).AppendLine(");");
            }
        }
        else if (pathAttr is not null && _webCapabilities.HasIconAssetApi)
        {
            string pathExpr = pathAttr.ValueKind == RazorAttributeValueKind.Expression
                ? pathAttr.Value
                : "\"" + EscapeCSharpString(pathAttr.Value) + "\"";
            AppendWebIndent(inner);
            _webBody.Append("b.IconPath(selfId.Value, ").Append(keyArg).Append(", ").Append(classArg)
                .Append(", ").Append(pathExpr)
                .Append(", ").Append(viewBoxExpr)
                .Append(", ").Append(strokeWidthExpr)
                .Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture))
                .Append(", ").Append(ariaArg)
                .Append(", ").Append(testIdArg).AppendLine(");");
        }
        else
        {
            string iconExpr = "global::Ravia.RaviaIcon.None";
            if (nameAttr is not null)
            {
                if (nameAttr.ValueKind == RazorAttributeValueKind.Expression)
                {
                    iconExpr = nameAttr.Value;
                }
                else
                {
                    string rawIcon = nameAttr.Value.Trim();
                    if (rawIcon.StartsWith("global::Ravia.RaviaIcon.", StringComparison.Ordinal))
                    {
                        iconExpr = rawIcon;
                    }
                    else if (rawIcon.StartsWith("RaviaIcon.", StringComparison.Ordinal))
                    {
                        iconExpr = "global::Ravia." + rawIcon;
                    }
                    else
                    {
                        iconExpr = "global::Ravia.RaviaIcon." + rawIcon;
                    }
                }
            }

            AppendWebIndent(inner);
            _webBody.Append("b.Icon(selfId.Value, ").Append(keyArg).Append(", ").Append(classArg)
                .Append(", ").Append(iconExpr);
            if (_webCapabilities.HasIconAssetApi && (eventSlotId != 0 || ariaArg != "null" || testIdArg != "null"))
            {
                _webBody.Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture))
                    .Append(", ").Append(ariaArg)
                    .Append(", ").Append(testIdArg);
            }

            _webBody.AppendLine(");");
        }

        if (needsBlock)
        {
            AppendWebIndent(indent);
            _webBody.AppendLine("}");
        }
    }

    private void EmitWebImage(RazorElementNode el, int indent)
    {
        WebElementRecord? rec = null;
        _webElementRecords?.TryGetValue(el, out rec);
        uint baseKey = rec is not null && rec.BaseKey != 0u ? rec.BaseKey : ++_webSyntheticKeyCounter;
        ushort eventSlotId = rec?.EventSlotId ?? 0;
        string? explicitKeyExpr = FindWebAttrValue(el, "@key");
        string keyExpr = BuildWebStableKeyExpression(baseKey, explicitKeyExpr);
        string classArg = BuildWebClassArg(el, basePrefix: null);
        string altArg = BuildWebImageAltArg(el);

        bool needsBlock = explicitKeyExpr is not null || _webKeyScopes.Count > 0 || (rec?.BoundEvents is { Count: > 0 });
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

        RazorAttributeNode? srcAttr = FindWebAttr(el, "Src") ?? FindWebAttr(el, "Source");
        RazorAttributeNode? svgAttr = FindWebAttr(el, "Svg");

        string srcArg = "null";
        if (svgAttr is not null)
        {
            string svgExpr = svgAttr.ValueKind == RazorAttributeValueKind.Expression
                ? svgAttr.Value
                : "\"" + EscapeCSharpString(svgAttr.Value) + "\"";
            srcArg = $"global::Ravia.ImageSource.FromSvgMarkup(\"svg\", {svgExpr})";
        }
        else if (srcAttr is not null)
        {
            if (srcAttr.ValueKind == RazorAttributeValueKind.Expression)
            {
                srcArg = $"(global::Ravia.ImageSource)({srcAttr.Value})";
            }
            else
            {
                string resolvedUrl = ResolveWebStaticAssetLiteral(srcAttr.Value);
                srcArg = "\"" + EscapeCSharpString(resolvedUrl) + "\"";
            }
        }

        RazorAttributeNode? focalXAttr = FindWebAttr(el, "FocalX");
        RazorAttributeNode? focalYAttr = FindWebAttr(el, "FocalY");
        RazorAttributeNode? zoomAttr = FindWebAttr(el, "Zoom");
        bool hasCropArgs = _webCapabilities.HasImageFocalZoomApi &&
            (focalXAttr is not null || focalYAttr is not null || zoomAttr is not null);

        AppendWebIndent(inner);
        _webBody.Append("b.Image(selfId.Value, ").Append(keyArg).Append(", ").Append(classArg)
            .Append(", ").Append(srcArg).Append(", ").Append(altArg)
            .Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture));
        if (hasCropArgs)
        {
            _webBody.Append(", ").Append(BuildWebFloatArg(focalXAttr, "0.5f"))
                .Append(", ").Append(BuildWebFloatArg(focalYAttr, "0.5f"))
                .Append(", ").Append(BuildWebFloatArg(zoomAttr, "1f"));
        }

        _webBody.AppendLine(");");

        if (needsBlock)
        {
            AppendWebIndent(indent);
            _webBody.AppendLine("}");
        }
    }

    private static string BuildWebFloatArg(RazorAttributeNode? attr, string defaultLiteral)
    {
        if (attr is null)
        {
            return defaultLiteral;
        }

        if (attr.ValueKind == RazorAttributeValueKind.Expression)
        {
            return "(float)(" + attr.Value + ")";
        }

        if (float.TryParse(attr.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed))
        {
            return parsed.ToString("R", CultureInfo.InvariantCulture) + "f";
        }

        return defaultLiteral;
    }

    private void EmitWebSvgImage(RazorElementNode el, int indent) => EmitWebImage(el, indent);

    private static RazorAttributeNode? FindWebAttr(RazorElementNode el, string name)
    {
        for (int i = 0; i < el.Attributes.Length; i++)
        {
            if (string.Equals(el.Attributes[i].Name, name, StringComparison.Ordinal))
            {
                return el.Attributes[i];
            }
        }

        return null;
    }

    private static string BuildWebImageAltArg(RazorElementNode el)
    {
        RazorAttributeNode? attr = FindWebAttr(el, "Alt") ?? FindWebAttr(el, "AriaLabel");
        if (attr is null)
        {
            return "null";
        }

        return attr.ValueKind == RazorAttributeValueKind.Expression
            ? attr.Value
            : "\"" + EscapeCSharpString(attr.Value) + "\"";
    }

    private string ResolveWebStaticAssetLiteral(string rawValue)
    {
        string raw = rawValue.Trim();
        if (raw.Length == 0 || HasUnsafeStaticAssetUrl(raw))
        {
            return string.Empty;
        }

        if (raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            raw.StartsWith("/", StringComparison.Ordinal) ||
            raw.StartsWith("./", StringComparison.Ordinal) ||
            raw.StartsWith("_content/", StringComparison.OrdinalIgnoreCase))
        {
            return raw;
        }

        if (raw.StartsWith("asset://", StringComparison.OrdinalIgnoreCase))
        {
            string normalized = NormalizeAssetPath(raw.Substring("asset://".Length));
            if (_assetPackages.TryResolveAssetPackageAndPath(normalized, _webDefaultPackageId, out string? pkgId, out string? logical))
            {
                return $"_content/{pkgId}/{logical}";
            }

            return raw;
        }

        string candidate = NormalizeAssetPath(raw);
        if (_assetPackages.TryResolveAssetPackageAndPath(candidate, _webDefaultPackageId, out string? localPkg, out string? localLogical))
        {
            return $"_content/{localPkg}/{localLogical}";
        }

        return raw;
    }

    private static bool HasUnsafeStaticAssetUrl(string raw)
    {
        if (raw.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase) ||
            raw.StartsWith("vbscript:", StringComparison.OrdinalIgnoreCase) ||
            (raw.StartsWith("data:", StringComparison.OrdinalIgnoreCase) &&
             !raw.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            if (char.IsControl(c) || c == '"' || c == '\'' || c == '<' || c == '>')
            {
                return true;
            }
        }

        int pos = 0;
        while (pos < raw.Length)
        {
            int start = pos;
            while (pos < raw.Length && raw[pos] != '/' && raw[pos] != '\\')
            {
                pos++;
            }

            if (pos - start == 2 && raw[start] == '.' && raw[start + 1] == '.')
            {
                return true;
            }

            pos++;
        }

        return false;
    }

    private void EmitWebCanvas(RazorElementNode el, int indent)
    {
        WebElementRecord? rec = null;
        _webElementRecords?.TryGetValue(el, out rec);
        uint baseKey = rec is not null && rec.BaseKey != 0u ? rec.BaseKey : ++_webSyntheticKeyCounter;
        ushort eventSlotId = rec?.EventSlotId ?? 0;
        string keyExpr = BuildWebStableKeyExpression(baseKey, FindWebAttrValue(el, "@key"));
        string classArg = BuildWebClassArg(el, basePrefix: "ravia-canvas");

        AppendWebIndent(indent);
        _webBody.Append("b.OpenElement(global::Ravia.Web.WebNodeKind.Canvas, selfId.Value, ").Append(keyExpr)
            .Append(", ").Append(classArg).Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture)).AppendLine(");");
        EmitWebNodeList(el.Children, indent);
        AppendWebIndent(indent);
        _webBody.AppendLine("b.CloseElement();");
    }

    private void EmitWebLayoutBox(RazorElementNode el, int indent)
    {
        WebElementRecord? rec = null;
        _webElementRecords?.TryGetValue(el, out rec);
        uint baseKey = rec is not null && rec.BaseKey != 0u ? rec.BaseKey : ++_webSyntheticKeyCounter;
        ushort eventSlotId = rec?.EventSlotId ?? 0;
        string keyExpr = BuildWebStableKeyExpression(baseKey, FindWebAttrValue(el, "@key"));
        string classArg = BuildWebClassArg(el, basePrefix: null);
        string contextIdent = FindWebAttrValue(el, "Context")?.Trim() ?? "bounds";

        AppendWebIndent(indent);
        _webBody.AppendLine("{");
        int inner = indent + 4;
        AppendWebIndent(inner);
        _webBody.Append("global::Ravia.LayoutBox ").Append(contextIdent).AppendLine(" = b.ViewportBox;");
        AppendWebIndent(inner);
        _webBody.Append("b.OpenElement(global::Ravia.Web.WebNodeKind.Box, selfId.Value, ").Append(keyExpr)
            .Append(", ").Append(classArg).Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture)).AppendLine(");");
        EmitWebNodeList(el.Children, inner);
        AppendWebIndent(inner);
        _webBody.AppendLine("b.CloseElement();");
        AppendWebIndent(indent);
        _webBody.AppendLine("}");
    }

    private void EmitWebPassthroughContainer(RazorElementNode el, int indent)
    {
        WebElementRecord? rec = null;
        _webElementRecords?.TryGetValue(el, out rec);
        uint baseKey = rec is not null && rec.BaseKey != 0u ? rec.BaseKey : ++_webSyntheticKeyCounter;
        ushort eventSlotId = rec?.EventSlotId ?? 0;
        string keyExpr = BuildWebStableKeyExpression(baseKey, FindWebAttrValue(el, "@key"));
        string classArg = BuildWebClassArg(el, basePrefix: null);

        AppendWebIndent(indent);
        _webBody.Append("b.OpenElement(global::Ravia.Web.WebNodeKind.Box, selfId.Value, ").Append(keyExpr)
            .Append(", ").Append(classArg).Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture)).AppendLine(");");
        EmitWebNodeList(el.Children, indent);
        AppendWebIndent(indent);
        _webBody.AppendLine("b.CloseElement();");
    }

    private void EmitWebEventBindingsIfNeeded(WebElementRecord? rec, string keyArg, int indent)
    {
        if (rec is null || rec.EventSlotId == 0 || rec.BoundEvents is null || rec.BoundEvents.Count == 0)
        {
            return;
        }

        string slotStr = rec.EventSlotId.ToString(CultureInfo.InvariantCulture);
        for (int i = 0; i < rec.BoundEvents.Count; i++)
        {
            BoundEvent ev = rec.BoundEvents[i];
            if (ev.IsKeyedLambda && ev.KeyedArgExpr is not null && ev.KeyedThunkName is not null)
            {
                AppendWebIndent(indent);
                _webBody.Append("b.BindKeyedEvent(selfId, ").Append(keyArg).Append(", ").Append(slotStr)
                    .Append(", global::Ravia.UiEventKind.").Append(ev.EventKind)
                    .Append(", ").Append(ev.KeyedArgExpr).Append(", ").Append(ev.KeyedThunkName).AppendLine(");");
            }
            else if (!string.IsNullOrEmpty(ev.HandlerName) && IsContextCommandHandler(ev.HandlerName))
            {
                AppendWebIndent(indent);
                _webBody.Append("b.BindContextCommand(selfId, ").Append(keyArg).Append(", ").Append(slotStr)
                    .Append(", global::Ravia.UiEventKind.").Append(ev.EventKind)
                    .Append(", ").Append(ev.HandlerName).AppendLine(");");
            }
        }
    }

    private static string BuildWebInteractionFlagsExpr(bool isButton, List<BoundEvent>? boundEvents)
    {
        bool clickable = isButton;
        bool hoverable = isButton;
        bool focusable = isButton;
        bool keyInput = false;

        if (boundEvents is not null)
        {
            for (int i = 0; i < boundEvents.Count; i++)
            {
                switch (boundEvents[i].EventKind)
                {
                    case "Click":
                    case "PointerDown":
                    case "PointerUp":
                        clickable = true;
                        break;
                    case "PointerEnter":
                    case "PointerLeave":
                        hoverable = true;
                        break;
                    case "Focus":
                    case "Blur":
                        focusable = true;
                        break;
                    case "Input":
                    case "Change":
                    case "Submit":
                    case "KeyDown":
                        focusable = true;
                        keyInput = true;
                        break;
                }
            }
        }

        var parts = new List<string>(4);
        if (clickable) parts.Add("global::Ravia.InteractionFlags.Clickable");
        if (hoverable) parts.Add("global::Ravia.InteractionFlags.Hoverable");
        if (focusable) parts.Add("global::Ravia.InteractionFlags.Focusable");
        if (keyInput) parts.Add("global::Ravia.InteractionFlags.KeyInput");
        return parts.Count == 0 ? "global::Ravia.InteractionFlags.None" : string.Join(" | ", parts);
    }

    private static string BuildWebClassArg(RazorElementNode el, string? basePrefix)
    {
        string? rawClass = null;
        bool isExpression = false;
        for (int i = 0; i < el.Attributes.Length; i++)
        {
            if (string.Equals(el.Attributes[i].Name, "Class", StringComparison.Ordinal))
            {
                rawClass = el.Attributes[i].Value;
                isExpression = el.Attributes[i].ValueKind == RazorAttributeValueKind.Expression;
                break;
            }
        }

        if (string.IsNullOrWhiteSpace(rawClass))
        {
            return string.IsNullOrEmpty(basePrefix)
                ? "\"\"u8"
                : "\"" + EscapeCSharpString(basePrefix!) + "\"u8";
        }

        if (!isExpression && rawClass!.IndexOf("@(", StringComparison.Ordinal) < 0)
        {
            string combined = string.IsNullOrEmpty(basePrefix)
                ? rawClass.Trim()
                : basePrefix + " " + rawClass.Trim();
            return "\"" + EscapeCSharpString(combined) + "\"u8";
        }

        if (isExpression)
        {
            return string.IsNullOrEmpty(basePrefix)
                ? $"$\"{{({rawClass})}}\""
                : $"$\"{EscapeInterpolatedLiteral(basePrefix!)} {{({rawClass})}}\"";
        }

        // Mixed literal + @(expr) class string: emit compile-time string interpolation.
        var sb = new StringBuilder(rawClass!.Length + 32);
        sb.Append("$\"");
        if (!string.IsNullOrEmpty(basePrefix))
        {
            sb.Append(EscapeInterpolatedLiteral(basePrefix!)).Append(' ');
        }

        int pos = 0;
        while (pos < rawClass.Length)
        {
            int idx = rawClass.IndexOf("@(", pos, StringComparison.Ordinal);
            if (idx < 0)
            {
                sb.Append(EscapeInterpolatedLiteral(rawClass.Substring(pos)));
                break;
            }

            if (idx > pos)
            {
                sb.Append(EscapeInterpolatedLiteral(rawClass.Substring(pos, idx - pos)));
            }

            int depth = 1;
            int cursor = idx + 2;
            while (cursor < rawClass.Length && depth > 0)
            {
                char c = rawClass[cursor];
                if (c == '(') depth++;
                else if (c == ')') depth--;
                cursor++;
            }

            string innerExpr = rawClass.Substring(idx + 2, cursor - idx - 3);
            sb.Append("{(").Append(innerExpr).Append(")}");
            pos = cursor;
        }

        sb.Append('"');
        return sb.ToString();
    }

    private static string? FindWebAttrValue(RazorElementNode el, string name)
    {
        for (int i = 0; i < el.Attributes.Length; i++)
        {
            if (string.Equals(el.Attributes[i].Name, name, StringComparison.Ordinal))
            {
                return el.Attributes[i].Value;
            }
        }

        return null;
    }

    private static string BuildWebOptionalStringArg(RazorElementNode el, string name)
    {
        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, name, StringComparison.Ordinal))
            {
                return attr.ValueKind == RazorAttributeValueKind.Expression
                    ? attr.Value
                    : "\"" + EscapeCSharpString(attr.Value) + "\"";
            }
        }

        return "null";
    }

    private static string BuildWebBoolAttrExpr(RazorElementNode el, string name, string defaultExpr)
    {
        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, name, StringComparison.Ordinal))
            {
                if (attr.ValueKind == RazorAttributeValueKind.Expression)
                {
                    return attr.Value;
                }

                return string.Equals(attr.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase)
                    ? "true"
                    : "false";
            }
        }

        return defaultExpr;
    }
}
