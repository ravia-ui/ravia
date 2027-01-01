using Ravia.Bridge;
using Ravia.Samples.M7d.Web.Showcases;
using Xunit;

namespace Ravia.Samples.M7d.Web.Tests;

[Collection("WebZeroGc")]
public sealed class LaneBW7aWebVisualFxTests
{
    private sealed class CapabilityControlledSystemMaterialFixture : RaviaComponent, IRaviaWebRenderable
    {
        public RenderCapabilities Capabilities { get; set; } = RenderCapabilities.AllGpu;
        public WindowMaterial Material { get; set; } = WindowMaterial.Sidebar;

        public void Refresh() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenSystemMaterial(Style.Default, Material, ColorToken.FromTheme(ThemeColorId.Surface), selfId.Value, 1u);
            b.Text(Style.Default, "cap-test"u8, selfId.Value, 2u);
            b.CloseSystemMaterial();
        }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            b.SetRenderCapabilities(Capabilities);
            b.OpenSystemMaterial(
                Material,
                "var(--ravia-surface)"u8,
                selfId.Value,
                1u,
                "p-4 rounded-xl"u8,
                testId: "cap-mat");
            b.Text(selfId.Value, 2u, "text-sm"u8, "cap-test"u8);
            b.CloseSystemMaterial();
        }
    }

    private sealed class HybridArenaFxComponent : RaviaComponent
    {
        public NodeFxPatch Patch { get; set; }

        public void Refresh() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style style = Style.Default with
            {
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                ShadowOffsetY = 4f,
                ShadowBlur = 12f,
                ShadowColor = ColorToken.FromTheme(ThemeColorId.Shadow),
            };

            uint n = b.OpenBox(in style, selfId.Value, 1u);
            NodeFxPatch patch = Patch;
            b.ApplyNodeFxPatch(n, in patch);
            GpuFxDescriptor mesh = GpuFxDescriptor.MeshGradient(
                ColorToken.FromRgba(99, 102, 241),
                ColorToken.FromRgba(236, 72, 153),
                ColorToken.FromRgba(34, 211, 238),
                ColorToken.FromRgba(16, 185, 129));
            b.AttachFxDescriptor(n, in mesh);
            b.Text(Style.Default, "hybrid-fx"u8, selfId.Value, 2u);
            b.CloseBox();
        }
    }

    private sealed class HybridArenaWrapperWebComponent : RaviaComponent, IRaviaWebRenderable
    {
        private readonly FrameArena _arena;
        public RenderCapabilities Capabilities { get; set; } = RenderCapabilities.AllGpu;
        public NodeFxPatch Patch { get; set; }

        public HybridArenaWrapperWebComponent(FrameArena arena)
        {
            _arena = arena;
        }

        public void Refresh() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.Text(Style.Default, "unused"u8, selfId.Value, 1u);
        }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            b.SetRenderCapabilities(Capabilities);
            _arena.SetRenderCapabilities(Capabilities);
            FrameBuilder fb = _arena.BeginFrame(800f, 600f, 1f);
            Style style = Style.Default with
            {
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                ShadowOffsetY = 4f,
                ShadowBlur = 12f,
                ShadowColor = ColorToken.FromTheme(ThemeColorId.Shadow),
            };
            uint n = fb.OpenBox(in style, selfId.Value, 1u);
            NodeFxPatch patch = Patch;
            fb.ApplyNodeFxPatch(n, in patch);
            GpuFxDescriptor mesh = GpuFxDescriptor.MeshGradient(
                ColorToken.FromRgba(99, 102, 241),
                ColorToken.FromRgba(236, 72, 153),
                ColorToken.FromRgba(34, 211, 238),
                ColorToken.FromRgba(16, 185, 129));
            fb.AttachFxDescriptor(n, in mesh);
            fb.Text(Style.Default, "hybrid-fx"u8, selfId.Value, 2u);
            fb.CloseBox();

            WebFrameArenaTranslator.TranslateRange(_arena, 0u, _arena.NodeCount, ref b);
        }
    }

    private sealed class TransparentInnerShadowArenaComponent(FrameArena arena) : RaviaComponent, IRaviaWebRenderable
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.Text(Style.Default, "unused"u8, selfId.Value, 1u);
        }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            arena.SetRenderCapabilities(RenderCapabilities.AllGpu);
            FrameBuilder fb = arena.BeginFrame(800f, 600f, 1f);
            Style style = Style.Default with
            {
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            uint n = fb.OpenBox(in style, selfId.Value, 1u);
            Span<InnerShadow> transparentShadow = [new InnerShadow(0f, 2f, 6f, 0f, ColorToken.Transparent)];
            fb.AttachInnerShadows(n, transparentShadow);
            GpuFxDescriptor glassWithGrain = GpuFxDescriptor.LiquidGlass(
                bevelWidthPx: 12f,
                refractionStrength: 0.25f,
                dispersion: 0f,
                fresnelIntensity: 0f,
                grainIntensity: 0.1f);
            fb.AttachFxDescriptor(n, in glassWithGrain);
            fb.Text(Style.Default, "trans-shadow"u8, selfId.Value, 2u);
            fb.CloseBox();

            WebFrameArenaTranslator.TranslateRange(arena, 0u, arena.NodeCount, ref b);
        }
    }

    private static NodeFxPatch CreateFullHybridPatch()
    {
        // 3 FX descriptors (LiquidGlass, Shimmer, RingGlow) + InnerShadow -> leaves 4th slot open for MeshGradient!
        return new NodeFxPatch(
            mask: NodeFxPatchMask.BackdropGlass
                | NodeFxPatchMask.InnerShadow
                | NodeFxPatchMask.RingGlow
                | NodeFxPatchMask.Shimmer
                | NodeFxPatchMask.Dither,
            backdropFxKind: GpuFxKind.LiquidGlass,
            backdropFxFlags: GpuFxFlags.FresnelRim | GpuFxFlags.ChromaticDispersion | GpuFxFlags.ThemeAwareFallback,
            glassParam0: 14f,
            glassParam1: 0.35f,
            glassParam2: 0.08f,
            glassParam3: 0.45f,
            innerShadow: new InnerShadow(0f, 2f, 6f, 0f, ColorToken.FromTheme(ThemeColorId.Shadow)),
            shimmerSpeed: 1f,
            shimmerAngleRad: 0.35f,
            shimmerColor: ColorToken.FromRgba(255, 255, 255, 70),
            ringGlowRadiusPx: 8f,
            ringGlowIntensity: 1f,
            ringGlowColor: ColorToken.FromTheme(ThemeColorId.Accent));
    }

    private static void RestoreSampleCssProvider()
    {
        RaviaWebCssRegistry.RegisterProvider(
            "Ravia.Samples.M7d.Web",
            static () => Ravia.Samples.M7d.Web.RaviaWebGeneratedCss.Stylesheet);
    }

    private static int CountOccurrences(string text, string needle)
    {
        int count = 0;
        int pos = 0;
        while ((pos = text.IndexOf(needle, pos, StringComparison.Ordinal)) >= 0)
        {
            count++;
            pos += needle.Length;
        }

        return count;
    }

    // Must-Fail Matrix Row #7: Live WebVisualFxShowcase + SystemMaterial capability/reduced-transparency degradation + unified FrameArena FX translation.
    [Fact]
    public void WebVisualFxShowcase_RendersSystemMaterialAndCssFx_AndFrameArenaTranslatorUnifiesAndDegrades()
    {
        RestoreSampleCssProvider();

        using var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);

        var showcase = new WebVisualFxShowcase();
        host.MountRoot(showcase);

        string html = backend.RenderHtmlSnapshot();
        Assert.Contains("ravia-system-material ravia-material-sidebar", html, StringComparison.Ordinal);
        Assert.Contains("--ravia-material-fallback:var(--ravia-surface)", html, StringComparison.Ordinal);
        Assert.Contains("backdrop-glass", html, StringComparison.Ordinal);
        Assert.Contains("bg-grain-sm", html, StringComparison.Ordinal);
        Assert.Contains("ring-glow-accent", html, StringComparison.Ordinal);
        Assert.Contains("animate-shimmer-slow", html, StringComparison.Ordinal);

        // Generated CSS from Ravia.Samples.M7d.Web has strict-CSP rules, 4-layer background-image, and trailing @layer ravia-a11y.
        Assert.Contains("@layer ravia-a11y", backend.GeneratedCss, StringComparison.Ordinal);
        Assert.DoesNotContain("data:", backend.GeneratedCss, StringComparison.OrdinalIgnoreCase);

        // ravia-web.css itself must contain ravia-a11y, .ravia-system-material, and zero data: URIs.
        string raviaWebCssPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Ravia.Web", "wwwroot", "ravia-web.css"));
        Assert.True(File.Exists(raviaWebCssPath), $"Expected ravia-web.css at {raviaWebCssPath}");
        string webCss = File.ReadAllText(raviaWebCssPath);
        Assert.Contains("ravia-a11y", webCss, StringComparison.Ordinal);
        Assert.Contains(".ravia-system-material", webCss, StringComparison.Ordinal);
        Assert.Contains(".ravia-material-degraded", webCss, StringComparison.Ordinal);
        Assert.DoesNotContain("data:", webCss, StringComparison.OrdinalIgnoreCase);

        // SystemMaterial capability-off & reduced-transparency degradation.
        using var capBackend = new InMemoryWebDomBackend();
        using var capHost = new RaviaWebHost(capBackend);
        var capFixture = new CapabilityControlledSystemMaterialFixture
        {
            Capabilities = RenderCapabilities.AllGpu,
            Material = WindowMaterial.Sidebar,
        };
        capHost.MountRoot(capFixture);
        string activeHtml = capBackend.RenderHtmlSnapshot();
        Assert.Contains("ravia-system-material ravia-material-sidebar", activeHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("ravia-material-degraded", activeHtml, StringComparison.Ordinal);

        // Clearing RenderCapabilities.SystemMaterial forces ravia-material-degraded.
        capFixture.Capabilities = RenderCapabilities.None;
        capFixture.Refresh();
        capHost.RenderFrame();
        string capOffHtml = capBackend.RenderHtmlSnapshot();
        Assert.Contains("ravia-material-degraded", capOffHtml, StringComparison.Ordinal);

        // Restoring capabilities + enabling PrefersReducedTransparency forces ravia-material-degraded.
        capFixture.Capabilities = RenderCapabilities.AllGpu;
        var reducedTransparency = new AccessibilityPreferences(prefersReducedTransparency: true);
        capHost.UpdateMediaPreferences(in reducedTransparency);
        capFixture.Refresh();
        capHost.RenderFrame();
        string reducedTransHtml = capBackend.RenderHtmlSnapshot();
        Assert.Contains("ravia-material-degraded", reducedTransHtml, StringComparison.Ordinal);

        // Hybrid FrameArena node translation emits strictly ONE box-shadow: and ONE background-image:.
        using var arena = new FrameArena();
        using var arenaBackend = new InMemoryWebDomBackend();
        using var arenaHost = new RaviaWebHost(arenaBackend);
        var hybrid = new HybridArenaWrapperWebComponent(arena)
        {
            Capabilities = RenderCapabilities.AllGpu,
            Patch = CreateFullHybridPatch(),
        };
        arenaHost.MountRoot(hybrid);

        string hybridHtml = arenaBackend.RenderHtmlSnapshot();
        Assert.Equal(1, CountOccurrences(hybridHtml, "box-shadow:"));
        Assert.Equal(1, CountOccurrences(hybridHtml, "background-image:"));
        Assert.Contains("inset ", hybridHtml, StringComparison.Ordinal);
        Assert.Contains("backdrop-filter:", hybridHtml, StringComparison.Ordinal);
        Assert.Contains("ravia-shimmer", hybridHtml, StringComparison.Ordinal);
        Assert.Contains("conic-gradient(", hybridHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("data:", hybridHtml, StringComparison.OrdinalIgnoreCase);

        // Reduced motion / LowPowerMode suppresses shimmer animation cleanly without crashing.
        var reducedMotion = new AccessibilityPreferences(
            prefersReducedMotion: true,
            lowPowerMode: true);
        arenaHost.UpdateMediaPreferences(in reducedMotion);
        hybrid.Refresh();
        arenaHost.RenderFrame();
        string reducedMotionHtml = arenaBackend.RenderHtmlSnapshot();
        Assert.DoesNotContain("animation:ravia-shimmer", reducedMotionHtml, StringComparison.Ordinal);

        // Reduced transparency suppresses backdrop-filter and substitutes opaque surface fill.
        var reducedTransArena = new AccessibilityPreferences(prefersReducedTransparency: true);
        arenaHost.UpdateMediaPreferences(in reducedTransArena);
        hybrid.Refresh();
        arenaHost.RenderFrame();
        string reducedTransArenaHtml = arenaBackend.RenderHtmlSnapshot();
        Assert.DoesNotContain("backdrop-filter:", reducedTransArenaHtml, StringComparison.Ordinal);
        Assert.Contains("background-color:var(--ravia-surface)", reducedTransArenaHtml, StringComparison.Ordinal);

        // Capability-off (RenderCapabilities.None) suppresses backdrop-filter and degrades cleanly.
        var normalPrefs = AccessibilityPreferences.Default;
        arenaHost.UpdateMediaPreferences(in normalPrefs);
        hybrid.Capabilities = RenderCapabilities.None;
        hybrid.Refresh();
        arenaHost.RenderFrame();
        string capNoneArenaHtml = arenaBackend.RenderHtmlSnapshot();
        Assert.DoesNotContain("backdrop-filter:", capNoneArenaHtml, StringComparison.Ordinal);

        // Round 1 Regression: disabling ONLY RenderCapabilities.LiquidGlass (while BackdropBlur stays ON) MUST suppress glass backdrop-filter and emit opaque fallback fill!
        hybrid.Capabilities = RenderCapabilities.AllGpu & ~RenderCapabilities.LiquidGlass;
        hybrid.Patch = new NodeFxPatch(
            mask: NodeFxPatchMask.BackdropGlass,
            backdropFxKind: GpuFxKind.LiquidGlass,
            backdropFxFlags: GpuFxFlags.FresnelRim | GpuFxFlags.ThemeAwareFallback,
            glassParam0: 14f,
            glassParam1: 0.35f,
            glassParam2: 0.08f,
            glassParam3: 0.45f);
        hybrid.Refresh();
        arenaHost.RenderFrame();
        string noLiquidHtml = arenaBackend.RenderHtmlSnapshot();
        Assert.DoesNotContain("backdrop-filter:", noLiquidHtml, StringComparison.Ordinal);
        Assert.Contains("background-color:var(--ravia-surface)", noLiquidHtml, StringComparison.Ordinal);

        // Round 1 Regression: transparent InnerShadow with no other shadow channel MUST NOT emit malformed "box-shadow:;".
        using var transShadowArena = new FrameArena();
        using var transShadowBackend = new InMemoryWebDomBackend();
        using var transShadowHost = new RaviaWebHost(transShadowBackend);
        var transShadowComp = new TransparentInnerShadowArenaComponent(transShadowArena);
        transShadowHost.MountRoot(transShadowComp);
        string transShadowHtml = transShadowBackend.RenderHtmlSnapshot();
        Assert.DoesNotContain("box-shadow:;", transShadowHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("box-shadow:", transShadowHtml, StringComparison.Ordinal);
        // Embedded grain on LiquidGlass descriptor translates to repeating-radial-gradient without data: URI.
        Assert.Contains("repeating-radial-gradient(", transShadowHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("data:", transShadowHtml, StringComparison.OrdinalIgnoreCase);

        // FlutedGlass + Grain patch also translates to repeating-linear-gradient + repeating-radial-gradient without data: URIs.
        hybrid.Capabilities = RenderCapabilities.AllGpu;
        hybrid.Patch = new NodeFxPatch(
            mask: NodeFxPatchMask.BackdropGlass | NodeFxPatchMask.Grain,
            backdropFxKind: GpuFxKind.FlutedGlass,
            backdropFxFlags: GpuFxFlags.FresnelRim | GpuFxFlags.ThemeAwareFallback,
            glassParam0: 24f,
            glassParam1: 0.25f,
            glassParam2: 0f,
            glassParam3: 0.25f,
            grainIntensity: 0.08f);
        hybrid.Refresh();
        arenaHost.RenderFrame();
        string flutedGrainHtml = arenaBackend.RenderHtmlSnapshot();
        Assert.Contains("repeating-linear-gradient(", flutedGrainHtml, StringComparison.Ordinal);
        Assert.Contains("repeating-radial-gradient(", flutedGrainHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("data:", flutedGrainHtml, StringComparison.OrdinalIgnoreCase);
    }

    // Must-Fail Matrix Row #8: Strictly 0 B GC across steady-state native Render, RenderWeb, and WebFrameArenaTranslator FX frames!
    [Fact]
    public void SteadyStateVisualFx_NativeRender_RenderWeb_AndFrameArenaTranslator_AllocateZeroBytesGc()
    {
        RestoreSampleCssProvider();

        // 1. Native Render(ref FrameBuilder) of compiled WebVisualFxShowcase -> 0 B GC.
        using var nativeArena = new FrameArena();
        var nativeHost = new ComponentHost();
        var nativeShowcase = new WebVisualFxShowcase();
        ComponentId nativeId = nativeHost.MountRoot(nativeShowcase);
        InteractionSnapshot emptySnap = default;

        for (int i = 0; i < 5; i++)
        {
            nativeHost.BeginRenderFrame();
            nativeHost.MarkComponentDirty(nativeId);
            FrameBuilder fb = nativeArena.BeginFrame(800f, 600f, 1f, in emptySnap, nativeHost);
            nativeHost.RenderRoot(ref fb, nativeId);
            nativeHost.PruneUnvisitedChildren();
        }

        long nativeBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            nativeHost.BeginRenderFrame();
            nativeHost.MarkComponentDirty(nativeId);
            FrameBuilder fb = nativeArena.BeginFrame(800f, 600f, 1f, in emptySnap, nativeHost);
            nativeHost.RenderRoot(ref fb, nativeId);
            nativeHost.PruneUnvisitedChildren();
        }

        long nativeAfter = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, nativeAfter - nativeBefore);

        // 2. RenderWeb of compiled WebVisualFxShowcase on RaviaWebHost -> 0 B GC.
        using var webBackend = new InMemoryWebDomBackend();
        using var webHost = new RaviaWebHost(webBackend);
        var webShowcase = new WebVisualFxShowcase();
        ComponentId webRootId = webHost.MountRoot(webShowcase);

        Assert.False(webHost.NeedsFrame);
        for (int i = 0; i < 5; i++)
        {
            webHost.Components.MarkComponentDirty(webRootId);
            _ = webHost.RenderFrame();
        }

        long webBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            webHost.Components.MarkComponentDirty(webRootId);
            _ = webHost.RenderFrame();
        }

        long webAfter = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, webAfter - webBefore);
        Assert.False(webHost.NeedsFrame);

        // 3. WebFrameArenaTranslator.TranslateRange on a hybrid M13 FX FrameArena node -> 0 B GC.
        using var hybridArena = new FrameArena();
        using var hybridBackend = new InMemoryWebDomBackend();
        using var hybridHost = new RaviaWebHost(hybridBackend);
        var hybridComp = new HybridArenaFxComponent
        {
            Patch = CreateFullHybridPatch(),
        };
        ComponentId hybridRootId = hybridHost.MountRoot(hybridComp);

        for (int i = 0; i < 5; i++)
        {
            hybridHost.Components.MarkComponentDirty(hybridRootId);
            _ = hybridHost.RenderFrame();
        }

        long hybridBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            hybridHost.Components.MarkComponentDirty(hybridRootId);
            _ = hybridHost.RenderFrame();
        }

        long hybridAfter = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, hybridAfter - hybridBefore);
    }
}
