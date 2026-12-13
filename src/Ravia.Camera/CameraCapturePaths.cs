using System.Globalization;

namespace Ravia.Camera;

/// <summary>Resolves capture output files (photos and videos are always written to files, never to managed buffers).</summary>
public static class CameraCapturePaths
{
    /// <summary>Sub-folder created under the cache directory for default capture outputs.</summary>
    public const string FolderName = "ravia-camera";

    /// <summary>File extension used for video recordings.</summary>
    public const string VideoExtension = ".mp4";

    private static int s_sequence;

    /// <summary>
    /// Returns <paramref name="requestedPath"/> when set; otherwise a unique file in
    /// <c>&lt;cacheDirectory&gt;/ravia-camera/</c> (falling back to the process temp directory). The parent directory
    /// is created when missing.
    /// </summary>
    /// <param name="requestedPath">Caller-specified destination, or <c>null</c>.</param>
    /// <param name="cacheDirectory">Platform cache directory (<c>IAppDirectories.CacheDirectory</c>), or <c>null</c>.</param>
    /// <param name="extension">File extension including the dot (e.g. <c>.jpg</c>, <c>.mp4</c>).</param>
    public static string Resolve(string? requestedPath, string? cacheDirectory, string extension)
    {
        ArgumentException.ThrowIfNullOrEmpty(extension);
        string path;
        if (!string.IsNullOrWhiteSpace(requestedPath))
        {
            path = requestedPath;
        }
        else
        {
            string root = string.IsNullOrWhiteSpace(cacheDirectory) ? Path.GetTempPath() : cacheDirectory;
            string prefix = string.Equals(extension, VideoExtension, StringComparison.OrdinalIgnoreCase) ? "VID" : "IMG";
            int seq = Interlocked.Increment(ref s_sequence);
            string stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture);
            path = Path.Combine(root, FolderName, $"{prefix}_{stamp}_{seq.ToString(CultureInfo.InvariantCulture)}{extension}");
        }

        string? parent = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(parent))
        {
            _ = Directory.CreateDirectory(parent);
        }

        return path;
    }

    /// <summary>File extension for <paramref name="format"/>.</summary>
    public static string PhotoExtension(CameraPhotoFormat format) => format == CameraPhotoFormat.Heif ? ".heic" : ".jpg";
}
