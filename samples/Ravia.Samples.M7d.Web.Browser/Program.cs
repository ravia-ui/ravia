using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using Ravia.Audio.Web;
using Ravia.Bridge;
using Ravia.Camera.Web;
using Ravia.MapLibre.Web;
using Ravia.Navigation;
using Ravia.Samples.M7d.Web.Parity;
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
    private static RaviaComponent? s_htmlRoot;
    private static RaviaComponent? s_gpuRoot;
    private static ComponentId s_htmlRootId;
    private static ComponentId s_gpuRootId;
    private static bool s_gpuReady;
    private static bool s_isDark = true;
    private static string? s_activeParityScenario;

    /// <summary>
    /// No-op entry point: <c>wwwroot/main.js</c> invokes <see cref="StartAsync"/> directly with
    /// parsed <c>?parity=</c> parameters before mounting any root component.
    /// </summary>
    public static Task Main() => Task.CompletedTask;

    [JSExport]
    public static async Task<bool> StartAsync(string? parityScenario, double width, double height, bool isDark)
    {
        if (!OperatingSystem.IsBrowser())
        {
            return false;
        }

        bool isParityMode = !string.IsNullOrWhiteSpace(parityScenario);
        s_isDark = isDark;
        s_activeParityScenario = isParityMode ? parityScenario!.Trim() : null;

        await BrowserWebDomBackend.EnsureModuleLoadedAsync().ConfigureAwait(false);
        await BrowserJsInteropBridge.EnsureModuleLoadedAsync().ConfigureAwait(false);
        await BrowserWebGpuBackend.EnsureModuleLoadedAsync().ConfigureAwait(false);
        if (!isParityMode)
        {
            await WebVideoModule.EnsureLoadedAsync().ConfigureAwait(false);
            await WebMapLibreModule.EnsureLoadedAsync().ConfigureAwait(false);
            await WebAudioModule.EnsureLoadedAsync().ConfigureAwait(false);
            await WebCameraModule.EnsureLoadedAsync().ConfigureAwait(false);
        }

        var interop = new BrowserJsInteropBridge();
        var bridges = new RaviaBridgeServices();
        bridges.RegisterBrowserBridges(interop);
        if (!isParityMode)
        {
            bridges.UseWebAudio();
            bridges.UseWebCamera();
        }

        var routes = new RouteRegistry();
        routes.Map("/", static _ => new RoutePlaceholderView());
        routes.Map("/docs", static _ => new RoutePlaceholderView());
        routes.Map("/settings", static _ => new RoutePlaceholderView());
        routes.Map("/locked", static _ => new RoutePlaceholderView());
        var htmlNav = new NavigationController(routes, initialPath: "/");
        var gpuNav = isParityMode ? new NavigationController(routes, initialPath: "/") : htmlNav;

        float logicalW = double.IsFinite(width) && width > 0 ? (float)width : 640f;
        float logicalH = double.IsFinite(height) && height > 0 ? (float)height : 520f;

        RaviaComponent htmlRoot;
        RaviaComponent gpuRoot;
        if (isParityMode)
        {
            if (!ParityScenarioCatalog.TryCreateScenario(s_activeParityScenario, out RaviaComponent? createdHtml) ||
                !ParityScenarioCatalog.TryCreateScenario(s_activeParityScenario, out RaviaComponent? createdGpu) ||
                createdHtml is null ||
                createdGpu is null)
            {
                throw new ArgumentException($"Unknown parity scenario '{s_activeParityScenario}'.", nameof(parityScenario));
            }

            htmlRoot = createdHtml;
            gpuRoot = createdGpu;
        }
        else
        {
            htmlRoot = new BrowserShowcaseApp();
            gpuRoot = new BrowserShowcaseApp { IsWebGpuHost = true };
        }

        var domBackend = new BrowserWebDomBackend();
        var htmlHost = new RaviaWebHost(domBackend, bridges, htmlNav);
        htmlHost.SetDarkTheme(s_isDark);
        if (isParityMode)
        {
            htmlHost.UpdateViewport(logicalW, logicalH, dpiScale: 1f);
        }

        ParityScenarioStyling? styling =
            ParityScenarioCatalog.TryGet(s_activeParityScenario, out ParityScenarioDefinition? definition)
                ? definition?.Styling?.Invoke()
                : null;
        if (styling is not null)
        {
            htmlHost.RegisterStyleProviders(styling.Providers);
        }

        domBackend.AttachHost(htmlHost);
        if (!isParityMode)
        {
            htmlHost.UseWebVideo();
            htmlHost.UseWebMapLibre();
            htmlHost.UseWebMaps();
            htmlHost.UseWebCamera(bridges);
        }

        ComponentId htmlRootId = htmlHost.MountRoot(htmlRoot, "ravia-html-root");

        var gpuBackend = new BrowserWebGpuBackend();
        var gpuHost = new RaviaWebGpuHost(gpuBackend, bridges, navigationController: gpuNav);
        ThemePalette palette = s_isDark ? ThemePalettes.Dark : ThemePalettes.Light;
        gpuHost.SetThemePalette(in palette);
        if (styling is not null)
        {
            _ = gpuHost.ConfigureAppearance(
                styling.Providers,
                DesignSystemId.Default,
                s_isDark ? ColorScheme.Dark : ColorScheme.Light,
                styling.Light,
                styling.Dark);
        }

        gpuBackend.AttachHost(gpuHost);
        bool gpuReady = await gpuHost.InitializeAsync("ravia-webgpu-canvas", width: logicalW, height: logicalH, dpiScale: 2f).ConfigureAwait(false);
        ComponentId gpuRootId = default;
        if (gpuReady)
        {
            gpuRootId = gpuHost.MountRoot(gpuRoot);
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
        s_htmlRoot = htmlRoot;
        s_gpuRoot = gpuRoot;
        s_htmlRootId = htmlRootId;
        s_gpuRootId = gpuRootId;
        s_gpuReady = gpuReady;
        return gpuReady;
    }

    [JSExport]
    public static bool ToggleTheme() => SetThemeDark(!s_isDark);

    [JSExport]
    public static bool SetThemeDark(bool isDark)
    {
        s_isDark = isDark;
        if (s_htmlHost is not null)
        {
            s_htmlHost.SetDarkTheme(s_isDark);
            _ = s_htmlHost.RenderFrame();
        }

        if (s_gpuHost is not null)
        {
            if (s_gpuHost.Appearance is { } appearance)
            {
                _ = appearance.SetColorScheme(s_isDark ? ColorScheme.Dark : ColorScheme.Light);
            }
            else
            {
                ThemePalette palette = s_isDark ? ThemePalettes.Dark : ThemePalettes.Light;
                s_gpuHost.SetThemePalette(in palette);
            }

            _ = s_gpuHost.RenderFrame();
        }

        return s_isDark;
    }

    private static bool s_htmlNeededFrame;
    private static bool s_gpuNeededFrame;

    /// <summary>Selects a design system on both hosts. Returns <c>false</c> when it is not registered.</summary>
    [JSExport]
    public static bool SetParityDesignSystem(string name)
    {
        if (s_htmlHost is null || s_gpuHost?.Appearance is not { } appearance)
        {
            return false;
        }

        DesignSystemId id = DesignSystemId.FromName(name);
        bool htmlAccepted = s_htmlHost.SetDesignSystem(id);
        bool gpuAccepted = appearance.SetDesignSystem(id);
        if (htmlAccepted != gpuAccepted)
        {
            throw new InvalidOperationException($"Design system '{name}': html={htmlAccepted}, webGpu={gpuAccepted}.");
        }

        // Read before rendering: afterwards both hosts are idle again, whatever the request did.
        s_htmlNeededFrame = s_htmlHost.NeedsFrame;
        s_gpuNeededFrame = s_gpuHost.NeedsFrame;
        RenderPendingFrames();
        return htmlAccepted;
    }

    /// <summary>Applies accessibility preferences to both hosts and keeps the current color scheme.</summary>
    [JSExport]
    public static void SetParityAccessibility(bool reducedTransparency, bool highContrast)
    {
        var preferences = new AccessibilityPreferences(
            prefersReducedTransparency: reducedTransparency,
            prefersHighContrast: highContrast,
            systemColorScheme: s_isDark ? SystemColorScheme.Dark : SystemColorScheme.Light);
        _ = s_htmlHost?.UpdateMediaPreferences(in preferences);
        _ = s_gpuHost?.SetAccessibilityPreferences(in preferences);
        RenderPendingFrames();
    }

    private static void RenderPendingFrames()
    {
        if (s_htmlHost is { NeedsFrame: true })
        {
            _ = s_htmlHost.RenderFrame();
        }

        if (s_gpuHost is { NeedsFrame: true })
        {
            _ = s_gpuHost.RenderFrame();
        }
    }

    [JSExport]
    public static void SetParityViewport(double width, double height)
    {
        float w = double.IsFinite(width) && width > 0 ? (float)width : 600f;
        float h = double.IsFinite(height) && height > 0 ? (float)height : 600f;

        if (s_htmlHost is not null)
        {
            s_htmlHost.UpdateViewport(w, h, dpiScale: 1f);
            _ = s_htmlHost.RenderFrame();
        }

        if (s_gpuHost is not null)
        {
            s_gpuHost.Resize(w, h, dpiScale: 2f);
            _ = s_gpuHost.RenderFrame();
        }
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

    [JSExport]
    public static string GetWebGpuParitySnapshotJson()
    {
        var buffer = new ArrayBufferWriter<byte>(2048);
        using var writer = new Utf8JsonWriter(buffer);
        writer.WriteStartObject();
        writer.WriteBoolean("gpuReady", s_gpuReady);
        writer.WriteBoolean("isDark", s_isDark);
        writer.WriteBoolean("htmlNeedsFrame", s_htmlHost?.NeedsFrame ?? false);
        writer.WriteBoolean("webGpuNeedsFrame", s_gpuHost?.NeedsFrame ?? false);
        writer.WriteNumber("layoutPassCount", s_gpuHost?.LayoutPassCount ?? 0);
        writer.WriteNumber("instanceCount", s_gpuHost?.InstanceCount ?? 0);

        writer.WritePropertyName("boxes");
        writer.WriteStartArray();
        if (s_gpuHost is not null)
        {
            WebGpuLabeledLayoutBox[] scratch = new WebGpuLabeledLayoutBox[256];
            int count = s_gpuHost.CopyLabeledLayoutBoxes(scratch, out int totalCount);
            if (totalCount > scratch.Length)
            {
                scratch = new WebGpuLabeledLayoutBox[totalCount];
                count = s_gpuHost.CopyLabeledLayoutBoxes(scratch, out _);
            }

            for (int i = 0; i < count; i++)
            {
                WebGpuLabeledLayoutBox box = scratch[i];
                writer.WriteStartObject();
                writer.WriteString("label", box.Label);
                writer.WriteNumber("x", box.X);
                writer.WriteNumber("y", box.Y);
                writer.WriteNumber("width", box.Width);
                writer.WriteNumber("height", box.Height);
                writer.WriteEndObject();
            }
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.Flush();
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>Label of the focused WebGPU element, or an empty string.</summary>
    private static string FindWebGpuFocusLabel()
    {
        if (s_gpuHost is null)
        {
            return string.Empty;
        }

        InteractionSnapshot focus = s_gpuHost.InteractionSnapshot;
        ReadOnlySpan<ElementNode> nodes = s_gpuHost.Arena.ActiveNodes;
        for (int i = 0; focus.FocusedComponentId != 0 && i < nodes.Length; i++)
        {
            if (nodes[i].ComponentId == focus.FocusedComponentId &&
                nodes[i].StableKey == focus.FocusedStableKey &&
                s_gpuHost.Components.AccessibilityMetadata.TryGetNodeMetadata((uint)i, out NodeMetadataSnapshot meta))
            {
                return meta.Label ?? string.Empty;
            }
        }

        return string.Empty;
    }

    [JSExport]
    public static string GetHostStateJson()
    {
        string htmlState = s_htmlRoot is IParityScenarioComponent h ? h.GetParityStateSummary() : string.Empty;
        string gpuState = s_gpuRoot is IParityScenarioComponent g ? g.GetParityStateSummary() : string.Empty;
        var buffer = new ArrayBufferWriter<byte>(512);
        using var writer = new Utf8JsonWriter(buffer);
        writer.WriteStartObject();
        writer.WriteString("scenario", s_activeParityScenario ?? string.Empty);
        writer.WriteString("htmlState", htmlState);
        writer.WriteString("webGpuState", gpuState);
        writer.WriteBoolean("htmlNeedsFrame", s_htmlHost?.NeedsFrame ?? false);
        writer.WriteBoolean("webGpuNeedsFrame", s_gpuHost?.NeedsFrame ?? false);
        writer.WriteNumber("webGpuLayoutPassCount", s_gpuHost?.LayoutPassCount ?? 0);
        writer.WriteNumber("webGpuInstanceCount", s_gpuHost?.InstanceCount ?? 0);
        writer.WriteNumber("webGpuBackdropBlurCount", s_gpuHost?.GetM13Metrics().BackdropBlurCount ?? 0);
        writer.WriteNumber("htmlFrame", s_htmlHost?.Components.CurrentFrame ?? 0u);
        writer.WriteNumber("webGpuFrame", s_gpuHost?.Components.CurrentFrame ?? 0u);
        writer.WriteString("webGpuFocus", FindWebGpuFocusLabel());
        writer.WriteBoolean("lastSwitchNeededHtmlFrame", s_htmlNeededFrame);
        writer.WriteBoolean("lastSwitchNeededWebGpuFrame", s_gpuNeededFrame);
        writer.WriteString("webGpuSystem", s_gpuHost?.Appearance?.Current.EffectiveSystemId.ToString() ?? string.Empty);
        writer.WriteEndObject();
        writer.Flush();
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    [JSExport]
    public static string MeasureSteadyStateGcBytes()
    {
        MeasureSteadyStateCore(
            out long htmlBytes,
            out int htmlFrames,
            out long webGpuBytes,
            out int webGpuFrames);

        var buffer = new ArrayBufferWriter<byte>(256);
        using var writer = new Utf8JsonWriter(buffer);
        writer.WriteStartObject();
        writer.WriteNumber("htmlBytes", htmlBytes);
        writer.WriteNumber("htmlFrames", htmlFrames);
        writer.WriteNumber("webGpuBytes", webGpuBytes);
        writer.WriteNumber("webGpuFrames", webGpuFrames);
        writer.WriteEndObject();
        writer.Flush();
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void MeasureSteadyStateCore(
        out long htmlBytes,
        out int htmlFrames,
        out long webGpuBytes,
        out int webGpuFrames)
    {
        htmlBytes = -1;
        htmlFrames = 0;
        webGpuBytes = -1;
        webGpuFrames = 0;

        if (s_htmlHost is not null)
        {
            for (int i = 0; i < 2; i++)
            {
                s_htmlHost.Components.MarkComponentDirty(s_htmlRootId);
                _ = s_htmlHost.RenderFrame();
            }

            uint frameBefore = s_htmlHost.Components.CurrentFrame;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 5; i++)
            {
                s_htmlHost.Components.MarkComponentDirty(s_htmlRootId);
                if (s_htmlHost.NeedsFrame)
                {
                    _ = s_htmlHost.RenderFrame();
                }
            }

            long after = GC.GetAllocatedBytesForCurrentThread();
            htmlFrames = (int)(s_htmlHost.Components.CurrentFrame - frameBefore);
            htmlBytes = after - before;
        }

        if (s_gpuHost is not null && s_gpuReady)
        {
            for (int i = 0; i < 2; i++)
            {
                s_gpuHost.Components.MarkComponentDirty(s_gpuRootId);
                _ = s_gpuHost.RenderFrame();
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 5; i++)
            {
                s_gpuHost.Components.MarkComponentDirty(s_gpuRootId);
                if (s_gpuHost.RenderFrame())
                {
                    webGpuFrames++;
                }
            }

            long after = GC.GetAllocatedBytesForCurrentThread();
            webGpuBytes = after - before;
        }
    }

    private sealed class RoutePlaceholderView : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b;
        }
    }
}
