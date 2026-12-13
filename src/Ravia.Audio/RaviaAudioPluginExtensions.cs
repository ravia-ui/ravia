using Ravia.Bridge;

namespace Ravia.Audio;

/// <summary>
/// Fluent, NativeAOT-trim-safe registration of <see cref="IAudioService"/>. Platform heads layer <c>UseAppleAudio()</c> /
/// <c>UseAndroidAudio()</c> on top. Nothing in Ravia references this package, so it trims to 0 B when unused.
/// </summary>
public static class RaviaAudioPluginExtensions
{
    /// <summary>Registers <c>Ravia.Audio</c> with an optional default service (defaults to <see cref="UnsupportedAudioService"/>).</summary>
    public static RaviaAppBuilder UseAudio(this RaviaAppBuilder builder, IAudioService? defaultService = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UsePlugin(new RaviaAudioPlugin(defaultService ?? UnsupportedAudioService.Instance));
    }

    /// <summary>Resolves the registered <see cref="IAudioService"/>, or <see cref="UnsupportedAudioService.Instance"/>.</summary>
    public static IAudioService GetAudio(this IRaviaBridge bridge)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        return bridge.TryGetService<IAudioService>(out IAudioService? service) ? service : UnsupportedAudioService.Instance;
    }

    private sealed class RaviaAudioPlugin(IAudioService service) : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context) =>
            context.Bridge.RegisterOrUpdateDefault<IAudioService>(service, ownsLifetime: false);
    }
}
