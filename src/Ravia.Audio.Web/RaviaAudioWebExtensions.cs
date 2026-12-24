using Ravia.Bridge;
using Ravia.Web;

namespace Ravia.Audio.Web;

/// <summary>
/// Public parameterless-constructible <see cref="IRaviaPlugin"/> entrypoint for the
/// <c>Ravia.Audio.Web</c> adapter (matching <c>ravia/ravia.plugin.json</c> <c>entryPoint</c>).
/// When <see cref="RaviaWebHost"/> is exposed via <see cref="IBridgeHostContext.TryGetHostExtension{TExtension}"/>,
/// wires Browser WASM demand-frame wakeups automatically; otherwise falls back cleanly to bridge-only registration.
/// </summary>
public sealed class WebAudioPlugin : IRaviaPlugin
{
    private readonly WebAudioOptions? _options;
    private readonly IWebAudioInterop? _interop;
    private readonly Action? _onAfterEvent;

    /// <summary>Initializes a new <see cref="WebAudioPlugin"/> instance with default options.</summary>
    public WebAudioPlugin()
        : this(options: null, interop: null, onAfterEvent: null)
    {
    }

    /// <summary>Initializes a new <see cref="WebAudioPlugin"/> instance with optional overrides.</summary>
    public WebAudioPlugin(
        WebAudioOptions? options,
        IWebAudioInterop? interop = null,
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
            Action wakeup = RaviaAudioWebExtensions.BuildDemandFrameWakeup(webHost, _onAfterEvent);
            _ = context.Bridge.UseWebAudio(_options, _interop, wakeup);
            return;
        }

        _ = context.Bridge.UseWebAudio(_options, _interop, _onAfterEvent);
    }
}

/// <summary>
/// Opt-in registration extensions for <c>Ravia.Audio.Web</c>. Calling <see cref="UseWebAudio(RaviaBridgeServices, WebAudioOptions?, IWebAudioInterop?, Action?)"/>
/// on non-browser platforms without an explicit test <see cref="IWebAudioInterop"/> is a safe no-op that never emits <c>CA1416</c>.
/// </summary>
public static class RaviaAudioWebExtensions
{
    /// <summary>Registers <see cref="BrowserAudioService"/> on <paramref name="services"/>.</summary>
    public static RaviaBridgeServices UseWebAudio(
        this RaviaBridgeServices services,
        WebAudioOptions? options = null,
        IWebAudioInterop? interop = null,
        Action? onAfterEvent = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        bool ownsInterop = false;
        IWebAudioInterop? resolved = interop;
        if (resolved is null)
        {
            if (!OperatingSystem.IsBrowser())
            {
                return services;
            }

            resolved = new BrowserWebAudioInterop();
            ownsInterop = true;
        }

        IPermissions? permissions = services.TryGetService<IPermissions>(out IPermissions? p) ? p : null;
        IBridgeHostContext? hostContext = services.TryGetService<IBridgeHostContext>(out IBridgeHostContext? hc) ? hc : null;

        var service = new BrowserAudioService(resolved, options, permissions, hostContext, ownsInterop);
        if (onAfterEvent is not null)
        {
            service.SetAfterEventCallback(onAfterEvent);
        }

        services.RegisterOrUpdateDefault<IAudioService>(service, ownsLifetime: true);
        services.RegisterOrUpdateDefault(new WebAudioWakeupHolder(service), ownsLifetime: false);
        return services;
    }

    /// <summary>Registers <see cref="BrowserAudioService"/> via a <see cref="RaviaAppBuilder"/> plugin.</summary>
    public static RaviaAppBuilder UseWebAudio(
        this RaviaAppBuilder builder,
        WebAudioOptions? options = null,
        IWebAudioInterop? interop = null,
        Action? onAfterEvent = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UsePlugin(new WebAudioPlugin(options, interop, onAfterEvent));
    }

    /// <summary>
    /// Attaches or replaces the demand-frame wakeup callback on an already-registered <see cref="BrowserAudioService"/>
    /// (for example <c>() =&gt; { if (host.NeedsFrame) backend.RequestDemandFrame(); }</c>).
    /// </summary>
    public static RaviaBridgeServices SetWebAudioAfterEventCallback(this RaviaBridgeServices services, Action? onAfterEvent)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.TryGetService<WebAudioWakeupHolder>(out WebAudioWakeupHolder? holder))
        {
            holder.Service.SetAfterEventCallback(onAfterEvent);
        }

        return services;
    }

    internal static Action BuildDemandFrameWakeup(RaviaWebHost host, Action? userCallback) =>
        () =>
        {
            userCallback?.Invoke();
            if (host.NeedsFrame && OperatingSystem.IsBrowser() && host.Backend is BrowserWebDomBackend browserBackend)
            {
                browserBackend.RequestDemandFrame();
            }
        };

    private sealed class WebAudioWakeupHolder(BrowserAudioService service)
    {
        public BrowserAudioService Service { get; } = service;
    }
}
