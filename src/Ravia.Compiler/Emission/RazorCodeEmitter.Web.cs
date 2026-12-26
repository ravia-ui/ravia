using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Ravia.Compiler.Assets;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

/// <summary>
/// Value-equatable feature probe of the referenced <c>Ravia.Web</c> assembly so generated
/// <c>RenderWeb</c>, CSS bootstrap, and asset bootstrap stay compatible with minimal test stubs.
/// </summary>
internal readonly struct WebEmissionCapabilities : IEquatable<WebEmissionCapabilities>
{
    public static WebEmissionCapabilities Disabled => default;

    public readonly bool EmitWeb;
    public readonly bool HasCssRegistry;
    public readonly bool HasAssetRegistry;
    public readonly bool HasChildClassHint;
    public readonly bool HasIconAssetApi;
    public readonly bool HasImageFocalZoomApi;
    public readonly bool HasDomParityApi;
    public readonly bool HasCanvas2DApi;
    public readonly bool HasImageAriaApi;
    public readonly bool HasSystemMaterialApi;
    public readonly bool HasM16StyleApi;
    public readonly bool HasCustomColorSlotApi;

    public WebEmissionCapabilities(
        bool emitWeb,
        bool hasCssRegistry,
        bool hasAssetRegistry,
        bool hasChildClassHint,
        bool hasIconAssetApi,
        bool hasImageFocalZoomApi = false,
        bool hasDomParityApi = false,
        bool hasCanvas2DApi = false,
        bool hasImageAriaApi = false,
        bool hasSystemMaterialApi = false,
        bool hasM16StyleApi = false,
        bool hasCustomColorSlotApi = false)
    {
        EmitWeb = emitWeb;
        HasCssRegistry = hasCssRegistry;
        HasAssetRegistry = hasAssetRegistry;
        HasChildClassHint = hasChildClassHint;
        HasIconAssetApi = hasIconAssetApi;
        HasImageFocalZoomApi = hasImageFocalZoomApi;
        HasDomParityApi = hasDomParityApi;
        HasCanvas2DApi = hasCanvas2DApi;
        HasImageAriaApi = hasImageAriaApi;
        HasSystemMaterialApi = hasSystemMaterialApi;
        HasM16StyleApi = hasM16StyleApi;
        HasCustomColorSlotApi = hasCustomColorSlotApi;
    }

    public bool Equals(WebEmissionCapabilities other) =>
        EmitWeb == other.EmitWeb &&
        HasCssRegistry == other.HasCssRegistry &&
        HasAssetRegistry == other.HasAssetRegistry &&
        HasChildClassHint == other.HasChildClassHint &&
        HasIconAssetApi == other.HasIconAssetApi &&
        HasImageFocalZoomApi == other.HasImageFocalZoomApi &&
        HasDomParityApi == other.HasDomParityApi &&
        HasCanvas2DApi == other.HasCanvas2DApi &&
        HasImageAriaApi == other.HasImageAriaApi &&
        HasSystemMaterialApi == other.HasSystemMaterialApi &&
        HasM16StyleApi == other.HasM16StyleApi &&
        HasCustomColorSlotApi == other.HasCustomColorSlotApi;

    public override bool Equals(object? obj) => obj is WebEmissionCapabilities other && Equals(other);

    public override int GetHashCode() =>
        (EmitWeb ? 1 : 0) |
        (HasCssRegistry ? 2 : 0) |
        (HasAssetRegistry ? 4 : 0) |
        (HasChildClassHint ? 8 : 0) |
        (HasIconAssetApi ? 16 : 0) |
        (HasImageFocalZoomApi ? 32 : 0) |
        (HasDomParityApi ? 64 : 0) |
        (HasCanvas2DApi ? 128 : 0) |
        (HasImageAriaApi ? 256 : 0) |
        (HasSystemMaterialApi ? 512 : 0) |
        (HasM16StyleApi ? 1024 : 0) |
        (HasCustomColorSlotApi ? 2048 : 0);
}

internal sealed partial class RazorCodeEmitter
{
    private WebEmissionCapabilities _webCapabilities;
    private string? _webDefaultPackageId;

    public static GeneratedRazorResult Emit(
        RazorDocumentModel doc,
        EquatableArray<string> assets,
        EquatableArray<PartialMethodSignature> partialMethods,
        ComponentMetadataTable components,
        AssetPackageTable assetPackages,
        CustomThemeModel customTheme,
        WebEmissionCapabilities webCapabilities,
        string? defaultPackageId = null,
        StylesheetPublicClassCatalog publicClasses = default)
    {
        var emitter = new RazorCodeEmitter(doc, assets, partialMethods, components, assetPackages, customTheme, webCapabilities.EmitWeb, publicClasses)
        {
            _webCapabilities = webCapabilities,
            _webDefaultPackageId = defaultPackageId,
        };
        string? source = emitter.BuildSource();
        return new GeneratedRazorResult(
            doc.FilePath,
            doc.HintName,
            source,
            EquatableArray<RazorDiagnosticInfo>.FromList(emitter._diagnostics));
    }

    private Dictionary<RazorElementNode, WebElementRecord>? _webElementRecords;
    private Dictionary<RazorElementNode, WebChildRecord>? _webChildRecords;
    private StringBuilder _webBody = new();
    private readonly StringBuilder _webFragmentMethods = new();
    private readonly List<KeyScopeFrame> _webKeyScopes = new();
    private readonly List<(string TargetExpr, string FlagVar, SourceSpan Span)> _webConditionalRefTrackers = new();
    private readonly Dictionary<string, string> _webConditionalRefFlagByTarget = new(StringComparer.Ordinal);
    private int _webConditionalDepth;
    private int _webLoopDepth;
    private int _webLoopCounter;
    private int _webFragmentCounter;
    private uint _webSyntheticKeyCounter;
    private uint _webCascadeCounter;
    private int _webStyleScopeCounter;

    private sealed class ReferenceNodeComparer : IEqualityComparer<RazorElementNode>
    {
        public static readonly ReferenceNodeComparer Instance = new();

        public bool Equals(RazorElementNode? x, RazorElementNode? y) => ReferenceEquals(x, y);

        public int GetHashCode(RazorElementNode obj) => RuntimeHelpers.GetHashCode(obj);
    }

    private sealed class WebElementRecord
    {
        public uint BaseKey;
        public uint CallSiteId;
        public ushort EventSlotId;
        public List<BoundEvent>? BoundEvents;
    }

    private readonly struct WebRecordedBind
    {
        public readonly string PropName;
        public readonly string CallbackPropertyName;
        public readonly string ValueTypeName;
        public readonly string Expr;
        public readonly string ThunkName;

        public WebRecordedBind(
            string propName,
            string callbackPropertyName,
            string valueTypeName,
            string expr,
            string thunkName)
        {
            PropName = propName;
            CallbackPropertyName = callbackPropertyName;
            ValueTypeName = valueTypeName;
            Expr = expr;
            ThunkName = thunkName;
        }
    }

    private readonly struct WebRecordedFragment
    {
        public readonly FragmentSlotDescriptor Slot;
        public readonly string ContextIdentifier;
        public readonly string NativeThunkName;
        public readonly EquatableArray<RazorNode> Children;

        public WebRecordedFragment(
            FragmentSlotDescriptor slot,
            string contextIdentifier,
            string nativeThunkName,
            EquatableArray<RazorNode> children)
        {
            Slot = slot;
            ContextIdentifier = contextIdentifier;
            NativeThunkName = nativeThunkName;
            Children = children;
        }
    }

    private sealed class WebPureDataGenericRecord
    {
        public int HelperId;
        public string ClosedTag = string.Empty;
        public List<(string MethodParam, string? ConstraintClause)> HelperTypeParams = new();
        public List<(string TypeName, string ParamName, string CallExpr, string PropName)> HelperParams = new();
        public Dictionary<string, string> FullMap = new(StringComparer.Ordinal);
    }

    private sealed class WebChildRecord
    {
        public uint CallSiteId;
        public string ResolvedTagType = string.Empty;
        public string? ExplicitKeyExpr;
        public bool HasMetadata;
        public ComponentDescriptor Desc;
        public List<(string Name, string ValueExpr)>? ParamExprs;
        public string? StyleSetupCode;
        public string? StyleOverrideExpr;
        public List<WebRecordedBind>? Binds;
        public List<WebRecordedFragment>? Fragments;
        public RazorAttributeNode? RefAttr;
        public bool ForceRender;
        public Dictionary<string, string>? TypeArgMap;
        public WebPureDataGenericRecord? PureDataGeneric;
    }

    private WebElementRecord GetOrCreateWebRecord(RazorElementNode el)
    {
        _webElementRecords ??= new Dictionary<RazorElementNode, WebElementRecord>(ReferenceNodeComparer.Instance);
        if (!_webElementRecords.TryGetValue(el, out WebElementRecord? rec))
        {
            rec = new WebElementRecord();
            _webElementRecords[el] = rec;
        }

        return rec;
    }

    private void RecordWebElementKeySnapshot(RazorElementNode el, uint keyBefore, uint callSiteBefore)
    {
        WebElementRecord rec = GetOrCreateWebRecord(el);
        if (rec.BaseKey == 0u && _keyCounter > keyBefore)
        {
            rec.BaseKey = keyBefore + 1u;
        }

        if (rec.CallSiteId == 0u && _callSiteCounter > callSiteBefore)
        {
            rec.CallSiteId = callSiteBefore + 1u;
        }
    }

    private void RecordWebEventBinding(RazorElementNode el, ushort eventSlotId, List<BoundEvent> boundEvents)
    {
        WebElementRecord rec = GetOrCreateWebRecord(el);
        rec.EventSlotId = eventSlotId;
        if (boundEvents.Count > 0)
        {
            rec.BoundEvents = new List<BoundEvent>(boundEvents);
        }
    }

    private void RecordWebChildComponent(
        RazorElementNode el,
        uint callSiteId,
        string resolvedTagType,
        string? explicitKeyExpr,
        bool hasMetadata,
        in ComponentDescriptor desc,
        List<(string Name, string ValueExpr)>? paramExprs,
        string? styleSetupCode,
        string? styleOverrideExpr,
        List<WebRecordedBind>? binds,
        List<WebRecordedFragment>? fragments,
        RazorAttributeNode? refAttr,
        bool forceRender,
        Dictionary<string, string>? typeArgMap)
    {
        _webChildRecords ??= new Dictionary<RazorElementNode, WebChildRecord>(ReferenceNodeComparer.Instance);
        _webChildRecords[el] = new WebChildRecord
        {
            CallSiteId = callSiteId,
            ResolvedTagType = resolvedTagType,
            ExplicitKeyExpr = explicitKeyExpr,
            HasMetadata = hasMetadata,
            Desc = desc,
            ParamExprs = paramExprs,
            StyleSetupCode = styleSetupCode,
            StyleOverrideExpr = styleOverrideExpr,
            Binds = binds,
            Fragments = fragments,
            RefAttr = refAttr,
            ForceRender = forceRender,
            TypeArgMap = typeArgMap is null ? null : new Dictionary<string, string>(typeArgMap, StringComparer.Ordinal),
        };
    }

    private void RecordWebPureDataGenericChild(
        RazorElementNode el,
        uint callSiteId,
        string? explicitKeyExpr,
        in ComponentDescriptor desc,
        string? styleSetupCode,
        string? styleOverrideExpr,
        int helperId,
        string closedTag,
        List<(string MethodParam, string? ConstraintClause)> helperTypeParams,
        List<(string TypeName, string ParamName, string CallExpr, string PropName)> helperParams,
        Dictionary<string, string> fullMap,
        List<WebRecordedBind>? binds,
        List<WebRecordedFragment>? fragments,
        bool forceRender)
    {
        _webChildRecords ??= new Dictionary<RazorElementNode, WebChildRecord>(ReferenceNodeComparer.Instance);
        _webChildRecords[el] = new WebChildRecord
        {
            CallSiteId = callSiteId,
            ResolvedTagType = closedTag,
            ExplicitKeyExpr = explicitKeyExpr,
            HasMetadata = true,
            Desc = desc,
            StyleSetupCode = styleSetupCode,
            StyleOverrideExpr = styleOverrideExpr,
            Binds = binds,
            Fragments = fragments,
            ForceRender = forceRender,
            TypeArgMap = new Dictionary<string, string>(fullMap, StringComparer.Ordinal),
            PureDataGeneric = new WebPureDataGenericRecord
            {
                HelperId = helperId,
                ClosedTag = closedTag,
                HelperTypeParams = helperTypeParams,
                HelperParams = helperParams,
                FullMap = new Dictionary<string, string>(fullMap, StringComparer.Ordinal),
            },
        };
    }

    private void EmitWebRenderIfEnabled(StringBuilder sb)
    {
        if (!_emitWeb)
        {
            return;
        }

        _webBody = new StringBuilder(1024);
        _webFragmentMethods.Clear();
        _webKeyScopes.Clear();
        _webConditionalRefTrackers.Clear();
        _webConditionalRefFlagByTarget.Clear();
        _webConditionalDepth = 0;
        _webLoopDepth = 0;
        _webLoopCounter = 0;
        _webFragmentCounter = 0;
        _webSyntheticKeyCounter = 0x8000_0000u;
        _webCascadeCounter = 0;
        _webStyleScopeCounter = 0;

        EmitWebNodeList(_doc.RootNodes, indent: 8);

        sb.AppendLine();
        AppendLineHidden(sb);
        sb.AppendLine("    /// <inheritdoc />");
        sb.AppendLine("    public void RenderWeb(scoped ref global::Ravia.Web.WebTreeBuilder b, global::Ravia.ComponentId selfId)");
        sb.AppendLine("    {");
        EmitConditionalRefDecls(sb, _webConditionalRefTrackers);
        sb.Append(_webBody);
        EmitConditionalRefClearTail(sb, _webConditionalRefTrackers);
        AppendLineHidden(sb);
        sb.AppendLine("    }");

        if (_webFragmentMethods.Length > 0)
        {
            sb.AppendLine();
            AppendLineHidden(sb);
            sb.Append(_webFragmentMethods);
        }
    }

    private void EmitWebNodeList(EquatableArray<RazorNode> nodes, int indent)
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

                EmitWebInlineRun(nodes, runStart, i - runStart + 1, indent);
                continue;
            }

            EmitWebNode(nodes[i], indent);
        }
    }

    private void EmitWebNode(RazorNode node, int indent)
    {
        switch (node)
        {
            case RazorElementNode element:
                EmitWebElement(element, indent);
                break;
            case RazorIfNode ifNode:
                EmitWebIf(ifNode, indent);
                break;
            case RazorForEachNode forEachNode:
                EmitWebLoop(isForEach: true, forEachNode.Header, forEachNode.Body, indent);
                break;
            case RazorForNode forNode:
                EmitWebLoop(isForEach: false, forNode.Header, forNode.Body, indent);
                break;
            case RazorSwitchNode switchNode:
                EmitWebSwitch(switchNode, indent);
                break;
        }
    }

    private void EmitWebIf(RazorIfNode ifNode, int indent)
    {
        _webConditionalDepth++;
        try
        {
            for (int i = 0; i < ifNode.Branches.Length; i++)
            {
                RazorIfBranch branch = ifNode.Branches[i];
                AppendWebIndent(indent);
                _webBody.Append(i == 0 ? "if (" : "else if (").Append(branch.Condition).AppendLine(")");
                AppendWebIndent(indent);
                _webBody.AppendLine("{");
                EmitWebNodeList(branch.Body, indent + 4);
                AppendWebIndent(indent);
                _webBody.AppendLine("}");
            }

            if (ifNode.HasElse)
            {
                AppendWebIndent(indent);
                _webBody.AppendLine("else");
                AppendWebIndent(indent);
                _webBody.AppendLine("{");
                EmitWebNodeList(ifNode.ElseBody, indent + 4);
                AppendWebIndent(indent);
                _webBody.AppendLine("}");
            }
        }
        finally
        {
            _webConditionalDepth--;
        }
    }

    private void EmitWebLoop(bool isForEach, string header, EquatableArray<RazorNode> body, int indent)
    {
        int loopId = _webLoopCounter++;
        string iterVar = "__ravia_witer_" + loopId.ToString(CultureInfo.InvariantCulture);

        AppendWebIndent(indent);
        _webBody.Append("int ").Append(iterVar).AppendLine(" = 0;");
        AppendWebIndent(indent);
        _webBody.Append(isForEach ? "foreach (" : "for (").Append(header).AppendLine(")");
        AppendWebIndent(indent);
        _webBody.AppendLine("{");

        _webKeyScopes.Add(new KeyScopeFrame(isExplicitKey: false, iterVar));
        _webLoopDepth++;
        try
        {
            EmitWebNodeList(body, indent + 4);
        }
        finally
        {
            _webLoopDepth--;
            _webKeyScopes.RemoveAt(_webKeyScopes.Count - 1);
        }

        AppendWebIndent(indent + 4);
        _webBody.Append(iterVar).AppendLine("++;");
        AppendWebIndent(indent);
        _webBody.AppendLine("}");
    }

    private void EmitWebSwitch(RazorSwitchNode switchNode, int indent)
    {
        AppendWebIndent(indent);
        _webBody.Append("switch (").Append(switchNode.Expression).AppendLine(")");
        AppendWebIndent(indent);
        _webBody.AppendLine("{");

        _webConditionalDepth++;
        try
        {
            for (int i = 0; i < switchNode.Sections.Length; i++)
            {
                RazorSwitchSection section = switchNode.Sections[i];
                for (int j = 0; j < section.CaseLabels.Length; j++)
                {
                    AppendWebIndent(indent + 4);
                    _webBody.AppendLine(section.CaseLabels[j]);
                }

                AppendWebIndent(indent + 4);
                _webBody.AppendLine("{");
                EmitWebNodeList(section.Body, indent + 8);
                AppendWebIndent(indent + 8);
                _webBody.AppendLine("break;");
                AppendWebIndent(indent + 4);
                _webBody.AppendLine("}");
            }
        }
        finally
        {
            _webConditionalDepth--;
        }

        AppendWebIndent(indent);
        _webBody.AppendLine("}");
    }

    private void EmitWebElement(RazorElementNode el, int indent)
    {
        if (el.TagName.Length == 0 || (char.IsLower(el.TagName[0]) && el.TagName.IndexOf('.') < 0))
        {
            return;
        }

        switch (el.TagName)
        {
            case "Row":
            case "Col":
            case "Column":
            case "Box":
            case "Text":
            case "Button":
                EmitWebPrimitive(el, indent);
                break;
            case "RichText":
                EmitWebRichText(el, indent);
                break;
            case "Span":
            case "Feedback":
                break;
            case "SelectionArea":
                EmitWebSelectionContainer(el, isOptOut: false, indent);
                break;
            case "SelectionOptOut":
                EmitWebSelectionContainer(el, isOptOut: true, indent);
                break;
            case "ScrollView":
                EmitWebScrollView(el, indent);
                break;
            case "Virtualize":
                EmitWebVirtualize(el, indent);
                break;
            case "TextInput":
                EmitWebTextInput(el, isMultiLine: false, indent);
                break;
            case "TextArea":
                EmitWebTextInput(el, isMultiLine: true, indent);
                break;
            case "Icon":
                EmitWebIcon(el, indent);
                break;
            case "Popover":
                EmitWebPopover(el, indent);
                break;
            case "Tooltip":
                EmitWebTooltip(el, indent);
                break;
            case "Image":
                EmitWebImage(el, indent);
                break;
            case "SvgImage":
                EmitWebSvgImage(el, indent);
                break;
            case "GpuViewport":
                EmitWebGpuViewport(el, indent);
                break;
            case "VideoSurface":
                EmitWebVideoSurface(el, indent);
                break;
            case "NativeHost":
                EmitWebNativeHost(el, indent);
                break;
            case "SystemMaterial":
                EmitWebSystemMaterial(el, indent);
                break;
            case "CascadingValue":
                EmitWebCascadingValue(el, indent);
                break;
            case "LayoutBox":
                EmitWebLayoutBox(el, indent);
                break;
            case "Canvas":
                EmitWebCanvas(el, indent);
                break;
            case "Draggable":
                EmitWebDraggable(el, indent);
                break;
            case "DropTarget":
                EmitWebDropTarget(el, indent);
                break;
            case "ShortcutScope":
                EmitWebPassthroughContainer(el, indent);
                break;
            case "StyleScope":
            case "Ravia.StyleScope":
            case "global::Ravia.StyleScope":
                EmitWebStyleScope(el, indent);
                break;
            default:
                EmitWebChildComponent(el, indent);
                break;
        }
    }

    private void EmitWebInlineRun(EquatableArray<RazorNode> nodes, int start, int length, int indent)
    {
        var segment = new List<RazorNode>(length);
        for (int i = 0; i < length; i++)
        {
            RazorNode current = nodes[start + i];
            if (current is RazorExpressionNode expr &&
                _hasSelfDescriptor &&
                TryMatchSelfFragmentInvocation(expr, out FragmentSlotDescriptor fragSlot, out string? argExpr))
            {
                FlushWebBareTextSegment(segment, indent);
                AppendWebIndent(indent);
                if (fragSlot.IsTyped)
                {
                    string argVar = "__wfarg_" + (_webLoopCounter++).ToString(CultureInfo.InvariantCulture);
                    _webBody.Append("{ var ").Append(argVar).Append(" = (").Append(argExpr).Append("); b.InvokeFragment(")
                        .Append(fragSlot.Name).Append(", in ").Append(argVar);
                    if (_webKeyScopes.Count > 0)
                    {
                        _webBody.Append(", ").Append(BuildWebStableKeyExpression(++_webSyntheticKeyCounter, explicitKeyExpr: null));
                    }

                    _webBody.AppendLine("); }");
                }
                else
                {
                    _webBody.Append("b.InvokeFragment(").Append(fragSlot.Name);
                    if (_webKeyScopes.Count > 0)
                    {
                        _webBody.Append(", ").Append(BuildWebStableKeyExpression(++_webSyntheticKeyCounter, explicitKeyExpr: null));
                    }

                    _webBody.AppendLine(");");
                }

                continue;
            }

            segment.Add(current);
        }

        FlushWebBareTextSegment(segment, indent);
    }

    private void FlushWebBareTextSegment(List<RazorNode> segment, int indent)
    {
        if (segment.Count == 0)
        {
            return;
        }

        if (segment.Count == 1 && segment[0] is RazorTextNode onlyText && string.IsNullOrWhiteSpace(onlyText.Text))
        {
            segment.Clear();
            return;
        }

        uint key = ++_webSyntheticKeyCounter;
        string keyExpr = BuildWebStableKeyExpression(key, explicitKeyExpr: null);
        AppendWebIndent(indent);
        _webBody.Append("b.TextSpan(selfId.Value, ").Append(keyExpr).Append(", ");
        AppendWebTextPayload(_webBody, segment);
        _webBody.AppendLine(");");
        segment.Clear();
    }

    private static void AppendWebTextPayload(StringBuilder sb, IReadOnlyList<RazorNode> children)
    {
        if (children.Count == 0)
        {
            sb.Append("\"\"u8");
            return;
        }

        if (children.Count == 1 && children[0] is RazorTextNode staticText)
        {
            sb.Append('"').Append(EscapeCSharpString(staticText.Text)).Append("\"u8");
            return;
        }

        if (children.Count == 1 && children[0] is RazorLineBreakNode)
        {
            sb.Append("\"\\n\"u8");
            return;
        }

        if (children.Count == 1 && children[0] is RazorExpressionNode singleExpr && singleExpr.IsInterpolatedString)
        {
            sb.Append(singleExpr.Expression);
            return;
        }

        sb.Append("$\"");
        for (int i = 0; i < children.Count; i++)
        {
            if (children[i] is RazorTextNode t)
            {
                sb.Append(EscapeInterpolatedLiteral(t.Text));
            }
            else if (children[i] is RazorLineBreakNode)
            {
                sb.Append("\\n");
            }
            else if (children[i] is RazorExpressionNode expr)
            {
                sb.Append("{(").Append(expr.Expression).Append(")}");
            }
        }

        sb.Append('"');
    }

    private static void AppendWebTextPayload(StringBuilder sb, EquatableArray<RazorNode> children)
    {
        if (children.IsEmpty)
        {
            sb.Append("\"\"u8");
            return;
        }

        if (children.Length == 1 && children[0] is RazorTextNode staticText)
        {
            sb.Append('"').Append(EscapeCSharpString(staticText.Text)).Append("\"u8");
            return;
        }

        if (children.Length == 1 && children[0] is RazorLineBreakNode)
        {
            sb.Append("\"\\n\"u8");
            return;
        }

        if (children.Length == 1 && children[0] is RazorExpressionNode singleExpr && singleExpr.IsInterpolatedString)
        {
            sb.Append(singleExpr.Expression);
            return;
        }

        sb.Append("$\"");
        for (int i = 0; i < children.Length; i++)
        {
            if (children[i] is RazorTextNode t)
            {
                sb.Append(EscapeInterpolatedLiteral(t.Text));
            }
            else if (children[i] is RazorLineBreakNode)
            {
                sb.Append("\\n");
            }
            else if (children[i] is RazorExpressionNode expr)
            {
                sb.Append("{(").Append(expr.Expression).Append(")}");
            }
        }

        sb.Append('"');
    }

    private string BuildWebStableKeyExpression(uint baseKey, string? explicitKeyExpr)
    {
        string expr = baseKey.ToString(CultureInfo.InvariantCulture) + "u";
        int scopeLimit = _webKeyScopes.Count;
        if (explicitKeyExpr is not null && scopeLimit > 0 && !_webKeyScopes[scopeLimit - 1].IsExplicitKey)
        {
            scopeLimit--;
        }

        for (int i = 0; i < scopeLimit; i++)
        {
            expr = $"global::Ravia.RaviaKeys.Combine({expr}, {_webKeyScopes[i].Expr})";
        }

        if (explicitKeyExpr is not null)
        {
            expr = $"global::Ravia.RaviaKeys.Combine({expr}, {explicitKeyExpr})";
        }

        return expr;
    }

    private KeyScopeFrame? PushWebExplicitKeyScope(string keyVar)
    {
        if (_webKeyScopes.Count > 0 && !_webKeyScopes[_webKeyScopes.Count - 1].IsExplicitKey)
        {
            KeyScopeFrame shadowed = _webKeyScopes[_webKeyScopes.Count - 1];
            _webKeyScopes[_webKeyScopes.Count - 1] = new KeyScopeFrame(isExplicitKey: true, keyVar);
            return shadowed;
        }

        _webKeyScopes.Add(new KeyScopeFrame(isExplicitKey: true, keyVar));
        return null;
    }

    private void PopWebExplicitKeyScope(KeyScopeFrame? shadowedLoop)
    {
        if (shadowedLoop.HasValue)
        {
            _webKeyScopes[_webKeyScopes.Count - 1] = shadowedLoop.Value;
        }
        else
        {
            _webKeyScopes.RemoveAt(_webKeyScopes.Count - 1);
        }
    }

    private void AppendWebIndent(int spaces)
    {
        for (int i = 0; i < spaces; i++)
        {
            _webBody.Append(' ');
        }
    }
}
