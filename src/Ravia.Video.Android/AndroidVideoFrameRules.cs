namespace Ravia.Host.Android;

/// <summary>How a decoded frame gets to the renderer.</summary>
internal enum VideoFramePath
{
    /// <summary>The CPU reads its planes with <c>Image.getPlanes()</c>.</summary>
    Planes,

    /// <summary>The GPU converts it first.</summary>
    Convert,

    /// <summary>It can be neither read nor converted safely.</summary>
    Unusable,
}

/// <summary>
/// Rules for decoded Android video frames that need no Android types, so <c>Ravia.Video.Tests</c> compiles this file too.
/// </summary>
internal static class AndroidVideoFrameRules
{
    private const uint FormatNv21 = 0x11;
    private const uint FormatYuv420Flexible = 0x23;
    private const uint FormatYv12 = 0x3231_5659;
    private const ulong UsageGpuSampledImage = 0x100;

    /// <summary>
    /// Chooses the path of a frame. One whose buffer could not be <paramref name="inspected"/> is unusable, because reading its
    /// planes may abort the process. So is a vendor format whose <paramref name="usage"/> does not allow GPU sampling, which
    /// Android leaves undefined.
    /// </summary>
    public static VideoFramePath PathOf(bool inspected, uint format, ulong usage)
    {
        if (!inspected)
        {
            return VideoFramePath.Unusable;
        }

        if (IsPublicYuvFormat(format))
        {
            return VideoFramePath.Planes;
        }

        return (usage & UsageGpuSampledImage) != 0 ? VideoFramePath.Convert : VideoFramePath.Unusable;
    }

    /// <summary>
    /// Whether <paramref name="format"/> is a public YUV layout that <c>Image.getPlanes()</c> can always map. Decoders may
    /// also deliver vendor formats (e.g. Qualcomm's compressed NV12, <c>0x7FA30C06</c>) in a <c>YUV_420_888</c> reader;
    /// for those <c>getPlanes()</c> can abort the process on a null chroma plane instead of throwing. The NDK reports every
    /// vendor format as a single plane, so a readable one cannot be told apart and is converted on the GPU as well.
    /// </summary>
    public static bool IsPublicYuvFormat(uint format) => format is FormatNv21 or FormatYuv420Flexible or FormatYv12;
}

/// <summary>
/// NV12 packed into an RGBA8 image, four bytes per pixel: <c>height</c> luma rows, then the interleaved chroma rows.
/// </summary>
internal readonly record struct PackedNv12Layout(int TextureWidth, int TextureHeight, int UvRows)
{
    /// <summary>Bytes per row, for both planes.</summary>
    public int Stride => TextureWidth * 4;

    /// <summary>Length of the luma plane, which is also the offset of the chroma plane.</summary>
    public int LumaBytes => Stride * (TextureHeight - UvRows);

    /// <summary>Length of the chroma plane.</summary>
    public int ChromaBytes => Stride * UvRows;

    /// <summary>Lays out a frame, or returns <c>false</c> when it is empty or exceeds <paramref name="maxTextureSize"/>.</summary>
    public static bool TryCreate(int width, int height, int maxTextureSize, out PackedNv12Layout layout)
    {
        layout = default;
        if (width <= 0 || height <= 0 || width > maxTextureSize || height > maxTextureSize)
        {
            return false;
        }

        int uvRows = (height + 1) / 2;
        if (height + uvRows > maxTextureSize)
        {
            return false;
        }

        layout = new PackedNv12Layout((width + 3) / 4, height + uvRows, uvRows);
        return true;
    }
}
