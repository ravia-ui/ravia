using Xunit;
using static Ravia.Tests.LaneBM15RenderCutoverAndCacheTestsSupport;

namespace Ravia.Runtime.Tests;

/// <summary>
/// Blocking serial <c>B8c</c> (<c>M15b.3</c>) runtime tests covering migrated template compilation
/// against the live 1-arg runtime (<c>B8c-MF2b</c>), M16 Probe #3 cache-invalidation seams post-cutover
/// (<c>B8c-MF5</c>), end-to-end 1-arg component authoring (<c>B8c-MF6</c>), and <c>0 B</c> steady-state
/// managed GC across 1-arg render, fragments, interaction, <see cref="CanvasScope"/>, and memoization (<c>B8c-MF8</c>).
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneBM15RenderCutoverAndCacheTests
{
    private readonly struct ProbeMarker(uint scopeId) : IEquatable<ProbeMarker>
    {
        public readonly uint ScopeId = scopeId;
        public bool Equals(ProbeMarker other) => ScopeId == other.ScopeId;
        public override bool Equals(object? obj) => obj is ProbeMarker other && Equals(other);
        public override int GetHashCode() => (int)ScopeId;
    }

    private sealed class CounterComponent : RaviaComponent
    {
        public int Count { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Style.Default);
            try { _ = b.Button($"Count: {Count}"); }
            finally { b.CloseCol(); }
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind == UiEventKind.Click)
            {
                Count++;
                StateHasChanged();
            }
        }
    }

    private sealed class MemoizedChildComponent : RaviaComponent
    {
        public int RenderCount { get; private set; }
        public uint LastObservedMarker { get; private set; }
        public bool LastLargeBreakpoint { get; private set; }
        public ComponentId LastOwnerId { get; private set; }
        public bool ReadTheme { get; set; } = true;
        public bool ReadBreakpoint { get; set; } = true;
        public bool ReadCascading { get; set; } = true;
        public RenderFragment ChildContent { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            LastOwnerId = b.OwnerId;

            if (ReadBreakpoint)
            {
                LastLargeBreakpoint = b.IsBreakpointActive(ResponsiveBreakpoints.Lg);
            }

            if (ReadCascading && b.TryReadCascadingValue(name: null, out ProbeMarker marker))
            {
                LastObservedMarker = marker.ScopeId;
            }

            Style style = Style.Default with
            {
                Background = ReadTheme
                    ? ColorToken.FromTheme(ThemeColorId.Surface)
                    : ColorToken.FromRgba(30, 41, 59, 255),
                Width = Dimension.Px(120f),
                Height = Dimension.Px(36f),
            };
            _ = b.OpenCol(in style);
            try
            {
                ChildContent.Invoke(ref b);
                _ = b.Button("MemoChild"u8, key: 1u);
            }
            finally { b.CloseCol(); }
        }
    }

    private sealed class MemoProbeParent : RaviaComponent
    {
        public const uint ForwardedButtonKey = 77u;
        public const uint ForwardedScopeKey = 13u;

        private static readonly RenderFragmentDelegate s_forwardedThunk = RenderForwardedContent;

        public uint MarkerScopeId { get; set; } = 1u;
        public int ForwardedThunkCallCount { get; private set; }
        public MemoizedChildComponent? Child { get; private set; }
        public ComponentId ChildId { get; private set; }
        public ComponentId OwnerBeforeChild { get; private set; }
        public ComponentId OwnerAfterChild { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            OwnerBeforeChild = selfId;
            _ = b.OpenCol(Style.Default);
            try
            {
                var marker = new ProbeMarker(MarkerScopeId);
                using (b.PushCascadingValue(selfId, callSiteId: 1u, stableKey: 1u, in marker))
                {
                    if (!b.TryGetChild(selfId, 1u, 1u, out MemoizedChildComponent? child, out ComponentId childId))
                    {
                        child = new MemoizedChildComponent();
                        childId = b.MountChild(selfId, 1u, 1u, child);
                    }

                    child.ChildContent = new RenderFragment(this, selfId, s_forwardedThunk, scopeKey: ForwardedScopeKey);
                    Child = child;
                    ChildId = childId;
                    b.RenderChild(child, childId, paramsChanged: false);
                }

                OwnerAfterChild = b.OwnerId;
                _ = b.Button("ParentBtn"u8, key: 2u);
            }
            finally { b.CloseCol(); }
        }

        private static void RenderForwardedContent(object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey)
        {
            _ = ownerId;
            _ = scopeKey;
            var parent = (MemoProbeParent)owner;
            parent.ForwardedThunkCallCount++;
            _ = b.Button("Forwarded"u8, key: ForwardedButtonKey);
        }
    }

    [Fact]
    public void B8c_MF5_M16Probe3_CacheInvalidationSeams_SurviveOneArgCutover()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var parent = new MemoProbeParent { MarkerScopeId = 10u };
        ComponentId rootId = host.MountRoot(parent);
        InteractionSnapshot emptySnap = default;

        void RenderFrame(float width)
        {
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(width, 400f, 1f, in emptySnap, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();
        }

        // Frame 1: cold render (width=480 < Lg=1024).
        RenderFrame(480f);
        Assert.NotNull(parent.Child);
        Assert.Equal(1, parent.Child!.RenderCount);
        Assert.Equal(1, parent.ForwardedThunkCallCount);
        Assert.Equal(rootId, parent.OwnerBeforeChild);
        Assert.Equal(rootId, parent.OwnerAfterChild);
        Assert.Equal(parent.ChildId, parent.Child.LastOwnerId);
        Assert.Equal(10u, parent.Child.LastObservedMarker);
        Assert.False(parent.Child.LastLargeBreakpoint);

        // Frame 2: clean parent re-render at same breakpoint (480 -> 520, proving ReadsBreakpoint without ReadsViewportSize)
        // hits child memoization cache without re-invoking Child.Render OR forwarded fragment thunk,
        // while preserving BOTH ChildId and parent-authored forwarded-fragment rootId/resolved key on copied nodes.
        host.MarkComponentDirty(rootId);
        RenderFrame(520f);
        Assert.Equal(1, parent.Child.RenderCount);
        Assert.Equal(1, parent.ForwardedThunkCallCount);
        Assert.Equal(rootId, parent.OwnerAfterChild);
        uint expectedForwardedKey = RaviaKeys.Combine(MemoProbeParent.ForwardedScopeKey, MemoProbeParent.ForwardedButtonKey);
        bool foundCopiedChildButton = false;
        bool foundCopiedForwardedButton = false;
        for (uint i = 0; i < arena.NodeCount; i++)
        {
            ElementNode n = arena.ActiveNodes[(int)i];
            if (n.ComponentId == parent.ChildId.Value && n.StableKey == 1u && n.EventSlotId == ElementNode.SimpleEventSlot)
            {
                foundCopiedChildButton = true;
            }

            if (n.ComponentId == rootId.Value && n.StableKey == expectedForwardedKey && n.EventSlotId == ElementNode.SimpleEventSlot)
            {
                foundCopiedForwardedButton = true;
            }
        }

        Assert.True(foundCopiedChildButton);
        Assert.True(foundCopiedForwardedButton);

        // Frame 3: NotifyThemeChanged() attributes a theme-driven child re-render to MemoizationMissReason.ThemeEpoch
        // (while O(1) theme swaps without dirtying keep clean children cached).
        host.SetDiagnosticsAttached(true);
        RenderFrame(520f);
        host.ResetMemoProfilingCounters();
        int rendersBeforeTheme = parent.Child.RenderCount;
        host.NotifyThemeChanged();
        host.MarkComponentDirty(parent.ChildId);
        RenderFrame(520f);
        Assert.Equal(rendersBeforeTheme + 1, parent.Child.RenderCount);
        var misses = new MemoizationMissRecord[8];
        int missCount = host.CopyMemoMissRecords(misses, 0L, out _);
        Assert.True(missCount >= 1);
        Assert.Equal(MemoizationMissReason.ThemeEpoch, misses[missCount - 1].Reason);

        // Frame 4: crossing ResponsiveBreakpoints.Lg (520 -> 1024) invalidates via CachedBreakpointEpoch.
        host.MarkComponentDirty(rootId);
        RenderFrame(1024f);
        Assert.Equal(rendersBeforeTheme + 2, parent.Child.RenderCount);
        Assert.True(parent.Child.LastLargeBreakpoint);

        // Frame 5: cascading marker value change (10 -> 20) invalidates cached child.
        parent.MarkerScopeId = 20u;
        host.MarkComponentDirty(rootId);
        RenderFrame(1024f);
        Assert.Equal(rendersBeforeTheme + 3, parent.Child.RenderCount);
        Assert.Equal(20u, parent.Child.LastObservedMarker);
    }

    [Fact]
    public void B8c_MF6_EndToEndOneArgAuthoring_CounterStepperToggleFragmentsCanvasAndOwnerlessFailFast()
    {
        // 1. Ownerless call to 1-arg Counter throws InvalidOperationException before writing a button node.
        using (var rawArena = new FrameArena())
        {
            var counter = new CounterComponent();
            FrameBuilder rawB = rawArena.BeginFrame(300f, 120f, 1f);
            bool threw = false;
            try { counter.Render(ref rawB); }
            catch (InvalidOperationException) { threw = true; }
            Assert.True(threw);
            // Only the outer OpenCol node was emitted; b.Button threw before emitting a node.
            Assert.Equal(1u, rawB.NodeCount);
        }

        // 2. Mounted 1-arg workbench covering dual Stepper, Toggle, forwarded + repeated RenderFragment<T>,
        //    reorder, ErrorBoundary rollback, and interactive CanvasScope.
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var scene = new OneArgWorkbenchScene();
        ComponentId rootId = host.MountRoot(scene);
        InteractionSnapshot emptySnap = default;

        void RenderOnce()
        {
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(640f, 480f, 1f, in emptySnap, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();
        }

        RenderOnce();
        Assert.Equal(rootId, scene.OwnerAfterErrorBoundary);

        // Click Up on 2nd Stepper only -> First stays 0, Second increments once.
        var upClick = new UiEvent(UiEventKind.Click, stableKey: StepperComponent.UpKey);
        Assert.True(host.DispatchEvent(scene.SecondStepperId, ElementNode.SimpleEventSlot, in upClick));
        Assert.Equal(0, scene.FirstStepper!.Value);
        Assert.Equal(1, scene.SecondStepper!.Value);

        // Click Toggle -> flips to On.
        var toggleClick = new UiEvent(UiEventKind.Click, stableKey: 1u);
        Assert.True(host.DispatchEvent(scene.ToggleId, ElementNode.SimpleEventSlot, in toggleClick));
        Assert.True(scene.Toggle!.IsOn);

        // Click forwarded Card's own button -> routes to Card, NOT parent.
        var cardClick = new UiEvent(UiEventKind.Click, stableKey: ForwardedCardComponent.CardButtonKey);
        Assert.True(host.DispatchEvent(scene.CardId, ElementNode.SimpleEventSlot, in cardClick));
        Assert.Equal(1, scene.Card!.CardClicks);
        Assert.Equal(0, scene.ParentRowClicks);

        // Click repeated row 102 -> routes to parent with resolved scope+item+local key.
        uint expectedRow102Key = RaviaKeys.Combine(RaviaKeys.Combine(19u, 102u), 7u);
        var row102Click = new UiEvent(UiEventKind.Click, stableKey: expectedRow102Key);
        Assert.True(host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, in row102Click));
        Assert.Equal(1, scene.ParentRowClicks);
        Assert.Equal(expectedRow102Key, scene.LastClickedRowEffectiveKey);

        // Reorder [101, 102] -> [102, 101] preserves exact effective key for 102.
        scene.Rows = [new(102u), new(101u)];
        host.MarkComponentDirty(rootId);
        RenderOnce();
        bool foundRow102AfterReorder = false;
        for (uint i = 0; i < arena.NodeCount; i++)
        {
            ElementNode n = arena.ActiveNodes[(int)i];
            if (n.ComponentId == rootId.Value && n.StableKey == expectedRow102Key)
            {
                foundRow102AfterReorder = true;
                break;
            }
        }

        Assert.True(foundRow102AfterReorder);

        // ErrorBoundary rollback restores parent OwnerId cleanly for the following CanvasScope.
        scene.TriggerFault = true;
        host.MarkComponentDirty(rootId);
        RenderOnce();
        Assert.Equal(rootId, scene.OwnerAfterErrorBoundary);

        var canvasClick = new UiEvent(UiEventKind.Click, stableKey: 50u);
        Assert.True(host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, in canvasClick));
        Assert.Equal(1, scene.CanvasClicks);
    }
}
