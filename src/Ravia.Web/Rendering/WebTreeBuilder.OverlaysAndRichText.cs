using System.Runtime.CompilerServices;

namespace Ravia.Web;

public ref partial struct WebTreeBuilder
{
    private const uint ScrollContentKeySalt = 0x57534354u;
    private const uint VirtualizeLeadSpacerSalt = 0x56535031u;
    private const uint VirtualizeTrailSpacerSalt = 0x56535032u;

    /// <summary>Opens an anchored <c>&lt;Popover&gt;</c> or <c>&lt;Tooltip&gt;</c> with explicit Top-Layer dismiss and focus-trap flags.</summary>
    public int OpenOverlay(
        WebNodeKind kind,
        uint componentId,
        uint stableKey,
        ReadOnlySpan<byte> cssClass,
        OverlayPlacement placement,
        short offsetPx,
        bool isOpen,
        bool isTooltip,
        ushort eventSlotId,
        bool closeOnOutsideClick,
        bool trapFocus = false,
        string? ariaLabel = null,
        string? testId = null) =>
        OpenOverlayCore(kind, componentId, stableKey, _tree.AppendUtf8(cssClass), placement, offsetPx, isOpen, isTooltip, eventSlotId, closeOnOutsideClick, trapFocus, ariaLabel, testId);

    /// <summary>Opens an anchored overlay with explicit Top-Layer flags and a zero-GC interpolated class.</summary>
    public int OpenOverlay(
        WebNodeKind kind,
        uint componentId,
        uint stableKey,
        [InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cssClass,
        OverlayPlacement placement,
        short offsetPx,
        bool isOpen,
        bool isTooltip,
        ushort eventSlotId,
        bool closeOnOutsideClick,
        bool trapFocus = false,
        string? ariaLabel = null,
        string? testId = null) =>
        OpenOverlayCore(kind, componentId, stableKey, cssClass.Slice, placement, offsetPx, isOpen, isTooltip, eventSlotId, closeOnOutsideClick, trapFocus, ariaLabel, testId);

    /// <summary>Opens an anchored overlay with explicit Top-Layer flags and a dynamic class expression.</summary>
    public int OpenOverlay(
        WebNodeKind kind,
        uint componentId,
        uint stableKey,
        string? cssClass,
        OverlayPlacement placement,
        short offsetPx,
        bool isOpen,
        bool isTooltip,
        ushort eventSlotId,
        bool closeOnOutsideClick,
        bool trapFocus = false,
        string? ariaLabel = null,
        string? testId = null) =>
        OpenOverlayCore(kind, componentId, stableKey, _tree.AppendString(cssClass), placement, offsetPx, isOpen, isTooltip, eventSlotId, closeOnOutsideClick, trapFocus, ariaLabel, testId);

    /// <summary>Opens a native Top-Layer <c>&lt;dialog&gt;</c> container (<c>0 B</c> steady-state GC).</summary>
    public int OpenDialog(
        uint componentId,
        uint stableKey,
        ReadOnlySpan<byte> cssClass,
        bool isOpen = true,
        bool isModal = true,
        bool closeOnOutsideClick = true,
        bool trapFocus = true,
        ushort eventSlotId = 0,
        string? ariaLabel = null,
        string? testId = null) =>
        OpenModalOverlayCore(WebNodeKind.Dialog, componentId, stableKey, _tree.AppendUtf8(cssClass), isOpen, isModal, closeOnOutsideClick, trapFocus, eventSlotId, ariaLabel, testId);

    /// <summary>Opens a native Top-Layer <c>&lt;dialog&gt;</c> container with an interpolated class.</summary>
    public int OpenDialog(
        uint componentId,
        uint stableKey,
        [InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cssClass,
        bool isOpen = true,
        bool isModal = true,
        bool closeOnOutsideClick = true,
        bool trapFocus = true,
        ushort eventSlotId = 0,
        string? ariaLabel = null,
        string? testId = null) =>
        OpenModalOverlayCore(WebNodeKind.Dialog, componentId, stableKey, cssClass.Slice, isOpen, isModal, closeOnOutsideClick, trapFocus, eventSlotId, ariaLabel, testId);

    /// <summary>Opens a native Top-Layer <c>&lt;dialog&gt;</c> container with a dynamic class expression.</summary>
    public int OpenDialog(
        uint componentId,
        uint stableKey,
        string? cssClass,
        bool isOpen = true,
        bool isModal = true,
        bool closeOnOutsideClick = true,
        bool trapFocus = true,
        ushort eventSlotId = 0,
        string? ariaLabel = null,
        string? testId = null) =>
        OpenModalOverlayCore(WebNodeKind.Dialog, componentId, stableKey, _tree.AppendString(cssClass), isOpen, isModal, closeOnOutsideClick, trapFocus, eventSlotId, ariaLabel, testId);

    /// <summary>Closes the currently open <c>&lt;dialog&gt;</c> container.</summary>
    public void CloseDialog() => PopParentElement();

    /// <summary>Opens a native Top-Layer bottom sheet (<c>&lt;dialog class="ravia-bottom-sheet ..."&gt;</c>, <c>0 B</c> steady-state GC).</summary>
    public int OpenBottomSheet(
        uint componentId,
        uint stableKey,
        ReadOnlySpan<byte> cssClass,
        bool isOpen = true,
        bool isModal = true,
        bool closeOnOutsideClick = true,
        bool trapFocus = true,
        ushort eventSlotId = 0,
        string? ariaLabel = null,
        string? testId = null) =>
        OpenModalOverlayCore(WebNodeKind.BottomSheet, componentId, stableKey, _tree.AppendUtf8(cssClass), isOpen, isModal, closeOnOutsideClick, trapFocus, eventSlotId, ariaLabel, testId);

    /// <summary>Opens a native Top-Layer bottom sheet with an interpolated class.</summary>
    public int OpenBottomSheet(
        uint componentId,
        uint stableKey,
        [InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cssClass,
        bool isOpen = true,
        bool isModal = true,
        bool closeOnOutsideClick = true,
        bool trapFocus = true,
        ushort eventSlotId = 0,
        string? ariaLabel = null,
        string? testId = null) =>
        OpenModalOverlayCore(WebNodeKind.BottomSheet, componentId, stableKey, cssClass.Slice, isOpen, isModal, closeOnOutsideClick, trapFocus, eventSlotId, ariaLabel, testId);

    /// <summary>Opens a native Top-Layer bottom sheet with a dynamic class expression.</summary>
    public int OpenBottomSheet(
        uint componentId,
        uint stableKey,
        string? cssClass,
        bool isOpen = true,
        bool isModal = true,
        bool closeOnOutsideClick = true,
        bool trapFocus = true,
        ushort eventSlotId = 0,
        string? ariaLabel = null,
        string? testId = null) =>
        OpenModalOverlayCore(WebNodeKind.BottomSheet, componentId, stableKey, _tree.AppendString(cssClass), isOpen, isModal, closeOnOutsideClick, trapFocus, eventSlotId, ariaLabel, testId);

    /// <summary>Closes the currently open bottom sheet container.</summary>
    public void CloseBottomSheet() => PopParentElement();

    private int OpenModalOverlayCore(
        WebNodeKind kind,
        uint componentId,
        uint stableKey,
        WebUtf8Slice classSlice,
        bool isOpen,
        bool isModal,
        bool closeOnOutsideClick,
        bool trapFocus,
        ushort eventSlotId,
        string? ariaLabel,
        string? testId)
    {
        WebNodeFlags flags = WebNodeFlags.None;
        if (isOpen) flags |= WebNodeFlags.OverlayOpen;
        if (isModal) flags |= WebNodeFlags.OverlayModal;
        if (closeOnOutsideClick) flags |= WebNodeFlags.OverlayDismissOnOutsideClick;
        if (trapFocus) flags |= WebNodeFlags.OverlayTrapFocus;

        WebUtf8Slice effectiveClassSlice = classSlice;
        ReadOnlySpan<byte> baseClass = kind == WebNodeKind.BottomSheet
            ? "ravia-bottom-sheet"u8
            : "ravia-dialog"u8;
        if (!classSlice.HasValue)
        {
            effectiveClassSlice = _tree.AppendUtf8(baseClass);
        }
        else if (_tree.GetSlice(classSlice).IndexOf(baseClass) < 0)
        {
            int start = _tree.Utf8Length;
            _ = _tree.AppendUtf8(baseClass);
            _ = _tree.AppendUtf8(" "u8);
            int curOffset = classSlice.Offset;
            int curLen = classSlice.Length;
            Span<byte> dst = _tree.ReserveUtf8Tail(curLen, out _);
            _tree.GetSlice(new WebUtf8Slice(curOffset, curLen)).CopyTo(dst);
            _tree.AdvanceUtf8(curLen);
            effectiveClassSlice = new WebUtf8Slice(start, _tree.Utf8Length - start);
        }

        var node = new WebNode
        {
            Kind = kind,
            NodeFlags = flags,
            EventSlotId = eventSlotId,
            EventMask = eventSlotId != 0 ? WebEventMask.Close : WebEventMask.None,
            ComponentId = componentId,
            StableKey = stableKey,
            ClassUtf8 = effectiveClassSlice,
            InlineStyleUtf8 = ExtractBracketDimensionStyle(_tree.GetSlice(effectiveClassSlice)),
            AriaLabelUtf8 = _tree.AppendString(ariaLabel),
            TestIdUtf8 = _tree.AppendString(testId),
            SemanticStates = isModal ? AccessibilityStates.Modal : AccessibilityStates.None,
            OverlayPlacement = kind == WebNodeKind.BottomSheet ? OverlayPlacement.ViewportBottom : OverlayPlacement.ViewportCenter,
        };
        int idx = _tree.AddNode(in node);
        _tree.PushParent(idx);
        return idx;
    }

    /// <summary>Opens a semantic <c>&lt;p&gt;</c> rich-text container supporting styled spans, clickable links, and line breaks (<c>0 B</c> GC).</summary>
    public int OpenRichText(
        uint componentId,
        uint stableKey,
        ReadOnlySpan<byte> cssClass,
        bool selectable = true,
        ushort eventSlotId = 0,
        InteractionFlags flags = InteractionFlags.None,
        string? ariaLabel = null,
        string? testId = null) =>
        OpenRichTextCore(componentId, stableKey, _tree.AppendUtf8(cssClass), selectable, eventSlotId, flags, ariaLabel, testId);

    /// <summary>Opens a semantic rich-text container with an interpolated class.</summary>
    public int OpenRichText(
        uint componentId,
        uint stableKey,
        [InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cssClass,
        bool selectable = true,
        ushort eventSlotId = 0,
        InteractionFlags flags = InteractionFlags.None,
        string? ariaLabel = null,
        string? testId = null) =>
        OpenRichTextCore(componentId, stableKey, cssClass.Slice, selectable, eventSlotId, flags, ariaLabel, testId);

    /// <summary>Opens a semantic rich-text container with a dynamic class expression.</summary>
    public int OpenRichText(
        uint componentId,
        uint stableKey,
        string? cssClass,
        bool selectable = true,
        ushort eventSlotId = 0,
        InteractionFlags flags = InteractionFlags.None,
        string? ariaLabel = null,
        string? testId = null) =>
        OpenRichTextCore(componentId, stableKey, _tree.AppendString(cssClass), selectable, eventSlotId, flags, ariaLabel, testId);

    private int OpenRichTextCore(
        uint componentId,
        uint stableKey,
        WebUtf8Slice classSlice,
        bool selectable,
        ushort eventSlotId,
        InteractionFlags flags,
        string? ariaLabel,
        string? testId)
    {
        var node = new WebNode
        {
            Kind = WebNodeKind.RichText,
            InteractionFlags = flags,
            EventSlotId = eventSlotId,
            ComponentId = componentId,
            StableKey = stableKey,
            ClassUtf8 = classSlice,
            InlineStyleUtf8 = ExtractBracketDimensionStyle(_tree.GetSlice(classSlice)),
            AriaLabelUtf8 = _tree.AppendString(ariaLabel),
            TestIdUtf8 = _tree.AppendString(testId),
        };
        int idx = _tree.AddNode(in node);
        if (!selectable)
        {
            _tree.AppendNodeInlineStyle(idx, _tree.AppendUtf8("user-select:none;"u8));
        }

        _tree.PushParent(idx);
        return idx;
    }

    /// <summary>Closes the currently open rich-text container.</summary>
    public void CloseRichText() => PopParentElement();

    /// <summary>Emits a styled or clickable inline <c>&lt;span&gt;</c> inside <c>&lt;RichText&gt;</c> with UTF-8 literal text (<c>0 B</c> GC).</summary>
    public int RichTextSpan(
        uint componentId,
        uint stableKey,
        ReadOnlySpan<byte> cssClass,
        ReadOnlySpan<byte> textUtf8,
        ushort eventSlotId = 0,
        bool isInteractiveLink = false) =>
        EmitRichTextSpanCore(componentId, stableKey, _tree.AppendUtf8(cssClass), _tree.AppendUtf8(textUtf8), eventSlotId, isInteractiveLink);

    /// <summary>Emits a styled or clickable inline <c>&lt;span&gt;</c> inside <c>&lt;RichText&gt;</c> with interpolated UTF-8 text (<c>0 B</c> GC).</summary>
    public int RichTextSpan(
        uint componentId,
        uint stableKey,
        ReadOnlySpan<byte> cssClass,
        [InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler text,
        ushort eventSlotId = 0,
        bool isInteractiveLink = false) =>
        EmitRichTextSpanCore(componentId, stableKey, _tree.AppendUtf8(cssClass), text.Slice, eventSlotId, isInteractiveLink);

    /// <summary>Emits a styled or clickable inline <c>&lt;span&gt;</c> with interpolated class and literal text.</summary>
    public int RichTextSpan(
        uint componentId,
        uint stableKey,
        [InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cssClass,
        ReadOnlySpan<byte> textUtf8,
        ushort eventSlotId = 0,
        bool isInteractiveLink = false) =>
        EmitRichTextSpanCore(componentId, stableKey, cssClass.Slice, _tree.AppendUtf8(textUtf8), eventSlotId, isInteractiveLink);

    /// <summary>Emits a styled or clickable inline <c>&lt;span&gt;</c> with interpolated class and interpolated text.</summary>
    public int RichTextSpan(
        uint componentId,
        uint stableKey,
        [InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cssClass,
        [InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler text,
        ushort eventSlotId = 0,
        bool isInteractiveLink = false) =>
        EmitRichTextSpanCore(componentId, stableKey, cssClass.Slice, text.Slice, eventSlotId, isInteractiveLink);

    /// <summary>Emits a styled or clickable inline <c>&lt;span&gt;</c> with dynamic class and literal text.</summary>
    public int RichTextSpan(
        uint componentId,
        uint stableKey,
        string? cssClass,
        ReadOnlySpan<byte> textUtf8,
        ushort eventSlotId = 0,
        bool isInteractiveLink = false) =>
        EmitRichTextSpanCore(componentId, stableKey, _tree.AppendString(cssClass), _tree.AppendUtf8(textUtf8), eventSlotId, isInteractiveLink);

    /// <summary>Emits a styled or clickable inline <c>&lt;span&gt;</c> with dynamic class and interpolated text.</summary>
    public int RichTextSpan(
        uint componentId,
        uint stableKey,
        string? cssClass,
        [InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler text,
        ushort eventSlotId = 0,
        bool isInteractiveLink = false) =>
        EmitRichTextSpanCore(componentId, stableKey, _tree.AppendString(cssClass), text.Slice, eventSlotId, isInteractiveLink);

    private int EmitRichTextSpanCore(
        uint componentId,
        uint stableKey,
        WebUtf8Slice classSlice,
        WebUtf8Slice textSlice,
        ushort eventSlotId,
        bool isInteractiveLink)
    {
        bool interactive = isInteractiveLink || eventSlotId != 0;
        var node = new WebNode
        {
            Kind = WebNodeKind.Text,
            InteractionFlags = interactive
                ? InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable
                : InteractionFlags.None,
            EventSlotId = eventSlotId,
            EventMask = interactive ? WebEventMask.Click | WebEventMask.KeyDown : WebEventMask.None,
            ComponentId = componentId,
            StableKey = stableKey,
            ClassUtf8 = classSlice,
            InlineStyleUtf8 = ExtractBracketDimensionStyle(_tree.GetSlice(classSlice)),
            PrimaryPayloadUtf8 = textSlice,
            HasSemanticRole = interactive,
            SemanticRole = interactive ? AccessibilityRole.Link : default,
            HasTabIndex = interactive,
            TabIndex = interactive ? (short)0 : WebNode.DefaultTabIndex,
        };
        return _tree.AddNode(in node);
    }

    /// <summary>Emits an explicit inline <c>&lt;br /&gt;</c> line break inside <c>&lt;RichText&gt;</c>.</summary>
    public void LineBreak(uint componentId, uint stableKey)
    {
        var node = new WebNode
        {
            Kind = WebNodeKind.LineBreak,
            ComponentId = componentId,
            StableKey = stableKey,
        };
        _ = _tree.AddNode(in node);
    }

    /// <summary>Opens a <c>&lt;SelectionArea&gt;</c> or <c>&lt;SelectionOptOut&gt;</c> container (<c>0 B</c> GC).</summary>
    public int OpenSelectionArea(
        uint componentId,
        uint stableKey,
        ReadOnlySpan<byte> cssClass,
        bool isOptOut = false,
        ushort eventSlotId = 0,
        string? ariaLabel = null,
        string? testId = null) =>
        OpenSelectionAreaCore(componentId, stableKey, _tree.AppendUtf8(cssClass), isOptOut, eventSlotId, ariaLabel, testId);

    /// <summary>Opens a selection container with an interpolated class.</summary>
    public int OpenSelectionArea(
        uint componentId,
        uint stableKey,
        [InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cssClass,
        bool isOptOut = false,
        ushort eventSlotId = 0,
        string? ariaLabel = null,
        string? testId = null) =>
        OpenSelectionAreaCore(componentId, stableKey, cssClass.Slice, isOptOut, eventSlotId, ariaLabel, testId);

    /// <summary>Opens a selection container with a dynamic class expression.</summary>
    public int OpenSelectionArea(
        uint componentId,
        uint stableKey,
        string? cssClass,
        bool isOptOut = false,
        ushort eventSlotId = 0,
        string? ariaLabel = null,
        string? testId = null) =>
        OpenSelectionAreaCore(componentId, stableKey, _tree.AppendString(cssClass), isOptOut, eventSlotId, ariaLabel, testId);

    private int OpenSelectionAreaCore(
        uint componentId,
        uint stableKey,
        WebUtf8Slice classSlice,
        bool isOptOut,
        ushort eventSlotId,
        string? ariaLabel,
        string? testId)
    {
        var node = new WebNode
        {
            Kind = WebNodeKind.Box,
            EventSlotId = eventSlotId,
            ComponentId = componentId,
            StableKey = stableKey,
            ClassUtf8 = classSlice,
            InlineStyleUtf8 = ExtractBracketDimensionStyle(_tree.GetSlice(classSlice)),
            AriaLabelUtf8 = _tree.AppendString(ariaLabel),
            TestIdUtf8 = _tree.AppendString(testId),
        };
        int idx = _tree.AddNode(in node);
        _tree.AppendNodeInlineStyle(idx, _tree.AppendUtf8(isOptOut ? "user-select:none;"u8 : "user-select:text;"u8));
        _tree.PushParent(idx);
        return idx;
    }

    /// <summary>Closes the currently open selection container.</summary>
    public void CloseSelectionArea() => PopParentElement();

    /// <summary>
    /// Opens a scrollable DOM container synchronized with <see cref="ComponentHost.ScrollStates"/>
    /// for windowed <c>&lt;Virtualize&gt;</c>, <c>OnEndReached</c>, <c>ScrollToEndKey</c>, and
    /// <see cref="RaviaScrollController"/> (<c>0 B</c> steady-state GC).
    /// </summary>
    public int OpenScrollView(
        uint componentId,
        uint stableKey,
        ReadOnlySpan<byte> cssClass,
        ScrollDirection direction = ScrollDirection.Vertical,
        ushort eventSlotId = 0,
        int scrollToEndKey = 0,
        bool anchorBottom = false,
        RaviaScrollController? controller = null,
        string? ariaLabel = null,
        string? testId = null,
        float gapRow = 0f,
        float gapColumn = 0f,
        float initialViewportWidth = 0f,
        float initialViewportHeight = 0f,
        bool hasEndReachedHandler = false,
        float endReachedThreshold = 120f) =>
        OpenScrollViewCore(
            componentId,
            stableKey,
            _tree.AppendUtf8(cssClass),
            direction,
            eventSlotId,
            scrollToEndKey,
            anchorBottom,
            controller,
            ariaLabel,
            testId,
            gapRow,
            gapColumn,
            initialViewportWidth,
            initialViewportHeight,
            hasEndReachedHandler,
            endReachedThreshold);

    /// <summary>Opens a synchronized scrollable DOM container with an interpolated class.</summary>
    public int OpenScrollView(
        uint componentId,
        uint stableKey,
        [InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cssClass,
        ScrollDirection direction = ScrollDirection.Vertical,
        ushort eventSlotId = 0,
        int scrollToEndKey = 0,
        bool anchorBottom = false,
        RaviaScrollController? controller = null,
        string? ariaLabel = null,
        string? testId = null,
        float gapRow = 0f,
        float gapColumn = 0f,
        float initialViewportWidth = 0f,
        float initialViewportHeight = 0f,
        bool hasEndReachedHandler = false,
        float endReachedThreshold = 120f) =>
        OpenScrollViewCore(
            componentId,
            stableKey,
            cssClass.Slice,
            direction,
            eventSlotId,
            scrollToEndKey,
            anchorBottom,
            controller,
            ariaLabel,
            testId,
            gapRow,
            gapColumn,
            initialViewportWidth,
            initialViewportHeight,
            hasEndReachedHandler,
            endReachedThreshold);

    /// <summary>Opens a synchronized scrollable DOM container with a dynamic class expression.</summary>
    public int OpenScrollView(
        uint componentId,
        uint stableKey,
        string? cssClass,
        ScrollDirection direction = ScrollDirection.Vertical,
        ushort eventSlotId = 0,
        int scrollToEndKey = 0,
        bool anchorBottom = false,
        RaviaScrollController? controller = null,
        string? ariaLabel = null,
        string? testId = null,
        float gapRow = 0f,
        float gapColumn = 0f,
        float initialViewportWidth = 0f,
        float initialViewportHeight = 0f,
        bool hasEndReachedHandler = false,
        float endReachedThreshold = 120f) =>
        OpenScrollViewCore(
            componentId,
            stableKey,
            _tree.AppendString(cssClass),
            direction,
            eventSlotId,
            scrollToEndKey,
            anchorBottom,
            controller,
            ariaLabel,
            testId,
            gapRow,
            gapColumn,
            initialViewportWidth,
            initialViewportHeight,
            hasEndReachedHandler,
            endReachedThreshold);

    private int OpenScrollViewCore(
        uint componentId,
        uint stableKey,
        WebUtf8Slice classSlice,
        ScrollDirection direction,
        ushort eventSlotId,
        int scrollToEndKey,
        bool anchorBottom,
        RaviaScrollController? controller,
        string? ariaLabel,
        string? testId,
        float gapRow,
        float gapColumn,
        float initialViewportWidth,
        float initialViewportHeight,
        bool hasEndReachedHandler,
        float endReachedThreshold)
    {
        ref RaviaWebHost.WebScrollSlotRecord rec = ref _webHost.GetOrCreateWebScrollSlot(componentId, stableKey, out _);
        float hintW = float.IsFinite(initialViewportWidth) && initialViewportWidth > 0f ? initialViewportWidth : _viewportBox.Width;
        float hintH = float.IsFinite(initialViewportHeight) && initialViewportHeight > 0f ? initialViewportHeight : _viewportBox.Height;
        if (!rec.HasDomMeasurement)
        {
            rec.ViewportWidth = hintW;
            rec.ViewportHeight = hintH;
        }

        float seedW = rec.HasDomMeasurement && rec.ViewportWidth > 0f ? rec.ViewportWidth : hintW;
        float seedH = rec.HasDomMeasurement && rec.ViewportHeight > 0f ? rec.ViewportHeight : hintH;

        int scrollSlot = _componentHost.ScrollStates.UseScrollState(
            new ComponentId(componentId),
            stableKey,
            direction,
            seedW,
            seedH,
            _componentHost.CurrentFrame,
            out float offsetX,
            out float offsetY,
            out _,
            scrollToEndKey,
            anchorBottom);

        // Allocate real synthetic child ElementNodes under scratch root 0 every RenderWeb pass
        // so ScrollStateTable.SyncFromLayout operates natively across half-arena flips.
        Style vpStyle = Style.Default;
        vpStyle.Flags |= StyleFlags.RoleScrollArea;
        uint vpNodeIdx = _scratchFrameBuilder.OpenBox(in vpStyle, componentId, stableKey, InteractionFlags.Scrollable, eventSlotId);
        uint contentNodeIdx = _scratchFrameBuilder.OpenBox(Style.Default, componentId, RaviaKeys.Combine(stableKey, ScrollContentKeySalt));
        _scratchFrameBuilder.CloseBox();
        _scratchFrameBuilder.CloseBox();

        _componentHost.ScrollStates.BindNodes(scrollSlot, vpNodeIdx, contentNodeIdx);
        _componentHost.ScrollStates.ConfigureRefreshAndPaging(
            scrollSlot,
            eventSlotId,
            enablePullToRefresh: false,
            isRefreshing: false,
            pullThresholdPx: ScrollStateTable.DefaultPullToRefreshThresholdPx,
            hasEndReachedHandler: hasEndReachedHandler,
            endReachedThresholdPx: endReachedThreshold,
            out _,
            out _);

        if (controller is not null)
        {
            _componentHost.ScrollStates.AttachController(scrollSlot, controller, _componentHost);
        }

        var node = new WebNode
        {
            Kind = WebNodeKind.ScrollView,
            InteractionFlags = InteractionFlags.Scrollable,
            EventSlotId = eventSlotId,
            EventMask = WebEventMask.ScrollSync,
            ComponentId = componentId,
            StableKey = stableKey,
            ClassUtf8 = classSlice,
            InlineStyleUtf8 = ExtractBracketDimensionStyle(_tree.GetSlice(classSlice)),
            AriaLabelUtf8 = _tree.AppendString(ariaLabel),
            TestIdUtf8 = _tree.AppendString(testId),
        };
        int nodeIdx = _tree.AddNode(in node);

        rec.ScrollSlotIndex = scrollSlot;
        rec.ViewportNodeIndex = vpNodeIdx;
        rec.ContentNodeIndex = contentNodeIdx;
        rec.WebNodeIndex = nodeIdx;
        rec.VisitedFrame = _componentHost.CurrentFrame;
        if (!rec.HasDomMeasurement)
        {
            rec.OffsetX = offsetX;
            rec.OffsetY = offsetY;
        }

        var scope = new WebScrollScope
        {
            ScrollSlotIndex = scrollSlot,
            ComponentId = componentId,
            StableKey = stableKey,
            ScrollNodeIndex = nodeIdx,
            OffsetX = offsetX,
            OffsetY = offsetY,
            ViewportWidth = seedW,
            ViewportHeight = seedH,
            GapRow = float.IsFinite(gapRow) && gapRow > 0f ? gapRow : 0f,
            GapColumn = float.IsFinite(gapColumn) && gapColumn > 0f ? gapColumn : 0f,
            Direction = direction,
        };
        _tree.PushScrollScope(in scope);
        _tree.PushParent(nodeIdx);
        return nodeIdx;
    }

    /// <summary>Closes the currently open synchronized scroll container.</summary>
    public void CloseScrollView()
    {
        _tree.PopScrollScope();
        PopParentElement();
    }

    /// <summary>
    /// Computes the visible item window for a DOM <c>&lt;Virtualize&gt;</c> using the enclosing
    /// <see cref="OpenScrollView(uint, uint, ReadOnlySpan{byte}, ScrollDirection, ushort, int, bool, RaviaScrollController?, string?, string?, float, float, float, float, bool, float)"/>
    /// scope's offset, viewport extent, and CSS gap, emitting the leading spacer (<c>0 B</c> steady-state GC).
    /// </summary>
    public VirtualizeWindow BeginVirtualize(
        uint componentId,
        uint stableKey,
        int itemCount,
        float estimatedItemSize = 40f,
        int overscan = 3,
        int resetKey = 0,
        Orientation orientation = Orientation.Vertical,
        int ensureVisibleIndex = -1,
        float ensureVisibleMargin = 0f,
        int ensureVisibleKey = 0)
    {
        bool hasScope = _tree.TryPeekScrollScope(out WebScrollScope scope);
        bool horiz = orientation == Orientation.Horizontal;
        int scrollSlot = hasScope ? scope.ScrollSlotIndex : -1;
        float scrollOffset = hasScope ? (horiz ? scope.OffsetX : scope.OffsetY) : 0f;
        float viewportExtent = hasScope
            ? (horiz ? scope.ViewportWidth : scope.ViewportHeight)
            : (horiz ? _viewportBox.Width : _viewportBox.Height);
        float gap = hasScope ? (horiz ? scope.GapColumn : scope.GapRow) : 0f;

        VirtualizeWindow window = _componentHost.VirtualizeStates.BeginWindowCore(
            new ComponentId(componentId),
            stableKey,
            itemCount,
            estimatedItemSize,
            overscan,
            resetKey,
            scrollSlot,
            scrollOffset,
            viewportExtent,
            gap,
            _componentHost.CurrentFrame,
            orientation,
            ensureVisibleIndex,
            ensureVisibleMargin,
            ensureVisibleKey,
            _componentHost.ScrollStates,
            out bool scrollOffsetAdjusted,
            out float adjustedScrollOffset);

        if (hasScope && scrollOffsetAdjusted && (uint)scope.ScrollNodeIndex < (uint)_tree.NodeCount)
        {
            ref WebNode scrollNode = ref _tree.GetNodeRef(scope.ScrollNodeIndex);
            scrollNode.HasProgrammaticScroll = true;
            scrollNode.ProgrammaticScrollX = horiz ? adjustedScrollOffset : scope.OffsetX;
            scrollNode.ProgrammaticScrollY = horiz ? scope.OffsetY : adjustedScrollOffset;

            ref RaviaWebHost.WebScrollSlotRecord rec = ref _webHost.GetOrCreateWebScrollSlot(scope.ComponentId, scope.StableKey, out _);
            rec.OffsetX = scrollNode.ProgrammaticScrollX;
            rec.OffsetY = scrollNode.ProgrammaticScrollY;
        }

        if (window.TopSpacerPx > 0.5f)
        {
            EmitVirtualizeSpacer(
                componentId,
                RaviaKeys.Combine((uint)(window.SlotIndex + 1), VirtualizeLeadSpacerSalt),
                window.TopSpacerPx,
                horiz);
        }

        return window;
    }

    /// <summary>Marks the start of a virtualized item within <see cref="BeginVirtualize"/> (zero-node wrapper hook).</summary>
    public void BeginVirtualizeItem(int slotIndex, int itemIndex, Orientation orientation = Orientation.Vertical)
    {
        _ = slotIndex;
        _ = itemIndex;
        _ = orientation;
    }

    /// <summary>Marks the end of a virtualized item within <see cref="BeginVirtualize"/>.</summary>
    public void EndVirtualizeItem()
    {
    }

    /// <summary>Completes a <see cref="BeginVirtualize"/> window, emitting the trailing spacer when needed (<c>0 B</c> GC).</summary>
    public void EndVirtualize(in VirtualizeWindow window)
    {
        if (window.BottomSpacerPx <= 0.5f)
        {
            return;
        }

        uint ownerComp = 0u;
        int parentIdx = _tree.CurrentParentIndex;
        if (parentIdx >= 0)
        {
            ownerComp = _tree.GetNodeRef(parentIdx).ComponentId;
        }

        EmitVirtualizeSpacer(
            ownerComp,
            RaviaKeys.Combine((uint)(window.SlotIndex + 1), VirtualizeTrailSpacerSalt),
            window.BottomSpacerPx,
            window.Orientation == Orientation.Horizontal);
    }

    private void EmitVirtualizeSpacer(uint componentId, uint spacerKey, float extentPx, bool horizontal)
    {
        int start = _tree.Utf8Length;
        _ = _tree.AppendUtf8(horizontal ? "width:"u8 : "height:"u8);
        _tree.AppendFloatUtf8(extentPx);
        _ = _tree.AppendUtf8("px;flex-shrink:0;"u8);
        var styleSlice = new WebUtf8Slice(start, _tree.Utf8Length - start);

        var spacer = new WebNode
        {
            Kind = WebNodeKind.Box,
            ComponentId = componentId,
            StableKey = spacerKey,
            InlineStyleUtf8 = styleSlice,
            AriaHidden = true,
        };
        _ = _tree.AddNode(in spacer);
    }

    /// <summary>
    /// Opens an HTML5 <c>&lt;Draggable&gt;</c> container, staging unboxed <paramref name="payload"/> into
    /// <see cref="ComponentHost.DragSession"/> and registering a synthetic scratch-arena node (<c>0 B</c> GC).
    /// </summary>
    public int BeginDraggable<TPayload>(
        uint componentId,
        uint stableKey,
        ReadOnlySpan<byte> cssClass,
        in TPayload payload,
        DragTrigger trigger = DragTrigger.PointerMove,
        ushort eventSlotId = 0,
        InteractionFlags flags = InteractionFlags.None,
        string? ariaLabel = null,
        string? testId = null) =>
        BeginDraggableCore(componentId, stableKey, _tree.AppendUtf8(cssClass), in payload, trigger, eventSlotId, flags, ariaLabel, testId);

    /// <summary>Opens an HTML5 <c>&lt;Draggable&gt;</c> container with an interpolated class.</summary>
    public int BeginDraggable<TPayload>(
        uint componentId,
        uint stableKey,
        [InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cssClass,
        in TPayload payload,
        DragTrigger trigger = DragTrigger.PointerMove,
        ushort eventSlotId = 0,
        InteractionFlags flags = InteractionFlags.None,
        string? ariaLabel = null,
        string? testId = null) =>
        BeginDraggableCore(componentId, stableKey, cssClass.Slice, in payload, trigger, eventSlotId, flags, ariaLabel, testId);

    /// <summary>Opens an HTML5 <c>&lt;Draggable&gt;</c> container with a dynamic class expression.</summary>
    public int BeginDraggable<TPayload>(
        uint componentId,
        uint stableKey,
        string? cssClass,
        in TPayload payload,
        DragTrigger trigger = DragTrigger.PointerMove,
        ushort eventSlotId = 0,
        InteractionFlags flags = InteractionFlags.None,
        string? ariaLabel = null,
        string? testId = null) =>
        BeginDraggableCore(componentId, stableKey, _tree.AppendString(cssClass), in payload, trigger, eventSlotId, flags, ariaLabel, testId);

    private int BeginDraggableCore<TPayload>(
        uint componentId,
        uint stableKey,
        WebUtf8Slice classSlice,
        in TPayload payload,
        DragTrigger trigger,
        ushort eventSlotId,
        InteractionFlags flags,
        string? ariaLabel,
        string? testId)
    {
        uint currentFrame = _componentHost.CurrentFrame;
        int channelId = _componentHost.DragSession.StagePayload(componentId, stableKey, in payload, currentFrame);
        uint arenaNodeIdx = _scratchFrameBuilder.OpenBox(Style.Default, componentId, stableKey, flags | InteractionFlags.Clickable, eventSlotId);
        _scratchFrameBuilder.CloseBox();

        GestureCapabilities caps = GestureCapabilities.Draggable;
        if (trigger == DragTrigger.LongPress)
        {
            caps |= GestureCapabilities.DraggableLongPress;
        }

        _componentHost.GestureTargets.Register(componentId, stableKey, arenaNodeIdx, eventSlotId, caps, channelId, currentFrame);

        var node = new WebNode
        {
            Kind = WebNodeKind.Box,
            InteractionFlags = flags | InteractionFlags.Clickable,
            EventSlotId = eventSlotId,
            EventMask = WebEventMask.Draggable,
            ComponentId = componentId,
            StableKey = stableKey,
            ClassUtf8 = classSlice,
            InlineStyleUtf8 = ExtractBracketDimensionStyle(_tree.GetSlice(classSlice)),
            AriaLabelUtf8 = _tree.AppendString(ariaLabel),
            TestIdUtf8 = _tree.AppendString(testId),
        };
        int idx = _tree.AddNode(in node);
        _tree.PushParent(idx);
        return idx;
    }

    /// <summary>Closes the currently open <c>&lt;Draggable&gt;</c> container.</summary>
    public void EndDraggable() => PopParentElement();

    /// <summary>
    /// Opens an HTML5 <c>&lt;DropTarget&gt;</c> container bound to <see cref="DragChannelKey{TPayload}"/>
    /// and registered on a synthetic scratch-arena child node (<c>0 B</c> GC).
    /// </summary>
    public int BeginDropTarget<TPayload>(
        uint componentId,
        uint stableKey,
        ReadOnlySpan<byte> cssClass,
        bool hasCanAccept = false,
        ushort eventSlotId = 0,
        InteractionFlags flags = InteractionFlags.None,
        string? ariaLabel = null,
        string? testId = null) =>
        BeginDropTargetCore<TPayload>(componentId, stableKey, _tree.AppendUtf8(cssClass), hasCanAccept, eventSlotId, flags, ariaLabel, testId);

    /// <summary>Opens an HTML5 <c>&lt;DropTarget&gt;</c> container with an interpolated class.</summary>
    public int BeginDropTarget<TPayload>(
        uint componentId,
        uint stableKey,
        [InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cssClass,
        bool hasCanAccept = false,
        ushort eventSlotId = 0,
        InteractionFlags flags = InteractionFlags.None,
        string? ariaLabel = null,
        string? testId = null) =>
        BeginDropTargetCore<TPayload>(componentId, stableKey, cssClass.Slice, hasCanAccept, eventSlotId, flags, ariaLabel, testId);

    /// <summary>Opens an HTML5 <c>&lt;DropTarget&gt;</c> container with a dynamic class expression.</summary>
    public int BeginDropTarget<TPayload>(
        uint componentId,
        uint stableKey,
        string? cssClass,
        bool hasCanAccept = false,
        ushort eventSlotId = 0,
        InteractionFlags flags = InteractionFlags.None,
        string? ariaLabel = null,
        string? testId = null) =>
        BeginDropTargetCore<TPayload>(componentId, stableKey, _tree.AppendString(cssClass), hasCanAccept, eventSlotId, flags, ariaLabel, testId);

    private int BeginDropTargetCore<TPayload>(
        uint componentId,
        uint stableKey,
        WebUtf8Slice classSlice,
        bool hasCanAccept,
        ushort eventSlotId,
        InteractionFlags flags,
        string? ariaLabel,
        string? testId)
    {
        uint currentFrame = _componentHost.CurrentFrame;
        int channelId = DragChannelKey<TPayload>.Id;
        uint arenaNodeIdx = _scratchFrameBuilder.OpenBox(Style.Default, componentId, stableKey, flags, eventSlotId);
        _scratchFrameBuilder.CloseBox();

        GestureCapabilities caps = GestureCapabilities.DropTarget;
        if (hasCanAccept)
        {
            caps |= GestureCapabilities.DropHasCanAccept;
        }

        _componentHost.GestureTargets.Register(componentId, stableKey, arenaNodeIdx, eventSlotId, caps, channelId, currentFrame);

        var node = new WebNode
        {
            Kind = WebNodeKind.Box,
            InteractionFlags = flags,
            EventSlotId = eventSlotId,
            EventMask = WebEventMask.DropTarget,
            ComponentId = componentId,
            StableKey = stableKey,
            ClassUtf8 = classSlice,
            InlineStyleUtf8 = ExtractBracketDimensionStyle(_tree.GetSlice(classSlice)),
            AriaLabelUtf8 = _tree.AppendString(ariaLabel),
            TestIdUtf8 = _tree.AppendString(testId),
        };
        int idx = _tree.AddNode(in node);
        _tree.PushParent(idx);
        return idx;
    }

    /// <summary>Closes the currently open <c>&lt;DropTarget&gt;</c> container.</summary>
    public void EndDropTarget() => PopParentElement();
}
