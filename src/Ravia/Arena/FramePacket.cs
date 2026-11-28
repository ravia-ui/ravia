using System.Runtime.InteropServices;

namespace Ravia;

/// <summary>
/// Zero-copy FFI descriptor pointing into the active half of a <see cref="FrameArena"/>
/// (<c>48</c> bytes, align <c>8</c>).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct FramePacket
{
    /// <summary>Pointer to the active half-arena's <see cref="ElementNode"/> array.</summary>
    public ElementNode* Nodes;

    /// <summary>Pointer to the active half-arena's <see cref="LayoutBox"/> writeback array.</summary>
    public LayoutBox* LayoutBoxesOut;

    /// <summary>Pointer to the active half-arena's contiguous UTF-8 text slab.</summary>
    public byte* Utf8Bytes;

    /// <summary>Number of populated nodes (<c>&lt;= 4096</c>).</summary>
    public uint NodeCount;

    /// <summary>Number of populated UTF-8 bytes (<c>&lt;= 1,015,808</c>).</summary>
    public uint Utf8ByteCount;

    /// <summary>Index of the root node (or <see cref="ElementNode.NoneIndex"/> when empty).</summary>
    public uint RootNodeIndex;

    /// <summary>Viewport logical width in points.</summary>
    public float LogicalWidth;

    /// <summary>Viewport logical height in points.</summary>
    public float LogicalHeight;

    /// <summary>Per-window DPI scale factor (e.g., <c>1.0</c>, <c>1.25</c>, <c>2.0</c>).</summary>
    public float DpiScale;
}
