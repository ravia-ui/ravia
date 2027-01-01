using Ravia.Samples.M7d.Web.Showcases;
using Ravia.WebGpu;
using Xunit;

namespace Ravia.Samples.M7d.Web.Tests;

/// <summary>
/// Lane A5b (<c>M12a.2</c>) Must-Fail #8: <see cref="WebGpuInteractiveShowcase"/> renders end to end with exactly
/// <c>0 B</c> of steady-state GC, also after device recovery. The adapter cases are in <c>Ravia.Web.Tests</c>.
/// </summary>
[Collection("WebZeroGc")]
public sealed class LaneAW5bCanvasAndLifecycleTests
{
    [Fact]
    public async Task MustFail08_SteadyState_ZeroGc_Interaction_Canvas_Ime_AndPostRecovery()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        Assert.True(await host.InitializeAsync("ravia-canvas", 960f, 640f, 2f));

        var showcase = new WebGpuInteractiveShowcase();
        ComponentId rootId = host.MountRoot(showcase);
        Assert.True(host.Emitter.CanvasSurfaceInstanceCount >= 1);

        // Exercise a full device.lost -> device.restored cycle BEFORE measuring steady-state GC.
        backend.SimulateDeviceLost("driver-reset");
        backend.SimulateDeviceRestored();
        Assert.True(host.RenderFrame());

        // Warm up pointer move, wheel scroll, cursor resolve, TextInput focus & IME sync, and 5 steady frames.
        _ = host.DispatchPointerMove(120f, 120f);
        _ = host.DispatchWheel(120f, 520f, 0f, 24f, precise: true);
        _ = host.DispatchPointerClick(120f, 290f);
        for (int i = 0; i < 5; i++)
        {
            host.Components.MarkComponentDirty(rootId);
            _ = host.RenderFrame();
            _ = host.DispatchPointerMove(120f + (i & 1), 120f);
            _ = host.ResolveCursor(120f, 120f);
            _ = host.GetImeOverlayState();
        }

        long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 60; i++)
        {
            _ = host.DispatchPointerMove(120f + (i & 1), 120f);
            _ = host.DispatchWheel(120f, 520f, 0f, 0f, precise: true);
            _ = host.ResolveCursor(120f, 120f);
            _ = host.GetImeOverlayState();
            host.Components.MarkComponentDirty(rootId);
            _ = host.RenderFrame();
        }

        long gcDelta = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
        Assert.Equal(0L, gcDelta);
    }
}
