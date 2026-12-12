namespace Ravia.Web;

/// <summary>
/// Translates native <see cref="FrameArena"/> <see cref="ElementNode"/> subtrees emitted by non-web-compiled
/// <see cref="RaviaComponent"/> assemblies (such as <c>Ravia.Controls</c>, <c>NavHost</c>, or <c>ErrorBoundary</c>)
/// into semantic <see cref="WebNode"/>s inside <see cref="WebTreeBuilder"/> with 0 B steady-state GC.
/// </summary>
public static class WebFrameArenaTranslator
{
    /// <summary>
    /// Translates the contiguous node slice <c>[nodeStart, nodeEnd)</c> from <paramref name="arena"/>
    /// into <paramref name="builder"/>.
    /// </summary>
    public static void TranslateRange(
        FrameArena arena,
        uint nodeStart,
        uint nodeEnd,
        scoped ref WebTreeBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (nodeStart >= nodeEnd || nodeStart >= arena.NodeCount)
        {
            return;
        }

        uint clampedEnd = Math.Min(nodeEnd, arena.NodeCount);
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<byte> utf8 = arena.ActiveUtf8Bytes;

        // Walk top-level root nodes within [nodeStart, clampedEnd) by following NextSiblingIndex.
        // A node whose parent lies before nodeStart (or none) starts at nodeStart; subsequent top-level
        // siblings are reached via NextSiblingIndex.
        uint cursor = nodeStart;
        int guard = 0;
        while (cursor != ElementNode.NoneIndex && cursor >= nodeStart && cursor < clampedEnd && guard++ < FrameArena.MaxNodes)
        {
            TranslateSubtree(nodes, utf8, cursor, nodeStart, clampedEnd, ref builder, depth: 0);
            cursor = nodes[(int)cursor].NextSiblingIndex;
        }
    }

    private static void TranslateSubtree(
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<byte> utf8,
        uint nodeIndex,
        uint rangeStart,
        uint rangeEnd,
        scoped ref WebTreeBuilder builder,
        int depth)
    {
        if (depth > 128 || nodeIndex >= rangeEnd || nodeIndex < rangeStart)
        {
            return;
        }

        ref readonly ElementNode el = ref nodes[(int)nodeIndex];
        if ((el.Style.Flags & StyleFlags.DisplayNone) != 0)
        {
            return;
        }

        if (el.Kind == ElementKind.Text)
        {
            ReadOnlySpan<byte> textBytes = SliceUtf8(utf8, el.TextUtf8Offset, el.TextUtf8Length);
            builder.Text(
                el.ComponentId,
                el.StableKey,
                ReadOnlySpan<byte>.Empty,
                textBytes,
                el.EventSlotId,
                el.InteractionFlags);
            return;
        }

        if (el.Kind == ElementKind.Icon)
        {
            builder.Icon(el.ComponentId, el.StableKey, "ravia-icon"u8, el.IconId);
            return;
        }

        if (el.Kind == ElementKind.Image)
        {
            builder.Image(el.ComponentId, el.StableKey, ReadOnlySpan<byte>.Empty, source: null, alt: null, el.EventSlotId);
            return;
        }

        if (el.Kind == ElementKind.Video)
        {
            builder.VideoSurface(el.ComponentId, el.StableKey, "ravia-video"u8, source: null, showControls: true, eventSlotId: el.EventSlotId);
            return;
        }

        if (el.Kind == ElementKind.GpuViewport)
        {
            builder.GpuViewport(el.ComponentId, el.StableKey, "ravia-gpu-viewport"u8, viewportId: null, el.EventSlotId);
            return;
        }

        if (el.Kind == ElementKind.NativeHost)
        {
            builder.NativeHost(el.ComponentId, el.StableKey, "ravia-native-host"u8, viewKind: null, el.EventSlotId);
            return;
        }

        bool isOverlay = (el.Style.Flags & StyleFlags.OverlayPortal) != 0;
        if (isOverlay)
        {
            builder.OpenOverlay(
                WebNodeKind.Popover,
                el.ComponentId,
                el.StableKey,
                "ravia-popover"u8,
                el.Style.OverlayPlacement,
                el.Style.OverlayOffsetPx,
                isOpen: true,
                isTooltip: false,
                el.EventSlotId);
        }
        else
        {
            WebNodeKind kind = ResolveContainerKind(in el);
            ReadOnlySpan<byte> cls = kind switch
            {
                WebNodeKind.Row => "flex flex-row"u8,
                WebNodeKind.Col => "flex flex-col"u8,
                WebNodeKind.Button => "inline-flex items-center justify-center"u8,
                WebNodeKind.ScrollView => "overflow-auto flex flex-col"u8,
                WebNodeKind.Canvas => "ravia-canvas"u8,
                _ => ReadOnlySpan<byte>.Empty,
            };
            _ = builder.OpenElement(kind, el.ComponentId, el.StableKey, cls, el.EventSlotId, el.InteractionFlags);
        }

        uint child = el.FirstChildIndex;
        int childGuard = 0;
        while (child != ElementNode.NoneIndex && child >= rangeStart && child < rangeEnd && childGuard++ < FrameArena.MaxNodes)
        {
            TranslateSubtree(nodes, utf8, child, rangeStart, rangeEnd, ref builder, depth + 1);
            child = nodes[(int)child].NextSiblingIndex;
        }

        if (isOverlay)
        {
            builder.CloseOverlay();
        }
        else
        {
            builder.CloseElement();
        }
    }

    private static WebNodeKind ResolveContainerKind(in ElementNode el)
    {
        if (el.Kind == ElementKind.Canvas) return WebNodeKind.Canvas;
        if (el.Kind == ElementKind.RichText) return WebNodeKind.RichText;
        if ((el.Style.Flags & StyleFlags.RoleButton) != 0) return WebNodeKind.Button;
        if ((el.Style.Flags & StyleFlags.RoleScrollArea) != 0) return WebNodeKind.ScrollView;
        return el.Style.Direction is FlexDirection.Column or FlexDirection.ColumnReverse
            ? WebNodeKind.Col
            : WebNodeKind.Row;
    }

    private static ReadOnlySpan<byte> SliceUtf8(ReadOnlySpan<byte> slab, uint offset, uint length)
    {
        if (length == 0 || offset > (uint)slab.Length || length > (uint)(slab.Length - (int)offset))
        {
            return ReadOnlySpan<byte>.Empty;
        }

        return slab.Slice((int)offset, (int)length);
    }
}
