using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Ravia.Cli;
using Ravia.Cli.Commands;
using Ravia.Diagnostics;
using Ravia.Host;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tools.Tests;

[Collection("LaneEW3bNonParallel")]
public sealed class LaneEW4bLanQrPairingTests
{
    private sealed class MinimalTestApp : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId self = b.OwnerId;
            Style rootStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
            };
            _ = b.Box(in rootStyle, self.Value, 1u);
        }
    }

    private sealed class InlineTestDispatcher : IDiagnosticsHostDispatcher
    {
        public bool IsLiveClockHost => false;
        public bool IsUiThread => true;
        public bool TryPost(Action callback)
        {
            callback();
            return true;
        }
    }

    // MF-6: App-bootstrap LAN capability gating, one-shot Android .ravia-diagnostics-lan staging,
    // >= 128-bit token enforcement / 256-bit CSPRNG, HTTP 401/403/101 auth, and zero token leak
    // in DiagnosticsServerInfo & RunExecutionPlanReport (--dry-run --json).
    [Fact]
    public async Task Mf6_AppBootstrapLanCapability_OneShotStaging_AuthAndZeroTokenLeak()
    {
        bool previousCap = RaviaDiagnosticsAgent.IsLanCapabilityEnabled;
        try
        {
            using RaviaTestHost<MinimalTestApp> host = RaviaTestHost.Create(
                new MinimalTestApp(),
                new RaviaTestHostOptions { LogicalWidth = 390f, LogicalHeight = 844f, InputModality = InputModality.Touch });
            FrameLoopController controller = host.Controller;
            var dispatcher = new InlineTestDispatcher();

            // 1. When IsLanCapabilityEnabled == false (consumer Release build), refuse non-loopback bind.
            RaviaDiagnosticsAgent.SetLanCapabilityForTests(false);
            Assert.False(RaviaDiagnosticsAgent.IsLanCapabilityEnabled);
            Assert.Throws<InvalidOperationException>(() =>
                RaviaDiagnosticsAgent.AttachLan(controller, dispatcher, new RaviaDiagnosticsHostOptions("Demo", Port: 0), allowLan: false));

            // 2. When enabled, reject short/weak tokens (< 22 chars).
            RaviaDiagnosticsAgent.SetLanCapabilityForTests(true);
            Assert.True(RaviaDiagnosticsAgent.IsLanCapabilityEnabled);
            Assert.Throws<ArgumentException>(() =>
                RaviaDiagnosticsAgent.AttachLan(controller, dispatcher, new RaviaDiagnosticsHostOptions("Demo", Port: 0, AuthToken: "too-short")));

            // 3. One-shot .ravia-diagnostics-lan config read + immediate delete in finally.
            string tempFile = Path.Combine(Path.GetTempPath(), $"ravia-lan-staged-{Guid.NewGuid():N}");
            string stagedToken = RaviaDiagnosticsAgent.GenerateSecureLanToken();
            Assert.True(stagedToken.Length >= 43);
            File.WriteAllText(tempFile, $"port=0\ntoken={stagedToken}\n");
            RaviaDiagnosticsAgent.SetLanConfigProbePathsForTests([tempFile]);

            try
            {
                using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
                    controller,
                    dispatcher,
                    new RaviaDiagnosticsHostOptions("LanDemo"));

                Assert.False(File.Exists(tempFile), ".ravia-diagnostics-lan must be deleted immediately after one-shot read.");
                Assert.True(agent.IsLanEnabled);
                Assert.False(string.IsNullOrWhiteSpace(agent.LanHost));
                int port = agent.BoundPort;
                Assert.True(port > 0);

                // Unauthenticated WebSocket upgrade must return HTTP 401.
                int statusNoAuth = await SendRawWsUpgradeAsync(port, origin: null, bearerToken: null);
                Assert.Equal(401, statusNoAuth);

                // Cross-origin WebSocket upgrade without valid token must return HTTP 403 (CSWSH).
                int statusBadOrigin = await SendRawWsUpgradeAsync(port, origin: "https://evil.example", bearerToken: null);
                Assert.Equal(403, statusBadOrigin);

                // Valid Bearer token connects and DiagnosticsServerInfo omits the token while reporting LanEnabled & LanHost.
                var loopbackEndpoint = new Uri($"ws://127.0.0.1:{port}/");
                await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(
                    new RaviaRemoteDriverOptions { Endpoint = loopbackEndpoint, AuthToken = stagedToken });
                DiagnosticsServerInfo info = await driver.GetServerInfoAsync();
                Assert.True(info.LanEnabled);
                Assert.Equal(agent.LanHost, info.LanHost);
                string serializedInfo = JsonSerializer.Serialize(info, RaviaDiagnosticsJsonContext.Default.DiagnosticsServerInfo);
                Assert.DoesNotContain(stagedToken, serializedInfo, StringComparison.Ordinal);
            }
            finally
            {
                RaviaDiagnosticsAgent.SetLanConfigProbePathsForTests(null);
                if (File.Exists(tempFile))
                {
                    File.Delete(tempFile);
                }
            }

            // 4. --dry-run --json redacts RAVIA_DIAGNOSTICS_TOKEN as "<redacted>".
            string dryDir = Path.Combine(Path.GetTempPath(), $"ravia-e4b-dry-{Guid.NewGuid():N}");
            Directory.CreateDirectory(dryDir);
            try
            {
                string proj = Path.Combine(dryDir, "LanApp.csproj");
                File.WriteAllText(proj, """
                    <Project Sdk="Microsoft.NET.Sdk">
                      <PropertyGroup>
                        <TargetFramework>net11.0</TargetFramework>
                        <OutputType>Exe</OutputType>
                      </PropertyGroup>
                    </Project>
                    """);

                using var stdout = new StringWriter();
                using var stderr = new StringWriter();
                int exit = await RaviaCliApp.RunAsync(
                    ["run", proj, "-t", "macos", "--lan", "--dry-run", "--json"],
                    stdout,
                    stderr,
                    mcpInput: null,
                    mcpOutput: null,
                    runner: new StubCommandRunner(),
                    doctorEnvironment: new FakeMacEnv(),
                    rasterizerFactory: null,
                    runDependencies: new RunCommandDependencies(
                        PortProbe: new FixedPortProbe(5921),
                        LanAddressProvider: new FixedLanProvider("192.168.1.42")));

                Assert.Equal(0, exit);
                string json = stdout.ToString();
                using JsonDocument doc = JsonDocument.Parse(json);
                Assert.True(doc.RootElement.GetProperty("lanEnabled").GetBoolean());
                Assert.Equal("192.168.1.42", doc.RootElement.GetProperty("lanHost").GetString());
                JsonElement envObj = doc.RootElement.GetProperty("commands")[0].GetProperty("environment");
                Assert.Equal("1", envObj.GetProperty("RAVIA_DIAGNOSTICS_LAN").GetString());
                Assert.Equal("<redacted>", envObj.GetProperty("RAVIA_DIAGNOSTICS_TOKEN").GetString());
            }
            finally
            {
                if (Directory.Exists(dryDir))
                {
                    Directory.Delete(dryDir, recursive: true);
                }
            }
        }
        finally
        {
            RaviaDiagnosticsAgent.SetLanCapabilityForTests(previousCap);
        }
    }

    // MF-7: QR V1-6 EC-L encoder (RS syndrome == 0, BCH(15,5) format bits, 3 finders, 2-module quiet zone,
    // IPv4 + bracketed IPv6 ravia-dev:// URIs) + Android run-as stdin staging (zero argv secret),
    // TunnelMode=="lan" (no adb forward), QR refresh from GetServerInfoAsync(), and overlay-preserving i/w hotkeys.
    [Fact]
    public async Task Mf7_QrCodeEncoder_RsSyndromeBch_AndRunWatchLanHotkeys()
    {
        // 1. Reed-Solomon syndrome verification across V1..V6 block sizes.
        byte[] sampleData = Encoding.UTF8.GetBytes("ravia-dev://192.168.1.42:5921/?token=0123456789abcdefghijklmno&v=1");
        foreach (int ecCount in new[] { 7, 10, 15, 18, 20, 26 })
        {
            byte[] ec = QrCodeEncoder.ComputeReedSolomonEc(sampleData, ecCount);
            byte[] fullBlock = [.. sampleData, .. ec];
            byte[] syndromes = QrCodeEncoder.EvaluateReedSolomonSyndromes(fullBlock, ecCount);
            Assert.All(syndromes, s => Assert.Equal((byte)0, s));
        }

        // 2. BCH(15,5) format bits verification for EC-L across all 8 masks (known ISO 18004 Table C.1 values).
        int[] expectedFormatBitsEcL = [0x77C4, 0x72F3, 0x7DAA, 0x789D, 0x662F, 0x6318, 0x6C41, 0x6976];
        for (int mask = 0; mask < 8; mask++)
        {
            Assert.Equal(expectedFormatBitsEcL[mask], QrCodeEncoder.ComputeFormatBitsEcL(mask));
        }

        // 3. IPv4 & bracketed IPv6 ravia-dev:// URI roundtrip + QR V1-6 encode + 3 finders + dark module + 2-module quiet zone.
        string token = RaviaDiagnosticsAgent.GenerateSecureLanToken();
        string ipv4Uri = RaviaLanPairingUri.Format("192.168.1.42", 5921, token);
        string ipv6Uri = RaviaLanPairingUri.Format("fd00::42", 5921, token);
        Assert.Contains("[fd00::42]:5921", ipv6Uri, StringComparison.Ordinal);

        Assert.True(RaviaLanPairingUri.TryParse(ipv4Uri, out string h4, out int p4, out string t4, out int v4, out _));
        Assert.Equal("192.168.1.42", h4);
        Assert.Equal(5921, p4);
        Assert.Equal(token, t4);
        Assert.Equal(1, v4);

        Assert.True(RaviaLanPairingUri.TryParse(ipv6Uri, out string h6, out int p6, out string t6, out int v6, out _));
        Assert.Equal("fd00::42", h6);
        Assert.Equal(5921, p6);
        Assert.Equal(token, t6);
        Assert.Equal(1, v6);

        foreach (string uri in new[] { ipv4Uri, ipv6Uri })
        {
            QrCodeMatrix qr = QrCodeEncoder.Encode(uri);
            Assert.InRange(qr.Version, 1, 6);
            Assert.Equal(17 + (4 * qr.Version), qr.Size);
            // Center of all 3 finder patterns + mandatory dark module at (size - 8, 8).
            Assert.True(qr[3, 3]);
            Assert.True(qr[3, qr.Size - 4]);
            Assert.True(qr[qr.Size - 4, 3]);
            Assert.True(qr[qr.Size - 8, 8]);

            // Plain render with 2-module quiet zone: top row must be entirely spaces (' ').
            string plain = qr.RenderTerminal(useAnsiHighContrast: false, quietZone: 2);
            string[] lines = plain.Split('\n');
            Assert.True(lines.Length > 0);
            Assert.All(lines[0], c => Assert.Equal(' ', c));

            // ANSI high-contrast render wraps lines in black-on-white (\x1b[30;47m ... \x1b[0m).
            string ansi = qr.RenderTerminal(useAnsiHighContrast: true, quietZone: 2);
            Assert.Contains("\x1b[30;47m", ansi, StringComparison.Ordinal);
            Assert.Contains("\x1b[0m", ansi, StringComparison.Ordinal);
        }

        // 4. Android run-as stdin staging (zero argv secret) + TunnelMode=="lan" (no adb forward) + QR refresh from GetServerInfoAsync().
        string tempDir = Path.Combine(Path.GetTempPath(), $"ravia-e4b-andlan-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string proj = Path.Combine(tempDir, "PhoneApp.csproj");
            File.WriteAllText(proj, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0-android</TargetFramework>
                    <OutputType>Exe</OutputType>
                    <ApplicationId>com.acme.phoneapp</ApplicationId>
                  </PropertyGroup>
                </Project>
                """);

            string? capturedStdin = null;
            bool sawAdbForward = false;
            var cmdRunner = new AndroidLanTestRunner(
                onStdin: (file, args, stdin) =>
                {
                    Assert.Equal("adb", file);
                    Assert.Contains("run-as", args);
                    Assert.Contains("com.acme.phoneapp", args);
                    Assert.DoesNotContain(args, a => a.Contains("token=", StringComparison.Ordinal));
                    capturedStdin = stdin;
                    return new ProcessCommandResult(0, string.Empty, string.Empty);
                },
                onCommand: (file, args) =>
                {
                    if (file == "adb" && args.Contains("forward"))
                    {
                        sawAdbForward = true;
                    }

                    if (file == "adb" && args.Contains("devices"))
                    {
                        return new ProcessCommandResult(0, "List of devices attached\nemulator-5554\tdevice model:Pixel_9\n", string.Empty);
                    }

                    return new ProcessCommandResult(0, string.Empty, string.Empty);
                });

            var fakeClient = new FakeRunDiagnosticsClient(
                new DiagnosticsServerInfo("0.4.1", "PhoneApp", "ws://192.168.1.99:5925/", 1, false, false, 390, 844, 2)
                {
                    LanEnabled = true,
                    LanHost = "192.168.1.99",
                });

            Uri? connectedUri = null;
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["run", proj, "-t", "android", "--lan", "--no-tunnel", "--lan-host", "192.168.1.99", "--no-logs", "--non-interactive"],
                stdout,
                stderr,
                mcpInput: null,
                mcpOutput: null,
                runner: cmdRunner,
                doctorEnvironment: new FakeMacEnv(),
                rasterizerFactory: null,
                runDependencies: new RunCommandDependencies(
                    PortProbe: new FixedPortProbe(5921),
                    DiagnosticsClientFactory: (uri, _) =>
                    {
                        connectedUri = uri;
                        return Task.FromResult<IRunDiagnosticsClient>(fakeClient);
                    }));

            Assert.Equal(0, exit);
            Assert.False(sawAdbForward, "TunnelMode=='lan' with --no-tunnel must not invoke adb forward.");
            Assert.NotNull(capturedStdin);
            Assert.Contains("port=5921", capturedStdin!, StringComparison.Ordinal);
            Assert.Contains("token=", capturedStdin!, StringComparison.Ordinal);
            Assert.Equal(new Uri("ws://192.168.1.99:5921/"), connectedUri);
            Assert.Contains("ravia-dev://192.168.1.99:5925/?token=", stdout.ToString(), StringComparison.Ordinal);

            // 5. Interactive [i] hotkey preserves ShowPerfPill (defaultShowPerfPill: true for mobile!) & [w] refreshes unset LAN state.
            var delayedPairingState = new LanPairingState(true, host: null, port: null, token);
            using var keyOut = new StringWriter();
            using var keyErr = new StringWriter();
            await using var coordinator = new RunWatchCoordinator(
                [tempDir],
                new NoOpWatcherFactory(),
                TimeSpan.FromMilliseconds(50),
                _ => Task.FromResult<IRunDiagnosticsClient?>(fakeClient),
                invalidateDiagnosticsClientAsync: null,
                _ => Task.CompletedTask,
                keyOut,
                keyErr,
                tunnelMode: "lan",
                hotReloadEnabled: true,
                lanPairingState: delayedPairingState,
                defaultShowPerfPill: true);

            // Pressing [i] on mobile without SeedOverlayStateForTests must preserve ShowPerfPill == true.
            Assert.False(await coordinator.HandleInteractiveKeyAsync('i', CancellationToken.None));
            Assert.NotNull(fakeClient.LastOverlayOptions);
            Assert.True(fakeClient.LastOverlayOptions!.PickMode);
            Assert.True(fakeClient.LastOverlayOptions.ShowBoxModel);
            Assert.True(fakeClient.LastOverlayOptions.ShowPerfPill);

            // Pressing [o] must also preserve ShowPerfPill == true.
            Assert.False(await coordinator.HandleInteractiveKeyAsync('o', CancellationToken.None));
            Assert.True(fakeClient.LastOverlayOptions!.ShowHud);
            Assert.True(fakeClient.LastOverlayOptions.ShowPerfPill);

            // Pressing [w] when LAN host/port were initially null probes GetServerInfoAsync() and prints the refreshed QR URI.
            Assert.False(await coordinator.HandleInteractiveKeyAsync('w', CancellationToken.None));
            Assert.Contains("ravia-dev://192.168.1.99:5925/?token=", keyOut.ToString(), StringComparison.Ordinal);

            // Overlong --lan-host (> 134 B QR limit) degrades gracefully without throwing.
            string longHost = new string('a', 110) + ".local";
            var longState = new LanPairingState(true, longHost, 5921, token);
            using var longOut = new StringWriter();
            await RunLanQrPairing.WriteQrPairingPanelAsync(longOut, longState, useAnsi: false);
            Assert.Contains("exceeds QR Version 6 EC-L capacity", longOut.ToString(), StringComparison.Ordinal);
            Assert.Contains($"ravia-dev://{longHost}:5921/?token=", longOut.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    // MF-8: Rendering MobileDevMenuOverlay with IsLanEnabled == true across 120 frames allocates 0 B
    // and never clips any control hit region even at compact landscape drawerH == 210!
    [Fact]
    public void Mf8_MobileDevMenuOverlay_LanIndicator_ZeroGc120Frames_AndNoLandscapeClipping()
    {
        using RaviaTestHost<MinimalTestApp> host = RaviaTestHost.Create(
            new MinimalTestApp(),
            new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 226f, InputModality = InputModality.Touch });
        FrameLoopController controller = host.Controller;
        var state = new MobileDevMenuState();
        state.SetLanStatus(true, "192.168.1.42", 5921);
        Assert.True(state.IsLanEnabled);
        Assert.False(state.LanLabelUtf8.IsEmpty);

        var profiler = new DiagnosticsProfilerCollector();
        var overlayOpts = new DiagnosticsOverlayOptions
        {
            ShowDevMenu = true,
            ShowPerfPill = true,
        };

        // Warmup frames (ensures arena/glyph buffers & JIT are settled).
        for (int i = 0; i < 10; i++)
        {
            FrameBuilder b = controller.Arena.BeginFrame(640f, 226f, 2f);
            MobileDevMenuOverlay.AppendOverlay(
                ref b,
                DiagnosticsOverlayIds.SentinelComponentId,
                controller,
                controller.Arena,
                overlayOpts,
                state,
                profiler,
                0,
                ReadOnlySpan<RuntimeErrorRecord?>.Empty,
                0,
                ReadOnlySpan<DiagnosticsHttpRecord?>.Empty);
        }

        // Verify zero landscape clipping at compact height (drawerH == 210 when vpH == 226 -> vpH - 16 == 210).
        ReadOnlySpan<DevMenuHitRegion> regions = state.HitRegions;
        Assert.True(regions.Length >= 9);
        for (int i = 0; i < regions.Length; i++)
        {
            DevMenuHitRegion r = regions[i];
            if (r.Action == DevMenuAction.ToggleDevMenu)
            {
                continue; // Perf Pill lives outside the drawer.
            }

            Assert.True(state.IsInsideDrawer(r.X + 1f, r.Y + 1f), $"Hit region {r.Action} top-left clipped outside drawer.");
            Assert.True(state.IsInsideDrawer(r.X + r.Width - 1f, r.Y + r.Height - 1f), $"Hit region {r.Action} bottom-right clipped outside drawer.");
        }

        // Measure managed GC heap allocation across 120 consecutive frames -> must be strictly 0 B!
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 0; frame < 120; frame++)
        {
            FrameBuilder b = controller.Arena.BeginFrame(640f, 226f, 2f);
            MobileDevMenuOverlay.AppendOverlay(
                ref b,
                DiagnosticsOverlayIds.SentinelComponentId,
                controller,
                controller.Arena,
                overlayOpts,
                state,
                profiler,
                0,
                ReadOnlySpan<RuntimeErrorRecord?>.Empty,
                0,
                ReadOnlySpan<DiagnosticsHttpRecord?>.Empty);
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
    }

    private static async Task<int> SendRawWsUpgradeAsync(int port, string? origin, string? bearerToken)
    {
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", port);
        using NetworkStream stream = client.GetStream();

        var sb = new StringBuilder();
        sb.Append("GET / HTTP/1.1\r\n");
        sb.Append($"Host: 127.0.0.1:{port}\r\n");
        sb.Append("Upgrade: websocket\r\n");
        sb.Append("Connection: Upgrade\r\n");
        sb.Append("Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\n");
        sb.Append("Sec-WebSocket-Version: 13\r\n");
        if (!string.IsNullOrEmpty(origin))
        {
            sb.Append($"Origin: {origin}\r\n");
        }

        if (!string.IsNullOrEmpty(bearerToken))
        {
            sb.Append($"Authorization: Bearer {bearerToken}\r\n");
        }

        sb.Append("\r\n");
        byte[] req = Encoding.ASCII.GetBytes(sb.ToString());
        await stream.WriteAsync(req);

        byte[] resp = new byte[256];
        int read = await stream.ReadAsync(resp);
        string statusLine = Encoding.ASCII.GetString(resp, 0, read).Split("\r\n")[0];
        string[] parts = statusLine.Split(' ');
        return int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
    }

    private sealed class StubCommandRunner : IProcessCommandRunner
    {
        public Task<ProcessCommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken ct = default) =>
            Task.FromResult(new ProcessCommandResult(0, string.Empty, string.Empty));
    }

    private sealed class AndroidLanTestRunner(
        Func<string, IReadOnlyList<string>, string, ProcessCommandResult> onStdin,
        Func<string, IReadOnlyList<string>, ProcessCommandResult> onCommand)
        : IProcessCommandRunner, IStdinProcessCommandRunner
    {
        public Task<ProcessCommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken ct = default) =>
            Task.FromResult(onCommand(fileName, arguments));

        public Task<ProcessCommandResult> RunWithStdinAsync(string fileName, IReadOnlyList<string> arguments, string stdinContent, CancellationToken ct = default) =>
            Task.FromResult(onStdin(fileName, arguments, stdinContent));
    }

    private sealed class FakeRunDiagnosticsClient(DiagnosticsServerInfo serverInfo) : IRunDiagnosticsClient
    {
        public DiagnosticsOverlayOptions? LastOverlayOptions { get; private set; }

        public Task<DiagnosticsServerInfo> GetServerInfoAsync(CancellationToken ct = default) => Task.FromResult(serverInfo);

        public Task<FrameMetricsSnapshot> GetFrameMetricsAsync(CancellationToken ct = default) =>
            Task.FromResult(new FrameMetricsSnapshot(1, 0, 0, 1UL, 1U, 1U, 1U, 64U, 1, false, false, 0L));

        public Task<RpcHotReloadTriggerResult> TriggerHotReloadAsync(CancellationToken ct = default) =>
            Task.FromResult(new RpcHotReloadTriggerResult(1, 1, 0));

        public Task<RpcApplySourceStylePatchResult> ApplySourceStylePatchAsync(
            string filePath,
            int line,
            string newClasses,
            string? baselineClasses = null,
            CancellationToken ct = default) =>
            Task.FromResult(new RpcApplySourceStylePatchResult(1, false));

        public Task SetThemeAsync(RaviaThemeMode mode, CancellationToken ct = default) => Task.CompletedTask;

        public Task SetOverlayOptionsAsync(DiagnosticsOverlayOptions options, CancellationToken ct = default)
        {
            LastOverlayOptions = options;
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FixedPortProbe(int port) : ILoopbackPortProbe
    {
        public bool IsPortAvailable(int p) => true;
        public int? FindAvailablePort(int startPort = 5921, int endPort = 5930) => port;
    }

    private sealed class FixedLanProvider(string host) : ILanAddressProvider
    {
        public string? GetHostLanAddress() => host;
    }

    private sealed class NoOpWatcherFactory : IFileChangeWatcherFactory
    {
        public IFileChangeWatcher Create(string directoryPath) => new NoOpWatcher();

        private sealed class NoOpWatcher : IFileChangeWatcher
        {
            public event Action<string>? FileChanged
            {
                add { }
                remove { }
            }

            public void Dispose() { }
        }
    }

    private sealed class FakeMacEnv : IDoctorEnvironment
    {
        public bool IsMacOS => true;
        public bool IsLinux => false;
        public bool IsWindows => false;
        public string OsDisplayName => "macOS";
        public System.Runtime.InteropServices.Architecture ProcessArchitecture => System.Runtime.InteropServices.Architecture.Arm64;
        public string HomeDirectory => Path.GetTempPath();
        public string? GetEnvironmentVariable(string name) => null;
        public bool FileExists(string path) => File.Exists(path);
        public bool DirectoryExists(string path) => Directory.Exists(path);
        public IReadOnlyList<string> EnumerateDirectories(string path) => Array.Empty<string>();
        public string? TryReadAllText(string path) => File.Exists(path) ? File.ReadAllText(path) : null;
        public string? FindExecutableOnPath(string toolName) => null;
    }
}
