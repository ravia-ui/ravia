using Xunit;

namespace Ravia.Runtime.Tests;

/// <summary>
/// Runtime-only review regressions of the <c>M16a.2</c> style context: memoization around slotted and descendant-owned fragments,
/// and label typography of styled buttons. The cases that need the <c>Acme</c> fixture library are in <c>Ravia.Portable.Tests</c>.
/// </summary>
public sealed class LaneAM16ContextAndInvalidationTests
{
    private sealed class R1PlainLeaf : RaviaComponent
    {
        public int RenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            _ = b.Box(Ravia.Style.Default, b.OwnerId.Value, 1u);
        }
    }

    private sealed class R1SlotCard : RaviaComponent
    {
        public RenderFragment ChildContent { get; set; }
        public int RenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            _ = b.OpenCol(Ravia.Style.Default, b.OwnerId.Value, 1u);
            ChildContent.Invoke(ref b, itemKey: 1u);
            b.CloseCol();
        }
    }

    private sealed class R1OuterWrapper : RaviaComponent
    {
        public RenderFragment ChildContent { get; set; }
        public R1SlotCard? Card { get; private set; }
        public int RenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            _ = b.OpenCol(Ravia.Style.Default, b.OwnerId.Value, 1u);
            if (!b.TryGetChild(b.OwnerId, 1u, 1u, out R1SlotCard? card, out ComponentId cardId))
            {
                card = new R1SlotCard();
                cardId = b.MountChild(b.OwnerId, 1u, 1u, card);
            }

            Card = card;
            card.ChildContent = ChildContent;
            b.RenderChild(card, cardId, paramsChanged: false);
            b.CloseCol();
        }
    }

    private sealed class R1PageRoot(bool nestedWrapper) : RaviaComponent
    {
        public int RenderCount { get; private set; }
        public R1PlainLeaf? Leaf { get; private set; }
        public ComponentId LeafId { get; private set; }
        public R1SlotCard? DirectCard { get; private set; }
        public R1OuterWrapper? Outer { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            _ = b.OpenCol(Ravia.Style.Default, b.OwnerId.Value, 1u);

            var frag = new RenderFragment(this, b.OwnerId, static (object o, scoped ref FrameBuilder fb, ComponentId ownerId, uint _) =>
            {
                var self = (R1PageRoot)o;
                if (!fb.TryGetChild(ownerId, 10u, 10u, out R1PlainLeaf? leaf, out ComponentId leafId))
                {
                    leaf = new R1PlainLeaf();
                    leafId = fb.MountChild(ownerId, 10u, 10u, leaf);
                }

                self.Leaf = leaf;
                self.LeafId = leafId;
                fb.RenderChild(leaf, leafId, paramsChanged: false);
            });

            if (!nestedWrapper)
            {
                if (!b.TryGetChild(b.OwnerId, 1u, 1u, out R1SlotCard? card, out ComponentId cardId))
                {
                    card = new R1SlotCard();
                    cardId = b.MountChild(b.OwnerId, 1u, 1u, card);
                }

                DirectCard = card;
                card.ChildContent = frag;
                b.RenderChild(card, cardId, paramsChanged: false);
            }
            else
            {
                if (!b.TryGetChild(b.OwnerId, 1u, 1u, out R1OuterWrapper? outer, out ComponentId outerId))
                {
                    outer = new R1OuterWrapper();
                    outerId = b.MountChild(b.OwnerId, 1u, 1u, outer);
                }

                Outer = outer;
                outer.ChildContent = frag;
                b.RenderChild(outer, outerId, paramsChanged: false);
            }

            b.CloseCol();
        }
    }

    private sealed class R1AppHostRoot(bool nestedWrapper) : RaviaComponent
    {
        public R1PageRoot? Page { get; private set; }
        public ComponentId PageId { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Ravia.Style.Default, b.OwnerId.Value, 1u);
            if (!b.TryGetChild(b.OwnerId, 1u, 1u, out R1PageRoot? page, out ComponentId pageId))
            {
                page = new R1PageRoot(nestedWrapper);
                pageId = b.MountChild(b.OwnerId, 1u, 1u, page);
            }

            Page = page;
            PageId = pageId;
            b.RenderChild(page, pageId, paramsChanged: false);
            b.CloseCol();
        }
    }

    [Fact]
    public void A9b_ReviewR1_SlottedChildDoesNotDisableAncestorMemoization()
    {
        using var arena = new FrameArena();
        InteractionSnapshot snap = default;

        // 1. Direct wrapper: AppHost -> Page -> Card -> Leaf (zero styling).
        //    Page owns Leaf, so Page's memoized slice is self-contained and renders ONCE across 10 clean frames!
        var host1 = new ComponentHost();
        var app1 = new R1AppHostRoot(nestedWrapper: false);
        ComponentId app1Id = host1.MountRoot(app1);

        for (int f = 0; f < 10; f++)
        {
            host1.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(800f, 600f, 1f, in snap, host1);
            host1.RenderRoot(ref fb, app1Id);
            host1.PruneUnvisitedChildren();
        }

        Assert.NotNull(app1.Page);
        Assert.NotNull(app1.Page!.Leaf);
        Assert.Equal(1, app1.Page.RenderCount);
        Assert.Equal(1, app1.Page.DirectCard!.RenderCount);
        Assert.Equal(1, app1.Page.Leaf!.RenderCount);
        Assert.True(host1.IsMounted(app1.Page.LeafId));

        // 2. Multi-level wrapper: AppHost -> Page -> Outer -> Card -> Leaf.
        //    Page still renders ONCE across 10 clean frames, Leaf stays mounted; when Page dirties,
        //    both Outer and Card stay unskippable so Leaf is still visited and never pruned!
        var host2 = new ComponentHost();
        var app2 = new R1AppHostRoot(nestedWrapper: true);
        ComponentId app2Id = host2.MountRoot(app2);

        for (int f = 0; f < 10; f++)
        {
            host2.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(800f, 600f, 1f, in snap, host2);
            host2.RenderRoot(ref fb, app2Id);
            host2.PruneUnvisitedChildren();
        }

        Assert.Equal(1, app2.Page!.RenderCount);
        Assert.True(host2.IsMounted(app2.Page.LeafId));

        // Dirty Page (ancestor owner of Leaf): Outer and Card must NOT be skipped, keeping Leaf mounted!
        host2.MarkComponentDirty(app2.PageId);
        host2.BeginRenderFrame();
        FrameBuilder fbDirty = arena.BeginFrame(800f, 600f, 1f, in snap, host2);
        host2.RenderRoot(ref fbDirty, app2Id);
        host2.PruneUnvisitedChildren();
        Assert.Equal(2, app2.Page.RenderCount);
        Assert.Equal(2, app2.Page.Outer!.RenderCount);
        Assert.Equal(2, app2.Page.Outer.Card!.RenderCount);
        Assert.True(host2.IsMounted(app2.Page.LeafId));
    }

    private sealed class R9ButtonProbeComponent(StyleOverride ov) : RaviaComponent
    {
        public uint SpanBtnIdx { get; private set; }
        public uint InterpBtnIdx { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Ravia.Style.Default, b.OwnerId.Value, 1u);
            SpanBtnIdx = b.Button("Hi"u8, 10u, in ov);
            InterpBtnIdx = b.Button($"Hi {42}", 11u, in ov);
            b.CloseCol();
        }
    }

    [Fact]
    public void A9b_ReviewR9_StyledButtonCopiesLabelTypographyNodeExtWithoutCursorOrAspectRatio()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        InteractionSnapshot snap = default;

        StyleOverride ov = StyleOverride.Empty
            .WithLetterSpacing(1.6f)
            .WithFontFamilyId(3)
            .WithCursor(CursorStyle.Pointer)
            .WithAspectRatio(2f);

        var probe = new R9ButtonProbeComponent(ov);
        ComponentId rootId = host.MountRoot(probe);
        host.BeginRenderFrame();
        FrameBuilder b = arena.BeginFrame(800f, 600f, 1f, in snap, host);
        host.RenderRoot(ref b, rootId);
        host.PruneUnvisitedChildren();

        // Span overload: label is the first child of SpanBtnIdx.
        uint spanLabelIdx = arena.ActiveNodes[(int)probe.SpanBtnIdx].FirstChildIndex;
        Assert.Equal(ElementKind.Text, arena.ActiveNodes[(int)spanLabelIdx].Kind);
        Assert.True(arena.TryGetNodeExt(spanLabelIdx, out NodeExt spanLabelExt));
        Assert.Equal((ushort)3, spanLabelExt.FontFamilyId);
        Assert.Equal(1.6f, spanLabelExt.LetterSpacingPx, precision: 3);
        Assert.Equal(CursorStyle.Auto, spanLabelExt.CursorStyle);
        Assert.False(spanLabelExt.HasCustomAspectRatio);

        // Interpolated handler overload: label is the first child of InterpBtnIdx.
        uint interpLabelIdx = arena.ActiveNodes[(int)probe.InterpBtnIdx].FirstChildIndex;
        Assert.Equal(ElementKind.Text, arena.ActiveNodes[(int)interpLabelIdx].Kind);
        Assert.True(arena.TryGetNodeExt(interpLabelIdx, out NodeExt interpLabelExt));
        Assert.Equal((ushort)3, interpLabelExt.FontFamilyId);
        Assert.Equal(1.6f, interpLabelExt.LetterSpacingPx, precision: 3);
        Assert.Equal(CursorStyle.Auto, interpLabelExt.CursorStyle);
        Assert.False(interpLabelExt.HasCustomAspectRatio);
    }

    private sealed class R4DescendantOwner : RaviaComponent
    {
        public Action<RenderFragment>? RegisterFragment { get; set; }
        public R1PlainLeaf? Grandchild { get; private set; }
        public ComponentId GrandchildId { get; private set; }
        public int RenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            _ = b.Box(Ravia.Style.Default, b.OwnerId.Value, 1u);
            RegisterFragment?.Invoke(new RenderFragment(this, b.OwnerId, static (object o, scoped ref FrameBuilder fb, ComponentId ownerId, uint _) =>
            {
                var self = (R4DescendantOwner)o;
                if (!fb.TryGetChild(ownerId, 20u, 20u, out R1PlainLeaf? grand, out ComponentId grandId))
                {
                    grand = new R1PlainLeaf();
                    grandId = fb.MountChild(ownerId, 20u, 20u, grand);
                }

                self.Grandchild = grand;
                self.GrandchildId = grandId;
                fb.RenderChild(grand, grandId, paramsChanged: false);
            }));
        }
    }

    private sealed class R4AncestorInvokingDescendantFragment : RaviaComponent
    {
        private RenderFragment _descendantFragment;
        public R4DescendantOwner? Child { get; private set; }
        public int RenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            _ = b.OpenCol(Ravia.Style.Default, b.OwnerId.Value, 1u);
            if (!b.TryGetChild(b.OwnerId, 1u, 1u, out R4DescendantOwner? child, out ComponentId childId))
            {
                child = new R4DescendantOwner { RegisterFragment = f => _descendantFragment = f };
                childId = b.MountChild(b.OwnerId, 1u, 1u, child);
            }

            Child = child;
            b.RenderChild(child, childId, paramsChanged: false);
            _descendantFragment.Invoke(ref b, itemKey: 2u);

            b.CloseCol();
        }
    }

    private sealed class R4AppRoot : RaviaComponent
    {
        public R4AncestorInvokingDescendantFragment? Ancestor { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Ravia.Style.Default, b.OwnerId.Value, 1u);
            if (!b.TryGetChild(b.OwnerId, 1u, 1u, out R4AncestorInvokingDescendantFragment? anc, out ComponentId ancId))
            {
                anc = new R4AncestorInvokingDescendantFragment();
                ancId = b.MountChild(b.OwnerId, 1u, 1u, anc);
            }

            Ancestor = anc;
            b.RenderChild(anc, ancId, paramsChanged: false);
            b.CloseCol();
        }
    }

    [Fact]
    public void A9b_ReviewRound2_R4_DescendantOwnedFragmentRenderedByAncestorStillMemoizes()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var root = new R4AppRoot();
        ComponentId rootId = host.MountRoot(root);
        InteractionSnapshot snap = default;

        // Render 10 clean frames: Ancestor invokes a fragment owned by its own descendant Child.
        // Because the escape slot equals Ancestor itself, Ancestor MUST memoize cleanly instead of rendering 10 times!
        for (int f = 0; f < 10; f++)
        {
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(800f, 600f, 1f, in snap, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();
        }

        Assert.NotNull(root.Ancestor);
        Assert.NotNull(root.Ancestor!.Child);
        Assert.NotNull(root.Ancestor.Child!.Grandchild);
        // Baseline: Frame 1 mounts Child + Grandchild (after Child's render), Frame 2 settles Child's clean subtree,
        // and Frames 3..10 are 100% memo hits (2 renders total across 10 clean frames, never 10!).
        Assert.Equal(2, root.Ancestor.RenderCount);
        Assert.True(root.Ancestor.Child.RenderCount <= 2);
        Assert.Equal(1, root.Ancestor.Child.Grandchild!.RenderCount);
        Assert.True(host.IsMounted(root.Ancestor.Child.GrandchildId));
    }
}
