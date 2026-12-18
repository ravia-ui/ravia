using System.Globalization;
using System.Text;
using Ravia.Compiler.Assets;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal readonly struct GeneratedRazorResult : IEquatable<GeneratedRazorResult>
{
    public readonly string FilePath;
    public readonly string HintName;
    public readonly string? SourceText;
    public readonly EquatableArray<RazorDiagnosticInfo> Diagnostics;

    public GeneratedRazorResult(
        string filePath,
        string hintName,
        string? sourceText,
        EquatableArray<RazorDiagnosticInfo> diagnostics)
    {
        FilePath = filePath;
        HintName = hintName;
        SourceText = sourceText;
        Diagnostics = diagnostics;
    }

    public bool Equals(GeneratedRazorResult other) =>
        string.Equals(FilePath, other.FilePath, StringComparison.Ordinal) &&
        string.Equals(HintName, other.HintName, StringComparison.Ordinal) &&
        string.Equals(SourceText, other.SourceText, StringComparison.Ordinal) &&
        Diagnostics.Equals(other.Diagnostics);

    public override bool Equals(object? obj) => obj is GeneratedRazorResult other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StringComparer.Ordinal.GetHashCode(FilePath);
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(HintName);
            h = (h * 397) ^ (SourceText is null ? 0 : StringComparer.Ordinal.GetHashCode(SourceText));
            h = (h * 397) ^ Diagnostics.GetHashCode();
            return h;
        }
    }
}

internal sealed partial class RazorCodeEmitter
{
    private readonly RazorDocumentModel _doc;
    private readonly EquatableArray<string> _assets;
    private readonly AssetPackageTable _assetPackages;
    private readonly CustomThemeModel _customTheme;
    private readonly bool _emitWeb;
    private RazorElementNode? _currentPrimaryElement;
    private readonly EquatableArray<PartialMethodSignature> _partialMethods;
    private readonly ComponentMetadataTable _components;
    private readonly ComponentDescriptor _selfDescriptor;
    private readonly bool _hasSelfDescriptor;
    private readonly List<PartialMethodSignature> _localMethods;
    private readonly List<RazorDiagnosticInfo> _diagnostics = new();
    private StringBuilder _renderBody = new();
    private readonly StringBuilder _staticFields = new();
    private readonly StringBuilder _styleMethods = new();
    private readonly StringBuilder _fragmentMethods = new();
    private readonly List<EventDispatchCase> _eventCases = new();
    private readonly List<KeyScopeFrame> _keyScopes = new();
    private readonly List<TextStyleScopeFrame> _textStyleScopes = new();
    private readonly List<string> _enclosingElementKeys = new();
    private readonly List<string> _activeContextVars = new();

    private int _styleCounter;
    private int _fragmentCounter;
    private uint _keyCounter;
    private uint _callSiteCounter;
    private int _eventSlotCounter;
    private int _loopCounter;

    private RazorCodeEmitter(
        RazorDocumentModel doc,
        EquatableArray<string> assets,
        EquatableArray<PartialMethodSignature> partialMethods,
        ComponentMetadataTable components,
        AssetPackageTable assetPackages,
        CustomThemeModel customTheme,
        bool emitWeb)
    {
        _doc = doc;
        _assets = assets;
        _assetPackages = assetPackages;
        _customTheme = customTheme;
        _emitWeb = emitWeb;
        _partialMethods = partialMethods;
        _components = components;
        if (components.TryResolveSelf(doc.Namespace, doc.ComponentName, doc.TypeParams.Length, out ComponentDescriptor selfDesc))
        {
            _selfDescriptor = selfDesc;
            _hasSelfDescriptor = true;
        }
        else
        {
            ComponentDescriptor extracted = ComponentMetadataTable.ExtractSelfDescriptor(doc);
            _selfDescriptor = extracted;
            _hasSelfDescriptor =
                !extracted.Fragments.IsEmpty ||
                extracted.HasStyleOverrideParameter ||
                extracted.HasInheritedCascadingParameters ||
                !extracted.CascadingParameters.IsEmpty ||
                !extracted.BindableCallbacks.IsEmpty ||
                !extracted.KeyedMethods.IsEmpty ||
                !extracted.InspectableMembers.IsEmpty ||
                !extracted.TypeParameters.IsEmpty ||
                !extracted.SelfMemberTypes.IsEmpty ||
                !extracted.AsyncZeroArgMethods.IsEmpty ||
                extracted.Di.IsScoped ||
                extracted.Di.HasBaseInjectServicesOverride ||
                !extracted.Di.InjectProperties.IsEmpty ||
                extracted.Di.Constructor.Status != DiConstructorStatus.Parameterless;
        }

        _localMethods = EventHandlerSignatureTable.ExtractFromCodeBlocks(doc.CodeBlocks, doc.Namespace, doc.ComponentName, doc.TypeParams.Length);
        for (int i = 0; i < doc.Diagnostics.Length; i++)
        {
            _diagnostics.Add(doc.Diagnostics[i]);
        }
    }

    public static GeneratedRazorResult Emit(
        RazorDocumentModel doc,
        EquatableArray<string> assets = default,
        EquatableArray<PartialMethodSignature> partialMethods = default,
        ComponentMetadataTable components = default,
        AssetPackageTable assetPackages = default,
        CustomThemeModel customTheme = default,
        bool emitWeb = false)
    {
        var emitter = new RazorCodeEmitter(doc, assets, partialMethods, components, assetPackages, customTheme, emitWeb);
        string? source = emitter.BuildSource();
        return new GeneratedRazorResult(
            doc.FilePath,
            doc.HintName,
            source,
            EquatableArray<RazorDiagnosticInfo>.FromList(emitter._diagnostics));
    }

    private string? BuildSource()
    {
        EmitNodeList(_doc.RootNodes, indent: 8);
        ValidateSelfDiDiagnostics();
        ValidateSelfInheritsDiagnostic();

        if (_diagnostics.Count > 0)
        {
            return null;
        }

        var sb = new StringBuilder(2048);
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine("#pragma warning disable CS1591");
        sb.Append("namespace ").Append(_doc.Namespace).AppendLine(";");
        sb.AppendLine();

        bool hasRaviaUsing = false;
        var emittedUsings = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < _doc.Usings.Length; i++)
        {
            string u = _doc.Usings[i];
            if (!emittedUsings.Add(u))
            {
                continue;
            }

            if (string.Equals(u, "Ravia", StringComparison.Ordinal) ||
                string.Equals(u, "global::Ravia", StringComparison.Ordinal))
            {
                hasRaviaUsing = true;
            }

            sb.Append("using ").Append(u).AppendLine(";");
        }

        if (!hasRaviaUsing)
        {
            sb.AppendLine("using Ravia;");
        }

        sb.AppendLine();
        EmitClassAttributes(sb);
        EmitClassDeclarationHeader(sb);
        sb.AppendLine("{");
        AppendLineHidden(sb);
        if (_staticFields.Length > 0)
        {
            sb.Append(_staticFields);
            sb.AppendLine();
        }

        EmitInjectPropertiesIfNeeded(sb);

        sb.AppendLine("    /// <inheritdoc />");
        sb.AppendLine("    public override void Render(scoped ref global::Ravia.FrameBuilder b, global::Ravia.ComponentId selfId)");
        sb.AppendLine("    {");
        EmitConditionalRefDecls(sb);
        sb.Append(_renderBody);
        EmitConditionalRefClearTail(sb);
        AppendLineHidden(sb);
        sb.AppendLine("    }");

        EmitWebRenderIfEnabled(sb);

        EmitInjectServicesIfNeeded(sb);
        EmitApplyCascadingParametersIfNeeded(sb);
        EmitAcceptsContextMenuIfNeeded(sb);
        EmitAcceptsWheelIfNeeded(sb);
        EmitDiagnosticsMembersIfNeeded(sb);

        if (_eventCases.Count > 0 || _dropEventCases.Count > 0)
        {
            sb.AppendLine();
            AppendLineHidden(sb);
            sb.AppendLine("    /// <inheritdoc />");
            sb.AppendLine("    public override void DispatchEvent(int slotId, in global::Ravia.UiEvent e)");
            sb.AppendLine("    {");
            sb.AppendLine("        switch (slotId)");
            sb.AppendLine("        {");
            for (int i = 0; i < _eventCases.Count; i++)
            {
                EventDispatchCase c = _eventCases[i];
                sb.Append("            case ").Append(c.SlotId.ToString(CultureInfo.InvariantCulture))
                    .Append(" when e.Kind == global::Ravia.UiEventKind.").Append(c.EventKind).AppendLine(":");
                if (!string.IsNullOrEmpty(c.BindAssignExpr))
                {
                    AppendLineDirective(sb, c.BindSpan);
                    sb.Append("                ").Append(c.BindAssignExpr).AppendLine(" = GetInputText(in e);");
                    sb.AppendLine("                StateHasChanged();");
                    if (!string.IsNullOrEmpty(c.BindAfterExpr))
                    {
                        AppendLineDirective(sb, c.BindAfterSpan.Length > 0 ? c.BindAfterSpan : c.BindSpan);
                        sb.Append("                ").Append(c.BindAfterExpr).AppendLine("();");
                    }

                    AppendLineHidden(sb);
                }

                if (c.IsKeyedLambda)
                {
                    sb.AppendLine("                _ = InvokeKeyedEvent(slotId, in e);");
                }
                else if (c.IsContextCommand)
                {
                    sb.AppendLine("                _ = InvokeContextCommand(slotId, in e);");
                }
                else if (!string.IsNullOrEmpty(c.HandlerName))
                {
                    string callArgs = EventHandlerSignatureTable.ResolveCallArgs(
                        c.HandlerName,
                        c.PassEvent,
                        _doc.Namespace,
                        _doc.ComponentName,
                        _partialMethods,
                        _localMethods,
                        _doc.TypeParams.Length);
                    AppendLineDirective(sb, c.Span);
                    sb.Append("                ").Append(c.HandlerName).Append(callArgs).AppendLine(";");
                    AppendLineHidden(sb);
                }

                sb.AppendLine("                break;");
            }

            EmitDropEventCases(sb);
            sb.AppendLine("        }");
            sb.AppendLine("    }");
        }

        if (_bindMethods.Length > 0)
        {
            sb.AppendLine();
            sb.Append(_bindMethods);
        }

        if (_keyedMethods.Length > 0)
        {
            sb.AppendLine();
            sb.Append(_keyedMethods);
        }

        if (_fragmentMethods.Length > 0)
        {
            sb.AppendLine();
            AppendLineHidden(sb);
            sb.Append(_fragmentMethods);
        }

        if (_genericChildHelpers.Length > 0)
        {
            sb.AppendLine();
            AppendLineHidden(sb);
            sb.Append(_genericChildHelpers);
        }

        if (_styleMethods.Length > 0)
        {
            sb.AppendLine();
            AppendLineHidden(sb);
            sb.Append(_styleMethods);
        }

        AppendLineDefault(sb);
        for (int i = 0; i < _doc.CodeBlocks.Length; i++)
        {
            RazorCodeBlock block = _doc.CodeBlocks[i];
            if (string.IsNullOrWhiteSpace(block.Code))
            {
                continue;
            }

            sb.AppendLine();
            sb.Append("#line ").Append(block.StartLine.ToString(CultureInfo.InvariantCulture))
                .Append(" \"").Append(EscapeLineDirectivePath(_doc.FilePath)).AppendLine("\"");
            sb.AppendLine(block.Code);
            sb.AppendLine("#line default");
        }

        sb.AppendLine("}");
        sb.AppendLine("#pragma warning restore CS1591");
        return sb.ToString();
    }

    private void EmitNodeList(EquatableArray<RazorNode> nodes, int indent)
    {
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i] is RazorTextNode or RazorExpressionNode)
            {
                int runStart = i;
                while (i + 1 < nodes.Length && nodes[i + 1] is RazorTextNode or RazorExpressionNode)
                {
                    i++;
                }

                EmitInlineRunWithFragments(nodes, runStart, i - runStart + 1, indent);
                continue;
            }

            EmitNode(nodes[i], indent);
        }
    }

    private void EmitNode(RazorNode node, int indent)
    {
        switch (node)
        {
            case RazorElementNode element:
                EmitElement(element, indent);
                break;
            case RazorIfNode ifNode:
                EmitIf(ifNode, indent);
                break;
            case RazorForEachNode forEachNode:
                EmitLoop(isForEach: true, forEachNode.Header, forEachNode.Body, forEachNode.Span, indent);
                break;
            case RazorForNode forNode:
                EmitLoop(isForEach: false, forNode.Header, forNode.Body, forNode.Span, indent);
                break;
            case RazorSwitchNode switchNode:
                EmitSwitch(switchNode, indent);
                break;
        }
    }

    private void EmitIf(RazorIfNode ifNode, int indent)
    {
        _conditionalDepth++;
        try
        {
            for (int i = 0; i < ifNode.Branches.Length; i++)
            {
                RazorIfBranch branch = ifNode.Branches[i];
                AppendLineDirective(_renderBody, branch.ExpressionSpan.Length > 0 ? branch.ExpressionSpan : branch.Span);
                AppendIndent(indent);
                _renderBody.Append(i == 0 ? "if (" : "else if (").Append(branch.Condition).AppendLine(")");
                AppendLineHidden(_renderBody);
                AppendIndent(indent);
                _renderBody.AppendLine("{");
                EmitNodeList(branch.Body, indent + 4);
                AppendIndent(indent);
                _renderBody.AppendLine("}");
            }

            if (ifNode.HasElse)
            {
                AppendIndent(indent);
                _renderBody.AppendLine("else");
                AppendIndent(indent);
                _renderBody.AppendLine("{");
                EmitNodeList(ifNode.ElseBody, indent + 4);
                AppendIndent(indent);
                _renderBody.AppendLine("}");
            }
        }
        finally
        {
            _conditionalDepth--;
        }
    }

    private void EmitLoop(bool isForEach, string header, EquatableArray<RazorNode> body, SourceSpan span, int indent)
    {
        int loopId = _loopCounter++;
        string iterVar = "__ravia_iter_" + loopId.ToString(CultureInfo.InvariantCulture);

        AppendIndent(indent);
        _renderBody.Append("int ").Append(iterVar).AppendLine(" = 0;");
        AppendLineDirective(_renderBody, span);
        AppendIndent(indent);
        _renderBody.Append(isForEach ? "foreach (" : "for (").Append(header).AppendLine(")");
        AppendLineHidden(_renderBody);
        AppendIndent(indent);
        _renderBody.AppendLine("{");

        int savedLocalCount = _scopedLocalVars.Count;
        int savedTypeCount = _localVarTypes.Count;
        AppendLoopVariableNames(isForEach, header, _scopedLocalVars);
        if (isForEach)
        {
            PushForEachLocalVarType(header);
        }

        _loopDepth++;
        _keyScopes.Add(new KeyScopeFrame(isExplicitKey: false, iterVar));
        try
        {
            EmitNodeList(body, indent + 4);
        }
        finally
        {
            _keyScopes.RemoveAt(_keyScopes.Count - 1);
            _loopDepth--;
            if (_scopedLocalVars.Count > savedLocalCount)
            {
                _scopedLocalVars.RemoveRange(savedLocalCount, _scopedLocalVars.Count - savedLocalCount);
            }

            if (_localVarTypes.Count > savedTypeCount)
            {
                _localVarTypes.RemoveRange(savedTypeCount, _localVarTypes.Count - savedTypeCount);
            }
        }

        AppendIndent(indent + 4);
        _renderBody.Append(iterVar).AppendLine("++;");
        AppendIndent(indent);
        _renderBody.AppendLine("}");
    }

    private void EmitSwitch(RazorSwitchNode switchNode, int indent)
    {
        AppendLineDirective(_renderBody, switchNode.ExpressionSpan.Length > 0 ? switchNode.ExpressionSpan : switchNode.Span);
        AppendIndent(indent);
        _renderBody.Append("switch (").Append(switchNode.Expression).AppendLine(")");
        AppendLineHidden(_renderBody);
        AppendIndent(indent);
        _renderBody.AppendLine("{");

        _conditionalDepth++;
        try
        {
            for (int i = 0; i < switchNode.Sections.Length; i++)
            {
                RazorSwitchSection section = switchNode.Sections[i];
                for (int j = 0; j < section.CaseLabels.Length; j++)
                {
                    AppendIndent(indent + 4);
                    _renderBody.AppendLine(section.CaseLabels[j]);
                }

                AppendIndent(indent + 4);
                _renderBody.AppendLine("{");
                EmitNodeList(section.Body, indent + 8);
                AppendIndent(indent + 8);
                _renderBody.AppendLine("break;");
                AppendIndent(indent + 4);
                _renderBody.AppendLine("}");
            }
        }
        finally
        {
            _conditionalDepth--;
        }

        AppendIndent(indent);
        _renderBody.AppendLine("}");
    }

    private void EmitElement(RazorElementNode el, int indent)
    {
        // Skip raw HTML or reserved M2/M3 tags (already diagnosed by RazorParser).
        if (el.TagName.Length == 0 || (char.IsLower(el.TagName[0]) && el.TagName.IndexOf('.') < 0))
        {
            return;
        }

        if (IsBuiltInPrimitiveTagForRefGuard(el.TagName) && HasRefAttribute(el))
        {
            RejectRefAttributeOnPrimitive(el);
            return;
        }

        RazorElementNode? prevPrimary = _currentPrimaryElement;
        uint keyBefore = _keyCounter;
        uint callSiteBefore = _callSiteCounter;
        _currentPrimaryElement = el;
        try
        {
            switch (el.TagName)
            {
                case "Row":
                case "Col":
                case "Column":
                case "Box":
                case "Text":
                case "Button":
                    EmitPrimitive(el, indent);
                    break;
                case "RichText":
                    EmitRichText(el, indent);
                    break;
                case "Span":
                    EmitStandaloneSpanDiagnostic(el);
                    break;
                case "SelectionArea":
                    EmitSelectionContainer(el, isOptOut: false, indent);
                    break;
                case "SelectionOptOut":
                    EmitSelectionContainer(el, isOptOut: true, indent);
                    break;
                case "ScrollView":
                    EmitScrollView(el, indent);
                    break;
                case "Virtualize":
                    EmitVirtualize(el, indent);
                    break;
                case "TextInput":
                    EmitTextInput(el, indent);
                    break;
                case "TextArea":
                    EmitTextArea(el, indent);
                    break;
                case "Icon":
                    EmitIcon(el, indent);
                    break;
                case "Popover":
                    EmitPopover(el, indent);
                    break;
                case "Tooltip":
                    EmitTooltip(el, indent);
                    break;
                case "Image":
                    EmitImage(el, indent);
                    break;
                case "SvgImage":
                    EmitSvgImage(el, indent);
                    break;
                case "GpuViewport":
                    EmitGpuViewport(el, indent);
                    break;
                case "VideoSurface":
                    EmitVideoSurface(el, indent);
                    break;
                case "NativeHost":
                    EmitNativeHost(el, indent);
                    break;
                case "SystemMaterial":
                    EmitSystemMaterial(el, indent);
                    break;
                case "CascadingValue":
                    EmitCascadingValue(el, indent);
                    break;
                case "LayoutBox":
                    EmitLayoutBox(el, indent);
                    break;
                case "Canvas":
                    EmitCanvas(el, indent);
                    break;
                case "Draggable":
                    EmitDraggable(el, indent);
                    break;
                case "DropTarget":
                    EmitDropTarget(el, indent);
                    break;
                case "ShortcutScope":
                    EmitShortcutScope(el, indent);
                    break;
                case "Feedback":
                    EmitStandaloneFeedbackDiagnostic(el);
                    break;
                default:
                    EmitChildComponent(el, indent);
                    break;
            }
        }
        finally
        {
            if (_emitWeb)
            {
                RecordWebElementKeySnapshot(el, keyBefore, callSiteBefore);
            }

            _currentPrimaryElement = prevPrimary;
        }
    }

    private void EmitPrimitive(RazorElementNode el, int indent)
    {
        bool isButton = string.Equals(el.TagName, "Button", StringComparison.Ordinal);
        bool isText = string.Equals(el.TagName, "Text", StringComparison.Ordinal);

        ParsedClassAttribute? parsedClass = null;
        string? dynamicStyleExpr = null;
        SourceSpan dynamicStyleSpan = default;
        string? explicitKeyExpr = null;
        string? ariaLabelExpr = null;
        string? testIdExpr = null;
        string? heroKeyExpr = null;
        string? selectableExpr = null;
        string? gestureEagerExpr = null;
        var boundEvents = new List<BoundEvent>();

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "Class", StringComparison.Ordinal))
            {
                parsedClass = TailwindParser.ParseClassAttribute(attr.Value, attr.ValueSpan.Length > 0 ? attr.ValueSpan : attr.Span, _diagnostics, _customTheme);
            }
            else if (TryParseDynamicStyleAttribute(attr, el.TagName, ref dynamicStyleExpr, ref dynamicStyleSpan))
            {
            }
            else if (string.Equals(attr.Name, "@key", StringComparison.Ordinal))
            {
                explicitKeyExpr = attr.Value;
            }
            else if (TryParseNodeMetadataAttribute(attr, ref ariaLabelExpr, ref testIdExpr))
            {
            }
            else if (TryParseHeroKeyAttribute(attr, ref heroKeyExpr))
            {
            }
            else if (TryParseSelectableAttribute(attr, el.TagName, ref selectableExpr))
            {
            }
            else if (TryParseGestureEagerAttribute(attr, el.TagName, ref gestureEagerExpr))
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
                    $"Unsupported attribute '{attr.Name}' on Ravia primitive '<{el.TagName}>'."));
            }
        }

        parsedClass ??= new ParsedClassAttribute(new CompiledStyleSpec());

        bool isColumn = string.Equals(el.TagName, "Col", StringComparison.Ordinal) ||
                        string.Equals(el.TagName, "Column", StringComparison.Ordinal);
        bool isRow = string.Equals(el.TagName, "Row", StringComparison.Ordinal);
        bool preserveExplicitDirection =
            (isRow || isColumn) &&
            (parsedClass.HasAnyDirectionOverride || parsedClass.HasAnyGridEnabled || dynamicStyleExpr is not null);
        if (preserveExplicitDirection && isColumn && !parsedClass.IsMultiSegment)
        {
            if (parsedClass.Primary.Base.DisplayGrid != true)
            {
                parsedClass.Primary.Base.Direction ??= "Column";
            }

            if (parsedClass.FalseBranch is not null && parsedClass.FalseBranch.Base.DisplayGrid != true)
            {
                parsedClass.FalseBranch.Base.Direction ??= "Column";
            }
        }

        int styleId = _styleCounter++;
        string stylePrefix = "Style_N" + styleId.ToString(CultureInfo.InvariantCulture);
        uint baseKey = ++_keyCounter;
        string stableKeyExpr = BuildStableKeyExpression(baseKey, explicitKeyExpr);

        ushort eventSlotId = RegisterBoundEvents(boundEvents, el.Span);

        bool hasTooltipChild = HasDirectTooltipChild(el.Children);
        string baseInteractionExpr = ComputeInteractionFlagsExpr(isButton, boundEvents, parsedClass, forceHoverable: hasTooltipChild);
        string? rippleModeExpr = null;
        string interactionFlagsExpr = isText
            ? baseInteractionExpr
            : BuildInteractionFlagsWithRippleExpr(styleId, baseInteractionExpr, parsedClass, out rippleModeExpr);
        bool isContainer = !isText && !(string.Equals(el.TagName, "Box", StringComparison.Ordinal) && el.Children.IsEmpty);
        if (isContainer || isText)
        {
            SeedInheritedStaticTextDefaults(
                parsedClass,
                seedAllUnsetBase: isText || dynamicStyleExpr is not null || parsedClass.HasAnyResponsive);
        }

        bool needsTextDynamicFallback = isText && NeedsInheritedDynamicTextFallback(parsedClass);
        bool needsNodeVisuals = parsedClass.NeedsNodeAttachment || dynamicStyleExpr is not null || (isText && HasInheritedTextAlignPhysical);
        bool hasGestureEvents = HasAnyGestureEvent(boundEvents);
        bool needsNodeExt = (isText && (HasInheritedNodeExt || parsedClass.HasAnyNodeExt || dynamicStyleExpr is not null)) ||
                            (isContainer && (parsedClass.HasAnyNodeExt || parsedClass.HasAnyTextAlignPhysical || dynamicStyleExpr is not null));
        bool hasKeyVar = explicitKeyExpr is not null || _keyScopes.Count > 0 || hasTooltipChild || hasGestureEvents;
        bool needsBlock = NeedsStyleBlock(parsedClass, dynamicStyleExpr) ||
                          needsTextDynamicFallback || needsNodeExt || needsNodeVisuals || hasKeyVar || hasGestureEvents ||
                          ariaLabelExpr is not null || testIdExpr is not null || selectableExpr is not null || heroKeyExpr is not null;

        int innerIndent = indent;
        if (needsBlock)
        {
            AppendIndent(indent);
            _renderBody.AppendLine("{");
            innerIndent = indent + 4;
        }

        string keyArg = stableKeyExpr;
        if (hasKeyVar)
        {
            string keyVar = "__k" + styleId.ToString(CultureInfo.InvariantCulture);
            AppendIndent(innerIndent);
            _renderBody.Append("uint ").Append(keyVar).Append(" = ").Append(stableKeyExpr).AppendLine(";");
            keyArg = keyVar;
        }

        EmitElementDiagnostics(el, baseKey, explicitKeyExpr, keyArg, innerIndent);

        string styleVar = "__s" + styleId.ToString(CultureInfo.InvariantCulture);
        string styleArg = EmitStyleResolution(
            styleId,
            stylePrefix,
            parsedClass,
            isButton,
            isContainer,
            isText,
            needsTextDynamicFallback || dynamicStyleExpr is not null,
            keyArg,
            innerIndent,
            dynamicStyleExpr,
            dynamicStyleSpan,
            initialDirection: (preserveExplicitDirection && isColumn && parsedClass.IsMultiSegment) ? "Column" : null);
        EmitEventBindingsIfNeeded(eventSlotId, keyArg, boundEvents, innerIndent);

        if (isText)
        {
            for (int i = 0; i < el.Children.Length; i++)
            {
                if (el.Children[i] is not (RazorTextNode or RazorExpressionNode))
                {
                    _diagnostics.Add(new RazorDiagnosticInfo(
                        "RAV003",
                        el.Children[i].Span,
                        "'<Text>' may only contain text or '@expr' interpolations; child elements or control-flow blocks are not allowed inside '<Text>'."));
                    return;
                }
            }

            _ = TryEmitNodeExtForText(styleId, parsedClass, dynamicStyleExpr, keyArg, innerIndent, out string? extVar);
            string? textNodeVar = EmitTextCall(styleArg, el.Children, keyArg, interactionFlagsExpr, eventSlotId, innerIndent, ariaLabelExpr, styleId, el.Span, testIdExpr, extVar, selectableExpr, forceCaptureNode: needsNodeVisuals || hasGestureEvents || heroKeyExpr is not null);
            EmitNodeVisualsAttachmentIfNeeded(styleId, parsedClass, dynamicStyleExpr, keyArg, textNodeVar, innerIndent, heroKeyExpr, isTextNode: true);
            EmitGestureRegistrationIfNeeded(boundEvents, gestureEagerExpr, textNodeVar, keyArg, eventSlotId, innerIndent);
        }
        else if (!isContainer)
        {
            AppendLineDirective(_renderBody, el.Span);
            AppendIndent(innerIndent);
            string? nodeVar = EmitAccessibilityCapturePrefix(ariaLabelExpr, styleId, testIdExpr, forceCapture: selectableExpr is not null || needsNodeVisuals || hasGestureEvents || heroKeyExpr is not null);
            _renderBody.Append("b.Box(").Append(styleArg).Append(", selfId.Value, ").Append(keyArg)
                .Append(", ").Append(interactionFlagsExpr).Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture));
            if (rippleModeExpr is not null)
            {
                _renderBody.Append(", rippleColorMode: ").Append(rippleModeExpr);
            }

            _renderBody.AppendLine(");");
            AppendLineHidden(_renderBody);
            EmitSetAccessibilityLabelIfNeeded(ariaLabelExpr, nodeVar, keyArg, innerIndent, testIdExpr);
            EmitSelectableOptOutIfNeeded(selectableExpr, nodeVar, innerIndent);
            EmitNodeVisualsAttachmentIfNeeded(styleId, parsedClass, dynamicStyleExpr, keyArg, nodeVar, innerIndent, heroKeyExpr);
            EmitGestureRegistrationIfNeeded(boundEvents, gestureEagerExpr, nodeVar, keyArg, eventSlotId, innerIndent);
        }
        else if (isButton)
        {
            string? focusRingArg = BuildDefaultFocusRingArg(styleId, parsedClass);
            AppendLineDirective(_renderBody, el.Span);
            AppendIndent(innerIndent);
            string? nodeVar = EmitAccessibilityCapturePrefix(ariaLabelExpr, styleId, testIdExpr, forceCapture: selectableExpr is not null || needsNodeVisuals || hasGestureEvents || heroKeyExpr is not null);
            _renderBody.Append("b.OpenButton(").Append(styleArg).Append(", selfId.Value, ").Append(keyArg)
                .Append(", ").Append(interactionFlagsExpr).Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture));
            if (focusRingArg is not null)
            {
                _renderBody.Append(", applyDefaultFocusRing: ").Append(focusRingArg);
            }

            if (rippleModeExpr is not null)
            {
                _renderBody.Append(", rippleColorMode: ").Append(rippleModeExpr);
            }

            _renderBody.AppendLine(");");
            AppendLineHidden(_renderBody);
            EmitSetAccessibilityLabelIfNeeded(ariaLabelExpr, nodeVar, keyArg, innerIndent, testIdExpr);
            EmitSelectableOptOutIfNeeded(selectableExpr, nodeVar, innerIndent);
            EmitNodeVisualsAttachmentIfNeeded(styleId, parsedClass, dynamicStyleExpr, keyArg, nodeVar, innerIndent, heroKeyExpr);
            EmitGestureRegistrationIfNeeded(boundEvents, gestureEagerExpr, nodeVar, keyArg, eventSlotId, innerIndent);

            KeyScopeFrame? shadowedBtnScope = explicitKeyExpr is not null ? PushExplicitKeyScope(keyArg) : null;
            bool pushedTextScope = PushTextStyleScope(stylePrefix, styleVar, parsedClass, hasDynamicStyle: dynamicStyleExpr is not null);
            bool pushedNodeExtScope = PushNodeExtScope(styleId, parsedClass, dynamicStyleExpr, innerIndent);
            _enclosingElementKeys.Add(keyArg);
            EmitNodeList(el.Children, innerIndent);
            _enclosingElementKeys.RemoveAt(_enclosingElementKeys.Count - 1);
            PopNodeExtScope(pushedNodeExtScope);
            if (pushedTextScope)
            {
                _textStyleScopes.RemoveAt(_textStyleScopes.Count - 1);
            }

            if (explicitKeyExpr is not null)
            {
                PopExplicitKeyScope(shadowedBtnScope);
            }

            AppendIndent(innerIndent);
            _renderBody.AppendLine("b.CloseButton();");
        }
        else
        {
            string openMethod = preserveExplicitDirection
                ? "OpenBox"
                : el.TagName switch
                {
                    "Row" => "OpenRow",
                    "Col" or "Column" => "OpenCol",
                    _ => "OpenBox",
                };
            string closeMethod = preserveExplicitDirection
                ? "CloseBox"
                : el.TagName switch
                {
                    "Row" => "CloseRow",
                    "Col" or "Column" => "CloseCol",
                    _ => "CloseBox",
                };

            AppendLineDirective(_renderBody, el.Span);
            AppendIndent(innerIndent);
            string? nodeVar = EmitAccessibilityCapturePrefix(ariaLabelExpr, styleId, testIdExpr, forceCapture: selectableExpr is not null || needsNodeVisuals || hasGestureEvents || heroKeyExpr is not null);
            _renderBody.Append("b.").Append(openMethod).Append('(').Append(styleArg)
                .Append(", selfId.Value, ").Append(keyArg)
                .Append(", ").Append(interactionFlagsExpr)
                .Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture));
            if (rippleModeExpr is not null)
            {
                _renderBody.Append(", rippleColorMode: ").Append(rippleModeExpr);
            }

            _renderBody.AppendLine(");");
            AppendLineHidden(_renderBody);
            EmitSetAccessibilityLabelIfNeeded(ariaLabelExpr, nodeVar, keyArg, innerIndent, testIdExpr);
            EmitSelectableOptOutIfNeeded(selectableExpr, nodeVar, innerIndent);
            EmitNodeVisualsAttachmentIfNeeded(styleId, parsedClass, dynamicStyleExpr, keyArg, nodeVar, innerIndent, heroKeyExpr);
            EmitGestureRegistrationIfNeeded(boundEvents, gestureEagerExpr, nodeVar, keyArg, eventSlotId, innerIndent);
            KeyScopeFrame? shadowedScope = explicitKeyExpr is not null ? PushExplicitKeyScope(keyArg) : null;
            bool pushedTextScope = PushTextStyleScope(stylePrefix, styleVar, parsedClass, hasDynamicStyle: dynamicStyleExpr is not null);
            bool pushedNodeExtScope = PushNodeExtScope(styleId, parsedClass, dynamicStyleExpr, innerIndent);
            _enclosingElementKeys.Add(keyArg);
            EmitNodeList(el.Children, innerIndent);
            _enclosingElementKeys.RemoveAt(_enclosingElementKeys.Count - 1);
            PopNodeExtScope(pushedNodeExtScope);
            if (pushedTextScope)
            {
                _textStyleScopes.RemoveAt(_textStyleScopes.Count - 1);
            }

            if (explicitKeyExpr is not null)
            {
                PopExplicitKeyScope(shadowedScope);
            }

            AppendIndent(innerIndent);
            _renderBody.Append("b.").Append(closeMethod).AppendLine("();");
        }

        if (needsBlock)
        {
            AppendIndent(indent);
            _renderBody.AppendLine("}");
        }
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
}
