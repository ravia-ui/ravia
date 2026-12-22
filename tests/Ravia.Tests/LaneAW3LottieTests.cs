using Ravia.Gpu;
using Ravia.Host;
using Ravia.Lottie;
using Ravia.Samples.M2a2;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneAW3LottieTests
{
    private sealed class LottieTestHostComponent : RaviaComponent
    {
        private readonly Action _onCompleted;

        public LottieTestHostComponent() => _onCompleted = HandleCompleted;

        public LottieAnimation? Animation { get; set; }
        public bool IsPlaying { get; set; } = true;
        public bool Loop { get; set; } = true;
        public float Speed { get; set; } = 1f;
        public float? Progress { get; set; }
        public bool RespectReducedMotion { get; set; } = true;
        public int CompletedCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            bool mounted = b.TryGetChild(selfId, 1u, 1u, out LottieView? view, out ComponentId childId);
            if (!mounted || view is null)
            {
                view = new LottieView();
                childId = b.MountChild(selfId, 1u, 1u, view);
            }

            StyleOverride style = StyleOverride.Empty.WithWidth(Dimension.Px(200f)).WithHeight(Dimension.Px(200f));
            bool changed = !mounted ||
                !ReferenceEquals(view.Animation, Animation) ||
                view.IsPlaying != IsPlaying ||
                view.Loop != Loop ||
                view.Speed != Speed ||
                view.Progress != Progress ||
                view.RespectReducedMotion != RespectReducedMotion;

            view.Animation = Animation;
            view.IsPlaying = IsPlaying;
            view.Loop = Loop;
            view.Speed = Speed;
            view.Progress = Progress;
            view.RespectReducedMotion = RespectReducedMotion;
            view.Style = style;
            view.OnCompleted = _onCompleted;
            b.RenderChild(view, childId, changed);
        }

        private void HandleCompleted()
        {
            CompletedCount++;
            // Must be safe to call StateHasChanged() because LottieView dispatches OnCompleted post-prune!
            StateHasChanged();
        }
    }

    private static void RenderMountedRoot(
        ComponentHost host,
        ComponentId rootId,
        FrameArena arena,
        float width,
        float height)
    {
        host.BeginRenderFrame();
        InteractionSnapshot empty = default;
        FrameBuilder b = arena.BeginFrame(width, height, 1f, in empty, host);
        host.RenderRoot(ref b, rootId);
        host.PruneUnvisitedChildren();
    }

    [Fact]
    public void Lottie_Parse_Evaluate_TrimPath_ZeroGc_And_HeadlessRender()
    {
        // 1. Parse multi-layer Bodymovin v5.x JSON (cubic-Bezier easing, parent transform, gradient fill, trim path).
        LottieAnimation anim = LottieAnimation.Parse(ProceduralMediaFixtures.CreateSampleLottieJson());
        Assert.Equal("RaviaPulseRing", anim.Name);
        Assert.Equal(200f, anim.Width);
        Assert.Equal(200f, anim.Height);
        Assert.Equal(3, anim.Layers.Length);

        // 2. Verify cyclic precomp & cyclic parenting guard (never stack overflows, capped <= 16).
        const string cyclicJson = """
        {
          "w": 100, "h": 100, "ip": 0, "op": 30, "fr": 30,
          "assets": [
            { "id": "comp_a", "layers": [
              { "ind": 1, "parent": 2, "ty": 0, "refId": "comp_a", "ip": 0, "op": 30, "st": 0, "ks": {} },
              { "ind": 2, "parent": 1, "ty": 3, "ip": 0, "op": 30, "st": 0, "ks": {} }
            ]}
          ],
          "layers": [
            { "ind": 1, "parent": 1, "ty": 0, "refId": "comp_a", "ip": 0, "op": 30, "st": 0, "ks": {} }
          ]
        }
        """;
        LottieAnimation cyclic = LottieAnimation.Parse(cyclicJson);
        using (var safeArena = new FrameArena())
        {
            var eval = new LottieEvaluator();
            FrameBuilder fb = safeArena.BeginFrame(100f, 100f, 1f);
            Style cs = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(100f) };
            CanvasDrawContext cctx = fb.BeginCanvas(in cs, out uint cn, out _, out _, 1u, 1u);
            eval.Render(cyclic, 0.5f, 100f, 100f, ref cctx);
            fb.CommitCanvasCommands(cn, cctx);
            fb.EndCanvas();
        }

        // 3. Render distinct pixels across Progress = 0.0, 0.5, 1.0 in RaviaHeadlessRenderer.
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(200, 200);
        var host = new ComponentHost();
        var root = new LottieTestHostComponent { Animation = anim, IsPlaying = false, Progress = 0.0f };
        ComponentId rootId = host.MountRoot(root);
        ThemePalette palette = ThemePalettes.Dark;

        byte[] RenderAtProgress(float progress)
        {
            byte[] pixels = new byte[200 * 200 * 4];
            root.Progress = progress;
            host.MarkComponentDirty(rootId);
            RenderMountedRoot(host, rootId, arena, 200f, 200f);
            _ = headless.RenderFrame(gpu, arena, in palette, pixels);
            return pixels;
        }

        // Warmup layout settle.
        _ = RenderAtProgress(0.0f);
        byte[] p0 = RenderAtProgress(0.0f);
        byte[] pHalf = RenderAtProgress(0.5f);
        byte[] pEnd = RenderAtProgress(1.0f);

        Assert.False(host.HasActiveControlAnimations, "Scrubbed Progress override must not keep active animation loop running.");
        Assert.True(CountDifferingPixels(p0, pHalf) > 200, "t=0.0 and t=0.5 must render visibly distinct Lottie frames.");
        Assert.True(CountDifferingPixels(pHalf, pEnd) > 200, "t=0.5 and t=1.0 must render visibly distinct Lottie frames.");
        Assert.True(CountNonBackgroundPixels(pEnd) > 200, "Progress == 1.0f must hold final visible frame instead of blanking.");

        // 4. Verify non-looping playback reaches completion, fires OnCompleted post-prune (with safe StateHasChanged),
        //    holds non-empty final pixels, and settles to HasActiveControlAnimations == false!
        root.Progress = null;
        root.Loop = false;
        root.IsPlaying = true;
        host.MarkComponentDirty(rootId);
        RenderMountedRoot(host, rootId, arena, 200f, 200f);
        byte[] completedPixels = new byte[200 * 200 * 4];
        _ = headless.RenderFrame(gpu, arena, in palette, completedPixels);
        Assert.True(host.HasActiveControlAnimations);

        for (int i = 0; i < 80; i++)
        {
            _ = host.StepControlAnimations(1f / 60f);
            if (host.HasDirtyComponents)
            {
                RenderMountedRoot(host, rootId, arena, 200f, 200f);
                _ = headless.RenderFrame(gpu, arena, in palette, completedPixels);
            }
        }

        Assert.Equal(1, root.CompletedCount);
        Assert.False(host.HasActiveControlAnimations, "Completed non-looping LottieView must settle to HasActiveControlAnimations == false.");
        Assert.True(CountNonBackgroundPixels(completedPixels) > 200, "Completed non-looping LottieView must retain final visible frame.");

        // 5. Verify 0 B steady-state GC over 60 live looping animation ticks.
        root.Loop = true;
        root.IsPlaying = true;
        host.MarkComponentDirty(rootId);
        RenderMountedRoot(host, rootId, arena, 200f, 200f);
        _ = headless.RenderFrame(gpu, arena, in palette);

        // Warmup 3 ticks.
        for (int i = 0; i < 3; i++)
        {
            _ = host.StepControlAnimations(1f / 60f);
            RenderMountedRoot(host, rootId, arena, 200f, 200f);
            _ = headless.RenderFrame(gpu, arena, in palette);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 60; i++)
        {
            _ = host.StepControlAnimations(1f / 60f);
            RenderMountedRoot(host, rootId, arena, 200f, 200f);
            _ = headless.RenderFrame(gpu, arena, in palette);
        }

        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, after - before);

        // 6. Pausing drops HasActiveControlAnimations to false (0.0% idle CPU).
        root.IsPlaying = false;
        host.MarkComponentDirty(rootId);
        RenderMountedRoot(host, rootId, arena, 200f, 200f);
        Assert.False(host.HasActiveControlAnimations);
    }

    [Fact]
    public async Task M2a2_Showcase_Renders_All_M8b_Modes_ZeroGc()
    {
        using RaviaTestHost<Ravia.Samples.M2a2.App> testHost = RaviaTestHost.Create(new Ravia.Samples.M2a2.App(), new RaviaTestHostOptions
        {
            LogicalWidth = 640f,
            LogicalHeight = 480f,
            DpiScale = 1f,
            EnableGpuRendering = true,
        });

        // Default startup feed view settles (hero/avatars decode) and then stays idle with 0 active frames.
        _ = testHost.PumpAndSettle();
        Assert.Equal(FrameStepKind.Idle, testHost.Pump().Kind);
        FrameMetricsSnapshot startupBefore = testHost.GetFrameMetrics();
        Assert.False(startupBefore.HasActiveAnimations);
        _ = testHost.AdvanceTime(0.25f);
        Assert.Equal(startupBefore.TotalPresentedFrames, testHost.GetFrameMetrics().TotalPresentedFrames);

        // Activate interactive M8b showcase tab.
        testHost.Root.SetM8bShowcaseActive(active: true, paused: false);
        _ = testHost.Pump();
        _ = testHost.AdvanceTime(0.1f);

        // Verify all M8b controls exist in the mounted showcase tree.
        Assert.NotNull(await testHost.FindByKeyAsync("m8b-anim-toggle"));
        Assert.NotNull(await testHost.FindByKeyAsync("m8b-compressed-tile"));
        Assert.NotNull(await testHost.FindByKeyAsync("m8b-lottie-toggle"));
        Assert.NotNull(await testHost.FindByKeyAsync("m8b-lottie-scrub"));
        Assert.NotNull(await testHost.FindByKeyAsync("m8b-lottie-speed"));

        // Verify steady-state 0 B GC across 30 rendered frames on the active M8b showcase.
        _ = testHost.AdvanceTime(0.15f);

        long framesBeforeActive = testHost.GetFrameMetrics().TotalPresentedFrames;
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        _ = testHost.AdvanceTime(0.5f);
        long allocAfter = GC.GetAllocatedBytesForCurrentThread();
        long renderedActiveFrames = testHost.GetFrameMetrics().TotalPresentedFrames - framesBeforeActive;
        Assert.True(renderedActiveFrames >= 25, $"Expected active M8b showcase to animate continuously, got {renderedActiveFrames} frames.");
        Assert.Equal(0L, allocAfter - allocBefore);

        // Pausing M8b showcase settles to 0 active animations and 0 idle frames.
        testHost.Root.SetM8bShowcaseActive(active: true, paused: true);
        _ = testHost.PumpAndSettle();
        Assert.Equal(FrameStepKind.Idle, testHost.Pump().Kind);
        FrameMetricsSnapshot pausedBefore = testHost.GetFrameMetrics();
        Assert.False(pausedBefore.HasActiveAnimations);
        _ = testHost.AdvanceTime(0.25f);
        Assert.Equal(pausedBefore.TotalPresentedFrames, testHost.GetFrameMetrics().TotalPresentedFrames);
    }

    private static int CountDifferingPixels(byte[] a, byte[] b)
    {
        int diff = 0;
        for (int i = 0; i < a.Length && i < b.Length; i += 4)
        {
            if (Math.Abs(a[i] - b[i]) > 8 ||
                Math.Abs(a[i + 1] - b[i + 1]) > 8 ||
                Math.Abs(a[i + 2] - b[i + 2]) > 8)
            {
                diff++;
            }
        }

        return diff;
    }

    private static int CountNonBackgroundPixels(byte[] rgba)
    {
        int count = 0;
        for (int i = 0; i < rgba.Length; i += 4)
        {
            if (rgba[i] > 20 || rgba[i + 1] > 20 || rgba[i + 2] > 20)
            {
                count++;
            }
        }

        return count;
    }
}
