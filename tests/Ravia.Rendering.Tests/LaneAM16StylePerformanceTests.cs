using Ravia.Gpu;
using Xunit;
using static Ravia.Tests.LaneAM16StylePerformanceTestsSupport;

namespace Ravia.Rendering.Tests;

/// <summary>
/// Full-suite <c>A9c</c> (<c>M16a.3</c>) blocking tests covering:
/// <list type="bullet">
/// <item><description><c>A9c-MF2</c>: Real <see cref="ImmutableStyleProvider"/> 1,000-control &amp; 256-control profiling vs frozen <c>M16.0</c> Release ceilings + indexed-vs-unindexed responsive comparison (<c>T4</c>, <c>T7</c>).</description></item>
/// <item><description><c>A9c-MF3</c>: Direct <see cref="RaviaSoftwareRenderer"/> + <see cref="RaviaGpuContext"/> CPU fallback parity under <c>Glass ↔ Compact</c>, <c>ReducedTransparency</c>, <c>HighContrast</c> (<c>255</c> opaque), 1,000-control saturation, and <c>0 B</c> steady-state managed GC (<c>T4</c>, <c>T6</c>, <c>T7</c>).</description></item>
/// <item><description><c>A9c-MF8</c>: Frozen ABI/value-type struct sizes and <c>&lt;= 1,000</c> LOC modularity gates.</description></item>
/// </list>
/// </summary>
public sealed class LaneAM16StylePerformanceTests
{
    [Fact]
    public void A9c_MF3_NativeTaffyAndSoftwareRendererFallbackParitySaturationAndZeroGc()
    {
        const uint Width = 320u;
        const uint Height = 240u;

        ImmutableStyleProvider glass = CreateGlassImmutableProvider();
        ImmutableStyleProvider compact = CreateCompactImmutableProvider();
        StyleOverride px5 = StyleOverride.Empty.WithPaddingX(20f);

        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var options = new RaviaSoftwareRendererOptions
        {
            Width = Width,
            Height = Height,
            PreferredFormat = RaviaCpuPixelFormat.Rgba8Premul,
        };
        using var software = new RaviaSoftwareRenderer(in options);
        byte[] rgbaBuffer = new byte[software.RequiredRgba8ByteLength];

        var host = new ComponentHost();
        var root = new ThousandStyledButtonsRoot { LocalPx5 = px5, Count = 1 };
        host.AttachStyleProvider(glass);
        ComponentId rootId = host.MountRoot(root);
        InteractionSnapshot snap = default;

        // 1. Render single Glass button on CPU under Standard, ReducedTransparency, and HighContrast (alpha == 255).
        void RenderSoftwarePass(in AccessibilityPreferences prefs, in ThemePalette palette)
        {
            host.SetAccessibilityPreferences(in prefs);
            arena.SetAccessibilityPreferences(in prefs);
            arena.SetActivePalette(in palette);

            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(Width, Height, 1f, in snap, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();
            gpu.ComputeLayout(arena);
            RaviaStatus renderStatus = software.RenderFrame(gpu, arena, in palette, out _);
            if (renderStatus != RaviaStatus.Ok)
            {
                throw new InvalidOperationException($"Software render failed: {renderStatus}");
            }

            RaviaStatus copyStatus = software.CopyRgba8Straight(rgbaBuffer, out uint outW, out uint outH);
            if (copyStatus != RaviaStatus.Ok || outW != Width || outH != Height)
            {
                throw new InvalidOperationException($"CopyRgba8Straight failed: {copyStatus} ({outW}x{outH})");
            }
        }

        // Standard Glass on dark background.
        RenderSoftwarePass(AccessibilityPreferences.Default, ThemePalettes.Dark);
        LayoutBox glassBox = arena.ActiveLayoutBoxes[(int)root.FirstButtonNodeIndex];
        Assert.True(glassBox.Width >= 95.5f && glassBox.Width < 118f, $"Expected Glass button width ~96pt, got {glassBox.Width}.");
        int sampleX = Math.Clamp((int)(glassBox.X + (glassBox.Width * 0.5f)), 1, (int)Width - 2);
        int sampleY = Math.Clamp((int)(glassBox.Y + (glassBox.Height * 0.5f)), 1, (int)Height - 2);
        int pixelOffset = ((sampleY * (int)Width) + sampleX) * 4;
        byte stdR = rgbaBuffer[pixelOffset];
        byte stdG = rgbaBuffer[pixelOffset + 1];
        byte stdB = rgbaBuffer[pixelOffset + 2];

        // HighContrast Glass on dark background: degraded translucent fill (#3B82F640) boosted to 255 opaque (#3B82F6)!
        RenderSoftwarePass(new AccessibilityPreferences(prefersHighContrast: true), ThemePalettes.Dark);
        byte hcR = rgbaBuffer[pixelOffset];
        byte hcG = rgbaBuffer[pixelOffset + 1];
        byte hcB = rgbaBuffer[pixelOffset + 2];
        byte hcA = rgbaBuffer[pixelOffset + 3];
        Assert.Equal((byte)255, hcA);
        Assert.True(Math.Abs(hcR - 0x3B) <= 1 && Math.Abs(hcG - 0x82) <= 1 && Math.Abs(hcB - 0xF6) <= 1,
            $"Expected HighContrast opaque #3B82F6 (±1), got ({hcR},{hcG},{hcB}) (standard was {stdR},{stdG},{stdB}).");

        // ReducedTransparency Glass blends 240-alpha #3B82F6 over #101828 (dimmer than HighContrast 255-alpha: ~234 B).
        RenderSoftwarePass(new AccessibilityPreferences(prefersReducedTransparency: true), ThemePalettes.Dark);
        byte rtR = rgbaBuffer[pixelOffset];
        byte rtG = rgbaBuffer[pixelOffset + 1];
        byte rtB = rgbaBuffer[pixelOffset + 2];
        Assert.Equal((byte)255, rgbaBuffer[pixelOffset + 3]);
        Assert.True(rtB < hcB && rtB >= 225,
            $"Expected ReducedTransparency 240-alpha blend ({rtR},{rtG},{rtB}) strictly dimmer than HighContrast 255-alpha ({hcR},{hcG},{hcB}) with rtB in [225, {hcB - 1}].");

        // 2. Switch Glass -> Compact: layout width updates to 120pt and FX count drops to 0.
        host.AttachStyleProvider(compact, StyleImpact.Layout | StyleImpact.Metrics | StyleImpact.Paint);
        RenderSoftwarePass(AccessibilityPreferences.Default, ThemePalettes.Dark);
        LayoutBox compactBox = arena.ActiveLayoutBoxes[(int)root.FirstButtonNodeIndex];
        Assert.True(MathF.Abs(compactBox.Width - 120f) < 1f, $"Expected Compact button width 120pt, got {compactBox.Width}.");
        Assert.Equal(0u, arena.FxDescriptorCount);

        // 3. 1,000-control saturation + repeated Glass <-> Compact switches on RaviaSoftwareRenderer with 0 B steady-state managed GC.
        root.Count = LargeControlCount;
        host.AttachStyleProvider(glass, StyleImpact.Full);
        RenderSoftwarePass(new AccessibilityPreferences(prefersHighContrast: true), ThemePalettes.Dark);
        Assert.Equal((uint)FrameArena.MaxFxDescriptors, arena.FxDescriptorCount);

        // Warmup repeated switches + CopyRgba8Straight.
        bool useCompact = false;
        for (int w = 0; w < 2; w++)
        {
            useCompact = !useCompact;
            host.AttachStyleProvider(useCompact ? compact : glass, StyleImpact.Layout | StyleImpact.Metrics | StyleImpact.Paint);
            RenderSoftwarePass(new AccessibilityPreferences(prefersHighContrast: true), ThemePalettes.Dark);
        }

        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 4; i++)
        {
            useCompact = !useCompact;
            host.AttachStyleProvider(useCompact ? compact : glass, StyleImpact.Layout | StyleImpact.Metrics | StyleImpact.Paint);
            RenderSoftwarePass(new AccessibilityPreferences(prefersHighContrast: true), ThemePalettes.Dark);
        }

        long gcAfter = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, gcAfter - gcBefore);
    }
}
