using Ravia.Bridge;
using Ravia.Host;
using Xunit;
using static Ravia.Tests.M6a2CameraTestsSupport;

namespace Ravia.Camera.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class M6a2CameraTests
{
    [Fact]
    public void UseCamera_RegistersICameraService_AndUnsupportedFallbackIsSafe()
    {
        var custom = new InMemoryCameraService();
        RaviaAppConfiguration cfg = RaviaAppBuilder.Create()
            .UseCamera(custom)
            .UseRoot(_ => new CameraHostRoot())
            .BuildConfiguration();

        using var hostContext = new HeadlessBridgeHostContext("CamTest", 200f, 200f);
        using var externalTextures = new ExternalTextureHost(hostContext.TryPostMainThreadAction);
        hostContext.AttachExternalTextureHost(externalTextures);
        var bridge = new RaviaBridgeServices();
        var disposables = new List<IDisposable>();
        _ = cfg.ApplyToHost(hostContext, bridge, externalTextures, disposables);

        Assert.True(bridge.TryGetService<ICameraService>(out ICameraService? svc));
        Assert.Same(custom, svc);
        Assert.True(svc.IsSupported);
        Assert.NotEmpty(svc.GetAvailableDevices());

        // Default unsupported fallback degrades safely.
        ICameraService unsupported = UnsupportedCameraService.Instance;
        Assert.False(unsupported.IsSupported);
        Assert.Empty(unsupported.GetAvailableDevices());
        using ICameraSession sess = unsupported.CreateSession(new CameraOptions(), externalTextures);
        Assert.Equal(CameraState.Unavailable, sess.State);
        Assert.False(sess.TrySetTorch(true));
        Assert.True(sess.StartAsync().IsCompletedSuccessfully);
        Assert.True(sess.StopAsync().IsCompletedSuccessfully);

        bridge.Dispose();
    }
}
