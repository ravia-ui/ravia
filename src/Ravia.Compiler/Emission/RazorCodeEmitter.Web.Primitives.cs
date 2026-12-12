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
        string keyExpr = BuildWebStableKeyExpression(baseKey, FindWebAttrValue(el, "@key"));
        string classArg = BuildWebClassArg(el, basePrefix: "ravia-icon");
        string iconExpr = "global::Ravia.RaviaIcon.None";

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "Name", StringComparison.Ordinal))
            {
                if (attr.ValueKind == RazorAttributeValueKind.Expression)
                {
                    iconExpr = attr.Value;
                }
                else
                {
                    string rawIcon = attr.Value.Trim();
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
        }

        AppendWebIndent(indent);
        _webBody.Append("b.Icon(selfId.Value, ").Append(keyExpr).Append(", ").Append(classArg)
            .Append(", ").Append(iconExpr).AppendLine(");");
    }

    private void EmitWebImage(RazorElementNode el, int indent)
    {
        WebElementRecord? rec = null;
        _webElementRecords?.TryGetValue(el, out rec);
        uint baseKey = rec is not null && rec.BaseKey != 0u ? rec.BaseKey : ++_webSyntheticKeyCounter;
        ushort eventSlotId = rec?.EventSlotId ?? 0;
        string keyExpr = BuildWebStableKeyExpression(baseKey, FindWebAttrValue(el, "@key"));
        string classArg = BuildWebClassArg(el, basePrefix: null);
        string srcArg = BuildWebOptionalStringArg(el, "Source");
        string altArg = BuildWebOptionalStringArg(el, "AriaLabel");

        AppendWebIndent(indent);
        _webBody.Append("b.Image(selfId.Value, ").Append(keyExpr).Append(", ").Append(classArg)
            .Append(", ").Append(srcArg).Append(", ").Append(altArg)
            .Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture)).AppendLine(");");
    }

    private void EmitWebSvgImage(RazorElementNode el, int indent) => EmitWebImage(el, indent);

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
