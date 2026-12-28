using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using Ravia.Cli.Plugins;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Hermetic clean-feed E2E proofs for <c>M9c.3</c> (<c>MF1</c>, <c>MF5</c> MSBuild <c>RAVPLG006</c>,
/// <c>MF6</c> permission cleanup + user-authored preservation + CPM): packs freshly built <c>Ravia.App</c>
/// (+ <c>Ravia.App.Tasks.dll</c>), core <c>Ravia.*</c> packages, and Lane D's external <c>Acme.*</c>
/// fixtures into an isolated local feed; installs via <see cref="PluginWorkflowService"/>; deletes
/// <c>obj/</c> and <c>bin/</c>; restores &amp; publishes Release NativeAOT (<c>PublishAot=true</c>)
/// without <c>ravia</c> on <c>PATH</c>; and verifies generated static registration, app overrides,
/// <c>0 B</c> steady-state GC, <c>0</c> foreign adapters, <c>RAVPLG006</c> failure, and clean uninstall.
/// </summary>
public sealed class LaneEM9c3CleanConsumerAndRegistrationTests
{
    [Fact]
    public async Task MF1_MF5_MF6_CleanFeedConsumer_GeneratedCngRegistration_NativeAotZeroGc_Ravplg006_AndCleanUninstall()
    {
        // L2: This hermetic clean-consumer proof packs and publishes an osx-arm64 NativeAOT binary;
        // guard on macOS Arm64 just like M9cJointIntegrationTests so Linux/Windows/x64 hosts stay green.
        if (!OperatingSystem.IsMacOS() || RuntimeInformation.ProcessArchitecture != Architecture.Arm64)
        {
            return;
        }

        string repoRoot = LocateRepoRoot();
        string repoVersion = ReadRepoVersion(repoRoot);
        string tempRoot = CreateTempDir("ravia-m9c3-e2e");

        try
        {
            string feedDir = Path.Combine(tempRoot, "feed");
            string cacheDir = Path.Combine(tempRoot, "nuget-cache");
            string fixturesCopy = Path.Combine(tempRoot, "fixtures");
            string workspaceDir = Path.Combine(tempRoot, "clean-consumer");
            string cpmWorkspaceDir = Path.Combine(tempRoot, "cpm-consumer");
            string hostCache = ResolveHostNuGetCache();

            Directory.CreateDirectory(feedDir);
            Directory.CreateDirectory(cacheDir);
            Directory.CreateDirectory(workspaceDir);
            Directory.CreateDirectory(cpmWorkspaceDir);

            // 0. Ensure Release ravia_native dynamic + static libs exist for Ravia.Native.osx-arm64 (idempotent).
            EnsureReleaseDesktopNativeLib(repoRoot);

            // 1. Pack Ravia.App (with freshly built Ravia.App.Tasks.dll) + core Ravia.* packages into local feed.
            string[] raviaProjects =
            [
                "src/Ravia.Bridge/Ravia.Bridge.csproj",
                "src/Ravia/Ravia.csproj",
                "src/Ravia.Navigation/Ravia.Navigation.csproj",
                "src/Ravia.Controls/Ravia.Controls.csproj",
                "src/Ravia.Compiler/Ravia.Compiler.csproj",
                "src/Ravia.Gpu/Ravia.Gpu.csproj",
                "src/Ravia.Host/Ravia.Host.csproj",
                "src/Ravia.Host.MacOS/Ravia.Host.MacOS.csproj",
                "src/Ravia.Native.osx-arm64/Ravia.Native.osx-arm64.csproj",
                "src/Ravia.Testing/Ravia.Testing.csproj",
                "src/Ravia.Diagnostics/Ravia.Diagnostics.csproj",
                "src/Ravia.App/Ravia.App.csproj",
            ];

            foreach (string relProj in raviaProjects)
            {
                RunDotnet(
                    repoRoot,
                    $"pack \"{Path.Combine(repoRoot, relProj)}\" -c Release -nr:false -p:Version={repoVersion} -p:RaviaPackNuGet=true -p:NuGetAudit=false -o \"{feedDir}\"",
                    envOverrides: null);
            }

            // 2. Copy Lane D's external fixtures outside the repository and pack all Acme.* packages into the same feed.
            CopyDirectoryExcludingBuildOutputs(
                Path.Combine(repoRoot, "tests", "Ravia.M9c.ExternalFixtures"),
                fixturesCopy);
            WriteScopedNuGetConfig(fixturesCopy, feedDir, hostCache);

            var isolatedEnv = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["NUGET_PACKAGES"] = cacheDir,
                ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
            };

            string[] externalProjects =
            [
                "Acme.BarcodeScanner/Acme.BarcodeScanner.csproj",
                "Acme.BarcodeScanner.Apple/Acme.BarcodeScanner.Apple.csproj",
                "Acme.BarcodeScanner.Windows/Acme.BarcodeScanner.Windows.csproj",
                "Acme.BarcodeScanner.Android/Acme.BarcodeScanner.Android.csproj",
                "Community.Acme.Scanner.Linux/Community.Acme.Scanner.Linux.csproj",
                "Acme.PortableCharts/Acme.PortableCharts.csproj",
                "Acme.ViewportProbe/Acme.ViewportProbe.csproj",
            ];

            foreach (string relProj in externalProjects)
            {
                RunDotnet(
                    fixturesCopy,
                    $"pack \"{Path.Combine(fixturesCopy, relProj)}\" -c Release -nr:false -p:RaviaPackageVersion={repoVersion} -p:NuGetAudit=false -o \"{feedDir}\"",
                    isolatedEnv);
            }

            // 3. Create a clean outside-framework split workspace (MacOS + Windows heads) consuming Ravia.App from feed.
            WriteScopedNuGetConfig(workspaceDir, feedDir, hostCache);
            string sharedDir = Path.Combine(workspaceDir, "CleanApp.Shared");
            string macDir = Path.Combine(workspaceDir, "CleanApp.MacOS");
            string winDir = Path.Combine(workspaceDir, "CleanApp.Windows");
            Directory.CreateDirectory(sharedDir);
            Directory.CreateDirectory(macDir);
            Directory.CreateDirectory(winDir);

            File.WriteAllText(Path.Combine(workspaceDir, "CleanApp.slnx"), """
                <Solution>
                  <Project Path="CleanApp.Shared/CleanApp.Shared.csproj" />
                  <Project Path="CleanApp.MacOS/CleanApp.MacOS.csproj" />
                  <Project Path="CleanApp.Windows/CleanApp.Windows.csproj" />
                </Solution>
                """);

            File.WriteAllText(Path.Combine(sharedDir, "CleanApp.Shared.csproj"), $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <LangVersion>15.0</LangVersion>
                    <Nullable>enable</Nullable>
                    <ImplicitUsings>enable</ImplicitUsings>
                    <IsAotCompatible>true</IsAotCompatible>
                    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
                    <RaviaAppRole>Library</RaviaAppRole>
                    <RaviaVersion>{repoVersion}</RaviaVersion>
                    <NuGetAudit>false</NuGetAudit>
                  </PropertyGroup>
                  <Import Project="../ravia.plugins.generated.props" Condition="Exists('../ravia.plugins.generated.props')" />
                  <ItemGroup>
                    <PackageReference Include="Ravia" Version="{repoVersion}" />
                    <PackageReference Include="Ravia.Bridge" Version="{repoVersion}" />
                  </ItemGroup>
                </Project>
                """);

            string macCsprojPath = Path.Combine(macDir, "CleanApp.MacOS.csproj");
            File.WriteAllText(macCsprojPath, $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <LangVersion>15.0</LangVersion>
                    <Nullable>enable</Nullable>
                    <ImplicitUsings>enable</ImplicitUsings>
                    <IsAotCompatible>true</IsAotCompatible>
                    <EnableAotAnalyzer>true</EnableAotAnalyzer>
                    <EnableTrimAnalyzer>true</EnableTrimAnalyzer>
                    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
                    <RaviaAppRole>App</RaviaAppRole>
                    <RaviaDesktopHost>MacOS</RaviaDesktopHost>
                    <RuntimeIdentifier>osx-arm64</RuntimeIdentifier>
                    <RaviaVersion>{repoVersion}</RaviaVersion>
                    <NuGetAudit>false</NuGetAudit>
                  </PropertyGroup>
                  <Import Project="../ravia.plugins.generated.props" Condition="Exists('../ravia.plugins.generated.props')" />
                  <ItemGroup>
                    <ProjectReference Include="../CleanApp.Shared/CleanApp.Shared.csproj" />
                    <PackageReference Include="Ravia.App" Version="{repoVersion}" />
                    <RaviaPermission Include="Camera" UsageDescription="Scan inventory barcodes." />
                    <RaviaPermission Include="Notifications" UsageDescription="Notify completed scans." />
                  </ItemGroup>
                </Project>
                """);

            File.WriteAllText(Path.Combine(winDir, "CleanApp.Windows.csproj"), $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <RaviaAppRole>App</RaviaAppRole>
                    <RaviaDesktopHost>Windows</RaviaDesktopHost>
                    <RuntimeIdentifier>win-arm64</RuntimeIdentifier>
                    <RaviaVersion>{repoVersion}</RaviaVersion>
                    <NuGetAudit>false</NuGetAudit>
                  </PropertyGroup>
                  <Import Project="../ravia.plugins.generated.props" Condition="Exists('../ravia.plugins.generated.props')" />
                  <ItemGroup>
                    <ProjectReference Include="../CleanApp.Shared/CleanApp.Shared.csproj" />
                    <PackageReference Include="Ravia.App" Version="{repoVersion}" />
                  </ItemGroup>
                </Project>
                """);

            File.WriteAllText(Path.Combine(macDir, "Program.cs"), """
                using System.Diagnostics.CodeAnalysis;
                using Acme.Charts;
                using Acme.Scanner;
                using Ravia;
                using Ravia.Bridge;
                using Ravia.Host;

                // ZERO manual UsePlugin(new AppleScannerPlugin()) call in app code:
                // CNG-generated RaviaPlugins.g.cs [ModuleInitializer] wires Acme.BarcodeScanner automatically!
                if (!RaviaGeneratedPluginRegistry.HasDefaultRegistrar)
                {
                    Console.Error.WriteLine("FAIL: RaviaGeneratedPluginRegistry.HasDefaultRegistrar was false.");
                    return 10;
                }

                // 1. Default generated registration proves exact single AppleScannerPlugin activation + 0 B GC.
                RaviaAppConfiguration genConfig = RaviaAppBuilder.Create()
                    .UseRoot(static sp => new ProbeRoot(sp.GetService(typeof(IBarcodeScannerService)) as IBarcodeScannerService))
                    .BuildConfiguration();

                if (genConfig.Plugins.Count != 1 ||
                    !string.Equals(genConfig.Plugins[0].GetType().FullName, "Acme.Scanner.AppleScannerPlugin", StringComparison.Ordinal))
                {
                    Console.Error.WriteLine($"FAIL: Expected exactly 1 AppleScannerPlugin, got {genConfig.Plugins.Count}.");
                    return 11;
                }

                var hostCtx = new ConsumerMacHostContext();
                using (var bridge = new RaviaBridgeServices())
                using (var extTex = new ExternalTextureHost())
                {
                    var disposables = new List<IDisposable>();
                    _ = genConfig.ApplyToHost(hostCtx, bridge, extTex, disposables);
                    if (!bridge.TryGetService<IBarcodeScannerService>(out IBarcodeScannerService? svc) ||
                        svc is null ||
                        svc.GetType().FullName != "Acme.Scanner.AppleBarcodeScannerService")
                    {
                        Console.Error.WriteLine($"FAIL: Expected AppleBarcodeScannerService, got {svc?.GetType().FullName ?? "null"}.");
                        return 12;
                    }

                    // MF7: Release NativeAOT (Ravia.Diagnostics.IsSupported == false) must omit plugin diagnostics snapshot (0 B overhead).
                    if (bridge.TryGetService<IRaviaPluginDiagnosticsSnapshot>(out IRaviaPluginDiagnosticsSnapshot? diagSnap) || diagSnap is not null)
                    {
                        Console.Error.WriteLine("FAIL: Expected IRaviaPluginDiagnosticsSnapshot to be omitted in Release NativeAOT.");
                        return 15;
                    }

                    // Verify 0 B steady-state GC over 1,000 frames with Acme.PortableCharts.
                    var chart = new SparklineChart { Values = new float[] { 1f, 3f, 2f, 5f, 4f } };
                    var host = new ComponentHost();
                    host.AttachBridge(bridge);
                    ComponentId rootId = host.MountRoot(chart);
                    using var arena = new FrameArena();
                    InteractionSnapshot emptyInteraction = default;
                    for (int i = 0; i < 16; i++)
                    {
                        FrameBuilder fb = arena.BeginFrame(400f, 120f, 1f, in emptyInteraction, host);
                        host.RenderRoot(ref fb, rootId);
                    }

                    long beforeGc = GC.GetAllocatedBytesForCurrentThread();
                    for (int i = 0; i < 1000; i++)
                    {
                        FrameBuilder fb = arena.BeginFrame(400f, 120f, 1f, in emptyInteraction, host);
                        host.RenderRoot(ref fb, rootId);
                    }

                    long deltaGc = GC.GetAllocatedBytesForCurrentThread() - beforeGc;
                    host.Clear();
                    if (deltaGc != 0)
                    {
                        Console.Error.WriteLine($"FAIL: Expected 0 B steady-state GC, got {deltaGc} B.");
                        return 13;
                    }

                    RaviaApp.DisposePluginsReverse(disposables);
                }

                // 2. App ReplaceBridgeService<T> override wins over generated plugin before eager root mount.
                RaviaAppConfiguration overrideConfig = RaviaAppBuilder.Create()
                    .ReplaceBridgeService<IBarcodeScannerService>(
                        static _ => new InMemoryBarcodeScannerService(fixedResult: "SKU-CNG-OVERRIDE"))
                    .UseRoot(static sp => new ProbeRoot(sp.GetService(typeof(IBarcodeScannerService)) as IBarcodeScannerService))
                    .BuildConfiguration();

                using (var bridge = new RaviaBridgeServices())
                using (var extTex = new ExternalTextureHost())
                {
                    var disposables = new List<IDisposable>();
                    _ = overrideConfig.ApplyToHost(hostCtx, bridge, extTex, disposables);
                    IBarcodeScannerService? svc = bridge.GetService<IBarcodeScannerService>();
                    if (svc is not InMemoryBarcodeScannerService)
                    {
                        Console.Error.WriteLine("FAIL: ReplaceBridgeService override did not win over generated plugin.");
                        return 14;
                    }

                    RaviaApp.DisposePluginsReverse(disposables);
                }

                // 3. Direct RaviaApp.Run headless smoke check proves 0 idle frames, 0 B GC, and auto-registered AppleScannerPlugin in Release NativeAOT.
                var smokeRoot = new ProbeRoot(null);
                int smokeExit = RaviaApp.Run(
                    new WindowOptions
                    {
                        Title = "CleanAppSmoke",
                        LogicalWidth = 320f,
                        LogicalHeight = 200f,
                        SmokeCheckMode = true,
                        RendererMode = RaviaRendererMode.SoftwareOnly,
                    },
                    new ComponentScene<ProbeRoot>(smokeRoot),
                    new ConsumerHeadlessProvider());
                if (smokeExit != 0 ||
                    !string.Equals(smokeRoot.ObservedScannerType, "Acme.Scanner.AppleBarcodeScannerService", StringComparison.Ordinal))
                {
                    Console.Error.WriteLine($"FAIL: Direct RaviaApp.Run smoke check failed (exit={smokeExit}, scanner={smokeRoot.ObservedScannerType ?? "null"}).");
                    return 16;
                }

                Console.WriteLine("M9C3_CLEAN_CONSUMER_PASS");
                return 0;

                sealed class ProbeRoot(IBarcodeScannerService? scanner) : RaviaComponent
                {
                    public IBarcodeScannerService? Scanner { get; } = scanner;
                    public string? ObservedScannerType { get; private set; }

                    public override void Render(scoped ref FrameBuilder b)
                    {
                        if (ObservedScannerType is null && Bridge.TryGetService<IBarcodeScannerService>(out IBarcodeScannerService? resolved))
                        {
                            ObservedScannerType = resolved?.GetType().FullName;
                        }

                        b.Text(Style.Default, Scanner is not null ? "ready"u8 : "none"u8, b.OwnerId.Value, 1u);
                    }
                }

                sealed class ConsumerHeadlessProvider : IDesktopHostProvider
                {
                    public string PlatformId => "clean-headless";
                    public string PackageId => "CleanApp.MacOS";
                    public bool UsesNativeGpuContext => true;
                    public bool IsGuiSessionAvailable() => false;
                    public int RunInteractive(DesktopHostRunContext context) => throw new NotSupportedException();
                    public INativeWindowBackend CreateWindowBackend(WindowOptions options, bool createGpuSurface) => throw new NotSupportedException();
                    public IDesktopRendererStartupProbe CreateStartupProbe(INativeWindowBackend backend, WindowOptions options, ViewportMetrics metrics) => throw new NotSupportedException();
                    public IRendererFailureReporter GetDefaultFailureReporter(bool isInteractiveSession) => new ConsoleRendererFailureReporter();
                    public void WarmupNativeSurface(IRaviaScene? scene, Action<IGpuViewportBackend> warmupSceneViewports) { }
                }

                sealed class ConsumerMacHostContext : IBridgeHostContext, IMacOsWindowContext
                {
                    private readonly HostWindowLifecycleCoordinator _lifecycle = new(windowGeneration: 1);
                    public nint WindowHandle => (nint)0x1000;
                    public nint ViewHandle => (nint)0x2000;
                    public nint ApplicationHandle => (nint)0x3000;
                    public nint NsWindowHandle => WindowHandle;
                    public nint NsViewHandle => ViewHandle;
                    public long WindowGeneration => 1;
                    public IHostWindowLifecycle Lifecycle => _lifecycle;
                    public string ApplicationTitle => "CleanApp";
                    public bool IsMainThread => true;
                    public void PostMainThreadAction(Action action) => action();
                    public void RequestClose() { }
                    public void GetLogicalContentSize(out float width, out float height) { width = 800f; height = 600f; }

                    public bool TryGetHostExtension<TExtension>([MaybeNullWhen(false)] out TExtension extension)
                        where TExtension : class
                    {
                        if (this is TExtension self)
                        {
                            extension = self;
                            return true;
                        }

                        if (_lifecycle is TExtension lc)
                        {
                            extension = lc;
                            return true;
                        }

                        extension = null;
                        return false;
                    }
                }
                """);

            // 4. Resolve & install Acme.BarcodeScanner + Acme.PortableCharts via PluginWorkflowService.
            PluginWorkflowService svc = PluginWorkflowService.CreateDefault();
            RaviaPluginCommandReport addScanner = await svc.AddAsync(new RaviaPluginAddRequest(
                PluginId: "Acme.BarcodeScanner",
                ProjectArg: workspaceDir,
                BaseDirectory: workspaceDir,
                Version: "2.4.0",
                Optional: false,
                ManualRegistration: false,
                Platforms: null,
                AdapterOverrides: null,
                Sources: [feedDir],
                Offline: true,
                DryRun: false));
            Assert.True(addScanner.Succeeded, addScanner.Error ?? string.Join("; ", addScanner.Diagnostics));

            RaviaPluginCommandReport addCharts = await svc.AddAsync(new RaviaPluginAddRequest(
                PluginId: "Acme.PortableCharts",
                ProjectArg: workspaceDir,
                BaseDirectory: workspaceDir,
                Version: "1.0.0",
                Optional: false,
                ManualRegistration: false,
                Platforms: null,
                AdapterOverrides: null,
                Sources: [feedDir],
                Offline: true,
                DryRun: false));
            Assert.True(addCharts.Succeeded, addCharts.Error ?? string.Join("; ", addCharts.Diagnostics));

            string propsText = File.ReadAllText(Path.Combine(workspaceDir, "ravia.plugins.generated.props"));
            Assert.Contains("<RaviaPluginRegistration Include=\"Acme.Scanner.AppleScannerPlugin\"", propsText, StringComparison.Ordinal);
            Assert.Contains("<RaviaRequiredPermission Include=\"Camera\"", propsText, StringComparison.Ordinal);

            // 5. Simulate clean checkout: delete obj/bin, scrub PATH of any ravia CLI, restore & publish Release NativeAOT.
            TryDeleteDir(Path.Combine(macDir, "obj"));
            TryDeleteDir(Path.Combine(macDir, "bin"));
            TryDeleteDir(Path.Combine(sharedDir, "obj"));
            TryDeleteDir(Path.Combine(sharedDir, "bin"));

            var noCliEnv = new Dictionary<string, string>(isolatedEnv, StringComparer.Ordinal)
            {
                ["PATH"] = "/usr/bin:/bin:/usr/local/share/dotnet:/opt/homebrew/bin",
            };

            RunDotnet(workspaceDir, $"restore \"{macCsprojPath}\" -r osx-arm64 -p:Configuration=Release -p:PublishAot=true -nr:false", noCliEnv);

            string assetsJson = File.ReadAllText(Path.Combine(macDir, "obj", "project.assets.json"));
            Assert.Contains("Acme.BarcodeScanner.Apple", assetsJson, StringComparison.Ordinal);
            Assert.DoesNotContain("Acme.BarcodeScanner.Windows", assetsJson, StringComparison.Ordinal);
            Assert.DoesNotContain("Acme.BarcodeScanner.Android", assetsJson, StringComparison.Ordinal);
            Assert.DoesNotContain("Community.Acme.Scanner.Linux", assetsJson, StringComparison.Ordinal);

            // Publish Release NativeAOT (PublishAot=true, 0 warnings, 0 errors) and execute native binary!
            string publishDir = Path.Combine(tempRoot, "publish-aot");
            RunDotnet(
                workspaceDir,
                $"publish \"{macCsprojPath}\" -c Release -r osx-arm64 --no-restore -nr:false -p:PublishAot=true -p:DebugSymbols=false -p:StripSymbols=false -o \"{publishDir}\"",
                noCliEnv);

            string generatedCngPath = Path.Combine(macDir, "obj", "Release", "net11.0", "osx-arm64", "ravia-cng", "RaviaPlugins.g.cs");
            Assert.True(File.Exists(generatedCngPath), $"Expected CNG generated plugin file at {generatedCngPath}");
            string generatedCngCode = File.ReadAllText(generatedCngPath);
            Assert.Contains("new global::Acme.Scanner.AppleScannerPlugin()", generatedCngCode, StringComparison.Ordinal);
            Assert.Contains("SetDefaultRegistrar", generatedCngCode, StringComparison.Ordinal);

            string nativeExe = Path.Combine(publishDir, "CleanApp.MacOS");
            Assert.True(
                File.Exists(nativeExe),
                $"Missing Release NativeAOT executable: {nativeExe}. Contents of {publishDir}: " +
                (Directory.Exists(publishDir) ? string.Join(", ", Directory.EnumerateFileSystemEntries(publishDir).Select(Path.GetFileName)) : "<dir missing>"));
            Assert.False(File.Exists(Path.Combine(publishDir, "CleanApp.MacOS.dll")), "PublishAot=true output must not contain managed CleanApp.MacOS.dll.");
            string aotOutput = RunExecutable(publishDir, nativeExe);
            Assert.Contains("M9C3_CLEAN_CONSUMER_PASS", aotOutput, StringComparison.Ordinal);

            // 6. MF5 negative build check: corrupt entryPoint in props -> build fails BEFORE CoreCompile with canonical RAVPLG006!
            string origProps = File.ReadAllText(Path.Combine(workspaceDir, "ravia.plugins.generated.props"));
            try
            {
                string brokenProps = origProps.Replace(
                    "Acme.Scanner.AppleScannerPlugin",
                    "Acme.Scanner.NonExistentPlugin",
                    StringComparison.Ordinal);
                File.WriteAllText(Path.Combine(workspaceDir, "ravia.plugins.generated.props"), brokenProps);

                (int badExit, string badOut, string badErr) = RunDotnetAllowFailure(
                    workspaceDir,
                    $"build \"{macCsprojPath}\" -c Debug -r osx-arm64 --no-restore -nr:false -p:RaviaSkipPluginDriftCheck=true",
                    noCliEnv);
                Assert.NotEqual(0, badExit);
                string combinedBad = badOut + "\n" + badErr;
                Assert.Contains("RAVPLG006", combinedBad, StringComparison.Ordinal);
                Assert.Contains("NonExistentPlugin", combinedBad, StringComparison.Ordinal);
            }
            finally
            {
                File.WriteAllText(Path.Combine(workspaceDir, "ravia.plugins.generated.props"), origProps);
            }

            // 7. MF6: Remove Acme.BarcodeScanner -> generated Camera permission & RaviaPlugins.g.cs are removed/pruned
            //    while user-authored <RaviaPermission Include="Notifications" /> survives untouched!
            RaviaPluginCommandReport removeScanner = await svc.RemoveAsync(new RaviaPluginRemoveRequest(
                PluginId: "Acme.BarcodeScanner",
                ProjectArg: workspaceDir,
                BaseDirectory: workspaceDir,
                Sources: [feedDir],
                Offline: true,
                DryRun: false));
            Assert.True(removeScanner.Succeeded, removeScanner.Error);

            string propsAfterRemove = File.ReadAllText(Path.Combine(workspaceDir, "ravia.plugins.generated.props"));
            Assert.DoesNotContain("RaviaRequiredPermission Include=\"Camera\"", propsAfterRemove, StringComparison.Ordinal);
            Assert.DoesNotContain("AppleScannerPlugin", propsAfterRemove, StringComparison.Ordinal);

            string csprojAfterRemove = File.ReadAllText(macCsprojPath);
            Assert.Contains("<RaviaPermission Include=\"Notifications\"", csprojAfterRemove, StringComparison.Ordinal);

            // Rebuild proves stale RaviaPlugins.g.cs is pruned cleanly and app compiles without Acme.BarcodeScanner!
            File.WriteAllText(Path.Combine(macDir, "Program.cs"), """
                using Acme.Charts;
                using Ravia;

                if (RaviaGeneratedPluginRegistry.HasDefaultRegistrar)
                {
                    Console.Error.WriteLine("FAIL: Expected stale RaviaPlugins.g.cs to be pruned after plugin removal.");
                    return 20;
                }

                _ = new SparklineChart();
                Console.WriteLine("M9C3_PRUNED_OK");
                return 0;
                """);

            RunDotnet(workspaceDir, $"restore \"{macCsprojPath}\" -r osx-arm64 -nr:false", noCliEnv);
            RunDotnet(workspaceDir, $"build \"{macCsprojPath}\" -c Release -r osx-arm64 --no-restore -nr:false -p:PublishAot=false", noCliEnv);
            Assert.False(File.Exists(generatedCngPath), "Stale RaviaPlugins.g.cs must be pruned when zero auto-registered plugins remain.");

            // 8. MF6 CPM verification: install & remove Acme.BarcodeScanner in a Central Package Management workspace.
            await VerifyCpmInstallAndRemoveAsync(cpmWorkspaceDir, feedDir, hostCache, repoVersion, svc);
        }
        finally
        {
            TryDeleteDir(tempRoot);
        }
    }

    private static async Task VerifyCpmInstallAndRemoveAsync(
        string cpmDir,
        string feedDir,
        string hostCache,
        string repoVersion,
        PluginWorkflowService svc)
    {
        WriteScopedNuGetConfig(cpmDir, feedDir, hostCache);
        File.WriteAllText(Path.Combine(cpmDir, "Directory.Packages.props"), $"""
            <Project>
              <PropertyGroup>
                <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
              </PropertyGroup>
              <ItemGroup>
                <PackageVersion Include="Ravia.App" Version="{repoVersion}" />
              </ItemGroup>
            </Project>
            """);

        string appDir = Path.Combine(cpmDir, "CpmApp");
        Directory.CreateDirectory(appDir);
        File.WriteAllText(Path.Combine(appDir, "CpmApp.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net11.0</TargetFramework>
                <RaviaAppRole>App</RaviaAppRole>
                <RaviaDesktopHost>MacOS</RaviaDesktopHost>
                <RuntimeIdentifier>osx-arm64</RuntimeIdentifier>
                <RaviaVersion>{repoVersion}</RaviaVersion>
                <NuGetAudit>false</NuGetAudit>
              </PropertyGroup>
              <Import Project="../ravia.plugins.generated.props" Condition="Exists('../ravia.plugins.generated.props')" />
              <ItemGroup>
                <PackageReference Include="Ravia.App" />
                <RaviaPermission Include="Notifications" UsageDescription="User permission" />
              </ItemGroup>
            </Project>
            """);

        RaviaPluginCommandReport addRes = await svc.AddAsync(new RaviaPluginAddRequest(
            PluginId: "Acme.BarcodeScanner",
            ProjectArg: cpmDir,
            BaseDirectory: cpmDir,
            Version: "2.4.0",
            Optional: false,
            ManualRegistration: false,
            Platforms: null,
            AdapterOverrides: null,
            Sources: [feedDir],
            Offline: true,
            DryRun: false));
        Assert.True(addRes.Succeeded, addRes.Error ?? string.Join("; ", addRes.Diagnostics));
        Assert.Contains("RaviaPluginRegistration", File.ReadAllText(Path.Combine(cpmDir, "ravia.plugins.generated.props")), StringComparison.Ordinal);
        Assert.Contains("Acme.BarcodeScanner.Apple", File.ReadAllText(Path.Combine(cpmDir, "ravia.plugins.versions.props")), StringComparison.Ordinal);

        RaviaPluginCommandReport remRes = await svc.RemoveAsync(new RaviaPluginRemoveRequest(
            PluginId: "Acme.BarcodeScanner",
            ProjectArg: cpmDir,
            BaseDirectory: cpmDir,
            Sources: [feedDir],
            Offline: true,
            DryRun: false));
        Assert.True(remRes.Succeeded, remRes.Error);
        Assert.DoesNotContain("Camera", File.ReadAllText(Path.Combine(cpmDir, "ravia.plugins.generated.props")), StringComparison.Ordinal);
        Assert.DoesNotContain("Acme.BarcodeScanner", File.ReadAllText(Path.Combine(cpmDir, "ravia.plugins.versions.props")), StringComparison.Ordinal);
        Assert.Contains("Notifications", File.ReadAllText(Path.Combine(appDir, "CpmApp.csproj")), StringComparison.Ordinal);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────────────────────

    private static void EnsureReleaseDesktopNativeLib(string repoRoot)
    {
        string releaseDir = Path.Combine(repoRoot, "native", "target", "release");
        string dylib = Path.Combine(releaseDir, "libravia_native.dylib");
        string staticLib = Path.Combine(releaseDir, "libravia_native.a");
        if (File.Exists(dylib) && File.Exists(staticLib))
        {
            return;
        }

        string script = Path.Combine(repoRoot, "tools", "ravia-cargo-build.sh");
        string manifest = Path.Combine(repoRoot, "native", "Cargo.toml");
        var psi = new ProcessStartInfo("bash", $"\"{script}\" --manifest \"{manifest}\" --package ravia_native --lib-name ravia_native --target-os desktop --profile release --crate-type both")
        {
            WorkingDirectory = repoRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        using Process proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start ravia-cargo-build.sh");
        (string stdout, string stderr) = ReadProcessOutputConcurrently(proc);
        Assert.True(proc.ExitCode == 0, $"ravia-cargo-build.sh failed ({proc.ExitCode}):\nSTDOUT:\n{stdout}\nSTDERR:\n{stderr}");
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

    private static string ReadRepoVersion(string repoRoot)
    {
        XDocument doc = XDocument.Load(Path.Combine(repoRoot, "Directory.Build.props"));
        return doc.Descendants("Version").First().Value.Trim();
    }

    private static string ResolveHostNuGetCache()
    {
        string? fromEnv = Environment.GetEnvironmentVariable("NUGET_PACKAGES");
        if (!string.IsNullOrWhiteSpace(fromEnv) && Directory.Exists(fromEnv))
        {
            return fromEnv;
        }

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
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

    private static void CopyDirectoryExcludingBuildOutputs(string srcDir, string dstDir)
    {
        Directory.CreateDirectory(dstDir);
        foreach (string file in Directory.EnumerateFiles(srcDir))
        {
            File.Copy(file, Path.Combine(dstDir, Path.GetFileName(file)), overwrite: true);
        }

        foreach (string sub in Directory.EnumerateDirectories(srcDir))
        {
            string name = Path.GetFileName(sub);
            if (name is "bin" or "obj" or ".git")
            {
                continue;
            }

            CopyDirectoryExcludingBuildOutputs(sub, Path.Combine(dstDir, name));
        }
    }

    private static void WriteScopedNuGetConfig(string dir, string localFeed, string hostCache)
    {
        File.WriteAllText(Path.Combine(dir, "NuGet.Config"), $"""
            <?xml version="1.0" encoding="utf-8"?>
            <configuration>
              <packageSources>
                <clear />
                <add key="ravia-local" value="{localFeed}" />
                <add key="host-cache" value="{hostCache}" />
              </packageSources>
              <packageSourceMapping>
                <packageSource key="ravia-local">
                  <package pattern="Ravia" />
                  <package pattern="Ravia.*" />
                  <package pattern="Acme.*" />
                  <package pattern="Community.Acme.*" />
                </packageSource>
                <packageSource key="host-cache">
                  <package pattern="*" />
                </packageSource>
              </packageSourceMapping>
            </configuration>
            """);
    }

    private static void RunDotnet(string workingDir, string arguments, Dictionary<string, string>? envOverrides)
    {
        (int code, string stdout, string stderr) = RunDotnetAllowFailure(workingDir, arguments, envOverrides);
        Assert.True(code == 0, $"dotnet {arguments} failed ({code}):\nSTDOUT:\n{stdout}\nSTDERR:\n{stderr}");
    }

    private static (int ExitCode, string Stdout, string Stderr) RunDotnetAllowFailure(
        string workingDir,
        string arguments,
        Dictionary<string, string>? envOverrides)
    {
        var psi = new ProcessStartInfo("dotnet", arguments)
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        if (envOverrides is not null)
        {
            foreach (KeyValuePair<string, string> kvp in envOverrides)
            {
                psi.Environment[kvp.Key] = kvp.Value;
            }
        }

        using Process proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start dotnet.");
        (string stdout, string stderr) = ReadProcessOutputConcurrently(proc);
        return (proc.ExitCode, stdout, stderr);
    }

    private static string RunExecutable(string workingDir, string exePath)
    {
        var psi = new ProcessStartInfo(exePath)
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        using Process proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {exePath}");
        (string stdout, string stderr) = ReadProcessOutputConcurrently(proc);
        Assert.True(proc.ExitCode == 0, $"{exePath} exited {proc.ExitCode}:\nSTDOUT:\n{stdout}\nSTDERR:\n{stderr}");
        return stdout;
    }

    private static (string Stdout, string Stderr) ReadProcessOutputConcurrently(Process proc)
    {
        Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = proc.StandardError.ReadToEndAsync();
        proc.WaitForExit();
        Task.WaitAll(stdoutTask, stderrTask);
        return (stdoutTask.Result, stderrTask.Result);
    }
}
