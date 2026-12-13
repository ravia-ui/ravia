using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Ravia.WebView.Apple;

/// <summary>
/// P/Invoke declarations and the <see cref="NativeLibrary.SetDllImportResolver"/> probe order for
/// <c>RaviaWebViewApple.framework</c> (Swift <c>@_cdecl</c> exports; blittable signatures only).
/// </summary>
public static partial class AppleWebViewNativeMethods
{
    /// <summary>Logical native library name resolved via <see cref="NativeLibrary.SetDllImportResolver"/>.</summary>
    public const string LibraryName = "RaviaWebViewApple";

    /// <summary>Every <c>@_cdecl</c> entry point the C# side binds (kept in sync with the Swift sources by tests).</summary>
    public static readonly string[] EntryPoints =
    [
        "ravia_webview_apple_create",
        "ravia_webview_apple_get_view",
        "ravia_webview_apple_navigate",
        "ravia_webview_apple_load_html",
        "ravia_webview_apple_go_back",
        "ravia_webview_apple_go_forward",
        "ravia_webview_apple_reload",
        "ravia_webview_apple_stop",
        "ravia_webview_apple_evaluate",
        "ravia_webview_apple_post_message",
        "ravia_webview_apple_respond_asset",
        "ravia_webview_apple_take_snapshot",
        "ravia_webview_apple_clear_site_data",
        "ravia_webview_apple_destroy",
    ];

    private static int s_resolverRegistered;

    /// <summary>Registers the custom <c>.framework</c>/<c>.dylib</c> resolver once for this assembly.</summary>
    public static void EnsureResolverRegistered()
    {
        if (Interlocked.Exchange(ref s_resolverRegistered, 1) == 0)
        {
            NativeLibrary.SetDllImportResolver(typeof(AppleWebViewNativeMethods).Assembly, ResolveNativeLibrary);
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

    /// <summary>Maps a native <c>RaviaWebViewNavigationKind</c> (+ new-window flag) to <see cref="WebViewNavigationType"/>.</summary>
    public static WebViewNavigationType MapNavigationKind(int kind, bool isNewWindow) =>
        isNewWindow
            ? WebViewNavigationType.NewWindow
            : kind switch
            {
                1 => WebViewNavigationType.LinkActivated,
                2 => WebViewNavigationType.FormSubmitted,
                3 => WebViewNavigationType.BackForward,
                4 => WebViewNavigationType.Reload,
                5 => WebViewNavigationType.FormResubmitted,
                _ => WebViewNavigationType.Other,
            };

    /// <summary>True when the framework can be loaded on this machine.</summary>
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

    [LibraryImport(LibraryName, EntryPoint = "ravia_webview_apple_create")]
    internal static unsafe partial ulong Create(
        int javaScriptEnabled,
        byte* userAgent,
        int userAgentLength,
        int inspectable,
        int ephemeral,
        int cookiePolicy,
        int hasAssetBundles,
        byte* bootstrapScript,
        int bootstrapLength,
        nint eventCallback,
        nint navigationCallback,
        nint messageCallback,
        nint assetCallback,
        nint snapshotCallback,
        nint clearDataCallback,
        nint userData);

    [LibraryImport(LibraryName, EntryPoint = "ravia_webview_apple_get_view")]
    internal static partial nint GetView(ulong handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_webview_apple_navigate")]
    internal static unsafe partial int Navigate(ulong handle, byte* url, int length);

    [LibraryImport(LibraryName, EntryPoint = "ravia_webview_apple_load_html")]
    internal static unsafe partial int LoadHtml(ulong handle, byte* html, int htmlLength, byte* baseUrl, int baseLength);

    [LibraryImport(LibraryName, EntryPoint = "ravia_webview_apple_go_back")]
    internal static partial int GoBack(ulong handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_webview_apple_go_forward")]
    internal static partial int GoForward(ulong handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_webview_apple_reload")]
    internal static partial int Reload(ulong handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_webview_apple_stop")]
    internal static partial int Stop(ulong handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_webview_apple_evaluate")]
    internal static unsafe partial int Evaluate(ulong handle, byte* script, int length, long requestId);

    [LibraryImport(LibraryName, EntryPoint = "ravia_webview_apple_post_message")]
    internal static unsafe partial int PostMessage(ulong handle, byte* script, int length);

    [LibraryImport(LibraryName, EntryPoint = "ravia_webview_apple_respond_asset")]
    internal static unsafe partial int RespondAsset(
        ulong handle,
        ulong taskId,
        int statusCode,
        byte* contentType,
        int contentTypeLength,
        byte* corsOrigin,
        int corsOriginLength,
        byte* data,
        int dataLength,
        long declaredLength);

    [LibraryImport(LibraryName, EntryPoint = "ravia_webview_apple_take_snapshot")]
    internal static partial int TakeSnapshot(ulong handle, long requestId, int maxEdgePx);

    [LibraryImport(LibraryName, EntryPoint = "ravia_webview_apple_clear_site_data")]
    internal static partial int ClearSiteData(ulong handle, long requestId, int kindsMask);

    [LibraryImport(LibraryName, EntryPoint = "ravia_webview_apple_destroy")]
    internal static partial void Destroy(ulong handle);
}
