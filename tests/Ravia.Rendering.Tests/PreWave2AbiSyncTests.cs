using Ravia.Gpu;
using Ravia.Testing;
using Xunit;
using static Ravia.Tests.PreWave2AbiSyncTestsSupport;

namespace Ravia.Rendering.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class PreWave2AbiSyncTests
{
    private sealed class RecordingTextMetricsProvider : ITextMetricsProvider
    {
        public int ExtendedHitTestCalls;
        public NodeLayoutExt LastLayoutExt;
        public bool LastAmbientRtl;
        public float LastLocalX;
        public float LastLocalY;
        public float LastContentWidth;

        public float MeasureCaretX(ReadOnlySpan<byte> utf8Text, int byteIndex, float fontSize, float lineHeight, ushort fontWeight, float dpiScale) => byteIndex * 8f;
        public int HitTestX(ReadOnlySpan<byte> utf8Text, float logicalX, float fontSize, float lineHeight, ushort fontWeight, float dpiScale) => Math.Clamp((int)(logicalX / 8f), 0, utf8Text.Length);

        public TextHitTestExtResult HitTestTextExt(
            ReadOnlySpan<byte> utf8Text,
            in NodeExt ext,
            bool hasExt,
            ReadOnlySpan<RichTextSpan> spans,
            float logicalX,
            float logicalY,
            float maxWidthLogical,
            float fontSize,
            float lineHeight,
            ushort fontWeight,
            bool noWrap,
            float dpiScale,
            float osTextScale,
            in NodeLayoutExt layoutExt,
            bool ambientRtl)
        {
            ExtendedHitTestCalls++;
            LastLayoutExt = layoutExt;
            LastAmbientRtl = ambientRtl;
            LastLocalX = logicalX;
            LastLocalY = logicalY;
            LastContentWidth = maxWidthLogical;
            return new TextHitTestExtResult(0, spans.Length > 0 ? 0 : -1, spans.Length > 0 ? spans[0].LinkId : (ushort)0);
        }
    }

    private sealed class ZeroGcAllOpsRoot : RaviaComponent
    {
        private static readonly StyleOverride BaseBorder = StyleOverride.Empty.WithBorderWidth(1f);
        private static readonly StyleOverride BottomAccent = StyleOverride.Empty.WithBorderBottom(3f);

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(200f) }, selfId.Value, 1u);

            // 1. Memoized child copy.
            if (!b.TryGetChild(selfId, 10u, 1u, out LeafMemoChild? memo, out ComponentId memoId))
            {
                memo = new LeafMemoChild();
                memoId = b.MountChild(selfId, 10u, 1u, memo);
            }

            using (b.PushDirection(TextDirection.Ltr))
            {
                b.RenderChild(memo, memoId, paramsChanged: false);
            }

            // 2. Live <Directionality> + AttachNodeLayoutExt + ApplyStyleOverrideLayout + StyleOverride.Merge.
            if (!b.TryGetChild(selfId, 20u, 1u, out Directionality? dirComp, out ComponentId dirId))
            {
                dirComp = new Directionality();
                dirId = b.MountChild(selfId, 20u, 1u, dirComp);
            }

            dirComp.Direction = TextDirection.Rtl;
            dirComp.ChildContent = new RenderFragment(this, selfId, static (object _, scoped ref FrameBuilder fb, ComponentId ownerId, uint _) =>
            {
                uint n1 = fb.Box(Style.Default with { Width = Dimension.Px(80f), Height = Dimension.Px(20f) }, ownerId.Value, 50u);
                NodeLayoutExt rawExt = NodeLayoutExt.FromBorderWidths(1f, 2f, 3f, 4f);
                fb.AttachNodeLayoutExt(n1, in rawExt);

                uint n2 = fb.Box(Style.Default with { Width = Dimension.Px(80f), Height = Dimension.Px(20f), BorderWidth = 1f }, ownerId.Value, 51u);
                StyleOverride merged = StyleOverride.Merge(in BaseBorder, in BottomAccent);
                fb.ApplyStyleOverrideLayout(n2, in merged);
            });
            b.RenderChild(dirComp, dirId, paramsChanged: false, forceRender: true);

            b.CloseCol();
        }
    }

    private sealed class SelectionPerSideBorderRoot : RaviaComponent
    {
        public uint TextNodeIndex;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.BeginSelectionArea(Style.Default with { Width = Dimension.Px(300f), Height = Dimension.Px(100f) }, selfId.Value, 1u);
            using (b.PushDirection(TextDirection.Rtl))
            {
                TextNodeIndex = b.Text(
                    Style.Default with
                    {
                        Width = Dimension.Px(200f),
                        Height = Dimension.Px(40f),
                        Padding = new Edges(2f, 4f, 2f, 6f),
                    },
                    "abcde"u8,
                    selfId.Value,
                    2u);
                b.ApplyStyleOverrideLayout(TextNodeIndex, StyleOverride.Empty.WithBorderSides(top: 3f, right: 5f, bottom: 1f, left: 10f));
            }

            b.EndSelectionArea();
        }
    }

    private sealed class DeclarativeDirectionalityRoot : RaviaComponent
    {
        public TextDirection ScopeDir = TextDirection.Rtl;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(80f) }, selfId.Value, 1u);
            if (!b.TryGetChild(selfId, 20u, 1u, out Directionality? dirComp, out ComponentId dirId))
            {
                dirComp = new Directionality();
                dirId = b.MountChild(selfId, 20u, 1u, dirComp);
            }

            bool changed = dirComp.Direction != ScopeDir;
            dirComp.Direction = ScopeDir;
            dirComp.ChildContent = new RenderFragment(this, selfId, static (object target, scoped ref FrameBuilder fb, ComponentId ownerId, uint scopeKey) =>
            {
                _ = target;
                _ = scopeKey;
                _ = fb.Text(Style.Default with { FontSize = 14f }, "hello"u8, ownerId.Value, 99u);
            });
            b.RenderChild(dirComp, dirId, changed);
            b.CloseCol();
        }
    }

    [Fact]
    public void DeclarativeDirectionality_AndSelectionPerSideBordersForwardToTextMetrics()
    {
        using var arena = new FrameArena();
        var metrics = new RecordingTextMetricsProvider();
        var host = new ComponentHost();
        host.AttachPlatformServices(metrics, clipboard: null);
        var root = new DeclarativeDirectionalityRoot { ScopeDir = TextDirection.Rtl };
        ComponentId rootId = host.MountRoot(root);
        InteractionSnapshot empty = default;

        host.BeginRenderFrame();
        FrameBuilder b = arena.BeginFrame(300f, 100f, 1f, in empty, host);
        host.RenderRoot(ref b, rootId);

        Assert.Equal(2u, arena.NodeCount);
        Assert.True(arena.TryGetNodeLayoutExt(1u, out NodeLayoutExt textExt));
        Assert.Equal(TextDirection.Rtl, textExt.TextDirection);

        // Verify native layout + InteractionController selection hit-test uses per-side border offsets & ambientRtl.
        using var gpu = new RaviaGpuContext();
        var selHost = new ComponentHost();
        selHost.AttachPlatformServices(metrics, clipboard: null);
        var selRoot = new SelectionPerSideBorderRoot();
        ComponentId selRootId = selHost.MountRoot(selRoot);
        selHost.BeginRenderFrame();
        FrameBuilder bSel = arena.BeginFrame(300f, 100f, 1f, in empty, selHost);
        selHost.RenderRoot(ref bSel, selRootId);
        gpu.ComputeLayout(arena);

        var interaction = new InteractionController();
        LayoutBox tBox = arena.ActiveLayoutBoxes[(int)selRoot.TextNodeIndex];
        interaction.HandlePointerDown(arena, selHost, tBox.X + 20f, tBox.Y + 12f, KeyModifiers.None);
        Assert.True(metrics.ExtendedHitTestCalls >= 1);
        Assert.True(metrics.LastAmbientRtl);
        Assert.Equal(TextDirection.Rtl, metrics.LastLayoutExt.TextDirection);
        // padLeft = Padding.Left (6) + BorderLeft (10) = 16 -> localX = 20 - 16 = 4.
        Assert.Equal(4f, metrics.LastLocalX, 3);
        // padTop = Padding.Top (2) + BorderTop (3) = 5 -> localY = 12 - 5 = 7.
        Assert.Equal(7f, metrics.LastLocalY, 3);
        // contentW = 200 - (6+10) - (4+5) = 175.
        Assert.Equal(175f, metrics.LastContentWidth, 3);

        // Verify RaviaStyleMerge.ApplyNodeLayout (StyleOverride + Style) and TestFontTextMetricsProvider forwarding.
        FrameBuilder bMerge = arena.BeginFrame(200f, 100f, 1f);
        uint boxIdx = bMerge.Box(Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(40f), BorderWidth = 2f });
        StyleOverride patchOv = StyleOverride.Empty.WithBorderTop(5f).WithTextDirection(TextDirection.Rtl).WithTextAlignPhysical(true);
        RaviaStyleMerge.ApplyNodeLayout(ref bMerge, boxIdx, in patchOv);
        Assert.True(arena.TryGetNodeLayoutExt(boxIdx, out NodeLayoutExt mergedExt));
        Assert.True(mergedExt.HasPerSideBorders);
        Assert.True(mergedExt.IsTextAlignPhysical);
        Assert.Equal(TextDirection.Rtl, mergedExt.TextDirection);

        Style fullStyle = Style.Default with { BorderWidth = 3f };
        RaviaStyleMerge.ApplyNodeLayout(ref bMerge, boxIdx, in fullStyle);
        Assert.True(arena.TryGetNodeLayoutExt(boxIdx, out NodeLayoutExt clearedExt));
        Assert.False(clearedExt.HasPerSideBorders);
        Assert.Equal(TextDirection.Rtl, clearedExt.TextDirection);

        // Out-of-bounds ResolveNodeDirectionAndBorders returns defaults cleanly.
        arena.ResolveNodeDirectionAndBorders(9999u, out NodeLayoutExt oobExt, out _, out float ot, out float or_, out float ob, out float ol);
        Assert.True(oobExt.IsDefault);
        Assert.Equal((0f, 0f, 0f, 0f), (ot, or_, ob, ol));

        // Verify TestFontTextMetricsProvider keeps RaviaGoldenSans parity on LTR/Inherit and forwards RTL/Auto cleanly.
        ushort goldenId = RaviaGoldenFont.EnsureRegistered();
        ITextMetricsProvider testProvider = new TestFontTextMetricsProvider(gpu, goldenId);
        ReadOnlySpan<byte> sample = "Hello"u8;
        float baseCaret = testProvider.MeasureCaretX(sample, 5, 14f, 0f, 400, 1f);
        Assert.Equal(baseCaret, testProvider.MeasureCaretX(sample, 5, 14f, 0f, 400, 1f, TextDirection.Ltr), 4);
        Assert.Equal(baseCaret, testProvider.MeasureCaretX(sample, 5, 14f, 0f, 400, 1f, TextDirection.Inherit), 4);
        Assert.True(testProvider.MeasureCaretX(sample, 2, 14f, 0f, 400, 1f, TextDirection.Rtl) >= 0f);
        Assert.True(testProvider.HitTestX(sample, 4f, 14f, 0f, 400, 1f, TextDirection.Ltr) >= 0);
        Assert.True(testProvider.HitTestX(sample, 4f, 14f, 0f, 400, 1f, TextDirection.Rtl) >= 0);
        MultilineCaretMetrics mlCaret = testProvider.MeasureMultilineCaret(sample, 2, 120f, 14f, 0f, 400, 1f, TextDirection.Rtl);
        Assert.True(mlCaret.LineCount >= 1u);
        Assert.True(testProvider.HitTestMultiline(sample, 4f, 2f, 120f, 14f, 0f, 400, 1f, TextDirection.Rtl) >= 0);
        Span<SelectionRect> selRects = stackalloc SelectionRect[4];
        Assert.True(testProvider.MeasureMultilineSelectionRects(sample, 0, 3, 120f, 14f, 0f, 400, 1f, TextDirection.Ltr, selRects) >= 0);
        Assert.True(testProvider.MeasureMultilineSelectionRects(sample, 0, 3, 120f, 14f, 0f, 400, 1f, TextDirection.Rtl, selRects) >= 0);
        NodeExt emptyNodeExt = NodeExt.Default;
        NodeLayoutExt rtlLayout = new() { TextDirection = TextDirection.Rtl };
        TextHitTestExtResult extHit = testProvider.HitTestTextExt(sample, in emptyNodeExt, false, ReadOnlySpan<RichTextSpan>.Empty, 4f, 2f, 120f, 14f, 0f, 400, false, 1f, 1f, in rtlLayout, true);
        Assert.True(extHit.ByteIndex >= 0);
        Assert.True(testProvider.MeasureSelectionExt(sample, in emptyNodeExt, false, ReadOnlySpan<RichTextSpan>.Empty, 0, 3, 120f, 14f, 0f, 400, false, 1f, 1f, in rtlLayout, true, selRects) >= 0);

        // Container styled via AttachNodeLayoutExt(Rtl) propagates ambientRtl=true to Inherit child text leaves,
        // including sibling container #80 (> FrameBuilder.MaxDepth + 4 = 68) proving O(depth) cursor stack safety.
        FrameBuilder bCont = arena.BeginFrame(300f, 100f, 1f);
        uint cIdx = bCont.OpenCol(Style.Default with { Width = Dimension.Px(300f), Height = Dimension.Px(100f) });
        NodeLayoutExt cRtl = new() { TextDirection = TextDirection.Rtl };
        bCont.AttachNodeLayoutExt(cIdx, in cRtl);
        uint inheritLeafIdx = ElementNode.NoneIndex;
        for (int i = 0; i < 80; i++)
        {
            _ = bCont.OpenRow(Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(10f) });
            inheritLeafIdx = bCont.Text(Style.Default with { FontSize = 14f }, "test"u8);
            bCont.CloseRow();
        }

        bCont.CloseCol();
        arena.ResolveNodeDirectionAndBorders(inheritLeafIdx, out NodeLayoutExt leafExt, out bool inheritedAmbientRtl, out _, out _, out _, out _);
        Assert.Equal(TextDirection.Inherit, leafExt.TextDirection);
        Assert.True(inheritedAmbientRtl);
    }

    [Fact]
    public void SteadyState_DirectionScoping_LayoutPatch_AndMemoizedRender_AllocatesZeroBytes()
    {
        using var arena = new FrameArena();
        var loc = new RaviaLocalization("ar");
        var host = new ComponentHost { Localization = loc };
        var root = new ZeroGcAllOpsRoot();
        ComponentId rootId = host.MountRoot(root);
        InteractionSnapshot empty = default;
        using var gpu = new RaviaGpuContext();

        // Warmup frames.
        for (int i = 0; i < 3; i++)
        {
            host.BeginRenderFrame();
            FrameBuilder bw = arena.BeginFrame(400f, 200f, 1f, in empty, host);
            host.RenderRoot(ref bw, rootId);
            gpu.ComputeLayout(arena);
        }

        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            for (int i = 0; i < 16; i++)
            {
                host.BeginRenderFrame();
                FrameBuilder b = arena.BeginFrame(400f, 200f, 1f, in empty, host);
                host.RenderRoot(ref b, rootId);
                _ = loc.IsRtl;
                _ = arena.DirectionEpoch;
                _ = arena.BuildPacket();
                gpu.ComputeLayout(arena);
            }
        });
    }
}
