namespace Ravia.Bridge;

/// <summary>
/// NativeAOT-safe platform storage directories and Apple iCloud backup exclusion helpers.
/// </summary>
public interface IAppDirectories
{
    /// <summary>True when platform application directories are resolved on the active host.</summary>
    bool IsSupported { get; }

    /// <summary>Persistent application-private data directory (e.g., macOS Application Support, iOS Application Support, Android <c>FilesDir</c>).</summary>
    string AppDataDirectory { get; }

    /// <summary>OS-evictable cache directory (e.g., macOS/iOS Caches, Android <c>CacheDir</c>).</summary>
    string CacheDirectory { get; }

    /// <summary>Ephemeral temporary files directory.</summary>
    string TempDirectory { get; }

    /// <summary>Optional user-visible documents directory, or <c>null</c> when unavailable.</summary>
    string? DocumentsDirectory { get; }

    /// <summary>
    /// Marks <paramref name="path"/> as excluded from (or included in) Apple iCloud/Time Machine backups
    /// via <c>NSURLIsExcludedFromBackupKey</c>. Returns <c>false</c> on non-Apple or unsupported hosts.
    /// </summary>
    bool TrySetExcludeFromBackup(string path, bool exclude);
}
