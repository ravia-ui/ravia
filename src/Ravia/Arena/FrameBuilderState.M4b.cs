using System.Runtime.CompilerServices;
using System.Text;

namespace Ravia;

/// <summary>
/// Stack-only scope suppressing all <see cref="InteractionFlags"/> on nodes emitted inside an
/// exiting <see cref="AnimatedPresence"/> subtree (0 B GC, 0 ABI bits).
/// </summary>
public ref struct InteractionSuppressionScope
{
    private ref FrameBuilderState _state;
    private bool _active;

    internal InteractionSuppressionScope(ref FrameBuilderState state)
    {
        _state = ref state;
        _state.PushSuppressInteraction();
        _active = true;
    }

    /// <summary>Restores the previous interaction suppression depth.</summary>
    public void Dispose()
    {
        if (_active)
        {
            _active = false;
            _state.PopSuppressInteraction();
        }
    }
}

internal unsafe partial struct FrameBuilderState
{
    /// <summary>Default logical icon dimension in points when <c>Width</c>/<c>Height</c> are <c>Auto</c>.</summary>
    private const float DefaultIconSizePt = 20f;

    /// <summary>Default SVG viewBox dimension for monochrome <c>&lt;Icon&gt;</c> elements.</summary>
    private const float DefaultIconViewBox = 24f;

    /// <summary>Maximum accepted UTF-8 byte length for custom SVG icon paths (matches native <c>MAX_SVG_PATH_BYTES</c>).</summary>
    internal const int MaxSvgPathBytes = 8192;

    internal readonly bool IsInteractionSuppressed => _suppressInteractionDepth > 0;

    internal void PushSuppressInteraction()
    {
        EnsureActive();
        _suppressInteractionDepth++;
    }

    internal void PopSuppressInteraction()
    {
        if (_suppressInteractionDepth > 0)
        {
            _suppressInteractionDepth--;
        }
    }

    /// <summary>Emits a built-in curated monochrome <see cref="RaviaIcon"/> leaf node (0 B GC).</summary>
    internal uint Icon(
        in Style style,
        RaviaIcon icon,
        float strokeWidth = 0f,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot,
        RippleColorMode rippleColorMode = RippleColorMode.Auto)
    {
        EnsureActive();
        if (_skippedDepth > 0 || (_depth == 0 && _rootNodeIndex != ElementNode.NoneIndex))
        {
            _truncated = true;
            return ElementNode.NoneIndex;
        }

        Style iconStyle = PrepareIconStyle(in style, DefaultIconViewBox, strokeWidth);
        return EmitNode(
            ElementKind.Icon,
            in iconStyle,
            (uint)icon,
            0u,
            componentId,
            stableKey,
            interaction,
            eventSlotId,
            rippleColorMode: rippleColorMode);
    }

    /// <summary>Emits a monochrome <c>&lt;Icon&gt;</c> leaf node backed by a cached <see cref="RaviaIconAsset"/> (0 B steady-state GC).</summary>
    internal uint IconAsset(
        in Style style,
        RaviaIconAsset? asset,
        float? viewBoxOverride = null,
        float? strokeWidthOverride = null,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot,
        RippleColorMode rippleColorMode = RippleColorMode.Auto)
    {
        if (asset is null || !asset.IsValid)
        {
            return IconPath(
                in style,
                ReadOnlySpan<byte>.Empty,
                viewBoxOverride ?? DefaultIconViewBox,
                strokeWidthOverride ?? 0f,
                componentId,
                stableKey,
                interaction,
                eventSlotId,
                rippleColorMode);
        }

        return IconPath(
            in style,
            asset.PathUtf8,
            viewBoxOverride ?? asset.ViewBox,
            strokeWidthOverride ?? asset.DefaultStrokeWidth,
            componentId,
            stableKey,
            interaction,
            eventSlotId,
            rippleColorMode);
    }

    /// <summary>Emits a custom monochrome SVG path <c>&lt;Icon&gt;</c> leaf node from UTF-8 bytes (0 B GC).</summary>
    internal uint IconPath(
        in Style style,
        ReadOnlySpan<byte> svgPathUtf8,
        float viewBox = DefaultIconViewBox,
        float strokeWidth = 0f,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot,
        RippleColorMode rippleColorMode = RippleColorMode.Auto)
    {
        EnsureActive();
        if (_skippedDepth > 0 || (_depth == 0 && _rootNodeIndex != ElementNode.NoneIndex))
        {
            _truncated = true;
            return ElementNode.NoneIndex;
        }

        uint offset = 0;
        uint len = 0;
        if (!svgPathUtf8.IsEmpty && svgPathUtf8.Length <= MaxSvgPathBytes)
        {
            if ((ulong)_utf8ByteCount + (ulong)svgPathUtf8.Length > FrameArena.Utf8CapacityBytes)
            {
                _truncated = true;
                return ElementNode.NoneIndex;
            }

            offset = _utf8ByteCount;
            svgPathUtf8.CopyTo(new Span<byte>(_utf8Base + _utf8ByteCount, svgPathUtf8.Length));
            len = (uint)svgPathUtf8.Length;
            _utf8ByteCount += len;
        }

        Style iconStyle = PrepareIconStyle(in style, viewBox, strokeWidth);
        return EmitNode(
            ElementKind.Icon,
            in iconStyle,
            offset,
            len,
            componentId,
            stableKey,
            interaction,
            eventSlotId,
            rippleColorMode: rippleColorMode);
    }

    /// <summary>Emits a custom monochrome SVG path <c>&lt;Icon&gt;</c> leaf node from a managed string (0 B GC for paths &lt;= 512 bytes).</summary>
    internal uint IconPath(
        in Style style,
        string? svgPath,
        float viewBox = DefaultIconViewBox,
        float strokeWidth = 0f,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot,
        RippleColorMode rippleColorMode = RippleColorMode.Auto)
    {
        if (string.IsNullOrEmpty(svgPath))
        {
            return IconPath(in style, ReadOnlySpan<byte>.Empty, viewBox, strokeWidth, componentId, stableKey, interaction, eventSlotId, rippleColorMode);
        }

        Span<byte> stackBuf = stackalloc byte[512];
        int byteCount = Encoding.UTF8.GetByteCount(svgPath);
        if (byteCount > MaxSvgPathBytes)
        {
            return IconPath(in style, ReadOnlySpan<byte>.Empty, viewBox, strokeWidth, componentId, stableKey, interaction, eventSlotId, rippleColorMode);
        }

        if (byteCount <= stackBuf.Length)
        {
            int written = Encoding.UTF8.GetBytes(svgPath, stackBuf);
            return IconPath(in style, stackBuf[..written], viewBox, strokeWidth, componentId, stableKey, interaction, eventSlotId, rippleColorMode);
        }

        EnsureActive();
        if (_skippedDepth > 0 || (_depth == 0 && _rootNodeIndex != ElementNode.NoneIndex))
        {
            _truncated = true;
            return ElementNode.NoneIndex;
        }

        if ((ulong)_utf8ByteCount + (ulong)byteCount > FrameArena.Utf8CapacityBytes)
        {
            _truncated = true;
            return ElementNode.NoneIndex;
        }

        uint offset = _utf8ByteCount;
        int writtenDirect = Encoding.UTF8.GetBytes(svgPath, new Span<byte>(_utf8Base + _utf8ByteCount, byteCount));
        _utf8ByteCount += (uint)writtenDirect;
        Style iconStyle = PrepareIconStyle(in style, viewBox, strokeWidth);
        return EmitNode(
            ElementKind.Icon,
            in iconStyle,
            offset,
            (uint)writtenDirect,
            componentId,
            stableKey,
            interaction,
            eventSlotId,
            rippleColorMode: rippleColorMode);
    }

    /// <summary>Appends an explicit single-pass SDF <see cref="RippleEffect"/> targeting <paramref name="effect"/> (0 B GC).</summary>
    internal bool EmitRipple(in RippleEffect effect)
    {
        EnsureActive();
        if (_rippleCount >= FrameArena.MaxRipples || effect.TargetNodeIndex >= _nodeCount)
        {
            return false;
        }

        _ripples[_rippleCount++] = effect;
        _arena.SyncRippleCount(_rippleCount);
        return true;
    }

    private void EmitActiveRipplesForNode(
        uint nodeIndex,
        uint componentId,
        uint stableKey,
        RippleColorMode colorMode)
    {
        if (_componentHost is null ||
            colorMode == RippleColorMode.None ||
            componentId == 0 ||
            stableKey == 0 ||
            _rippleCount >= FrameArena.MaxRipples)
        {
            return;
        }

        RipplePool? pool = _componentHost.Ripples;
        if (pool is null || pool.ActiveCount == 0)
        {
            return;
        }

        ColorToken color = colorMode == RippleColorMode.Accent
            ? ColorToken.FromTheme(ThemeColorId.Accent)
            : ColorToken.FromTheme(ThemeColorId.TextPrimary);
        int remaining = FrameArena.MaxRipples - (int)_rippleCount;
        int written = pool.CopyActiveForNode(
            new ComponentId(componentId),
            stableKey,
            nodeIndex,
            color,
            new Span<RippleEffect>(_ripples + _rippleCount, remaining));
        if (written > 0)
        {
            _rippleCount += (uint)written;
            _arena.SyncRippleCount(_rippleCount);
        }
    }

    /// <summary>
    /// Emits a multi-line wrapped <c>&lt;TextArea&gt;</c> with vertical scrolling, per-line selection
    /// highlight quads (<c>stackalloc</c>, 0 B GC), wrapped IME preedit underlines, caret, and scrollbar thumb.
    /// </summary>
    internal uint TextArea(
        in Style inputStyle,
        string? value,
        bool hasControlledValue,
        ReadOnlySpan<byte> placeholderUtf8,
        int rows,
        bool isReadOnly,
        uint componentId,
        uint stableKey,
        InteractionFlags interaction,
        ushort eventSlotId,
        bool applyDefaultFocusRing = true,
        uint userKey = 0) =>
        TextAreaCore(
            in inputStyle,
            value,
            hasControlledValue,
            syncUtf8: ReadOnlySpan<byte>.Empty,
            useUtf8Sync: false,
            applySyncUtf8: false,
            placeholderUtf8,
            rows,
            isReadOnly,
            componentId,
            stableKey,
            interaction,
            eventSlotId,
            applyDefaultFocusRing,
            userKey);

    internal uint TextAreaCore(
        in Style inputStyle,
        string? value,
        bool hasControlledValue,
        ReadOnlySpan<byte> syncUtf8,
        bool useUtf8Sync,
        bool applySyncUtf8,
        ReadOnlySpan<byte> placeholderUtf8,
        int rows,
        bool isReadOnly,
        uint componentId,
        uint stableKey,
        InteractionFlags interaction,
        ushort eventSlotId,
        bool applyDefaultFocusRing = true,
        uint userKey = 0)
    {
        EnsureActive();
        if (_skippedDepth > 0 || (_depth == 0 && _rootNodeIndex != ElementNode.NoneIndex))
        {
            _truncated = true;
            return ElementNode.NoneIndex;
        }

        Style style = inputStyle;
        ApplyDiagnosticsOverrideIfAny(componentId, stableKey, ref style);

        float fontSize = float.IsFinite(style.FontSize) && style.FontSize > 0f ? style.FontSize : 14f;
        float lineHeight = float.IsFinite(style.LineHeight) && style.LineHeight > 0f
            ? style.LineHeight
            : MathF.Ceiling(fontSize * 1.35f);
        ushort fontWeight = style.FontWeight is >= 100 and <= 900 ? style.FontWeight : (ushort)400;
        int clampedRows = Math.Clamp(rows <= 0 ? 4 : rows, 1, 64);

        TextInputStateTable.TextInputSlot? slot = null;
        if (_componentHost is not null && componentId != 0 && stableKey != 0)
        {
            slot = useUtf8Sync
                ? _componentHost.TextInputStates.AcquireForRenderWithUtf8Sync(
                    new ComponentId(componentId),
                    stableKey,
                    syncUtf8,
                    applySyncUtf8,
                    isPassword: false,
                    isReadOnly,
                    eventSlotId,
                    fontSize,
                    lineHeight,
                    fontWeight,
                    _arena.DpiScale,
                    _componentHost.CurrentFrame,
                    userKey,
                    isMultiline: true)
                : _componentHost.TextInputStates.AcquireForRender(
                    new ComponentId(componentId),
                    stableKey,
                    value,
                    hasControlledValue,
                    isPassword: false,
                    isReadOnly,
                    eventSlotId,
                    fontSize,
                    lineHeight,
                    fontWeight,
                    _arena.DpiScale,
                    _componentHost.CurrentFrame,
                    userKey,
                    isMultiline: true);
        }

        bool focused = componentId != 0 && stableKey != 0 && IsFocused(componentId, stableKey);
        float borderPx = float.IsFinite(style.BorderWidth) && style.BorderWidth > 0f ? style.BorderWidth : 0f;
        float padY = MathF.Max(0f, style.Padding.Top) + MathF.Max(0f, style.Padding.Bottom);

        Style outerStyle = style;
        outerStyle.Direction = FlexDirection.Column;
        outerStyle.JustifyContent = JustifyContent.FlexStart;
        outerStyle.AlignItems = AlignItems.Stretch;
        outerStyle.Overflow = OverflowMode.Clip;
        outerStyle.OverflowY = OverflowAxis.Clip;
        outerStyle.Flags = (outerStyle.Flags & ~(StyleFlags.TextNoWrap | StyleFlags.TextEllipsis | StyleFlags.DisplayGrid | StyleFlags.GridAutoFit)) | StyleFlags.RoleTextInput;
        if (outerStyle.Height.Unit == DimensionUnit.Auto && outerStyle.FlexGrow <= 0f)
        {
            outerStyle.Height = Dimension.Px((clampedRows * lineHeight) + padY + (2f * borderPx));
        }

        if (applyDefaultFocusRing && focused && ShouldShowFocusRing(componentId, stableKey))
        {
            outerStyle.ShadowOffsetX = 0f;
            outerStyle.ShadowOffsetY = 0f;
            outerStyle.ShadowBlur = 0f;
            outerStyle.ShadowSpread = 2f;
            outerStyle.ShadowColor = ColorToken.FromTheme(ThemeColorId.FocusRing);
        }

        InteractionFlags outerFlags = interaction |
            InteractionFlags.Clickable |
            InteractionFlags.Hoverable |
            InteractionFlags.Focusable |
            InteractionFlags.KeyInput |
            InteractionFlags.PointerCapture |
            InteractionFlags.Scrollable;

        uint containerIdx = OpenContainer(in outerStyle, componentId, stableKey, outerFlags, eventSlotId, skipDiagnosticsPatch: true);
        if (containerIdx == ElementNode.NoneIndex)
        {
            return ElementNode.NoneIndex;
        }

        float scrollY = slot is not null ? MathF.Max(0f, slot.Buffer.VerticalScrollY) : 0f;
        float wrapWidth = slot is not null && slot.InnerWidth > 1f
            ? slot.InnerWidth
            : MathF.Max(1f, (outerStyle.Width.Unit == DimensionUnit.Pixels && outerStyle.Width.Value > 0f
                ? outerStyle.Width.Value
                : _arena.LogicalWidth) - (2f * borderPx) - MathF.Max(0f, style.Padding.Left) - MathF.Max(0f, style.Padding.Right));

        Style innerClipStyle = Style.Default with
        {
            Direction = FlexDirection.Column,
            JustifyContent = JustifyContent.FlexStart,
            AlignItems = AlignItems.Stretch,
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(0f),
            MinHeight = Dimension.Px(0f),
            Overflow = OverflowMode.Clip,
            OverflowY = OverflowAxis.Clip,
        };
        _ = OpenContainer(
            in innerClipStyle,
            componentId: 0,
            stableKey: 0,
            interaction: InteractionFlags.None,
            eventSlotId: ElementNode.NoEventSlot,
            scrollOffsetX: 0f,
            scrollOffsetY: scrollY);

        ITextMetricsProvider? metrics = _componentHost?.TextMetrics;
        bool hasHostlessUtf8 = slot is null && useUtf8Sync && applySyncUtf8 && !syncUtf8.IsEmpty;
        bool hasText = slot is not null
            ? slot.Buffer.LengthBytes > 0
            : (hasHostlessUtf8 || !string.IsNullOrEmpty(value));
        bool suppressGpuText = focused && _componentHost is not null &&
            _componentHost.TextInputStates.ShouldSuppressGpuTextForNativeOverlay(slot);
        if (slot is not null)
        {
            slot.WasFocusedDuringRender = focused;
            slot.WasGpuTextSuppressed = suppressGpuText;
        }

        float contentHeight = lineHeight;
        uint textIdx = ElementNode.NoneIndex;
        if (!suppressGpuText)
        {
            if (focused && slot is not null && slot.Buffer.HasSelection && slot.Buffer.LengthBytes > 0)
            {
                Span<SelectionRect> selRects = stackalloc SelectionRect[64];
                int selCount = TextInputStateTable.MeasureMultilineSelectionRects(
                    slot,
                    slot.Buffer.SelectionStart,
                    slot.Buffer.SelectionEnd,
                    wrapWidth,
                    metrics,
                    selRects);
                for (int i = 0; i < selCount; i++)
                {
                    SelectionRect r = selRects[i];
                    if (r.Width <= 0f || r.Height <= 0f)
                    {
                        continue;
                    }

                    Style selStyle = Style.Default with
                    {
                        Position = PositionMode.Absolute,
                        Inset = new Edges(r.Y, float.NaN, float.NaN, r.X),
                        Width = Dimension.Px(r.Width),
                        Height = Dimension.Px(r.Height),
                        Background = ColorToken.FromTheme(ThemeColorId.Selection),
                    };
                    _ = Box(in selStyle);
                }
            }

            Style textStyle = Style.Default with
            {
                FontSize = fontSize,
                LineHeight = lineHeight,
                FontWeight = fontWeight,
                TextColor = style.TextColor,
                Width = Dimension.Percent(100f),
                FlexShrink = 0f,
            };

            if (hasText && slot is not null)
            {
                textIdx = Text(in textStyle, slot.Buffer.Utf8Span);
            }
            else if (hasHostlessUtf8)
            {
                textIdx = Text(in textStyle, syncUtf8);
            }
            else if (slot is null && !string.IsNullOrEmpty(value))
            {
                textIdx = EmitManagedStringText(in textStyle, value);
            }
            else if (!placeholderUtf8.IsEmpty)
            {
                Style placeholderStyle = textStyle with
                {
                    TextColor = ColorToken.FromTheme(ThemeColorId.TextMuted),
                };
                textIdx = Text(in placeholderStyle, placeholderUtf8);
            }
            else
            {
                textIdx = Text(in textStyle, ReadOnlySpan<byte>.Empty);
            }

            if (focused && slot is not null && slot.Buffer.HasMarkedText)
            {
                Span<SelectionRect> imeRects = stackalloc SelectionRect[16];
                int imeCount = TextInputStateTable.MeasureMultilineSelectionRects(
                    slot,
                    slot.Buffer.MarkedStartByte,
                    slot.Buffer.MarkedEndByte,
                    wrapWidth,
                    metrics,
                    imeRects);
                for (int i = 0; i < imeCount; i++)
                {
                    SelectionRect r = imeRects[i];
                    Style ulStyle = Style.Default with
                    {
                        Position = PositionMode.Absolute,
                        Inset = new Edges(MathF.Max(0f, r.Y + r.Height - 2f), float.NaN, float.NaN, r.X),
                        Width = Dimension.Px(MathF.Max(2f, r.Width)),
                        Height = Dimension.Px(1.5f),
                        Background = ColorToken.FromTheme(ThemeColorId.TextMuted),
                    };
                    _ = Box(in ulStyle);
                }
            }

            if (slot is not null)
            {
                MultilineCaretMetrics caret = TextInputStateTable.MeasureMultilineCaret(
                    slot,
                    slot.Buffer.CaretByteIndex,
                    wrapWidth,
                    metrics);
                contentHeight = MathF.Max(lineHeight, caret.ContentHeight);
                slot.MultilineContentHeight = contentHeight;

                if (focused && !isReadOnly)
                {
                    Style caretStyle = Style.Default with
                    {
                        Position = PositionMode.Absolute,
                        Inset = new Edges(caret.Y, float.NaN, float.NaN, caret.X),
                        Width = Dimension.Px(1.5f),
                        Height = Dimension.Px(caret.LineHeight),
                        Background = ColorToken.FromTheme(ThemeColorId.Accent),
                    };
                    _ = Box(in caretStyle);
                }
            }
        }

        CloseContainer(); // innerClip

        // Vertical scrollbar thumb overlay when wrapped content exceeds visible viewport height.
        if (slot is not null && slot.InnerHeight > 12f && contentHeight > slot.InnerHeight + 0.5f)
        {
            const float ThumbWidth = 6f;
            const float Margin = 2f;
            float trackH = MathF.Max(1f, slot.InnerHeight - (Margin * 2f));
            float ratio = Math.Clamp(slot.InnerHeight / contentHeight, 0f, 1f);
            float thumbH = Math.Clamp(trackH * ratio, MathF.Min(20f, trackH), trackH);
            float maxScroll = MathF.Max(1f, contentHeight - slot.InnerHeight);
            float progress = Math.Clamp(scrollY / maxScroll, 0f, 1f);
            float thumbTop = Margin + ((trackH - thumbH) * progress);

            Style thumbStyle = Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = new Edges(thumbTop, Margin, float.NaN, float.NaN),
                Width = Dimension.Px(ThumbWidth),
                Height = Dimension.Px(thumbH),
                BorderRadius = Corners.All(ThumbWidth * 0.5f),
                Background = ColorToken.FromTheme(ThemeColorId.ScrollbarThumb),
            };
            _ = Box(in thumbStyle);
        }

        CloseContainer(); // outer

        if (slot is not null)
        {
            slot.ContainerNodeIndex = containerIdx;
            slot.TextNodeIndex = textIdx;
            slot.TextColor = style.TextColor;
        }

        if (_componentHost is not null && containerIdx != ElementNode.NoneIndex &&
            (!placeholderUtf8.IsEmpty || _componentHost.AccessibilityMetadata.Count > 0))
        {
            _componentHost.AccessibilityMetadata.SetPlaceholderUtf8(
                new ComponentId(componentId),
                stableKey,
                containerIdx,
                placeholderUtf8,
                _componentHost.CurrentFrame);
        }

        return containerIdx;
    }

    private uint EmitManagedStringText(in Style textStyle, string value)
    {
        Span<byte> stackUtf8 = stackalloc byte[512];
        int byteCount = Encoding.UTF8.GetByteCount(value);
        if (byteCount <= stackUtf8.Length)
        {
            int written = Encoding.UTF8.GetBytes(value, stackUtf8);
            return Text(in textStyle, stackUtf8[..written]);
        }

        EnsureActive();
        if (_skippedDepth > 0 || (_depth == 0 && _rootNodeIndex != ElementNode.NoneIndex))
        {
            _truncated = true;
            return ElementNode.NoneIndex;
        }

        if ((ulong)_utf8ByteCount + (ulong)byteCount > FrameArena.Utf8CapacityBytes)
        {
            _truncated = true;
            return ElementNode.NoneIndex;
        }

        uint offset = _utf8ByteCount;
        int writtenDirect = Encoding.UTF8.GetBytes(value, new Span<byte>(_utf8Base + _utf8ByteCount, byteCount));
        _utf8ByteCount += (uint)writtenDirect;
        return EmitNode(ElementKind.Text, in textStyle, offset, (uint)writtenDirect, 0u, 0u, InteractionFlags.None, ElementNode.NoEventSlot);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Style PrepareIconStyle(in Style style, float viewBox, float strokeWidth)
    {
        Style iconStyle = style;
        iconStyle.FontSize = float.IsFinite(viewBox) && viewBox > 0f ? viewBox : DefaultIconViewBox;
        iconStyle.LineHeight = float.IsFinite(strokeWidth) && strokeWidth > 0f ? strokeWidth : 0f;
        if (iconStyle.Width.Unit == DimensionUnit.Auto)
        {
            iconStyle.Width = Dimension.Px(DefaultIconSizePt);
        }

        if (iconStyle.Height.Unit == DimensionUnit.Auto)
        {
            iconStyle.Height = Dimension.Px(DefaultIconSizePt);
        }

        return iconStyle;
    }

    private void EmitPullToRefreshIndicator(
        uint ownerComponentId,
        uint ownerStableKey,
        float viewportWidth,
        float pullOffsetPx,
        float pullThresholdPx,
        bool isRefreshing)
    {
        const float PillSize = 28f;
        float progress = Math.Clamp(pullOffsetPx / MathF.Max(1f, pullThresholdPx), 0f, 1f);
        float opacity = isRefreshing ? 1f : progress;
        if (opacity <= 0.02f)
        {
            return;
        }

        float top = MathF.Max(4f, (pullOffsetPx - PillSize) * 0.5f);
        float left = viewportWidth > PillSize ? (viewportWidth - PillSize) * 0.5f : 0f;
        Style pillStyle = Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(top, float.NaN, float.NaN, left),
            Width = Dimension.Px(PillSize),
            Height = Dimension.Px(PillSize),
            BorderRadius = Corners.All(PillSize * 0.5f),
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
        };

        float rotation;
        if (isRefreshing && _componentHost is not null && ownerComponentId != 0 && ownerStableKey != 0)
        {
            uint spinKey = ScrollStateTable.GetRefreshSpinKey(ownerStableKey);
            float phase = UseLoopPhase(new ComponentId(ownerComponentId), spinKey, 0.9f, LoopMode.Repeat, out _);
            rotation = phase * MathF.Tau;
        }
        else
        {
            rotation = progress * MathF.PI;
        }

        var pillFx = new VisualEffect(0f, 0f, 1f, 1f, opacity, 0f, 0.5f, 0.5f);
        AttachVisualEffect(ref pillStyle, in pillFx);
        _ = OpenContainer(in pillStyle, 0, 0, InteractionFlags.None, ElementNode.NoEventSlot);

        Style iconStyle = Style.Default with
        {
            Width = Dimension.Px(16f),
            Height = Dimension.Px(16f),
            TextColor = ColorToken.FromTheme(ThemeColorId.Accent),
        };
        var iconFx = new VisualEffect(0f, 0f, 1f, 1f, 1f, rotation, 0.5f, 0.5f);
        AttachVisualEffect(ref iconStyle, in iconFx);
        _ = Icon(in iconStyle, RaviaIcon.Refresh);
        CloseContainer();
    }

    internal readonly void SetSpringValue(ComponentId ownerId, uint key, float value, in SpringConfig config)
    {
        EnsureActive();
        _componentHost?.Animations.SetSpringValue(ownerId, key, value, in config);
    }

    internal readonly void SetSpringVelocity(ComponentId ownerId, uint key, float velocity)
    {
        EnsureActive();
        _componentHost?.Animations.SetSpringVelocity(ownerId, key, velocity);
    }

    internal readonly void KickSpring(
        ComponentId ownerId,
        uint key,
        float fromValue,
        float target,
        float initialVelocity,
        in SpringConfig config)
    {
        EnsureActive();
        _componentHost?.Animations.KickSpring(ownerId, key, fromValue, target, initialVelocity, in config);
    }

    internal readonly void RegisterLayoutSettleWaiter(
        ComponentId ownerId,
        uint nodeIndex,
        float expectedWidth,
        float expectedHeight,
        uint stableKey)
    {
        EnsureActive();
        _componentHost?.RegisterLayoutSettleWaiter(ownerId, nodeIndex, expectedWidth, expectedHeight, stableKey);
    }

    internal readonly void SetAccessibilityRole(
        uint nodeIndex,
        uint componentId,
        uint stableKey,
        AccessibilityRole role)
    {
        EnsureActive();
        if (_componentHost is null || nodeIndex == ElementNode.NoneIndex)
        {
            return;
        }

        _componentHost.AccessibilityMetadata.SetRole(
            new ComponentId(componentId),
            stableKey,
            nodeIndex,
            role,
            _componentHost.CurrentFrame);
    }

    internal readonly void SetAccessibilityValue(
        uint nodeIndex,
        uint componentId,
        uint stableKey,
        ReadOnlySpan<byte> utf8Value)
    {
        EnsureActive();
        if (_componentHost is null || nodeIndex == ElementNode.NoneIndex)
        {
            return;
        }

        _componentHost.AccessibilityMetadata.SetValueUtf8(
            new ComponentId(componentId),
            stableKey,
            nodeIndex,
            utf8Value,
            _componentHost.CurrentFrame);
    }

    internal readonly void SetTestId(
        uint nodeIndex,
        uint componentId,
        uint stableKey,
        string? testId)
    {
        EnsureActive();
        if (_componentHost is null || nodeIndex == ElementNode.NoneIndex)
        {
            return;
        }

        _componentHost.AccessibilityMetadata.SetTestId(
            new ComponentId(componentId),
            stableKey,
            nodeIndex,
            testId,
            _componentHost.CurrentFrame);
    }

    internal uint TextInputUtf8Sync(
        in Style style,
        ReadOnlySpan<byte> syncUtf8,
        bool applySyncUtf8,
        ReadOnlySpan<byte> placeholderUtf8,
        bool isPassword,
        bool isReadOnly,
        uint componentId,
        uint stableKey,
        InteractionFlags interaction,
        ushort eventSlotId,
        bool applyDefaultFocusRing,
        uint userKey = 0,
        AutofillContentType autofill = AutofillContentType.None) =>
        TextInputCore(
            in style,
            value: null,
            hasControlledValue: false,
            syncUtf8,
            applySyncUtf8,
            placeholderUtf8,
            isPassword,
            isReadOnly,
            componentId,
            stableKey,
            interaction,
            eventSlotId,
            applyDefaultFocusRing,
            userKey,
            autofill);
}
