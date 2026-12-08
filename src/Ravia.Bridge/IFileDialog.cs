namespace Ravia.Bridge;

/// <summary>
/// File extension filter presented in native open/save dialogs.
/// </summary>
/// <param name="Label">Human-readable filter label (e.g., <c>"Images"</c>).</param>
/// <param name="Extensions">File extensions without leading dots (e.g., <c>["png", "jpg"]</c>).</param>
public readonly record struct FileFilter(string Label, string[] Extensions);

/// <summary>
/// Configuration options for <see cref="IFileDialog.OpenAsync"/>.
/// </summary>
/// <param name="Title">Optional dialog title or prompt text.</param>
/// <param name="DefaultDirectory">Optional initial directory path.</param>
/// <param name="Filters">Optional allowed file extension filters.</param>
/// <param name="AllowMultiple">When <c>true</c>, allows selecting multiple items.</param>
/// <param name="CanChooseDirectories">When <c>true</c>, allows selecting directories.</param>
/// <param name="CanChooseFiles">When <c>true</c> (default), allows selecting files.</param>
public readonly record struct OpenFileDialogOptions(
    string? Title = null,
    string? DefaultDirectory = null,
    FileFilter[]? Filters = null,
    bool AllowMultiple = false,
    bool CanChooseDirectories = false,
    bool CanChooseFiles = true)
{
    /// <summary>Default open-file options (single file, no extension filter).</summary>
    public static OpenFileDialogOptions Default => new(CanChooseFiles: true);
}

/// <summary>
/// Configuration options for <see cref="IFileDialog.SaveAsync"/>.
/// </summary>
/// <param name="Title">Optional dialog title or prompt text.</param>
/// <param name="DefaultDirectory">Optional initial directory path.</param>
/// <param name="DefaultFileName">Optional initial file name suggested in the save panel.</param>
/// <param name="Filters">Optional allowed file extension filters.</param>
public readonly record struct SaveFileDialogOptions(
    string? Title = null,
    string? DefaultDirectory = null,
    string? DefaultFileName = null,
    FileFilter[]? Filters = null);

/// <summary>
/// Result returned by <see cref="IFileDialog.OpenAsync"/> and <see cref="IFileDialog.SaveAsync"/>.
/// </summary>
/// <param name="IsCancelled"><c>true</c> if the user cancelled or the dialog could not be presented.</param>
/// <param name="Paths">
/// Selected item locations (empty when cancelled): POSIX filesystem paths on macOS/iOS/desktop
/// and Android Storage Access Framework (<c>content://</c>) URI strings on Android.
/// </param>
public readonly record struct FileDialogResult(bool IsCancelled, string[] Paths)
{
    /// <summary>Shared cancelled result with an empty path array.</summary>
    public static readonly FileDialogResult Cancelled = new(true, Array.Empty<string>());

    /// <summary>First selected path, or <c>null</c> when cancelled or empty.</summary>
    public string? FirstPath => !IsCancelled && Paths is { Length: > 0 } ? Paths[0] : null;

    /// <summary>Creates a confirmed selection result containing <paramref name="paths"/>.</summary>
    public static FileDialogResult Selected(params string[] paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return paths.Length == 0 ? Cancelled : new FileDialogResult(false, paths);
    }
}

/// <summary>
/// NativeAOT-safe platform file open/save dialog capability (e.g., macOS <c>NSOpenPanel</c>/<c>NSSavePanel</c>).
/// </summary>
public interface IFileDialog
{
    /// <summary>True when native file dialogs are supported on the active host.</summary>
    bool IsSupported { get; }

    /// <summary>
    /// True when <see cref="SaveAsync"/> is supported by this implementation.
    /// Defaults to <see cref="IsSupported"/>; open-only implementations (such as standalone
    /// <c>MauiEssentialsFileDialog</c> without a platform host bridge) return <c>false</c>.
    /// </summary>
    bool CanSave => IsSupported;

    /// <summary>Presents a native open file/directory picker dialog.</summary>
    ValueTask<FileDialogResult> OpenAsync(
        OpenFileDialogOptions options = default,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Presents a native save-file picker dialog.
    /// On macOS (<c>NSSavePanel</c>) and iOS (writable destination folder picker composed with a sanitized
    /// <see cref="SaveFileDialogOptions.DefaultFileName"/>), returns the target destination file path
    /// (which may not exist yet until the caller writes to it; on iOS, acquire folder write access via
    /// <see cref="IAppleHostHooks.TryStartAccessingSecurityScopedResource"/>).
    /// On Android (<c>ACTION_CREATE_DOCUMENT</c>), returns the created writable <c>content://</c> URI.
    /// Returns <see cref="FileDialogResult.Cancelled"/> when cancelled or when <see cref="CanSave"/> is <c>false</c>.
    /// </summary>
    ValueTask<FileDialogResult> SaveAsync(
        SaveFileDialogOptions options = default,
        CancellationToken cancellationToken = default);
}
