using System.Runtime.InteropServices;

namespace Ravia.Three.Interop;

internal static partial class ThreeNative
{
    // ABI 1. Scalar status is independent of ThreeNativeStatus and the frame ABI.
    [LibraryImport(LibraryName, EntryPoint = "ravia_three_asset_step")]
    internal static partial int AssetStep(uint version, uint operation, ulong handle, uint index,
        ulong pointer, ulong length, out ulong result);
}
