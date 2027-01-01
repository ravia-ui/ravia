using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Portable.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class MotionEngineTests
{
    private sealed class RecordingRenderer : IFrameRenderer
    {
        public int FullRenderCalls { get; private set; }
        public int CachedRedrawCalls { get; private set; }
        public int SetThemeCalls { get; private set; }
        public ThemePalette LastPalette { get; private set; }

        public void Resize(uint physicalWidth, uint physicalHeight) { }

        public void SetTheme(in ThemePalette palette)
        {
            SetThemeCalls++;
            LastPalette = palette;
        }

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            FullRenderCalls++;
            return default;
        }

        public RaviaRenderStats RenderFrame(FrameArena arena, in ThemePalette palette, out long cachedFrameGeneration)
        {
            FullRenderCalls++;
            LastPalette = palette;
            cachedFrameGeneration = FullRenderCalls;
            return default;
        }

        public RaviaRenderStats RedrawCached()
        {
            CachedRedrawCalls++;
            return default;
        }

        public bool TryRedrawCached(long expectedFrameGeneration, in ThemePalette palette, out RaviaRenderStats stats)
        {
            LastPalette = palette;
            CachedRedrawCalls++;
            stats = default;
            return true;
        }
    }

    private sealed class MotionHotLoopComponent : RaviaComponent
    {
        public bool Highlighted { get; set; }
        public bool ShowSpinner { get; set; } = true;
        public float TargetY { get; set; }
        public bool UseColorOnly { get; set; }

        public void TriggerHighlight(bool value)
        {
            Highlighted = value;
            StateHasChanged();
        }

        public void SetShowSpinner(bool show)
        {
            ShowSpinner = show;
            StateHasChanged();
        }

        public override void Render(ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            // Imperative spring + tween + loop + color transition using key = 1u (must NOT collide with compiler stableKey = 1u).
            float springVal = b.UseSpring(selfId, key: 1u, TargetY, SpringConfig.Snappy);
            float tweenVal = b.UseTween(selfId, key: 2u, Highlighted ? 1f : 0f, 0.25f, EasingCurve.EaseOut);
            float loopVal = b.UseLoop(selfId, key: 3u, 0f, 10f, 1.0f, EasingCurve.EaseInOut, LoopMode.PingPong);
            ColorToken colorVal = b.UseColorTransition(
                selfId,
                key: 4u,
                Highlighted ? ColorToken.FromTheme(ThemeColorId.Accent) : ColorToken.FromTheme(ThemeColorId.Surface),
                0.2f,
                EasingCurve.EaseInOut);

            Style rootStyle = Style.Default with
            {
                Width = Dimension.Px(400f),
                Height = Dimension.Px(300f),
                Background = colorVal,
            };
            _ = b.OpenCol(in rootStyle, selfId.Value, 100u);

            // Node with declarative transition-all on stableKey = 1u (same numeric key as imperative UseSpring above!).
            Style cardStyle = Style.Default with
            {
                Width = Dimension.Px(120f),
                Height = Dimension.Px(60f),
                Background = Highlighted ? ColorToken.FromTheme(ThemeColorId.Accent) : ColorToken.FromTheme(ThemeColorId.Surface),
                BorderColor = Highlighted ? ColorToken.FromTheme(ThemeColorId.FocusRing) : ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                BorderRadius = Highlighted ? Corners.All(16f) : Corners.All(4f),
                ShadowBlur = Highlighted ? 12f : 2f,
                ShadowColor = ColorToken.FromTheme(ThemeColorId.Shadow),
            };
            VisualEffect cardFx = VisualEffect.Identity with
            {
                Opacity = Highlighted ? 0.6f : 1f,
                TranslateX = springVal * 0.1f + loopVal * 0.05f,
                TranslateY = Highlighted ? -4f : 0f,
                ScaleX = Highlighted ? 0.95f : 1f,
                ScaleY = Highlighted ? 0.95f : 1f,
            };
            bool hasFx = true;
            var spec = new TransitionSpec(
                UseColorOnly ? TransitionProperty.Colors : TransitionProperty.All,
                0.2f,
                EasingCurve.EaseInOut);
            _ = b.ApplyTransition(selfId, 1u, ref cardStyle, ref cardFx, ref hasFx, in spec);
            if (hasFx)
            {
                b.AttachVisualEffect(ref cardStyle, in cardFx);
            }

            _ = b.Box(in cardStyle, selfId.Value, 1u, InteractionFlags.Clickable | InteractionFlags.Hoverable);

            if (ShowSpinner)
            {
                Style spinStyle = Style.Default with
                {
                    Width = Dimension.Px(24f),
                    Height = Dimension.Px(24f),
                    Background = ColorToken.FromTheme(ThemeColorId.Accent),
                };
                VisualEffect spinFx = VisualEffect.Identity with { Opacity = Math.Clamp(0.5f + (0.5f * tweenVal), 0f, 1f) };
                bool spinHasFx = true;
                b.ApplyPresetAnimation(selfId, 2u, ref spinStyle, ref spinFx, ref spinHasFx, PresetAnimation.Spin);
                if (spinHasFx)
                {
                    b.AttachVisualEffect(ref spinStyle, in spinFx);
                }

                _ = b.Box(in spinStyle, selfId.Value, 2u);
            }

            b.CloseCol();
        }
    }

    [Fact]
    public void AutoPauseAndPrune_IfHiddenAndBackgroundGuaranteeZeroIdleCpu()
    {
        var root = new MotionHotLoopComponent { ShowSpinner = true };
        var scene = new ComponentScene<MotionHotLoopComponent>(root);
        using var arena = new FrameArena();
        var renderer = new RecordingRenderer();
        var loop = new FrameLoopController(scene, arena, renderer, new ViewportMetrics(400f, 300f, 1f, 400u, 300u));

        // Initial render spawns spinner (PresetAnimation.Spin) + UseLoop.
        _ = loop.StepIfDirty();
        Assert.True(scene.Host.Animations.HasActiveAnimations);
        Assert.True(loop.HasActiveAnimations);

        // Entering Background must auto-pause AnimationPool so Step() is a no-op and HasActiveAnimations == false.
        loop.HandleLifecycleChanged(AppLifecycleState.Background);
        Assert.True(scene.Host.Animations.IsPaused);
        Assert.False(scene.Host.Animations.HasActiveAnimations);
        Assert.False(loop.HasActiveAnimations);
        Assert.False(loop.TickAnimations(0.016f));
        Assert.Equal(FrameStepKind.Idle, loop.StepIfDirty().Kind);

        // Returning to Active resumes cleanly.
        loop.HandleLifecycleChanged(AppLifecycleState.Active);
        Assert.False(scene.Host.Animations.IsPaused);
        Assert.True(scene.Host.Animations.HasActiveAnimations);
        _ = loop.StepIfDirty();

        // Hide spinner and stop imperative loop via a minimal component to verify @if-hide pruning.
        var toggleRoot = new SpinnerOnlyComponent { ShowSpinner = true };
        var toggleScene = new ComponentScene<SpinnerOnlyComponent>(toggleRoot);
        using var arena2 = new FrameArena();
        var loop2 = new FrameLoopController(toggleScene, arena2, new RecordingRenderer(), new ViewportMetrics(200f, 200f, 1f, 200u, 200u));

        _ = loop2.StepIfDirty();
        Assert.True(toggleScene.HasActiveAnimations);

        toggleRoot.SetShow(false);
        _ = loop2.StepIfDirty();
        Assert.False(toggleScene.HasActiveAnimations);
        Assert.False(loop2.HasActiveAnimations);
        Assert.False(loop2.TickAnimations(0.016f));
        Assert.Equal(FrameStepKind.Idle, loop2.StepIfDirty().Kind);
    }

    [Fact]
    public void ThemeSwap_MidFlightColorTransitionMarksLayoutDirty_RestingUsesO1CachedThemeRedraw()
    {
        var root = new MotionHotLoopComponent { ShowSpinner = false, UseColorOnly = true };
        var scene = new ComponentScene<MotionHotLoopComponent>(root, enableThemeToggleKey: true);
        using var arena = new FrameArena();
        var renderer = new RecordingRenderer();
        var loop = new FrameLoopController(scene, arena, renderer, new ViewportMetrics(400f, 300f, 1f, 400u, 300u));

        // Initial render (settled, no color transitions yet; only UseLoop runs on scalar slot).
        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
        Assert.False(scene.HasActiveColorAnimations);

        // At rest (0 color transitions), pressing T must use O(1) CachedThemeRedraw without relayout!
        Assert.True(loop.HandleKeyDown(KeyCode.T));
        Assert.Equal(FrameStepKind.CachedThemeRedraw, loop.StepIfDirty().Kind);
        Assert.Equal(1, renderer.FullRenderCalls);
        Assert.Equal(1, renderer.CachedRedrawCalls);

        // Start a mid-flight color transition.
        root.TriggerHighlight(true);
        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
        Assert.True(scene.HasActiveColorAnimations);

        // Pressing T while color transition is active must sync arena palette AND trigger FullRender so endpoint updates smoothly.
        Assert.True(loop.HandleKeyDown(KeyCode.T));
        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
        Assert.Equal(ThemePalettes.Dark.GetColor(ThemeColorId.AppBackground), arena.ActivePalette.GetColor(ThemeColorId.AppBackground));

        // Memoized child owning an active color transition must be invalidated and re-rendered immediately on T-key swap.
        var memoParent = new MemoColorParentComponent();
        var memoScene = new ComponentScene<MemoColorParentComponent>(memoParent, enableThemeToggleKey: true);
        using var memoArena = new FrameArena();
        var memoLoop = new FrameLoopController(memoScene, memoArena, new RecordingRenderer(), new ViewportMetrics(200f, 100f, 1f, 200u, 100u));

        _ = memoLoop.StepIfDirty();
        Assert.Equal(1, memoParent.Child!.RenderCalls);

        // Start a mid-flight color transition on the child and settle one render so child is clean/memoizable.
        memoParent.Child.Toggle();
        _ = memoLoop.StepIfDirty();
        Assert.Equal(2, memoParent.Child.RenderCalls);
        Assert.True(memoScene.HasActiveColorAnimations);
        Assert.False(memoScene.Host.IsComponentDirty(memoParent.Child.Id));

        // Swap theme via T key WITHOUT calling TickAnimations first: child must be marked dirty and re-render!
        Assert.True(memoLoop.HandleKeyDown(KeyCode.T));
        Assert.True(memoScene.Host.IsComponentDirty(memoParent.Child.Id));
        _ = memoLoop.StepIfDirty();
        Assert.Equal(3, memoParent.Child.RenderCalls);

        // Loop with periodSeconds <= 0 must release/deactivate an active loop slot and restart cleanly when > 0 again.
        var loopPool = new AnimationPool();
        var loopOwner = new ComponentId(7, 1);
        _ = loopPool.UseLoopPhase(loopOwner, 1u, 1.0f, LoopMode.Repeat, out bool loopAct1);
        Assert.True(loopAct1);
        Assert.True(loopPool.HasActiveAnimations);
        _ = loopPool.UseLoopPhase(loopOwner, 1u, 0f, LoopMode.Repeat, out bool loopAct2);
        Assert.False(loopAct2);
        Assert.False(loopPool.HasActiveAnimations);
        _ = loopPool.UseLoopPhase(loopOwner, 1u, 1.0f, LoopMode.Repeat, out bool loopAct3);
        Assert.True(loopAct3);
        Assert.True(loopPool.HasActiveAnimations);

        // Background theme swap while color transition is paused must still mark memoized owner dirty for resume!
        memoLoop.HandleLifecycleChanged(AppLifecycleState.Background);
        Assert.True(memoScene.Host.Animations.IsPaused);
        Assert.True(memoScene.HasActiveColorAnimations);
        Assert.False(memoScene.Host.IsComponentDirty(memoParent.Child.Id));
        memoLoop.SwapThemePalette(ThemePalettes.Dark);
        Assert.True(memoScene.Host.IsComponentDirty(memoParent.Child.Id));
        memoLoop.HandleLifecycleChanged(AppLifecycleState.Active);
        _ = memoLoop.StepIfDirty();
        Assert.Equal(4, memoParent.Child.RenderCalls);
    }

    [Fact]
    public void MotionHotLoop_SteadyState60Frames_AllocatesZeroManagedBytes()
    {
        var root = new MotionHotLoopComponent { ShowSpinner = true };
        var scene = new ComponentScene<MotionHotLoopComponent>(root);
        using var arena = new FrameArena();
        var renderer = new RecordingRenderer();
        var loop = new FrameLoopController(scene, arena, renderer, new ViewportMetrics(400f, 300f, 1f, 400u, 300u));
        var nativeHosts = new NativeHostManager();
        scene.AttachNativeHostManager(nativeHosts);

        // Warm up initial frames, toggle highlight both ways to warm all transition channels, and warm up HitTester.
        _ = loop.StepIfDirty();
        root.TriggerHighlight(true);
        _ = loop.StepIfDirty();
        root.TriggerHighlight(false);
        _ = loop.StepIfDirty();
        root.TriggerHighlight(true);
        _ = loop.StepIfDirty();
        for (int i = 0; i < 5; i++)
        {
            _ = loop.TickAnimations(0.016f);
            _ = loop.StepIfDirty();
            _ = HitTester.HitTest(arena, 50f, 20f, InteractionFlags.Clickable);
            _ = scene.SyncNativeHosts(arena, hostVisible: true);
            _ = arena.BuildPacket();
        }

        // Measure 60 active frames: must allocate 0 bytes on the current thread!
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 0; frame < 60; frame++)
        {
            if (frame == 20)
            {
                root.TriggerHighlight(false);
            }
            else if (frame == 40)
            {
                root.TriggerHighlight(true);
            }

            _ = loop.TickAnimations(0.008f);
            _ = loop.StepIfDirty();
            _ = HitTester.HitTest(arena, 50f, 20f, InteractionFlags.Clickable);
            _ = scene.SyncNativeHosts(arena, hostVisible: true);
            _ = arena.BuildPacket();
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
    }

    private sealed class SpinnerOnlyComponent : RaviaComponent
    {
        public bool ShowSpinner { get; set; }

        public void SetShow(bool show)
        {
            ShowSpinner = show;
            StateHasChanged();
        }

        public override void Render(ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(100f) }, selfId.Value, 1u);
            if (ShowSpinner)
            {
                Style s = Style.Default with { Width = Dimension.Px(20f), Height = Dimension.Px(20f) };
                VisualEffect fx = VisualEffect.Identity;
                bool hasFx = false;
                b.ApplyPresetAnimation(selfId, 2u, ref s, ref fx, ref hasFx, PresetAnimation.Spin);
                if (hasFx)
                {
                    b.AttachVisualEffect(ref s, in fx);
                }

                _ = b.Box(in s, selfId.Value, 2u);
            }

            b.CloseCol();
        }
    }

    private sealed class MemoColorChildComponent : RaviaComponent
    {
        public int RenderCalls { get; private set; }
        public bool Active { get; private set; }

        public void Toggle()
        {
            Active = !Active;
            StateHasChanged();
        }

        public override void Render(ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCalls++;
            ColorToken bg = b.UseColorTransition(
                selfId,
                1u,
                Active ? ColorToken.FromTheme(ThemeColorId.Accent) : ColorToken.FromTheme(ThemeColorId.Surface),
                0.2f,
                EasingCurve.Linear);
            _ = b.Box(Style.Default with { Width = Dimension.Px(80f), Height = Dimension.Px(40f), Background = bg }, selfId.Value, 1u);
        }
    }

    private sealed class MemoColorParentComponent : RaviaComponent
    {
        public MemoColorChildComponent? Child { get; private set; }

        public override void Render(ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(100f) }, selfId.Value, 1u);
            if (!b.TryGetChild<MemoColorChildComponent>(selfId, 1u, 1u, out MemoColorChildComponent? child, out ComponentId childId))
            {
                child = new MemoColorChildComponent();
                childId = b.MountChild(selfId, 1u, 1u, child);
            }

            Child = child;
            b.RenderChild(child, childId, paramsChanged: false);
            b.CloseCol();
        }
    }
}
