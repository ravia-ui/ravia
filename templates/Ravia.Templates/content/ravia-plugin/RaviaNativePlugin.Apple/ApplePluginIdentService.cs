using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia;

namespace RaviaNativePlugin.Apple;

/// <summary>
/// Apple (macOS &amp; iOS) federated native adapter calling a Swift <c>@_cdecl</c> dynamic
/// <c>.framework</c> via <see cref="LibraryImportAttribute"/> and zero-GC
/// <see cref="UnmanagedCallersOnlyAttribute"/> callbacks.
/// </summary>
public sealed unsafe partial class ApplePluginIdentService : IPluginIdentService
{
    private const string NativeLibName = "PluginIdentApple";
    private static int s_resolverRegistered;

    /// <summary>Registers the custom <see cref="NativeLibrary"/> resolver for <c>PluginIdentApple.framework</c>.</summary>
    public ApplePluginIdentService()
    {
        EnsureResolverRegistered();
    }

    /// <inheritdoc />
    public bool IsSupported => OperatingSystem.IsMacOS() || OperatingSystem.IsIOS();

    /// <inheritdoc />
    public ValueTask<int> PingAsync(int seed, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        int result = seed;
        nint cb = (nint)(delegate* unmanaged[Cdecl]<nint, int, void>)&OnNativePingResult;
        NativePing(seed, cb, (nint)(&result));
        return ValueTask.FromResult(result);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnNativePingResult(nint userData, int value)
    {
        if (userData != 0)
        {
            *(int*)userData = value;
        }
    }

    [LibraryImport(NativeLibName, EntryPoint = "ravia_native_plugin_ping")]
    private static partial void NativePing(int seed, nint callback, nint userData);

    private static void EnsureResolverRegistered()
    {
        if (Interlocked.Exchange(ref s_resolverRegistered, 1) == 0)
        {
            NativeLibrary.SetDllImportResolver(typeof(ApplePluginIdentService).Assembly, ResolveNativeLibrary);
        }
    }

    private static nint ResolveNativeLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!string.Equals(libraryName, NativeLibName, StringComparison.Ordinal))
        {
            return 0;
        }

        string baseDir = AppContext.BaseDirectory;
        string[] candidates =
        [
            $"@rpath/{NativeLibName}.framework/{NativeLibName}",
            Path.Combine(baseDir, $"{NativeLibName}.framework", NativeLibName),
            Path.Combine(baseDir, $"lib{NativeLibName}.dylib"),
            $"lib{NativeLibName}.dylib",
        ];

        for (int i = 0; i < candidates.Length; i++)
        {
            if (NativeLibrary.TryLoad(candidates[i], assembly, searchPath, out nint handle))
            {
                return handle;
            }
        }

        return 0;
    }
}

/// <summary>Trim-safe <see cref="RaviaAppBuilder"/> extension registering <see cref="ApplePluginIdentService"/>.</summary>
public static class ApplePluginIdentExtensions
{
    /// <summary>Registers the Apple Swift <c>.xcframework</c> adapter on <paramref name="builder"/>.</summary>
    public static RaviaAppBuilder UseApplePluginIdent(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UsePlugin(new ApplePlugin());
    }

    private sealed class ApplePlugin : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context) =>
            context.Bridge.RegisterOrUpdateDefault<IPluginIdentService>(
                new ApplePluginIdentService(),
                ownsLifetime: false);
    }
}
