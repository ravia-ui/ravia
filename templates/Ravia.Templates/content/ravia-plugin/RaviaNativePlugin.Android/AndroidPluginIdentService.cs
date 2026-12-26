using System.Diagnostics.CodeAnalysis;
using Ravia;
using Ravia.Host.Android;

namespace RaviaNativePlugin.Android;

[RaviaNativeModule(Name = "PluginIdent", AndroidClass = "dev/raviaui/plugin/PluginIdentFacade", Target = NativeModuleTarget.Android)]
internal sealed partial class PluginIdentAndroidNativeModule
{
    [RaviaNativeMethod]
    internal partial int Ping(int seed);
}

/// <summary>
/// Android federated adapter calling a Kotlin <c>@JvmStatic</c> <c>.aar</c> facade via Roslyn-generated
/// <c>[RaviaNativeModule]</c> JNI interop wired to bare-Activity <see cref="IAndroidHostHooks"/>
/// with zero hand-written JNI or <see langword="unsafe"/> code.
/// </summary>
[ExcludeFromCodeCoverage]
public sealed class AndroidPluginIdentService : IPluginIdentService
{
    private readonly PluginIdentAndroidNativeModule _native = new();
    private readonly IAndroidHostHooks? _hostHooks;

    /// <summary>Creates an <see cref="AndroidPluginIdentService"/> attached to optional <paramref name="hostHooks"/>.</summary>
    public AndroidPluginIdentService(IAndroidHostHooks? hostHooks = null)
    {
        _hostHooks = hostHooks;
    }

    /// <inheritdoc />
    public bool IsSupported => _hostHooks?.CurrentActivity is not null;

    /// <inheritdoc />
    public ValueTask<int> PingAsync(int seed, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(_native.Ping(seed));
    }
}

/// <summary>
/// Public parameterless <see cref="IRaviaPlugin"/> entrypoint for CNG static registration on Android.
/// </summary>
[ExcludeFromCodeCoverage]
public sealed class AndroidPluginIdentPlugin : IRaviaPlugin
{
    /// <summary>Creates an <see cref="AndroidPluginIdentPlugin"/>.</summary>
    public AndroidPluginIdentPlugin()
    {
    }

    /// <inheritdoc />
    public void Register(RaviaPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _ = context.HostContext.TryGetHostExtension<IAndroidHostHooks>(out IAndroidHostHooks? hooks);
        context.Bridge.RegisterOrUpdateDefault<IPluginIdentService>(
            new AndroidPluginIdentService(hooks),
            ownsLifetime: false);
//#if (includeNativeView)
        // TODO: Register a real Android View NativeViewAdapter<PluginIdentPreviewProps> for PluginIdentPreview.ViewKey:
        // context.Bridge.RegisterNativeView<PluginIdentPreviewProps>(
        //     PluginIdentPreview.ViewKey,
        //     static () => new AndroidPluginIdentPreviewAdapter());
//#endif
    }
}

/// <summary>Trim-safe <see cref="RaviaAppBuilder"/> extension registering <see cref="AndroidPluginIdentService"/>.</summary>
public static class AndroidPluginIdentExtensions
{
    /// <summary>Registers the Android Kotlin <c>.aar</c> adapter wired to <see cref="IAndroidHostHooks"/>.</summary>
    public static RaviaAppBuilder UseAndroidPluginIdent(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UsePlugin(new AndroidPluginIdentPlugin());
    }
}
