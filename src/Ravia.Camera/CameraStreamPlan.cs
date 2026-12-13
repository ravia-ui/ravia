namespace Ravia.Camera;

/// <summary>Camera2 output streams configured for a capture session.</summary>
[Flags]
public enum CameraStreamOutputs : byte
{
    /// <summary>No outputs.</summary>
    None = 0,

    /// <summary>The <c>&lt;GpuViewport&gt;</c> external-texture (or <c>SurfaceView</c>) preview surface.</summary>
    Preview = 1,

    /// <summary>The barcode analyzer <c>ImageReader</c> (YUV).</summary>
    Barcode = 2,

    /// <summary>The still <c>ImageReader</c> (JPEG).</summary>
    StillJpeg = 4,

    /// <summary>The <c>MediaRecorder</c> persistent input surface.</summary>
    Recorder = 8,
}

/// <summary>
/// Pure Camera2 stream-combination planner (D17). It counts <b>every</b> output, including the preview surface, so
/// the configured set always stays inside the guaranteed LIMITED-level combinations:
/// Preview → <c>PRIV (+YUV)</c>; Photo → <c>PRIV + JPEG</c>; Video → <c>PRIV + PRIV</c>;
/// Photo|Video → <c>PRIV + PRIV + JPEG@RECORD</c>. The barcode analyzer is dropped whenever any capture mode is on.
/// </summary>
/// <param name="Outputs">Configured outputs.</param>
/// <param name="OutputCount">Number of configured surfaces (including the preview).</param>
/// <param name="BarcodeKept"><c>true</c> when the barcode analyzer stays configured.</param>
/// <param name="StillSizedToRecord"><c>true</c> when the JPEG stream must use the recording resolution.</param>
public readonly record struct CameraStreamPlan(
    CameraStreamOutputs Outputs,
    int OutputCount,
    bool BarcodeKept,
    bool StillSizedToRecord)
{
    /// <summary>Computes the stream plan for <paramref name="modes"/> and whether barcode scanning was requested.</summary>
    public static CameraStreamPlan Compute(CameraCaptureModes modes, bool barcodeRequested)
    {
        bool photo = (modes & CameraCaptureModes.Photo) != 0;
        bool video = (modes & CameraCaptureModes.Video) != 0;
        bool barcode = barcodeRequested && !photo && !video;

        CameraStreamOutputs outputs = CameraStreamOutputs.Preview;
        int count = 1;
        if (barcode)
        {
            outputs |= CameraStreamOutputs.Barcode;
            count++;
        }

        if (video)
        {
            outputs |= CameraStreamOutputs.Recorder;
            count++;
        }

        if (photo)
        {
            outputs |= CameraStreamOutputs.StillJpeg;
            count++;
        }

        return new CameraStreamPlan(outputs, count, barcode, photo && video);
    }
}
