using Ravia.Audio;
using Ravia.Bridge;
using Ravia.Camera;
using Ravia.Video;
using Ravia.WebView;
using Xunit;
using static Ravia.Tests.LaneEM9c3RegistrationAndDiagnosticsTestsSupport;

namespace Ravia.Tests;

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
    private sealed class NativeAudioFakePlugin(IAudioService audio) : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context) =>
            context.Bridge.RegisterOrUpdateDefault<IAudioService>(audio, ownsLifetime: false);
    }

    private sealed class NativeWebViewFakePlugin(IWebViewService webView) : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context) =>
            context.Bridge.RegisterOrUpdateDefault<IWebViewService>(webView, ownsLifetime: false);
    }

    // ── MF3: Duplicate activation, manual mode & portable fallback migration ─────────────────────

    [Fact]
    public void MF3_DuplicateActivation_ThrowsRavplg003_AndManualMultiInstanceAndPortableFallbacksSucceed()
    {
        RaviaGeneratedPluginRegistry.ResetForTesting();
        try
        {
            // 1. Generated + manual of the same concrete IRaviaPlugin type -> RAVPLG003.
            using (var bridge = new RaviaBridgeServices())
            using (var extTex = new ExternalTextureHost())
            {
                RaviaAppConfiguration dupCfg = RaviaAppBuilder.Create()
                    .UseGeneratedPlugin("Acme.Alpha", new AlphaGeneratedPlugin())
                    .UsePlugin(new AlphaGeneratedPlugin())
                    .BuildConfiguration();

                var ex = Assert.Throws<RaviaPluginConflictException>(() =>
                    dupCfg.ApplyToHost(new MinimalHostContext(), bridge, extTex, new List<IDisposable>()));
                Assert.Equal("RAVPLG003", ex.DiagnosticCode);
                Assert.Contains("manualRegistration", ex.Message, StringComparison.Ordinal);
            }

            // 2. Duplicate generated plugin ID -> RAVPLG003.
            using (var bridge = new RaviaBridgeServices())
            using (var extTex = new ExternalTextureHost())
            {
                RaviaAppConfiguration dupIdCfg = RaviaAppBuilder.Create()
                    .UseGeneratedPlugin("Acme.Alpha", new AlphaGeneratedPlugin())
                    .UseGeneratedPlugin("Acme.Alpha", new BetaCompetingPlugin())
                    .BuildConfiguration();

                var ex = Assert.Throws<RaviaPluginConflictException>(() =>
                    dupIdCfg.ApplyToHost(new MinimalHostContext(), bridge, extTex, new List<IDisposable>()));
                Assert.Equal("RAVPLG003", ex.DiagnosticCode);
            }

            // 3. Anonymous manual multi-instance plugins (TrackingPlugin / RecordingPlugin pattern) keep working.
            using (var bridge = new RaviaBridgeServices())
            using (var extTex = new ExternalTextureHost())
            {
                var log = new List<string>();
                RaviaAppConfiguration manualCfg = RaviaAppBuilder.Create()
                    .UsePlugin(new MultiInstanceTrackingPlugin(log, "A"))
                    .UsePlugin(new MultiInstanceTrackingPlugin(log, "B"))
                    .BuildConfiguration();
                _ = manualCfg.ApplyToHost(new MinimalHostContext(), bridge, extTex, new List<IDisposable>());
                Assert.Equal(["A", "B"], log);
            }

            // 4. First-party portable fallback helpers (UseCamera/UseAudio/UseWebView/UseVideo) use RegisterDefaultIfMissing
            //    so they never conflict with or overwrite generated native adapters.
            using (var bridge = new RaviaBridgeServices())
            using (var extTex = new ExternalTextureHost())
            {
                var fakeCam = new InMemoryCameraService();
                var fakeAudio = new InMemoryAudioService();
                var fakeWebView = new InMemoryWebViewService();
                Func<IVideoPlayerFactory> fakeVideoFactory = RaviaVideo.CreateSyntheticFactory;

                RaviaAppConfiguration migCfg = RaviaAppBuilder.Create()
                    .UseGeneratedPlugin("Ravia.Camera", new NativeCameraFakePlugin(fakeCam))
                    .UseGeneratedPlugin("Ravia.Audio", new NativeAudioFakePlugin(fakeAudio))
                    .UseGeneratedPlugin("Ravia.WebView", new NativeWebViewFakePlugin(fakeWebView))
                    .UseGeneratedPlugin("Ravia.Video", new NativeVideoFakePlugin(fakeVideoFactory))
                    .UseCamera()
                    .UseAudio()
                    .UseWebView()
                    .UseVideo()
                    .BuildConfiguration();

                RaviaPluginContext ctx = migCfg.ApplyToHost(new MinimalHostContext(), bridge, extTex, new List<IDisposable>());
                Assert.Same(fakeCam, bridge.GetService<ICameraService>());
                Assert.Same(fakeAudio, bridge.GetService<IAudioService>());
                Assert.Same(fakeWebView, bridge.GetService<IWebViewService>());
                Assert.Same(fakeVideoFactory, ctx.VideoPlayerFactory);
            }
        }
        finally
        {
            RaviaGeneratedPluginRegistry.ResetForTesting();
        }
    }
}
