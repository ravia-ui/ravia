using System.Diagnostics.CodeAnalysis;

namespace Ravia.Web;

public ref partial struct WebTreeBuilder
{
    /// <summary>Reuses an existing mounted child component instance for the current call site.</summary>
    public bool TryGetChild<TChild>(
        ComponentId parentId,
        uint callSiteId,
        uint stableKey,
        [NotNullWhen(true)] out TChild? child,
        out ComponentId childId)
        where TChild : RaviaComponent =>
        _componentHost.TryGetChild(parentId, callSiteId, stableKey, out child, out childId);

    /// <summary>Mounts a newly constructed child component on the owning <see cref="ComponentHost"/>.</summary>
    public ComponentId MountChild(ComponentId parentId, uint callSiteId, uint stableKey, RaviaComponent instance) =>
        _componentHost.MountChild(parentId, callSiteId, stableKey, instance);

    /// <summary>Begins a scoped DI service container for a scoped child component.</summary>
    public RaviaServiceScopeHandle BeginComponentScope(ComponentId ownerId) =>
        _componentHost.BeginComponentScope(ownerId);

    /// <summary>Pushes an active DI service scope for constructor resolution.</summary>
    public void PushActiveScope(in RaviaServiceScopeHandle scope)
    {
        if (scope.Services is not null)
        {
            _componentHost.PushActiveServiceScope(scope.Services);
        }
    }

    /// <summary>Pops the active DI service scope.</summary>
    public void PopActiveScope() => _componentHost.PopActiveServiceScope();

    /// <summary>Mounts a scoped child component along with its owned DI scope.</summary>
    public ComponentId MountScopedChild(ComponentId parentId, uint callSiteId, uint stableKey, RaviaComponent instance, RaviaServiceScopeHandle ownedScope) =>
        _componentHost.MountScopedChild(parentId, callSiteId, stableKey, instance, ownedScope);

    /// <summary>Resolves a required DI service during child construction.</summary>
    public TService GetRequiredService<TService>(Type consumerType)
        where TService : notnull =>
        RaviaServiceLookup.GetRequired<TService>(_componentHost.ActiveServices, consumerType);

    /// <summary>Resolves an optional reference DI service during child construction.</summary>
    public TService? GetOptionalService<TService>()
        where TService : class =>
        RaviaServiceLookup.GetOptional<TService>(_componentHost.ActiveServices);

    /// <summary>Resolves an optional value-type DI service during child construction.</summary>
    public TService? GetOptionalValueService<TService>()
        where TService : struct =>
        RaviaServiceLookup.GetOptionalValue<TService>(_componentHost.ActiveServices);

    /// <summary>Attempts to resolve a DI service during child construction.</summary>
    public bool TryGetService<TService>([MaybeNullWhen(false)] out TService service)
        where TService : notnull
    {
        object? raw = _componentHost.ActiveServices.GetService(typeof(TService));
        if (raw is TService typed)
        {
            service = typed;
            return true;
        }

        service = default;
        return false;
    }

    /// <summary>Pushes a cascading value scope matching native <see cref="FrameBuilder.PushCascadingValue{T}"/>.</summary>
    public CascadingValueScope<T> PushCascadingValue<T>(
        ComponentId ownerId,
        uint callSiteId,
        uint stableKey,
        in T value,
        string? name = null,
        bool isFixed = false) =>
        _componentHost.PushCascadingValue(ownerId, callSiteId, stableKey, in value, name, isFixed);

    /// <summary>Registers a keyed event lambda binding matching native <see cref="FrameBuilder.BindKeyedEvent{TArg}"/>.</summary>
    public void BindKeyedEvent<TArg>(
        ComponentId ownerId,
        uint stableKey,
        ushort slotId,
        UiEventKind kind,
        TArg arg,
        KeyedEventThunk<TArg> thunk) =>
        _componentHost.BindKeyedEvent(ownerId, stableKey, slotId, kind, arg, thunk);

    /// <summary>Registers a context command binding matching native <see cref="FrameBuilder.BindContextCommand"/>.</summary>
    public void BindContextCommand(
        ComponentId ownerId,
        uint stableKey,
        ushort slotId,
        UiEventKind kind,
        UiCommand command) =>
        _componentHost.BindContextCommand(ownerId, stableKey, slotId, kind, command);

    /// <summary>Registers an untyped web fragment thunk for the current frame.</summary>
    public void RegisterWebFragment(in RenderFragment fragment, WebRenderFragmentDelegate webThunk) =>
        _fragments.Register(in fragment, webThunk);

    /// <summary>Registers a typed web fragment thunk for the current frame.</summary>
    public void RegisterWebFragment<TContext>(in RenderFragment<TContext> fragment, WebRenderFragmentDelegate<TContext> webThunk) =>
        _fragments.Register(in fragment, webThunk);

    /// <summary>Invokes an untyped <see cref="RenderFragment"/> using its web thunk or automatic <see cref="FrameArena"/> translation.</summary>
    public void InvokeFragment(in RenderFragment fragment, uint itemKey = 0u)
    {
        if (!fragment.HasValue)
        {
            return;
        }

        ValidateFragmentOwnerMounted(fragment.OwnerId);

        WebUtf8Slice prevCurrent = _currentChildClassHint;
        WebUtf8Slice prevNext = _nextChildClassHint;
        _currentChildClassHint = WebUtf8Slice.Empty;
        _nextChildClassHint = WebUtf8Slice.Empty;
        try
        {
            if (_fragments.TryGet(in fragment, out WebRenderFragmentDelegate? webThunk))
            {
                uint effectiveScope = itemKey == 0u ? fragment.ScopeKey : RaviaKeys.Combine(fragment.ScopeKey, itemKey);
                if (_componentHost.TryGetComponent(fragment.OwnerId, out RaviaComponent? owner))
                {
                    webThunk(owner, ref this, fragment.OwnerId, effectiveScope);
                    return;
                }
            }

            _webHost.MarkFrameReadRawViewportSize();
            uint nodeStart = _scratchFrameBuilder.NodeCount;
            fragment.Invoke(ref _scratchFrameBuilder, itemKey);
            if (_scratchFrameBuilder.Arena is { } arena && _scratchFrameBuilder.NodeCount > nodeStart)
            {
                WebFrameArenaTranslator.TranslateRange(arena, nodeStart, _scratchFrameBuilder.NodeCount, ref this);
            }
        }
        finally
        {
            _currentChildClassHint = prevCurrent;
            _nextChildClassHint = prevNext;
        }
    }

    /// <summary>Invokes a typed <see cref="RenderFragment{TContext}"/> using its web thunk or automatic <see cref="FrameArena"/> translation.</summary>
    public void InvokeFragment<TContext>(in RenderFragment<TContext> fragment, in TContext context, uint itemKey = 0u)
    {
        if (!fragment.HasValue)
        {
            return;
        }

        ValidateFragmentOwnerMounted(fragment.OwnerId);

        WebUtf8Slice prevCurrent = _currentChildClassHint;
        WebUtf8Slice prevNext = _nextChildClassHint;
        _currentChildClassHint = WebUtf8Slice.Empty;
        _nextChildClassHint = WebUtf8Slice.Empty;
        try
        {
            if (_fragments.TryGet(in fragment, out WebRenderFragmentDelegate<TContext>? webThunk))
            {
                uint effectiveScope = itemKey == 0u ? fragment.ScopeKey : RaviaKeys.Combine(fragment.ScopeKey, itemKey);
                if (_componentHost.TryGetComponent(fragment.OwnerId, out RaviaComponent? owner))
                {
                    webThunk(owner, ref this, fragment.OwnerId, effectiveScope, in context);
                    return;
                }
            }

            _webHost.MarkFrameReadRawViewportSize();
            uint nodeStart = _scratchFrameBuilder.NodeCount;
            fragment.Invoke(ref _scratchFrameBuilder, in context, itemKey);
            if (_scratchFrameBuilder.Arena is { } arena && _scratchFrameBuilder.NodeCount > nodeStart)
            {
                WebFrameArenaTranslator.TranslateRange(arena, nodeStart, _scratchFrameBuilder.NodeCount, ref this);
            }
        }
        finally
        {
            _currentChildClassHint = prevCurrent;
            _nextChildClassHint = prevNext;
        }
    }

    private void ValidateFragmentOwnerMounted(ComponentId ownerId)
    {
        if (!ownerId.IsValid)
        {
            throw new ArgumentException("ComponentId must be a valid mounted identifier.", nameof(ownerId));
        }

        if (!_componentHost.IsMounted(ownerId))
        {
            throw new ArgumentException(
                "ComponentId does not refer to a currently mounted component on the attached ComponentHost.",
                nameof(ownerId));
        }
    }

    internal void RenderRootFallback(RaviaComponent rootInstance, ComponentId rootId)
    {
        _webHost.MarkFrameReadRawViewportSize();
        uint nodeStart = _scratchFrameBuilder.NodeCount;
        _scratchFrameBuilder.RenderOwned(rootInstance, rootId);
        if (_scratchFrameBuilder.Arena is { } arena && _scratchFrameBuilder.NodeCount > nodeStart)
        {
            WebFrameArenaTranslator.TranslateRange(arena, nodeStart, _scratchFrameBuilder.NodeCount, ref this);
        }
    }

    internal void CloseScratchRoot(bool unwindingException)
    {
        if (unwindingException)
        {
            if (_scratchFrameBuilder.Arena is { ActiveCanvasScopeSeq: 0u } && _scratchFrameBuilder.Depth > 0)
            {
                _scratchFrameBuilder.CloseBox();
            }

            return;
        }

        if (_scratchFrameBuilder.Depth > 0)
        {
            _scratchFrameBuilder.CloseBox();
        }
        else if (_scratchFrameBuilder.Arena is { ActiveCanvasScopeSeq: not 0u })
        {
            throw new InvalidOperationException(
                "A CanvasScope is still active at the end of the Web scratch frame; dispose the CanvasScope before returning.");
        }
    }

    /// <summary>
    /// Renders a child component via 3 reflection-free tiers:
    /// (1) fast-path <see cref="IRaviaWebRenderable"/>,
    /// (2) registered typed adapter (<see cref="RaviaWebHost.RegisterAdapter{TComponent}"/>),
    /// (3) automatic <see cref="FrameArena"/> fallback translation.
    /// </summary>
    public void RenderChild(
        RaviaComponent child,
        ComponentId childId,
        bool paramsChanged,
        bool forceRender = false)
    {
        _ = forceRender;
        WebUtf8Slice prevCurrentHint = _currentChildClassHint;
        _currentChildClassHint = _nextChildClassHint;
        _nextChildClassHint = WebUtf8Slice.Empty;

        TextDirection childExplicitDir = _tree.ActiveChildExplicitDirection;
        _tree.ActiveChildExplicitDirection = TextDirection.Inherit;
        int nodeCountBeforeChild = _tree.NodeCount;
        int parentBeforeChild = _tree.CurrentParentIndex;

        _componentHost.BeginCustomRenderChild(child, childId, paramsChanged, ref _scratchFrameBuilder, out ComponentHost.CustomRenderChildScope scope);
        try
        {
            if (child is IRaviaWebRenderable webRenderable)
            {
                webRenderable.RenderWeb(ref this, childId);
            }
            else if (_webHost.TryInvokeAdapter(child, ref this, childId))
            {
                // Rendered by registered zero-reflection adapter (e.g., Link, NavLink, Video, MapView).
            }
            else
            {
                _webHost.MarkFrameReadRawViewportSize();
                uint nodeStart = _scratchFrameBuilder.NodeCount;
                _scratchFrameBuilder.RenderOwned(child, childId);
                if (_scratchFrameBuilder.Arena is { } arena && _scratchFrameBuilder.NodeCount > nodeStart)
                {
                    WebFrameArenaTranslator.TranslateRange(arena, nodeStart, _scratchFrameBuilder.NodeCount, ref this);
                }
            }

            if (childExplicitDir is TextDirection.Ltr or TextDirection.Rtl)
            {
                Span<WebNode> nodes = _tree.NodesMutable;
                for (int i = nodeCountBeforeChild; i < nodes.Length; i++)
                {
                    if (nodes[i].ParentIndex == parentBeforeChild && nodes[i].TextDirection == TextDirection.Inherit)
                    {
                        nodes[i].TextDirection = childExplicitDir;
                    }
                }
            }
        }
        finally
        {
            _componentHost.EndCustomRenderChild(in scope);
            _tree.ActiveChildExplicitDirection = childExplicitDir;
            _currentChildClassHint = prevCurrentHint;
        }
    }

    /// <summary>Provides access to the scratch <see cref="FrameBuilder"/> for typed adapters inspecting child subtrees.</summary>
    public void RenderFragmentIntoScratch(in RenderFragment fragment, out FrameArena? arena, out uint nodeStart, out uint nodeEnd)
    {
        nodeStart = _scratchFrameBuilder.NodeCount;
        fragment.Invoke(ref _scratchFrameBuilder);
        nodeEnd = _scratchFrameBuilder.NodeCount;
        arena = _scratchFrameBuilder.Arena;
    }

    private WebUtf8Slice ExtractBracketDimensionStyle(ReadOnlySpan<byte> cssClass)
    {
        // When compile-time generated CSS is active (or responsive/state ':' variants are present),
        // let stylesheet rules win instead of emitting inline styles with specificity (1,0,0,0).
        if (cssClass.IsEmpty ||
            cssClass.IndexOf((byte)'[') < 0 ||
            RaviaWebCssRegistry.HasRegisteredCss ||
            cssClass.IndexOf((byte)':') >= 0)
        {
            return WebUtf8Slice.Empty;
        }

        int startOffset = _tree.Utf8Length;
        int pos = 0;
        while (pos < cssClass.Length)
        {
            while (pos < cssClass.Length && cssClass[pos] == (byte)' ') pos++;
            int tokStart = pos;
            while (pos < cssClass.Length && cssClass[pos] != (byte)' ') pos++;
            ReadOnlySpan<byte> tok = cssClass.Slice(tokStart, pos - tokStart);
            if (tok.Length < 5 || tok[tok.Length - 1] != (byte)']')
            {
                continue;
            }

            if (tok.StartsWith("w-["u8))
            {
                _ = _tree.AppendUtf8("width:"u8);
                _ = _tree.AppendUtf8(tok.Slice(3, tok.Length - 4));
                _ = _tree.AppendUtf8(";"u8);
            }
            else if (tok.StartsWith("h-["u8))
            {
                _ = _tree.AppendUtf8("height:"u8);
                _ = _tree.AppendUtf8(tok.Slice(3, tok.Length - 4));
                _ = _tree.AppendUtf8(";"u8);
            }
            else if (tok.StartsWith("min-w-["u8))
            {
                _ = _tree.AppendUtf8("min-width:"u8);
                _ = _tree.AppendUtf8(tok.Slice(7, tok.Length - 8));
                _ = _tree.AppendUtf8(";"u8);
            }
            else if (tok.StartsWith("min-h-["u8))
            {
                _ = _tree.AppendUtf8("min-height:"u8);
                _ = _tree.AppendUtf8(tok.Slice(7, tok.Length - 8));
                _ = _tree.AppendUtf8(";"u8);
            }
            else if (tok.StartsWith("max-w-["u8))
            {
                _ = _tree.AppendUtf8("max-width:"u8);
                _ = _tree.AppendUtf8(tok.Slice(7, tok.Length - 8));
                _ = _tree.AppendUtf8(";"u8);
            }
            else if (tok.StartsWith("max-h-["u8))
            {
                _ = _tree.AppendUtf8("max-height:"u8);
                _ = _tree.AppendUtf8(tok.Slice(7, tok.Length - 8));
                _ = _tree.AppendUtf8(";"u8);
            }
        }

        int len = _tree.Utf8Length - startOffset;
        return len > 0 ? new WebUtf8Slice(startOffset, len) : WebUtf8Slice.Empty;
    }

    private WebUtf8Slice AppendAnchorNameStyle(WebUtf8Slice existing, uint anchorKey)
    {
        ReadOnlySpan<byte> prev = _tree.GetSlice(existing);
        if (prev.IndexOf("anchor-name:"u8) >= 0)
        {
            return existing;
        }

        int start = _tree.Utf8Length;
        if (!prev.IsEmpty)
        {
            int prevLen = prev.Length;
            _ = _tree.ReserveUtf8Tail(prevLen + 48, out _);
            _tree.GetSlice(existing).CopyTo(_tree.ReserveUtf8Tail(prevLen, out _));
            _tree.AdvanceUtf8(prevLen);
        }

        _ = _tree.AppendUtf8("anchor-name:--ravia-a-"u8);
        AppendUIntUtf8(anchorKey);
        _ = _tree.AppendUtf8(";"u8);
        return new WebUtf8Slice(start, _tree.Utf8Length - start);
    }

    private WebUtf8Slice BuildOverlayAnchorStyle(uint anchorKey, OverlayPlacement placement, short offsetPx)
    {
        int start = _tree.Utf8Length;
        if (anchorKey != 0u)
        {
            _ = _tree.AppendUtf8("position-anchor:--ravia-a-"u8);
            AppendUIntUtf8(anchorKey);
            _ = _tree.AppendUtf8(";"u8);
        }

        ReadOnlySpan<byte> area = placement switch
        {
            OverlayPlacement.TopStart => "top span-right"u8,
            OverlayPlacement.TopCenter => "top center"u8,
            OverlayPlacement.TopEnd => "top span-left"u8,
            OverlayPlacement.BottomStart or OverlayPlacement.None => "bottom span-right"u8,
            OverlayPlacement.BottomCenter => "bottom center"u8,
            OverlayPlacement.BottomEnd => "bottom span-left"u8,
            OverlayPlacement.LeftCenter => "left center"u8,
            OverlayPlacement.RightCenter => "right center"u8,
            _ => "bottom span-right"u8,
        };
        _ = _tree.AppendUtf8("position-area:"u8);
        _ = _tree.AppendUtf8(area);
        _ = _tree.AppendUtf8(";margin:"u8);
        AppendIntUtf8(offsetPx);
        _ = _tree.AppendUtf8("px;"u8);
        return new WebUtf8Slice(start, _tree.Utf8Length - start);
    }

    private void AppendUIntUtf8(uint value) => _tree.AppendUIntUtf8(value);

    private void AppendIntUtf8(int value) => _tree.AppendIntUtf8(value);

    internal static ulong ComputeFnv1a(ReadOnlySpan<byte> bytes, ulong seed = 14695981039346656037UL)
    {
        ulong hash = seed;
        for (int i = 0; i < bytes.Length; i++)
        {
            hash ^= bytes[i];
            hash *= 1099511628211UL;
        }

        return hash;
    }

    /// <summary>
    /// Attaches WAI-ARIA v2 semantic role, states, heading level, UTF-8 value, table cell metadata,
    /// and explicit <c>tabindex</c> to <paramref name="nodeIndex"/> with <c>0 B</c> GC allocation.
    /// </summary>
    public void SetNodeSemantics(
        int nodeIndex,
        AccessibilityRole role,
        AccessibilityStates states = AccessibilityStates.None,
        byte headingLevel = 0,
        ReadOnlySpan<byte> valueUtf8 = default,
        bool hasTableInfo = false,
        in AccessibilityTableCellInfo tableInfo = default,
        short tabIndex = WebNode.DefaultTabIndex,
        ReadOnlySpan<byte> customRoleUtf8 = default)
    {
        if ((uint)nodeIndex >= (uint)_tree.NodeCount)
        {
            return;
        }

        ref WebNode node = ref _tree.GetNodeRef(nodeIndex);
        node.HasSemanticRole = true;
        node.SemanticRole = role;
        node.SemanticStates |= states;
        node.HeadingLevel = headingLevel <= 6 ? headingLevel : (byte)6;
        if (!valueUtf8.IsEmpty)
        {
            node.AriaValueUtf8 = _tree.AppendUtf8(valueUtf8);
        }

        if (hasTableInfo)
        {
            node.HasTableInfo = true;
            node.TableInfo = tableInfo;
        }

        if (tabIndex != WebNode.DefaultTabIndex)
        {
            node.HasTabIndex = true;
            node.TabIndex = tabIndex;
        }

        if (!customRoleUtf8.IsEmpty)
        {
            node.CustomRoleUtf8 = _tree.AppendUtf8(customRoleUtf8);
        }
    }

    /// <summary>
    /// Attaches numeric WAI-ARIA range attributes (<c>aria-valuemin</c>, <c>aria-valuemax</c>, and
    /// <c>aria-valuenow</c> when <paramref name="valueNow"/> is finite) to <paramref name="nodeIndex"/> (<c>0 B</c> GC).
    /// </summary>
    public void SetNodeAriaRange(int nodeIndex, float valueMin, float valueMax, float valueNow = float.NaN)
    {
        if ((uint)nodeIndex >= (uint)_tree.NodeCount)
        {
            return;
        }

        ref WebNode node = ref _tree.GetNodeRef(nodeIndex);
        node.HasAriaRange = true;
        node.AriaValueMin = valueMin;
        node.AriaValueMax = valueMax;
        node.AriaValueNow = valueNow;
    }

    /// <summary>
    /// Attaches <c>aria-orientation</c> (<c>1</c>=horizontal, <c>2</c>=vertical), <c>aria-haspopup</c>,
    /// and <c>aria-controls</c> to <paramref name="nodeIndex"/> with <c>0 B</c> GC allocation.
    /// </summary>
    public void SetNodeAriaExtras(
        int nodeIndex,
        byte orientation = 0,
        ReadOnlySpan<byte> hasPopupUtf8 = default,
        ReadOnlySpan<byte> controlsUtf8 = default)
    {
        if ((uint)nodeIndex >= (uint)_tree.NodeCount)
        {
            return;
        }

        ref WebNode node = ref _tree.GetNodeRef(nodeIndex);
        if (orientation != 0)
        {
            node.AriaOrientation = orientation;
        }

        if (!hasPopupUtf8.IsEmpty)
        {
            node.AriaHasPopupUtf8 = _tree.AppendUtf8(hasPopupUtf8);
        }

        if (!controlsUtf8.IsEmpty)
        {
            node.AriaControlsUtf8 = _tree.AppendUtf8(controlsUtf8);
        }
    }

    /// <summary>Merges explicit browser event-delegation flags onto <paramref name="nodeIndex"/> (<c>0 B</c> GC).</summary>
    public void SetNodeEventMask(int nodeIndex, WebEventMask mask)
    {
        if ((uint)nodeIndex >= (uint)_tree.NodeCount)
        {
            return;
        }

        ref WebNode node = ref _tree.GetNodeRef(nodeIndex);
        node.HasEventMask = true;
        node.EventMask |= mask;
    }

    /// <summary>Appends an inline CSS declaration slice onto <paramref name="nodeIndex"/> without clobbering existing inline styles (<c>0 B</c> GC).</summary>
    public void AppendNodeInlineStyle(int nodeIndex, WebUtf8Slice styleSlice) =>
        _tree.AppendNodeInlineStyle(nodeIndex, styleSlice);

    /// <summary>Appends raw UTF-8 inline CSS declarations onto <paramref name="nodeIndex"/> without clobbering existing inline styles (<c>0 B</c> GC).</summary>
    public void AppendNodeInlineStyle(int nodeIndex, ReadOnlySpan<byte> styleUtf8)
    {
        if (!styleUtf8.IsEmpty)
        {
            _tree.AppendNodeInlineStyle(nodeIndex, _tree.AppendUtf8(styleUtf8));
        }
    }

    private static readonly Style s_defaultCanvasStyle = Style.Default;

    /// <summary>
    /// Opens a scratch zero-GC <see cref="CanvasDrawContext"/> for a semantic HTML <c>&lt;Canvas&gt;</c>
    /// element so <c>OnPaint</c> draw lists replay crisply onto native HTML <c>&lt;canvas&gt;</c> at HiDPI.
    /// </summary>
    public CanvasDrawContext BeginCanvas2D(
        out uint scratchNodeIndex,
        out float logicalWidth,
        out float logicalHeight,
        uint componentId = 0,
        uint stableKey = 0)
    {
        return _scratchFrameBuilder.BeginCanvas(
            in s_defaultCanvasStyle,
            out scratchNodeIndex,
            out logicalWidth,
            out logicalHeight,
            componentId,
            stableKey);
    }

    /// <summary>
    /// Commits <paramref name="ctx"/>'s draw commands and attaches the encoded v1 binary 2D canvas
    /// stream + content hash onto <paramref name="canvasWebNodeIndex"/> with <c>0 B</c> steady-state GC.
    /// </summary>
    public void CommitCanvas2D(int canvasWebNodeIndex, uint scratchNodeIndex, scoped CanvasDrawContext ctx)
    {
        _scratchFrameBuilder.CommitCanvasCommands(scratchNodeIndex, ctx);
        _scratchFrameBuilder.EndCanvas();
        if (_scratchFrameBuilder.Arena is { } arena)
        {
            AttachCanvasCommandsFromArena(canvasWebNodeIndex, arena, scratchNodeIndex);
        }
    }

    internal unsafe void AttachCanvasCommandsFromArena(int canvasWebNodeIndex, FrameArena arena, uint arenaNodeIndex)
    {
        if ((uint)canvasWebNodeIndex >= (uint)_tree.NodeCount || arenaNodeIndex == ElementNode.NoneIndex)
        {
            return;
        }

        FramePacket packet = arena.BuildPacket();
        if (arenaNodeIndex >= packet.NodeCount || packet.NodeExtIndices == null || packet.NodeExts == null)
        {
            return;
        }

        uint extIdx = packet.NodeExtIndices[arenaNodeIndex];
        if (extIdx == 0 || extIdx > packet.NodeExtCount)
        {
            return;
        }

        NodeExt* ext = packet.NodeExts + (extIdx - 1);
        if (ext->CanvasCmdCount == 0)
        {
            return;
        }

        uint cmdStart = ext->CanvasCmdStart;
        uint cmdEnd = Math.Min(cmdStart + ext->CanvasCmdCount, packet.CanvasCommandCount);
        ThemePalette palette = _webHost.IsDarkTheme ? ThemePalettes.Dark : ThemePalettes.Light;
        float osTextScale = _webHost.AccessibilityPreferences.OsTextScale;
        WebCanvas2DEncoder encoder = _webHost.CanvasEncoder;
        if (!encoder.Encode(in packet, cmdStart, cmdEnd, in palette, osTextScale, out ulong contentHash, out bool usedThemeColor))
        {
            return;
        }

        if (usedThemeColor)
        {
            _webHost.MarkFrameHasThemeDependentCanvas();
        }

        ReadOnlySpan<byte> encoded = encoder.EncodedBytes;
        if (encoded.Length > ushort.MaxValue)
        {
            return;
        }

        ref WebNode node = ref _tree.GetNodeRef(canvasWebNodeIndex);
        node.SecondaryPayloadUtf8 = _tree.AppendUtf8(encoded);
        node.DeclarativeHash = contentHash;
    }
}
