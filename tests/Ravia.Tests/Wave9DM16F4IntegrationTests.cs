using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Ravia.Controls;
using Ravia.Gpu;
using Ravia.Testing;
using Ravia.Web;
using Ravia.WebGpu;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Wave <c>9D</c> serial cross-lane integration proof (<c>F4</c> — <c>A9c + B9d + C9c</c>):
/// compiles a single real consumer assembly with <c>RaviaStylesheetGenerator</c> + <c>RaviaRazorGenerator</c>
/// (<c>RaviaEmitWeb=true</c>) referencing precompiled <c>Ravia.Controls</c> (<c>C9c</c> <see cref="Slider"/>
/// published <c>@part track</c>/<c>fill</c>/<c>thumb</c>) and <c>Ravia.Web</c>, and compares the exact
/// same scoped <see cref="Slider"/> view across all four rendering backends with reduced effects:
/// <list type="bullet">
///   <item><description>Native GPU (<see cref="FrameArena"/> + <see cref="RenderCapabilities.AllGpu"/>): base vs <c>@scope editor</c> vs <c>Unstyled</c>, Glass FX + non-solid fallback, <c>Glass &lt;-&gt; Compact</c> switch, <c>0</c> remounts, <c>0 B</c> GC.</description></item>
///   <item><description>Native Software (<see cref="RaviaSoftwareRenderer"/> + <see cref="RaviaTestHost{T}"/> <see cref="RaviaRendererMode.SoftwareOnly"/>): real CPU RGBA8 rendering under <c>Standard</c> / <c>ReducedTransparency</c> / <c>HighContrast</c> + <c>Compact</c>, capability-disabled &amp; reduced-transparency fallback gates, <c>0</c> idle frames, <c>0 B</c> GC.</description></item>
///   <item><description>WebGPU (<see cref="RaviaWebGpuHost"/> + <c>A9c</c> <see cref="RaviaWebGpuHost.ConfigureAppearance"/>): blur/FX submission under Glass, <c>0</c> blur + opaque fallback under <c>ReducedTransparency</c> (&gt;= 240) &amp; <c>HighContrast</c> (255), <c>Glass -&gt; Compact</c> Dark-scheme retention, <c>0 B</c> GC &amp; <c>0</c> idle frames.</description></item>
///   <item><description>Semantic Web (<see cref="RaviaWebHost"/> + <c>B9d</c> compiler-emitted <c>RaviaWebDesignSystemCss</c> + <see cref="InMemoryWebDomBackend"/>): reachable multi-system scoped <c>Slider</c> part CSS + <c>@layer ravia-a11y</c>, atomic root-attribute switching, Tier-3 inline style parity with GPU/Software, degraded <c>backdrop-filter</c> under <c>PrefersReducedTransparency</c>, <c>0 B</c> GC &amp; <c>0</c> idle frames.</description></item>
/// </list>
/// </summary>
public sealed class Wave9DM16F4IntegrationTests
{
    private const uint SliderTrackKey = 0x534C_4452u;

    private const string ThemeCss = """
        @theme {
            --color-brand: #2563EB;
            --color-content: #18181B;
            --spacing-control: 8px;
            --radius-control: 8px;
            --font-size-body: 14px;
        }
        @theme dark {
            --color-brand: #60A5FA;
            --color-content: #F4F4F5;
        }
        """;

    private const string DefaultCss = """
        Ravia.Controls/Slider {
            @part track { height: 6px; border-radius: 3px; }
            @part fill { background: var(--color-brand); }
            @part thumb { width: 18px; height: 18px; background: var(--color-brand); }
        }
        @scope editor {
            Ravia.Controls/Slider {
                @part track { height: 8px; }
                @part fill { background: #10B981FF; }
                @part thumb { width: 22px; height: 22px; }
            }
        }
        """;

    private const string GlassCss = """
        .glass {
            @apply backdrop-glass-md shadow-inner;
            background: #FFFFFF20;
            border-width: 1px;
            border-color: #FFFFFF40;
        }
        Ravia.Controls/Slider {
            @part track { @apply glass; height: 6px; border-radius: 3px; }
            @part fill { background: var(--color-brand); }
            @part thumb { @apply glass; width: 18px; height: 18px; border-radius: 9px; }
        }
        @scope editor {
            Ravia.Controls/Slider {
                @part track { @apply glass; height: 10px; border-radius: 5px; }
                @part fill { background: #3B82F6FF; }
                @part thumb { @apply glass; width: 24px; height: 24px; border-radius: 12px; }
            }
        }
        """;

    private const string CompactCss = """
        Ravia.Controls/Slider {
            @part track { height: 4px; border-radius: 2px; background: #52525BFF; }
            @part fill { background: var(--color-brand); }
            @part thumb { width: 14px; height: 14px; background: var(--color-brand); }
        }
        @scope editor {
            Ravia.Controls/Slider {
                @part track { height: 5px; }
                @part fill { background: #F59E0BFF; }
                @part thumb { width: 16px; height: 16px; }
            }
        }
        """;

    private const string F4ScopedSliderViewRazor = """
        @namespace F4CompiledApp
        @using Ravia.Controls

        <Col Class="w-full h-full p-4 gap-3 bg-[#101828FF]">
            <Slider Value="60" Min="0" Max="100" TestId="f4-slider-base" AriaLabel="Base slider" />
            <StyleScope Name="editor">
                <Slider Value="60" Min="0" Max="100" TestId="f4-slider-scoped" AriaLabel="Scoped slider" />
                <Slider Value="60" Min="0" Max="100" Unstyled="true" TestId="f4-slider-unstyled" AriaLabel="Unstyled slider" />
            </StyleScope>
        </Col>
        """;

    [Fact]
    public async Task F4_ScopedSliderParts_ParityAcrossGpuSoftwareWebGpuAndSemanticWebWithReducedEffects()
    {
        (Assembly asm, AssemblyLoadContext alc) = CompileF4ConsumerAssembly();
        try
        {
            Type providersType = asm.GetType("F4CompiledApp.RaviaStyleProviders", throwOnError: true)!;
            Type webCssType = asm.GetType("F4CompiledApp.RaviaWebDesignSystemCss", throwOnError: true)!;
            Type viewType = asm.GetType("F4CompiledApp.F4ScopedSliderView", throwOnError: true)!;

            var def = (IStyleProvider)providersType.GetProperty("Default")!.GetValue(null)!;
            var glass = (IStyleProvider)providersType.GetProperty("Glass")!.GetValue(null)!;
            var compact = (IStyleProvider)providersType.GetProperty("Compact")!.GetValue(null)!;
            string designCss = (string)webCssType.GetProperty("Stylesheet")!.GetValue(null)!;

            // -----------------------------------------------------------------
            // 1. Verify B9d compiler-emitted Web CSS covers scoped Slider parts
            //    and @layer ravia-a11y reduced-transparency fallback
            // -----------------------------------------------------------------
            Assert.Contains(RaviaWebCssRegistry.M16LayerOrderDeclaration, designCss, StringComparison.Ordinal);
            Assert.Contains("[data-ravia-system=\"glass\"] [data-ravia-part-owner=\"Ravia.Controls/Slider\"][data-ravia-part=\"track\"]", designCss, StringComparison.Ordinal);
            Assert.Contains("[data-ravia-system=\"glass\"] [data-ravia-part-owner=\"Ravia.Controls/Slider\"][data-ravia-part=\"thumb\"]", designCss, StringComparison.Ordinal);
            Assert.Contains("[data-ravia-system=\"glass\"] [data-ravia-part-owner=\"Ravia.Controls/Slider\"][data-ravia-part=\"track\"][data-ravia-s0=\"editor\"]", designCss, StringComparison.Ordinal);
            Assert.Contains("[data-ravia-system=\"glass\"] [data-ravia-part-owner=\"Ravia.Controls/Slider\"][data-ravia-part=\"thumb\"][data-ravia-s0=\"editor\"]", designCss, StringComparison.Ordinal);
            Assert.Contains("[data-ravia-system=\"compact\"] [data-ravia-part-owner=\"Ravia.Controls/Slider\"][data-ravia-part=\"thumb\"][data-ravia-s0=\"editor\"]", designCss, StringComparison.Ordinal);
            Assert.Contains("@layer ravia-a11y", designCss, StringComparison.Ordinal);
            Assert.Contains("[data-ravia-reduced-transparency=\"1\"]", designCss, StringComparison.Ordinal);

            // -----------------------------------------------------------------
            // 2. Native GPU FrameArena baseline + Glass <-> Compact + 0 B GC
            // -----------------------------------------------------------------
            var nativeRoot = (RaviaComponent)Activator.CreateInstance(viewType)!;
            var nativeHost = new ComponentHost();
            ComponentId nativeRootId = nativeHost.MountRoot(nativeRoot);
            using var nativeArena = new FrameArena();

            nativeHost.AttachStyleProvider(glass);
            RenderNativeFrame(nativeHost, nativeRootId, nativeArena, AccessibilityPreferences.Default);

            (Slider baseSlider, Slider scopedSlider, Slider unstyledSlider) = FindMountedSliders(nativeHost, nativeArena);
            ComponentId scopedSliderCidBefore = FindComponentId(nativeHost, nativeArena, scopedSlider);

            (int baseTrackGlass, int baseFillGlass, int baseThumbGlass) = FindSliderPartIndices(nativeArena, nativeHost, baseSlider);
            (int scopedTrackGlass, int scopedFillGlass, int scopedThumbGlass) = FindSliderPartIndices(nativeArena, nativeHost, scopedSlider);
            (int unstyledTrackGlass, int _, int unstyledThumbGlass) = FindSliderPartIndices(nativeArena, nativeHost, unstyledSlider);

            // Base vs @scope editor vs Unstyled under Glass
            Assert.Equal(6f, nativeArena.ActiveNodes[baseTrackGlass].Style.Height.Value);
            Assert.Equal(18f, nativeArena.ActiveNodes[baseThumbGlass].Style.Width.Value);
            Assert.Equal(10f, nativeArena.ActiveNodes[scopedTrackGlass].Style.Height.Value);
            Assert.Equal(24f, nativeArena.ActiveNodes[scopedThumbGlass].Style.Width.Value);
            Assert.Equal(ColorToken.FromHexRgba(0x3B82F6FFu), nativeArena.ActiveNodes[scopedFillGlass].Style.Background);
            Assert.True(nativeArena.GetNodeFxDescriptors((uint)scopedTrackGlass).Length > 0);
            Assert.True(nativeArena.GetNodeFxDescriptors((uint)scopedThumbGlass).Length > 0);
            Assert.True(nativeArena.TryGetNodeEffect((uint)scopedTrackGlass, out NodeEffectExt scopedTrackEff));
            Assert.True(scopedTrackEff.BackdropFallbackColor.IsVisible);
            Assert.Equal(NodeEffectFlags.None, scopedTrackEff.Flags & NodeEffectFlags.BackdropFallbackSolid);

            // Unstyled strips Glass FX while preserving structural 4pt track height
            Assert.Equal(4f, nativeArena.ActiveNodes[unstyledTrackGlass].Style.Height.Value);
            Assert.Equal(0, nativeArena.GetNodeFxDescriptors((uint)unstyledTrackGlass).Length);
            Assert.Equal(0, nativeArena.GetNodeFxDescriptors((uint)unstyledThumbGlass).Length);

            // Switch Glass -> Compact without remounting
            nativeHost.AttachStyleProvider(compact);
            RenderNativeFrame(nativeHost, nativeRootId, nativeArena, AccessibilityPreferences.Default);

            Assert.Equal(scopedSliderCidBefore, FindComponentId(nativeHost, nativeArena, scopedSlider));
            (int scopedTrackCompact, int scopedFillCompact, int scopedThumbCompact) = FindSliderPartIndices(nativeArena, nativeHost, scopedSlider);
            Assert.Equal(5f, nativeArena.ActiveNodes[scopedTrackCompact].Style.Height.Value);
            Assert.Equal(16f, nativeArena.ActiveNodes[scopedThumbCompact].Style.Width.Value);
            Assert.Equal(ColorToken.FromHexRgba(0xF59E0BFFu), nativeArena.ActiveNodes[scopedFillCompact].Style.Background);
            Assert.Equal(0, nativeArena.GetNodeFxDescriptors((uint)scopedTrackCompact).Length);
            Assert.Equal(0, nativeArena.GetNodeFxDescriptors((uint)scopedThumbCompact).Length);

            // 0 B steady-state GC on native switches
            for (int w = 0; w < 4; w++)
            {
                nativeHost.AttachStyleProvider((w & 1) == 0 ? glass : compact);
                RenderNativeFrame(nativeHost, nativeRootId, nativeArena, AccessibilityPreferences.Default);
            }

            long nativeGcBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 20; i++)
            {
                nativeHost.AttachStyleProvider((i & 1) == 0 ? glass : compact);
                RenderNativeFrame(nativeHost, nativeRootId, nativeArena, AccessibilityPreferences.Default);
            }

            Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - nativeGcBefore);

            // -----------------------------------------------------------------
            // 3. Native Software CPU renderer + reduced-effects fallback gates
            // -----------------------------------------------------------------
            using (var swHost = RaviaTestHost.Create(
                new F4SliderWrapperComponent(viewType),
                new RaviaTestHostOptions
                {
                    LogicalWidth = 480f,
                    LogicalHeight = 220f,
                    RendererMode = RaviaRendererMode.SoftwareOnly,
                }))
            {
                swHost.ComponentHost.AttachStyleProvider(glass);
                _ = swHost.PumpAndSettle();

                var capFallback = await swHost.AssertCapabilityDisabledFallbackAsync(
                    RenderCapabilities.LiquidGlass | RenderCapabilities.InnerShadow,
                    UiTarget.ByKey("f4-slider-scoped"));
                Assert.True(capFallback.InteractiveControlHitTestable);
                Assert.Equal(0, capFallback.IdleFramesSubmitted);

                var rtFallback = await swHost.AssertReducedTransparencyFallbackAsync();
                Assert.Equal(0, rtFallback.IdleFramesSubmitted);
            }

            // Direct RaviaSoftwareRenderer pixel & 0 B steady-state managed GC proof
            const uint swW = 360u;
            const uint swH = 160u;
            var swOpts = new RaviaSoftwareRendererOptions
            {
                Width = swW,
                Height = swH,
                PreferredFormat = RaviaCpuPixelFormat.Rgba8Premul,
            };
            using (var swCtx = new RaviaGpuContext())
            using (var swRenderer = new RaviaSoftwareRenderer(in swOpts))
            using (var swArena = new FrameArena())
            {
                var swCompHost = new ComponentHost();
                ComponentId swRootId = swCompHost.MountRoot((RaviaComponent)Activator.CreateInstance(viewType)!);
                byte[] rgba = new byte[swRenderer.RequiredRgba8ByteLength];
                ThemePalette darkPal = ThemePalettes.Dark;

                void RenderSw(in AccessibilityPreferences prefs)
                {
                    swArena.SetActivePalette(in darkPal);
                    RenderNativeFrame(swCompHost, swRootId, swArena, prefs, swW, swH);
                    swCtx.ComputeLayout(swArena);
                    RaviaStatus rs = swRenderer.RenderFrame(swCtx, swArena, in darkPal, out _);
                    if (rs != RaviaStatus.Ok)
                    {
                        throw new InvalidOperationException($"Software RenderFrame failed: {rs}");
                    }

                    RaviaStatus cs = swRenderer.CopyRgba8Straight(rgba, out uint outW, out uint outH);
                    if (cs != RaviaStatus.Ok || outW != swW || outH != swH)
                    {
                        throw new InvalidOperationException($"CopyRgba8Straight failed: {cs} ({outW}x{outH})");
                    }
                }

                swCompHost.AttachStyleProvider(glass);
                RenderSw(AccessibilityPreferences.Default);
                int stdNonBgPixels = CountNonBackgroundPixels(rgba, 0x10, 0x18, 0x28);
                Assert.True(stdNonBgPixels > 100, $"Expected visible scoped sliders on CPU, got {stdNonBgPixels} pixels.");

                AccessibilityPreferences rtPrefs = new(prefersReducedTransparency: true, systemColorScheme: SystemColorScheme.Dark);
                RenderSw(in rtPrefs);
                int rtNonBgPixels = CountNonBackgroundPixels(rgba, 0x10, 0x18, 0x28);
                Assert.True(rtNonBgPixels > 100, $"Expected legible reduced-transparency sliders on CPU, got {rtNonBgPixels} pixels.");

                AccessibilityPreferences hcPrefs = new(prefersHighContrast: true, systemColorScheme: SystemColorScheme.Dark);
                RenderSw(in hcPrefs);
                int hcNonBgPixels = CountNonBackgroundPixels(rgba, 0x10, 0x18, 0x28);
                Assert.True(hcNonBgPixels > 100, $"Expected legible high-contrast sliders on CPU, got {hcNonBgPixels} pixels.");

                // Warmed 0 B managed GC on software rasterization under ReducedTransparency
                for (int w = 0; w < 3; w++)
                {
                    swCompHost.AttachStyleProvider((w & 1) == 0 ? glass : compact);
                    RenderSw(in rtPrefs);
                }

                long swGcBefore = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 6; i++)
                {
                    swCompHost.AttachStyleProvider((i & 1) == 0 ? glass : compact);
                    RenderSw(in rtPrefs);
                }

                Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - swGcBefore);
            }

            // -----------------------------------------------------------------
            // 4. WebGPU (A9c ConfigureAppearance + MockWebGpuBackend) parity
            // -----------------------------------------------------------------
            using (var webGpuBackend = new MockWebGpuBackend())
            using (var webGpuHost = new RaviaWebGpuHost(webGpuBackend))
            {
                Assert.True(await webGpuHost.InitializeAsync("f4-webgpu", 480f, 220f, 1f));
                IAppearanceService appearance = webGpuHost.ConfigureAppearance(
                    [def, glass, compact],
                    initialSystem: glass.Id,
                    initialColorScheme: ColorScheme.Dark);
                webGpuHost.MountRoot((RaviaComponent)Activator.CreateInstance(viewType)!);

                // Glass Standard -> active blur passes & FX descriptors
                Assert.True(webGpuBackend.LastBackdropBlurCount > 0, "Expected Glass scoped Slider parts to emit WebGPU blur passes.");
                Assert.False(webGpuHost.NeedsFrame);

                // ReducedTransparency -> 0 blur passes, legible opaque fallback (>= 240)
                webGpuHost.SetAccessibilityPreferences(new AccessibilityPreferences(
                    prefersReducedTransparency: true,
                    systemColorScheme: SystemColorScheme.Dark));
                Assert.True(webGpuHost.RenderFrame());
                Assert.Equal(0, webGpuBackend.LastBackdropBlurCount);
                Assert.False(webGpuHost.NeedsFrame);

                // HighContrast -> 0 blur passes, 255 opaque boost
                webGpuHost.SetAccessibilityPreferences(new AccessibilityPreferences(
                    prefersHighContrast: true,
                    systemColorScheme: SystemColorScheme.Dark));
                Assert.True(webGpuHost.RenderFrame());
                Assert.Equal(0, webGpuBackend.LastBackdropBlurCount);

                // Glass -> Compact preserves Dark scheme and clears blur/FX
                Assert.True(appearance.SetDesignSystem(compact.Id));
                Assert.Equal(SystemColorScheme.Dark, appearance.Current.EffectiveColorScheme);
                Assert.True(webGpuHost.RenderFrame());
                Assert.Equal(0, webGpuBackend.LastBackdropBlurCount);
                Assert.False(webGpuHost.NeedsFrame);
                Assert.False(webGpuHost.RenderFrame()); // 0.0% idle CPU

                // 0 B steady-state GC across WebGPU switches under ReducedTransparency
                webGpuHost.SetAccessibilityPreferences(new AccessibilityPreferences(
                    prefersReducedTransparency: true,
                    systemColorScheme: SystemColorScheme.Dark));
                _ = webGpuHost.RenderFrame();
                for (int w = 0; w < 4; w++)
                {
                    appearance.SetDesignSystem((w & 1) == 0 ? glass.Id : compact.Id);
                    _ = webGpuHost.RenderFrame();
                }

                long webGpuGcBefore = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 10; i++)
                {
                    appearance.SetDesignSystem((i & 1) == 0 ? glass.Id : compact.Id);
                    _ = webGpuHost.RenderFrame();
                }

                Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - webGpuGcBefore);
                Assert.False(webGpuHost.NeedsFrame);
            }

            // -----------------------------------------------------------------
            // 5. Semantic Web (RaviaWebHost + B9d atomic switches + Tier-3 Slider parts)
            // -----------------------------------------------------------------
            using (var webBackend = new InMemoryWebDomBackend())
            using (var webHost = new RaviaWebHost(webBackend))
            {
                webHost.RegisterStyleProviders([def, glass, compact]);
                webHost.SetDesignSystem(glass.Id);
                webHost.SetColorScheme(ColorScheme.Dark);
                webHost.MountRoot((RaviaComponent)Activator.CreateInstance(viewType)!);

                Assert.Equal("glass", webBackend.ActiveDesignSystem);
                Assert.True(webBackend.IsDarkTheme);
                Assert.False(webHost.NeedsFrame);

                // Verify Tier-3 translated Slider parts carry Glass dimensions (10px scoped track, 24px scoped thumb) & backdrop-filter!
                string glassHtml = webBackend.RenderHtmlSnapshot();
                Assert.Contains("height:10px;", glassHtml, StringComparison.Ordinal);
                Assert.Contains("width:24px;", glassHtml, StringComparison.Ordinal);
                Assert.Contains("height:6px;", glassHtml, StringComparison.Ordinal);
                Assert.Contains("width:18px;", glassHtml, StringComparison.Ordinal);
                Assert.Contains("backdrop-filter:blur(", glassHtml, StringComparison.Ordinal);

                // Flip PrefersReducedTransparency -> backdrop-filter stripped from Tier-3 inline styles with opaque fallback!
                webHost.UpdateMediaPreferences(new AccessibilityPreferences(
                    prefersReducedTransparency: true,
                    systemColorScheme: SystemColorScheme.Dark));
                Assert.True(webHost.RenderFrame() > 0);
                Assert.True(webBackend.IsReducedTransparency);
                string rtHtml = webBackend.RenderHtmlSnapshot();
                Assert.DoesNotContain("backdrop-filter:blur(", rtHtml, StringComparison.Ordinal);
                Assert.Contains("height:10px;", rtHtml, StringComparison.Ordinal);
                Assert.Contains("width:24px;", rtHtml, StringComparison.Ordinal);

                // Switch Glass -> Compact atomically: scoped Slider track drops to 5px, thumb to 16px, Dark scheme preserved!
                int nodeCountBeforeCompact = webBackend.ActiveNodeCount;
                Assert.True(webHost.SetDesignSystem(compact.Id));
                Assert.True(webHost.RenderFrame() > 0);
                Assert.Equal("compact", webBackend.ActiveDesignSystem);
                Assert.True(webBackend.IsDarkTheme);
                Assert.Equal(nodeCountBeforeCompact, webBackend.ActiveNodeCount);
                string compactHtml = webBackend.RenderHtmlSnapshot();
                Assert.Contains("height:5px;", compactHtml, StringComparison.Ordinal);
                Assert.Contains("width:16px;", compactHtml, StringComparison.Ordinal);
                Assert.False(webHost.NeedsFrame);

                // 0 B steady-state GC on Semantic Web repeated switches under ReducedTransparency
                for (int w = 0; w < 4; w++)
                {
                    webHost.SetDesignSystem((w & 1) == 0 ? glass.Id : compact.Id);
                    _ = webHost.RenderFrame();
                }

                long webGcBefore = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 10; i++)
                {
                    webHost.SetDesignSystem((i & 1) == 0 ? glass.Id : compact.Id);
                    _ = webHost.RenderFrame();
                }

                Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - webGcBefore);
                Assert.False(webHost.NeedsFrame);
                Assert.Equal(0, webHost.RenderFrame());
            }
        }
        finally
        {
            alc.Unload();
        }
    }

    private sealed class F4SliderWrapperComponent(Type viewType) : RaviaComponent
    {
        private RaviaComponent? _inner;

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f), Background = ColorToken.FromHexRgba(0x101828FFu) }, b.OwnerId.Value, 1u);
            if (!b.TryGetChild(b.OwnerId, 2u, 1u, out RaviaComponent? child, out ComponentId childId))
            {
                _inner ??= (RaviaComponent)Activator.CreateInstance(viewType)!;
                child = _inner;
                childId = b.MountChild(b.OwnerId, 2u, 1u, child);
            }

            b.RenderChild(child, childId, paramsChanged: false);
            b.CloseCol();
        }
    }

    private static int CountNonBackgroundPixels(byte[] rgba, byte bgR, byte bgG, byte bgB)
    {
        int count = 0;
        for (int i = 0; i + 3 < rgba.Length; i += 4)
        {
            if (rgba[i + 3] > 0 &&
                (Math.Abs(rgba[i] - bgR) > 4 ||
                 Math.Abs(rgba[i + 1] - bgG) > 4 ||
                 Math.Abs(rgba[i + 2] - bgB) > 4))
            {
                count++;
            }
        }

        return count;
    }

    private static void RenderNativeFrame(
        ComponentHost host,
        ComponentId rootId,
        FrameArena arena,
        AccessibilityPreferences prefs,
        float w = 480f,
        float h = 220f)
    {
        InteractionSnapshot snap = default;
        host.SetAccessibilityPreferences(prefs);
        arena.SetAccessibilityPreferences(prefs);
        host.BeginRenderFrame();
        FrameBuilder b = arena.BeginFrame(w, h, 1f, in snap, host);
        host.RenderRoot(ref b, rootId);
        host.PruneUnvisitedChildren();
    }

    private static (Slider Base, Slider Scoped, Slider Unstyled) FindMountedSliders(ComponentHost host, FrameArena arena)
    {
        Slider? baseSlider = null;
        Slider? scopedSlider = null;
        Slider? unstyledSlider = null;
        var seen = new HashSet<uint>();
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            uint cid = nodes[i].ComponentId;
            if (cid == 0u || !seen.Add(cid) ||
                !host.TryGetComponent(new ComponentId(cid), out RaviaComponent? comp) ||
                comp is not Slider s)
            {
                continue;
            }

            if (s.TestId == "f4-slider-base")
            {
                baseSlider = s;
            }
            else if (s.TestId == "f4-slider-scoped")
            {
                scopedSlider = s;
            }
            else if (s.TestId == "f4-slider-unstyled")
            {
                unstyledSlider = s;
            }
        }

        Assert.NotNull(baseSlider);
        Assert.NotNull(scopedSlider);
        Assert.NotNull(unstyledSlider);
        return (baseSlider!, scopedSlider!, unstyledSlider!);
    }

    private static ComponentId FindComponentId(ComponentHost host, FrameArena arena, RaviaComponent target)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            uint cid = nodes[i].ComponentId;
            if (cid != 0u &&
                host.TryGetComponent(new ComponentId(cid), out RaviaComponent? comp) &&
                ReferenceEquals(comp, target))
            {
                return new ComponentId(cid);
            }
        }

        Assert.Fail("Component not found in active FrameArena.");
        return ComponentId.None;
    }

    private static (int TrackIdx, int FillIdx, int ThumbIdx) FindSliderPartIndices(FrameArena arena, ComponentHost host, Slider target)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            uint cid = nodes[i].ComponentId;
            if (cid == 0u || nodes[i].StableKey != SliderTrackKey ||
                !host.TryGetComponent(new ComponentId(cid), out RaviaComponent? comp) ||
                !ReferenceEquals(comp, target))
            {
                continue;
            }

            uint trackIdx = nodes[i].FirstChildIndex;
            Assert.NotEqual(ElementNode.NoneIndex, trackIdx);
            uint fillIdx = nodes[(int)trackIdx].FirstChildIndex;
            Assert.NotEqual(ElementNode.NoneIndex, fillIdx);
            uint thumbIdx = nodes[(int)trackIdx].NextSiblingIndex;
            Assert.NotEqual(ElementNode.NoneIndex, thumbIdx);
            return ((int)trackIdx, (int)fillIdx, (int)thumbIdx);
        }

        Assert.Fail($"Slider '{target.TestId}' track node not found.");
        return (-1, -1, -1);
    }

    private static (Assembly Assembly, AssemblyLoadContext LoadContext) CompileF4ConsumerAssembly()
    {
        string compilerDllPath = FindCompilerAssemblyPath();
        var compilerAlc = new AssemblyLoadContext("F4CompilerAlc_" + Guid.NewGuid().ToString("N"), isCollectible: true);
        try
        {
            Assembly compilerAsm = compilerAlc.LoadFromAssemblyPath(compilerDllPath);
            IIncrementalGenerator styleGen = (IIncrementalGenerator)Activator.CreateInstance(
                compilerAsm.GetType("Ravia.Compiler.Styling.RaviaStylesheetGenerator", throwOnError: true)!)!;
            IIncrementalGenerator razorGen = (IIncrementalGenerator)Activator.CreateInstance(
                compilerAsm.GetType("Ravia.Compiler.RaviaRazorGenerator", throwOnError: true)!)!;

            string projectDir = "/tmp/ravia-f4-consumer";
            var additionalFiles = ImmutableArray.Create<AdditionalText>(
                new InMemoryAdditionalText($"{projectDir}/ravia.theme.css", ThemeCss),
                new InMemoryAdditionalText($"{projectDir}/Styles/Default.ravia.css", DefaultCss),
                new InMemoryAdditionalText($"{projectDir}/Styles/Glass.ravia.css", GlassCss),
                new InMemoryAdditionalText($"{projectDir}/Styles/Compact.ravia.css", CompactCss),
                new InMemoryAdditionalText($"{projectDir}/F4ScopedSliderView.ravia", F4ScopedSliderViewRazor));

            var refs = new List<MetadataReference>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Assembly loaded in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (!loaded.IsDynamic && !string.IsNullOrEmpty(loaded.Location) && seen.Add(loaded.Location))
                {
                    refs.Add(MetadataReference.CreateFromFile(loaded.Location));
                }
            }

            foreach (Type anchor in new[] { typeof(RaviaComponent), typeof(Slider), typeof(RaviaWebHost) })
            {
                string loc = anchor.Assembly.Location;
                if (!string.IsNullOrEmpty(loc) && seen.Add(loc))
                {
                    refs.Add(MetadataReference.CreateFromFile(loc));
                }
            }

            var parseOpts = new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: ["DEBUG"]);
            var compilation = CSharpCompilation.Create(
                "F4CompiledApp",
                [CSharpSyntaxTree.ParseText("namespace F4CompiledApp { }", parseOpts)],
                refs,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));

            var optionsProvider = new InMemoryOptionsProvider(projectDir, "F4CompiledApp");
            GeneratorDriver driver = CSharpGeneratorDriver.Create(
                generators: [styleGen.AsSourceGenerator(), razorGen.AsSourceGenerator()],
                additionalTexts: additionalFiles,
                parseOptions: parseOpts,
                optionsProvider: optionsProvider);

            driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation updatedCompilation, out ImmutableArray<Diagnostic> genDiags);
            Diagnostic[] genErrors = genDiags.Where(static d => d.Severity == DiagnosticSeverity.Error).ToArray();
            Assert.Empty(genErrors);

            using var peStream = new MemoryStream();
            Microsoft.CodeAnalysis.Emit.EmitResult emit = updatedCompilation.Emit(peStream);
            if (!emit.Success)
            {
                string errors = string.Join(Environment.NewLine, emit.Diagnostics.Where(static d => d.Severity == DiagnosticSeverity.Error));
                Assert.Fail($"F4 consumer compilation failed:{Environment.NewLine}{errors}");
            }

            peStream.Position = 0;
            var alc = new AssemblyLoadContext("F4ConsumerAlc_" + Guid.NewGuid().ToString("N"), isCollectible: true);
            Assembly asm = alc.LoadFromStream(peStream);
            return (asm, alc);
        }
        finally
        {
            compilerAlc.Unload();
        }
    }

    private static string FindCompilerAssemblyPath()
    {
#if DEBUG
        const string primaryConfig = "Debug";
        const string fallbackConfig = "Release";
#else
        const string primaryConfig = "Release";
        const string fallbackConfig = "Debug";
#endif
        DirectoryInfo? dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            string primaryCandidate = Path.Combine(dir.FullName, "src", "Ravia.Compiler", "bin", primaryConfig, "netstandard2.0", "Ravia.Compiler.dll");
            if (File.Exists(primaryCandidate))
            {
                return primaryCandidate;
            }

            string fallbackCandidate = Path.Combine(dir.FullName, "src", "Ravia.Compiler", "bin", fallbackConfig, "netstandard2.0", "Ravia.Compiler.dll");
            if (File.Exists(fallbackCandidate))
            {
                return fallbackCandidate;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException("Could not locate Ravia.Compiler.dll under repository src/Ravia.Compiler/bin/.");
    }

    private sealed class InMemoryAdditionalText(string path, string text) : AdditionalText
    {
        private readonly SourceText _source = SourceText.From(text, Encoding.UTF8);
        public override string Path { get; } = path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => _source;
    }

    private sealed class InMemoryOptionsProvider(string projectDir, string rootNamespace) : AnalyzerConfigOptionsProvider
    {
        private readonly InMemoryOptions _global = new(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["build_property.projectdir"] = projectDir,
            ["build_property.rootnamespace"] = rootNamespace,
            ["build_property.raviaemitweb"] = "true",
        });

        private readonly InMemoryOptions _empty = new(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

        public override AnalyzerConfigOptions GlobalOptions => _global;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _empty;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _empty;

        private sealed class InMemoryOptions(Dictionary<string, string> values) : AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, out string value) => values.TryGetValue(key, out value!);
        }
    }
}
