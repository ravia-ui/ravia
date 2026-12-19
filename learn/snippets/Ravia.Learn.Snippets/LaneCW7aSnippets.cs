using Ravia.Controls;
using Ravia.Fx;
using Ravia.Testing;

namespace Ravia.Learn.Snippets;

/// <summary>
/// Compile-checked snippets for Wave 7B Slice C7a (<c>M14c</c>): declarative <see cref="CapabilityView"/>
/// GPU-only and protected-media fallbacks, theme-safe static <c>Ravia.Fx</c> substitutes under
/// <see cref="RenderCapabilities.None"/>, and <see cref="RaviaTestHost.CreateSoftwareOnly{TComponent}"/>
/// visual linting.
/// </summary>
public static class LaneCW7aSnippets
{
    private static readonly byte[] s_minimalPng1x1 =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
        0x08, 0x06, 0x00, 0x00, 0x00, 0x1F, 0x15, 0xC4,
        0x89, 0x00, 0x00, 0x00, 0x0A, 0x49, 0x44, 0x41,
        0x54, 0x78, 0x9C, 0x63, 0x00, 0x01, 0x00, 0x00,
        0x05, 0x00, 0x01, 0x0D, 0x0A, 0x2D, 0xB4, 0x00,
        0x00, 0x00, 0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE,
        0x42, 0x60, 0x82,
    ];

    private static readonly ImageSource s_previewSource =
        ImageSource.FromBytes("snippet-fluid-preview", s_minimalPng1x1);

    private static readonly RenderFragmentDelegate s_previewFragmentThunk = static (_, ref b, id, _) =>
    {
        Style imgStyle = Style.Default with
        {
            Width = Dimension.Px(64f),
            Height = Dimension.Px(64f),
            BorderRadius = Corners.All(8f),
        };
        _ = b.Image(
            in imgStyle,
            in s_previewSource,
            fitOverride: ImageFit.Contain,
            componentId: id.Value,
            stableKey: 1u,
            altText: "Static snapshot rendered inside PreviewContent");
    };

    /// <summary>Creates a compute-gated <see cref="CapabilityView"/> with a programmatic static preview image.</summary>
    public static CapabilityView CreateComputeFallbackWithPreviewImage() =>
        new()
        {
            RequiredCapabilities = RenderCapabilities.ComputeShaders,
            Title = "Fluid Simulation Viewport",
            Description = "GPU compute shaders are unavailable in built-in CPU mode. Showing static preview.",
            PreviewImage = s_previewSource,
            PreviewImageAlt = "Static snapshot of fluid density field",
            TestId = "snippet-fluid-cap",
            Style = StyleOverride.Empty
                .WithWidth(Dimension.Percent(100f))
                .WithHeight(Dimension.Px(200f)),
        };

    /// <summary>
    /// Creates a compute-gated <see cref="CapabilityView"/> using a declarative <see cref="CapabilityView.PreviewContent"/>
    /// fragment (the pattern used in <c>.ravia</c> markup for compile-time <c>&lt;Image Src="asset://..." /&gt;</c> assets).
    /// </summary>
    public static CapabilityView CreateComputeFallbackWithPreviewContent(RaviaComponent owner, ComponentId ownerId) =>
        new()
        {
            RequiredCapabilities = RenderCapabilities.ComputeShaders,
            Title = "Fluid Simulation Viewport",
            Description = "GPU compute shaders are unavailable in built-in CPU mode. Showing PreviewContent slot.",
            PreviewContent = new RenderFragment(owner, ownerId, s_previewFragmentThunk),
            TestId = "snippet-fluid-preview-content",
            Style = StyleOverride.Empty
                .WithWidth(Dimension.Percent(100f))
                .WithHeight(Dimension.Px(200f)),
        };

    /// <summary>Creates a DRM-protected <see cref="CapabilityView"/> that suppresses preview readback when unavailable.</summary>
    public static CapabilityView CreateProtectedMediaFallback() =>
        new()
        {
            RequiredCapabilities = RenderCapabilities.ComputeShaders,
            IsProtectedContent = true,
            Title = "Protected Video Stream",
            PreviewImage = ImageSource.FromBytes("snippet-drm-suppressed", s_minimalPng1x1),
            TestId = "snippet-drm-cap",
            Style = StyleOverride.Empty
                .WithWidth(Dimension.Percent(100f))
                .WithHeight(Dimension.Px(180f)),
        };

    /// <summary>Creates a theme-adaptive <see cref="FxFill"/> whose CPU fallback resolves <see cref="ThemeColorId.SurfaceElevated"/>.</summary>
    public static FxFill CreateThemeAdaptiveFxCard() =>
        new()
        {
            Spec = FxSpec.LiquidMetal(),
            Animated = false,
            AriaLabel = "Adaptive status panel",
            TestId = "snippet-adaptive-fx",
            Style = StyleOverride.Empty
                .WithWidth(Dimension.Percent(100f))
                .WithPadding(Edges.All(16f)),
        };

    /// <summary>Creates a branded dark <see cref="FxFill"/> with an explicit opaque dark <see cref="FxFill.FallbackColor"/>.</summary>
    public static FxFill CreateBrandedDarkFxCard() =>
        new()
        {
            Spec = FxSpec.Aurora(),
            FallbackColor = ColorToken.FromHexRgba(0x0A1224FFu),
            Animated = false,
            AriaLabel = "Branded Aurora hero",
            TestId = "snippet-branded-fx",
        };

    /// <summary>
    /// Runs a software-only <see cref="VisualLinter"/> + zero-GC verification pass on a <see cref="CapabilityView"/>.
    /// </summary>
    public static void VerifySoftwareFallbackHost()
    {
        using RaviaTestHost<CapabilityView> host = RaviaTestHost.CreateSoftwareOnly(
            CreateComputeFallbackWithPreviewImage(),
            logicalWidth: 640f,
            logicalHeight: 360f);

        host.AssertNoWgpuInitialized();
        host.PumpAndSettle();
        host.AssertNoVisualIssues(new VisualLintOptions { Rules = VisualLintRule.All });
        host.AssertSteadyStateZeroGc(warmupFrames: 3, measuredFrames: 10);
        host.AssertIdleZeroRenders();
    }
}
