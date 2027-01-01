using System.Net.Sockets;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Ravia.Cli;
using Ravia.Cli.Commands;
using Ravia.Diagnostics;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tools.Tests;

/// <summary>
/// Lane E5a (<c>M12e.1</c>) Must-Fail #3, #4, and #5 tests covering:
/// <c>ravia add web|webgpu</c> (single-project &amp; pre-E5a <c>--split</c>, <c>CoreProjectPath</c> exclusion,
/// <c>#elif RAVIA_BROWSER</c>, portable <c>CorePackageId</c> + <c>WebPackageId</c> sync),
/// <c>ravia run -t web --watch --web-renderer</c> (<c>DOTNET_WATCH_SUPPRESS_LAUNCH_BROWSER=1</c>,
/// watch roots, no-tunnel/Release), and live loopback <see cref="WebDiagnosticsRelayServer"/> with
/// real <see cref="RaviaRemoteDriver"/> RPC + CSWSH origin pinning.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneEW5aCliWebAddAndRunTests
{
    // -----------------------------------------------------------------------
    // Must-Fail #3: ravia add web|webgpu (Single, Pre-E5a Split, RAVIA_BROWSER, WebPackageId)
    // -----------------------------------------------------------------------

    [Fact]
    public async Task LaneEW5a_AddWebAndWebGpu_SingleSplitPreE5a_RaviaBrowserAndWebPackageSync()
    {
        using var tmp = new TempWorkspace();

        // 1. Single-project workspace (repo-gated): ravia add web -> scaffolds NotesApp.Web, idempotent, upgrades to webgpu.
        string slnxPath = tmp.WriteFile(
            "Single/NotesApp.slnx",
            """
            <Solution>
              <Project Path="NotesApp/NotesApp.csproj" />
            </Solution>
            """);
        string mainCsproj = tmp.WriteFile(
            "Single/NotesApp/NotesApp.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFrameworks>net11.0;net11.0-ios;net11.0-android</TargetFrameworks>
                <OutputType>Exe</OutputType>
                <RootNamespace>NotesApp</RootNamespace>
                <ApplicationTitle>NotesApp</ApplicationTitle>
                <RaviaVersion>0.1.0-alpha.4</RaviaVersion>
                <RaviaRepoRoot Condition="'$(RaviaRepoRoot)' == ''">/repo/ravia</RaviaRepoRoot>
              </PropertyGroup>
              <ItemGroup>
                <RaviaAsset Include="Assets/app-icon.svg" />
              </ItemGroup>
              <ItemGroup Condition="'$(RaviaRepoRoot)' == ''">
                <PackageReference Include="Ravia.App" Version="$(RaviaVersion)" />
              </ItemGroup>
            </Project>
            """);
        string mainAppCs = tmp.WriteFile(
            "Single/NotesApp/App.cs",
            """
            using Ravia;
            namespace NotesApp;
            public static class App
            {
                public static void Configure(RaviaAppBuilder builder)
                {
                    builder.UseWindowTitle("NotesApp");
                }
            }
            """);

        // Dry-run must write zero files!
        string webCsprojPath = Path.Combine(tmp.Root, "Single", "NotesApp.Web", "NotesApp.Web.csproj");
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["add", "web", "--project", mainCsproj, "--dry-run", "--json"], stdout, stderr);
            Assert.Equal(0, exit);
            Assert.False(File.Exists(webCsprojPath));
            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            Assert.True(doc.RootElement.GetProperty("dryRun").GetBoolean());
            Assert.True(doc.RootElement.GetProperty("modified").GetBoolean());
        }

        // Real `ravia add web` scaffolds companion project + wwwroot + slnx entry.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["add", "web", "--project", mainCsproj, "--json"], stdout, stderr);
            Assert.Equal(0, exit);
            Assert.True(File.Exists(webCsprojPath));
            string webXml = File.ReadAllText(webCsprojPath);
            Assert.Contains("Microsoft.NET.Sdk.WebAssembly", webXml, StringComparison.Ordinal);
            Assert.Contains("<RaviaWebRenderer>html</RaviaWebRenderer>", webXml, StringComparison.Ordinal);
            Assert.Contains("<RaviaAsset Include=\"../NotesApp/Assets/app-icon.svg\"", webXml, StringComparison.Ordinal);
            Assert.DoesNotContain("Ravia.Web.targets", webXml, StringComparison.Ordinal);
            Assert.Contains("NotesApp.Web/NotesApp.Web.csproj", File.ReadAllText(slnxPath), StringComparison.Ordinal);
            Assert.Contains("<base href=\"/\" />", File.ReadAllText(Path.Combine(tmp.Root, "Single", "NotesApp.Web", "wwwroot", "index.html")), StringComparison.Ordinal);
        }

        // Re-running `ravia add web` is idempotent (modified == false).
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["add", "web", "--project", mainCsproj, "--json"], stdout, stderr);
            Assert.Equal(0, exit);
            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            Assert.False(doc.RootElement.GetProperty("modified").GetBoolean());
        }

        // Upgrade to `ravia add webgpu --renderer both` updates renderer, adds Ravia.WebGpu, injects canvas.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["add", "webgpu", "--renderer", "both", "--project", mainCsproj, "--json"], stdout, stderr);
            Assert.Equal(0, exit);
            string webXml = File.ReadAllText(webCsprojPath);
            Assert.Contains("<RaviaWebRenderer>both</RaviaWebRenderer>", webXml, StringComparison.Ordinal);
            Assert.Contains("Include=\"Ravia.WebGpu\"", webXml, StringComparison.Ordinal);
            Assert.Contains("ravia-webgpu-canvas", File.ReadAllText(Path.Combine(tmp.Root, "Single", "NotesApp.Web", "wwwroot", "index.html")), StringComparison.Ordinal);
        }

        // Adding `camera` from workspace dir (without specifying slnx!) MUST NOT pick NotesApp.Web as CoreProjectPath,
        // MUST emit #elif RAVIA_BROWSER in App.cs, and MUST sync portable Ravia.Camera + Ravia.Camera.Web into NotesApp.Web.csproj!
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["add", "camera", "--project", Path.Combine(tmp.Root, "Single", "NotesApp.Web")], stdout, stderr);
            Assert.Equal(0, exit);

            string appCs = File.ReadAllText(mainAppCs);
            Assert.Contains("#elif RAVIA_BROWSER", appCs, StringComparison.Ordinal);
            Assert.Contains("builder.UseCamera();", appCs, StringComparison.Ordinal);

            string webXml = File.ReadAllText(webCsprojPath);
            Assert.Contains("Include=\"Ravia.Camera\"", webXml, StringComparison.Ordinal);
            Assert.Contains("Include=\"Ravia.Camera.Web\"", webXml, StringComparison.Ordinal);
        }

        // 2. Pre-E5a --split workspace lacking NotesApp.Shared/App.cs: `ravia add web` auto-scaffolds App.cs & wires Ravia.Web into .Shared!
        string splitSharedCsproj = tmp.WriteFile(
            "SplitWs/SplitApp.Shared/SplitApp.Shared.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <RootNamespace>SplitApp</RootNamespace>
                <RaviaAppRole>Library</RaviaAppRole>
                <RaviaVersion>0.1.0-alpha.4</RaviaVersion>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Ravia" Version="$(RaviaVersion)" />
              </ItemGroup>
            </Project>
            """);
        tmp.WriteFile(
            "SplitWs/SplitApp.Desktop/SplitApp.Desktop.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net11.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup>
              <ItemGroup><ProjectReference Include="../SplitApp.Shared/SplitApp.Shared.csproj" /></ItemGroup>
            </Project>
            """);
        tmp.WriteFile(
            "SplitWs/SplitApp.Shared/Previews/AppPreviews.cs",
            "namespace SplitApp; public static class AppBootstrap { public static (object, object, object) CreateShell() => (new(), new(), new()); }");

        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["add", "web", "--project", splitSharedCsproj, "--json"], stdout, stderr);
            Assert.Equal(0, exit);
            string autoAppCs = Path.Combine(tmp.Root, "SplitWs", "SplitApp.Shared", "App.cs");
            Assert.True(File.Exists(autoAppCs));
            Assert.Contains("AppBootstrap.CreateShell()", File.ReadAllText(autoAppCs), StringComparison.Ordinal);
            Assert.Contains("Include=\"Ravia.Web\"", File.ReadAllText(splitSharedCsproj), StringComparison.Ordinal);
            string splitWebCsproj = Path.Combine(tmp.Root, "SplitWs", "SplitApp.Web", "SplitApp.Web.csproj");
            Assert.True(File.Exists(splitWebCsproj));
            Assert.Contains("../SplitApp.Shared/SplitApp.Shared.csproj", File.ReadAllText(splitWebCsproj), StringComparison.Ordinal);
        }
    }

    // -----------------------------------------------------------------------
    // Must-Fail #4: ravia run -t web --watch --web-renderer Discovery & Plan
    // -----------------------------------------------------------------------

    [Fact]
    public async Task LaneEW5a_RunWeb_DiscoveryRendererWatchSuppressAndNoTunnel()
    {
        using var tmp = new TempWorkspace();
        string mainProj = tmp.WriteFile(
            "AppRoot/MyApp/MyApp.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <OutputType>Exe</OutputType>
              </PropertyGroup>
            </Project>
            """);
        string webProj = tmp.WriteFile(
            "AppRoot/MyApp.Web/MyApp.Web.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk.WebAssembly">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <RuntimeIdentifier>browser-wasm</RuntimeIdentifier>
                <RaviaWebRenderer>html</RaviaWebRenderer>
              </PropertyGroup>
              <ItemGroup>
                <Compile Include="../MyApp/**/*.cs" Exclude="../MyApp/bin/**;../MyApp/obj/**" />
              </ItemGroup>
            </Project>
            """);

        var env = new FakeDoctorEnv();
        var runner = new NoopProcessRunner();
        var portProbe = new FixedPortProbe(5921);
        var deps = new RunCommandDependencies(PortProbe: portProbe);

        // Passing MyApp/MyApp.csproj with -t web auto-discovers sibling MyApp.Web.csproj and includes MyApp/ in watchRoots!
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["run", mainProj, "-t", "web", "--watch", "--web-renderer", "webgpu", "--dry-run", "--json"],
                stdout, stderr, null, null, runner, env, null, CancellationToken.None, deps);
            Assert.Equal(0, exit);
            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            JsonElement root = doc.RootElement;
            Assert.Equal("web", root.GetProperty("target").GetString());
            Assert.Equal(Path.GetFullPath(webProj), Path.GetFullPath(root.GetProperty("projectPath").GetString()!));
            Assert.Equal("webgpu", root.GetProperty("webRenderer").GetString());
            Assert.Equal("web-relay", root.GetProperty("tunnelMode").GetString());
            Assert.Equal(5921, root.GetProperty("diagnosticsPort").GetInt32());

            string[] watchRoots = root.GetProperty("watchRoots").EnumerateArray().Select(static e => Path.GetFullPath(e.GetString()!)).ToArray();
            Assert.Contains(Path.GetFullPath(Path.Combine(tmp.Root, "AppRoot", "MyApp")), watchRoots);

            JsonElement cmd0 = root.GetProperty("commands")[0];
            string[] cmdArgs = cmd0.GetProperty("arguments").EnumerateArray().Select(static e => e.GetString()!).ToArray();
            Assert.Contains("watch", cmdArgs);
            Assert.Contains("-p:RaviaWebRenderer=webgpu", cmdArgs);
            Assert.Contains("-p:RaviaLaunchBrowser=false", cmdArgs);

            JsonElement cmdEnv = cmd0.GetProperty("environment");
            Assert.Equal("1", cmdEnv.GetProperty("RAVIA_NO_BROWSER").GetString());
            Assert.Equal("1", cmdEnv.GetProperty("DOTNET_WATCH_SUPPRESS_LAUNCH_BROWSER").GetString());
            Assert.Equal("true", cmdEnv.GetProperty("DOTNET_WATCH_RESTART_ON_RUDE_EDIT").GetString());
        }

        // --web-renderer on non-web target -> exit 2.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["run", mainProj, "-t", "macos", "--web-renderer", "webgpu", "--dry-run"],
                stdout, stderr, null, null, runner, env, null, CancellationToken.None, deps);
            Assert.Equal(2, exit);
            Assert.Contains("--web-renderer", stderr.ToString(), StringComparison.Ordinal);
        }

        // Release disables web-relay automatically.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["run", webProj, "-t", "web", "-c", "Release", "--dry-run", "--json"],
                stdout, stderr, null, null, runner, env, null, CancellationToken.None, deps);
            Assert.Equal(0, exit);
            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            Assert.Equal("none", doc.RootElement.GetProperty("tunnelMode").GetString());
            Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("diagnosticsPort").ValueKind);
        }
    }

    // -----------------------------------------------------------------------
    // Must-Fail #5: Live WebDiagnosticsRelayServer + RaviaRemoteDriver RPC + CSWSH
    // -----------------------------------------------------------------------

    [Fact]
    public async Task LaneEW5a_WebDiagnosticsRelay_RealRemoteDriverRpc_OriginEquivalenceAndReload()
    {
        await using WebDiagnosticsRelayServer relay = WebDiagnosticsRelayServer.Start(port: 0);
        int port = relay.BoundPort;

        // 1. Unknown path -> HTTP 404.
        Assert.Equal(404, await ProbeRawUpgradeStatusAsync(port, "/unknown-path", origin: null));

        // 2. /ravia-web-agent BEFORE origin pin -> HTTP 403.
        Assert.Equal(403, await ProbeRawUpgradeStatusAsync(port, WebDiagnosticsRelayServer.AgentPath, origin: "http://127.0.0.1:5177"));

        // Pin to 127.0.0.1:5177 -> evil origin & wrong port rejected (403); equivalent localhost:5177 allowed!
        relay.PinAllowedBrowserOrigin(new Uri("http://127.0.0.1:5177/"));
        Assert.Equal(403, await ProbeRawUpgradeStatusAsync(port, WebDiagnosticsRelayServer.AgentPath, origin: "https://evil.example"));
        Assert.Equal(403, await ProbeRawUpgradeStatusAsync(port, WebDiagnosticsRelayServer.AgentPath, origin: "http://localhost:9999"));
        Assert.Equal(403, await ProbeRawUpgradeStatusAsync(port, "/", origin: "http://localhost:5177"));
        Assert.True(WebDiagnosticsRelayServer.IsOriginAllowedForPinnedServer("http://localhost:5177", new Uri("http://127.0.0.1:5177/")));
        Assert.True(WebDiagnosticsRelayServer.IsOriginAllowedForPinnedServer("http://[::1]:5177", new Uri("http://127.0.0.1:5177/")));

        // 3. Connect simulated Debug browser agent on /ravia-web-agent with Origin: http://localhost:5177.
        using var agentCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var agentWs = new ClientWebSocket();
        agentWs.Options.SetRequestHeader("Origin", "http://localhost:5177");
        await agentWs.ConnectAsync(new Uri($"ws://127.0.0.1:{port}{WebDiagnosticsRelayServer.AgentPath}"), agentCts.Token);

        bool themeIsDark = true;
        Task agentPump = Task.Run(async () =>
        {
            byte[] buf = new byte[8192];
            while (!agentCts.IsCancellationRequested && agentWs.State == WebSocketState.Open)
            {
                WebSocketReceiveResult r = await agentWs.ReceiveAsync(buf, agentCts.Token);
                if (r.MessageType == WebSocketMessageType.Close) break;
                using JsonDocument req = JsonDocument.Parse(buf.AsMemory(0, r.Count));
                string idRaw = req.RootElement.GetProperty("id").GetRawText();
                string method = req.RootElement.GetProperty("method").GetString()!;
                string replyJson = method switch
                {
                    "diagnostics.getServerInfo" =>
                        $"{{\"jsonrpc\":\"2.0\",\"id\":{idRaw},\"result\":{{\"serverVersion\":\"0.5.0-web\",\"applicationTitle\":\"WebTest\",\"boundEndpoint\":\"ws://127.0.0.1:{port}/\",\"activeClientCount\":1,\"isLiveClockHost\":true,\"canResizeWindow\":false,\"logicalWidth\":1280,\"logicalHeight\":720,\"dpiScale\":2,\"activeOverrideCount\":0,\"lanEnabled\":false}}}}",
                    "driver.getFrameMetrics" =>
                        $"{{\"jsonrpc\":\"2.0\",\"id\":{idRaw},\"result\":{{\"fullRenderCount\":3,\"cachedRedrawCount\":0,\"totalPresentedFrames\":3,\"layoutSolveCount\":3,\"drawCalls\":2,\"instanceCount\":18,\"glyphCount\":0,\"atlasUsedBytes\":0,\"nodeCount\":12,\"isDirty\":false,\"hasActiveAnimations\":false,\"lastFrameAllocatedBytes\":0}}}}",
                    "driver.setTheme" =>
                        HandleAgentSetTheme(idRaw, req.RootElement.GetProperty("params"), ref themeIsDark),
                    "diagnostics.triggerHotReload" =>
                        $"{{\"jsonrpc\":\"2.0\",\"id\":{idRaw},\"result\":{{\"updateCount\":1,\"hotReloadGeneration\":2,\"invalidatedComponentCount\":4}}}}",
                    "diagnostics.setOverlay" =>
                        $"{{\"jsonrpc\":\"2.0\",\"id\":{idRaw},\"error\":{{\"code\":-32002,\"message\":\"Not supported on browser-wasm; use browser DevTools.\"}}}}",
                    _ =>
                        $"{{\"jsonrpc\":\"2.0\",\"id\":{idRaw},\"error\":{{\"code\":-32601,\"message\":\"Unknown\"}}}}",
                };
                byte[] replyBytes = Encoding.UTF8.GetBytes(replyJson);
                await agentWs.SendAsync(replyBytes, WebSocketMessageType.Text, endOfMessage: true, agentCts.Token);
            }
        });

        // 4. Drive real RaviaRemoteDriver through the loopback relay!
        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(
            new RaviaRemoteDriverOptions { Endpoint = relay.BoundEndpoint, ConnectTimeout = TimeSpan.FromSeconds(5) },
            agentCts.Token);

        DiagnosticsServerInfo info = await driver.GetServerInfoAsync(agentCts.Token);
        Assert.Equal("WebTest", info.ApplicationTitle);
        Assert.Equal(1280f, info.LogicalWidth);

        FrameMetricsSnapshot metrics = await driver.GetFrameMetricsAsync(agentCts.Token);
        Assert.Equal(12, metrics.NodeCount);
        Assert.Equal(0L, metrics.LastFrameAllocatedBytes);

        await driver.SetThemeAsync(RaviaThemeMode.Light, agentCts.Token);
        Assert.False(themeIsDark);

        RpcHotReloadTriggerResult hr = await driver.TriggerHotReloadAsync(agentCts.Token);
        Assert.Equal(4, hr.InvalidatedComponentCount);

        await Assert.ThrowsAsync<NotSupportedException>(() =>
            driver.SetOverlayOptionsAsync(new DiagnosticsOverlayOptions { ShowBoxModel = true }, agentCts.Token));

        // 5. Disconnect browser agent -> subsequent RPC fails fast with RaviaAssertionException (-32003 SurfaceUnavailable).
        agentCts.Cancel();
        agentWs.Dispose();
        try { await agentPump; } catch { /* expected cancel */ }

        for (int wait = 0; wait < 20 && relay.IsBrowserAgentConnected; wait++)
        {
            await Task.Delay(25);
        }

        await Assert.ThrowsAsync<RaviaAssertionException>(() => driver.GetFrameMetricsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task LaneEW5a_Round1Regressions_OriginStrictness_ReloadIsolation_BrownfieldSync_AndForwardedAssets()
    {
        // 1. Strict Origin validation rejects UserInfo, non-root path, query, and fragment.
        var pinned = new Uri("http://127.0.0.1:5199/");
        Assert.True(WebDiagnosticsRelayServer.IsOriginAllowedForPinnedServer("http://127.0.0.1:5199", pinned));
        Assert.True(WebDiagnosticsRelayServer.IsOriginAllowedForPinnedServer("http://localhost:5199", pinned));
        Assert.True(WebDiagnosticsRelayServer.IsOriginAllowedForPinnedServer("http://[::1]:5199", pinned));
        Assert.False(WebDiagnosticsRelayServer.IsOriginAllowedForPinnedServer("http://user:pass@127.0.0.1:5199", pinned));
        Assert.False(WebDiagnosticsRelayServer.IsOriginAllowedForPinnedServer("http://127.0.0.1:5199/sub", pinned));
        Assert.False(WebDiagnosticsRelayServer.IsOriginAllowedForPinnedServer("http://127.0.0.1:5199/?x=1", pinned));
        Assert.False(WebDiagnosticsRelayServer.IsOriginAllowedForPinnedServer("http://127.0.0.1:5199/#frag", pinned));

        // 2. Namespace sanitization handles multi-segment digit prefixes cleanly.
        Assert.Equal("my_app._2nd._3rd_part", AddCommand.SanitizeCSharpNamespace("my-app.2nd..3rd!part"));

        // 3. Per-agent reload isolation: Agent 2 replacing Agent 1 fails Agent 1's pending request with -32003
        //    without clobbering Agent 2's live requests!
        await using WebDiagnosticsRelayServer relay = WebDiagnosticsRelayServer.Start(port: 0);
        relay.PinAllowedBrowserOrigin(new Uri("http://127.0.0.1:5199/"));
        int port = relay.BoundPort;

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var agent1 = new ClientWebSocket();
        agent1.Options.SetRequestHeader("Origin", "http://127.0.0.1:5199");
        await agent1.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/ravia-web-agent"), cts.Token);

        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(
            new RaviaRemoteDriverOptions { Endpoint = relay.BoundEndpoint, ConnectTimeout = TimeSpan.FromSeconds(5) },
            cts.Token);

        // Send Request A to Agent 1 and leave Agent 1 intentionally un-answered.
        Task<FrameMetricsSnapshot> reqA = driver.GetFrameMetricsAsync(cts.Token);
        byte[] recvA = new byte[4096];
        WebSocketReceiveResult gotA = await agent1.ReceiveAsync(recvA, cts.Token);
        Assert.True(gotA.Count > 0);

        // Connect Agent 2 (tab reload) which actively answers requests.
        using var agent2 = new ClientWebSocket();
        agent2.Options.SetRequestHeader("Origin", "http://localhost:5199");
        await agent2.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/ravia-web-agent"), cts.Token);

        Task agent2Pump = Task.Run(async () =>
        {
            byte[] buf = new byte[4096];
            while (!cts.IsCancellationRequested && agent2.State == WebSocketState.Open)
            {
                WebSocketReceiveResult r = await agent2.ReceiveAsync(buf, cts.Token);
                if (r.MessageType == WebSocketMessageType.Close) break;
                using JsonDocument req = JsonDocument.Parse(buf.AsMemory(0, r.Count));
                string idRaw = req.RootElement.GetProperty("id").GetRawText();
                string reply = $"{{\"jsonrpc\":\"2.0\",\"id\":{idRaw},\"result\":{{\"fullRenderCount\":7,\"cachedRedrawCount\":0,\"totalPresentedFrames\":7,\"layoutSolveCount\":7,\"drawCalls\":1,\"instanceCount\":4,\"glyphCount\":0,\"atlasUsedBytes\":0,\"nodeCount\":9,\"isDirty\":false,\"hasActiveAnimations\":false,\"lastFrameAllocatedBytes\":0}}}}";
                await agent2.SendAsync(Encoding.UTF8.GetBytes(reply), WebSocketMessageType.Text, endOfMessage: true, cts.Token);
            }
        });

        // Request A bound to displaced Agent 1 MUST fail with -32003 (RaviaAssertionException).
        await Assert.ThrowsAsync<RaviaAssertionException>(() => reqA);

        // Request B routed to Agent 2 MUST succeed cleanly!
        FrameMetricsSnapshot metricsB = await driver.GetFrameMetricsAsync(cts.Token);
        Assert.Equal(9, metricsB.NodeCount);

        cts.Cancel();
        agent2.Dispose();
        try { await agent2Pump; } catch { /* expected cancel */ }

        // 4. Brownfield ravia add web syncs pre-installed features (Ravia.Video + Ravia.Video.Web + Ravia.Lottie)
        //    and forwards wildcard <RaviaAsset>/<RaviaFont> Link prefixes & metadata attributes cleanly!
        using var tmp = new TempWorkspace();
        string csproj = tmp.WriteFile(
            "BrownfieldWs/MyApp/MyApp.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFrameworks>net11.0;net11.0-ios</TargetFrameworks>
                <OutputType>Exe</OutputType>
                <RootNamespace>MyApp</RootNamespace>
                <RaviaVersion>0.1.0-alpha.4</RaviaVersion>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Ravia.App" Version="0.1.0-alpha.4" />
                <PackageReference Include="Ravia.Video" Version="0.1.0-alpha.4" />
                <PackageReference Include="Ravia.RichText" Version="0.1.0-alpha.4" />
                <RaviaAsset Include="Assets/icon*.png" LogicalName="icons/%(Filename)%(Extension)" />
                <RaviaFont Include="Fonts/*.ttf" Family="Inter" Weight="700" Style="Italic" />
              </ItemGroup>
            </Project>
            """);

        // Dry-run reports synced features without writing disk.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["add", "web", "--project", csproj, "--dry-run", "--json"], stdout, stderr);
            Assert.Equal(0, exit);
            string json = stdout.ToString();
            Assert.Contains("Ravia.Video.Web", json, StringComparison.Ordinal);
            Assert.Contains("Ravia.RichText", json, StringComparison.Ordinal);
            Assert.False(File.Exists(Path.Combine(tmp.Root, "BrownfieldWs", "MyApp.Web", "MyApp.Web.csproj")));
        }

        // Actual run scaffolds .Web.csproj with brownfield features + fixed wildcard Link & font attributes.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["add", "web", "--project", csproj], stdout, stderr);
            Assert.Equal(0, exit);
            string webCsproj = Path.Combine(tmp.Root, "BrownfieldWs", "MyApp.Web", "MyApp.Web.csproj");
            string webXml = File.ReadAllText(webCsproj);
            Assert.Contains("Include=\"Ravia.Video\"", webXml, StringComparison.Ordinal);
            Assert.Contains("Include=\"Ravia.Video.Web\"", webXml, StringComparison.Ordinal);
            Assert.Contains("Include=\"Ravia.RichText\"", webXml, StringComparison.Ordinal);
            Assert.Contains("Link=\"Assets/%(RecursiveDir)%(Filename)%(Extension)\"", webXml, StringComparison.Ordinal);
            Assert.Contains("LogicalName=\"icons/%(Filename)%(Extension)\"", webXml, StringComparison.Ordinal);
            Assert.Contains("Link=\"Fonts/%(RecursiveDir)%(Filename)%(Extension)\"", webXml, StringComparison.Ordinal);
            Assert.Contains("Family=\"Inter\" Weight=\"700\" Style=\"Italic\"", webXml, StringComparison.Ordinal);
        }
    }

    private static string HandleAgentSetTheme(string idRaw, JsonElement p, ref bool isDark)
    {
        string mode = p.GetProperty("mode").GetString() ?? "Dark";
        isDark = !string.Equals(mode, "Light", StringComparison.OrdinalIgnoreCase);
        return $"{{\"jsonrpc\":\"2.0\",\"id\":{idRaw},\"result\":{{\"ok\":true}}}}";
    }

    private static async Task<int> ProbeRawUpgradeStatusAsync(int port, string path, string? origin)
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync("127.0.0.1", port);
        using NetworkStream stream = tcp.GetStream();
        string req =
            $"GET {path} HTTP/1.1\r\n" +
            $"Host: 127.0.0.1:{port}\r\n" +
            "Upgrade: websocket\r\n" +
            "Connection: Upgrade\r\n" +
            "Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\n" +
            "Sec-WebSocket-Version: 13\r\n" +
            (origin is not null ? $"Origin: {origin}\r\n" : string.Empty) +
            "\r\n";
        byte[] reqBytes = Encoding.ASCII.GetBytes(req);
        await stream.WriteAsync(reqBytes);
        await stream.FlushAsync();

        byte[] respBuf = new byte[512];
        int read = await stream.ReadAsync(respBuf);
        string line = Encoding.ASCII.GetString(respBuf, 0, read).Split("\r\n")[0];
        string[] parts = line.Split(' ');
        return parts.Length >= 2 && int.TryParse(parts[1], out int code) ? code : 0;
    }

    private sealed class TempWorkspace : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), $"ravia-e5a-ws-{Guid.NewGuid():N}");

        public TempWorkspace() => Directory.CreateDirectory(Root);

        public string WriteFile(string relativePath, string content)
        {
            string full = Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content, new UTF8Encoding(false));
            return full;
        }

        public void Dispose()
        {
            if (Directory.Exists(Root))
            {
                try { Directory.Delete(Root, recursive: true); } catch { }
            }
        }
    }

    private sealed class FakeDoctorEnv : IDoctorEnvironment
    {
        public bool IsMacOS => true;
        public bool IsWindows => false;
        public bool IsLinux => false;
        public string OsDisplayName => "macOS";
        public Architecture ProcessArchitecture => Architecture.Arm64;
        public string HomeDirectory => "/tmp";
        public string? GetEnvironmentVariable(string name) => null;
        public bool DirectoryExists(string path) => Directory.Exists(path);
        public bool FileExists(string path) => File.Exists(path);
        public IReadOnlyList<string> EnumerateDirectories(string path) => Directory.Exists(path) ? Directory.GetDirectories(path) : [];
        public string? TryReadAllText(string path) => File.Exists(path) ? File.ReadAllText(path) : null;
        public string? FindExecutableOnPath(string command) => null;
    }

    private sealed class NoopProcessRunner : IProcessCommandRunner
    {
        public Task<ProcessCommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken ct = default) =>
            Task.FromResult(new ProcessCommandResult(0, string.Empty, string.Empty));
    }

    private sealed class FixedPortProbe(int port) : ILoopbackPortProbe
    {
        public bool IsPortAvailable(int p) => p == port;
        public int? FindAvailablePort(int startPort, int endPort) => port;
    }
}
