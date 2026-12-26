using Ravia;

namespace RaviaNativePlugin.Apple;

[RaviaNativeModule(Name = "PluginIdent", AppleLibrary = "PluginIdentApple", Target = NativeModuleTarget.Apple)]
internal sealed partial class PluginIdentAppleNativeModule
{
    [RaviaNativeMethod]
    internal partial int Ping(int seed);
}

/// <summary>
/// Apple (macOS &amp; iOS) federated native adapter calling a Swift 6 <c>@_cdecl</c> dynamic
/// <c>.framework</c> via Roslyn-generated <c>[RaviaNativeModule]</c> interop with zero hand-written
/// <see langword="unsafe"/> code.
/// </summary>
public sealed class ApplePluginIdentService : IPluginIdentService
{
    private readonly PluginIdentAppleNativeModule _native = new();

    /// <inheritdoc />
    public bool IsSupported => OperatingSystem.IsMacOS() || OperatingSystem.IsIOS();

    /// <inheritdoc />
    public ValueTask<int> PingAsync(int seed, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(_native.Ping(seed));
    }
}

/// <summary>
/// Public parameterless <see cref="IRaviaPlugin"/> entrypoint for CNG static registration on macOS and iOS.
/// </summary>
public sealed class ApplePluginIdentPlugin : IRaviaPlugin
{
    /// <summary>Creates an <see cref="ApplePluginIdentPlugin"/>.</summary>
    public ApplePluginIdentPlugin()
    {
    }

    /// <inheritdoc />
    public void Register(RaviaPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Bridge.RegisterOrUpdateDefault<IPluginIdentService>(
            new ApplePluginIdentService(),
            ownsLifetime: false);
//#if (includeNativeView)
        // TODO: Register a real Apple NSView/UIView NativeViewAdapter<PluginIdentPreviewProps> for PluginIdentPreview.ViewKey:
        // context.Bridge.RegisterNativeView<PluginIdentPreviewProps>(
        //     PluginIdentPreview.ViewKey,
        //     static () => new ApplePluginIdentPreviewAdapter());
//#endif
    }
}

/// <summary>Trim-safe <see cref="RaviaAppBuilder"/> extension registering <see cref="ApplePluginIdentService"/>.</summary>
public static class ApplePluginIdentExtensions
{
    /// <summary>Registers the Apple Swift <c>.xcframework</c> adapter on <paramref name="builder"/>.</summary>
    public static RaviaAppBuilder UseApplePluginIdent(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UsePlugin(new ApplePluginIdentPlugin());
    }
}
