using Xunit;

namespace Ravia.Runtime.Tests;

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
    private static InteractionState QueryInteractionReadonly(in FrameBuilder fb, uint key) =>
        fb.GetInteraction(key);

    private static bool TryFindDuplicateReadonly(in FrameBuilder fb, out DuplicateTargetDiagnostic diag) =>
        fb.TryFindDuplicateTarget(out diag);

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
}
