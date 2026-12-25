using System.Globalization;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private readonly List<NodeExtScopeFrame> _nodeExtScopes = new();

    private readonly struct NodeExtScopeFrame
    {
        public readonly string? DynamicVar;
        public readonly string? FontFamily;
        public readonly bool? Italic;
        public readonly bool? Underline;
        public readonly bool? Strikethrough;
        public readonly bool? TabularNums;
        public readonly bool? IgnoreTextScale;
        public readonly string? TextAlign;
        public readonly float? LetterSpacingPx;
        public readonly bool? StaticTextAlignPhysical;
        public readonly string? DynamicTextAlignPhysicalVar;

        public NodeExtScopeFrame(
            string? dynamicVar,
            string? fontFamily,
            bool? italic,
            bool? underline,
            bool? strikethrough,
            bool? tabularNums,
            bool? ignoreTextScale,
            string? textAlign,
            float? letterSpacingPx,
            bool? staticTextAlignPhysical = null,
            string? dynamicTextAlignPhysicalVar = null)
        {
            DynamicVar = dynamicVar;
            FontFamily = fontFamily;
            Italic = italic;
            Underline = underline;
            Strikethrough = strikethrough;
            TabularNums = tabularNums;
            IgnoreTextScale = ignoreTextScale;
            TextAlign = textAlign;
            LetterSpacingPx = letterSpacingPx;
            StaticTextAlignPhysical = staticTextAlignPhysical;
            DynamicTextAlignPhysicalVar = dynamicTextAlignPhysicalVar;
        }

        public bool HasAny =>
            DynamicVar is not null ||
            FontFamily is not null ||
            Italic.HasValue ||
            Underline.HasValue ||
            Strikethrough.HasValue ||
            TabularNums.HasValue ||
            IgnoreTextScale.HasValue ||
            TextAlign is not null ||
            LetterSpacingPx.HasValue;

        public bool HasTextAlignPhysical =>
            StaticTextAlignPhysical.HasValue || DynamicTextAlignPhysicalVar is not null;
    }

    private bool HasInheritedNodeExt => _nodeExtScopes.Count > 0 && _nodeExtScopes[_nodeExtScopes.Count - 1].HasAny;
    private bool HasInheritedTextAlignPhysical => _nodeExtScopes.Count > 0 && _nodeExtScopes[_nodeExtScopes.Count - 1].HasTextAlignPhysical;

    private bool PushNodeExtScope(
        int styleId,
        ParsedClassAttribute parsedClass,
        string? dynamicStyleExpr,
        int indent,
        bool usesStyleProvider = false)
    {
        if (usesStyleProvider || parsedClass.HasAnyPublicClass)
        {
            return PushPublicClassNodeExtScope(styleId, indent);
        }

        bool hasSelf = parsedClass.HasAnyNodeExt || parsedClass.HasAnyTextAlignPhysical || dynamicStyleExpr is not null;
        if (!hasSelf)
        {
            return false;
        }

        NodeExtScopeFrame parent = _nodeExtScopes.Count > 0 ? _nodeExtScopes[_nodeExtScopes.Count - 1] : default;

        // Pure static container typography inheritance (0 runtime locals emitted on container!).
        if (parent.DynamicVar is null &&
            parent.DynamicTextAlignPhysicalVar is null &&
            dynamicStyleExpr is null &&
            !parsedClass.HasConditionals &&
            !parsedClass.IsMultiSegment &&
            !parsedClass.HasAnyResponsive &&
            !parsedClass.HasAnyInteractiveVariant)
        {
            StyleDelta d = parsedClass.Primary.Base;
            _nodeExtScopes.Add(new NodeExtScopeFrame(
                dynamicVar: null,
                fontFamily: d.FontFamily ?? parent.FontFamily,
                italic: d.Italic ?? parent.Italic,
                underline: d.Underline ?? parent.Underline,
                strikethrough: d.Strikethrough ?? parent.Strikethrough,
                tabularNums: d.TabularNums ?? parent.TabularNums,
                ignoreTextScale: d.IgnoreTextScale ?? parent.IgnoreTextScale,
                textAlign: d.TextAlign ?? parent.TextAlign,
                letterSpacingPx: d.LetterSpacingPx ?? parent.LetterSpacingPx,
                staticTextAlignPhysical: d.TextAlignPhysical ?? parent.StaticTextAlignPhysical));
            return true;
        }

        // Dynamic/conditional container typography scope: materialize local NodeExt & TextAlignPhysical vars.
        // Strip CustomAspectRatio so container aspect-[w/h] never leaks into descendant <Text>/<RichText>.
        string extVar = EmitResolvedNodeExtLocal(
            styleId,
            parsedClass,
            dynamicStyleExpr,
            keyArg: "0u",
            indent,
            varSuffix: "_ScopeExt");
        AppendIndent(indent);
        _renderBody.Append(extVar).AppendLine(".SetCustomAspectRatio(null);");
        if (dynamicStyleExpr is not null)
        {
            AppendIndent(indent);
            _renderBody.Append(extVar).AppendLine(".CursorStyle = global::Ravia.CursorStyle.Auto;");
        }

        string? physVar = EmitDynamicTextAlignPhysicalScopeLocal(styleId, parsedClass, dynamicStyleExpr, indent);
        _nodeExtScopes.Add(new NodeExtScopeFrame(extVar, null, null, null, null, null, null, null, null, null, physVar));
        return true;
    }

    private void PopNodeExtScope(bool pushed)
    {
        if (pushed && _nodeExtScopes.Count > 0)
        {
            _nodeExtScopes.RemoveAt(_nodeExtScopes.Count - 1);
        }
    }

    private bool TryEmitNodeExtForText(
        int styleId,
        ParsedClassAttribute parsedClass,
        string? dynamicStyleExpr,
        string keyArg,
        int indent,
        out string? extVar)
    {
        if (!HasInheritedNodeExt && !parsedClass.HasAnyNodeExt && dynamicStyleExpr is null)
        {
            extVar = null;
            return false;
        }

        extVar = EmitResolvedNodeExtLocal(styleId, parsedClass, dynamicStyleExpr, keyArg, indent, varSuffix: string.Empty);
        return true;
    }

    private string? EmitTextCall(
        string styleArg,
        EquatableArray<RazorNode> children,
        string keyArg,
        string interactionFlagsExpr,
        ushort eventSlotId,
        int indent,
        string? ariaLabelExpr = null,
        int styleId = 0,
        SourceSpan elementSpan = default,
        string? testIdExpr = null,
        string? extVar = null,
        string? selectableExpr = null,
        bool forceCaptureNode = false)
    {
        SourceSpan lineSpan = elementSpan;
        if (lineSpan.Line <= 0 && !children.IsEmpty)
        {
            lineSpan = children[0].Span;
        }

        if (lineSpan.Line > 0)
        {
            AppendLineDirective(_renderBody, lineSpan);
        }

        AppendIndent(indent);
        string? nodeVar = EmitAccessibilityCapturePrefix(ariaLabelExpr, styleId, testIdExpr, forceCapture: selectableExpr is not null || forceCaptureNode);
        _renderBody.Append("b.Text(").Append(styleArg).Append(", ");
        if (extVar is not null)
        {
            _renderBody.Append("in ").Append(extVar).Append(", ");
        }

        if (children.IsEmpty)
        {
            _renderBody.Append("\"\"u8");
        }
        else if (children.Length == 1 && children[0] is RazorTextNode staticText)
        {
            _renderBody.Append('"').Append(EscapeCSharpString(staticText.Text)).Append("\"u8");
        }
        else if (children.Length == 1 && children[0] is RazorExpressionNode singleExpr && singleExpr.IsInterpolatedString)
        {
            // Unwrap top-level @($"...") directly so ArenaInterpolatedStringHandler formats with 0 GC bytes.
            _renderBody.Append(singleExpr.Expression);
        }
        else
        {
            _renderBody.Append("$\"");
            for (int i = 0; i < children.Length; i++)
            {
                if (children[i] is RazorTextNode t)
                {
                    _renderBody.Append(EscapeInterpolatedLiteral(t.Text));
                }
                else if (children[i] is RazorExpressionNode expr)
                {
                    // Parenthesize non-unwrapped expressions so ternaries (?:) never collide with interpolation format specifiers.
                    _renderBody.Append("{(").Append(expr.Expression).Append(")}");
                }
            }

            _renderBody.Append('"');
        }

        _renderBody.Append(", selfId.Value, ").Append(keyArg);
        if (eventSlotId != 0 || !string.Equals(interactionFlagsExpr, "global::Ravia.InteractionFlags.None", StringComparison.Ordinal))
        {
            _renderBody.Append(", ").Append(interactionFlagsExpr).Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture));
        }

        _renderBody.AppendLine(");");
        if (lineSpan.Line > 0)
        {
            AppendLineHidden(_renderBody);
        }

        EmitSetAccessibilityLabelIfNeeded(ariaLabelExpr, nodeVar, keyArg, indent, testIdExpr);
        EmitSelectableOptOutIfNeeded(selectableExpr, nodeVar, indent);
        return nodeVar;
    }

    private void SeedInheritedIconTextColor(ParsedClassAttribute parsedClass, bool usesStyleProvider = false)
    {
        // Styled / public-class icons seed inherited TextColor onto __pcBase before ResolveRoot
        // so ancestor defaults never override stylesheet target/scope/variant rules.
        if (_textStyleScopes.Count == 0 || usesStyleProvider || parsedClass.HasAnyPublicClass)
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
