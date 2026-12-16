using Ravia.Bridge;

namespace Ravia.Audio.Web;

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
        return builder.UsePlugin(new RaviaWebAudioPlugin(options, interop, onAfterEvent));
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

    private sealed class WebAudioWakeupHolder(BrowserAudioService service)
    {
        public BrowserAudioService Service { get; } = service;
    }

    private sealed class RaviaWebAudioPlugin(
        WebAudioOptions? options,
        IWebAudioInterop? interop,
        Action? onAfterEvent) : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context) =>
            context.Bridge.UseWebAudio(options, interop, onAfterEvent);
    }
}
