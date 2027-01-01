using Ravia.Gpu;
using Ravia.Host;
using Xunit;
using static Ravia.Tests.LaneDW2MultiWindowAndFileDropTestsSupport;

namespace Ravia.Rendering.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneDW2MultiWindowAndFileDropTests
{
    [Fact]
    public void SecondaryComponentScene_InheritsAppConfigurationAndIsolatesGpuImageCaches()
    {
        RaviaAppConfiguration config = RaviaAppBuilder.Create()
            .UseTheme(light: ThemePalettes.Light, dark: ThemePalettes.Dark, initialDark: false)
            .UseFocusRingMode(FocusRingMode.Always)
            .UseRoot<SecondaryProbeComponent>()
            .BuildConfiguration();

        ComponentScene<RaviaComponent> mainScene = ComponentSceneFactory.CreateForSecondaryComponent(new SecondaryProbeComponent(), config);
        ComponentScene<RaviaComponent> secondaryScene = ComponentSceneFactory.CreateForSecondaryComponent(new SecondaryProbeComponent(), config);
        ComponentSceneFactory.MountDeferredRootIfPending(mainScene);
        ComponentSceneFactory.MountDeferredRootIfPending(secondaryScene);

        // Both scenes inherit configured theme and focus-ring policy.
        Assert.Equal(ThemePalettes.Light.GetColor(ThemeColorId.AppBackground), mainScene.InitialPalette.GetColor(ThemeColorId.AppBackground));
        Assert.Equal(ThemePalettes.Light.GetColor(ThemeColorId.AppBackground), secondaryScene.InitialPalette.GetColor(ThemeColorId.AppBackground));
        Assert.Equal(FocusRingMode.Always, secondaryScene.Host.FocusRingMode);

        // Two isolated GPU/Image contexts can mount and render concurrently with zero shared state conflict.
        using var gpu1 = new RaviaGpuContext();
        using var gpu2 = new RaviaGpuContext();
        using var arena1 = new FrameArena();
        using var arena2 = new FrameArena();
        using var images1 = new ImageCacheManager(gpu1);
        using var images2 = new ImageCacheManager(gpu2);
        mainScene.AttachPlatformServices(textMetrics: null, clipboard: null, images: images1);
        secondaryScene.AttachPlatformServices(textMetrics: null, clipboard: null, images: images2);

        var loop1 = new FrameLoopController(mainScene, arena1, new TestLayoutRenderer(gpu1), ViewportMetrics.FromLogical(400f, 300f, 1f));
        var loop2 = new FrameLoopController(secondaryScene, arena2, new TestLayoutRenderer(gpu2), ViewportMetrics.FromLogical(320f, 240f, 1f));

        Assert.Equal(FrameStepKind.FullRender, loop1.StepIfDirty().Kind);
        Assert.Equal(FrameStepKind.FullRender, loop2.StepIfDirty().Kind);
        Assert.NotSame(mainScene.Host, secondaryScene.Host);
    }
}
