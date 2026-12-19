using System.Runtime.InteropServices;

namespace Ravia.Gpu;

/// <summary>
/// CPU pixel buffer channel order and alpha convention (<c>M14</c> <c>SW2</c>),
/// matching Rust <c>abi_m14::CPU_PIXEL_FORMAT_*</c> verbatim.
/// </summary>
public enum RaviaCpuPixelFormat : uint
{
    /// <summary>Premultiplied <c>RGBA8</c> (<c>tiny-skia</c> native order).</summary>
    Rgba8Premul = 0u,

    /// <summary>Premultiplied <c>BGRA8</c> (native Apple CoreGraphics/Quartz fast path).</summary>
    Bgra8Premul = 1u,

    /// <summary>Straight (unpremultiplied) <c>RGBA8</c> (PNG / golden-test parity).</summary>
    Rgba8Straight = 2u,
}

/// <summary>
/// CPU pixel buffer color space (<c>M14</c> <c>SW2</c>), matching Rust <c>abi_m14::CPU_COLOR_SPACE_*</c>.
/// </summary>
public enum RaviaCpuColorSpace : uint
{
    /// <summary>Perceptual sRGB color space.</summary>
    Srgb = 0u,
}

/// <summary>
/// Native renderer capability flags reported by <c>ravia_renderer_query_capabilities</c>.
/// </summary>
[Flags]
public enum RaviaNativeRendererCapabilityFlags : uint
{
    /// <summary>No capabilities reported.</summary>
    None = 0u,

    /// <summary>Built-in CPU software renderer module is compiled into <c>ravia_native</c>.</summary>
    SoftwareCompiled = 1u << 0,

    /// <summary>Hardware GPU adapter probing is compiled in.</summary>
    HardwareProbeSupported = 1u << 1,

    /// <summary>System software GPU adapter probing is compiled in.</summary>
    SystemSoftwareProbeSupported = 1u << 2,
}

/// <summary>
/// Bitflags on <see cref="RaviaAdapterAttemptInfo.Flags"/> matching Rust <c>abi_m14::ADAPTER_ATTEMPT_FLAG_*</c>.
/// </summary>
[Flags]
public enum RaviaAdapterAttemptFlags : uint
{
    /// <summary>No attempt flags set.</summary>
    None = 0u,

    /// <summary>The adapter/device attempt succeeded.</summary>
    Succeeded = 1u << 0,

    /// <summary>The attempted adapter was a <c>wgpu</c> fallback (system software) adapter.</summary>
    FallbackAdapter = 1u << 1,
}

/// <summary>
/// Blittable native renderer capability report (<c>24</c> bytes, align <c>4</c>) matching Rust
/// <c>abi_m14::RaviaNativeRendererCapabilities</c>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct RaviaNativeRendererCapabilities : IEquatable<RaviaNativeRendererCapabilities>
{
    /// <summary>Current C-ABI version (<c>1</c>).</summary>
    public readonly uint AbiVersion;

    /// <summary>Capability bitflags.</summary>
    public readonly RaviaNativeRendererCapabilityFlags Flags;

    /// <summary>Maximum supported CPU framebuffer width in physical pixels (<c>16384</c>).</summary>
    public readonly uint MaxCpuWidth;

    /// <summary>Maximum supported CPU framebuffer height in physical pixels (<c>16384</c>).</summary>
    public readonly uint MaxCpuHeight;

    /// <summary>Maximum supported single CPU framebuffer allocation in MiB (<c>128</c>).</summary>
    public readonly uint MaxCpuBufferMiB;

    /// <summary>Default bounded CPU image cache budget in MiB (<c>48</c>).</summary>
    public readonly uint DefaultCpuImageCacheMiB;

    /// <summary>True when Ravia's built-in CPU software renderer is compiled into the native library.</summary>
    public bool IsSoftwareCompiled => (Flags & RaviaNativeRendererCapabilityFlags.SoftwareCompiled) != 0;

    /// <summary>True when hardware GPU probing is supported.</summary>
    public bool IsHardwareProbeSupported => (Flags & RaviaNativeRendererCapabilityFlags.HardwareProbeSupported) != 0;

    /// <summary>True when system software GPU adapter probing is supported.</summary>
    public bool IsSystemSoftwareProbeSupported => (Flags & RaviaNativeRendererCapabilityFlags.SystemSoftwareProbeSupported) != 0;

    /// <inheritdoc />
    public bool Equals(RaviaNativeRendererCapabilities other) =>
        AbiVersion == other.AbiVersion &&
        Flags == other.Flags &&
        MaxCpuWidth == other.MaxCpuWidth &&
        MaxCpuHeight == other.MaxCpuHeight &&
        MaxCpuBufferMiB == other.MaxCpuBufferMiB &&
        DefaultCpuImageCacheMiB == other.DefaultCpuImageCacheMiB;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is RaviaNativeRendererCapabilities other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() =>
        HashCode.Combine(AbiVersion, Flags, MaxCpuWidth, MaxCpuHeight, MaxCpuBufferMiB, DefaultCpuImageCacheMiB);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(RaviaNativeRendererCapabilities left, RaviaNativeRendererCapabilities right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(RaviaNativeRendererCapabilities left, RaviaNativeRendererCapabilities right) => !left.Equals(right);
}

/// <summary>
/// Blittable creation options for <c>ravia_software_create</c> (<c>24</c> bytes, align <c>8</c>) matching Rust
/// <c>abi_m14::RaviaSoftwareRendererOptions</c>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct RaviaSoftwareRendererOptions : IEquatable<RaviaSoftwareRendererOptions>
{
    /// <summary>Initial physical framebuffer width in pixels (<c>1..=16384</c>).</summary>
    public uint Width;

    /// <summary>Initial physical framebuffer height in pixels (<c>1..=16384</c>).</summary>
    public uint Height;

    /// <summary>Preferred native pixel buffer layout.</summary>
    public RaviaCpuPixelFormat PreferredFormat;

    /// <summary>Reserved flags (must be <c>0</c>).</summary>
    public uint Flags;

    /// <summary>Bounded CPU image cache byte budget (<c>0</c> selects default <c>48 MiB</c>).</summary>
    public ulong MaxImageCacheBytes;

    /// <inheritdoc />
    public readonly bool Equals(RaviaSoftwareRendererOptions other) =>
        Width == other.Width &&
        Height == other.Height &&
        PreferredFormat == other.PreferredFormat &&
        Flags == other.Flags &&
        MaxImageCacheBytes == other.MaxImageCacheBytes;

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is RaviaSoftwareRendererOptions other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() =>
        HashCode.Combine(Width, Height, PreferredFormat, Flags, MaxImageCacheBytes);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(RaviaSoftwareRendererOptions left, RaviaSoftwareRendererOptions right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(RaviaSoftwareRendererOptions left, RaviaSoftwareRendererOptions right) => !left.Equals(right);
}

/// <summary>
/// Blittable read-only view over a leased native CPU pixel buffer (<c>40</c> bytes, align <c>8</c>)
/// matching Rust <c>abi_m14::RaviaCpuPixelBufferView</c>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct RaviaCpuPixelBufferView : IEquatable<RaviaCpuPixelBufferView>
{
    /// <summary>Pointer to the first pixel byte; valid only while the enclosing <see cref="RaviaCpuPixelLease"/> is live.</summary>
    public readonly nint DataPtr;

    /// <summary>Total valid byte length (<c>&gt;= Height * StrideBytes</c>).</summary>
    public readonly nuint ByteLength;

    /// <summary>Physical framebuffer width in pixels.</summary>
    public readonly uint Width;

    /// <summary>Physical framebuffer height in pixels.</summary>
    public readonly uint Height;

    /// <summary>Row pitch in bytes (<c>&gt;= Width * 4</c>, 4-byte aligned).</summary>
    public readonly uint StrideBytes;

    /// <summary>Actual pixel layout of <see cref="DataPtr"/>.</summary>
    public readonly RaviaCpuPixelFormat PixelFormat;

    /// <summary>Color space of <see cref="DataPtr"/>.</summary>
    public readonly RaviaCpuColorSpace ColorSpace;

    /// <summary>Monotonic rendered frame generation (<c>&gt;= 1</c> after first render).</summary>
    public readonly uint Generation;

    /// <summary>Creates a <see cref="RaviaCpuPixelBufferView"/>.</summary>
    public RaviaCpuPixelBufferView(
        nint dataPtr,
        nuint byteLength,
        uint width,
        uint height,
        uint strideBytes,
        RaviaCpuPixelFormat pixelFormat,
        RaviaCpuColorSpace colorSpace,
        uint generation)
    {
        DataPtr = dataPtr;
        ByteLength = byteLength;
        Width = width;
        Height = height;
        StrideBytes = strideBytes;
        PixelFormat = pixelFormat;
        ColorSpace = colorSpace;
        Generation = generation;
    }

    /// <summary>
    /// True when the pointer, dimensions, stride, and byte length satisfy <see cref="CpuPixelBufferBounds"/>
    /// invariants using overflow-safe 64-bit arithmetic (0 B GC).
    /// </summary>
    public bool IsValid
    {
        get
        {
            if (DataPtr == 0 ||
                Width == 0 ||
                Height == 0 ||
                Width > CpuPixelBufferBounds.MaxDimension ||
                Height > CpuPixelBufferBounds.MaxDimension ||
                (StrideBytes & 3u) != 0u)
            {
                return false;
            }

            ulong minStride = (ulong)Width * 4UL;
            if (StrideBytes < minStride)
            {
                return false;
            }

            ulong requiredBytes = (ulong)Height * StrideBytes;
            return requiredBytes <= CpuPixelBufferBounds.MaxBufferBytes &&
                   (ulong)ByteLength >= requiredBytes;
        }
    }

    /// <inheritdoc />
    public bool Equals(RaviaCpuPixelBufferView other) =>
        DataPtr == other.DataPtr &&
        ByteLength == other.ByteLength &&
        Width == other.Width &&
        Height == other.Height &&
        StrideBytes == other.StrideBytes &&
        PixelFormat == other.PixelFormat &&
        ColorSpace == other.ColorSpace &&
        Generation == other.Generation;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is RaviaCpuPixelBufferView other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() =>
        HashCode.Combine(DataPtr, ByteLength, Width, Height, StrideBytes, PixelFormat, ColorSpace, Generation);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(RaviaCpuPixelBufferView left, RaviaCpuPixelBufferView right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(RaviaCpuPixelBufferView left, RaviaCpuPixelBufferView right) => !left.Equals(right);
}

/// <summary>
/// <c>wgpu::DeviceType</c> classification codes matching Rust <c>abi_m14</c> and
/// <c>gpu::adapter_select::WGPU_DEVICE_TYPE_*</c>.
/// </summary>
public enum RaviaWgpuDeviceType : uint
{
    /// <summary>Other or unknown adapter class.</summary>
    Other = 0,

    /// <summary>Integrated GPU sharing system memory (e.g., Apple Silicon, Intel/AMD iGPU).</summary>
    IntegratedGpu = 1,

    /// <summary>Discrete GPU with dedicated VRAM.</summary>
    DiscreteGpu = 2,

    /// <summary>Virtual or paravirtualized GPU.</summary>
    VirtualGpu = 3,

    /// <summary>CPU / system software rasterizer adapter (e.g., WARP, Lavapipe).</summary>
    Cpu = 4,
}

/// <summary>
/// Blittable per-attempt GPU adapter/device creation record (<c>32</c> bytes, align <c>4</c>)
/// matching Rust <c>abi_m14::RaviaAdapterAttemptInfo</c>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct RaviaAdapterAttemptInfo : IEquatable<RaviaAdapterAttemptInfo>
{
    /// <summary>Zero-based attempt index within the bounded startup budget.</summary>
    public readonly uint AttemptIndex;

    /// <summary>Backend kind attempted (matches <see cref="RaviaRendererBackendKind"/>).</summary>
    public readonly uint BackendKind;

    /// <summary>Failure stage (matches <see cref="RaviaRendererFailureStage"/>).</summary>
    public readonly uint FailureStage;

    /// <summary>Structured native status code.</summary>
    public readonly RaviaStatus Status;

    /// <summary><c>wgpu::DeviceType</c> code (<c>0=Other, 1=IntegratedGpu, 2=DiscreteGpu, 3=VirtualGpu, 4=Cpu</c>).</summary>
    public readonly uint WgpuDeviceType;

    /// <summary>PCI vendor ID (<c>0</c> if unavailable).</summary>
    public readonly uint VendorId;

    /// <summary>PCI device ID (<c>0</c> if unavailable).</summary>
    public readonly uint DeviceId;

    /// <summary>Attempt flags.</summary>
    public readonly RaviaAdapterAttemptFlags Flags;

    /// <summary>Typed <c>wgpu::DeviceType</c> classification for this attempted adapter.</summary>
    public RaviaWgpuDeviceType DeviceType => (RaviaWgpuDeviceType)WgpuDeviceType;

    /// <summary>Converts this C-ABI attempt record into a portable <see cref="RaviaRendererAttemptRecord"/> (0 B GC).</summary>
    public RaviaRendererAttemptRecord ToPortableRecord() => new(
        AttemptIndex: AttemptIndex,
        BackendKind: (RaviaRendererBackendKind)BackendKind,
        FailureStage: (RaviaRendererFailureStage)FailureStage,
        StatusCode: (uint)Status,
        Succeeded: (Flags & RaviaAdapterAttemptFlags.Succeeded) != 0,
        IsFallbackAdapter: (Flags & RaviaAdapterAttemptFlags.FallbackAdapter) != 0);

    /// <inheritdoc />
    public bool Equals(RaviaAdapterAttemptInfo other) =>
        AttemptIndex == other.AttemptIndex &&
        BackendKind == other.BackendKind &&
        FailureStage == other.FailureStage &&
        Status == other.Status &&
        WgpuDeviceType == other.WgpuDeviceType &&
        VendorId == other.VendorId &&
        DeviceId == other.DeviceId &&
        Flags == other.Flags;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is RaviaAdapterAttemptInfo other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() =>
        HashCode.Combine(AttemptIndex, BackendKind, FailureStage, Status, WgpuDeviceType, VendorId, DeviceId, Flags);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(RaviaAdapterAttemptInfo left, RaviaAdapterAttemptInfo right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(RaviaAdapterAttemptInfo left, RaviaAdapterAttemptInfo right) => !left.Equals(right);
}

/// <summary>
/// Blittable GPU startup selection summary (<c>24</c> bytes, align <c>4</c>) matching Rust
/// <c>abi_m14::RaviaGpuSelectionReport</c>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct RaviaGpuSelectionReport : IEquatable<RaviaGpuSelectionReport>
{
    /// <summary>Selected backend class (matches <see cref="RaviaRendererBackendKind"/>).</summary>
    public readonly uint SelectedBackendKind;

    /// <summary>Terminal failure stage (matches <see cref="RaviaRendererFailureStage"/>).</summary>
    public readonly uint FailureStage;

    /// <summary>Number of <see cref="RaviaAdapterAttemptInfo"/> entries written to the caller buffer.</summary>
    public readonly uint AttemptCount;

    /// <summary>Selected <c>wgpu::DeviceType</c> code (<c>0</c> on failure).</summary>
    public readonly uint SelectedWgpuDeviceType;

    /// <summary>Selected adapter vendor ID (<c>0</c> on failure).</summary>
    public readonly uint SelectedVendorId;

    /// <summary>Selected adapter device ID (<c>0</c> on failure).</summary>
    public readonly uint SelectedDeviceId;

    /// <summary>Typed selected backend kind.</summary>
    public RaviaRendererBackendKind SelectedBackend => (RaviaRendererBackendKind)SelectedBackendKind;

    /// <summary>Typed selected <c>wgpu::DeviceType</c> classification (<see cref="RaviaWgpuDeviceType.Other"/> on failure).</summary>
    public RaviaWgpuDeviceType SelectedDeviceType => (RaviaWgpuDeviceType)SelectedWgpuDeviceType;

    /// <summary>Typed terminal failure stage.</summary>
    public RaviaRendererFailureStage TerminalFailureStage => (RaviaRendererFailureStage)FailureStage;

    /// <inheritdoc />
    public bool Equals(RaviaGpuSelectionReport other) =>
        SelectedBackendKind == other.SelectedBackendKind &&
        FailureStage == other.FailureStage &&
        AttemptCount == other.AttemptCount &&
        SelectedWgpuDeviceType == other.SelectedWgpuDeviceType &&
        SelectedVendorId == other.SelectedVendorId &&
        SelectedDeviceId == other.SelectedDeviceId;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is RaviaGpuSelectionReport other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() =>
        HashCode.Combine(SelectedBackendKind, FailureStage, AttemptCount, SelectedWgpuDeviceType, SelectedVendorId, SelectedDeviceId);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(RaviaGpuSelectionReport left, RaviaGpuSelectionReport right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(RaviaGpuSelectionReport left, RaviaGpuSelectionReport right) => !left.Equals(right);
}

/// <summary>
/// Lane A pixel-producer seam for CPU software rendering (<c>M14</c> <c>SW2</c>), implemented by
/// <see cref="RaviaSoftwareRenderer"/> and deterministic test doubles.
/// </summary>
public interface ICpuPixelProducer : IDisposable
{
    /// <summary>Current physical framebuffer width in pixels.</summary>
    uint PhysicalWidth { get; }

    /// <summary>Current physical framebuffer height in pixels.</summary>
    uint PhysicalHeight { get; }

    /// <summary>Native pixel format produced by <see cref="AcquireFrameLease"/>.</summary>
    RaviaCpuPixelFormat NativePixelFormat { get; }

    /// <summary>Static backend identity and capability metadata for this producer.</summary>
    RaviaRendererInfo RendererInfo { get; }

    /// <summary>Resizes the reusable backing pixel buffer in-place.</summary>
    RaviaStatus Resize(uint physicalWidth, uint physicalHeight);

    /// <summary>Updates the stored <see cref="ThemePalette"/> used on subsequent renders.</summary>
    void SetTheme(in ThemePalette palette);

    /// <summary>Computes layout and renders <paramref name="arena"/> using the stored palette (0 B steady-state GC).</summary>
    RaviaStatus RenderFrame(RaviaGpuContext context, FrameArena arena, out RaviaRenderStats stats);

    /// <summary>Computes layout, updates <paramref name="palette"/>, and renders <paramref name="arena"/> (0 B steady-state GC).</summary>
    RaviaStatus RenderFrame(RaviaGpuContext context, FrameArena arena, in ThemePalette palette, out RaviaRenderStats stats);

    /// <summary>
    /// Acquires a zero-GC scoped read-only pixel lease (<see cref="RaviaCpuPixelLease"/>) over the most
    /// recently rendered frame. Caller MUST dispose <paramref name="lease"/> before the next render or resize.
    /// </summary>
    RaviaStatus AcquireFrameLease(out RaviaCpuPixelLease lease);

    /// <summary>Releases a lease token previously acquired via <see cref="AcquireFrameLease"/> (idempotent).</summary>
    void ReleaseFrameLease(ulong leaseToken);

    /// <summary>
    /// Copies the latest frame into <paramref name="rgbaOutput"/> as tightly packed straight sRGB <c>RGBA8</c>
    /// (or queries dimensions when <paramref name="rgbaOutput"/> is empty).
    /// </summary>
    RaviaStatus CopyRgba8Straight(Span<byte> rgbaOutput, out uint physicalWidth, out uint physicalHeight);

    /// <summary>Trims the bounded CPU image cache and records evicted handles back into <paramref name="context"/>.</summary>
    void TrimImageCache(RaviaGpuContext context, bool aggressive);

    /// <summary>Queries bounded CPU image cache telemetry when available.</summary>
    bool TryGetImageCacheStats(out RaviaImageCacheStats stats);
}

/// <summary>
/// Stack-only, zero-GC scoped pixel lease returned by <see cref="ICpuPixelProducer.AcquireFrameLease"/>.
/// Guarantees deterministic buffer release via <c>using</c> and prevents use-after-free during disposal.
/// </summary>
public ref struct RaviaCpuPixelLease
{
    private ICpuPixelProducer? _owner;
    private ulong _token;

    /// <summary>Creates a valid pixel lease bound to <paramref name="owner"/> and <paramref name="token"/>.</summary>
    public RaviaCpuPixelLease(ICpuPixelProducer owner, ulong token, scoped in RaviaCpuPixelBufferView view)
    {
        ArgumentNullException.ThrowIfNull(owner);
        _owner = owner;
        _token = token;
        View = view;
    }

    /// <summary>Borrowed read-only pixel buffer view (valid until <see cref="Dispose"/>).</summary>
    public RaviaCpuPixelBufferView View { get; }

    /// <summary>True while this lease is active and unreleased.</summary>
    public readonly bool IsValid => _owner is not null;

    /// <summary>Releases the borrowed pixel buffer back to its owning <see cref="ICpuPixelProducer"/> (0 B GC, idempotent).</summary>
    public void Dispose()
    {
        ICpuPixelProducer? owner = _owner;
        if (owner is null)
        {
            return;
        }

        ulong token = _token;
        _owner = null;
        _token = 0;
        owner.ReleaseFrameLease(token);
    }
}
