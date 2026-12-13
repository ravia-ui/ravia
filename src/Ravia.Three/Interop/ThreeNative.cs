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

    /// <summary>The device cannot run the renderer.</summary>
    Unsupported = 16,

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
}
