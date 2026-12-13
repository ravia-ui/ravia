using Xunit;

namespace Ravia.Three.Tests.Rendering;

/// <summary>Serializes the tests that change the process-wide target budget (run alone, after the parallel ones).</summary>
[CollectionDefinition("ProcessBudget", DisableParallelization = true)]
public sealed class ProcessBudgetCollection;

/// <summary>
/// Must-fail #6, C# half (plan F1b B11): <c>Info.Render.SampleCount/PixelRatio/TargetBytes/Degraded/OverBudget</c>
/// follow a forced small per-renderer or process budget, and the mobile defaults (80 MiB, pixel ratio 1.5).
/// The ladder arithmetic itself is covered by the Rust <c>tests_targets.rs</c> unit tests.
/// </summary>
[Collection("ProcessBudget")]
public sealed class TargetBudgetTests : IDisposable
{
    private const int Size = 256;
    private static readonly byte[] Green = [0, 255, 0, 255];
    private readonly long _savedBudget = WebGPURenderer.MaxTargetBytes;

    public void Dispose() => WebGPURenderer.MaxTargetBytes = _savedBudget;

    private static long Bytes(int px, int samples) => (long)px * px * ((samples * 12) + (samples > 1 ? 8 : 0));

    private static ThreeTestRig Rig(long? cap)
    {
        var rig = new ThreeTestRig(Size, Size, parameters: new WebGPURendererParameters { Antialias = true, MaxTargetBytes = cap });
        var scene = new Scene();
        scene.Add(new Mesh(new PlaneGeometry(2, 2), new MeshBasicMaterial { Color = new Color(0x00ff00) }));
        var camera = new PerspectiveCamera(90, 1, 0.1f, 10);
        camera.Position.Z = 1;
        rig.RenderWarm(scene, camera);
        rig.Frame();
        return rig;
    }

    [Fact]
    public void Unconstrained_Renders4xAtFullPixelRatio()
    {
        using ThreeTestRig rig = Rig(null);
        RendererRenderInfo render = rig.Renderer.Info.Render;
        Assert.Equal(4, render.SampleCount);
        Assert.Equal(1f, render.PixelRatio);
        Assert.Equal(Bytes(Size, 4), render.TargetBytes);
        Assert.False(render.Degraded);
        Assert.False(render.OverBudget);
        Assert.Equal(Green, rig.Centre);
    }

    [Fact]
    public void PerRendererCap_StepsDownTo1x_ThenToTheFloorOverBudget()
    {
        using (ThreeTestRig rig = Rig(1_000_000))
        {
            RendererRenderInfo render = rig.Renderer.Info.Render;
            Assert.Equal(1, render.SampleCount);
            Assert.Equal(1f, render.PixelRatio);
            Assert.Equal(Bytes(Size, 1), render.TargetBytes);
            Assert.True(render.Degraded);
            Assert.False(render.OverBudget);
            Assert.Equal(Green, rig.Centre);
        }

        using (ThreeTestRig rig = Rig(100_000))
        {
            RendererRenderInfo render = rig.Renderer.Info.Render;
            Assert.Equal(1, render.SampleCount);
            Assert.Equal(0.5f, render.PixelRatio);
            Assert.Equal(Bytes(Size / 2, 1), render.TargetBytes);
            Assert.True(render.Degraded);
            Assert.True(render.OverBudget);

            // Never omitted: the scene is upscaled from the floor.
            Assert.Equal(Green, rig.Centre);
        }
    }

    [Fact]
    public void ProcessBudget_IsSharedAndPushedToNative()
    {
        WebGPURenderer.MaxTargetBytes = 100_000;
        Assert.Equal(100_000, WebGPURenderer.MaxTargetBytes);
        using ThreeTestRig rig = Rig(null);
        RendererRenderInfo render = rig.Renderer.Info.Render;
        Assert.True(render.OverBudget);
        Assert.Equal(0.5f, render.PixelRatio);

        // Raising the budget re-runs the ladder at the next frame.
        WebGPURenderer.MaxTargetBytes = 256L * 1024 * 1024;
        rig.Frame();
        rig.Frame();
        Assert.Equal(4, rig.Renderer.Info.Render.SampleCount);
        Assert.False(rig.Renderer.Info.Render.OverBudget);
    }

    [Fact]
    public void MobileDefaults_AndValidation()
    {
        Assert.Equal(80L * 1024 * 1024, WebGPURenderer.DefaultMaxTargetBytes(mobile: true));
        Assert.Equal(256L * 1024 * 1024, WebGPURenderer.DefaultMaxTargetBytes(mobile: false));
        Assert.Equal(1.5f, ThreeView.DefaultMaxPixelRatio(mobile: true));
        Assert.Equal(2f, ThreeView.DefaultMaxPixelRatio(mobile: false));
        Assert.False(WebGPURenderer.IsMobilePlatform);
        Assert.Throws<ArgumentOutOfRangeException>(() => WebGPURenderer.MaxTargetBytes = 0);
    }
}
