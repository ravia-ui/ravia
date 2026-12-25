using System.Globalization;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private void EmitVideoSurface(RazorElementNode el, int indent)
    {
        ParsedClassAttribute? parsedClass = null;
        string? dynamicStyleExpr = null;
        SourceSpan dynamicStyleSpan = default;
        string? explicitKeyExpr = null;
        string? ariaLabelExpr = null;
        string? testIdExpr = null;
        string sourceExpr = "null";
        string controllerExpr = "null";
        string playingExpr = "false";
        string mutedExpr = "false";
        string loopExpr = "false";
        string volumeExpr = "1f";
        string playbackRateExpr = "1f";
        string drmProtectedExpr = "false";
        PrimitiveStyleSelectorAttrs selectors = default;
        var boundEvents = new List<BoundEvent>();

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "Class", StringComparison.Ordinal))
            {
                parsedClass = ParseClassAttr(attr);
            }
            else if (TryParsePrimitiveStyleSelectorAttr(attr, "VideoSurface", ref selectors))
            {
            }
            else if (TryParseDynamicStyleAttribute(attr, "VideoSurface", ref dynamicStyleExpr, ref dynamicStyleSpan))
            {
            }
            else if (string.Equals(attr.Name, "@key", StringComparison.Ordinal))
            {
                explicitKeyExpr = attr.Value;
            }
            else if (string.Equals(attr.Name, "Source", StringComparison.Ordinal))
            {
                sourceExpr = attr.ValueKind == RazorAttributeValueKind.Expression
                    ? $"(string?)({attr.Value})"
                    : "\"" + EscapeCSharpString(attr.Value) + "\"";
            }
            else if (string.Equals(attr.Name, "Controller", StringComparison.Ordinal))
            {
                if (attr.ValueKind != RazorAttributeValueKind.Expression || string.IsNullOrWhiteSpace(attr.Value))
                {
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV004",
                        attr.Span,
                        "'Controller' attribute on '<VideoSurface>' must be a C# expression of type 'IVideoController?' (e.g., Controller=\"@_controller\")."));
                }
                else
                {
                    controllerExpr = $"(global::Ravia.IVideoController?)({attr.Value})";
                }
            }
            else if (string.Equals(attr.Name, "Playing", StringComparison.Ordinal))
            {
                playingExpr = ParseVideoBoolAttr(attr, "Playing");
            }
            else if (string.Equals(attr.Name, "Muted", StringComparison.Ordinal))
            {
                mutedExpr = ParseVideoBoolAttr(attr, "Muted");
            }
            else if (string.Equals(attr.Name, "Loop", StringComparison.Ordinal))
            {
                loopExpr = ParseVideoBoolAttr(attr, "Loop");
            }
            else if (string.Equals(attr.Name, "DrmProtected", StringComparison.Ordinal))
            {
                drmProtectedExpr = ParseVideoBoolAttr(attr, "DrmProtected");
            }
            else if (string.Equals(attr.Name, "Volume", StringComparison.Ordinal))
            {
                volumeExpr = ParseVideoFloatAttr(attr, "Volume");
            }
            else if (string.Equals(attr.Name, "PlaybackRate", StringComparison.Ordinal))
            {
                playbackRateExpr = ParseVideoFloatAttr(attr, "PlaybackRate");
            }
            else if (TryParseNodeMetadataAttribute(attr, ref ariaLabelExpr, ref testIdExpr))
            {
            }
            else if (TryBindVideoEventAttribute(attr, boundEvents))
            {
            }
            else if (TryBindEventAttribute(attr, boundEvents))
            {
            }
            else
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV004",
                    attr.Span,
                    $"Unsupported attribute '{attr.Name}' on Ravia primitive '<VideoSurface>'."));
            }
        }

        parsedClass ??= new ParsedClassAttribute(new CompiledStyleSpec());
        FinalizePrimitiveStyleSelectors("VideoSurface", parsedClass, ref selectors);
        bool usesStyleProvider = selectors.UsesStyleProvider;
        bool hasTooltipChild = HasDirectTooltipChild(el.Children);
        int styleId = _styleCounter++;
        string stylePrefix = "Style_N" + styleId.ToString(CultureInfo.InvariantCulture);
        uint baseKey = ++_keyCounter;
        string stableKeyExpr = BuildStableKeyExpression(baseKey, explicitKeyExpr);
        ushort eventSlotId = RegisterBoundEvents(boundEvents, el.Span);
        string interactionFlagsExpr = ComputeInteractionFlagsExpr(
            isButton: false,
            boundEvents,
            parsedClass,
            forceHoverable: hasTooltipChild || selectors.EffectiveTargetHoverOrActive,
            forceFocusable: selectors.EffectiveTargetFocus);

        SeedInheritedStaticTextDefaults(parsedClass, seedAllUnsetBase: dynamicStyleExpr is not null || parsedClass.HasAnyResponsive, usesStyleProvider: usesStyleProvider);
        bool hasKeyVar = explicitKeyExpr is not null || _keyScopes.Count > 0 || hasTooltipChild;
        bool needsBlock = true;

        int innerIndent = BeginOptionalBlock(needsBlock, indent);
        string keyArg = EmitKeyVarIfNeeded(hasKeyVar, styleId, stableKeyExpr, innerIndent);
        EmitElementDiagnostics(el, baseKey, explicitKeyExpr, keyArg, innerIndent);
        string styleVar = "__s" + styleId.ToString(CultureInfo.InvariantCulture);
        string styleArg = EmitStyleResolution(
            styleId,
            stylePrefix,
            parsedClass,
            isButton: false,
            isContainer: true,
            isText: false,
            forceLocalStyleVar: dynamicStyleExpr is not null,
            keyArg,
            innerIndent,
            dynamicStyleExpr,
            dynamicStyleSpan,
            selectors: selectors);
        EmitEventBindingsIfNeeded(eventSlotId, keyArg, boundEvents, innerIndent);

        string propsVar = "__vp" + styleId.ToString(CultureInfo.InvariantCulture);
        AppendIndent(innerIndent);
        _renderBody.Append("var ").Append(propsVar)
            .Append(" = new global::Ravia.VideoProps(")
            .Append("source: ").Append(sourceExpr)
            .Append(", controller: ").Append(controllerExpr)
            .Append(", playing: ").Append(playingExpr)
            .Append(", muted: ").Append(mutedExpr)
            .Append(", loop: ").Append(loopExpr)
            .Append(", volume: ").Append(volumeExpr)
            .Append(", playbackRate: ").Append(playbackRateExpr)
            .Append(", drmProtected: ").Append(drmProtectedExpr)
            .AppendLine(");");

        AppendIndent(innerIndent);
        bool needsNodeVisuals = parsedClass.NeedsNodeAttachment || dynamicStyleExpr is not null || usesStyleProvider;
        string? nodeVar = EmitAccessibilityCapturePrefix(ariaLabelExpr: null, styleId, testIdExpr, forceCapture: needsNodeVisuals);
        if (nodeVar is null)
        {
            _renderBody.Append("_ = ");
        }

        _renderBody.Append("b.OpenVideo(").Append(styleArg)
            .Append(", in ").Append(propsVar)
            .Append(", selfId.Value, ").Append(keyArg)
            .Append(", ").Append(interactionFlagsExpr)
            .Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture));
        if (ariaLabelExpr is not null)
        {
            _renderBody.Append(", ariaLabel: ").Append(ariaLabelExpr);
        }

        _renderBody.AppendLine(");");
        EmitSetAccessibilityLabelIfNeeded(ariaLabelExpr: null, nodeVar, keyArg, innerIndent, testIdExpr);
        EmitNodeVisualsAttachmentIfNeeded(styleId, parsedClass, dynamicStyleExpr, keyArg, nodeVar, innerIndent, usesStyleProvider: usesStyleProvider);

        if (!el.Children.IsEmpty)
        {
            KeyScopeFrame? shadowed = explicitKeyExpr is not null ? PushExplicitKeyScope(keyArg) : null;
            bool pushedText = PushTextStyleScope(stylePrefix, styleVar, parsedClass, hasDynamicStyle: dynamicStyleExpr is not null, usesStyleProvider: usesStyleProvider);
            bool pushedNodeExt = PushNodeExtScope(styleId, parsedClass, dynamicStyleExpr, innerIndent, usesStyleProvider: usesStyleProvider);
            _enclosingElementKeys.Add(keyArg);

            EmitNodeList(el.Children, innerIndent);

            _enclosingElementKeys.RemoveAt(_enclosingElementKeys.Count - 1);
            PopNodeExtScope(pushedNodeExt);
            if (pushedText)
            {
                _textStyleScopes.RemoveAt(_textStyleScopes.Count - 1);
            }

            if (explicitKeyExpr is not null)
            {
                PopExplicitKeyScope(shadowed);
            }
        }

        AppendIndent(innerIndent);
        _renderBody.AppendLine("b.CloseVideo();");
        EndOptionalBlock(needsBlock, indent);
    }

    private bool TryBindVideoEventAttribute(RazorAttributeNode attr, List<BoundEvent> boundEvents)
    {
        string? eventKind = attr.Name switch
        {
            "OnStateChanged" => "VideoStateChanged",
            "OnTimeUpdated" => "VideoTimeUpdated",
            "OnEnded" => "VideoEnded",
            "OnError" => "VideoError",
            _ => null,
        };

        if (eventKind is null)
        {
            return false;
        }

        if (attr.Value.IndexOf("=>", StringComparison.Ordinal) >= 0)
        {
            if (TryParseKeyedEventLambda(attr.Value, attr.Name, attr.Span, out string targetPath, out string argExpr, out string thunkName))
            {
                if (thunkName.Length > 0)
                {
                    boundEvents.Add(new BoundEvent(
                        eventKind,
                        targetPath,
                        passEvent: false,
                        span: attr.Span,
                        isKeyedLambda: true,
                        keyedArgExpr: argExpr,
                        keyedThunkName: thunkName));
                }

                return true;
            }
        }

        if (TryParseEventHandler(attr.Value, out string handlerName, out bool passEvent))
        {
            if (RazorLexer.ContainsForbiddenJsInterop(handlerName, out string jsToken, out _, out _))
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV002", attr.Span, jsToken));
            }
            else
            {
                boundEvents.Add(new BoundEvent(eventKind, handlerName, passEvent, span: attr.Span));
            }
        }
        else
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV020", attr.Span, attr.Value, attr.Name));
        }

        return true;
    }

    private string ParseVideoBoolAttr(RazorAttributeNode attr, string attrName)
    {
        if (attr.ValueKind == RazorAttributeValueKind.Expression)
        {
            if (string.IsNullOrWhiteSpace(attr.Value))
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV004",
                    attr.Span,
                    $"'{attrName}' attribute on '<VideoSurface>' must be 'true', 'false', or a bool C# expression."));
                return "false";
            }

            return $"(bool)({attr.Value})";
        }

        string trimmed = attr.Value.Trim();
        if (string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase))
        {
            return "true";
        }

        if (string.Equals(trimmed, "false", StringComparison.OrdinalIgnoreCase))
        {
            return "false";
        }

        _diagnostics.Add(new RazorDiagnosticInfo(
            "RAV004",
            attr.Span,
            $"'{attrName}' attribute on '<VideoSurface>' must be 'true', 'false', or a bool C# expression."));
        return "false";
    }

    private string ParseVideoFloatAttr(RazorAttributeNode attr, string attrName)
    {
        if (attr.ValueKind == RazorAttributeValueKind.Expression)
        {
            if (string.IsNullOrWhiteSpace(attr.Value))
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV004",
                    attr.Span,
                    $"'{attrName}' attribute on '<VideoSurface>' must be a numeric literal or float C# expression."));
                return "1f";
            }

            return $"(float)({attr.Value})";
        }

        if (float.TryParse(attr.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) &&
            !float.IsNaN(parsed) && !float.IsInfinity(parsed))
        {
            return parsed.ToString("R", CultureInfo.InvariantCulture) + "f";
        }

        _diagnostics.Add(new RazorDiagnosticInfo(
            "RAV004",
            attr.Span,
            $"'{attrName}' attribute on '<VideoSurface>' must be a numeric literal or float C# expression."));
        return "1f";
    }
}
