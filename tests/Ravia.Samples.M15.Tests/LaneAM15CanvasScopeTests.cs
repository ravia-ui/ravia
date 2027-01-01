using Ravia.Gpu;
using Ravia.Host;
using Ravia.Samples.M15.LaneA;
using Xunit;

namespace Ravia.Samples.M15.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneAM15CanvasScopeTests
{
    private sealed class DualFlexAndFixedCanvasComponent : RaviaComponent
    {
        public float FlexWidth { get; private set; }
        public float FlexHeight { get; private set; }
        public float FixedWidth { get; private set; }
        public float FixedHeight { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            Style row = Style.Default with
            {
                Direction = FlexDirection.Row,
                Width = Dimension.Px(500f),
                Height = Dimension.Px(140f),
                GapColumn = 20f,
                Padding = Edges.All(10f),
            };
            _ = b.OpenRow(in row, b.OwnerId.Value, 10u);
            try
            {
                Style flexStyle = Style.Default with { FlexGrow = 1f, Height = Dimension.Px(110f) };
                var c1 = b.Canvas(in flexStyle, InteractionMode.None, key: 1u);
                try
                {
                    FlexWidth = c1.Width;
                    FlexHeight = c1.Height;
                    if (c1.IsOpen && c1.Width > 0f && c1.Height > 0f)
                    {
                        c1.FillRect(0f, 0f, c1.Width, c1.Height, ColorToken.FromRgba(14, 165, 233, 255));
                    }
                }
                finally
                {
                    c1.Dispose();
                }

                Style fixedStyle = Style.Default with { Width = Dimension.Px(140f), Height = Dimension.Px(64f), FlexShrink = 0f };
                var c2 = b.Canvas(in fixedStyle, InteractionMode.Click, key: 2u);
                try
                {
                    FixedWidth = c2.Width;
                    FixedHeight = c2.Height;
                    if (c2.IsOpen && c2.Width > 0f && c2.Height > 0f)
                    {
                        c2.FillRect(0f, 0f, c2.Width, c2.Height, ColorToken.FromRgba(34, 197, 94, 255));
                    }
                }
                finally
                {
                    c2.Dispose();
                }
            }
            finally
            {
                b.CloseRow();
            }
        }
    }

    private sealed class OffsetMarkerHost : RaviaComponent
    {
        public LaneACanvasMarkerControl Control { get; } = new();
        public ComponentId ControlId { get; private set; }
        public bool SuppressInteraction { get; set; }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Row,
                Width = Dimension.Px(640f),
                Height = Dimension.Px(360f),
                Padding = new Edges(24f, 24f, 24f, 64f),
            };
            _ = b.OpenRow(in root, b.OwnerId.Value, 100u);
            try
            {
                if (!b.TryGetChild(selfId, 1u, 1u, out LaneACanvasMarkerControl? child, out ComponentId childId))
                {
                    child = Control;
                    childId = b.MountChild(selfId, 1u, 1u, child);
                }

                ControlId = childId;
                if (SuppressInteraction)
                {
                    using var suppressed = b.PushSuppressInteraction();
                    b.RenderChild(child, childId, paramsChanged: false, forceRender: true);
                }
                else
                {
                    b.RenderChild(child, childId, paramsChanged: false, forceRender: true);
                }
            }
            finally
            {
                b.CloseRow();
            }
        }
    }

    private sealed class RealLayoutMockRenderer(RaviaGpuContext ctx) : IFrameRenderer
    {
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }
        public RaviaRenderStats RedrawCached() => default;

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            ctx.ComputeLayout(arena);
            return new RaviaRenderStats(1u, arena.NodeCount, 0u, 0u);
        }

        public bool ComputeLayoutOnly(FrameArena arena)
        {
            ctx.ComputeLayout(arena);
            return true;
        }
    }

    private sealed class FragmentSlotHost : RaviaComponent
    {
        public RenderFragment Body { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Style.Default, b.OwnerId.Value, 1u);
            try
            {
                Body.Invoke(ref b);
            }
            finally
            {
                b.CloseCol();
            }
        }
    }

    private sealed class FragmentCanvasParent : RaviaComponent
    {
        public const uint FragmentScopeKey = 42u;
        public const uint LocalCanvasKey = 3u;
        public FragmentSlotHost SlotHost { get; } = new();
        public ComponentId SlotHostId { get; private set; }
        public uint ObservedStableKeyInScope { get; private set; }
        public uint ObservedStableKeyAfterDispose { get; private set; }
        public uint ObservedNodeIndexAfterDispose { get; private set; } = ElementNode.NoneIndex;
        public int ClickCount { get; private set; }
        public uint LastClickedStableKey { get; private set; }

        private static readonly RenderFragmentDelegate BodyThunk = RenderFragmentCanvas;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default, b.OwnerId.Value, 1u);
            try
            {
                if (!b.TryGetChild(selfId, 1u, 1u, out FragmentSlotHost? hostChild, out ComponentId hostChildId))
                {
                    hostChild = SlotHost;
                    hostChildId = b.MountChild(selfId, 1u, 1u, hostChild);
                }

                SlotHostId = hostChildId;
                hostChild.Body = new RenderFragment(this, selfId, BodyThunk, FragmentScopeKey);
                b.RenderChild(hostChild, hostChildId, paramsChanged: false, forceRender: true);
            }
            finally
            {
                b.CloseCol();
            }
        }

        private static void RenderFragmentCanvas(object ownerObj, scoped ref FrameBuilder fb, ComponentId authorId, uint scopeKey)
        {
            _ = authorId;
            _ = scopeKey;
            var parent = (FragmentCanvasParent)ownerObj;
            Style s = Style.Default with { Width = Dimension.Px(180f), Height = Dimension.Px(64f) };
            var c = fb.Canvas(in s, InteractionMode.Click, key: LocalCanvasKey);
            try
            {
                parent.ObservedStableKeyInScope = c.StableKey;
                c.FillRect(0f, 0f, c.Width, c.Height, ColorToken.FromRgba(99, 102, 241, 255));
            }
            finally
            {
                c.Dispose();
            }

            // NodeIndex and StableKey remain readable post-Dispose for public metadata attachment.
            parent.ObservedNodeIndexAfterDispose = c.NodeIndex;
            parent.ObservedStableKeyAfterDispose = c.StableKey;
            if (c.NodeIndex != ElementNode.NoneIndex)
            {
                _ = fb.TryAttachCursorStyle(c.NodeIndex, CursorStyle.Pointer);
                fb.SetAccessibilityRole(c.NodeIndex, fb.OwnerId.Value, c.StableKey, AccessibilityRole.Button);
                fb.SetAccessibilityLabel(c.NodeIndex, fb.OwnerId.Value, c.StableKey, "Fragment Canvas");
                fb.SetTestId(c.NodeIndex, fb.OwnerId.Value, c.StableKey, "frag-canvas-test");
            }
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind == UiEventKind.Click && e.StableKey == ObservedStableKeyAfterDispose)
            {
                ClickCount++;
                LastClickedStableKey = e.StableKey;
                StateHasChanged();
            }
        }
    }

    // A8b-MF2: Independent dual canvas settlement, duplicate passive key detection, offset Drag/Cancel/Escape/Keyboard,
    // cursor & Slider a11y via public APIs, and fragment-scoped CanvasScope.StableKey.
    [Fact]
    public void A8b_MF2_DualMeasuredCanvases_DuplicatePassiveDetection_OffsetDragCancelEscapeKeyboard_A11y_And_FragmentScopedCanvas()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();

        // 1. Two independently measured canvases (flex + fixed) settle to distinct sizes without aliasing.
        {
            var host = new ComponentHost();
            var dual = new DualFlexAndFixedCanvasComponent();
            ComponentId id = host.MountRoot(dual);
            InteractionSnapshot empty = default;

            host.BeginRenderFrame();
            FrameBuilder f1 = arena.BeginFrame(500f, 140f, 1f, in empty, host);
            host.RenderRoot(ref f1, id);
            Assert.Equal(0f, dual.FlexWidth);
            Assert.Equal(140f, dual.FixedWidth);

            ctx.ComputeLayout(arena);
            Assert.True(host.SyncLayoutSettleWaiters(arena));

            host.BeginRenderFrame();
            FrameBuilder f2 = arena.BeginFrame(500f, 140f, 1f, in empty, host);
            host.RenderRoot(ref f2, id);
            // 500 - 20 (padding) - 20 (gap) - 140 (fixed) = 320px flex width!
            Assert.InRange(dual.FlexWidth, 319.5f, 320.5f);
            Assert.InRange(dual.FlexHeight, 109.5f, 110.5f);
            Assert.InRange(dual.FixedWidth, 139.5f, 140.5f);
            Assert.InRange(dual.FixedHeight, 63.5f, 64.5f);
        }

        // 2. Two identically keyed passive (None) canvases under one owner are caught by TryFindDuplicateTarget.
        {
            var host = new ComponentHost();
            ComponentId owner = new(1, 1);
            InteractionSnapshot empty = default;
            FrameBuilder b = arena.BeginFrame(400f, 200f, 1f, in empty, host);
            _ = b.OpenRow(Style.Default);
            using (b.EnterOwnerScope(owner))
            {
                Style s = Style.Default with { Width = Dimension.Px(80f), Height = Dimension.Px(40f) };
                uint firstIdx;
                var c1 = b.Canvas(in s, InteractionMode.None, key: 7u);
                try
                {
                    firstIdx = c1.NodeIndex;
                }
                finally
                {
                    c1.Dispose();
                }

                uint secondIdx;
                var c2 = b.Canvas(in s, InteractionMode.None, key: 7u);
                try
                {
                    secondIdx = c2.NodeIndex;
                }
                finally
                {
                    c2.Dispose();
                }

                Assert.True(b.TryFindDuplicateTarget(out DuplicateTargetDiagnostic dup));
                Assert.Equal(owner, dup.OwnerId);
                Assert.Equal(7u, dup.StableKey);
                Assert.Equal(firstIdx, dup.FirstNodeIndex);
                Assert.Equal(secondIdx, dup.DuplicateNodeIndex);
                Assert.Equal(ElementKind.Canvas, dup.FirstKind);
                Assert.Equal(ElementKind.Canvas, dup.DuplicateKind);
            }

            b.CloseRow();
        }

        // 3. Offset (box.X > 0) LaneACanvasMarkerControl: drag, clamp, cancel, Escape (ignoring later moves until PointerUp),
        //    Left/Right keyboard steps, Grab/Grabbing cursor, Slider a11y + TestId, and distinct-size Click canvas.
        {
            var host = new ComponentHost();
            var offsetRoot = new OffsetMarkerHost();
            ComponentId rootId = host.MountRoot(offsetRoot);
            InteractionSnapshot empty = default;

            void RenderAndSettle()
            {
                host.BeginRenderFrame();
                FrameBuilder b = arena.BeginFrame(640f, 360f, 1f, in empty, host);
                host.RenderRoot(ref b, rootId);
                host.PruneUnvisitedChildren();
                ctx.ComputeLayout(arena);
                _ = host.SyncLayoutSettleWaiters(arena);
            }

            RenderAndSettle();
            RenderAndSettle();

            LaneACanvasMarkerControl ctrl = offsetRoot.Control;
            ComponentId ctrlId = offsetRoot.ControlId;
            Assert.Equal(340f, ctrl.LastMarkerWidth);
            Assert.Equal(74f, ctrl.LastMarkerHeight);
            Assert.Equal(308f, ctrl.LastTelemetryWidth);
            Assert.Equal(92f, ctrl.LastTelemetryHeight);

            Assert.True(host.TryGetSettledLayoutBox(ctrlId, out LayoutBox markerBox, LaneACanvasMarkerControl.MarkerCanvasKey));
            Assert.True(markerBox.X >= 64f, $"Expected offset markerBox.X >= 64, got {markerBox.X}");
            Assert.Equal(340f, markerBox.Width);

            // Verify idle cursor (Grab), Slider a11y metadata, value "50%", and TestId.
            ushort idleExtIdx = arena.ActiveNodeExtIndices[(int)ctrl.LastMarkerNodeIndex];
            Assert.NotEqual((ushort)0, idleExtIdx);
            Assert.Equal(CursorStyle.Grab, arena.ActiveNodeExts[idleExtIdx - 1].CursorStyle);

            AccessibilityTree idleTree = AccessibilityTreeBuilder.Build(arena, host, in empty);
            AccessibilityNode markerA11y = Assert.Single(
                idleTree.Nodes.ToArray(),
                n => n.ComponentId == ctrlId.Value && n.StableKey == LaneACanvasMarkerControl.MarkerCanvasKey);
            Assert.Equal(AccessibilityRole.Slider, markerA11y.Role);
            Assert.Equal("Lane A Marker", markerA11y.Label);
            Assert.Equal("50%", markerA11y.Value);
            Assert.True(host.AccessibilityMetadata.TryGetTestIdForNode(ctrl.LastMarkerNodeIndex, out string? markerTestId));
            Assert.Equal("lane-a-marker-canvas", markerTestId);

            // PointerDown at 75% of track inside offset box.
            float xAt75 = markerBox.X + 12f + ((markerBox.Width - 24f) * 0.75f);
            var down = new UiEvent(UiEventKind.PointerDown, stableKey: LaneACanvasMarkerControl.MarkerCanvasKey, pointerX: xAt75, pointerY: markerBox.Y + 30f);
            Assert.True(host.DispatchEvent(ctrlId, ElementNode.SimpleEventSlot, in down));
            Assert.True(ctrl.IsDragging);
            Assert.InRange(ctrl.Fraction, 0.74f, 0.76f);

            // Re-render while dragging: cursor switches to Grabbing and a11y value updates to 75%.
            RenderAndSettle();
            ushort dragExtIdx = arena.ActiveNodeExtIndices[(int)ctrl.LastMarkerNodeIndex];
            Assert.Equal(CursorStyle.Grabbing, arena.ActiveNodeExts[dragExtIdx - 1].CursorStyle);
            AccessibilityTree dragTree = AccessibilityTreeBuilder.Build(arena, host, in empty);
            Assert.Equal(
                "75%",
                Assert.Single(
                    dragTree.Nodes.ToArray(),
                    n => n.ComponentId == ctrlId.Value && n.StableKey == LaneACanvasMarkerControl.MarkerCanvasKey).Value);

            // Clamping past right edge and left edge, then PointerUp commits 0.25.
            var moveFarRight = new UiEvent(UiEventKind.PointerMove, stableKey: LaneACanvasMarkerControl.MarkerCanvasKey, pointerX: markerBox.X + markerBox.Width + 200f, pointerY: markerBox.Y + 30f);
            Assert.True(host.DispatchEvent(ctrlId, ElementNode.SimpleEventSlot, in moveFarRight));
            Assert.Equal(1.0f, ctrl.Fraction);

            var moveFarLeft = new UiEvent(UiEventKind.PointerMove, stableKey: LaneACanvasMarkerControl.MarkerCanvasKey, pointerX: markerBox.X - 100f, pointerY: markerBox.Y + 30f);
            Assert.True(host.DispatchEvent(ctrlId, ElementNode.SimpleEventSlot, in moveFarLeft));
            Assert.Equal(0.0f, ctrl.Fraction);

            float xAt25 = markerBox.X + 12f + ((markerBox.Width - 24f) * 0.25f);
            var upAt25 = new UiEvent(UiEventKind.PointerUp, stableKey: LaneACanvasMarkerControl.MarkerCanvasKey, pointerX: xAt25, pointerY: markerBox.Y + 30f);
            Assert.True(host.DispatchEvent(ctrlId, ElementNode.SimpleEventSlot, in upAt25));
            Assert.False(ctrl.IsDragging);
            Assert.InRange(ctrl.Fraction, 0.24f, 0.26f);

            // PointerCancel restores start fraction (0.25) and ignores subsequent moves.
            float xAt90 = markerBox.X + 12f + ((markerBox.Width - 24f) * 0.90f);
            var down2 = new UiEvent(UiEventKind.PointerDown, stableKey: LaneACanvasMarkerControl.MarkerCanvasKey, pointerX: xAt90, pointerY: markerBox.Y + 30f);
            Assert.True(host.DispatchEvent(ctrlId, ElementNode.SimpleEventSlot, in down2));
            Assert.True(ctrl.IsDragging);
            Assert.InRange(ctrl.Fraction, 0.89f, 0.91f);

            var cancel = new UiEvent(UiEventKind.PointerCancel, stableKey: LaneACanvasMarkerControl.MarkerCanvasKey);
            Assert.True(host.DispatchEvent(ctrlId, ElementNode.SimpleEventSlot, in cancel));
            Assert.False(ctrl.IsDragging);
            Assert.InRange(ctrl.Fraction, 0.24f, 0.26f);

            Assert.True(host.DispatchEvent(ctrlId, ElementNode.SimpleEventSlot, in moveFarRight));
            Assert.InRange(ctrl.Fraction, 0.24f, 0.26f);

            // Escape during drag restores start fraction (0.25), clears IsDragging, and ignores subsequent PointerMove + PointerUp.
            Assert.True(host.DispatchEvent(ctrlId, ElementNode.SimpleEventSlot, in down2));
            Assert.True(ctrl.IsDragging);
            var esc = new UiEvent(UiEventKind.KeyDown, stableKey: LaneACanvasMarkerControl.MarkerCanvasKey, keyCode: (ushort)KeyCode.Escape);
            Assert.True(host.DispatchEvent(ctrlId, ElementNode.SimpleEventSlot, in esc));
            Assert.False(ctrl.IsDragging);
            Assert.InRange(ctrl.Fraction, 0.24f, 0.26f);

            Assert.True(host.DispatchEvent(ctrlId, ElementNode.SimpleEventSlot, in moveFarRight));
            Assert.InRange(ctrl.Fraction, 0.24f, 0.26f);
            var lateUp = new UiEvent(UiEventKind.PointerUp, stableKey: LaneACanvasMarkerControl.MarkerCanvasKey, pointerX: xAt90, pointerY: markerBox.Y + 30f);
            Assert.True(host.DispatchEvent(ctrlId, ElementNode.SimpleEventSlot, in lateUp));
            Assert.InRange(ctrl.Fraction, 0.24f, 0.26f);

            // Left / Right keyboard steps work and clamp cleanly.
            var keyRight = new UiEvent(UiEventKind.KeyDown, stableKey: LaneACanvasMarkerControl.MarkerCanvasKey, keyCode: (ushort)KeyCode.Right);
            var keyLeft = new UiEvent(UiEventKind.KeyDown, stableKey: LaneACanvasMarkerControl.MarkerCanvasKey, keyCode: (ushort)KeyCode.Left);
            Assert.True(host.DispatchEvent(ctrlId, ElementNode.SimpleEventSlot, in keyRight));
            Assert.InRange(ctrl.Fraction, 0.29f, 0.31f);
            Assert.True(host.DispatchEvent(ctrlId, ElementNode.SimpleEventSlot, in keyLeft));
            Assert.InRange(ctrl.Fraction, 0.24f, 0.26f);

            // Distinct-size Click canvas receives clicks independently.
            var clickTelemetry = new UiEvent(UiEventKind.Click, stableKey: LaneACanvasMarkerControl.TelemetryCanvasKey);
            Assert.True(host.DispatchEvent(ctrlId, ElementNode.SimpleEventSlot, in clickTelemetry));
            Assert.Equal(1, ctrl.TelemetryClicks);
        }

        // 4. Fragment-scoped CanvasScope exposes c.StableKey == node.StableKey matching a11y & event routing.
        {
            var host = new ComponentHost();
            var parent = new FragmentCanvasParent();
            ComponentId parentId = host.MountRoot(parent);
            InteractionSnapshot empty = default;

            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(400f, 200f, 1f, in empty, host);
            host.RenderRoot(ref b, parentId);
            host.PruneUnvisitedChildren();

            uint expectedKey = RaviaKeys.Combine(FragmentCanvasParent.FragmentScopeKey, FragmentCanvasParent.LocalCanvasKey);
            Assert.Equal(expectedKey, parent.ObservedStableKeyInScope);
            Assert.Equal(expectedKey, parent.ObservedStableKeyAfterDispose);
            Assert.NotEqual(ElementNode.NoneIndex, parent.ObservedNodeIndexAfterDispose);

            ElementNode canvasNode = arena.ActiveNodes[(int)parent.ObservedNodeIndexAfterDispose];
            Assert.Equal(ElementKind.Canvas, canvasNode.Kind);
            Assert.Equal(parentId.Value, canvasNode.ComponentId);
            Assert.Equal(expectedKey, canvasNode.StableKey);

            AccessibilityTree tree = AccessibilityTreeBuilder.Build(arena, host, in empty);
            AccessibilityNode fragA11y = Assert.Single(
                tree.Nodes.ToArray(),
                n => n.ComponentId == parentId.Value && n.StableKey == expectedKey);
            Assert.Equal(AccessibilityRole.Button, fragA11y.Role);
            Assert.Equal("Fragment Canvas", fragA11y.Label);
            Assert.True(host.AccessibilityMetadata.TryGetTestIdForNode(parent.ObservedNodeIndexAfterDispose, out string? fragTestId));
            Assert.Equal("frag-canvas-test", fragTestId);

            var fragClick = new UiEvent(UiEventKind.Click, stableKey: canvasNode.StableKey);
            Assert.True(host.DispatchEvent(parentId, canvasNode.EventSlotId, in fragClick));
            Assert.Equal(1, parent.ClickCount);
            Assert.Equal(expectedKey, parent.LastClickedStableKey);
        }
    }

    [Fact]
    public void A8b_ShowcasePage_Fits960x620_WithoutClipping_OnCpuAndGpu()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var page = new LaneAShowcasePage();
        ComponentId pageId = host.MountRoot(page);
        InteractionSnapshot empty = default;

        host.BeginRenderFrame();
        FrameBuilder b = arena.BeginFrame(960f, 620f, 1f, in empty, host);
        host.RenderRoot(ref b, pageId);
        host.PruneUnvisitedChildren();
        ctx.ComputeLayout(arena);

        Assert.True(page.LastCanvasControlId.IsValid);
        Assert.False(b.Truncated);
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        Assert.True(boxes.Length > 0);
        for (int i = 0; i < boxes.Length; i++)
        {
            LayoutBox box = boxes[i];
            Assert.True(box.X >= -0.5f, $"Node {i} negative X: {box.X}");
            Assert.True(box.Y >= -0.5f, $"Node {i} negative Y: {box.Y}");
            Assert.True(box.X + box.Width <= 960.5f, $"Node {i} overflowed X: {box.X} + {box.Width}");
            Assert.True(box.Y + box.Height <= 620.5f, $"Node {i} overflowed Y: {box.Y} + {box.Height}");
        }

        using var cpuOff = RaviaOffscreenRenderer.CreateStandalone(new OffscreenRenderOptions(
            width: 960u,
            height: 620u,
            dpiScale: 1f,
            theme: ThemePalettes.Dark,
            rendererMode: RaviaRendererMode.SoftwareOnly));
        using var gpuOff = RaviaOffscreenRenderer.CreateStandalone(new OffscreenRenderOptions(
            width: 960u,
            height: 620u,
            dpiScale: 1f,
            theme: ThemePalettes.Dark,
            rendererMode: RaviaRendererMode.HardwareOnly));
        byte[] cpuRgba = new byte[cpuOff.RequiredRgba8ByteLength];
        byte[] gpuRgba = new byte[gpuOff.RequiredRgba8ByteLength];
        RaviaRenderStats cpuStats = cpuOff.RenderComponentToRgba8(new LaneAShowcasePage(), cpuRgba);
        RaviaRenderStats gpuStats = gpuOff.RenderComponentToRgba8(new LaneAShowcasePage(), gpuRgba);
        Assert.True(cpuStats.InstanceCount > 0u);
        Assert.True(gpuStats.InstanceCount > 0u);
        AssertWithinSw3Tolerance(gpuRgba, cpuRgba, maxDifferingPercent: 2.5, label: "LaneAShowcasePage 960x620");
    }

    // A8b-MF8: Warmed steady-state render + drag/keyboard dispatch + CanvasScope vector drawing + RemainingBudget == 0 B GC.
    [Fact]
    public void A8b_MF8_SteadyState_RenderDragKeyboardAndVectorDrawing_ZeroManagedGcAllocations()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var offsetRoot = new OffsetMarkerHost();
        ComponentId rootId = host.MountRoot(offsetRoot);
        InteractionSnapshot empty = default;

        void RunIteration(float pointerX)
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(640f, 360f, 1f, in empty, host);
            host.RenderRoot(ref b, rootId);
            host.PruneUnvisitedChildren();
            ctx.ComputeLayout(arena);
            _ = host.SyncLayoutSettleWaiters(arena);

            ComponentId ctrlId = offsetRoot.ControlId;
            var down = new UiEvent(UiEventKind.PointerDown, stableKey: LaneACanvasMarkerControl.MarkerCanvasKey, pointerX: pointerX, pointerY: 60f);
            var move = new UiEvent(UiEventKind.PointerMove, stableKey: LaneACanvasMarkerControl.MarkerCanvasKey, pointerX: pointerX + 24f, pointerY: 60f);
            var up = new UiEvent(UiEventKind.PointerUp, stableKey: LaneACanvasMarkerControl.MarkerCanvasKey, pointerX: pointerX + 24f, pointerY: 60f);
            var right = new UiEvent(UiEventKind.KeyDown, stableKey: LaneACanvasMarkerControl.MarkerCanvasKey, keyCode: (ushort)KeyCode.Right);
            var left = new UiEvent(UiEventKind.KeyDown, stableKey: LaneACanvasMarkerControl.MarkerCanvasKey, keyCode: (ushort)KeyCode.Left);
            var click = new UiEvent(UiEventKind.Click, stableKey: LaneACanvasMarkerControl.TelemetryCanvasKey);

            _ = host.DispatchEvent(ctrlId, ElementNode.SimpleEventSlot, in down);
            _ = host.DispatchEvent(ctrlId, ElementNode.SimpleEventSlot, in move);
            _ = host.DispatchEvent(ctrlId, ElementNode.SimpleEventSlot, in up);
            _ = host.DispatchEvent(ctrlId, ElementNode.SimpleEventSlot, in right);
            _ = host.DispatchEvent(ctrlId, ElementNode.SimpleEventSlot, in left);
            _ = host.DispatchEvent(ctrlId, ElementNode.SimpleEventSlot, in click);
        }

        // Warm up JIT, tiered compilation, and internal buffers.
        for (int i = 0; i < 32; i++)
        {
            RunIteration(120f + ((i & 7) * 20f));
        }

        long renderAlloc = 0;
        long layoutAlloc = 0;
        long settleAlloc = 0;
        long dispatchAlloc = 0;

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 128; i++)
        {
            float pointerX = 120f + ((i & 7) * 20f);
            long t0 = GC.GetAllocatedBytesForCurrentThread();
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(640f, 360f, 1f, in empty, host);
            host.RenderRoot(ref b, rootId);
            host.PruneUnvisitedChildren();
            long t1 = GC.GetAllocatedBytesForCurrentThread();
            ctx.ComputeLayout(arena);
            long t2 = GC.GetAllocatedBytesForCurrentThread();
            _ = host.SyncLayoutSettleWaiters(arena);
            long t3 = GC.GetAllocatedBytesForCurrentThread();

            ComponentId ctrlId = offsetRoot.ControlId;
            var down = new UiEvent(UiEventKind.PointerDown, stableKey: LaneACanvasMarkerControl.MarkerCanvasKey, pointerX: pointerX, pointerY: 60f);
            var move = new UiEvent(UiEventKind.PointerMove, stableKey: LaneACanvasMarkerControl.MarkerCanvasKey, pointerX: pointerX + 24f, pointerY: 60f);
            var up = new UiEvent(UiEventKind.PointerUp, stableKey: LaneACanvasMarkerControl.MarkerCanvasKey, pointerX: pointerX + 24f, pointerY: 60f);
            var right = new UiEvent(UiEventKind.KeyDown, stableKey: LaneACanvasMarkerControl.MarkerCanvasKey, keyCode: (ushort)KeyCode.Right);
            var left = new UiEvent(UiEventKind.KeyDown, stableKey: LaneACanvasMarkerControl.MarkerCanvasKey, keyCode: (ushort)KeyCode.Left);
            var click = new UiEvent(UiEventKind.Click, stableKey: LaneACanvasMarkerControl.TelemetryCanvasKey);

            _ = host.DispatchEvent(ctrlId, ElementNode.SimpleEventSlot, in down);
            _ = host.DispatchEvent(ctrlId, ElementNode.SimpleEventSlot, in move);
            _ = host.DispatchEvent(ctrlId, ElementNode.SimpleEventSlot, in up);
            _ = host.DispatchEvent(ctrlId, ElementNode.SimpleEventSlot, in right);
            _ = host.DispatchEvent(ctrlId, ElementNode.SimpleEventSlot, in left);
            _ = host.DispatchEvent(ctrlId, ElementNode.SimpleEventSlot, in click);
            long t4 = GC.GetAllocatedBytesForCurrentThread();

            renderAlloc += t1 - t0;
            layoutAlloc += t2 - t1;
            settleAlloc += t3 - t2;
            dispatchAlloc += t4 - t3;
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(
            delta == 0L,
            $"Expected 0 B GC, got {delta} B (render={renderAlloc}, layout={layoutAlloc}, settle={settleAlloc}, dispatch={dispatchAlloc})");
        Assert.True(offsetRoot.Control.TelemetryClicks >= 128);
        Assert.True(offsetRoot.Control.LastTelemetryBudget.RemainingCommands > 0u);
    }

    [Fact]
    public void A8b_CanvasMarker_WindowResignKey_And_PushSuppressInteraction_EndDragCleanlyWithoutZeroJump()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new OffsetMarkerHost();
        var scene = new ComponentScene<OffsetMarkerHost>(root);
        var renderer = new RealLayoutMockRenderer(ctx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(640f, 360f, 1f));

        // Initial render + layout settle.
        _ = controller.StepIfDirty();
        LaneACanvasMarkerControl ctrl = root.Control;
        LayoutBox markerBox = arena.ActiveLayoutBoxes[(int)ctrl.LastMarkerNodeIndex];
        Assert.True(markerBox.X > 0f && markerBox.Width > 24f);

        float midY = markerBox.Y + (markerBox.Height * 0.5f);
        float xAt75 = markerBox.X + 12f + ((markerBox.Width - 24f) * 0.75f);
        float xAt25 = markerBox.X + 12f + ((markerBox.Width - 24f) * 0.25f);
        float xAt20 = markerBox.X + 12f + ((markerBox.Width - 24f) * 0.20f);

        // 0. Genuine PointerDown(75%) -> direct PointerUp(25%) without intermediate PointerMove applies final release coordinates.
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, xAt75, midY, PointerButton.Primary));
        _ = controller.StepIfDirty();
        Assert.True(ctrl.IsDragging);
        Assert.InRange(ctrl.Fraction, 0.74f, 0.76f);

        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, xAt25, midY, PointerButton.Primary));
        _ = controller.StepIfDirty();
        Assert.False(ctrl.IsDragging);
        Assert.InRange(ctrl.Fraction, 0.24f, 0.26f);

        // 1. Window focus loss (HandleWindowResignKey) mid-drag ends dragging cleanly WITHOUT jumping Fraction to 0%.
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, xAt75, midY, PointerButton.Primary));
        _ = controller.StepIfDirty();
        Assert.True(ctrl.IsDragging);
        Assert.InRange(ctrl.Fraction, 0.74f, 0.76f);

        controller.HandleWindowResignKey();
        _ = controller.StepIfDirty();
        Assert.False(ctrl.IsDragging);
        Assert.InRange(ctrl.Fraction, 0.74f, 0.76f);

        // Unpressed pointer movement after focus loss must not resume dragging.
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, xAt20, midY, PointerButton.None));
        _ = controller.StepIfDirty();
        Assert.False(ctrl.IsDragging);
        Assert.InRange(ctrl.Fraction, 0.74f, 0.76f);

        // 2. PushSuppressInteraction() mid-drag clears _dragging so re-enabling + unpressed hover does not phantom-drag.
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, xAt75, midY, PointerButton.Primary));
        _ = controller.StepIfDirty();
        Assert.True(ctrl.IsDragging);

        root.SuppressInteraction = true;
        root.MarkDirty();
        _ = controller.StepIfDirty();
        Assert.False(ctrl.IsDragging);
        Assert.InRange(ctrl.Fraction, 0.74f, 0.76f);

        // Pointer release happens while suppressed (capture already dropped by ReconcileAfterRender).
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, xAt20, midY, PointerButton.Primary));
        _ = controller.StepIfDirty();

        // Unsuppress and move unpressed pointer across marker -> must stay at 0.75 without phantom drag.
        root.SuppressInteraction = false;
        root.MarkDirty();
        _ = controller.StepIfDirty();
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, xAt20, midY, PointerButton.None));
        _ = controller.StepIfDirty();
        Assert.False(ctrl.IsDragging);
        Assert.InRange(ctrl.Fraction, 0.74f, 0.76f);
    }

    private static void AssertWithinSw3Tolerance(
        ReadOnlySpan<byte> gpuRgba,
        ReadOnlySpan<byte> cpuRgba,
        double maxDifferingPercent,
        string label)
    {
        Assert.Equal(gpuRgba.Length, cpuRgba.Length);
        int totalPixels = gpuRgba.Length / 4;
        int differing = 0;
        int maxDelta = 0;
        int sampleIdx = -1;
        for (int i = 0; i < gpuRgba.Length; i += 4)
        {
            int dr = Math.Abs(gpuRgba[i + 0] - cpuRgba[i + 0]);
            int dg = Math.Abs(gpuRgba[i + 1] - cpuRgba[i + 1]);
            int db = Math.Abs(gpuRgba[i + 2] - cpuRgba[i + 2]);
            int da = Math.Abs(gpuRgba[i + 3] - cpuRgba[i + 3]);
            int d = Math.Max(Math.Max(dr, dg), Math.Max(db, da));
            if (d > 4)
            {
                differing++;
                if (d > maxDelta)
                {
                    maxDelta = d;
                    sampleIdx = i;
                }
            }
        }

        double pct = differing * 100.0 / totalPixels;
        string sample = sampleIdx >= 0
            ? $" maxDelta={maxDelta} at px#{sampleIdx / 4} gpu=({gpuRgba[sampleIdx]},{gpuRgba[sampleIdx + 1]},{gpuRgba[sampleIdx + 2]},{gpuRgba[sampleIdx + 3]}) cpu=({cpuRgba[sampleIdx]},{cpuRgba[sampleIdx + 1]},{cpuRgba[sampleIdx + 2]},{cpuRgba[sampleIdx + 3]})"
            : string.Empty;
        Assert.True(
            pct <= maxDifferingPercent,
            $"{label}: {differing}/{totalPixels} pixels ({pct:F2}%) exceeded 4/255 delta (limit {maxDifferingPercent:F2}%).{sample}");
    }
}
