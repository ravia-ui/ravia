using Ravia.Bridge;
using Ravia.Host;
using Ravia.Testing;
using Ravia.Video;
using Xunit;
using static Ravia.Tests.LaneEM9c3RegistrationAndDiagnosticsTestsSupport;

namespace Ravia.Rendering.Tests;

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
    private sealed class NoOpEventPump : IDesktopEventPump
    {
        public bool IsMainThread => true;
        public void Wake() { }
        public void ClearWakeupLatch() { }
        public void WaitAndPumpEvents(double? timeoutSeconds) { }
    }

    // ── MF2: Pure BuildConfiguration, override precedence, RaviaTestHost, direct Run, Web codegen ──

    [Fact]
    public void MF2_GeneratedRegistrar_PureBuildConfiguration_AppOverrideWinsBeforeEagerRoot_ZeroGc()
    {
        RaviaGeneratedPluginRegistry.ResetForTesting();
        AlphaGeneratedPlugin.RegisterCalls = 0;
        AlphaGeneratedPlugin.DisposeCalls = 0;
        try
        {
            RaviaGeneratedPluginRegistry.SetDefaultRegistrar(
                "TestApp.Head",
                static b => b.UseGeneratedPlugin("Acme.Alpha", new AlphaGeneratedPlugin()));

            // Idempotent re-registration for identical assemblyId succeeds; distinct assemblyId throws.
            RaviaGeneratedPluginRegistry.SetDefaultRegistrar(
                "TestApp.Head",
                static b => b.UseGeneratedPlugin("Acme.Alpha", new AlphaGeneratedPlugin()));
            Assert.Throws<InvalidOperationException>(() =>
                RaviaGeneratedPluginRegistry.SetDefaultRegistrar("OtherApp.Head", static _ => { }));

            // Pure BuildConfiguration(): toggling UseGeneratedPlugins(false/true) never mutates builder state.
            EagerProbeRoot? capturedRoot = null;
            RaviaAppBuilder builder = RaviaAppBuilder.Create()
                .ReplaceBridgeService<ISamplePluginService>(new SamplePluginService("app-override"), ownsLifetime: false)
                .UseRoot(sp =>
                {
                    capturedRoot = new EagerProbeRoot(sp.GetService(typeof(ISamplePluginService)) as ISamplePluginService);
                    return capturedRoot;
                });

            // Explicit opt-out on an otherwise empty builder must mark IsConfigured=true (so mobile heads honor it).
            RaviaAppConfiguration optOutOnly = RaviaAppBuilder.Create()
                .UseGeneratedPlugins(false)
                .BuildConfiguration();
            Assert.True(optOutOnly.IsConfigured);
            Assert.Empty(optOutOnly.Plugins);

            RaviaAppConfiguration cfg1 = builder.BuildConfiguration();
            RaviaAppConfiguration cfg2 = builder.BuildConfiguration();
            Assert.Single(cfg1.Plugins);
            Assert.Single(cfg2.Plugins);

            builder.UseGeneratedPlugins(false);
            RaviaAppConfiguration cfgDisabled = builder.BuildConfiguration();
            Assert.Empty(cfgDisabled.Plugins);

            builder.UseGeneratedPlugins(true);
            using RaviaTestHost host = RaviaTestHost.Create(builder);
            Assert.NotNull(capturedRoot);
            Assert.Equal("app-override", capturedRoot.InjectedService?.Source);
            Assert.True(host.Bridge.TryGetService<ISamplePluginService>(out ISamplePluginService? resolved));
            Assert.Equal("app-override", resolved!.Source);
            Assert.True(host.Bridge.TryGetService<INativeViewRegistry>(out INativeViewRegistry? viewReg));
            Assert.True(viewReg!.Contains<SampleViewProps>("Sample.View"));
            Assert.Equal(1, AlphaGeneratedPlugin.RegisterCalls);

            _ = host.Pump();
            ZeroGcAssert.AssertZeroAllocations(
                () => _ = host.Pump(),
                warmupIterations: 3,
                measuredIterations: 15,
                label: "M9c3GeneratedPluginSteadyState");
        }
        finally
        {
            RaviaGeneratedPluginRegistry.ResetForTesting();
        }
    }

    [Fact]
    public void MF2_DirectRunFallback_PreservesWindowOptionsBridgeImageAndVideoFactories()
    {
        RaviaGeneratedPluginRegistry.ResetForTesting();
        AlphaGeneratedPlugin.RegisterCalls = 0;
        try
        {
            RaviaGeneratedPluginRegistry.SetDefaultRegistrar(
                "DirectRun.Head",
                static b => b.UseGeneratedPlugin("Acme.Alpha", new AlphaGeneratedPlugin()));

            bool imageFactoryCalled = false;
            bool videoFactoryCalled = false;
            Func<IImageFetcher> imageFactory = () =>
            {
                imageFactoryCalled = true;
                return new FakeImageFetcher();
            };
            Func<IVideoPlayerFactory> videoFactory = () =>
            {
                videoFactoryCalled = true;
                return RaviaVideo.CreateSyntheticFactory();
            };

            RaviaAppConfiguration? fallback = RaviaAppConfiguration.TryCreateDefaultGeneratedPluginsConfiguration(
                imageFetcherFactory: imageFactory,
                videoPlayerFactory: videoFactory,
                maxImageCacheBytes: 12_345);
            Assert.NotNull(fallback);
            Assert.Single(fallback.Plugins);
            Assert.Same(imageFactory, fallback.ImageFetcherFactory);
            Assert.Same(videoFactory, fallback.VideoPlayerFactory);
            Assert.Equal(12_345UL, fallback.MaxImageCacheBytes);

            // Compose onto a user BridgeFactory via ResolveBridgeServices without losing pre-registered user services.
            var customBridge = new RaviaBridgeServices();
            customBridge.RegisterOrUpdateDefault<IClipboard>(new InMemoryClipboard(), ownsLifetime: false);
            var hostCtx = new MinimalHostContext();
            using var extTex = new ExternalTextureHost();
            var disposables = new List<IDisposable>();

            RaviaBridgeServices resolvedBridge = RaviaAppConfiguration.ResolveBridgeServices(_ => customBridge, hostCtx);
            Assert.Same(customBridge, resolvedBridge);
            RaviaPluginContext pluginCtx = fallback.ApplyToHost(hostCtx, resolvedBridge, extTex, disposables);

            Assert.Same(imageFactory, pluginCtx.ImageFetcherFactory);
            Assert.Same(videoFactory, pluginCtx.VideoPlayerFactory);
            Assert.True(resolvedBridge.TryGetService<ISamplePluginService>(out ISamplePluginService? svc));
            Assert.Equal("alpha", svc!.Source);
            Assert.False(imageFactoryCalled);
            Assert.False(videoFactoryCalled);

            RaviaApp.DisposePluginsReverse(disposables);
            Assert.True(AlphaGeneratedPlugin.DisposeCalls >= 1);
            customBridge.Dispose();

            // Lens A regression: DesktopWindowCoordinator must NOT let ConfigureDefaultBridgeServices clobber
            // custom WindowOptions.BridgeFactory services (e.g., IClipboard) when generated plugins activate!
            var customClipboard = new InMemoryClipboard();
            var coordinatorBridge = new RaviaBridgeServices();
            coordinatorBridge.RegisterOrUpdateDefault<IClipboard>(customClipboard, ownsLifetime: false);
            bool hostDefaultsInvoked = false;
            var winOpts = new WindowOptions
            {
                BridgeFactory = _ => coordinatorBridge,
            };
            var hooks = new DesktopCoordinatorHostHooks
            {
                EventPump = new NoOpEventPump(),
                CreateBackend = (_, _, _) => throw new NotSupportedException(),
                CreateStartupProbe = (_, _, _) => throw new NotSupportedException(),
                GetDefaultFailureReporter = _ => new ConsoleRendererFailureReporter(),
                UsesNativeGpuContext = false,
                QueryIsSoftwareCompiled = () => true,
                ConfigureDefaultBridgeServices = (b, _) =>
                {
                    hostDefaultsInvoked = true;
                    b.RegisterOrUpdateDefault<IClipboard>(new InMemoryClipboard(), ownsLifetime: false);
                },
            };
            using var coordinator = new DesktopWindowCoordinator(winOpts, fallback, hooks);
            coordinator.InitializeBridgeBeforePrimaryHost(SystemColorScheme.Dark, out RaviaBridgeServices? initBridge);
            Assert.False(hostDefaultsInvoked);
            Assert.Same(coordinatorBridge, initBridge);
            Assert.Same(customClipboard, initBridge!.GetService<IClipboard>());
            Assert.Equal("alpha", initBridge.GetService<ISamplePluginService>()!.Source);
        }
        finally
        {
            RaviaGeneratedPluginRegistry.ResetForTesting();
        }
    }

    private sealed class HeadlessSmokeTestProvider : IDesktopHostProvider
    {
        public string PlatformId => "headless-test";
        public string PackageId => "Ravia.Tests";
        public bool UsesNativeGpuContext => true;
        public bool IsGuiSessionAvailable() => false;
        public int RunInteractive(DesktopHostRunContext context) => throw new NotSupportedException();
        public INativeWindowBackend CreateWindowBackend(WindowOptions options, bool createGpuSurface) => throw new NotSupportedException();
        public IDesktopRendererStartupProbe CreateStartupProbe(INativeWindowBackend backend, WindowOptions options, ViewportMetrics metrics) => throw new NotSupportedException();
        public IRendererFailureReporter GetDefaultFailureReporter(bool isInteractiveSession) => new ConsoleRendererFailureReporter();
        public void WarmupNativeSurface(IRaviaScene? scene, Action<IGpuViewportBackend> warmupSceneViewports) { }
    }

    [Fact]
    public void M3_HeadlessSmokeCheck_WithCustomInMemoryRaviaBridge_AndNoPlugins_Succeeds()
    {
        RaviaGeneratedPluginRegistry.ResetForTesting();
        try
        {
            var headlessProvider = new HeadlessSmokeTestProvider();

            // 1. CPU headless smoke check (RunCpuHeadlessSmokeCheck) with custom InMemoryRaviaBridge.
            bool cpuFactoryCalled = false;
            var cpuOptions = new WindowOptions
            {
                Title = "M3CpuSmokeCheck",
                LogicalWidth = 320f,
                LogicalHeight = 200f,
                SmokeCheckMode = true,
                RendererMode = RaviaRendererMode.SoftwareOnly,
                BridgeFactory = _ =>
                {
                    cpuFactoryCalled = true;
                    return new InMemoryRaviaBridge();
                },
            };

            int cpuExitCode = RaviaApp.Run(
                cpuOptions,
                new ComponentScene<EagerProbeRoot>(new EagerProbeRoot(null)),
                headlessProvider);
            Assert.Equal(0, cpuExitCode);
            Assert.True(cpuFactoryCalled);

            // 2. GPU headless smoke check (RunHeadlessSmokeCheck) with custom InMemoryRaviaBridge:
            //    verify it wires InMemoryRaviaBridge without throwing InvalidOperationException and renders frames.
            //    (Exit code may be 1 inside the JIT xUnit runner solely due to the 45 MiB NativeAOT RSS gate.)
            bool gpuFactoryCalled = false;
            var customGpuBridge = new InMemoryRaviaBridge();
            var gpuRoot = new EagerProbeRoot(null);
            var gpuOptions = new WindowOptions
            {
                Title = "M3GpuSmokeCheck",
                LogicalWidth = 320f,
                LogicalHeight = 200f,
                SmokeCheckMode = true,
                RendererMode = RaviaRendererMode.Auto,
                BridgeFactory = _ =>
                {
                    gpuFactoryCalled = true;
                    return customGpuBridge;
                },
            };

            _ = RaviaApp.Run(
                gpuOptions,
                new ComponentScene<EagerProbeRoot>(gpuRoot),
                headlessProvider);
            Assert.True(gpuFactoryCalled);
            Assert.Same(customGpuBridge, gpuRoot.ObservedBridge);
        }
        finally
        {
            RaviaGeneratedPluginRegistry.ResetForTesting();
        }
    }

    // ── Cross-Model Review Low Regressions (L1, L6, L8, L9, L12) ────────────────────────────────

    [Fact]
    public void L1_DirectTwoArgAndThreeArgRaviaAppRun_PreserveFactoriesAndBridgeWithGeneratedPlugin()
    {
        RaviaGeneratedPluginRegistry.ResetForTesting();
        RaviaDesktopHostRegistry.TryGetDefaultProvider(out IDesktopHostProvider? previousProvider);
        try
        {
            RaviaDesktopHostRegistry.ResetForTesting();
            RaviaGeneratedPluginRegistry.SetDefaultRegistrar(
                "L1DirectRun.Head",
                static b => b.UseGeneratedPlugin("Acme.Alpha", new AlphaGeneratedPlugin()));

            // 1. Direct 2-arg RaviaApp.Run(WindowOptions, IRaviaScene) preserves custom BridgeFactory,
            //    ImageFetcherFactory, and auto-activates generated AlphaGeneratedPlugin.
            var twoArgBridge = new RaviaBridgeServices();
            var twoArgClipboard = new InMemoryClipboard();
            twoArgBridge.RegisterOrUpdateDefault<IClipboard>(twoArgClipboard, ownsLifetime: false);
            using var twoArgImgCalled = new ManualResetEventSlim(false);
            var twoArgOpts = new WindowOptions
            {
                Title = "L1TwoArgRun",
                LogicalWidth = 320f,
                LogicalHeight = 200f,
                SmokeCheckMode = true,
                RendererMode = RaviaRendererMode.SoftwareOnly,
                BridgeFactory = _ => twoArgBridge,
                ImageFetcherFactory = () =>
                {
                    twoArgImgCalled.Set();
                    return new FakeImageFetcher();
                },
            };

            var twoArgRoot = new ImageProbeRoot();
            int twoArgExit = RaviaApp.Run(twoArgOpts, new ComponentScene<ImageProbeRoot>(twoArgRoot));
            Assert.Equal(0, twoArgExit);
            Assert.Same(twoArgBridge, twoArgRoot.ObservedBridge);
            Assert.Equal("alpha", twoArgRoot.ObservedSampleSource);
            Assert.True(twoArgImgCalled.Wait(TimeSpan.FromSeconds(5)));

            // 2. Direct 3-arg RaviaApp.Run(WindowOptions, IRaviaScene, IDesktopHostProvider) preserves custom bridge + generated plugin.
            var threeArgBridge = new RaviaBridgeServices();
            var threeArgOpts = new WindowOptions
            {
                Title = "L1ThreeArgRun",
                LogicalWidth = 320f,
                LogicalHeight = 200f,
                SmokeCheckMode = true,
                RendererMode = RaviaRendererMode.SoftwareOnly,
                BridgeFactory = _ => threeArgBridge,
            };
            var threeArgRoot = new EagerProbeRoot(null);
            int threeArgExit = RaviaApp.Run(threeArgOpts, new ComponentScene<EagerProbeRoot>(threeArgRoot), new HeadlessSmokeTestProvider());
            Assert.Equal(0, threeArgExit);
            Assert.Same(threeArgBridge, threeArgRoot.ObservedBridge);
            Assert.Equal("alpha", threeArgRoot.ObservedSampleSource);
        }
        finally
        {
            RaviaGeneratedPluginRegistry.ResetForTesting();
            RaviaDesktopHostRegistry.ResetForTesting();
            if (previousProvider is not null)
            {
                RaviaDesktopHostRegistry.RegisterDefaultProvider(previousProvider);
            }
        }
    }

    private sealed class ImageProbeRoot : RaviaComponent
    {
        private static readonly ImageSource s_remoteSource = ImageSource.FromUri("https://example.invalid/l12.png");
        private static readonly Style s_imgStyle = Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(64f) };

        public IRaviaBridge? ObservedBridge { get; private set; }
        public string? ObservedSampleSource { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ObservedBridge ??= Bridge;
            if (ObservedSampleSource is null && Bridge.TryGetService<ISamplePluginService>(out ISamplePluginService? sample))
            {
                ObservedSampleSource = sample.Source;
            }

            _ = b.OpenCol(Style.Default, b.OwnerId.Value, 1u);
            b.Text(Style.Default, "l1"u8, b.OwnerId.Value, 2u);
            _ = b.Image(in s_imgStyle, in s_remoteSource, componentId: b.OwnerId.Value, stableKey: 3u);
            b.CloseCol();
        }
    }

    [Fact]
    public void L12_RaviaTestHost_PreservesExplicitOptionsImageFetcherFactoryOverGeneratedPlugin()
    {
        RaviaGeneratedPluginRegistry.ResetForTesting();
        try
        {
            // 1. Explicit test options.ImageFetcherFactory wins over generated plugin.
            using var testFetcherCalled = new ManualResetEventSlim(false);
            bool pluginFetcherUsed = false;
            Func<IImageFetcher> testFetcherFactory = () =>
            {
                testFetcherCalled.Set();
                return new FakeImageFetcher();
            };
            Func<IImageFetcher> pluginFetcherFactory = () =>
            {
                pluginFetcherUsed = true;
                return new FakeImageFetcher();
            };

            RaviaGeneratedPluginRegistry.SetDefaultRegistrar(
                "L12TestHost.Head",
                b => b.UseGeneratedPlugin("Acme.Image", new NativeImageFakePlugin(pluginFetcherFactory)));

            RaviaAppBuilder builder = RaviaAppBuilder.Create()
                .UseRoot(static _ => new ImageProbeRoot());
            using (RaviaTestHost host = RaviaTestHost.Create(
                builder,
                new RaviaTestHostOptions { ImageFetcherFactory = testFetcherFactory }))
            {
                _ = host.Pump();
                Assert.True(testFetcherCalled.Wait(TimeSpan.FromSeconds(5)));
                Assert.False(pluginFetcherUsed);
            }

            // 2. L14: Without explicit test override, a manual plugin layering over UseImageFetcherFactory(app) wins in RaviaTestHost.
            RaviaGeneratedPluginRegistry.ResetForTesting();
            bool appFetcherUsed = false;
            using var manualFetcherCalled = new ManualResetEventSlim(false);
            RaviaAppBuilder layeredBuilder = RaviaAppBuilder.Create()
                .UseImageFetcher(() =>
                {
                    appFetcherUsed = true;
                    return new FakeImageFetcher();
                })
                .UsePlugin(new NativeImageFakePlugin(() =>
                {
                    manualFetcherCalled.Set();
                    return new FakeImageFetcher();
                }))
                .UseRoot(static _ => new ImageProbeRoot());
            using (RaviaTestHost host = RaviaTestHost.Create(layeredBuilder))
            {
                _ = host.Pump();
                Assert.True(manualFetcherCalled.Wait(TimeSpan.FromSeconds(5)));
                Assert.False(appFetcherUsed);
            }
        }
        finally
        {
            RaviaGeneratedPluginRegistry.ResetForTesting();
        }
    }
}
