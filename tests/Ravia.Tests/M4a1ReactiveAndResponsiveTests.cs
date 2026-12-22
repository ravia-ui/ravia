using System.ComponentModel;
using System.Runtime.InteropServices;
using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Tests;

public sealed class M4a1ReactiveAndResponsiveTests
{
    [Fact]
    public void MustFail1_SteadyStateM4a1Loop_AllocatesZeroBytes()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var vm = new CounterViewModel { Value = 1, Tag = "init" };
        var root = new ZeroGcRootComponent { Vm = vm };
        ComponentId rootId = host.MountRoot(root);
        SafeAreaInsets safeArea = default;

        void RenderFrame(int tick)
        {
            vm.SetValue(tick);
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(1080f, 720f, 1f, in safeArea, InputModality.Pointer);
            InteractionSnapshot snap = default;
            b.AttachContext(in snap, host);
            host.RenderRoot(ref b, rootId);
            host.PruneUnvisitedChildren();

            // Simulate a keyed event dispatch + RaviaCallback<int> invoke on every frame.
            var click = new UiEvent(UiEventKind.Click, stableKey: 101u);
            _ = host.DispatchEvent(rootId, 1, in click);
        }

        // Warm up caches, slot stacks, free-lists, and JIT.
        for (int i = 0; i < 8; i++)
        {
            RenderFrame(i);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 8; i < 68; i++)
        {
            RenderFrame(i);
        }

        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, after - before);
        Assert.True(root.LastKeyedInvokedArg >= 60);
        Assert.True(root.CallbackInvocations >= 60);
    }

    [Fact]
    public void MustFail2_DisplayNone_ShortCircuitsAllCSharpTraversalsAndAbiParity()
    {
        // ABI parity lock.
        Assert.Equal(1u << 16, (uint)StyleFlags.DisplayNone);
        Assert.Equal(212, Marshal.SizeOf<Style>());
        Assert.Equal(256, Marshal.SizeOf<ElementNode>());
        Assert.True((Style.Default with { Flags = StyleFlags.DisplayNone }).IsDisplayNone);
        Assert.False(Style.Default.IsDisplayNone);

        // Fluent StyleOverride + RaviaStyleMerge verification.
        StyleOverride ov = StyleOverride.Empty
            .WithWidth(Dimension.Px(220f))
            .WithHeight(Dimension.Px(64f))
            .WithMinWidth(Dimension.Px(80f))
            .WithMinHeight(Dimension.Px(24f))
            .WithMaxWidth(Dimension.Px(400f))
            .WithMaxHeight(Dimension.Px(200f))
            .WithDirection(FlexDirection.Column)
            .WithFlexWrap(FlexWrap.Wrap)
            .WithPosition(PositionMode.Absolute)
            .WithDisplayNone(true)
            .WithPadding(new Edges(4f, 8f, 4f, 8f))
            .WithMargin(new Edges(2f, 2f, 2f, 2f))
            .WithInset(new Edges(1f, 2f, 3f, 4f))
            .WithBackground(ColorToken.FromRgba(10, 20, 30, 255))
            .WithBorderRadius(new Corners(6f, 6f, 6f, 6f))
            .WithBorderWidth(2f)
            .WithBorderColor(ColorToken.FromRgba(40, 50, 60, 255))
            .WithTextColor(ColorToken.FromRgba(200, 210, 220, 255))
            .WithFontSize(18f)
            .WithFontWeight(700)
            .WithLineHeight(24f)
            .WithGap(8f)
            .WithGapRow(6f)
            .WithGapColumn(10f)
            .WithFlexGrow(1f)
            .WithFlexShrink(0f)
            .WithFlexBasis(Dimension.Px(50f))
            .WithJustifyContent(JustifyContent.Center)
            .WithAlignItems(AlignItems.Center)
            .WithOverflow(OverflowMode.Clip)
            .WithOverflowY(OverflowAxis.Scroll)
            .WithImageFit(ImageFit.Cover)
            .WithAspectRatio(AspectRatioPreset.Video)
            .WithTextNoWrap(true)
            .WithTextEllipsis(true);

        Style merged = Style.Default;
        RaviaStyleMerge.Apply(ref merged, in ov);
        Assert.True(merged.IsDisplayNone);
        Assert.Equal(Dimension.Px(220f), merged.Width);
        Assert.Equal(Dimension.Px(80f), merged.MinWidth);
        Assert.Equal(Dimension.Px(400f), merged.MaxWidth);
        Assert.Equal(FlexDirection.Column, merged.Direction);
        Assert.Equal(FlexWrap.Wrap, merged.FlexWrap);
        Assert.Equal(PositionMode.Absolute, merged.Position);
        Assert.Equal(OverflowAxis.Scroll, merged.OverflowY);
        Assert.Equal(ImageFit.Cover, merged.ImageFit);
        Assert.Equal(AspectRatioPreset.Video, merged.AspectRatio);
        Assert.Equal(18f, merged.FontSize);
        Assert.Equal(6f, merged.GapRow);
        Assert.Equal(10f, merged.GapColumn);
        Assert.True((merged.Flags & StyleFlags.TextNoWrap) != 0);
        Assert.True((merged.Flags & StyleFlags.TextEllipsis) != 0);

        StyleOverride restored = StyleOverride.Merge(ov, StyleOverride.Empty.WithDisplayNone(false).WithTextNoWrap(false).WithTextEllipsis(false));
        Style mergedVisible = Style.Default;
        RaviaStyleMerge.Apply(ref mergedVisible, in restored);
        Assert.False(mergedVisible.IsDisplayNone);
        Assert.Equal(StyleFlags.None, mergedVisible.Flags & (StyleFlags.TextNoWrap | StyleFlags.TextEllipsis));
        Assert.Equal(Dimension.Px(220f), mergedVisible.Width);

        Style fullReplacement = Style.Default with { Width = Dimension.Px(99f), Direction = FlexDirection.RowReverse };
        RaviaStyleMerge.Apply(ref mergedVisible, in fullReplacement);
        Assert.Equal(Dimension.Px(99f), mergedVisible.Width);
        Assert.Equal(FlexDirection.RowReverse, mergedVisible.Direction);

        // Build a frame with a DisplayNone subtree containing focusable Button, TextInput, ScrollView, and nested OverlayPortal.
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var host = new ComponentHost();
        host.TextInputStates.UseNativeTextInputOverlay = true;
        var controller = new InteractionController();
        var comp = new DisplayNoneTreeComponent { HideSubtree = false };
        ComponentId compId = host.MountRoot(comp);

        void BuildAndLayout(bool hideSubtree)
        {
            comp.HideSubtree = hideSubtree;
            host.MarkComponentDirty(compId);
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(400f, 300f, 1f);
            InteractionSnapshot snap = controller.Snapshot;
            b.AttachContext(in snap, host);
            host.RenderRoot(ref b, compId);
            host.PruneUnvisitedChildren();
            gpu.ComputeLayout(arena);
            host.TextInputStates.SyncFromLayout(arena, 0, host);
        }

        // Frame 1 (visible): focus the hidden-to-be TextInput and verify it is reachable and visible for native overlay.
        BuildAndLayout(hideSubtree: false);
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, compId.Value, 202u, out _));
        controller.SetSnapshot(host, new InteractionSnapshot(0, 0, 0, 0, compId.Value, 202u));
        BuildAndLayout(hideSubtree: false);

        ThemePalette palette = ThemePalettes.Dark;
        Assert.True(host.TextInputStates.TryGetNativeOverlaySpec(
            compId.Value,
            202u,
            in palette,
            out _));

        // Frame 2 (DisplayNone on subtree container): every C# traversal must ignore the subtree & nested overlay.
        BuildAndLayout(hideSubtree: true);

        Assert.False(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, compId.Value, 201u, out _)); // hidden button
        Assert.False(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, compId.Value, 202u, out _)); // hidden TextInput
        Assert.False(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, compId.Value, 203u, out _)); // nested overlay inside DisplayNone
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, compId.Value, 301u, out _));  // visible sibling button

        HitTestMatch hit = HitTester.HitTest(arena, 50f, 20f, InteractionFlags.Clickable);
        Assert.True(hit.Found);
        Assert.Equal(301u, hit.StableKey);

        Span<HitTestMatch> chain = stackalloc HitTestMatch[8];
        int chainCount = HitTester.HitTestChain(arena, 50f, 20f, InteractionFlags.Clickable, chain);
        for (int i = 0; i < chainCount; i++)
        {
            Assert.NotEqual(201u, chain[i].StableKey);
            Assert.NotEqual(202u, chain[i].StableKey);
            Assert.NotEqual(203u, chain[i].StableKey);
        }

        // FocusNavigator must skip DisplayNone subtree and only land on visible button 301.
        HitTestMatch nextFocus = FocusNavigator.StepFocus(arena.ActiveNodes, arena.RootNodeIndex, compId.Value, 301u, reverse: false);
        Assert.True(nextFocus.Found);
        Assert.Equal(301u, nextFocus.StableKey);

        // KeyDown on previously focused DisplayNone TextInput must NOT dispatch events.
        comp.KeyDownCount = 0;
        Assert.False(controller.HandleKeyDown(arena, host, KeyCode.A, KeyModifiers.None));
        Assert.Equal(0, comp.KeyDownCount);

        // PageDown scroll fallback must skip DisplayNone ScrollView.
        Assert.False(controller.HandleKeyDown(arena, host, KeyCode.PageDown, KeyModifiers.None));

        // AccessibilityTreeBuilder must exclude DisplayNone subtree and nested overlay.
        InteractionSnapshot a11ySnap = controller.Snapshot;
        AccessibilityTree a11y = AccessibilityTreeBuilder.Build(arena, host, in a11ySnap);
        bool foundVisibleBtn = false;
        for (int i = 0; i < a11y.Nodes.Length; i++)
        {
            uint key = a11y.Nodes[i].StableKey;
            Assert.NotEqual(201u, key);
            Assert.NotEqual(202u, key);
            Assert.NotEqual(203u, key);
            Assert.NotEqual(204u, key);
            Assert.NotEqual(205u, key);
            if (key == 301u)
            {
                foundVisibleBtn = true;
            }
        }

        Assert.True(foundVisibleBtn);

        // NativeOverlayVisibility must return false for focused TextInput inside DisplayNone subtree.
        Assert.False(host.TextInputStates.TryGetNativeOverlaySpec(
            compId.Value,
            202u,
            in palette,
            out _));
    }

    [Fact]
    public void MustFail3_BreakpointEpoch_SelectiveMemoization_And_InputModalityFlip()
    {
        // ViewportInfo thresholds check (Material WindowSizeClass + Tailwind sm/md/lg/xl).
        SafeAreaInsets zeroSafe = SafeAreaInsets.Zero;
        ViewportInfo compact = ViewportInfo.Create(500f, 800f, 2f, in zeroSafe, InputModality.Touch);
        Assert.Equal(WindowSizeClass.Compact, compact.SizeClass);
        Assert.Equal(ViewportOrientation.Portrait, compact.Orientation);
        Assert.Equal(ResponsiveBreakpoints.None, compact.Breakpoints);
        Assert.Equal(InputModality.Touch, compact.InputModality);

        ViewportInfo mediumSm = ViewportInfo.Create(640f, 600f, 1f, in zeroSafe, InputModality.Pointer);
        Assert.Equal(WindowSizeClass.Medium, mediumSm.SizeClass);
        Assert.Equal(ViewportOrientation.Landscape, mediumSm.Orientation);
        Assert.Equal(ResponsiveBreakpoints.Sm, mediumSm.Breakpoints);

        ViewportInfo expandedXl = ViewportInfo.Create(1280f, 720f, 1f, in zeroSafe, InputModality.Pointer);
        Assert.Equal(WindowSizeClass.Expanded, expandedXl.SizeClass);
        Assert.Equal(ResponsiveBreakpoints.Sm | ResponsiveBreakpoints.Md | ResponsiveBreakpoints.Lg | ResponsiveBreakpoints.Xl, expandedXl.Breakpoints);

        using var arena = new FrameArena();
        var host = new ComponentHost();
        var root = new BreakpointMemoRootComponent();
        ComponentId rootId = host.MountRoot(root);
        SafeAreaInsets safeArea = default;

        void Render(float width, float height, InputModality modality = InputModality.Pointer)
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(width, height, 1f, in safeArea, modality);
            InteractionSnapshot snap = default;
            b.AttachContext(in snap, host);
            host.RenderRoot(ref b, rootId);
            host.PruneUnvisitedChildren();
        }

        // Frame 1: 900px (Expanded, sm+md active, lg inactive).
        Render(900f, 600f);
        Assert.Equal(1, root.StaticChild.RenderCount);
        Assert.Equal(1, root.BreakpointChild.RenderCount);
        Assert.Equal(1, root.ViewportChild.RenderCount);
        Assert.False(root.BreakpointChild.LastLgActive);
        uint bpEpoch1 = arena.BreakpointEpoch;
        uint vpEpoch1 = arena.ViewportEpoch;

        // Frame 2: resize 900px -> 950px (SAME breakpoint bucket!).
        // ViewportEpoch increments, BreakpointEpoch stays UNCHANGED!
        // BreakpointChild MUST stay memoized; ViewportChild MUST re-render!
        Render(950f, 600f);
        Assert.Equal(bpEpoch1, arena.BreakpointEpoch);
        Assert.NotEqual(vpEpoch1, arena.ViewportEpoch);
        Assert.Equal(1, root.StaticChild.RenderCount);
        Assert.Equal(1, root.BreakpointChild.RenderCount);
        Assert.Equal(2, root.ViewportChild.RenderCount);

        // Frame 3: resize 950px -> 1050px (crosses lg: 1024px!).
        // BreakpointEpoch increments -> BreakpointChild re-renders; StaticChild stays memoized!
        Render(1050f, 600f);
        Assert.NotEqual(bpEpoch1, arena.BreakpointEpoch);
        Assert.Equal(1, root.StaticChild.RenderCount);
        Assert.Equal(2, root.BreakpointChild.RenderCount);
        Assert.True(root.BreakpointChild.LastLgActive);
        Assert.Equal(3, root.ViewportChild.RenderCount);

        // FrameLoopController InputModality flip test: Touch -> Pointer flips modality & marks layout dirty.
        using var loopArena = new FrameArena();
        var backend = new CountingMockBackend();
        var scene = new ComponentScene<ViewportCascadeConsumerComponent>(new ViewportCascadeConsumerComponent());
        var loop = new FrameLoopController(
            scene,
            loopArena,
            backend,
            ViewportMetrics.FromLogical(800f, 600f, 1f, initialModality: InputModality.Pointer));

        Assert.Equal(InputModality.Pointer, loop.ActiveInputModality);
        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
        Assert.Equal(InputModality.Pointer, loopArena.ViewportInfo.InputModality);

        loop.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 10f, 10f, modality: InputModality.Touch));
        Assert.Equal(InputModality.Touch, loop.ActiveInputModality);
        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
        Assert.Equal(InputModality.Touch, loopArena.ViewportInfo.InputModality);

        loop.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 12f, 12f, modality: InputModality.Pointer));
        Assert.Equal(InputModality.Pointer, loop.ActiveInputModality);
        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
        Assert.Equal(InputModality.Pointer, loopArena.ViewportInfo.InputModality);
    }

    [Fact]
    public void MustFail4_CascadingValue_SiblingsNestingRemovalAndMemoizedMiddle()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var root = new CascadingRootComponent();
        ComponentId rootId = host.MountRoot(root);

        void Render(float width = 900f)
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(width, 600f, 1f);
            InteractionSnapshot snap = default;
            b.AttachContext(in snap, host);
            host.RenderRoot(ref b, rootId);
            host.PruneUnvisitedChildren();
        }

        // Frame 1: initial values cascade through memoized middle wrapper.
        Render(900f);
        Assert.Equal(1, root.Middle.RenderCount);
        Assert.Equal("dark", root.LeafA.ThemeName);
        Assert.Equal(10, root.LeafA.PrimaryCount);
        Assert.Equal(99, root.LeafA.NestedCount);
        Assert.Equal(WindowSizeClass.Expanded, root.LeafA.Viewport.SizeClass);
        Assert.Equal(20, root.LeafB.PrimaryCount); // sibling <CascadingValue> of same type int
        Assert.Equal(1, root.LeafA.ParamsSetCount);

        // Frame 2: re-render with unchanged values -> LeafA stays memoized (0 extra OnParametersSet).
        host.MarkComponentDirty(rootId);
        Render(900f);
        Assert.Equal(1, root.LeafA.RenderCount);
        Assert.Equal(1, root.LeafA.ParamsSetCount);

        // Frame 3: change outer theme from "dark" -> "light" while Middle has NO changed props.
        // Middle's DescendantCascadingMask triggers selective traversal to LeafA!
        root.Theme = "light";
        host.MarkComponentDirty(rootId);
        Render(900f);
        Assert.Equal("light", root.LeafA.ThemeName);
        Assert.Equal(2, root.LeafA.ParamsSetCount);

        // Frame 4: conditionally remove the inner "Primary" int provider -> LeafA reverts to default (0) and OnParametersSet fires!
        root.ProvidePrimary = false;
        host.MarkComponentDirty(rootId);
        Render(900f);
        Assert.Equal(0, root.LeafA.PrimaryCount);
        Assert.Equal(3, root.LeafA.ParamsSetCount);

        // Frame 5: resize viewport across Compact threshold (500px) -> root ViewportInfo auto-cascades through memoized Middle!
        Render(500f);
        Assert.Equal(WindowSizeClass.Compact, root.LeafA.Viewport.SizeClass);
        Assert.Equal(4, root.LeafA.ParamsSetCount);
    }

    [Fact]
    public async Task MustFail5_RaviaObservable_ObserveSwap_InpcBridge_ConcurrencyAndUnmount()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var vm1 = new CounterViewModel { Value = 1 };
        var vm2 = new CounterViewModel { Value = 2 };
        var inpc1 = new SampleInpc { Name = "one" };
        var inpc2 = new SampleInpc { Name = "two" };

        var comp = new ObservableSubscriberComponent();
        ComponentId compId = host.MountRoot(comp);

        void ClearDirtyViaRender()
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(200f, 100f, 1f);
            InteractionSnapshot snap = default;
            b.AttachContext(in snap, host);
            host.RenderRoot(ref b, compId);
            host.PruneUnvisitedChildren();
        }

        ClearDirtyViaRender();
        Assert.False(host.HasDirtyComponents);

        // Swap vm1 -> vm2 via Observe(ref slot, next).
        comp.BindVm(vm1);
        Assert.Equal(1, vm1.ObserverCount);
        vm1.SetValue(10);
        Assert.True(host.HasDirtyComponents);

        ClearDirtyViaRender();
        comp.BindVm(vm2);
        Assert.Equal(0, vm1.ObserverCount);
        Assert.Equal(1, vm2.ObserverCount);

        // Mutating unsubscribed vm1 must NOT dirty host.
        vm1.SetValue(11);
        Assert.False(host.HasDirtyComponents);

        // Mutating vm2 DOES dirty host.
        vm2.SetValue(20);
        Assert.True(host.HasDirtyComponents);

        // INPC bridge swap & unmount.
        ClearDirtyViaRender();
        comp.BindInpc(inpc1);
        inpc1.Name = "changed1";
        Assert.True(host.HasDirtyComponents);

        ClearDirtyViaRender();
        comp.BindInpc(inpc2);
        inpc1.Name = "ignored";
        Assert.False(host.HasDirtyComponents);
        inpc2.Name = "changed2";
        Assert.True(host.HasDirtyComponents);

        // Concurrency stress: background thread calls NotifyChanged while foreground subscribes/unsubscribes.
        var sharedVm = new CounterViewModel();
        var extraObservers = new TestObserver[8];
        for (int i = 0; i < extraObservers.Length; i++)
        {
            extraObservers[i] = new TestObserver();
            sharedVm.Subscribe(extraObservers[i]);
        }

        using var startGate = new ManualResetEventSlim(false);
        Exception? bgError = null;
        Task bgTask = Task.Run(() =>
        {
            try
            {
                startGate.Wait();
                for (int i = 0; i < 500; i++)
                {
                    sharedVm.SetValue(i);
                }
            }
            catch (Exception ex)
            {
                bgError = ex;
            }
        });

        startGate.Set();
        for (int i = 0; i < 200; i++)
        {
            TestObserver obs = extraObservers[i % extraObservers.Length];
            sharedVm.Unsubscribe(obs);
            sharedVm.Subscribe(obs);
        }

        await bgTask;
        Assert.Null(bgError);
        Assert.True(extraObservers[0].Notifications > 0);

        // Detach auto-unsubscribes all tracked RaviaObservable and INPC subscriptions.
        host.BeginRenderFrame();
        host.Clear();
        Assert.Equal(0, vm2.ObserverCount);
        inpc2.Name = "after-unmount";
        Assert.False(host.HasDirtyComponents);
    }

    [Fact]
    public void MustFail6_RaviaCallback_ValueEquality_And_ZeroGcInvocation()
    {
        var owner = new CallbackReceiver();
        var cb1 = new RaviaCallback<int>(owner, CallbackReceiver.OnIntThunk);
        var cb2 = new RaviaCallback<int>(owner, CallbackReceiver.OnIntThunk);
        var cbEmpty = default(RaviaCallback<int>);

        Assert.True(cb1.HasValue);
        Assert.False(cbEmpty.HasValue);
        Assert.True(cb1.Equals(cb2));
        Assert.Equal(cb1.GetHashCode(), cb2.GetHashCode());
        Assert.False(RaviaParameterComparer.For(cb1).HasChanged(cb2, out _));

        cb1.Invoke(42);
        Assert.Equal(42, owner.LastInt);

        var voidCb = new RaviaCallback(owner, CallbackReceiver.OnVoidThunk);
        Assert.True(voidCb.HasValue);
        voidCb.Invoke();
        Assert.Equal(1, owner.VoidCalls);

        // Zero-GC steady-state callback invoke & equality check.
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            _ = RaviaParameterComparer.For(cb1).HasChanged(cb2, out _);
            cb1.Invoke(i);
            voidCb.Invoke();
        }

        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, after - before);
        Assert.Equal(99, owner.LastInt);
        Assert.Equal(101, owner.VoidCalls);
    }

    [Fact]
    public void MustFail7_KeyedEventTable_InPlaceOverwrite_And_FreeListRecycling()
    {
        var table = new KeyedEventTable();
        var owner = new CallbackReceiver();
        var compId = new ComponentId((1u << 16) | 1u);

        // In-place overwrite on same key keeps ActiveCount == 1.
        uint frame = 1;
        table.Bind(compId, 10u, 1, UiEventKind.Click, 100, CallbackReceiver.KeyedIntThunk, frame);
        table.Bind(compId, 10u, 1, UiEventKind.Click, 200, CallbackReceiver.KeyedIntThunk, frame);
        Assert.Equal(1, table.ActiveCount);

        var ev = new UiEvent(UiEventKind.Click, stableKey: 10u);
        Assert.True(table.TryInvoke(compId, owner, 1, in ev));
        Assert.Equal(200, owner.LastInt);

        // Dynamic list add/prune cycles recycle slots via free-list without unbounded growth or GC.
        for (int cycle = 0; cycle < 10; cycle++)
        {
            frame++;
            for (uint k = 0; k < 16; k++)
            {
                table.Bind(compId, (uint)(cycle * 100) + k, 1, UiEventKind.Click, (int)k, CallbackReceiver.KeyedIntThunk, frame);
            }

            table.PruneUnvisited(frame);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int cycle = 10; cycle < 60; cycle++)
        {
            frame++;
            for (uint k = 0; k < 16; k++)
            {
                table.Bind(compId, (uint)(cycle * 100) + k, 1, UiEventKind.Click, (int)k, CallbackReceiver.KeyedIntThunk, frame);
            }

            table.PruneUnvisited(frame);
        }

        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(16, table.ActiveCount);
        Assert.Equal(0L, after - before);

        // ReleaseForComponent clears all bindings for that component.
        table.ReleaseForComponent(compId);
        Assert.Equal(0, table.ActiveCount);

        // Overwrite with a different TArg type (int -> string) releases old type slot and dispatches string arg.
        string? receivedStr = null;
        KeyedEventThunk<string> strThunk = static (o, s, in _) => ((List<string>)o).Add(s);
        var listOwner = new List<string>();
        table.Bind(compId, 77u, 2, UiEventKind.Click, 123, CallbackReceiver.KeyedIntThunk, ++frame);
        table.Bind(compId, 77u, 2, UiEventKind.Click, "hello", strThunk, frame);
        Assert.Equal(1, table.ActiveCount);
        var evStr = new UiEvent(UiEventKind.Click, stableKey: 77u);
        Assert.True(table.TryInvoke(compId, listOwner, 2, in evStr));
        receivedStr = Assert.Single(listOwner);
        Assert.Equal("hello", receivedStr);
        Assert.True(table.GetTypeSlotCapacity<int>() >= 16);
        table.Clear();
        Assert.Equal(0, table.ActiveCount);

        // CascadingContextStore edge cases: IsFixed, double-dispose, ref-type clearing, PruneUnvisited, ReleaseForComponent, Clear.
        var cstore = new CascadingContextStore();
        string fixedVal = "fixed-initial";
        var scopeFixed = new CascadingValueScope<string>(cstore.Push(compId, 1u, 0u, in fixedVal, name: "Fix", isFixed: true, currentFrame: 1u));
        Assert.True(cstore.TryRead<string>("Fix", out string? readFixed, out _));
        Assert.Equal("fixed-initial", readFixed);
        scopeFixed.Dispose();
        scopeFixed.Dispose(); // double-dispose is a safe no-op
        Assert.False(cstore.TryRead<string>("Fix", out _, out _));

        // Re-pushing IsFixed with updated value keeps initial version (no cascading invalidation).
        string fixedVal2 = "fixed-changed";
        using (new CascadingValueScope<string>(cstore.Push(compId, 1u, 0u, in fixedVal2, name: "Fix", isFixed: true, currentFrame: 2u)))
        {
            Assert.True(cstore.TryRead<string>("Fix", out string? v2, out int slotId));
            Assert.Equal("fixed-changed", v2);
            Assert.True(cstore.ComputeFingerprint(1UL << (slotId & 63)) != 0UL);
        }

        cstore.PruneUnvisited(3u);
        cstore.ReleaseForComponent(compId);
        cstore.Clear();

        // ViewportInfo value equality & operators.
        SafeAreaInsets z = SafeAreaInsets.Zero;
        ViewportInfo vpA = ViewportInfo.Create(1024f, 768f, 2f, in z, InputModality.Pointer);
        ViewportInfo vpB = ViewportInfo.Create(1024f, 768f, 2f, in z, InputModality.Pointer);
        ViewportInfo vpC = ViewportInfo.Create(500f, 900f, 1f, in z, InputModality.Touch);
        Assert.True(vpA == vpB);
        Assert.True(vpA != vpC);
        Assert.True(vpA.Equals((object)vpB));
        Assert.False(vpA.Equals("other"));
        Assert.Equal(vpA.GetHashCode(), vpB.GetHashCode());
        Assert.True(vpA.HasBreakpoint(ResponsiveBreakpoints.Lg));
        Assert.False(vpC.HasBreakpoint(ResponsiveBreakpoints.Sm));

        // RaviaCallback operators & object.Equals.
        var cbX = new RaviaCallback(owner, CallbackReceiver.OnVoidThunk);
        var cbY = new RaviaCallback(owner, CallbackReceiver.OnVoidThunk);
        Assert.True(cbX == cbY);
        Assert.False(cbX != cbY);
        Assert.True(cbX.Equals((object)cbY));
        Assert.False(cbX.Equals("other"));
        Assert.Equal(cbX.GetHashCode(), cbY.GetHashCode());
        var cbTx = new RaviaCallback<int>(owner, CallbackReceiver.OnIntThunk);
        var cbTy = new RaviaCallback<int>(owner, CallbackReceiver.OnIntThunk);
        Assert.True(cbTx == cbTy);
        Assert.False(cbTx != cbTy);
        Assert.True(cbTx.Equals((object)cbTy));
        Assert.False(cbTx.Equals("other"));
    }

    [Fact]
    public void MustFail8_LayoutBox_GatedSettlePass_RunsOnceOnSteadyState()
    {
        using var arena = new FrameArena();
        var backend = new CountingMockBackend();
        var comp = new DualLayoutBoxComponent();
        var scene = new ComponentScene<DualLayoutBoxComponent>(comp);
        var loop = new FrameLoopController(scene, arena, backend, ViewportMetrics.FromLogical(600f, 400f, 1f));

        // Frame 1 (initial): bounded pre-present ComputeLayoutOnly settle + 1 RenderFrame!
        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
        int afterInitialLayoutOnly = backend.LayoutOnlyCalls;
        Assert.InRange(afterInitialLayoutOnly, 1, 2);
        Assert.Equal(1, backend.RenderCalls);
        Assert.True(comp.LastBoxA.IsValid);
        Assert.True(comp.LastBoxB.IsValid);
        Assert.Equal(300f, comp.LastBoxA.Width);
        Assert.Equal(150f, comp.LastBoxB.Width);

        // Frame 2 (steady-state dirty frame without resize): ZERO ComputeLayoutOnly calls (1x layout total)!
        comp.BumpCounter();
        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
        Assert.Equal(afterInitialLayoutOnly, backend.LayoutOnlyCalls);
        Assert.Equal(2, backend.RenderCalls);

        // Frame 3 (viewport resize): pre-present ComputeLayoutOnly settle runs so <LayoutBox> sees new width before present!
        Assert.Equal(FrameStepKind.FullRender, loop.HandleResize(ViewportMetrics.FromLogical(900f, 500f, 1f)).Kind);
        int afterResizeLayoutOnly = backend.LayoutOnlyCalls;
        Assert.InRange(afterResizeLayoutOnly - afterInitialLayoutOnly, 1, 2);
        Assert.Equal(3, backend.RenderCalls);
        Assert.Equal(450f, comp.LastBoxA.Width);
        Assert.Equal(225f, comp.LastBoxB.Width);

        // Frame 4 (steady-state again after resize): still 0 extra ComputeLayoutOnly calls!
        comp.BumpCounter();
        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
        Assert.Equal(afterResizeLayoutOnly, backend.LayoutOnlyCalls);
        Assert.Equal(4, backend.RenderCalls);
    }

    // ─── Test helpers & components ───────────────────────────────────────────────

    private sealed class CounterViewModel : RaviaObservable
    {
        private int _value;
        private string _tag = string.Empty;

        public int Value
        {
            get => _value;
            set => SetField(ref _value, value);
        }

        public string Tag
        {
            get => _tag;
            set => SetField(ref _tag, value);
        }

        public void SetValue(int next) => SetField(ref _value, next);
    }

    private sealed class SampleInpc : INotifyPropertyChanged
    {
        private string _name = string.Empty;
        public event PropertyChangedEventHandler? PropertyChanged;

        public string Name
        {
            get => _name;
            set
            {
                if (!string.Equals(_name, value, StringComparison.Ordinal))
                {
                    _name = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
                }
            }
        }
    }

    private sealed class TestObserver : IRaviaObserver
    {
        public int Notifications;
        public void OnObservableChanged() => Interlocked.Increment(ref Notifications);
    }

    private sealed class CallbackReceiver
    {
        public int LastInt;
        public int VoidCalls;

        public static void OnIntThunk(object owner, int value) => ((CallbackReceiver)owner).LastInt = value;
        public static void OnVoidThunk(object owner) => ((CallbackReceiver)owner).VoidCalls++;
        public static void KeyedIntThunk(object owner, int value, in UiEvent e) => ((CallbackReceiver)owner).LastInt = value;
    }

    private sealed class ZeroGcLeaf : RaviaComponent
    {
        [CascadingParameter]
        public int CascadedCount { get; set; }

        [Parameter]
        public RaviaCallback<int> OnPing { get; set; }

        protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
        {
            if (b.TryReadCascadingValue<int>(null, out int val) && val != CascadedCount)
            {
                CascadedCount = val;
                return true;
            }

            return false;
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.IsBreakpointActive(ResponsiveBreakpoints.Lg);
            Style s = Style.Default;
            StyleOverride ov = StyleOverride.Empty.WithWidth(Dimension.Px(100f));
            RaviaStyleMerge.Apply(ref s, in ov);
            b.Box(in s, selfId.Value, 1u);
            OnPing.Invoke(CascadedCount);
        }
    }

    private sealed class ZeroGcRootComponent : RaviaComponent
    {
        private CounterViewModel? _observed;
        public CounterViewModel? Vm { get; set; }
        public int LastKeyedInvokedArg;
        public int CallbackInvocations;

        private static void OnKeyedClick(object owner, int arg, in UiEvent e) =>
            ((ZeroGcRootComponent)owner).LastKeyedInvokedArg = arg;

        private static void OnLeafPing(object owner, int val) =>
            ((ZeroGcRootComponent)owner).CallbackInvocations++;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Observe(ref _observed, Vm);
            int val = Vm?.Value ?? 0;
            using var scope = b.PushCascadingValue(selfId, 1u, 0u, in val);

            Style def = Style.Default;
            b.OpenCol(in def, selfId.Value, 1u);
            b.BindKeyedEvent(selfId, 101u, 1, UiEventKind.Click, val, OnKeyedClick);
            b.OpenButton(in def, selfId.Value, 101u, InteractionFlags.Clickable | InteractionFlags.Focusable, 1);
            b.CloseButton();

            if (!b.TryGetChild<ZeroGcLeaf>(selfId, 2u, 0u, out ZeroGcLeaf? leaf, out ComponentId leafId))
            {
                leaf = new ZeroGcLeaf();
                leafId = b.MountChild(selfId, 2u, 0u, leaf);
            }

            var cb = new RaviaCallback<int>(this, OnLeafPing);
            bool changed = RaviaParameterComparer.For(leaf.OnPing).HasChanged(cb, out RaviaCallback<int> nextCb);
            if (changed)
            {
                leaf.OnPing = nextCb;
            }

            b.RenderChild(leaf, leafId, changed);
            b.CloseCol();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.Click)
            {
                _ = InvokeKeyedEvent(slotId, in e);
            }
        }
    }

    private sealed class DisplayNoneTreeComponent : RaviaComponent
    {
        public bool HideSubtree;
        public int KeyDownCount;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(300f) };
            Style itemStyle = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(40f) };
            Style scrollStyle = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(60f) };
            Style tallChild = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(200f) };

            b.OpenCol(in rootStyle, selfId.Value, 1u);

            // Hidden subtree container (DisplayNone when HideSubtree == true).
            Style subStyle = HideSubtree
                ? Style.Default with { Flags = StyleFlags.DisplayNone }
                : Style.Default;
            b.OpenCol(in subStyle, selfId.Value, 200u);

            b.OpenButton(in itemStyle, selfId.Value, 201u, InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.KeyInput, 1);
            b.CloseButton();

            b.TextInput(in itemStyle, "hello", true, default, false, false, selfId.Value, 202u, InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.KeyInput, 2);

            b.OpenOverlay(in itemStyle, OverlayPlacement.BottomStart, 6, true, false, true, selfId.Value, 203u, InteractionFlags.Clickable, 0);
            b.TextInput(in itemStyle, "overlay", true, default, false, false, selfId.Value, 205u, InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.KeyInput, 0);
            b.CloseOverlay();

            b.OpenScrollView(in scrollStyle, ScrollDirection.Vertical, true, selfId.Value, 204u, InteractionFlags.Scrollable, 0);
            b.Box(in tallChild, selfId.Value, 206u);
            b.CloseScrollView();

            b.CloseCol();

            // Visible sibling button.
            b.OpenButton(in itemStyle, selfId.Value, 301u, InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.KeyInput, 3);
            b.CloseButton();

            b.CloseCol();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (e.Kind == UiEventKind.KeyDown)
            {
                KeyDownCount++;
            }
        }
    }

    private sealed class StaticMemoChild : RaviaComponent
    {
        public int RenderCount;
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            Style def = Style.Default;
            b.Box(in def, selfId.Value, 1u);
        }
    }

    private sealed class BreakpointReaderChild : RaviaComponent
    {
        public int RenderCount;
        public bool LastLgActive;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            LastLgActive = b.IsBreakpointActive(ResponsiveBreakpoints.Lg);
            Style def = Style.Default;
            b.Box(in def, selfId.Value, 1u);
        }
    }

    private sealed class ViewportReaderChild : RaviaComponent
    {
        public int RenderCount;
        public float LastWidth;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            LastWidth = b.ViewportWidth;
            Style def = Style.Default;
            b.Box(in def, selfId.Value, 1u);
        }
    }

    private sealed class BreakpointMemoRootComponent : RaviaComponent
    {
        public StaticMemoChild StaticChild { get; } = new();
        public BreakpointReaderChild BreakpointChild { get; } = new();
        public ViewportReaderChild ViewportChild { get; } = new();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style def = Style.Default;
            b.OpenCol(in def, selfId.Value, 1u);

            if (!b.TryGetChild<StaticMemoChild>(selfId, 1u, 0u, out _, out ComponentId c1))
            {
                c1 = b.MountChild(selfId, 1u, 0u, StaticChild);
            }

            b.RenderChild(StaticChild, c1, paramsChanged: false);

            if (!b.TryGetChild<BreakpointReaderChild>(selfId, 2u, 0u, out _, out ComponentId c2))
            {
                c2 = b.MountChild(selfId, 2u, 0u, BreakpointChild);
            }

            b.RenderChild(BreakpointChild, c2, paramsChanged: false);

            if (!b.TryGetChild<ViewportReaderChild>(selfId, 3u, 0u, out _, out ComponentId c3))
            {
                c3 = b.MountChild(selfId, 3u, 0u, ViewportChild);
            }

            b.RenderChild(ViewportChild, c3, paramsChanged: false);

            b.CloseCol();
        }
    }

    private sealed class ViewportCascadeConsumerComponent : RaviaComponent
    {
        public ViewportInfo Viewport { get; private set; }

        protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
        {
            if (b.TryReadCascadingValue<ViewportInfo>(null, out ViewportInfo vp) && !vp.Equals(Viewport))
            {
                Viewport = vp;
                return true;
            }

            return false;
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style def = Style.Default;
            b.Box(in def, selfId.Value, 1u);
        }
    }

    private sealed class CascadingLeafComponent : RaviaComponent
    {
        public string? ThemeName;
        public int PrimaryCount;
        public int NestedCount;
        public ViewportInfo Viewport;
        public int ParamsSetCount;
        public int RenderCount;

        protected override void OnParametersSet() => ParamsSetCount++;

        protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
        {
            bool changed = false;
            if (b.TryReadCascadingValue<string>(null, out string? theme))
            {
                if (!string.Equals(ThemeName, theme, StringComparison.Ordinal))
                {
                    ThemeName = theme;
                    changed = true;
                }
            }
            else if (ThemeName is not null)
            {
                ThemeName = null;
                changed = true;
            }

            if (b.TryReadCascadingValue<int>("Primary", out int primary))
            {
                if (PrimaryCount != primary)
                {
                    PrimaryCount = primary;
                    changed = true;
                }
            }
            else if (PrimaryCount != 0)
            {
                PrimaryCount = 0;
                changed = true;
            }

            if (b.TryReadCascadingValue<int>(null, out int nested))
            {
                if (NestedCount != nested)
                {
                    NestedCount = nested;
                    changed = true;
                }
            }
            else if (NestedCount != 0)
            {
                NestedCount = 0;
                changed = true;
            }

            if (b.TryReadCascadingValue<ViewportInfo>(null, out ViewportInfo vp) && !vp.Equals(Viewport))
            {
                Viewport = vp;
                changed = true;
            }

            return changed;
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            Style def = Style.Default;
            b.Box(in def, selfId.Value, 1u);
        }
    }

    private sealed class MemoizedMiddleComponent : RaviaComponent
    {
        public int RenderCount;
        public CascadingLeafComponent Leaf { get; } = new();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            Style def = Style.Default;
            b.OpenCol(in def, selfId.Value, 1u);
            if (!b.TryGetChild<CascadingLeafComponent>(selfId, 1u, 0u, out _, out ComponentId leafId))
            {
                leafId = b.MountChild(selfId, 1u, 0u, Leaf);
            }

            b.RenderChild(Leaf, leafId, paramsChanged: false);
            b.CloseCol();
        }
    }

    private sealed class CascadingRootComponent : RaviaComponent
    {
        public string Theme = "dark";
        public bool ProvidePrimary = true;
        public MemoizedMiddleComponent Middle { get; } = new();
        public CascadingLeafComponent LeafA => Middle.Leaf;
        public CascadingLeafComponent LeafB { get; } = new();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style def = Style.Default;
            b.OpenCol(in def, selfId.Value, 1u);
            string theme = Theme;
            using var sTheme = b.PushCascadingValue(selfId, 1u, 0u, in theme);

            // Scope A: nested unnamed int (outer 1 -> inner 99) + optional named "Primary" (10).
            int outerInt = 1;
            using (b.PushCascadingValue(selfId, 2u, 0u, in outerInt))
            {
                int innerInt = 99;
                using (b.PushCascadingValue(selfId, 3u, 0u, in innerInt))
                {
                    if (ProvidePrimary)
                    {
                        int primary = 10;
                        using (b.PushCascadingValue(selfId, 4u, 0u, in primary, name: "Primary"))
                        {
                            MountAndRenderMiddle(ref b, selfId);
                        }
                    }
                    else
                    {
                        MountAndRenderMiddle(ref b, selfId);
                    }
                }
            }

            // Sibling scope B: same type int, named "Primary" with different value 20.
            int siblingPrimary = 20;
            using (b.PushCascadingValue(selfId, 5u, 0u, in siblingPrimary, name: "Primary"))
            {
                if (!b.TryGetChild<CascadingLeafComponent>(selfId, 11u, 0u, out _, out ComponentId idB))
                {
                    idB = b.MountChild(selfId, 11u, 0u, LeafB);
                }

                b.RenderChild(LeafB, idB, paramsChanged: false);
            }

            b.CloseCol();
        }

        private void MountAndRenderMiddle(scoped ref FrameBuilder b, ComponentId selfId)
        {
            if (!b.TryGetChild<MemoizedMiddleComponent>(selfId, 10u, 0u, out _, out ComponentId midId))
            {
                midId = b.MountChild(selfId, 10u, 0u, Middle);
            }

            b.RenderChild(Middle, midId, paramsChanged: false);
        }
    }

    private sealed class ObservableSubscriberComponent : RaviaComponent
    {
        private CounterViewModel? _vm;
        private SampleInpc? _inpc;

        public void BindVm(CounterViewModel? vm) => Observe(ref _vm, vm);
        public void BindInpc(SampleInpc? src) => ObservePropertyChanged(ref _inpc, src);

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style def = Style.Default;
            b.Box(in def, selfId.Value, 1u);
        }
    }

    private sealed class DualLayoutBoxComponent : RaviaComponent
    {
        public int Counter;
        public LayoutBox LastBoxA;
        public LayoutBox LastBoxB;

        public void BumpCounter()
        {
            Counter++;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style def = Style.Default;
            b.OpenCol(in def, selfId.Value, 1u);

            uint nodeA = b.OpenBox(in def, selfId.Value, 10u);
            LastBoxA = b.BeginLayoutBox(selfId, 10u, nodeA);
            b.CloseBox();

            uint nodeB = b.OpenBox(in def, selfId.Value, 20u);
            LastBoxB = b.BeginLayoutBox(selfId, 20u, nodeB);
            b.CloseBox();

            b.CloseCol();
        }
    }

    private sealed class CountingMockBackend : IFrameRenderer
    {
        public int LayoutOnlyCalls;
        public int RenderCalls;

        public void Resize(uint physicalWidth, uint physicalHeight) { }

        public void SetTheme(in ThemePalette palette) { }

        public bool ComputeLayoutOnly(FrameArena arena)
        {
            LayoutOnlyCalls++;
            ApplySyntheticLayout(arena);
            return true;
        }

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            RenderCalls++;
            ApplySyntheticLayout(arena);
            return default;
        }

        public RaviaRenderStats RedrawCached() => default;

        private static unsafe void ApplySyntheticLayout(FrameArena arena)
        {
            ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
            LayoutBox* boxes = arena.GetActiveLayoutBoxesPointer();
            float vpW = arena.LogicalWidth;
            for (int i = 0; i < nodes.Length; i++)
            {
                if (nodes[i].StableKey == 10u)
                {
                    boxes[i] = new LayoutBox(0f, 0f, vpW * 0.5f, 100f, vpW * 0.5f, 100f);
                }
                else if (nodes[i].StableKey == 20u)
                {
                    boxes[i] = new LayoutBox(0f, 100f, vpW * 0.25f, 80f, vpW * 0.25f, 80f);
                }
                else
                {
                    boxes[i] = new LayoutBox(0f, 0f, vpW, arena.LogicalHeight, vpW, arena.LogicalHeight);
                }
            }
        }
    }

    [Fact]
    public void Round1Regressions_DisplayNoneA11yAndTextInput_TouchCancelModality_ViewportInfoEquality()
    {
        // 1. AccessibilityTreeBuilder skips DisplayNone overlays and hidden descendant text.
        using var arena = new FrameArena();
        SafeAreaInsets zeroSafe = default;
        FrameBuilder b = arena.BeginFrame(800f, 600f, 1f, in zeroSafe, InputModality.Pointer);
        Style rootStyle = Style.Default with { Width = Dimension.Px(800f), Height = Dimension.Px(600f) };
        Style hiddenStyle = Style.Default with { Flags = StyleFlags.DisplayNone };
        Style visibleBtn = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(40f) };

        b.OpenCol(in rootStyle, 1u, 1u);
        b.OpenButton(in visibleBtn, 1u, 10u);
        b.Text(in visibleBtn, "Visible"u8, 1u, 11u);
        b.OpenBox(in hiddenStyle, 1u, 12u);
        b.Text(in visibleBtn, "SecretHidden"u8, 1u, 13u);
        b.CloseBox();
        b.CloseButton();
        b.OpenOverlay(in hiddenStyle, componentId: 1u, stableKey: 20u);
        b.Text(in visibleBtn, "HiddenModalText"u8, 1u, 21u);
        b.CloseOverlay();
        b.CloseCol();

        // Give every node non-zero synthetic screen bounds so AccessibilityTreeBuilder only skips DisplayNone nodes.
        unsafe
        {
            LayoutBox* boxes = arena.GetActiveLayoutBoxesPointer();
            for (int i = 0; i < arena.ActiveNodes.Length; i++)
            {
                boxes[i] = new LayoutBox(0f, 0f, 120f, 40f, 120f, 40f);
            }
        }

        InteractionSnapshot emptyInteraction = default;
        AccessibilityTree a11yTree = AccessibilityTreeBuilder.Build(arena, host: null, in emptyInteraction);
        AccessibilityNode btnNode = default;
        bool foundBtn = false;
        bool foundHiddenOverlay = false;
        foreach (AccessibilityNode n in a11yTree.Nodes)
        {
            if (n.StableKey == 10u) { btnNode = n; foundBtn = true; }
            if (n.StableKey is 20u or 21u) { foundHiddenOverlay = true; }
        }

        Assert.True(foundBtn);
        Assert.Equal("Visible", btnNode.Label);
        Assert.False(foundHiddenOverlay);

        // 2. Hidden DisplayNone TextInput cannot be mutated via HandleTextInput or Accessibility SetValue/SetSelectedRange
        //    even when it previously held focus before its ancestor toggled to DisplayNone.
        var interaction = new InteractionController();
        var host = new ComponentHost();
        var dummyComp = new ObservableSubscriberComponent();
        ComponentId compId = host.MountRoot(dummyComp);
        using var arena2 = new FrameArena();
        host.BeginRenderFrame();
        FrameBuilder b2 = arena2.BeginFrame(800f, 600f, 1f, in zeroSafe, InputModality.Pointer);
        b2.AttachContext(in emptyInteraction, host);
        b2.OpenCol(in rootStyle, compId.Value, 1u);
        b2.OpenBox(in rootStyle, compId.Value, 30u);
        b2.TextInput(in visibleBtn, value: "initial", hasControlledValue: true, componentId: compId.Value, stableKey: 31u);
        b2.CloseBox();
        b2.CloseCol();
        host.PruneUnvisitedChildren();

        Assert.True(interaction.TryPerformAccessibilityFocus(arena2, host, compId.Value, 31u));
        Assert.Equal(31u, interaction.Snapshot.FocusedStableKey);

        // Next frame toggles parent Box to DisplayNone while focus snapshot still references 31u.
        host.BeginRenderFrame();
        FrameBuilder b3 = arena2.BeginFrame(800f, 600f, 1f, in zeroSafe, InputModality.Pointer);
        b3.AttachContext(in emptyInteraction, host);
        b3.OpenCol(in rootStyle, compId.Value, 1u);
        b3.OpenBox(in hiddenStyle, compId.Value, 30u);
        b3.TextInput(in visibleBtn, value: "initial", hasControlledValue: true, componentId: compId.Value, stableKey: 31u);
        b3.CloseBox();
        b3.CloseCol();
        host.PruneUnvisitedChildren();

        Assert.False(interaction.HandleTextInput(arena2, host, "typed"u8));
        Assert.False(interaction.TryPerformAccessibilitySetValue(arena2, host, compId.Value, 31u, "hacked"));
        Assert.False(interaction.TryPerformAccessibilitySetSelectedRange(arena2, host, compId.Value, 31u, 0, 3));
        Assert.Equal("initial", host.TextInputStates.GetTextString(compId.Value, 31u));

        // 3. TouchScrollGestureRecognizer HandleCancel preserves InputModality.Touch on cancelScroll.
        var mockBackend = new CountingMockBackend();
        using var touchArena = new FrameArena();
        var touchScene = new ComponentScene<ObservableSubscriberComponent>(new ObservableSubscriberComponent());
        var controller = new FrameLoopController(
            touchScene,
            touchArena,
            mockBackend,
            ViewportMetrics.FromLogical(400f, 800f, 2f, initialModality: InputModality.Touch));
        _ = controller.StepIfDirty();
        var touchRec = new TouchScrollGestureRecognizer(controller);
        touchRec.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, pointerId: 1, x: 100f, y: 200f, timestampSeconds: 0.01));
        touchRec.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, pointerId: 1, x: 100f, y: 140f, timestampSeconds: 0.025));
        Assert.True(touchRec.IsDragging);
        touchRec.ProcessTouch(new TouchInputEvent(TouchEventKind.Cancel, pointerId: 1, x: 100f, y: 140f, timestampSeconds: 0.03));
        _ = controller.StepIfDirty();
        Assert.Equal(InputModality.Touch, touchArena.InputModality);

        // 4. ViewportInfo.Equals matches GetHashCode quantization (DpiScale rounded to milli-units).
        var vp1 = new ViewportInfo(WindowSizeClass.Medium, ViewportOrientation.Landscape, InputModality.Pointer, ResponsiveBreakpoints.Sm | ResponsiveBreakpoints.Md, 2.0001f, zeroSafe);
        var vp2 = new ViewportInfo(WindowSizeClass.Medium, ViewportOrientation.Landscape, InputModality.Pointer, ResponsiveBreakpoints.Sm | ResponsiveBreakpoints.Md, 2.0002f, zeroSafe);
        Assert.Equal(vp1.GetHashCode(), vp2.GetHashCode());
        Assert.True(vp1.Equals(vp2));
    }

    [Fact]
    public async Task RaviaObservable_CrossNotifyingObservers_NeverDeadlockAndStayZeroGc()
    {
        var obsA = new CounterViewModel();
        var obsB = new CounterViewModel();
        var probeForB = new TestObserver();
        var probeForA = new TestObserver();
        int crossCallsA = 0;
        int crossCallsB = 0;

        // Force both threads to be inside OnObservableChanged() simultaneously on the first pass
        // before touching each other's lock, deterministically exposing any lock-held-during-callback deadlock.
        using var callbackBarrier = new Barrier(2);
        obsA.Subscribe(new CrossObserver(() =>
        {
            if (Interlocked.Increment(ref crossCallsA) == 1)
            {
                Assert.True(callbackBarrier.SignalAndWait(TimeSpan.FromSeconds(10)));
            }

            obsB.Subscribe(probeForB);
            obsB.Unsubscribe(probeForB);
        }));
        obsB.Subscribe(new CrossObserver(() =>
        {
            if (Interlocked.Increment(ref crossCallsB) == 1)
            {
                Assert.True(callbackBarrier.SignalAndWait(TimeSpan.FromSeconds(10)));
            }

            obsA.Subscribe(probeForA);
            obsA.Unsubscribe(probeForA);
        }));

        Task t1 = Task.Factory.StartNew(
            () =>
            {
                for (int i = 1; i <= 400; i++)
                {
                    obsA.SetValue(i);
                }
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
        Task t2 = Task.Factory.StartNew(
            () =>
            {
                for (int i = 1; i <= 400; i++)
                {
                    obsB.SetValue(i);
                }
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

        Task allWorkers = Task.WhenAll(t1, t2);
        Task winner = await Task.WhenAny(allWorkers, Task.Delay(TimeSpan.FromSeconds(15)));
        Assert.Same(allWorkers, winner);
        await allWorkers;
        Assert.Equal(400, crossCallsA);
        Assert.Equal(400, crossCallsB);

        // Re-entrant Unsubscribe(B) and Subscribe(C) during NotifyChanged(): B is skipped, C waits for next pass.
        var reentrantVm = new CounterViewModel();
        var obsSecondary = new TestObserver();
        var obsAddedDuringPass = new TestObserver();
        int primaryCalls = 0;
        reentrantVm.Subscribe(new CrossObserver(() =>
        {
            primaryCalls++;
            reentrantVm.Unsubscribe(obsSecondary);
            reentrantVm.Subscribe(obsAddedDuringPass);
        }));
        reentrantVm.Subscribe(obsSecondary);

        reentrantVm.SetValue(1);
        Assert.Equal(1, primaryCalls);
        Assert.Equal(0, obsSecondary.Notifications);
        Assert.Equal(0, obsAddedDuringPass.Notifications);

        reentrantVm.SetValue(2);
        Assert.Equal(2, primaryCalls);
        Assert.Equal(0, obsSecondary.Notifications);
        Assert.Equal(1, obsAddedDuringPass.Notifications);

        // Zero-GC on BOTH steady-state NotifyChanged() AND repeated ViewModel Subscribe/Unsubscribe swaps after warm-up.
        var vm1 = new CounterViewModel();
        var vm2 = new CounterViewModel();
        var swapComp = new DualSlotObserverComponent();
        swapComp.BindPrimary(vm1);
        swapComp.BindPrimary(vm2);
        swapComp.BindPrimary(vm1);
        vm1.SetValue(1);
        vm2.SetValue(1);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 2; i <= 200; i++)
        {
            swapComp.BindPrimary((i & 1) == 0 ? vm2 : vm1);
            vm1.SetValue(i);
            vm2.SetValue(i);
        }

        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, after - before);

        // Shared-slot ownership + unmount/remount resubscription for BOTH RaviaObservable and INotifyPropertyChanged.
        var host = new ComponentHost();
        var dual = new DualSlotObserverComponent();
        ComponentId rootId = host.MountRoot(dual);
        using var arena = new FrameArena();
        SafeAreaInsets zeroSafe = default;
        void RenderClean()
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(400f, 300f, 1f, in zeroSafe, InputModality.Pointer);
            InteractionSnapshot snap = default;
            b.AttachContext(in snap, host);
            host.RenderRoot(ref b, rootId);
            host.PruneUnvisitedChildren();
        }

        var sharedVm = new CounterViewModel();
        var otherVm = new CounterViewModel();
        dual.BindPrimary(sharedVm);
        dual.BindSecondary(sharedVm);
        Assert.Equal(1, sharedVm.ObserverCount);

        // Swapping secondary off sharedVm must keep primary's subscription alive!
        RenderClean();
        dual.BindSecondary(otherVm);
        Assert.Equal(1, sharedVm.ObserverCount);
        sharedVm.SetValue(10);
        Assert.True(host.HasDirtyComponents);

        // Swapping primary off sharedVm releases the last slot -> unsubscribed.
        RenderClean();
        dual.BindPrimary(null);
        Assert.Equal(0, sharedVm.ObserverCount);
        sharedVm.SetValue(11);
        Assert.False(host.HasDirtyComponents);

        // Same shared-slot test for INotifyPropertyChanged.
        var sharedInpc = new SampleInpc();
        var otherInpc = new SampleInpc();
        dual.BindInpcPrimary(sharedInpc);
        dual.BindInpcSecondary(sharedInpc);
        RenderClean();
        dual.BindInpcSecondary(otherInpc);
        sharedInpc.Name = "still-observed";
        Assert.True(host.HasDirtyComponents);
        RenderClean();
        dual.BindInpcPrimary(null);
        sharedInpc.Name = "unobserved";
        Assert.False(host.HasDirtyComponents);

        // Unmount is terminal: attempting to remount an unmounted RaviaComponent throws InvalidOperationException.
        dual.BindPrimary(sharedVm);
        dual.BindInpcPrimary(sharedInpc);
        Assert.Equal(1, sharedVm.ObserverCount);
        host.Clear();
        Assert.Equal(0, sharedVm.ObserverCount);
        Assert.Throws<InvalidOperationException>(() => host.MountRoot(dual));

        // Direct Observe + Unobserve + >4-entry resize + throwing Subscribe/PropertyChanged retry recovery.
        var freshHost = new ComponentHost();
        var fresh = new DualSlotObserverComponent();
        rootId = freshHost.MountRoot(fresh);
        for (int i = 0; i < 5; i++)
        {
            var extraVm = new CounterViewModel();
            var extraInpc = new SampleInpc();
            fresh.DirectObserve(extraVm);
            fresh.DirectObserve(extraVm); // idempotent
            fresh.DirectObserveInpc(extraInpc);
            fresh.DirectObserveInpc(extraInpc); // idempotent
            if (i == 0)
            {
                fresh.DirectUnobserve(extraVm);
                fresh.DirectUnobserveInpc(extraInpc);
                Assert.Equal(0, extraVm.ObserverCount);
            }
        }

        var flakyObs = new FlakyObservable();
        Assert.Throws<InvalidOperationException>(() => fresh.DirectObserve(flakyObs));
        Assert.Equal(0, flakyObs.ObserverCount);
        fresh.DirectObserve(flakyObs); // retry succeeds after first Subscribe threw!
        Assert.Equal(1, flakyObs.ObserverCount);

        var flakyInpc = new FlakyInpc();
        Assert.Throws<InvalidOperationException>(() => fresh.DirectObserveInpc(flakyInpc));
        fresh.DirectObserveInpc(flakyInpc); // retry succeeds after first += threw!
        Assert.Equal(1, flakyInpc.SubscriberCount);
        freshHost.Clear();

        // Bounded slot reuse during nested notifications: an outer callback repeatedly notifies while
        // each nested callback subscribes a replacement observer and unsubscribes the previous one.
        // Per-slot subscription versions reuse vacated slots immediately without admitting replacements
        // into the active pass -> 500 cycles allocate 0 B after warm-up!
        var boundedVm = new CounterViewModel();
        int nestedFires = 0;
        IRaviaObserver? swapA = null;
        IRaviaObserver? swapB = null;
        swapA = new CrossObserver(() =>
        {
            nestedFires++;
            boundedVm.Subscribe(swapB!);
            boundedVm.Unsubscribe(swapA!);
        });
        swapB = new CrossObserver(() =>
        {
            nestedFires++;
            boundedVm.Subscribe(swapA!);
            boundedVm.Unsubscribe(swapB!);
        });

        long swapAllocBytes = -1;
        bool inOuter = false;
        boundedVm.Subscribe(new CrossObserver(() =>
        {
            if (inOuter)
            {
                return;
            }

            inOuter = true;
            try
            {
                // Warm up 1 replacement cycle (populates initial 4-slot backing array).
                boundedVm.Subscribe(swapA);
                boundedVm.SetValue(10);
                boundedVm.SetValue(11);

                long b0 = GC.GetAllocatedBytesForCurrentThread();
                for (int k = 12; k < 512; k++)
                {
                    boundedVm.SetValue(k);
                }

                swapAllocBytes = GC.GetAllocatedBytesForCurrentThread() - b0;
            }
            finally
            {
                inOuter = false;
            }
        }));
        boundedVm.SetValue(1);
        Assert.Equal(0L, swapAllocBytes);
        Assert.Equal(502, nestedFires);
        Assert.Equal(2, boundedVm.ObserverCount);
    }

    private sealed class FlakyObservable : IRaviaObservable
    {
        private bool _threwOnce;
        public int ObserverCount;

        public void Subscribe(IRaviaObserver observer)
        {
            if (!_threwOnce)
            {
                _threwOnce = true;
                throw new InvalidOperationException("Simulated subscribe failure.");
            }

            ObserverCount++;
        }

        public void Unsubscribe(IRaviaObserver observer)
        {
            if (ObserverCount > 0) ObserverCount--;
        }
    }

    private sealed class FlakyInpc : INotifyPropertyChanged
    {
        private bool _threwOnce;
        public int SubscriberCount;

        public event PropertyChangedEventHandler? PropertyChanged
        {
            add
            {
                if (!_threwOnce)
                {
                    _threwOnce = true;
                    throw new InvalidOperationException("Simulated INPC attach failure.");
                }

                SubscriberCount++;
            }
            remove => SubscriberCount--;
        }
    }

    private sealed class CrossObserver(Action callback) : IRaviaObserver
    {
        public void OnObservableChanged() => callback();
    }

    private sealed class DualSlotObserverComponent : RaviaComponent
    {
        private CounterViewModel? _primary;
        private CounterViewModel? _secondary;
        private SampleInpc? _inpcPrimary;
        private SampleInpc? _inpcSecondary;

        public void BindPrimary(CounterViewModel? vm) => Observe(ref _primary, vm);
        public void BindSecondary(CounterViewModel? vm) => Observe(ref _secondary, vm);
        public void BindInpcPrimary(SampleInpc? src) => ObservePropertyChanged(ref _inpcPrimary, src);
        public void BindInpcSecondary(SampleInpc? src) => ObservePropertyChanged(ref _inpcSecondary, src);
        public void DirectObserve(IRaviaObservable? vm) => Observe(vm);
        public void DirectUnobserve(IRaviaObservable? vm) => Unobserve(vm);
        public void DirectObserveInpc(INotifyPropertyChanged? src) => Observe(src);
        public void DirectUnobserveInpc(INotifyPropertyChanged? src) => Unobserve(src);

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style def = Style.Default;
            b.Box(in def, selfId.Value, 1u);
        }
    }
}
