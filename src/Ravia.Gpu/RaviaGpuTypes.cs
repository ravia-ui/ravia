using System.Runtime.InteropServices;

namespace Ravia.Gpu;

/// <summary>Native OS window layer kind for <see cref="RaviaSurfaceDesc"/> (<c>M9.0</c> <c>D2</c>).</summary>
public enum RaviaSurfaceKind : uint
{
    /// <summary>Unspecified surface kind (rejected for live window surfaces).</summary>
    None = 0,

    /// <summary>macOS / iOS <c>CAMetalLayer*</c> handle (<c>NativeHandleSecondary == 0</c>).</summary>
    CoreAnimationLayer = 1,

    /// <summary>Android <c>ANativeWindow*</c> handle acquired from <c>SurfaceView</c> (<c>NativeHandleSecondary == 0</c>).</summary>
    AndroidNativeWindow = 2,

    /// <summary>Windows Win32 surface (<c>Primary = HWND</c>, <c>Secondary = optional HINSTANCE</c>).</summary>
    Win32 = 3,

    /// <summary>Linux Wayland surface (<c>Primary = wl_surface*</c>, <c>Secondary = wl_display*</c>).</summary>
    Wayland = 4,

    /// <summary>Linux X11 surface (<c>Primary = unsigned 32-bit Xlib Window ID</c>, <c>Secondary = Display*</c>).</summary>
    X11 = 5,
}

/// <summary>
/// Borrowed, zero-GC two-slot native surface handle snapshot paired with its <see cref="RaviaSurfaceKind"/>
/// (<c>M9.0</c> <c>D2</c>, <c>M9.1A</c>).
/// </summary>
/// <remarks>
/// All native handles stored here are strictly borrowed for the lifetime of the owning
/// <see cref="RaviaGpuSurface"/>; native code never frees the host's window, layer, or display
/// handles. All static <c>From*</c> factories are pure, non-throwing, zero-allocation value
/// constructors; structural validation is exposed via <see cref="HasValidHandleShape"/> and
/// enforced again at the native FFI boundary before any <c>unsafe</c> handle conversion.
/// </remarks>
/// <param name="Kind">Native surface handle kind.</param>
/// <param name="Primary">Primary native handle (<c>CAMetalLayer*</c>, <c>ANativeWindow*</c>, <c>HWND</c>, <c>wl_surface*</c>, or unsigned 32-bit X11 <c>Window</c> XID).</param>
/// <param name="Secondary">Secondary native handle (<c>0</c> on Apple/Android, optional <c>HINSTANCE</c> on Win32, <c>wl_display*</c> on Wayland, <c>Display*</c> on X11).</param>
public readonly record struct RaviaNativeSurfaceHandle(
    RaviaSurfaceKind Kind,
    nint Primary,
    nint Secondary = 0)
{
    /// <summary>Creates a borrowed Apple <c>CAMetalLayer*</c> handle snapshot (<c>Secondary = 0</c>, non-throwing, 0 B GC).</summary>
    public static RaviaNativeSurfaceHandle FromCoreAnimationLayer(nint caMetalLayer) =>
        new(RaviaSurfaceKind.CoreAnimationLayer, caMetalLayer, 0);

    /// <summary>Creates a borrowed Android <c>ANativeWindow*</c> handle snapshot (<c>Secondary = 0</c>, non-throwing, 0 B GC).</summary>
    public static RaviaNativeSurfaceHandle FromAndroidNativeWindow(nint aNativeWindow) =>
        new(RaviaSurfaceKind.AndroidNativeWindow, aNativeWindow, 0);

    /// <summary>Creates a borrowed Windows Win32 <c>HWND</c> (+ optional <c>HINSTANCE</c>) handle snapshot (non-throwing, 0 B GC).</summary>
    public static RaviaNativeSurfaceHandle FromWin32(nint hwnd, nint hInstance = 0) =>
        new(RaviaSurfaceKind.Win32, hwnd, hInstance);

    /// <summary>Creates a borrowed Linux Wayland (<c>wl_surface*</c>, <c>wl_display*</c>) handle snapshot (non-throwing, 0 B GC).</summary>
    public static RaviaNativeSurfaceHandle FromWayland(nint wlSurface, nint wlDisplay) =>
        new(RaviaSurfaceKind.Wayland, wlSurface, wlDisplay);

    /// <summary>
    /// Creates a borrowed Linux X11 (<c>Window</c> XID, <c>Display*</c>) handle snapshot (non-throwing, 0 B GC).
    /// The <paramref name="x11WindowId"/> is stored as an unsigned integer XID and is never dereferenced.
    /// </summary>
    public static RaviaNativeSurfaceHandle FromX11(nuint x11WindowId, nint x11Display) =>
        new(RaviaSurfaceKind.X11, unchecked((nint)x11WindowId), x11Display);

    /// <summary>
    /// Returns <c>true</c> when <see cref="Kind"/>, <see cref="Primary"/>, and <see cref="Secondary"/>
    /// satisfy the frozen two-handle ABI shape rules (0 B GC; mirrors Rust <c>validate_surface_desc_shape</c>).
    /// </summary>
    public bool HasValidHandleShape => Kind switch
    {
        RaviaSurfaceKind.CoreAnimationLayer => Primary != 0 && Secondary == 0,
        RaviaSurfaceKind.AndroidNativeWindow => Primary != 0 && Secondary == 0,
        RaviaSurfaceKind.Win32 => Primary != 0,
        RaviaSurfaceKind.Wayland => Primary != 0 && Secondary != 0,
        RaviaSurfaceKind.X11 => unchecked((nuint)Primary) is >= 1u and <= uint.MaxValue && Secondary != 0,
        _ => false,
    };

    /// <summary>Builds a blittable <see cref="RaviaSurfaceDesc"/> from this handle snapshot and surface geometry (0 B GC).</summary>
    public RaviaSurfaceDesc ToSurfaceDesc(
        RaviaPresentMode presentMode,
        uint physicalWidth,
        uint physicalHeight,
        float dpiScale,
        RaviaSurfaceFlags flags = RaviaSurfaceFlags.None) =>
        new()
        {
            NativeHandlePrimary = Primary,
            NativeHandleSecondary = Secondary,
            Kind = Kind,
            PresentMode = presentMode,
            PhysicalWidth = physicalWidth,
            PhysicalHeight = physicalHeight,
            DpiScale = dpiScale,
            Flags = flags,
        };
}

/// <summary>Swapchain presentation mode.</summary>
public enum RaviaPresentMode : uint
{
    /// <summary>Display-synchronized VSync presentation (default interactive mode).</summary>
    FifoVsync = 0,

    /// <summary>Unthrottled immediate presentation (used by latency benchmarks / smoke checks).</summary>
    Immediate = 1,
}

/// <summary>Surface creation flags passed in <see cref="RaviaSurfaceDesc.Flags"/>.</summary>
[Flags]
public enum RaviaSurfaceFlags : uint
{
    /// <summary>Standard SDR swapchain configuration.</summary>
    None = 0u,

    /// <summary>Opt in to Extended Dynamic Range (<c>Rgba16Float</c> / HDR headroom) when supported by the OS and display.</summary>
    EnableEdr = 1u << 0,

    /// <summary>Request a system software GPU adapter (<c>wgpu</c> fallback, e.g., WARP/Lavapipe) during adapter selection.</summary>
    ForceSystemSoftwareAdapter = 1u << 1,

    /// <summary>Reject <c>wgpu::DeviceType::Cpu</c> adapters during hardware-only adapter selection.</summary>
    DisallowSystemSoftwareAdapter = 1u << 2,
}

/// <summary>
/// Blittable native surface creation descriptor (<c>40</c> bytes, align <c>8</c> on 64-bit targets;
/// <c>32</c> bytes, align <c>4</c> on 32-bit targets).
/// </summary>
/// <remarks>
/// Native handles in <see cref="NativeHandlePrimary"/> and <see cref="NativeHandleSecondary"/> are
/// strictly borrowed for the lifetime of the created <see cref="RaviaGpuSurface"/>; the host must
/// keep them alive until <see cref="RaviaGpuSurface.Dispose"/> returns. On X11
/// (<see cref="RaviaSurfaceKind.X11"/>), <see cref="NativeHandlePrimary"/> stores an unsigned 32-bit
/// XID (<c>1..=uint.MaxValue</c>) and is never dereferenced. If future real-display X11 validation
/// requires screen or visual metadata beyond these two slots, an explicitly versioned
/// <c>RaviaSurfaceDescV2</c> entrypoint will be introduced without altering this descriptor's layout.
/// </remarks>
[StructLayout(LayoutKind.Sequential)]
public struct RaviaSurfaceDesc
{
    /// <summary>Primary borrowed native handle (<c>CAMetalLayer*</c>, <c>ANativeWindow*</c>, <c>HWND</c>, <c>wl_surface*</c>, or 32-bit X11 <c>Window</c> XID).</summary>
    public nint NativeHandlePrimary;

    /// <summary>Secondary borrowed native handle (<c>0</c> on Apple/Android, optional <c>HINSTANCE</c> on Win32, <c>wl_display*</c> on Wayland, <c>Display*</c> on X11).</summary>
    public nint NativeHandleSecondary;

    /// <summary>Native surface handle kind.</summary>
    public RaviaSurfaceKind Kind;

    /// <summary>Initial presentation mode.</summary>
    public RaviaPresentMode PresentMode;

    /// <summary>Initial physical surface width in pixels.</summary>
    public uint PhysicalWidth;

    /// <summary>Initial physical surface height in pixels.</summary>
    public uint PhysicalHeight;

    /// <summary>Initial per-window DPI scale factor.</summary>
    public float DpiScale;

    /// <summary>Surface configuration bitflags (<see cref="RaviaSurfaceFlags"/>).</summary>
    public RaviaSurfaceFlags Flags;
}

/// <summary>
/// Telemetry returned by GPU render calls (<c>16</c> bytes, align <c>4</c>).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct RaviaRenderStats : IEquatable<RaviaRenderStats>
{
    /// <summary>Number of instanced GPU draw calls executed in the frame.</summary>
    public readonly uint DrawCalls;

    /// <summary>Total primitive instances submitted (shadows + quads + glyphs).</summary>
    public readonly uint InstanceCount;

    /// <summary>Number of glyph sprite instances submitted.</summary>
    public readonly uint GlyphCount;

    /// <summary>Approximate occupied bytes in the glyph atlas.</summary>
    public readonly uint AtlasUsedBytes;

    /// <summary>Creates a <see cref="RaviaRenderStats"/> snapshot.</summary>
    public RaviaRenderStats(uint drawCalls, uint instanceCount, uint glyphCount, uint atlasUsedBytes)
    {
        DrawCalls = drawCalls;
        InstanceCount = instanceCount;
        GlyphCount = glyphCount;
        AtlasUsedBytes = atlasUsedBytes;
    }

    /// <inheritdoc />
    public bool Equals(RaviaRenderStats other) =>
        DrawCalls == other.DrawCalls &&
        InstanceCount == other.InstanceCount &&
        GlyphCount == other.GlyphCount &&
        AtlasUsedBytes == other.AtlasUsedBytes;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is RaviaRenderStats other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(DrawCalls, InstanceCount, GlyphCount, AtlasUsedBytes);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(RaviaRenderStats left, RaviaRenderStats right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(RaviaRenderStats left, RaviaRenderStats right) => !left.Equals(right);
}

/// <summary>Image decoder backend selector passed to <c>ravia_image_decode</c>.</summary>
public enum RaviaImageDecoderMode : uint
{
    /// <summary>Prefer OS subsampled fast-path (<c>CGImageSource</c> on Apple) with pure Rust fallback.</summary>
    Auto = 0,

    /// <summary>Force pure Rust decoders (<c>png</c> / <c>zune-jpeg</c> / <c>image-webp</c>).</summary>
    PureRust = 1,
}

/// <summary>
/// Metadata returned by stateless <c>ravia_image_decode</c> (<c>16</c> bytes, align <c>4</c>).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct RaviaDecodedImageInfo : IEquatable<RaviaDecodedImageInfo>
{
    /// <summary>Original EXIF-oriented natural width in logical pixels.</summary>
    public readonly uint NaturalWidth;

    /// <summary>Original EXIF-oriented natural height in logical pixels.</summary>
    public readonly uint NaturalHeight;

    /// <summary>Decoded (possibly subsampled) pixel width ready for GPU upload.</summary>
    public readonly uint DecodedWidth;

    /// <summary>Decoded (possibly subsampled) pixel height ready for GPU upload.</summary>
    public readonly uint DecodedHeight;

    /// <inheritdoc />
    public bool Equals(RaviaDecodedImageInfo other) =>
        NaturalWidth == other.NaturalWidth &&
        NaturalHeight == other.NaturalHeight &&
        DecodedWidth == other.DecodedWidth &&
        DecodedHeight == other.DecodedHeight;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is RaviaDecodedImageInfo other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(NaturalWidth, NaturalHeight, DecodedWidth, DecodedHeight);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(RaviaDecodedImageInfo left, RaviaDecodedImageInfo right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(RaviaDecodedImageInfo left, RaviaDecodedImageInfo right) => !left.Equals(right);
}

/// <summary>
/// Telemetry returned by GPU image cache queries (<c>32</c> bytes, align <c>8</c>).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct RaviaImageCacheStats : IEquatable<RaviaImageCacheStats>
{
    /// <summary>Total resident GPU bytes (lazy shelf atlas when allocated + standalone textures).</summary>
    public readonly ulong ResidentBytes;

    /// <summary>Configured GPU image cache byte budget.</summary>
    public readonly ulong BudgetBytes;

    /// <summary>Number of tiles resident in the shared <c>2048×2048</c> shelf atlas.</summary>
    public readonly uint AtlasImageCount;

    /// <summary>Number of standalone <c>&gt; 256px</c> textures resident.</summary>
    public readonly uint StandaloneImageCount;

    /// <summary><c>1</c> when the lazy <c>2048×2048</c> shelf atlas is allocated; <c>0</c> when <c>1×1</c> placeholder.</summary>
    public readonly uint AtlasAllocated;

    /// <summary>Reserved alignment padding.</summary>
    public readonly uint Reserved;

    /// <summary>True when the lazy <c>2048×2048</c> shelf atlas is allocated on the GPU.</summary>
    public bool IsAtlasAllocated => AtlasAllocated != 0;

    /// <inheritdoc />
    public bool Equals(RaviaImageCacheStats other) =>
        ResidentBytes == other.ResidentBytes &&
        BudgetBytes == other.BudgetBytes &&
        AtlasImageCount == other.AtlasImageCount &&
        StandaloneImageCount == other.StandaloneImageCount &&
        AtlasAllocated == other.AtlasAllocated;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is RaviaImageCacheStats other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() =>
        HashCode.Combine(ResidentBytes, BudgetBytes, AtlasImageCount, StandaloneImageCount, AtlasAllocated);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(RaviaImageCacheStats left, RaviaImageCacheStats right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(RaviaImageCacheStats left, RaviaImageCacheStats right) => !left.Equals(right);
}

/// <summary>
/// Telemetry snapshot for lazy <c>0 B</c> dirty-RAM OS system-font fallback on a
/// <see cref="RaviaGpuContext"/> (<c>20</c> bytes, align <c>4</c>).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct RaviaFontFallbackStats : IEquatable<RaviaFontFallbackStats>
{
    /// <summary>Cumulative OS fallback queries issued on this context (<c>0</c> on ASCII-only startup).</summary>
    public readonly uint OsQueryCount;

    /// <summary>Number of lazily loaded OS fallback faces currently registered in native <c>fontdb</c>.</summary>
    public readonly uint LoadedFaceCount;

    /// <summary>Number of unmapped scalars currently stored in the bounded negative-lookup cache.</summary>
    public readonly uint NegativeCacheEntries;

    /// <summary>Number of distinct OS fallback font files currently mapped or buffered.</summary>
    public readonly uint MappedFileCount;

    /// <summary>Raw native enable flag (<c>1</c> when enabled, <c>0</c> when disabled).</summary>
    public readonly byte Enabled;

    private readonly byte _reserved0;
    private readonly byte _reserved1;
    private readonly byte _reserved2;

    /// <summary>Creates a <see cref="RaviaFontFallbackStats"/> snapshot.</summary>
    /// <param name="osQueryCount">Cumulative OS fallback queries issued.</param>
    /// <param name="loadedFaceCount">Loaded OS fallback faces currently active.</param>
    /// <param name="negativeCacheEntries">Entries in the bounded negative-lookup cache.</param>
    /// <param name="mappedFileCount">Distinct OS fallback font files mapped/buffered.</param>
    /// <param name="enabled"><c>true</c> when lazy OS fallback is enabled.</param>
    public RaviaFontFallbackStats(
        uint osQueryCount,
        uint loadedFaceCount,
        uint negativeCacheEntries,
        uint mappedFileCount,
        bool enabled)
    {
        OsQueryCount = osQueryCount;
        LoadedFaceCount = loadedFaceCount;
        NegativeCacheEntries = negativeCacheEntries;
        MappedFileCount = mappedFileCount;
        Enabled = enabled ? (byte)1 : (byte)0;
        _reserved0 = 0;
        _reserved1 = 0;
        _reserved2 = 0;
    }

    /// <summary>Returns <c>true</c> when lazy OS system-font fallback is enabled on this context.</summary>
    public bool IsEnabled => Enabled != 0;

    /// <inheritdoc />
    public bool Equals(RaviaFontFallbackStats other) =>
        OsQueryCount == other.OsQueryCount &&
        LoadedFaceCount == other.LoadedFaceCount &&
        NegativeCacheEntries == other.NegativeCacheEntries &&
        MappedFileCount == other.MappedFileCount &&
        Enabled == other.Enabled;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is RaviaFontFallbackStats other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() =>
        HashCode.Combine(OsQueryCount, LoadedFaceCount, NegativeCacheEntries, MappedFileCount, Enabled);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(RaviaFontFallbackStats left, RaviaFontFallbackStats right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(RaviaFontFallbackStats left, RaviaFontFallbackStats right) => !left.Equals(right);
}
