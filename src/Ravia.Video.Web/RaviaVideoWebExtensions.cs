using Ravia.Bridge;
using Ravia.Web;

namespace Ravia.Video.Web;

/// <summary>
/// Trim-safe opt-in registration extensions for <c>Ravia.Video.Web</c>.
/// Unused when uncalled (<c>0 B</c> WASM/NativeAOT overhead).
/// </summary>
public static class RaviaVideoWebExtensions
{
    /// <summary>
    /// Registers the production browser HTML5 <c>&lt;video&gt;</c> / HLS / Picture-in-Picture /
    /// <c>MediaSession</c> adapter for <see cref="Ravia.Video.Video"/> on <paramref name="host"/>,
    /// wiring demand-frame wakeups automatically on Browser WASM.
    /// </summary>
    public static RaviaWebHost UseWebVideo(
        this RaviaWebHost host,
        WebVideoOptions? options = null,
        IWebVideoInterop? interop = null,
        Action? onAfterEvent = null,
        RaviaBridgeServices? services = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        RaviaBridgeServices? bridgeServices = services ?? host.Components.Bridge as RaviaBridgeServices;
        IWebVideoInterop? existing = null;
        if (interop is null && bridgeServices is not null)
        {
            _ = bridgeServices.TryGetService<IWebVideoInterop>(out existing);
        }

        bool createdNew = false;
        IWebVideoInterop? resolved = interop ?? existing;
        if (resolved is null)
        {
            resolved = ResolveBrowserInterop();
            createdNew = resolved is not null;
        }

        if (resolved is null)
        {
            return host;
        }

        resolved.SetAfterEventCallback(() =>
        {
            if (OperatingSystem.IsBrowser() && host.NeedsFrame && host.Backend is BrowserWebDomBackend dom)
            {
                dom.RequestDemandFrame();
            }

            onAfterEvent?.Invoke();
        });

        var registry = new WebVideoAdapterRegistry(host, resolved, options ?? WebVideoOptions.Default);
        host.RegisterAdapter<Ravia.Video.Video>(registry.RenderVideo);

        if (bridgeServices is not null)
        {
            if (existing is null || !ReferenceEquals(existing, resolved))
            {
                bridgeServices.RegisterOrUpdateDefault<IWebVideoInterop>(resolved, ownsLifetime: interop is null && createdNew);
            }

            bridgeServices.RegisterOrUpdateDefault<IWebVideoControllerService>(registry, ownsLifetime: true);
        }

        return host;
    }

    /// <summary>
    /// Registers <see cref="IWebVideoInterop"/> and <see cref="WebVideoOptions"/> defaults into
    /// <paramref name="services"/> without crashing on non-browser platforms (<c>CA1416</c>-clean).
    /// </summary>
    public static RaviaBridgeServices UseWebVideo(
        this RaviaBridgeServices services,
        WebVideoOptions? options = null,
        IWebVideoInterop? interop = null,
        Action? onAfterEvent = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        IWebVideoInterop? resolved = ResolveInterop(interop);
        if (resolved is null)
        {
            return services;
        }

        if (onAfterEvent is not null)
        {
            resolved.SetAfterEventCallback(onAfterEvent);
        }

        services.RegisterOrUpdateDefault(options ?? WebVideoOptions.Default, ownsLifetime: false);
        services.RegisterOrUpdateDefault<IWebVideoInterop>(resolved, ownsLifetime: interop is null);
        return services;
    }

    private static IWebVideoInterop? ResolveInterop(IWebVideoInterop? explicitInterop) =>
        explicitInterop ?? ResolveBrowserInterop();

    private static IWebVideoInterop? ResolveBrowserInterop() =>
        OperatingSystem.IsBrowser() ? new BrowserWebVideoInterop() : null;

    /// <summary>
    /// Registers <see cref="WebVideoPlugin"/> on <paramref name="builder"/> so Browser WASM hosts
    /// wire HTML5 <c>&lt;video&gt;</c> DOM adapters automatically when <see cref="RaviaWebHost"/> is attached.
    /// </summary>
    public static RaviaAppBuilder UseWebVideo(
        this RaviaAppBuilder builder,
        WebVideoOptions? options = null,
        IWebVideoInterop? interop = null,
        Action? onAfterEvent = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UsePlugin(new WebVideoPlugin(options, interop, onAfterEvent));
    }
}

/// <summary>
/// Public parameterless <see cref="IRaviaPlugin"/> entrypoint registering <c>Ravia.Video.Web</c>
/// onto <see cref="RaviaWebHost"/> (when exposed via <see cref="IBridgeHostContext.TryGetHostExtension{TExtension}"/>)
/// with a bridge-only fallback when no <see cref="RaviaWebHost"/> is attached.
/// </summary>
public sealed class WebVideoPlugin : IRaviaPlugin
{
    private readonly WebVideoOptions? _options;
    private readonly IWebVideoInterop? _interop;
    private readonly Action? _onAfterEvent;

    /// <summary>Creates a <see cref="WebVideoPlugin"/> with default browser video options.</summary>
    public WebVideoPlugin()
        : this(options: null, interop: null, onAfterEvent: null)
    {
    }

    /// <summary>Creates a <see cref="WebVideoPlugin"/> with optional configuration, test interop, and callback.</summary>
    public WebVideoPlugin(
        WebVideoOptions? options,
        IWebVideoInterop? interop = null,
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
            _ = webHost.UseWebVideo(_options, _interop, _onAfterEvent, context.Bridge);
            return;
        }

        _ = context.Bridge.UseWebVideo(_options, _interop, _onAfterEvent);
    }
}
