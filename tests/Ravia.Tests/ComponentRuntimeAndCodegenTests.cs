using System.Text;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Tests.Components;
using Xunit;

namespace Ravia.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class ComponentRuntimeAndCodegenTests
{
    [Fact]
    public void CompiledRazorTree_1000Frames_AllocatesZeroGcBytes()
    {
        using var arena = new FrameArena();
        using var gpuContext = new RaviaGpuContext();
        var root = new TestDashboard();
        var scene = new ComponentScene<TestDashboard>(root);
        ViewportMetrics metrics = ViewportMetrics.FromLogical(800f, 600f, 2f);

        // Warmup frames mount child components once and settle runtime caches.
        for (int i = 0; i < 4; i++)
        {
            FrameBuilder wb = arena.BeginFrame(metrics.LogicalWidth, metrics.LogicalHeight, metrics.DpiScale);
            scene.Render(ref wb, metrics);
            gpuContext.ComputeLayout(arena);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            FrameBuilder b = arena.BeginFrame(metrics.LogicalWidth, metrics.LogicalHeight, metrics.DpiScale);
            scene.Render(ref b, metrics);
            gpuContext.ComputeLayout(arena);
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
        Assert.Equal(2, scene.Host.ActiveCount); // TestDashboard + TestCounter
    }

    [Fact]
    public void CompiledRazor_InteractionVariantsEventsPruningAndGpu_WorkEndToEnd()
    {
        using var arena = new FrameArena();
        using var gpuContext = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(800, 600);
        var root = new TestDashboard();
        var scene = new ComponentScene<TestDashboard>(root);
        ViewportMetrics metrics = ViewportMetrics.FromLogical(800f, 600f, 1f);

        // Initial render
        FrameBuilder b1 = arena.BeginFrame(metrics.LogicalWidth, metrics.LogicalHeight, metrics.DpiScale);
        scene.Render(ref b1, metrics);
        Assert.False(b1.Truncated);
        Assert.Equal(2, scene.Host.ActiveCount);
        Assert.False(scene.Host.HasDirtyComponents);
        // Verify <Row Class="... flex-row-reverse"> preserves FlexDirection.RowReverse at runtime!
        Assert.Equal(FlexDirection.RowReverse, arena.ActiveNodes[1].Style.Direction);

        // Locate TestCounter's +1 button (EventSlotId == 1, owned by child component) and @foreach boxes (owned by root).
        ReadOnlySpan<ElementNode> nodes1 = arena.ActiveNodes;
        int incNodeIdx = -1;
        int resetNodeIdx = -1;
        var rowBoxKeys = new List<uint>();
        ComponentId counterId = ComponentId.None;

        for (int i = 0; i < nodes1.Length; i++)
        {
            ElementNode n = nodes1[i];
            if (n.ComponentId == scene.RootId.Value && n.EventSlotId == 1)
            {
                Assert.True(n.InteractionFlags.HasFlag(InteractionFlags.Clickable));
                Assert.True(n.InteractionFlags.HasFlag(InteractionFlags.Hoverable));
                rowBoxKeys.Add(n.StableKey);
            }
            else if (n.ComponentId != scene.RootId.Value && n.EventSlotId == 1)
            {
                counterId = new ComponentId(n.ComponentId);
                incNodeIdx = i;
            }
            else if (n.ComponentId != scene.RootId.Value && n.EventSlotId == 2)
            {
                resetNodeIdx = i;
            }
        }

        // @foreach loop keys must be distinct and non-zero.
        Assert.Equal(3, rowBoxKeys.Count);
        Assert.Equal(3, rowBoxKeys.Distinct().Count());
        Assert.All(rowBoxKeys, k => Assert.NotEqual(0u, k));

        Assert.True(counterId.IsValid);
        Assert.True(incNodeIdx >= 0);
        Assert.True(resetNodeIdx >= 0);

        ElementNode incNode = nodes1[incNodeIdx];
        Assert.True(incNode.InteractionFlags.HasFlag(InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable));
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.SurfaceElevated), incNode.Style.Background);
        Assert.Equal(AlignItems.Center, incNode.Style.AlignItems);
        Assert.Equal(JustifyContent.Center, incNode.Style.JustifyContent);

        ElementNode resetNode = nodes1[resetNodeIdx];
        Assert.True(resetNode.InteractionFlags.HasFlag(InteractionFlags.KeyInput));

        // Dispatch row click passing UiEvent(StableKey)
        Assert.True(scene.DispatchEvent(scene.RootId, 1, new UiEvent(UiEventKind.Click, stableKey: rowBoxKeys[1])));
        Assert.Equal(rowBoxKeys[1], root.LastSelectedRowKey);

        // Dispatch Increment (0-arg) on TestCounter -> marks component dirty & switches conditional Class branch
        Assert.True(scene.DispatchEvent(counterId, 1, new UiEvent(UiEventKind.Click, stableKey: incNode.StableKey)));
        Assert.True(scene.Host.IsComponentDirty(counterId));

        // Re-render with Hover + Focus + Active interaction snapshot on the +1 button
        scene.SetInteraction(new InteractionSnapshot(
            hoveredComponentId: counterId.Value,
            hoveredStableKey: incNode.StableKey,
            focusedComponentId: counterId.Value,
            focusedStableKey: incNode.StableKey,
            pressedComponentId: counterId.Value,
            pressedStableKey: incNode.StableKey));

        FrameBuilder b2 = arena.BeginFrame(metrics.LogicalWidth, metrics.LogicalHeight, metrics.DpiScale);
        scene.Render(ref b2, metrics);

        ElementNode incAfter = arena.ActiveNodes[incNodeIdx];
        // Active overrides Hover background (AccentPressed); Focus applies FocusRing border!
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.AccentPressed), incAfter.Style.Background);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), incAfter.Style.BorderColor);

        // Verify Reset(in UiEvent e) and HandleKey(in UiEvent e)
        Assert.True(scene.DispatchEvent(counterId, 2, new UiEvent(UiEventKind.KeyDown, keyCode: 5)));
        Assert.True(scene.DispatchEvent(counterId, 2, new UiEvent(UiEventKind.Click, stableKey: resetNode.StableKey)));

        // Verify headless GPU render of compiled .razor scene executes in 1 draw call
        RaviaRenderStats stats = headless.RenderFrame(gpuContext, arena, ThemePalettes.Dark);
        Assert.Equal(1u, stats.DrawCalls);
        Assert.True(stats.InstanceCount > 0);
        Assert.True(stats.GlyphCount > 0);

        // Verify O(1) theme toggle on KeyCode.T via ComponentScene
        SceneInvalidation inv = default;
        Assert.True(scene.OnKeyDown(KeyCode.T, ref inv));
        Assert.True(inv.ThemeDirty);
        Assert.False(inv.LayoutDirty);

        // Verify pruning when @if (ShowCounter) becomes false + generational ABA protection on stale ComponentId
        root.ShowCounter = false;
        FrameBuilder b3 = arena.BeginFrame(metrics.LogicalWidth, metrics.LogicalHeight, metrics.DpiScale);
        scene.Render(ref b3, metrics);
        Assert.Equal(1, scene.Host.ActiveCount);
        Assert.False(scene.Host.IsMounted(counterId));
        Assert.False(scene.DispatchEvent(counterId, 1, new UiEvent(UiEventKind.Click)));

        // Re-mounting TestCounter allocates a fresh generation so the old counterId still cannot alias it!
        root.ShowCounter = true;
        FrameBuilder b4 = arena.BeginFrame(metrics.LogicalWidth, metrics.LogicalHeight, metrics.DpiScale);
        scene.Render(ref b4, metrics);
        Assert.Equal(2, scene.Host.ActiveCount);
        Assert.False(scene.Host.IsMounted(counterId));
    }

    [Fact]
    public void ComponentHost_KeysAndNullableUtf8Formatting_BehaveDeterministically()
    {
        // RaviaKeys non-zero & deterministic checks across overloads
        Assert.NotEqual(0u, RaviaKeys.Combine(1u, 0));
        Assert.NotEqual(0u, RaviaKeys.Combine(1u, 0u));
        Assert.NotEqual(0u, RaviaKeys.Combine(1u, 0L));
        Assert.NotEqual(0u, RaviaKeys.Combine(1u, 0UL));
        Assert.NotEqual(0u, RaviaKeys.Combine(1u, Guid.Empty));
        Assert.NotEqual(0u, RaviaKeys.Combine(1u, (string?)null));
        Assert.Equal(RaviaKeys.Combine(7u, "row-1"), RaviaKeys.Combine(7u, "row-1".AsSpan()));
        Assert.NotEqual(RaviaKeys.Combine(7u, "row-1"), RaviaKeys.Combine(7u, "row-2"));
        Assert.NotEqual(0u, RaviaKeys.Combine(7u, DayOfWeek.Monday));

        // ComponentId value semantics
        var id1 = new ComponentId(3, 2);
        var id2 = new ComponentId(3, 2);
        var id3 = new ComponentId(3, 3);
        Assert.True(id1.IsValid);
        Assert.Equal((ushort)3, id1.SlotIndex);
        Assert.Equal((ushort)2, id1.Generation);
        Assert.Equal(id1, id2);
        Assert.True(id1 == id2);
        Assert.True(id1 != id3);
        Assert.Equal(id1.GetHashCode(), id2.GetHashCode());
        Assert.Contains("3#2", id1.ToString());
        Assert.False(new ComponentId(0, 1).IsValid);
        Assert.Equal("ComponentId(None)", ComponentId.None.ToString());

        // InteractionSnapshot equality
        var s1 = new InteractionSnapshot(1, 2, 3, 4, 5, 6);
        var s2 = new InteractionSnapshot(1, 2, 3, 4, 5, 6);
        Assert.True(s1 == s2);
        Assert.False(s1 != s2);
        Assert.Equal(s1.GetHashCode(), s2.GetHashCode());
        Assert.True(s1.IsHovered(1, 2));
        Assert.True(s1.IsPressed(3, 4));
        Assert.True(s1.IsFocused(5, 6));
        Assert.False(s1.IsHovered(0, 2));

        // Nullable & bool / bool? ArenaInterpolatedStringHandler formatting
        using var arena = new FrameArena();
        int? nullNum = null;
        int? setNum = 42;
        bool? nullFlag = null;
        bool? trueFlag = true;
        FrameBuilder b = arena.BeginFrame(400f, 200f, 1f);
        b.OpenBox(Style.Default);
        uint tIdx = b.Text(Style.Default, $"Null='{nullNum}' Set={setNum} T={true} F={false} NB='{nullFlag}' TB={trueFlag}");
        b.CloseBox();

        string rendered = Encoding.UTF8.GetString(arena.GetNodeUtf8Text(in arena.ActiveNodes[(int)tIdx]));
        Assert.Equal("Null='' Set=42 T=True F=False NB='' TB=True", rendered);

        // ComponentHost.Clear invokes OnUnmount cleanly
        var host = new ComponentHost();
        var c = new TestCounter();
        ComponentId cid = host.MountRoot(c);
        Assert.True(host.IsMounted(cid));
        host.Clear();
        Assert.Equal(0, host.ActiveCount);
        Assert.Equal(1, c.UnmountCount);
    }

    [Fact]
    public void ComponentHost_GrowthPruningGuardsAndComponentSceneOptions_BehaveSafely()
    {
        var host = new ComponentHost();
        var root = new TestCounter();
        ComponentId rootId = host.MountRoot(root);
        Assert.Throws<InvalidOperationException>(() => host.MountRoot(new TestCounter()));
        Assert.Throws<InvalidOperationException>(() => host.MountChild(ComponentId.None, 1, 0, new TestCounter()));

        // Grow ComponentHost beyond InitialCapacity (64) and verify lookup + cascade unmount of grandchildren
        host.BeginRenderFrame();
        var childIds = new List<ComponentId>();
        for (uint i = 1; i <= 70; i++)
        {
            var child = new TestCounter();
            ComponentId cid = host.MountChild(rootId, 1, i, child);
            childIds.Add(cid);
            if (i == 1)
            {
                _ = host.MountChild(cid, 1, 1, new TestCounter());
            }
        }

        Assert.Equal(72, host.ActiveCount); // root + 70 children + 1 grandchild
        Assert.False(host.TryGetChild<TestCounter>(ComponentId.None, 1, 1, out _, out _));
        Assert.False(host.DispatchEvent(rootId, 0, new UiEvent(UiEventKind.Click)));
        host.MarkComponentDirty(ComponentId.None); // no-op on invalid id

        // Next frame: render root without visiting children -> prunes all 70 children + cascades grandchild unmount
        using var arena = new FrameArena();
        host.BeginRenderFrame();
        FrameBuilder b = arena.BeginFrame(400f, 300f, 1f, default, host);
        host.RenderRoot(ref b, rootId);
        host.PruneUnvisitedChildren();
        Assert.Equal(1, host.ActiveCount);
        Assert.False(host.IsMounted(childIds[0]));

        // Stale ComponentId and mismatched instance throw on RenderRoot / RenderChild
        Assert.Throws<InvalidOperationException>(() =>
        {
            FrameBuilder b2 = arena.BeginFrame(400f, 300f, 1f, default, host);
            host.RenderRoot(ref b2, childIds[0]);
        });
        Assert.Throws<InvalidOperationException>(() =>
        {
            FrameBuilder b2 = arena.BeginFrame(400f, 300f, 1f, default, host);
            host.RenderChild(ref b2, new TestCounter(), childIds[0], false);
        });
        Assert.Throws<InvalidOperationException>(() =>
        {
            FrameBuilder b2 = arena.BeginFrame(400f, 300f, 1f, default, host);
            host.RenderChild(ref b2, new TestCounter(), rootId, false);
        });

        // FrameBuilder without IComponentHost throws cleanly on child calls
        Assert.Throws<InvalidOperationException>(() =>
        {
            FrameBuilder rawBuilder = arena.BeginFrame(400f, 300f, 1f);
            _ = rawBuilder.TryGetChild<TestCounter>(rootId, 1, 0, out _, out _);
        });
        Assert.Throws<InvalidOperationException>(() =>
        {
            FrameBuilder rawBuilder = arena.BeginFrame(400f, 300f, 1f);
            _ = rawBuilder.MountChild(rootId, 1, 0, new TestCounter());
        });
        Assert.Throws<InvalidOperationException>(() =>
        {
            FrameBuilder rawBuilder = arena.BeginFrame(400f, 300f, 1f);
            rawBuilder.RenderChild(new TestCounter(), rootId, false);
        });

        // ComponentScene explicitly initialized with ThemePalettes.Dark toggles to Light on first KeyCode.T
        var darkScene = new ComponentScene<TestCounter>(new TestCounter(), ThemePalettes.Dark, enableThemeToggleKey: true);
        SceneInvalidation darkInv = default;
        Assert.True(darkScene.OnKeyDown(KeyCode.T, ref darkInv));
        Assert.True(darkInv.ThemeDirty);
        Assert.Equal(ThemePalettes.Light.GetColor(ThemeColorId.AppBackground), darkInv.PendingPalette.GetColor(ThemeColorId.AppBackground));

        // ComponentScene with enableThemeToggleKey: false ignores KeyCode.T
        var scene = new ComponentScene<TestCounter>(new TestCounter(), ThemePalettes.Light, enableThemeToggleKey: false);
        Assert.Equal(ThemePalettes.Light.GetColor(ThemeColorId.AppBackground), scene.InitialPalette.GetColor(ThemeColorId.AppBackground));
        SceneInvalidation inv = default;
        Assert.False(scene.OnKeyDown(KeyCode.T, ref inv));
        Assert.False(inv.ThemeDirty);
        Assert.Equal(default, scene.Interaction);
        Assert.NotNull(scene.Root);

        // Double-mount guard & re-entrant Clear() inside OnUnmount()
        var reentrantHost = new ComponentHost();
        var reentrantRoot = new ReentrantUnmountComponent(reentrantHost);
        _ = reentrantHost.MountRoot(reentrantRoot);
        Assert.Throws<InvalidOperationException>(() => reentrantHost.MountChild(reentrantRoot.Id, 1, 0, reentrantRoot));
        reentrantHost.Clear();
        Assert.Equal(1, reentrantRoot.UnmountCalls);
        Assert.Equal(0, reentrantHost.ActiveCount);
    }

    [Fact]
    public void KeyedContainers_ScopeDescendantComponents_Nested2DLoops_AndTabResets()
    {
        using var arena = new FrameArena();
        var root = new TestKeyedList();
        var scene = new ComponentScene<TestKeyedList>(root);
        ViewportMetrics metrics = ViewportMetrics.FromLogical(600f, 400f, 1f);

        // Frame 1: mount 2 row counters + 1 tab counter (4 total mounted components)
        FrameBuilder b1 = arena.BeginFrame(metrics.LogicalWidth, metrics.LogicalHeight, metrics.DpiScale);
        scene.Render(ref b1, metrics);
        Assert.Equal(4, scene.Host.ActiveCount);

        // Collect the 2 row TestCounter IDs (ordered by appearance) and the 4 nested 2D cell keys
        var counterIdsFrame1 = new List<ComponentId>();
        var cellKeys = new List<uint>();
        ReadOnlySpan<ElementNode> nodes1 = arena.ActiveNodes;
        for (int i = 0; i < nodes1.Length; i++)
        {
            ElementNode n = nodes1[i];
            if (n.ComponentId != scene.RootId.Value && n.EventSlotId == 1)
            {
                counterIdsFrame1.Add(new ComponentId(n.ComponentId));
            }
            else if (n.ComponentId == scene.RootId.Value &&
                     n.Kind == ElementKind.Container &&
                     n.ChildCount == 0 &&
                     n.Style.Width == Dimension.Px(8f))
            {
                cellKeys.Add(n.StableKey);
            }
        }

        Assert.Equal(3, counterIdsFrame1.Count); // Row 101, Row 202, TabCounter
        ComponentId row101Counter = counterIdsFrame1[0];
        ComponentId row202Counter = counterIdsFrame1[1];
        ComponentId tabCounter1 = counterIdsFrame1[2];

        // Nested 2D @foreach cells must all have distinct non-zero StableKeys across rows & cols!
        Assert.Equal(4, cellKeys.Count);
        Assert.Equal(4, cellKeys.Distinct().Count());
        Assert.All(cellKeys, k => Assert.NotEqual(0u, k));

        // Increment Row 202's counter, then delete Row 101 (index 0) and change TabId!
        Assert.True(scene.DispatchEvent(row202Counter, 1, new UiEvent(UiEventKind.Click)));
        root.Items.RemoveAt(0);
        root.TabId = "tab-b";

        FrameBuilder b2 = arena.BeginFrame(metrics.LogicalWidth, metrics.LogicalHeight, metrics.DpiScale);
        scene.Render(ref b2, metrics);

        // Row 101 and old TabCounter must be unmounted; Row 202 MUST keep its exact ComponentId!
        Assert.False(scene.Host.IsMounted(row101Counter));
        Assert.False(scene.Host.IsMounted(tabCounter1));
        Assert.True(scene.Host.IsMounted(row202Counter));
        Assert.Equal(3, scene.Host.ActiveCount); // root + Row 202 + new TabCounter
    }

    [Fact]
    public void PruneUnvisitedChildren_ReentrantClearFromFirstPrunedSibling_DoesNotDoubleUnmountOrCorruptFreeList()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var root = new TestCounter();
        ComponentId rootId = host.MountRoot(root);

        host.BeginRenderFrame();
        FrameBuilder b1 = arena.BeginFrame(800f, 600f, 1f);
        b1.AttachContext(default, host);
        host.RenderRoot(ref b1, rootId);
        var sibling1 = new ReentrantUnmountComponent(host);
        var sibling2 = new ReentrantUnmountComponent(host);
        ComponentId c1 = host.MountChild(rootId, 1u, 10u, sibling1);
        ComponentId c2 = host.MountChild(rootId, 2u, 20u, sibling2);
        Assert.Equal(3, host.ActiveCount);

        // Next frame: root runs Render body, visits NEITHER c1 nor c2 -> both are pruned.
        // c1.OnUnmount() calls host.Clear() which unmounts root + c2; pruning must NOT double-unmount c2!
        host.BeginRenderFrame();
        FrameBuilder b2 = arena.BeginFrame(800f, 600f, 1f);
        b2.AttachContext(default, host);
        host.RenderRoot(ref b2, rootId);
        host.PruneUnvisitedChildren();

        Assert.Equal(0, host.ActiveCount);
        Assert.Equal(1, sibling1.UnmountCalls);
        Assert.Equal(1, sibling2.UnmountCalls);
        Assert.False(host.IsMounted(c1));
        Assert.False(host.IsMounted(c2));

        // Verify free list is uncorrupted by mounting three fresh components and verifying distinct slots!
        ComponentId newRoot = host.MountRoot(new TestCounter());
        ComponentId fresh1 = host.MountChild(newRoot, 1u, 1u, new TestCounter());
        ComponentId fresh2 = host.MountChild(newRoot, 2u, 2u, new TestCounter());
        Assert.Equal(3, host.ActiveCount);
        Assert.NotEqual(newRoot.SlotIndex, fresh1.SlotIndex);
        Assert.NotEqual(fresh1.SlotIndex, fresh2.SlotIndex);
        Assert.NotEqual(newRoot.SlotIndex, fresh2.SlotIndex);
    }

    [Fact]
    public void RaviaKeys_Combine_HandlesNullableValueTypesWithoutBoxingOrAllocation()
    {
        int? nullInt = null;
        int? someInt = 42;
        Guid? nullGuid = null;
        Guid? someGuid = Guid.Parse("11223344-5566-7788-99aa-bbccddeeff00");

        uint kNullInt = RaviaKeys.Combine(10u, nullInt);
        uint kSomeInt = RaviaKeys.Combine(10u, someInt);
        uint kNullGuid = RaviaKeys.Combine(10u, nullGuid);
        uint kSomeGuid = RaviaKeys.Combine(10u, someGuid);

        Assert.NotEqual(0u, kNullInt);
        Assert.NotEqual(0u, kSomeInt);
        Assert.NotEqual(kNullInt, kSomeInt);
        Assert.NotEqual(kNullGuid, kSomeGuid);

        long before = GC.GetAllocatedBytesForCurrentThread();
        uint acc = 0;
        for (int i = 0; i < 1000; i++)
        {
            acc ^= RaviaKeys.Combine(10u, nullInt);
            acc ^= RaviaKeys.Combine(10u, someInt);
            acc ^= RaviaKeys.Combine(10u, someGuid);
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
        Assert.NotEqual(0u, acc ^ 1u);
    }

    [Fact]
    public void Clear_ReplacementRootMountedInOnUnmount_PreservesDirtyCountWithoutUnderflow()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var replacement = new TestCounter();
        var oldRoot = new RemountOnUnmountComponent(host, replacement);
        _ = host.MountRoot(oldRoot);

        host.Clear();

        Assert.Equal(1, host.ActiveCount);
        Assert.True(host.HasDirtyComponents);
        Assert.True(host.IsMounted(replacement.Id));

        host.BeginRenderFrame();
        FrameBuilder b = arena.BeginFrame(800f, 600f, 1f);
        b.AttachContext(default, host);
        host.RenderRoot(ref b, replacement.Id);
        Assert.False(host.HasDirtyComponents);

        // Marking replacement dirty once must still turn HasDirtyComponents true (proving _dirtyCount didn't underflow to -1).
        host.MarkComponentDirty(replacement.Id);
        Assert.True(host.HasDirtyComponents);
    }

    private sealed class RemountOnUnmountComponent : RaviaComponent
    {
        private readonly ComponentHost _host;
        private readonly RaviaComponent _replacement;

        public RemountOnUnmountComponent(ComponentHost host, RaviaComponent replacement)
        {
            _host = host;
            _replacement = replacement;
        }

        public override void Render(scoped ref FrameBuilder b) =>
            b.Box(Style.Default, b.OwnerId.Value, 1u);

        public override void OnUnmount() => _host.MountRoot(_replacement);
    }

    private sealed class ReentrantUnmountComponent : RaviaComponent
    {
        private readonly ComponentHost _host;

        public ReentrantUnmountComponent(ComponentHost host) => _host = host;

        public int UnmountCalls { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.Box(Style.Default, selfId.Value, 1u);
        }

        public override void OnUnmount()
        {
            UnmountCalls++;
            _host.Clear(); // Re-entrant call must be a safe no-op.
        }
    }
}
