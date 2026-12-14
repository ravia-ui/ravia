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

    /// <summary>
    /// Resolves a shared storage directory for companion OS extensions (Apple App Groups such as
    /// iOS <c>WidgetKit</c> / macOS widgets, or an app-scoped shared folder under Android
    /// <c>NoBackupFilesDir</c> for Jetpack <c>Glance</c> widgets), or returns <c>null</c> when
    /// <paramref name="groupId"/> is invalid or not entitled/available on the active host.
    /// </summary>
    string? GetSharedContainerPath(string groupId) => null;
}

/// <summary>
/// Validation helper for <see cref="IAppDirectories.GetSharedContainerPath(string)"/> group identifiers.
/// </summary>
public static class AppDirectoryGroupId
{
    /// <summary>Maximum allowed length of a normalized shared container group identifier.</summary>
    public const int MaxLength = 128;

    /// <summary>
    /// Validates and trims <paramref name="groupId"/>, requiring 1–128 ASCII characters from
    /// <c>[A-Za-z0-9._-]</c>, rejecting path traversal (<c>..</c>), and requiring the identifier
    /// to start and end with an ASCII alphanumeric character (<c>[A-Za-z0-9]</c>).
    /// </summary>
    public static bool TryValidate(string? groupId, out string normalized)
    {
        if (string.IsNullOrWhiteSpace(groupId))
        {
            normalized = string.Empty;
            return false;
        }

        ReadOnlySpan<char> span = groupId.AsSpan().Trim();
        if (span.Length == 0 || span.Length > MaxLength)
        {
            normalized = string.Empty;
            return false;
        }

        if (!IsAsciiAlphaNumeric(span[0]) || !IsAsciiAlphaNumeric(span[^1]))
        {
            normalized = string.Empty;
            return false;
        }

        char previous = '\0';
        for (int i = 0; i < span.Length; i++)
        {
            char c = span[i];
            if (!IsAsciiAlphaNumeric(c) && c != '.' && c != '_' && c != '-')
            {
                normalized = string.Empty;
                return false;
            }

            if (c == '.' && previous == '.')
            {
                normalized = string.Empty;
                return false;
            }

            previous = c;
        }

        normalized = span.Length == groupId.Length ? groupId : new string(span);
        return true;
    }

    private static bool IsAsciiAlphaNumeric(char c) =>
        (c >= 'a' && c <= 'z') ||
        (c >= 'A' && c <= 'Z') ||
        (c >= '0' && c <= '9');
}
