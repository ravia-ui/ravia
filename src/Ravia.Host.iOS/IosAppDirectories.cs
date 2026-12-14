using Ravia.Bridge;

namespace Ravia.Host.iOS;

/// <summary>
/// Pure Foundation <see cref="IAppDirectories"/> for bare and zero-<c>Platforms/</c> iOS hosts
/// (zero <c>Microsoft.Maui.Controls</c>), resolving App Groups via
/// <c>NSFileManager.GetContainerUrl</c>.
/// </summary>
internal sealed class IosAppDirectories : IAppDirectories
{
    private readonly string _appDataDirectory;
    private readonly string _cacheDirectory;
    private readonly string _tempDirectory;
    private readonly string? _documentsDirectory;

    public IosAppDirectories()
    {
        _appDataDirectory = ResolveSearchPath(NSSearchPathDirectory.ApplicationSupportDirectory)
            ?? ResolveSearchPath(NSSearchPathDirectory.LibraryDirectory)
            ?? Path.GetTempPath();
        _cacheDirectory = ResolveSearchPath(NSSearchPathDirectory.CachesDirectory)
            ?? Path.GetTempPath();
        _tempDirectory = Path.GetTempPath();
        _documentsDirectory = ResolveSearchPath(NSSearchPathDirectory.DocumentDirectory);
    }

    public bool IsSupported => true;

    public string AppDataDirectory => _appDataDirectory;

    public string CacheDirectory => _cacheDirectory;

    public string TempDirectory => _tempDirectory;

    public string? DocumentsDirectory => _documentsDirectory;

    public bool TrySetExcludeFromBackup(string path, bool exclude)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        using NSUrl? url = NSUrl.CreateFileUrl(path, null);
        return url is not null && url.SetResource(NSUrl.IsExcludedFromBackupKey, NSNumber.FromBoolean(exclude));
    }

    public string? GetSharedContainerPath(string groupId)
    {
        if (!AppDirectoryGroupId.TryValidate(groupId, out string normalized))
        {
            return null;
        }

        using NSUrl? url = NSFileManager.DefaultManager.GetContainerUrl(normalized);
        string? path = url?.Path;
        return string.IsNullOrWhiteSpace(path) ? null : path;
    }

    private static string? ResolveSearchPath(NSSearchPathDirectory directory)
    {
        string[] dirs = NSSearchPath.GetDirectories(directory, NSSearchPathDomain.User);
        return dirs is { Length: > 0 } && !string.IsNullOrWhiteSpace(dirs[0]) ? dirs[0] : null;
    }
}
