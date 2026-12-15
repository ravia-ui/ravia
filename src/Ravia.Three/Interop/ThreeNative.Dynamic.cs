using System.Runtime.InteropServices;

namespace Ravia.Three.Interop;

/// <summary>One synchronous UI bridge request. No pointer is retained by the adapter.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct DynamicRequest
{
    internal uint Slot;
    internal uint Serial;
    internal uint Epoch;
    internal uint Flags;
    internal uint Width;
    internal uint Height;
    internal uint Ordinal;
    internal uint StatusBits;
}

internal static partial class ThreeNative
{
    [LibraryImport(LibraryName, EntryPoint = "ravia_three_dynamic_create")]
    internal static partial ThreeNativeStatus DynamicCreate(nint renderer, out nint bridge);

    [LibraryImport(LibraryName, EntryPoint = "ravia_three_dynamic_destroy")]
    internal static partial ThreeNativeStatus DynamicDestroy(nint bridge);

    [LibraryImport(LibraryName, EntryPoint = "ravia_three_dynamic_clear")]
    internal static partial ThreeNativeStatus DynamicClear(nint bridge);

    [LibraryImport(LibraryName, EntryPoint = "ravia_three_dynamic_canvas")]
    internal static unsafe partial ThreeNativeStatus DynamicCanvas(nint bridge, ref DynamicRequest request, FramePacket* packet, ThemePalette* palette);

    [LibraryImport(LibraryName, EntryPoint = "ravia_three_dynamic_planes")]
    internal static unsafe partial ThreeNativeStatus DynamicPlanes(nint bridge, ref DynamicRequest request, VideoFrameMeta* meta,
        byte* y, ulong yLength, uint yStride, byte* uv, ulong uvLength, uint uvStride);

    [LibraryImport(LibraryName, EntryPoint = "ravia_three_dynamic_apple")]
    internal static unsafe partial ThreeNativeStatus DynamicApple(nint bridge, ref DynamicRequest request, nint buffer, VideoFrameMeta* meta);
}
