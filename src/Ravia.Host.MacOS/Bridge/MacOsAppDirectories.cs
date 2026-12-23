using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;

namespace Ravia.Host.MacOS.Bridge;

/// <summary>
/// NativeAOT-safe macOS <see cref="IAppDirectories"/> scoped under
/// <c>~/Library/Application Support/&lt;BundleId-or-AppTitle&gt;</c> and
/// <c>~/Library/Caches/&lt;BundleId-or-AppTitle&gt;</c> with Apple
/// <c>NSURLIsExcludedFromBackupKey</c> support.
/// </summary>
internal sealed class MacOsAppDirectories : IAppDirectories
{
    private readonly string _appDataDirectory;
    private readonly string _cacheDirectory;
    private readonly string _tempDirectory;
    private readonly string? _documentsDirectory;

    public MacOsAppDirectories(IBridgeHostContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        string appFolder = ResolveAppFolderSegment(context.ApplicationTitle);
        string home = Environment.GetFolderPath(
            Environment.SpecialFolder.UserProfile,
            Environment.SpecialFolderOption.DoNotVerify);
        if (string.IsNullOrWhiteSpace(home))
        {
            home = Path.GetTempPath();
        }

        _appDataDirectory = Path.Combine(home, "Library", "Application Support", appFolder);
        _cacheDirectory = Path.Combine(home, "Library", "Caches", appFolder);
        _tempDirectory = Path.GetTempPath();
        // Use DoNotVerify so resolving IAppDirectories never calls access("~/Documents", R_OK),
        // avoiding unsolicited macOS TCC "access your Documents folder" prompts or headless test hangs.
        string docs = Environment.GetFolderPath(
            Environment.SpecialFolder.MyDocuments,
            Environment.SpecialFolderOption.DoNotVerify);
        _documentsDirectory = string.IsNullOrWhiteSpace(docs) ? null : docs;
    }

    public bool IsSupported => OperatingSystem.IsMacOS();

    public string AppDataDirectory => _appDataDirectory;

    public string CacheDirectory => _cacheDirectory;

    public string TempDirectory => _tempDirectory;

    public string? DocumentsDirectory => _documentsDirectory;

    [ExcludeFromCodeCoverage]
    public bool TrySetExcludeFromBackup(string path, bool exclude) =>
        MacOsWindowBackend.TrySetExcludeFromBackupCore(path, exclude);

    [ExcludeFromCodeCoverage]
    public string? GetSharedContainerPath(string groupId) =>
        MacOsWindowBackend.TryGetSharedContainerPathCore(groupId);

    internal static string SanitizeFolderSegment(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "RaviaApp";
        }

        Span<char> buffer = stackalloc char[Math.Min(raw.Length, 128)];
        int written = 0;
        for (int i = 0; i < raw.Length && written < buffer.Length; i++)
        {
            char c = raw[i];
            if (char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == '_')
            {
                buffer[written++] = c;
            }
            else if (c == ' ' && written > 0 && buffer[written - 1] != '-')
            {
                buffer[written++] = '-';
            }
        }

        string cleaned = new string(buffer[..written]).Trim('.', '-');
        return string.IsNullOrEmpty(cleaned) ? "RaviaApp" : cleaned;
    }

    private static string ResolveAppFolderSegment(string? applicationTitle)
    {
        string? bundleId = TryReadMainBundleIdentifier();
        return SanitizeFolderSegment(!string.IsNullOrWhiteSpace(bundleId) ? bundleId : applicationTitle);
    }

    [ExcludeFromCodeCoverage]
    private static string? TryReadMainBundleIdentifier()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return null;
        }

        ObjCRuntime.EnsureFrameworksLoaded();
        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            nint nsBundleCls = ObjCRuntime.GetClass("NSBundle");
            nint mainBundle = ObjCRuntime.MsgSend_IntPtr(nsBundleCls, ObjCRuntime.RegisterSelector("mainBundle"));
            if (mainBundle == 0)
            {
                return null;
            }

            nint nsId = ObjCRuntime.MsgSend_IntPtr(mainBundle, ObjCRuntime.RegisterSelector("bundleIdentifier"));
            return ObjCRuntime.ReadNSString(nsId);
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }
}
