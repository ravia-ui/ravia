using Ravia.Samples.M10.Shared;
using Xunit;

namespace Ravia.Three.Tests.Components;

public sealed class ShadowElementsTests
{
    [Fact]
    public void ChangesCoalesceAndClearingTheMapPreservesScalarValues()
    {
        var page = new LitScene { Shadows = true, Filter = ShadowMapType.PCFSoft, Bias = -0.003f, Pattern = new Texture() };
        using var rig = new CanvasTestRig<LitScene>(page);
        _ = rig.RunUntilIdle();
        var state = page.Canvas!.State!;
        Assert.True(rig.IsIdle);
        Assert.True(state.Renderer.ShadowMap.Enabled);
        Assert.Equal(ShadowMapType.PCF, state.Renderer.ShadowMap.Type);
        SpotLight light = page.Spot!.Object;
        Assert.Same(page.Pattern, light.Map);
        Assert.True(light.CastShadow);
        Assert.Equal(0.9f, light.Shadow.Focus);
        Assert.Equal(1.25f, light.Shadow.Aspect);
        Assert.Equal(0.2f, light.Shadow.Camera.Near);
        Assert.Equal(4, light.Shadow.BlurSamples);
        Assert.Equal(new Vector2(128, 128), light.Shadow.MapSize);
        long frames = state.FrameCount;
        page.Set(p =>
        {
            p.Filter = ShadowMapType.VSM;
            p.Bias = null;
            p.Pattern = null;
        });
        _ = rig.RunUntilIdle();
        Assert.Equal(frames + 1, state.FrameCount);
        Assert.True(rig.IsIdle);
        Assert.Same(light, page.Spot.Object);
        Assert.Equal(-0.003f, light.Shadow.Bias);
        Assert.Null(light.Map);
    }

    [Fact]
    public void NarrowGalleryPutsMapAndErrorCountsBeforeWrappingSettings()
    {
        var page = new ShadowGallery();
        using var rig = new CanvasTestRig<ShadowGallery>(page, 360, 640);
        for (int i = 0; i < 5; i++) _ = rig.Frame();
        page.TogglePause();
        _ = rig.RunUntilIdle();
        FrameArena arena = rig.Harness.Arena;
        bool found = false;
        foreach (ref readonly ElementNode node in arena.ActiveNodes)
        {
            if (arena.GetNodeUtf8Text(in node).StartsWith("1 map · 0 errors"u8)) found = true;
        }

        Assert.True(found);
        Assert.True(rig.IsIdle);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GalleryAnimatesAndPauses(bool spotlight)
    {
        var page = new ShadowGallery { Spotlight = spotlight };
        using var rig = new CanvasTestRig<ShadowGallery>(page, 480, 640);
        for (int i = 0; i < 5; i++) _ = rig.Frame();
        Assert.Equal(1, page.Renderer.Info.Render.ShadowLights);
        page.TogglePause();
        _ = rig.RunUntilIdle();
        Assert.True(rig.IsIdle);
        if (!spotlight) return;
        page.Benchmark();
        for (int i = 0; i < 6; i++) _ = rig.Frame();
        Assert.Equal(4, page.Renderer.Info.Render.ShadowLights);
        Assert.Equal(17, page.Renderer.Info.Render.DrawCalls / page.Renderer.Info.Render.FrameCalls);
        Assert.False(page.Renderer.Info.AutoReset);
        page.TogglePause();
        _ = rig.RunUntilIdle();
        Assert.True(page.Paused);
        Assert.True(rig.IsIdle);
        Assert.True(page.Renderer.Info.AutoReset);
        Assert.True(page.InvalidRun);
    }

    [Theory]
    [InlineData(false, 1050)]
    [InlineData(true, 1050)]
    [InlineData(false, 1048)]
    public void CaptureChecksTheObservationAfterTheLastFrame(bool fail, int ticks)
    {
        var page = new ShadowGallery { Spotlight = true };
        using var rig = new CanvasTestRig<ShadowGallery>(page, 480, 640);
        page.Benchmark();
        for (int i = 0; i < 6; i++) _ = rig.Frame();
        WebGPURenderer renderer = page.Renderer;
        Assert.Equal(4, renderer.Info.Render.ShadowLights);
        page.TogglePause();
        _ = rig.RunUntilIdle();
        page.TogglePause();
        // Exercise the guard with a synthetic clock. Hardware presentation requires the separate L2 trace.
        for (int i = 0; i <= ticks; i++)
        {
            Assert.True(renderer.InvokeAnimationLoop(200.0 * i));
        }
        Assert.False(page.InvalidRun);
        page.TogglePause();
        Assert.True(renderer.InvokeAnimationLoop(200.0 * (ticks + 1)));
        Assert.False(page.Paused);
        if (fail) renderer.Info.Render.Errors++;
        Assert.True(renderer.InvokeAnimationLoop(200.0 * (ticks + 2)));
        Assert.True(page.Paused);
        Assert.True(renderer.Info.AutoReset);
        Assert.Equal(fail || ticks < 1050, page.InvalidRun);
    }

    [Fact]
    public void FaultStopsCaptureAndRestoresAutoReset()
    {
        var page = new ShadowGallery { Spotlight = true };
        using var rig = new CanvasTestRig<ShadowGallery>(page, 480, 640);
        page.Benchmark();
        for (int i = 0; i < 5; i++) _ = rig.Frame();
        page.Renderer.TestBeforeSubmit = static _ => throw new InvalidOperationException("fault");
        _ = rig.Frame();
        Assert.True(page.Paused);
        Assert.True(page.InvalidRun);
        Assert.True(page.Renderer.Info.AutoReset);
        Assert.True(page.Renderer.Info.Render.LoopFaulted);
    }
}
