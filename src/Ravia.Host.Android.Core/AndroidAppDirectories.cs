using Android.Content;
using Ravia.Bridge;

namespace Ravia.Host.Android;

/// <summary>
/// Pure Android <see cref="Context"/> <see cref="IAppDirectories"/> for bare and zero-<c>Platforms/</c>
/// Android hosts (zero <c>Microsoft.Maui.Controls</c>), resolving <see cref="GetSharedContainerPath"/>
/// under <c>NoBackupFilesDir/ravia-shared/&lt;groupId&gt;</c> for same-UID Jetpack <c>Glance</c> widgets.
/// </summary>
internal sealed class AndroidAppDirectories : IAppDirectories
{
    private readonly Context _appContext;

    public AndroidAppDirectories(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _appContext = context.ApplicationContext ?? context;
    }

    public bool IsSupported => true;

    public string AppDataDirectory =>
        _appContext.FilesDir?.AbsolutePath ?? Path.GetTempPath();

    public string CacheDirectory =>
        _appContext.CacheDir?.AbsolutePath ?? Path.GetTempPath();

    public string TempDirectory => Path.GetTempPath();

    public string? DocumentsDirectory =>
        _appContext.GetExternalFilesDir(global::Android.OS.Environment.DirectoryDocuments)?.AbsolutePath
        ?? _appContext.FilesDir?.AbsolutePath;

    public bool TrySetExcludeFromBackup(string path, bool exclude)
    {
        _ = path;
        _ = exclude;
        return false;
    }

    public string? GetSharedContainerPath(string groupId)
    {
        if (!AppDirectoryGroupId.TryValidate(groupId, out string normalized))
        {
            return null;
        }

        string? baseDir = _appContext.NoBackupFilesDir?.AbsolutePath
            ?? _appContext.FilesDir?.AbsolutePath;
        if (string.IsNullOrWhiteSpace(baseDir))
        {
            return null;
        }

        string sharedPath = Path.Combine(baseDir, "ravia-shared", normalized);
        Directory.CreateDirectory(sharedPath);
        return sharedPath;
    }
}
