using System.Globalization;
using System.Text;

namespace Ravia.Camera;

/// <summary>
/// Parses the capture result rows emitted by the Swift <c>captureCb</c> and the Kotlin <c>MSG_PHOTO_RESULT</c> /
/// <c>MSG_RECORDING_RESULT</c> messages.
/// </summary>
/// <remarks>
/// Row format: <c>status \t path \t width \t height \t millis \t reason \t dropped [\t error]</c>, where
/// <c>status</c> is a <see cref="CameraCaptureStatus"/> value and <c>reason</c> a
/// <see cref="CameraRecordingStopReason"/> value. For photo rows <c>millis</c> is <c>0</c> and <c>reason</c> carries
/// the image orientation in degrees (<c>0/90/180/270</c>). The optional eighth column is an error message.
/// </remarks>
public static class CameraCaptureMessages
{
    /// <summary>Native callback kind: a still capture finished.</summary>
    public const int KindPhoto = 1;

    /// <summary>Native callback kind: an asynchronous recording start (pending microphone permission) resolved.</summary>
    public const int KindRecordingStarted = 2;

    /// <summary>Native callback kind: a recording finished.</summary>
    public const int KindRecordingDone = 3;

    /// <summary>Parses a UTF-8 row copied from native memory into a photo result.</summary>
    public static bool TryParsePhoto(ReadOnlySpan<byte> utf8Row, out CameraPhotoResult result) =>
        TryParsePhoto(Encoding.UTF8.GetString(utf8Row), out result);

    /// <summary>Parses a photo result row.</summary>
    public static bool TryParsePhoto(string? row, out CameraPhotoResult result)
    {
        if (!TrySplit(row, out Fields f))
        {
            result = new CameraPhotoResult(CameraCaptureStatus.Failed, null, 0, 0, default, "Malformed native photo result.");
            return false;
        }

        result = new CameraPhotoResult(f.Status, f.Path, f.Width, f.Height, MapOrientation(f.Reason), f.Error);
        return true;
    }

    /// <summary>Parses a UTF-8 row copied from native memory into a recording result.</summary>
    public static bool TryParseRecording(ReadOnlySpan<byte> utf8Row, out CameraRecordingResult result) =>
        TryParseRecording(Encoding.UTF8.GetString(utf8Row), out result);

    /// <summary>Parses a recording result row.</summary>
    public static bool TryParseRecording(string? row, out CameraRecordingResult result)
    {
        if (!TrySplit(row, out Fields f))
        {
            result = new CameraRecordingResult(
                CameraCaptureStatus.Failed,
                null,
                default,
                CameraRecordingStopReason.Error,
                0,
                "Malformed native recording result.");
            return false;
        }

        CameraRecordingStopReason reason = f.Reason is >= 0 and <= (int)CameraRecordingStopReason.Error
            ? (CameraRecordingStopReason)f.Reason
            : CameraRecordingStopReason.Error;
        result = new CameraRecordingResult(
            f.Status,
            f.Path,
            TimeSpan.FromMilliseconds(f.Millis),
            reason,
            f.Dropped,
            f.Error);
        return true;
    }

    /// <summary>Formats a photo row (fakes and tests).</summary>
    public static string FormatPhoto(CameraPhotoResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return Format(result.Status, result.FilePath, result.Width, result.Height, 0, (int)result.Orientation, 0, result.ErrorMessage);
    }

    /// <summary>Formats a recording row (fakes and tests).</summary>
    public static string FormatRecording(CameraRecordingResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return Format(
            result.Status,
            result.FilePath,
            0,
            0,
            (long)result.Duration.TotalMilliseconds,
            (int)result.StopReason,
            result.DroppedFrames,
            result.ErrorMessage);
    }

    /// <summary>Maps a native status code to <see cref="CameraCaptureStatus"/> (unknown codes map to <see cref="CameraCaptureStatus.Failed"/>).</summary>
    public static CameraCaptureStatus MapStatus(int code) =>
        code is >= 0 and <= (int)CameraCaptureStatus.Cancelled ? (CameraCaptureStatus)code : CameraCaptureStatus.Failed;

    private static string Format(
        CameraCaptureStatus status,
        string? path,
        int width,
        int height,
        long millis,
        int reason,
        int dropped,
        string? error)
    {
        var sb = new StringBuilder(96);
        _ = sb.Append(CultureInfo.InvariantCulture, $"{(int)status}\t{path}\t{width}\t{height}\t{millis}\t{reason}\t{dropped}");
        if (!string.IsNullOrEmpty(error))
        {
            _ = sb.Append('\t').Append(error.Replace('\t', ' ').Replace('\n', ' '));
        }

        return sb.ToString();
    }

    private static CameraFrameOrientation MapOrientation(int degrees) => (((degrees % 360) + 360) % 360) switch
    {
        90 => CameraFrameOrientation.Rotate90,
        180 => CameraFrameOrientation.Rotate180,
        270 => CameraFrameOrientation.Rotate270,
        _ => CameraFrameOrientation.Upright,
    };

    private static bool TrySplit(string? row, out Fields fields)
    {
        fields = default;
        if (string.IsNullOrEmpty(row))
        {
            return false;
        }

        string[] cols = row.TrimEnd('\n', '\r').Split('\t', 8);
        if (cols.Length < 7 ||
            !int.TryParse(cols[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int status) ||
            !int.TryParse(cols[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int width) ||
            !int.TryParse(cols[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int height) ||
            !long.TryParse(cols[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out long millis) ||
            !int.TryParse(cols[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out int reason) ||
            !int.TryParse(cols[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out int dropped))
        {
            return false;
        }

        fields = new Fields(
            MapStatus(status),
            cols[1].Length > 0 ? cols[1] : null,
            Math.Max(0, width),
            Math.Max(0, height),
            Math.Max(0L, millis),
            reason,
            Math.Max(0, dropped),
            cols.Length > 7 && cols[7].Length > 0 ? cols[7] : null);
        return true;
    }

    private readonly record struct Fields(
        CameraCaptureStatus Status,
        string? Path,
        int Width,
        int Height,
        long Millis,
        int Reason,
        int Dropped,
        string? Error);
}
