using Acme.Controls;
using Ravia.Gpu;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Full-suite <c>A9b</c> (<c>M16a.2</c>) tests verifying real native Taffy layout switching with
/// preserved component identity/focus/scroll (<c>A9b-MF7</c>) and profiler <see cref="MemoizationMissReason"/>
/// style attribution.
/// </summary>
public sealed class LaneAM16ContextAndInvalidationTests
{
    private static readonly StyleScopeId EditorScope = M16FakeStyleProviders.EditorScope;
    private static readonly StyleVariantId PrimaryVariant = M16FakeStyleProviders.PrimaryVariant;
    private static readonly StyleOverride LocalPx5 = StyleOverride.Empty.WithPaddingX(20f);

    private sealed class LayoutAndStatePreservationRoot : RaviaComponent
    {
        public ComponentId TrackedButtonHostId { get; private set; }
        public uint ButtonNodeIndex { get; private set; }
        public uint ScrollViewportNodeIndex { get; private set; }
        public int CleanSiblingRenderCount => _clean?.RenderCount ?? 0;

        private CleanLeaf? _clean;

        public override void Render(scoped ref FrameBuilder b)
        {
            Ravia.Style rootStyle = Ravia.Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Px(640f),
                Height = Dimension.Px(360f),
                GapRow = 8f,
            };
            _ = b.OpenCol(in rootStyle, componentId: b.OwnerId.Value, stableKey: 1u);

            // Clean unstyled sibling preserved via memoization across layout switches.
            if (!b.TryGetChild(b.OwnerId, 1u, 1u, out CleanLeaf? clean, out ComponentId cleanId))
            {
                clean = new CleanLeaf();
                cleanId = b.MountChild(b.OwnerId, 1u, 1u, clean);
            }

            _clean = clean;
            b.RenderChild(clean, cleanId, paramsChanged: false);

            // ScrollView whose scroll offset must survive Glass -> Compact switch without remounting!
            Ravia.Style scrollStyle = Ravia.Style.Default with
            {
                Direction = FlexDirection.Column,
                AlignItems = AlignItems.FlexStart,
                Width = Dimension.Px(400f),
                Height = Dimension.Px(140f),
                GapRow = 6f,
            };
            ScrollViewportNodeIndex = b.OpenScrollView(in scrollStyle, ScrollDirection.Vertical, showScrollbar: true, componentId: b.OwnerId.Value, stableKey: 50u);

            if (!b.TryGetChild(b.OwnerId, 2u, 2u, out FocusableStyledButtonChild? btnChild, out ComponentId btnChildId))
            {
                btnChild = new FocusableStyledButtonChild();
                btnChildId = b.MountChild(b.OwnerId, 2u, 2u, btnChild);
            }

            TrackedButtonHostId = btnChildId;
            b.RenderChild(btnChild, btnChildId, paramsChanged: false);
            ButtonNodeIndex = btnChild.ButtonNodeIndex;

            // Extra items to make ScrollView genuinely scrollable.
            for (uint i = 0; i < 8; i++)
            {
                Ravia.Style spacer = Ravia.Style.Default with { Height = Dimension.Px(40f), Width = Dimension.Px(200f) };
                _ = b.Box(in spacer, componentId: b.OwnerId.Value, stableKey: 100u + i);
            }

            b.CloseScrollView();
            b.CloseCol();
        }
    }

    private sealed class CleanLeaf : RaviaComponent
    {
        public int RenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            Ravia.Style box = Ravia.Style.Default with { Width = Dimension.Px(80f), Height = Dimension.Px(24f) };
            _ = b.Box(in box, componentId: b.OwnerId.Value, stableKey: 1u);
        }
    }

    private sealed class FocusableStyledButtonChild : RaviaComponent
    {
        public uint ButtonNodeIndex { get; private set; }
        public int RenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            ButtonNodeIndex = b.Button("Save"u8, key: 1u, in LocalPx5, PrimaryVariant);
        }
    }

    [Fact]
    public void A9b_MF7_NativeTaffyLayoutSwitchPreservesIdentityFocusScrollAndExactCounters()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var host = new ComponentHost();
        host.AttachStyleProvider(M16FakeStyleProviders.Glass);
        var root = new LayoutAndStatePreservationRoot();
        ComponentId rootId = host.MountRoot(root);

        // Frame 1 (Glass): mount, compute real native Taffy layout, then focus the button and scroll the ScrollView!
        InteractionSnapshot snap = default;
        host.BeginRenderFrame();
        FrameBuilder fb1 = arena.BeginFrame(640f, 360f, 1f, in snap, host);
        host.RenderRoot(ref fb1, rootId);
        host.PruneUnvisitedChildren();
        gpu.ComputeLayout(arena);
        host.ScrollStates.SyncFromLayout(arena, host, host.CurrentFrame);

        ComponentId initialBtnId = root.TrackedButtonHostId;
        Assert.True(initialBtnId.IsValid);
        LayoutBox glassBox = arena.ActiveLayoutBoxes[(int)root.ButtonNodeIndex];
        Assert.True(glassBox.Width >= 95.5f && glassBox.Width < 118f, $"Expected Glass button width ~96pt (min-width 96), got {glassBox.Width}.");

        // Apply scroll offset, render once to settle the scrolled state, and focus the mounted button.
        host.ScrollStates.SetScrollOffset(rootId, 50u, 0f, 64f, host);
        Assert.True(host.ScrollStates.TryGetMetrics(rootId, 50u, out _, out float scrollBefore, out _, out _, out _, out _));
        Assert.True(scrollBefore > 40f);

        var focusedSnap = new InteractionSnapshot(focusedComponentId: initialBtnId.Value, focusedStableKey: 1u, isKeyboardFocus: true);
        host.BeginRenderFrame();
        FrameBuilder fbSettled = arena.BeginFrame(640f, 360f, 1f, in focusedSnap, host);
        host.RenderRoot(ref fbSettled, rootId);
        host.PruneUnvisitedChildren();
        gpu.ComputeLayout(arena);
        host.ScrollStates.SyncFromLayout(arena, host, host.CurrentFrame);
        Assert.False(host.HasDirtyComponents);

        // PaletteOnly switch (Light -> Dark): 0 layout solves, 0 remeasures, 0 dirty marks!
        host.ResetStyleInvalidationStats();
        host.InvalidateStyles(host.StyleVersion + 1u, StyleImpact.PaletteOnly);
        Assert.False(host.HasDirtyComponents);
        Assert.True(host.NeedsPaletteRedraw);
        host.CompletePaletteOnlyRedraw();
        Assert.Equal(0L, host.StyleInvalidationStats.LayoutSolves);
        Assert.Equal(0L, host.StyleInvalidationStats.TextRemeasures);
        Assert.Equal(1L, host.StyleInvalidationStats.PaintPasses);

        // Layout switch (Glass -> Compact) while focused and scrolled:
        // Width updates to 120pt, local px-5 wins, clean sibling hits memo, AND ComponentId + Focus + Scroll offset survive!
        host.AttachStyleProvider(M16FakeStyleProviders.Compact, StyleImpact.Layout | StyleImpact.Metrics | StyleImpact.Paint);
        StyleInvalidationWorkPlan plan = host.ConsumeStyleInvalidationWork();
        Assert.True(plan.RequiresLayoutSolve);
        Assert.True(plan.RequiresTextRemeasure);

        host.BeginRenderFrame();
        FrameBuilder fb2 = arena.BeginFrame(640f, 360f, 1f, in focusedSnap, host);
        host.RenderRoot(ref fb2, rootId);
        host.PruneUnvisitedChildren();
        gpu.ComputeLayout(arena);
        host.ScrollStates.SyncFromLayout(arena, host, host.CurrentFrame);
        host.RecordLayoutSolve(textRemeasured: plan.RequiresTextRemeasure);
        host.RecordPaintPass();

        Assert.Equal(initialBtnId, root.TrackedButtonHostId); // Same mounted ComponentId (no remount)!
        Assert.Equal(1, root.CleanSiblingRenderCount);        // Clean sibling preserved via memoization!
        Assert.True(host.ScrollStates.TryGetMetrics(rootId, 50u, out _, out float scrollAfter, out _, out _, out _, out _));
        Assert.Equal(scrollBefore, scrollAfter); // Scroll offset preserved!

        ElementNode compactBtnNode = arena.ActiveNodes[(int)root.ButtonNodeIndex];
        Assert.Equal(20f, compactBtnNode.Style.Padding.Left); // Local px-5 preserved!
        Assert.Equal(4f, compactBtnNode.Style.Padding.Top);   // Compact vertical padding applied!
        Assert.Equal(2f, compactBtnNode.Style.ShadowSpread);  // Keyboard focus ring preserved!

        LayoutBox compactBox = arena.ActiveLayoutBoxes[(int)root.ButtonNodeIndex];
        Assert.True(MathF.Abs(compactBox.Width - 120f) < 1f, $"Expected Compact button width 120pt, got {compactBox.Width}.");
        Assert.Equal(1L, host.StyleInvalidationStats.LayoutSolves);
        Assert.Equal(1L, host.StyleInvalidationStats.TextRemeasures);
        Assert.Equal(2L, host.StyleInvalidationStats.PaintPasses);
    }

    private sealed class ProfilerStyleMissRoot : RaviaComponent
    {
        public bool WrapInEditor { get; set; }
        public StyledLeaf? Leaf { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Ravia.Style.Default, componentId: b.OwnerId.Value, stableKey: 1u);
            using (StyleScopeHandle h = WrapInEditor ? b.PushStyleScope(EditorScope) : default)
            {
                if (!b.TryGetChild(b.OwnerId, 1u, 1u, out StyledLeaf? leaf, out ComponentId leafId))
                {
                    leaf = new StyledLeaf();
                    leafId = b.MountChild(b.OwnerId, 1u, 1u, leaf);
                }

                Leaf = leaf;
                b.RenderChild(leaf, leafId, paramsChanged: false);
            }

            b.CloseCol();
        }
    }

    private sealed class StyledLeaf : RaviaComponent
    {
        public bool TruncateThisFrame { get; set; }
        public void TriggerDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            if (TruncateThisFrame)
            {
                _ = b.OpenCol(Ravia.Style.Default, componentId: b.OwnerId.Value, stableKey: 10u);
                for (int i = 0; i < FrameArena.MaxNodes; i++)
                {
                    _ = b.Box(Ravia.Style.Default);
                }

                b.CloseCol();
                return;
            }

            _ = b.Button("Profiled"u8, key: 1u);
        }
    }

    [Fact]
    public void A9b_ProfilerClassifiesStyleVersionAndStyleScopeMemoizationMissesAccurately()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.SetDiagnosticsAttached(true); // Enables memo profiler ring buffer via standard public diagnostics seam.
        host.AttachStyleProvider(M16FakeStyleProviders.Glass);
        var root = new ProfilerStyleMissRoot();
        ComponentId rootId = host.MountRoot(root);
        InteractionSnapshot snap = default;

        // Frame 1: FirstRender.
        host.BeginRenderFrame();
        FrameBuilder fb1 = arena.BeginFrame(400f, 300f, 1f, in snap, host);
        host.RenderRoot(ref fb1, rootId);
        host.PruneUnvisitedChildren();

        // Frame 2: Two coalesced non-palette style switches before render (Glass -> Default -> Compact)
        //          must STILL attribute to MemoizationMissReason.StyleVersion (NOT DirtyState!).
        host.AttachStyleProvider(M16FakeStyleProviders.Default, StyleImpact.Layout | StyleImpact.Paint);
        host.AttachStyleProvider(M16FakeStyleProviders.Compact, StyleImpact.Layout | StyleImpact.Paint);
        host.BeginRenderFrame();
        FrameBuilder fb2 = arena.BeginFrame(400f, 300f, 1f, in snap, host);
        host.RenderRoot(ref fb2, rootId);
        host.PruneUnvisitedChildren();

        // Frame 3: Move into EditorScope => MemoizationMissReason.StyleScope (NOT ArenaEvicted!).
        root.WrapInEditor = true;
        host.BeginRenderFrame();
        FrameBuilder fb3 = arena.BeginFrame(400f, 300f, 1f, in snap, host);
        host.RenderRoot(ref fb3, rootId);
        host.PruneUnvisitedChildren();

        // Frame 4: PaletteOnly invalidation followed by explicit StateHasChanged => MemoizationMissReason.DirtyState (NOT ThemeEpoch or StyleVersion!).
        host.InvalidateStyles(host.StyleVersion + 1u, StyleImpact.PaletteOnly);
        host.CompletePaletteOnlyRedraw();
        root.Leaf!.TriggerDirty();
        host.BeginRenderFrame();
        FrameBuilder fb4 = arena.BeginFrame(400f, 300f, 1f, in snap, host);
        host.RenderRoot(ref fb4, rootId);
        host.PruneUnvisitedChildren();

        // Frame 5-6: Truncated child (CachedArenaGeneration == 0) re-rendering with no style/scope change
        //            must report MemoizationMissReason.ArenaEvicted (NOT StyleVersion/StyleScope) and 0 style miss increments!
        root.Leaf.TruncateThisFrame = true;
        root.Leaf.TriggerDirty();
        host.BeginRenderFrame();
        FrameBuilder fb5 = arena.BeginFrame(400f, 300f, 1f, in snap, host);
        host.RenderRoot(ref fb5, rootId);
        host.PruneUnvisitedChildren();

        root.Leaf.TruncateThisFrame = false;
        host.ResetStyleInvalidationStats();
        host.BeginRenderFrame();
        FrameBuilder fb6 = arena.BeginFrame(400f, 300f, 1f, in snap, host);
        host.RenderRoot(ref fb6, rootId);
        host.PruneUnvisitedChildren();
        Assert.Equal(0L, host.StyleInvalidationStats.StyleVersionInvalidationMisses);
        Assert.Equal(0L, host.StyleInvalidationStats.StyleScopeInvalidationMisses);

        Span<MemoizationMissRecord> records = new MemoizationMissRecord[16];
        int count = host.CopyMemoMissRecords(records, sinceSequence: 0L, out _);
        Assert.Equal(6, count);
        Assert.Equal(MemoizationMissReason.FirstRender, records[0].Reason);
        Assert.Equal(MemoizationMissReason.StyleVersion, records[1].Reason);
        Assert.Equal(MemoizationMissReason.StyleScope, records[2].Reason);
        Assert.Equal(MemoizationMissReason.DirtyState, records[3].Reason);
        Assert.Equal(MemoizationMissReason.DirtyState, records[4].Reason);
        Assert.Equal(MemoizationMissReason.ArenaEvicted, records[5].Reason);
    }
}
