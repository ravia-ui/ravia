using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Ravia;

/// <summary>
/// Internal mutable value-type backing state for <see cref="FrameBuilder"/>, allowing
/// <see cref="FluentFrameBuilder"/> and <see cref="FrameContainerScope"/> to hold a GC-tracked
/// <c>ref FrameBuilderState</c> field without violating C# <c>CS9050</c> (ref field to ref struct).
/// </summary>
internal unsafe partial struct FrameBuilderState
{
    private const int MaxScrollDepth = 8;
    private static readonly SafeAreaInsets ZeroSafeArea = SafeAreaInsets.Zero;

    private readonly FrameArena _arena;
    private readonly ElementNode* _nodes;
    private readonly byte* _utf8Base;
    private readonly VisualEffect* _visualEffects;
    private readonly RippleEffect* _ripples;
    private readonly ushort* _nodeExtIndices;
    private readonly NodeExt* _nodeExts;
    private readonly RichTextSpan* _richTextSpans;
    private readonly ImageCrop* _imageCrops;
    private readonly GradientSpec* _gradients;
    private readonly CanvasCommand* _canvasCommands;
    private readonly CanvasPoint* _canvasPoints;
    private readonly ushort* _nodeEffectIndices;
    private readonly NodeEffectExt* _nodeEffects;
    private readonly ExtraShadow* _extraShadows;
    private readonly NodeLayoutExt* _nodeLayoutExts;
    private readonly GpuFxDescriptor* _fxDescriptors;
    private readonly InnerShadow* _innerShadows;
    private readonly LightSceneDesc* _lightScenes;
    private readonly LightSource* _lightSources;
    private readonly LightOccluder* _lightOccluders;
    private readonly uint _generation;
    private InteractionSnapshot _interaction;
    private IComponentHost? _componentHost;
    private ContainerFrameStack _stack;
    private ScrollScopeStack _scrollStack;
    private int _depth;
    private int _scrollDepth;
    private int _scrollOverflowDepth;
    private int _skippedDepth;
    private int _suppressInteractionDepth;
    private ulong _rtlStackMask;
    private ulong _explicitDirMask;
    private ulong _autoDirMask;
    private int _dirDepth;
    private int _dirOverflowDepth;
    private uint _nodeCount;
    private uint _utf8ByteCount;
    private uint _visualEffectCount;
    private uint _rippleCount;
    private uint _nodeExtCount;
    private uint _richTextSpanCount;
    private uint _imageCropCount;
    private uint _gradientCount;
    private uint _canvasCommandCount;
    private uint _canvasPointCount;
    private uint _nodeEffectCount;
    private uint _extraShadowCount;
    private uint _fxDescriptorCount;
    private uint _innerShadowCount;
    private uint _lightSceneCount;
    private uint _lightSourceCount;
    private uint _lightOccluderCount;
    private int _heroRouteDepth;
    private int _heroRouteOverflowDepth;
    private HeroRouteContext _heroRoute0;
    private HeroRouteContext _heroRoute1;
    private HeroRouteContext _heroRoute2;
    private HeroRouteContext _heroRoute3;
    private uint _rootNodeIndex;
    private bool _truncated;
    private bool _hasOverlays;
    private bool _inRichText;
    private bool _richTextOverflowed;
    private bool _isHtmlFallback;
    private Style _richTextStyle;
    private NodeExt _richTextExt;
    private uint _richTextComponentId;
    private uint _richTextStableKey;
    private InteractionFlags _richTextInteraction;
    private ushort _richTextEventSlotId;
    private uint _richTextUtf8Start;
    private uint _richTextSpanStart;
    private uint _pendingRichTextSpanCount;
    private RenderOwner _owner;
    private uint _activeCanvasScopeSeq;
    private uint _activeCanvasScopeRevision;
    private StyleTargetId _currentStyleTarget;
    private byte _styleScopeDepth;
    private bool _styleScopeOverflowed;
    private ulong _styleScopeFingerprint;
    private uint _styleScopeToken;
    private uint _styleScopeSeq;

    internal FrameBuilderState(
        FrameArena arena,
        uint generation,
        scoped in InteractionSnapshot interaction = default,
        IComponentHost? componentHost = null)
    {
        _arena = arena;
        _nodes = arena.GetActiveNodesPointer();
        _utf8Base = arena.GetActiveUtf8Pointer();
        _visualEffects = arena.GetActiveVisualEffectsPointer();
        _ripples = arena.GetActiveRipplesPointer();
        _nodeExtIndices = arena.GetActiveNodeExtIndicesPointer();
        _nodeExts = arena.GetActiveNodeExtsPointer();
        _richTextSpans = arena.GetActiveRichTextSpansPointer();
        _imageCrops = arena.GetActiveImageCropsPointer();
        _gradients = arena.GetActiveGradientsPointer();
        _canvasCommands = arena.GetActiveCanvasCommandsPointer();
        _canvasPoints = arena.GetActiveCanvasPointsPointer();
        _nodeEffectIndices = arena.GetActiveNodeEffectIndicesPointer();
        _nodeEffects = arena.GetActiveNodeEffectsPointer();
        _extraShadows = arena.GetActiveExtraShadowsPointer();
        _nodeLayoutExts = arena.GetActiveNodeLayoutExtsPointer();
        _fxDescriptors = arena.GetActiveFxDescriptorsPointer();
        _innerShadows = arena.GetActiveInnerShadowsPointer();
        _lightScenes = arena.GetActiveLightScenesPointer();
        _lightSources = arena.GetActiveLightSourcesPointer();
        _lightOccluders = arena.GetActiveLightOccludersPointer();
        _generation = generation;
        _interaction = interaction;
        _componentHost = componentHost;
        _stack = default;
        _scrollStack = default;
        _depth = 0;
        _scrollDepth = 0;
        _scrollOverflowDepth = 0;
        _skippedDepth = 0;
        _suppressInteractionDepth = 0;
        _rtlStackMask = arena.EffectiveFrameRtl ? 1UL : 0UL;
        _explicitDirMask = 0UL;
        _autoDirMask = 0UL;
        _dirDepth = 0;
        _dirOverflowDepth = 0;
        _nodeCount = 0;
        _utf8ByteCount = 0;
        _visualEffectCount = 0;
        _rippleCount = 0;
        _nodeExtCount = 0;
        _richTextSpanCount = 0;
        _imageCropCount = 0;
        _gradientCount = 0;
        _canvasCommandCount = 0;
        _canvasPointCount = 0;
        _nodeEffectCount = 0;
        _extraShadowCount = 0;
        _fxDescriptorCount = 0;
        _innerShadowCount = 0;
        _lightSceneCount = 0;
        _lightSourceCount = 0;
        _lightOccluderCount = 0;
        _heroRouteDepth = 0;
        _heroRouteOverflowDepth = 0;
        _heroRoute0 = default;
        _heroRoute1 = default;
        _heroRoute2 = default;
        _heroRoute3 = default;
        _rootNodeIndex = ElementNode.NoneIndex;
        _truncated = false;
        _hasOverlays = false;
        _owner = default;
        _activeCanvasScopeSeq = 0u;
        _activeCanvasScopeRevision = 0u;
    }

    internal readonly uint NodeCount => _nodeCount;
    internal readonly uint Utf8ByteCount => _utf8ByteCount;
    internal readonly uint VisualEffectCount => _visualEffectCount;
    internal readonly uint RippleCount => _rippleCount;
    internal readonly int Depth => _depth;
    internal readonly bool Truncated => _truncated;
    internal readonly InteractionSnapshot Interaction => _interaction;
    internal readonly IComponentHost? ComponentHost => _componentHost;

    internal readonly ref readonly SafeAreaInsets SafeAreaInsets =>
        ref (_arena is not null ? ref _arena.SafeAreaInsets : ref ZeroSafeArea);

    internal readonly byte* Utf8BasePointer =>
        _arena is not null && _arena.IsBuilderActive(_generation) ? _utf8Base : null;

    internal readonly FrameArena? Arena => _arena;
    internal readonly uint Generation => _generation;

    internal readonly bool CanAcceptText =>
        _arena is not null &&
        _arena.IsBuilderActive(_generation) &&
        _skippedDepth == 0 &&
        !(_depth == 0 && _rootNodeIndex != ElementNode.NoneIndex);

    internal void AttachContext(scoped in InteractionSnapshot interaction, IComponentHost? componentHost = null)
    {
        EnsureActive();
        _interaction = interaction;
        _componentHost = componentHost;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal readonly bool IsHovered(uint componentId, uint stableKey) =>
        _interaction.IsHovered(componentId, stableKey);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal readonly bool IsPressed(uint componentId, uint stableKey) =>
        _interaction.IsPressed(componentId, stableKey);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal readonly bool IsFocused(uint componentId, uint stableKey) =>
        _interaction.IsFocused(componentId, stableKey);

    internal readonly FocusRingMode FocusRingMode =>
        _componentHost?.FocusRingMode ?? FocusRingMode.Always;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal readonly bool ShouldShowFocusRing(uint componentId, uint stableKey)
    {
        if (!_interaction.IsFocused(componentId, stableKey))
        {
            return false;
        }

        return FocusRingMode switch
        {
            FocusRingMode.Always => true,
            FocusRingMode.KeyboardOnly => _interaction.IsKeyboardFocus,
            _ => false,
        };
    }

    internal readonly float UseSpring(
        ComponentId ownerId,
        uint key,
        float target,
        in SpringConfig config,
        out bool isAnimating)
    {
        EnsureActive();
        if (_componentHost is null)
        {
            isAnimating = false;
            return float.IsFinite(target) ? target : 0f;
        }

        return _componentHost.Animations.UseSpring(ownerId, key, target, in config, out isAnimating);
    }

    // CoreCLR can rebuild the generic virtual dispatch cache on the first frame after
    // a collectible assembly unloads. Call generic methods directly on the sealed host
    // and retain interface dispatch for custom hosts.
    internal readonly bool TryGetChild<TChild>(
        ComponentId parentId,
        uint callSiteId,
        uint stableKey,
        [NotNullWhen(true)] out TChild? child,
        out ComponentId childId)
        where TChild : RaviaComponent
    {
        EnsureActive();
        IComponentHost host = RequireComponentHost();
        return host is ComponentHost concrete
            ? concrete.TryGetChild(parentId, callSiteId, stableKey, out child, out childId)
            : host.TryGetChild(parentId, callSiteId, stableKey, out child, out childId);
    }

    internal readonly ComponentId MountChild(
        ComponentId parentId,
        uint callSiteId,
        uint stableKey,
        RaviaComponent instance)
    {
        EnsureActive();
        IComponentHost host = RequireComponentHost();
        return host.MountChild(parentId, callSiteId, stableKey, instance);
    }

    internal readonly float ReadViewportWidth()
    {
        _componentHost?.NotifyViewportSizeRead();
        return _arena?.LogicalWidth ?? 0f;
    }

    internal readonly float ReadViewportHeight()
    {
        _componentHost?.NotifyViewportSizeRead();
        return _arena?.LogicalHeight ?? 0f;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal readonly bool IsBreakpointActive(ResponsiveBreakpoints breakpoint)
    {
        _componentHost?.NotifyBreakpointRead();
        return _arena is not null && (_arena.ActiveBreakpoints & breakpoint) == breakpoint;
    }

    internal readonly CascadingValueScope<T> PushCascadingValue<T>(
        ComponentId ownerId,
        uint callSiteId,
        uint stableKey,
        in T value,
        string? name,
        bool isFixed)
    {
        EnsureActive();
        if (_componentHost is ComponentHost concrete)
        {
            return concrete.PushCascadingValue(ownerId, callSiteId, stableKey, in value, name, isFixed);
        }

        return _componentHost is not null
            ? _componentHost.PushCascadingValue(ownerId, callSiteId, stableKey, in value, name, isFixed)
            : default;
    }

    internal readonly bool TryReadCascadingValue<T>(string? name, out T value)
    {
        EnsureActive();
        if (_componentHost is ComponentHost concrete)
        {
            return concrete.TryReadCascadingValue(name, out value);
        }

        if (_componentHost is not null)
        {
            return _componentHost.TryReadCascadingValue(name, out value);
        }

        value = default!;
        return false;
    }

    internal readonly LayoutBox BeginLayoutBox(ComponentId ownerId, uint stableKey, uint nodeIndex)
    {
        EnsureActive();
        LayoutBox settled = default;
        if (_componentHost is not null && ownerId.IsValid)
        {
            _ = _componentHost.TryGetSettledLayoutBox(ownerId, out settled, stableKey);
            if (nodeIndex != ElementNode.NoneIndex)
            {
                _componentHost.RegisterLayoutSettleWaiter(ownerId, nodeIndex, settled.Width, settled.Height, stableKey);
            }
        }

        return settled;
    }

    internal readonly void BindKeyedEvent<TArg>(
        ComponentId ownerId,
        uint stableKey,
        ushort slotId,
        UiEventKind kind,
        TArg arg,
        KeyedEventThunk<TArg> thunk)
    {
        EnsureActive();
        if (_componentHost is ComponentHost concrete)
        {
            concrete.BindKeyedEvent(ownerId, stableKey, slotId, kind, arg, thunk);
        }
        else
        {
            _componentHost?.BindKeyedEvent(ownerId, stableKey, slotId, kind, arg, thunk);
        }
    }

    internal readonly void BindContextCommand(
        ComponentId ownerId,
        uint stableKey,
        ushort slotId,
        UiEventKind kind,
        UiCommand command)
    {
        EnsureActive();
        _componentHost?.BindContextCommand(ownerId, stableKey, slotId, kind, command);
    }

    internal readonly void RegisterLayoutSettleWaiter(
        ComponentId ownerId,
        uint nodeIndex,
        float expectedWidth,
        float expectedHeight)
    {
        EnsureActive();
        _componentHost?.RegisterLayoutSettleWaiter(ownerId, nodeIndex, expectedWidth, expectedHeight);
    }

    internal readonly bool TryGetSettledLayoutSize(ComponentId ownerId, out float width, out float height)
    {
        EnsureActive();
        if (_componentHost is not null)
        {
            return _componentHost.TryGetSettledLayoutSize(ownerId, out width, out height);
        }

        width = 0f;
        height = 0f;
        return false;
    }

    internal uint OpenRow(
        in Style style,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot,
        RippleColorMode rippleColorMode = RippleColorMode.Auto)
    {
        EnsureActive();
        Style rowStyle = style;
        ApplyDiagnosticsOverrideIfAny(componentId, stableKey, ref rowStyle);
        if (!rowStyle.IsGrid && rowStyle.Direction != FlexDirection.RowReverse)
        {
            rowStyle.Direction = FlexDirection.Row;
        }

        return OpenContainer(in rowStyle, componentId, stableKey, interaction, eventSlotId, rippleColorMode: rippleColorMode, skipDiagnosticsPatch: true);
    }

    internal uint OpenCol(
        in Style style,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot,
        RippleColorMode rippleColorMode = RippleColorMode.Auto)
    {
        EnsureActive();
        Style colStyle = style;
        ApplyDiagnosticsOverrideIfAny(componentId, stableKey, ref colStyle);
        if (!colStyle.IsGrid && colStyle.Direction != FlexDirection.ColumnReverse)
        {
            colStyle.Direction = FlexDirection.Column;
        }

        return OpenContainer(in colStyle, componentId, stableKey, interaction, eventSlotId, rippleColorMode: rippleColorMode, skipDiagnosticsPatch: true);
    }

    internal uint OpenBox(
        in Style style,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot,
        RippleColorMode rippleColorMode = RippleColorMode.Auto) =>
        OpenContainer(in style, componentId, stableKey, interaction, eventSlotId, rippleColorMode: rippleColorMode);

    internal uint OpenButton(
        in Style style,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
        ushort eventSlotId = ElementNode.NoEventSlot,
        bool applyDefaultFocusRing = true,
        RippleColorMode rippleColorMode = RippleColorMode.Auto)
    {
        EnsureActive();
        Style buttonStyle = style;
        ApplyDiagnosticsOverrideIfAny(componentId, stableKey, ref buttonStyle);
        buttonStyle.Flags |= StyleFlags.RoleButton;
        if (applyDefaultFocusRing &&
            (interaction & InteractionFlags.Focusable) != 0 &&
            ShouldShowFocusRing(componentId, stableKey))
        {
            buttonStyle.ShadowOffsetX = 0f;
            buttonStyle.ShadowOffsetY = 0f;
            buttonStyle.ShadowBlur = 0f;
            buttonStyle.ShadowSpread = 2f;
            buttonStyle.ShadowColor = ColorToken.FromTheme(ThemeColorId.FocusRing);
        }

        return OpenContainer(in buttonStyle, componentId, stableKey, interaction, eventSlotId, rippleColorMode: rippleColorMode, skipDiagnosticsPatch: true);
    }

    internal void SetAccessibilityLabel(uint nodeIndex, uint componentId, uint stableKey, string? label)
    {
        EnsureActive();
        if (_componentHost is null || nodeIndex == ElementNode.NoneIndex)
        {
            return;
        }

        _componentHost.AccessibilityMetadata.SetLabel(
            new ComponentId(componentId),
            stableKey,
            nodeIndex,
            label,
            _componentHost.CurrentFrame);
    }

    internal void CloseContainer()
    {
        EnsureActive();
        if (_skippedDepth > 0)
        {
            _skippedDepth--;
            return;
        }

        if (_depth <= 0)
        {
            throw new InvalidOperationException("Cannot close container when no container is open.");
        }

        _depth--;
    }

    internal uint Box(
        in Style style,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot,
        RippleColorMode rippleColorMode = RippleColorMode.Auto)
    {
        EnsureActive();
        if (_skippedDepth > 0)
        {
            _truncated = true;
            return ElementNode.NoneIndex;
        }

        return EmitNode(
            ElementKind.Container,
            in style,
            0,
            0,
            componentId,
            stableKey,
            interaction,
            eventSlotId,
            rippleColorMode: rippleColorMode);
    }

    internal uint Text(
        in Style style,
        ReadOnlySpan<byte> utf8Text,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot)
    {
        EnsureActive();
        if (_skippedDepth > 0 || (_depth == 0 && _rootNodeIndex != ElementNode.NoneIndex))
        {
            _truncated = true;
            return ElementNode.NoneIndex;
        }

        uint offset = _utf8ByteCount;
        uint length = 0;

        if (!utf8Text.IsEmpty)
        {
            uint remaining = (uint)FrameArena.Utf8CapacityBytes - _utf8ByteCount;
            if ((uint)utf8Text.Length > remaining)
            {
                _truncated = true;
                return ElementNode.NoneIndex;
            }

            utf8Text.CopyTo(new Span<byte>(_utf8Base + offset, utf8Text.Length));
            length = (uint)utf8Text.Length;
            _utf8ByteCount = offset + length;
        }

        uint nodeIndex = EmitNode(ElementKind.Text, in style, offset, length, componentId, stableKey, interaction, eventSlotId);
        if (nodeIndex == ElementNode.NoneIndex)
        {
            _utf8ByteCount = offset;
            _arena.SyncCounts(_nodeCount, _utf8ByteCount, _rootNodeIndex);
        }

        return nodeIndex;
    }

    internal uint Text(
        in Style style,
        scoped ArenaInterpolatedStringHandler handler,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot)
    {
        EnsureActive();
        if (_skippedDepth > 0 || (_depth == 0 && _rootNodeIndex != ElementNode.NoneIndex))
        {
            _truncated = true;
            _arena.SyncCounts(_nodeCount, _utf8ByteCount, _rootNodeIndex);
            return ElementNode.NoneIndex;
        }

        if (!handler.MatchesCursor(in this))
        {
            throw new InvalidOperationException("ArenaInterpolatedStringHandler does not match the active FrameBuilder cursor.");
        }

        if (handler.Overflowed)
        {
            _truncated = true;
            _arena.SyncCounts(_nodeCount, _utf8ByteCount, _rootNodeIndex);
            return ElementNode.NoneIndex;
        }

        uint offset = handler.StartOffset;
        uint length = handler.Length;
        _utf8ByteCount = handler.EndOffset;
        uint nodeIndex = EmitNode(ElementKind.Text, in style, offset, length, componentId, stableKey, interaction, eventSlotId);
        if (nodeIndex == ElementNode.NoneIndex)
        {
            _utf8ByteCount = offset;
            _arena.SyncCounts(_nodeCount, _utf8ByteCount, _rootNodeIndex);
        }

        return nodeIndex;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal readonly void EnsureActive()
    {
        EnsureArenaActive();
        EnsureNotInCanvasScope();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal readonly IComponentHost RequireComponentHost() =>
        _componentHost ?? throw new InvalidOperationException(
            "No IComponentHost is attached to FrameBuilder. Call AttachContext or pass a host to FrameArena.BeginFrame.");

    private uint OpenContainer(
        in Style style,
        uint componentId,
        uint stableKey,
        InteractionFlags interaction,
        ushort eventSlotId,
        float scrollOffsetX = 0f,
        float scrollOffsetY = 0f,
        uint overlayAnchorIndex = ElementNode.NoneIndex,
        RippleColorMode rippleColorMode = RippleColorMode.Auto,
        bool skipDiagnosticsPatch = false,
        ElementKind kind = ElementKind.Container)
    {
        EnsureActive();
        if (_skippedDepth > 0 || _depth >= FrameBuilder.MaxDepth)
        {
            _skippedDepth++;
            _truncated = true;
            return ElementNode.NoneIndex;
        }

        uint nodeIndex = EmitNode(
            kind,
            in style,
            0,
            0,
            componentId,
            stableKey,
            interaction,
            eventSlotId,
            scrollOffsetX,
            scrollOffsetY,
            overlayAnchorIndex,
            rippleColorMode,
            skipDiagnosticsPatch);
        if (nodeIndex == ElementNode.NoneIndex)
        {
            _skippedDepth++;
            return ElementNode.NoneIndex;
        }

        _stack[_depth] = new ContainerStackEntry(nodeIndex, ElementNode.NoneIndex);
        _depth++;
        return nodeIndex;
    }

    private uint EmitNode(
        ElementKind kind,
        in Style style,
        uint textOffset,
        uint textLength,
        uint componentId,
        uint stableKey,
        InteractionFlags interaction,
        ushort eventSlotId,
        float scrollOffsetX = 0f,
        float scrollOffsetY = 0f,
        uint overlayAnchorIndex = ElementNode.NoneIndex,
        RippleColorMode rippleColorMode = RippleColorMode.Auto,
        bool skipDiagnosticsPatch = false)
    {
        if (_nodeCount >= FrameArena.MaxNodes || (_depth == 0 && _rootNodeIndex != ElementNode.NoneIndex))
        {
            _truncated = true;
            return ElementNode.NoneIndex;
        }

        Style effectiveStyle = style;
        NodeExt diagNodeExt = default;
        bool hasDiagNodeExt = false;
        NodeEffectPatch diagEffects = default;
        bool hasDiagEffects = false;
        NodeLayoutPatch diagLayoutPatch = default;
        bool hasDiagLayoutPatch = false;
        bool clearDiagPerSideBorders = false;
        NodeFxPatch diagFxPatch = default;
        bool hasDiagFxPatch = false;
        if (!skipDiagnosticsPatch)
        {
            ApplyDiagnosticsOverrideIfAny(
                componentId,
                stableKey,
                ref effectiveStyle,
                ref diagNodeExt,
                out hasDiagNodeExt,
                out diagEffects,
                out hasDiagEffects,
                out diagLayoutPatch,
                out hasDiagLayoutPatch,
                out clearDiagPerSideBorders,
                out diagFxPatch,
                out hasDiagFxPatch);
        }
        else if (_componentHost is { HasDiagnosticsOverrides: true } &&
                 componentId != 0 &&
                 stableKey != 0 &&
                 _componentHost.TryGetDiagnosticsStyleOverride(componentId, stableKey, out StyleOverride diagFxOverride))
        {
            if (diagFxOverride.HasEffects)
            {
                diagEffects = diagFxOverride.Effects;
                hasDiagEffects = true;
            }

            if ((diagFxOverride.Mask & StyleOverrideMask.BorderWidth) != 0 && !diagFxOverride.LayoutPatch.HasBorderSides)
            {
                clearDiagPerSideBorders = true;
            }

            if (diagFxOverride.HasLayoutPatch)
            {
                diagLayoutPatch = diagFxOverride.LayoutPatch;
                hasDiagLayoutPatch = true;
            }

            if (diagFxOverride.HasFxPatch)
            {
                diagFxPatch = diagFxOverride.FxPatch;
                hasDiagFxPatch = true;
            }
        }

        InteractionFlags effectiveInteraction = _suppressInteractionDepth > 0
            ? InteractionFlags.None
            : interaction;
        ushort effectiveEventSlotId = _suppressInteractionDepth > 0
            ? ElementNode.NoEventSlot
            : eventSlotId;

        uint index = _nodeCount++;
        _nodeExtIndices[index] = 0;
        _nodeEffectIndices[index] = 0;
        _nodeLayoutExts[index] = CreateInitialNodeLayoutExt();
        ElementNode* node = _nodes + index;
        node->Kind = kind;
        node->InteractionFlags = effectiveInteraction;
        node->EventSlotId = effectiveEventSlotId;
        node->FirstChildIndex = ElementNode.NoneIndex;
        node->NextSiblingIndex = ElementNode.NoneIndex;
        node->ChildCount = 0;
        node->TextUtf8Offset = textOffset;
        node->TextUtf8Length = textLength;
        node->ComponentId = componentId;
        node->StableKey = stableKey;
        node->ScrollOffsetX = scrollOffsetX;
        node->ScrollOffsetY = scrollOffsetY;
        node->OverlayAnchorIndex = overlayAnchorIndex;
        node->Style = effectiveStyle;

        if (hasDiagNodeExt)
        {
            _ = TryAttachNodeExt(index, in diagNodeExt);
        }

        if (hasDiagEffects)
        {
            ApplyNodeEffectPatch(index, in diagEffects, preserveDiagnosticsOverride: false);
        }

        if (clearDiagPerSideBorders)
        {
            ClearNodePerSideBorders(index, preserveDiagnosticsOverride: false);
        }

        if (hasDiagLayoutPatch)
        {
            ApplyNodeLayoutPatch(index, in diagLayoutPatch, preserveDiagnosticsOverride: false);
        }

        if (hasDiagFxPatch)
        {
            ApplyNodeFxPatch(index, in diagFxPatch, preserveDiagnosticsOverride: false);
        }

        if ((effectiveStyle.Flags & StyleFlags.OverlayPortal) != 0)
        {
            _hasOverlays = true;
        }

        if (_depth == 0)
        {
            _rootNodeIndex = index;
        }
        else
        {
            ref ContainerStackEntry parentEntry = ref _stack[_depth - 1];
            ElementNode* parentNode = _nodes + parentEntry.NodeIndex;
            if (parentEntry.LastChildIndex == ElementNode.NoneIndex)
            {
                parentNode->FirstChildIndex = index;
            }
            else
            {
                (_nodes + parentEntry.LastChildIndex)->NextSiblingIndex = index;
            }

            parentEntry.LastChildIndex = index;
            parentNode->ChildCount++;
        }

        _arena.SyncCounts(_nodeCount, _utf8ByteCount, _rootNodeIndex, _hasOverlays);
        if ((effectiveInteraction & InteractionFlags.Ripple) != 0 && rippleColorMode != RippleColorMode.None)
        {
            EmitActiveRipplesForNode(index, componentId, stableKey, rippleColorMode);
        }

        return index;
    }

    private struct ContainerStackEntry
    {
        public uint NodeIndex;
        public uint LastChildIndex;

        public ContainerStackEntry(uint nodeIndex, uint lastChildIndex)
        {
            NodeIndex = nodeIndex;
            LastChildIndex = lastChildIndex;
        }
    }

    [InlineArray(FrameBuilder.MaxDepth)]
    private struct ContainerFrameStack
    {
        private ContainerStackEntry _element0;
    }
}
