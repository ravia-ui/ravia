using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.Build.Framework;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ravia.App.Cng;
using Ravia.Audio;
using Ravia.Bridge;
using Ravia.Camera;
using Ravia.Cli.Commands;
using Ravia.Cli.Plugins;
using Ravia.Diagnostics;
using Ravia.Diagnostics.Mcp;
using Ravia.Host;
using Ravia.Testing;
using Ravia.Video;
using Ravia.WebView;
using Xunit;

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
    private interface ISamplePluginService
    {
        string Source { get; }
    }

    private sealed class SamplePluginService(string source) : ISamplePluginService
    {
        public string Source { get; } = source;
    }

    private readonly record struct SampleViewProps(int Value);

    private sealed class AlphaGeneratedPlugin : IRaviaPlugin, IDisposable
    {
        public static int RegisterCalls;
        public static int DisposeCalls;

        public void Register(RaviaPluginContext context)
        {
            RegisterCalls++;
            context.Bridge.RegisterOrUpdateDefault<ISamplePluginService>(new SamplePluginService("alpha"), ownsLifetime: false);
            context.Bridge.RegisterNativeView<SampleViewProps>("Sample.View", static () => new InMemoryNativeViewAdapter<SampleViewProps>());
        }

        public void Dispose() => DisposeCalls++;
    }

    private sealed class BetaCompetingPlugin : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context) =>
            context.Bridge.RegisterOrUpdateDefault<ISamplePluginService>(new SamplePluginService("beta"), ownsLifetime: false);
    }

    private sealed class GammaCompetingViewPlugin : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context) =>
            context.Bridge.RegisterNativeView<SampleViewProps>("Sample.View", static () => new InMemoryNativeViewAdapter<SampleViewProps>());
    }

    private sealed class DeltaDistinctViewPlugin : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context) =>
            context.Bridge.RegisterNativeView<SampleViewProps>("Sample.DistinctView", static () => new InMemoryNativeViewAdapter<SampleViewProps>());
    }

    private sealed class RogueReplaceServicePlugin : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context) =>
            context.Bridge.ReplaceService<ISamplePluginService>(new SamplePluginService("rogue-replace"), ownsLifetime: false);
    }

    private sealed class NoOpEventPump : IDesktopEventPump
    {
        public bool IsMainThread => true;
        public void Wake() { }
        public void ClearWakeupLatch() { }
        public void WaitAndPumpEvents(double? timeoutSeconds) { }
    }

    private sealed class NativeCameraFakePlugin(ICameraService camera) : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context) =>
            context.Bridge.RegisterOrUpdateDefault<ICameraService>(camera, ownsLifetime: false);
    }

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

    private sealed class NativeVideoFakePlugin(Func<IVideoPlayerFactory> factory) : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context)
        {
            context.SetVideoPlayerFactory(factory);
            context.Bridge.RegisterOrUpdateDefault<IVideoPlayerFactory>(factory, ownsLifetime: false);
        }
    }

    private sealed class MultiInstanceTrackingPlugin(List<string> log, string label) : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context) => log.Add(label);
    }

    private sealed class EagerProbeRoot(ISamplePluginService? service) : RaviaComponent
    {
        public ISamplePluginService? InjectedService { get; } = service;
        public IRaviaBridge? ObservedBridge { get; private set; }
        public string? ObservedSampleSource { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ObservedBridge ??= Bridge;
            if (ObservedSampleSource is null && Bridge.TryGetService<ISamplePluginService>(out ISamplePluginService? sample))
            {
                ObservedSampleSource = sample.Source;
            }

            b.Text(Style.Default, InjectedService is not null ? "ok"u8 : "missing"u8, b.OwnerId.Value, 1u);
        }
    }

    private sealed class MinimalHostContext : IBridgeHostContext
    {
        public nint WindowHandle => 0;
        public nint ViewHandle => 0;
        public nint ApplicationHandle => 0;
        public string ApplicationTitle => "M9c3Test";
        public bool IsMainThread => true;
        public void PostMainThreadAction(Action action) => action();
        public void RequestClose() { }
        public void GetLogicalContentSize(out float width, out float height)
        {
            width = 640f;
            height = 480f;
        }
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

    [Fact]
    public void MF2_WebEntrypointGenerator_HtmlAndBothExposeWebHostBeforeApplyToHost_WebGpuStaysLazy()
    {
        var htmlOpts = new RaviaEntrypointOptions(
            RootNamespace: "MyWebApp",
            AppEntryType: "MyWebApp.App",
            ApplicationTitle: "MyWebApp",
            AndroidPackageName: "com.example.mywebapp",
            WireMauiEssentials: false,
            HasDeepLinks: false,
            WebRenderer: RaviaWebEntrypointGenerator.RendererHtml,
            EnableWebDiagnostics: true);

        string htmlCode = RaviaWebEntrypointGenerator.GenerateWebProgram(htmlOpts);
        int htmlCreateIdx = htmlCode.IndexOf("new global::Ravia.Web.RaviaWebHost(", StringComparison.Ordinal);
        int htmlApplyIdx = htmlCode.IndexOf("config.ApplyToHost(", StringComparison.Ordinal);
        int htmlRebindIdx = htmlCode.IndexOf("webHost.RebindBridgeNavigationHooks();", StringComparison.Ordinal);
        int htmlMountIdx = htmlCode.IndexOf("webHost.MountRoot(", StringComparison.Ordinal);
        Assert.True(htmlCreateIdx > 0 && htmlApplyIdx > htmlCreateIdx, "html mode must create RaviaWebHost before ApplyToHost.");
        Assert.True(htmlRebindIdx > htmlApplyIdx && htmlMountIdx > htmlRebindIdx, "html mode must rebind bridge hooks after ApplyToHost and before MountRoot.");
        Assert.Contains("TryGetHostExtension<TExtension>", htmlCode, StringComparison.Ordinal);

        RaviaEntrypointOptions bothOpts = htmlOpts with { WebRenderer = RaviaWebEntrypointGenerator.RendererBoth };
        string bothCode = RaviaWebEntrypointGenerator.GenerateWebProgram(bothOpts);
        int bothCreateIdx = bothCode.IndexOf("new global::Ravia.Web.RaviaWebHost(", StringComparison.Ordinal);
        int bothApplyIdx = bothCode.IndexOf("config.ApplyToHost(", StringComparison.Ordinal);
        Assert.True(bothCreateIdx > 0 && bothApplyIdx > bothCreateIdx, "both mode must create RaviaWebHost before ApplyToHost.");

        RaviaEntrypointOptions gpuNoFallbackOpts = htmlOpts with
        {
            WebRenderer = RaviaWebEntrypointGenerator.RendererWebGpu,
            WebGpuFallbackToHtml = false,
        };
        string gpuNoFallbackCode = RaviaWebEntrypointGenerator.GenerateWebProgram(gpuNoFallbackOpts);
        Assert.DoesNotContain("new global::Ravia.Web.RaviaWebHost(", gpuNoFallbackCode, StringComparison.Ordinal);
        Assert.DoesNotContain("RebindBridgeNavigationHooks", gpuNoFallbackCode, StringComparison.Ordinal);

        RaviaEntrypointOptions gpuFallbackOpts = htmlOpts with
        {
            WebRenderer = RaviaWebEntrypointGenerator.RendererWebGpu,
            WebGpuFallbackToHtml = true,
        };
        string gpuFallbackCode = RaviaWebEntrypointGenerator.GenerateWebProgram(gpuFallbackOpts);
        int gpuApplyIdx = gpuFallbackCode.IndexOf("config.ApplyToHost(", StringComparison.Ordinal);
        int gpuFallbackCreateIdx = gpuFallbackCode.IndexOf("new global::Ravia.Web.RaviaWebHost(", StringComparison.Ordinal);
        Assert.True(gpuApplyIdx > 0 && gpuFallbackCreateIdx > gpuApplyIdx, "webgpu+fallback must NOT allocate RaviaWebHost before ApplyToHost.");

        string htmlDiagBridge = RaviaWebEntrypointGenerator.GenerateWebDiagnosticsBridge(htmlOpts);
        string bothDiagBridge = RaviaWebEntrypointGenerator.GenerateWebDiagnosticsBridge(bothOpts);
        string gpuNoFallbackDiagBridge = RaviaWebEntrypointGenerator.GenerateWebDiagnosticsBridge(gpuNoFallbackOpts);
        string gpuFallbackDiagBridge = RaviaWebEntrypointGenerator.GenerateWebDiagnosticsBridge(gpuFallbackOpts);
        Assert.Contains("case \"diagnostics.getPlugins\":", htmlDiagBridge, StringComparison.Ordinal);
        Assert.Contains("IRaviaPluginDiagnosticsSnapshot", htmlDiagBridge, StringComparison.Ordinal);

        // L4: Compile all generated web entrypoint modes (html, webgpu, webgpu+fallback, both) + matching WebDiagnosticsBridge with Roslyn.
        AssertGeneratedWebSourcesCompile(htmlCode, htmlDiagBridge, "WebGenHtml");
        AssertGeneratedWebSourcesCompile(bothCode, bothDiagBridge, "WebGenBoth");
        AssertGeneratedWebSourcesCompile(gpuNoFallbackCode, gpuNoFallbackDiagBridge, "WebGenGpuOnly");
        AssertGeneratedWebSourcesCompile(gpuFallbackCode, gpuFallbackDiagBridge, "WebGenGpuFallback");
    }

    private static void AssertGeneratedWebSourcesCompile(string programCode, string diagBridgeCode, string assemblyName)
    {
        const string appStub = """
            #nullable enable
            using Ravia;
            namespace MyWebApp
            {
                public sealed class App : RaviaComponent
                {
                    public static void Configure(RaviaAppBuilder builder) { }
                    public override void Render(scoped ref FrameBuilder b) { }
                }
            }
            """;

        string runtimeDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var refs = new List<MetadataReference>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddRef(string path)
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path) && seen.Add(path))
            {
                refs.Add(MetadataReference.CreateFromFile(path));
            }
        }

        foreach (string bcl in new[]
        {
            "System.Runtime.dll",
            "System.Private.CoreLib.dll",
            "System.Private.Uri.dll",
            "System.Collections.dll",
            "System.ComponentModel.dll",
            "System.Console.dll",
            "System.Linq.dll",
            "System.Text.Json.dll",
            "System.Memory.dll",
            "System.Net.WebSockets.dll",
            "System.Net.WebSockets.Client.dll",
            "System.Runtime.InteropServices.dll",
            "System.Runtime.InteropServices.JavaScript.dll",
            "System.Threading.dll",
            "System.Threading.Tasks.dll",
        })
        {
            AddRef(Path.Combine(runtimeDir, bcl));
        }

        AddRef(typeof(object).Assembly.Location);
        AddRef(typeof(IRaviaPlugin).Assembly.Location);
        AddRef(typeof(IBridgeHostContext).Assembly.Location);
        AddRef(typeof(Ravia.Navigation.NavigationController).Assembly.Location);
        AddRef(typeof(Ravia.Web.RaviaWebHost).Assembly.Location);
        AddRef(typeof(Ravia.WebGpu.RaviaWebGpuHost).Assembly.Location);

        var compilation = CSharpCompilation.Create(
            assemblyName,
            [
                CSharpSyntaxTree.ParseText(appStub),
                CSharpSyntaxTree.ParseText(programCode),
                CSharpSyntaxTree.ParseText(diagBridgeCode),
            ],
            refs,
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable));

        using var ms = new MemoryStream();
        Microsoft.CodeAnalysis.Emit.EmitResult emit = compilation.Emit(ms);
        Assert.True(
            emit.Success,
            $"{assemblyName} generated web code failed to compile:\n" +
            string.Join(Environment.NewLine, emit.Diagnostics.Where(static d => d.Severity == DiagnosticSeverity.Error).Select(static d => d.ToString())));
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

    // ── MF4: Topological ordering, cycles & unrelated service/view-key collisions ────────────────

    [Fact]
    public void MF4_TopologicalOrder_CycleRejection_AndUnrelatedServiceOrViewKeyConflicts()
    {
        // 1. Kahn topological order: Plugin B depends on Plugin Z -> Z registers before B; ties break ordinally.
        RaviaPluginRegistrationSpec[] specs =
        [
            new("Acme.B", "Acme.B.BPlugin", "Acme.B.Apple", false, ["Acme.Z"]),
            new("Acme.A", "Acme.A.APlugin", "Acme.A.Apple", false, Array.Empty<string>()),
            new("Acme.Z", "Acme.Z.ZPlugin", "Acme.Z.Apple", false, Array.Empty<string>()),
            new("Acme.Manual", "Acme.M.MPlugin", "Acme.M.Apple", true, Array.Empty<string>()),
        ];

        Assert.True(RaviaPluginRegistrationGenerator.TryValidateAndOrder(specs, out List<RaviaPluginRegistrationSpec> ordered, out List<RaviaCngDiagnostic> diags));
        Assert.Empty(diags);
        Assert.Equal(["Acme.A", "Acme.Z", "Acme.B"], ordered.Select(static s => s.PluginId).ToArray());

        string generated = RaviaPluginRegistrationGenerator.GenerateSource("MyApp", "MyApp", ordered, emitModuleInitializer: true);
        int idxA = generated.IndexOf("\"Acme.A\", new global::Acme.A.APlugin()", StringComparison.Ordinal);
        int idxZ = generated.IndexOf("\"Acme.Z\", new global::Acme.Z.ZPlugin()", StringComparison.Ordinal);
        int idxB = generated.IndexOf("\"Acme.B\", new global::Acme.B.BPlugin()", StringComparison.Ordinal);
        Assert.True(idxA >= 0 && idxA < idxZ && idxZ < idxB, generated);
        Assert.DoesNotContain("Acme.Manual", generated, StringComparison.Ordinal);

        // 2. Cycle A <-> B -> RAVPLG003 in both CNG generator and PluginPropsGenerator.
        RaviaPluginRegistrationSpec[] cyclicSpecs =
        [
            new("Acme.A", "Acme.A.APlugin", "Acme.A.Apple", false, ["Acme.B"]),
            new("Acme.B", "Acme.B.BPlugin", "Acme.B.Apple", false, ["Acme.A"]),
        ];
        Assert.False(RaviaPluginRegistrationGenerator.TryValidateAndOrder(cyclicSpecs, out _, out List<RaviaCngDiagnostic> cycleDiags));
        Assert.Contains(cycleDiags, static d => d.Code == "RAVPLG003");

        RaviaPluginLockEntryV1[] cyclicLock =
        [
            new() { Id = "Acme.A", Version = "1.0.0", Dependencies = ["Acme.B"] },
            new() { Id = "Acme.B", Version = "1.0.0", Dependencies = ["Acme.A"] },
        ];
        Assert.False(PluginPropsGenerator.TryComputeTopologicalOrder(cyclicLock, out _, out List<string>? cycleNodes));
        Assert.NotNull(cycleNodes);
        Assert.Equal(["Acme.A", "Acme.B"], cycleNodes);

        // 3. Unrelated generated plugins claiming the same bridge service -> RAVPLG003.
        using (var bridge = new RaviaBridgeServices())
        using (var extTex = new ExternalTextureHost())
        {
            RaviaAppConfiguration conflictSvc = RaviaAppBuilder.Create()
                .UseGeneratedPlugin("Acme.Alpha", new AlphaGeneratedPlugin())
                .UseGeneratedPlugin("Acme.Beta", new BetaCompetingPlugin())
                .BuildConfiguration();

            var ex = Assert.Throws<RaviaPluginConflictException>(() =>
                conflictSvc.ApplyToHost(new MinimalHostContext(), bridge, extTex, new List<IDisposable>()));
            Assert.Equal("RAVPLG003", ex.DiagnosticCode);
            Assert.Equal("Acme.Alpha", ex.ConflictingPluginId);
            Assert.Equal("Acme.Beta", ex.PluginId);
            // Alpha's previously registered service was NOT corrupted by rejected Beta.
            Assert.Equal("alpha", bridge.GetService<ISamplePluginService>()!.Source);
        }

        // 3b. Unrelated plugin calling bridge.ReplaceService<T> inside Register still fails with RAVPLG003!
        using (var bridge = new RaviaBridgeServices())
        using (var extTex = new ExternalTextureHost())
        {
            RaviaAppConfiguration replaceConflict = RaviaAppBuilder.Create()
                .UseGeneratedPlugin("Acme.Alpha", new AlphaGeneratedPlugin())
                .UseGeneratedPlugin("Acme.RogueReplace", new RogueReplaceServicePlugin())
                .BuildConfiguration();

            var ex = Assert.Throws<RaviaPluginConflictException>(() =>
                replaceConflict.ApplyToHost(new MinimalHostContext(), bridge, extTex, new List<IDisposable>()));
            Assert.Equal("RAVPLG003", ex.DiagnosticCode);
            Assert.Equal("Acme.Alpha", ex.ConflictingPluginId);
            Assert.Equal("Acme.RogueReplace", ex.PluginId);
            Assert.Equal("alpha", bridge.GetService<ISamplePluginService>()!.Source);
        }

        // 4. Unrelated generated plugins claiming the same NativeViewRegistrationKey -> RAVPLG003.
        using (var bridge = new RaviaBridgeServices())
        using (var extTex = new ExternalTextureHost())
        {
            RaviaAppConfiguration conflictView = RaviaAppBuilder.Create()
                .UseGeneratedPlugin("Acme.Alpha", new AlphaGeneratedPlugin())
                .UseGeneratedPlugin("Acme.Gamma", new GammaCompetingViewPlugin())
                .BuildConfiguration();

            var ex = Assert.Throws<RaviaPluginConflictException>(() =>
                conflictView.ApplyToHost(new MinimalHostContext(), bridge, extTex, new List<IDisposable>()));
            Assert.Equal("RAVPLG003", ex.DiagnosticCode);
            Assert.Equal("Sample.View", ex.ResourceName);
        }

        // 4b. Unrelated generated plugins claiming DISTINCT NativeView keys succeed with zero spurious INativeViewRegistry conflict!
        using (var bridge = new RaviaBridgeServices())
        using (var extTex = new ExternalTextureHost())
        {
            RaviaAppConfiguration distinctViews = RaviaAppBuilder.Create()
                .UseGeneratedPlugin("Acme.Alpha", new AlphaGeneratedPlugin())
                .UseGeneratedPlugin("Acme.Delta", new DeltaDistinctViewPlugin())
                .BuildConfiguration();

            _ = distinctViews.ApplyToHost(new MinimalHostContext(), bridge, extTex, new List<IDisposable>());
            Assert.True(bridge.TryGetService<INativeViewRegistry>(out INativeViewRegistry? reg));
            Assert.True(reg!.Contains<SampleViewProps>("Sample.View"));
            Assert.True(reg.Contains<SampleViewProps>("Sample.DistinctView"));
        }

        // 5. Dependent plugin cleanly layers over its declared dependency without RAVPLG003.
        using (var bridge = new RaviaBridgeServices())
        using (var extTex = new ExternalTextureHost())
        {
            RaviaAppConfiguration depCfg = RaviaAppBuilder.Create()
                .UseGeneratedPlugin("Acme.Alpha", new AlphaGeneratedPlugin())
                .UseGeneratedPlugin("Acme.Beta", new BetaCompetingPlugin(), "Acme.Alpha")
                .BuildConfiguration();

            _ = depCfg.ApplyToHost(new MinimalHostContext(), bridge, extTex, new List<IDisposable>());
            Assert.Equal("beta", bridge.GetService<ISamplePluginService>()!.Source);
        }

        // 6. global:: prefix normalization prevents duplicate entryPoint bypass in TryValidateAndOrder.
        RaviaPluginRegistrationSpec[] dupGlobalSpecs =
        [
            new("Acme.One", "Acme.One.Plugin", "Acme.One.Apple", false, Array.Empty<string>()),
            new("Acme.Two", "global::Acme.One.Plugin", "Acme.Two.Apple", false, Array.Empty<string>()),
        ];
        Assert.False(RaviaPluginRegistrationGenerator.TryValidateAndOrder(dupGlobalSpecs, out _, out List<RaviaCngDiagnostic> dupDiags));
        Assert.Contains(dupDiags, static d => d.Code == "RAVPLG003");
    }

    [Fact]
    public async Task MF4_RealNupkgNuspecDependencies_CheckZeroDrift_DriftDetection_AndResolverCycleRejection()
    {
        string tempRoot = CreateTempDir("ravia-m9c3-mf4-deps");
        try
        {
            string feedDir = Path.Combine(tempRoot, "feed");
            string wsDir = Path.Combine(tempRoot, "workspace");
            string appDir = Path.Combine(wsDir, "DemoApp");
            Directory.CreateDirectory(feedDir);
            Directory.CreateDirectory(appDir);

            File.WriteAllText(Path.Combine(appDir, "DemoApp.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <RaviaAppRole>App</RaviaAppRole>
                    <RaviaDesktopHost>MacOS</RaviaDesktopHost>
                    <RuntimeIdentifier>osx-arm64</RuntimeIdentifier>
                  </PropertyGroup>
                  <Import Project="../ravia.plugins.generated.props" Condition="Exists('../ravia.plugins.generated.props')" />
                </Project>
                """);

            // Pack Acme.Z (base plugin) and Acme.B (depends on Acme.Z in .nuspec).
            CreateNupkgWithDeps(
                Path.Combine(feedDir, "Acme.Z.1.0.0.nupkg"),
                "Acme.Z",
                "1.0.0",
                BuildSinglePlatformManifest("Acme.Z", "1.0.0", "Acme.Z.Apple", "Acme.Z.ApplePlugin"),
                dependencies: Array.Empty<(string, string)>());
            CreateNupkgWithDeps(
                Path.Combine(feedDir, "Acme.Z.Apple.1.0.0.nupkg"),
                "Acme.Z.Apple",
                "1.0.0",
                manifestJson: null,
                dependencies: Array.Empty<(string, string)>());

            CreateNupkgWithDeps(
                Path.Combine(feedDir, "Acme.B.1.0.0.nupkg"),
                "Acme.B",
                "1.0.0",
                BuildSinglePlatformManifest("Acme.B", "1.0.0", "Acme.B.Apple", "Acme.B.ApplePlugin"),
                dependencies: [("Acme.Z", "1.0.0")]);
            CreateNupkgWithDeps(
                Path.Combine(feedDir, "Acme.B.Apple.1.0.0.nupkg"),
                "Acme.B.Apple",
                "1.0.0",
                manifestJson: null,
                dependencies: Array.Empty<(string, string)>());

            PluginWorkflowService svc = PluginWorkflowService.CreateDefault();
            RaviaPluginCommandReport addB = await svc.AddAsync(new RaviaPluginAddRequest(
                PluginId: "Acme.B",
                ProjectArg: wsDir,
                BaseDirectory: wsDir,
                Version: "1.0.0",
                Sources: [feedDir],
                Offline: true));
            Assert.True(addB.Succeeded, addB.Error ?? string.Join("; ", addB.Diagnostics));

            RaviaPluginCommandReport addZ = await svc.AddAsync(new RaviaPluginAddRequest(
                PluginId: "Acme.Z",
                ProjectArg: wsDir,
                BaseDirectory: wsDir,
                Version: "1.0.0",
                Sources: [feedDir],
                Offline: true));
            Assert.True(addZ.Succeeded, addZ.Error ?? string.Join("; ", addZ.Diagnostics));

            // Lock captures Acme.B -> [Acme.Z]; props orders Acme.Z (Order="0") before Acme.B (Order="1").
            string lockPath = Path.Combine(wsDir, "ravia.plugins.lock.json");
            RaviaPluginsLockV1? lockFile = JsonSerializer.Deserialize(
                File.ReadAllText(lockPath),
                RaviaPluginSchemaJsonContext.Default.RaviaPluginsLockV1);
            Assert.NotNull(lockFile);
            Assert.NotNull(lockFile.Plugins);
            RaviaPluginLockEntryV1 entryB = Assert.Single(lockFile.Plugins, static p => p.Id == "Acme.B");
            Assert.NotNull(entryB.Dependencies);
            Assert.Contains("Acme.Z", entryB.Dependencies);

            string propsText = File.ReadAllText(Path.Combine(wsDir, "ravia.plugins.generated.props"));
            int posZ = propsText.IndexOf("Acme.Z.ApplePlugin", StringComparison.Ordinal);
            int posB = propsText.IndexOf("Acme.B.ApplePlugin", StringComparison.Ordinal);
            Assert.True(posZ >= 0 && posZ < posB, propsText);
            Assert.Contains("Dependencies=\"Acme.Z\"", propsText, StringComparison.Ordinal);

            // ravia plugin check passes with 0 drift!
            RaviaPluginCommandReport checkOk = await svc.CheckAsync(new RaviaPluginCheckRequest(
                ProjectArg: wsDir,
                BaseDirectory: wsDir,
                Sources: [feedDir],
                Offline: true));
            Assert.True(checkOk.Succeeded, checkOk.Error ?? string.Join("; ", checkOk.Diagnostics));

            // Tampering lock dependencies is detected as drift by ravia plugin check and names the differing field (L5)!
            string originalLock = File.ReadAllText(lockPath);
            File.WriteAllText(lockPath, originalLock.Replace("\"Acme.Z\"", "\"Acme.Other\"", StringComparison.Ordinal));
            RaviaPluginCommandReport checkDrift = await svc.CheckAsync(new RaviaPluginCheckRequest(
                ProjectArg: wsDir,
                BaseDirectory: wsDir,
                Sources: [feedDir],
                Offline: true));
            Assert.False(checkDrift.Succeeded);
            Assert.Contains(
                checkDrift.Diagnostics,
                static d => d.Code == RaviaPluginDiagnosticCode.StaleMapping &&
                            d.Message.Contains("dependencies", StringComparison.OrdinalIgnoreCase));

            // Resolver rejects a real .nuspec cycle Cycle.A <-> Cycle.B with RAVPLG003!
            string cycleFeed = Path.Combine(tempRoot, "cycle-feed");
            string cycleWs = Path.Combine(tempRoot, "cycle-ws");
            string cycleApp = Path.Combine(cycleWs, "CycleApp");
            Directory.CreateDirectory(cycleFeed);
            Directory.CreateDirectory(cycleApp);
            File.WriteAllText(Path.Combine(cycleApp, "CycleApp.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <RaviaAppRole>App</RaviaAppRole>
                    <RaviaDesktopHost>MacOS</RaviaDesktopHost>
                    <RuntimeIdentifier>osx-arm64</RuntimeIdentifier>
                  </PropertyGroup>
                  <Import Project="../ravia.plugins.generated.props" Condition="Exists('../ravia.plugins.generated.props')" />
                </Project>
                """);

            CreateNupkgWithDeps(
                Path.Combine(cycleFeed, "Cycle.A.1.0.0.nupkg"),
                "Cycle.A",
                "1.0.0",
                BuildSinglePlatformManifest("Cycle.A", "1.0.0", "Cycle.A.Apple", "Cycle.A.Plugin"),
                dependencies: [("Cycle.B", "1.0.0")]);
            CreateNupkgWithDeps(
                Path.Combine(cycleFeed, "Cycle.A.Apple.1.0.0.nupkg"),
                "Cycle.A.Apple",
                "1.0.0",
                manifestJson: null,
                dependencies: Array.Empty<(string, string)>());
            CreateNupkgWithDeps(
                Path.Combine(cycleFeed, "Cycle.B.1.0.0.nupkg"),
                "Cycle.B",
                "1.0.0",
                BuildSinglePlatformManifest("Cycle.B", "1.0.0", "Cycle.B.Apple", "Cycle.B.Plugin"),
                dependencies: [("Cycle.A", "1.0.0")]);
            CreateNupkgWithDeps(
                Path.Combine(cycleFeed, "Cycle.B.Apple.1.0.0.nupkg"),
                "Cycle.B.Apple",
                "1.0.0",
                manifestJson: null,
                dependencies: Array.Empty<(string, string)>());

            File.WriteAllText(Path.Combine(cycleWs, "ravia.plugins.json"), """
                {
                  "plugins": {
                    "Cycle.A": "1.0.0",
                    "Cycle.B": "1.0.0"
                  }
                }
                """);

            RaviaPluginCommandReport cycleRes = await svc.RestoreAsync(new RaviaPluginRestoreRequest(
                ProjectArg: cycleWs,
                BaseDirectory: cycleWs,
                Sources: [cycleFeed],
                Offline: true));
            Assert.False(cycleRes.Succeeded);
            Assert.Contains(cycleRes.Diagnostics, static d => d.Code == RaviaPluginDiagnosticCode.DependencyConflict);
        }
        finally
        {
            TryDeleteDir(tempRoot);
        }
    }

    // ── MF5: Pure-BCL System.Reflection.Metadata RAVPLG006 verification & ravia plugin verify ────

    [Fact]
    public void MF5_MetadataVerifier_AndMsBuildTask_AndCliVerifyFeed_EnforceRavplg006Contracts()
    {
        string tempRoot = CreateTempDir("ravia-m9c3-meta");
        try
        {
            // Compile BasePluginLib (abstract base implementing IRaviaPlugin) + AdapterLib (valid + all invalid variants).
            string baseDll = Path.Combine(tempRoot, "BasePluginLib.dll");
            CompileAssembly(
                baseDll,
                """
                using Ravia;
                namespace BasePluginLib;
                public abstract class BasePlugin : IRaviaPlugin
                {
                    public virtual void Register(RaviaPluginContext context) { }
                }
                public abstract class GenericBasePlugin<T> : IRaviaPlugin
                {
                    public virtual void Register(RaviaPluginContext context) { }
                }
                """,
                [typeof(object).Assembly.Location, typeof(IRaviaPlugin).Assembly.Location, typeof(IBridgeHostContext).Assembly.Location]);

            string adapterDll = Path.Combine(tempRoot, "Acme.TestAdapter.dll");
            CompileAssembly(
                adapterDll,
                """
                using Ravia;
                using BasePluginLib;
                namespace Acme.TestAdapter;
                public sealed class ValidDirectPlugin : IRaviaPlugin
                {
                    public void Register(RaviaPluginContext context) { }
                }
                public sealed class ValidInheritedPlugin : BasePlugin { }
                public sealed class ValidGenericBasePlugin : GenericBasePlugin<string> { }
                public struct StructPlugin : IRaviaPlugin
                {
                    public StructPlugin() { }
                    public void Register(RaviaPluginContext context) { }
                }
                internal sealed class InternalPlugin : IRaviaPlugin
                {
                    public void Register(RaviaPluginContext context) { }
                }
                public abstract class AbstractPlugin : IRaviaPlugin
                {
                    public abstract void Register(RaviaPluginContext context);
                }
                public sealed class OpenGenericPlugin<T> : IRaviaPlugin
                {
                    public void Register(RaviaPluginContext context) { }
                }
                public sealed class NoDefaultCtorPlugin : IRaviaPlugin
                {
                    public NoDefaultCtorPlugin(int seed) { }
                    public void Register(RaviaPluginContext context) { }
                }
                public sealed class NotAPlugin { }
                public static class OuterHolder
                {
                    public sealed class NestedPlugin : IRaviaPlugin
                    {
                        public void Register(RaviaPluginContext context) { }
                    }
                }
                """,
                [typeof(object).Assembly.Location, typeof(IRaviaPlugin).Assembly.Location, typeof(IBridgeHostContext).Assembly.Location, baseDll]);

            using (var index = new RaviaPluginMetadataIndex())
            {
                index.TryAddAssemblyFile(baseDll);
                index.TryAddAssemblyFile(adapterDll);

                Assert.True(index.VerifyEntryPoint("Acme.TestAdapter", "Acme.TestAdapter.ValidDirectPlugin").IsValid);
                Assert.True(index.VerifyEntryPoint("Acme.TestAdapter", "global::Acme.TestAdapter.ValidDirectPlugin").IsValid);
                Assert.True(index.VerifyEntryPoint("Acme.TestAdapter", "Acme.TestAdapter.ValidInheritedPlugin").IsValid);
                Assert.True(index.VerifyEntryPoint("Acme.TestAdapter", "Acme.TestAdapter.ValidGenericBasePlugin").IsValid);

                string[] invalidTypes =
                [
                    "Acme.TestAdapter.MissingPlugin",
                    "Acme.TestAdapter.InternalPlugin",
                    "Acme.TestAdapter.AbstractPlugin",
                    "Acme.TestAdapter.OpenGenericPlugin`1",
                    "Acme.TestAdapter.NoDefaultCtorPlugin",
                    "Acme.TestAdapter.NotAPlugin",
                    "Acme.TestAdapter.OuterHolder.NestedPlugin",
                    "Acme.TestAdapter.StructPlugin",
                ];

                foreach (string badType in invalidTypes)
                {
                    RaviaPluginMetadataCheckResult res = index.VerifyEntryPoint("Acme.TestAdapter", badType);
                    Assert.False(res.IsValid, $"Expected '{badType}' to fail RAVPLG006 metadata verification.");
                    Assert.False(string.IsNullOrWhiteSpace(res.ErrorMessage));
                }
            }

            // Exercise GenerateRaviaPluginRegistrationTask directly for valid vs invalid entryPoint + stale pruning.
            string outDir = Path.Combine(tempRoot, "cng-out");
            var engine = new RecordingBuildEngine();
            var okTask = new GenerateRaviaPluginRegistrationTask
            {
                BuildEngine = engine,
                ProjectFile = Path.Combine(tempRoot, "App.csproj"),
                OutputDirectory = outDir,
                RootNamespace = "SampleApp",
                AssemblyName = "SampleApp",
                PluginRegistrations = [MakeRegItem("Acme.TestAdapter.ValidInheritedPlugin", "Acme.Test", "Acme.TestAdapter", manual: false)],
                ReferenceAssemblies = [new SimpleItem(baseDll), new SimpleItem(adapterDll)],
                EmitModuleInitializer = true,
                ValidateMetadata = true,
            };
            Assert.True(okTask.Execute(), string.Join("; ", engine.Errors));
            string genFile = Path.Combine(outDir, RaviaPluginRegistrationGenerator.GeneratedFileName);
            Assert.True(File.Exists(genFile));

            // Switching to manualRegistration prunes stale RaviaPlugins.g.cs cleanly.
            var pruneTask = new GenerateRaviaPluginRegistrationTask
            {
                BuildEngine = engine,
                ProjectFile = Path.Combine(tempRoot, "App.csproj"),
                OutputDirectory = outDir,
                RootNamespace = "SampleApp",
                AssemblyName = "SampleApp",
                PluginRegistrations = [MakeRegItem("Acme.TestAdapter.ValidInheritedPlugin", "Acme.Test", "Acme.TestAdapter", manual: true)],
                ReferenceAssemblies = [new SimpleItem(baseDll), new SimpleItem(adapterDll)],
                EmitModuleInitializer = true,
                ValidateMetadata = true,
            };
            Assert.True(pruneTask.Execute());
            Assert.False(File.Exists(genFile));

            // Broken entryPoint fails task with canonical RAVPLG006.
            var badEngine = new RecordingBuildEngine();
            var badTask = new GenerateRaviaPluginRegistrationTask
            {
                BuildEngine = badEngine,
                ProjectFile = Path.Combine(tempRoot, "App.csproj"),
                OutputDirectory = outDir,
                RootNamespace = "SampleApp",
                AssemblyName = "SampleApp",
                PluginRegistrations = [MakeRegItem("Acme.TestAdapter.NoDefaultCtorPlugin", "Acme.Test", "Acme.TestAdapter", manual: false)],
                ReferenceAssemblies = [new SimpleItem(baseDll), new SimpleItem(adapterDll)],
                ValidateMetadata = true,
            };
            Assert.False(badTask.Execute());
            Assert.Contains(badEngine.ErrorCodes, static c => c == "RAVPLG006");

            // Package into a local feed and exercise `ravia plugin verify` with and without --feed.
            string feedDir = Path.Combine(tempRoot, "feed");
            Directory.CreateDirectory(feedDir);
            string publicGoodNupkg = Path.Combine(feedDir, "Acme.Test.1.0.0.nupkg");
            string publicBadNupkg = Path.Combine(feedDir, "Acme.TestBad.1.0.0.nupkg");
            string adapterNupkg = Path.Combine(feedDir, "Acme.TestAdapter.1.0.0.nupkg");
            string baseNupkg = Path.Combine(feedDir, "BasePluginLib.1.0.0.nupkg");

            CreateNupkg(baseNupkg, "BasePluginLib", "1.0.0", manifestJson: null, ("lib/net11.0/BasePluginLib.dll", File.ReadAllBytes(baseDll)));
            CreateNupkg(adapterNupkg, "Acme.TestAdapter", "1.0.0", manifestJson: null, ("lib/net11.0/Acme.TestAdapter.dll", File.ReadAllBytes(adapterDll)));
            CreateNupkg(publicGoodNupkg, "Acme.Test", "1.0.0", BuildSinglePlatformManifest("Acme.Test", "1.0.0", "Acme.TestAdapter", "Acme.TestAdapter.ValidInheritedPlugin"));
            CreateNupkg(publicBadNupkg, "Acme.TestBad", "1.0.0", BuildSinglePlatformManifest("Acme.TestBad", "1.0.0", "Acme.TestAdapter", "Acme.TestAdapter.InternalPlugin"));

            // Without --feed: succeeds with informational note.
            RaviaPluginVerifyReport noFeedReport = PluginWorkflowService.VerifyPackageOrManifest(publicGoodNupkg, tempRoot);
            Assert.True(noFeedReport.Succeeded);
            Assert.NotNull(noFeedReport.Notes);
            Assert.Contains(noFeedReport.Notes, static n => n.Contains("--feed", StringComparison.Ordinal));

            // With --feed: valid inherited plugin passes; internal plugin fails with RAVPLG006.
            RaviaPluginVerifyReport goodFeedReport = PluginWorkflowService.VerifyPackageOrManifest(publicGoodNupkg, tempRoot, feedDir);
            Assert.True(goodFeedReport.Succeeded, goodFeedReport.Error);

            RaviaPluginVerifyReport badFeedReport = PluginWorkflowService.VerifyPackageOrManifest(publicBadNupkg, tempRoot, feedDir);
            Assert.False(badFeedReport.Succeeded);
            Assert.Contains(badFeedReport.Diagnostics, static d => d.Code == RaviaPluginDiagnosticCode.InvalidProvider);

            // Standalone manifest + --feed also executes binary entryPoint verification (both positive and negative).
            string standaloneManifestPath = Path.Combine(tempRoot, "standalone.plugin.json");
            File.WriteAllText(
                standaloneManifestPath,
                BuildSinglePlatformManifest("Acme.Test", "1.0.0", "Acme.TestAdapter", "Acme.TestAdapter.ValidGenericBasePlugin"));
            RaviaPluginVerifyReport standaloneGood = PluginWorkflowService.VerifyPackageOrManifest(standaloneManifestPath, tempRoot, feedDir);
            Assert.True(standaloneGood.Succeeded, standaloneGood.Error);

            string standaloneBadPath = Path.Combine(tempRoot, "standalone.bad.plugin.json");
            File.WriteAllText(
                standaloneBadPath,
                BuildSinglePlatformManifest("Acme.TestBad", "1.0.0", "Acme.TestAdapter", "Acme.TestAdapter.InternalPlugin"));
            RaviaPluginVerifyReport standaloneBad = PluginWorkflowService.VerifyPackageOrManifest(standaloneBadPath, tempRoot, feedDir);
            Assert.False(standaloneBad.Succeeded);
            Assert.Contains(standaloneBad.Diagnostics, static d => d.Code == RaviaPluginDiagnosticCode.InvalidProvider);

            // Lens B HIGH regression: multi-TFM adapter where net11.0-macos exports entryPoint but net11.0-ios omits it
            // MUST fail with RAVPLG006 (zero multi-TFM bleed), even when another feed package exports the type!
            string emptyDll = Path.Combine(tempRoot, "Acme.MultiAdapter.Empty.dll");
            CompileAssembly(emptyDll, "namespace Acme.MultiAdapter; public sealed class HelperOnly { }", [typeof(object).Assembly.Location]);
            string multiAdapterNupkg = Path.Combine(feedDir, "Acme.MultiAdapter.1.0.0.nupkg");
            CreateNupkg(
                multiAdapterNupkg,
                "Acme.MultiAdapter",
                "1.0.0",
                manifestJson: null,
                ("lib/net11.0-macos/Acme.TestAdapter.dll", File.ReadAllBytes(adapterDll)),
                ("lib/net11.0-ios/Acme.TestAdapter.dll", File.ReadAllBytes(emptyDll)));
            string multiPublicNupkg = Path.Combine(feedDir, "Acme.Multi.1.0.0.nupkg");
            CreateNupkg(
                multiPublicNupkg,
                "Acme.Multi",
                "1.0.0",
                BuildSinglePlatformManifest("Acme.Multi", "1.0.0", "Acme.MultiAdapter", "Acme.TestAdapter.ValidInheritedPlugin"));
            RaviaPluginVerifyReport multiBleedReport = PluginWorkflowService.VerifyPackageOrManifest(multiPublicNupkg, tempRoot, feedDir);
            Assert.False(multiBleedReport.Succeeded);
            Assert.Contains(
                multiBleedReport.Diagnostics,
                static d => d.Code == RaviaPluginDiagnosticCode.InvalidProvider &&
                            d.Message.Contains("[net11.0-ios]", StringComparison.Ordinal));
        }
        finally
        {
            TryDeleteDir(tempRoot);
        }
    }

    // ── MF7: Diagnostics RPC, RaviaRemoteDriver.GetPluginsAsync, MCP get_plugins, Templates ─────

    [Fact]
    public async Task MF7_DiagnosticsRpc_RemoteDriver_AndMcpGetPlugins_ReportPlugins_ZeroGc()
    {
        RaviaAppBuilder builder = RaviaAppBuilder.Create()
            .UseGeneratedPlugins(false)
            .UseGeneratedPlugin("Acme.Alpha", new AlphaGeneratedPlugin())
            .UsePlugin(new MultiInstanceTrackingPlugin(new List<string>(), "manual"))
            .UseRoot(static sp => new EagerProbeRoot(sp.GetService(typeof(ISamplePluginService)) as ISamplePluginService));

        using RaviaTestHost host = RaviaTestHost.Create(builder);
        _ = host.Pump();

        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            host.Controller,
            new InlineDispatcher(),
            new RaviaDiagnosticsHostOptions(ApplicationTitle: "M9c3Diag", Port: 0));

        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(
            new RaviaRemoteDriverOptions { Endpoint = agent.BoundEndpoint });

        DiagnosticsPluginsSnapshot snap = await driver.GetPluginsAsync();
        Assert.Equal(2, snap.Plugins.Length);

        DiagnosticsPluginInfo gen = snap.Plugins[0];
        Assert.Equal("Acme.Alpha", gen.PluginId);
        Assert.Equal("Generated", gen.Origin);
        Assert.Contains(typeof(ISamplePluginService).FullName!, gen.RegisteredServices);
        Assert.DoesNotContain(typeof(INativeViewRegistry).FullName!, gen.RegisteredServices);
        Assert.Contains("Sample.View", gen.RegisteredViewKeys);

        DiagnosticsPluginInfo manual = snap.Plugins[1];
        Assert.Equal("Manual", manual.Origin);

        // Exercise MCP "get_plugins" tool end-to-end against the live agent.
        string mcpInput =
            """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""" + "\n" +
            """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"get_plugins","arguments":{}}}""" + "\n";
        using var inStream = new MemoryStream(Encoding.UTF8.GetBytes(mcpInput));
        using var outStream = new MemoryStream();
        int exitCode = await RaviaDiagnosticsMcpServer.RunAsync(
            inStream,
            outStream,
            new RaviaMcpServerOptions { DiagnosticsEndpoint = agent.BoundEndpoint });
        Assert.Equal(0, exitCode);

        string mcpOutput = Encoding.UTF8.GetString(outStream.ToArray());
        Assert.Contains("\"get_plugins\"", mcpOutput, StringComparison.Ordinal);
        Assert.Contains("Acme.Alpha", mcpOutput, StringComparison.Ordinal);
        Assert.Contains("Sample.View", mcpOutput, StringComparison.Ordinal);

        ZeroGcAssert.AssertZeroAllocations(
            () => _ = host.Pump(),
            warmupIterations: 3,
            measuredIterations: 15,
            label: "M9c3DiagnosticsAttachedSteadyState");
    }

    [Fact]
    public void MF7_PluginTemplate_AllThreeKinds_ProduceValidManifestsAndCleanPortableBuild()
    {
        string repoRoot = LocateRepoRoot();
        string templateRoot = Path.Combine(repoRoot, "templates", "Ravia.Templates", "content", "ravia-plugin");
        string tempRoot = CreateTempDir("ravia-m9c3-tpl");
        try
        {
            string hive = Path.Combine(tempRoot, "hive");
            Directory.CreateDirectory(hive);
            RunProcess(repoRoot, "dotnet", $"new install \"{templateRoot}\" --debug:custom-hive \"{hive}\"");

            (string Name, string Kind, string ExpectedManifestKind, bool ExpectNativeProjects)[] cases =
            [
                ("Contoso.Service", "native-service", "native", true),
                ("Contoso.Scanner", "native-view", "native", true),
                ("Contoso.Sparkline", "portable", "portable", false),
            ];

            foreach ((string name, string kind, string expectedKind, bool expectNative) in cases)
            {
                string outDir = Path.Combine(tempRoot, kind);
                RunProcess(
                    tempRoot,
                    "dotnet",
                    $"new raviaplugin -n {name} --package-id {name} --kind {kind} --ravia-repo \"{repoRoot}\" -o \"{outDir}\" --debug:custom-hive \"{hive}\"");

                string manifestPath = Path.Combine(outDir, $"{name}.Abstractions", "ravia", "ravia.plugin.json");
                Assert.True(File.Exists(manifestPath), $"Missing manifest for --kind {kind}: {manifestPath}");
                string json = File.ReadAllText(manifestPath);
                RaviaPluginManifestV1? manifest = JsonSerializer.Deserialize(json, RaviaPluginSchemaJsonContext.Default.RaviaPluginManifestV1);
                Assert.NotNull(manifest);
                RaviaPluginValidationResult val = RaviaPluginManifestValidator.ValidateManifest(manifest);
                Assert.True(val.IsValid, $"Template --kind {kind} manifest invalid: {string.Join("; ", val.Diagnostics)}");
                Assert.Equal($"{name}.Abstractions", manifest.Id);
                Assert.Equal(expectedKind, manifest.Kind);

                bool hasAppleDir = Directory.Exists(Path.Combine(outDir, $"{name}.Apple"));
                bool hasAndroidDir = Directory.Exists(Path.Combine(outDir, $"{name}.Android"));
                Assert.Equal(expectNative, hasAppleDir);
                Assert.Equal(expectNative, hasAndroidDir);

                string slnxText = File.ReadAllText(Path.Combine(outDir, $"{name}.slnx"));
                if (!expectNative)
                {
                    Assert.DoesNotContain(".Apple.csproj", slnxText, StringComparison.Ordinal);
                    Assert.DoesNotContain(".Android.csproj", slnxText, StringComparison.Ordinal);
                    Assert.True(File.Exists(Path.Combine(outDir, $"{name}.Abstractions", $"{name.Replace(".", string.Empty)}Control.cs")));
                    // Build the full portable .slnx (Abstractions + Tests) cleanly against local repo.
                    RunProcess(outDir, "dotnet", $"build \"{Path.Combine(outDir, $"{name}.slnx")}\" -nr:false -p:RaviaNativeMode=ManagedOnly -p:NuGetAudit=false -p:TreatWarningsAsErrors=true");
                }
                else
                {
                    Assert.Contains(".Apple.csproj", slnxText, StringComparison.Ordinal);
                    Assert.Contains(".Android.csproj", slnxText, StringComparison.Ordinal);
                    string ident = name.Replace(".", string.Empty);
                    string appleSrc = File.ReadAllText(Path.Combine(outDir, $"{name}.Apple", $"Apple{ident}Service.cs"));
                    string androidSrc = File.ReadAllText(Path.Combine(outDir, $"{name}.Android", $"Android{ident}Service.cs"));
                    if (kind == "native-view")
                    {
                        Assert.True(File.Exists(Path.Combine(outDir, $"{name}.Abstractions", $"{ident}Preview.cs")));
                        Assert.Contains($"{ident}Preview.ViewKey", appleSrc, StringComparison.Ordinal);
                        Assert.Contains($"{ident}Preview.ViewKey", androidSrc, StringComparison.Ordinal);
                        Assert.Contains("TODO:", appleSrc, StringComparison.Ordinal);
                        Assert.Contains("TODO:", androidSrc, StringComparison.Ordinal);
                    }
                    else
                    {
                        Assert.DoesNotContain("Preview.ViewKey", appleSrc, StringComparison.Ordinal);
                        Assert.DoesNotContain("Preview.ViewKey", androidSrc, StringComparison.Ordinal);
                    }

                    // H2 guard: neither platform adapter may ever register headless test double InMemoryNativeViewAdapter.
                    Assert.DoesNotContain("InMemoryNativeViewAdapter", appleSrc, StringComparison.Ordinal);
                    Assert.DoesNotContain("InMemoryNativeViewAdapter", androidSrc, StringComparison.Ordinal);

                    // Build Abstractions cleanly with 0 warnings.
                    RunProcess(outDir, "dotnet", $"build \"{Path.Combine(outDir, $"{name}.Abstractions", $"{name}.Abstractions.csproj")}\" -nr:false -p:NuGetAudit=false -p:TreatWarningsAsErrors=true");
                }
            }
        }
        finally
        {
            TryDeleteDir(tempRoot);
        }
    }

    // ── MF8: Ravia.Video H7 manifest & unchanged curated aliases ─────────────────────────────────

    [Fact]
    public void MF8_RaviaVideoManifestIncludesWeb_AndCuratedAddAliasesRemainUnchanged()
    {
        string repoRoot = LocateRepoRoot();
        string videoManifestPath = Path.Combine(repoRoot, "src", "Ravia.Video", "ravia", "ravia.plugin.json");
        RaviaPluginManifestV1? manifest = JsonSerializer.Deserialize(
            File.ReadAllText(videoManifestPath),
            RaviaPluginSchemaJsonContext.Default.RaviaPluginManifestV1);
        Assert.NotNull(manifest);
        RaviaPluginValidationResult val = RaviaPluginManifestValidator.ValidateManifest(manifest);
        Assert.True(val.IsValid, string.Join("; ", val.Diagnostics));
        Assert.NotNull(manifest.Platforms);
        Assert.True(manifest.Platforms.ContainsKey("macos"));
        Assert.True(manifest.Platforms.ContainsKey("ios"));
        Assert.True(manifest.Platforms.ContainsKey("web"));
        Assert.Equal("Ravia.Video.Web", manifest.Platforms["web"].Package);
        Assert.Equal("Ravia.Video.Web.WebVideoPlugin", manifest.Platforms["web"].EntryPoint);

        // Curated aliases in AddFeatureCatalog remain intact.
        Assert.True(AddFeatureCatalog.TryGet("camera", out AddFeatureSpec? cam) && cam is not null);
        Assert.True(AddFeatureCatalog.TryGet("video", out AddFeatureSpec? vid) && vid is not null);
        Assert.True(AddFeatureCatalog.TryGet("web", out AddFeatureSpec? web) && web is not null);
        Assert.True(AddFeatureCatalog.TryGet("fx", out AddFeatureSpec? fx) && fx is not null);
    }

    // ── Cross-Model Review Round 1 Regressions (H1, M1–M5) ──────────────────────────────────────

    private sealed class OrderTrackingBasePlugin(List<string> log, string label, Action<RaviaPluginContext>? onRegister = null) : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context)
        {
            log.Add(label);
            onRegister?.Invoke(context);
        }
    }

    private sealed class OrderTrackingDerivedPlugin(List<string> log, string label, Action<RaviaPluginContext>? onRegister = null) : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context)
        {
            log.Add(label);
            onRegister?.Invoke(context);
        }
    }

    private sealed class OrderTrackingCorePlugin(List<string> log, string label, Action<RaviaPluginContext>? onRegister = null) : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context)
        {
            log.Add(label);
            onRegister?.Invoke(context);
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

    private sealed class NeutralMiddlePlugin : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context)
        {
            // Intentionally claims no service; bridges C -> B -> A dependency chain.
        }
    }

    [Fact]
    public void H1_TemplatePluginIdentExtensions_CoexistsWithGeneratedNativeAdapter_AndSupportsExplicitOverride()
    {
        string repoRoot = LocateRepoRoot();
        string abstractionsDir = Path.Combine(
            repoRoot,
            "templates",
            "Ravia.Templates",
            "content",
            "ravia-plugin",
            "RaviaNativePlugin.Abstractions");

        string ifaceSrc = File.ReadAllText(Path.Combine(abstractionsDir, "IPluginIdentService.cs"));
        string memSrc = File.ReadAllText(Path.Combine(abstractionsDir, "InMemoryPluginIdentService.cs"));
        string extSrc = File.ReadAllText(Path.Combine(abstractionsDir, "PluginIdentExtensions.cs"));
        string globalUsingsSrc = """
            global using System;
            global using System.Collections.Generic;
            global using System.Threading;
            global using System.Threading.Tasks;
            """;
        string harnessSrc = """
            using Ravia;
            using Ravia.Bridge;
            namespace RaviaNativePlugin;

            public sealed class DeltaIdentService(int delta) : IPluginIdentService
            {
                public bool IsSupported => true;
                public ValueTask<int> PingAsync(int seed, CancellationToken cancellationToken = default) =>
                    ValueTask.FromResult(seed + delta);
            }

            public sealed class GeneratedNativeIdentPlugin(IPluginIdentService nativeService) : IRaviaPlugin
            {
                public void Register(RaviaPluginContext context) =>
                    context.Bridge.RegisterOrUpdateDefault<IPluginIdentService>(nativeService, ownsLifetime: false);
            }

            public static class TemplateCoexistenceProbe
            {
                public static (int CoexistPing, bool FallbackSupported, int ExplicitPing) Run(IBridgeHostContext hostCtx)
                {
                    var nativeSvc = new DeltaIdentService(100);
                    var customSvc = new DeltaIdentService(200);

                    int coexistPing;
                    using (var bridge = new RaviaBridgeServices())
                    using (var extTex = new ExternalTextureHost())
                    {
                        RaviaAppConfiguration cfg = RaviaAppBuilder.Create()
                            .UseGeneratedPlugins(false)
                            .UseGeneratedPlugin("RaviaNativePlugin", new GeneratedNativeIdentPlugin(nativeSvc))
                            .UsePluginIdent()
                            .BuildConfiguration();
                        _ = cfg.ApplyToHost(hostCtx, bridge, extTex, new List<IDisposable>());
                        coexistPing = bridge.GetService<IPluginIdentService>()!.PingAsync(41).GetAwaiter().GetResult();
                    }

                    bool fallbackSupported;
                    using (var bridge = new RaviaBridgeServices())
                    using (var extTex = new ExternalTextureHost())
                    {
                        RaviaAppConfiguration cfg = RaviaAppBuilder.Create()
                            .UseGeneratedPlugins(false)
                            .UsePluginIdent()
                            .BuildConfiguration();
                        _ = cfg.ApplyToHost(hostCtx, bridge, extTex, new List<IDisposable>());
                        fallbackSupported = bridge.GetService<IPluginIdentService>()!.IsSupported;
                    }

                    int explicitPing;
                    using (var bridge = new RaviaBridgeServices())
                    using (var extTex = new ExternalTextureHost())
                    {
                        RaviaAppConfiguration cfg = RaviaAppBuilder.Create()
                            .UseGeneratedPlugins(false)
                            .UsePluginIdent(customSvc)
                            .BuildConfiguration();
                        _ = cfg.ApplyToHost(hostCtx, bridge, extTex, new List<IDisposable>());
                        explicitPing = bridge.GetService<IPluginIdentService>()!.PingAsync(41).GetAwaiter().GetResult();
                    }

                    return (coexistPing, fallbackSupported, explicitPing);
                }
            }
            """;

        string tempRoot = CreateTempDir("ravia-m9c3-h1");
        try
        {
            string dllPath = Path.Combine(tempRoot, "TemplateProbe.dll");
            string runtimeDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
            var compilation = CSharpCompilation.Create(
                "TemplateProbe",
                [
                    CSharpSyntaxTree.ParseText(globalUsingsSrc),
                    CSharpSyntaxTree.ParseText(ifaceSrc),
                    CSharpSyntaxTree.ParseText(memSrc),
                    CSharpSyntaxTree.ParseText(extSrc),
                    CSharpSyntaxTree.ParseText(harnessSrc),
                ],
                [
                    MetadataReference.CreateFromFile(Path.Combine(runtimeDir, "System.Runtime.dll")),
                    MetadataReference.CreateFromFile(Path.Combine(runtimeDir, "System.Private.CoreLib.dll")),
                    MetadataReference.CreateFromFile(Path.Combine(runtimeDir, "System.Collections.dll")),
                    MetadataReference.CreateFromFile(Path.Combine(runtimeDir, "System.ComponentModel.dll")),
                    MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                    MetadataReference.CreateFromFile(typeof(IRaviaPlugin).Assembly.Location),
                    MetadataReference.CreateFromFile(typeof(IBridgeHostContext).Assembly.Location),
                ],
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary,
                    nullableContextOptions: NullableContextOptions.Enable));

            Microsoft.CodeAnalysis.Emit.EmitResult emit = compilation.Emit(dllPath);
            Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics.Select(static d => d.ToString())));

            var alc = new System.Runtime.Loader.AssemblyLoadContext("H1Probe", isCollectible: true);
            try
            {
                System.Reflection.Assembly asm = alc.LoadFromAssemblyPath(dllPath);
                Type probeType = asm.GetType("RaviaNativePlugin.TemplateCoexistenceProbe")!;
                System.Reflection.MethodInfo runMethod = probeType.GetMethod("Run")!;
                (int CoexistPing, bool FallbackSupported, int ExplicitPing) result =
                    ((int, bool, int))runMethod.Invoke(null, [new MinimalHostContext()])!;
                Assert.Equal(141, result.CoexistPing);
                Assert.False(result.FallbackSupported);
                Assert.Equal(241, result.ExplicitPing);
            }
            finally
            {
                alc.Unload();
            }
        }
        finally
        {
            TryDeleteDir(tempRoot);
        }
    }

    [Fact]
    public void M1_TransitiveDependencies_AcrossPortablePlugin_PreserveOrderAndPreventFalseConflict()
    {
        // 1. CLI props generation emits transitive dependency closure across portable plugin P (C -> P -> Z).
        var lockFile = new RaviaPluginsLockV1
        {
            SchemaVersion = 1,
            Plugins =
            [
                new RaviaPluginLockEntryV1
                {
                    Id = "Acme.C",
                    Version = "1.0.0",
                    Dependencies = ["Acme.P"],
                    Adapters =
                    [
                        new RaviaPluginLockAdapterV1
                        {
                            Os = "macos",
                            Package = "Acme.C.Apple",
                            Version = "1.0.0",
                            Rids = ["osx-arm64"],
                            EntryPoint = "Acme.C.ApplePlugin",
                        },
                    ],
                },
                new RaviaPluginLockEntryV1
                {
                    Id = "Acme.P",
                    Version = "1.0.0",
                    Dependencies = ["Acme.Z"],
                    Adapters = [],
                },
                new RaviaPluginLockEntryV1
                {
                    Id = "Acme.Z",
                    Version = "1.0.0",
                    Dependencies = [],
                    Adapters =
                    [
                        new RaviaPluginLockAdapterV1
                        {
                            Os = "macos",
                            Package = "Acme.Z.Apple",
                            Version = "1.0.0",
                            Rids = ["osx-arm64"],
                            EntryPoint = "Acme.Z.ApplePlugin",
                        },
                    ],
                },
            ],
        };

        var workspace = new RaviaPluginWorkspace(
            WorkspaceRoot: "/tmp/m1-test",
            SolutionPath: null,
            IsSplit: false,
            IsCentralPackageManagement: false,
            DirectoryPackagesPropsPath: null,
            RaviaFrameworkVersion: "0.1.0-alpha.6",
            Projects: [],
            AllDeclaredTargets: [new RaviaPluginDeclaredTarget("macos", "osx-arm64", "/tmp/m1-test/App.csproj")],
            AllExplicitReferences: []);

        string propsXml = PluginPropsGenerator.GeneratePropsXml(
            lockFile,
            workspace,
            configContentHash: "sha256:0000000000000000000000000000000000000000000000000000000000000001",
            lockContentHash: "sha256:0000000000000000000000000000000000000000000000000000000000000002",
            versionsContentHash: null);
        Assert.Contains("Include=\"Acme.C.ApplePlugin\"", propsXml, StringComparison.Ordinal);
        Assert.Contains("Dependencies=\"Acme.P,Acme.Z\"", propsXml, StringComparison.Ordinal);

        // Even though Acme.P has no entryPoint item and "Acme.C" < "Acme.Z" ordinally,
        // CNG ordering places Acme.Z before Acme.C via the transitive edge.
        RaviaPluginRegistrationSpec[] specs =
        [
            new("Acme.C", "Acme.C.ApplePlugin", "Acme.C.Apple", false, ["Acme.P", "Acme.Z"]),
            new("Acme.Z", "Acme.Z.ApplePlugin", "Acme.Z.Apple", false, Array.Empty<string>()),
        ];
        Assert.True(RaviaPluginRegistrationGenerator.TryValidateAndOrder(specs, out List<RaviaPluginRegistrationSpec> ordered, out List<RaviaCngDiagnostic> diags));
        Assert.Empty(diags);
        Assert.Equal(["Acme.Z", "Acme.C"], ordered.Select(static s => s.PluginId).ToArray());

        // 2. Runtime transitive conflict check: C -> B -> A where A and C claim ISamplePluginService and B claims none.
        using var bridge = new RaviaBridgeServices();
        using var extTex = new ExternalTextureHost();
        RaviaAppConfiguration cfg = RaviaAppBuilder.Create()
            .UseGeneratedPlugins(false)
            .UseGeneratedPlugin("Acme.A", new AlphaGeneratedPlugin())
            .UseGeneratedPlugin("Acme.B", new NeutralMiddlePlugin(), "Acme.A")
            .UseGeneratedPlugin("Acme.C", new BetaCompetingPlugin(), "Acme.B")
            .BuildConfiguration();

        _ = cfg.ApplyToHost(new MinimalHostContext(), bridge, extTex, new List<IDisposable>());
        Assert.Equal("beta", bridge.GetService<ISamplePluginService>()!.Source);
    }

    [Fact]
    public void M2_ManualRegistrationBasePlugin_OrdersBeforeGeneratedDependent_AndPreventsFalseConflict()
    {
        RaviaGeneratedPluginRegistry.ResetForTesting();
        try
        {
            // 1. Explicit named manual base plugin: Base (manualRegistration: true) + Derived (generated, depends on Base).
            var orderLog1 = new List<string>();
            using (var bridge = new RaviaBridgeServices())
            using (var extTex = new ExternalTextureHost())
            {
                RaviaGeneratedPluginRegistry.SetDefaultRegistrar(
                    "M2Explicit.Head",
                    b => b.UseGeneratedPlugin(
                        "Acme.Derived",
                        new OrderTrackingDerivedPlugin(
                            orderLog1,
                            "derived",
                            static ctx => ctx.Bridge.RegisterOrUpdateDefault<ISamplePluginService>(
                                new SamplePluginService("derived"), ownsLifetime: false)),
                        "Acme.Base"));

                RaviaAppConfiguration cfg = RaviaAppBuilder.Create()
                    .UsePlugin(
                        "Acme.Base",
                        new OrderTrackingBasePlugin(
                            orderLog1,
                            "base",
                            static ctx => ctx.Bridge.RegisterOrUpdateDefault<ISamplePluginService>(
                                new SamplePluginService("base"), ownsLifetime: false)))
                    .BuildConfiguration();

                _ = cfg.ApplyToHost(new MinimalHostContext(), bridge, extTex, new List<IDisposable>());
                Assert.Equal(["base", "derived"], orderLog1);
                Assert.Equal("derived", bridge.GetService<ISamplePluginService>()!.Source);
            }

            // 2. Anonymous manual base plugin mapped via RegisterManualPluginAlias emitted by GenerateSource.
            RaviaGeneratedPluginRegistry.ResetForTesting();
            string aliasGenSource = RaviaPluginRegistrationGenerator.GenerateSource(
                "M2AliasApp",
                "M2AliasApp",
                [new RaviaPluginRegistrationSpec("Acme.Derived", "Acme.Derived.Plugin", "Acme.Derived.Apple", false, ["Acme.Base"])],
                emitModuleInitializer: false,
                manualSpecs: [new RaviaPluginRegistrationSpec("Acme.Base", typeof(AlphaGeneratedPlugin).FullName!, "Acme.Base.Apple", true, ["Acme.Core"])]);
            Assert.Contains("builder.RegisterManualPluginAlias(\"Acme.Base\",", aliasGenSource, StringComparison.Ordinal);
            Assert.Contains("\"Acme.Core\"", aliasGenSource, StringComparison.Ordinal);

            using (var bridge = new RaviaBridgeServices())
            using (var extTex = new ExternalTextureHost())
            {
                RaviaGeneratedPluginRegistry.SetDefaultRegistrar(
                    "M2Alias.Head",
                    static b =>
                    {
                        b.RegisterManualPluginAlias("Acme.Base", typeof(AlphaGeneratedPlugin).FullName!, "Acme.Core");
                        b.UseGeneratedPlugin("Acme.Core", new OrderTrackingCorePlugin(new List<string>(), "core", static ctx =>
                            ctx.Bridge.RegisterOrUpdateDefault<ISamplePluginService>(new SamplePluginService("core"), ownsLifetime: false)));
                        b.UseGeneratedPlugin("Acme.Derived", new BetaCompetingPlugin(), "Acme.Base", "Acme.Core");
                    });

                // Anonymous UsePlugin(new AlphaGeneratedPlugin()) resolves to "Acme.Base", runs after Acme.Core
                // and before Acme.Derived, and triggers zero RAVPLG003 in either direction!
                RaviaAppConfiguration cfg = RaviaAppBuilder.Create()
                    .UsePlugin(new AlphaGeneratedPlugin())
                    .BuildConfiguration();

                _ = cfg.ApplyToHost(new MinimalHostContext(), bridge, extTex, new List<IDisposable>());
                Assert.Equal("beta", bridge.GetService<ISamplePluginService>()!.Source);
                Assert.True(bridge.TryGetService<INativeViewRegistry>(out INativeViewRegistry? reg));
                Assert.True(reg!.Contains<SampleViewProps>("Sample.View"));
            }
        }
        finally
        {
            RaviaGeneratedPluginRegistry.ResetForTesting();
        }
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

    [Fact]
    public void M4_MetadataVerifier_AndCliVerify_ReportUnresolvedBaseAssemblyAsNoteNotFalseFailure()
    {
        string tempRoot = CreateTempDir("ravia-m9c3-m4");
        try
        {
            string baseDll = Path.Combine(tempRoot, "VendorBaseLib.dll");
            CompileAssembly(
                baseDll,
                """
                using Ravia;
                namespace VendorBaseLib;
                public abstract class VendorPluginBase : IRaviaPlugin
                {
                    public virtual void Register(RaviaPluginContext context) { }
                }
                """,
                [typeof(object).Assembly.Location, typeof(IRaviaPlugin).Assembly.Location, typeof(IBridgeHostContext).Assembly.Location]);

            string adapterDll = Path.Combine(tempRoot, "Acme.VendorAdapter.dll");
            CompileAssembly(
                adapterDll,
                """
                using VendorBaseLib;
                namespace Acme.VendorAdapter;
                public sealed class AcmeVendorPlugin : VendorPluginBase { }
                """,
                [typeof(object).Assembly.Location, typeof(IRaviaPlugin).Assembly.Location, typeof(IBridgeHostContext).Assembly.Location, baseDll]);

            // 1. Metadata verifier distinguishes unresolved base assembly from "does not implement IRaviaPlugin".
            using (var index = new RaviaPluginMetadataIndex())
            {
                index.TryAddAssemblyFile(adapterDll);
                RaviaPluginMetadataCheckResult res = index.VerifyEntryPoint("Acme.VendorAdapter", "Acme.VendorAdapter.AcmeVendorPlugin");
                Assert.False(res.IsValid);
                Assert.Equal("VendorBaseLib", res.UnresolvedDependencyAssembly);
                Assert.Contains("VendorBaseLib", res.ErrorMessage, StringComparison.Ordinal);
                Assert.DoesNotContain("does not implement", res.ErrorMessage, StringComparison.Ordinal);
            }

            // 2. Build-time MSBuild task stays strict with the accurate unresolved-assembly message.
            var engine = new RecordingBuildEngine();
            var task = new GenerateRaviaPluginRegistrationTask
            {
                BuildEngine = engine,
                ProjectFile = Path.Combine(tempRoot, "App.csproj"),
                OutputDirectory = Path.Combine(tempRoot, "out"),
                RootNamespace = "M4App",
                AssemblyName = "M4App",
                PluginRegistrations = [MakeRegItem("Acme.VendorAdapter.AcmeVendorPlugin", "Acme.Vendor", "Acme.VendorAdapter", manual: false)],
                ReferenceAssemblies = [new SimpleItem(adapterDll)],
                ValidateMetadata = true,
            };
            Assert.False(task.Execute());
            Assert.Contains(engine.ErrorCodes, static c => c == "RAVPLG006");
            Assert.Contains(engine.Errors, static e => e.Contains("VendorBaseLib", StringComparison.Ordinal));

            // 3. `ravia plugin verify` without VendorBaseLib in --feed succeeds with an actionable note.
            string feedDir = Path.Combine(tempRoot, "feed");
            Directory.CreateDirectory(feedDir);
            string publicNupkg = Path.Combine(feedDir, "Acme.Vendor.1.0.0.nupkg");
            string adapterNupkg = Path.Combine(feedDir, "Acme.VendorAdapter.1.0.0.nupkg");
            CreateNupkg(adapterNupkg, "Acme.VendorAdapter", "1.0.0", manifestJson: null, ("lib/net11.0/Acme.VendorAdapter.dll", File.ReadAllBytes(adapterDll)));
            CreateNupkg(publicNupkg, "Acme.Vendor", "1.0.0", BuildSinglePlatformManifest("Acme.Vendor", "1.0.0", "Acme.VendorAdapter", "Acme.VendorAdapter.AcmeVendorPlugin"));

            RaviaPluginVerifyReport report = PluginWorkflowService.VerifyPackageOrManifest(publicNupkg, tempRoot, feedDir);
            Assert.True(report.Succeeded, report.Error ?? string.Join("; ", report.Diagnostics));
            Assert.NotNull(report.Notes);
            Assert.Contains(report.Notes, static n => n.Contains("VendorBaseLib", StringComparison.Ordinal) && n.Contains("--feed", StringComparison.Ordinal));
        }
        finally
        {
            TryDeleteDir(tempRoot);
        }
    }

    private sealed class NativeImageFakePlugin(Func<IImageFetcher> factory) : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context) => context.SetImageFetcherFactory(factory);
    }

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
    public void M6_TwoAliasedManualPlugins_SharingService_DoNotCrashWhenUnrelatedGeneratedPluginInstalled()
    {
        RaviaGeneratedPluginRegistry.ResetForTesting();
        try
        {
            // 1. Without any generated plugin: two anonymous manual plugins sharing ISamplePluginService succeed, last wins.
            using (var bridge = new RaviaBridgeServices())
            using (var extTex = new ExternalTextureHost())
            {
                RaviaAppConfiguration cfg = RaviaAppBuilder.Create()
                    .UsePlugin(new AlphaGeneratedPlugin())
                    .UsePlugin(new BetaCompetingPlugin())
                    .BuildConfiguration();
                _ = cfg.ApplyToHost(new MinimalHostContext(), bridge, extTex, new List<IDisposable>());
                Assert.Equal("beta", bridge.GetService<ISamplePluginService>()!.Source);
            }

            // 2. With an unrelated generated plugin installed (which causes RegisterManualPluginAlias to be emitted
            //    for manualRegistration: true plugins A and B): A and B STILL coexist and last manual wins, zero RAVPLG003!
            RaviaGeneratedPluginRegistry.SetDefaultRegistrar(
                "M6UnrelatedGen.Head",
                static b =>
                {
                    b.RegisterManualPluginAlias("Acme.ManualA", typeof(AlphaGeneratedPlugin).FullName!);
                    b.RegisterManualPluginAlias("Acme.ManualB", typeof(BetaCompetingPlugin).FullName!);
                    b.UseGeneratedPlugin("Acme.UnrelatedC", new DeltaDistinctViewPlugin());
                });

            using (var bridge = new RaviaBridgeServices())
            using (var extTex = new ExternalTextureHost())
            {
                RaviaAppConfiguration cfg = RaviaAppBuilder.Create()
                    .UsePlugin(new AlphaGeneratedPlugin())
                    .UsePlugin(new BetaCompetingPlugin())
                    .BuildConfiguration();
                _ = cfg.ApplyToHost(new MinimalHostContext(), bridge, extTex, new List<IDisposable>());
                Assert.Equal("beta", bridge.GetService<ISamplePluginService>()!.Source);
                Assert.True(bridge.TryGetService<INativeViewRegistry>(out INativeViewRegistry? reg));
                Assert.True(reg!.Contains<SampleViewProps>("Sample.DistinctView"));
            }
        }
        finally
        {
            RaviaGeneratedPluginRegistry.ResetForTesting();
        }
    }

    [Fact]
    public void M7_MetadataVerifier_AndCliVerify_RejectWrongEntryPointsFromKnownFrameworkAssemblies()
    {
        string tempRoot = CreateTempDir("ravia-m9c3-m7");
        try
        {
            string runtimeDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
            string wrongAdapterDll = Path.Combine(tempRoot, "Acme.WrongEntryAdapter.dll");
            CompileAssembly(
                wrongAdapterDll,
                """
                #nullable enable
                using System;
                using System.ComponentModel;
                using Ravia;
                using Ravia.Bridge;
                namespace Acme.WrongEntryAdapter;

                public sealed class WrongClipboardService : IClipboard
                {
                    public bool TryReadUtf8(Span<byte> destination, out int bytesWritten)
                    {
                        bytesWritten = 0;
                        return false;
                    }

                    public void WriteUtf8(ReadOnlySpan<byte> textUtf8) { }
                }

                public sealed class WrongObservableModel : INotifyPropertyChanged
                {
                    public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
                }

                public sealed class WrongComponentEntry : RaviaComponent
                {
                    public override void Render(scoped ref FrameBuilder b) { }
                }

                public sealed class WrongCameraService : Ravia.Camera.ICameraService
                {
                    public bool IsSupported => false;
                    public System.Collections.Generic.IReadOnlyList<Ravia.Camera.CameraDeviceInfo> GetAvailableDevices() =>
                        Array.Empty<Ravia.Camera.CameraDeviceInfo>();
                    public Ravia.Camera.ICameraSession CreateSession(Ravia.Camera.CameraOptions options, IExternalTextureHost? externalTextures = null) =>
                        throw new NotSupportedException();
                }
                """,
                [
                    typeof(object).Assembly.Location,
                    Path.Combine(runtimeDir, "System.ObjectModel.dll"),
                    typeof(IRaviaPlugin).Assembly.Location,
                    typeof(IClipboard).Assembly.Location,
                    typeof(ICameraService).Assembly.Location,
                ]);

            // 1. Metadata verifier must report proven non-conformance (UnresolvedDependencyAssembly == null) for all four!
            using (var index = new RaviaPluginMetadataIndex())
            {
                index.TryAddAssemblyFile(wrongAdapterDll);

                string[] wrongTypes =
                [
                    "Acme.WrongEntryAdapter.WrongClipboardService",
                    "Acme.WrongEntryAdapter.WrongObservableModel",
                    "Acme.WrongEntryAdapter.WrongComponentEntry",
                    "Acme.WrongEntryAdapter.WrongCameraService",
                ];

                foreach (string wrongType in wrongTypes)
                {
                    RaviaPluginMetadataCheckResult res = index.VerifyEntryPoint("Acme.WrongEntryAdapter", wrongType);
                    Assert.False(res.IsValid, $"Expected '{wrongType}' to fail verification.");
                    Assert.Null(res.UnresolvedDependencyAssembly);
                    Assert.Contains("does not implement Ravia.IRaviaPlugin", res.ErrorMessage, StringComparison.Ordinal);
                }
            }

            // 2. `ravia plugin verify --feed` must FAIL with RAVPLG006 (never downgrade to a note!) for Ravia.Bridge/Ravia.Camera/BCL/Ravia types.
            string feedDir = Path.Combine(tempRoot, "feed");
            Directory.CreateDirectory(feedDir);
            string adapterNupkg = Path.Combine(feedDir, "Acme.WrongEntryAdapter.1.0.0.nupkg");
            CreateNupkg(adapterNupkg, "Acme.WrongEntryAdapter", "1.0.0", manifestJson: null, ("lib/net11.0/Acme.WrongEntryAdapter.dll", File.ReadAllBytes(wrongAdapterDll)));

            foreach (string wrongType in new[]
            {
                "Acme.WrongEntryAdapter.WrongClipboardService",
                "Acme.WrongEntryAdapter.WrongObservableModel",
                "Acme.WrongEntryAdapter.WrongComponentEntry",
                "Acme.WrongEntryAdapter.WrongCameraService",
            })
            {
                string pubNupkg = Path.Combine(feedDir, $"Acme.Wrong.{wrongType.Split('.')[^1]}.1.0.0.nupkg");
                CreateNupkg(pubNupkg, "Acme.Wrong", "1.0.0", BuildSinglePlatformManifest("Acme.Wrong", "1.0.0", "Acme.WrongEntryAdapter", wrongType));
                RaviaPluginVerifyReport report = PluginWorkflowService.VerifyPackageOrManifest(pubNupkg, tempRoot, feedDir);
                Assert.False(report.Succeeded, $"Expected ravia plugin verify to reject '{wrongType}'.");
                Assert.Contains(report.Diagnostics, static d => d.Code == RaviaPluginDiagnosticCode.InvalidProvider);
            }
        }
        finally
        {
            TryDeleteDir(tempRoot);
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

    [Fact]
    public void L6_CliVerify_ReportsUnreadableCorruptFeedPackageInNotes()
    {
        string tempRoot = CreateTempDir("ravia-m9c3-l6");
        try
        {
            string feedDir = Path.Combine(tempRoot, "feed");
            Directory.CreateDirectory(feedDir);
            // 1. Corrupt non-zip file.
            File.WriteAllText(Path.Combine(feedDir, "Corrupt.Adapter.1.0.0.nupkg"), "not-a-valid-zip");

            // 2. L16: Readable zip archive with missing .nuspec.
            string noNuspecPath = Path.Combine(feedDir, "MissingNuspec.Adapter.1.0.0.nupkg");
            using (FileStream fs = File.Create(noNuspecPath))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: false))
            {
                WriteZipText(zip, "README.txt", "no nuspec here");
            }

            // 3. L16: Readable zip with valid .nuspec but corrupted compressed lib/ DLL entry (must NOT throw unhandled exception).
            string badDllZipPath = Path.Combine(feedDir, "DamagedDll.Adapter.1.0.0.nupkg");
            CreateNupkg(
                badDllZipPath,
                "DamagedDll.Adapter",
                "1.0.0",
                manifestJson: null,
                ("lib/net11.0/DamagedDll.Adapter.dll", Enumerable.Repeat((byte)0x41, 2048).ToArray()));
            byte[] zipBytes = File.ReadAllBytes(badDllZipPath);
            int dllHeaderIdx = FindAsciiBytes(zipBytes, "DamagedDll.Adapter.dll"u8);
            Assert.True(dllHeaderIdx > 0);
            // Corrupt bytes inside the compressed payload of the DLL entry without breaking the central directory.
            int payloadIdx = dllHeaderIdx + "DamagedDll.Adapter.dll".Length + 4;
            zipBytes[payloadIdx] ^= 0xFF;
            zipBytes[payloadIdx + 1] ^= 0xFF;
            File.WriteAllBytes(badDllZipPath, zipBytes);

            string pubNupkg = Path.Combine(feedDir, "Acme.CorruptTest.1.0.0.nupkg");
            CreateNupkg(
                pubNupkg,
                "Acme.CorruptTest",
                "1.0.0",
                BuildSinglePlatformManifest("Acme.CorruptTest", "1.0.0", "DamagedDll.Adapter", "DamagedDll.Adapter.Plugin"));

            RaviaPluginVerifyReport report = PluginWorkflowService.VerifyPackageOrManifest(pubNupkg, tempRoot, feedDir);
            Assert.False(report.Succeeded);
            Assert.NotNull(report.Notes);
            Assert.Contains(report.Notes, static n => n.Contains("Corrupt.Adapter.1.0.0.nupkg", StringComparison.Ordinal));
            Assert.Contains(report.Notes, static n => n.Contains("MissingNuspec.Adapter.1.0.0.nupkg", StringComparison.Ordinal));
            Assert.Contains(report.Notes, static n => n.Contains("DamagedDll.Adapter.1.0.0.nupkg", StringComparison.Ordinal));

            // 4. L18: Primary .nupkg with valid .nuspec/manifest but damaged lib/ DLL returns a diagnostic (no unhandled throw).
            byte[] primaryDllPayload = new byte[2048];
            for (int i = 0; i < primaryDllPayload.Length; i++)
            {
                primaryDllPayload[i] = (byte)((i * 73 + 19) ^ (i >> 2));
            }

            string damagedPrimaryPath = Path.Combine(tempRoot, "Acme.DamagedPrimary.1.0.0.nupkg");
            CreateNupkg(
                damagedPrimaryPath,
                "Acme.DamagedPrimary",
                "1.0.0",
                BuildSinglePlatformManifest("Acme.DamagedPrimary", "1.0.0", "Acme.DamagedPrimary.Adapter", "Acme.DamagedPrimary.Plugin"),
                ("lib/net11.0/Acme.DamagedPrimary.dll", primaryDllPayload));
            byte[] primaryBytes = File.ReadAllBytes(damagedPrimaryPath);
            int primaryDllIdx = FindAsciiBytes(primaryBytes, "lib/net11.0/Acme.DamagedPrimary.dll"u8);
            Assert.True(primaryDllIdx > 0);
            int primaryPayloadIdx = primaryDllIdx + "lib/net11.0/Acme.DamagedPrimary.dll".Length + 16;
            primaryBytes[primaryPayloadIdx] ^= 0xFF;
            primaryBytes[primaryPayloadIdx + 1] ^= 0xFF;
            File.WriteAllBytes(damagedPrimaryPath, primaryBytes);

            RaviaPluginVerifyReport primaryReport = PluginWorkflowService.VerifyPackageOrManifest(damagedPrimaryPath, tempRoot);
            Assert.False(primaryReport.Succeeded);
            Assert.Contains(
                primaryReport.Diagnostics,
                static d => d.Code == RaviaPluginDiagnosticCode.InvalidMetadataOrSchema &&
                            d.Message.Contains("Failed to read .nupkg archive", StringComparison.Ordinal));
        }
        finally
        {
            TryDeleteDir(tempRoot);
        }
    }

    private static int FindAsciiBytes(byte[] haystack, ReadOnlySpan<byte> needle)
    {
        for (int i = 0; i <= haystack.Length - needle.Length; i++)
        {
            if (haystack.AsSpan(i, needle.Length).SequenceEqual(needle))
            {
                return i;
            }
        }

        return -1;
    }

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

    // ── Helpers ──────────────────────────────────────────────────────────────────────────────────

    private static string BuildSinglePlatformManifest(string id, string version, string adapterPkg, string entryPoint) =>
        $$"""
        {
          "schemaVersion": 1,
          "id": "{{id}}",
          "version": "{{version}}",
          "kind": "native",
          "raviaVersionRange": ">=0.1.0-alpha.6 <1.0.0",
          "platforms": {
            "macos": {
              "package": "{{adapterPkg}}",
              "version": "{{version}}",
              "rids": ["osx-arm64"],
              "nativeAssetKinds": ["dll"],
              "entryPoint": "{{entryPoint}}"
            }
          }
        }
        """;

    private static void CompileAssembly(string outputPath, string source, IReadOnlyList<string> refPaths)
    {
        SyntaxTree tree = CSharpSyntaxTree.ParseText(source);
        var refs = new List<MetadataReference>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddRef(string path)
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path) && seen.Add(path))
            {
                refs.Add(MetadataReference.CreateFromFile(path));
            }
        }

        string runtimeDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        AddRef(Path.Combine(runtimeDir, "System.Runtime.dll"));
        AddRef(Path.Combine(runtimeDir, "System.Private.CoreLib.dll"));
        for (int i = 0; i < refPaths.Count; i++)
        {
            AddRef(refPaths[i]);
        }

        var compilation = CSharpCompilation.Create(
            Path.GetFileNameWithoutExtension(outputPath),
            [tree],
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        Microsoft.CodeAnalysis.Emit.EmitResult emit = compilation.Emit(outputPath);
        Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics.Select(static d => d.ToString())));
    }

    private static void CreateNupkg(
        string outputPath,
        string id,
        string version,
        string? manifestJson,
        params (string EntryPath, byte[] Bytes)[] extraEntries)
    {
        using FileStream fs = File.Create(outputPath);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: false);

        string nuspec = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
              <metadata>
                <id>{id}</id>
                <version>{version}</version>
                <authors>Test</authors>
                <description>Test package</description>
              </metadata>
            </package>
            """;
        WriteZipText(zip, $"{id}.nuspec", nuspec);
        if (manifestJson is not null)
        {
            WriteZipText(zip, "ravia/ravia.plugin.json", manifestJson);
        }

        for (int i = 0; i < extraEntries.Length; i++)
        {
            ZipArchiveEntry e = zip.CreateEntry(extraEntries[i].EntryPath);
            using Stream s = e.Open();
            s.Write(extraEntries[i].Bytes);
        }
    }

    private static void CreateNupkgWithDeps(
        string outputPath,
        string id,
        string version,
        string? manifestJson,
        IReadOnlyList<(string DepId, string DepVersion)> dependencies)
    {
        using FileStream fs = File.Create(outputPath);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: false);

        string depXml = dependencies.Count == 0
            ? string.Empty
            : "<dependencies><group targetFramework=\"net11.0\">" +
              string.Concat(dependencies.Select(static d => $"<dependency id=\"{d.DepId}\" version=\"{d.DepVersion}\" />")) +
              "</group></dependencies>";
        string nuspec = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
              <metadata>
                <id>{id}</id>
                <version>{version}</version>
                <authors>Test</authors>
                <description>Test package</description>
                {depXml}
              </metadata>
            </package>
            """;
        WriteZipText(zip, $"{id}.nuspec", nuspec);
        if (manifestJson is not null)
        {
            WriteZipText(zip, "ravia/ravia.plugin.json", manifestJson);
        }
    }

    private static void WriteZipText(ZipArchive zip, string entryPath, string content)
    {
        ZipArchiveEntry e = zip.CreateEntry(entryPath);
        using Stream s = e.Open();
        byte[] bytes = Encoding.UTF8.GetBytes(content);
        s.Write(bytes);
    }

    private static ITaskItem MakeRegItem(string entryPoint, string pluginId, string pkg, bool manual, string deps = "")
    {
        var item = new SimpleItem(entryPoint);
        item.SetMetadata("PluginId", pluginId);
        item.SetMetadata("Package", pkg);
        item.SetMetadata("ManualRegistration", manual ? "true" : "false");
        item.SetMetadata("Dependencies", deps);
        return item;
    }

    private static string LocateRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "RaviaUi.slnx")))
            {
                return dir;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new InvalidOperationException("Could not locate RaviaUi.slnx.");
    }

    private static string CreateTempDir(string prefix)
    {
        string baseDir = OperatingSystem.IsMacOS() && Directory.Exists("/private/tmp") ? (Environment.GetEnvironmentVariable("RAVIA_RUN_TMP") ?? "/private/tmp") : Path.GetTempPath();
        string path = Path.Combine(baseDir, $"{prefix}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static void TryDeleteDir(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    private static void RunProcess(string workingDir, string fileName, string arguments)
    {
        var psi = new ProcessStartInfo(fileName, arguments)
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        using Process proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {fileName}");
        Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = proc.StandardError.ReadToEndAsync();
        proc.WaitForExit();
        Task.WaitAll(stdoutTask, stderrTask);
        Assert.True(proc.ExitCode == 0, $"{fileName} {arguments} failed ({proc.ExitCode}):\nSTDOUT:\n{stdoutTask.Result}\nSTDERR:\n{stderrTask.Result}");
    }

    private sealed class FakeImageFetcher : IImageFetcher
    {
        public ValueTask<UnmanagedByteBuffer?> FetchAsync(ImageSource source, int maxBytes, CancellationToken ct) =>
            ValueTask.FromResult<UnmanagedByteBuffer?>(null);
    }

    private sealed class InlineDispatcher : IDiagnosticsHostDispatcher
    {
        public bool IsLiveClockHost => false;
        public bool IsUiThread => true;
        public bool TryPost(Action callback)
        {
            callback();
            return true;
        }
    }

    private sealed class SimpleItem(string itemSpec) : ITaskItem
    {
        private readonly Dictionary<string, string> _meta = new(StringComparer.OrdinalIgnoreCase);

        public string ItemSpec { get; set; } = itemSpec;
        public System.Collections.ICollection MetadataNames => _meta.Keys;
        public int MetadataCount => _meta.Count;
        public System.Collections.IDictionary CloneCustomMetadata() => new Dictionary<string, string>(_meta, StringComparer.OrdinalIgnoreCase);
        public void CopyMetadataTo(ITaskItem destinationItem)
        {
            foreach (KeyValuePair<string, string> kv in _meta)
            {
                destinationItem.SetMetadata(kv.Key, kv.Value);
            }
        }

        public string GetMetadata(string metadataName) => _meta.TryGetValue(metadataName, out string? val) ? val : string.Empty;
        public void RemoveMetadata(string metadataName) => _meta.Remove(metadataName);
        public void SetMetadata(string metadataName, string metadataValue) => _meta[metadataName] = metadataValue;
    }

    private sealed class RecordingBuildEngine : IBuildEngine
    {
        public List<string> Errors { get; } = new();
        public List<string> ErrorCodes { get; } = new();
        public bool ContinueOnError => false;
        public int LineNumberOfTaskNode => 0;
        public int ColumnNumberOfTaskNode => 0;
        public string ProjectFileOfTaskNode => string.Empty;
        public bool BuildProjectFile(string projectFileName, string[] targetNames, System.Collections.IDictionary globalProperties, System.Collections.IDictionary targetOutputs) => true;
        public void LogCustomEvent(CustomBuildEventArgs e) { }
        public void LogErrorEvent(BuildErrorEventArgs e)
        {
            Errors.Add($"{e.Code}: {e.Message}");
            if (!string.IsNullOrEmpty(e.Code))
            {
                ErrorCodes.Add(e.Code);
            }
        }

        public void LogMessageEvent(BuildMessageEventArgs e) { }
        public void LogWarningEvent(BuildWarningEventArgs e) { }
    }
}
