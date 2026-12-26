using System.Runtime.InteropServices;
using Ravia.Three.Interop;

namespace Ravia.Three.Loaders;

/// <summary>Anonymous page ranges for glTF only. The caller owns the exact reservation until successful release.</summary>
internal partial class GltfImageStorage
{
    internal const long OwnerBytes = 256;
    internal const long Allowance = 2 * 131072;
    internal static readonly GltfImageStorage Shared = new();
    // Scoped to the initiating execution context. Never replace or reset the process fault latch.
    internal static readonly AsyncLocal<GltfImageStorage?> OverrideForTests = new();
    internal static GltfImageStorage Current => OverrideForTests.Value ?? Shared;
    private int _faulted;
    internal bool Faulted => Volatile.Read(ref _faulted) != 0;

    internal static int Granularity
    {
        get
        {
            if (IntPtr.Size != 8) return 0;
            var cpu = RuntimeInformation.ProcessArchitecture;
            if (OperatingSystem.IsAndroid() || OperatingSystem.IsIOS())
            {
                if (cpu != Architecture.Arm64) return 0;
            }
            else if (cpu is not (Architecture.X64 or Architecture.Arm64) ||
                !(OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())) return 0;

            int page = Environment.SystemPageSize;
            if (!Valid(page)) return 0;
            if (!OperatingSystem.IsWindows()) return page;
            GetSystemInfo(out var info);
            int unit = (int)info.AllocationGranularity;
            return Valid(unit) && unit >= page ? unit : 0;
        }
    }

    internal static bool Valid(int unit) => unit is >= 4 and <= 131072 && (unit & (unit - 1)) == 0;

    // Positive logical sizes and grants are capped by the 128 MiB desktop limit.
    internal static long Round(long size, int unit) => checked(size + unit - 1) & -(long)unit;

    internal virtual RegisteredWaitHandle RegisterRecovery(WaitHandle signal, WaitOrTimerCallback callback, object state) =>
        ThreadPool.UnsafeRegisterWaitForSingleObject(signal, callback, state, Timeout.Infinite, false);

    internal virtual DecodedImageHandle Shell(int width, int height) => new(width, height);

    internal int Acquire(long bytes, ref long remaining, ref bool cleanupFailed, out nint pointer)
    {
        try
        {
            pointer = Map(bytes);
        }
        catch (OutOfMemoryException)
        {
            pointer = 0;
            return 5;
        }
        catch (Exception)
        {
            pointer = 0;
            return 7;
        }

        if (pointer == -1) return 5;
        if (pointer != 0) return 0;
        if (OperatingSystem.IsWindows()) return 5;
        cleanupFailed = !ReleaseTemporary(0, bytes, ref remaining);
        return cleanupFailed ? 7 : 5;
    }

    internal bool ReleaseTemporary(nint pointer, long bytes, ref long remaining)
    {
        if (Release(pointer, bytes)) return true;
        remaining -= bytes;
        return false;
    }

    internal bool Release(nint pointer, long bytes)
    {
        try
        {
            if (Unmap(pointer, bytes)) return true;
        }
        catch (Exception)
        {
            // Even a missing release binding must fail closed on the critical finalizer.
        }

        _ = Interlocked.Exchange(ref _faulted, 1);
        return false;
    }

    // Virtual solely for isolated acquisition and release fault tests.
    internal virtual nint Map(long bytes)
    {
        if (OperatingSystem.IsWindows()) return VirtualAlloc(0, (nuint)bytes, 0x3000, 4);
        return OperatingSystem.IsMacOS() || OperatingSystem.IsIOS()
            ? AppleMap(0, (nuint)bytes, 3, 0x1002, -1, 0)
            : UnixMap(0, (nuint)bytes, 3, 0x22, -1, 0);
    }

    internal virtual bool Unmap(nint address, long bytes)
    {
        if (OperatingSystem.IsWindows()) return VirtualFree(address, 0, 0x8000) != 0;
        return OperatingSystem.IsMacOS() || OperatingSystem.IsIOS()
            ? AppleUnmap(address, (nuint)bytes) == 0
            : UnixUnmap(address, (nuint)bytes) == 0;
    }

    private const string Apple = "/usr/lib/libSystem.B.dylib";

    [LibraryImport(Apple, EntryPoint = "mmap")]
    private static partial nint AppleMap(nint hint, nuint bytes, int protection, int flags, int file, long offset);

    [LibraryImport(Apple, EntryPoint = "munmap")]
    private static partial int AppleUnmap(nint address, nuint bytes);

    [LibraryImport("libc", EntryPoint = "mmap")]
    private static partial nint UnixMap(nint hint, nuint bytes, int protection, int flags, int file, long offset);

    [LibraryImport("libc", EntryPoint = "munmap")]
    private static partial int UnixUnmap(nint address, nuint bytes);

    [LibraryImport("kernel32")]
    private static partial nint VirtualAlloc(nint hint, nuint bytes, uint type, uint protection);

    [LibraryImport("kernel32")]
    private static partial int VirtualFree(nint address, nuint bytes, uint type);

    [LibraryImport("kernel32")]
    private static partial void GetSystemInfo(out SystemInfo info);

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemInfo
    {
        internal uint Processor;
        internal uint PageSize;
        internal nint MinimumAddress;
        internal nint MaximumAddress;
        internal nuint ProcessorMask;
        internal uint ProcessorCount;
        internal uint ProcessorType;
        internal uint AllocationGranularity;
        internal ushort ProcessorLevel;
        internal ushort ProcessorRevision;
    }
}
