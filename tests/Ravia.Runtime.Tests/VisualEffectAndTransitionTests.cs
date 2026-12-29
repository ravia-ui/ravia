using Xunit;

namespace Ravia.Runtime.Tests;

public sealed class VisualEffectAndTransitionTests
{
    private sealed class MemoizedChildWithEffect : RaviaComponent
    {
        public int RenderCalls { get; private set; }
        public float Opacity { get; set; } = 0.5f;

        public override void Render(ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCalls++;
            Style s = Style.Default with
            {
                Width = Dimension.Px(80f),
                Height = Dimension.Px(40f),
                Background = ColorToken.FromHexRgba(0xFF00_00FFu),
            };
            var fx = new VisualEffect(10f, 5f, 1.25f, 1.25f, Opacity);
            b.AttachVisualEffect(ref s, in fx);
            _ = b.Box(in s, selfId.Value, 1u);
        }
    }

    private sealed class MemoParentComponent : RaviaComponent
    {
        public int Counter { get; set; }
        public MemoizedChildWithEffect? Child { get; private set; }

        public void Bump()
        {
            Counter++;
            StateHasChanged();
        }

        public override void Render(ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default with { Width = Dimension.Px(300f), Height = Dimension.Px(200f) }, selfId.Value, 1u);

            // Emit an extra VisualEffect on frame 2+ before the memoized child so the child's VisualEffectIndex MUST rebase!
            for (int i = 0; i < Counter; i++)
            {
                Style prefixStyle = Style.Default with { Width = Dimension.Px(10f), Height = Dimension.Px(10f) };
                var prefixFx = new VisualEffect(i + 1f, 0f, 1f, 1f, 0.8f);
                b.AttachVisualEffect(ref prefixStyle, in prefixFx);
                _ = b.Box(in prefixStyle, selfId.Value, (uint)(10 + i));
            }

            if (!b.TryGetChild<MemoizedChildWithEffect>(selfId, 1u, 1u, out MemoizedChildWithEffect? child, out ComponentId childId))
            {
                child = new MemoizedChildWithEffect();
                childId = b.MountChild(selfId, 1u, 1u, child);
            }

            Child = child;
            b.RenderChild(child, childId, paramsChanged: false);
            b.CloseCol();
        }
    }

    [Fact]
    public void StyleOverride_MotionFluentBuildersAndMaskedEquality_WorkCorrectly()
    {
        StyleOverride a = StyleOverride.None
            .WithOpacity(0.5f)
            .WithTranslate(12f, -8f)
            .WithScale(0.95f)
            .WithTransformOrigin(0f, 1f);

        StyleOverride b = StyleOverride.None
            .WithTransformOrigin(0f, 1f)
            .WithScaleX(0.95f)
            .WithScaleY(0.95f)
            .WithTranslateX(12f)
            .WithTranslateY(-8f)
            .WithOpacity(0.5f);

        Assert.True(a.HasVisualEffect);
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());

        // Masked equality ignores unmasked VisualEffect fields (default(VisualEffect) vs Identity drift).
        var rawA = new StyleOverride(Style.Default, StyleOverrideMask.Opacity, new VisualEffect(99f, 88f, 2f, 2f, 0.4f));
        var rawB = new StyleOverride(Style.Default, StyleOverrideMask.Opacity, VisualEffect.Identity with { Opacity = 0.4f });
        Assert.Equal(rawA, rawB);
        Assert.Equal(rawA.GetHashCode(), rawB.GetHashCode());

        // ApplyVisualEffectTo composes cleanly into an existing VisualEffect.
        VisualEffect fx = VisualEffect.Identity;
        a.ApplyVisualEffectTo(ref fx);
        Assert.Equal(0.5f, fx.Opacity);
        Assert.Equal(12f, fx.TranslateX);
        Assert.Equal(-8f, fx.TranslateY);
        Assert.Equal(0.95f, fx.ScaleX);
        Assert.Equal(0.95f, fx.ScaleY);
        Assert.Equal(0f, fx.OriginX);
        Assert.Equal(1f, fx.OriginY);

        // Merge preserves earlier fields and overrides masked ones.
        StyleOverride merged = StyleOverride.Merge(a, StyleOverride.None.WithOpacity(0.8f));
        VisualEffect fxMerged = VisualEffect.Identity;
        merged.ApplyVisualEffectTo(ref fxMerged);
        Assert.Equal(0.8f, fxMerged.Opacity);
        Assert.Equal(12f, fxMerged.TranslateX);

        // Verify masked inequality across every VisualEffect channel + VisualEffect/TransitionSpec value equality.
        Assert.NotEqual(StyleOverride.None.WithOpacity(0.5f), StyleOverride.None.WithOpacity(0.6f));
        Assert.NotEqual(StyleOverride.None.WithTranslateX(1f), StyleOverride.None.WithTranslateX(2f));
        Assert.NotEqual(StyleOverride.None.WithTranslateY(1f), StyleOverride.None.WithTranslateY(2f));
        Assert.NotEqual(StyleOverride.None.WithScaleX(1f), StyleOverride.None.WithScaleX(2f));
        Assert.NotEqual(StyleOverride.None.WithScaleY(1f), StyleOverride.None.WithScaleY(2f));
        Assert.NotEqual(StyleOverride.None.WithTransformOrigin(0f, 0f), StyleOverride.None.WithTransformOrigin(1f, 1f));

        VisualEffect nanFx = new(float.NaN, float.PositiveInfinity, -2f, float.NaN, 2f, float.NaN, float.NaN, float.NaN);
        VisualEffect clean = nanFx.Sanitize();
        Assert.Equal(0f, clean.TranslateX);
        Assert.Equal(0f, clean.TranslateY);
        Assert.Equal(-2f, clean.ScaleX);
        Assert.Equal(1f, clean.ScaleY);
        Assert.Equal(1f, clean.Opacity);
        Assert.Equal(0f, clean.RotationRadians);
        Assert.Equal(0.5f, clean.OriginX);
        Assert.Equal(0.5f, clean.OriginY);
        Assert.True(VisualEffect.Identity == new VisualEffect(0f, 0f, 1f, 1f, 1f));
        Assert.True(VisualEffect.Identity != clean);
        Assert.Equal(VisualEffect.Identity.GetHashCode(), new VisualEffect(0f, 0f, 1f, 1f, 1f).GetHashCode());

        var ts1 = new TransitionSpec(TransitionProperty.All, 0.2f, EasingCurve.EaseOut);
        var ts2 = new TransitionSpec(TransitionProperty.All, 0.2f, EasingCurve.EaseOut);
        var ts3 = new TransitionSpec(TransitionProperty.Colors, 0.15f, EasingCurve.Linear);
        Assert.True(ts1 == ts2);
        Assert.True(ts1 != ts3);
        Assert.Equal(ts1.GetHashCode(), ts2.GetHashCode());
        Assert.True(ts1.Equals((object)ts2));
    }


    [Fact]
    public void MemoizedSubtree_RebasesVisualEffectIndicesAcrossPingPongHalves()
    {
        var host = new ComponentHost();
        var parent = new MemoParentComponent();
        ComponentId rootId = host.MountRoot(parent);
        using var arena = new FrameArena();

        // Frame 1: child renders fresh with VisualEffectIndex == 1.
        host.BeginRenderFrame();
        FrameBuilder b1 = arena.BeginFrame(300f, 200f, 1f);
        b1.AttachContext(default, host);
        host.RenderRoot(ref b1, rootId);
        host.PruneUnvisitedChildren();

        Assert.Equal(1, parent.Child!.RenderCalls);
        Assert.Equal(1u, arena.VisualEffectCount);
        Assert.Equal(0.5f, arena.ActiveVisualEffects[0].Opacity);

        // Frame 2: parent adds 2 prefix VisualEffects and reuses memoized child -> child's VisualEffectIndex must rebase from 1 -> 3!
        parent.Bump();
        parent.Bump();
        host.BeginRenderFrame();
        FrameBuilder b2 = arena.BeginFrame(300f, 200f, 1f);
        b2.AttachContext(default, host);
        host.RenderRoot(ref b2, rootId);
        host.PruneUnvisitedChildren();

        Assert.Equal(1, parent.Child.RenderCalls); // Memoized hit!
        Assert.Equal(1L, host.MemoizedSubtreeHitCount);
        Assert.Equal(3u, arena.VisualEffectCount);

        ElementNode rebasedChildNode = arena.ActiveNodes[^1];
        Assert.Equal(3u, rebasedChildNode.Style.VisualEffectIndex);
        VisualEffect rebasedFx = arena.ActiveVisualEffects[(int)(rebasedChildNode.Style.VisualEffectIndex - 1)];
        Assert.Equal(10f, rebasedFx.TranslateX);
        Assert.Equal(5f, rebasedFx.TranslateY);
        Assert.Equal(1.25f, rebasedFx.ScaleX);
        Assert.Equal(0.5f, rebasedFx.Opacity);
    }

}
