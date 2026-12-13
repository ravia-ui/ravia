using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ravia.Host.Diagnostics;

/// <summary>
/// Queries exact resident memory telemetry (<c>TASK_VM_INFO.phys_footprint</c> on macOS).
/// </summary>
[ExcludeFromCodeCoverage]
public static unsafe partial class ProcessMetrics
{
    private const string LibSystem = "/usr/lib/libSystem.B.dylib";
    private const int TaskVmInfoFlavor = 22;
    private const uint TaskVmInfoCount = 93;
    private const uint TaskVmInfoRev1Count = 38;
    private const int TaskVmInfoBufferBytes = 376;
    private const int PhysFootprintOffsetBytes = 144;

    [LibraryImport(LibSystem, EntryPoint = "mach_task_self")]
    private static partial uint MachTaskSelf();

    [LibraryImport(LibSystem, EntryPoint = "task_info")]
    private static partial int TaskInfo(uint targetTask, int flavor, byte* taskInfoOut, uint* taskInfoOutCount);

    /// <summary>
    /// Returns the process's physical memory footprint in bytes (<c>TASK_VM_INFO.phys_footprint</c>
    /// on macOS/iOS/MacCatalyst, or <see cref="Process.WorkingSet64"/> fallback on other hosts).
    /// </summary>
    public static ulong GetPhysicalFootprintBytes()
    {
        if (TryGetApplePhysicalFootprintBytes(out ulong appleBytes))
        {
            return appleBytes;
        }

        using Process current = Process.GetCurrentProcess();
        return (ulong)Math.Max(0L, current.WorkingSet64);
    }

    /// <summary>
    /// Zero-GC (<c>0 B</c> managed allocation) physical memory footprint query for per-frame diagnostics HUD pills
    /// (<c>TASK_VM_INFO.phys_footprint</c> via <c>stackalloc</c> Mach <c>task_info</c> on macOS/iOS/MacCatalyst,
    /// and <see cref="Environment.WorkingSet"/> on Android/Linux/Windows).
    /// </summary>
    public static ulong GetPhysicalFootprintBytesZeroGc()
    {
        if (TryGetApplePhysicalFootprintBytes(out ulong appleBytes))
        {
            return appleBytes;
        }

        return (ulong)Math.Max(0L, Environment.WorkingSet);
    }

    private static bool TryGetApplePhysicalFootprintBytes(out ulong bytes)
    {
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS() || OperatingSystem.IsMacCatalyst())
        {
            byte* buffer = stackalloc byte[TaskVmInfoBufferBytes];
            uint task = MachTaskSelf();
            uint count = TaskVmInfoCount;
            int kr = TaskInfo(task, TaskVmInfoFlavor, buffer, &count);
            if (kr != 0)
            {
                count = TaskVmInfoRev1Count;
                kr = TaskInfo(task, TaskVmInfoFlavor, buffer, &count);
            }

            if (kr == 0 && count * sizeof(uint) >= PhysFootprintOffsetBytes + sizeof(ulong))
            {
                bytes = Unsafe.ReadUnaligned<ulong>(buffer + PhysFootprintOffsetBytes);
                return true;
            }
        }

        bytes = 0UL;
        return false;
    }
}
