using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ravia.WebGpu;

/// <summary>
/// Configuration bounds for <see cref="RaviaWebGpuHost"/>'s glyph shelf (<c>binding(2)</c>),
/// premultiplied color-emoji shelf (<c>binding(6)</c>), image shelf (<c>binding(4)</c>), and
/// bounded standalone <c>GPUTexture</c> LRU pool (<c>group(1) binding(0)</c>).
/// </summary>
public sealed class WebGpuAtlasOptions
{
    /// <summary>Minimum allowed glyph or color-emoji shelf dimension in texels (<c>128</c>).</summary>
    public const int MinAtlasDimension = 128;

    /// <summary>Default immutable options enforcing the 72 MB total hard VRAM cap.</summary>
    public static WebGpuAtlasOptions Default { get; } = new();

    private int _initialGlyphAtlasDimension = 1024;
    private int _maxGlyphAtlasDimension = 2048;
    private int _initialColorEmojiAtlasDimension = 512;
    private int _maxColorEmojiAtlasDimension = 1024;
    private int _imageShelfDimension = 2048;
    private int _standaloneImageThresholdPx = 512;
    private long _maxStandaloneImageVramBytes = 48L * 1024 * 1024;
    private int _maxStandaloneImageCount = 64;
    private int _maxCachedGlyphEntries = 4096;
    private int _maxCanvasSurfaceCount = 16;
    private long _maxCanvasSurfaceVramBytes = 16L * 1024 * 1024;

    /// <summary>Initial monochrome <c>R8Unorm</c> glyph/icon shelf side length in texels (clamped <c>[128, 2048]</c>).</summary>
    public int InitialGlyphAtlasDimension
    {
        get => _initialGlyphAtlasDimension;
        init => _initialGlyphAtlasDimension = Math.Clamp(value, MinAtlasDimension, 2048);
    }

    /// <summary>Maximum monochrome <c>R8Unorm</c> glyph/icon shelf side length in texels (clamped <c>[128, 4096]</c>, default <c>2048</c> = 4 MB).</summary>
    public int MaxGlyphAtlasDimension
    {
        get => Math.Max(_maxGlyphAtlasDimension, _initialGlyphAtlasDimension);
        init => _maxGlyphAtlasDimension = Math.Clamp(value, MinAtlasDimension, 4096);
    }

    /// <summary>Initial premultiplied <c>RGBA8Unorm</c> color-emoji shelf side length in texels (clamped <c>[128, 1024]</c>).</summary>
    public int InitialColorEmojiAtlasDimension
    {
        get => _initialColorEmojiAtlasDimension;
        init => _initialColorEmojiAtlasDimension = Math.Clamp(value, MinAtlasDimension, 1024);
    }

    /// <summary>Maximum premultiplied <c>RGBA8Unorm</c> color-emoji shelf side length in texels (clamped <c>[128, 2048]</c>, default <c>1024</c> = 4 MB).</summary>
    public int MaxColorEmojiAtlasDimension
    {
        get => Math.Max(_maxColorEmojiAtlasDimension, _initialColorEmojiAtlasDimension);
        init => _maxColorEmojiAtlasDimension = Math.Clamp(value, MinAtlasDimension, 2048);
    }

    /// <summary>Straight-alpha <c>RGBA8Unorm</c> image shelf side length in texels (clamped <c>[256, 4096]</c>, default <c>2048</c> = 16 MB).</summary>
    public int ImageShelfDimension
    {
        get => _imageShelfDimension;
        init => _imageShelfDimension = Math.Clamp(value, 256, 4096);
    }

    /// <summary>Maximum width/height in pixels packed into <c>binding(4)</c> image shelf; larger images use <c>group(1)</c> standalone LRU (default <c>512</c>).</summary>
    public int StandaloneImageThresholdPx
    {
        get => _standaloneImageThresholdPx;
        init => _standaloneImageThresholdPx = Math.Clamp(value, 64, 2048);
    }

    /// <summary>Hard VRAM byte budget for <c>group(1) binding(0)</c> standalone textures (default <c>48 MB</c>).</summary>
    public long MaxStandaloneImageVramBytes
    {
        get => _maxStandaloneImageVramBytes;
        init => _maxStandaloneImageVramBytes = Math.Max(64L * 1024, value);
    }

    /// <summary>Hard texture count cap for <c>group(1) binding(0)</c> standalone textures (default <c>64</c>).</summary>
    public int MaxStandaloneImageCount
    {
        get => _maxStandaloneImageCount;
        init => _maxStandaloneImageCount = Math.Max(1, value);
    }

    /// <summary>Maximum C# cached glyph/icon metadata entries before LRU eviction (default <c>4096</c>).</summary>
    public int MaxCachedGlyphEntries
    {
        get => _maxCachedGlyphEntries;
        init => _maxCachedGlyphEntries = Math.Max(64, value);
    }

    /// <summary>Maximum cached 2D <c>&lt;Canvas&gt;</c> rasterized standalone surfaces before LRU eviction (clamped <c>[1, 128]</c>, default <c>16</c>).</summary>
    public int MaxCanvasSurfaceCount
    {
        get => _maxCanvasSurfaceCount;
        init => _maxCanvasSurfaceCount = Math.Clamp(value, 1, 128);
    }

    /// <summary>Hard VRAM byte budget for 2D <c>&lt;Canvas&gt;</c> rasterized standalone surfaces (min <c>256 KB</c>, default <c>16 MB</c>).</summary>
    public long MaxCanvasSurfaceVramBytes
    {
        get => _maxCanvasSurfaceVramBytes;
        init => _maxCanvasSurfaceVramBytes = Math.Max(256L * 1024, value);
    }

    /// <summary>Returns the effective initial glyph dimension clamped to <see cref="MaxGlyphAtlasDimension"/>.</summary>
    internal int EffectiveInitialGlyphDim => Math.Min(_initialGlyphAtlasDimension, MaxGlyphAtlasDimension);

    /// <summary>Returns the effective initial color-emoji dimension clamped to <see cref="MaxColorEmojiAtlasDimension"/>.</summary>
    internal int EffectiveInitialEmojiDim => Math.Min(_initialColorEmojiAtlasDimension, MaxColorEmojiAtlasDimension);
}

/// <summary>Style and shaping bitflags packed into <see cref="WebGpuGlyphKey.Flags"/>.</summary>
[Flags]
public enum WebGpuGlyphFlags : ushort
{
    /// <summary>Regular monochrome LTR text glyph.</summary>
    None = 0,

    /// <summary>Italic slant style.</summary>
    Italic = 1 << 0,

    /// <summary>Color emoji rasterized into premultiplied <c>binding(6)</c>.</summary>
    ColorEmoji = 1 << 1,

    /// <summary>Monochrome vector <c>&lt;Icon&gt;</c> rasterized via <c>Path2D</c> into <c>binding(2)</c>.</summary>
    Icon = 1 << 2,

    /// <summary>Tabular numerals (<c>tnum</c>) feature.</summary>
    TabularNums = 1 << 3,

    /// <summary>Right-to-Left shaped word run.</summary>
    Rtl = 1 << 4,
}

/// <summary>
/// Non-boxing 32-byte lookup key uniquely identifying a rasterized grapheme cluster,
/// complex-script word run, color emoji cluster, or monochrome vector icon (0 B GC).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct WebGpuGlyphKey : IEquatable<WebGpuGlyphKey>
{
    /// <summary>Low 64 bits of the 128-bit FNV-1a UTF-8 payload hash.</summary>
    public readonly ulong HashLo;

    /// <summary>High 64 bits of the 128-bit FNV-1a UTF-8 payload hash.</summary>
    public readonly ulong HashHi;

    /// <summary>Registered font family ID (<c>0</c> = system sans-serif) or icon viewBox quantization.</summary>
    public readonly ushort FontFamilyId;

    /// <summary>Quantized logical font size in 1/16 px (or icon physical width).</summary>
    public readonly ushort FontSizePx16;

    /// <summary>CSS font weight (e.g., 400, 700) or icon stroke width in 1/16 viewBox units.</summary>
    public readonly ushort FontWeight;

    /// <summary>Quantized DPI scale in 1/16 units (or icon physical height).</summary>
    public readonly ushort DpiScale16;

    /// <summary>Style/shaping/tier flags.</summary>
    public readonly WebGpuGlyphFlags Flags;

    /// <summary>Byte length of the hashed UTF-8 payload (collision guard).</summary>
    public readonly ushort PayloadLength;

    /// <summary>Reserved alignment padding.</summary>
    public readonly uint Reserved;

    /// <summary>Creates a <see cref="WebGpuGlyphKey"/>.</summary>
    public WebGpuGlyphKey(
        ulong hashLo,
        ulong hashHi,
        ushort fontFamilyId,
        ushort fontSizePx16,
        ushort fontWeight,
        ushort dpiScale16,
        WebGpuGlyphFlags flags,
        ushort payloadLength)
    {
        HashLo = hashLo;
        HashHi = hashHi;
        FontFamilyId = fontFamilyId;
        FontSizePx16 = fontSizePx16;
        FontWeight = fontWeight;
        DpiScale16 = dpiScale16;
        Flags = flags;
        PayloadLength = payloadLength;
        Reserved = 0u;
    }

    /// <summary>Computes a zero-GC 128-bit dual-seed FNV-1a hash over <paramref name="utf8"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void HashUtf8(ReadOnlySpan<byte> utf8, out ulong lo, out ulong hi)
    {
        ulong h1 = 14695981039346656037UL;
        ulong h2 = 0x9E3779B97F4A7C15UL;
        for (int i = 0; i < utf8.Length; i++)
        {
            byte b = utf8[i];
            h1 ^= b;
            h1 *= 1099511628211UL;
            h2 ^= (ulong)(b + 0xA5u);
            h2 *= 0x100000001B3UL;
            h2 = (h2 << 13) | (h2 >> 51);
        }

        lo = h1;
        hi = h2 ^ ((ulong)utf8.Length << 32);
    }

    /// <summary>Quantizes a positive float into unsigned Q12.4 (<c>1/16</c> units).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ushort Quantize16(float value)
    {
        if (!float.IsFinite(value) || value <= 0f) return 0;
        float scaled = MathF.Round(value * 16f);
        return scaled >= ushort.MaxValue ? ushort.MaxValue : (ushort)scaled;
    }

    /// <inheritdoc />
    public bool Equals(WebGpuGlyphKey other) =>
        HashLo == other.HashLo &&
        HashHi == other.HashHi &&
        FontFamilyId == other.FontFamilyId &&
        FontSizePx16 == other.FontSizePx16 &&
        FontWeight == other.FontWeight &&
        DpiScale16 == other.DpiScale16 &&
        Flags == other.Flags &&
        PayloadLength == other.PayloadLength;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is WebGpuGlyphKey other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        ulong mix = HashLo ^ (HashHi * 0x9E3779B97F4A7C15UL);
        mix ^= ((ulong)FontFamilyId << 48) | ((ulong)FontSizePx16 << 32) | ((ulong)FontWeight << 16) | DpiScale16;
        mix ^= ((ulong)Flags << 16) | PayloadLength;
        return (int)(mix ^ (mix >> 32));
    }

    /// <summary>Equality operator.</summary>
    public static bool operator ==(in WebGpuGlyphKey left, in WebGpuGlyphKey right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(in WebGpuGlyphKey left, in WebGpuGlyphKey right) => !left.Equals(right);
}

/// <summary>
/// Exact 48-byte blittable glyph/icon rasterization result written across <c>MemoryView</c>
/// by <c>ravia-webgpu.js</c> or <see cref="MockWebGpuBackend"/>. Stores integer texel coordinates
/// so shelf growth via <c>copyTextureToTexture</c> preserves all cached entries with 0 re-rasterizations.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct WebGpuGlyphMetrics
{
    /// <summary>Exact binary ABI size in bytes (<c>48</c>).</summary>
    public const int SizeBytes = 48;

    /// <summary>Flag bit 0: entry resides in premultiplied color-emoji <c>binding(6)</c>.</summary>
    public const uint FlagColorEmoji = 1u << 0;

    /// <summary>Flag bit 1: shelf grew via <c>copyTextureToTexture</c> (existing texel coords remain valid).</summary>
    public const uint FlagAtlasGrew = 1u << 1;

    /// <summary>Flag bit 2: shelf hit max dimension and reset with bumped <see cref="Generation"/>.</summary>
    public const uint FlagAtlasOverflowed = 1u << 2;

    /// <summary>Integer texel X origin in the shelf texture (offset 0).</summary>
    public ushort TexX;

    /// <summary>Integer texel Y origin in the shelf texture (offset 2).</summary>
    public ushort TexY;

    /// <summary>Rasterized bitmap width in physical texels (offset 4).</summary>
    public ushort WidthPx;

    /// <summary>Rasterized bitmap height in physical texels (offset 6).</summary>
    public ushort HeightPx;

    /// <summary>Horizontal bearing from pen origin to left bitmap edge in physical pixels (offset 8).</summary>
    public float BearingX;

    /// <summary>Vertical bearing from baseline to top bitmap edge in physical pixels (offset 12).</summary>
    public float BearingY;

    /// <summary>Logical horizontal advance in points (offset 16).</summary>
    public float AdvancePx;

    /// <summary>Font ascent above baseline in logical points (offset 20).</summary>
    public float AscentPx;

    /// <summary>Font descent below baseline in logical points (offset 24).</summary>
    public float DescentPx;

    /// <summary>Live shelf texture width in texels after packing (offset 28).</summary>
    public float AtlasWidthPx;

    /// <summary>Live shelf texture height in texels after packing (offset 32).</summary>
    public float AtlasHeightPx;

    /// <summary>Live shelf generation counter (offset 36).</summary>
    public uint Generation;

    /// <summary>Result status bitflags (<see cref="FlagColorEmoji"/>, <see cref="FlagAtlasGrew"/>, <see cref="FlagAtlasOverflowed"/>, offset 40).</summary>
    public uint Flags;

    /// <summary>Reserved alignment padding (offset 44).</summary>
    public uint Reserved;

    /// <summary>True when this entry resides in <c>binding(6)</c> premultiplied color-emoji atlas.</summary>
    public readonly bool IsColorEmoji => (Flags & FlagColorEmoji) != 0;

    /// <summary>True when max-dimension shelf overflow bumped <see cref="Generation"/>.</summary>
    public readonly bool AtlasOverflowed => (Flags & FlagAtlasOverflowed) != 0;
}

/// <summary>GPU texture storage tier assigned to a resident WebGPU image.</summary>
public enum WebGpuImageTier : byte
{
    /// <summary>Not resident on GPU.</summary>
    None = 0,

    /// <summary>Packed inside shared <c>@group(0) @binding(4)</c> straight-alpha image shelf.</summary>
    Shelf = 1,

    /// <summary>Bound via <c>@group(1) @binding(0)</c> straight-alpha standalone <c>GPUTexture</c>.</summary>
    Standalone = 2,

    /// <summary>Bound via <c>@group(1) @binding(0)</c> premultiplied standalone <c>GPUTexture</c>.</summary>
    PremultipliedStandalone = 3,
}

/// <summary>
/// Exact 32-byte blittable image upload result written across <c>MemoryView</c>
/// by <c>ravia-webgpu.js</c> or <see cref="MockWebGpuBackend"/>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct WebGpuImageUploadResult
{
    /// <summary>Exact binary ABI size in bytes (<c>32</c>).</summary>
    public const int SizeBytes = 32;

    /// <summary>Assigned <see cref="WebGpuImageTier"/> (offset 0).</summary>
    public uint Tier;

    /// <summary>Shelf texel X origin (0 for standalone, offset 4).</summary>
    public ushort TexX;

    /// <summary>Shelf texel Y origin (0 for standalone, offset 6).</summary>
    public ushort TexY;

    /// <summary>Uploaded texture width in pixels (offset 8).</summary>
    public ushort TexW;

    /// <summary>Uploaded texture height in pixels (offset 10).</summary>
    public ushort TexH;

    /// <summary>Normalized UV min X (offset 12).</summary>
    public float U0;

    /// <summary>Normalized UV min Y (offset 16).</summary>
    public float V0;

    /// <summary>Normalized UV max X (offset 20).</summary>
    public float U1;

    /// <summary>Normalized UV max Y (offset 24).</summary>
    public float V1;

    /// <summary>Packed shelf dimensions (<c>(width &amp; 0xFFFF) | ((height &amp; 0xFFFF) &lt;&lt; 16)</c>, offset 28).</summary>
    public uint AtlasDimPx;

    /// <summary>Decoded <see cref="WebGpuImageTier"/>.</summary>
    public readonly WebGpuImageTier ImageTier => Tier <= (uint)WebGpuImageTier.PremultipliedStandalone
        ? (WebGpuImageTier)Tier
        : WebGpuImageTier.None;
}

/// <summary>
/// Exact 12-byte blittable instanced draw-batch descriptor passed to <see cref="IWebGpuBackend"/>
/// so contiguous non-standalone instances stay in 1 draw call and standalone <c>@group(1)</c>
/// images switch bind groups only at run boundaries (0 B GC).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct WebGpuDrawBatch : IEquatable<WebGpuDrawBatch>
{
    /// <summary>Exact binary ABI size in bytes (<c>12</c>).</summary>
    public const int SizeBytes = 12;

    /// <summary>First instance index in the submitted instance buffer.</summary>
    public uint FirstInstance;

    /// <summary>Number of contiguous instances in this draw run.</summary>
    public uint InstanceCount;

    /// <summary>Standalone image ID bound to <c>@group(1) @binding(0)</c> (<c>0</c> = fallback/shelf batch).</summary>
    public uint StandaloneImageId;

    /// <summary>Creates a <see cref="WebGpuDrawBatch"/>.</summary>
    public WebGpuDrawBatch(uint firstInstance, uint instanceCount, uint standaloneImageId)
    {
        FirstInstance = firstInstance;
        InstanceCount = instanceCount;
        StandaloneImageId = standaloneImageId;
    }

    /// <inheritdoc />
    public readonly bool Equals(WebGpuDrawBatch other) =>
        FirstInstance == other.FirstInstance &&
        InstanceCount == other.InstanceCount &&
        StandaloneImageId == other.StandaloneImageId;

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is WebGpuDrawBatch other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() => HashCode.Combine(FirstInstance, InstanceCount, StandaloneImageId);
}

/// <summary>Read-only diagnostic snapshot of WebGPU glyph, color-emoji, and image VRAM state.</summary>
public readonly record struct WebGpuAtlasMetrics(
    int GlyphEntryCount,
    uint GlyphAtlasGeneration,
    uint ColorEmojiAtlasGeneration,
    int GlyphAtlasWidthPx,
    int GlyphAtlasHeightPx,
    int ColorEmojiAtlasWidthPx,
    int ColorEmojiAtlasHeightPx,
    int ImageShelfSlotCount,
    int StandaloneImageCount,
    long StandaloneImageVramBytes,
    int TotalImageEvictions,
    int TotalGlyphRasterizations);

/// <summary>Read-only diagnostic snapshot of bounded 2D <c>&lt;Canvas&gt;</c> standalone surface cache state.</summary>
public readonly record struct WebGpuCanvasSurfaceMetrics(
    int ActiveSurfaceCount,
    long SurfaceVramBytes,
    int TotalRasterizations,
    int TotalCacheHits,
    int TotalEvictions);

/// <summary>
/// Blittable snapshot describing the visually-hidden browser <c>&lt;input&gt;</c>/<c>&lt;textarea&gt;</c>
/// IME proxy state synchronized from the focused Ravia <c>&lt;TextInput&gt;</c>/<c>&lt;TextArea&gt;</c> (0 B GC).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct WebGpuImeOverlayState : IEquatable<WebGpuImeOverlayState>
{
    /// <summary>True when a Ravia text input holds focus and the hidden browser IME proxy should be active.</summary>
    public readonly bool IsVisible;

    /// <summary>True when the focused editor is multiline (<c>&lt;TextArea&gt;</c>).</summary>
    public readonly bool IsMultiline;

    /// <summary>True when the focused editor is masked (<c>IsPassword</c>).</summary>
    public readonly bool IsPassword;

    /// <summary>True when the focused editor is read-only.</summary>
    public readonly bool IsReadOnly;

    /// <summary>True while an uncommitted IME preedit composition is active.</summary>
    public readonly bool HasMarkedText;

    /// <summary>Owning component ID of the focused text input (<c>0</c> when inactive).</summary>
    public readonly uint ComponentId;

    /// <summary>Stable key of the focused text input (<c>0</c> when inactive).</summary>
    public readonly uint StableKey;

    /// <summary>Logical caret/candidate-window anchor X relative to the WebGPU canvas top-left.</summary>
    public readonly float CaretX;

    /// <summary>Logical caret/candidate-window anchor Y relative to the WebGPU canvas top-left.</summary>
    public readonly float CaretY;

    /// <summary>Logical caret/marked-range width in CSS pixels.</summary>
    public readonly float CaretWidth;

    /// <summary>Logical caret/line height in CSS pixels.</summary>
    public readonly float CaretHeight;

    /// <summary>Active UTF-16 selection start index.</summary>
    public readonly int SelectionStartUtf16;

    /// <summary>Active UTF-16 selection length.</summary>
    public readonly int SelectionLengthUtf16;

    /// <summary>Logical font size in CSS pixels (clamped to <c>&gt;= 16px</c> in JS on touch devices to prevent Safari zoom).</summary>
    public readonly float FontSizePx;

    /// <summary>Creates a <see cref="WebGpuImeOverlayState"/>.</summary>
    public WebGpuImeOverlayState(
        bool isVisible,
        bool isMultiline,
        bool isPassword,
        bool isReadOnly,
        bool hasMarkedText,
        uint componentId,
        uint stableKey,
        float caretX,
        float caretY,
        float caretWidth,
        float caretHeight,
        int selectionStartUtf16,
        int selectionLengthUtf16,
        float fontSizePx = 14f)
    {
        IsVisible = isVisible;
        IsMultiline = isMultiline;
        IsPassword = isPassword;
        IsReadOnly = isReadOnly;
        HasMarkedText = hasMarkedText;
        ComponentId = componentId;
        StableKey = stableKey;
        CaretX = caretX;
        CaretY = caretY;
        CaretWidth = caretWidth;
        CaretHeight = caretHeight;
        SelectionStartUtf16 = selectionStartUtf16;
        SelectionLengthUtf16 = selectionLengthUtf16;
        FontSizePx = fontSizePx;
    }

    /// <summary>Compares two IME overlay snapshots with an epsilon tolerance on caret geometry to suppress redundant DOM syncs.</summary>
    public bool Equals(in WebGpuImeOverlayState other, float caretEpsilon = 0.5f)
    {
        if (IsVisible != other.IsVisible)
        {
            return false;
        }

        if (!IsVisible)
        {
            return true;
        }

        return IsMultiline == other.IsMultiline &&
               IsPassword == other.IsPassword &&
               IsReadOnly == other.IsReadOnly &&
               HasMarkedText == other.HasMarkedText &&
               ComponentId == other.ComponentId &&
               StableKey == other.StableKey &&
               SelectionStartUtf16 == other.SelectionStartUtf16 &&
               SelectionLengthUtf16 == other.SelectionLengthUtf16 &&
               MathF.Abs(CaretX - other.CaretX) <= caretEpsilon &&
               MathF.Abs(CaretY - other.CaretY) <= caretEpsilon &&
               MathF.Abs(CaretWidth - other.CaretWidth) <= caretEpsilon &&
               MathF.Abs(CaretHeight - other.CaretHeight) <= caretEpsilon &&
               MathF.Abs(FontSizePx - other.FontSizePx) <= 0.25f;
    }

    /// <inheritdoc />
    public bool Equals(WebGpuImeOverlayState other) => Equals(in other, caretEpsilon: 0f);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is WebGpuImeOverlayState other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        HashCode hc = default;
        hc.Add(IsVisible);
        hc.Add(IsMultiline);
        hc.Add(IsPassword);
        hc.Add(IsReadOnly);
        hc.Add(HasMarkedText);
        hc.Add(ComponentId);
        hc.Add(StableKey);
        hc.Add(CaretX);
        hc.Add(CaretY);
        hc.Add(CaretWidth);
        hc.Add(CaretHeight);
        hc.Add(SelectionStartUtf16);
        hc.Add(SelectionLengthUtf16);
        hc.Add(FontSizePx);
        return hc.ToHashCode();
    }

    /// <summary>Value equality.</summary>
    public static bool operator ==(in WebGpuImeOverlayState left, in WebGpuImeOverlayState right) => left.Equals(right);

    /// <summary>Value inequality.</summary>
    public static bool operator !=(in WebGpuImeOverlayState left, in WebGpuImeOverlayState right) => !left.Equals(right);
}
