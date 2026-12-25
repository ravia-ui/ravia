using System.Globalization;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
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
        string? dynamicStyleExpr = null;
        SourceSpan dynamicStyleSpan = default;
        string? explicitKeyExpr = null;
        string? ariaLabelExpr = null;
        string? testIdExpr = null;
        string placementExpr = "global::Ravia.OverlayPlacement.TopCenter";
        string offsetExpr = "(short)6";
        PrimitiveStyleSelectorAttrs selectors = default;

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "Class", StringComparison.Ordinal))
            {
                parsedClass = ParseClassAttr(attr);
            }
            else if (TryParsePrimitiveStyleSelectorAttr(attr, "Tooltip", ref selectors))
            {
            }
            else if (TryParseDynamicStyleAttribute(attr, "Tooltip", ref dynamicStyleExpr, ref dynamicStyleSpan))
            {
            }
            else if (string.Equals(attr.Name, "@key", StringComparison.Ordinal))
            {
                explicitKeyExpr = attr.Value;
            }
            else if (TryParseNodeMetadataAttribute(attr, ref ariaLabelExpr, ref testIdExpr))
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
        FinalizePrimitiveStyleSelectors("Tooltip", parsedClass, ref selectors);
        bool usesStyleProvider = selectors.UsesStyleProvider;
        int styleId = _styleCounter++;
        string stylePrefix = "Style_N" + styleId.ToString(CultureInfo.InvariantCulture);
        uint baseKey = ++_keyCounter;
        string stableKeyExpr = BuildStableKeyExpression(baseKey, explicitKeyExpr);
        SeedInheritedStaticTextDefaults(parsedClass, seedAllUnsetBase: dynamicStyleExpr is not null || parsedClass.HasAnyResponsive, usesStyleProvider: usesStyleProvider);

        AppendIndent(indent);
        _renderBody.Append("if (b.IsHovered(selfId.Value, ").Append(parentKeyExpr)
            .Append(") || b.IsFocused(selfId.Value, ").Append(parentKeyExpr).AppendLine("))");
        AppendIndent(indent);
        _renderBody.AppendLine("{");
        int innerIndent = indent + 4;

        bool hasKeyVar = explicitKeyExpr is not null || _keyScopes.Count > 0;
        string keyArg = EmitKeyVarIfNeeded(hasKeyVar, styleId, stableKeyExpr, innerIndent);
        EmitElementDiagnostics(el, baseKey, explicitKeyExpr, keyArg, innerIndent);
        string styleVar = "__s" + styleId.ToString(CultureInfo.InvariantCulture);
        string styleArg = EmitStyleResolution(styleId, stylePrefix, parsedClass, isButton: false, isContainer: true, isText: false, forceLocalStyleVar: dynamicStyleExpr is not null, keyArg, innerIndent, dynamicStyleExpr, dynamicStyleSpan, selectors: selectors);

        AppendLineDirective(_renderBody, el.Span);
        AppendIndent(innerIndent);
        bool needsNodeVisuals = parsedClass.NeedsNodeAttachment || dynamicStyleExpr is not null || usesStyleProvider;
        string? nodeVar = EmitAccessibilityCapturePrefix(ariaLabelExpr, styleId, testIdExpr, forceCapture: needsNodeVisuals);
        _renderBody.Append("b.OpenOverlay(").Append(styleArg)
            .Append(", ").Append(placementExpr)
            .Append(", ").Append(offsetExpr)
            .Append(", false, false, false, selfId.Value, ").Append(keyArg)
            .AppendLine(", global::Ravia.InteractionFlags.None, 0);");
        AppendLineHidden(_renderBody);
        EmitSetAccessibilityLabelIfNeeded(ariaLabelExpr, nodeVar, keyArg, innerIndent, testIdExpr);
        EmitNodeVisualsAttachmentIfNeeded(styleId, parsedClass, dynamicStyleExpr, keyArg, nodeVar, innerIndent, usesStyleProvider: usesStyleProvider);

        bool pushedText = PushTextStyleScope(stylePrefix, styleVar, parsedClass, hasDynamicStyle: dynamicStyleExpr is not null, usesStyleProvider: usesStyleProvider);
        bool pushedNodeExt = PushNodeExtScope(styleId, parsedClass, dynamicStyleExpr, innerIndent, usesStyleProvider: usesStyleProvider);
        EmitNodeList(el.Children, innerIndent);
        PopNodeExtScope(pushedNodeExt);
        if (pushedText) _textStyleScopes.RemoveAt(_textStyleScopes.Count - 1);

        AppendIndent(innerIndent);
        _renderBody.AppendLine("b.CloseOverlay();");
        AppendIndent(indent);
        _renderBody.AppendLine("}");
    }
}
