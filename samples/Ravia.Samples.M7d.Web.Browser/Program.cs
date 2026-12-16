using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using Ravia.Audio.Web;
using Ravia.Bridge;
using Ravia.Camera.Web;
using Ravia.MapLibre.Web;
using Ravia.Navigation;
using Ravia.Video.Web;
using Ravia.Web;
using Ravia.Web.Bridges;
using Ravia.WebGpu;

namespace Ravia.Samples.M7d.Web.Browser;

[SupportedOSPlatform("browser")]
public static partial class BrowserEntry
{
    private static RaviaBridgeServices? s_bridges;
    private static BrowserWebDomBackend? s_domBackend;
    private static RaviaWebHost? s_htmlHost;
    private static BrowserWebGpuBackend? s_gpuBackend;
    private static RaviaWebGpuHost? s_gpuHost;
    private static bool s_gpuReady;
    private static bool s_isDark = true;

    public static async Task Main()
    {
        if (!OperatingSystem.IsBrowser())
        {
            Console.WriteLine("Ravia.Samples.M7d.Web.Browser runs inside a WebAssembly browser host.");
            return;
        }

        await BrowserWebDomBackend.EnsureModuleLoadedAsync().ConfigureAwait(false);
        await BrowserJsInteropBridge.EnsureModuleLoadedAsync().ConfigureAwait(false);
        await BrowserWebGpuBackend.EnsureModuleLoadedAsync().ConfigureAwait(false);
        await WebVideoModule.EnsureLoadedAsync().ConfigureAwait(false);
        await WebMapLibreModule.EnsureLoadedAsync().ConfigureAwait(false);
        await WebAudioModule.EnsureLoadedAsync().ConfigureAwait(false);
        await WebCameraModule.EnsureLoadedAsync().ConfigureAwait(false);

        var interop = new BrowserJsInteropBridge();
        var bridges = new RaviaBridgeServices();
        bridges.RegisterBrowserBridges(interop);
        bridges.UseWebAudio();
        bridges.UseWebCamera();

        var routes = new RouteRegistry();
        routes.Map("/", static _ => new RoutePlaceholderView());
        routes.Map("/docs", static _ => new RoutePlaceholderView());
        routes.Map("/settings", static _ => new RoutePlaceholderView());
        routes.Map("/locked", static _ => new RoutePlaceholderView());
        var navigationController = new NavigationController(routes, initialPath: "/");

        var domBackend = new BrowserWebDomBackend();
        var htmlHost = new RaviaWebHost(domBackend, bridges, navigationController);
        htmlHost.SetDarkTheme(s_isDark);
        domBackend.AttachHost(htmlHost);
        htmlHost.UseWebVideo();
        htmlHost.UseWebMapLibre();
        htmlHost.UseWebMaps();
        htmlHost.UseWebCamera(bridges);
        htmlHost.MountRoot<BrowserShowcaseApp>("ravia-html-root");

        var gpuBackend = new BrowserWebGpuBackend();
        var gpuHost = new RaviaWebGpuHost(gpuBackend, bridges, navigationController: navigationController);
        gpuBackend.AttachHost(gpuHost);
        bool gpuReady = await gpuHost.InitializeAsync("ravia-webgpu-canvas", width: 640f, height: 520f, dpiScale: 2f).ConfigureAwait(false);
        if (gpuReady)
        {
            gpuHost.MountRoot(new BrowserShowcaseApp { IsWebGpuHost = true });
        }

        interop.AttachBridges(bridges, () =>
        {
            if (htmlHost.NeedsFrame)
            {
                domBackend.RequestDemandFrame();
            }

            if (gpuReady && gpuHost.NeedsFrame)
            {
                gpuBackend.RequestDemandFrame();
            }
        });

        s_bridges = bridges;
        s_domBackend = domBackend;
        s_htmlHost = htmlHost;
        s_gpuBackend = gpuBackend;
        s_gpuHost = gpuHost;
        s_gpuReady = gpuReady;
    }

    [JSExport]
    public static bool ToggleTheme()
    {
        s_isDark = !s_isDark;
        if (s_htmlHost is not null)
        {
            s_htmlHost.SetDarkTheme(s_isDark);
            _ = s_htmlHost.RenderFrame();
        }

        if (s_gpuHost is not null)
        {
            ThemePalette palette = s_isDark ? ThemePalettes.Dark : ThemePalettes.Light;
            s_gpuHost.SetThemePalette(in palette);
            _ = s_gpuHost.RenderFrame();
        }

        return s_isDark;
    }

    [JSExport]
    public static bool HandleCanvasClick(double logicalX, double logicalY)
    {
        if (s_gpuHost is null)
        {
            return false;
        }

        bool handled = s_gpuHost.DispatchPointerClick((float)logicalX, (float)logicalY);
        if (s_gpuHost.NeedsFrame)
        {
            s_gpuBackend?.RequestDemandFrame();
        }

        return handled;
    }

    [JSExport]
    public static void HandleCanvasMove(double logicalX, double logicalY)
    {
        if (s_gpuHost is null)
        {
            return;
        }

        _ = s_gpuHost.DispatchPointerMove((float)logicalX, (float)logicalY);
        if (s_gpuHost.NeedsFrame)
        {
            s_gpuBackend?.RequestDemandFrame();
        }
    }

    [JSExport]
    public static bool IsWebGpuReady() => s_gpuReady;

    private sealed class RoutePlaceholderView : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b, ComponentId self)
        {
            _ = b;
            _ = self;
        }
    }
}
