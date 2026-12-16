using System.Runtime.InteropServices;

namespace Ravia.Three.Interop;

internal static partial class ThreeNative
{
    [LibraryImport(LibraryName, EntryPoint = "ravia_three_bvh_build")]
    internal static unsafe partial ThreeNativeStatus BuildBvh(float* positions, uint vertices,
        uint* indices, uint count, out ulong handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_three_bvh_query")]
    internal static unsafe partial ThreeNativeStatus QueryBvh(ulong handle, float* ray,
        uint* offsets, uint capacity, out uint required);

    [LibraryImport(LibraryName, EntryPoint = "ravia_three_bvh_release")]
    internal static partial ThreeNativeStatus ReleaseBvh(ulong handle);
}
