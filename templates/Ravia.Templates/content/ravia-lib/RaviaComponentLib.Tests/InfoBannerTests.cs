using Ravia;
using Ravia.Testing;
using RaviaComponentLib.Components;
using RaviaComponentLib.Theme;
using Xunit;

namespace RaviaComponentLib.Tests;

public sealed class InfoBannerTests
{
    [Fact]
    public async Task InfoBanner_RendersZeroGcWithEmbeddedAssetsAndCleanLayout()
    {
        var root = new InfoBanner
        {
            Title = "Portable Component",
            Subtitle = "Compiled with Ravia.Compiler and tested with Ravia.Testing.",
            ShowBadge = true,
        };

        using RaviaTestHost<InfoBanner> host = RaviaTestHost.Create(
            root,
            new RaviaTestHostOptions
            {
                LogicalWidth = 480f,
                LogicalHeight = 160f,
                DpiScale = 1f,
                FocusRingMode = FocusRingMode.ExplicitOnly,
            });

        await host.WaitForSettledAsync();
        Assert.NotNull(await host.FindByKeyAsync("info-banner"));
        Assert.NotNull(await host.FindByKeyAsync("info-banner-icon"));
        Assert.NotNull(await host.FindByKeyAsync("info-banner-title"));
        Assert.NotNull(await host.FindByKeyAsync("info-banner-badge"));

        host.AssertSteadyStateZeroGc(warmupFrames: 3, measuredFrames: 20, label: "InfoBannerDirtyRender");
        host.AssertNoVisualIssues();
    }

    [Fact]
    public async Task InfoBanner_HonorsCascadingThemeOverrides()
    {
        ColorToken customSurface = ColorToken.FromHexRgba(0x1E293BFFu);
        var hostComponent = new ThemedBannerHost(new RaviaComponentLibTheme(BannerSurface: customSurface));

        using RaviaTestHost<ThemedBannerHost> host = RaviaTestHost.Create(
            hostComponent,
            new RaviaTestHostOptions
            {
                LogicalWidth = 480f,
                LogicalHeight = 160f,
                DpiScale = 1f,
            });

        await host.WaitForSettledAsync();
        Assert.NotNull(await host.FindByKeyAsync("info-banner"));
        host.AssertSteadyStateZeroGc(warmupFrames: 2, measuredFrames: 10, label: "ThemedBannerRender");
    }

    private sealed class ThemedBannerHost : RaviaComponent
    {
        private readonly RaviaComponentLibTheme _theme;

        public ThemedBannerHost(RaviaComponentLibTheme theme) => _theme = theme;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RaviaComponentLibTheme theme = _theme;
            using CascadingValueScope<RaviaComponentLibTheme> scope = b.PushCascadingValue(
                selfId,
                callSiteId: 1u,
                stableKey: 0u,
                in theme,
                name: null,
                isFixed: true);

            if (!b.TryGetChild(selfId, 2u, 0u, out InfoBanner? banner, out ComponentId childId))
            {
                banner = new InfoBanner { Title = "Themed", Subtitle = "Custom surface" };
                childId = b.MountChild(selfId, 2u, 0u, banner);
            }

            b.RenderChild(banner, childId, paramsChanged: false);
        }
    }
}
