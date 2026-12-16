using System.Collections;
using System.Reflection;
using System.Runtime.InteropServices.JavaScript;
using System.Text.Json;
using Microsoft.Build.Framework;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ravia.App.Cng;
using Ravia.Bridge;
using Ravia.Navigation;
using Ravia.Web;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Lane E5a (<c>M12e.1</c>) Must-Fail #1, #2, and #8 tests covering:
/// CNG multi-renderer Web entrypoint &amp; Debug/Release diagnostics bridge Roslyn compilation,
/// <c>RAV065</c> validation, <c>Ravia.Diagnostics.targets</c> browser guard,
/// <c>Ravia.App.targets</c> <c>RAVIA_BROWSER</c> &amp; recursive static-asset forwarding,
/// <c>dotnet new ravia --web</c> template layouts, and <c>0 B</c> steady-state GC after CNG <c>ApplyToHost</c>.
/// </summary>
public sealed class LaneEW5aCngAndTemplateTests
{
    private static readonly string RepoRoot = LocateRepoRoot();

    // -----------------------------------------------------------------------
    // Must-Fail #1: CNG Web Entrypoints (html, webgpu, both), ApplyToHost,
    // Fixed RaviaWebExports, Debug/Release WebDiagnosticsBridge, RAV065 & Guards
    // -----------------------------------------------------------------------

    [Fact]
    public void LaneEW5a_CngWebEntrypoints_ApplyToHost_Exports_AndDebugReleaseBridge_CompileCleanly()
    {
        const string stubApp = """
            namespace MyHyphen_App;
            public sealed class RootView : global::Ravia.RaviaComponent
            {
                public override void Render(scoped ref global::Ravia.FrameBuilder b, global::Ravia.ComponentId self) { }
            }
            public static class App
            {
                public static void Configure(global::Ravia.RaviaAppBuilder builder)
                {
                    builder
                        .UseWindowTitle("Hyphen App")
                        .UseFocusRingMode(global::Ravia.FocusRingMode.ExplicitOnly)
                        .UseRoot<RootView>();
                }
            }
            """;

        foreach (string renderer in new[] { "html", "webgpu", "both" })
        {
            bool includeWebGpu = renderer is "webgpu" or "both";
            var opts = new RaviaEntrypointOptions(
                RootNamespace: "MyHyphen_App.Web",
                AppEntryType: "MyHyphen_App.App",
                ApplicationTitle: "Hyphen App",
                AndroidPackageName: "com.acme.hyphen",
                WireMauiEssentials: false,
                HasDeepLinks: false,
                WebRootElementId: "app",
                WebRenderer: renderer,
                WebCanvasElementId: "ravia-webgpu-canvas",
                WebGpuFallbackToHtml: true,
                EnableWebDiagnostics: true,
                EmitWebJsExports: true);

            string programCs = RaviaWebEntrypointGenerator.GenerateWebProgram(opts);
            string bridgeCs = RaviaWebEntrypointGenerator.GenerateWebDiagnosticsBridge(opts);

            Assert.Contains("config.ApplyToHost(", programCs, StringComparison.Ordinal);
            Assert.Contains("FocusRingMode", programCs, StringComparison.Ordinal);
            Assert.Contains("namespace Ravia.Web.Generated", programCs, StringComparison.Ordinal);
            Assert.Contains("public static partial class RaviaWebExports", programCs, StringComparison.Ordinal);
            Assert.Contains("ConnectDiagnostics(int port)", programCs, StringComparison.Ordinal);

            if (!includeWebGpu)
            {
                Assert.DoesNotContain("Ravia.WebGpu", programCs, StringComparison.Ordinal);
            }
            else
            {
                Assert.Contains("BrowserWebGpuBackend", programCs, StringComparison.Ordinal);
            }

            // Exact shipped Diagnostics RPC wire method names & WASM ClientWebSocket hygiene:
            Assert.Contains("\"diagnostics.getServerInfo\"", bridgeCs, StringComparison.Ordinal);
            Assert.Contains("\"driver.getFrameMetrics\"", bridgeCs, StringComparison.Ordinal);
            Assert.Contains("\"driver.setTheme\"", bridgeCs, StringComparison.Ordinal);
            Assert.Contains("\"diagnostics.triggerHotReload\"", bridgeCs, StringComparison.Ordinal);
            Assert.Contains("\"diagnostics.setOverlay\"", bridgeCs, StringComparison.Ordinal);
            Assert.Contains("\"driver.capturePng\"", bridgeCs, StringComparison.Ordinal);
            Assert.Contains("-32002", bridgeCs, StringComparison.Ordinal);
            Assert.DoesNotContain("ws.Options.KeepAliveInterval", bridgeCs, StringComparison.Ordinal);
            Assert.DoesNotContain("SetRequestHeader", bridgeCs, StringComparison.Ordinal);

            AssertRoslynCompiles(
                $"WebCng_{renderer}",
                [stubApp, programCs, bridgeCs],
                includeWebGpu: includeWebGpu,
                includeJsAndNet: true);
        }

        // Verify GenerateRaviaEntrypointsTask: Debug emits WebDiagnosticsBridge.g.cs, Release prunes it (0 B),
        // and missing Ravia.WebGpu / invalid renderer emit RAV065.
        string tempDir = Path.Combine(Path.GetTempPath(), $"ravia-e5a-cng-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var debugEngine = new CapturingBuildEngine();
            var debugTask = new GenerateRaviaEntrypointsTask
            {
                BuildEngine = debugEngine,
                OutputDirectory = tempDir,
                TargetPlatform = "browser",
                RootNamespace = "Demo.Web",
                AppEntryType = "Demo.App",
                ApplicationTitle = "Demo",
                GenerateWebEntrypoint = true,
                HasRaviaWebReference = true,
                HasRaviaWebGpuReference = true,
                WebRenderer = "webgpu",
                EnableWebDiagnostics = true,
                EmitWebJsExports = true,
            };
            Assert.True(debugTask.Execute());
            Assert.True(File.Exists(Path.Combine(tempDir, "Program.g.cs")));
            Assert.True(File.Exists(Path.Combine(tempDir, "WebDiagnosticsBridge.g.cs")));

            // Switch to Release (EnableWebDiagnostics=false) -> WebDiagnosticsBridge.g.cs MUST be pruned!
            var releaseEngine = new CapturingBuildEngine();
            var releaseTask = new GenerateRaviaEntrypointsTask
            {
                BuildEngine = releaseEngine,
                OutputDirectory = tempDir,
                TargetPlatform = "browser",
                RootNamespace = "Demo.Web",
                AppEntryType = "Demo.App",
                ApplicationTitle = "Demo",
                GenerateWebEntrypoint = true,
                HasRaviaWebReference = true,
                HasRaviaWebGpuReference = true,
                WebRenderer = "webgpu",
                EnableWebDiagnostics = false,
                EmitWebJsExports = true,
            };
            Assert.True(releaseTask.Execute());
            Assert.True(File.Exists(Path.Combine(tempDir, "Program.g.cs")));
            Assert.False(File.Exists(Path.Combine(tempDir, "WebDiagnosticsBridge.g.cs")));
            Assert.DoesNotContain("ConnectDiagnostics", File.ReadAllText(Path.Combine(tempDir, "Program.g.cs")), StringComparison.Ordinal);

            // Missing Ravia.WebGpu for webgpu renderer -> RAV065 error.
            var missingGpuEngine = new CapturingBuildEngine();
            var missingGpuTask = new GenerateRaviaEntrypointsTask
            {
                BuildEngine = missingGpuEngine,
                OutputDirectory = tempDir,
                TargetPlatform = "browser",
                RootNamespace = "Demo.Web",
                AppEntryType = "Demo.App",
                GenerateWebEntrypoint = true,
                HasRaviaWebReference = true,
                HasRaviaWebGpuReference = false,
                WebRenderer = "webgpu",
            };
            Assert.False(missingGpuTask.Execute());
            Assert.Contains(missingGpuEngine.Errors, static e => e.Code == "RAV065");

            // Invalid renderer -> RAV065 error.
            var badRendererEngine = new CapturingBuildEngine();
            var badRendererTask = new GenerateRaviaEntrypointsTask
            {
                BuildEngine = badRendererEngine,
                OutputDirectory = tempDir,
                TargetPlatform = "browser",
                RootNamespace = "Demo.Web",
                AppEntryType = "Demo.App",
                GenerateWebEntrypoint = true,
                HasRaviaWebReference = true,
                WebRenderer = "webgl2",
            };
            Assert.False(badRendererTask.Execute());
            Assert.Contains(badRendererEngine.Errors, static e => e.Code == "RAV065");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }

        // Verify MSBuild targets guards:
        string diagTargets = File.ReadAllText(Path.Combine(RepoRoot, "src", "Ravia.Diagnostics", "buildTransitive", "Ravia.Diagnostics.targets"));
        Assert.Contains("browser-wasm", diagTargets, StringComparison.Ordinal);
        Assert.Contains("UsingMicrosoftNETSdkWebAssembly", diagTargets, StringComparison.Ordinal);

        string appProps = File.ReadAllText(Path.Combine(RepoRoot, "src", "Ravia.App", "buildTransitive", "Ravia.App.props"));
        Assert.Contains("_RaviaShouldImportWebProps", appProps, StringComparison.Ordinal);

        string appTargets = File.ReadAllText(Path.Combine(RepoRoot, "src", "Ravia.App", "buildTransitive", "Ravia.App.targets"));
        Assert.Contains("RAVIA_BROWSER", appTargets, StringComparison.Ordinal);
        Assert.Contains("Ravia.App.WebAssetsExport.targets", appTargets, StringComparison.Ordinal);
        Assert.Contains("AfterMicrosoftNETSdkTargets=", appTargets, StringComparison.Ordinal);
        Assert.Contains("AfterMicrosoftNETSdkTargets.Contains('Ravia.App.WebAssetsExport.targets')", appTargets, StringComparison.Ordinal);
        Assert.Contains("_RaviaAppCollectReferencedWebStaticAssets", appTargets, StringComparison.Ordinal);
        Assert.Contains("_RaviaShouldImportWebTargets", appTargets, StringComparison.Ordinal);
        Assert.Contains("_RaviaShouldImportWebGpuTargets", appTargets, StringComparison.Ordinal);

        string exportTargets = File.ReadAllText(Path.Combine(RepoRoot, "src", "Ravia.App", "buildTransitive", "Ravia.App.WebAssetsExport.targets"));
        Assert.Contains("_RaviaGetExportedWebStaticAssets", exportTargets, StringComparison.Ordinal);
        Assert.Contains("_RaviaWebAssetsExportDependsOn", exportTargets, StringComparison.Ordinal);
        Assert.Contains("_RaviaRazorExcludes", exportTargets, StringComparison.Ordinal);
        Assert.Contains("AfterMicrosoftNETSdkTargets=", exportTargets, StringComparison.Ordinal);
        Assert.Contains("$(UsingMicrosoftNETSdkWebAssembly)' != 'true' and '$(StaticWebAssetsEnabled)' != 'true'", exportTargets, StringComparison.Ordinal);

        string appNuspec = File.ReadAllText(Path.Combine(RepoRoot, "src", "Ravia.App", "Ravia.App.nuspec"));
        Assert.Contains("buildTransitive/Ravia.App.WebAssetsExport.targets", appNuspec, StringComparison.Ordinal);
        Assert.Contains("build/Ravia.App.WebAssetsExport.targets", appNuspec, StringComparison.Ordinal);

        string cngTargets = File.ReadAllText(Path.Combine(RepoRoot, "src", "Ravia.App", "buildTransitive", "Ravia.App.Cng.targets"));
        Assert.Contains("WebDiagnosticsBridge.g.cs", cngTargets, StringComparison.Ordinal);
        Assert.Contains("_RaviaWebGpuRef", cngTargets, StringComparison.Ordinal);
    }

    [Fact]
    public void LaneEW5a_Round1Regressions_SetThemeNumericAndString_ScopedServices_AndNamespaceSanitization()
    {
        // 1. Namespace sanitization across digit-initial segments, hyphens, spaces, and empty segments.
        Assert.Equal("my_app._2nd._3rd_part", RaviaWebEntrypointGenerator.SanitizeNamespace("my-app.2nd..3rd!part"));
        Assert.Equal("RaviaApp", RaviaWebEntrypointGenerator.SanitizeNamespace("..."));

        // Verify template.json prefixLeadingDigit applies after every dot segment too.
        string templateJsonPath = Path.Combine(RepoRoot, "templates", "Ravia.Templates", "content", "ravia-app", ".template.config", "template.json");
        using (JsonDocument tplDoc = JsonDocument.Parse(File.ReadAllText(templateJsonPath)))
        {
            JsonElement prefixForm = tplDoc.RootElement.GetProperty("forms").GetProperty("prefixLeadingDigit");
            Assert.Equal("(^|\\.)([0-9])", prefixForm.GetProperty("pattern").GetString());
            Assert.Equal("$1_$2", prefixForm.GetProperty("replacement").GetString());
        }

        // 2. Generated Program.g.cs wires ConfigureServices for both html & webgpu hosts and sanitizes RootNamespace.
        var opts = new RaviaEntrypointOptions(
            RootNamespace: "my-app.2026.Web",
            AppEntryType: "my_app._2026.App",
            ApplicationTitle: "Scoped App",
            AndroidPackageName: "com.acme.scoped",
            WireMauiEssentials: false,
            HasDeepLinks: false,
            WebRootElementId: "app",
            WebRenderer: "both",
            WebCanvasElementId: "ravia-webgpu-canvas",
            WebGpuFallbackToHtml: true,
            EnableWebDiagnostics: true,
            EmitWebJsExports: true);

        string programCs = RaviaWebEntrypointGenerator.GenerateWebProgram(opts);
        string bridgeCs = RaviaWebEntrypointGenerator.GenerateWebDiagnosticsBridge(opts);

        Assert.Contains("namespace my_app._2026.Web", programCs, StringComparison.Ordinal);
        Assert.Contains("global::my_app._2026.Web.RaviaGeneratedWebProgram", programCs, StringComparison.Ordinal);
        Assert.Contains("webHost.Components.ConfigureServices(htmlEffectiveServices, config.ServiceScopeFactory);", programCs, StringComparison.Ordinal);
        Assert.Contains("gpuHost.Components.ConfigureServices(gpuEffectiveServices, config.ServiceScopeFactory);", programCs, StringComparison.Ordinal);
        Assert.Contains("gpuRootScope?.Dispose();", programCs, StringComparison.Ordinal);

        // Compile full 'both' renderer first (verifying WebGPU + HTML ConfigureServices & gpuRootScope?.Dispose()).
        const string stubApp = """
            namespace my_app._2026;
            public sealed class RootView : global::Ravia.RaviaComponent
            {
                public override void Render(scoped ref global::Ravia.FrameBuilder b, global::Ravia.ComponentId self) { }
            }
            public static class App
            {
                public static void Configure(global::Ravia.RaviaAppBuilder builder) => builder.UseRoot<RootView>();
            }
            """;

        AssertRoslynCompiles("WebDiagBothCompile", [stubApp, programCs, bridgeCs], includeWebGpu: true, includeJsAndNet: true);

        // 3. Compile & EXECUTE generated WebDiagnosticsBridge.HandleDiagnosticsRpc (html renderer) for driver.setTheme:
        //    RaviaThemeMode.Dark == 0, RaviaThemeMode.Light == 1, PascalCase/lowercase strings, and invalid numeric -> -32602!
        RaviaEntrypointOptions htmlOpts = opts with { WebRenderer = "html" };
        string htmlProgramCs = RaviaWebEntrypointGenerator.GenerateWebProgram(htmlOpts);
        string htmlBridgeCs = RaviaWebEntrypointGenerator.GenerateWebDiagnosticsBridge(htmlOpts);
        byte[] peBytes = CompileWithRoslynBytes("WebDiagSetThemeExec", [stubApp, htmlProgramCs, htmlBridgeCs], includeWebGpu: false, includeJsAndNet: true);
        Assembly asm = Assembly.Load(peBytes);
        Type progType = asm.GetType("my_app._2026.Web.RaviaGeneratedWebProgram")!;
        MethodInfo handleRpc = progType.GetMethod("HandleDiagnosticsRpc", BindingFlags.Static | BindingFlags.NonPublic)!;
        FieldInfo isDarkField = progType.GetField("s_isDark", BindingFlags.Static | BindingFlags.NonPublic)!;

        string InvokeRpc(string json)
        {
            byte[] reply = (byte[])handleRpc.Invoke(null, [System.Text.Encoding.UTF8.GetBytes(json)])!;
            return System.Text.Encoding.UTF8.GetString(reply);
        }

        // String "Light" -> isDark == false
        Assert.Contains("\"ok\":true", InvokeRpc("""{"jsonrpc":"2.0","id":1,"method":"driver.setTheme","params":{"mode":"Light"}}"""), StringComparison.Ordinal);
        Assert.False((bool)isDarkField.GetValue(null)!);

        // Numeric 0 (RaviaThemeMode.Dark) -> isDark == true
        Assert.Contains("\"ok\":true", InvokeRpc("""{"jsonrpc":"2.0","id":2,"method":"driver.setTheme","params":{"mode":0}}"""), StringComparison.Ordinal);
        Assert.True((bool)isDarkField.GetValue(null)!);

        // Numeric 1 (RaviaThemeMode.Light) -> isDark == false
        Assert.Contains("\"ok\":true", InvokeRpc("""{"jsonrpc":"2.0","id":3,"method":"driver.setTheme","params":{"mode":1}}"""), StringComparison.Ordinal);
        Assert.False((bool)isDarkField.GetValue(null)!);

        // Lowercase "dark" -> isDark == true
        Assert.Contains("\"ok\":true", InvokeRpc("""{"jsonrpc":"2.0","id":4,"method":"driver.setTheme","params":{"mode":"dark"}}"""), StringComparison.Ordinal);
        Assert.True((bool)isDarkField.GetValue(null)!);

        // Out-of-range numeric 2 -> JSON-RPC -32602 error, state preserved
        Assert.Contains("-32602", InvokeRpc("""{"jsonrpc":"2.0","id":5,"method":"driver.setTheme","params":{"mode":2}}"""), StringComparison.Ordinal);
        Assert.True((bool)isDarkField.GetValue(null)!);
    }

    // -----------------------------------------------------------------------
    // Must-Fail #2: dotnet new ravia --web Template (Default, Single, Split)
    // -----------------------------------------------------------------------

    [Fact]
    public void LaneEW5a_Template_DefaultUnchanged_AndWebSingleAndSplitLayouts()
    {
        string templateRoot = Path.Combine(RepoRoot, "templates", "Ravia.Templates", "content", "ravia-app");
        string templateJsonPath = Path.Combine(templateRoot, ".template.config", "template.json");
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(templateJsonPath));

        JsonElement symbols = doc.RootElement.GetProperty("symbols");
        Assert.Equal("false", symbols.GetProperty("web").GetProperty("defaultValue").GetString());
        Assert.Equal("html", symbols.GetProperty("web-renderer").GetProperty("defaultValue").GetString());
        Assert.True(symbols.TryGetProperty("safeNamespaceName", out JsonElement safeNs));
        Assert.Equal("__RAVIA_SAFE_NAMESPACE__", safeNs.GetProperty("replaces").GetString());

        // Split source must no longer exclude App.cs so split --web can use CNG!
        JsonElement sources = doc.RootElement.GetProperty("sources");
        bool foundSplitSharedSource = false;
        bool foundWebSource = false;
        foreach (JsonElement src in sources.EnumerateArray())
        {
            string? cond = src.TryGetProperty("condition", out JsonElement cEl) ? cEl.GetString() : null;
            if (cond == "(split)" && src.TryGetProperty("target", out JsonElement tEl) && tEl.GetString() == "./RaviaStarterApp.Shared")
            {
                foundSplitSharedSource = true;
                string[] excludes = src.GetProperty("exclude").EnumerateArray().Select(static e => e.GetString()!).ToArray();
                Assert.DoesNotContain("App.cs", excludes);
            }

            if (cond == "(web)")
            {
                foundWebSource = true;
            }
        }

        Assert.True(foundSplitSharedSource);
        Assert.True(foundWebSource);

        // Single-project & Split .slnx gate Web under <!--#if (web)-->.
        string singleSlnx = File.ReadAllText(Path.Combine(templateRoot, "RaviaStarterApp.slnx"));
        Assert.Contains("<!--#if (web)-->", singleSlnx, StringComparison.Ordinal);
        Assert.Contains("RaviaStarterApp.Web/RaviaStarterApp.Web.csproj", singleSlnx, StringComparison.Ordinal);

        string splitSlnx = File.ReadAllText(Path.Combine(templateRoot, "Split", "RaviaStarterApp.Split.slnx"));
        Assert.Contains("<!--#if (web)-->", splitSlnx, StringComparison.Ordinal);
        Assert.Contains("RaviaStarterApp.Web/RaviaStarterApp.Web.csproj", splitSlnx, StringComparison.Ordinal);

        // Split .Shared conditionally references Ravia.Web under <!--#if (web)-->.
        string splitShared = File.ReadAllText(Path.Combine(templateRoot, "Split", "RaviaStarterApp.Shared", "RaviaStarterApp.Shared.csproj"));
        Assert.Contains("RaviaEnableWebLibrary", splitShared, StringComparison.Ordinal);
        Assert.Contains("Ravia.Web", splitShared, StringComparison.Ordinal);

        // Companion .Web.csproj uses safeNamespaceName, links RaviaAsset, excludes Program.cs, and imports ONLY Ravia.App props/targets (no duplicate Ravia.Web.targets).
        string webCsproj = File.ReadAllText(Path.Combine(templateRoot, "Web", "RaviaStarterApp.Web", "RaviaStarterApp.Web.csproj"));
        Assert.Contains("Microsoft.NET.Sdk.WebAssembly", webCsproj, StringComparison.Ordinal);
        Assert.Contains("<RootNamespace>__RAVIA_SAFE_NAMESPACE__.Web</RootNamespace>", webCsproj, StringComparison.Ordinal);
        Assert.Contains("<RaviaAppEntryType>__RAVIA_SAFE_NAMESPACE__.App</RaviaAppEntryType>", webCsproj, StringComparison.Ordinal);
        Assert.Contains("<RaviaAsset Include=\"../RaviaStarterApp/Assets/**\"", webCsproj, StringComparison.Ordinal);
        Assert.Contains("../RaviaStarterApp/Program.cs", webCsproj, StringComparison.Ordinal);
        Assert.DoesNotContain("Ravia.Web.targets", webCsproj, StringComparison.Ordinal);
        Assert.DoesNotContain("Ravia.WebGpu.targets", webCsproj, StringComparison.Ordinal);

        // index.html has <base href="/" /> and zero external CDN links.
        string indexHtml = File.ReadAllText(Path.Combine(templateRoot, "Web", "RaviaStarterApp.Web", "wwwroot", "index.html"));
        Assert.Contains("<base href=\"/\" />", indexHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("https://", indexHtml, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("./_content/Ravia.Web/ravia-web.css", indexHtml, StringComparison.Ordinal);

        // main.js uses fixed Ravia.Web.Generated.RaviaWebExports, scrubs #ravia-diag-port, and hides canvas when !IsWebGpuReady().
        string mainJs = File.ReadAllText(Path.Combine(templateRoot, "Web", "RaviaStarterApp.Web", "wwwroot", "main.js"));
        Assert.Contains("RaviaWebExports", mainJs, StringComparison.Ordinal);
        Assert.Contains("history.replaceState", mainJs, StringComparison.Ordinal);
        Assert.Contains("ravia-diag-port", mainJs, StringComparison.Ordinal);
        Assert.Contains("IsWebGpuReady", mainJs, StringComparison.Ordinal);
        Assert.Contains("canvasEl.style.display = 'none'", mainJs, StringComparison.Ordinal);

        // launchSettings.json is valid JSON.
        using JsonDocument lsDoc = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(templateRoot, "Web", "RaviaStarterApp.Web", "Properties", "launchSettings.json")));
        Assert.True(lsDoc.RootElement.GetProperty("profiles").GetProperty("RaviaStarterApp.Web").GetProperty("launchBrowser").GetBoolean());
    }

    // -----------------------------------------------------------------------
    // Must-Fail #8: Zero-GC Steady State on RaviaWebHost after CNG ApplyToHost
    // -----------------------------------------------------------------------

    [Fact]
    public void LaneEW5a_ZeroGcInvariant_WebHostSteadyState_AfterCngApplyToHost()
    {
        bool pluginInvoked = false;
        RaviaAppBuilder builder = RaviaAppBuilder.Create();
        builder
            .UseWindowTitle("ZeroGcWebCng")
            .UseFocusRingMode(FocusRingMode.ExplicitOnly)
            .ConfigureBridge((services, hostContext) =>
            {
                pluginInvoked = true;
                Assert.NotNull(services);
                Assert.NotNull(hostContext);
            })
            .UseRoot<ZeroGcWebProbeView>();

        RaviaAppConfiguration config = builder.BuildConfiguration();
        var bridges = new RaviaBridgeServices();
        var externalTextures = new ExternalTextureHost(maxStagingBytes: config.MaxExternalTextureStagingBytes);
        var disposables = new List<IDisposable>();
        _ = config.ApplyToHost(new TestWebBridgeHostContext(config.Title), bridges, externalTextures, disposables);

        Assert.True(pluginInvoked);

        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend, bridges, services: config.Services);
        if (config.FocusRingMode.HasValue)
        {
            host.Components.FocusRingMode = config.FocusRingMode.Value;
        }

        RaviaComponent root = config.RootFactory!(config.Services ?? bridges);
        ComponentId rootId = host.MountRoot(root, "app");

        // Warm up initial render & JIT.
        for (int i = 0; i < 4; i++)
        {
            host.Components.MarkComponentDirty(rootId);
            _ = host.RenderFrame();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            host.Components.MarkComponentDirty(rootId);
            _ = host.RenderFrame();
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
    }

    private sealed class ZeroGcWebProbeView : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b, ComponentId self)
        {
            Style style = Style.Default;
            _ = b.OpenCol(in style, self.Value, 1u);
            _ = b.Text(in style, "Hello Web Zero GC"u8, self.Value, 2u);
            b.CloseCol();
        }
    }

    private sealed class TestWebBridgeHostContext(string title) : IBridgeHostContext
    {
        public nint WindowHandle => nint.Zero;
        public nint ViewHandle => nint.Zero;
        public nint ApplicationHandle => nint.Zero;
        public string ApplicationTitle => title;
        public bool IsMainThread => true;
        public void PostMainThreadAction(Action action) => action();
        public void RequestClose() { }
        public void GetLogicalContentSize(out float width, out float height)
        {
            width = 1024f;
            height = 680f;
        }
    }

    private static void AssertRoslynCompiles(
        string assemblyName,
        string[] sources,
        bool includeWebGpu,
        bool includeJsAndNet) =>
        _ = CompileWithRoslynBytes(assemblyName, sources, includeWebGpu, includeJsAndNet);

    private static byte[] CompileWithRoslynBytes(
        string assemblyName,
        string[] sources,
        bool includeWebGpu,
        bool includeJsAndNet)
    {
        var refs = new List<MetadataReference>
        {
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Console).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Task).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Uri).Assembly.Location),
            MetadataReference.CreateFromFile(Assembly.Load("System.Runtime").Location),
            MetadataReference.CreateFromFile(Assembly.Load("System.Collections").Location),
            MetadataReference.CreateFromFile(Assembly.Load("System.ComponentModel").Location),
            MetadataReference.CreateFromFile(typeof(RaviaComponent).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(RaviaBridgeServices).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(NavigationController).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(RaviaWebHost).Assembly.Location),
        };

        if (includeWebGpu)
        {
            string webGpuDll = Path.Combine(RepoRoot, "src", "Ravia.WebGpu", "bin", "Debug", "net11.0", "Ravia.WebGpu.dll");
            if (File.Exists(webGpuDll))
            {
                refs.Add(MetadataReference.CreateFromFile(webGpuDll));
            }
            else
            {
                sources = [.. sources, WebGpuApiShimSource];
            }
        }

        if (includeJsAndNet)
        {
            refs.Add(MetadataReference.CreateFromFile(typeof(JSExportAttribute).Assembly.Location));
            refs.Add(MetadataReference.CreateFromFile(typeof(System.Net.WebSockets.ClientWebSocket).Assembly.Location));
            refs.Add(MetadataReference.CreateFromFile(typeof(System.Net.WebSockets.WebSocket).Assembly.Location));
            refs.Add(MetadataReference.CreateFromFile(typeof(JsonDocument).Assembly.Location));
            refs.Add(MetadataReference.CreateFromFile(typeof(System.Buffers.IBufferWriter<>).Assembly.Location));
        }

        SyntaxTree[] trees = sources
            .Select(static s => CSharpSyntaxTree.ParseText(s, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview)))
            .ToArray();

        CSharpCompilation comp = CSharpCompilation.Create(
            assemblyName,
            trees,
            refs,
            new CSharpCompilationOptions(OutputKind.ConsoleApplication, nullableContextOptions: NullableContextOptions.Enable));

        using var peStream = new MemoryStream();
        var emit = comp.Emit(peStream);
        if (!emit.Success)
        {
            string diagText = string.Join("\n", emit.Diagnostics.Where(static d => d.Severity == DiagnosticSeverity.Error).Select(static d => d.ToString()));
            Assert.Fail($"Roslyn compilation failed for {assemblyName}:\n{diagText}");
        }

        return peStream.ToArray();
    }

    private sealed class CapturingBuildEngine : IBuildEngine
    {
        public List<BuildErrorEventArgs> Errors { get; } = new();
        public List<BuildWarningEventArgs> Warnings { get; } = new();
        public bool ContinueOnError => false;
        public int LineNumberOfTaskNode => 0;
        public int ColumnNumberOfTaskNode => 0;
        public string ProjectFileOfTaskNode => string.Empty;
        public bool BuildProjectFile(string projectFileName, string[] targetNames, IDictionary globalProperties, IDictionary targetOutputs) => true;
        public void LogCustomEvent(CustomBuildEventArgs e) { }
        public void LogErrorEvent(BuildErrorEventArgs e) => Errors.Add(e);
        public void LogMessageEvent(BuildMessageEventArgs e) { }
        public void LogWarningEvent(BuildWarningEventArgs e) => Warnings.Add(e);
    }

    private static string LocateRepoRoot()
    {
        string? cur = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(cur))
        {
            if (Directory.Exists(Path.Combine(cur, "src", "Ravia.App")) &&
                Directory.Exists(Path.Combine(cur, "templates", "Ravia.Templates")))
            {
                return cur;
            }

            cur = Directory.GetParent(cur)?.FullName;
        }

        throw new DirectoryNotFoundException("Could not locate RaviaUi repository root.");
    }

    private const string WebGpuApiShimSource = """
        namespace Ravia.WebGpu
        {
            [global::System.Runtime.Versioning.SupportedOSPlatform("browser")]
            public sealed class BrowserWebGpuBackend
            {
                public static global::System.Threading.Tasks.Task EnsureModuleLoadedAsync(string moduleUrl = "../_content/Ravia.WebGpu/ravia-webgpu.js") => global::System.Threading.Tasks.Task.CompletedTask;
                public void AttachHost(RaviaWebGpuHost host) { }
                public void RequestDemandFrame() { }
            }
            public sealed class WebGpuInstanceEmitter
            {
                public global::System.ReadOnlySpan<int> DrawBatches => default;
                public global::System.ReadOnlySpan<int> Instances => default;
            }
            public sealed class RaviaWebGpuHost : global::System.IDisposable
            {
                public RaviaWebGpuHost(BrowserWebGpuBackend backend, global::Ravia.Bridge.IRaviaBridge? bridge = null, global::System.IServiceProvider? services = null) { }
                public global::Ravia.ComponentHost Components { get; } = new();
                public global::Ravia.FrameArena Arena { get; } = new();
                public WebGpuInstanceEmitter Emitter { get; } = new();
                public int LayoutPassCount => 0;
                public bool NeedsFrame => false;
                public void SetWakeupCallback(global::System.Action? wakeup) { }
                public void SetThemePalette(in global::Ravia.ThemePalette palette) { }
                public global::System.Threading.Tasks.ValueTask<bool> InitializeAsync(string canvasElementId, float width, float height, float dpiScale = 1f) => new(true);
                public global::Ravia.ComponentId MountRoot(global::Ravia.RaviaComponent root) => default;
                public bool RenderFrame(float deltaTimeSeconds = 1f / 60f) => false;
                public void Dispose() { }
            }
        }
        """;
}
