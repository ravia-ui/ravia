using System.Runtime.InteropServices;

namespace Ravia.Three.Interop;

internal static partial class ThreeNative
{
    // Document operations remain v1. Image v2 borrows a five-word descriptor
    // (pixel pointer/length, work pointer/length, inspect result) for op 15.
    // Op 14 has zero handle, returning width:16, height:16 and scratch bytes:32.
    // Op 15 returns pixel bytes on success (including warning statuses 8/16/24).
    internal const uint ImageVersion = 2;
    internal const uint InspectImage = 14;
    internal const uint DecodeImage = 15;

    [LibraryImport(LibraryName, EntryPoint = "ravia_three_asset_step")]
    internal static partial int AssetStep(uint version, uint operation, ulong handle, uint index,
        ulong pointer, ulong length, out ulong result);

    /// <summary>Asset KTX2 operation (plan F3a-3 K4): index is the capability mask, the result the packed format.</summary>
    internal const uint Ktx2 = 10;

    /// <summary>Writes a renderer's precompressed sampling mask and the resync epoch it belongs to (plan F3a-3 K7).</summary>
    [LibraryImport(LibraryName, EntryPoint = "ravia_three_asset_caps")]
    internal static unsafe partial ThreeNativeStatus AssetCaps(ulong renderer, uint* mask, uint* epoch);
}
