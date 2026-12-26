using System.Runtime.CompilerServices;

namespace Ravia.Web;

/// <summary>
/// Stack-only semantic HTML tree builder passed to <see cref="IRaviaWebRenderable.RenderWeb"/>.
/// Supports zero-GC UTF-8 interpolation, CSS Anchor Positioning parent back-patching, <see cref="WebFragmentTable"/>
/// invocation, and 3-tier reflection-free child rendering (fast-path / typed adapters / <see cref="FrameArena"/> fallback).
/// </summary>
public ref partial struct WebTreeBuilder
{
    private readonly RaviaWebHost _webHost;
    private readonly ComponentHost _componentHost;
    private readonly WebNodeTree _tree;
    private readonly WebFragmentTable _fragments;
    private FrameBuilder _scratchFrameBuilder;
    private readonly LayoutBox _viewportBox;
    private WebUtf8Slice _nextChildClassHint;
    private WebUtf8Slice _currentChildClassHint;

    internal WebTreeBuilder(
        RaviaWebHost webHost,
        ComponentHost componentHost,
        WebNodeTree tree,
        WebFragmentTable fragments,
        FrameBuilder scratchFrameBuilder,
        LayoutBox viewportBox)
    {
        _webHost = webHost;
        _componentHost = componentHost;
        _tree = tree;
        _fragments = fragments;
        _scratchFrameBuilder = scratchFrameBuilder;
        _viewportBox = viewportBox;
    }

    /// <summary>Active node tree receiving emitted semantic HTML nodes.</summary>
    public WebNodeTree Tree => _tree;

    /// <summary>Owning <see cref="RaviaWebHost"/>.</summary>
    public RaviaWebHost Host => _webHost;

    /// <summary>Underlying <see cref="ComponentHost"/>.</summary>
    public ComponentHost ComponentHost => _componentHost;

    /// <summary>Logical viewport bounds for <c>&lt;LayoutBox&gt;</c> consumers.</summary>
    public LayoutBox ViewportBox
    {
        get
        {
            _webHost.MarkFrameReadRawViewportSize();
            return _viewportBox;
        }
    }

    /// <summary>True when the effective layout direction is RTL (forwards to scratch <see cref="FrameBuilder"/>).</summary>
    public readonly bool IsRtl => _scratchFrameBuilder.IsRtl;

    /// <summary>Active per-frame logical safe-area insets (forwards to scratch <see cref="FrameBuilder"/>).</summary>
    public readonly ref readonly SafeAreaInsets SafeAreaInsets => ref _scratchFrameBuilder.SafeAreaInsets;

    /// <summary>Returns <c>true</c> when <paramref name="breakpoint"/> is active on the current viewport.</summary>
    public readonly bool IsBreakpointActive(ResponsiveBreakpoints breakpoint) =>
        _scratchFrameBuilder.IsBreakpointActive(breakpoint);

    /// <summary>Evaluates a zero-GC spring animation slot on the active <see cref="ComponentHost"/>.</summary>
    public readonly float UseSpring(ComponentId ownerId, uint key, float target, in SpringConfig config, out bool isAnimating) =>
        _componentHost.Animations.UseSpring(ownerId, key, target, in config, out isAnimating);

    /// <summary>Evaluates a zero-GC spring animation slot with <see cref="SpringConfig.Default"/>.</summary>
    public readonly float UseSpring(ComponentId ownerId, uint key, float target)
    {
        SpringConfig cfg = SpringConfig.Default;
        return _componentHost.Animations.UseSpring(ownerId, key, target, in cfg, out _);
    }

    /// <summary>Opens a semantic container element with zero-GC interpolated CSS class tokens.</summary>
    public int OpenElement(
        WebNodeKind kind,
        uint componentId,
        uint stableKey,
        [InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cssClass,
        ushort eventSlotId = 0,
        InteractionFlags flags = InteractionFlags.None,
        string? ariaLabel = null,
        string? testId = null)
    {
        WebUtf8Slice classSlice = cssClass.Slice;
        WebUtf8Slice inlineStyleSlice = ExtractBracketDimensionStyle(_tree.GetSlice(classSlice));
        var node = new WebNode
        {
            Kind = kind,
            InteractionFlags = flags,
            EventSlotId = eventSlotId,
            ComponentId = componentId,
            StableKey = stableKey,
            ClassUtf8 = classSlice,
            InlineStyleUtf8 = inlineStyleSlice,
            AriaLabelUtf8 = _tree.AppendString(ariaLabel),
            TestIdUtf8 = _tree.AppendString(testId),
        };
        int idx = _tree.AddNode(in node);
        _tree.PushParent(idx);
        return idx;
    }

    /// <summary>Opens a semantic container element (<c>&lt;div&gt;</c> / <c>&lt;button&gt;</c> / <c>&lt;canvas&gt;</c>).</summary>
    public int OpenElement(
        WebNodeKind kind,
        uint componentId,
        uint stableKey,
        ReadOnlySpan<byte> cssClass,
        ushort eventSlotId = 0,
        InteractionFlags flags = InteractionFlags.None,
        string? ariaLabel = null,
        string? testId = null)
    {
        WebUtf8Slice classSlice = _tree.AppendUtf8(cssClass);
        WebUtf8Slice inlineStyleSlice = ExtractBracketDimensionStyle(cssClass);
        var node = new WebNode
        {
            Kind = kind,
            InteractionFlags = flags,
            EventSlotId = eventSlotId,
            ComponentId = componentId,
            StableKey = stableKey,
            ClassUtf8 = classSlice,
            InlineStyleUtf8 = inlineStyleSlice,
            AriaLabelUtf8 = _tree.AppendString(ariaLabel),
            TestIdUtf8 = _tree.AppendString(testId),
        };
        int idx = _tree.AddNode(in node);
        _tree.PushParent(idx);
        return idx;
    }

    /// <summary>Opens a semantic container element with a dynamic <see cref="string"/> CSS class expression.</summary>
    public int OpenElement(
        WebNodeKind kind,
        uint componentId,
        uint stableKey,
        string? cssClass,
        ushort eventSlotId = 0,
        InteractionFlags flags = InteractionFlags.None,
        string? ariaLabel = null,
        string? testId = null)
    {
        WebUtf8Slice classSlice = _tree.AppendString(cssClass);
        WebUtf8Slice inlineStyleSlice = ExtractBracketDimensionStyle(_tree.GetSlice(classSlice));
        var node = new WebNode
        {
            Kind = kind,
            InteractionFlags = flags,
            EventSlotId = eventSlotId,
            ComponentId = componentId,
            StableKey = stableKey,
            ClassUtf8 = classSlice,
            InlineStyleUtf8 = inlineStyleSlice,
            AriaLabelUtf8 = _tree.AppendString(ariaLabel),
            TestIdUtf8 = _tree.AppendString(testId),
        };
        int idx = _tree.AddNode(in node);
        _tree.PushParent(idx);
        return idx;
    }

    /// <summary>Closes the currently open container element.</summary>
    public void CloseElement() => PopParentElement();

    /// <summary>Emits a leaf <c>&lt;span&gt;</c> text element with UTF-8 literal content.</summary>
    public void Text(
        uint componentId,
        uint stableKey,
        ReadOnlySpan<byte> cssClass,
        ReadOnlySpan<byte> textUtf8,
        ushort eventSlotId = 0,
        InteractionFlags flags = InteractionFlags.None,
        string? ariaLabel = null,
        string? testId = null)
    {
        WebUtf8Slice classSlice = _tree.AppendUtf8(cssClass);
        var node = new WebNode
        {
            Kind = WebNodeKind.Text,
            InteractionFlags = flags,
            EventSlotId = eventSlotId,
            ComponentId = componentId,
            StableKey = stableKey,
            ClassUtf8 = classSlice,
            InlineStyleUtf8 = ExtractBracketDimensionStyle(cssClass),
            PrimaryPayloadUtf8 = _tree.AppendUtf8(textUtf8),
            AriaLabelUtf8 = _tree.AppendString(ariaLabel),
            TestIdUtf8 = _tree.AppendString(testId),
        };
        _ = _tree.AddNode(in node);
    }

    /// <summary>Emits a leaf <c>&lt;span&gt;</c> text element with zero-GC interpolated UTF-8 content.</summary>
    public void Text(
        uint componentId,
        uint stableKey,
        ReadOnlySpan<byte> cssClass,
        [InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler text,
        ushort eventSlotId = 0,
        InteractionFlags flags = InteractionFlags.None,
        string? ariaLabel = null,
        string? testId = null)
    {
        WebUtf8Slice textSlice = text.Slice;
        WebUtf8Slice classSlice = _tree.AppendUtf8(cssClass);
        var node = new WebNode
        {
            Kind = WebNodeKind.Text,
            InteractionFlags = flags,
            EventSlotId = eventSlotId,
            ComponentId = componentId,
            StableKey = stableKey,
            ClassUtf8 = classSlice,
            InlineStyleUtf8 = ExtractBracketDimensionStyle(cssClass),
            PrimaryPayloadUtf8 = textSlice,
            AriaLabelUtf8 = _tree.AppendString(ariaLabel),
            TestIdUtf8 = _tree.AppendString(testId),
        };
        _ = _tree.AddNode(in node);
    }

    /// <summary>Emits a leaf <c>&lt;span&gt;</c> text element with zero-GC interpolated class and UTF-8 content.</summary>
    public void Text(
        uint componentId,
        uint stableKey,
        [InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cssClass,
        ReadOnlySpan<byte> textUtf8,
        ushort eventSlotId = 0,
        InteractionFlags flags = InteractionFlags.None,
        string? ariaLabel = null,
        string? testId = null)
    {
        WebUtf8Slice classSlice = cssClass.Slice;
        var node = new WebNode
        {
            Kind = WebNodeKind.Text,
            InteractionFlags = flags,
            EventSlotId = eventSlotId,
            ComponentId = componentId,
            StableKey = stableKey,
            ClassUtf8 = classSlice,
            InlineStyleUtf8 = ExtractBracketDimensionStyle(_tree.GetSlice(classSlice)),
            PrimaryPayloadUtf8 = _tree.AppendUtf8(textUtf8),
            AriaLabelUtf8 = _tree.AppendString(ariaLabel),
            TestIdUtf8 = _tree.AppendString(testId),
        };
        _ = _tree.AddNode(in node);
    }

    /// <summary>Emits a leaf <c>&lt;span&gt;</c> text element with zero-GC interpolated class and interpolated content.</summary>
    public void Text(
        uint componentId,
        uint stableKey,
        [InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cssClass,
        [InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler text,
        ushort eventSlotId = 0,
        InteractionFlags flags = InteractionFlags.None,
        string? ariaLabel = null,
        string? testId = null)
    {
        WebUtf8Slice classSlice = cssClass.Slice;
        WebUtf8Slice textSlice = text.Slice;
        var node = new WebNode
        {
            Kind = WebNodeKind.Text,
            InteractionFlags = flags,
            EventSlotId = eventSlotId,
            ComponentId = componentId,
            StableKey = stableKey,
            ClassUtf8 = classSlice,
            InlineStyleUtf8 = ExtractBracketDimensionStyle(_tree.GetSlice(classSlice)),
            PrimaryPayloadUtf8 = textSlice,
            AriaLabelUtf8 = _tree.AppendString(ariaLabel),
            TestIdUtf8 = _tree.AppendString(testId),
        };
        _ = _tree.AddNode(in node);
    }

    /// <summary>Emits a leaf <c>&lt;span&gt;</c> text element with dynamic class and UTF-8 content.</summary>
    public void Text(
        uint componentId,
        uint stableKey,
        string? cssClass,
        ReadOnlySpan<byte> textUtf8,
        ushort eventSlotId = 0,
        InteractionFlags flags = InteractionFlags.None,
        string? ariaLabel = null,
        string? testId = null)
    {
        WebUtf8Slice classSlice = _tree.AppendString(cssClass);
        var node = new WebNode
        {
            Kind = WebNodeKind.Text,
            InteractionFlags = flags,
            EventSlotId = eventSlotId,
            ComponentId = componentId,
            StableKey = stableKey,
            ClassUtf8 = classSlice,
            InlineStyleUtf8 = ExtractBracketDimensionStyle(_tree.GetSlice(classSlice)),
            PrimaryPayloadUtf8 = _tree.AppendUtf8(textUtf8),
            AriaLabelUtf8 = _tree.AppendString(ariaLabel),
            TestIdUtf8 = _tree.AppendString(testId),
        };
        _ = _tree.AddNode(in node);
    }

    /// <summary>Emits a leaf <c>&lt;span&gt;</c> text element with dynamic class and interpolated content.</summary>
    public void Text(
        uint componentId,
        uint stableKey,
        string? cssClass,
        [InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler text,
        ushort eventSlotId = 0,
        InteractionFlags flags = InteractionFlags.None,
        string? ariaLabel = null,
        string? testId = null)
    {
        WebUtf8Slice textSlice = text.Slice;
        WebUtf8Slice classSlice = _tree.AppendString(cssClass);
        var node = new WebNode
        {
            Kind = WebNodeKind.Text,
            InteractionFlags = flags,
            EventSlotId = eventSlotId,
            ComponentId = componentId,
            StableKey = stableKey,
            ClassUtf8 = classSlice,
            InlineStyleUtf8 = ExtractBracketDimensionStyle(_tree.GetSlice(classSlice)),
            PrimaryPayloadUtf8 = textSlice,
            AriaLabelUtf8 = _tree.AppendString(ariaLabel),
            TestIdUtf8 = _tree.AppendString(testId),
        };
        _ = _tree.AddNode(in node);
    }

    /// <summary>Emits a bare UTF-8 text span inside a parent element (e.g., button label).</summary>
    public void TextSpan(uint componentId, uint stableKey, ReadOnlySpan<byte> textUtf8)
    {
        var node = new WebNode
        {
            Kind = WebNodeKind.Text,
            ComponentId = componentId,
            StableKey = stableKey,
            PrimaryPayloadUtf8 = _tree.AppendUtf8(textUtf8),
        };
        _ = _tree.AddNode(in node);
    }

    /// <summary>Emits an interpolated bare text span inside a parent element with 0 B GC.</summary>
    public void TextSpan(
        uint componentId,
        uint stableKey,
        [InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler text)
    {
        var node = new WebNode
        {
            Kind = WebNodeKind.Text,
            ComponentId = componentId,
            StableKey = stableKey,
            PrimaryPayloadUtf8 = text.Slice,
        };
        _ = _tree.AddNode(in node);
    }

    /// <summary>Emits an <c>&lt;input&gt;</c> or <c>&lt;textarea&gt;</c> bound to Ravia's <see cref="TextInputStateTable"/>.</summary>
    public void TextInput(
        uint componentId,
        uint stableKey,
        ReadOnlySpan<byte> cssClass,
        string? value,
        string? placeholder,
        bool isMultiLine,
        bool isPassword,
        bool isReadOnly,
        ushort eventSlotId,
        InteractionFlags flags,
        string? ariaLabel = null,
        string? testId = null)
    {
        EmitTextInputCore(componentId, stableKey, _tree.AppendUtf8(cssClass), value, placeholder, isMultiLine, isPassword, isReadOnly, eventSlotId, flags, ariaLabel, testId);
    }

    /// <summary>Emits an <c>&lt;input&gt;</c> or <c>&lt;textarea&gt;</c> with a zero-GC interpolated class.</summary>
    public void TextInput(
        uint componentId,
        uint stableKey,
        [InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cssClass,
        string? value,
        string? placeholder,
        bool isMultiLine,
        bool isPassword,
        bool isReadOnly,
        ushort eventSlotId,
        InteractionFlags flags,
        string? ariaLabel = null,
        string? testId = null)
    {
        EmitTextInputCore(componentId, stableKey, cssClass.Slice, value, placeholder, isMultiLine, isPassword, isReadOnly, eventSlotId, flags, ariaLabel, testId);
    }

    /// <summary>Emits an <c>&lt;input&gt;</c> or <c>&lt;textarea&gt;</c> with a dynamic class expression.</summary>
    public void TextInput(
        uint componentId,
        uint stableKey,
        string? cssClass,
        string? value,
        string? placeholder,
        bool isMultiLine,
        bool isPassword,
        bool isReadOnly,
        ushort eventSlotId,
        InteractionFlags flags,
        string? ariaLabel = null,
        string? testId = null)
    {
        EmitTextInputCore(componentId, stableKey, _tree.AppendString(cssClass), value, placeholder, isMultiLine, isPassword, isReadOnly, eventSlotId, flags, ariaLabel, testId);
    }

    private void EmitTextInputCore(
        uint componentId,
        uint stableKey,
        WebUtf8Slice classSlice,
        string? value,
        string? placeholder,
        bool isMultiLine,
        bool isPassword,
        bool isReadOnly,
        ushort eventSlotId,
        InteractionFlags flags,
        string? ariaLabel,
        string? testId)
    {
        _ = _componentHost.TextInputStates.AcquireForRender(
            new ComponentId(componentId),
            stableKey,
            controlledValue: value,
            hasControlledValue: value is not null,
            isPassword: isPassword,
            isReadOnly: isReadOnly,
            eventSlotId: eventSlotId,
            fontSize: 14f,
            lineHeight: 20f,
            fontWeight: 400,
            dpiScale: 1f,
            currentFrame: _componentHost.CurrentFrame,
            isMultiline: isMultiLine);

        WebNodeFlags nodeFlags = WebNodeFlags.None;
        if (isPassword) nodeFlags |= WebNodeFlags.IsPassword;
        if (isReadOnly) nodeFlags |= WebNodeFlags.IsReadOnly;

        var node = new WebNode
        {
            Kind = isMultiLine ? WebNodeKind.TextArea : WebNodeKind.TextInput,
            InteractionFlags = flags,
            NodeFlags = nodeFlags,
            EventSlotId = eventSlotId,
            ComponentId = componentId,
            StableKey = stableKey,
            ClassUtf8 = classSlice,
            InlineStyleUtf8 = ExtractBracketDimensionStyle(_tree.GetSlice(classSlice)),
            PrimaryPayloadUtf8 = _tree.AppendString(value),
            SecondaryPayloadUtf8 = _tree.AppendString(placeholder),
            AriaLabelUtf8 = _tree.AppendString(ariaLabel),
            TestIdUtf8 = _tree.AppendString(testId),
        };
        _ = _tree.AddNode(in node);
    }

    /// <summary>
    /// Opens an anchored <c>&lt;Popover&gt;</c> or pure-CSS <c>&lt;Tooltip&gt;</c>, retroactively tagging
    /// the open parent <see cref="WebNode"/> with <c>anchor-name: --ravia-a-&lt;parentKey&gt;</c> in O(1).
    /// </summary>
    public void OpenOverlay(
        WebNodeKind kind,
        uint componentId,
        uint stableKey,
        ReadOnlySpan<byte> cssClass,
        OverlayPlacement placement,
        short offsetPx,
        bool isOpen,
        bool isTooltip,
        ushort eventSlotId = 0)
    {
        OpenOverlayCore(kind, componentId, stableKey, _tree.AppendUtf8(cssClass), placement, offsetPx, isOpen, isTooltip, eventSlotId, closeOnOutsideClick: false, trapFocus: false, ariaLabel: null, testId: null);
    }

    /// <summary>Opens an anchored overlay with a zero-GC interpolated class.</summary>
    public void OpenOverlay(
        WebNodeKind kind,
        uint componentId,
        uint stableKey,
        [InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cssClass,
        OverlayPlacement placement,
        short offsetPx,
        bool isOpen,
        bool isTooltip,
        ushort eventSlotId = 0)
    {
        OpenOverlayCore(kind, componentId, stableKey, cssClass.Slice, placement, offsetPx, isOpen, isTooltip, eventSlotId, closeOnOutsideClick: false, trapFocus: false, ariaLabel: null, testId: null);
    }

    /// <summary>Opens an anchored overlay with a dynamic class expression.</summary>
    public void OpenOverlay(
        WebNodeKind kind,
        uint componentId,
        uint stableKey,
        string? cssClass,
        OverlayPlacement placement,
        short offsetPx,
        bool isOpen,
        bool isTooltip,
        ushort eventSlotId = 0)
    {
        OpenOverlayCore(kind, componentId, stableKey, _tree.AppendString(cssClass), placement, offsetPx, isOpen, isTooltip, eventSlotId, closeOnOutsideClick: false, trapFocus: false, ariaLabel: null, testId: null);
    }

    private int OpenOverlayCore(
        WebNodeKind kind,
        uint componentId,
        uint stableKey,
        WebUtf8Slice classSlice,
        OverlayPlacement placement,
        short offsetPx,
        bool isOpen,
        bool isTooltip,
        ushort eventSlotId,
        bool closeOnOutsideClick,
        bool trapFocus,
        string? ariaLabel,
        string? testId)
    {
        uint anchorKey = 0u;
        int parentIdx = _tree.CurrentParentIndex;
        if (parentIdx >= 0)
        {
            ref WebNode parent = ref _tree.GetNodeRef(parentIdx);
            uint localKey = parent.StableKey != 0u ? parent.StableKey : (uint)(parentIdx + 1);
            anchorKey = RaviaKeys.Combine(parent.ComponentId, localKey);
            parent.NodeFlags |= WebNodeFlags.HasAnchorName;
            parent.AnchorKey = anchorKey;
            parent.InlineStyleUtf8 = AppendAnchorNameStyle(parent.InlineStyleUtf8, anchorKey);
        }

        WebNodeFlags flags = WebNodeFlags.None;
        if (isOpen) flags |= WebNodeFlags.OverlayOpen;
        if (isTooltip) flags |= WebNodeFlags.OverlayTooltip;
        if (closeOnOutsideClick && !isTooltip) flags |= WebNodeFlags.OverlayDismissOnOutsideClick;
        if (trapFocus && !isTooltip) flags |= WebNodeFlags.OverlayTrapFocus;

        WebUtf8Slice overlayStyle = BuildOverlayAnchorStyle(anchorKey, placement, offsetPx);
        var node = new WebNode
        {
            Kind = kind,
            NodeFlags = flags,
            EventSlotId = eventSlotId,
            EventMask = !isTooltip && eventSlotId != 0 ? WebEventMask.Close : WebEventMask.None,
            ComponentId = componentId,
            StableKey = stableKey,
            ClassUtf8 = classSlice,
            InlineStyleUtf8 = overlayStyle,
            AriaLabelUtf8 = _tree.AppendString(ariaLabel),
            TestIdUtf8 = _tree.AppendString(testId),
            AnchorKey = anchorKey,
            OverlayPlacement = placement,
            OverlayOffsetPx = offsetPx,
        };
        int idx = _tree.AddNode(in node);
        _tree.PushParent(idx);
        return idx;
    }

    /// <summary>Closes the currently open overlay node.</summary>
    public void CloseOverlay() => PopParentElement();

    /// <summary>Emits a semantic <c>&lt;img&gt;</c> element (resolving <c>asset://</c> URIs with 0 B steady-state GC).</summary>
    public void Image(
        uint componentId,
        uint stableKey,
        ReadOnlySpan<byte> cssClass,
        string? source,
        string? alt,
        ushort eventSlotId = 0,
        float focalX = 0.5f,
        float focalY = 0.5f,
        float zoom = 1f,
        string? ariaLabel = null,
        string? testId = null)
    {
        WebUtf8Slice classSlice = _tree.AppendUtf8(cssClass);
        WebUtf8Slice srcSlice = source is null ? WebUtf8Slice.Empty : RaviaWebAssetRegistry.ResolveToUtf8Slice(_tree, source.AsSpan());
        EmitImageCore(componentId, stableKey, classSlice, srcSlice, alt, eventSlotId, focalX, focalY, zoom, ariaLabel, testId);
    }

    /// <summary>Emits a semantic <c>&lt;img&gt;</c> element with a zero-GC interpolated class.</summary>
    public void Image(
        uint componentId,
        uint stableKey,
        [InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cssClass,
        string? source,
        string? alt,
        ushort eventSlotId = 0,
        float focalX = 0.5f,
        float focalY = 0.5f,
        float zoom = 1f,
        string? ariaLabel = null,
        string? testId = null)
    {
        WebUtf8Slice srcSlice = source is null ? WebUtf8Slice.Empty : RaviaWebAssetRegistry.ResolveToUtf8Slice(_tree, source.AsSpan());
        EmitImageCore(componentId, stableKey, cssClass.Slice, srcSlice, alt, eventSlotId, focalX, focalY, zoom, ariaLabel, testId);
    }

    /// <summary>Emits a semantic <c>&lt;img&gt;</c> element with a dynamic class expression.</summary>
    public void Image(
        uint componentId,
        uint stableKey,
        string? cssClass,
        string? source,
        string? alt,
        ushort eventSlotId = 0,
        float focalX = 0.5f,
        float focalY = 0.5f,
        float zoom = 1f,
        string? ariaLabel = null,
        string? testId = null)
    {
        WebUtf8Slice classSlice = _tree.AppendString(cssClass);
        WebUtf8Slice srcSlice = source is null ? WebUtf8Slice.Empty : RaviaWebAssetRegistry.ResolveToUtf8Slice(_tree, source.AsSpan());
        EmitImageCore(componentId, stableKey, classSlice, srcSlice, alt, eventSlotId, focalX, focalY, zoom, ariaLabel, testId);
    }

    /// <summary>Emits a built-in monochrome SVG mask icon from <see cref="RaviaIcon"/> (<c>0 B</c> steady-state GC).</summary>
    public void Icon(
        uint componentId,
        uint stableKey,
        ReadOnlySpan<byte> cssClass,
        RaviaIcon icon,
        ushort eventSlotId = 0,
        string? ariaLabel = null,
        string? testId = null)
    {
        EmitBuiltinIconCore(componentId, stableKey, _tree.AppendUtf8(cssClass), icon, eventSlotId, ariaLabel, testId);
    }

    /// <summary>Emits a built-in monochrome SVG mask icon with a zero-GC interpolated class.</summary>
    public void Icon(
        uint componentId,
        uint stableKey,
        [InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cssClass,
        RaviaIcon icon,
        ushort eventSlotId = 0,
        string? ariaLabel = null,
        string? testId = null)
    {
        EmitBuiltinIconCore(componentId, stableKey, cssClass.Slice, icon, eventSlotId, ariaLabel, testId);
    }

    /// <summary>Emits a built-in monochrome SVG mask icon with a dynamic class expression.</summary>
    public void Icon(
        uint componentId,
        uint stableKey,
        string? cssClass,
        RaviaIcon icon,
        ushort eventSlotId = 0,
        string? ariaLabel = null,
        string? testId = null)
    {
        EmitBuiltinIconCore(componentId, stableKey, _tree.AppendString(cssClass), icon, eventSlotId, ariaLabel, testId);
    }

    private void EmitBuiltinIconCore(
        uint componentId,
        uint stableKey,
        WebUtf8Slice classSlice,
        RaviaIcon icon,
        ushort eventSlotId,
        string? ariaLabel,
        string? testId)
    {
        WebUtf8Slice srcSlice = RaviaWebBuiltinIcons.TryGetBuiltinIcon(icon, out ReadOnlySpan<byte> pathUtf8, out float strokeWidth)
            ? RaviaWebAssetRegistry.EncodeIconPathToDataUrlSlice(_tree, pathUtf8, 24f, strokeWidth)
            : WebUtf8Slice.Empty;
        var node = new WebNode
        {
            Kind = WebNodeKind.Icon,
            EventSlotId = eventSlotId,
            ComponentId = componentId,
            StableKey = stableKey,
            ClassUtf8 = classSlice,
            InlineStyleUtf8 = ExtractBracketDimensionStyle(_tree.GetSlice(classSlice)),
            PrimaryPayloadUtf8 = srcSlice,
            IconId = icon,
            AriaLabelUtf8 = _tree.AppendString(ariaLabel),
            TestIdUtf8 = _tree.AppendString(testId),
        };
        _ = _tree.AddNode(in node);
    }

    /// <summary>Emits a semantic HTML5 <c>&lt;video&gt;</c> element.</summary>
    public void VideoSurface(
        uint componentId,
        uint stableKey,
        ReadOnlySpan<byte> cssClass,
        string? source,
        bool showControls = true,
        bool autoPlay = false,
        bool muted = false,
        bool loop = false,
        ushort eventSlotId = 0)
    {
        WebUtf8Slice classSlice = _tree.AppendUtf8(cssClass);
        EmitVideoCore(componentId, stableKey, classSlice, source, showControls, autoPlay, muted, loop, eventSlotId);
    }

    /// <summary>Emits a semantic HTML5 <c>&lt;video&gt;</c> element with a zero-GC interpolated class.</summary>
    public void VideoSurface(
        uint componentId,
        uint stableKey,
        [InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cssClass,
        string? source,
        bool showControls = true,
        bool autoPlay = false,
        bool muted = false,
        bool loop = false,
        ushort eventSlotId = 0)
    {
        EmitVideoCore(componentId, stableKey, cssClass.Slice, source, showControls, autoPlay, muted, loop, eventSlotId);
    }

    /// <summary>Emits a semantic HTML5 <c>&lt;video&gt;</c> element with a dynamic class expression.</summary>
    public void VideoSurface(
        uint componentId,
        uint stableKey,
        string? cssClass,
        string? source,
        bool showControls = true,
        bool autoPlay = false,
        bool muted = false,
        bool loop = false,
        ushort eventSlotId = 0)
    {
        WebUtf8Slice classSlice = _tree.AppendString(cssClass);
        EmitVideoCore(componentId, stableKey, classSlice, source, showControls, autoPlay, muted, loop, eventSlotId);
    }

    private void EmitVideoCore(
        uint componentId,
        uint stableKey,
        WebUtf8Slice classSlice,
        string? source,
        bool showControls,
        bool autoPlay,
        bool muted,
        bool loop,
        ushort eventSlotId)
    {
        WebNodeFlags flags = WebNodeFlags.None;
        if (showControls) flags |= WebNodeFlags.VideoControls;
        if (autoPlay) flags |= WebNodeFlags.VideoAutoPlay;
        if (muted) flags |= WebNodeFlags.VideoMuted;
        if (loop) flags |= WebNodeFlags.VideoLoop;

        WebUtf8Slice srcSlice = _tree.AppendString(source);
        ulong hash = ComputeFnv1a(_tree.GetSlice(srcSlice), (ulong)flags);
        var node = new WebNode
        {
            Kind = WebNodeKind.Video,
            NodeFlags = flags,
            EventSlotId = eventSlotId,
            ComponentId = componentId,
            StableKey = stableKey,
            ClassUtf8 = classSlice,
            InlineStyleUtf8 = ExtractBracketDimensionStyle(_tree.GetSlice(classSlice)),
            PrimaryPayloadUtf8 = srcSlice,
            DeclarativeHash = hash,
        };
        _ = _tree.AddNode(in node);
    }

    /// <summary>
    /// Emits a declarative <c>MapLibre GL JS</c> container whose <see cref="WebDomPatchOp.SyncMap"/> patch
    /// is emitted strictly when <paramref name="syncHash"/> changes (0 per-frame pan/zoom interop).
    /// </summary>
    public void MapView(
        uint componentId,
        uint stableKey,
        ReadOnlySpan<byte> cssClass,
        ReadOnlySpan<byte> declarativeSyncPayloadUtf8,
        ulong syncHash,
        string? ariaLabel = null,
        string? testId = null)
    {
        WebUtf8Slice classSlice = _tree.AppendUtf8(cssClass);
        var node = new WebNode
        {
            Kind = WebNodeKind.MapView,
            ComponentId = componentId,
            StableKey = stableKey,
            ClassUtf8 = classSlice,
            InlineStyleUtf8 = ExtractBracketDimensionStyle(cssClass),
            SecondaryPayloadUtf8 = _tree.AppendUtf8(declarativeSyncPayloadUtf8),
            AriaLabelUtf8 = _tree.AppendString(ariaLabel),
            TestIdUtf8 = _tree.AppendString(testId),
            DeclarativeHash = syncHash,
        };
        _ = _tree.AddNode(in node);
    }

    /// <summary>Emits a <c>&lt;GpuViewport&gt;</c> canvas placeholder.</summary>
    public void GpuViewport(uint componentId, uint stableKey, ReadOnlySpan<byte> cssClass, string? viewportId, ushort eventSlotId = 0)
    {
        WebUtf8Slice classSlice = _tree.AppendUtf8(cssClass);
        var node = new WebNode
        {
            Kind = WebNodeKind.GpuViewport,
            EventSlotId = eventSlotId,
            ComponentId = componentId,
            StableKey = stableKey,
            ClassUtf8 = classSlice,
            InlineStyleUtf8 = ExtractBracketDimensionStyle(cssClass),
            PrimaryPayloadUtf8 = _tree.AppendString(viewportId),
        };
        _ = _tree.AddNode(in node);
    }

    /// <summary>Emits a <c>&lt;GpuViewport&gt;</c> canvas placeholder with a zero-GC interpolated class.</summary>
    public void GpuViewport(uint componentId, uint stableKey, [InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cssClass, string? viewportId, ushort eventSlotId = 0)
    {
        WebUtf8Slice classSlice = cssClass.Slice;
        var node = new WebNode
        {
            Kind = WebNodeKind.GpuViewport,
            EventSlotId = eventSlotId,
            ComponentId = componentId,
            StableKey = stableKey,
            ClassUtf8 = classSlice,
            InlineStyleUtf8 = ExtractBracketDimensionStyle(_tree.GetSlice(classSlice)),
            PrimaryPayloadUtf8 = _tree.AppendString(viewportId),
        };
        _ = _tree.AddNode(in node);
    }

    /// <summary>Emits a <c>&lt;GpuViewport&gt;</c> canvas placeholder with a dynamic class expression.</summary>
    public void GpuViewport(uint componentId, uint stableKey, string? cssClass, string? viewportId, ushort eventSlotId = 0)
    {
        WebUtf8Slice classSlice = _tree.AppendString(cssClass);
        var node = new WebNode
        {
            Kind = WebNodeKind.GpuViewport,
            EventSlotId = eventSlotId,
            ComponentId = componentId,
            StableKey = stableKey,
            ClassUtf8 = classSlice,
            InlineStyleUtf8 = ExtractBracketDimensionStyle(_tree.GetSlice(classSlice)),
            PrimaryPayloadUtf8 = _tree.AppendString(viewportId),
        };
        _ = _tree.AddNode(in node);
    }

    /// <summary>Emits a <c>&lt;NativeHost&gt;</c> placeholder.</summary>
    public void NativeHost(uint componentId, uint stableKey, ReadOnlySpan<byte> cssClass, string? viewKind, ushort eventSlotId = 0)
    {
        WebUtf8Slice classSlice = _tree.AppendUtf8(cssClass);
        var node = new WebNode
        {
            Kind = WebNodeKind.NativeHost,
            EventSlotId = eventSlotId,
            ComponentId = componentId,
            StableKey = stableKey,
            ClassUtf8 = classSlice,
            InlineStyleUtf8 = ExtractBracketDimensionStyle(cssClass),
            PrimaryPayloadUtf8 = _tree.AppendString(viewKind),
        };
        _ = _tree.AddNode(in node);
    }

    /// <summary>Emits a <c>&lt;NativeHost&gt;</c> placeholder with a zero-GC interpolated class.</summary>
    public void NativeHost(uint componentId, uint stableKey, [InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cssClass, string? viewKind, ushort eventSlotId = 0)
    {
        WebUtf8Slice classSlice = cssClass.Slice;
        var node = new WebNode
        {
            Kind = WebNodeKind.NativeHost,
            EventSlotId = eventSlotId,
            ComponentId = componentId,
            StableKey = stableKey,
            ClassUtf8 = classSlice,
            InlineStyleUtf8 = ExtractBracketDimensionStyle(_tree.GetSlice(classSlice)),
            PrimaryPayloadUtf8 = _tree.AppendString(viewKind),
        };
        _ = _tree.AddNode(in node);
    }

    /// <summary>Emits a <c>&lt;NativeHost&gt;</c> placeholder with a dynamic class expression.</summary>
    public void NativeHost(uint componentId, uint stableKey, string? cssClass, string? viewKind, ushort eventSlotId = 0)
    {
        WebUtf8Slice classSlice = _tree.AppendString(cssClass);
        var node = new WebNode
        {
            Kind = WebNodeKind.NativeHost,
            EventSlotId = eventSlotId,
            ComponentId = componentId,
            StableKey = stableKey,
            ClassUtf8 = classSlice,
            InlineStyleUtf8 = ExtractBracketDimensionStyle(_tree.GetSlice(classSlice)),
            PrimaryPayloadUtf8 = _tree.AppendString(viewKind),
        };
        _ = _tree.AddNode(in node);
    }
}
