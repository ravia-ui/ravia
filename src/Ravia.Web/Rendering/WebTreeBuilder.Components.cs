using System.Diagnostics.CodeAnalysis;
using System.Globalization;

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
                uint nodeStart = _scratchFrameBuilder.NodeCount;
                child.Render(ref _scratchFrameBuilder, childId);
                if (_scratchFrameBuilder.Arena is { } arena && _scratchFrameBuilder.NodeCount > nodeStart)
                {
                    WebFrameArenaTranslator.TranslateRange(arena, nodeStart, _scratchFrameBuilder.NodeCount, ref this);
                }
            }
        }
        finally
        {
            _componentHost.EndCustomRenderChild(in scope);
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

    private void AppendUIntUtf8(uint value)
    {
        Span<byte> dest = _tree.ReserveUtf8Tail(16, out _);
        if (value.TryFormat(dest, out int written, default, CultureInfo.InvariantCulture))
        {
            _tree.AdvanceUtf8(written);
        }
    }

    private void AppendIntUtf8(int value)
    {
        Span<byte> dest = _tree.ReserveUtf8Tail(16, out _);
        if (value.TryFormat(dest, out int written, default, CultureInfo.InvariantCulture))
        {
            _tree.AdvanceUtf8(written);
        }
    }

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
}
