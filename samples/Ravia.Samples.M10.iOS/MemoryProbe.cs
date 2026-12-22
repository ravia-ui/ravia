using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Samples.M10.Shared;

namespace Ravia.Samples.M10.iOS;

/// <summary>
/// The route-33 memory probe: <c>TASK_VM_INFO</c> (<c>phys_footprint</c>, its lifetime peak, internal, compressed,
/// purgeable non-volatile and the graphics/media footprint ledger tags) and the malloc zones' bytes in use, read into
/// stack buffers (no managed allocation).
/// </summary>
internal static unsafe class MemoryProbe
{
    private const string LibSystem = "/usr/lib/libSystem.B.dylib";
    private const int TaskVmInfoFlavor = 22;
    private const int BufferBytes = 512;
    private const int InternalOffset = 48;
    private const int CompressedOffset = 120;
    private const int FootprintOffset = 144;
    private const int PeakOffset = 168;
    private const int PurgeableNonvolatileOffset = 176;
    private const int MediaOffset = 240;
    private const int GraphicsOffset = 272;
    private const int GraphicsCompressedOffset = 280;

    /// <summary>The process's Metal device (the engine renders on the same system default device).</summary>
    private static readonly Metal.IMTLDevice? Device = Metal.MTLDevice.SystemDefault;

    [DllImport(LibSystem, EntryPoint = "mach_task_self")]
    private static extern uint MachTaskSelf();

    [DllImport(LibSystem, EntryPoint = "task_info")]
    private static extern int TaskInfo(uint task, int flavor, byte* info, uint* count);

    [DllImport(LibSystem, EntryPoint = "malloc_zone_statistics")]
    private static extern void MallocZoneStatistics(nint zone, byte* stats);

    /// <summary>Fills <paramref name="sample"/>; fields the kernel does not report stay zero. Returns
    /// <see langword="false"/> when <c>task_info</c> fails or its reply is too short to hold the footprint and peak.</summary>
    public static bool Read(ref MemorySample sample)
    {
        byte* buffer = stackalloc byte[BufferBytes];
        uint count = BufferBytes / sizeof(uint);
        bool read = TaskInfo(MachTaskSelf(), TaskVmInfoFlavor, buffer, &count) == 0;
        if (read)
        {
            uint bytes = count * sizeof(uint);
            read = bytes >= PeakOffset + sizeof(ulong);
            sample.Internal = Field(buffer, bytes, InternalOffset);
            sample.Compressed = Field(buffer, bytes, CompressedOffset);
            sample.Footprint = Field(buffer, bytes, FootprintOffset);
            sample.Peak = Field(buffer, bytes, PeakOffset);
            sample.PurgeableNonvolatile = Field(buffer, bytes, PurgeableNonvolatileOffset);
            sample.Media = Field(buffer, bytes, MediaOffset);
            sample.Graphics = Field(buffer, bytes, GraphicsOffset);
            sample.GraphicsCompressed = Field(buffer, bytes, GraphicsCompressedOffset);
        }

        // malloc_statistics_t { unsigned blocks_in_use; size_t size_in_use; size_t max_size_in_use; size_t size_allocated; }
        byte* stats = stackalloc byte[32];
        MallocZoneStatistics(0, stats);
        sample.MallocInUse = Unsafe.ReadUnaligned<ulong>(stats + 8);
        sample.Device = Device is { } device ? (ulong)device.CurrentAllocatedSize : 0;
        return read;
    }

    private static ulong Field(byte* buffer, uint bytes, int offset) =>
        bytes >= offset + sizeof(ulong) ? Unsafe.ReadUnaligned<ulong>(buffer + offset) : 0;
}
