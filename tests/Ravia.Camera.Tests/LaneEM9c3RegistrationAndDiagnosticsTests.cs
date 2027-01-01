using Ravia.Bridge;
using Xunit;
using static Ravia.Tests.LaneEM9c3RegistrationAndDiagnosticsTestsSupport;

namespace Ravia.Camera.Tests;

/// <summary>
/// <c>M9c.3</c> unit &amp; integration proofs (<c>MF2</c>–<c>MF5</c>, <c>MF7</c>, <c>MF8</c>):
/// generated static plugin registration, pure <c>BuildConfiguration()</c>, direct <c>RaviaApp.Run</c>
/// factory preservation, <c>RAVPLG003</c> duplicate/conflict/cycle enforcement, <c>RAVPLG006</c>
/// pure-BCL <c>System.Reflection.Metadata</c> verification, renderer-gated WebHost exposure,
/// runtime diagnostics RPC &amp; MCP <c>get_plugins</c>, and <c>dotnet new raviaplugin --kind</c> archetypes.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneEM9c3RegistrationAndDiagnosticsTests
{
    [Fact]
    public void L8_PluginDiagnosticsSnapshot_ReportsInstalledFallbackService_AndOmitsShadowedFallback()
    {
        // 1. Standalone UseCamera() fallback actually installs ICameraService -> reported in diagnostics snapshot.
        using (var bridge = new RaviaBridgeServices())
        using (var extTex = new ExternalTextureHost())
        {
            RaviaAppConfiguration cfg = RaviaAppBuilder.Create()
                .UseGeneratedPlugins(false)
                .UseCamera()
                .BuildConfiguration();
            _ = cfg.ApplyToHost(new MinimalHostContext(), bridge, extTex, new List<IDisposable>());
            Assert.True(bridge.TryGetService<IRaviaPluginDiagnosticsSnapshot>(out IRaviaPluginDiagnosticsSnapshot? snap));
            RaviaRegisteredPluginRecord camRec = Assert.Single(snap!.Plugins);
            Assert.Contains(typeof(ICameraService).FullName!, camRec.RegisteredServices);
        }

        // 2. When a generated native plugin already claims ICameraService, shadowed UseCamera() does NOT falsely claim it.
        using (var bridge = new RaviaBridgeServices())
        using (var extTex = new ExternalTextureHost())
        {
            RaviaAppConfiguration cfg = RaviaAppBuilder.Create()
                .UseGeneratedPlugins(false)
                .UseGeneratedPlugin("Ravia.Camera", new NativeCameraFakePlugin(new InMemoryCameraService()))
                .UseCamera()
                .BuildConfiguration();
            _ = cfg.ApplyToHost(new MinimalHostContext(), bridge, extTex, new List<IDisposable>());
            Assert.True(bridge.TryGetService<IRaviaPluginDiagnosticsSnapshot>(out IRaviaPluginDiagnosticsSnapshot? snap));
            Assert.Equal(2, snap!.Plugins.Count);
            Assert.Contains(typeof(ICameraService).FullName!, snap.Plugins[0].RegisteredServices);
            Assert.DoesNotContain(typeof(ICameraService).FullName!, snap.Plugins[1].RegisteredServices);
        }
    }
}
