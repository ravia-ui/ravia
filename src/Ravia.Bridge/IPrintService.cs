namespace Ravia.Bridge;

/// <summary>Payload format submitted to <see cref="IPrintService.PrintAsync"/>.</summary>
public enum PrintDocumentKind : byte
{
    /// <summary>Local PDF document referenced by <see cref="PrintRequest.FilePath"/> (avoids LOH managed byte copies).</summary>
    PdfFile = 0,

    /// <summary>Local image file (PNG/JPEG/etc.) referenced by <see cref="PrintRequest.FilePath"/>.</summary>
    ImageFile = 1,

    /// <summary>Plain text document supplied via <see cref="PrintRequest.TextContent"/>.</summary>
    PlainText = 2,
}

/// <summary>Outcome status returned by <see cref="IPrintService.PrintAsync"/>.</summary>
public enum PrintStatus : byte
{
    /// <summary>Print job was submitted to the OS print spooler.</summary>
    Completed = 0,

    /// <summary>User dismissed the print sheet or the request was cancelled.</summary>
    Cancelled = 1,

    /// <summary>Printing is unavailable on the current platform or host.</summary>
    Unavailable = 2,

    /// <summary>Print request was missing required job name, valid file path, or text content.</summary>
    InvalidRequest = 3,

    /// <summary>Platform print operation failed.</summary>
    Error = 4,
}

/// <summary>
/// Print job payload submitted to <see cref="IPrintService.PrintAsync"/>.
/// Prefers local file paths for PDF/image jobs so large assets never allocate LOH managed byte arrays.
/// </summary>
/// <param name="JobName">Human-readable OS print job title.</param>
/// <param name="Kind">Payload kind (<see cref="PrintDocumentKind.PdfFile"/>, <see cref="PrintDocumentKind.ImageFile"/>, or <see cref="PrintDocumentKind.PlainText"/>).</param>
/// <param name="FilePath">Local path for <see cref="PrintDocumentKind.PdfFile"/> or <see cref="PrintDocumentKind.ImageFile"/>.</param>
/// <param name="TextContent">UTF-16 text content for <see cref="PrintDocumentKind.PlainText"/>.</param>
/// <param name="Landscape">When <c>true</c>, requests landscape page orientation.</param>
public readonly record struct PrintRequest(
    string JobName,
    PrintDocumentKind Kind,
    string? FilePath = null,
    string? TextContent = null,
    bool Landscape = false)
{
    /// <summary>Validates structural requirements without performing filesystem I/O.</summary>
    public bool IsValid =>
        !string.IsNullOrWhiteSpace(JobName) &&
        Kind switch
        {
            PrintDocumentKind.PdfFile or PrintDocumentKind.ImageFile => !string.IsNullOrWhiteSpace(FilePath),
            PrintDocumentKind.PlainText => !string.IsNullOrEmpty(TextContent),
            _ => false,
        };
}

/// <summary>
/// Outcome returned by <see cref="IPrintService.PrintAsync"/>.
/// </summary>
/// <param name="Status">Print outcome status.</param>
/// <param name="ErrorMessage">Optional diagnostic detail on failure.</param>
public readonly record struct PrintResult(PrintStatus Status, string? ErrorMessage = null);

/// <summary>
/// NativeAOT-safe platform document printing capability (<c>NSPrintOperation</c> on macOS,
/// <c>UIPrintInteractionController</c> on iOS, <c>PrintManager</c> on Android).
/// </summary>
public interface IPrintService
{
    /// <summary>True when OS printing is supported on the active host.</summary>
    bool IsSupported { get; }

    /// <summary>Presents the native print dialog / job submission flow for <paramref name="request"/>.</summary>
    ValueTask<PrintResult> PrintAsync(
        PrintRequest request,
        CancellationToken cancellationToken = default);
}
