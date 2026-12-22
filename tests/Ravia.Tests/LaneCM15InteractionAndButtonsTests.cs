using System.Text;
using Ravia.Gpu;
using Ravia.Samples.M15.LaneC;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Lane C Wave 8A (<c>M15c.1 / C8a</c>) blocking verification suite covering
/// <see cref="InteractionState"/>, <see cref="FrameBuilder.GetInteraction(uint)"/>,
/// <see cref="InteractionPresets"/>, simple <see cref="FrameBuilder.Button(ReadOnlySpan{byte}, uint)"/>
/// and interpolated overloads, <see cref="DuplicateTargetDiagnostics"/>, M16 Probe #4 structural/visual
/// separation &amp; <see cref="InputModality"/> memoization invalidation, <c>0 B</c> steady-state GC,
/// and <see cref="LaneCShowcasePage"/> (<c>C8a-MF1</c>–<c>C8a-MF8</c>).
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCM15InteractionAndButtonsTests
{
    private static InteractionState QueryInteractionReadonly(in FrameBuilder fb, uint key) =>
        fb.GetInteraction(key);

    private static bool TryFindDuplicateReadonly(in FrameBuilder fb, out DuplicateTargetDiagnostic diag) =>
        fb.TryFindDuplicateTarget(out diag);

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

    private sealed class MemoizedButtonChild : RaviaComponent
    {
        public int RenderCount { get; private set; }
        public uint LastButtonNodeIndex { get; private set; } = ElementNode.NoneIndex;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            using var ownerScope = b.EnterOwnerScope(selfId);
            LastButtonNodeIndex = b.Button("Tap"u8);
        }
    }

    private sealed class MemoizedButtonParent : RaviaComponent
    {
        public MemoizedButtonChild Child { get; } = new();
        public ComponentId ChildId { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default, selfId.Value, 1u);
            try
            {
                b.RenderChild(Child, ChildId, paramsChanged: false);
            }
            finally
            {
                b.CloseCol();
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
    public void C8a_MF1_GetInteraction_FocusRingModes_FragmentScope_Suppression_And_Preconditions()
    {
        // InteractionState value semantics.
        var s1 = new InteractionState(true, false, true, true);
        var s2 = new InteractionState(true, false, true, true);
        var s3 = new InteractionState(true, true, true, false);
        Assert.Equal(s1, s2);
        Assert.True(s1 == s2);
        Assert.False(s1 != s2);
        Assert.True(s1.Equals((object)s2));
        Assert.False(s1.Equals("other"));
        Assert.Equal(s1.GetHashCode(), s2.GetHashCode());
        Assert.True(s1 != s3);
        Assert.Equal(default, new InteractionState(false, false, false, false));

        using var arena = new FrameArena();
        var host = new ComponentHost();
        ComponentId owner = new(7, 1);

        // 1. Default key=1u hover/press/focus + FocusRingMode.Always (pointer focus still shows ring).
        host.FocusRingMode = FocusRingMode.Always;
        var pointerFocusSnap = new InteractionSnapshot(
            hoveredComponentId: owner.Value,
            hoveredStableKey: 1u,
            pressedComponentId: owner.Value,
            pressedStableKey: 1u,
            focusedComponentId: owner.Value,
            focusedStableKey: 1u,
            isKeyboardFocus: false);

        FrameBuilder b = arena.BeginFrame(400f, 200f, 1f, in pointerFocusSnap, host);
        Assert.Equal(pointerFocusSnap, b.Interaction); // Preserve existing FrameBuilder.Interaction property.

        using (b.EnterOwnerScope(owner))
        {
            InteractionState state = QueryInteractionReadonly(in b, 1u);
            Assert.Equal(new InteractionState(true, true, true, true), state);
            Assert.Equal(state, b.GetInteraction());
            Assert.Equal(default, b.GetInteraction(2u));

            // 2. FocusRingMode.KeyboardOnly hides ring for pointer focus.
            host.FocusRingMode = FocusRingMode.KeyboardOnly;
            Assert.Equal(new InteractionState(true, true, true, false), b.GetInteraction(1u));

            // 3. FocusRingMode.ExplicitOnly hides ring even for keyboard focus.
            host.FocusRingMode = FocusRingMode.ExplicitOnly;
            Assert.Equal(new InteractionState(true, true, true, false), b.GetInteraction(1u));

            // 4. Suppression returns default even when snapshot marks hovered/pressed/focused.
            using (b.PushSuppressInteraction())
            {
                Assert.Equal(default, b.GetInteraction(1u));

                // Precondition key == 0 still throws even inside suppression.
                bool threwZeroUnderSuppress = false;
                try { _ = b.GetInteraction(0u); }
                catch (ArgumentOutOfRangeException) { threwZeroUnderSuppress = true; }
                Assert.True(threwZeroUnderSuppress);
            }

            // key == 0 throws ArgumentOutOfRangeException outside suppression.
            bool threwZero = false;
            try { _ = b.GetInteraction(0u); }
            catch (ArgumentOutOfRangeException) { threwZero = true; }
            Assert.True(threwZero);
        }

        // 5. FocusRingMode.KeyboardOnly + isKeyboardFocus=true shows ring, plus ExplicitOnly hides it.
        var kbFocusSnap = new InteractionSnapshot(
            hoveredComponentId: 0u,
            hoveredStableKey: 0u,
            pressedComponentId: 0u,
            pressedStableKey: 0u,
            focusedComponentId: owner.Value,
            focusedStableKey: 1u,
            isKeyboardFocus: true);
        FrameBuilder bKb = arena.BeginFrame(400f, 200f, 1f, in kbFocusSnap, host);
        using (bKb.EnterOwnerScope(owner))
        {
            host.FocusRingMode = FocusRingMode.KeyboardOnly;
            Assert.Equal(new InteractionState(false, false, true, true), bKb.GetInteraction(1u));

            host.FocusRingMode = FocusRingMode.ExplicitOnly;
            Assert.Equal(new InteractionState(false, false, true, false), bKb.GetInteraction(1u));
        }

        // 6. Non-zero fragment KeyScope parity between GetInteraction(key) and Button(..., key).
        uint scopedKey = RaviaKeys.Combine(101u, 2u);
        var scopedSnap = new InteractionSnapshot(
            hoveredComponentId: owner.Value,
            hoveredStableKey: scopedKey,
            pressedComponentId: 0u,
            pressedStableKey: 0u,
            focusedComponentId: owner.Value,
            focusedStableKey: scopedKey,
            isKeyboardFocus: true);
        host.FocusRingMode = FocusRingMode.KeyboardOnly;
        FrameBuilder bScoped = arena.BeginFrame(400f, 200f, 1f, in scopedSnap, host);
        _ = bScoped.OpenCol(Style.Default);
        using (bScoped.EnterOwnerScope(owner, keyScope: 101u))
        {
            InteractionState scopedState = bScoped.GetInteraction(2u);
            Assert.Equal(new InteractionState(true, false, true, true), scopedState);
            uint btnIdx = bScoped.Button("Scoped"u8, key: 2u);
            Assert.NotEqual(ElementNode.NoneIndex, btnIdx);
            Assert.Equal(scopedKey, arena.ActiveNodes[(int)btnIdx].StableKey);
            Assert.Equal(owner.Value, arena.ActiveNodes[(int)btnIdx].ComponentId);
        }

        bScoped.CloseCol();

        // 7. Unowned builder throws (including under suppression).
        bool threwUnowned = false;
        try { _ = bScoped.GetInteraction(1u); }
        catch (InvalidOperationException) { threwUnowned = true; }
        Assert.True(threwUnowned);

        using (bScoped.PushSuppressInteraction())
        {
            bool threwUnownedSuppressed = false;
            try { _ = bScoped.GetInteraction(1u); }
            catch (InvalidOperationException) { threwUnownedSuppressed = true; }
            Assert.True(threwUnownedSuppressed);
        }

        // 8. Active CanvasScope throws InvalidOperationException.
        FrameBuilder bCanvas = arena.BeginFrame(400f, 200f, 1f, in scopedSnap, host);
        _ = bCanvas.OpenCol(Style.Default);
        using (bCanvas.EnterOwnerScope(owner))
        {
            Style cs = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(40f) };
            var scope = bCanvas.Canvas(in cs, InteractionMode.None, key: 9u);
            try
            {
                bool threwInCanvas = false;
                try { _ = bCanvas.GetInteraction(1u); }
                catch (InvalidOperationException) { threwInCanvas = true; }
                Assert.True(threwInCanvas);
            }
            finally
            {
                scope.Dispose();
            }
        }

        bCanvas.CloseCol();

        // 9. Stale and default FrameBuilder throw InvalidOperationException.
        bool threwStale = false;
        try { _ = b.GetInteraction(1u); }
        catch (InvalidOperationException) { threwStale = true; }
        Assert.True(threwStale);

        FrameBuilder defaultBuilder = default;
        bool threwDefault = false;
        try { _ = defaultBuilder.GetInteraction(1u); }
        catch (InvalidOperationException) { threwDefault = true; }
        Assert.True(threwDefault);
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
    public void C8a_MF4_Button_Overflow_Truncation_And_InvalidHandlerSafety()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        ComponentId owner = new(3, 1);
        InteractionSnapshot empty = default;

        // 1. MaxNodes - 1 (only 1 free slot left) aborts BEFORE OpenButton for both overloads.
        {
            FrameBuilder b = arena.BeginFrame(400f, 200f, 1f, in empty, host);
            _ = b.OpenCol(Style.Default);
            for (int i = 1; i < FrameArena.MaxNodes - 1; i++)
            {
                _ = b.Box(Style.Default);
            }

            Assert.Equal((uint)(FrameArena.MaxNodes - 1), b.NodeCount);
            int depthBefore = b.Depth;
            uint utf8Before = b.Utf8ByteCount;
            using (b.EnterOwnerScope(owner))
            {
                Assert.Equal(ElementNode.NoneIndex, b.Button("NoFit"u8, key: 1u));
                Assert.True(b.Truncated);
                Assert.Equal((uint)(FrameArena.MaxNodes - 1), b.NodeCount);
                Assert.Equal(depthBefore, b.Depth);
                Assert.Equal(utf8Before, b.Utf8ByteCount);

                Assert.Equal(ElementNode.NoneIndex, b.Button($"NoFit {99}", key: 2u));
                Assert.True(b.Truncated);
                Assert.Equal((uint)(FrameArena.MaxNodes - 1), b.NodeCount);
                Assert.Equal(depthBefore, b.Depth);
                Assert.Equal(utf8Before, b.Utf8ByteCount);

                // Fill the final slot -> MaxNodes reached.
                _ = b.Box(Style.Default);
                Assert.Equal((uint)FrameArena.MaxNodes, b.NodeCount);
                Assert.Equal(ElementNode.NoneIndex, b.Button("Full"u8, key: 3u));
                Assert.Equal(ElementNode.NoneIndex, b.Button($"Full {1}", key: 4u));
                Assert.Equal(depthBefore, b.Depth);
            }

            b.CloseCol();
            Assert.Equal(0, b.Depth);
        }

        // 2. MaxDepth and _skippedDepth > 0 abort cleanly without unbalancing container stack.
        {
            FrameBuilder b = arena.BeginFrame(400f, 200f, 1f, in empty, host);
            for (int d = 0; d < FrameBuilder.MaxDepth; d++)
            {
                _ = b.OpenCol(Style.Default);
            }

            uint nodesAtMaxDepth = b.NodeCount;
            using (b.EnterOwnerScope(owner))
            {
                Assert.Equal(ElementNode.NoneIndex, b.Button("TooDeep"u8, key: 1u));
                Assert.Equal(ElementNode.NoneIndex, b.Button($"TooDeep {1}", key: 2u));
                Assert.True(b.Truncated);
                Assert.Equal(nodesAtMaxDepth, b.NodeCount);
                Assert.Equal(FrameBuilder.MaxDepth, b.Depth);

                // Enter skipped depth (_skippedDepth == 1).
                Assert.Equal(ElementNode.NoneIndex, b.OpenCol(Style.Default));
                Assert.Equal(ElementNode.NoneIndex, b.Button("Skipped"u8, key: 3u));
                Assert.Equal(ElementNode.NoneIndex, b.Button($"Skipped {3}", key: 4u));
                b.CloseCol();
            }

            for (int d = 0; d < FrameBuilder.MaxDepth; d++)
            {
                b.CloseCol();
            }

            Assert.Equal(0, b.Depth);
        }

        // 3. UTF-8 slab overflow aborts BEFORE OpenButton (zero unlabeled button emitted).
        {
            FrameBuilder b = arena.BeginFrame(400f, 200f, 1f, in empty, host);
            _ = b.OpenCol(Style.Default);
            byte[] chunk = new byte[4096];
            Array.Fill(chunk, (byte)'A');
            while (FrameArena.Utf8CapacityBytes - (int)b.Utf8ByteCount > 4)
            {
                int toWrite = Math.Min(chunk.Length, FrameArena.Utf8CapacityBytes - (int)b.Utf8ByteCount - 4);
                _ = b.Text(Style.Default, chunk.AsSpan(0, toWrite));
            }

            uint nodesBefore = b.NodeCount;
            uint utf8Before = b.Utf8ByteCount;
            using (b.EnterOwnerScope(owner))
            {
                Assert.Equal(ElementNode.NoneIndex, b.Button("LongerThan4Bytes"u8, key: 1u));
                Assert.True(b.Truncated);
                Assert.Equal(nodesBefore, b.NodeCount);
                Assert.Equal(utf8Before, b.Utf8ByteCount);

                Assert.Equal(ElementNode.NoneIndex, b.Button($"Longer-{12345}", key: 2u));
                Assert.True(b.Truncated);
                Assert.Equal(nodesBefore, b.NodeCount);
                Assert.Equal(utf8Before, b.Utf8ByteCount);
            }

            b.CloseCol();
        }

        // 4. Default handler, cross-arena handler, and cursor-mismatched handler throw BEFORE OpenButton (zero orphan node).
        {
            FrameBuilder b = arena.BeginFrame(400f, 200f, 1f, in empty, host);
            _ = b.OpenCol(Style.Default);
            using (b.EnterOwnerScope(owner))
            {
                uint nodesBefore = b.NodeCount;
                int depthBefore = b.Depth;
                bool threwDefaultHandler = false;
                try { _ = b.Button(default(ArenaInterpolatedStringHandler), key: 1u); }
                catch (InvalidOperationException) { threwDefaultHandler = true; }
                Assert.True(threwDefaultHandler);
                Assert.Equal(nodesBefore, b.NodeCount);
                Assert.Equal(depthBefore, b.Depth);

                // Handler from another arena.
                using var otherArena = new FrameArena();
                FrameBuilder otherBuilder = otherArena.BeginFrame(200f, 100f, 1f);
                var foreignHandler = new ArenaInterpolatedStringHandler(2, 0, in otherBuilder, out bool _);
                foreignHandler.AppendLiteral("hi");
                bool threwForeign = false;
                try { _ = b.Button(foreignHandler, key: 2u); }
                catch (InvalidOperationException) { threwForeign = true; }
                Assert.True(threwForeign);
                Assert.Equal(nodesBefore, b.NodeCount);
                Assert.Equal(depthBefore, b.Depth);

                // Cursor-mismatched handler: construct handler, advance UTF-8 cursor via b.Text, then pass handler to Button.
                var mismatched = new ArenaInterpolatedStringHandler(4, 0, in b, out bool shouldAppend);
                Assert.True(shouldAppend);
                mismatched.AppendLiteral("test");
                _ = b.Text(Style.Default, "side"u8);
                uint nodesAfterSideText = b.NodeCount;
                bool threwMismatch = false;
                try { _ = b.Button(mismatched, key: 3u); }
                catch (InvalidOperationException) { threwMismatch = true; }
                Assert.True(threwMismatch);
                Assert.Equal(nodesAfterSideText, b.NodeCount);
                Assert.Equal(depthBefore, b.Depth);
            }

            b.CloseCol();
        }

        // 4b. Stale interpolated handler after ping-pong arena reuse (frame N -> N+1 -> N+2):
        //     half A base pointer and start offset match again, so generation check MUST reject it before emitting nodes.
        {
            using var reuseArena = new FrameArena();
            FrameBuilder frameN = reuseArena.BeginFrame(400f, 200f, 1f, in empty, host);
            var stalePingPong = new ArenaInterpolatedStringHandler(5, 0, in frameN, out bool shouldAppendN);
            Assert.True(shouldAppendN);
            stalePingPong.AppendLiteral("stale");

            // Advance twice so FrameArena cycles back to half A with identical Utf8BasePointer and offset 0.
            _ = reuseArena.BeginFrame(400f, 200f, 1f, in empty, host);
            FrameBuilder frameN2 = reuseArena.BeginFrame(400f, 200f, 1f, in empty, host);
            _ = frameN2.OpenCol(Style.Default);
            uint nodesBeforeReuse = frameN2.NodeCount;
            int depthBeforeReuse = frameN2.Depth;
            Assert.Equal(stalePingPong.StartOffset, frameN2.Utf8ByteCount);
            using (frameN2.EnterOwnerScope(owner))
            {
                bool threwStaleReuse = false;
                try { _ = frameN2.Button(stalePingPong, key: 4u); }
                catch (InvalidOperationException) { threwStaleReuse = true; }
                Assert.True(threwStaleReuse);
                Assert.Equal(nodesBeforeReuse, frameN2.NodeCount);
                Assert.Equal(depthBeforeReuse, frameN2.Depth);

                // Also verify FrameBuilder.Text rejects the same ping-pong stale handler.
                bool threwStaleText = false;
                try { _ = frameN2.Text(Style.Default, stalePingPong); }
                catch (InvalidOperationException) { threwStaleText = true; }
                Assert.True(threwStaleText);
                Assert.Equal(nodesBeforeReuse, frameN2.NodeCount);
            }

            frameN2.CloseCol();
        }

        // 5. Unowned throw, key == 0 throw, and second root abort.
        {
            FrameBuilder b = arena.BeginFrame(400f, 200f, 1f, in empty, host);
            bool threwUnownedSpan = false;
            try { _ = b.Button("Unowned"u8); }
            catch (InvalidOperationException) { threwUnownedSpan = true; }
            Assert.True(threwUnownedSpan);

            bool threwUnownedInterp = false;
            try { _ = b.Button($"Unowned {1}"); }
            catch (InvalidOperationException) { threwUnownedInterp = true; }
            Assert.True(threwUnownedInterp);
            Assert.Equal(0u, b.NodeCount);
            Assert.Equal(0u, b.Utf8ByteCount);

            using (b.EnterOwnerScope(owner))
            {
                bool threwZeroSpan = false;
                try { _ = b.Button("Zero"u8, key: 0u); }
                catch (ArgumentOutOfRangeException) { threwZeroSpan = true; }
                Assert.True(threwZeroSpan);

                bool threwZeroInterp = false;
                try { _ = b.Button($"Zero {0}", key: 0u); }
                catch (ArgumentOutOfRangeException) { threwZeroInterp = true; }
                Assert.True(threwZeroInterp);

                // Emit first root, then attempt second root via both Button overloads.
                uint firstRoot = b.Box(Style.Default);
                Assert.Equal(0u, firstRoot);
                Assert.Equal(ElementNode.NoneIndex, b.Button("SecondRoot"u8, key: 1u));
                Assert.Equal(ElementNode.NoneIndex, b.Button($"SecondRoot {2}", key: 2u));
                Assert.True(b.Truncated);
                Assert.Equal(1u, b.NodeCount);
                Assert.Equal(0u, b.Utf8ByteCount);
            }
        }
    }

    [Fact]
    public void C8a_MF5_DuplicateTargetDiagnostics_CatchesCollisions_SkipsExclusions_And_ExercisesLinearFallback()
    {
        // DuplicateTargetDiagnostic value semantics.
        var d1 = new DuplicateTargetDiagnostic(new ComponentId(1, 1), 5u, 2u, 4u, ElementKind.Container, ElementKind.Canvas);
        var d2 = new DuplicateTargetDiagnostic(new ComponentId(1, 1), 5u, 2u, 4u, ElementKind.Container, ElementKind.Canvas);
        var d3 = new DuplicateTargetDiagnostic(new ComponentId(1, 1), 6u, 2u, 4u, ElementKind.Container, ElementKind.Canvas);
        Assert.Equal(d1, d2);
        Assert.True(d1 == d2);
        Assert.False(d1 != d2);
        Assert.True(d1.Equals((object)d2));
        Assert.False(d1.Equals("other"));
        Assert.Equal(d1.GetHashCode(), d2.GetHashCode());
        Assert.True(d1 != d3);

        using var arena = new FrameArena();
        var host = new ComponentHost();
        ComponentId ownerA = new(1, 1);
        ComponentId ownerB = new(2, 1);
        InteractionSnapshot empty = default;

        // 1. Clean tree with distinct keys, distinct owners sharing key=1, passive texts/containers,
        //    SentinelComponentId interactive nodes, and DisplayNone nodes must report NO duplicates.
        {
            FrameBuilder b = arena.BeginFrame(400f, 300f, 1f, in empty, host);
            _ = b.OpenCol(Style.Default);
            using (b.EnterOwnerScope(ownerA))
            {
                _ = b.Button("A1"u8, key: 1u);
                _ = b.Button("A2"u8, key: 2u);
                // Passive text & container sharing same (ownerA, 1u) are ignored.
                _ = b.Text(Style.Default, "passive1"u8, ownerA.Value, 1u, InteractionFlags.None, ElementNode.NoEventSlot);
                _ = b.Box(Style.Default, ownerA.Value, 1u, InteractionFlags.None, ElementNode.NoEventSlot);
                // DisplayNone interactive & canvas nodes sharing same (ownerA, 1u) are ignored.
                Style hidden = Style.Default with { Flags = StyleFlags.DisplayNone };
                _ = b.Box(in hidden, ownerA.Value, 1u, InteractionPresets.Button, ElementNode.SimpleEventSlot);
                // SentinelComponentId HUD nodes sharing the same key are ignored.
                _ = b.Box(Style.Default, DiagnosticsOverlayIds.SentinelComponentId, 1u, InteractionPresets.Button, ElementNode.SimpleEventSlot);
                _ = b.Box(Style.Default, DiagnosticsOverlayIds.SentinelComponentId, 1u, InteractionPresets.Button, ElementNode.SimpleEventSlot);
                // Suppressed buttons strip flags & slot so two suppressed default-key buttons do not collide.
                using (b.PushSuppressInteraction())
                {
                    _ = b.Button("ExitingA"u8, key: 1u);
                    _ = b.Button("ExitingB"u8, key: 1u);
                }
            }

            using (b.EnterOwnerScope(ownerB))
            {
                _ = b.Button("B1"u8, key: 1u);
            }

            b.CloseCol();
            Assert.False(TryFindDuplicateReadonly(in b, out DuplicateTargetDiagnostic none));
            Assert.Equal(default, none);
        }

        // 2. Duplicate default-key buttons under same owner are caught.
        {
            FrameBuilder b = arena.BeginFrame(400f, 300f, 1f, in empty, host);
            _ = b.OpenCol(Style.Default);
            uint first;
            uint second;
            using (b.EnterOwnerScope(ownerA))
            {
                first = b.Button("First"u8);
                second = b.Button("Second"u8);
            }

            b.CloseCol();
            Assert.True(b.TryFindDuplicateTarget(out DuplicateTargetDiagnostic dup));
            Assert.Equal(ownerA, dup.OwnerId);
            Assert.Equal(1u, dup.StableKey);
            Assert.Equal(first, dup.FirstNodeIndex);
            Assert.Equal(second, dup.DuplicateNodeIndex);
            Assert.Equal(ElementKind.Container, dup.FirstKind);
            Assert.Equal(ElementKind.Container, dup.DuplicateKind);
        }

        // 3. Duplicate passive Canvas nodes (InteractionMode.None) are caught.
        {
            FrameBuilder b = arena.BeginFrame(400f, 300f, 1f, in empty, host);
            _ = b.OpenCol(Style.Default);
            uint firstCanvas;
            uint secondCanvas;
            using (b.EnterOwnerScope(ownerA))
            {
                Style cs = Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(32f) };
                var c1 = b.Canvas(in cs, InteractionMode.None, key: 5u);
                firstCanvas = c1.NodeIndex;
                c1.Dispose();

                var c2 = b.Canvas(in cs, InteractionMode.None, key: 5u);
                secondCanvas = c2.NodeIndex;
                c2.Dispose();
            }

            b.CloseCol();
            Assert.True(b.TryFindDuplicateTarget(out DuplicateTargetDiagnostic dup));
            Assert.Equal(ownerA, dup.OwnerId);
            Assert.Equal(5u, dup.StableKey);
            Assert.Equal(firstCanvas, dup.FirstNodeIndex);
            Assert.Equal(secondCanvas, dup.DuplicateNodeIndex);
            Assert.Equal(ElementKind.Canvas, dup.FirstKind);
            Assert.Equal(ElementKind.Canvas, dup.DuplicateKind);
        }

        // 4. Dense arena (> 192 tracked targets) exercises linear fallback cleanly for both early & late collisions.
        {
            FrameBuilder b = arena.BeginFrame(400f, 300f, 1f, in empty, host);
            _ = b.OpenCol(Style.Default);
            uint target195Index = ElementNode.NoneIndex;
            uint dup195Index;
            using (b.EnterOwnerScope(ownerA))
            {
                for (uint k = 1u; k <= 210u; k++)
                {
                    uint idx = b.Box(Style.Default, ownerA.Value, k, InteractionPresets.Click, ElementNode.SimpleEventSlot);
                    if (k == 195u)
                    {
                        target195Index = idx;
                    }
                }

                // First confirm 210 unique tracked targets report false.
                Assert.False(b.TryFindDuplicateTarget(out _));

                // Now add a collision against target #195 (both > 192).
                dup195Index = b.Box(Style.Default, ownerA.Value, 195u, InteractionPresets.Click, ElementNode.SimpleEventSlot);
            }

            b.CloseCol();
            Assert.True(b.TryFindDuplicateTarget(out DuplicateTargetDiagnostic dup));
            Assert.Equal(ownerA, dup.OwnerId);
            Assert.Equal(195u, dup.StableKey);
            Assert.Equal(target195Index, dup.FirstNodeIndex);
            Assert.Equal(dup195Index, dup.DuplicateNodeIndex);
        }

        // 5. Dense arena collision against an early target (< 192) after passing 192 tracked targets.
        {
            FrameBuilder b = arena.BeginFrame(400f, 300f, 1f, in empty, host);
            _ = b.OpenCol(Style.Default);
            uint target5Index = ElementNode.NoneIndex;
            uint dup5Index;
            using (b.EnterOwnerScope(ownerA))
            {
                for (uint k = 1u; k <= 200u; k++)
                {
                    uint idx = b.Box(Style.Default, ownerA.Value, k, InteractionPresets.Click, ElementNode.SimpleEventSlot);
                    if (k == 5u)
                    {
                        target5Index = idx;
                    }
                }

                dup5Index = b.Box(Style.Default, ownerA.Value, 5u, InteractionPresets.Click, ElementNode.SimpleEventSlot);
            }

            b.CloseCol();
            Assert.True(b.TryFindDuplicateTarget(out DuplicateTargetDiagnostic dup));
            Assert.Equal(5u, dup.StableKey);
            Assert.Equal(target5Index, dup.FirstNodeIndex);
            Assert.Equal(dup5Index, dup.DuplicateNodeIndex);
        }

        // 5b. Descendants of hidden (DisplayNone) containers — including nested buttons and passive canvases —
        //     must be excluded in BOTH the hash-table fast path and the >192 linear fallback path.
        {
            Style hiddenContainer = Style.Default with { Flags = StyleFlags.DisplayNone };
            Style canvasStyle = Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(32f) };

            // Fast path (<= 192 tracked targets): nested hidden subtree shares keys 1 and 5 with visible siblings.
            FrameBuilder fast = arena.BeginFrame(400f, 300f, 1f, in empty, host);
            _ = fast.OpenCol(Style.Default);
            using (fast.EnterOwnerScope(ownerA))
            {
                _ = fast.OpenCol(in hiddenContainer);
                _ = fast.Button("HiddenBtn"u8, key: 1u);
                _ = fast.OpenBox(Style.Default);
                var hiddenCanvas = fast.Canvas(in canvasStyle, InteractionMode.None, key: 5u);
                hiddenCanvas.Dispose();
                fast.CloseBox();
                fast.CloseCol();

                // Visible siblings reusing keys 1 and 5 must NOT trigger false duplicates.
                _ = fast.Button("VisibleBtn"u8, key: 1u);
                var visibleCanvas = fast.Canvas(in canvasStyle, InteractionMode.None, key: 5u);
                visibleCanvas.Dispose();
            }

            fast.CloseCol();
            Assert.False(fast.TryFindDuplicateTarget(out DuplicateTargetDiagnostic noFastDup));
            Assert.Equal(default, noFastDup);

            // Linear fallback path (> 192 tracked targets): hidden subtree duplicates both early (5) and late (195) keys.
            FrameBuilder dense = arena.BeginFrame(400f, 300f, 1f, in empty, host);
            _ = dense.OpenCol(Style.Default);
            uint visible195Index = ElementNode.NoneIndex;
            uint visibleDup195Index;
            using (dense.EnterOwnerScope(ownerA))
            {
                _ = dense.OpenCol(in hiddenContainer);
                _ = dense.Button("HiddenEarly"u8, key: 5u);
                _ = dense.OpenBox(Style.Default);
                _ = dense.Button("HiddenLate"u8, key: 195u);
                var hiddenDenseCanvas = dense.Canvas(in canvasStyle, InteractionMode.None, key: 205u);
                hiddenDenseCanvas.Dispose();
                dense.CloseBox();
                dense.CloseCol();

                for (uint k = 1u; k <= 204u; k++)
                {
                    uint idx = dense.Box(Style.Default, ownerA.Value, k, InteractionPresets.Click, ElementNode.SimpleEventSlot);
                    if (k == 195u)
                    {
                        visible195Index = idx;
                    }
                }

                var visibleDenseCanvas = dense.Canvas(in canvasStyle, InteractionMode.None, key: 205u);
                visibleDenseCanvas.Dispose();

                // Zero visible duplicates despite 3 hidden descendants colliding with keys 5, 195, and 205.
                Assert.False(dense.TryFindDuplicateTarget(out _));

                // Adding a real visible duplicate of key 195 must report visible195Index (NOT the hidden button!).
                visibleDup195Index = dense.Box(Style.Default, ownerA.Value, 195u, InteractionPresets.Click, ElementNode.SimpleEventSlot);
            }

            dense.CloseCol();
            Assert.True(dense.TryFindDuplicateTarget(out DuplicateTargetDiagnostic denseDup));
            Assert.Equal(195u, denseDup.StableKey);
            Assert.Equal(visible195Index, denseDup.FirstNodeIndex);
            Assert.Equal(visibleDup195Index, denseDup.DuplicateNodeIndex);
        }

        // 5c. Nonzero-offset partial arena slices:
        //     - Exact reviewer reproduction: 2-arg TryFind(arena.ActiveNodes[1..]) MUST NOT skip visible siblings.
        //     - Explicit baseNodeIndex overload resolves absolute links, excludes nested DisplayNone descendants,
        //       handles >192 tracked targets, and allocates 0 B on the managed heap across both paths.
        {
            Style hiddenContainer = Style.Default with { Flags = StyleFlags.DisplayNone };
            Style canvasStyle = Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(32f) };

            // Exact reproduction: 0=root, 1=box(key 7), 2=box(key 7), 3=passive text.
            FrameBuilder repro = arena.BeginFrame(400f, 300f, 1f, in empty, host);
            _ = repro.OpenCol(Style.Default);
            uint box1 = repro.Box(Style.Default, ownerA.Value, 7u, InteractionPresets.Click, ElementNode.SimpleEventSlot);
            uint box2 = repro.Box(Style.Default, ownerA.Value, 7u, InteractionPresets.Click, ElementNode.SimpleEventSlot);
            _ = repro.Text(Style.Default, "passive"u8);
            repro.CloseCol();

            ReadOnlySpan<ElementNode> shifted = arena.ActiveNodes.Slice(1);
            Assert.True(DuplicateTargetDiagnostics.TryFind(shifted, out DuplicateTargetDiagnostic flatDup));
            Assert.Equal(ownerA, flatDup.OwnerId);
            Assert.Equal(7u, flatDup.StableKey);
            Assert.Equal(0u, flatDup.FirstNodeIndex);
            Assert.Equal(1u, flatDup.DuplicateNodeIndex);

            Assert.True(DuplicateTargetDiagnostics.TryFind(shifted, baseNodeIndex: 1u, out DuplicateTargetDiagnostic offsetDup));
            Assert.Equal(ownerA, offsetDup.OwnerId);
            Assert.Equal(7u, offsetDup.StableKey);
            Assert.Equal(box1, offsetDup.FirstNodeIndex);
            Assert.Equal(box2, offsetDup.DuplicateNodeIndex);

            // Nonzero-offset slice with nested hidden descendants (buttons + passive canvas).
            FrameBuilder hiddenSlice = arena.BeginFrame(400f, 300f, 1f, in empty, host);
            _ = hiddenSlice.OpenCol(Style.Default);
            using (hiddenSlice.EnterOwnerScope(ownerA))
            {
                _ = hiddenSlice.OpenCol(in hiddenContainer);
                _ = hiddenSlice.Button("HiddenSliceBtn"u8, key: 1u);
                _ = hiddenSlice.OpenBox(Style.Default);
                var hiddenSliceCanvas = hiddenSlice.Canvas(in canvasStyle, InteractionMode.None, key: 5u);
                hiddenSliceCanvas.Dispose();
                hiddenSlice.CloseBox();
                hiddenSlice.CloseCol();

                _ = hiddenSlice.Button("VisibleSliceBtn"u8, key: 1u);
                var visibleSliceCanvas = hiddenSlice.Canvas(in canvasStyle, InteractionMode.None, key: 5u);
                visibleSliceCanvas.Dispose();
            }

            hiddenSlice.CloseCol();
            ReadOnlySpan<ElementNode> hiddenSubSlice = arena.ActiveNodes.Slice(1);
            Assert.False(DuplicateTargetDiagnostics.TryFind(hiddenSubSlice, baseNodeIndex: 1u, out _));

            // Partial slice exceeding 192 tracked targets (with hidden subtree + visible late collision) + 0 B GC check.
            FrameBuilder denseSlice = arena.BeginFrame(400f, 300f, 1f, in empty, host);
            _ = denseSlice.OpenCol(Style.Default);
            uint denseVis195 = ElementNode.NoneIndex;
            uint denseDup195;
            using (denseSlice.EnterOwnerScope(ownerA))
            {
                _ = denseSlice.OpenCol(in hiddenContainer);
                _ = denseSlice.Button("HiddenDenseSlice"u8, key: 195u);
                denseSlice.CloseCol();

                for (uint k = 1u; k <= 200u; k++)
                {
                    uint idx = denseSlice.Box(Style.Default, ownerA.Value, k, InteractionPresets.Click, ElementNode.SimpleEventSlot);
                    if (k == 195u)
                    {
                        denseVis195 = idx;
                    }
                }

                denseDup195 = denseSlice.Box(Style.Default, ownerA.Value, 195u, InteractionPresets.Click, ElementNode.SimpleEventSlot);
            }

            denseSlice.CloseCol();
            ReadOnlySpan<ElementNode> denseSubSlice = arena.ActiveNodes.Slice(1);
            Assert.True(DuplicateTargetDiagnostics.TryFind(denseSubSlice, baseNodeIndex: 1u, out DuplicateTargetDiagnostic denseSliceDup));
            Assert.Equal(195u, denseSliceDup.StableKey);
            Assert.Equal(denseVis195, denseSliceDup.FirstNodeIndex);
            Assert.Equal(denseDup195, denseSliceDup.DuplicateNodeIndex);

            // Warmed 0 B managed GC across both flat-fallback (2-arg) and baseNodeIndex topology-aware (3-arg) partial scans.
            for (int w = 0; w < 4; w++)
            {
                _ = DuplicateTargetDiagnostics.TryFind(denseSubSlice, out _);
                _ = DuplicateTargetDiagnostics.TryFind(denseSubSlice, baseNodeIndex: 1u, out _);
            }

            long beforeSliceScan = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 16; i++)
            {
                _ = DuplicateTargetDiagnostics.TryFind(denseSubSlice, out _);
                _ = DuplicateTargetDiagnostics.TryFind(denseSubSlice, baseNodeIndex: 1u, out _);
            }

            long sliceScanDelta = GC.GetAllocatedBytesForCurrentThread() - beforeSliceScan;
            Assert.Equal(0L, sliceScanDelta);
        }

        // 6. Lifecycle guards: EnsureActive rejects default, stale, and active-CanvasScope builders.
        {
            FrameBuilder defaultBuilder = default;
            bool threwDefault = false;
            try { _ = defaultBuilder.TryFindDuplicateTarget(out _); }
            catch (InvalidOperationException) { threwDefault = true; }
            Assert.True(threwDefault);

            FrameBuilder stale = arena.BeginFrame(200f, 100f, 1f, in empty, host);
            FrameBuilder live = arena.BeginFrame(200f, 100f, 1f, in empty, host);
            bool threwStale = false;
            try { _ = stale.TryFindDuplicateTarget(out _); }
            catch (InvalidOperationException) { threwStale = true; }
            Assert.True(threwStale);

            _ = live.OpenCol(Style.Default);
            using (live.EnterOwnerScope(ownerA))
            {
                Style cs = Style.Default with { Width = Dimension.Px(50f), Height = Dimension.Px(50f) };
                var scope = live.Canvas(in cs, InteractionMode.None, key: 1u);
                try
                {
                    bool threwInCanvas = false;
                    try { _ = live.TryFindDuplicateTarget(out _); }
                    catch (InvalidOperationException) { threwInCanvas = true; }
                    Assert.True(threwInCanvas);
                }
                finally
                {
                    scope.Dispose();
                }
            }

            live.CloseCol();
        }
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
    public void C8a_MF7_M16Probe4_StructuralVisualSeparation_InputModalityMemoization_And_LosslessStyleOverride()
    {
        // 1. Structural vs visual helper separation.
        Style pointerStruct = FrameBuilder.BuildButtonStructuralDefaults(isTouch: false);
        Assert.Equal(Dimension.Px(36f), pointerStruct.MinHeight);
        Assert.Equal(Dimension.Auto, pointerStruct.MinWidth);
        Assert.Equal(0f, pointerStruct.FlexShrink);
        Assert.Equal(new Edges(8f, 14f, 8f, 14f), pointerStruct.Padding);
        Assert.Equal(ColorToken.Transparent, pointerStruct.Background);
        Assert.Equal(0f, pointerStruct.BorderWidth);

        Style touchStruct = FrameBuilder.BuildButtonStructuralDefaults(isTouch: true);
        Assert.Equal(Dimension.Px(44f), touchStruct.MinHeight);
        Assert.Equal(Dimension.Px(44f), touchStruct.MinWidth);
        Assert.Equal(0f, touchStruct.FlexShrink);
        Assert.Equal(new Edges(8f, 14f, 8f, 14f), touchStruct.Padding);

        Style composed = touchStruct;
        InteractionState resting = default;
        FrameBuilder.ApplyButtonVisualDefaults(ref composed, out Style labelStyle, in resting);
        Assert.Equal(Dimension.Px(44f), composed.MinHeight);
        Assert.Equal(Dimension.Px(44f), composed.MinWidth);
        Assert.Equal(0f, composed.FlexShrink);
        Assert.Equal(1f, composed.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.BorderSubtle), composed.BorderColor);
        Assert.Equal(Corners.All(8f), composed.BorderRadius);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Surface), composed.Background);
        Assert.Equal(13f, labelStyle.FontSize);
        Assert.Equal(600, labelStyle.FontWeight);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.TextPrimary), labelStyle.TextColor);

        // 2. Lossless StyleOverride composition: p-4 + px-5 + border-0 + bg-transparent preserves touch minima & focus ring.
        Style p4Values = Style.Default with { Padding = Edges.All(16f) };
        var p4 = new StyleOverride(
            in p4Values,
            StyleOverrideMask.PaddingTop | StyleOverrideMask.PaddingRight | StyleOverrideMask.PaddingBottom | StyleOverrideMask.PaddingLeft);
        p4.ApplyTo(ref composed);

        Style localValues = Style.Default with
        {
            Padding = new Edges(0f, 20f, 0f, 20f),
            BorderWidth = 0f,
            Background = ColorToken.Transparent,
        };
        var localPatch = new StyleOverride(
            in localValues,
            StyleOverrideMask.PaddingLeft |
            StyleOverrideMask.PaddingRight |
            StyleOverrideMask.BorderWidth |
            StyleOverrideMask.Background);
        localPatch.ApplyTo(ref composed);

        Assert.Equal(16f, composed.Padding.Top);
        Assert.Equal(16f, composed.Padding.Bottom);
        Assert.Equal(20f, composed.Padding.Left);
        Assert.Equal(20f, composed.Padding.Right);
        Assert.Equal(0f, composed.BorderWidth);
        Assert.Equal(ColorToken.Transparent, composed.Background);
        Assert.Equal(Dimension.Px(44f), composed.MinWidth);
        Assert.Equal(Dimension.Px(44f), composed.MinHeight);
        Assert.Equal(0f, composed.FlexShrink);
        Assert.Equal(Corners.All(8f), composed.BorderRadius);

        // Emitting patched button while focused preserves automatic focus ring.
        using (var patchArena = new FrameArena())
        {
            var patchHost = new ComponentHost { FocusRingMode = FocusRingMode.KeyboardOnly };
            ComponentId owner = new(9, 1);
            var focusedSnap = new InteractionSnapshot(0u, 0u, 0u, 0u, owner.Value, 1u, isKeyboardFocus: true);
            FrameBuilder pb = patchArena.BeginFrame(300f, 100f, 1f, in focusedSnap, patchHost, InputModality.Touch);
            uint idx = pb.OpenButton(in composed, owner.Value, 1u, InteractionPresets.Button, ElementNode.SimpleEventSlot, applyDefaultFocusRing: true);
            pb.CloseButton();
            ElementNode node = patchArena.ActiveNodes[(int)idx];
            Assert.Equal(ColorToken.Transparent, node.Style.Background);
            Assert.Equal(0f, node.Style.BorderWidth);
            Assert.Equal(Dimension.Px(44f), node.Style.MinWidth);
            Assert.Equal(Dimension.Px(44f), node.Style.MinHeight);
            Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), node.Style.ShadowColor);
            Assert.Equal(2f, node.Style.ShadowSpread);
        }

        // 3. Memoization invalidation on Pointer <-> Touch InputModality switch via cascaded ViewportInfo.
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var parent = new MemoizedButtonParent();
        ComponentId parentId = host.MountRoot(parent);
        parent.ChildId = host.MountChild(parentId, 1u, 1u, parent.Child);
        InteractionSnapshot empty = default;

        // Frame 1 (Pointer): miss -> 36px height, Auto min-width.
        FrameBuilder f1 = arena.BeginFrame(500f, 300f, 1f, in empty, host, InputModality.Pointer);
        host.RenderRoot(ref f1, parentId);
        Assert.Equal(1, parent.Child.RenderCount);
        ElementNode ptrBtn = arena.ActiveNodes[(int)parent.Child.LastButtonNodeIndex];
        Assert.Equal(Dimension.Px(36f), ptrBtn.Style.MinHeight);
        Assert.Equal(Dimension.Auto, ptrBtn.Style.MinWidth);

        // Frame 2 (Pointer): steady-state memoization hit.
        FrameBuilder f2 = arena.BeginFrame(500f, 300f, 1f, in empty, host, InputModality.Pointer);
        host.RenderRoot(ref f2, parentId);
        Assert.Equal(1, parent.Child.RenderCount);
        Assert.True(host.LastFrameMemoHitCount >= 1);

        // Frame 3 (Touch): ViewportInfo cascade invalidates memoized button -> 44x44.
        FrameBuilder f3 = arena.BeginFrame(500f, 300f, 1f, in empty, host, InputModality.Touch);
        host.RenderRoot(ref f3, parentId);
        Assert.Equal(2, parent.Child.RenderCount);
        ElementNode touchBtn = arena.ActiveNodes[(int)parent.Child.LastButtonNodeIndex];
        Assert.Equal(Dimension.Px(44f), touchBtn.Style.MinHeight);
        Assert.Equal(Dimension.Px(44f), touchBtn.Style.MinWidth);

        // Frame 4 (Touch): memoization hit again.
        FrameBuilder f4 = arena.BeginFrame(500f, 300f, 1f, in empty, host, InputModality.Touch);
        host.RenderRoot(ref f4, parentId);
        Assert.Equal(2, parent.Child.RenderCount);
        Assert.True(host.LastFrameMemoHitCount >= 1);

        // Frame 5 (Pointer): invalidates back to 36px / Auto.
        FrameBuilder f5 = arena.BeginFrame(500f, 300f, 1f, in empty, host, InputModality.Pointer);
        host.RenderRoot(ref f5, parentId);
        Assert.Equal(3, parent.Child.RenderCount);
        ElementNode backPtrBtn = arena.ActiveNodes[(int)parent.Child.LastButtonNodeIndex];
        Assert.Equal(Dimension.Px(36f), backPtrBtn.Style.MinHeight);
        Assert.Equal(Dimension.Auto, backPtrBtn.Style.MinWidth);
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

    [Fact]
    public void LaneCShowcasePage_RendersAndDispatchesCleanly_OwnedAndRejectsOwnerless()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var page = new LaneCShowcasePage();
        ComponentId id = host.MountRoot(page);
        InteractionSnapshot empty = default;

        // 1. Owned root path via host.RenderRoot (establishes OwnerId == id).
        FrameBuilder bRoot = arena.BeginFrame(800f, 500f, 1f, in empty, host);
        host.RenderRoot(ref bRoot, id);
        Assert.False(page.LastHadDuplicateTarget);
        Assert.True(bRoot.NodeCount > 0u);

        // Dispatch counter, stepper, disabled-sample (ignored while disabled), toggle, and duplicate demo.
        var clickCounter = new UiEvent(UiEventKind.Click, stableKey: LaneCShowcasePage.CounterKey);
        var clickUp = new UiEvent(UiEventKind.Click, stableKey: LaneCShowcasePage.StepUpKey);
        var clickDown = new UiEvent(UiEventKind.Click, stableKey: LaneCShowcasePage.StepDownKey);
        var clickDisabled = new UiEvent(UiEventKind.Click, stableKey: LaneCShowcasePage.DisabledSampleKey);
        var clickToggleDisabled = new UiEvent(UiEventKind.Click, stableKey: LaneCShowcasePage.ToggleDisabledKey);
        var clickToggleDup = new UiEvent(UiEventKind.Click, stableKey: LaneCShowcasePage.ToggleDuplicateDemoKey);

        Assert.True(host.DispatchEvent(id, ElementNode.SimpleEventSlot, in clickCounter));
        Assert.Equal(1, page.Counter);
        Assert.True(host.DispatchEvent(id, ElementNode.SimpleEventSlot, in clickUp));
        Assert.Equal(11, page.StepperValue);
        Assert.True(host.DispatchEvent(id, ElementNode.SimpleEventSlot, in clickDown));
        Assert.Equal(10, page.StepperValue);
        Assert.True(host.DispatchEvent(id, ElementNode.SimpleEventSlot, in clickDisabled));
        Assert.Equal(0, page.DisabledSampleClicks);
        Assert.True(host.DispatchEvent(id, ElementNode.SimpleEventSlot, in clickToggleDisabled));
        Assert.False(page.SampleDisabled);
        Assert.True(host.DispatchEvent(id, ElementNode.SimpleEventSlot, in clickDisabled));
        Assert.Equal(1, page.DisabledSampleClicks);

        // Toggle duplicate demo on -> TryFindDuplicateTarget detects ToggleDuplicateDemoKey.
        Assert.True(host.DispatchEvent(id, ElementNode.SimpleEventSlot, in clickToggleDup));
        FrameBuilder bDupRoot = arena.BeginFrame(800f, 500f, 1f, in empty, host);
        host.RenderRoot(ref bDupRoot, id);
        Assert.True(page.LastHadDuplicateTarget);
        Assert.Equal(id, page.LastDuplicateDiagnostic.OwnerId);
        Assert.Equal(LaneCShowcasePage.ToggleDuplicateDemoKey, page.LastDuplicateDiagnostic.StableKey);

        // Toggle duplicate demo off.
        Assert.True(host.DispatchEvent(id, ElementNode.SimpleEventSlot, in clickToggleDup));

        // 2. Direct RenderOwned path exercises live GetInteraction + Button overloads under hover snapshot.
        var hoverUpSnap = new InteractionSnapshot(
            hoveredComponentId: id.Value,
            hoveredStableKey: LaneCShowcasePage.StepUpKey,
            pressedComponentId: 0u,
            pressedStableKey: 0u,
            focusedComponentId: 0u,
            focusedStableKey: 0u);
        FrameBuilder bOwned = arena.BeginFrame(800f, 500f, 1f, in hoverUpSnap, host);
        bOwned.RenderOwned(page, id);
        Assert.False(page.LastHadDuplicateTarget);
        Assert.True(bOwned.NodeCount > 0u);

        // Toggle duplicate demo on in owned mode.
        Assert.True(host.DispatchEvent(id, ElementNode.SimpleEventSlot, in clickToggleDup));
        FrameBuilder bOwnedDup = arena.BeginFrame(800f, 500f, 1f, in hoverUpSnap, host);
        bOwnedDup.RenderOwned(page, id);
        Assert.True(page.LastHadDuplicateTarget);
        Assert.Equal(id, page.LastDuplicateDiagnostic.OwnerId);
        Assert.Equal(LaneCShowcasePage.ToggleDuplicateDemoKey, page.LastDuplicateDiagnostic.StableKey);

        // 3. Direct ownerless Render(ref b) outside an owner scope throws InvalidOperationException.
        FrameBuilder bUnowned = arena.BeginFrame(800f, 500f, 1f, in empty, host);
        Assert.Equal(ComponentId.None, bUnowned.OwnerId);
        bool threwOwnerless = false;
        try
        {
            page.Render(ref bUnowned);
        }
        catch (InvalidOperationException)
        {
            threwOwnerless = true;
        }

        Assert.True(threwOwnerless);
    }
}
