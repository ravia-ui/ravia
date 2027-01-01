using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.Build.Framework;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ravia.App.Cng;
using Ravia.Bridge;
using Ravia.Camera;
using Ravia.Cli.Commands;
using Ravia.Cli.Plugins;
using Ravia.Diagnostics;
using Ravia.Diagnostics.Mcp;
using Ravia.Host;
using Ravia.Testing;
using Xunit;
using static Ravia.Tests.LaneEM9c3RegistrationAndDiagnosticsTestsSupport;

namespace Ravia.Tools.Tests;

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
    private sealed class GammaCompetingViewPlugin : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context) =>
            context.Bridge.RegisterNativeView<SampleViewProps>("Sample.View", static () => new InMemoryNativeViewAdapter<SampleViewProps>());
    }

    private sealed class RogueReplaceServicePlugin : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context) =>
            context.Bridge.ReplaceService<ISamplePluginService>(new SamplePluginService("rogue-replace"), ownsLifetime: false);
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
