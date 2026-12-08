namespace Ravia.Bridge;

/// <summary>
/// Logical window-space anchor rectangle (top-left origin) used to position native share popovers.
/// </summary>
/// <param name="X">Logical X coordinate relative to the window content origin.</param>
/// <param name="Y">Logical Y coordinate relative to the window content origin.</param>
/// <param name="Width">Logical anchor width in points.</param>
/// <param name="Height">Logical anchor height in points.</param>
public readonly record struct ShareAnchorRect(float X, float Y, float Width, float Height)
{
    /// <summary>True when width and height are strictly positive finite values.</summary>
    public bool IsValid =>
        float.IsFinite(X) && float.IsFinite(Y) &&
        float.IsFinite(Width) && float.IsFinite(Height) &&
        Width > 0f && Height > 0f;
}

/// <summary>
/// Payload submitted to <see cref="IShare.ShareAsync"/>.
/// </summary>
/// <param name="Text">Optional plain text to share.</param>
/// <param name="Url">Optional absolute URL to share.</param>
/// <param name="FilePaths">Optional local filesystem paths to share.</param>
/// <param name="Anchor">Optional window-space anchor rect for macOS <c>NSSharingServicePicker</c>.</param>
public readonly record struct ShareRequest(
    string? Text = null,
    Uri? Url = null,
    string[]? FilePaths = null,
    ShareAnchorRect Anchor = default)
{
    /// <summary>True when at least one non-empty text, absolute URL, or file path is provided.</summary>
    public bool HasContent =>
        !string.IsNullOrEmpty(Text) ||
        Url is { IsAbsoluteUri: true } ||
        (FilePaths is { Length: > 0 } && Array.Exists(FilePaths, static p => !string.IsNullOrWhiteSpace(p)));
}

/// <summary>Outcome status returned by <see cref="IShare.ShareAsync"/>.</summary>
public enum ShareStatus : byte
{
    /// <summary>User chose a sharing service or the share sheet completed.</summary>
    Presented = 0,

    /// <summary>User dismissed the share sheet without choosing a service.</summary>
    Cancelled = 1,

    /// <summary>Sharing is unavailable on the current platform or host.</summary>
    Unavailable = 2,

    /// <summary>Request contained no shareable text, URL, or valid file path.</summary>
    InvalidRequest = 3,

    /// <summary>Platform share presentation failed.</summary>
    Error = 4,
}

/// <summary>
/// Outcome returned by <see cref="IShare.ShareAsync"/>.
/// </summary>
/// <param name="Status">Share outcome status.</param>
/// <param name="ErrorMessage">Optional diagnostic detail when <see cref="Status"/> indicates failure.</param>
public readonly record struct ShareResult(ShareStatus Status, string? ErrorMessage = null);

/// <summary>
/// NativeAOT-safe OS sharing sheet capability (e.g., macOS <c>NSSharingServicePicker</c>).
/// </summary>
public interface IShare
{
    /// <summary>True when OS sharing is supported on the active host.</summary>
    bool IsSupported { get; }

    /// <summary>Presents the native sharing sheet for <paramref name="request"/>.</summary>
    ValueTask<ShareResult> ShareAsync(
        ShareRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>True when revealing a local file in the OS file manager (e.g., macOS Finder) is supported.</summary>
    bool CanRevealInFileManager => false;

    /// <summary>
    /// Reveals and selects <paramref name="filePath"/> in the OS file manager (e.g., macOS Finder
    /// via <c>NSWorkspace.activateFileViewerSelectingURLs:</c>), returning <c>true</c> on success.
    /// </summary>
    ValueTask<bool> RevealInFileManagerAsync(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        _ = filePath;
        _ = cancellationToken;
        return ValueTask.FromResult(false);
    }
}
