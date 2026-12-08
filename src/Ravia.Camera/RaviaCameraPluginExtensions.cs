namespace Ravia.Camera;

/// <summary>
/// Fluent, NativeAOT-trim-safe <see cref="RaviaAppBuilder"/> extensions registering
/// <see cref="ICameraService"/> without coupling <c>Ravia.Camera</c> to <c>Ravia.Host</c>.
/// </summary>
public static class RaviaCameraPluginExtensions
{
    /// <summary>
    /// Registers <c>Ravia.Camera</c> on <paramref name="builder"/> with an optional default
    /// <see cref="ICameraService"/> (defaults to <see cref="UnsupportedCameraService.Instance"/>;
    /// platform hosts layer <c>UseAppleCamera()</c> / <c>UseAndroidCamera()</c>).
    /// Unused when uncalled (trims to 0 B under <c>PublishAot=true</c>).
    /// </summary>
    public static RaviaAppBuilder UseCamera(
        this RaviaAppBuilder builder,
        ICameraService? defaultService = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UsePlugin(new RaviaCameraPlugin(defaultService ?? UnsupportedCameraService.Instance));
    }

    private sealed class RaviaCameraPlugin(ICameraService service) : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context) =>
            context.Bridge.RegisterOrUpdateDefault<ICameraService>(service, ownsLifetime: false);
    }
}
