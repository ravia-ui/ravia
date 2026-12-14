using Ravia.Bridge;
using Ravia.Navigation;
using Ravia.Web;
using Ravia.Web.Bridges;

namespace Ravia.Learn.Snippets;

/// <summary>
/// Compile-checked Learn snippets for Lane B (<c>B6a</c>): compile-time Web CSS registry,
/// zero-reflection <c>asset://</c> web URL resolution, and semantic <see cref="Link"/>/<see cref="NavLink"/>
/// SPA History routing on <see cref="RaviaWebHost"/>.
/// </summary>
public static class LaneBW6aSnippets
{
    public static string ReadCombinedWebCss()
    {
        RaviaWebCssRegistry.RegisterProvider(
            "MyApp.Web",
            static () => ".bg-surface{background-color:var(--ravia-surface);}");
        return RaviaWebCssRegistry.GetCombinedStylesheet();
    }

    public static string ResolveStaticWebAssetUri()
    {
        RaviaWebAssetRegistry.RegisterPackage(
            "MyApp.DesignSystem",
            typeof(LaneBW6aSnippets).Assembly,
            ["assets/logo.svg"]);
        return RaviaWebAssetRegistry.ResolveAssetUrl("asset://MyApp.DesignSystem/assets/logo.svg");
    }

    public static void MountSpaHostWithNavigator()
    {
        var routes = new RouteRegistry();
        routes.Map("/", static _ => new LaneBW3Snippets.MinimalWebApp());
        routes.Map("/docs", static _ => new LaneBW3Snippets.MinimalWebApp());

        using var nav = new NavigationController(routes, initialPath: "/");
        var interop = new InMemoryBrowserInteropBridge();
        using var bridgeServices = new RaviaBridgeServices();
        bridgeServices.RegisterBrowserBridges(interop);

        using var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend, bridgeServices, nav);
        host.MountRoot<LaneBW3Snippets.MinimalWebApp>();
    }
}
