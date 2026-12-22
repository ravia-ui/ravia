using Xunit;

namespace Ravia.Tests;

public sealed class M4b1RippleAndPresenceTests
{
    [Fact]
    public void RipplePool_LifecycleEvictionBackgroundPauseAndZeroGc()
    {
        var host = new ComponentHost();
        ComponentId comp = host.MountRoot(new RippleBoxComponent());
        RipplePool pool = host.Ripples;

        // Value equality for RippleEffect struct.
        var r1 = new RippleEffect(1u, 0.25f, 0.75f, 20f, 0.2f, 0f, ColorToken.FromTheme(ThemeColorId.Accent));
        var r2 = new RippleEffect(1u, 0.25f, 0.75f, 20f, 0.2f, 0f, ColorToken.FromTheme(ThemeColorId.Accent));
        var r3 = new RippleEffect(2u, 0.25f, 0.75f, 20f, 0.2f, 0f, ColorToken.FromTheme(ThemeColorId.TextPrimary));
        Assert.True(r1 == r2);
        Assert.True(r1.Equals((object)r2));
        Assert.False(r1.Equals((object)"other"));
        Assert.True(r1 != r3);
        Assert.Equal(r1.GetHashCode(), r2.GetHashCode());

        pool.Trigger(comp, 10u, 0.25f, 0.75f, 60f, startHeld: true, host);
        Assert.Equal(1, pool.ActiveCount);
        Assert.True(pool.HasActiveRipples);

        // Background pause freezes progress.
        host.NotifyLifecycleChanged(AppLifecycleState.Background);
        Assert.False(pool.Step(0.1f, host));
        host.NotifyLifecycleChanged(AppLifecycleState.Active);

        // Step while held: expands & stays active.
        Assert.True(pool.Step(0.1f, host));
        Span<RippleEffect> dest = stackalloc RippleEffect[4];
        int copied = pool.CopyActiveForNode(comp, 10u, 3u, ColorToken.FromTheme(ThemeColorId.Accent), dest);
        Assert.Equal(1, copied);
        Assert.Equal(3u, dest[0].TargetNodeIndex);
        Assert.True(dest[0].RadiusPt > 10f && dest[0].Alpha > 0f);

        // Release & step to completion -> 0 active ripples (0.0% idle CPU).
        pool.Release(comp, 10u, host);
        pool.Release(comp, 999u, host); // Non-existent key is a no-op.
        for (int i = 0; i < 60; i++)
        {
            _ = pool.Step(0.016f, host);
        }

        Assert.Equal(0, pool.ActiveCount);
        Assert.False(pool.HasActiveRipples);

        // 32-slot cap evicts oldest smoothly without throwing or allocating.
        for (int i = 0; i < 40; i++)
        {
            pool.Trigger(comp, (uint)(100 + i), 0.5f, 0.5f, 50f, startHeld: false);
        }

        Assert.Equal(RipplePool.DefaultCapacity, pool.ActiveCount);

        // Zero-GC steady-state step + copy loop.
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            _ = pool.Step(0.008f, host);
            _ = pool.CopyActiveForNode(comp, 139u, 0u, ColorToken.FromTheme(ThemeColorId.TextPrimary), dest);
        }

        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, after - before);

        pool.RemoveComponent(comp);
        Assert.Equal(0, pool.ActiveCount);
    }

    private static void RenderHost(
        FrameArena arena,
        ComponentHost host,
        ComponentId rootId,
        float width,
        float height,
        InteractionSnapshot interaction = default)
    {
        host.BeginRenderFrame();
        FrameBuilder b = arena.BeginFrame(width, height, 1f);
        b.AttachContext(in interaction, host);
        host.RenderRoot(ref b, rootId);
        host.PruneUnvisitedChildren();
    }

    [Fact]
    public void InteractionController_RippleBoxWithoutOnClick_TriggersAndReleasesWithoutSpuriousClick()
    {
        using var arena = new FrameArena();
        using var gpu = new Ravia.Gpu.RaviaGpuContext();
        var host = new ComponentHost();
        var root = new RippleBoxComponent();
        ComponentId rootId = host.MountRoot(root);
        var controller = new InteractionController();

        RenderHost(arena, host, rootId, 200f, 100f);
        gpu.ComputeLayout(arena);

        // Pointer down on Ripple-only box (100x50 at (0,0), no OnClick, no Clickable flag) triggers ripple at local UV (0.5, 0.5).
        Assert.True(controller.HandlePointerDown(arena, host, 50f, 25f));
        Assert.Equal(1, host.Ripples.ActiveCount);
        Assert.True(host.HasActiveControlAnimations);

        // Re-render populates FrameArena.ActiveRipples with 1 RippleEffect using Accent color.
        RenderHost(arena, host, rootId, 200f, 100f, controller.Snapshot);
        gpu.ComputeLayout(arena);
        Assert.Equal(1u, arena.RippleCount);
        Assert.Equal(1u, arena.ActiveRipples[0].TargetNodeIndex);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), arena.ActiveRipples[0].Color);
        Assert.InRange(arena.ActiveRipples[0].OriginU, 0.49f, 0.51f);
        Assert.InRange(arena.ActiveRipples[0].OriginV, 0.49f, 0.51f);

        // Pointer up releases held ripple without firing Click.
        Assert.True(controller.HandlePointerUp(arena, host, 50f, 25f));
        Assert.Equal(0, root.ClickCount);

        // Keyboard Enter on focused ripple button triggers centered ripple with TextPrimary (Auto) + Click.
        Assert.True(controller.HandleKeyDown(arena, host, KeyCode.Tab, KeyModifiers.None));
        Assert.True(controller.HandleKeyDown(arena, host, KeyCode.Enter, KeyModifiers.None));
        Assert.Equal(1, root.ClickCount);
        Assert.Equal(2, host.Ripples.ActiveCount);
        RenderHost(arena, host, rootId, 200f, 100f, controller.Snapshot);
        Assert.Equal(2u, arena.RippleCount);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.TextPrimary), arena.ActiveRipples[1].Color);

        // Pointer cancel (e.g. mobile touch-scroll interception) releases held ripples so idle CPU returns to 0%.
        _ = controller.HandlePointerDown(arena, host, 50f, 25f);
        Assert.True(controller.HandlePointerCancel(host));
        for (int i = 0; i < 60; i++)
        {
            _ = host.StepControlAnimations(0.016f);
        }

        Assert.Equal(0, host.Ripples.ActiveCount);
        Assert.False(host.Ripples.HasActiveRipples);

        // Window resign-key releases all held ripples.
        _ = controller.HandlePointerDown(arena, host, 50f, 25f);
        Assert.True(controller.HandleWindowResignKey(host));

        // Ripple under a transformed VisualEffect ancestor maps pointer coordinates through inverse transform.
        root.ApplyAncestorTransform = true;
        RenderHost(arena, host, rootId, 200f, 100f, controller.Snapshot);
        gpu.ComputeLayout(arena);
        Assert.True(controller.HandlePointerDown(arena, host, 70f, 35f));
        Assert.True(controller.HandlePointerUp(arena, host, 70f, 35f));
    }

    [Fact]
    public void AnimatedPresence_ExitSuppressesInteractionOnMemoizedChildren_UnmountsAndFiresCallbackAfterPrune()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var root = new PresenceHostComponent();
        ComponentId rootId = host.MountRoot(root);

        // Frame 1: Visible=true -> Mounted, child mounted, interactive button has Clickable flag.
        RenderHost(arena, host, rootId, 300f, 200f);
        Assert.Equal(1, root.ChildMountedCount);
        Assert.Equal(0, root.ChildDisposedCount);
        Assert.Equal(0, root.ExitCompleteCount);
        Assert.True(HasClickableButton(arena));

        // Frame 2: toggle Visible=false -> enters Exiting, child STILL mounted, interaction suppressed even on memoized child!
        root.Visible = false;
        RenderHost(arena, host, rootId, 300f, 200f);
        Assert.Equal(0, root.ChildDisposedCount);
        Assert.Equal(0, root.ExitCompleteCount);
        Assert.False(HasClickableButton(arena), "Exiting AnimatedPresence must suppress InteractionFlags on memoized child buttons.");

        // Re-entering mid-exit: toggle Visible=true before exit finishes -> interrupts exit without unmounting child!
        _ = host.StepControlAnimations(0.05f);
        root.Visible = true;
        RenderHost(arena, host, rootId, 300f, 200f);
        Assert.Equal(1, root.ChildMountedCount);
        Assert.Equal(0, root.ChildDisposedCount);
        Assert.True(HasClickableButton(arena));

        // Now exit completely -> settles -> next render unmounts child, prunes it, and fires OnExitComplete strictly AFTER child Dispose!
        root.Visible = false;
        RenderHost(arena, host, rootId, 300f, 200f);
        for (int i = 0; i < 40; i++)
        {
            _ = host.StepControlAnimations(0.016f);
            RenderHost(arena, host, rootId, 300f, 200f);
        }

        Assert.Equal(1, root.ChildDisposedCount);
        Assert.Equal(1, root.ExitCompleteCount);
        Assert.True(root.ChildWasDisposedBeforeExitCallback, "OnExitComplete must fire strictly after PruneUnvisitedChildren disposes exiting children.");
        Assert.False(host.HasActiveControlAnimations);
    }

    [Fact]
    public void AnimatedPresence_ManualProgressAndKickSpringRelease_ZeroGcSteadyState()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var root = new PresenceHostComponent { UseSpringMotion = true, AnimateOnInitialMount = true };
        ComponentId rootId = host.MountRoot(root);

        RenderHost(arena, host, rootId, 300f, 200f);
        // Gesture drag override at 0.45 progress.
        root.ManualProgress = 0.45f;
        root.ManualVelocity = -1.5f;
        RenderHost(arena, host, rootId, 300f, 200f);
        Assert.True(arena.VisualEffectCount > 0);
        Assert.InRange(arena.ActiveVisualEffects[0].Opacity, 0.44f, 0.46f);

        // Release gesture toward exit (Visible=false, ManualProgress=null) -> KickSpring hands off velocity.
        root.Visible = false;
        root.ManualProgress = null;
        RenderHost(arena, host, rootId, 300f, 200f);
        Assert.True(host.HasActiveControlAnimations);

        // Zero-GC steady-state animation tick loop.
        for (int w = 0; w < 3; w++)
        {
            _ = host.StepControlAnimations(0.016f);
            RenderHost(arena, host, rootId, 300f, 200f);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 15; i++)
        {
            _ = host.StepControlAnimations(0.016f);
            RenderHost(arena, host, rootId, 300f, 200f);
        }

        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, after - before);
    }

    [Fact]
    public void AnimatedPresence_NonSpringManualReleasePresetsStyleAndListMutationInExitCallback()
    {
        // Presets + PresenceTransition / PresenceState equality coverage.
        PresenceTransition[] presets =
        [
            PresenceTransition.None,
            PresenceTransition.Fade,
            PresenceTransition.SlideUpFade,
            PresenceTransition.SlideDownFade,
            PresenceTransition.SlideLeftFade,
            PresenceTransition.SlideRightFade,
            PresenceTransition.ScaleFade,
        ];
        Assert.NotEqual(PresenceTransition.SlideUpFade, PresenceTransition.SlideDownFade);
        Assert.True(PresenceTransition.Fade == new PresenceTransition(0f, 0f, 1f, 1f, 0f));
        Assert.True(PresenceTransition.Fade.Equals((object)PresenceTransition.Fade));
        Assert.False(PresenceTransition.Fade.Equals((object)"x"));
        Assert.Equal(PresenceTransition.Fade.GetHashCode(), new PresenceTransition(0f, 0f, 1f, 1f, 0f).GetHashCode());
        Assert.Equal(7, presets.Length);

        var ps1 = new PresenceState(PresencePhase.Exiting, 0.5f);
        var ps2 = new PresenceState(PresencePhase.Exiting, 0.5f);
        var ps3 = new PresenceState(PresencePhase.Entering, 0.5f);
        Assert.True(ps1 == ps2);
        Assert.True(ps1 != ps3);
        Assert.True(ps1.Equals((object)ps2));
        Assert.False(ps1.Equals((object)"x"));
        Assert.Equal(ps1.GetHashCode(), ps2.GetHashCode());

        // 1. Non-spring ManualProgress release with zero velocity tweens smoothly from 0.4 -> 0 (no snap to 1.0).
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var root = new PresenceHostComponent
        {
            StartVisible = false,
            UseSpringMotion = false,
            DisableInteractionWhileExiting = false,
            WrapperStyleOverride = StyleOverride.Merge(StyleOverride.Empty.WithFlexGrow(1f), StyleOverride.Empty.WithOpacity(0.9f)),
        };
        ComponentId rootId = host.MountRoot(root);
        // Starts unmounted (Visible == false), then opens via ManualProgress while unmounted, then toggles Visible=true.
        RenderHost(arena, host, rootId, 300f, 200f);
        root.ManualProgress = 0.25f;
        RenderHost(arena, host, rootId, 300f, 200f);
        root.ManualProgress = null;
        root.Visible = true;
        RenderHost(arena, host, rootId, 300f, 200f);
        for (int i = 0; i < 20; i++)
        {
            _ = host.StepControlAnimations(0.016f);
            RenderHost(arena, host, rootId, 300f, 200f);
        }

        Assert.Equal(PresencePhase.Mounted, root.LastPresencePhase);
        Assert.Equal(1f, root.LastPresenceProgress);

        root.ManualProgress = 0.4f;
        root.ManualVelocity = 0f;
        RenderHost(arena, host, rootId, 300f, 200f);

        root.Visible = false;
        root.ManualProgress = null;
        RenderHost(arena, host, rootId, 300f, 200f);
        Assert.True(arena.VisualEffectCount > 0);
        Assert.InRange(arena.ActiveVisualEffects[0].Opacity, 0.30f, 0.38f);
        // DisableInteractionWhileExiting=false keeps button interactive during exit.
        Assert.True(HasClickableButton(arena));

        // 2. Non-spring ManualProgress release with non-zero velocity kicks spring and sustains across frame 2+.
        root.Visible = true;
        root.ManualProgress = 0.45f;
        root.ManualVelocity = -2.0f;
        RenderHost(arena, host, rootId, 300f, 200f);

        root.Visible = false;
        root.ManualProgress = null;
        RenderHost(arena, host, rootId, 300f, 200f);
        float opFrame1 = arena.ActiveVisualEffects[0].Opacity;
        _ = host.StepControlAnimations(0.016f);
        RenderHost(arena, host, rootId, 300f, 200f);
        float opFrame2 = arena.ActiveVisualEffects[0].Opacity;
        Assert.True(opFrame2 < opFrame1, $"Expected velocity-kicked spring release to continue decreasing: {opFrame1} -> {opFrame2}");

        // Settle exit and verify list mutation inside OnExitComplete succeeds strictly after OnUnmount!
        for (int i = 0; i < 60; i++)
        {
            _ = host.StepControlAnimations(0.016f);
            RenderHost(arena, host, rootId, 300f, 200f);
        }

        Assert.True(root.ChildUnmountedBeforeExitCallback);
        Assert.Empty(root.Items);
    }

    [Fact]
    public void ComponentHost_PostPruneCallbacks_PreserveMoreThan32CompletionsInOneFrameWithZeroSteadyStateGc()
    {
        var host = new ComponentHost();
        int invoked = 0;
        var counter = new Action(() => invoked++);
        static void InvokeCounter(object owner) => ((Action)owner)();
        var cb = new RaviaCallback(counter, InvokeCounter);

        // First burst of 48 simultaneous completions grows the backing queue and preserves every callback.
        for (int i = 0; i < 48; i++)
        {
            host.EnqueuePostPruneCallback(cb);
        }

        host.PruneUnvisitedChildren();
        Assert.Equal(48, invoked);

        // Once grown to the high-water mark, repeated 48-callback frames incur 0 B GC.
        long beforeGc = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 0; frame < 5; frame++)
        {
            for (int i = 0; i < 48; i++)
            {
                host.EnqueuePostPruneCallback(cb);
            }

            host.PruneUnvisitedChildren();
        }

        long afterGc = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(48 * 6, invoked);
        Assert.Equal(0L, afterGc - beforeGc);
    }

    private static bool HasClickableButton(FrameArena arena)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if ((nodes[i].InteractionFlags & InteractionFlags.Clickable) != 0)
            {
                return true;
            }
        }

        return false;
    }

    private sealed class RippleBoxComponent : RaviaComponent
    {
        public int ClickCount { get; private set; }
        public bool ApplyAncestorTransform { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rowStyle = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(100f) };
            if (ApplyAncestorTransform)
            {
                VisualEffect fx = new(20f, 10f, 1f, 1f, 1f, 0f, 0.5f, 0.5f);
                b.AttachVisualEffect(ref rowStyle, in fx);
            }

            _ = b.OpenRow(in rowStyle, selfId.Value, 100u);

            _ = b.Box(
                Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(50f) },
                selfId.Value,
                1u,
                InteractionFlags.Ripple,
                ElementNode.NoEventSlot,
                RippleColorMode.Accent);
            _ = b.OpenButton(
                Style.Default with { Width = Dimension.Px(60f), Height = Dimension.Px(50f) },
                selfId.Value,
                2u,
                InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple,
                1,
                rippleColorMode: RippleColorMode.Auto);
            b.CloseButton();
            b.CloseRow();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.Click)
            {
                ClickCount++;
            }
        }
    }

    private sealed class PresenceHostComponent : RaviaComponent
    {
        private bool _visible = true;
        private float? _manualProgress;
        public bool StartVisible { init => _visible = value; }
        public bool UseSpringMotion { get; set; }
        public bool AnimateOnInitialMount { get; set; }
        public bool DisableInteractionWhileExiting { get; set; } = true;
        public StyleOverride WrapperStyleOverride { get; set; }
        public float ManualVelocity { get; set; }
        public List<string> Items { get; } = ["toast-1"];

        public int ChildMountedCount { get; private set; }
        public int ChildUnmountedCount { get; private set; }
        public int ChildDisposedCount { get; private set; }
        public int ExitCompleteCount { get; private set; }
        public bool ChildWasDisposedBeforeExitCallback { get; private set; }
        public bool ChildUnmountedBeforeExitCallback { get; private set; }
        public PresencePhase LastPresencePhase { get; private set; }
        public float LastPresenceProgress { get; private set; }

        public bool Visible
        {
            get => _visible;
            set
            {
                _visible = value;
                StateHasChanged();
            }
        }

        public float? ManualProgress
        {
            get => _manualProgress;
            set
            {
                _manualProgress = value;
                StateHasChanged();
            }
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default with { Width = Dimension.Px(300f), Height = Dimension.Px(200f) }, selfId.Value, 1u);

            if (!b.TryGetChild<AnimatedPresence>(selfId, 1u, 0u, out AnimatedPresence? presence, out ComponentId presId))
            {
                presence = new AnimatedPresence();
                presId = b.MountChild(selfId, 1u, 0u, presence);
            }

            bool changed = false;
            if (presence!.Visible != _visible) { presence.Visible = _visible; changed = true; }
            if (presence.UseSpring != UseSpringMotion) { presence.UseSpring = UseSpringMotion; changed = true; }
            if (presence.AnimateOnInitialMount != AnimateOnInitialMount) { presence.AnimateOnInitialMount = AnimateOnInitialMount; changed = true; }
            if (presence.DisableInteractionWhileExiting != DisableInteractionWhileExiting) { presence.DisableInteractionWhileExiting = DisableInteractionWhileExiting; changed = true; }
            if (!presence.Style.Equals(WrapperStyleOverride)) { presence.Style = WrapperStyleOverride; changed = true; }
            if (presence.ManualProgress != _manualProgress) { presence.ManualProgress = _manualProgress; changed = true; }
            if (presence.ManualVelocity != ManualVelocity) { presence.ManualVelocity = ManualVelocity; changed = true; }
            if (presence.DurationMs != 160) { presence.DurationMs = 160; changed = true; }
            var cb = new RaviaCallback(this, HandleExitCompleteStatic);
            if (!presence.OnExitComplete.Equals(cb)) { presence.OnExitComplete = cb; changed = true; }
            var frag = new RenderFragment(this, selfId, RenderChildFragment);
            if (!presence.ChildContent.Equals(frag)) { presence.ChildContent = frag; changed = true; }
            b.RenderChild(presence, presId, paramsChanged: changed);
            LastPresencePhase = presence.Phase;
            LastPresenceProgress = presence.Progress;
            b.CloseCol();
        }

        private static void RenderChildFragment(object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey)
        {
            var self = (PresenceHostComponent)owner;
            if (!b.TryGetChild<MemoizedPresenceChild>(ownerId, 2u, scopeKey, out MemoizedPresenceChild? child, out ComponentId childId))
            {
                child = new MemoizedPresenceChild(self);
                childId = b.MountChild(ownerId, 2u, scopeKey, child);
            }

            b.RenderChild(child!, childId, paramsChanged: false);
        }

        private static void HandleExitCompleteStatic(object owner)
        {
            var self = (PresenceHostComponent)owner;
            self.ExitCompleteCount++;
            self.ChildWasDisposedBeforeExitCallback = self.ChildDisposedCount > 0;
            self.ChildUnmountedBeforeExitCallback = self.ChildUnmountedCount > 0;
            if (self.Items.Count > 0)
            {
                self.Items.RemoveAt(0);
            }
        }

        private sealed class MemoizedPresenceChild : RaviaComponent, IDisposable
        {
            private readonly PresenceHostComponent _parent;

            public MemoizedPresenceChild(PresenceHostComponent parent) => _parent = parent;

            protected override void OnInitialized() => _parent.ChildMountedCount++;

            public override void OnUnmount() => _parent.ChildUnmountedCount++;

            public void Dispose() => _parent.ChildDisposedCount++;

            public override void Render(scoped ref FrameBuilder b)
            {
                ComponentId selfId = b.OwnerId;
                _ = b.OpenButton(
                    Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(40f) },
                    selfId.Value,
                    10u);
                _ = b.Text(Style.Default, "Click"u8);
                b.CloseButton();
            }
        }
    }
}
