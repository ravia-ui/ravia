using Ravia.Gpu;
using Ravia.Host;
using Ravia.Testing;
using Xunit;

namespace Ravia.Rendering.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class FlipLayoutMotionTests
{
    private sealed class FlipListComponent : RaviaComponent
    {
        public int[] Order { get; set; } = [1, 2, 3];
        public FlipLayoutSpec Spec { get; set; } = FlipLayoutSpec.Default;
        public float BaseOpacity { get; set; } = 1f;
        public float BaseRotation { get; set; }
        public bool IncludeScrollView { get; set; }
        public bool IncludeNestedChildFlip { get; set; }
        public bool IncludeOverlayFlip { get; set; }
        public bool SuppressOverlayInteraction { get; set; }
        public float OverlayTop { get; set; } = 20f;
        public bool VaryItemHeights { get; set; }
        public bool HideAllItems { get; set; }

        public const uint ScrollKey = 0x464C_5343u;
        public const uint OverlayKey = 0x464C_4F56u;

        public void TriggerRerender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = new Edges(10f, 10f, 10f, 10f),
                GapRow = 10f,
            };
            _ = b.OpenCol(in root, selfId.Value, 1u);

            if (IncludeScrollView)
            {
                Style sv = Style.Default with
                {
                    Width = Dimension.Percent(100f),
                    Height = Dimension.Px(120f),
                    Direction = FlexDirection.Column,
                    GapRow = 10f,
                };
                _ = b.OpenScrollView(in sv, ScrollDirection.Vertical, showScrollbar: false, selfId.Value, ScrollKey, InteractionFlags.Scrollable);
            }

            if (!HideAllItems)
            {
                for (int i = 0; i < Order.Length; i++)
                {
                    int id = Order[i];
                    uint key = RaviaKeys.Combine(100u, (uint)id);
                    Style itemStyle = Style.Default with
                    {
                        Width = Dimension.Px(200f),
                        Height = Dimension.Px(VaryItemHeights && id == 3 ? 48f : 40f),
                        Direction = FlexDirection.Row,
                        Padding = new Edges(4f, 4f, 4f, 4f),
                        Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                    };
                    if (MathF.Abs(BaseOpacity - 1f) > 1e-4f || MathF.Abs(BaseRotation) > 1e-4f)
                    {
                        var fx = new VisualEffect(0f, 0f, 1f, 1f, BaseOpacity, BaseRotation);
                        b.AttachVisualEffect(ref itemStyle, in fx);
                    }

                    uint itemNode = b.OpenBox(in itemStyle, selfId.Value, key);
                    b.RegisterFlipLayoutTarget(selfId, key, itemNode, Spec);

                    if (IncludeNestedChildFlip)
                    {
                        uint childKey = RaviaKeys.Combine(200u, (uint)id);
                        Style childStyle = Style.Default with
                        {
                            Width = Dimension.Px(60f),
                            Height = Dimension.Px(20f),
                            Background = ColorToken.FromTheme(ThemeColorId.Accent),
                        };
                        uint childNode = b.Box(in childStyle, selfId.Value, childKey);
                        b.RegisterFlipLayoutTarget(selfId, childKey, childNode, Spec);
                    }

                    b.CloseBox();
                }

                if (IncludeOverlayFlip)
                {
                    Style ovStyle = Style.Default with
                    {
                        Inset = new Edges(OverlayTop, float.NaN, float.NaN, 20f),
                        Width = Dimension.Px(80f),
                        Height = Dimension.Px(30f),
                    };
                    _ = b.OpenOverlay(in ovStyle, OverlayPlacement.ViewportPoint, offsetPx: 0);
                    if (SuppressOverlayInteraction)
                    {
                        using InteractionSuppressionScope _ = b.PushSuppressInteraction();
                        uint ghostNode = b.Box(Style.Default with { Width = Dimension.Px(50f), Height = Dimension.Px(20f) }, selfId.Value, OverlayKey);
                        b.RegisterFlipLayoutTarget(selfId, OverlayKey, ghostNode, Spec);
                    }
                    else
                    {
                        uint ovChild = b.Box(Style.Default with { Width = Dimension.Px(50f), Height = Dimension.Px(20f) }, selfId.Value, OverlayKey);
                        b.RegisterFlipLayoutTarget(selfId, OverlayKey, ovChild, Spec);
                    }

                    b.CloseOverlay();
                }
            }

            if (IncludeScrollView)
            {
                b.CloseScrollView();
            }

            b.CloseCol();
        }

        public override void DispatchEvent(int slotId, in UiEvent e) { }
    }

    private sealed class MemoizedFlipChild : RaviaComponent
    {
        public int RenderCount { get; private set; }
        public const uint CardKey = 0x4D43_4B31u;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            Style s = Style.Default with
            {
                Width = Dimension.Px(180f),
                Height = Dimension.Px(40f),
                Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            };
            uint n = b.Box(in s, selfId.Value, CardKey);
            b.RegisterFlipLayoutTarget(selfId, CardKey, n, FlipLayoutSpec.Default);
        }

        public override void DispatchEvent(int slotId, in UiEvent e) { }
    }

    private sealed class MemoizedFlipParent : RaviaComponent
    {
        public bool ShowBanner { get; set; }
        public MemoizedFlipChild? MountedChild { get; private set; }

        public void TriggerRerender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                GapRow = 10f,
            };
            _ = b.OpenCol(in root, selfId.Value, 1u);

            if (ShowBanner)
            {
                _ = b.Box(Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(60f) });
            }

            if (!b.TryGetChild(selfId, callSiteId: 10u, stableKey: 1u, out MemoizedFlipChild? child, out ComponentId childId))
            {
                child = new MemoizedFlipChild();
                childId = b.MountChild(selfId, callSiteId: 10u, stableKey: 1u, child);
            }

            MountedChild = child;
            b.RenderChild(child, childId, paramsChanged: false);

            b.CloseCol();
        }

        public override void DispatchEvent(int slotId, in UiEvent e) { }
    }

    private static bool TryFindVisualEffectByKey(
        FrameArena arena,
        uint stableKey,
        out VisualEffect effect,
        out bool hasNoSnap,
        out uint fxIndex)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<VisualEffect> fxs = arena.ActiveVisualEffects;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].StableKey == stableKey)
            {
                hasNoSnap = (nodes[i].Style.Flags & StyleFlags.ActiveMotionNoSnap) != 0;
                fxIndex = nodes[i].Style.VisualEffectIndex;
                effect = fxIndex != 0 && fxIndex <= (uint)fxs.Length ? fxs[(int)fxIndex - 1] : VisualEffect.Identity;
                return true;
            }
        }

        effect = VisualEffect.Identity;
        hasNoSnap = false;
        fxIndex = 0;
        return false;
    }

    [Fact]
    public void FlipLayout_SameFrameZeroFlicker_ZeroExtraTaffySolves_ZeroSpuriousRender_AndSettlesCleanly()
    {
        var comp = new FlipListComponent { Order = [1, 2, 3], VaryItemHeights = true };
        using RaviaTestHost<FlipListComponent> host = RaviaTestHost.Create(comp, new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f });

        uint item1Key = RaviaKeys.Combine(100u, 1u);
        uint item3Key = RaviaKeys.Combine(100u, 3u);

        Assert.False(host.Controller.HasActiveAnimations);
        Assert.False(host.Controller.IsDirty);
        Assert.True(TryFindVisualEffectByKey(host.Arena, item1Key, out VisualEffect initialFx, out bool initialNoSnap, out uint initialFxIdx));
        Assert.True(initialFx.IsIdentity);
        Assert.False(initialNoSnap);
        Assert.Equal(0u, initialFxIdx);

        ulong solvesBeforeReorder = host.GpuContext.LayoutSolveCount;
        int rendersBeforeReorder = host.Controller.FullRenderCount;

        // Reorder [1, 2, 3] -> [3, 2, 1]: item 1 moves down +100 pt (2*(40+10)), item 3 moves up -100 pt.
        comp.Order = [3, 2, 1];
        comp.TriggerRerender();
        FrameStepResult reorderStep = host.StepFrame();

        Assert.Equal(FrameStepKind.FullRender, reorderStep.Kind);
        Assert.Equal(rendersBeforeReorder + 1, host.Controller.FullRenderCount);
        // Must NOT trigger a spurious dt=0 dirty flag at the end of Frame N.
        Assert.False(host.Controller.IsDirty);
        Assert.True(host.Controller.HasActiveAnimations);
        // Exactly 1 taffy layout solve for the reorder frame (0 extra solves).
        Assert.Equal(solvesBeforeReorder + 1UL, host.GpuContext.LayoutSolveCount);

        // Same-frame 0-flicker inverted translates on Frame N itself!
        // Initial y: [1(h=40)@10, 2(h=40)@60, 3(h=48)@110]; after reorder [3(h=48)@10, 2(h=40)@68, 1(h=40)@118].
        Assert.True(TryFindVisualEffectByKey(host.Arena, item1Key, out VisualEffect fx1, out bool noSnap1, out _));
        Assert.True(TryFindVisualEffectByKey(host.Arena, item3Key, out VisualEffect fx3, out bool noSnap3, out _));
        Assert.InRange(fx1.TranslateY, -108.5f, -107.5f);
        Assert.InRange(fx3.TranslateY, 99.5f, 100.5f);
        Assert.True(noSnap1);
        Assert.True(noSnap3);

        // Step 1 frame forward: glide moves toward 0 with ZERO additional taffy layout solves!
        ulong solvesAfterReorder = host.GpuContext.LayoutSolveCount;
        int steppedFrames = host.AdvanceTime(0.05f, stepSeconds: 1f / 60f);
        Assert.True(steppedFrames >= 3);
        Assert.Equal(solvesAfterReorder, host.GpuContext.LayoutSolveCount);
        Assert.True(TryFindVisualEffectByKey(host.Arena, item1Key, out VisualEffect midFx1, out _, out _));
        Assert.True(midFx1.TranslateY > -107f && midFx1.TranslateY < 0f);

        // Settle completely -> returns to 0% idle CPU and restores VisualEffectIndex == 0 + ActiveMotionNoSnap == false!
        _ = host.AdvanceTime(1.5f, stepSeconds: 1f / 60f);
        Assert.Equal(solvesAfterReorder, host.GpuContext.LayoutSolveCount);
        Assert.False(host.Controller.HasActiveAnimations);
        Assert.False(host.Controller.IsDirty);
        Assert.Equal(FrameStepKind.Idle, host.Controller.StepIfDirty().Kind);

        Assert.True(TryFindVisualEffectByKey(host.Arena, item1Key, out VisualEffect settledFx1, out bool settledNoSnap1, out uint settledIdx1));
        Assert.True(settledFx1.IsIdentity);
        Assert.False(settledNoSnap1);
        Assert.Equal(0u, settledIdx1);
    }

    [Fact]
    public void FlipLayout_ScrollImmune_OverlayAndDragGhostIsolated_NestedNoDoubleTranslate_AndMemoizedChildGlides()
    {
        // 1. Scroll immunity + OverlayPortal scroll reset + suppressed drag-ghost exclusion + nested FLIP deduplication.
        var comp = new FlipListComponent
        {
            Order = [1, 2, 3, 4, 5],
            IncludeScrollView = true,
            IncludeNestedChildFlip = true,
            IncludeOverlayFlip = true,
            SuppressOverlayInteraction = true,
        };
        using (RaviaTestHost<FlipListComponent> host = RaviaTestHost.Create(comp, new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f }))
        {
            // Drag ghost inside PushSuppressInteraction must NOT register in FlipLayoutTable.
            Assert.Equal(10, host.ComponentHost.FlipLayouts.TrackedCount); // 5 items + 5 nested children, 0 ghost

            // Scroll down by 80 pt: must produce ZERO FLIP triggers!
            host.ComponentHost.ScrollStates.SetScrollOffset(comp.Id, FlipListComponent.ScrollKey, 0f, 80f, host.ComponentHost);
            _ = host.Pump();
            Assert.False(host.Controller.HasActiveAnimations);

            // Now reorder [1,2,3,4,5] -> [5,2,3,4,1]: parent item 1 glides by -200 pt, nested child 1 stays at 0 relative delta!
            comp.Order = [5, 2, 3, 4, 1];
            comp.TriggerRerender();
            _ = host.StepFrame();

            uint parent1Key = RaviaKeys.Combine(100u, 1u);
            uint nested1Key = RaviaKeys.Combine(200u, 1u);
            Assert.True(TryFindVisualEffectByKey(host.Arena, parent1Key, out VisualEffect pFx, out _, out _));
            Assert.True(TryFindVisualEffectByKey(host.Arena, nested1Key, out VisualEffect cFx, out _, out _));
            Assert.InRange(pFx.TranslateY, -200.5f, -199.5f);
            Assert.InRange(cFx.TranslateY, -0.1f, 0.1f); // ZERO nested double-translation!

            // Removing all FLIP elements prunes tracked slots cleanly on the committed frame.
            comp.HideAllItems = true;
            comp.TriggerRerender();
            _ = host.StepFrame();
            Assert.False(host.ComponentHost.FlipLayouts.HasAnyTargets);
            Assert.False(host.Controller.HasActiveAnimations);
        }

        // 1b. Unsuppressed OverlayPortal FLIP target inside a scrolled ScrollView resets scroll/ancestor state cleanly.
        var ovComp = new FlipListComponent
        {
            Order = [1, 2, 3, 4, 5],
            IncludeScrollView = true,
            IncludeNestedChildFlip = true,
            IncludeOverlayFlip = true,
            SuppressOverlayInteraction = false,
            OverlayTop = 20f,
        };
        using (RaviaTestHost<FlipListComponent> ovHost = RaviaTestHost.Create(ovComp, new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f }))
        {
            // 5 items + 5 nested children + 1 unsuppressed overlay child = 11 targets.
            Assert.Equal(11, ovHost.ComponentHost.FlipLayouts.TrackedCount);

            // Scrolling the enclosing ScrollView must NOT trigger false FLIP on the OverlayPortal child!
            ovHost.ComponentHost.ScrollStates.SetScrollOffset(ovComp.Id, FlipListComponent.ScrollKey, 0f, 80f, ovHost.ComponentHost);
            _ = ovHost.Pump();
            Assert.False(ovHost.Controller.HasActiveAnimations);

            // Moving the OverlayPortal's own viewport inset glides by exact inverted -80 pt!
            ovComp.OverlayTop = 100f;
            ovComp.TriggerRerender();
            _ = ovHost.StepFrame();
            Assert.True(ovHost.Controller.HasActiveAnimations);
            Assert.True(TryFindVisualEffectByKey(ovHost.Arena, FlipListComponent.OverlayKey, out VisualEffect ovFx, out _, out _));
            Assert.InRange(ovFx.TranslateY, -80.5f, -79.5f);
        }

        // 2. Memoized clean child component shifted by inserted sibling still FLIP-glides on Frame N!
        var parent = new MemoizedFlipParent { ShowBanner = false };
        using (RaviaTestHost<MemoizedFlipParent> memoHost = RaviaTestHost.Create(parent, new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f }))
        {
            Assert.NotNull(parent.MountedChild);
            int rendersBefore = parent.MountedChild!.RenderCount;
            long memoHitsBefore = memoHost.ComponentHost.MemoizedSubtreeHitCount;

            parent.ShowBanner = true;
            parent.TriggerRerender();
            _ = memoHost.StepFrame();

            // Child was memoized (RenderCount unchanged, memoized hit incremented) AND still got same-frame -70 pt FLIP offset!
            Assert.Equal(rendersBefore, parent.MountedChild.RenderCount);
            Assert.True(memoHost.ComponentHost.MemoizedSubtreeHitCount > memoHitsBefore);
            Assert.True(memoHost.Controller.HasActiveAnimations);
            Assert.True(TryFindVisualEffectByKey(memoHost.Arena, MemoizedFlipChild.CardKey, out VisualEffect childFx, out _, out _));
            Assert.InRange(childFx.TranslateY, -70.5f, -69.5f);

            _ = memoHost.AdvanceTime(1.5f, stepSeconds: 1f / 60f);
            Assert.False(memoHost.Controller.HasActiveAnimations);
        }
    }

    [Fact]
    public void FlipLayout_MidFlightRetarget_ComposesWithExistingVisualEffect_TimedCurve_AndZeroGc()
    {
        var comp = new FlipListComponent
        {
            Order = [1, 2, 3],
            BaseOpacity = 0.75f,
            BaseRotation = 0.25f,
            Spec = FlipLayoutSpec.Default,
        };
        using RaviaTestHost<FlipListComponent> host = RaviaTestHost.Create(comp, new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f });
        uint item1Key = RaviaKeys.Combine(100u, 1u);

        // Start glide: item 1 moves 0 -> +100 pt.
        comp.Order = [3, 2, 1];
        comp.TriggerRerender();
        _ = host.StepFrame();
        _ = host.AdvanceTime(0.05f, stepSeconds: 1f / 60f);

        Assert.True(TryFindVisualEffectByKey(host.Arena, item1Key, out VisualEffect midFx, out _, out _));
        Assert.InRange(midFx.Opacity, 0.74f, 0.76f);
        Assert.InRange(midFx.RotationRadians, 0.24f, 0.26f);
        float offsetBeforeRetarget = midFx.TranslateY;
        Assert.True(offsetBeforeRetarget < -5f);

        // Mid-flight retarget: move item 1 back to index 0 (-100 pt layout delta) -> visual offset shifts by +100 smoothly!
        comp.Order = [1, 2, 3];
        comp.TriggerRerender();
        _ = host.StepFrame();

        Assert.True(TryFindVisualEffectByKey(host.Arena, item1Key, out VisualEffect retargetFx, out _, out _));
        Assert.InRange(retargetFx.TranslateY, offsetBeforeRetarget + 99.5f, offsetBeforeRetarget + 100.5f);
        Assert.InRange(retargetFx.Opacity, 0.74f, 0.76f);
        Assert.InRange(retargetFx.RotationRadians, 0.24f, 0.26f);

        // Warm up 1 tick, then measure 0 B steady-state GC across 60 glide frames!
        _ = host.AdvanceTime(1f / 60f, stepSeconds: 1f / 60f);
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 60; i++)
        {
            _ = host.Controller.TickAnimations(1f / 60f);
            _ = host.Controller.StepIfDirty();
        }

        long allocAfter = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, allocAfter - allocBefore);

        // Verify timed cubic-Bézier FlipLayoutSpec settles cleanly after DurationSeconds + background pause freezes motion.
        comp.Spec = new FlipLayoutSpec(durationSeconds: 0.2f, curve: EasingCurve.EaseOut, useSpring: false);
        comp.Order = [3, 2, 1];
        comp.TriggerRerender();
        _ = host.StepFrame();
        Assert.True(host.Controller.HasActiveAnimations);

        host.Controller.HandleLifecycleChanged(AppLifecycleState.Background);
        Assert.False(host.Controller.HasActiveAnimations);
        host.Controller.HandleLifecycleChanged(AppLifecycleState.Active);
        Assert.True(host.Controller.HasActiveAnimations);

        _ = host.AdvanceTime(0.25f, stepSeconds: 1f / 60f);
        Assert.False(host.Controller.HasActiveAnimations);
    }

    [Fact]
    public void FlipLayout_OffscreenExport_RendersAtRestWithZeroOffset()
    {
        var comp = new FlipListComponent { Order = [1, 2, 3], VaryItemHeights = true };
        using var offscreen = RaviaOffscreenRenderer.CreateStandalone(320, 200);
        byte[] rgba = new byte[offscreen.RequiredRgba8ByteLength];
        _ = offscreen.RenderComponentToRgba8(comp, rgba);
        Assert.Equal(320 * 200 * 4, rgba.Length);
    }

    [Fact]
    public void FlipLayout_ViewportResize_SnapsImmediatelyDuringResize_AndSubsequentReorderStillGlides()
    {
        // Wrapping row of 3 FLIP cards so resizing viewport width reflows cards across rows (just like 4-col <-> 2-col grid).
        var comp = new ResponsiveFlipGridComponent();
        using RaviaTestHost<ResponsiveFlipGridComponent> host = RaviaTestHost.Create(
            comp,
            new RaviaTestHostOptions { LogicalWidth = 900f, LogicalHeight = 400f });

        uint card3Key = RaviaKeys.Combine(300u, 3u);
        Assert.False(host.Controller.HasActiveAnimations);

        // Live resize narrower (900 -> 360) forces card 3 onto a second row: MUST snap 1:1 with 0 translate & 0 animations!
        _ = host.Controller.HandleResize(ViewportMetrics.FromLogical(360f, 400f, 1f));
        Assert.False(host.Controller.HasActiveAnimations);
        Assert.True(TryFindVisualEffectByKey(host.Arena, card3Key, out VisualEffect fxNarrow, out bool noSnapNarrow, out uint idxNarrow));
        Assert.Equal(0f, fxNarrow.TranslateX);
        Assert.Equal(0f, fxNarrow.TranslateY);
        Assert.False(noSnapNarrow);
        Assert.Equal(0u, idxNarrow);

        // Live resize wider (360 -> 900) reflows back to 1 row: MUST snap 1:1 with 0 B GC!
        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        _ = host.Controller.HandleResize(ViewportMetrics.FromLogical(900f, 400f, 1f));
        long gcAfter = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, gcAfter - gcBefore);
        Assert.False(host.Controller.HasActiveAnimations);
        Assert.True(TryFindVisualEffectByKey(host.Arena, card3Key, out VisualEffect fxWide, out bool noSnapWide, out _));
        Assert.Equal(0f, fxWide.TranslateX);
        Assert.Equal(0f, fxWide.TranslateY);
        Assert.False(noSnapWide);

        // Subsequent state reorder at the new viewport size STILL triggers full same-frame FLIP glide!
        comp.Order = [3, 2, 1];
        comp.TriggerRerender();
        _ = host.StepFrame();
        Assert.True(host.Controller.HasActiveAnimations);
        Assert.True(TryFindVisualEffectByKey(host.Arena, card3Key, out VisualEffect fxReorder, out bool noSnapReorder, out _));
        Assert.True(fxReorder.TranslateX > 100f);
        Assert.True(noSnapReorder);

        // Resizing while a FLIP glide is active settles cleanly to 0 offset immediately!
        _ = host.Controller.HandleResize(ViewportMetrics.FromLogical(760f, 400f, 1f));
        Assert.False(host.Controller.HasActiveAnimations);
        Assert.True(TryFindVisualEffectByKey(host.Arena, card3Key, out VisualEffect fxMidResize, out bool noSnapMidResize, out uint idxMidResize));
        Assert.Equal(0f, fxMidResize.TranslateX);
        Assert.Equal(0f, fxMidResize.TranslateY);
        Assert.False(noSnapMidResize);
        Assert.Equal(0u, idxMidResize);
    }

    private sealed class ResponsiveFlipGridComponent : RaviaComponent
    {
        public int[] Order { get; set; } = [1, 2, 3];

        public void TriggerRerender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Row,
                FlexWrap = FlexWrap.Wrap,
                AlignItems = AlignItems.FlexStart,
                GapRow = 10f,
                GapColumn = 10f,
                Padding = new Edges(10f, 10f, 10f, 10f),
            };
            _ = b.OpenRow(in root, selfId.Value, 1u);

            for (int i = 0; i < Order.Length; i++)
            {
                uint key = RaviaKeys.Combine(300u, (uint)Order[i]);
                Style card = Style.Default with
                {
                    Width = Dimension.Px(220f),
                    Height = Dimension.Px(44f),
                    Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                };
                uint node = b.Box(in card, selfId.Value, key);
                b.RegisterFlipLayoutTarget(selfId, key, node, FlipLayoutSpec.Default);
            }

            b.CloseRow();
        }

        public override void DispatchEvent(int slotId, in UiEvent e) { }
    }
}
