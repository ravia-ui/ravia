using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using Ravia.Samples.M15;
using Xunit;
using Xunit.Abstractions;

namespace Ravia.Tests;

/// <summary>
/// <c>M15.0</c> pre-wave sync verification suite covering shared ownership plumbing (<c>MT1</c>),
/// <see cref="ElementNode.SimpleEventSlot"/> → <see cref="RaviaComponent.OnEvent(in UiEvent)"/>
/// routing &amp; slot boundaries (<c>MT2</c>), M16 Compatibility Probes #2–#4 (<c>MT6</c>),
/// lane-independent Wave 8A fixtures, <see cref="M15SyncSmokeVerifier"/>, <c>0 B</c> GC (<c>MT7</c>),
/// and repeatable <c>sync-baseline</c> timing workloads.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class PreWave8M15SyncTests
{
    private readonly ITestOutputHelper _output;

    public PreWave8M15SyncTests(ITestOutputHelper output) => _output = output;

    private readonly struct PlacementMarker : IEquatable<PlacementMarker>
    {
        public readonly int ScopeId;
        public PlacementMarker(int scopeId) => ScopeId = scopeId;
        public bool Equals(PlacementMarker other) => ScopeId == other.ScopeId;
        public override bool Equals(object? obj) => obj is PlacementMarker other && Equals(other);
        public override int GetHashCode() => ScopeId;
    }

    private sealed class OwnerCaptureChild : RaviaComponent
    {
        public ComponentId ObservedOwner { get; private set; }
        public uint ObservedScope { get; private set; }
        public bool ShouldThrow { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            ObservedOwner = b.OwnerId;
            ObservedScope = b.OwnerKeyScope;
            if (ShouldThrow)
            {
                throw new InvalidOperationException("Nested render fault");
            }

            _ = b.Box(Style.Default, selfId.Value, 1u);
        }
    }

    private sealed class NestedOwnerParent : RaviaComponent
    {
        public OwnerCaptureChild Child { get; } = new();
        public ComponentId ChildId { get; set; }
        public ComponentId OwnerBeforeChild { get; private set; }
        public ComponentId OwnerAfterChild { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default, selfId.Value, 1u);
            try
            {
                OwnerBeforeChild = b.OwnerId;
                try
                {
                    b.RenderOwned(Child, ChildId);
                }
                finally
                {
                    OwnerAfterChild = b.OwnerId;
                }
            }
            finally
            {
                b.CloseCol();
            }
        }
    }

    private sealed class SimpleEventCounter : RaviaComponent
    {
        public const uint SaveKey = 1u;
        public int OnEventCalls { get; private set; }
        public uint LastStableKey { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            uint owner = b.OwnerId.IsValid ? b.OwnerId.Value : selfId.Value;
            _ = b.OpenButton(
                FrameBuilder.ButtonDefaultStyle,
                owner,
                SaveKey,
                InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
                ElementNode.SimpleEventSlot);
            _ = b.Text(Style.Default, "Save"u8);
            b.CloseButton();
        }

        protected override void OnEvent(in UiEvent e)
        {
            OnEventCalls++;
            LastStableKey = e.StableKey;
        }
    }

    // Lane B8a independent fixture: explicit generated-style switch forwarding SimpleEventSlot to base.DispatchEvent.
    private sealed class MixedGeneratedAndSimpleComponent : RaviaComponent
    {
        public int GeneratedSlot1Calls { get; private set; }
        public int MaxSlot65534Calls { get; private set; }
        public int SimpleOnEventCalls { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.Box(Style.Default, selfId.Value, 1u);
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            switch (slotId)
            {
                case ElementNode.SimpleEventSlot:
                    base.DispatchEvent(slotId, in e);
                    break;
                case 1:
                    GeneratedSlot1Calls++;
                    break;
                case ElementNode.MaxGeneratedEventSlot:
                    MaxSlot65534Calls++;
                    break;
            }
        }

        protected override void OnEvent(in UiEvent e)
        {
            SimpleOnEventCalls++;
        }
    }

    // M16 Probe #2: Child provides a PlacementMarker cascading value while rendering Parent's fragment.
    private sealed class PlacementHostChild : RaviaComponent
    {
        public int MarkerScopeId { get; set; } = 42;
        public RenderFragment ChildContent { get; set; }
        public ComponentId OwnerAfterFragment { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            PlacementMarker marker = new(MarkerScopeId);
            using var cascade = b.PushCascadingValue(selfId, 1u, 1u, in marker, name: null, isFixed: false);
            _ = b.OpenCol(Style.Default, selfId.Value, 1u);
            try
            {
                ChildContent.Invoke(ref b);
                OwnerAfterFragment = b.OwnerId;
            }
            finally
            {
                b.CloseCol();
            }
        }
    }

    private sealed class PlacementParent : RaviaComponent
    {
        public PlacementHostChild Child { get; } = new();
        public ComponentId ChildId { get; set; }
        public int ObservedPlacementMarker { get; private set; }
        public ComponentId ObservedFragmentOwner { get; private set; }
        public int ParentEventClicks { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Child.ChildContent = new RenderFragment(
                this,
                selfId,
                static (object ownerObj, scoped ref FrameBuilder fb, ComponentId authorId, uint scopeKey) =>
                {
                    var parent = (PlacementParent)ownerObj;
                    using var ownerScope = fb.EnterOwnerScope(authorId, scopeKey);
                    parent.ObservedFragmentOwner = fb.OwnerId;
                    if (fb.TryReadCascadingValue<PlacementMarker>(null, out PlacementMarker marker))
                    {
                        parent.ObservedPlacementMarker = marker.ScopeId;
                    }

                    uint resolvedKey = fb.RequireOwnerAndResolveKey(1u, out ComponentId activeOwner);
                    _ = fb.OpenButton(
                        FrameBuilder.ButtonDefaultStyle,
                        activeOwner.Value,
                        resolvedKey,
                        InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
                        ElementNode.SimpleEventSlot);
                    fb.CloseButton();
                },
                scopeKey: 101u);

            _ = b.OpenCol(Style.Default, selfId.Value, 1u);
            b.RenderOwned(Child, ChildId);
            b.CloseCol();
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind == UiEventKind.Click)
            {
                ParentEventClicks++;
            }
        }
    }

    private sealed class MemoizedLeafChild : RaviaComponent
    {
        public int RenderCount { get; private set; }
        public bool ReadBreakpoint { get; set; }
        public bool ReadCascade { get; set; }
        public int LastMarker { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            if (ReadBreakpoint)
            {
                _ = b.IsBreakpointActive(ResponsiveBreakpoints.Md);
            }

            if (ReadCascade && b.TryReadCascadingValue<PlacementMarker>(null, out PlacementMarker m))
            {
                LastMarker = m.ScopeId;
            }

            _ = b.Box(Style.Default, selfId.Value, 1u);
        }
    }

    private sealed class MemoizedParent : RaviaComponent
    {
        public MemoizedLeafChild Child { get; } = new();
        public ComponentId ChildId { get; set; }
        public int CascadeValue { get; set; } = 1;
        public bool ForceChild { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            var marker = new PlacementMarker(CascadeValue);
            using var scope = b.PushCascadingValue(selfId, 1u, 1u, in marker, name: null, isFixed: false);
            _ = b.OpenCol(Style.Default, selfId.Value, 1u);
            b.RenderChild(Child, ChildId, paramsChanged: false, forceRender: ForceChild);
            b.CloseCol();
        }
    }

    private sealed class DeepNestingNode : RaviaComponent
    {
        private readonly DeepNestingNode? _next;
        private ComponentId _nextId;

        public DeepNestingNode(int remainingDepth)
        {
            if (remainingDepth > 0)
            {
                _next = new DeepNestingNode(remainingDepth - 1);
            }
        }

        public void MountChain(ComponentHost host, ComponentId myId)
        {
            if (_next is not null)
            {
                _nextId = host.MountChild(myId, 1u, 1u, _next);
                _next.MountChain(host, _nextId);
            }
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (_next is not null)
            {
                b.RenderOwned(_next, _nextId);
            }
            else
            {
                _ = b.Box(Style.Default, selfId.Value, 1u);
            }
        }
    }

    [Fact]
    public void MT1_OwnershipPlumbing_Restoration_Preconditions_And_NestedGenericFragments()
    {
        // RenderOwner value semantics.
        var ro1 = new RenderOwner(new ComponentId(1, 1), 7u);
        var ro2 = new RenderOwner(new ComponentId(1, 1), 7u);
        var ro3 = new RenderOwner(new ComponentId(2, 1), 7u);
        Assert.True(ro1.IsOwned);
        Assert.False(default(RenderOwner).IsOwned);
        Assert.Equal(ro1, ro2);
        Assert.True(ro1 == ro2);
        Assert.False(ro1 != ro2);
        Assert.True(ro1.Equals((object)ro2));
        Assert.False(ro1.Equals("other"));
        Assert.Equal(ro1.GetHashCode(), ro2.GetHashCode());
        Assert.True(ro1 != ro3);

        using var arena = new FrameArena();
        var host = new ComponentHost();
        var parent = new NestedOwnerParent();
        ComponentId parentId = host.MountRoot(parent);
        parent.ChildId = host.MountChild(parentId, 1u, 1u, parent.Child);
        InteractionSnapshot empty = default;

        // Nested RenderOwned enters child and restores parent.
        FrameBuilder b = arena.BeginFrame(400f, 300f, 1f, in empty, host);
        Assert.Equal(ComponentId.None, b.OwnerId);
        b.RenderOwned(parent, parentId);
        Assert.Equal(parentId, parent.OwnerBeforeChild);
        Assert.Equal(parent.ChildId, parent.Child.ObservedOwner);
        Assert.Equal(0u, parent.Child.ObservedScope);
        Assert.Equal(parentId, parent.OwnerAfterChild);
        Assert.Equal(ComponentId.None, b.OwnerId);

        // Exception inside child still restores parent and root unowned state in finally.
        parent.Child.ShouldThrow = true;
        FrameBuilder bErr = arena.BeginFrame(400f, 300f, 1f, in empty, host);
        bool threwNested = false;
        try { bErr.RenderOwned(parent, parentId); }
        catch (InvalidOperationException) { threwNested = true; }
        Assert.True(threwNested);
        Assert.Equal(parentId, parent.OwnerAfterChild);
        Assert.Equal(ComponentId.None, bErr.OwnerId);
        parent.Child.ShouldThrow = false;

        // Defensive preconditions.
        FrameBuilder bPre = arena.BeginFrame(400f, 300f, 1f, in empty, host);
        bool threwNull = false;
        try { bPre.RenderOwned(null!, parentId); }
        catch (ArgumentNullException) { threwNull = true; }
        Assert.True(threwNull);

        bool threwInvalidId = false;
        try { bPre.RenderOwned(parent, ComponentId.None); }
        catch (ArgumentException) { threwInvalidId = true; }
        Assert.True(threwInvalidId);

        bool threwInvalidScope = false;
        try { using var s = bPre.EnterOwnerScope(ComponentId.None); }
        catch (ArgumentException) { threwInvalidScope = true; }
        Assert.True(threwInvalidScope);

        uint nodesBefore = bPre.NodeCount;
        bool threwUnowned = false;
        try { _ = bPre.RequireOwner(out _); }
        catch (InvalidOperationException) { threwUnowned = true; }
        Assert.True(threwUnowned);
        Assert.Equal(nodesBefore, bPre.NodeCount);

        bool threwUnownedAndResolve = false;
        try { _ = bPre.RequireOwnerAndResolveKey(1u, out _); }
        catch (InvalidOperationException) { threwUnownedAndResolve = true; }
        Assert.True(threwUnownedAndResolve);

        // Key resolution at scope 0 vs non-zero scope, plus localKey == 0 rejection.
        using (var scope0 = bPre.EnterOwnerScope(parentId, 0u))
        {
            Assert.Equal(1u, bPre.ResolveKey(1u));
            Assert.Equal(42u, bPre.RequireOwnerAndResolveKey(42u, out ComponentId ownerOut));
            Assert.Equal(parentId, ownerOut);

            bool threwZeroKey = false;
            try { _ = bPre.ResolveKey(0u); }
            catch (ArgumentOutOfRangeException) { threwZeroKey = true; }
            Assert.True(threwZeroKey);

            bool threwZeroCombined = false;
            try { _ = bPre.RequireOwnerAndResolveKey(0u, out _); }
            catch (ArgumentOutOfRangeException) { threwZeroCombined = true; }
            Assert.True(threwZeroCombined);

            // Nested non-zero scope mixes via RaviaKeys.Combine.
            using (var scope101 = bPre.EnterOwnerScope(parent.ChildId, 101u))
            {
                Assert.Equal(parent.ChildId, bPre.OwnerId);
                Assert.Equal(101u, bPre.OwnerKeyScope);
                Assert.Equal(RaviaKeys.Combine(101u, 1u), bPre.ResolveKey(1u));
                Assert.Equal(RaviaKeys.Combine(101u, 7u), bPre.RequireOwnerAndResolveKey(7u, out ComponentId childOut));
                Assert.Equal(parent.ChildId, childOut);
            }

            Assert.Equal(parentId, bPre.OwnerId);
            Assert.Equal(0u, bPre.OwnerKeyScope);

            // Double-dispose is safe and idempotent.
            scope0.Dispose();
            scope0.Dispose();
        }

        // Default RenderOwnerScope.Dispose is a safe no-op.
        RenderOwnerScope defaultOwnerScope = default;
        defaultOwnerScope.Dispose();

        // Stale builder rejected by RenderOwned and EnterOwnerScope.
        FrameBuilder bNext = arena.BeginFrame(400f, 300f, 1f, in empty, host);
        bool threwStaleRender = false;
        try { bPre.RenderOwned(parent, parentId); }
        catch (InvalidOperationException) { threwStaleRender = true; }
        Assert.True(threwStaleRender);

        bool threwStaleScope = false;
        try { using var staleScope = bPre.EnterOwnerScope(parentId); }
        catch (InvalidOperationException) { threwStaleScope = true; }
        Assert.True(threwStaleScope);

        // Nested plain RenderFragment -> inner generic RenderFragment<int> restoration fixture.
        ComponentId outerRestoredOwner = ComponentId.None;
        uint outerRestoredScope = 0u;
        var itemTemplate = new RenderFragment<int>(
            parent,
            parent.ChildId,
            static (object ownerObj, scoped ref FrameBuilder fb, ComponentId oid, uint scopeKey, in int item) =>
            {
                using var s = fb.EnterOwnerScope(oid, scopeKey);
                uint k = fb.RequireOwnerAndResolveKey(1u, out ComponentId active);
                _ = fb.Box(Style.Default, active.Value, k);
                if (item == 101)
                {
                    ((NestedOwnerParent)ownerObj).Child.ShouldThrow = false;
                }
            },
            scopeKey: 77u);

        var outerFragment = new RenderFragment(
            parent,
            parentId,
            (object _, scoped ref FrameBuilder fb, ComponentId oid, uint scopeKey) =>
            {
                using var outerScope = fb.EnterOwnerScope(oid, scopeKey);
                int i1 = 101;
                int i2 = 102;
                itemTemplate.Invoke(ref fb, in i1, itemKey: 101u);
                itemTemplate.Invoke(ref fb, in i2, itemKey: 102u);
                outerRestoredOwner = fb.OwnerId;
                outerRestoredScope = fb.OwnerKeyScope;
            },
            scopeKey: 33u);

        _ = bNext.OpenCol(Style.Default);
        outerFragment.Invoke(ref bNext);
        bNext.CloseCol();
        uint observedKey1 = arena.ActiveNodes[1].StableKey;
        uint observedKey2 = arena.ActiveNodes[2].StableKey;
        Assert.Equal(RaviaKeys.Combine(RaviaKeys.Combine(77u, 101u), 1u), observedKey1);
        Assert.Equal(RaviaKeys.Combine(RaviaKeys.Combine(77u, 102u), 1u), observedKey2);
        Assert.NotEqual(observedKey1, observedKey2);
        Assert.Equal(parentId, outerRestoredOwner);
        Assert.Equal(33u, outerRestoredScope);
        Assert.Equal(ComponentId.None, bNext.OwnerId);
    }

    [Fact]
    public void MT2_SimpleEventSlot_OnEventRouting_SlotBoundaries_And_AbiInvariant()
    {
        Assert.Equal(256, Unsafe.SizeOf<ElementNode>());
        Assert.Equal((ushort)0, ElementNode.NoEventSlot);
        Assert.Equal((ushort)65534, ElementNode.MaxGeneratedEventSlot);
        Assert.Equal((ushort)65535, ElementNode.SimpleEventSlot);

        var host = new ComponentHost();
        using var arena = new FrameArena();
        var counter = new SimpleEventCounter();
        ComponentId id = host.MountRoot(counter);

        InteractionSnapshot empty = default;
        FrameBuilder b = arena.BeginFrame(300f, 100f, 1f, in empty, host);
        b.RenderOwned(counter, id);
        Assert.Equal(ElementNode.SimpleEventSlot, arena.ActiveNodes[0].EventSlotId);

        // SimpleEventSlot invokes OnEvent exactly once.
        var click = new UiEvent(UiEventKind.Click, stableKey: SimpleEventCounter.SaveKey);
        Assert.True(host.DispatchEvent(id, ElementNode.SimpleEventSlot, in click));
        Assert.Equal(1, counter.OnEventCalls);
        Assert.Equal(SimpleEventCounter.SaveKey, counter.LastStableKey);

        // Non-reserved slots (1, 65534) do NOT invoke OnEvent on base RaviaComponent.
        Assert.True(host.DispatchEvent(id, 1, in click));
        Assert.True(host.DispatchEvent(id, ElementNode.MaxGeneratedEventSlot, in click));
        Assert.Equal(1, counter.OnEventCalls);

        // B8a lane-independent mixed-dispatch fixture (slot 1, max 65534, and SimpleEventSlot 65535).
        var mixed = new MixedGeneratedAndSimpleComponent();
        ComponentId mixedId = host.MountChild(id, 2u, 1u, mixed);
        Assert.True(host.DispatchEvent(mixedId, 1, in click));
        Assert.True(host.DispatchEvent(mixedId, ElementNode.MaxGeneratedEventSlot, in click));
        Assert.True(host.DispatchEvent(mixedId, ElementNode.SimpleEventSlot, in click));
        Assert.Equal(1, mixed.GeneratedSlot1Calls);
        Assert.Equal(1, mixed.MaxSlot65534Calls);
        Assert.Equal(1, mixed.SimpleOnEventCalls);

        // Stale ComponentId after unmount stops receiving events.
        host.Clear();
        Assert.False(host.DispatchEvent(id, ElementNode.SimpleEventSlot, in click));
        Assert.Equal(1, counter.OnEventCalls);
    }

    [Fact]
    public void MT6_M16Probes2To4_PlacementIndependence_CacheSeams_LosslessStyleOverride_And_SmokeVerifier()
    {
        // --- M16 Probe #2: Placement marker independent of event ownership + ErrorBoundary sibling restore ---
        InteractionSnapshot empty = default;
        using (var arena = new FrameArena())
        {
            var host = new ComponentHost();
            var parent = new PlacementParent();
            ComponentId parentId = host.MountRoot(parent);
            parent.ChildId = host.MountChild(parentId, 1u, 1u, parent.Child);

            FrameBuilder b = arena.BeginFrame(400f, 200f, 1f, in empty, host);
            b.RenderOwned(parent, parentId);

            Assert.Equal(42, parent.ObservedPlacementMarker);
            Assert.Equal(parentId, parent.ObservedFragmentOwner);
            Assert.Equal(parent.ChildId, parent.Child.OwnerAfterFragment);

            // Button node authored inside child's PlacementMarker scope belongs to parentId!
            ElementNode btn = arena.ActiveNodes[2];
            Assert.Equal(parentId.Value, btn.ComponentId);
            Assert.Equal(ElementNode.SimpleEventSlot, btn.EventSlotId);

            var click = new UiEvent(UiEventKind.Click, stableKey: btn.StableKey);
            Assert.True(host.DispatchEvent(new ComponentId(btn.ComponentId), btn.EventSlotId, in click));
            Assert.Equal(1, parent.ParentEventClicks);
        }

        // ErrorBoundary restores parent owner and lets following sibling render after exception.
        using (var arena = new FrameArena())
        {
            var host = new ComponentHost();
            var boundary = new ErrorBoundary();
            ComponentId boundaryId = host.MountRoot(boundary);
            var throwingChild = new OwnerCaptureChild { ShouldThrow = true };
            ComponentId childId = host.MountChild(boundaryId, 1u, 1u, throwingChild);
            boundary.ChildContent = new RenderFragment(
                throwingChild,
                childId,
                static (object t, scoped ref FrameBuilder fb, ComponentId oid, uint _) =>
                    fb.RenderOwned((RaviaComponent)t, oid));

            FrameBuilder b = arena.BeginFrame(500f, 300f, 1f, in empty, host);
            _ = b.OpenCol(Style.Default);
            using (b.EnterOwnerScope(boundaryId))
            {
                b.RenderOwned(boundary, boundaryId);
                Assert.Equal(boundaryId, b.OwnerId);
                uint siblingNode = b.Box(Style.Default, b.OwnerId.Value, 999u);
                Assert.NotEqual(ElementNode.NoneIndex, siblingNode);
                Assert.Equal(boundaryId.Value, arena.ActiveNodes[(int)siblingNode].ComponentId);
            }

            b.CloseCol();
            Assert.True(boundary.HasError);
        }

        // --- M16 Probe #3: Existing theme, breakpoint, and cascading cache hit/miss extension points ---
        using (var arena = new FrameArena())
        {
            var host = new ComponentHost();
            var parent = new MemoizedParent();
            parent.Child.ReadBreakpoint = true;
            parent.Child.ReadCascade = true;
            ComponentId parentId = host.MountRoot(parent);
            parent.ChildId = host.MountChild(parentId, 1u, 1u, parent.Child);

            // Frame 1: initial miss.
            FrameBuilder f1 = arena.BeginFrame(500f, 300f, 1f, in empty, host);
            host.RenderRoot(ref f1, parentId);
            Assert.Equal(1, parent.Child.RenderCount);

            // Frame 2: clean steady-state memoization hit.
            FrameBuilder f2 = arena.BeginFrame(500f, 300f, 1f, in empty, host);
            host.RenderRoot(ref f2, parentId);
            Assert.Equal(1, parent.Child.RenderCount);
            Assert.True(host.LastFrameMemoHitCount >= 1);

            // Frame 3: crossing Md breakpoint (500 -> 800) invalidates breakpoint-dependent child.
            FrameBuilder f3 = arena.BeginFrame(800f, 300f, 1f, in empty, host);
            host.RenderRoot(ref f3, parentId);
            Assert.Equal(2, parent.Child.RenderCount);

            // Frame 4: cascading value mutation invalidates cascading-dependent child.
            parent.CascadeValue = 99;
            FrameBuilder f4 = arena.BeginFrame(800f, 300f, 1f, in empty, host);
            host.RenderRoot(ref f4, parentId);
            Assert.Equal(3, parent.Child.RenderCount);
            Assert.Equal(99, parent.Child.LastMarker);

            // Frame 5: theme epoch bump preserves O(1) GPU palette swap without relayout/re-render.
            host.NotifyThemeChanged();
            FrameBuilder f5 = arena.BeginFrame(800f, 300f, 1f, in empty, host);
            host.RenderRoot(ref f5, parentId);
            Assert.Equal(3, parent.Child.RenderCount);
        }

        // --- M16 Probe #4: Lossless StyleOverride (p-4 + px-5, border-0, transparent reset) ---
        Style baseStyle = FrameBuilder.ButtonDefaultStyle with
        {
            Padding = Edges.All(16f), // p-4
            MinWidth = Dimension.Px(44f),
            MinHeight = Dimension.Px(44f),
            BorderWidth = 2f,
            Background = ColorToken.FromRgba(30, 64, 175, 255),
        };
        Style patchValues = Style.Default with
        {
            Padding = new Edges(0f, 20f, 0f, 20f), // px-5 only
            BorderWidth = 0f, // border-0
            Background = ColorToken.Transparent, // transparent reset
        };
        var patch = new StyleOverride(
            in patchValues,
            StyleOverrideMask.PaddingLeft |
            StyleOverrideMask.PaddingRight |
            StyleOverrideMask.BorderWidth |
            StyleOverrideMask.Background);

        patch.ApplyTo(ref baseStyle);
        Assert.Equal(16f, baseStyle.Padding.Top);
        Assert.Equal(16f, baseStyle.Padding.Bottom);
        Assert.Equal(20f, baseStyle.Padding.Left);
        Assert.Equal(20f, baseStyle.Padding.Right);
        Assert.Equal(0f, baseStyle.BorderWidth);
        Assert.Equal(ColorToken.Transparent, baseStyle.Background);
        Assert.Equal(Dimension.Px(44f), baseStyle.MinWidth);
        Assert.Equal(Dimension.Px(44f), baseStyle.MinHeight);

        // --- M15SyncSmokeVerifier positive + negative proof & M15ShowcaseShell tabs ---
        Assert.True(M15SyncSmokeVerifier.TryVerify(out string? okErr), okErr);
        Assert.Null(okErr);
        Assert.False(M15SyncSmokeVerifier.TryVerify(out string? brokenErr, injectBrokenExpectation: true));
        Assert.NotNull(brokenErr);

        Assert.True(M15ShowcaseCli.IsWarmupOnly(["--warmup-shader-cache"]));
        Assert.True(M15ShowcaseCli.IsSmokeCheck(["--smoke-check"]));
        Assert.Equal(0, M15ShowcaseCli.ParseTabArg([]));
        Assert.Equal(1, M15ShowcaseCli.ParseTabArg(["--tab=a"]));
        Assert.Equal(2, M15ShowcaseCli.ParseTabArg(["--tab=b"]));
        Assert.Equal(3, M15ShowcaseCli.ParseTabArg(["--tab=c"]));
        Assert.Equal(4, M15ShowcaseCli.ParseTabArg(["--tab=d"]));
        Assert.Equal(5, M15ShowcaseCli.ParseTabArg(["--tab=e"]));

        using (var arena = new FrameArena())
        {
            var host = new ComponentHost();
            for (int tab = 0; tab <= 5; tab++)
            {
                var shell = new M15ShowcaseShell(tab);
                ComponentId rootId = host.MountRoot(shell);
                FrameBuilder b = arena.BeginFrame(960f, 620f, 1f, in empty, host);
                host.RenderRoot(ref b, rootId);
                Assert.True(arena.NodeCount > 0u);
                host.Clear();
            }
        }
    }

    [Fact]
    public void MT7_OwnershipAndSimpleDispatch_SteadyState_ZeroManagedGcAllocations()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var counter = new SimpleEventCounter();
        ComponentId id = host.MountRoot(counter);
        var click = new UiEvent(UiEventKind.Click, stableKey: SimpleEventCounter.SaveKey);
        InteractionSnapshot empty = default;

        for (int i = 0; i < 8; i++)
        {
            FrameBuilder warm = arena.BeginFrame(400f, 200f, 1f, in empty, host);
            warm.RenderOwned(counter, id);
            _ = warm.RemainingCanvasBudget;
            _ = host.DispatchEvent(id, ElementNode.SimpleEventSlot, in click);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 128; i++)
        {
            FrameBuilder b = arena.BeginFrame(400f, 200f, 1f, in empty, host);
            b.RenderOwned(counter, id);
            using (b.EnterOwnerScope(id, 101u))
            {
                _ = b.RequireOwnerAndResolveKey(1u, out _);
                _ = b.RemainingCanvasBudget;
            }

            _ = host.DispatchEvent(id, ElementNode.SimpleEventSlot, in click);
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
    }

    [Fact]
    public void M15BaselineBenchmark_MeasuresSyncBaselineWorkloadsWithZeroGc()
    {
        const int warmup = 20;
        const int samples = 100;

        // 1. Deep nesting (32 levels via RenderOwned)
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var deepRoot = new DeepNestingNode(31);
        ComponentId deepId = host.MountRoot(deepRoot);
        deepRoot.MountChain(host, deepId);
        InteractionSnapshot empty = default;
        (double deepMed, double deepP95, double deepMax, long deepGc) = MeasureWorkload(
            warmup,
            samples,
            () =>
            {
                FrameBuilder b = arena.BeginFrame(800f, 600f, 1f, in empty, host);
                b.RenderOwned(deepRoot, deepId);
            });
        Assert.Equal(0L, deepGc);

        // 2. 1,000 fragment calls (RenderFragment.Invoke enters owner scope directly since A8a)
        var fragOwner = new SimpleEventCounter();
        ComponentId fragOwnerId = new(5, 1);
        var frag = new RenderFragment(
            fragOwner,
            fragOwnerId,
            static (object unusedOwner, scoped ref FrameBuilder fb, ComponentId oid, uint scope) =>
            {
                _ = oid;
                _ = scope;
                uint k = fb.RequireOwnerAndResolveKey(1u, out ComponentId active);
                _ = fb.Box(Style.Default, active.Value, k);
            },
            scopeKey: 17u);
        (double fragMed, double fragP95, double fragMax, long fragGc) = MeasureWorkload(
            warmup,
            samples,
            () =>
            {
                FrameBuilder b = arena.BeginFrame(800f, 600f, 1f, in empty, host);
                _ = b.OpenCol(Style.Default);
                for (uint i = 1u; i <= 1000u; i++)
                {
                    frag.Invoke(ref b, itemKey: i);
                }

                b.CloseCol();
            });
        Assert.Equal(0L, fragGc);

        // 3. 10,000 interaction queries
        var snap = new InteractionSnapshot(
            hoveredComponentId: 5u,
            hoveredStableKey: 1u,
            pressedComponentId: 0u,
            pressedStableKey: 0u,
            focusedComponentId: 5u,
            focusedStableKey: 2u,
            isKeyboardFocus: true);
        (double queryMed, double queryP95, double queryMax, long queryGc) = MeasureWorkload(
            warmup,
            samples,
            () =>
            {
                FrameBuilder b = arena.BeginFrame(800f, 600f, 1f, in snap, host);
                int hits = 0;
                for (uint i = 1u; i <= 10_000u; i++)
                {
                    if (b.IsHovered(5u, i & 3u) || b.ShouldShowFocusRing(5u, i & 3u))
                    {
                        hits++;
                    }
                }

                _ = hits;
            });
        Assert.Equal(0L, queryGc);

        // 4 & 5. Memoized frame hit & miss
        var memoHost = new ComponentHost();
        var memoParent = new MemoizedParent();
        ComponentId memoParentId = memoHost.MountRoot(memoParent);
        memoParent.ChildId = memoHost.MountChild(memoParentId, 1u, 1u, memoParent.Child);
        FrameBuilder seed = arena.BeginFrame(800f, 600f, 1f, in empty, memoHost);
        memoHost.RenderRoot(ref seed, memoParentId);

        (double hitMed, double hitP95, double hitMax, long hitGc) = MeasureWorkload(
            warmup,
            samples,
            () =>
            {
                memoParent.ForceChild = false;
                FrameBuilder b = arena.BeginFrame(800f, 600f, 1f, in empty, memoHost);
                memoHost.RenderRoot(ref b, memoParentId);
            });
        Assert.Equal(0L, hitGc);

        (double missMed, double missP95, double missMax, long missGc) = MeasureWorkload(
            warmup,
            samples,
            () =>
            {
                memoParent.ForceChild = true;
                FrameBuilder b = arena.BeginFrame(800f, 600f, 1f, in empty, memoHost);
                memoHost.RenderRoot(ref b, memoParentId);
            });
        Assert.Equal(0L, missGc);

        _output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"M15_SYNC_BASELINE DeepNest32:    med={deepMed:F4}ms p95={deepP95:F4}ms max={deepMax:F4}ms gc={deepGc}B"));
        _output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"M15_SYNC_BASELINE Frag1000:      med={fragMed:F4}ms p95={fragP95:F4}ms max={fragMax:F4}ms gc={fragGc}B"));
        _output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"M15_SYNC_BASELINE Query10000:    med={queryMed:F4}ms p95={queryP95:F4}ms max={queryMax:F4}ms gc={queryGc}B"));
        _output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"M15_SYNC_BASELINE MemoHit:       med={hitMed:F4}ms p95={hitP95:F4}ms max={hitMax:F4}ms gc={hitGc}B"));
        _output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"M15_SYNC_BASELINE MemoMiss:      med={missMed:F4}ms p95={missP95:F4}ms max={missMax:F4}ms gc={missGc}B"));

        if (string.Equals(Environment.GetEnvironmentVariable("RAVIA_ENFORCE_BENCH_CEILINGS"), "1", StringComparison.Ordinal))
        {
            Assert.True(deepP95 <= 0.10, $"DeepNest32 p95={deepP95:F4}ms exceeded 0.10 ms §5 ceiling.");
            Assert.True(fragP95 <= 0.50, $"Frag1000 p95={fragP95:F4}ms exceeded 0.50 ms §5 ceiling.");
            Assert.True(queryP95 <= 0.50, $"Query10000 p95={queryP95:F4}ms exceeded 0.50 ms §5 ceiling.");
            Assert.True(hitP95 <= 0.15, $"MemoHit p95={hitP95:F4}ms exceeded 0.15 ms §5 ceiling.");
            Assert.True(missP95 <= 0.50, $"MemoMiss p95={missP95:F4}ms exceeded 0.50 ms §5 ceiling.");
        }
    }

    private static (double MedianMs, double P95Ms, double MaxMs, long AllocatedBytes) MeasureWorkload(
        int warmup,
        int samples,
        Action workload)
    {
        for (int i = 0; i < warmup; i++)
        {
            workload();
        }

        double[] timings = new double[samples];
        double tickToMs = 1000.0 / Stopwatch.Frequency;
        long beforeGc = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < samples; i++)
        {
            long start = Stopwatch.GetTimestamp();
            workload();
            long elapsed = Stopwatch.GetTimestamp() - start;
            timings[i] = elapsed * tickToMs;
        }

        long gcDelta = GC.GetAllocatedBytesForCurrentThread() - beforeGc;
        Array.Sort(timings);
        double median = timings[samples / 2];
        double p95 = timings[(int)Math.Ceiling(samples * 0.95) - 1];
        double max = timings[samples - 1];
        return (median, p95, max, gcDelta);
    }
}
