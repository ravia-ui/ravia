using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;
using Ravia.Web;
using Ravia.Web.Bridges;
using Ravia.WebGpu;

namespace Ravia.Samples.M7d.Web;

/// <summary>
/// Dual-backend Phase-2 Web showcase entry point:
/// supports desktop <c>--self-check</c> verification (running the identical <see cref="WebShowcaseApp"/>
/// on both <see cref="RaviaWebHost"/> and <see cref="RaviaWebGpuHost"/> at 0 B steady-state GC)
/// as well as browser WASM bootstrap guarded by <see cref="OperatingSystem.IsBrowser"/>.
/// </summary>
public static class Program
{
    private static RaviaBridgeServices? s_browserBridgeServices;
    private static IRaviaWebDomBackend? s_browserDomBackend;
    private static RaviaWebHost? s_browserHtmlHost;
    private static IWebGpuBackend? s_browserGpuBackend;
    private static RaviaWebGpuHost? s_browserGpuHost;

    public static async Task<int> Main(string[] args)
    {
        if (OperatingSystem.IsBrowser())
        {
            await BootstrapBrowserAsync().ConfigureAwait(false);
            return 0;
        }

        if (args.Length > 0 && string.Equals(args[0], "--self-check", StringComparison.Ordinal))
        {
            return await RunSelfCheckAsync().ConfigureAwait(false);
        }

        Console.WriteLine("Ravia.Samples.M7d.Web — pass '--self-check' on desktop or run 'dotnet run --project samples/Ravia.Samples.M7d.Web.Browser/Ravia.Samples.M7d.Web.Browser.csproj' to open in a browser.");
        return await RunSelfCheckAsync().ConfigureAwait(false);
    }

    [ExcludeFromCodeCoverage(Justification = "Browser-only WASM entry point guarded by OperatingSystem.IsBrowser().")]
    private static async Task BootstrapBrowserAsync()
    {
        if (!OperatingSystem.IsBrowser())
        {
            return;
        }

        await BrowserWebDomBackend.EnsureModuleLoadedAsync().ConfigureAwait(false);
        await BrowserJsInteropBridge.EnsureModuleLoadedAsync().ConfigureAwait(false);
        await BrowserWebGpuBackend.EnsureModuleLoadedAsync().ConfigureAwait(false);

        ShutdownBrowserHosts();

        var interop = new BrowserJsInteropBridge();
        var bridgeServices = new RaviaBridgeServices();
        bridgeServices.RegisterBrowserBridges(interop);

        var domBackend = new BrowserWebDomBackend();
        var htmlHost = new RaviaWebHost(domBackend, bridgeServices);
        domBackend.AttachHost(htmlHost);
        RaviaWebMediaAdapters.Register(htmlHost);
        htmlHost.MountRoot<WebShowcaseApp>("ravia-html-root");

        var gpuBackend = new BrowserWebGpuBackend();
        var gpuHost = new RaviaWebGpuHost(gpuBackend, bridgeServices);
        gpuBackend.AttachHost(gpuHost);
        bool gpuReady = await gpuHost.InitializeAsync("ravia-webgpu-canvas", width: 640f, height: 480f, dpiScale: 2f).ConfigureAwait(false);
        if (gpuReady)
        {
            gpuHost.MountRoot<WebShowcaseApp>();
        }

        interop.AttachBridges(bridgeServices, () =>
        {
            if (!OperatingSystem.IsBrowser()) return;
            if (htmlHost.NeedsFrame) domBackend.RequestDemandFrame();
            if (gpuHost.NeedsFrame) gpuBackend.RequestDemandFrame();
        });

        // Retain browser host instances for the lifetime of the WASM page (never dispose on return).
        s_browserBridgeServices = bridgeServices;
        s_browserDomBackend = domBackend;
        s_browserHtmlHost = htmlHost;
        s_browserGpuBackend = gpuBackend;
        s_browserGpuHost = gpuHost;
    }

    /// <summary>Disposes any active browser hosts retained by <see cref="BootstrapBrowserAsync"/>.</summary>
    public static void ShutdownBrowserHosts()
    {
        s_browserGpuHost?.Dispose();
        s_browserGpuHost = null;
        s_browserGpuBackend?.Dispose();
        s_browserGpuBackend = null;
        s_browserHtmlHost?.Dispose();
        s_browserHtmlHost = null;
        s_browserDomBackend?.Dispose();
        s_browserDomBackend = null;
        s_browserBridgeServices?.Dispose();
        s_browserBridgeServices = null;
    }

    /// <summary>Executes headless self-check across both <see cref="RaviaWebHost"/> and <see cref="RaviaWebGpuHost"/>.</summary>
    public static async Task<int> RunSelfCheckAsync()
    {
        var interop = new InMemoryBrowserInteropBridge();
        using var bridgeServices = new RaviaBridgeServices();
        bridgeServices.RegisterBrowserBridges(interop);

        // 1. Semantic HTML backend (Ravia.Web)
        using var domBackend = new InMemoryWebDomBackend();
        using var htmlHost = new RaviaWebHost(domBackend, bridgeServices);
        RaviaWebMediaAdapters.Register(htmlHost);

        var htmlApp = new WebShowcaseApp();
        ComponentId rootId = htmlHost.MountRoot(htmlApp, "ravia-html-root");
        string initialHtml = domBackend.RenderHtmlSnapshot();

        if (!initialHtml.Contains("anchor-name:--ravia-a-", StringComparison.Ordinal) ||
            !initialHtml.Contains("role=\"tooltip\"", StringComparison.Ordinal) ||
            !initialHtml.Contains("<video ", StringComparison.Ordinal) ||
            !initialHtml.Contains("controls", StringComparison.Ordinal) ||
            !initialHtml.Contains("Warsaw HQ", StringComparison.Ordinal))
        {
            Console.Error.WriteLine("[FAIL] Semantic HTML snapshot missing expected tooltip anchor, HTML5 <video controls>, or MapView markers.");
            return 1;
        }

        if (interop.IsBeforeUnloadAttached)
        {
            Console.Error.WriteLine("[FAIL] bfcache violation: beforeunload attached while form is clean.");
            return 2;
        }

        // Click increment button & type into @bind-Value TextInput.
        if (domBackend.TryFindNodeByText(WebNodeKind.Button, "Clicks:", out uint btnComp, out uint btnKey, out ushort btnSlot))
        {
            htmlHost.DispatchWebEvent(new WebInputEvent(btnComp, btnKey, btnSlot, UiEventKind.Click));
            _ = htmlHost.RenderFrame();
        }

        if (domBackend.TryFindFirstNode(WebNodeKind.TextInput, out uint inpComp, out uint inpKey, out ushort inpSlot))
        {
            htmlHost.DispatchTextInputEvent(inpComp, inpKey, inpSlot, "Unsaved draft"u8);
            _ = htmlHost.RenderFrame();
        }

        if (htmlApp.Count != 1 || htmlApp.Note != "Unsaved draft" || !interop.IsBeforeUnloadAttached)
        {
            Console.Error.WriteLine($"[FAIL] Expected Count=1, Note='Unsaved draft', BeforeUnloadAttached=true; got Count={htmlApp.Count}, Note='{htmlApp.Note}', BeforeUnload={interop.IsBeforeUnloadAttached}");
            return 3;
        }

        // Steady-state idle & zero-GC check on RaviaWebHost.
        htmlApp.ClearNote();
        _ = htmlHost.RenderFrame();
        if (htmlHost.NeedsFrame || htmlHost.RenderFrame() != 0 || interop.IsBeforeUnloadAttached)
        {
            Console.Error.WriteLine("[FAIL] RaviaWebHost failed 0% idle CPU or bfcache detach check.");
            return 4;
        }

        // Warmup then measure 0 B GC across steady-state frames.
        for (int i = 0; i < 4; i++)
        {
            htmlHost.Components.MarkComponentDirty(rootId);
            _ = htmlHost.RenderFrame();
        }

        long htmlGcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            htmlHost.Components.MarkComponentDirty(rootId);
            _ = htmlHost.RenderFrame();
        }

        long htmlGcDelta = GC.GetAllocatedBytesForCurrentThread() - htmlGcBefore;

        // 2. WebGPU Canvas backend (Ravia.WebGpu)
        using var mockGpu = new MockWebGpuBackend();
        using var gpuHost = new RaviaWebGpuHost(mockGpu, bridgeServices);
        await gpuHost.InitializeAsync("ravia-webgpu-canvas", width: 960f, height: 640f, dpiScale: 2f).ConfigureAwait(false);
        var gpuApp = new WebShowcaseApp();
        ComponentId gpuRootId = gpuHost.MountRoot(gpuApp);

        int layoutsBeforeSwap = gpuHost.LayoutPassCount;
        gpuHost.SetThemePalette(ThemePalettes.Light);
        _ = gpuHost.RenderFrame();
        bool themeSwapZeroRelayout = gpuHost.LayoutPassCount == layoutsBeforeSwap && mockGpu.ThemeOnlyUploadCount == 1;

        for (int i = 0; i < 4; i++)
        {
            gpuHost.Components.MarkComponentDirty(gpuRootId);
            _ = gpuHost.RenderFrame();
        }

        long gpuGcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            gpuHost.Components.MarkComponentDirty(gpuRootId);
            _ = gpuHost.RenderFrame();
        }

        long gpuGcDelta = GC.GetAllocatedBytesForCurrentThread() - gpuGcBefore;

        if (htmlGcDelta != 0 || gpuGcDelta != 0 || !themeSwapZeroRelayout || mockGpu.LastInstanceCount == 0)
        {
            Console.Error.WriteLine($"[FAIL] Self-check invariant failure: htmlGc={htmlGcDelta}B, gpuGc={gpuGcDelta}B, themeSwapZeroRelayout={themeSwapZeroRelayout}, gpuInstances={mockGpu.LastInstanceCount}");
            return 5;
        }

        Console.WriteLine($"[PASS] M7d.Web self-check OK | HTML patches={domBackend.TotalPatchesApplied}, SyncMap={domBackend.SyncMapCount}, SyncVideo={domBackend.SyncVideoCount}, HTML GC={htmlGcDelta}B | WebGPU instances={mockGpu.LastInstanceCount}, bindings={mockGpu.BindGroupBindingCount}, physical={mockGpu.PhysicalWidth}x{mockGpu.PhysicalHeight}, O(1) themeSwap={themeSwapZeroRelayout}, GPU GC={gpuGcDelta}B");
        return 0;
    }
}
