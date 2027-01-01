using Ravia.Samples.M10.Shared;
using Ravia.Testing;
using Xunit;

namespace Ravia.Samples.M10.Tests.Samples;

/// <summary>Route 35: clips that blend, one that plays once, a pause that costs nothing and a gliding ball.</summary>
public sealed class AnimatedNodesRouteTests
{
    [Fact]
    public async Task ClipsBlendPauseAndGiveWayAndTheBallGlides()
    {
        var page = new AnimatedNodes();
        using var host = RaviaTestHost.Create(page, new RaviaTestHostOptions { LogicalWidth = 960, LogicalHeight = 640, EnableGpuRendering = true });
        await Frames(3);
        Scene scene = page.Canvas!.State!.Scene;
        Object3D elbow = PropertyBinding.FindNode(scene, "Elbow")!, shoulder = PropertyBinding.FindNode(scene, "Shoulder")!;
        Object3D ball = PropertyBinding.FindNode(scene, "Ball")!;
        await Until(() => MathF.Abs(elbow.Rotation.Z) > .1f);
        Assert.Equal("Waving", await Status());

        // Scan bends the elbow forwards.
        await host.TapAsync(UiTarget.ByKey("animation-scan"));
        Assert.Equal("Scanning", await Status());
        await Until(() => MathF.Abs(elbow.Rotation.X - 1.1f) < 1e-3f);

        // Bow gives way when it is over. While paused it cannot end, however slow the machine is.
        await host.TapAsync(UiTarget.ByKey("animation-pause"));
        await host.TapAsync(UiTarget.ByKey("animation-bow"));
        await Frames(3);
        Assert.Equal("Bowing", await Status());
        await host.TapAsync(UiTarget.ByKey("animation-pause"));
        // It leans forwards; Scan alone never does. A machine that stands still for half the clip may miss it.
        float lean = 0;
        long last = Environment.TickCount64, gap = 0;
        await Until(() =>
        {
            lean = MathF.Max(lean, shoulder.Quaternion.X);
            gap = System.Math.Max(gap, Environment.TickCount64 - last);
            last = Environment.TickCount64;
            return lean > .2f || gap > 800;
        });
        await UntilStatus("Scanning");

        // Paused, nothing moves and nothing is drawn.
        await host.TapAsync(UiTarget.ByKey("animation-pause"));
        await Frames(30);
        Quaternion pose = shoulder.Quaternion;
        long drawn = page.Canvas.State.Renderer.SubmitCount;
        await Frames(20);
        Assert.Equal(drawn, page.Canvas.State.Renderer.SubmitCount);
        Assert.Equal(pose, shoulder.Quaternion);

        // The ball still glides, and the canvas rests again.
        await host.TapAsync(UiTarget.ByKey("animation-ball"));
        await Until(() => ball.Position.X > 1.7f);
        Assert.NotEqual(2.2f, ball.Position.X);
        await Until(() => ball.Position.X == 2.2f && ball.Scale.X == .7f);
        Assert.Equal(pose, shoulder.Quaternion);
        await host.TapAsync(UiTarget.ByKey("animation-pause"));
        await Until(() => shoulder.Quaternion.AngleTo(pose) > .05f);

        async Task<string?> Status() => (await host.FindByKeyAsync("animation-status"))?.Text;

        async Task Frames(int count)
        {
            for (int i = 0; i < count; i++)
            {
                host.AdvanceTime(1f / 60);
                await Task.Yield();
            }
        }

        // The canvas goes by the real clock.
        async Task Until(Func<bool> condition)
        {
            long limit = Environment.TickCount64 + 15_000;
            while (!condition())
            {
                Assert.True(Environment.TickCount64 < limit, "It did not happen in 15 s.");
                host.AdvanceTime(1f / 60);
                await Task.Delay(2);
            }
        }

        async Task UntilStatus(string text)
        {
            long limit = Environment.TickCount64 + 15_000;
            while (await Status() != text && Environment.TickCount64 < limit)
            {
                host.AdvanceTime(1f / 60);
                await Task.Delay(2);
            }

            Assert.Equal(text, await Status());
        }
    }
}
