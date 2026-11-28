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
    /// on macOS, or <see cref="Process.WorkingSet64"/> fallback on non-macOS hosts).
    /// </summary>
    public static ulong GetPhysicalFootprintBytes()
    {
        if (OperatingSystem.IsMacOS())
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
                return Unsafe.ReadUnaligned<ulong>(buffer + PhysFootprintOffsetBytes);
            }
        }

        using Process current = Process.GetCurrentProcess();
        return (ulong)Math.Max(0L, current.WorkingSet64);
    }
}
