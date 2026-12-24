using Ravia.Bridge;
using Ravia.Web;

namespace Ravia.Camera.Web;

/// <summary>
/// Public parameterless-constructible <see cref="IRaviaPlugin"/> entrypoint for the
/// <c>Ravia.Camera.Web</c> adapter (matching <c>ravia/ravia.plugin.json</c> <c>entryPoint</c>).
/// When <see cref="RaviaWebHost"/> is exposed via <see cref="IBridgeHostContext.TryGetHostExtension{TExtension}"/>,
/// registers both <see cref="BrowserCameraService"/> (with demand-frame wakeups) and the
/// <see cref="CameraView"/> DOM adapter; otherwise falls back cleanly to bridge-only registration.
/// </summary>
public sealed class WebCameraPlugin : IRaviaPlugin
{
    private readonly WebCameraOptions? _options;
    private readonly IWebCameraInterop? _interop;
    private readonly Action? _onAfterEvent;

    /// <summary>Initializes a new <see cref="WebCameraPlugin"/> instance with default options.</summary>
    public WebCameraPlugin()
        : this(options: null, interop: null, onAfterEvent: null)
    {
    }

    /// <summary>Initializes a new <see cref="WebCameraPlugin"/> instance with optional overrides.</summary>
    public WebCameraPlugin(
        WebCameraOptions? options,
        IWebCameraInterop? interop = null,
        Action? onAfterEvent = null)
    {
        _options = options;
        _interop = interop;
        _onAfterEvent = onAfterEvent;
    }

    /// <inheritdoc />
    public void Register(RaviaPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.HostContext.TryGetHostExtension<RaviaWebHost>(out RaviaWebHost? webHost))
        {
            _ = webHost.UseWebCamera(context.Bridge, _options, _interop, _onAfterEvent);
            return;
        }

        _ = context.Bridge.UseWebCamera(_options, _interop, _onAfterEvent);
    }
}

/// <summary>
/// Opt-in registration extensions for <c>Ravia.Camera.Web</c>. Calling <see cref="UseWebCamera(RaviaWebHost, RaviaBridgeServices?, WebCameraOptions?, IWebCameraInterop?, Action?)"/>
/// auto-registers <see cref="BrowserCameraService"/> on <c>host.Components.Bridge</c> (when <c>services</c> is omitted)
/// and wires <see cref="CameraView"/> DOM rendering plus Browser WASM demand-frame wakeups.
/// </summary>
public static class RaviaCameraWebExtensions
{
    /// <summary>Registers <see cref="BrowserCameraService"/> and <see cref="IWebCameraBlobStore"/> on <paramref name="services"/>.</summary>
    public static RaviaBridgeServices UseWebCamera(
        this RaviaBridgeServices services,
        WebCameraOptions? options = null,
        IWebCameraInterop? interop = null,
        Action? onAfterEvent = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        bool ownsInterop = false;
        IWebCameraInterop? resolved = interop;
        if (resolved is null)
        {
            if (!OperatingSystem.IsBrowser())
            {
                return services;
            }

            resolved = new BrowserWebCameraInterop();
            ownsInterop = true;
        }

        var service = new BrowserCameraService(resolved, options, ownsInterop);
        if (onAfterEvent is not null)
        {
            service.SetAfterEventCallback(onAfterEvent);
        }

        services.RegisterOrUpdateDefault<ICameraService>(service, ownsLifetime: true);
        services.RegisterOrUpdateDefault<IWebCameraBlobStore>(service.BlobStore, ownsLifetime: false);
        services.RegisterOrUpdateDefault(new WebCameraWakeupHolder(service), ownsLifetime: false);
        return services;
    }

    /// <summary>
    /// Registers the <see cref="CameraView"/> DOM adapter on <paramref name="host"/>, auto-registers
    /// <see cref="BrowserCameraService"/> on <paramref name="services"/> (or <c>host.Components.Bridge</c> when omitted),
    /// and wires Browser WASM demand-frame wakeups.
    /// </summary>
    public static RaviaWebHost UseWebCamera(
        this RaviaWebHost host,
        RaviaBridgeServices? services = null,
        WebCameraOptions? options = null,
        IWebCameraInterop? interop = null,
        Action? onAfterEvent = null)
    {
        ArgumentNullException.ThrowIfNull(host);

        RaviaBridgeServices? targetServices = services ?? host.Components.Bridge as RaviaBridgeServices;
        Action wakeup = BuildDemandFrameWakeup(host, onAfterEvent);

        if (targetServices is not null)
        {
            if (options is null &&
                interop is null &&
                targetServices.TryGetService<ICameraService>(out ICameraService? existing) &&
                existing is BrowserCameraService existingBrowserCam)
            {
                existingBrowserCam.SetAfterEventCallback(wakeup);
            }
            else
            {
                _ = targetServices.UseWebCamera(options, interop, wakeup);
            }
        }

        var registry = new WebCameraAdapterRegistry(host);
        host.RegisterAdapter<CameraView>(registry.RenderCameraView);
        return host;
    }

    /// <summary>Registers <see cref="BrowserCameraService"/> via a <see cref="RaviaAppBuilder"/> plugin.</summary>
    public static RaviaAppBuilder UseWebCamera(
        this RaviaAppBuilder builder,
        WebCameraOptions? options = null,
        IWebCameraInterop? interop = null,
        Action? onAfterEvent = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UsePlugin(new WebCameraPlugin(options, interop, onAfterEvent));
    }

    /// <summary>Attaches or replaces the demand-frame wakeup callback on an already-registered <see cref="BrowserCameraService"/>.</summary>
    public static RaviaBridgeServices SetWebCameraAfterEventCallback(this RaviaBridgeServices services, Action? onAfterEvent)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.TryGetService<WebCameraWakeupHolder>(out WebCameraWakeupHolder? holder))
        {
            holder.Service.SetAfterEventCallback(onAfterEvent);
        }

        return services;
    }

    private static Action BuildDemandFrameWakeup(RaviaWebHost host, Action? userCallback) =>
        () =>
        {
            userCallback?.Invoke();
            if (host.NeedsFrame && OperatingSystem.IsBrowser() && host.Backend is BrowserWebDomBackend browserBackend)
            {
                browserBackend.RequestDemandFrame();
            }
        };

    private sealed class WebCameraWakeupHolder(BrowserCameraService service)
    {
        public BrowserCameraService Service { get; } = service;
    }
}
