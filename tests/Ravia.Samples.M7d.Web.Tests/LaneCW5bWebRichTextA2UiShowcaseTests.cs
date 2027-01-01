using Ravia.A2Ui;
using Ravia.Samples.M7d.Web.Showcases;
using Ravia.WebGpu;
using Xunit;

namespace Ravia.Samples.M7d.Web.Tests;

/// <summary>
/// Wave 5C Slice C5b (<c>M12c.2</c>) HTML (<see cref="RaviaWebHost"/>) and WebGPU (<see cref="RaviaWebGpuHost"/>)
/// parity test for <see cref="WebRichTextA2UiShowcase"/> (Must-Fail Rows #5 and #6).
/// </summary>
[Collection("WebZeroGc")]
public sealed class LaneCW5bWebRichTextA2UiShowcaseTests
{
    // ───────────────────────────── Must-Fail Row #5 & #6 (Unified Showcase HTML + WebGPU) ─────────────────────────────
    [Fact]
    public async Task WebRichTextA2UiShowcase_RunsIdenticallyOnHtmlAndWebGpu_WithZeroIdleAndZeroGpuGc()
    {
        // 1. Semantic HTML host
        var htmlShowcase = new WebRichTextA2UiShowcase();
        using var domBackend = new InMemoryWebDomBackend();
        using var webHost = new RaviaWebHost(domBackend);
        webHost.MountRoot(htmlShowcase);

        string htmlSnap = domBackend.RenderHtmlSnapshot();
        Assert.Contains("data-testid=\"c5b-rich-editor\"", htmlSnap, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"c5b-a2ui-surface\"", htmlSnap, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"c5b-datagrid\"", htmlSnap, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"c5b-status-meter\"", htmlSnap, StringComparison.Ordinal);
        Assert.Contains("role=\"table\"", htmlSnap, StringComparison.Ordinal);
        Assert.Contains("role=\"progressbar\"", htmlSnap, StringComparison.Ordinal);

        // Export HTML & Markdown + ReadOnly toggle + Stream A2UI update + custom StatusMeter bump + Publish userAction.
        htmlShowcase.ExportHtml();
        _ = webHost.RenderFrame();
        Assert.Contains("<h1>Ravia Web Release Notes</h1>", htmlShowcase.ExportPreview, StringComparison.Ordinal);
        Assert.Contains("<ol><li>Direct WebGPU single-pass rendering</li></ol>", htmlShowcase.ExportPreview, StringComparison.Ordinal);

        htmlShowcase.ExportMarkdown();
        _ = webHost.RenderFrame();
        Assert.Contains("# Ravia Web Release Notes", htmlShowcase.ExportPreview, StringComparison.Ordinal);

        htmlShowcase.StreamDataUpdate();
        _ = webHost.RenderFrame();
        Assert.True(htmlShowcase.A2UiSession.TryGetSurface(WebRichTextA2UiShowcase.DemoSurfaceId, out A2UiSurfaceState? htmlState));
        Assert.True(htmlState!.DataModel.TryGetValue("/release/score", out A2UiValue streamedScore, out _));
        Assert.Equal(80d, streamedScore.NumberValue);

        // Click custom @catalogId StatusMeter "+10" button -> 2-way updates /release/score to 90.
        Assert.True(domBackend.TryFindNodeByTestId("c5b-status-meter-bump", out uint bumpComp, out uint bumpKey, out ushort bumpSlot));
        Assert.True(webHost.DispatchWebEvent(new WebInputEvent(bumpComp, bumpKey, bumpSlot, UiEventKind.Click)));
        _ = webHost.RenderFrame();
        Assert.True(htmlState.DataModel.TryGetValue("/release/score", out A2UiValue bumpedScore, out _));
        Assert.Equal(90d, bumpedScore.NumberValue);

        // Click Publish Release button -> logs outgoing userAction.
        Assert.True(domBackend.TryFindNodeByTestId("btn_publish", out uint pubComp, out uint pubKey, out ushort pubSlot));
        Assert.True(webHost.DispatchWebEvent(new WebInputEvent(pubComp, pubKey, pubSlot, UiEventKind.Click)));
        _ = webHost.RenderFrame();
        Assert.Contains("publish_release", htmlShowcase.LastActionLog, StringComparison.Ordinal);

        // HTML idle demand == false and 0 B idle GC.
        Assert.False(webHost.NeedsFrame);
        int idlePatches = 0;
        long beforeHtmlIdle = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 30; i++)
        {
            idlePatches += webHost.RenderFrame();
        }

        long htmlIdleDelta = GC.GetAllocatedBytesForCurrentThread() - beforeHtmlIdle;
        Assert.Equal(0, idlePatches);
        Assert.Equal(0L, htmlIdleDelta);

        // 2. Direct WebGPU host (identical showcase!)
        var gpuShowcase = new WebRichTextA2UiShowcase();
        using var gpuBackend = new MockWebGpuBackend();
        using var gpuHost = new RaviaWebGpuHost(gpuBackend);
        Assert.True(await gpuHost.InitializeAsync("c5b-showcase-gpu", 1024f, 900f, 1f));
        gpuHost.MountRoot(gpuShowcase);
        _ = gpuHost.RenderFrame();
        Assert.True(gpuHost.Arena.NodeCount > 20);

        gpuShowcase.StreamDataUpdate();
        _ = gpuHost.RenderFrame();
        Assert.True(gpuShowcase.A2UiSession.TryGetSurface(WebRichTextA2UiShowcase.DemoSurfaceId, out A2UiSurfaceState? gpuState));
        Assert.True(gpuState!.DataModel.TryGetValue("/release/score", out A2UiValue gpuScore, out _));
        Assert.Equal(80d, gpuScore.NumberValue);

        // Collect ALL mounted ComponentIds (root showcase, RichTextEditor, A2UiSurface, StatusMeterWidget, DataGrid,
        // and delegated A2UI controls) so every frame forces real child re-renders bypassing ComponentHost memoization!
        var mountedIdSet = new HashSet<uint> { gpuHost.Components.RootId.Value };
        ReadOnlySpan<ElementNode> showcaseNodes = gpuHost.Arena.ActiveNodes;
        for (int i = 0; i < showcaseNodes.Length; i++)
        {
            if (showcaseNodes[i].ComponentId != 0u)
            {
                _ = mountedIdSet.Add(showcaseNodes[i].ComponentId);
            }
        }

        uint[] mountedIds = mountedIdSet.ToArray();
        Assert.True(mountedIds.Length >= 5);

        // Warm up & verify 0 B steady-state managed GC across 30 full dirty frames on RaviaWebGpuHost!
        for (int i = 0; i < 6; i++)
        {
            for (int c = 0; c < mountedIds.Length; c++)
            {
                gpuHost.Components.MarkComponentDirty(new ComponentId(mountedIds[c]));
            }

            _ = gpuHost.RenderFrame();
        }

        long beforeGpu = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 30; i++)
        {
            for (int c = 0; c < mountedIds.Length; c++)
            {
                gpuHost.Components.MarkComponentDirty(new ComponentId(mountedIds[c]));
            }

            _ = gpuHost.RenderFrame();
        }

        long gpuDelta = GC.GetAllocatedBytesForCurrentThread() - beforeGpu;
        Assert.Equal(0L, gpuDelta);

        // WebGPU idle demand == false and 0 GPU frames submitted.
        Assert.False(gpuHost.NeedsFrame);
        Assert.False(gpuHost.RenderFrame());
    }
}
