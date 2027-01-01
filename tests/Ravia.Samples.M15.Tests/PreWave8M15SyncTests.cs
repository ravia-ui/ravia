using Xunit;

namespace Ravia.Samples.M15.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class PreWave8M15SyncTests
{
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
        public bool ShouldThrow { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (ShouldThrow)
            {
                throw new InvalidOperationException("Nested render fault");
            }

            _ = b.Box(Style.Default, selfId.Value, 1u);
        }
    }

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
}
