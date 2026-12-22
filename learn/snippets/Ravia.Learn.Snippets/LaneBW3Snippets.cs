using Ravia.Bridge;
using Ravia.Web;
using Ravia.Web.Bridges;
using Ravia.WebGpu;

namespace Ravia.Learn.Snippets;

public static class LaneBW3Snippets
{
    public sealed class MinimalWebApp : RaviaComponent, IRaviaWebRenderable
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default, selfId.Value, 1u);
            b.Text(Style.Default, "Hello Ravia Web"u8, selfId.Value, 2u);
            b.CloseCol();
        }

        public void RenderWeb(scoped ref WebTreeBuilder w, ComponentId selfId)
        {
            w.OpenElement(WebNodeKind.Col, selfId.Value, 1u, "flex flex-col gap-4"u8);
            w.Text(selfId.Value, 2u, "text-xl font-bold"u8, "Hello Ravia Web"u8);
            w.CloseElement();
        }
    }

    public static void MountSemanticHtmlHost()
    {
        var interop = new InMemoryBrowserInteropBridge();
        using var bridgeServices = new RaviaBridgeServices();
        bridgeServices.RegisterBrowserBridges(interop);

        using var domBackend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(domBackend, bridgeServices);
        host.MountRoot<MinimalWebApp>(rootElementId: "app");
    }

    public static async Task MountWebGpuCanvasHostAsync()
    {
        var interop = new InMemoryBrowserInteropBridge();
        using var bridgeServices = new RaviaBridgeServices();
        bridgeServices.RegisterBrowserBridges(interop);

        using var gpuBackend = new MockWebGpuBackend();
        using var webGpuHost = new RaviaWebGpuHost(gpuBackend, bridgeServices);
        await webGpuHost.InitializeAsync(canvasElementId: "ravia-canvas", width: 960f, height: 640f, dpiScale: 2f);
        webGpuHost.MountRoot<MinimalWebApp>();
    }
}
