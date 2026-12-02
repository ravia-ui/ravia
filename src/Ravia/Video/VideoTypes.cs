using System.Runtime.InteropServices;

namespace Ravia;

/// <summary>Semi-planar GPU YUV pixel layout matching <c>ravia_native::abi_video</c>.</summary>
public enum VideoPixelFormat : uint
{
    /// <summary>8-bit bi-planar <c>NV12</c> (<c>R8Unorm</c> Y + <c>Rg8Unorm</c> interleaved UV).</summary>
    Nv12 = 0,

    /// <summary>10-bit bi-planar <c>P010</c> (<c>R16Unorm</c> Y + <c>Rg16Unorm</c> interleaved UV, upper 10 bits).</summary>
    P010 = 1,
}

/// <summary>YCbCr color matrix matching <c>ravia_native::abi_video</c>.</summary>
public enum VideoColorSpace : uint
{
    /// <summary>Auto-detect from CoreVideo attachments (Apple) or resolution heuristic (CPU).</summary>
    Auto = 0,

    /// <summary>ITU-R BT.601 (SD).</summary>
    Bt601 = 1,

    /// <summary>ITU-R BT.709 (HD).</summary>
    Bt709 = 2,

    /// <summary>ITU-R BT.2020 (UHD / HDR).</summary>
    Bt2020 = 3,
}

/// <summary>YCbCr quantization range matching <c>ravia_native::abi_video</c>.</summary>
public enum VideoColorRange : uint
{
    /// <summary>Auto-detect from pixel format (<c>'420v'</c>/<c>'x420'</c> → Limited, <c>'420f'</c>/<c>'xf20'</c> → Full).</summary>
    Auto = 0,

    /// <summary>Studio / video limited range (<c>16..235</c> Y, <c>16..240</c> UV).</summary>
    Limited = 1,

    /// <summary>Full quantization range (<c>0..255</c>).</summary>
    Full = 2,
}

/// <summary>Electro-optical transfer function matching <c>ravia_native::abi_video</c>.</summary>
public enum VideoTransferFunction : uint
{
    /// <summary>Auto-detect from CoreVideo attachments (defaults to SDR).</summary>
    Auto = 0,

    /// <summary>Standard dynamic range (Rec.709 / perceptual sRGB).</summary>
    Sdr = 1,

    /// <summary>HDR10 Perceptual Quantizer (SMPTE ST 2084), filmic tone-mapped to SDR.</summary>
    PqHdr10 = 2,

    /// <summary>Hybrid Log-Gamma (ITU-R BT.2100 HLG), filmic tone-mapped to SDR.</summary>
    Hlg = 3,
}

/// <summary>Orientation bitflags for a submitted GPU video frame.</summary>
[Flags]
public enum VideoFrameFlags : uint
{
    /// <summary>Standard top-down orientation.</summary>
    None = 0,

    /// <summary>Inverts vertical sampling (<c>v0 = 1.0, v1 = 0.0</c>).</summary>
    FlipY = 1u << 0,
}

/// <summary>Lifecycle and playback state reported by a <c>&lt;Video&gt;</c> player.</summary>
public enum VideoPlaybackState : byte
{
    /// <summary>No media source loaded.</summary>
    Idle = 0,

    /// <summary>Source opened and preparing decoder/metadata.</summary>
    Loading = 1,

    /// <summary>Media ready for playback at initial frame.</summary>
    Ready = 2,

    /// <summary>Actively decoding and presenting frames on vsync.</summary>
    Playing = 3,

    /// <summary>Playback paused (0.0% idle CPU).</summary>
    Paused = 4,

    /// <summary>Non-looping media reached end of stream (0.0% idle CPU).</summary>
    Ended = 5,

    /// <summary>Decoder or source error occurred.</summary>
    Error = 6,
}

/// <summary>Imperative playback or audio command queued on an <see cref="IVideoController"/>.</summary>
public enum VideoControlCommand : byte
{
    /// <summary>No pending command.</summary>
    None = 0,

    /// <summary>Start or resume playback.</summary>
    Play = 1,

    /// <summary>Pause playback.</summary>
    Pause = 2,

    /// <summary>Toggle play/pause state.</summary>
    TogglePlay = 3,

    /// <summary>Mute audio output.</summary>
    Mute = 4,

    /// <summary>Unmute audio output.</summary>
    Unmute = 5,

    /// <summary>Toggle mute state.</summary>
    ToggleMute = 6,
}

/// <summary>
/// Generation-tagged handle referencing a native single-pass GPU <c>&lt;Video&gt;</c> surface (<c>8</c> bytes, align <c>4</c>).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct VideoHandle : IEquatable<VideoHandle>
{
    /// <summary>Sentinel empty handle denoting no active video surface.</summary>
    public static readonly VideoHandle None;

    /// <summary>Non-zero native slot identifier (<c>0</c> = none).</summary>
    public readonly uint Id;

    /// <summary>Monotonic generation preventing stale-handle aliasing across destroys.</summary>
    public readonly uint Generation;

    /// <summary>Creates a generation-tagged <see cref="VideoHandle"/>.</summary>
    public VideoHandle(uint id, uint generation)
    {
        Id = id;
        Generation = generation;
    }

    /// <summary>True when both <see cref="Id"/> and <see cref="Generation"/> are non-zero.</summary>
    public bool IsValid => Id != 0 && Generation != 0;

    /// <inheritdoc />
    public bool Equals(VideoHandle other) => Id == other.Id && Generation == other.Generation;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is VideoHandle other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Id, Generation);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(VideoHandle left, VideoHandle right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(VideoHandle left, VideoHandle right) => !left.Equals(right);
}

/// <summary>
/// Blittable frame metadata matching <c>RaviaVideoFrameMeta</c> (<c>32</c> bytes, align <c>4</c>).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct VideoFrameMeta : IEquatable<VideoFrameMeta>
{
    /// <summary>Coded display width in pixels.</summary>
    public readonly uint Width;

    /// <summary>Coded display height in pixels.</summary>
    public readonly uint Height;

    /// <summary>Semi-planar YUV pixel format.</summary>
    public readonly VideoPixelFormat PixelFormat;

    /// <summary>YCbCr color matrix (or <see cref="VideoColorSpace.Auto"/>).</summary>
    public readonly VideoColorSpace ColorSpace;

    /// <summary>Quantization range (or <see cref="VideoColorRange.Auto"/>).</summary>
    public readonly VideoColorRange ColorRange;

    /// <summary>Transfer function (or <see cref="VideoTransferFunction.Auto"/>).</summary>
    public readonly VideoTransferFunction TransferFunction;

    /// <summary>Orientation flags.</summary>
    public readonly VideoFrameFlags Flags;

    /// <summary>Reserved alignment padding (always <c>0</c>).</summary>
    public readonly uint Reserved;

    /// <summary>Creates a <see cref="VideoFrameMeta"/> descriptor.</summary>
    public VideoFrameMeta(
        uint width,
        uint height,
        VideoPixelFormat pixelFormat = VideoPixelFormat.Nv12,
        VideoColorSpace colorSpace = VideoColorSpace.Auto,
        VideoColorRange colorRange = VideoColorRange.Auto,
        VideoTransferFunction transferFunction = VideoTransferFunction.Auto,
        VideoFrameFlags flags = VideoFrameFlags.None)
    {
        Width = width;
        Height = height;
        PixelFormat = pixelFormat;
        ColorSpace = colorSpace;
        ColorRange = colorRange;
        TransferFunction = transferFunction;
        Flags = flags;
        Reserved = 0;
    }

    /// <inheritdoc />
    public bool Equals(VideoFrameMeta other) =>
        Width == other.Width &&
        Height == other.Height &&
        PixelFormat == other.PixelFormat &&
        ColorSpace == other.ColorSpace &&
        ColorRange == other.ColorRange &&
        TransferFunction == other.TransferFunction &&
        Flags == other.Flags &&
        Reserved == other.Reserved;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is VideoFrameMeta other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Width, Height, PixelFormat, ColorSpace, ColorRange, TransferFunction, Flags);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(VideoFrameMeta left, VideoFrameMeta right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(VideoFrameMeta left, VideoFrameMeta right) => !left.Equals(right);
}

/// <summary>
/// Blittable telemetry returned by native video registry queries matching <c>RaviaVideoStats</c> (<c>32</c> bytes, align <c>8</c>).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct VideoGpuStats
{
    /// <summary>Total resident GPU video texture bytes accounted against <see cref="BudgetBytes"/>.</summary>
    public readonly ulong ResidentBytes;

    /// <summary>Configured video VRAM byte budget (<c>MaxVideoBytes</c>).</summary>
    public readonly ulong BudgetBytes;

    /// <summary>Number of currently registered logical video handles.</summary>
    public readonly uint ActiveVideoCount;

    /// <summary>Number of video handles currently holding a resident GPU frame.</summary>
    public readonly uint ResidentFrameCount;

    /// <summary>Monotonic count of zero-copy hardware imports (e.g., <c>CVMetalTextureCache</c>).</summary>
    public readonly uint ZeroCopyImportCount;

    /// <summary>Non-zero when the GPU device supports native <c>R16Unorm</c>/<c>Rg16Unorm</c> (<c>P010</c>).</summary>
    public readonly uint Supports16BitNormRaw;

    /// <summary>True when the GPU device natively supports 10-bit <c>P010</c> textures.</summary>
    public bool Supports16BitNorm => Supports16BitNormRaw != 0;

    /// <summary>Creates a <see cref="VideoGpuStats"/> telemetry snapshot.</summary>
    public VideoGpuStats(
        ulong residentBytes,
        ulong budgetBytes,
        uint activeVideoCount,
        uint residentFrameCount,
        uint zeroCopyImportCount,
        uint supports16BitNormRaw)
    {
        ResidentBytes = residentBytes;
        BudgetBytes = budgetBytes;
        ActiveVideoCount = activeVideoCount;
        ResidentFrameCount = residentFrameCount;
        ZeroCopyImportCount = zeroCopyImportCount;
        Supports16BitNormRaw = supports16BitNormRaw;
    }
}

/// <summary>
/// Declarative per-render <c>&lt;Video&gt;</c> property snapshot reconciled zero-GC by <see cref="VideoSlotTable"/>.
/// </summary>
public readonly struct VideoProps
{
    /// <summary>Media source URI, local file path, or synthetic pattern (<c>synthetic://nv12</c>, <c>synthetic://p010</c>).</summary>
    public readonly string? Source;

    /// <summary>Optional imperative playback controller bound via <c>Controller="@_ctrl"</c>.</summary>
    public readonly IVideoController? Controller;

    /// <summary>True when playback should run on vsync; false pauses cleanly at 0.0% idle CPU.</summary>
    public readonly bool Playing;

    /// <summary>True to mute audio output.</summary>
    public readonly bool Muted;

    /// <summary>True to loop seamlessly upon reaching end of stream.</summary>
    public readonly bool Loop;

    /// <summary>Normalized linear audio volume in <c>[0, 1]</c>.</summary>
    public readonly float Volume;

    /// <summary>Playback rate multiplier (default <c>1.0</c>).</summary>
    public readonly float PlaybackRate;

    /// <summary>
    /// When <c>true</c>, automatically switches this <c>&lt;Video&gt;</c> to <c>&lt;NativeHost&gt;</c>
    /// hardware-protected underlay mode (FairPlay / Widevine L1 / PlayReady) with transparent hole punching.
    /// </summary>
    public readonly bool DrmProtected;

    /// <summary>Creates a <see cref="VideoProps"/> snapshot.</summary>
    public VideoProps(
        string? source = null,
        IVideoController? controller = null,
        bool playing = false,
        bool muted = false,
        bool loop = false,
        float volume = 1f,
        float playbackRate = 1f,
        bool drmProtected = false)
    {
        Source = source;
        Controller = controller;
        Playing = playing;
        Muted = muted;
        Loop = loop;
        Volume = Math.Clamp(float.IsFinite(volume) ? volume : 1f, 0f, 1f);
        PlaybackRate = float.IsFinite(playbackRate) && playbackRate > 0f ? playbackRate : 1f;
        DrmProtected = drmProtected;
    }
}
