namespace Ravia.Three.Tests.Rendering;

/// <summary>A <see cref="WebGPURenderer"/> shown by a <see cref="ThreeView"/> as the root of a headless harness.</summary>
internal sealed class ThreeTestRig : IDisposable
{
    public ThreeTestRig(int width = 64, int height = 64, float dpi = 1f, WebGPURendererParameters? parameters = null, Camera? camera = null, FrameLoop frameLoop = FrameLoop.Demand)
    {
        Renderer = new WebGPURenderer(parameters);
        View = new ThreeView { Renderer = Renderer, Camera = camera, FrameLoop = frameLoop };
        Harness = new HeadlessHarness((RaviaComponent)View, width, height, dpi);
    }

    public WebGPURenderer Renderer { get; }

    public ThreeView View { get; }

    public HeadlessHarness Harness { get; }

    public IGpuViewport Viewport => View;

    /// <summary>Requests a view redraw and steps the frame loop once.</summary>
    public void Frame()
    {
        View.Invalidate();
        _ = Harness.Controller.StepIfDirty();
    }

    /// <summary>Sets a loop rendering <paramref name="scene"/> and runs two frames (the first caches the device).</summary>
    public void RenderWarm(Scene scene, Camera camera)
    {
        Renderer.SetAnimationLoop(_ => Renderer.Render(scene, camera));
        _ = Harness.Controller.StepIfDirty();
        Frame();
    }

    /// <summary>The centre pixel.</summary>
    public byte[] Centre => Harness.Pixel(Harness.Width / 2, Harness.Height / 2);

    public void Dispose()
    {
        Harness.Dispose();
        Renderer.Dispose();
    }
}
