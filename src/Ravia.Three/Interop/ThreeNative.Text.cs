using System.Runtime.InteropServices;

namespace Ravia.Three.Interop;

/// <summary>Identifies a glyph image; face numbers belong to one text source (native <c>RaviaThreeGlyphKey</c>, 12 B).</summary>
[StructLayout(LayoutKind.Sequential)]
internal record struct RaviaThreeGlyphKey(uint Face, ushort Glyph, ushort Weight, uint Flags);

/// <summary>A placed glyph in pixels at 64 px, y downwards (native <c>RaviaThreeTextGlyph</c>, 24 B).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct RaviaThreeTextGlyph
{
    public RaviaThreeGlyphKey Key;
    public float X;
    public float Y;
    public uint Line;
}

/// <summary>Result of a run (native <c>RaviaThreeTextHeader</c>, 32 B).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct RaviaThreeTextHeader
{
    /// <summary>The OS fallback query limit was reached; another run may find more fonts.</summary>
    internal const uint Incomplete = 1u << 0;

    /// <summary>At least one glyph is missing from every font.</summary>
    internal const uint MissingGlyphs = 1u << 1;

    public uint Glyphs;
    public uint Lines;
    public float Width;
    public float Height;
    public ulong Generation;
    public uint Flags;
    public float FirstBaseline;
}

/// <summary>A glyph image (native <c>RaviaThreeTextTile</c>, 32 B).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct RaviaThreeTextTile
{
    internal const uint Blank = 0;
    internal const uint Distance = 1;
    internal const uint Color = 2;

    public uint Width;
    public uint Height;
    public int Left;
    public int Top;
    public uint Kind;
    public uint Bytes;
    public ulong Reserved;
}

internal static partial class ThreeNative
{
    [LibraryImport(LibraryName, EntryPoint = "ravia_three_text_create")]
    internal static partial ThreeNativeStatus CreateText(out ulong handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_three_text_release")]
    internal static partial ThreeNativeStatus ReleaseText(ulong handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_three_text_run")]
    internal static unsafe partial ThreeNativeStatus RunText(ulong handle, nint context, byte* utf8, uint length,
        ushort family, RaviaThreeTextGlyph* glyphs, uint capacity, out RaviaThreeTextHeader header);

    [LibraryImport(LibraryName, EntryPoint = "ravia_three_text_tile")]
    internal static unsafe partial ThreeNativeStatus DrawTextTile(ulong handle, nint context, in RaviaThreeGlyphKey key,
        byte* pixels, uint capacity, out RaviaThreeTextTile tile);
}
