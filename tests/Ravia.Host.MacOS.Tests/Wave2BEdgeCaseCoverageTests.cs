using Ravia.Bridge;
using Xunit;

namespace Ravia.Host.MacOS.Tests;

/// <summary>
/// Targeted Wave 2B edge-case and fallback-contract tests across M7c/M8c.1 bridges,
/// <see cref="AccessibilityMetadataTable"/> v2 table lifecycle, <see cref="MacOsBridgeBuilderExtensions"/>,
/// and default host/scene interface contracts.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class Wave2BEdgeCaseCoverageTests
{
    [Fact]
    public void MacOsBridgeBuilderExtensions_ApplyToHost_RegistersAll11CapabilitiesOnMacOs()
    {
        var builder = RaviaAppBuilder.Create()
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
            .UseRoot<MinimalBoxComponent>();

        RaviaAppConfiguration config = builder.BuildConfiguration();
        using var services = new RaviaBridgeServices();
        var hostContext = new MinimalBridgeHostContext();
        using var externalTextures = new ExternalTextureHost(static action =>
        {
            action();
            return true;
        });
        var disposables = new List<IDisposable>();

        _ = config.ApplyToHost(hostContext, services, externalTextures, disposables);

        if (OperatingSystem.IsMacOS())
        {
            Assert.True(services.TryGetService<ILauncher>(out ILauncher? sLauncher));
            Assert.True(services.TryGetService<IPreferences>(out IPreferences? sPrefs));
            Assert.True(services.TryGetService<IConnectivity>(out IConnectivity? sConn));
            Assert.True(services.TryGetService<IAppInfo>(out IAppInfo? sAppInfo));
            Assert.True(services.TryGetService<IDeviceInfo>(out IDeviceInfo? sDevInfo));
            Assert.True(services.TryGetService<IPermissions>(out IPermissions? sPerms));
            Assert.True(services.TryGetService<IGeolocation>(out IGeolocation? sGeo));
            Assert.True(services.TryGetService<ISensors>(out ISensors? sSensors));
            Assert.True(services.TryGetService<IWakelock>(out IWakelock? sWake));
            Assert.True(services.TryGetService<IBiometrics>(out IBiometrics? sBio));
            Assert.True(services.TryGetService<IAccessibilityAnnouncer>(out IAccessibilityAnnouncer? sAnn));
            Assert.NotNull(sLauncher);
            Assert.NotNull(sPrefs);
            Assert.NotNull(sConn);
            Assert.NotNull(sAppInfo);
            Assert.NotNull(sDevInfo);
            Assert.NotNull(sPerms);
            Assert.NotNull(sGeo);
            Assert.NotNull(sSensors);
            Assert.NotNull(sWake);
            Assert.NotNull(sBio);
            Assert.NotNull(sAnn);
        }

        for (int i = 0; i < disposables.Count; i++)
        {
            disposables[i].Dispose();
        }
    }

    private sealed class MinimalBoxComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenBox(Style.Default, selfId.Value, 1);
            b.CloseBox();
        }
    }

    private sealed class MinimalBridgeHostContext : IBridgeHostContext
    {
        public nint WindowHandle => 0;
        public nint ViewHandle => 0;
        public nint ApplicationHandle => 0;
        public string ApplicationTitle => "Wave2B";
        public bool IsMainThread => true;
        public void PostMainThreadAction(Action action) => action();
        public void RequestClose() { }
        public void GetLogicalContentSize(out float width, out float height)
        {
            width = 800f;
            height = 600f;
        }
    }
}
