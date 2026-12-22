using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Tests;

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
    public void EasingCurve_PresetsAndEndpoints_AreMonotonicAndExact()
    {
        EasingCurve[] curves =
        [
            EasingCurve.Linear,
            EasingCurve.Ease,
            EasingCurve.EaseIn,
            EasingCurve.EaseOut,
            EasingCurve.EaseInOut,
        ];

        foreach (EasingCurve curve in curves)
        {
            Assert.Equal(0f, curve.Evaluate(-0.5f));
            Assert.Equal(0f, curve.Evaluate(0f));
            Assert.Equal(1f, curve.Evaluate(1f));
            Assert.Equal(1f, curve.Evaluate(2f));
            Assert.Equal(0f, curve.Evaluate(float.NaN));

            float prev = 0f;
            for (int i = 1; i <= 20; i++)
            {
                float cur = curve.Evaluate(i / 20f);
                Assert.True(cur >= prev - 1e-5f, $"Curve {curve} was non-monotonic at t={i / 20f}");
                prev = cur;
            }
        }

        // EaseIn starts slower than Linear; EaseOut starts faster than Linear.
        Assert.True(EasingCurve.EaseIn.Evaluate(0.25f) < 0.25f);
        Assert.True(EasingCurve.EaseOut.Evaluate(0.25f) > 0.25f);
        Assert.Equal(0.5f, EasingCurve.Linear.Evaluate(0.5f), 4);

        // default(EasingCurve) falls back safely to EaseInOut (not Linear).
        EasingCurve defCurve = default;
        Assert.False(defCurve.IsLinear);
        Assert.Equal(EasingCurve.EaseInOut.Evaluate(0.25f), defCurve.Evaluate(0.25f), 5);
        Assert.True(EasingCurve.Linear == new EasingCurve(0f, 0f, 1f, 1f));
        Assert.True(EasingCurve.Linear != EasingCurve.EaseOut);
        Assert.Equal(EasingCurve.Ease.GetHashCode(), new EasingCurve(0.25f, 0.1f, 0.25f, 1f).GetHashCode());
        Assert.True(EasingCurve.Ease.Equals((object)new EasingCurve(0.25f, 0.1f, 0.25f, 1f)));
    }

    [Fact]
    public void AnimationPool_PresetsSpringTransitionsEvictionAndNullHostFallbacks_BehaveSafely()
    {
        // Guard checks on invalid capacities.
        Assert.Throws<ArgumentOutOfRangeException>(() => new AnimationPool(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AnimationPool(4, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AnimationPool(4, 4, 0));

        // Tiny pool exercises LRU eviction across scalar, color, and snapshot slots.
        var tiny = new AnimationPool(capacity: 2, colorCapacity: 2, snapshotCapacity: 2);
        var o1 = new ComponentId(1, 1);
        var o2 = new ComponentId(2, 1);
        ThemePalette dark = ThemePalettes.Dark;

        tiny.SetTweenValue(o1, 1u, 10f);
        tiny.SetTweenValue(o1, 2u, 20f);
        tiny.SetTweenValue(o1, 3u, 30f); // Evicts LRU settled slot
        Assert.Equal(2, tiny.AllocatedCount);

        // LoopMode.Once stops at 1.0, PingPong reverses, Repeat wraps, UseLoopPhase exposes phase.
        var pool = new AnimationPool();
        pool.BeginFrame(1);
        float once0 = pool.UseLoopPhase(o1, 100u, 0.1f, LoopMode.Once, out bool onceAct0);
        Assert.Equal(0f, once0);
        Assert.True(onceAct0);
        Assert.True(pool.Step(0.05f));
        Assert.True(pool.Step(0.05f));
        float onceEnd = pool.UseLoopPhase(o1, 100u, 0.1f, LoopMode.Once, out bool onceActEnd);
        Assert.Equal(1f, onceEnd);
        Assert.False(onceActEnd);

        float pp0 = pool.UseLoop(o1, 101u, 0f, 10f, 0.1f, EasingCurve.Linear, LoopMode.PingPong);
        Assert.Equal(0f, pp0);
        Assert.True(pool.Step(0.05f));
        Assert.True(pool.Step(0.05f));
        Assert.True(pool.Step(0.05f));
        float ppBack = pool.UseLoop(o1, 101u, 0f, 10f, 0.1f, EasingCurve.Linear, LoopMode.PingPong);
        Assert.InRange(ppBack, 4.5f, 5.5f);

        // Exercise all 4 PresetAnimations (Spin, Pulse, Bounce, Ping) + invalid owner/None no-ops.
        foreach (PresetAnimation preset in new[] { PresetAnimation.Spin, PresetAnimation.Pulse, PresetAnimation.Bounce, PresetAnimation.Ping, PresetAnimation.None })
        {
            Style s = Style.Default;
            VisualEffect fx = VisualEffect.Identity;
            bool hasFx = false;
            pool.ApplyPresetAnimation(o1, (uint)(200 + (int)preset), ref s, ref fx, ref hasFx, preset);
        }

        Assert.True(pool.Step(0.05f));
        foreach (PresetAnimation preset in new[] { PresetAnimation.Spin, PresetAnimation.Pulse, PresetAnimation.Bounce, PresetAnimation.Ping })
        {
            Style s = Style.Default;
            VisualEffect fx = VisualEffect.Identity;
            bool hasFx = false;
            pool.ApplyPresetAnimation(o1, (uint)(200 + (int)preset), ref s, ref fx, ref hasFx, preset);
            Assert.True(hasFx);
        }

        // Declarative spring transition + shadow-only transition (without Colors flag) + settle freeing child slots.
        Style shadowStyle = Style.Default with { ShadowBlur = 2f, ShadowColor = ColorToken.FromTheme(ThemeColorId.Shadow) };
        VisualEffect trFx = VisualEffect.Identity with { TranslateX = 0f, Opacity = 1f };
        bool trHasFx = true;
        var springSpec = new TransitionSpec(TransitionProperty.Shadow | TransitionProperty.Transform | TransitionProperty.Opacity, 0.1f, EasingCurve.EaseOut, useSpring: true);
        Assert.False(pool.ApplyTransition(o2, 1u, ref shadowStyle, ref trFx, ref trHasFx, in springSpec, in dark));

        Style targetShadowStyle = shadowStyle with { ShadowBlur = 16f, ShadowColor = ColorToken.FromHexRgba(0x1122_33FFu) };
        VisualEffect targetTrFx = trFx with { TranslateX = 24f, Opacity = 0.5f };
        Style frameStyle = targetShadowStyle;
        VisualEffect frameFx = targetTrFx;
        Assert.True(pool.ApplyTransition(o2, 1u, ref frameStyle, ref frameFx, ref trHasFx, in springSpec, in dark));

        // Step until settled and verify ReleaseForComponent + PruneUnvisited + Clear.
        for (int i = 0; i < 60; i++)
        {
            _ = pool.Step(0.05f);
        }

        frameStyle = targetShadowStyle;
        frameFx = targetTrFx;
        Assert.False(pool.ApplyTransition(o2, 1u, ref frameStyle, ref frameFx, ref trHasFx, in springSpec, in dark));
        pool.TouchForComponent(o1, 5);
        pool.PruneUnvisited(5);
        Assert.True(pool.ReleaseForComponent(o1) > 0);
        pool.Clear();
        Assert.Equal(0, pool.AllocatedCount);
        Assert.False(pool.HasActiveAnimations);

        // FrameBuilder null-host snap fallback guarantees safe operation without an attached ComponentHost.
        using var arena = new FrameArena();
        FrameBuilder b = arena.BeginFrame(100f, 100f, 1f);
        Assert.Equal(42f, b.UseTween(o1, 1u, 42f, 0.2f, EasingCurve.EaseOut, out bool fbAct1));
        Assert.False(fbAct1);
        Assert.Equal(5f, b.UseLoop(o1, 2u, 5f, 10f, 1f, EasingCurve.Linear, LoopMode.Repeat, out bool fbAct2));
        Assert.False(fbAct2);
        Assert.Equal(0f, b.UseLoopPhase(o1, 3u, 1f, LoopMode.Repeat, out bool fbAct3));
        Assert.False(fbAct3);
        ColorToken tok = ColorToken.FromTheme(ThemeColorId.Accent);
        Assert.Equal(tok, b.UseColorTransition(o1, 4u, tok, 0.2f, EasingCurve.Linear, out bool fbAct4));
        Assert.False(fbAct4);
        Style snapS = Style.Default;
        VisualEffect snapFx = VisualEffect.Identity;
        bool snapHasFx = false;
        Assert.False(b.ApplyTransition(o1, 5u, ref snapS, ref snapFx, ref snapHasFx, in springSpec));
        b.ApplyPresetAnimation(o1, 6u, ref snapS, ref snapFx, ref snapHasFx, PresetAnimation.Spin);
        Assert.False(snapHasFx);
    }

    [Fact]
    public void AnimationPool_TweenSpringKickLoopAndColorTransition_SettleAndRestoreThemeToken()
    {
        var pool = new AnimationPool();
        var owner = new ComponentId(1, 1);
        ThemePalette dark = ThemePalettes.Dark;

        // Tween: first read snaps to initial target (0 active), retarget activates, stepping settles.
        float t0 = pool.UseTween(owner, 10u, 0f, 0.2f, EasingCurve.EaseOut, out bool active0);
        Assert.Equal(0f, t0);
        Assert.False(active0);

        float t1 = pool.UseTween(owner, 10u, 100f, 0.2f, EasingCurve.EaseOut, out bool active1);
        Assert.Equal(0f, t1);
        Assert.True(active1);
        Assert.True(pool.HasActiveAnimations);

        Assert.True(pool.Step(0.05f));
        Assert.True(pool.Step(0.05f));
        float tMid = pool.UseTween(owner, 10u, 100f, 0.2f, EasingCurve.EaseOut, out bool activeMid);
        Assert.True(tMid > 50f && tMid < 100f, $"EaseOut midpoint should exceed 50, got {tMid}");
        Assert.True(activeMid);

        Assert.True(pool.Step(0.05f));
        Assert.True(pool.Step(0.05f));
        float tEnd = pool.UseTween(owner, 10u, 100f, 0.2f, EasingCurve.EaseOut, out bool activeEnd);
        Assert.Equal(100f, tEnd);
        Assert.False(activeEnd);

        // KickSpring + SetSpringVelocity: must activate and NOT be pruned by PruneUnvisited!
        pool.BeginFrame(1);
        pool.KickSpring(owner, 20u, fromValue: 0f, target: 50f, initialVelocity: 400f, SpringConfig.Default);
        Assert.True(pool.HasActiveAnimations);

        // Advance to frame 2 without calling UseSpring for key 20u: PruneUnvisited must preserve imperative KickSpring!
        pool.BeginFrame(2);
        pool.PruneUnvisited(2);
        Assert.True(pool.HasActiveAnimations);

        pool.SetSpringVelocity(owner, 20u, 250f);
        Assert.True(pool.Step(0.016f));
        float kickedVal = pool.UseSpring(owner, 20u, 50f, SpringConfig.Default, out bool kickActive);
        Assert.True(kickedVal > 0f);
        Assert.True(kickActive);

        // Color transition restores exact ThemeColorId token upon settling.
        ColorToken cInit = pool.UseColorTransition(owner, 30u, ColorToken.FromTheme(ThemeColorId.Surface), in dark, 0.2f, EasingCurve.Linear, out bool cAct0);
        Assert.False(cAct0);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Surface), cInit);

        ColorToken cStart = pool.UseColorTransition(owner, 30u, ColorToken.FromTheme(ThemeColorId.Accent), in dark, 0.2f, EasingCurve.Linear, out bool cAct1);
        Assert.True(cAct1);
        Assert.True(cStart.IsLiteral);
        Assert.True(pool.HasActiveColorAnimations);

        Assert.True(pool.Step(0.05f));
        Assert.True(pool.Step(0.05f));
        ColorToken cMid = pool.UseColorTransition(owner, 30u, ColorToken.FromTheme(ThemeColorId.Accent), in dark, 0.2f, EasingCurve.Linear, out bool cActMid);
        Assert.True(cActMid);
        Assert.True(cMid.IsLiteral);
        Assert.NotEqual(dark.Resolve(ColorToken.FromTheme(ThemeColorId.Surface)).ToHexRgba(), cMid.LiteralRgba8);
        Assert.NotEqual(dark.Resolve(ColorToken.FromTheme(ThemeColorId.Accent)).ToHexRgba(), cMid.LiteralRgba8);

        Assert.True(pool.Step(0.05f));
        Assert.True(pool.Step(0.05f));
        ColorToken cSettled = pool.UseColorTransition(owner, 30u, ColorToken.FromTheme(ThemeColorId.Accent), in dark, 0.2f, EasingCurve.Linear, out bool cActEnd);
        Assert.False(cActEnd);
        Assert.False(cSettled.IsLiteral);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), cSettled);
        Assert.False(pool.HasActiveColorAnimations);
    }

    [Fact]
    public void AnimationPool_KeyspaceIsolation_ImperativeAndCompilerTransitionKey1NeverCollide()
    {
        var pool = new AnimationPool();
        var owner = new ComponentId(1, 1);
        ThemePalette dark = ThemePalettes.Dark;

        // Imperative spring at key = 1u
        pool.SetSpringValue(owner, 1u, 10f, SpringConfig.Default);
        _ = pool.UseSpring(owner, 1u, 200f, SpringConfig.Default, out bool springActive);
        Assert.True(springActive);

        // Declarative transition at stableKey = 1u
        Style s = Style.Default with { Background = ColorToken.FromTheme(ThemeColorId.Surface) };
        VisualEffect fx = VisualEffect.Identity with { Opacity = 1f };
        bool hasFx = true;
        var spec = new TransitionSpec(TransitionProperty.Opacity, 0.2f, EasingCurve.Linear);
        Assert.False(pool.ApplyTransition(owner, 1u, ref s, ref fx, ref hasFx, in spec, in dark));

        fx.Opacity = 0.2f;
        Assert.True(pool.ApplyTransition(owner, 1u, ref s, ref fx, ref hasFx, in spec, in dark));

        // Preset loop at stableKey = 1u
        pool.ApplyPresetAnimation(owner, 1u, ref s, ref fx, ref hasFx, PresetAnimation.Spin);

        Assert.True(pool.Step(0.05f));

        // Imperative spring value must remain independent of opacity/spin channels.
        float springMid = pool.UseSpring(owner, 1u, 200f, SpringConfig.Default, out _);
        Assert.True(springMid > 10f && springMid < 200f);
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
