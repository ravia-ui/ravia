using System.Text;
using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Rendering.Tests.Components;
using Xunit;

namespace Ravia.Rendering.Tests;

public sealed class SubtreeMemoizationTests
{
    [Fact]
    public void CleanChildSubtreeAndCodeBehindLifecycle_CopySliceRebaseAndDispatchHooksExactly()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(640, 320);

        var root = new MemoDashboardComponent();
        var scene = new ComponentScene<MemoDashboardComponent>(root);
        var metrics = ViewportMetrics.FromLogical(640f, 320f, 1f);
        var renderer = new HeadlessTestRenderer(gpu, headless);
        var controller = new FrameLoopController(scene, arena, renderer, metrics);

        // Frame 1: Initial mount renders root + clean children + code-behind child + multi-root + 0-root + nested grandchild.
        FrameStepResult f1 = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, f1.Kind);
        Assert.Equal(1u, f1.Stats.DrawCalls);
        Assert.False(controller.IsDirty);
        Assert.Equal(1, root.CleanMetricA!.RenderCalls);
        Assert.Equal(1, root.CleanMetricB!.RenderCalls);
        Assert.Equal(1, root.GrandchildLeaf!.RenderCalls);
        Assert.Equal(1, root.MultiRootChild!.RenderCalls);
        Assert.Equal(1, root.ZeroNodeChild!.RenderCalls);
        Assert.Equal(0L, scene.Host.MemoizedSubtreeHitCount);

        // Verify Blazor-style .razor.cs code-behind lifecycle order: parameters set BEFORE OnInitialized -> OnParametersSet!
        TestCodeBehind codeBehind = root.CodeBehindChild!;
        Assert.Equal("Initial Title", codeBehind.HeadingSeenInInit);
        Assert.Equal(1, codeBehind.InitializedCount);
        Assert.Equal(1, codeBehind.ParametersSetCount);
        Assert.Equal(["OnInitialized", "OnParametersSet"], codeBehind.LifecycleLog);
        Assert.Equal(0, codeBehind.UnmountCount);
        Assert.Equal(0, codeBehind.DisposeCount);

        // Frame 2: Mutate ONLY sibling dynamic banner (shrinking earlier nodes -> negative delta rebasing!).
        // Clean children (MetricA, MetricB, CodeBehind, MultiRoot, ZeroNode) MUST reuse previous arena slices with 0 Render calls!
        root.ShowBanner = false;
        root.TriggerDirty();
        Assert.True(controller.IsDirty);
        FrameStepResult f2 = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, f2.Kind);
        Assert.Equal(1u, f2.Stats.DrawCalls);
        Assert.False(controller.IsDirty);

        Assert.Equal(1, root.CleanMetricA.RenderCalls); // 0 additional renders!
        Assert.Equal(1, root.CleanMetricB.RenderCalls); // 0 additional renders!
        Assert.Equal(1, root.GrandchildLeaf.RenderCalls); // Descendant preserved across PruneUnvisitedChildren!
        Assert.Equal(1, root.MultiRootChild.RenderCalls);
        Assert.Equal(1, root.ZeroNodeChild.RenderCalls);
        Assert.Equal(1, codeBehind.InitializedCount);
        Assert.Equal(1, codeBehind.ParametersSetCount); // Skipped on clean/memoized frame!
        Assert.True(scene.Host.MemoizedSubtreeHitCount >= 5);

        // Verify UTF-8 text inside copied subtrees was rebased cleanly and is byte-identical.
        string allText = CollectAllText(arena);
        Assert.Contains("Metric-Alpha", allText);
        Assert.Contains("Nested-Leaf", allText);
        Assert.Contains("Multi-1", allText);
        Assert.Contains("Multi-2", allText);
        Assert.Contains("Initial Title", allText);

        // Frame 3: Local StateHasChanged on CodeBehind runs Render WITHOUT re-running OnParametersSet.
        codeBehind.BumpExternally();
        Assert.True(controller.IsDirty);
        _ = controller.StepIfDirty();
        Assert.Equal(1, codeBehind.InitializedCount);
        Assert.Equal(1, codeBehind.ParametersSetCount);
        Assert.Equal(1, root.CleanMetricA.RenderCalls); // Still memoized!
        Assert.Contains("Count=1", CollectAllText(arena));

        // Frame 4: Changing [Parameter] Heading re-runs OnParametersSet (not OnInitialized).
        root.CodeBehindHeading = "Updated Title";
        root.TriggerDirty();
        _ = controller.StepIfDirty();
        Assert.Equal(1, codeBehind.InitializedCount);
        Assert.Equal(2, codeBehind.ParametersSetCount);
        Assert.Contains("Updated Title", CollectAllText(arena));

        // Frame 5: Focus vanishing banner button, hide it, and verify ReconcileAfterRender clears focus WITHOUT re-dirtying!
        root.ShowBanner = true;
        root.TriggerDirty();
        _ = controller.StepIfDirty();
        scene.SetInteraction(new InteractionSnapshot(focusedComponentId: scene.RootId.Value, focusedStableKey: 777u));
        Assert.True(scene.Host.IsComponentDirty(scene.RootId));
        root.ShowBanner = false;
        _ = controller.StepIfDirty();
        Assert.Equal(0u, scene.Interaction.FocusedComponentId);
        Assert.False(controller.IsDirty); // ReconcileAfterRender must NOT cause a spurious double-render!

        // Frame 6: Mark CodeBehind dirty right BEFORE pruning it -> PruneUnvisitedChildren must clear stale
        // HasDirtyDescendant on ancestors AND invoke OnUnmount BEFORE IDisposable.Dispose!
        codeBehind.BumpExternally();
        Assert.True(scene.Host.IsComponentDirty(codeBehind.Id));
        root.ShowCodeBehind = false;
        root.TriggerDirty();
        _ = controller.StepIfDirty();
        Assert.Equal(1, codeBehind.UnmountCount);
        Assert.Equal(1, codeBehind.DisposeCount);
        Assert.Equal(["OnInitialized", "OnParametersSet", "OnParametersSet", "OnUnmount", "Dispose"], codeBehind.LifecycleLog);
        Assert.False(controller.IsDirty);

        // Frame 7: Subsequent root render must still memoize CleanMetricA/B cleanly (no stale HasDirtyDescendant)!
        int metricARendersBefore = root.CleanMetricA.RenderCalls;
        int metricBRendersBefore = root.CleanMetricB.RenderCalls;
        root.TriggerDirty();
        _ = controller.StepIfDirty();
        Assert.Equal(metricARendersBefore, root.CleanMetricA.RenderCalls);
        Assert.Equal(metricBRendersBefore, root.CleanMetricB.RenderCalls);
    }

    [Fact]
    public void MemoizedSubtreeWithM2aControls_RebasesOverlayAnchorAndControlSlots_AndCompiledRazorWorks()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(480, 320);

        var clipboard = new InMemoryClipboard();
        var root = new MemoM2aHostComponent { ShowTopBanner = true };
        var scene = new ComponentScene<MemoM2aHostComponent>(root);
        scene.AttachPlatformServices(gpu, clipboard);
        var renderer = new HeadlessTestRenderer(gpu, headless);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(480f, 320f, 1f));

        // Frame 1: Initial mount + Frame-1 bounded settle converges ScrollView/Virtualize metrics before present.
        _ = controller.StepIfDirty();
        int rendersAfterFrame1 = root.ControlsChild!.RenderCalls;
        Assert.InRange(rendersAfterFrame1, 1, 2);
        Assert.False(controller.IsDirty);
        Assert.True(arena.HasOverlays);

        // Frame 2: Hide sibling banner -> shifts all node indices negatively.
        // ControlsChild MUST memoize (0 additional Render calls), preserve HasOverlays,
        // and rebase OverlayAnchorIndex + ScrollSlot + TextInputSlot node indices cleanly!
        long memoHitsBefore = scene.Host.MemoizedSubtreeHitCount;
        root.ShowTopBanner = false;
        root.TriggerDirty();
        _ = controller.StepIfDirty();
        Assert.Equal(rendersAfterFrame1, root.ControlsChild.RenderCalls);
        Assert.True(scene.Host.MemoizedSubtreeHitCount > memoHitsBefore);
        Assert.True(arena.HasOverlays);

        // Verify rebased overlay anchor points to the rebased trigger button inside ControlsChild.
        uint childCompId = root.ControlsChild.Id.Value;
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, childCompId, 30u, out HitTestMatch anchorMatch));
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, childCompId, 31u, out HitTestMatch overlayMatch));
        Assert.Equal(anchorMatch.NodeIndex, arena.ActiveNodes[(int)overlayMatch.NodeIndex].OverlayAnchorIndex);

        // Verify rebased TextInput slot still tracks container & accepts typing cleanly!
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, childCompId, 20u, out HitTestMatch tiMatch));
        LayoutBox tiBox = arena.ActiveLayoutBoxes[(int)tiMatch.NodeIndex];
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, tiBox.X + 8f, tiBox.Y + 8f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, tiBox.X + 8f, tiBox.Y + 8f, PointerButton.Primary));
        Assert.True(controller.HandleTextInput("ok"u8));
        Assert.Equal("ok", scene.Host.TextInputStates.GetTextString(childCompId, 20u));

        // Verify compiled TestM2aControls.razor component renders and handles TextInput + Popover + Virtualize end-to-end.
        var compiled = new TestM2aControls();
        var compiledScene = new ComponentScene<TestM2aControls>(compiled);
        compiledScene.AttachPlatformServices(gpu, clipboard);
        var compiledController = new FrameLoopController(compiledScene, arena, renderer, ViewportMetrics.FromLogical(480f, 320f, 1f));
        FrameStepResult cf1 = compiledController.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, cf1.Kind);
        Assert.Equal(1u, cf1.Stats.DrawCalls);
        Assert.False(compiledController.IsDirty);
        // Verify root Col fills viewport and flex-1 ScrollView gets > 200px height with visible virtualized rows.
        LayoutBox rootBox = arena.ActiveLayoutBoxes[(int)arena.RootNodeIndex];
        Assert.Equal(480f, rootBox.Width, precision: 1);
        Assert.Equal(320f, rootBox.Height, precision: 1);
        bool foundSizedScroll = false;
        for (int i = 0; i < arena.ActiveNodes.Length; i++)
        {
            if ((arena.ActiveNodes[i].InteractionFlags & InteractionFlags.Scrollable) != 0)
            {
                LayoutBox sb = arena.ActiveLayoutBoxes[i];
                Assert.True(sb.Width > 400f, $"Expected full-width ScrollView, got {sb.Width}");
                Assert.True(sb.Height > 200f, $"Expected expanded flex-1 ScrollView, got {sb.Height}");
                foundSizedScroll = true;
            }
        }

        Assert.True(foundSizedScroll);
    }

    private sealed class MemoM2aHostComponent : RaviaComponent
    {
        public bool ShowTopBanner { get; set; } = true;
        public MemoM2aChildComponent? ControlsChild { get; private set; }
        public void TriggerDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default with { Width = Dimension.Px(480f), Height = Dimension.Px(320f), GapRow = 8f }, selfId.Value, 1u);
            if (ShowTopBanner)
            {
                b.OpenRow(Style.Default with { Height = Dimension.Px(32f) }, selfId.Value, 2u);
                b.Text(Style.Default, "Top Banner"u8, selfId.Value, 3u);
                b.CloseRow();
            }

            if (!b.TryGetChild(selfId, 1u, 1u, out MemoM2aChildComponent? child, out ComponentId childId))
            {
                child = new MemoM2aChildComponent();
                childId = b.MountChild(selfId, 1u, 1u, child);
            }

            ControlsChild = child;
            b.RenderChild(child, childId, paramsChanged: false);
            b.CloseCol();
        }
    }

    private sealed class MemoM2aChildComponent : RaviaComponent
    {
        public int RenderCalls { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCalls++;
            b.OpenCol(Style.Default with { Width = Dimension.Percent(100f), FlexGrow = 1f, GapRow = 6f }, selfId.Value, 1u);

            b.TextInput(
                Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(30f), Padding = Edges.All(4f) },
                value: null,
                hasControlledValue: false,
                placeholderUtf8: "Memo input"u8,
                isPassword: false,
                isReadOnly: false,
                componentId: selfId.Value,
                stableKey: 20u);

            b.OpenButton(FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Px(100f), Height = Dimension.Px(28f) }, selfId.Value, 30u);
            b.Text(Style.Default, "Anchor"u8, selfId.Value, 32u);
            b.OpenOverlay(
                Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(40f), Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated) },
                OverlayPlacement.BottomStart,
                offsetPx: 4,
                dismissOnOutsideClick: true,
                trapFocus: false,
                occludesPointer: true,
                componentId: selfId.Value,
                stableKey: 31u);
            b.Text(Style.Default, "Anchored"u8, selfId.Value, 33u);
            b.CloseOverlay();
            b.CloseButton();

            b.OpenScrollView(Style.Default with { Width = Dimension.Px(240f), Height = Dimension.Px(100f) }, ScrollDirection.Vertical, true, selfId.Value, 40u);
            VirtualizeWindow vw = b.BeginVirtualize(selfId.Value, 41u, 20, 32f, 2);
            for (int i = vw.StartIndex; i < vw.EndIndex; i++)
            {
                b.BeginVirtualizeItem(vw.SlotIndex, i);
                b.Box(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(32f) }, selfId.Value, 100u + (uint)i);
                b.EndVirtualizeItem();
            }

            b.EndVirtualize(in vw);
            b.CloseScrollView();

            b.CloseCol();
        }
    }

    private static string CollectAllText(FrameArena arena)
    {
        var sb = new StringBuilder();
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Kind == ElementKind.Text)
            {
                sb.Append(Encoding.UTF8.GetString(arena.GetNodeUtf8Text(in nodes[i])));
                sb.Append('|');
            }
        }

        return sb.ToString();
    }

    private sealed class HeadlessTestRenderer : IFrameRenderer
    {
        private readonly RaviaGpuContext _gpu;
        private readonly RaviaHeadlessRenderer _headless;
        private ThemePalette _palette = ThemePalettes.Dark;

        public HeadlessTestRenderer(RaviaGpuContext gpu, RaviaHeadlessRenderer headless)
        {
            _gpu = gpu;
            _headless = headless;
        }

        public void Resize(uint physicalWidth, uint physicalHeight) { _ = physicalWidth; _ = physicalHeight; }
        public void SetTheme(in ThemePalette palette) => _palette = palette;
        public bool ComputeLayoutOnly(FrameArena arena) => _gpu.TryComputeLayout(arena) == RaviaStatus.Ok;
        public RaviaRenderStats RenderFrame(FrameArena arena) => _headless.RenderFrame(_gpu, arena, in _palette);
        public RaviaRenderStats RedrawCached() => _headless.SetThemeAndRedraw(in _palette);
    }

    private sealed class MemoDashboardComponent : RaviaComponent
    {
        public bool ShowBanner { get; set; } = true;
        public bool ShowCodeBehind { get; set; } = true;
        public string CodeBehindHeading { get; set; } = "Initial Title";

        public CountingMetricComponent? CleanMetricA { get; private set; }
        public CountingMetricComponent? CleanMetricB { get; private set; }
        public NestedLeafComponent? GrandchildLeaf => CleanMetricB?.Leaf;
        public MultiRootComponent? MultiRootChild { get; private set; }
        public ZeroNodeComponent? ZeroNodeChild { get; private set; }
        public TestCodeBehind? CodeBehindChild { get; private set; }

        public void TriggerDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f), GapRow = 8f }, selfId.Value, 1u);

            if (ShowBanner)
            {
                b.OpenButton(FrameBuilder.ButtonDefaultStyle, selfId.Value, 777u);
                b.Text(Style.Default, "Dynamic Banner"u8, selfId.Value, 778u);
                b.CloseButton();
            }

            if (!b.TryGetChild(selfId, 1u, 1u, out CountingMetricComponent? mA, out ComponentId mAId))
            {
                mA = new CountingMetricComponent("Metric-Alpha", withNestedLeaf: false);
                mAId = b.MountChild(selfId, 1u, 1u, mA);
            }

            CleanMetricA = mA;
            b.RenderChild(mA, mAId, paramsChanged: false);

            if (!b.TryGetChild(selfId, 1u, 2u, out CountingMetricComponent? mB, out ComponentId mBId))
            {
                mB = new CountingMetricComponent("Metric-Beta", withNestedLeaf: true);
                mBId = b.MountChild(selfId, 1u, 2u, mB);
            }

            CleanMetricB = mB;
            b.RenderChild(mB, mBId, paramsChanged: false);

            if (!b.TryGetChild(selfId, 2u, 0u, out MultiRootComponent? multi, out ComponentId multiId))
            {
                multi = new MultiRootComponent();
                multiId = b.MountChild(selfId, 2u, 0u, multi);
            }

            MultiRootChild = multi;
            b.RenderChild(multi, multiId, paramsChanged: false);

            if (!b.TryGetChild(selfId, 3u, 0u, out ZeroNodeComponent? zero, out ComponentId zeroId))
            {
                zero = new ZeroNodeComponent();
                zeroId = b.MountChild(selfId, 3u, 0u, zero);
            }

            ZeroNodeChild = zero;
            b.RenderChild(zero, zeroId, paramsChanged: false);

            if (ShowCodeBehind)
            {
                if (!b.TryGetChild(selfId, 4u, 0u, out TestCodeBehind? cb, out ComponentId cbId))
                {
                    cb = new TestCodeBehind { CallStateHasChangedInInit = true };
                    cbId = b.MountChild(selfId, 4u, 0u, cb);
                }

                bool headingChanged = RaviaParameterComparer.HasChanged(cb.Heading, CodeBehindHeading);
                if (headingChanged)
                {
                    cb.Heading = CodeBehindHeading;
                }

                CodeBehindChild = cb;
                b.RenderChild(cb, cbId, headingChanged);
            }

            b.CloseCol();
        }
    }

    private sealed class CountingMetricComponent : RaviaComponent
    {
        private readonly string _label;
        private readonly bool _withNestedLeaf;

        public CountingMetricComponent(string label, bool withNestedLeaf)
        {
            _label = label;
            _withNestedLeaf = withNestedLeaf;
        }

        public int RenderCalls { get; private set; }
        public NestedLeafComponent? Leaf { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCalls++;
            b.OpenCol(Style.Default with { Padding = Edges.All(4f) }, selfId.Value, 1u);
            b.Text(Style.Default, $"{_label}", selfId.Value, 2u);
            b.Text(Style.Default, ""u8, selfId.Value, 3u); // Empty text node edge case!
            if (_withNestedLeaf)
            {
                if (!b.TryGetChild(selfId, 1u, 0u, out NestedLeafComponent? leaf, out ComponentId leafId))
                {
                    leaf = new NestedLeafComponent();
                    leafId = b.MountChild(selfId, 1u, 0u, leaf);
                }

                Leaf = leaf;
                b.RenderChild(leaf, leafId, paramsChanged: false);
            }

            b.CloseCol();
        }
    }

    private sealed class NestedLeafComponent : RaviaComponent
    {
        public int RenderCalls { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCalls++;
            b.Text(Style.Default, "Nested-Leaf"u8, selfId.Value, 1u);
        }
    }

    private sealed class MultiRootComponent : RaviaComponent
    {
        public int RenderCalls { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCalls++;
            b.Text(Style.Default, "Multi-1"u8, selfId.Value, 1u);
            b.Text(Style.Default, "Multi-2"u8, selfId.Value, 2u);
        }
    }

    private sealed class ZeroNodeComponent : RaviaComponent
    {
        public int RenderCalls { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCalls++;
            _ = b;
        }
    }
}
