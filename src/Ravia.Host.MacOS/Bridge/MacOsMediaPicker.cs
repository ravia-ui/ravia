using Ravia.Bridge;

namespace Ravia.Host.MacOS.Bridge;

/// <summary>
/// NativeAOT-safe macOS <see cref="IMediaPicker"/> backed by <see cref="MacOsFileDialog"/>
/// filtered to photo/video file extensions (<see cref="IsCaptureSupported"/> is <c>false</c> on desktop;
/// live camera capture uses <c>Ravia.Camera</c>).
/// </summary>
internal sealed class MacOsMediaPicker : IMediaPicker
{
    private static readonly FileFilter[] PhotoFilters =
    [
        new("Photos", ["png", "jpg", "jpeg", "heic", "heif", "webp", "gif", "tiff", "bmp"]),
    ];

    private static readonly FileFilter[] VideoFilters =
    [
        new("Videos", ["mp4", "mov", "m4v", "webm", "mkv", "avi"]),
    ];

    private static readonly FileFilter[] AnyMediaFilters =
    [
        new("Photos and Videos", ["png", "jpg", "jpeg", "heic", "heif", "webp", "gif", "tiff", "bmp", "mp4", "mov", "m4v", "webm", "mkv", "avi"]),
    ];

    private readonly IFileDialog _fileDialog;

    public MacOsMediaPicker(IBridgeHostContext context)
        : this(new MacOsFileDialog(context))
    {
    }

    internal MacOsMediaPicker(IFileDialog fileDialog)
    {
        _fileDialog = fileDialog;
    }

    public bool IsSupported => _fileDialog.IsSupported;

    public bool IsCaptureSupported => false;

    public async ValueTask<MediaPickerResult> PickAsync(
        MediaPickerOptions options = default,
        CancellationToken cancellationToken = default)
    {
        if (!IsSupported)
        {
            return new MediaPickerResult(MediaPickerStatus.Unavailable, Array.Empty<MediaPickerItem>());
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return MediaPickerResult.Cancelled;
        }

        FileDialogResult dialogResult = await _fileDialog.OpenAsync(
            new OpenFileDialogOptions(
                Title: options.Title,
                Filters: BuildFilters(options.Kind),
                AllowMultiple: options.AllowMultiple,
                CanChooseDirectories: false,
                CanChooseFiles: true),
            cancellationToken).ConfigureAwait(false);

        if (dialogResult.IsCancelled || dialogResult.Paths.Length == 0)
        {
            return MediaPickerResult.Cancelled;
        }

        var items = new MediaPickerItem[dialogResult.Paths.Length];
        for (int i = 0; i < dialogResult.Paths.Length; i++)
        {
            string path = dialogResult.Paths[i];
            items[i] = new MediaPickerItem(
                FilePath: path,
                ContentType: InferContentType(path),
                FileName: Path.GetFileName(path));
        }

        return MediaPickerResult.Picked(items);
    }

    public ValueTask<MediaPickerResult> CaptureAsync(
        MediaPickerOptions options = default,
        CancellationToken cancellationToken = default)
    {
        _ = options;
        _ = cancellationToken;
        return ValueTask.FromResult(new MediaPickerResult(
            MediaPickerStatus.Unavailable,
            Array.Empty<MediaPickerItem>(),
            "Desktop camera capture is not supported via IMediaPicker; use Ravia.Camera."));
    }

    internal static FileFilter[] BuildFilters(MediaKind kind) =>
        kind switch
        {
            MediaKind.Video => VideoFilters,
            MediaKind.Any => AnyMediaFilters,
            _ => PhotoFilters,
        };

    internal static string InferContentType(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".heic" => "image/heic",
            ".heif" => "image/heif",
            ".webp" => "image/webp",
            ".gif" => "image/gif",
            ".mp4" => "video/mp4",
            ".mov" => "video/quicktime",
            ".m4v" => "video/x-m4v",
            ".webm" => "video/webm",
            _ => "application/octet-stream",
        };
}
