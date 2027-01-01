using System.Text;
using Ravia.Gpu;
using Xunit;

namespace Ravia.Rendering.Tests;

/// <summary>
/// Lane C Wave 8A (<c>M15c.1 / C8a</c>) blocking verification suite covering
/// <see cref="InteractionState"/>, <see cref="FrameBuilder.GetInteraction(uint)"/>,
/// <see cref="InteractionPresets"/>, simple <see cref="FrameBuilder.Button(ReadOnlySpan{byte}, uint)"/>
/// and interpolated overloads, <see cref="DuplicateTargetDiagnostics"/>, M16 Probe #4 structural/visual
/// separation &amp; <see cref="InputModality"/> memoization invalidation, <c>0 B</c> steady-state GC,
/// and <c>LaneCShowcasePage</c> (<c>C8a-MF1</c>–<c>C8a-MF8</c>).
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCM15InteractionAndButtonsTests
{
    private static string ReadNodeText(FrameArena arena, uint nodeIndex)
    {
        ElementNode node = arena.ActiveNodes[(int)nodeIndex];
        ReadOnlySpan<byte> bytes = arena.GetNodeUtf8Text(in node);
        return Encoding.UTF8.GetString(bytes);
    }

    private sealed class MixedButtonAndExplicitSlotComponent : RaviaComponent
    {
        public const uint SpanButtonKey = 1u;
        public const uint InterpButtonKey = 2u;
        public const uint ExplicitButtonKey = 3u;
        public const ushort ExplicitSlotId = 1;

        public int SimpleSpanClicks { get; private set; }
        public int SimpleInterpClicks { get; private set; }
        public int ExplicitSlotClicks { get; private set; }
        public int Count { get; set; }
        public uint SpanButtonNodeIndex { get; private set; } = ElementNode.NoneIndex;
        public uint InterpButtonNodeIndex { get; private set; } = ElementNode.NoneIndex;
        public uint ExplicitButtonNodeIndex { get; private set; } = ElementNode.NoneIndex;

        public override void Render(scoped ref FrameBuilder b)
        {
            Style row = Style.Default with { Direction = FlexDirection.Row, GapColumn = 8f, Padding = Edges.All(8f) };
            _ = b.OpenRow(in row);
            try
            {
                SpanButtonNodeIndex = b.Button("Save"u8);
                InterpButtonNodeIndex = b.Button($"Count: {Count}", key: InterpButtonKey);

                Style explicitStyle = FrameBuilder.BuildButtonStructuralDefaults(isTouch: false);
                InteractionState explicitState = b.GetInteraction(ExplicitButtonKey);
                FrameBuilder.ApplyButtonVisualDefaults(ref explicitStyle, out Style labelStyle, in explicitState);
                ExplicitButtonNodeIndex = b.OpenButton(
                    in explicitStyle,
                    b.OwnerId.Value,
                    ExplicitButtonKey,
                    InteractionPresets.Button,
                    ExplicitSlotId);
                try
                {
                    _ = b.Text(in labelStyle, "Explicit"u8, 0u, 0u, InteractionFlags.None, ElementNode.NoEventSlot);
                }
                finally
                {
                    b.CloseButton();
                }
            }
            finally
            {
                b.CloseRow();
            }
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == ExplicitSlotId)
            {
                if (e.Kind == UiEventKind.Click && e.StableKey == ExplicitButtonKey)
                {
                    ExplicitSlotClicks++;
                }

                return;
            }

            base.DispatchEvent(slotId, in e);
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind != UiEventKind.Click)
            {
                return;
            }

            if (e.StableKey == SpanButtonKey)
            {
                SimpleSpanClicks++;
            }
            else if (e.StableKey == InterpButtonKey)
            {
                SimpleInterpClicks++;
                Count++;
            }
        }
    }

    private sealed class AccessibilityAndSuppressionComponent : RaviaComponent
    {
        public bool Suppress { get; set; }
        public int Value { get; set; } = 5;
        public uint SpanNodeIndex { get; private set; } = ElementNode.NoneIndex;
        public uint InterpNodeIndex { get; private set; } = ElementNode.NoneIndex;

        public override void Render(scoped ref FrameBuilder b)
        {
            Style row = Style.Default with { Direction = FlexDirection.Row, GapColumn = 8f, Padding = Edges.All(8f) };
            _ = b.OpenRow(in row);
            try
            {
                if (Suppress)
                {
                    using var suppressScope = b.PushSuppressInteraction();
                    SpanNodeIndex = b.Button("Decrease"u8, key: 1u);
                    InterpNodeIndex = b.Button($"Increase ({Value})", key: 2u);
                }
                else
                {
                    SpanNodeIndex = b.Button("Decrease"u8, key: 1u);
                    InterpNodeIndex = b.Button($"Increase ({Value})", key: 2u);
                }
            }
            finally
            {
                b.CloseRow();
            }
        }
    }

    private sealed class DisabledControlComponent : RaviaComponent
    {
        public const uint TargetKey = 1u;
        public bool Disabled { get; set; } = true;
        public InteractionState LastObservedState { get; private set; }
        public uint TargetNodeIndex { get; private set; } = ElementNode.NoneIndex;
        public int ClickCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenRow(Style.Default with { Padding = Edges.All(8f) });
            try
            {
                InteractionState state = Disabled ? default : b.GetInteraction(TargetKey);
                LastObservedState = state;
                if (Disabled)
                {
                    Style style = FrameBuilder.BuildButtonStructuralDefaults(isTouch: false);
                    FrameBuilder.ApplyButtonVisualDefaults(ref style, out Style labelStyle, in state);
                    TargetNodeIndex = b.OpenBox(
                        in style,
                        b.OwnerId.Value,
                        TargetKey,
                        InteractionPresets.None,
                        ElementNode.NoEventSlot);
                    try
                    {
                        _ = b.Text(in labelStyle, "Disabled"u8, 0u, 0u, InteractionFlags.None, ElementNode.NoEventSlot);
                    }
                    finally
                    {
                        b.CloseBox();
                    }
                }
                else
                {
                    TargetNodeIndex = b.Button("Enabled"u8, key: TargetKey);
                }
            }
            finally
            {
                b.CloseRow();
            }
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind == UiEventKind.Click && e.StableKey == TargetKey)
            {
                ClickCount++;
            }
        }
    }

    private sealed class ZeroGcButtonComponent : RaviaComponent
    {
        public int FrameNumber { get; set; }
        public int ClickCount { get; private set; }
        public InteractionState LastState { get; private set; }
        public bool LastDuplicate { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenRow(Style.Default with { GapColumn = 8f, Padding = Edges.All(8f) });
            try
            {
                LastState = b.GetInteraction(1u);
                _ = b.Button("Span"u8, key: 1u);
                _ = b.Button($"Count: {FrameNumber}", key: 2u);
                LastDuplicate = b.TryFindDuplicateTarget(out _);
            }
            finally
            {
                b.CloseRow();
            }
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind == UiEventKind.Click)
            {
                ClickCount++;
            }
        }
    }

    [Fact]
    public void C8a_MF2_SimpleButton_SpanAndInterpolated_SingleClickDoubleSettle_Keyboard_A11y_And_MixedSlots()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var host = new ComponentHost();
        var controller = new InteractionController();
        var comp = new MixedButtonAndExplicitSlotComponent();
        ComponentId ownerId = host.MountRoot(comp);

        void RenderAndLayout()
        {
            InteractionSnapshot snap = controller.Snapshot;
            FrameBuilder fb = arena.BeginFrame(480f, 160f, 1f, in snap, host);
            fb.RenderOwned(comp, ownerId);
            gpu.ComputeLayout(arena);
        }

        // Frame 1 + settle pass (double layout settle before click).
        RenderAndLayout();
        RenderAndLayout();

        // Verify emitted nodes and passive child UTF-8 labels.
        ElementNode spanBtn = arena.ActiveNodes[(int)comp.SpanButtonNodeIndex];
        Assert.Equal(ElementKind.Container, spanBtn.Kind);
        Assert.True((spanBtn.Style.Flags & StyleFlags.RoleButton) != 0);
        Assert.Equal(ownerId.Value, spanBtn.ComponentId);
        Assert.Equal(MixedButtonAndExplicitSlotComponent.SpanButtonKey, spanBtn.StableKey);
        Assert.Equal(InteractionPresets.Button, spanBtn.InteractionFlags);
        Assert.Equal(ElementNode.SimpleEventSlot, spanBtn.EventSlotId);
        Assert.Equal(1u, spanBtn.ChildCount);

        ElementNode spanText = arena.ActiveNodes[(int)spanBtn.FirstChildIndex];
        Assert.Equal(ElementKind.Text, spanText.Kind);
        Assert.Equal(0u, spanText.ComponentId);
        Assert.Equal(0u, spanText.StableKey);
        Assert.Equal(InteractionFlags.None, spanText.InteractionFlags);
        Assert.Equal(ElementNode.NoEventSlot, spanText.EventSlotId);
        Assert.Equal("Save", ReadNodeText(arena, spanBtn.FirstChildIndex));

        ElementNode interpBtn = arena.ActiveNodes[(int)comp.InterpButtonNodeIndex];
        Assert.Equal(ElementNode.SimpleEventSlot, interpBtn.EventSlotId);
        Assert.Equal("Count: 0", ReadNodeText(arena, interpBtn.FirstChildIndex));

        // 1. Single pointer click on span button fires OnEvent exactly once.
        LayoutBox spanBox = arena.ActiveLayoutBoxes[(int)comp.SpanButtonNodeIndex];
        float sx = spanBox.X + (spanBox.Width * 0.5f);
        float sy = spanBox.Y + (spanBox.Height * 0.5f);
        Assert.True(controller.HandlePointerDown(arena, host, sx, sy));
        RenderAndLayout(); // Pressed render + settle.
        Assert.True(controller.HandlePointerUp(arena, host, sx, sy));
        Assert.Equal(1, comp.SimpleSpanClicks);
        Assert.Equal(0, comp.SimpleInterpClicks);
        Assert.Equal(0, comp.ExplicitSlotClicks);

        // 2. Single pointer click on interpolated button updates count & label.
        RenderAndLayout();
        LayoutBox interpBox = arena.ActiveLayoutBoxes[(int)comp.InterpButtonNodeIndex];
        float ix = interpBox.X + (interpBox.Width * 0.5f);
        float iy = interpBox.Y + (interpBox.Height * 0.5f);
        Assert.True(controller.HandlePointerDown(arena, host, ix, iy));
        Assert.True(controller.HandlePointerUp(arena, host, ix, iy));
        Assert.Equal(1, comp.SimpleInterpClicks);
        Assert.Equal(1, comp.Count);
        RenderAndLayout();
        Assert.Equal("Count: 1", ReadNodeText(arena, arena.ActiveNodes[(int)comp.InterpButtonNodeIndex].FirstChildIndex));

        // 3. Keyboard Enter and Space activate focused button once each.
        Assert.True(controller.TryPerformAccessibilityFocus(arena, host, ownerId.Value, MixedButtonAndExplicitSlotComponent.InterpButtonKey));
        Assert.True(controller.HandleKeyDown(arena, host, KeyCode.Enter, KeyModifiers.None));
        Assert.Equal(2, comp.SimpleInterpClicks);
        Assert.True(controller.HandleKeyDown(arena, host, KeyCode.Space, KeyModifiers.None));
        Assert.Equal(3, comp.SimpleInterpClicks);

        // 4. Accessibility press activates simple button once.
        Assert.True(controller.TryPerformAccessibilityPress(
            arena,
            host,
            ownerId.Value,
            MixedButtonAndExplicitSlotComponent.SpanButtonKey,
            ElementNode.SimpleEventSlot));
        Assert.Equal(2, comp.SimpleSpanClicks);

        // 5. Mixed explicit slot (1) + SimpleEventSlot (65535) on same component never collide.
        LayoutBox explicitBox = arena.ActiveLayoutBoxes[(int)comp.ExplicitButtonNodeIndex];
        float ex = explicitBox.X + (explicitBox.Width * 0.5f);
        float ey = explicitBox.Y + (explicitBox.Height * 0.5f);
        Assert.True(controller.HandlePointerDown(arena, host, ex, ey));
        Assert.True(controller.HandlePointerUp(arena, host, ex, ey));
        Assert.Equal(1, comp.ExplicitSlotClicks);
        Assert.Equal(2, comp.SimpleSpanClicks);
        Assert.Equal(3, comp.SimpleInterpClicks);
    }

    [Fact]
    public void C8a_MF3_Button_AccessibilityRoleAndName_VisualStates_And_SuppressionHidesRingAndTint()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var host = new ComponentHost();
        var comp = new AccessibilityAndSuppressionComponent { Value = 5 };
        ComponentId ownerId = host.MountRoot(comp);

        // 1. Unsuppressed accessibility tree + visual states (hovered on key=1, pressed+focused on key=2).
        host.FocusRingMode = FocusRingMode.KeyboardOnly;
        var activeSnap = new InteractionSnapshot(
            hoveredComponentId: ownerId.Value,
            hoveredStableKey: 1u,
            pressedComponentId: ownerId.Value,
            pressedStableKey: 2u,
            focusedComponentId: ownerId.Value,
            focusedStableKey: 2u,
            isKeyboardFocus: true);

        FrameBuilder b = arena.BeginFrame(480f, 160f, 1f, in activeSnap, host);
        b.RenderOwned(comp, ownerId);
        gpu.ComputeLayout(arena);

        ElementNode btn1 = arena.ActiveNodes[(int)comp.SpanNodeIndex];
        ElementNode btn2 = arena.ActiveNodes[(int)comp.InterpNodeIndex];
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.SurfaceHover), btn1.Style.Background);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.BorderSubtle), btn1.Style.BorderColor);
        Assert.Equal(1f, btn1.Style.BorderWidth);
        Assert.Equal(Corners.All(8f), btn1.Style.BorderRadius);
        Assert.Equal(ColorToken.Transparent, btn1.Style.ShadowColor);

        Assert.Equal(ColorToken.FromTheme(ThemeColorId.SurfaceElevated), btn2.Style.Background);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), btn2.Style.ShadowColor);
        Assert.Equal(2f, btn2.Style.ShadowSpread);

        AccessibilityTree tree = AccessibilityTreeBuilder.Build(arena, host, in activeSnap);
        int buttonCount = 0;
        bool sawDecrease = false;
        bool sawIncrease = false;
        for (int i = 0; i < tree.Nodes.Length; i++)
        {
            AccessibilityNode node = tree.Nodes[i];
            if (node.Role == AccessibilityRole.Button)
            {
                buttonCount++;
                Assert.True((node.Actions & AccessibilityActions.Press) != 0);
                Assert.True((node.Actions & AccessibilityActions.Focus) != 0);
                if (node.Label == "Decrease")
                {
                    sawDecrease = true;
                }
                else if (node.Label == "Increase (5)")
                {
                    sawIncrease = true;
                }
            }
        }

        Assert.Equal(2, buttonCount);
        Assert.True(sawDecrease);
        Assert.True(sawIncrease);

        // 2. Under PushSuppressInteraction, focus ring AND hover/press tint AND flags/slots are stripped.
        comp.Suppress = true;
        FrameBuilder bSup = arena.BeginFrame(480f, 160f, 1f, in activeSnap, host);
        bSup.RenderOwned(comp, ownerId);

        ElementNode sup1 = arena.ActiveNodes[(int)comp.SpanNodeIndex];
        ElementNode sup2 = arena.ActiveNodes[(int)comp.InterpNodeIndex];
        Assert.Equal(InteractionFlags.None, sup1.InteractionFlags);
        Assert.Equal(ElementNode.NoEventSlot, sup1.EventSlotId);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Surface), sup1.Style.Background);
        Assert.Equal(ColorToken.Transparent, sup1.Style.ShadowColor);
        Assert.Equal(0f, sup1.Style.ShadowSpread);

        Assert.Equal(InteractionFlags.None, sup2.InteractionFlags);
        Assert.Equal(ElementNode.NoEventSlot, sup2.EventSlotId);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Surface), sup2.Style.Background);
        Assert.Equal(ColorToken.Transparent, sup2.Style.ShadowColor);
        Assert.Equal(0f, sup2.Style.ShadowSpread);
    }

    [Fact]
    public void C8a_MF6_InteractionPresets_And_DisabledControlPattern()
    {
        // Verify all InteractionPresets constants and FromMode parity.
        Assert.Equal(InteractionFlags.None, InteractionPresets.None);
        Assert.Equal(
            InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
            InteractionPresets.Click);
        Assert.Equal(InteractionPresets.Click, InteractionPresets.Button);
        Assert.Equal(InteractionFlags.None, InteractionPresets.Button & InteractionFlags.Ripple);
        Assert.Equal(
            InteractionFlags.PointerCapture |
            InteractionFlags.PointerMove |
            InteractionFlags.Focusable |
            InteractionFlags.KeyInput |
            InteractionFlags.Hoverable,
            InteractionPresets.Drag);

        Assert.Equal(InteractionPresets.None, InteractionPresets.FromMode(InteractionMode.None));
        Assert.Equal(InteractionPresets.Click, InteractionPresets.FromMode(InteractionMode.Click));
        Assert.Equal(InteractionPresets.Drag, InteractionPresets.FromMode(InteractionMode.Drag));
        Assert.Throws<ArgumentOutOfRangeException>(() => InteractionPresets.FromMode((InteractionMode)99));

        // Verify parity with FrameBuilder.Canvas for all three modes.
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var host = new ComponentHost();
        ComponentId owner = new(4, 1);
        InteractionSnapshot empty = default;
        InteractionMode[] modes = [InteractionMode.None, InteractionMode.Click, InteractionMode.Drag];
        for (int i = 0; i < modes.Length; i++)
        {
            FrameBuilder b = arena.BeginFrame(300f, 120f, 1f, in empty, host);
            _ = b.OpenCol(Style.Default);
            using (b.EnterOwnerScope(owner))
            {
                Style cs = Style.Default with { Width = Dimension.Px(80f), Height = Dimension.Px(40f) };
                var scope = b.Canvas(in cs, modes[i], key: 1u);
                uint idx = scope.NodeIndex;
                scope.Dispose();
                Assert.Equal(InteractionPresets.FromMode(modes[i]), arena.ActiveNodes[(int)idx].InteractionFlags);
            }

            b.CloseCol();
        }

        // Disabled control pattern: omits interactive flags/slot and ignores snapshot hover/press/focus and pointer clicks.
        var comp = new DisabledControlComponent { Disabled = true };
        ComponentId compId = host.MountRoot(comp);
        var activeSnap = new InteractionSnapshot(
            hoveredComponentId: compId.Value,
            hoveredStableKey: DisabledControlComponent.TargetKey,
            pressedComponentId: compId.Value,
            pressedStableKey: DisabledControlComponent.TargetKey,
            focusedComponentId: compId.Value,
            focusedStableKey: DisabledControlComponent.TargetKey,
            isKeyboardFocus: true);

        FrameBuilder bDis = arena.BeginFrame(300f, 120f, 1f, in activeSnap, host);
        bDis.RenderOwned(comp, compId);
        gpu.ComputeLayout(arena);

        Assert.Equal(default, comp.LastObservedState);
        ElementNode disNode = arena.ActiveNodes[(int)comp.TargetNodeIndex];
        Assert.Equal(InteractionFlags.None, disNode.InteractionFlags);
        Assert.Equal(ElementNode.NoEventSlot, disNode.EventSlotId);

        var controller = new InteractionController();
        LayoutBox disBox = arena.ActiveLayoutBoxes[(int)comp.TargetNodeIndex];
        float cx = disBox.X + (disBox.Width * 0.5f);
        float cy = disBox.Y + (disBox.Height * 0.5f);
        _ = controller.HandlePointerDown(arena, host, cx, cy);
        _ = controller.HandlePointerUp(arena, host, cx, cy);
        Assert.False(controller.TryPerformAccessibilityPress(arena, host, compId.Value, DisabledControlComponent.TargetKey, ElementNode.SimpleEventSlot));
        Assert.Equal(0, comp.ClickCount);
    }

    [Fact]
    public void C8a_MF8_SteadyState_ZeroManagedGcAllocations()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var host = new ComponentHost();
        var controller = new InteractionController();
        var comp = new ZeroGcButtonComponent();
        ComponentId ownerId = host.MountRoot(comp);

        // Pre-build a dense node slice (>192 targets) to also verify 0 B GC on the linear fallback path.
        ElementNode[] denseNodes = new ElementNode[205];
        for (int i = 0; i < denseNodes.Length; i++)
        {
            denseNodes[i] = new ElementNode
            {
                Kind = ElementKind.Container,
                ComponentId = ownerId.Value,
                StableKey = (uint)(i + 1),
                InteractionFlags = InteractionPresets.Button,
                EventSlotId = ElementNode.SimpleEventSlot,
            };
        }

        denseNodes[204].StableKey = 195u;

        // Initial layout to capture button hit center.
        {
            InteractionSnapshot snap = controller.Snapshot;
            FrameBuilder init = arena.BeginFrame(480f, 160f, 1f, in snap, host);
            init.RenderOwned(comp, ownerId);
            gpu.ComputeLayout(arena);
        }

        LayoutBox btn1Box = arena.ActiveLayoutBoxes[1];
        float bx = btn1Box.X + (btn1Box.Width * 0.5f);
        float by = btn1Box.Y + (btn1Box.Height * 0.5f);

        // Warm up JIT & native buffers.
        for (int i = 0; i < 8; i++)
        {
            comp.FrameNumber = i;
            InteractionSnapshot snap = controller.Snapshot;
            FrameBuilder warm = arena.BeginFrame(480f, 160f, 1f, in snap, host);
            warm.RenderOwned(comp, ownerId);
            gpu.ComputeLayout(arena);
            _ = controller.HandlePointerMove(arena, host, bx, by);
            _ = controller.HandlePointerDown(arena, host, bx, by);
            _ = controller.HandlePointerUp(arena, host, bx, by);
            _ = controller.HandleKeyDown(arena, host, KeyCode.Enter, KeyModifiers.None);
            _ = DuplicateTargetDiagnostics.TryFind(denseNodes, out _);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 128; i++)
        {
            comp.FrameNumber = i;
            InteractionSnapshot snap = controller.Snapshot;
            FrameBuilder b = arena.BeginFrame(480f, 160f, 1f, in snap, host);
            b.RenderOwned(comp, ownerId);
            gpu.ComputeLayout(arena);
            _ = controller.HandlePointerMove(arena, host, bx, by);
            _ = controller.HandlePointerDown(arena, host, bx, by);
            _ = controller.HandlePointerUp(arena, host, bx, by);
            _ = controller.HandleKeyDown(arena, host, KeyCode.Enter, KeyModifiers.None);
            _ = DuplicateTargetDiagnostics.TryFind(denseNodes, out _);
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
        Assert.True(comp.ClickCount >= 256);
    }
}
