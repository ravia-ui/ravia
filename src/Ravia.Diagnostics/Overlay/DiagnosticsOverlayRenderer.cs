using Ravia.Host;
using Ravia.Testing;

namespace Ravia.Diagnostics;

/// <summary>
/// Zero-GC (<c>0 B</c> steady-state managed heap allocation) in-engine GPU overlay renderer appending a single
/// <see cref="StyleFlags.OverlayPortal"/> (<see cref="DiagnosticsOverlayIds.SentinelComponentId"/>) showing
/// Margin/Border/Padding/Content box-model bands, <c>&lt;Tag&gt; W×H · file.ravia:line</c> callout badges,
/// safe-area inset guides, subtree memoization cache-hit outlines, and a live Frame/Nodes/Memo/GC HUD pill.
/// </summary>
internal static class DiagnosticsOverlayRenderer
{
    private const uint OverlayRootStableKey = 1u;
    private static readonly ColorToken MarginFill = ColorToken.FromRgba(246, 178, 107, 92);
    private static readonly ColorToken BorderFill = ColorToken.FromRgba(255, 229, 153, 128);
    private static readonly ColorToken PaddingFill = ColorToken.FromRgba(147, 196, 125, 108);
    private static readonly ColorToken ContentFill = ColorToken.FromRgba(111, 168, 220, 96);
    private static readonly ColorToken ContentStroke = ColorToken.FromRgba(59, 130, 246, 238);
    private static readonly ColorToken MemoStroke = ColorToken.FromRgba(6, 182, 212, 215);
    private static readonly ColorToken MemoFill = ColorToken.FromRgba(6, 182, 212, 26);
    private static readonly ColorToken SafeAreaFill = ColorToken.FromRgba(245, 158, 11, 56);
    private static readonly ColorToken PillBg = ColorToken.FromRgba(15, 23, 42, 232);
    private static readonly ColorToken PillBorder = ColorToken.FromRgba(56, 189, 248, 210);
    private static readonly ColorToken PillText = ColorToken.FromRgba(248, 250, 252, 255);

    public static void AppendOverlay(
        scoped ref FrameBuilder b,
        FrameLoopController controller,
        FrameArena arena,
        DiagnosticsOverlayOptions options,
        uint inspectedNodeIndex,
        uint inspectedOwnerComponentId,
        uint inspectedOwnerStableKey,
        uint preOverlayNodeCount,
        long lastFrameAllocatedBytes,
        MobileDevMenuState? devMenuState = null,
        DiagnosticsProfilerCollector? profiler = null,
        int totalErrorCount = 0,
        ReadOnlySpan<RuntimeErrorRecord?> latestErrors = default,
        long totalNetworkCount = 0,
        ReadOnlySpan<DiagnosticsHttpRecord?> latestNetwork = default)
    {
        float vpW = arena.LogicalWidth;
        float vpH = arena.LogicalHeight;
        if (vpW <= 1f || vpH <= 1f)
        {
            return;
        }

        uint sid = DiagnosticsOverlayIds.SentinelComponentId;
        Style portalStyle = Style.Default with
        {
            Position = PositionMode.Relative,
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
        };

        _ = b.OpenOverlay(
            in portalStyle,
            placement: OverlayPlacement.ViewportCenter,
            offsetPx: 0,
            dismissOnOutsideClick: false,
            trapFocus: false,
            occludesPointer: false,
            componentId: sid,
            stableKey: OverlayRootStableKey,
            interaction: InteractionFlags.None,
            eventSlotId: ElementNode.NoEventSlot);

        ComponentHost? host = controller.Scene.DiagnosticsComponentHost;
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        int validBound = (int)Math.Min(preOverlayNodeCount, (uint)Math.Min(nodes.Length, boxes.Length));

        if (options.ShowSafeAreas)
        {
            AppendSafeAreaGuides(ref b, sid, vpW, vpH, controller.CurrentMetrics.SafeArea);
        }

        int memoCount = 0;
        if (host is not null && (options.ShowMemoizationFlash || options.ShowHud))
        {
            Span<uint> memoRoots = stackalloc uint[64];
            memoCount = host.CopyMemoizedSubtreeRootNodes(memoRoots);
            if (options.ShowMemoizationFlash)
            {
                for (int i = 0; i < memoCount; i++)
                {
                    uint rIdx = memoRoots[i];
                    if (rIdx < (uint)validBound)
                    {
                        ref readonly LayoutBox mBox = ref boxes[(int)rIdx];
                        if (IsFinitePositiveBox(in mBox))
                        {
                            EmitAbsoluteRect(ref b, sid, mBox.X, mBox.Y, mBox.Width, mBox.Height, MemoFill, MemoStroke, 1.5f);
                        }
                    }
                }
            }
        }

        if ((options.ShowBoxModel || options.PickMode) &&
            inspectedNodeIndex != ElementNode.NoneIndex &&
            inspectedNodeIndex < (uint)validBound)
        {
            AppendBoxModelAndBadge(
                ref b,
                sid,
                vpW,
                vpH,
                host,
                in nodes[(int)inspectedNodeIndex],
                in boxes[(int)inspectedNodeIndex],
                inspectedOwnerComponentId,
                inspectedOwnerStableKey);
        }

        if (options.ShowHud && !options.ShowPerfPill)
        {
            AppendHudPill(
                ref b,
                sid,
                controller.TotalPresentedFrames,
                controller.LastFrameCpuMs,
                preOverlayNodeCount,
                memoCount,
                lastFrameAllocatedBytes);
        }

        if ((options.ShowPerfPill || options.ShowDevMenu) && devMenuState is not null && profiler is not null)
        {
            MobileDevMenuOverlay.AppendOverlay(
                ref b,
                sid,
                controller,
                arena,
                options,
                devMenuState,
                profiler,
                totalErrorCount,
                latestErrors,
                totalNetworkCount,
                latestNetwork);
        }

        b.CloseOverlay();
    }

    private static void AppendSafeAreaGuides(
        scoped ref FrameBuilder b,
        uint sid,
        float vpW,
        float vpH,
        SafeAreaInsets safe)
    {
        if (safe.Top > 0.5f)
        {
            EmitAbsoluteRect(ref b, sid, 0f, 0f, vpW, safe.Top, SafeAreaFill);
        }

        float bottomInset = MathF.Max(safe.Bottom, safe.KeyboardBottom);
        if (bottomInset > 0.5f)
        {
            EmitAbsoluteRect(ref b, sid, 0f, MathF.Max(0f, vpH - bottomInset), vpW, bottomInset, SafeAreaFill);
        }

        if (safe.Left > 0.5f)
        {
            EmitAbsoluteRect(ref b, sid, 0f, safe.Top, safe.Left, MathF.Max(0f, vpH - safe.Top - bottomInset), SafeAreaFill);
        }

        if (safe.Right > 0.5f)
        {
            EmitAbsoluteRect(ref b, sid, MathF.Max(0f, vpW - safe.Right), safe.Top, safe.Right, MathF.Max(0f, vpH - safe.Top - bottomInset), SafeAreaFill);
        }
    }

    private static void AppendBoxModelAndBadge(
        scoped ref FrameBuilder b,
        uint sid,
        float vpW,
        float vpH,
        ComponentHost? host,
        in ElementNode node,
        in LayoutBox box,
        uint ownerCompId,
        uint ownerStableKey)
    {
        if (!IsFinitePositiveBox(in box))
        {
            return;
        }

        float x = box.X;
        float y = box.Y;
        float w = box.Width;
        float h = box.Height;

        float mt = SanitizeEdge(node.Style.Margin.Top);
        float mr = SanitizeEdge(node.Style.Margin.Right);
        float mb = SanitizeEdge(node.Style.Margin.Bottom);
        float ml = SanitizeEdge(node.Style.Margin.Left);

        float bw = SanitizeEdge(node.Style.BorderWidth);
        float pt = SanitizeEdge(node.Style.Padding.Top);
        float pr = SanitizeEdge(node.Style.Padding.Right);
        float pb = SanitizeEdge(node.Style.Padding.Bottom);
        float pl = SanitizeEdge(node.Style.Padding.Left);

        // 1. Margin bands outside border box
        if (mt > 0.25f) EmitAbsoluteRect(ref b, sid, x - ml, y - mt, w + ml + mr, mt, MarginFill);
        if (mb > 0.25f) EmitAbsoluteRect(ref b, sid, x - ml, y + h, w + ml + mr, mb, MarginFill);
        if (ml > 0.25f) EmitAbsoluteRect(ref b, sid, x - ml, y, ml, h, MarginFill);
        if (mr > 0.25f) EmitAbsoluteRect(ref b, sid, x + w, y, mr, h, MarginFill);

        // 2. Border bands inside outer box
        if (bw > 0.25f)
        {
            EmitAbsoluteRect(ref b, sid, x, y, w, MathF.Min(bw, h), BorderFill);
            if (h > bw) EmitAbsoluteRect(ref b, sid, x, y + h - MathF.Min(bw, h), w, MathF.Min(bw, h), BorderFill);
            float innerH = MathF.Max(0f, h - (bw * 2f));
            if (innerH > 0f)
            {
                EmitAbsoluteRect(ref b, sid, x, y + bw, MathF.Min(bw, w), innerH, BorderFill);
                if (w > bw) EmitAbsoluteRect(ref b, sid, x + w - MathF.Min(bw, w), y + bw, MathF.Min(bw, w), innerH, BorderFill);
            }
        }

        float padBoxX = x + bw;
        float padBoxY = y + bw;
        float padBoxW = MathF.Max(0f, w - (bw * 2f));
        float padBoxH = MathF.Max(0f, h - (bw * 2f));

        // 3. Padding bands inside border box
        if (padBoxW > 0f && padBoxH > 0f)
        {
            if (pt > 0.25f) EmitAbsoluteRect(ref b, sid, padBoxX, padBoxY, padBoxW, MathF.Min(pt, padBoxH), PaddingFill);
            if (pb > 0.25f && padBoxH > pt)
            {
                float bH = MathF.Min(pb, padBoxH - pt);
                EmitAbsoluteRect(ref b, sid, padBoxX, padBoxY + padBoxH - bH, padBoxW, bH, PaddingFill);
            }

            float midH = MathF.Max(0f, padBoxH - pt - pb);
            if (midH > 0f)
            {
                if (pl > 0.25f) EmitAbsoluteRect(ref b, sid, padBoxX, padBoxY + pt, MathF.Min(pl, padBoxW), midH, PaddingFill);
                if (pr > 0.25f && padBoxW > pl)
                {
                    float rW = MathF.Min(pr, padBoxW - pl);
                    EmitAbsoluteRect(ref b, sid, padBoxX + padBoxW - rW, padBoxY + pt, rW, midH, PaddingFill);
                }
            }
        }

        // 4. Content box + outer crisp highlight border
        float cx = padBoxX + pl;
        float cy = padBoxY + pt;
        float cw = MathF.Max(0f, padBoxW - pl - pr);
        float ch = MathF.Max(0f, padBoxH - pt - pb);
        if (cw > 0.5f && ch > 0.5f)
        {
            EmitAbsoluteRect(ref b, sid, cx, cy, cw, ch, ContentFill);
        }

        EmitAbsoluteRect(ref b, sid, x, y, w, h, ColorToken.Transparent, ContentStroke, 1.5f);

        // 5. Zero-GC callout badge (<Tag> W×H · file.ravia:line)
        float badgeTop = y >= 28f ? y - 24f : MathF.Min(vpH - 22f, y + h + 4f);
        float badgeLeft = Math.Clamp(x, 4f, MathF.Max(4f, vpW - 220f));
        Style badgeBoxStyle = Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(badgeTop, float.NaN, float.NaN, badgeLeft),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            Padding = new Edges(3f, 7f, 3f, 7f),
            BorderRadius = Corners.All(5f),
            BorderWidth = 1f,
            Background = PillBg,
            BorderColor = PillBorder,
        };
        Style badgeTextStyle = Style.Default with
        {
            FontSize = 11f,
            LineHeight = 14f,
            FontWeight = 600,
            TextColor = PillText,
            Flags = StyleFlags.TextNoWrap,
        };

        int roundW = (int)MathF.Round(w);
        int roundH = (int)MathF.Round(h);
        uint compLookup = ownerCompId != 0 ? ownerCompId : node.ComponentId;
        uint keyLookup = ownerStableKey != 0 ? ownerStableKey : node.StableKey;

        _ = b.OpenRow(in badgeBoxStyle, sid);
        if (host is not null && compLookup != 0 && host.TryResolveNodeSourceLocation(compLookup, keyLookup, out RaviaSourceLocation loc))
        {
            ReadOnlySpan<char> fileName = Path.GetFileName(loc.FilePath.AsSpan());
            if (!fileName.IsEmpty)
            {
                _ = b.Text(in badgeTextStyle, $"<{loc.TagName}> {roundW}x{roundH} \u00B7 {fileName}:{loc.Line}", sid);
            }
            else
            {
                _ = b.Text(in badgeTextStyle, $"<{loc.TagName}> {roundW}x{roundH}", sid);
            }
        }
        else
        {
            string fallbackTag = FormatElementKindLiteral(node.Kind);
            _ = b.Text(in badgeTextStyle, $"<{fallbackTag}> {roundW}x{roundH}", sid);
        }

        b.CloseRow();
    }

    private static void AppendHudPill(
        scoped ref FrameBuilder b,
        uint sid,
        int totalFrames,
        double frameCpuMs,
        uint nodeCount,
        int memoCount,
        long allocBytes)
    {
        Style hudBoxStyle = Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(8f, 8f, float.NaN, float.NaN),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            Padding = new Edges(4f, 8f, 4f, 8f),
            BorderRadius = Corners.All(6f),
            BorderWidth = 1f,
            Background = PillBg,
            BorderColor = PillBorder,
        };
        Style hudTextStyle = Style.Default with
        {
            FontSize = 11f,
            LineHeight = 14f,
            FontWeight = 600,
            TextColor = PillText,
            Flags = StyleFlags.TextNoWrap,
        };

        _ = b.OpenRow(in hudBoxStyle, sid);
        _ = b.Text(
            in hudTextStyle,
            $"F:{totalFrames} \u00B7 {frameCpuMs:F1}ms \u00B7 N:{nodeCount} \u00B7 M:{memoCount} \u00B7 GC:{allocBytes}B",
            sid);
        b.CloseRow();
    }

    private static void EmitAbsoluteRect(
        scoped ref FrameBuilder b,
        uint sid,
        float x,
        float y,
        float w,
        float h,
        ColorToken fill,
        ColorToken border = default,
        float borderWidth = 0f)
    {
        if (w <= 0f || h <= 0f)
        {
            return;
        }

        Style s = Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(y, float.NaN, float.NaN, x),
            Width = Dimension.Px(w),
            Height = Dimension.Px(h),
            Background = fill,
            BorderColor = border,
            BorderWidth = borderWidth,
        };
        _ = b.Box(in s, sid);
    }

    private static float SanitizeEdge(float v) => float.IsFinite(v) && v > 0f ? v : 0f;

    private static bool IsFinitePositiveBox(in LayoutBox box) =>
        float.IsFinite(box.X) &&
        float.IsFinite(box.Y) &&
        float.IsFinite(box.Width) &&
        float.IsFinite(box.Height) &&
        box.Width > 0f &&
        box.Height > 0f;

    private static string FormatElementKindLiteral(ElementKind kind) => kind switch
    {
        ElementKind.Container => "Box",
        ElementKind.Text => "Text",
        ElementKind.Image => "Image",
        ElementKind.GpuViewport => "GpuViewport",
        ElementKind.Video => "Video",
        ElementKind.NativeHost => "NativeHost",
        ElementKind.Icon => "Icon",
        ElementKind.RichText => "RichText",
        ElementKind.Canvas => "Canvas",
        _ => "Element",
    };
}
