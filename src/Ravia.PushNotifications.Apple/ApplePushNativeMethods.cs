using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Ravia.PushNotifications.Apple;

/// <summary>
/// Source-generated <c>[LibraryImport]</c> P/Invoke declarations and <see cref="NativeLibrary.SetDllImportResolver"/>
/// probe order for <c>RaviaPushNotificationsApple.framework</c> (Swift <c>@_cdecl</c> APNs &amp;
/// <c>UNUserNotificationCenter</c> bridge; blittable signatures only).
/// </summary>
public static partial class ApplePushNativeMethods
{
    /// <summary>Logical native library name resolved via <see cref="NativeLibrary.SetDllImportResolver"/>.</summary>
    public const string LibraryName = "RaviaPushNotificationsApple";

    /// <summary>Every <c>@_cdecl</c> entry point imported from <c>RaviaPushNotificationsApple</c> (verified 1:1 against Swift sources).</summary>
    public static readonly string[] EntryPoints =
    [
        "ravia_push_apple_has_bundle_id",
        "ravia_push_apple_create",
        "ravia_push_apple_destroy",
        "ravia_push_apple_set_foreground_presentation",
        "ravia_push_apple_get_permission_status",
        "ravia_push_apple_request_authorization",
        "ravia_push_apple_register_remote",
        "ravia_push_apple_unregister_remote",
    ];

    private static int s_resolverRegistered;

    /// <summary>Registers the custom <c>.framework</c>/<c>.dylib</c> resolver once for this assembly.</summary>
    public static void EnsureResolverRegistered()
    {
        if (Interlocked.Exchange(ref s_resolverRegistered, 1) == 0)
        {
            NativeLibrary.SetDllImportResolver(typeof(ApplePushNativeMethods).Assembly, ResolveNativeLibrary);
        }
    }

    /// <summary>Returns the ordered candidate probe paths used by the resolver.</summary>
    public static string[] GetProbeCandidates(string baseDirectory)
    {
        string baseDir = string.IsNullOrEmpty(baseDirectory) ? AppContext.BaseDirectory : baseDirectory;
        return
        [
            $"@rpath/{LibraryName}.framework/{LibraryName}",
            Path.Combine(baseDir, $"{LibraryName}.framework", LibraryName),
            Path.Combine(baseDir, $"lib{LibraryName}.dylib"),
            $"lib{LibraryName}.dylib",
        ];
    }

    /// <summary>Maps a native <c>PushPermissionCode</c> integer to <see cref="PushPermissionStatus"/>.</summary>
    public static PushPermissionStatus MapPermissionStatus(int code) => code switch
    {
        0 => PushPermissionStatus.NotDetermined,
        1 => PushPermissionStatus.Authorized,
        2 => PushPermissionStatus.Provisional,
        3 => PushPermissionStatus.Denied,
        _ => PushPermissionStatus.Unavailable,
    };

    /// <summary>Returns <c>true</c> when <c>RaviaPushNotificationsApple.framework</c> can be loaded on this Apple host.</summary>
    [ExcludeFromCodeCoverage]
    public static bool IsNativeLibraryAvailable()
    {
        if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsIOS())
        {
            return false;
        }

        string[] candidates = GetProbeCandidates(AppContext.BaseDirectory);
        for (int i = 0; i < candidates.Length; i++)
        {
            if (NativeLibrary.TryLoad(candidates[i], out nint handle))
            {
                NativeLibrary.Free(handle);
                return true;
            }
        }

        return false;
    }

    [ExcludeFromCodeCoverage]
    private static nint ResolveNativeLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!string.Equals(libraryName, LibraryName, StringComparison.Ordinal))
        {
            return 0;
        }

        string[] candidates = GetProbeCandidates(AppContext.BaseDirectory);
        for (int i = 0; i < candidates.Length; i++)
        {
            if (NativeLibrary.TryLoad(candidates[i], assembly, searchPath, out nint handle))
            {
                return handle;
            }
        }

        return 0;
    }

    [LibraryImport(LibraryName, EntryPoint = "ravia_push_apple_has_bundle_id")]
    internal static partial int HasBundleId();

    [LibraryImport(LibraryName, EntryPoint = "ravia_push_apple_create")]
    internal static partial ulong Create(
        int foregroundPresentationMask,
        nint foregroundCb,
        nint tapCb,
        long serviceId);

    [LibraryImport(LibraryName, EntryPoint = "ravia_push_apple_destroy")]
    internal static partial void Destroy(ulong handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_push_apple_set_foreground_presentation")]
    internal static partial void SetForegroundPresentation(ulong handle, int presentationMask);

    [LibraryImport(LibraryName, EntryPoint = "ravia_push_apple_get_permission_status")]
    internal static partial int GetPermissionStatus(ulong handle, long requestId, nint cb, long serviceId);

    [LibraryImport(LibraryName, EntryPoint = "ravia_push_apple_request_authorization")]
    internal static partial int RequestAuthorization(ulong handle, long requestId, int optionsMask, nint cb, long serviceId);

    [LibraryImport(LibraryName, EntryPoint = "ravia_push_apple_register_remote")]
    internal static partial int RegisterRemote(ulong handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_push_apple_unregister_remote")]
    internal static partial int UnregisterRemote(ulong handle);
}
