using Xunit;

namespace Ravia.Web.Tests;

[Collection("WebZeroGc")]
public sealed class LaneBW6bViewportAndMediaTests
{
    private sealed class ResponsiveProbeComponent : RaviaComponent, IRaviaWebRenderable
    {
        public bool ReadRawViewportBox { get; set; }
        public int RenderCount { get; private set; }
        public ViewportInfo ObservedViewport { get; private set; }
        public AccessibilityPreferences ObservedPrefs { get; private set; }

        public void TriggerRender() => StateHasChanged();

        protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
        {
            bool changed = false;
            if (b.TryReadCascadingValue(name: null, out ViewportInfo vp) && !vp.Equals(ObservedViewport))
            {
                ObservedViewport = vp;
                changed = true;
            }

            if (b.TryReadCascadingValue(name: null, out AccessibilityPreferences prefs) && !prefs.Equals(ObservedPrefs))
            {
                ObservedPrefs = prefs;
                changed = true;
            }

            return changed;
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.Text(Style.Default, "probe"u8, selfId.Value, 1u);
        }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            RenderCount++;
            if (ReadRawViewportBox)
            {
                _ = b.ViewportBox;
            }

            b.OpenElement(WebNodeKind.Col, selfId.Value, 1u, "p-2"u8);
            b.Text(selfId.Value, 2u, "text-sm"u8, $"Dpr={ObservedViewport.DpiScale:0.0} RM={ObservedPrefs.PrefersReducedMotion}");
            b.CloseElement();
        }
    }

    [Fact]
    public void ViewportResize_CascadesViewportInfo_And_InvalidatesBreakpointEpoch_ZeroGc()
    {
        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);
        var root = new ResponsiveProbeComponent();

        // Pre-mount UpdateViewport prevents cold-load breakpoint flash.
        var mobileSafeArea = new SafeAreaInsets(44f, 0f, 34f, 0f);
        bool preMountRequestedFrame = host.UpdateViewport(480f, 844f, dpiScale: 2f, InputModality.Touch, mobileSafeArea);
        Assert.False(preMountRequestedFrame);

        host.MountRoot(root, "#app");
        host.RenderFrame();

        Assert.Equal(WindowSizeClass.Compact, root.ObservedViewport.SizeClass);
        Assert.Equal(ViewportOrientation.Portrait, root.ObservedViewport.Orientation);
        Assert.Equal(InputModality.Touch, root.ObservedViewport.InputModality);
        Assert.Equal(2f, root.ObservedViewport.DpiScale);
        Assert.Equal(44f, root.ObservedViewport.SafeArea.Top);
        Assert.Equal(34f, root.ObservedViewport.SafeArea.Bottom);
        Assert.Equal(1, root.RenderCount);

        uint epochCompact = host.BreakpointEpoch;

        // Cross Compact -> Medium (700px wide, landscape, pointer).
        Assert.True(backend.SimulateResize(host, 700f, 540f, dpiScale: 1.5f, InputModality.Pointer));
        host.RenderFrame();

        Assert.Equal(WindowSizeClass.Medium, root.ObservedViewport.SizeClass);
        Assert.Equal(ViewportOrientation.Landscape, root.ObservedViewport.Orientation);
        Assert.Equal(InputModality.Pointer, root.ObservedViewport.InputModality);
        Assert.Equal(1.5f, root.ObservedViewport.DpiScale);
        Assert.True(host.BreakpointEpoch > epochCompact);
        uint epochMedium = host.BreakpointEpoch;

        // Cross Medium -> Expanded (1280px wide).
        Assert.True(backend.SimulateResize(host, 1280f, 800f, dpiScale: 2f, InputModality.Pointer));
        host.RenderFrame();

        Assert.Equal(WindowSizeClass.Expanded, root.ObservedViewport.SizeClass);
        Assert.True(host.BreakpointEpoch > epochMedium);
        int rendersAtExpanded = root.RenderCount;

        // Selective dirtying: 1px resize within same Expanded breakpoint skips re-render when raw ViewportBox was not read!
        Assert.False(backend.SimulateResize(host, 1281f, 800f, dpiScale: 2f, InputModality.Pointer));
        Assert.Equal(rendersAtExpanded, root.RenderCount);

        // Enable raw ViewportBox read and verify 1px resize now DOES trigger a render!
        root.ReadRawViewportBox = true;
        root.TriggerRender();
        host.RenderFrame();
        int rendersAfterRawRead = root.RenderCount;
        Assert.True(backend.SimulateResize(host, 1282f, 800f, dpiScale: 2f, InputModality.Pointer));
        host.RenderFrame();
        Assert.True(root.RenderCount > rendersAfterRawRead);

        // Steady-state 0 B GC verification across live viewport resizes + frames.
        for (int i = 0; i < 4; i++)
        {
            backend.SimulateResize(host, 1280f + i, 800f, dpiScale: 2f, InputModality.Pointer);
            host.RenderFrame();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            float w = (i & 1) == 0 ? 1280f : 1284f;
            backend.SimulateResize(host, w, 800f, dpiScale: 2f, InputModality.Pointer);
            host.RenderFrame();
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
    }

    [Fact]
    public void MediaPreferences_SyncsAccessibilityPreferences_And_StickyThemeOverride()
    {
        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);
        var root = new ResponsiveProbeComponent();

        // Pre-mount OS Dark + ReducedMotion + HighContrast.
        var osDarkA11y = new AccessibilityPreferences(
            prefersReducedMotion: true,
            prefersReducedTransparency: true,
            prefersHighContrast: true,
            invertColors: false,
            systemColorScheme: SystemColorScheme.Dark);
        Assert.True(backend.SimulateMediaPreferences(host, in osDarkA11y));

        host.MountRoot(root, "#app");
        host.RenderFrame();

        Assert.True(root.ObservedPrefs.PrefersReducedMotion);
        Assert.True(root.ObservedPrefs.PrefersHighContrast);
        Assert.True(root.ObservedPrefs.PrefersReducedTransparency);
        Assert.Equal(SystemColorScheme.Dark, root.ObservedPrefs.SystemColorScheme);
        Assert.True(backend.IsDarkTheme);
        Assert.True(backend.IsReducedMotion);
        Assert.True(backend.IsHighContrast);
        Assert.True(backend.IsReducedTransparency);
        Assert.False(backend.IsInvertColors);
        Assert.True(backend.EnvironmentPrefsPatchCount >= 1);

        string htmlDark = backend.RenderHtmlSnapshot();
        Assert.Contains("data-ravia-theme=\"dark\"", htmlDark, StringComparison.Ordinal);
        Assert.Contains("data-ravia-reduced-motion=\"1\"", htmlDark, StringComparison.Ordinal);
        Assert.Contains("data-ravia-reduced-transparency=\"1\"", htmlDark, StringComparison.Ordinal);
        Assert.Contains("data-ravia-high-contrast=\"1\"", htmlDark, StringComparison.Ordinal);

        // Sticky override: calling SetDarkTheme(true) even when ALREADY dark must pin HasManualThemeOverride!
        Assert.False(host.HasManualThemeOverride);
        host.SetDarkTheme(true);
        Assert.True(host.HasManualThemeOverride);
        Assert.True(host.IsDarkTheme);

        // Subsequent OS Light push updates AccessibilityPreferences.SystemColorScheme, but does NOT overwrite manual Dark theme.
        var osLightInvert = new AccessibilityPreferences(
            prefersReducedMotion: false,
            prefersReducedTransparency: false,
            prefersHighContrast: false,
            invertColors: true,
            systemColorScheme: SystemColorScheme.Light);
        Assert.True(backend.SimulateMediaPreferences(host, in osLightInvert));
        host.RenderFrame();

        Assert.Equal(SystemColorScheme.Light, root.ObservedPrefs.SystemColorScheme);
        Assert.True(root.ObservedPrefs.InvertColors);
        Assert.True(host.IsDarkTheme);
        Assert.True(backend.IsDarkTheme);
        Assert.True(backend.IsInvertColors);
        Assert.False(backend.IsReducedMotion);

        // ResetThemeToSystem clears manual override and immediately reconciles to OS Light in O(1).
        host.ResetThemeToSystem();
        Assert.False(host.HasManualThemeOverride);
        Assert.False(host.IsDarkTheme);
        host.RenderFrame();
        Assert.False(backend.IsDarkTheme);
        Assert.Contains("data-ravia-theme=\"light\"", backend.RenderHtmlSnapshot(), StringComparison.Ordinal);

        // Steady-state no-op UpdateMediaPreferences allocates 0 B GC.
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 32; i++)
        {
            Assert.False(host.UpdateMediaPreferences(in osLightInvert));
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
    }
}
