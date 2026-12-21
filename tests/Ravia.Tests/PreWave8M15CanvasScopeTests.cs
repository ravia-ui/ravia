using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// <c>M15.0</c> tests for live <see cref="FrameBuilder.Canvas"/> and <see cref="CanvasScope"/>
/// (<c>MT4</c>, <c>MT7</c>): <c>[UnscopedRef]</c> on <c>scoped ref</c>, copy-divergence rejection,
/// interleaved builder / <see cref="ArenaInterpolatedStringHandler"/> rejection, <see cref="ErrorBoundary"/>
/// fault unlocking, two passive measured targets, balanced <see cref="ElementNode.NoneIndex"/> failed opens,
/// external non-friend Roslyn execution inside an owned scope, and <c>0 B</c> steady-state GC.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class PreWave8M15CanvasScopeTests
{
    private sealed class ScopedCanvasComponent : RaviaComponent
    {
        public InteractionMode Mode { get; set; } = InteractionMode.None;
        public float LastWidth { get; private set; }
        public float LastHeight { get; private set; }
        public uint LastNodeIndex { get; private set; } = ElementNode.NoneIndex;
        public bool LastIsOpen { get; private set; }
        public bool LastTruncated { get; private set; }
        public uint LastEmittedCommands { get; private set; }
        public CanvasBudget LastRemainingBudget { get; private set; }
        public int DrawCounter { get; set; } = 7;

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            _ = selfId;
            _ = b.OpenCol(Style.Default);
            try
            {
                Style style = Style.Default with { Width = Dimension.Px(180f), Height = Dimension.Px(72f) };
                var c = b.Canvas(in style, Mode, key: 1u);
                try
                {
                    LastIsOpen = c.IsOpen;
                    LastWidth = c.Width;
                    LastHeight = c.Height;
                    LastNodeIndex = c.NodeIndex;
                    if (c.IsOpen && c.RemainingBudget.CanFit(commands: 3u, utf8Bytes: 16u))
                    {
                        c.FillRect(0f, 0f, c.Width, c.Height, ColorToken.FromRgba(37, 99, 235, 255));
                        c.DrawText(4f, 4f, c.Width, 12f, ColorToken.FromRgba(255, 255, 255, 255), "Span"u8);
                        c.DrawText(4f, 20f, c.Width, 12f, ColorToken.FromRgba(255, 255, 255, 255), $"N={DrawCounter}");
                    }

                    LastRemainingBudget = c.RemainingBudget;
                    LastEmittedCommands = c.EmittedCommandCount;
                    LastTruncated = c.Truncated;
                }
                finally
                {
                    c.Dispose();
                }
            }
            finally
            {
                b.CloseCol();
            }
        }
    }

    private sealed class DualPassiveMeasuredCanvasComponent : RaviaComponent
    {
        public float WidthA { get; private set; }
        public float HeightA { get; private set; }
        public float WidthB { get; private set; }
        public float HeightB { get; private set; }

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            _ = selfId;
            _ = b.OpenRow(Style.Default);
            try
            {
                Style styleA = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(40f) };
                var ca = b.Canvas(in styleA, InteractionMode.None, key: 1u);
                try
                {
                    WidthA = ca.Width;
                    HeightA = ca.Height;
                    ca.FillRect(0f, 0f, ca.Width, ca.Height, ColorToken.FromRgba(16, 185, 129, 255));
                }
                finally
                {
                    ca.Dispose();
                }

                Style styleB = Style.Default with { Width = Dimension.Px(260f), Height = Dimension.Px(90f) };
                var cb = b.Canvas(in styleB, InteractionMode.None, key: 2u);
                try
                {
                    WidthB = cb.Width;
                    HeightB = cb.Height;
                    cb.FillRect(0f, 0f, cb.Width, cb.Height, ColorToken.FromRgba(245, 158, 11, 255));
                }
                finally
                {
                    cb.Dispose();
                }
            }
            finally
            {
                b.CloseRow();
            }
        }
    }

    private sealed class ThrowingUnclosedCanvasChild : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            _ = selfId;
            Style style = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(50f) };
            // Deliberately omit finally/Dispose to prove ErrorBoundary value-copy rollback unlocks FrameBuilderState.
            var c = b.Canvas(in style, InteractionMode.None, key: 1u);
            c.FillRect(0f, 0f, 10f, 10f, ColorToken.FromRgba(255, 0, 0, 255));
            throw new InvalidOperationException("Boom inside open CanvasScope");
        }
    }

    [Theory]
    [InlineData(InteractionMode.None, InteractionFlags.None, ElementNode.NoEventSlot)]
    [InlineData(
        InteractionMode.Click,
        InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
        ElementNode.SimpleEventSlot)]
    [InlineData(
        InteractionMode.Drag,
        InteractionFlags.PointerCapture | InteractionFlags.PointerMove | InteractionFlags.Focusable | InteractionFlags.KeyInput | InteractionFlags.Hoverable,
        ElementNode.SimpleEventSlot)]
    public void MT4_CanvasScope_InteractionModePresets_And_InvalidEnumRejection(
        InteractionMode mode,
        InteractionFlags expectedFlags,
        ushort expectedSlot)
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var comp = new ScopedCanvasComponent { Mode = mode };
        ComponentId id = host.MountRoot(comp);

        InteractionSnapshot empty = default;
        FrameBuilder b = arena.BeginFrame(400f, 300f, 1f, in empty, host);
        b.RenderOwned(comp, id);

        Assert.True(comp.LastIsOpen);
        Assert.False(comp.LastTruncated);
        Assert.Equal(3u, comp.LastEmittedCommands);
        Assert.Equal(180f, comp.LastWidth);
        Assert.Equal(72f, comp.LastHeight);

        ElementNode node = arena.ActiveNodes[(int)comp.LastNodeIndex];
        Assert.Equal(ElementKind.Canvas, node.Kind);
        Assert.Equal(id.Value, node.ComponentId);
        Assert.Equal(1u, node.StableKey);
        Assert.Equal(expectedFlags, node.InteractionFlags);
        Assert.Equal(expectedSlot, node.EventSlotId);

        // Invalid InteractionMode throws ArgumentOutOfRangeException before writing any node.
        FrameBuilder b2 = arena.BeginFrame(400f, 300f, 1f, in empty, host);
        _ = b2.OpenCol(Style.Default);
        using (b2.EnterOwnerScope(id))
        {
            uint nodesBefore = b2.NodeCount;
            bool threw = false;
            try
            {
                Style s = Style.Default with { Width = Dimension.Px(50f), Height = Dimension.Px(50f) };
                var bad = b2.Canvas(in s, (InteractionMode)99, key: 1u);
                bad.Dispose();
            }
            catch (ArgumentOutOfRangeException)
            {
                threw = true;
            }

            Assert.True(threw);
            Assert.Equal(nodesBefore, b2.NodeCount);
        }

        b2.CloseCol();
    }

    [Fact]
    public void MT4_CanvasScope_CopyDivergence_StaleInterpolatedDrawText_And_DoubleDisposeSafety()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        ComponentId owner = new(1, 1);

        InteractionSnapshot empty = default;
        FrameBuilder b = arena.BeginFrame(400f, 300f, 1f, in empty, host);
        _ = b.OpenCol(Style.Default);
        using (b.EnterOwnerScope(owner))
        {
            Style style = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(60f) };
            var live = b.Canvas(in style, InteractionMode.None, key: 1u);
            var staleCopy = live;

            // Advance live handle; staleCopy now has an outdated mutation revision.
            live.FillRect(0f, 0f, 20f, 20f, ColorToken.FromRgba(255, 0, 0, 255));
            uint utf8Before = live.RemainingBudget.RemainingUtf8Bytes;
            Assert.Equal(default(CanvasBudget), staleCopy.RemainingBudget);

            // 1. Stale copy FillRect throws before mutation.
            bool threwFill = false;
            try { staleCopy.FillRect(0f, 0f, 10f, 10f, ColorToken.FromRgba(0, 255, 0, 255)); }
            catch (InvalidOperationException) { threwFill = true; }
            Assert.True(threwFill);

            // 2. Stale copy DrawText(span) throws before mutation.
            bool threwSpan = false;
            try { staleCopy.DrawText(0f, 0f, 80f, 12f, ColorToken.FromRgba(255, 255, 255, 255), "nope"u8); }
            catch (InvalidOperationException) { threwSpan = true; }
            Assert.True(threwSpan);

            // 3. Stale copy interpolated DrawText throws inside handler ctor BEFORE writing a single UTF-8 byte.
            bool threwInterp = false;
            try { staleCopy.DrawText(0f, 0f, 80f, 12f, ColorToken.FromRgba(255, 255, 255, 255), $"nope-{123}"); }
            catch (InvalidOperationException) { threwInterp = true; }
            Assert.True(threwInterp);
            Assert.Equal(utf8Before, live.RemainingBudget.RemainingUtf8Bytes);

            // 4. Stale copy Dispose throws without committing or unlocking live handle.
            bool threwDispose = false;
            try { staleCopy.Dispose(); }
            catch (InvalidOperationException) { threwDispose = true; }
            Assert.True(threwDispose);

            // Live handle remains completely uncorrupted and commits cleanly once.
            live.DrawText(2f, 2f, 80f, 12f, ColorToken.FromRgba(255, 255, 255, 255), $"ok-{42}");
            var secondCopyAfterMutate = live;
            var firstScopeCopy = live;
            live.Dispose();

            Assert.Equal(default(CanvasBudget), live.RemainingBudget);
            Assert.Equal(default(CanvasBudget), secondCopyAfterMutate.RemainingBudget);

            // Double-dispose on the SAME variable is an idempotent no-op.
            live.Dispose();

            // Default CanvasScope dispose is a safe no-op.
            CanvasScope defaultScope = default;
            Assert.False(defaultScope.IsOpen);
            Assert.Equal(ElementNode.NoneIndex, defaultScope.NodeIndex);
            Assert.Equal(default(CanvasBudget), defaultScope.RemainingBudget);
            defaultScope.Dispose();

            // Disposing a copy captured before live.Dispose() throws and never commits a second time.
            uint cmdsAfterFirst = b.CanvasCommandCount;
            bool threwAfterClose = false;
            try { secondCopyAfterMutate.Dispose(); }
            catch (InvalidOperationException) { threwAfterClose = true; }
            Assert.True(threwAfterClose);
            Assert.Equal(cmdsAfterFirst, b.CanvasCommandCount);

            // Copy from the FIRST scope cannot read budget, mutate, or close a LATER second scope.
            var later = b.Canvas(in style, InteractionMode.None, key: 2u);
            Assert.Equal(default(CanvasBudget), firstScopeCopy.RemainingBudget);
            Assert.NotEqual(default(CanvasBudget), later.RemainingBudget);
            bool threwCrossScopeFill = false;
            try { firstScopeCopy.FillRect(0f, 0f, 10f, 10f, ColorToken.FromRgba(0, 0, 255, 255)); }
            catch (InvalidOperationException) { threwCrossScopeFill = true; }
            Assert.True(threwCrossScopeFill);

            bool threwCrossScopeDispose = false;
            try { firstScopeCopy.Dispose(); }
            catch (InvalidOperationException) { threwCrossScopeDispose = true; }
            Assert.True(threwCrossScopeDispose);

            // Later scope remains live and commits cleanly.
            later.FillRect(0f, 0f, 10f, 10f, ColorToken.FromRgba(0, 0, 255, 255));
            later.Dispose();
        }

        b.CloseCol();
        Assert.Equal(3u, arena.CanvasCommandCount);
    }

    [Fact]
    public void MT4_CanvasScope_InterleavedBuilderWrites_NestedOpens_And_OwnerSwitch_AreRejected()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        ComponentId ownerA = new(1, 1);
        ComponentId ownerB = new(2, 1);

        InteractionSnapshot empty = default;
        FrameBuilder b = arena.BeginFrame(400f, 300f, 1f, in empty, host);
        _ = b.OpenCol(Style.Default);
        using (b.EnterOwnerScope(ownerA))
        {
            FrameBuilder builderCopyBeforeCanvas = b;
            Style style = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(60f) };
            var c = b.Canvas(in style, InteractionMode.None, key: 1u);
            try
            {
                uint nodesBefore = b.NodeCount;
                uint utf8Before = b.Utf8ByteCount;

                // Competing Box write rejected.
                bool threwBox = false;
                try { _ = b.Box(Style.Default); }
                catch (InvalidOperationException) { threwBox = true; }
                Assert.True(threwBox);

                // Competing Text(span) write rejected.
                bool threwSpanText = false;
                try { _ = b.Text(Style.Default, "interleaved"u8); }
                catch (InvalidOperationException) { threwSpanText = true; }
                Assert.True(threwSpanText);

                // Competing interpolated Text($"...") rejected in ArenaInterpolatedStringHandler ctor.
                bool threwInterp = false;
                try { _ = b.Text(Style.Default, $"interleaved-{99}"); }
                catch (InvalidOperationException) { threwInterp = true; }
                Assert.True(threwInterp);

                // Competing Fluent interpolated Text rejected in FluentFrameBuilder handler ctor.
                bool threwFluent = false;
                try { _ = b.Fluent(ownerA).Text(Style.Default, $"fluent-{99}"); }
                catch (InvalidOperationException) { threwFluent = true; }
                Assert.True(threwFluent);

                // Competing nested CanvasScope open rejected.
                bool threwNested = false;
                try
                {
                    var nested = b.Canvas(in style, InteractionMode.None, key: 2u);
                    nested.Dispose();
                }
                catch (InvalidOperationException)
                {
                    threwNested = true;
                }

                Assert.True(threwNested);

                // Competing raw BeginCanvas / CommitCanvasCommands rejected.
                bool threwRawBegin = false;
                try
                {
                    _ = b.BeginCanvas(in style, out _, out _, out _);
                }
                catch (InvalidOperationException)
                {
                    threwRawBegin = true;
                }

                Assert.True(threwRawBegin);

                bool threwRawCommit = false;
                try
                {
                    b.CommitCanvasCommands(0u, default);
                }
                catch (InvalidOperationException)
                {
                    threwRawCommit = true;
                }

                Assert.True(threwRawCommit);

                // Competing TryAttachGradient write rejected (prevents _gradientCount interleaving).
                GradientSpec grad = GradientSpec.Linear(90f, ColorToken.FromRgba(255, 0, 0, 255), ColorToken.FromRgba(0, 0, 255, 255));
                bool threwGrad = false;
                try { _ = b.TryAttachGradient(0u, in grad); }
                catch (InvalidOperationException) { threwGrad = true; }
                Assert.True(threwGrad);

                // Competing diagnostics-override OpenRow / OpenCol / OpenButton rejected BEFORE mutating gradients/visualEffects.
                StyleOverride diagGradPatch = StyleOverride.Empty.WithGradient(in grad);
                host.SetDiagnosticsStyleOverride(ownerA, 777u, in diagGradPatch);

                bool threwDiagRow = false;
                try { _ = b.OpenRow(Style.Default, ownerA.Value, 777u); }
                catch (InvalidOperationException) { threwDiagRow = true; }
                Assert.True(threwDiagRow);

                bool threwDiagCol = false;
                try { _ = b.OpenCol(Style.Default, ownerA.Value, 777u); }
                catch (InvalidOperationException) { threwDiagCol = true; }
                Assert.True(threwDiagCol);

                bool threwDiagBtn = false;
                try { _ = b.OpenButton(FrameBuilder.ButtonDefaultStyle, ownerA.Value, 777u); }
                catch (InvalidOperationException) { threwDiagBtn = true; }
                Assert.True(threwDiagBtn);

                // Competing side-table & scope mutators rejected before touching arena or host tables.
                bool threwNodeExt = false;
                try { _ = b.TryAttachNodeExt(0u, NodeExt.Default); }
                catch (InvalidOperationException) { threwNodeExt = true; }
                Assert.True(threwNodeExt);

                bool threwSelHighlight = false;
                try { _ = b.AddSelectionHighlight(0u, 0, 1, ColorToken.FromRgba(255, 255, 0, 128)); }
                catch (InvalidOperationException) { threwSelHighlight = true; }
                Assert.True(threwSelHighlight);

                bool threwAspect = false;
                try { _ = b.TryAttachCustomAspectRatio(0u, 1.5f); }
                catch (InvalidOperationException) { threwAspect = true; }
                Assert.True(threwAspect);

                bool threwCrop = false;
                try { _ = b.TryAttachImageCrop(0u, new ImageCrop(0.5f, 0.5f, 1.5f)); }
                catch (InvalidOperationException) { threwCrop = true; }
                Assert.True(threwCrop);

                bool threwCursor = false;
                try { _ = b.TryAttachCursorStyle(0u, CursorStyle.Pointer); }
                catch (InvalidOperationException) { threwCursor = true; }
                Assert.True(threwCursor);

                bool threwVisuals = false;
                try { b.AttachNodeVisuals(0u, 1.5f, true, in grad, true, cursor: CursorStyle.Pointer, hasCursor: true); }
                catch (InvalidOperationException) { threwVisuals = true; }
                Assert.True(threwVisuals);

                bool threwSuppress = false;
                try { using var sup = b.PushSuppressInteraction(); }
                catch (InvalidOperationException) { threwSuppress = true; }
                Assert.True(threwSuppress);

                bool threwHero = false;
                try { b.PushHeroRouteLayer(1u, 1u, isOutgoing: false, progress: 0.5f, transitionActive: true); }
                catch (InvalidOperationException) { threwHero = true; }
                Assert.True(threwHero);

                bool threwGesture = false;
                try { b.RegisterGestureTarget(ownerA.Value, 1u, 0u, 1, GestureCapabilities.DoubleTap); }
                catch (InvalidOperationException) { threwGesture = true; }
                Assert.True(threwGesture);

                // Competing writes via a value-copied FrameBuilder captured BEFORE Canvas(...) are rejected via FrameArena token.
                bool threwCopiedBuilderText = false;
                try { _ = builderCopyBeforeCanvas.Text(Style.Default, "corrupt"u8); }
                catch (InvalidOperationException) { threwCopiedBuilderText = true; }
                Assert.True(threwCopiedBuilderText);

                // Competing host-table mutators rejected while CanvasScope is open.
                bool threwSpring = false;
                try { b.SetSpringValue(ownerA, 1u, 10f, SpringConfig.Default); }
                catch (InvalidOperationException) { threwSpring = true; }
                Assert.True(threwSpring);

                bool threwA11yRole = false;
                try { b.SetAccessibilityRole(0u, ownerA.Value, 1u, AccessibilityRole.Button); }
                catch (InvalidOperationException) { threwA11yRole = true; }
                Assert.True(threwA11yRole);

                bool threwTestId = false;
                try { b.SetTestId(0u, ownerA.Value, 1u, "blocked"); }
                catch (InvalidOperationException) { threwTestId = true; }
                Assert.True(threwTestId);

                bool threwA11yState = false;
                try { b.SetAccessibilityState(0u, ownerA.Value, 1u, AccessibilityStates.Expanded); }
                catch (InvalidOperationException) { threwA11yState = true; }
                Assert.True(threwA11yState);

                bool threwOptOut = false;
                try { b.PushSelectionOptOut(0u, ownerA.Value); }
                catch (InvalidOperationException) { threwOptOut = true; }
                Assert.True(threwOptOut);

                bool threwPostPrune = false;
                try { b.EnqueuePostPruneCallback(default); }
                catch (InvalidOperationException) { threwPostPrune = true; }
                Assert.True(threwPostPrune);

                Assert.Equal(0u, arena.GradientCount);
                Assert.Equal(0u, arena.NodeExtCount);
                Assert.Equal(0u, arena.ImageCropCount);
                Assert.Equal(0u, arena.VisualEffectCount);
                Assert.False(b.IsInteractionSuppressed);

                // Competing owner switch rejected before changing OwnerId.
                bool threwOwnerSwitch = false;
                try
                {
                    using var innerOwner = b.EnterOwnerScope(ownerB);
                }
                catch (InvalidOperationException)
                {
                    threwOwnerSwitch = true;
                }

                Assert.True(threwOwnerSwitch);
                Assert.Equal(ownerA, b.OwnerId);
                Assert.Equal(nodesBefore, b.NodeCount);
                Assert.Equal(utf8Before, b.Utf8ByteCount);

                c.FillRect(0f, 0f, 20f, 20f, ColorToken.FromRgba(34, 197, 94, 255));
            }
            finally
            {
                c.Dispose();
            }

            // After Dispose, sibling writes work normally again.
            uint sibling = b.Text(Style.Default, "after-canvas"u8);
            Assert.NotEqual(ElementNode.NoneIndex, sibling);
        }

        b.CloseCol();
        Assert.Equal(1u, arena.CanvasCommandCount);
    }

    [Fact]
    public void MT4_CanvasScope_ErrorBoundaryRollback_UnlocksBuilderAndRestoresOwner()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var boundary = new ErrorBoundary();
        ComponentId boundaryId = host.MountRoot(boundary);
        var badChild = new ThrowingUnclosedCanvasChild();
        ComponentId childId = host.MountChild(boundaryId, 1u, 1u, badChild);

        boundary.ChildContent = new RenderFragment(
            badChild,
            childId,
            static (object target, scoped ref FrameBuilder fb, ComponentId oid, uint _) =>
            {
                fb.RenderOwned((RaviaComponent)target, oid);
            });

        InteractionSnapshot empty = default;
        FrameBuilder b = arena.BeginFrame(500f, 300f, 1f, in empty, host);
        _ = b.OpenCol(Style.Default);
        try
        {
            b.RenderOwned(boundary, boundaryId);

            Assert.True(boundary.HasError);
            Assert.Equal(ComponentId.None, b.OwnerId);
            Assert.Equal(0u, arena.ActiveCanvasScopeSeq);
            // ErrorBoundary's fallback UI rendered cleanly after rolling back the unclosed CanvasScope!
            Assert.True(arena.NodeCount > 1u);

            // Subsequent sibling CanvasScope in the same frame receives a fresh monotonic scopeSeq and succeeds.
            using (b.EnterOwnerScope(boundaryId))
            {
                Style afterRollbackStyle = Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(32f) };
                var fallbackScope = b.Canvas(in afterRollbackStyle, InteractionMode.None, key: 9u);
                try
                {
                    Assert.True(fallbackScope.IsOpen);
                    Assert.True(arena.ActiveCanvasScopeSeq >= 2u);
                    fallbackScope.FillRect(0f, 0f, 16f, 16f, ColorToken.FromRgba(16, 185, 129, 255));
                }
                finally
                {
                    fallbackScope.Dispose();
                }
            }
        }
        finally
        {
            b.CloseCol();
        }

        Assert.Equal(0u, arena.ActiveCanvasScopeSeq);
        Assert.Equal(1u, arena.CanvasCommandCount);
    }

    private static int MutateWithFillRect(ref CanvasScope scope)
    {
        scope.FillRect(1f, 2f, 10f, 10f, ColorToken.FromRgba(255, 0, 0, 255));
        return 7;
    }

    private static string MutateWithNestedDrawText(ref CanvasScope scope)
    {
        scope.DrawText(0f, 0f, 80f, 12f, ColorToken.FromRgba(255, 255, 255, 255), "nested"u8);
        return "SHOULD_NOT_OVERWRITE";
    }

    private static int MutateWithDispose(ref CanvasScope scope)
    {
        scope.Dispose();
        return 9;
    }

    [Fact]
    public void MT4_CanvasScope_ReentrantInterpolationHoleMutation_ThrowsWithoutUtf8Corruption()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        ComponentId owner = new(1, 1);
        InteractionSnapshot empty = default;
        ColorToken white = ColorToken.FromRgba(255, 255, 255, 255);

        // Case 1: Interpolation hole calls FillRect -> throws InvalidOperationException; FillRect stays intact.
        FrameBuilder b1 = arena.BeginFrame(400f, 300f, 1f, in empty, host);
        _ = b1.OpenCol(Style.Default);
        using (b1.EnterOwnerScope(owner))
        {
            Style s = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(60f) };
            var c = b1.Canvas(in s, InteractionMode.None, key: 1u);
            try
            {
                bool threw = false;
                try { c.DrawText(0f, 0f, 100f, 12f, white, $"pre-{MutateWithFillRect(ref c)}-post"); }
                catch (InvalidOperationException) { threw = true; }
                Assert.True(threw);
                Assert.Equal(1u, c.EmittedCommandCount);
            }
            finally
            {
                c.Dispose();
            }
        }

        b1.CloseCol();
        Assert.Equal(1u, arena.CanvasCommandCount);
        Assert.Equal(CanvasOp.Rect, arena.ActiveCanvasCommands[0].Op);

        // Case 2: Interpolation hole calls DrawText("nested") -> throws InvalidOperationException; "nested" UTF-8 bytes remain uncorrupted!
        FrameBuilder b2 = arena.BeginFrame(400f, 300f, 1f, in empty, host);
        _ = b2.OpenCol(Style.Default);
        using (b2.EnterOwnerScope(owner))
        {
            Style s = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(60f) };
            var c = b2.Canvas(in s, InteractionMode.None, key: 1u);
            try
            {
                bool threw = false;
                try { c.DrawText(0f, 0f, 100f, 12f, white, $"pre-{MutateWithNestedDrawText(ref c)}-post"); }
                catch (InvalidOperationException) { threw = true; }
                Assert.True(threw);
                Assert.Equal(1u, c.EmittedCommandCount);
            }
            finally
            {
                c.Dispose();
            }
        }

        b2.CloseCol();
        Assert.Equal(1u, arena.CanvasCommandCount);
        CanvasCommand cmd = arena.ActiveCanvasCommands[0];
        Assert.Equal(CanvasOp.Text, cmd.Op);
        Assert.Equal((uint)"nested"u8.Length, cmd.U1);
        ReadOnlySpan<byte> committedBytes = arena.ActiveUtf8Bytes.Slice((int)cmd.U0, (int)cmd.U1);
        Assert.Equal("nested", System.Text.Encoding.UTF8.GetString(committedBytes));

        // Case 3: Interpolation hole calls Dispose -> throws InvalidOperationException and leaves scope closed cleanly.
        FrameBuilder b3 = arena.BeginFrame(400f, 300f, 1f, in empty, host);
        _ = b3.OpenCol(Style.Default);
        using (b3.EnterOwnerScope(owner))
        {
            Style s = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(60f) };
            var c = b3.Canvas(in s, InteractionMode.None, key: 1u);
            bool threw = false;
            try { c.DrawText(0f, 0f, 100f, 12f, white, $"pre-{MutateWithDispose(ref c)}-post"); }
            catch (InvalidOperationException) { threw = true; }
            Assert.True(threw);
            Assert.Equal(0u, arena.ActiveCanvasScopeSeq);
            // Safe idempotent dispose after hole already disposed c.
            c.Dispose();
        }

        b3.CloseCol();
        Assert.Equal(0u, arena.CanvasCommandCount);

        // Case 4: Direct CanvasUtf8InterpolatedStringHandler null/empty append paths roll back when scope invalidates.
        FrameBuilder b4 = arena.BeginFrame(400f, 300f, 1f, in empty, host);
        _ = b4.OpenCol(Style.Default);
        using (b4.EnterOwnerScope(owner))
        {
            Style s = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(60f) };
            var c = b4.Canvas(in s, InteractionMode.None, key: 1u);
            try
            {
                var h1 = new CanvasUtf8InterpolatedStringHandler(4, 1, in c, out bool ok1);
                Assert.True(ok1);
                Assert.True(h1.AppendLiteral("pre-"));
                c.FillRect(0f, 0f, 5f, 5f, white);
                Assert.False(h1.AppendFormatted<int>((int?)null));
                Assert.True(h1.Overflowed);
                Assert.Equal(0u, h1.Length);

                var h2 = new CanvasUtf8InterpolatedStringHandler(4, 1, in c, out bool ok2);
                Assert.True(ok2);
                Assert.True(h2.AppendLiteral("pre-"));
                c.FillRect(0f, 0f, 5f, 5f, white);
                Assert.False(h2.AppendFormatted((string?)null));
                Assert.True(h2.Overflowed);
                Assert.Equal(0u, h2.Length);

                var h3 = new CanvasUtf8InterpolatedStringHandler(4, 1, in c, out bool ok3);
                Assert.True(ok3);
                Assert.True(h3.AppendLiteral("pre-"));
                c.FillRect(0f, 0f, 5f, 5f, white);
                Assert.False(h3.AppendLiteral(string.Empty));
                Assert.True(h3.Overflowed);
                Assert.Equal(0u, h3.Length);
            }
            finally
            {
                c.Dispose();
            }
        }

        b4.CloseCol();
        Assert.Equal(3u, arena.CanvasCommandCount);

        // Case 5: Pre-constructed ArenaInterpolatedStringHandler rolls back while a CanvasScope is open and cannot overwrite buffered canvas UTF-8 bytes.
        FrameBuilder b5 = arena.BeginFrame(400f, 300f, 1f, in empty, host);
        _ = b5.OpenCol(Style.Default);
        using (b5.EnterOwnerScope(owner))
        {
            var preCanvasHandler = new ArenaInterpolatedStringHandler(5, 0, in b5, out bool preOk);
            Assert.True(preOk);
            Style s = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(60f) };
            var c = b5.Canvas(in s, InteractionMode.None, key: 1u);
            try
            {
                c.DrawText(0f, 0f, 100f, 12f, white, "hello"u8);
                Assert.False(preCanvasHandler.AppendLiteral("XXXXX"));
                Assert.True(preCanvasHandler.Overflowed);
                Assert.Equal(0u, preCanvasHandler.Length);
            }
            finally
            {
                c.Dispose();
            }
        }

        b5.CloseCol();
        Assert.Equal(1u, arena.CanvasCommandCount);
        CanvasCommand cmd5 = arena.ActiveCanvasCommands[0];
        Assert.Equal(CanvasOp.Text, cmd5.Op);
        Assert.Equal("hello", System.Text.Encoding.UTF8.GetString(arena.ActiveUtf8Bytes.Slice((int)cmd5.U0, (int)cmd5.U1)));
    }

    [Fact]
    public void MT4_TwoPassiveMeasuredCanvases_SettleIndependentlyWithoutAliasing()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var dual = new DualPassiveMeasuredCanvasComponent();
        ComponentId id = host.MountRoot(dual);

        // Frame 1: registers two distinct layout-settle waiters (key 1 and key 2).
        InteractionSnapshot empty = default;
        FrameBuilder f1 = arena.BeginFrame(600f, 200f, 1f, in empty, host);
        f1.RenderOwned(dual, id);
        Assert.Equal(120f, dual.WidthA);
        Assert.Equal(40f, dual.HeightA);
        Assert.Equal(260f, dual.WidthB);
        Assert.Equal(90f, dual.HeightB);

        // Simulate distinct laid-out boxes written back into the arena for canvas A (node 1) and canvas B (node 2).
        unsafe
        {
            LayoutBox* boxes = arena.GetActiveLayoutBoxesPointer();
            boxes[1] = new LayoutBox(0f, 0f, 145f, 52f, 145f, 52f);
            boxes[2] = new LayoutBox(145f, 0f, 310f, 118f, 310f, 118f);
        }

        Assert.True(host.SyncLayoutSettleWaiters(arena));

        // Frame 2: each passive canvas reads ONLY its own settled size.
        FrameBuilder f2 = arena.BeginFrame(600f, 200f, 1f, in empty, host);
        f2.RenderOwned(dual, id);
        Assert.Equal(145f, dual.WidthA);
        Assert.Equal(52f, dual.HeightA);
        Assert.Equal(310f, dual.WidthB);
        Assert.Equal(118f, dual.HeightB);
    }

    [Fact]
    public void MT4_CanvasScope_FailedOpenAtMaxDepth_ReportsNotOpen_AndBalancesSkippedDepthForFollowingSibling()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        ComponentId owner = new(1, 1);

        InteractionSnapshot empty = default;
        FrameBuilder b = arena.BeginFrame(400f, 300f, 1f, in empty, host);
        for (int i = 0; i < FrameBuilder.MaxDepth; i++)
        {
            uint opened = b.OpenBox(Style.Default);
            Assert.NotEqual(ElementNode.NoneIndex, opened);
        }

        Assert.Equal(FrameBuilder.MaxDepth, b.Depth);
        using (b.EnterOwnerScope(owner))
        {
            Style s = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(40f) };
            var failed = b.Canvas(in s, InteractionMode.Click, key: 1u);
            try
            {
                Assert.False(failed.IsOpen);
                Assert.Equal(ElementNode.NoneIndex, failed.NodeIndex);
                Assert.Equal(0f, failed.Width);
                Assert.Equal(0f, failed.Height);
                Assert.Equal(default(CanvasBudget), failed.RemainingBudget);
                Assert.True(failed.Truncated);

                uint utf8Before = b.Utf8ByteCount;
                // Drawing on failed open is a safe no-op without mutating arena cursors.
                failed.FillRect(0f, 0f, 10f, 10f, ColorToken.FromRgba(255, 0, 0, 255));
                failed.DrawText(0f, 0f, 50f, 12f, ColorToken.FromRgba(255, 255, 255, 255), $"ignored-{1}");
                Assert.Equal(utf8Before, b.Utf8ByteCount);
                Assert.Equal(0u, failed.EmittedCommandCount);
            }
            finally
            {
                failed.Dispose();
            }
        }

        // Unwind one level so Depth < MaxDepth; if Dispose failed to balance _skippedDepth, the sibling below would be skipped!
        b.CloseBox();
        Assert.Equal(FrameBuilder.MaxDepth - 1, b.Depth);
        uint siblingIdx = b.Text(Style.Default, "following-sibling"u8);
        Assert.NotEqual(ElementNode.NoneIndex, siblingIdx);

        for (int i = 0; i < FrameBuilder.MaxDepth - 1; i++)
        {
            b.CloseBox();
        }

        Assert.Equal(0, b.Depth);
    }

    [Fact]
    public void MT4_ExternalNonFriendRoslynAssembly_ExecutesCanvasScopeEndToEndInsideOwnedScope()
    {
        const string externalCode = """
            using Ravia;

            namespace ExternalWidgetLib;

            public sealed class ExternalGauge : RaviaComponent
            {
                public bool DrewSuccessfully { get; private set; }
                public uint CommandsRemainingAfterDraw { get; private set; }

                public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
                {
                    _ = selfId;
                    _ = b.OpenCol(Style.Default);
                    try
                    {
                        Style s = Style.Default with { Width = Dimension.Px(140f), Height = Dimension.Px(48f) };
                        var c = b.Canvas(in s, InteractionMode.Drag, key: 1u);
                        try
                        {
                            if (c.IsOpen && c.RemainingBudget.CanFit(commands: 3u, utf8Bytes: 24u))
                            {
                                c.FillRect(0f, 0f, c.Width, c.Height, ColorToken.FromRgba(59, 130, 246, 255));
                                c.DrawText(4f, 4f, c.Width, 12f, ColorToken.FromRgba(255, 255, 255, 255), $"Gauge:{(int)c.Width}");
                                System.Span<byte> stackBuf = stackalloc byte[2];
                                stackBuf[0] = (byte)'O';
                                stackBuf[1] = (byte)'K';
                                c.DrawText(4f, 20f, c.Width, 12f, ColorToken.FromRgba(255, 255, 255, 255), stackBuf);
                                CommandsRemainingAfterDraw = c.RemainingBudget.RemainingCommands;
                                DrewSuccessfully = !c.Truncated && c.EmittedCommandCount == 3u;
                            }
                        }
                        finally
                        {
                            c.Dispose();
                        }
                    }
                    finally
                    {
                        b.CloseCol();
                    }
                }
            }
            """;

        var refs = new List<MetadataReference>
        {
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(FrameArena).Assembly.Location),
        };
        string runtimeDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        string sysRuntime = Path.Combine(runtimeDir, "System.Runtime.dll");
        if (File.Exists(sysRuntime))
        {
            refs.Add(MetadataReference.CreateFromFile(sysRuntime));
        }

        CSharpCompilation compilation = CSharpCompilation.Create(
            assemblyName: "ExternalWidgetLib",
            syntaxTrees: [CSharpSyntaxTree.ParseText(externalCode, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview))],
            references: refs,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
                .WithNullableContextOptions(NullableContextOptions.Enable));

        using var peStream = new MemoryStream();
        EmitResult emit = compilation.Emit(peStream);
        Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics.Select(d => d.ToString())));
        peStream.Position = 0;

        var alc = new AssemblyLoadContext("M15ExternalCanvasScope", isCollectible: true);
        try
        {
            Assembly asm = alc.LoadFromStream(peStream);
            Type gaugeType = asm.GetType("ExternalWidgetLib.ExternalGauge", throwOnError: true)!;
            var gauge = (RaviaComponent)Activator.CreateInstance(gaugeType)!;

            using var arena = new FrameArena();
            var host = new ComponentHost();
            ComponentId id = host.MountRoot(gauge);

            InteractionSnapshot empty = default;
            FrameBuilder b = arena.BeginFrame(400f, 200f, 1f, in empty, host);
            b.RenderOwned(gauge, id);

            Assert.True((bool)gaugeType.GetProperty("DrewSuccessfully")!.GetValue(gauge)!);
            Assert.Equal((uint)FrameArena.MaxCanvasCommands - 3u, (uint)gaugeType.GetProperty("CommandsRemainingAfterDraw")!.GetValue(gauge)!);
            Assert.Equal(3u, arena.CanvasCommandCount);
        }
        finally
        {
            alc.Unload();
        }
    }

    [Fact]
    public void MT7_CanvasScope_SteadyState_ZeroManagedGcAllocations()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var comp = new ScopedCanvasComponent { Mode = InteractionMode.Drag };
        ComponentId id = host.MountRoot(comp);
        InteractionSnapshot empty = default;

        // Warm up JIT and lazy tables.
        for (int i = 0; i < 8; i++)
        {
            comp.DrawCounter = i;
            FrameBuilder warm = arena.BeginFrame(400f, 300f, 1f, in empty, host);
            warm.RenderOwned(comp, id);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
        {
            comp.DrawCounter = i;
            FrameBuilder b = arena.BeginFrame(400f, 300f, 1f, in empty, host);
            b.RenderOwned(comp, id);
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
        Assert.Equal(3u, arena.CanvasCommandCount);
        Assert.Equal((uint)FrameArena.MaxCanvasCommands - 3u, comp.LastRemainingBudget.RemainingCommands);
    }

    [Fact]
    public void MT4_RetainedRawCanvasDrawContext_IsBlockedWhileCanvasScopeIsActive()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        ComponentId owner = new(1, 1);
        InteractionSnapshot empty = default;
        ColorToken white = ColorToken.FromRgba(255, 255, 255, 255);

        FrameBuilder b = arena.BeginFrame(400f, 300f, 1f, in empty, host);
        _ = b.OpenCol(Style.Default);
        Style style = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(60f) };

        CanvasDrawContext raw = b.BeginCanvas(in style, out uint rawNode, out _, out _, owner.Value, 1u);
        raw.FillRect(0f, 0f, 10f, 10f, white);
        b.CommitCanvasCommands(rawNode, raw);
        b.EndCanvas();

        var preScopeRawHandler = new CanvasUtf8InterpolatedStringHandler(5, 0, in raw, out bool rawHandlerOk);
        Assert.True(rawHandlerOk);

        using (b.EnterOwnerScope(owner))
        {
            var c = b.Canvas(in style, InteractionMode.None, key: 2u);
            try
            {
                c.FillRect(1f, 1f, 20f, 20f, ColorToken.FromRgba(16, 185, 129, 255));
                c.DrawText(2f, 2f, 80f, 12f, white, "guarded"u8);

                Assert.Equal(default(CanvasBudget), raw.RemainingBudget);

                bool threwRawFill = false;
                try { raw.FillRect(0f, 0f, 5f, 5f, white); }
                catch (InvalidOperationException) { threwRawFill = true; }
                Assert.True(threwRawFill);

                bool threwRawSpan = false;
                try { raw.DrawText(0f, 0f, 80f, 12f, white, "corrupt"u8); }
                catch (InvalidOperationException) { threwRawSpan = true; }
                Assert.True(threwRawSpan);

                bool threwRawInterp = false;
                try { raw.DrawText(0f, 0f, 80f, 12f, white, $"corrupt-{1}"); }
                catch (InvalidOperationException) { threwRawInterp = true; }
                Assert.True(threwRawInterp);

                bool threwRawClip = false;
                try { raw.PushClipRect(0f, 0f, 10f, 10f); }
                catch (InvalidOperationException) { threwRawClip = true; }
                Assert.True(threwRawClip);

                bool threwRawTransform = false;
                try { raw.PushTransform(CanvasTransform.Identity); }
                catch (InvalidOperationException) { threwRawTransform = true; }
                Assert.True(threwRawTransform);

                Assert.False(preScopeRawHandler.AppendLiteral("XXXXX"));
                Assert.True(preScopeRawHandler.Overflowed);
                Assert.Equal(0u, preScopeRawHandler.Length);
            }
            finally
            {
                c.Dispose();
            }
        }

        b.CloseCol();
        Assert.Equal(3u, arena.CanvasCommandCount);
        CanvasCommand textCmd = arena.ActiveCanvasCommands[2];
        Assert.Equal(CanvasOp.Text, textCmd.Op);
        Assert.Equal("guarded", System.Text.Encoding.UTF8.GetString(arena.ActiveUtf8Bytes.Slice((int)textCmd.U0, (int)textCmd.U1)));
    }

    [Fact]
    public void MT4_CanvasScope_CrossArenaBuilderReassignment_And_DisposedOriginArena_AreRejected()
    {
        var arenaA = new FrameArena();
        using var arenaB = new FrameArena();
        var host = new ComponentHost();
        ComponentId owner = new(1, 1);
        InteractionSnapshot empty = default;
        ColorToken white = ColorToken.FromRgba(255, 255, 255, 255);
        Style style = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(50f) };

        try
        {
            FrameBuilder b = arenaA.BeginFrame(400f, 300f, 1f, in empty, host);
            _ = b.OpenCol(Style.Default);
            _ = b.EnterOwnerScope(owner);
            var scopeA = b.Canvas(in style, InteractionMode.None, key: 1u);

            // Reassign the referenced FrameBuilder variable to an independent arena with identical (gen=1, seq=1, rev=1).
            b = arenaB.BeginFrame(400f, 300f, 1f, in empty, host);
            _ = b.OpenCol(Style.Default);
            using (b.EnterOwnerScope(owner))
            {
                var scopeB = b.Canvas(in style, InteractionMode.None, key: 1u);
                try
                {
                    Assert.Equal(default(CanvasBudget), scopeA.RemainingBudget);
                    Assert.NotEqual(default(CanvasBudget), scopeB.RemainingBudget);

                    bool threwFill = false;
                    try { scopeA.FillRect(0f, 0f, 10f, 10f, white); }
                    catch (InvalidOperationException) { threwFill = true; }
                    Assert.True(threwFill);

                    bool threwInterp = false;
                    try { scopeA.DrawText(0f, 0f, 80f, 12f, white, $"cross-{1}"); }
                    catch (InvalidOperationException) { threwInterp = true; }
                    Assert.True(threwInterp);

                    bool threwDispose = false;
                    try { scopeA.Dispose(); }
                    catch (InvalidOperationException) { threwDispose = true; }
                    Assert.True(threwDispose);

                    // Even after disposing origin arenaA, scopeA stays rejected without touching freed memory, while scopeB stays live.
                    arenaA.Dispose();
                    Assert.Equal(default(CanvasBudget), scopeA.RemainingBudget);

                    bool threwAfterOriginDispose = false;
                    try { scopeA.FillRect(0f, 0f, 10f, 10f, white); }
                    catch (InvalidOperationException) { threwAfterOriginDispose = true; }
                    Assert.True(threwAfterOriginDispose);

                    scopeB.FillRect(0f, 0f, 30f, 30f, ColorToken.FromRgba(59, 130, 246, 255));
                }
                finally
                {
                    scopeB.Dispose();
                }
            }

            b.CloseCol();
            Assert.Equal(1u, arenaB.CanvasCommandCount);
        }
        finally
        {
            arenaA.Dispose();
        }
    }

    [Fact]
    public void MT4_CanvasScope_StaleInterpolatedHandlerAcrossPingPongReuse_And_CompetingHandlers_AreRejected()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        ComponentId owner = new(1, 1);
        InteractionSnapshot empty = default;
        ColorToken white = ColorToken.FromRgba(255, 255, 255, 255);
        Style style = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(60f) };

        // Frame 1 (gen=1, half 0): construct and populate a handler without consuming it.
        FrameBuilder b1 = arena.BeginFrame(400f, 300f, 1f, in empty, host);
        _ = b1.OpenCol(Style.Default);
        RenderOwnerScope ownerScope1 = b1.EnterOwnerScope(owner);
        var c1 = b1.Canvas(in style, InteractionMode.None, key: 1u);
        var staleFromFrame1 = new CanvasUtf8InterpolatedStringHandler(3, 0, in c1, out bool ok);
        try
        {
            Assert.True(ok);
            Assert.True(staleFromFrame1.AppendLiteral("OLD"));
        }
        finally
        {
            c1.Dispose();
            ownerScope1.Dispose();
            b1.CloseCol();
        }

        // Frame 2 (gen=2, half 1): advance one half.
        _ = arena.BeginFrame(400f, 300f, 1f, in empty, host);

        // Frame 3 (gen=3, half 0): same _utf8Base pointer, matching seq=1, rev=1, startOffset=0!
        FrameBuilder b3 = arena.BeginFrame(400f, 300f, 1f, in empty, host);
        _ = b3.OpenCol(Style.Default);
        using (b3.EnterOwnerScope(owner))
        {
            var c3 = b3.Canvas(in style, InteractionMode.None, key: 1u);
            try
            {
                bool threwStaleGen = false;
                try { c3.DrawText(0f, 0f, 100f, 12f, white, staleFromFrame1); }
                catch (InvalidOperationException) { threwStaleGen = true; }
                Assert.True(threwStaleGen);
                Assert.Equal(0u, c3.EmittedCommandCount);

                // Competing handlers constructed against the same live scope: constructing second invalidates first.
                var first = new CanvasUtf8InterpolatedStringHandler(5, 0, in c3, out bool ok1);
                Assert.True(ok1);
                Assert.True(first.AppendLiteral("AAAAA"));

                var second = new CanvasUtf8InterpolatedStringHandler(5, 0, in c3, out bool ok2);
                Assert.True(ok2);
                Assert.True(second.AppendLiteral("BBBBB"));

                Assert.False(first.AppendLiteral("!"));
                Assert.True(first.Overflowed);
                Assert.Equal(0u, first.Length);

                bool threwSuperseded = false;
                try { c3.DrawText(0f, 0f, 100f, 12f, white, first); }
                catch (InvalidOperationException) { threwSuperseded = true; }
                Assert.True(threwSuperseded);

                // Second handler remains valid and commits "BBBBB".
                c3.DrawText(0f, 0f, 100f, 12f, white, second);
                Assert.Equal(1u, c3.EmittedCommandCount);
            }
            finally
            {
                c3.Dispose();
            }
        }

        // Raw CanvasDrawContext also rejects staleFromFrame1 without emitting a command.
        CanvasDrawContext raw3 = b3.BeginCanvas(in style, out uint rawNode3, out _, out _, owner.Value, 2u);
        raw3.DrawText(0f, 0f, 100f, 12f, white, staleFromFrame1);
        Assert.True(raw3.Truncated);
        Assert.Equal(0u, raw3.EmittedCommandCount);
        b3.CommitCanvasCommands(rawNode3, raw3);
        b3.EndCanvas();

        b3.CloseCol();
        Assert.Equal(1u, arena.CanvasCommandCount);
        CanvasCommand cmd = arena.ActiveCanvasCommands[0];
        Assert.Equal("BBBBB", System.Text.Encoding.UTF8.GetString(arena.ActiveUtf8Bytes.Slice((int)cmd.U0, (int)cmd.U1)));

        // Same-frame scoped handler (even after superseding + scope disposal at unchanged UTF-8 offset) is rejected by raw DrawText.
        FrameBuilder b4 = arena.BeginFrame(400f, 300f, 1f, in empty, host);
        _ = b4.OpenCol(Style.Default);
        RenderOwnerScope ownerScope4 = b4.EnterOwnerScope(owner);
        var c4 = b4.Canvas(in style, InteractionMode.None, key: 1u);
        var scopedFirst = new CanvasUtf8InterpolatedStringHandler(5, 0, in c4, out bool okFirst);
        var scopedSecond = new CanvasUtf8InterpolatedStringHandler(5, 0, in c4, out bool okSecond);
        try
        {
            Assert.True(okFirst);
            Assert.True(okSecond);
            Assert.True(scopedSecond.AppendLiteral("BBBBB"));
        }
        finally
        {
            c4.Dispose();
            ownerScope4.Dispose();
        }

        CanvasDrawContext raw4 = b4.BeginCanvas(in style, out uint rawNode4, out _, out _, owner.Value, 2u);
        raw4.DrawText(0f, 0f, 100f, 12f, white, scopedSecond);
        Assert.True(raw4.Truncated);
        Assert.Equal(0u, raw4.EmittedCommandCount);
        b4.CommitCanvasCommands(rawNode4, raw4);
        b4.EndCanvas();
        b4.CloseCol();
        Assert.Equal(0u, arena.CanvasCommandCount);
    }

    [Fact]
    public void MT4_CanvasScope_And_RawCanvas_WhenNodeExtTableExhausted_ReportTruncationWithoutLeakingCommands()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        ComponentId owner = new(1, 1);
        InteractionSnapshot empty = default;
        ColorToken white = ColorToken.FromRgba(255, 255, 255, 255);
        Style style = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(60f) };

        FrameBuilder b = arena.BeginFrame(400f, 300f, 1f, in empty, host);
        _ = b.OpenCol(Style.Default);

        // Exhaust FrameArena.MaxNodeExts (2048) while keeping node capacity (4096) and canvas command capacity (2048) available.
        NodeExt nonDefaultExt = default;
        nonDefaultExt.CursorStyle = CursorStyle.Pointer;
        for (int i = 0; i < FrameArena.MaxNodeExts; i++)
        {
            uint idx = b.Box(Style.Default);
            Assert.True(b.TryAttachNodeExt(idx, in nonDefaultExt));
        }

        Assert.Equal((uint)FrameArena.MaxNodeExts, arena.NodeExtCount);
        Assert.False(b.Truncated);

        // 1. Guarded CanvasScope detects NodeExt exhaustion upfront -> emits 0 interactive nodes, 0 settle waiters, 0 wasted commands/UTF-8.
        uint nodesBeforeFailedCanvas = b.NodeCount;
        using (b.EnterOwnerScope(owner))
        {
            var c = b.Canvas(in style, InteractionMode.Click, key: 1u);
            try
            {
                Assert.False(c.IsOpen);
                Assert.True(c.Truncated);
                Assert.Equal(ElementNode.NoneIndex, c.NodeIndex);
                Assert.Equal(default(CanvasBudget), c.RemainingBudget);
                Assert.True(b.Truncated);
                Assert.Equal(nodesBeforeFailedCanvas, b.NodeCount);
                Assert.Equal(1, b.Depth);

                uint utf8Before = b.Utf8ByteCount;
                c.FillRect(0f, 0f, 40f, 20f, white);
                c.DrawText(0f, 0f, 40f, 12f, white, $"ignored-{1}");
                Assert.Equal(0u, c.EmittedCommandCount);
                Assert.Equal(utf8Before, b.Utf8ByteCount);
            }
            finally
            {
                c.Dispose();
            }
        }

        Assert.Equal(nodesBeforeFailedCanvas, b.NodeCount);
        Assert.Equal(0u, arena.CanvasCommandCount);
        Assert.Equal(1, b.Depth);
        Assert.False(host.SyncLayoutSettleWaiters(arena));
        foreach (ElementNode node in arena.ActiveNodes)
        {
            Assert.NotEqual(ElementKind.Canvas, node.Kind);
            Assert.Equal(InteractionFlags.None, node.InteractionFlags);
            Assert.Equal(ElementNode.NoEventSlot, node.EventSlotId);
        }

        // 2. Raw BeginCanvas + CommitCanvasCommands does not leak unreachable commands when TryAttachNodeExt fails.
        CanvasDrawContext raw = b.BeginCanvas(in style, out uint rawNode, out _, out _, owner.Value, 2u);
        raw.FillRect(0f, 0f, 40f, 20f, white);
        b.CommitCanvasCommands(rawNode, raw);
        b.EndCanvas();

        Assert.Equal(0u, arena.CanvasCommandCount);
        // Following sibling still emits cleanly after balanced CanvasScope + raw EndCanvas.
        uint sibling = b.Box(Style.Default);
        Assert.NotEqual(ElementNode.NoneIndex, sibling);
        b.CloseCol();
        Assert.Equal(0, b.Depth);
    }

    private readonly struct FailingPartialFormatter : IUtf8SpanFormattable
    {
        public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
        {
            if (utf8Destination.Length >= 2)
            {
                utf8Destination[0] = (byte)'!';
                utf8Destination[1] = (byte)'!';
            }

            bytesWritten = 0;
            return false;
        }
    }

    [Fact]
    public void MT4_CanvasScope_CopiedHandlerCannotOverwritePendingUtf8()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        ComponentId owner = new(1, 1);
        InteractionSnapshot empty = default;
        ColorToken white = ColorToken.FromRgba(255, 255, 255, 255);
        Style style = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(60f) };

        FrameBuilder b = arena.BeginFrame(400f, 300f, 1f, in empty, host);
        _ = b.OpenCol(Style.Default);
        using (b.EnterOwnerScope(owner))
        {
            var canvas = b.Canvas(in style, InteractionMode.None, key: 1u);
            try
            {
                // 1. Copy before initial append; advancing original invalidates copy across Literal, ReadOnlySpan<byte>, and generic T.
                var first = new CanvasUtf8InterpolatedStringHandler(12, 2, in canvas, out bool ok);
                Assert.True(ok);
                var copyBefore = first;

                Assert.True(first.AppendLiteral("AAAAA"));
                Assert.False(copyBefore.AppendLiteral("BBBBB"));
                Assert.True(copyBefore.Overflowed);
                Assert.Equal(0u, copyBefore.Length);

                // 2. Copy after an initial append; subsequent appends on original invalidate post-append copies too.
                var copyAfterForBytes = first;
                var copyAfterForGeneric = first;
                var copyAfterForDirectConsume = first;

                Assert.True(first.AppendFormatted("-"u8));
                Assert.False(copyAfterForBytes.AppendFormatted("ZZZZZ"u8));
                Assert.True(copyAfterForBytes.Overflowed);
                Assert.Equal(0u, copyAfterForBytes.Length);

                Assert.True(first.AppendFormatted(42));
                Assert.False(copyAfterForGeneric.AppendFormatted(99999));
                Assert.True(copyAfterForGeneric.Overflowed);
                Assert.Equal(0u, copyAfterForGeneric.Length);

                // 3. Stale copy passed directly to DrawText without appending throws without corrupting original.
                bool threwStaleConsume = false;
                try { canvas.DrawText(0f, 0f, 100f, 12f, white, copyAfterForDirectConsume); }
                catch (InvalidOperationException) { threwStaleConsume = true; }
                Assert.True(threwStaleConsume);
                Assert.Equal(0u, canvas.EmittedCommandCount);

                // 4. Original handler remains usable across sequential appends and commits "AAAAA-42".
                canvas.DrawText(0f, 0f, 100f, 12f, white, first);
                Assert.Equal(1u, canvas.EmittedCommandCount);
                Assert.False(canvas.Truncated);

                // 5. Failed formatting invalidates competing copies BEFORE TryFormat partially mutates destination.
                var failing = new CanvasUtf8InterpolatedStringHandler(8, 1, in canvas, out bool okFail);
                Assert.True(okFail);
                var copyBeforeFail = failing;
                Assert.False(failing.AppendFormatted(default(FailingPartialFormatter)));
                Assert.True(failing.Overflowed);
                Assert.False(copyBeforeFail.AppendLiteral("STALE"));
                Assert.True(copyBeforeFail.Overflowed);

                bool threwCopyAfterFail = false;
                try { canvas.DrawText(0f, 16f, 100f, 12f, white, copyBeforeFail); }
                catch (InvalidOperationException) { threwCopyAfterFail = true; }
                Assert.True(threwCopyAfterFail);
            }
            finally
            {
                canvas.Dispose();
            }
        }

        b.CloseCol();
        Assert.Equal(1u, arena.CanvasCommandCount);
        CanvasCommand cmd = arena.ActiveCanvasCommands[0];
        Assert.Equal(CanvasOp.Text, cmd.Op);
        Assert.Equal("AAAAA-42", System.Text.Encoding.UTF8.GetString(arena.ActiveUtf8Bytes.Slice((int)cmd.U0, (int)cmd.U1)));
    }
}
