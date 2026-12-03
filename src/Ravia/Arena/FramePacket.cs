using System.Runtime.InteropServices;

namespace Ravia;

/// <summary>
/// Zero-copy FFI descriptor pointing into the active half of a <see cref="FrameArena"/>
/// (<c>80</c> bytes, align <c>8</c>).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct FramePacket
{
    /// <summary>Pointer to the active half-arena's <see cref="ElementNode"/> array (offset <c>0</c>).</summary>
    public ElementNode* Nodes;

    /// <summary>Pointer to the active half-arena's <see cref="LayoutBox"/> writeback array (offset <c>8</c>).</summary>
    public LayoutBox* LayoutBoxesOut;

    /// <summary>Pointer to the active half-arena's contiguous UTF-8 text slab (offset <c>16</c>).</summary>
    public byte* Utf8Bytes;

    /// <summary>Pointer to the active half-arena's <see cref="VisualEffect"/> side-table (offset <c>24</c>).</summary>
    public VisualEffect* VisualEffects;

    /// <summary>Number of populated nodes (<c>&lt;= 4096</c>, offset <c>32</c>).</summary>
    public uint NodeCount;

    /// <summary>Number of populated UTF-8 bytes (<c>&lt;= 817,152</c>, offset <c>36</c>).</summary>
    public uint Utf8ByteCount;

    /// <summary>Number of populated <see cref="VisualEffect"/> side-table entries (<c>&lt;= 4095</c>, offset <c>40</c>).</summary>
    public uint VisualEffectCount;

    /// <summary>Index of the root node (or <see cref="ElementNode.NoneIndex"/> when empty, offset <c>44</c>).</summary>
    public uint RootNodeIndex;

    /// <summary>Viewport logical width in points (offset <c>48</c>).</summary>
    public float LogicalWidth;

    /// <summary>Viewport logical height in points (offset <c>52</c>).</summary>
    public float LogicalHeight;

    /// <summary>Per-window DPI scale factor (e.g., <c>1.0</c>, <c>1.25</c>, <c>2.0</c>, offset <c>56</c>).</summary>
    public float DpiScale;

    /// <summary>Reserved alignment padding (offset <c>60</c>).</summary>
    public uint Reserved;

    /// <summary>Pointer to the active half-arena's <see cref="RippleEffect"/> side-table (offset <c>64</c>).</summary>
    public RippleEffect* Ripples;

    /// <summary>Number of populated <see cref="RippleEffect"/> side-table entries (<c>&lt;= 64</c>, offset <c>72</c>).</summary>
    public uint RippleCount;

    /// <summary>Reserved alignment padding (offset <c>76</c>).</summary>
    public uint Reserved2;
}
