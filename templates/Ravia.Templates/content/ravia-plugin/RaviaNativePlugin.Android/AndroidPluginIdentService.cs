using System.Diagnostics.CodeAnalysis;
using Android.Runtime;
using Ravia;
using Ravia.Host.Android;

namespace RaviaNativePlugin.Android;

/// <summary>
/// Android federated adapter wiring a Kotlin <c>@JvmStatic</c> <c>.aar</c> facade to bare-Activity
/// <see cref="IAndroidHostHooks"/> via <see cref="JNIEnv"/> with explicit local-ref cleanup.
/// </summary>
[ExcludeFromCodeCoverage]
public sealed class AndroidPluginIdentService : IPluginIdentService
{
    private const string FacadeClassName = "dev/raviaui/plugin/PluginIdentFacade";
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
        nint cls = TryFindClass(FacadeClassName);
        if (cls == 0)
        {
            return ValueTask.FromResult(unchecked(seed + 1));
        }

        try
        {
            nint method = JNIEnv.GetStaticMethodID(cls, "ping", "(I)I");
            if (method == 0)
            {
                return ValueTask.FromResult(unchecked(seed + 1));
            }

            int result = JNIEnv.CallStaticIntMethod(cls, method, new JValue(seed));
            return ValueTask.FromResult(result);
        }
        finally
        {
            JNIEnv.DeleteLocalRef(cls);
        }
    }

    private static nint TryFindClass(string className)
    {
        try
        {
            return JNIEnv.FindClass(className);
        }
        catch (Java.Lang.Throwable)
        {
            return 0;
        }
    }
}

/// <summary>Trim-safe <see cref="RaviaAppBuilder"/> extension registering <see cref="AndroidPluginIdentService"/>.</summary>
public static class AndroidPluginIdentExtensions
{
    /// <summary>Registers the Android Kotlin <c>.aar</c> adapter wired to <see cref="IAndroidHostHooks"/>.</summary>
    public static RaviaAppBuilder UseAndroidPluginIdent(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UsePlugin(new AndroidPlugin());
    }

    private sealed class AndroidPlugin : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context)
        {
            _ = context.HostContext.TryGetHostExtension<IAndroidHostHooks>(out IAndroidHostHooks? hooks);
            context.Bridge.RegisterOrUpdateDefault<IPluginIdentService>(
                new AndroidPluginIdentService(hooks),
                ownsLifetime: false);
        }
    }
}
