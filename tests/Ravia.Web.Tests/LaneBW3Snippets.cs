using Ravia.Bridge;
using Ravia.Samples.M7d.Web;
using Ravia.Web.Bridges;
using Ravia.WebGpu;

namespace Ravia.Web.Tests;

/// <summary>
/// Compile-checked documentation snippets for <c>learn/src/content/docs/guides/web-and-webgpu.mdx</c>.
/// Copied into <c>learn/snippets/Ravia.Learn.Snippets/</c> at the Serial Merge Gate.
/// </summary>
public static class LaneBW3Snippets
{
    public static void MountSemanticHtmlHost()
    {
        var interop = new InMemoryBrowserInteropBridge();
        using var bridgeServices = new RaviaBridgeServices();
        bridgeServices.RegisterBrowserBridges(interop);

        using var domBackend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(domBackend, bridgeServices);
        RaviaWebMediaAdapters.Register(host);
        host.MountRoot<WebShowcaseApp>(rootElementId: "app");
    }

    public static async Task MountWebGpuCanvasHostAsync()
    {
        var interop = new InMemoryBrowserInteropBridge();
        using var bridgeServices = new RaviaBridgeServices();
        bridgeServices.RegisterBrowserBridges(interop);

        using var gpuBackend = new MockWebGpuBackend();
        using var webGpuHost = new RaviaWebGpuHost(gpuBackend, bridgeServices);
        await webGpuHost.InitializeAsync(canvasElementId: "ravia-canvas", width: 960f, height: 640f, dpiScale: 2f);
        webGpuHost.MountRoot<WebShowcaseApp>();
    }
}
