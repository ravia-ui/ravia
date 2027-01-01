using Ravia.Bridge;
using Xunit;

namespace Ravia.Host.MacOS.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneDW2CoreBridgesTests
{
    [Fact]
    public void AppBuilder_ExposesFluentWindowAndMacOsBridgeExtensions()
    {
        var closeGuard = new DelegateWindowCloseGuard(static () => true);
        var builder = RaviaAppBuilder.Create()
            .UseTitle("Ravia Studio")
            .UseWindowPosition(120f, 80f)
            .UseWindowConstraints(new WindowConstraints(MinWidth: 480f, MinHeight: 320f, MaxWidth: 1600f, MaxHeight: 1000f))
            .UseTitleBarStyle(WindowTitleBarStyle.InsetCustom)
            .UseFileDrop(true)
            .UseShutdownMode(WindowShutdownMode.OnMainWindowClose)
            .UseWindowCloseGuard(closeGuard)
            .UseMacOsLauncher()
            .UseMacOsPreferences()
            .UseMacOsConnectivity()
            .UseMacOsAppInfo()
            .UseMacOsDeviceInfo()
            .UseMacOsPermissions()
            .UseMacOsGeolocation()
            .UseMacOsSensors()
            .UseMacOsWakelock()
            .UseMacOsBiometrics()
            .UseMacOsAccessibilityAnnouncer()
            .UseRoot<MinimalRootComponent>();

        RaviaAppConfiguration config = builder.BuildConfiguration();
        WindowOptions opts = config.ToWindowOptions();

        Assert.Equal("Ravia Studio", opts.Title);
        Assert.Equal(120f, opts.InitialX);
        Assert.Equal(80f, opts.InitialY);
        Assert.Equal(480f, opts.MinLogicalWidth);
        Assert.Equal(320f, opts.MinLogicalHeight);
        Assert.Equal(1600f, opts.MaxLogicalWidth);
        Assert.Equal(1000f, opts.MaxLogicalHeight);
        Assert.Equal(WindowTitleBarStyle.InsetCustom, opts.TitleBarStyle);
        Assert.True(opts.EnableFileDrop);
        Assert.Equal(WindowShutdownMode.OnMainWindowClose, opts.ShutdownMode);
        Assert.Same(closeGuard, opts.CloseGuard);
    }

    private sealed class MinimalRootComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenBox(Style.Default, selfId.Value, 1);
            b.CloseBox();
        }
    }
}
