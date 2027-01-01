using Ravia.Bridge;
using Xunit;
using static Ravia.Tests.LaneEM9c3RegistrationAndDiagnosticsTestsSupport;

namespace Ravia.Video.Tests;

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
    private sealed class DistinctVideoPlayerFactory(IVideoPlayerFactory inner) : IVideoPlayerFactory
    {
        public IVideoPlayer CreatePlayer(string? source, bool drmProtected) =>
            inner.CreatePlayer(source, drmProtected);
    }

    [Fact]
    public void M5_ExplicitAppVideoFactory_WinsOverGeneratedNativeVideoPlugin_WhileManualLayeringPreserved()
    {
        RaviaGeneratedPluginRegistry.ResetForTesting();
        try
        {
            // M8: Use genuinely distinct delegate instances + distinct returned factories (not cached static method groups).
            IVideoPlayerFactory synthetic = RaviaVideo.CreateSyntheticFactory();
            IVideoPlayerFactory appVideoInstance = new DistinctVideoPlayerFactory(synthetic);
            IVideoPlayerFactory nativeVideoInstance = new DistinctVideoPlayerFactory(synthetic);
            Func<IVideoPlayerFactory> appVideoFactory = () => appVideoInstance;
            Func<IVideoPlayerFactory> nativeVideoFactory = () => nativeVideoInstance;
            Assert.NotSame(appVideoFactory, nativeVideoFactory);
            Assert.NotSame(appVideoInstance, nativeVideoInstance);

            IImageFetcher appImageInstance = new FakeImageFetcher();
            IImageFetcher nativeImageInstance = new FakeImageFetcher();
            Func<IImageFetcher> appImageFactory = () => appImageInstance;
            Func<IImageFetcher> nativeImageFactory = () => nativeImageInstance;
            Assert.NotSame(appImageFactory, nativeImageFactory);

            // 1. Builder path: explicit UseVideoPlayerFactory wins over generated native video plugin.
            using (var bridge = new RaviaBridgeServices())
            using (var extTex = new ExternalTextureHost())
            {
                RaviaAppConfiguration builderCfg = RaviaAppBuilder.Create()
                    .UseGeneratedPlugins(false)
                    .UseVideoPlayerFactory(appVideoFactory)
                    .UseGeneratedPlugin("Ravia.Video", new NativeVideoFakePlugin(nativeVideoFactory))
                    .BuildConfiguration();
                RaviaPluginContext ctx = builderCfg.ApplyToHost(new MinimalHostContext(), bridge, extTex, new List<IDisposable>());
                Assert.Same(appVideoFactory, ctx.VideoPlayerFactory);
                // L15: Bridge IVideoPlayerFactory must also agree with the explicit app video factory.
                Assert.Same(appVideoInstance, bridge.GetService<IVideoPlayerFactory>());
            }

            // 2. Direct RaviaApp.Run fallback path: WindowOptions.VideoPlayerFactory wins over generated native video plugin.
            RaviaGeneratedPluginRegistry.SetDefaultRegistrar(
                "M5Direct.Head",
                b => b.UseGeneratedPlugin("Ravia.Video", new NativeVideoFakePlugin(nativeVideoFactory)));
            using (var bridge = new RaviaBridgeServices())
            using (var extTex = new ExternalTextureHost())
            {
                RaviaAppConfiguration? directCfg = RaviaAppConfiguration.TryCreateDefaultGeneratedPluginsConfiguration(
                    videoPlayerFactory: appVideoFactory);
                Assert.NotNull(directCfg);
                RaviaPluginContext ctx = directCfg.ApplyToHost(new MinimalHostContext(), bridge, extTex, new List<IDisposable>());
                Assert.Same(appVideoFactory, ctx.VideoPlayerFactory);
                Assert.Same(appVideoInstance, bridge.GetService<IVideoPlayerFactory>());
            }

            // 3. Mobile / Desktop host property override + ConfigureApp(...) (where appConfig.VideoPlayerFactory/ImageFetcherFactory
            //    are null) still wins over CNG-generated video & image plugins!
            RaviaGeneratedPluginRegistry.ResetForTesting();
            RaviaGeneratedPluginRegistry.SetDefaultRegistrar(
                "M5MobileHostProp.Head",
                b =>
                {
                    b.UseGeneratedPlugin("Ravia.Video", new NativeVideoFakePlugin(nativeVideoFactory));
                    b.UseGeneratedPlugin("Acme.Image", new NativeImageFakePlugin(nativeImageFactory));
                });
            using (var bridge = new RaviaBridgeServices())
            using (var extTex = new ExternalTextureHost())
            {
                RaviaAppConfiguration configureAppCfg = RaviaAppBuilder.Create()
                    .UseWindowTitle("MobileAppWithConfigureApp")
                    .BuildConfiguration();
                Assert.Null(configureAppCfg.VideoPlayerFactory);
                Assert.Null(configureAppCfg.ImageFetcherFactory);

                RaviaPluginContext ctx = configureAppCfg.ApplyToHost(
                    new MinimalHostContext(),
                    bridge,
                    extTex,
                    new List<IDisposable>(),
                    hostImageFetcherFactory: appImageFactory,
                    hostVideoPlayerFactory: appVideoFactory);
                Assert.Same(appVideoFactory, ctx.VideoPlayerFactory);
                Assert.Same(appImageFactory, ctx.ImageFetcherFactory);
            }

            // 4. Manual UseVideo() -> UsePlugin(native) layering (including with host property override) still lets manual plugin win.
            using (var bridge = new RaviaBridgeServices())
            using (var extTex = new ExternalTextureHost())
            {
                RaviaAppConfiguration manualLayerCfg = RaviaAppBuilder.Create()
                    .UseGeneratedPlugins(false)
                    .UseVideo()
                    .UsePlugin(new NativeVideoFakePlugin(nativeVideoFactory))
                    .BuildConfiguration();
                RaviaPluginContext ctx = manualLayerCfg.ApplyToHost(
                    new MinimalHostContext(),
                    bridge,
                    extTex,
                    new List<IDisposable>(),
                    hostImageFetcherFactory: null,
                    hostVideoPlayerFactory: appVideoFactory);
                Assert.Same(nativeVideoFactory, ctx.VideoPlayerFactory);
            }

            // 5. L17: An unrelated generated plugin that does NOT touch VideoPlayerFactory must NOT overwrite
            //    a distinct IVideoPlayerFactory default registered via ConfigureBridge.
            IVideoPlayerFactory customBridgeVideo = new DistinctVideoPlayerFactory(synthetic);
            using (var bridge = new RaviaBridgeServices())
            using (var extTex = new ExternalTextureHost())
            {
                RaviaAppConfiguration unrelatedCfg = RaviaAppBuilder.Create()
                    .UseGeneratedPlugins(false)
                    .UseVideoPlayerFactory(appVideoFactory)
                    .ConfigureBridge((b, _) => b.RegisterOrUpdateDefault<IVideoPlayerFactory>(customBridgeVideo, ownsLifetime: false))
                    .UseGeneratedPlugin("Acme.Alpha", new AlphaGeneratedPlugin())
                    .BuildConfiguration();
                RaviaPluginContext ctx = unrelatedCfg.ApplyToHost(new MinimalHostContext(), bridge, extTex, new List<IDisposable>());
                Assert.Same(appVideoFactory, ctx.VideoPlayerFactory);
                Assert.Same(customBridgeVideo, bridge.GetService<IVideoPlayerFactory>());
            }
        }
        finally
        {
            RaviaGeneratedPluginRegistry.ResetForTesting();
        }
    }

    [Fact]
    public void L9_UseVideoPlayerFactoryThenUseVideo_KeepsHostAndBridgeInAgreement()
    {
        IVideoPlayerFactory customFactory = new DistinctVideoPlayerFactory(RaviaVideo.CreateSyntheticFactory());
        Func<IVideoPlayerFactory> customFactoryDelegate = () => customFactory;

        using var bridge = new RaviaBridgeServices();
        using var extTex = new ExternalTextureHost();
        RaviaAppConfiguration cfg = RaviaAppBuilder.Create()
            .UseGeneratedPlugins(false)
            .UseVideoPlayerFactory(customFactoryDelegate)
            .UseVideo()
            .BuildConfiguration();

        RaviaPluginContext ctx = cfg.ApplyToHost(new MinimalHostContext(), bridge, extTex, new List<IDisposable>());
        Assert.Same(customFactoryDelegate, ctx.VideoPlayerFactory);
        Assert.Same(customFactory, bridge.GetService<IVideoPlayerFactory>());
    }
}
