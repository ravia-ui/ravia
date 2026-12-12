using System.Runtime.InteropServices;

namespace Ravia;

/// <summary>Compressed GPU texture block format matching <c>ravia_native::abi::RaviaCompressedTextureFormat</c>.</summary>
public enum CompressedTextureFormat : uint
{
    /// <summary>Uncompressed straight-alpha <c>RGBA8</c>.</summary>
    Rgba8 = 0,

    /// <summary><c>BC7</c> 4×4 block-compressed RGBA.</summary>
    Bc7 = 1,

    /// <summary><c>ASTC 4×4</c> block-compressed RGBA.</summary>
    Astc4x4 = 2,

    /// <summary><c>ASTC 6×6</c> block-compressed RGBA.</summary>
    Astc6x6 = 3,

    /// <summary><c>ASTC 8×8</c> block-compressed RGBA.</summary>
    Astc8x8 = 4,
}

/// <summary>Blittable summary metadata for a decoded multi-frame animated image (GIF/APNG/WebP).</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct AnimatedImageMetadata : IEquatable<AnimatedImageMetadata>
{
    /// <summary>Natural canvas width in pixels.</summary>
    public readonly uint NaturalWidth;

    /// <summary>Natural canvas height in pixels.</summary>
    public readonly uint NaturalHeight;

    /// <summary>Decoded (possibly downsampled) frame width in pixels.</summary>
    public readonly uint DecodedWidth;

    /// <summary>Decoded (possibly downsampled) frame height in pixels.</summary>
    public readonly uint DecodedHeight;

    /// <summary>Total decoded frame count (<c>&gt;= 1</c>, capped at <c>256</c>).</summary>
    public readonly uint FrameCount;

    /// <summary>Loop count (<c>0</c> = infinite, <c>&gt; 0</c> = finite iterations).</summary>
    public readonly uint LoopCount;

    /// <summary>Constructs an <see cref="AnimatedImageMetadata"/>.</summary>
    public AnimatedImageMetadata(
        uint naturalWidth,
        uint naturalHeight,
        uint decodedWidth,
        uint decodedHeight,
        uint frameCount,
        uint loopCount)
    {
        NaturalWidth = naturalWidth;
        NaturalHeight = naturalHeight;
        DecodedWidth = decodedWidth;
        DecodedHeight = decodedHeight;
        FrameCount = frameCount;
        LoopCount = loopCount;
    }

    /// <inheritdoc />
    public bool Equals(AnimatedImageMetadata other) =>
        NaturalWidth == other.NaturalWidth &&
        NaturalHeight == other.NaturalHeight &&
        DecodedWidth == other.DecodedWidth &&
        DecodedHeight == other.DecodedHeight &&
        FrameCount == other.FrameCount &&
        LoopCount == other.LoopCount;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is AnimatedImageMetadata other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() =>
        HashCode.Combine(NaturalWidth, NaturalHeight, DecodedWidth, DecodedHeight, FrameCount, LoopCount);

    /// <summary>Value equality.</summary>
    public static bool operator ==(AnimatedImageMetadata left, AnimatedImageMetadata right) => left.Equals(right);

    /// <summary>Value inequality.</summary>
    public static bool operator !=(AnimatedImageMetadata left, AnimatedImageMetadata right) => !left.Equals(right);
}

/// <summary>Blittable per-frame timing and dimensions for a decoded animated image.</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct AnimatedImageFrameInfo : IEquatable<AnimatedImageFrameInfo>
{
    /// <summary>Normalized display duration in milliseconds (<c>&gt;= 16</c>).</summary>
    public readonly uint DelayMs;

    /// <summary>Frame width in pixels.</summary>
    public readonly uint Width;

    /// <summary>Frame height in pixels.</summary>
    public readonly uint Height;

    /// <summary>Constructs an <see cref="AnimatedImageFrameInfo"/>.</summary>
    public AnimatedImageFrameInfo(uint delayMs, uint width, uint height)
    {
        DelayMs = delayMs;
        Width = width;
        Height = height;
    }

    /// <inheritdoc />
    public bool Equals(AnimatedImageFrameInfo other) =>
        DelayMs == other.DelayMs && Width == other.Width && Height == other.Height;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is AnimatedImageFrameInfo other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(DelayMs, Width, Height);

    /// <summary>Value equality.</summary>
    public static bool operator ==(AnimatedImageFrameInfo left, AnimatedImageFrameInfo right) => left.Equals(right);

    /// <summary>Value inequality.</summary>
    public static bool operator !=(AnimatedImageFrameInfo left, AnimatedImageFrameInfo right) => !left.Equals(right);
}

/// <summary>Blittable metadata for a decoded block-compressed (<c>KTX2</c>/<c>DDS</c>) texture.</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct CompressedImageMetadata : IEquatable<CompressedImageMetadata>
{
    /// <summary>Logical unpadded width in pixels.</summary>
    public readonly uint NaturalWidth;

    /// <summary>Logical unpadded height in pixels.</summary>
    public readonly uint NaturalHeight;

    /// <summary>Block-aligned physical GPU texture width in pixels.</summary>
    public readonly uint PhysicalWidth;

    /// <summary>Block-aligned physical GPU texture height in pixels.</summary>
    public readonly uint PhysicalHeight;

    /// <summary>Compressed block format.</summary>
    public readonly CompressedTextureFormat Format;

    /// <summary>Constructs a <see cref="CompressedImageMetadata"/>.</summary>
    public CompressedImageMetadata(
        uint naturalWidth,
        uint naturalHeight,
        uint physicalWidth,
        uint physicalHeight,
        CompressedTextureFormat format)
    {
        NaturalWidth = naturalWidth;
        NaturalHeight = naturalHeight;
        PhysicalWidth = physicalWidth;
        PhysicalHeight = physicalHeight;
        Format = format;
    }

    /// <inheritdoc />
    public bool Equals(CompressedImageMetadata other) =>
        NaturalWidth == other.NaturalWidth &&
        NaturalHeight == other.NaturalHeight &&
        PhysicalWidth == other.PhysicalWidth &&
        PhysicalHeight == other.PhysicalHeight &&
        Format == other.Format;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is CompressedImageMetadata other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() =>
        HashCode.Combine(NaturalWidth, NaturalHeight, PhysicalWidth, PhysicalHeight, Format);

    /// <summary>Value equality.</summary>
    public static bool operator ==(CompressedImageMetadata left, CompressedImageMetadata right) => left.Equals(right);

    /// <summary>Value inequality.</summary>
    public static bool operator !=(CompressedImageMetadata left, CompressedImageMetadata right) => !left.Equals(right);
}

/// <summary>
/// Optional extension interface implemented by <c>Ravia.Gpu.RaviaGpuContext</c> (and test fakes)
/// providing animated GIF/APNG/WebP decoding, in-place Tier-2 frame staging, and block-compressed
/// (<c>KTX2</c>/<c>DDS</c> <c>BC7</c>/<c>ASTC</c>) texture decoding and upload.
/// </summary>
public interface IAnimatedImageDecoderBackend
{
    /// <summary>Fast header sniffer returning <c>true</c> for multi-frame GIF, APNG, or animated WebP.</summary>
    bool IsAnimatedImage(ReadOnlySpan<byte> encodedBytes);

    /// <summary>Fast header sniffer returning <c>true</c> for <c>KTX2</c> or <c>DDS</c> compressed textures.</summary>
    bool IsCompressedTexture(ReadOnlySpan<byte> encodedBytes);

    /// <summary>Decodes an animated GIF/APNG/WebP off-thread into an owned native pointer.</summary>
    bool TryDecodeAnimatedOffThread(
        ReadOnlySpan<byte> encodedBytes,
        uint maxWidthPx,
        uint maxHeightPx,
        uint maxEdgePx,
        out nint animatedPtr,
        out AnimatedImageMetadata metadata);

    /// <summary>Frees a native animated image pointer returned by <see cref="TryDecodeAnimatedOffThread"/>.</summary>
    void FreeAnimated(nint animatedPtr);

    /// <summary>Queries per-frame delay and pixel dimensions for <paramref name="frameIndex"/>.</summary>
    bool TryGetAnimatedFrameInfo(nint animatedPtr, uint frameIndex, out AnimatedImageFrameInfo info);

    /// <summary>
    /// UI-thread only: stages frame <paramref name="frameIndex"/> as a forced Tier-2 standalone texture
    /// (when <paramref name="existingHandle"/> is invalid) or updates <paramref name="existingHandle"/> in place.
    /// </summary>
    bool TryStageAnimatedFrameOnUiThread(
        nint animatedPtr,
        uint frameIndex,
        ImageHandle existingHandle,
        out ImageHandle handle);

    /// <summary>Parses a <c>KTX2</c> or <c>DDS</c> compressed texture payload off-thread.</summary>
    bool TryDecodeCompressedOffThread(
        ReadOnlySpan<byte> encodedBytes,
        out nint compressedPtr,
        out CompressedImageMetadata metadata);

    /// <summary>Frees an unstaged native compressed texture pointer.</summary>
    void FreeCompressed(nint compressedPtr);

    /// <summary>UI-thread only: consumes <paramref name="compressedPtr"/> and stages it for direct GPU upload.</summary>
    bool TryStageCompressedOnUiThread(nint compressedPtr, out ImageHandle handle);

    /// <summary>UI-thread only: stages caller-owned straight-alpha RGBA8 pixels directly without managed LOH copies.</summary>
    bool TryStageRawRgba8OnUiThread(
        ReadOnlySpan<byte> rgba8,
        uint width,
        uint height,
        out ImageHandle handle);

    /// <summary>UI-thread only: updates an existing standalone RGBA8 texture handle in place.</summary>
    bool TryUpdateRgba8OnUiThread(
        ImageHandle handle,
        ReadOnlySpan<byte> rgba8,
        uint width,
        uint height);

    /// <summary>
    /// UI-thread only: drains permanently failed GPU image handles (e.g., unsupported compressed
    /// texture format or oversized texture) into <paramref name="destination"/> (0 B GC).
    /// </summary>
    int DrainFailedImages(Span<ImageHandle> destination);
}

/// <summary>
/// Thread-safe platform decoder hook (e.g., Android <c>ImageDecoder</c> for HEIC/AVIF) writing
/// straight-alpha <c>RGBA8</c> pixels directly into unmanaged <see cref="NativeMemory"/> (0 B managed LOH).
/// </summary>
public interface IPlatformImageDecoderHook
{
    /// <summary>
    /// Attempts to decode <paramref name="encodedBytes"/> off-thread into an unmanaged <see cref="NativeMemory.Alloc(nuint)"/>
    /// RGBA8 buffer owned by the caller (caller frees <paramref name="unmanagedRgbaPtr"/> with <see cref="NativeMemory.Free"/>).
    /// </summary>
    bool TryDecodeToUnmanagedRgba8(
        ReadOnlySpan<byte> encodedBytes,
        uint maxWidthPx,
        uint maxHeightPx,
        uint maxEdgePx,
        out nint unmanagedRgbaPtr,
        out int byteLength,
        out DecodedImageMetadata metadata);
}
