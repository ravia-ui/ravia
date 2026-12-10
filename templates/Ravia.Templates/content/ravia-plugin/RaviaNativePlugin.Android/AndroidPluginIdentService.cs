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
        global::Java.Interop.JniObjectReference cls = TryFindClass(FacadeClassName);
        if (!cls.IsValid)
        {
            return ValueTask.FromResult(unchecked(seed + 1));
        }

        try
        {
            nint method = JNIEnv.GetStaticMethodID(cls.Handle, "ping", "(I)I");
            if (method == 0)
            {
                return ValueTask.FromResult(unchecked(seed + 1));
            }

            int result = JNIEnv.CallStaticIntMethod(cls.Handle, method, new JValue(seed));
            return ValueTask.FromResult(result);
        }
        finally
        {
            global::Java.Interop.JniObjectReference.Dispose(ref cls);
        }
    }

    private static global::Java.Interop.JniObjectReference TryFindClass(string className)
    {
        try
        {
            return global::Java.Interop.JniEnvironment.Types.FindClass(className);
        }
        catch (Java.Lang.Throwable)
        {
            return default;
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
