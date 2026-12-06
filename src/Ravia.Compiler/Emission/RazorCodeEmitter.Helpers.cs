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
        ["OnContextMenu"] = "ContextMenu",
        ["OnPointerEnter"] = "PointerEnter",
        ["OnPointerLeave"] = "PointerLeave",
        ["OnPointerDown"] = "PointerDown",
        ["OnPointerMove"] = "PointerMove",
        ["OnPointerUp"] = "PointerUp",
        ["OnFocus"] = "Focus",
        ["OnBlur"] = "Blur",
        ["OnKeyDown"] = "KeyDown",
        ["OnScroll"] = "Scroll",
        ["OnRefresh"] = "ScrollRefresh",
        ["OnEndReached"] = "ScrollEndReached",
        ["OnInput"] = "Input",
        ["OnChange"] = "Change",
        ["OnSubmit"] = "Submit",
        ["OnClose"] = "Close",
        ["OnLoad"] = "ImageLoad",
        ["OnError"] = "ImageError",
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

    private static bool HasDirectTooltipChild(EquatableArray<RazorNode> children)
    {
        for (int i = 0; i < children.Length; i++)
        {
            switch (children[i])
            {
                case RazorElementNode childEl:
                    if (string.Equals(childEl.TagName, "Tooltip", StringComparison.Ordinal))
                    {
                        return true;
                    }

                    break;

                case RazorIfNode ifNode:
                    for (int b = 0; b < ifNode.Branches.Length; b++)
                    {
                        if (HasDirectTooltipChild(ifNode.Branches[b].Body))
                        {
                            return true;
                        }
                    }

                    if (!ifNode.ElseBody.IsEmpty && HasDirectTooltipChild(ifNode.ElseBody))
                    {
                        return true;
                    }

                    break;

                case RazorSwitchNode switchNode:
                    for (int s = 0; s < switchNode.Sections.Length; s++)
                    {
                        if (HasDirectTooltipChild(switchNode.Sections[s].Body))
                        {
                            return true;
                        }
                    }

                    break;

                case RazorForEachNode forEachNode:
                    if (HasDirectTooltipChild(forEachNode.Body))
                    {
                        return true;
                    }

                    break;

                case RazorForNode forNode:
                    if (HasDirectTooltipChild(forNode.Body))
                    {
                        return true;
                    }

                    break;
            }
        }

        return false;
    }

    private static string ComputeInteractionFlagsExpr(
        bool isButton,
        List<BoundEvent> boundEvents,
        ParsedClassAttribute parsedClass,
        bool forceHoverable = false,
        bool forceScrollable = false,
        bool forceTextInput = false)
    {
        bool clickable = isButton || forceTextInput;
        bool hoverable = isButton || forceHoverable || forceTextInput || parsedClass.HasAnyHoverOrActive;
        bool focusable = isButton || forceTextInput || parsedClass.HasAnyFocus;
        bool keyInput = forceTextInput;
        bool scrollable = forceScrollable;
        bool pointerCapture = forceTextInput;
        bool pointerMove = false;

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
                case "PointerMove":
                    hoverable = true;
                    pointerCapture = true;
                    pointerMove = true;
                    break;
                case "Focus":
                case "Blur":
                    focusable = true;
                    break;
                case "KeyDown":
                case "KeyUp":
                case "Input":
                case "Change":
                case "Submit":
                    focusable = true;
                    keyInput = true;
                    break;
                case "Scroll":
                case "Wheel":
                    scrollable = true;
                    break;
            }
        }

        var parts = new List<string>(7);
        if (clickable) parts.Add("global::Ravia.InteractionFlags.Clickable");
        if (hoverable) parts.Add("global::Ravia.InteractionFlags.Hoverable");
        if (focusable) parts.Add("global::Ravia.InteractionFlags.Focusable");
        if (scrollable) parts.Add("global::Ravia.InteractionFlags.Scrollable");
        if (keyInput) parts.Add("global::Ravia.InteractionFlags.KeyInput");
        if (pointerCapture) parts.Add("global::Ravia.InteractionFlags.PointerCapture");
        if (pointerMove) parts.Add("global::Ravia.InteractionFlags.PointerMove");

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

    private void EmitBareTextRun(EquatableArray<RazorNode> nodes, int start, int length, int indent)
    {
        var run = new List<RazorNode>(length);
        for (int i = 0; i < length; i++)
        {
            run.Add(nodes[start + i]);
        }

        string styleArg = ResolveInheritedTextStyleArg();
        uint textKey = ++_keyCounter;
        string textKeyExpr = BuildStableKeyExpression(textKey, explicitKeyExpr: null);
        string? extVar = null;
        if (HasInheritedNodeExt)
        {
            int extStyleId = _styleCounter++;
            extVar = EmitResolvedNodeExtLocal(
                extStyleId,
                new ParsedClassAttribute(new CompiledStyleSpec()),
                dynamicStyleExpr: null,
                keyArg: textKeyExpr,
                indent,
                varSuffix: "_BareExt");
        }

        EmitTextCall(styleArg, EquatableArray<RazorNode>.FromList(run), textKeyExpr, "global::Ravia.InteractionFlags.None", 0, indent, extVar: extVar);
    }

    private void SeedInheritedStaticTextDefaults(ParsedClassAttribute parsedClass, bool seedAllUnsetBase)
    {
        if (_textStyleScopes.Count == 0)
        {
            return;
        }

        TextStyleScopeFrame parent = _textStyleScopes[_textStyleScopes.Count - 1];
        if ((seedAllUnsetBase || parsedClass.HasDynamicFontSize) && parent.DynamicFontSizeVar is null && parent.StaticFontSize.HasValue)
        {
            parsedClass.Primary.Base.FontSize ??= parent.StaticFontSize;
            if (parsedClass.FalseBranch is not null)
            {
                parsedClass.FalseBranch.Base.FontSize ??= parent.StaticFontSize;
            }
        }

        if ((seedAllUnsetBase || parsedClass.HasDynamicFontWeight) && parent.DynamicFontWeightVar is null && parent.StaticFontWeight.HasValue)
        {
            parsedClass.Primary.Base.FontWeight ??= parent.StaticFontWeight;
            if (parsedClass.FalseBranch is not null)
            {
                parsedClass.FalseBranch.Base.FontWeight ??= parent.StaticFontWeight;
            }
        }

        if ((seedAllUnsetBase || parsedClass.HasDynamicLineHeight) && parent.DynamicLineHeightVar is null && parent.StaticLineHeight.HasValue)
        {
            parsedClass.Primary.Base.LineHeight ??= parent.StaticLineHeight;
            if (parsedClass.FalseBranch is not null)
            {
                parsedClass.FalseBranch.Base.LineHeight ??= parent.StaticLineHeight;
            }
        }

        if ((seedAllUnsetBase || parsedClass.HasDynamicTextColor) && parent.DynamicTextColorVar is null && parent.StaticTextColor.HasValue)
        {
            parsedClass.Primary.Base.TextColor ??= parent.StaticTextColor;
            if (parsedClass.FalseBranch is not null)
            {
                parsedClass.FalseBranch.Base.TextColor ??= parent.StaticTextColor;
            }
        }

        if ((seedAllUnsetBase || parsedClass.HasDynamicTextNoWrap) && parent.DynamicTextNoWrapVar is null && parent.StaticTextNoWrap.HasValue)
        {
            parsedClass.Primary.Base.TextNoWrap ??= parent.StaticTextNoWrap;
            if (parsedClass.FalseBranch is not null)
            {
                parsedClass.FalseBranch.Base.TextNoWrap ??= parent.StaticTextNoWrap;
            }
        }

        if ((seedAllUnsetBase || parsedClass.HasDynamicTextEllipsis) && parent.DynamicTextEllipsisVar is null && parent.StaticTextEllipsis.HasValue)
        {
            parsedClass.Primary.Base.TextEllipsis ??= parent.StaticTextEllipsis;
            if (parsedClass.FalseBranch is not null)
            {
                parsedClass.FalseBranch.Base.TextEllipsis ??= parent.StaticTextEllipsis;
            }
        }
    }

    private bool NeedsInheritedDynamicTextFallback(ParsedClassAttribute parsedClass)
    {
        if (_textStyleScopes.Count == 0)
        {
            return false;
        }

        TextStyleScopeFrame parent = _textStyleScopes[_textStyleScopes.Count - 1];
        bool conditional = parsedClass.IsConditional;
        return (parent.DynamicFontSizeVar is not null &&
                (!parsedClass.Primary.Base.FontSize.HasValue || (conditional && !parsedClass.FalseBranch!.Base.FontSize.HasValue))) ||
               (parent.DynamicFontWeightVar is not null &&
                (!parsedClass.Primary.Base.FontWeight.HasValue || (conditional && !parsedClass.FalseBranch!.Base.FontWeight.HasValue))) ||
               (parent.DynamicLineHeightVar is not null &&
                (!parsedClass.Primary.Base.LineHeight.HasValue || (conditional && !parsedClass.FalseBranch!.Base.LineHeight.HasValue))) ||
               (parent.DynamicTextColorVar is not null &&
                (!parsedClass.Primary.Base.TextColor.HasValue || (conditional && !parsedClass.FalseBranch!.Base.TextColor.HasValue))) ||
               (parent.DynamicTextNoWrapVar is not null &&
                (!parsedClass.Primary.Base.TextNoWrap.HasValue || (conditional && !parsedClass.FalseBranch!.Base.TextNoWrap.HasValue))) ||
               (parent.DynamicTextEllipsisVar is not null &&
                (!parsedClass.Primary.Base.TextEllipsis.HasValue || (conditional && !parsedClass.FalseBranch!.Base.TextEllipsis.HasValue)));
    }

    private void EmitInheritedDynamicTextFallbacks(
        ParsedClassAttribute parsedClass,
        string? condVar,
        string styleVar,
        int indent,
        bool applyToAllUnsetBase)
    {
        if (_textStyleScopes.Count == 0)
        {
            return;
        }

        TextStyleScopeFrame parent = _textStyleScopes[_textStyleScopes.Count - 1];
        EmitDynamicTextPropFallback(applyToAllUnsetBase || parsedClass.HasDynamicFontSize, parsedClass.Primary.Base.FontSize.HasValue, parsedClass.FalseBranch?.Base.FontSize.HasValue ?? false, parent.DynamicFontSizeVar, "FontSize", condVar, styleVar, indent);
        EmitDynamicTextPropFallback(applyToAllUnsetBase || parsedClass.HasDynamicFontWeight, parsedClass.Primary.Base.FontWeight.HasValue, parsedClass.FalseBranch?.Base.FontWeight.HasValue ?? false, parent.DynamicFontWeightVar, "FontWeight", condVar, styleVar, indent);
        EmitDynamicTextPropFallback(applyToAllUnsetBase || parsedClass.HasDynamicLineHeight, parsedClass.Primary.Base.LineHeight.HasValue, parsedClass.FalseBranch?.Base.LineHeight.HasValue ?? false, parent.DynamicLineHeightVar, "LineHeight", condVar, styleVar, indent);
        EmitDynamicTextPropFallback(applyToAllUnsetBase || parsedClass.HasDynamicTextColor, parsedClass.Primary.Base.TextColor.HasValue, parsedClass.FalseBranch?.Base.TextColor.HasValue ?? false, parent.DynamicTextColorVar, "TextColor", condVar, styleVar, indent);
        EmitDynamicTextFlagFallback(applyToAllUnsetBase || parsedClass.HasDynamicTextNoWrap, parsedClass.Primary.Base.TextNoWrap.HasValue, parsedClass.FalseBranch?.Base.TextNoWrap.HasValue ?? false, parent.DynamicTextNoWrapVar, "TextNoWrap", condVar, styleVar, indent);
        EmitDynamicTextFlagFallback(applyToAllUnsetBase || parsedClass.HasDynamicTextEllipsis, parsedClass.Primary.Base.TextEllipsis.HasValue, parsedClass.FalseBranch?.Base.TextEllipsis.HasValue ?? false, parent.DynamicTextEllipsisVar, "TextEllipsis", condVar, styleVar, indent);
    }

    private void EmitDynamicTextFlagFallback(
        bool propIsDynamicOnSelf,
        bool trueSetsBase,
        bool falseSetsBase,
        string? parentDynamicVar,
        string flagMemberName,
        string? condVar,
        string styleVar,
        int indent)
    {
        if (!propIsDynamicOnSelf || parentDynamicVar is null)
        {
            return;
        }

        string copyStmt =
            styleVar + ".Flags = (" + styleVar + ".Flags & ~global::Ravia.StyleFlags." + flagMemberName + ") | (" +
            parentDynamicVar + ".Flags & global::Ravia.StyleFlags." + flagMemberName + ");";

        if (condVar is null)
        {
            if (!trueSetsBase)
            {
                AppendIndent(indent);
                _renderBody.AppendLine(copyStmt);
            }

            return;
        }

        if (trueSetsBase && falseSetsBase)
        {
            return;
        }

        AppendIndent(indent);
        if (!trueSetsBase && !falseSetsBase)
        {
            _renderBody.AppendLine(copyStmt);
        }
        else if (!trueSetsBase)
        {
            _renderBody.Append("if (").Append(condVar).Append(") { ").Append(copyStmt).AppendLine(" }");
        }
        else
        {
            _renderBody.Append("if (!").Append(condVar).Append(") { ").Append(copyStmt).AppendLine(" }");
        }
    }

    private void EmitDynamicTextPropFallback(
        bool propIsDynamicOnSelf,
        bool trueSetsBase,
        bool falseSetsBase,
        string? parentDynamicVar,
        string propName,
        string? condVar,
        string styleVar,
        int indent)
    {
        if (!propIsDynamicOnSelf || parentDynamicVar is null)
        {
            return;
        }

        if (condVar is null)
        {
            if (!trueSetsBase)
            {
                AppendIndent(indent);
                _renderBody.Append(styleVar).Append('.').Append(propName).Append(" = ")
                    .Append(parentDynamicVar).Append('.').Append(propName).AppendLine(";");
            }

            return;
        }

        if (trueSetsBase && falseSetsBase)
        {
            return;
        }

        AppendIndent(indent);
        if (!trueSetsBase && !falseSetsBase)
        {
            _renderBody.Append(styleVar).Append('.').Append(propName).Append(" = ")
                .Append(parentDynamicVar).Append('.').Append(propName).AppendLine(";");
        }
        else if (!trueSetsBase)
        {
            _renderBody.Append("if (").Append(condVar).Append(") { ")
                .Append(styleVar).Append('.').Append(propName).Append(" = ")
                .Append(parentDynamicVar).Append('.').Append(propName).AppendLine("; }");
        }
        else
        {
            _renderBody.Append("if (!").Append(condVar).Append(") { ")
                .Append(styleVar).Append('.').Append(propName).Append(" = ")
                .Append(parentDynamicVar).Append('.').Append(propName).AppendLine("; }");
        }
    }

    private void EmitFullInheritedTextSeed(string styleVar, int indent)
    {
        if (_textStyleScopes.Count == 0)
        {
            return;
        }

        TextStyleScopeFrame parent = _textStyleScopes[_textStyleScopes.Count - 1];
        if (parent.DynamicFontSizeVar is not null)
        {
            AppendIndent(indent);
            _renderBody.Append(styleVar).Append(".FontSize = ").Append(parent.DynamicFontSizeVar).AppendLine(".FontSize;");
        }
        else if (parent.StaticFontSize.HasValue)
        {
            AppendIndent(indent);
            _renderBody.Append(styleVar).Append(".FontSize = ").Append(StyleCodeEmitter.FormatFloat(parent.StaticFontSize.Value)).AppendLine(";");
        }

        if (parent.DynamicFontWeightVar is not null)
        {
            AppendIndent(indent);
            _renderBody.Append(styleVar).Append(".FontWeight = ").Append(parent.DynamicFontWeightVar).AppendLine(".FontWeight;");
        }
        else if (parent.StaticFontWeight.HasValue)
        {
            AppendIndent(indent);
            _renderBody.Append(styleVar).Append(".FontWeight = ").Append(parent.StaticFontWeight.Value.ToString(CultureInfo.InvariantCulture)).AppendLine(";");
        }

        if (parent.DynamicLineHeightVar is not null)
        {
            AppendIndent(indent);
            _renderBody.Append(styleVar).Append(".LineHeight = ").Append(parent.DynamicLineHeightVar).AppendLine(".LineHeight;");
        }
        else if (parent.StaticLineHeight.HasValue)
        {
            AppendIndent(indent);
            _renderBody.Append(styleVar).Append(".LineHeight = ").Append(StyleCodeEmitter.FormatFloat(parent.StaticLineHeight.Value)).AppendLine(";");
        }

        if (parent.DynamicTextColorVar is not null)
        {
            AppendIndent(indent);
            _renderBody.Append(styleVar).Append(".TextColor = ").Append(parent.DynamicTextColorVar).AppendLine(".TextColor;");
        }
        else if (parent.StaticTextColor.HasValue)
        {
            AppendIndent(indent);
            _renderBody.Append(styleVar).Append(".TextColor = ");
            StyleCodeEmitter.AppendColorToken(_renderBody, parent.StaticTextColor.Value);
            _renderBody.AppendLine(";");
        }

        if (parent.DynamicTextNoWrapVar is not null)
        {
            AppendIndent(indent);
            _renderBody.Append(styleVar).Append(".Flags = (").Append(styleVar)
                .Append(".Flags & ~global::Ravia.StyleFlags.TextNoWrap) | (")
                .Append(parent.DynamicTextNoWrapVar).AppendLine(".Flags & global::Ravia.StyleFlags.TextNoWrap);");
        }
        else if (parent.StaticTextNoWrap == true)
        {
            AppendIndent(indent);
            _renderBody.Append(styleVar).AppendLine(".Flags |= global::Ravia.StyleFlags.TextNoWrap;");
        }

        if (parent.DynamicTextEllipsisVar is not null)
        {
            AppendIndent(indent);
            _renderBody.Append(styleVar).Append(".Flags = (").Append(styleVar)
                .Append(".Flags & ~global::Ravia.StyleFlags.TextEllipsis) | (")
                .Append(parent.DynamicTextEllipsisVar).AppendLine(".Flags & global::Ravia.StyleFlags.TextEllipsis);");
        }
        else if (parent.StaticTextEllipsis == true)
        {
            AppendIndent(indent);
            _renderBody.Append(styleVar).AppendLine(".Flags |= global::Ravia.StyleFlags.TextEllipsis;");
        }
    }

    private bool PushTextStyleScope(string stylePrefix, string styleVar, ParsedClassAttribute parsedClass, bool hasDynamicStyle = false)
    {
        if (!hasDynamicStyle &&
            !parsedClass.HasTextFontSize &&
            !parsedClass.HasTextFontWeight &&
            !parsedClass.HasTextLineHeight &&
            !parsedClass.HasTextColor &&
            !parsedClass.HasTextNoWrap &&
            !parsedClass.HasTextEllipsis)
        {
            return false;
        }

        if (hasDynamicStyle)
        {
            _textStyleScopes.Add(new TextStyleScopeFrame(
                stylePrefix + "_Text",
                staticFontSize: null,
                dynamicFontSizeVar: styleVar,
                staticFontWeight: null,
                dynamicFontWeightVar: styleVar,
                staticLineHeight: null,
                dynamicLineHeightVar: styleVar,
                staticTextColor: null,
                dynamicTextColorVar: styleVar,
                staticTextNoWrap: null,
                dynamicTextNoWrapVar: styleVar,
                staticTextEllipsis: null,
                dynamicTextEllipsisVar: styleVar));
            return true;
        }

        TextStyleScopeFrame? parent = _textStyleScopes.Count > 0 ? _textStyleScopes[_textStyleScopes.Count - 1] : null;

        float? fontSize = parent?.StaticFontSize;
        string? dynFontSize = parent?.DynamicFontSizeVar;
        if (parsedClass.HasDynamicFontSize)
        {
            fontSize = null;
            dynFontSize = styleVar;
        }
        else if (parsedClass.Primary.Base.FontSize.HasValue)
        {
            fontSize = parsedClass.Primary.Base.FontSize;
            dynFontSize = null;
        }

        ushort? fontWeight = parent?.StaticFontWeight;
        string? dynFontWeight = parent?.DynamicFontWeightVar;
        if (parsedClass.HasDynamicFontWeight)
        {
            fontWeight = null;
            dynFontWeight = styleVar;
        }
        else if (parsedClass.Primary.Base.FontWeight.HasValue)
        {
            fontWeight = parsedClass.Primary.Base.FontWeight;
            dynFontWeight = null;
        }

        float? lineHeight = parent?.StaticLineHeight;
        string? dynLineHeight = parent?.DynamicLineHeightVar;
        if (parsedClass.HasDynamicLineHeight)
        {
            lineHeight = null;
            dynLineHeight = styleVar;
        }
        else if (parsedClass.Primary.Base.LineHeight.HasValue)
        {
            lineHeight = parsedClass.Primary.Base.LineHeight;
            dynLineHeight = null;
        }

        TailwindColor? textColor = parent?.StaticTextColor;
        string? dynTextColor = parent?.DynamicTextColorVar;
        if (parsedClass.HasDynamicTextColor)
        {
            textColor = null;
            dynTextColor = styleVar;
        }
        else if (parsedClass.Primary.Base.TextColor.HasValue)
        {
            textColor = parsedClass.Primary.Base.TextColor;
            dynTextColor = null;
        }

        bool? textNoWrap = parent?.StaticTextNoWrap;
        string? dynTextNoWrap = parent?.DynamicTextNoWrapVar;
        if (parsedClass.HasDynamicTextNoWrap)
        {
            textNoWrap = null;
            dynTextNoWrap = styleVar;
        }
        else if (parsedClass.Primary.Base.TextNoWrap.HasValue)
        {
            textNoWrap = parsedClass.Primary.Base.TextNoWrap;
            dynTextNoWrap = null;
        }

        bool? textEllipsis = parent?.StaticTextEllipsis;
        string? dynTextEllipsis = parent?.DynamicTextEllipsisVar;
        if (parsedClass.HasDynamicTextEllipsis)
        {
            textEllipsis = null;
            dynTextEllipsis = styleVar;
        }
        else if (parsedClass.Primary.Base.TextEllipsis.HasValue)
        {
            textEllipsis = parsedClass.Primary.Base.TextEllipsis;
            dynTextEllipsis = null;
        }

        _textStyleScopes.Add(new TextStyleScopeFrame(
            stylePrefix + "_Text",
            fontSize,
            dynFontSize,
            fontWeight,
            dynFontWeight,
            lineHeight,
            dynLineHeight,
            textColor,
            dynTextColor,
            textNoWrap,
            dynTextNoWrap,
            textEllipsis,
            dynTextEllipsis));
        return true;
    }

    private string ResolveInheritedTextStyleArg()
    {
        if (_textStyleScopes.Count == 0)
        {
            return "global::Ravia.Style.Default";
        }

        TextStyleScopeFrame scope = _textStyleScopes[_textStyleScopes.Count - 1];
        if (scope.CachedCallExpression is not null)
        {
            return scope.CachedCallExpression;
        }

        var dynamicVars = new List<string>(4);
        var paramNames = new List<string>(4);

        int AddDynamicParam(string? varName)
        {
            if (varName is null)
            {
                return -1;
            }

            int idx = dynamicVars.IndexOf(varName);
            if (idx < 0)
            {
                idx = dynamicVars.Count;
                dynamicVars.Add(varName);
                paramNames.Add("s" + idx.ToString(CultureInfo.InvariantCulture));
            }

            return idx;
        }

        int fsIdx = AddDynamicParam(scope.DynamicFontSizeVar);
        int fwIdx = AddDynamicParam(scope.DynamicFontWeightVar);
        int lhIdx = AddDynamicParam(scope.DynamicLineHeightVar);
        int tcIdx = AddDynamicParam(scope.DynamicTextColorVar);
        int nwIdx = AddDynamicParam(scope.DynamicTextNoWrapVar);
        int elIdx = AddDynamicParam(scope.DynamicTextEllipsisVar);

        StyleCodeEmitter.EmitInheritedTextStyleMethod(
            _styleMethods,
            scope.MethodName,
            paramNames,
            scope.StaticFontSize,
            fsIdx,
            scope.StaticFontWeight,
            fwIdx,
            scope.StaticLineHeight,
            lhIdx,
            scope.StaticTextColor,
            tcIdx,
            scope.StaticTextNoWrap,
            nwIdx,
            scope.StaticTextEllipsis,
            elIdx);

        var call = new StringBuilder(scope.MethodName.Length + 16);
        call.Append(scope.MethodName).Append('(');
        for (int i = 0; i < dynamicVars.Count; i++)
        {
            if (i > 0)
            {
                call.Append(", ");
            }

            call.Append("in ").Append(dynamicVars[i]);
        }

        call.Append(')');
        scope.CachedCallExpression = call.ToString();
        return scope.CachedCallExpression;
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

    private sealed class TextStyleScopeFrame
    {
        public readonly string MethodName;
        public readonly float? StaticFontSize;
        public readonly string? DynamicFontSizeVar;
        public readonly ushort? StaticFontWeight;
        public readonly string? DynamicFontWeightVar;
        public readonly float? StaticLineHeight;
        public readonly string? DynamicLineHeightVar;
        public readonly TailwindColor? StaticTextColor;
        public readonly string? DynamicTextColorVar;
        public readonly bool? StaticTextNoWrap;
        public readonly string? DynamicTextNoWrapVar;
        public readonly bool? StaticTextEllipsis;
        public readonly string? DynamicTextEllipsisVar;
        public string? CachedCallExpression;

        public TextStyleScopeFrame(
            string methodName,
            float? staticFontSize,
            string? dynamicFontSizeVar,
            ushort? staticFontWeight,
            string? dynamicFontWeightVar,
            float? staticLineHeight,
            string? dynamicLineHeightVar,
            TailwindColor? staticTextColor,
            string? dynamicTextColorVar,
            bool? staticTextNoWrap,
            string? dynamicTextNoWrapVar,
            bool? staticTextEllipsis,
            string? dynamicTextEllipsisVar)
        {
            MethodName = methodName;
            StaticFontSize = staticFontSize;
            DynamicFontSizeVar = dynamicFontSizeVar;
            StaticFontWeight = staticFontWeight;
            DynamicFontWeightVar = dynamicFontWeightVar;
            StaticLineHeight = staticLineHeight;
            DynamicLineHeightVar = dynamicLineHeightVar;
            StaticTextColor = staticTextColor;
            DynamicTextColorVar = dynamicTextColorVar;
            StaticTextNoWrap = staticTextNoWrap;
            DynamicTextNoWrapVar = dynamicTextNoWrapVar;
            StaticTextEllipsis = staticTextEllipsis;
            DynamicTextEllipsisVar = dynamicTextEllipsisVar;
        }
    }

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
        public readonly SourceSpan Span;
        public readonly bool IsKeyedLambda;
        public readonly string? KeyedArgExpr;
        public readonly string? KeyedThunkName;
        public readonly string? BindAssignExpr;

        public BoundEvent(
            string eventKind,
            string handlerName,
            bool passEvent,
            SourceSpan span = default,
            bool isKeyedLambda = false,
            string? keyedArgExpr = null,
            string? keyedThunkName = null,
            string? bindAssignExpr = null)
        {
            EventKind = eventKind;
            HandlerName = handlerName;
            PassEvent = passEvent;
            Span = span;
            IsKeyedLambda = isKeyedLambda;
            KeyedArgExpr = keyedArgExpr;
            KeyedThunkName = keyedThunkName;
            BindAssignExpr = bindAssignExpr;
        }
    }

    private readonly struct EventDispatchCase
    {
        public readonly ushort SlotId;
        public readonly string EventKind;
        public readonly string HandlerName;
        public readonly bool PassEvent;
        public readonly bool IsContextCommand;
        public readonly bool IsKeyedLambda;
        public readonly string? BindAssignExpr;
        public readonly SourceSpan Span;
        public readonly SourceSpan BindSpan;

        public EventDispatchCase(
            ushort slotId,
            string eventKind,
            string handlerName,
            bool passEvent,
            bool isContextCommand = false,
            bool isKeyedLambda = false,
            string? bindAssignExpr = null,
            SourceSpan span = default,
            SourceSpan bindSpan = default)
        {
            SlotId = slotId;
            EventKind = eventKind;
            HandlerName = handlerName;
            PassEvent = passEvent;
            IsContextCommand = isContextCommand;
            IsKeyedLambda = isKeyedLambda;
            BindAssignExpr = bindAssignExpr;
            Span = span;
            BindSpan = bindSpan;
        }
    }
}
