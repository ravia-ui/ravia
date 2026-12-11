using Ravia.Gpu;
using Ravia.Testing;

namespace Ravia.Learn.Snippets;

public static class LaneAW1Snippets
{
    public static (RaviaFontFallbackStats AtStartup, RaviaFontFallbackStats AfterFallback) InspectLazyOsFontFallback()
    {
        using var ctx = new RaviaGpuContext();

        // Startup maps only the primary OS sans-serif font (0 B dirty RAM, 0 OS fallback queries).
        RaviaFontFallbackStats atStartup = ctx.GetFontFallbackStats();

        // Measuring non-Latin text lazily resolves only the needed OS fallback faces via read-only mmap (0 B GC).
        ReadOnlySpan<byte> multilingual = "日本語 · العربية · हिन्दी · ไทย"u8;
        _ = ctx.MeasureCaretX(multilingual, multilingual.Length, 16f, 0f, 400, 1f);

        return (atStartup, ctx.GetFontFallbackStats());
    }

    public static void DisableOsFallbackForStrictOfflineTest()
    {
        using var ctx = new RaviaGpuContext();

        // Disabling OS fallback purges any previously loaded OS fallback faces from native fontdb
        // and prevents future OS font-fallback queries on this context.
        ctx.SetOsFontFallbackEnabled(false);

        // Deterministic golden tests can keep UseDeterministicTestFont = true (RaviaGoldenSans)
        // for Latin/ASCII while optionally disabling OS fallback on the host's GpuContext.
        _ = RaviaGoldenFont.EnsureRegistered();
    }
}
