using Ravia.Audio.Web;
using Ravia.Bridge;
using Ravia.Camera.Web;
using Ravia.MapLibre.Web;
using Ravia.Video.Web;
using Ravia.Web;
using Ravia.Web.Bridges;
using Ravia.WebGpu;

namespace Ravia.Learn.Snippets;

/// <summary>
/// Compile-checked snippets illustrating M12e.2 (<c>E5b</c>) production Web host wiring:
/// opt-in zero-bloat Web media/map adapters (<c>Ravia.Video.Web</c>, <c>Ravia.MapLibre.Web</c>,
/// <c>Ravia.Audio.Web</c>, <c>Ravia.Camera.Web</c>) and <c>RaviaWebGpuHost</c> production setup.
/// </summary>
public static class LaneEW5bSnippets
{
    #region WebMediaAdaptersRegistration
    /// <summary>
    /// Wires core browser bridges alongside all four opt-in zero-bloat Web media and map adapters.
    /// Unused packages trim to 0 B in published WebAssembly bundles.
    /// </summary>
    public static RaviaWebHost ConfigureProductionWebHost(RaviaBridgeServices bridges, InMemoryWebDomBackend dom)
    {
        ArgumentNullException.ThrowIfNull(bridges);
        ArgumentNullException.ThrowIfNull(dom);

        var interop = new InMemoryBrowserInteropBridge();
        bridges.RegisterBrowserBridges(interop);
        bridges.UseWebAudio();
        bridges.UseWebCamera();

        var host = new RaviaWebHost(dom, bridges);
        host.UseWebVideo();
        host.UseWebMapLibre();
        host.UseWebMaps();
        host.UseWebCamera(bridges);
        return host;
    }
    #endregion

    #region WebGpuProductionHostSetup
    /// <summary>
    /// Initializes a <see cref="RaviaWebGpuHost"/> with dark theme palette and zero-allocation
    /// <see cref="RaviaWebGpuHost.SetThemePalette"/> O(1) theme swapping.
    /// </summary>
    public static async Task<RaviaWebGpuHost> CreateProductionWebGpuHostAsync(
        IWebGpuBackend gpuBackend,
        RaviaBridgeServices bridges,
        bool isDark = true)
    {
        ArgumentNullException.ThrowIfNull(gpuBackend);
        ArgumentNullException.ThrowIfNull(bridges);

        var host = new RaviaWebGpuHost(gpuBackend, bridges);
        ThemePalette palette = isDark ? ThemePalettes.Dark : ThemePalettes.Light;
        host.SetThemePalette(in palette);
        _ = await host.InitializeAsync("ravia-webgpu-canvas", width: 1280f, height: 800f, dpiScale: 2f).ConfigureAwait(false);
        return host;
    }
    #endregion
}
