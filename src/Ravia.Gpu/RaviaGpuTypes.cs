using System.Runtime.InteropServices;

namespace Ravia.Gpu;

/// <summary>Native OS window layer kind for <see cref="RaviaSurfaceDesc"/>.</summary>
public enum RaviaSurfaceKind : uint
{
    /// <summary>Unspecified surface kind.</summary>
    None = 0,

    /// <summary>macOS / iOS <c>CAMetalLayer*</c> handle.</summary>
    CoreAnimationLayer = 1,
}

/// <summary>Swapchain presentation mode.</summary>
public enum RaviaPresentMode : uint
{
    /// <summary>Display-synchronized VSync presentation (default interactive mode).</summary>
    FifoVsync = 0,

    /// <summary>Unthrottled immediate presentation (used by latency benchmarks / smoke checks).</summary>
    Immediate = 1,
}

/// <summary>
/// Blittable native surface creation descriptor (<c>40</c> bytes, align <c>8</c>).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct RaviaSurfaceDesc
{
    /// <summary>Primary native handle (e.g., <c>CAMetalLayer*</c> on macOS).</summary>
    public nint NativeHandlePrimary;

    /// <summary>Secondary native handle (reserved for X11/Wayland/Win32).</summary>
    public nint NativeHandleSecondary;

    /// <summary>Native surface handle kind.</summary>
    public RaviaSurfaceKind Kind;

    /// <summary>Initial presentation mode.</summary>
    public RaviaPresentMode PresentMode;

    /// <summary>Initial physical surface width in pixels.</summary>
    public uint PhysicalWidth;

    /// <summary>Initial physical surface height in pixels.</summary>
    public uint PhysicalHeight;

    /// <summary>Initial per-window DPI scale factor.</summary>
    public float DpiScale;

    /// <summary>Reserved alignment padding.</summary>
    public uint Reserved;
}

/// <summary>
/// Telemetry returned by GPU render calls (<c>16</c> bytes, align <c>4</c>).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct RaviaRenderStats : IEquatable<RaviaRenderStats>
{
    /// <summary>Number of instanced GPU draw calls executed in the frame.</summary>
    public readonly uint DrawCalls;

    /// <summary>Total primitive instances submitted (shadows + quads + glyphs).</summary>
    public readonly uint InstanceCount;

    /// <summary>Number of glyph sprite instances submitted.</summary>
    public readonly uint GlyphCount;

    /// <summary>Approximate occupied bytes in the glyph atlas.</summary>
    public readonly uint AtlasUsedBytes;

    /// <summary>Creates a <see cref="RaviaRenderStats"/> snapshot.</summary>
    public RaviaRenderStats(uint drawCalls, uint instanceCount, uint glyphCount, uint atlasUsedBytes)
    {
        DrawCalls = drawCalls;
        InstanceCount = instanceCount;
        GlyphCount = glyphCount;
        AtlasUsedBytes = atlasUsedBytes;
    }

    /// <inheritdoc />
    public bool Equals(RaviaRenderStats other) =>
        DrawCalls == other.DrawCalls &&
        InstanceCount == other.InstanceCount &&
        GlyphCount == other.GlyphCount &&
        AtlasUsedBytes == other.AtlasUsedBytes;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is RaviaRenderStats other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(DrawCalls, InstanceCount, GlyphCount, AtlasUsedBytes);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(RaviaRenderStats left, RaviaRenderStats right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(RaviaRenderStats left, RaviaRenderStats right) => !left.Equals(right);
}
