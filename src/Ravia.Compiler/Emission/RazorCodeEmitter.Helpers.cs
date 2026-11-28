using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private static readonly Dictionary<string, string> EventAttributeToKind = new(StringComparer.Ordinal)
    {
        ["OnClick"] = "Click",
        ["OnPointerEnter"] = "PointerEnter",
        ["OnPointerLeave"] = "PointerLeave",
        ["OnPointerDown"] = "PointerDown",
        ["OnPointerUp"] = "PointerUp",
        ["OnFocus"] = "Focus",
        ["OnBlur"] = "Blur",
        ["OnKeyDown"] = "KeyDown",
        ["OnScroll"] = "Scroll",
    };

    private string BuildStableKeyExpression(uint baseKey, string? explicitKeyExpr)
    {
        string expr = baseKey.ToString(CultureInfo.InvariantCulture) + "u";
        int scopeLimit = _keyScopes.Count;
        // Explicit @key supersedes only its immediately enclosing unkeyed loop frame while preserving outer scopes.
        if (explicitKeyExpr is not null && scopeLimit > 0 && !_keyScopes[scopeLimit - 1].IsExplicitKey)
        {
            scopeLimit--;
        }

        for (int i = 0; i < scopeLimit; i++)
        {
            expr = $"global::Ravia.RaviaKeys.Combine({expr}, {_keyScopes[i].Expr})";
        }

        if (explicitKeyExpr is not null)
        {
            expr = $"global::Ravia.RaviaKeys.Combine({expr}, {explicitKeyExpr})";
        }

        return expr;
    }

    private KeyScopeFrame? PushExplicitKeyScope(string keyVar)
    {
        if (_keyScopes.Count > 0 && !_keyScopes[_keyScopes.Count - 1].IsExplicitKey)
        {
            KeyScopeFrame shadowed = _keyScopes[_keyScopes.Count - 1];
            _keyScopes[_keyScopes.Count - 1] = new KeyScopeFrame(isExplicitKey: true, keyVar);
            return shadowed;
        }

        _keyScopes.Add(new KeyScopeFrame(isExplicitKey: true, keyVar));
        return null;
    }

    private void PopExplicitKeyScope(KeyScopeFrame? shadowedLoop)
    {
        if (shadowedLoop.HasValue)
        {
            _keyScopes[_keyScopes.Count - 1] = shadowedLoop.Value;
        }
        else
        {
            _keyScopes.RemoveAt(_keyScopes.Count - 1);
        }
    }

    private static bool IsValidCSharpIdentifier(string ident)
    {
        if (ident.Length == 0 || !(char.IsLetter(ident[0]) || ident[0] == '_'))
        {
            return false;
        }

        for (int i = 1; i < ident.Length; i++)
        {
            if (!(char.IsLetterOrDigit(ident[i]) || ident[i] == '_'))
            {
                return false;
            }
        }

        return true;
    }

    private static string ComputeInteractionFlagsExpr(
        bool isButton,
        List<BoundEvent> boundEvents,
        ParsedClassAttribute parsedClass)
    {
        bool clickable = isButton;
        bool hoverable = isButton || parsedClass.HasAnyHoverOrActive;
        bool focusable = isButton || parsedClass.HasAnyFocus;
        bool keyInput = false;
        bool scrollable = false;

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
                case "KeyDown":
                    focusable = true;
                    keyInput = true;
                    break;
                case "Scroll":
                    scrollable = true;
                    break;
            }
        }

        var parts = new List<string>(5);
        if (clickable) parts.Add("global::Ravia.InteractionFlags.Clickable");
        if (hoverable) parts.Add("global::Ravia.InteractionFlags.Hoverable");
        if (focusable) parts.Add("global::Ravia.InteractionFlags.Focusable");
        if (scrollable) parts.Add("global::Ravia.InteractionFlags.Scrollable");
        if (keyInput) parts.Add("global::Ravia.InteractionFlags.KeyInput");

        return parts.Count == 0 ? "global::Ravia.InteractionFlags.None" : string.Join(" | ", parts);
    }

    private static bool TryParseEventHandler(string raw, out string handlerName, out bool passEvent)
    {
        handlerName = string.Empty;
        passEvent = false;

        string trimmed = raw.Trim();
        if (trimmed.Length == 0 || trimmed.IndexOf("=>", StringComparison.Ordinal) >= 0)
        {
            return false;
        }

        if (trimmed.EndsWith("(e)", StringComparison.Ordinal))
        {
            passEvent = true;
            trimmed = trimmed.Substring(0, trimmed.Length - 3).Trim();
        }
        else if (trimmed.IndexOf('(') >= 0 || trimmed.IndexOf(')') >= 0)
        {
            return false;
        }

        if (!IsValidMethodPath(trimmed))
        {
            return false;
        }

        handlerName = trimmed;
        return true;
    }

    private static bool IsValidMethodPath(string path)
    {
        if (path.Length == 0)
        {
            return false;
        }

        string[] segments = path.Split('.');
        for (int i = 0; i < segments.Length; i++)
        {
            string seg = segments[i];
            if (seg.Length == 0 || !(char.IsLetter(seg[0]) || seg[0] == '_'))
            {
                return false;
            }

            for (int j = 1; j < seg.Length; j++)
            {
                if (!(char.IsLetterOrDigit(seg[j]) || seg[j] == '_'))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool HasInlineTextChildren(EquatableArray<RazorNode> children)
    {
        if (children.IsEmpty)
        {
            return false;
        }

        for (int i = 0; i < children.Length; i++)
        {
            if (children[i] is not (RazorTextNode or RazorExpressionNode))
            {
                return false;
            }
        }

        return true;
    }

    private static string EscapeCSharpString(string value)
    {
        var sb = new StringBuilder(value.Length + 4);
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\0': sb.Append("\\0"); break;
                case '\r': sb.Append("\\r"); break;
                case '\n': sb.Append("\\n"); break;
                case '\t': sb.Append("\\t"); break;
                case '\u0085': sb.Append("\\u0085"); break;
                case '\u2028': sb.Append("\\u2028"); break;
                case '\u2029': sb.Append("\\u2029"); break;
                default: sb.Append(c); break;
            }
        }

        return sb.ToString();
    }

    private static string EscapeInterpolatedLiteral(string value)
    {
        var sb = new StringBuilder(value.Length + 4);
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\0': sb.Append("\\0"); break;
                case '{': sb.Append("{{"); break;
                case '}': sb.Append("}}"); break;
                case '\r': sb.Append("\\r"); break;
                case '\n': sb.Append("\\n"); break;
                case '\t': sb.Append("\\t"); break;
                case '\u0085': sb.Append("\\u0085"); break;
                case '\u2028': sb.Append("\\u2028"); break;
                case '\u2029': sb.Append("\\u2029"); break;
                default: sb.Append(c); break;
            }
        }

        return sb.ToString();
    }

    private static string EscapeLineDirectivePath(string path) =>
        path.Replace("\r", string.Empty).Replace("\n", string.Empty).Replace("\"", string.Empty);

    private void AppendIndent(int spaces) => _renderBody.Append(' ', spaces);

    private readonly struct KeyScopeFrame
    {
        public readonly bool IsExplicitKey;
        public readonly string Expr;

        public KeyScopeFrame(bool isExplicitKey, string expr)
        {
            IsExplicitKey = isExplicitKey;
            Expr = expr;
        }
    }

    private readonly struct BoundEvent
    {
        public readonly string EventKind;
        public readonly string HandlerName;
        public readonly bool PassEvent;

        public BoundEvent(string eventKind, string handlerName, bool passEvent)
        {
            EventKind = eventKind;
            HandlerName = handlerName;
            PassEvent = passEvent;
        }
    }

    private readonly struct EventDispatchCase
    {
        public readonly ushort SlotId;
        public readonly string EventKind;
        public readonly string HandlerName;
        public readonly bool PassEvent;

        public EventDispatchCase(ushort slotId, string eventKind, string handlerName, bool passEvent)
        {
            SlotId = slotId;
            EventKind = eventKind;
            HandlerName = handlerName;
            PassEvent = passEvent;
        }
    }
}
