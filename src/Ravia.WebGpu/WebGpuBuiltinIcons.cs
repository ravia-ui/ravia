using Ravia.Web;

namespace Ravia.WebGpu;

/// <summary>
/// Delegates built-in curated Apache-2.0 monochrome UI icon path lookups (<c>1..56</c>)
/// to <see cref="RaviaWebBuiltinIcons"/> so <c>Ravia.Web</c> and <c>Ravia.WebGpu</c> share
/// a single zero-GC icon table matching <c>native/ravia_native/src/icon_paths.rs</c>.
/// </summary>
internal static class WebGpuBuiltinIcons
{
    /// <summary>Resolves a built-in <see cref="RaviaIcon"/> (<c>1..56</c>) to its UTF-8 SVG path and default stroke width.</summary>
    public static bool TryGetBuiltinIcon(RaviaIcon icon, out ReadOnlySpan<byte> pathUtf8, out float defaultStrokeWidth) =>
        RaviaWebBuiltinIcons.TryGetBuiltinIcon(icon, out pathUtf8, out defaultStrokeWidth);
}
