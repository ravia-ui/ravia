using Xunit;

namespace Ravia.Runtime.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class MotionEngineTests
{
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

}
