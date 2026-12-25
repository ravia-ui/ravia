using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Ravia.Three.Interop;

/// <summary>
/// Status codes returned by the <c>ravia_three_renderer_*</c> exports (the subset of the engine's
/// <c>RaviaStatus</c> they can produce; values match the native enum).
/// </summary>
internal enum ThreeNativeStatus : uint
{
    /// <summary>The call succeeded.</summary>
    Ok = 0,

    /// <summary>A handle was misaligned or otherwise invalid.</summary>
    InvalidArgument = 1,

    /// <summary>A required pointer or handle was null.</summary>
    NullPointer = 2,

    /// <summary>The bytes are not UTF-8.</summary>
    InvalidUtf8 = 8,

    /// <summary>An image does not fit its target.</summary>
    ImageTooLarge = 10,

    /// <summary>The device cannot run the renderer.</summary>
    Unsupported = 16,

    /// <summary>A staging request exceeded its allocation.</summary>
    BudgetExceeded = 14,

    /// <summary>No import path supports this frame.</summary>
    UnsupportedFormat = 15,

    /// <summary>A Rust panic was caught at the FFI boundary.</summary>
    InternalPanic = 255,
}

/// <summary>
/// Zero-GC <c>[LibraryImport("ravia_native")]</c> bindings for the three-flavour engine's renderer exports
/// (<c>ravia_native</c> built with <c>--features three</c>). The default engine lacks these symbols: under JIT
/// a call throws <see cref="EntryPointNotFoundException"/>; under NativeAOT and on iOS the link fails.
/// </summary>
internal static partial class ThreeNative
{
    private const string LibraryName = "ravia_native";

    static ThreeNative()
    {
        // On iOS the engine is a static library linked into the app, like Ravia.Gpu's NativeMethods resolver.
        if (OperatingSystem.IsIOS())
        {
            NativeLibrary.SetDllImportResolver(typeof(ThreeNative).Assembly, ResolveIosStaticLibrary);
        }
    }

    [ExcludeFromCodeCoverage]
    private static nint ResolveIosStaticLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath) =>
        string.Equals(libraryName, LibraryName, StringComparison.Ordinal)
            ? NativeLibrary.GetMainProgramHandle()
            : nint.Zero;

    /// <summary>Creates a native 3D renderer and writes its opaque handle to <paramref name="renderer"/>.</summary>
    [LibraryImport(LibraryName, EntryPoint = "ravia_three_renderer_create")]
    internal static partial ThreeNativeStatus Create(out nint renderer);

    /// <summary>
    /// Releases a renderer handle. A viewport it is attached to keeps rendering it until detached.
    /// </summary>
    [LibraryImport(LibraryName, EntryPoint = "ravia_three_renderer_destroy")]
    internal static partial ThreeNativeStatus Destroy(nint renderer);

    /// <summary>Sets the renderer's linear RGBA clear color. Thread-safe.</summary>
    [LibraryImport(LibraryName, EntryPoint = "ravia_three_renderer_set_clear_color")]
    internal static partial ThreeNativeStatus SetClearColor(nint renderer, float r, float g, float b, float a);

    /// <summary>
    /// Flushes one <c>renderer.render(scene, camera)</c> frame (plan F1b §6.1). Every pointer in
    /// <paramref name="desc"/> is read only during the call. Thread-safe.
    /// </summary>
    [LibraryImport(LibraryName, EntryPoint = "ravia_three_renderer_submit")]
    internal static unsafe partial ThreeNativeStatus Submit(nint renderer, RaviaThreeFrameDesc* desc);

    /// <summary>Writes the byte sizes of the native flush structs (ABI parity check).</summary>
    [LibraryImport(LibraryName, EntryPoint = "ravia_three_abi_sizes")]
    internal static unsafe partial ThreeNativeStatus AbiSizes(RaviaThreeAbiSizes* sizes);

    /// <summary>
    /// Sets the process-wide scene-target budget in bytes, shared first come, first served by every renderer
    /// (plan F1b B11). <see cref="ThreeNativeStatus.InvalidArgument"/> for 0.
    /// </summary>
    [LibraryImport(LibraryName, EntryPoint = "ravia_three_set_target_budget")]
    internal static partial ThreeNativeStatus SetTargetBudget(ulong bytes);

    /// <summary>Sets a renderer's own scene-target cap in bytes (0 = none; the process budget still applies).</summary>
    [LibraryImport(LibraryName, EntryPoint = "ravia_three_renderer_set_max_target_bytes")]
    internal static partial ThreeNativeStatus SetMaxTargetBytes(nint renderer, ulong bytes);

    /// <summary>
    /// Writes a state snapshot (resident counts, target state of the last producer render, resync epoch) without
    /// submitting. Thread-safe.
    /// </summary>
    [LibraryImport(LibraryName, EntryPoint = "ravia_three_renderer_query_info")]
    internal static unsafe partial ThreeNativeStatus QueryInfo(nint renderer, RaviaThreeInfo* info);

    /// <summary>Drops every GPU object of the renderer and bumps its resync epoch (device lost / tests).</summary>
    [LibraryImport(LibraryName, EntryPoint = "ravia_three_renderer_reset_gpu_state")]
    internal static partial ThreeNativeStatus ResetGpuState(nint renderer);

    /// <summary>
    /// Drops every GPU texture, texture-bearing bind group and sampler of the renderer and returns their bytes (plan
    /// F2b D9/D10). Thread-safe; call it while no frame of this renderer is being produced.
    /// </summary>
    [LibraryImport(LibraryName, EntryPoint = "ravia_three_renderer_purge_textures")]
    internal static partial ThreeNativeStatus PurgeTextures(nint renderer);

    /// <summary>
    /// Statelessly decodes compressed image bytes (PNG/JPEG/WebP/SVG, HEIC/AVIF on Apple) into an owned straight-alpha
    /// RGBA8 <c>RaviaDecodedImage*</c>, fitted within the pixel ceilings (0 = unconstrained). Safe on a worker thread
    /// (existing engine export, reused by plan F2b D9). Free the result with <see cref="DecodedImageFree"/>.
    /// </summary>
    [LibraryImport(LibraryName, EntryPoint = "ravia_image_decode_fit")]
    internal static unsafe partial ThreeNativeStatus ImageDecodeFit(
        byte* encodedPtr,
        nuint encodedLen,
        uint maxWidthPx,
        uint maxHeightPx,
        uint maxEdgePx,
        uint decoderMode,
        nint* outDecoded,
        RaviaThreeDecodedImageInfo* outInfo);

    /// <summary>Frees a decoded image returned by <see cref="ImageDecodeFit"/> (null is ignored).</summary>
    [LibraryImport(LibraryName, EntryPoint = "ravia_decoded_image_free")]
    internal static partial ThreeNativeStatus DecodedImageFree(nint decoded);

    /// <summary>
    /// Writes a read-only view of a live decoded image's RGBA8 bytes (plan F2b D9): valid only while the image lives;
    /// ownership is not transferred. <see cref="ThreeNativeStatus.NullPointer"/> for null or misaligned arguments.
    /// </summary>
    [LibraryImport(LibraryName, EntryPoint = "ravia_three_decoded_image_pixels")]
    internal static unsafe partial ThreeNativeStatus DecodedImagePixels(nint decoded, ulong* outPtr, ulong* outLen);
}

/// <summary>Metadata of a decoded image (<c>RaviaDecodedImageInfo</c>, 16 B).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct RaviaThreeDecodedImageInfo
{
    /// <summary>EXIF-oriented width of the encoded image.</summary>
    public uint NaturalWidth;

    /// <summary>EXIF-oriented height of the encoded image.</summary>
    public uint NaturalHeight;

    /// <summary>Decoded width (after the edge cap).</summary>
    public uint DecodedWidth;

    /// <summary>Decoded height (after the edge cap).</summary>
    public uint DecodedHeight;
}
