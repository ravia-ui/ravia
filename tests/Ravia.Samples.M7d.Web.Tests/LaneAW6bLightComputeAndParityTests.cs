using Ravia.Samples.M7d.Web.Parity;
using Ravia.WebGpu;
using Xunit;

namespace Ravia.Samples.M7d.Web.Tests;

/// <summary>
/// Lane A6b (<c>M13a.2</c>): isolated <see cref="ParityVisualFxGlassLightScenario"/> dual-host smoke with <c>0.0%</c>
/// idle CPU and <c>0 B</c> of steady-state GC. The adapter cases are in <c>Ravia.Web.Tests</c>.
/// </summary>
[Collection("WebZeroGc")]
public sealed class LaneAW6bLightComputeAndParityTests
{
    [Fact]
    public async Task IsolatedParityScenario_RendersOnHtmlAndWebGpu_UniqueLandmarks_Interaction_IdleCpu_ZeroGc()
    {
        var domBackend = new InMemoryWebDomBackend();
        using var htmlHost = new RaviaWebHost(domBackend);
        htmlHost.UpdateViewport(600f, 400f, 1f);
        var htmlComp = new ParityVisualFxGlassLightScenario();
        ComponentId htmlRootId = htmlHost.MountRoot(htmlComp, "parity-root");

        using var gpuBackend = new MockWebGpuBackend();
        using var gpuHost = new RaviaWebGpuHost(gpuBackend);
        Assert.True(await gpuHost.InitializeAsync("parity-canvas", 600f, 400f, 2f));
        var gpuComp = new ParityVisualFxGlassLightScenario();
        ComponentId gpuRootId = gpuHost.MountRoot(gpuComp);

        // Unique p:* landmarks present on WebGPU.
        var boxes = new WebGpuLabeledLayoutBox[64];
        int written = gpuHost.CopyLabeledLayoutBoxes(boxes, out int totalCount);
        Assert.True(totalCount >= 9, $"Expected at least 9 labeled landmarks, found {totalCount}.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < written; i++)
        {
            if (boxes[i].Label.StartsWith("p:", StringComparison.Ordinal))
            {
                Assert.True(seen.Add(boxes[i].Label), $"Duplicate parity landmark '{boxes[i].Label}'.");
            }
        }

        string[] expectedLandmarks =
        [
            "p:root",
            "p:glass-card",
            "p:fluted-card",
            "p:mesh-card",
            "p:inner-shadow-card",
            "p:fx-proc-card",
            "p:light-scene",
            "p:compute-vp",
            "p:fx-toggle",
        ];
        foreach (string landmark in expectedLandmarks)
        {
            Assert.Contains(landmark, seen);
        }

        // Verify M13 metrics populated & idle CPU == 0% (NeedsFrame == false).
        WebGpuM13Metrics metrics = gpuHost.GetM13Metrics();
        Assert.True(metrics.FxCoreInstanceCount >= 5);
        Assert.True(metrics.FxProceduralInstanceCount >= 1);
        Assert.True(metrics.BackdropBlurCount >= 2);
        Assert.True(metrics.InnerShadowInstanceCount >= 2);
        Assert.Equal(1, metrics.LightSceneCount);
        Assert.Equal(1, metrics.ViewportCompositeCount);
        Assert.False(gpuHost.NeedsFrame);

        // Initial and post-interaction parity summaries match across both hosts.
        Assert.Equal(htmlComp.GetParityStateSummary(), gpuComp.GetParityStateSummary());
        htmlComp.ToggleFxPreset();
        gpuComp.ToggleFxPreset();
        _ = htmlHost.RenderFrame();
        _ = gpuHost.RenderFrame();
        Assert.Equal("visual-fx-glass-light=boosted:1", htmlComp.GetParityStateSummary());
        Assert.Equal(htmlComp.GetParityStateSummary(), gpuComp.GetParityStateSummary());
        Assert.False(gpuHost.NeedsFrame);

        // Steady-state 0 B GC across 5 frames on BOTH HTML and WebGPU hosts.
        for (int i = 0; i < 2; i++)
        {
            htmlHost.Components.MarkComponentDirty(htmlRootId);
            _ = htmlHost.RenderFrame();
            gpuHost.Components.MarkComponentDirty(gpuRootId);
            _ = gpuHost.RenderFrame();
        }

        long beforeHtml = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 5; i++)
        {
            htmlHost.Components.MarkComponentDirty(htmlRootId);
            _ = htmlHost.RenderFrame();
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - beforeHtml);

        long beforeGpu = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 5; i++)
        {
            gpuHost.Components.MarkComponentDirty(gpuRootId);
            Assert.True(gpuHost.RenderFrame());
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - beforeGpu);
    }
}
