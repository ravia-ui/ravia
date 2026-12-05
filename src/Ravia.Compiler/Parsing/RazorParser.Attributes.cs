namespace Ravia.Compiler.Parsing;

internal sealed partial class RazorParser
{
    private void ParseElementAttributes(
        string tagName,
        List<RazorAttributeNode> attributes,
        out bool selfClosing,
        out bool closedOpenTag)
    {
        var seenAttrs = new HashSet<string>(StringComparer.Ordinal);
        selfClosing = false;
        closedOpenTag = false;

        while (!_lexer.IsEnd)
        {
            SkipWhitespaceAndRazorComments();
            if (_lexer.IsEnd)
            {
                break;
            }

            if (_lexer.StartsWith("/>"))
            {
                _lexer.Advance();
                _lexer.Advance();
                selfClosing = true;
                closedOpenTag = true;
                break;
            }

            if (_lexer.Peek() == '>')
            {
                _lexer.Advance();
                closedOpenTag = true;
                break;
            }

            int attrStart = _lexer.Position;
            int attrLine = _lexer.Line;
            int attrCol = _lexer.Column;

            bool isAtAttr = false;
            if (_lexer.Peek() == '@')
            {
                isAtAttr = true;
                _lexer.Advance();
            }

            string attrName = _lexer.ReadAttributeName();
            if (attrName.Length == 0)
            {
                AddDiag("RAV003", _lexer.CreateSpan(attrStart, attrLine, attrCol), $"Unexpected character '{_lexer.Peek()}' inside '<{tagName}>' tag.");
                _lexer.Advance();
                continue;
            }

            if (isAtAttr)
            {
                attrName = "@" + attrName;
            }

            _lexer.SkipWhitespace();
            if (_lexer.Peek() != '=')
            {
                AddDiag("RAV004", _lexer.CreateSpan(attrStart, attrLine, attrCol), $"Attribute '{attrName}' on '<{tagName}>' must specify a quoted value.");
                continue;
            }

            _lexer.Advance(); // '='
            _lexer.SkipWhitespace();

            int quotePos = _lexer.Position;
            int quoteLine = _lexer.Line;
            int quoteCol = _lexer.Column;
            bool isKeyAttr = string.Equals(attrName, "@key", StringComparison.Ordinal);
            bool isClassAttr = string.Equals(attrName, "Class", StringComparison.Ordinal);
            bool isBindValueAttr = IsBindTargetAttribute(attrName);
            bool isEventAttr = IsBuiltInElementTag(tagName) && IsEventAttributeName(attrName);
            bool isExprAttr = isBindValueAttr || isEventAttr;

            if (!_lexer.TryReadQuotedAttributeValue(
                out string rawValue,
                isKeyAttribute: isKeyAttr,
                isClassAttribute: isClassAttr,
                isExpressionAttribute: isExprAttr))
            {
                AddDiag("RAV004", _lexer.CreateSpan(attrStart, attrLine, attrCol), $"Attribute '{attrName}' on '<{tagName}>' must be enclosed in quotes.");
                while (!_lexer.IsEnd && !char.IsWhiteSpace(_lexer.Peek()) && _lexer.Peek() != '>' && _lexer.Peek() != '/')
                {
                    _lexer.Advance();
                }

                continue;
            }

            SourceSpan attrSpan = _lexer.CreateSpan(attrStart, attrLine, attrCol);
            if (!seenAttrs.Add(attrName))
            {
                AddDiag("RAV004", attrSpan, $"Duplicate attribute '{attrName}' on '<{tagName}>'.");
                continue;
            }

            if (isClassAttr)
            {
                SourceSpan valSpan = new SourceSpan(quotePos + 1, rawValue.Length, quoteLine, quoteCol + 1);
                attributes.Add(new RazorAttributeNode(attrName, RazorAttributeValueKind.Literal, rawValue, attrSpan, valSpan));
            }
            else if (isKeyAttr)
            {
                string keyExpr = StripLeadingAtExpression(rawValue);
                if (keyExpr.Length == 0)
                {
                    AddDiag("RAV004", attrSpan, "'@key' attribute requires a non-empty C# expression.");
                }
                else
                {
                    CheckForbiddenJsInterop(keyExpr, attrSpan);
                    SourceSpan valSpan = ComputeAttributeValueSpan(quotePos, quoteLine, quoteCol, rawValue, keyExpr, stripAt: true);
                    attributes.Add(new RazorAttributeNode(attrName, RazorAttributeValueKind.Expression, keyExpr, attrSpan, valSpan));
                }
            }
            else if (isBindValueAttr)
            {
                string bindExpr = StripLeadingAtExpression(rawValue);
                if (bindExpr.Length == 0)
                {
                    AddDiag("RAV027", attrSpan, attrName, tagName);
                }
                else
                {
                    CheckForbiddenJsInterop(bindExpr, attrSpan);
                    SourceSpan valSpan = ComputeAttributeValueSpan(quotePos, quoteLine, quoteCol, rawValue, bindExpr, stripAt: true);
                    attributes.Add(new RazorAttributeNode(attrName, RazorAttributeValueKind.Expression, bindExpr, attrSpan, valSpan));
                }
            }
            else if (rawValue.StartsWith("@", StringComparison.Ordinal) && !rawValue.StartsWith("@@", StringComparison.Ordinal))
            {
                string expr = StripLeadingAtExpression(rawValue);
                if (expr.Length == 0)
                {
                    AddDiag("RAV004", attrSpan, $"Attribute '{attrName}' on '<{tagName}>' requires a non-empty C# expression after '@'.");
                }
                else
                {
                    CheckForbiddenJsInterop(expr, attrSpan);
                    SourceSpan valSpan = ComputeAttributeValueSpan(quotePos, quoteLine, quoteCol, rawValue, expr, stripAt: true);
                    attributes.Add(new RazorAttributeNode(attrName, RazorAttributeValueKind.Expression, expr, attrSpan, valSpan));
                }
            }
            else if (isEventAttr)
            {
                CheckForbiddenJsInterop(rawValue, attrSpan);
                SourceSpan valSpan = new SourceSpan(quotePos + 1, rawValue.Length, quoteLine, quoteCol + 1);
                attributes.Add(new RazorAttributeNode(attrName, RazorAttributeValueKind.Literal, rawValue, attrSpan, valSpan));
            }
            else
            {
                string unescaped = ProcessLiteralAttributeValue(rawValue, attrName, tagName, attrSpan);
                SourceSpan valSpan = new SourceSpan(quotePos + 1, rawValue.Length, quoteLine, quoteCol + 1);
                attributes.Add(new RazorAttributeNode(attrName, RazorAttributeValueKind.Literal, unescaped, attrSpan, valSpan));
            }
        }
    }

    internal static bool IsBindTargetAttribute(string attrName) =>
        attrName.StartsWith("@bind-", StringComparison.Ordinal) &&
        attrName.IndexOf(':') < 0;

    private static readonly HashSet<string> BuiltInEventAttributes = new(StringComparer.Ordinal)
    {
        "OnClick",
        "OnPointerEnter",
        "OnPointerLeave",
        "OnPointerDown",
        "OnPointerMove",
        "OnPointerUp",
        "OnFocus",
        "OnBlur",
        "OnKeyDown",
        "OnKeyUp",
        "OnPinchStart",
        "OnPinchUpdate",
        "OnPinchEnd",
        "OnPanStart",
        "OnPanUpdate",
        "OnPanEnd",
        "OnDoubleTap",
        "OnLongPress",
        "OnPaint",
        "OnDragStart",
        "OnDragEnd",
        "CanAccept",
        "OnDragEnter",
        "OnDragOver",
        "OnDragLeave",
        "OnDrop",
        "OnScroll",
        "OnRefresh",
        "OnEndReached",
        "OnInput",
        "OnChange",
        "OnSubmit",
        "OnClose",
        "OnLoad",
        "OnError",
        "OnStateChanged",
        "OnTimeUpdated",
        "OnEnded",
    };

    private static readonly HashSet<string> BuiltInElementTags = new(StringComparer.Ordinal)
    {
        "Row",
        "Col",
        "Box",
        "Text",
        "Button",
        "ScrollView",
        "Virtualize",
        "TextInput",
        "TextArea",
        "Icon",
        "Popover",
        "Tooltip",
        "Image",
        "SvgImage",
        "GpuViewport",
        "VideoSurface",
        "NativeHost",
        "CascadingValue",
        "LayoutBox",
        "Canvas",
        "Draggable",
        "DropTarget",
        "Feedback",
        "ShortcutScope",
        "MapView",
        "MapMarker",
    };

    private static bool IsBuiltInElementTag(string tagName) =>
        BuiltInElementTags.Contains(tagName);

    private static bool IsEventAttributeName(string attrName) =>
        BuiltInEventAttributes.Contains(attrName);
}
