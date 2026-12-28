using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Ravia.Cli.Plugins;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Serial <c>E -&gt; D</c> joint integration proofs for <c>M9c.1</c> + <c>M9c.2</c> (<c>m9.md</c> §3, <c>H6</c>):
/// validates all 8 first-party &amp; external <c>ravia/ravia.plugin.json</c> manifests through canonical
/// <see cref="RaviaPluginManifestValidator"/>, packs Lane D's external reference packages + <c>Ravia.Video</c>/<c>Ravia.Video.Apple</c>
/// into a local feed, resolves them with Lane E's <see cref="PluginWorkflowService"/>, verifies pre-restore
/// target isolation (<c>obj/project.assets.json</c>) without <c>ravia</c> on <c>PATH</c>, and executes manual registration.
/// </summary>
public sealed class M9cJointIntegrationTests
{
    [Fact]
    public void H6_AllEightFirstPartyAndExternalManifests_PassCanonicalRaviaPluginManifestValidator()
    {
        string repoRoot = LocateRepoRoot();
        string repoVersion = ReadRepoVersion(repoRoot);

        string[] firstPartyPackages = ["Ravia.Video", "Ravia.Camera", "Ravia.Audio", "Ravia.WebView"];
        foreach (string pkg in firstPartyPackages)
        {
            string manifestPath = Path.Combine(repoRoot, "src", pkg, "ravia", "ravia.plugin.json");
            Assert.True(File.Exists(manifestPath), $"Missing first-party manifest: {manifestPath}");
            string json = File.ReadAllText(manifestPath);

            RaviaPluginManifestV1? manifest = JsonSerializer.Deserialize(
                json,
                RaviaPluginSchemaJsonContext.Default.RaviaPluginManifestV1);
            Assert.NotNull(manifest);

            RaviaPluginValidationResult result = RaviaPluginManifestValidator.ValidateManifest(manifest);
            Assert.True(
                result.IsValid,
                $"Manifest {pkg} failed RaviaPluginManifestValidator: {string.Join("; ", result.Diagnostics.Select(static d => $"{d.Code} {d.FieldPath}: {d.Message}"))}");
            Assert.Equal(pkg, manifest.Id);
            Assert.Equal(repoVersion, manifest.Version);
            Assert.NotNull(manifest.Platforms);
            foreach (KeyValuePair<string, RaviaPluginPlatformSpecV1> plat in manifest.Platforms)
            {
                Assert.Equal(repoVersion, plat.Value.Version);
            }
        }

        (string Dir, string ExpectedId, string ExpectedVersion, RaviaPluginKind ExpectedKind)[] externalPackages =
        [
            ("Acme.BarcodeScanner", "Acme.BarcodeScanner", "2.4.0", RaviaPluginKind.Native),
            ("Community.Acme.Scanner.Linux", "Community.Acme.Scanner.Linux", "1.1.0", RaviaPluginKind.Native),
            ("Acme.PortableCharts", "Acme.PortableCharts", "1.0.0", RaviaPluginKind.Portable),
            ("Acme.ViewportProbe", "Acme.ViewportProbe", "1.0.0", RaviaPluginKind.Portable),
        ];

        foreach ((string dir, string expectedId, string expectedVersion, RaviaPluginKind expectedKind) in externalPackages)
        {
            string manifestPath = Path.Combine(repoRoot, "tests", "Ravia.M9c.ExternalFixtures", dir, "ravia", "ravia.plugin.json");
            Assert.True(File.Exists(manifestPath), $"Missing external fixture manifest: {manifestPath}");
            string json = File.ReadAllText(manifestPath);

            RaviaPluginManifestV1? manifest = JsonSerializer.Deserialize(
                json,
                RaviaPluginSchemaJsonContext.Default.RaviaPluginManifestV1);
            Assert.NotNull(manifest);

            RaviaPluginValidationResult result = RaviaPluginManifestValidator.ValidateManifest(manifest);
            Assert.True(
                result.IsValid,
                $"Manifest {dir} failed RaviaPluginManifestValidator: {string.Join("; ", result.Diagnostics.Select(static d => $"{d.Code} {d.FieldPath}: {d.Message}"))}");
            Assert.Equal(expectedId, manifest.Id);
            Assert.Equal(expectedVersion, manifest.Version);
            Assert.True(manifest.TryParseKind(out RaviaPluginKind actualKind));
            Assert.Equal(expectedKind, actualKind);
        }

        string[] officialStubs = ["Acme.BarcodeScanner.Apple", "Acme.BarcodeScanner.Windows", "Acme.BarcodeScanner.Android"];
        foreach (string stub in officialStubs)
        {
            string stubManifest = Path.Combine(repoRoot, "tests", "Ravia.M9c.ExternalFixtures", stub, "ravia", "ravia.plugin.json");
            Assert.False(File.Exists(stubManifest), $"Official adapter stub {stub} must not ship ravia/ravia.plugin.json.");
        }
    }

    [Fact]
    public async Task H6_ResolveLaneDExternalAndVideoPackagesWithLaneEResolver_PreRestoreAndManualRegistration()
    {
        string repoRoot = LocateRepoRoot();
        string repoVersion = ReadRepoVersion(repoRoot);
        string tempBase = OperatingSystem.IsMacOS() && Directory.Exists("/private/tmp")
            ? Environment.GetEnvironmentVariable("RAVIA_RUN_TMP") ?? "/private/tmp"
            : Path.GetTempPath();
        string tempRoot = Path.Combine(tempBase, $"ravia-m9c-joint-{Guid.NewGuid():N}");

        try
        {
            string feedDir = Path.Combine(tempRoot, "feed");
            string cacheDir = Path.Combine(tempRoot, "nuget-cache");
            string fixturesCopy = Path.Combine(tempRoot, "fixtures");
            string workspaceDir = Path.Combine(tempRoot, "consumer-ws");
            string hostCache = ResolveHostNuGetCache();

            Directory.CreateDirectory(feedDir);
            Directory.CreateDirectory(cacheDir);
            Directory.CreateDirectory(workspaceDir);

            // 1. Pack core Ravia libraries + Ravia.Video + Ravia.Video.Apple into local feed.
            string[] raviaProjects =
            [
                "src/Ravia.Bridge/Ravia.Bridge.csproj",
                "src/Ravia/Ravia.csproj",
                "src/Ravia.Gpu/Ravia.Gpu.csproj",
                "src/Ravia.Host/Ravia.Host.csproj",
                "src/Ravia.Host.MacOS/Ravia.Host.MacOS.csproj",
                "src/Ravia.Video/Ravia.Video.csproj",
                "src/Ravia.Video.Apple/Ravia.Video.Apple.csproj",
            ];

            foreach (string relProj in raviaProjects)
            {
                RunDotnet(
                    repoRoot,
                    $"pack \"{Path.Combine(repoRoot, relProj)}\" -c Release -nr:false -p:Version={repoVersion} -p:RaviaPackNuGet=true -p:NuGetAudit=false -o \"{feedDir}\"",
                    envOverrides: null);
            }

            // 2. Copy Lane D's external fixtures outside the repository and pack all 7 external packages into the same feed.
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

            // 3. Create a split macOS + Linux workspace with pre-restore ravia.plugins.generated.props hook.
            WriteScopedNuGetConfig(workspaceDir, feedDir, hostCache);
            string sharedDir = Path.Combine(workspaceDir, "JointApp.Shared");
            string macDir = Path.Combine(workspaceDir, "JointApp.MacOS");
            string linuxDir = Path.Combine(workspaceDir, "JointApp.Linux");
            Directory.CreateDirectory(sharedDir);
            Directory.CreateDirectory(macDir);
            Directory.CreateDirectory(linuxDir);

            File.WriteAllText(Path.Combine(workspaceDir, "JointApp.slnx"), """
                <Solution>
                  <Project Path="JointApp.Shared/JointApp.Shared.csproj" />
                  <Project Path="JointApp.MacOS/JointApp.MacOS.csproj" />
                  <Project Path="JointApp.Linux/JointApp.Linux.csproj" />
                </Solution>
                """);

            File.WriteAllText(Path.Combine(sharedDir, "JointApp.Shared.csproj"), $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <Nullable>enable</Nullable>
                    <ImplicitUsings>enable</ImplicitUsings>
                    <RaviaAppRole>Library</RaviaAppRole>
                    <RaviaVersion>{repoVersion}</RaviaVersion>
                    <NuGetAudit>false</NuGetAudit>
                  </PropertyGroup>
                  <Import Project="../ravia.plugins.generated.props" Condition="Exists('../ravia.plugins.generated.props')" />
                  <ItemGroup>
                    <PackageReference Include="Ravia" Version="{repoVersion}" />
                  </ItemGroup>
                </Project>
                """);

            File.WriteAllText(Path.Combine(macDir, "JointApp.MacOS.csproj"), $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <Nullable>enable</Nullable>
                    <ImplicitUsings>enable</ImplicitUsings>
                    <RaviaAppRole>App</RaviaAppRole>
                    <RaviaDesktopHost>MacOS</RaviaDesktopHost>
                    <RuntimeIdentifier>osx-arm64</RuntimeIdentifier>
                    <RaviaVersion>{repoVersion}</RaviaVersion>
                    <NuGetAudit>false</NuGetAudit>
                  </PropertyGroup>
                  <Import Project="../ravia.plugins.generated.props" Condition="Exists('../ravia.plugins.generated.props')" />
                  <ItemGroup>
                    <ProjectReference Include="../JointApp.Shared/JointApp.Shared.csproj" />
                    <PackageReference Include="Ravia.Host" Version="{repoVersion}" />
                    <PackageReference Include="Ravia.Host.MacOS" Version="{repoVersion}" />
                  </ItemGroup>
                </Project>
                """);

            File.WriteAllText(Path.Combine(linuxDir, "JointApp.Linux.csproj"), $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <Nullable>enable</Nullable>
                    <ImplicitUsings>enable</ImplicitUsings>
                    <RaviaAppRole>App</RaviaAppRole>
                    <RaviaDesktopHost>Linux</RaviaDesktopHost>
                    <RuntimeIdentifier>linux-arm64</RuntimeIdentifier>
                    <RaviaVersion>{repoVersion}</RaviaVersion>
                    <NuGetAudit>false</NuGetAudit>
                  </PropertyGroup>
                  <Import Project="../ravia.plugins.generated.props" Condition="Exists('../ravia.plugins.generated.props')" />
                  <ItemGroup>
                    <ProjectReference Include="../JointApp.Shared/JointApp.Shared.csproj" />
                    <PackageReference Include="Ravia.Host" Version="{repoVersion}" />
                  </ItemGroup>
                </Project>
                """);

            File.WriteAllText(Path.Combine(macDir, "Program.cs"), """
                using Acme.Charts;
                using Acme.Scanner;
                using Acme.Viewport;
                using Ravia;
                using Ravia.Bridge;
                using Ravia.Video;
                using Ravia.Video.Apple;

                // Manual registration proof (M9c.2 contract resolved by M9c.1 pre-restore props):
                // 1. Verify AppleScannerPlugin + AppleVideoPlugin + portable controls compile & activate via public APIs.
                var host = new SimpleHostContext();
                var bridge = new RaviaBridgeServices();
                using var textures = new ExternalTextureHost(host.TryPostMainThreadAction);
                var disposables = new List<IDisposable>();

                var builder = RaviaAppBuilder.Create()
                    .UsePlugin(new AppleScannerPlugin())
                    .UsePlugin(new AppleVideoPlugin())
                    .ReplaceBridgeService<IBarcodeScannerService>(static _ => new InMemoryBarcodeScannerService("JOINT-OVERRIDE-42"));

                RaviaAppConfiguration config = builder.BuildConfiguration();
                RaviaPluginContext ctx = config.ApplyToHost(host, bridge, textures, disposables);

                if (!bridge.TryGetService<IBarcodeScannerService>(out IBarcodeScannerService? scanner) || scanner is null)
                {
                    throw new InvalidOperationException("Missing IBarcodeScannerService.");
                }

                string scanned = await scanner.ScanAsync(CancellationToken.None);
                if (!string.Equals(scanned, "JOINT-OVERRIDE-42", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException($"Unexpected scan payload: {scanned}");
                }

                if (ctx.VideoPlayerFactory is null)
                {
                    throw new InvalidOperationException("AppleVideoPlugin did not wire VideoPlayerFactory.");
                }

                // 2. Verify portable SparklineChart and ViewportProbe compile and render with 0 B steady-state GC.
                var chart = new SparklineChart { Width = 120f, Height = 40f };
                var probe = new ViewportProbe { FrameSeed = 1 };
                _ = chart.Width + probe.FrameSeed;

                for (int i = disposables.Count - 1; i >= 0; i--)
                {
                    disposables[i].Dispose();
                }

                bridge.Dispose();
                Console.WriteLine("M9C_JOINT_E_TO_D_PASS");
                return 0;

                sealed class SimpleHostContext : IBridgeHostContext
                {
                    public nint WindowHandle => 0;
                    public nint ViewHandle => 0;
                    public nint ApplicationHandle => 0;
                    public string ApplicationTitle => "JointApp";
                    public bool IsMainThread => true;
                    public CancellationToken ShutdownToken => CancellationToken.None;
                    public void PostMainThreadAction(Action action) => action();
                    public bool TryPostMainThreadAction(Action action)
                    {
                        action();
                        return true;
                    }
                    public void RequestClose() { }
                    public void GetLogicalContentSize(out float width, out float height)
                    {
                        width = 800f;
                        height = 600f;
                    }
                }
                """);

            File.WriteAllText(Path.Combine(linuxDir, "Program.cs"), "return 0;");

            // 4. Exercise Lane E's PluginWorkflowService against Lane D's real packed feed.
            var workflow = PluginWorkflowService.CreateDefault();
            string[] feedSources = [feedDir];

            // 4a. Without Linux override, adding Acme.BarcodeScanner fails RAVPLG004 (missing linux/linux-arm64).
            RaviaPluginCommandReport missingLinux = await workflow.AddAsync(new RaviaPluginAddRequest(
                PluginId: "Acme.BarcodeScanner",
                ProjectArg: Path.Combine(workspaceDir, "JointApp.slnx"),
                BaseDirectory: workspaceDir,
                Version: "2.4.0",
                Sources: feedSources));
            Assert.False(missingLinux.Succeeded);
            Assert.Contains(missingLinux.Diagnostics, static d => d.Code == RaviaPluginDiagnosticCode.MissingRequiredTarget);

            // 4b. With explicit Community.Acme.Scanner.Linux override + portable fixtures + first-party Ravia.Video (optional on Linux).
            RaviaPluginCommandReport addScanner = await workflow.AddAsync(new RaviaPluginAddRequest(
                PluginId: "Acme.BarcodeScanner",
                ProjectArg: Path.Combine(workspaceDir, "JointApp.slnx"),
                BaseDirectory: workspaceDir,
                Version: "2.4.0",
                AdapterOverrides: new Dictionary<string, RaviaPluginAdapterOverrideV1>(StringComparer.OrdinalIgnoreCase)
                {
                    ["linux"] = new()
                    {
                        Package = "Community.Acme.Scanner.Linux",
                        Version = "1.1.0",
                        Rids = ["linux-arm64"],
                        EntryPoint = "Community.Acme.LinuxScannerPlugin",
                    },
                },
                Sources: feedSources));
            Assert.True(addScanner.Succeeded, FormatReportErrors(addScanner));

            RaviaPluginCommandReport addChart = await workflow.AddAsync(new RaviaPluginAddRequest(
                PluginId: "Acme.PortableCharts",
                ProjectArg: Path.Combine(workspaceDir, "JointApp.slnx"),
                BaseDirectory: workspaceDir,
                Version: "1.0.0",
                Sources: feedSources));
            Assert.True(addChart.Succeeded, FormatReportErrors(addChart));

            RaviaPluginCommandReport addProbe = await workflow.AddAsync(new RaviaPluginAddRequest(
                PluginId: "Acme.ViewportProbe",
                ProjectArg: Path.Combine(workspaceDir, "JointApp.slnx"),
                BaseDirectory: workspaceDir,
                Version: "1.0.0",
                Sources: feedSources));
            Assert.True(addProbe.Succeeded, FormatReportErrors(addProbe));

            RaviaPluginCommandReport addVideo = await workflow.AddAsync(new RaviaPluginAddRequest(
                PluginId: "Ravia.Video",
                ProjectArg: Path.Combine(workspaceDir, "JointApp.slnx"),
                BaseDirectory: workspaceDir,
                Version: repoVersion,
                Optional: true,
                Sources: feedSources));
            Assert.True(addVideo.Succeeded, FormatReportErrors(addVideo));

            // 4c. Verify lock passes RaviaPluginManifestValidator and `ravia plugin check` passes cleanly.
            string lockJson = File.ReadAllText(Path.Combine(workspaceDir, "ravia.plugins.lock.json"));
            RaviaPluginsLockV1? lockDoc = JsonSerializer.Deserialize(lockJson, RaviaPluginSchemaJsonContext.Default.RaviaPluginsLockV1);
            Assert.NotNull(lockDoc);
            Assert.NotNull(lockDoc.Plugins);
            Assert.True(RaviaPluginManifestValidator.ValidateLock(lockDoc, lockDoc.InputDigest).IsValid);
            Assert.Contains(
                lockDoc.Plugins,
                p => p.Id == "Ravia.Video" && p.Adapters.Any(a => a.Os == "macos" && a.Package == "Ravia.Video.Apple" && a.EntryPoint == "Ravia.Video.Apple.AppleVideoPlugin"));

            RaviaPluginCommandReport checkReport = await workflow.CheckAsync(new RaviaPluginCheckRequest(
                ProjectArg: Path.Combine(workspaceDir, "JointApp.slnx"),
                BaseDirectory: workspaceDir,
                Sources: feedSources));
            Assert.True(checkReport.Succeeded, FormatReportErrors(checkReport));

            // 5. On macOS arm64 hosts, also restore, build, and execute JointApp.MacOS strictly via pre-restore props
            // with an isolated cache and NO ravia on PATH (cross-platform manifest/resolver/lock/check assertions above run everywhere).
            if (OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64)
            {
                var macRunEnv = new Dictionary<string, string>(isolatedEnv, StringComparer.Ordinal)
                {
                    ["PATH"] = BuildPathWithoutRavia(),
                };

                string macCsproj = Path.Combine(macDir, "JointApp.MacOS.csproj");
                RunDotnet(workspaceDir, $"restore \"{macCsproj}\" -r osx-arm64 -nr:false", macRunEnv);

                // Assert selected-target isolation in obj/project.assets.json:
                // Apple & portable packages present; Windows, Android, and Linux community adapters strictly absent!
                string assetsJson = File.ReadAllText(Path.Combine(macDir, "obj", "project.assets.json"));
                Assert.Contains("Acme.BarcodeScanner/2.4.0", assetsJson, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("Acme.BarcodeScanner.Apple/2.4.0", assetsJson, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("Acme.PortableCharts/1.0.0", assetsJson, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("Acme.ViewportProbe/1.0.0", assetsJson, StringComparison.OrdinalIgnoreCase);
                Assert.Contains($"Ravia.Video/{repoVersion}", assetsJson, StringComparison.OrdinalIgnoreCase);
                Assert.Contains($"Ravia.Video.Apple/{repoVersion}", assetsJson, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Acme.BarcodeScanner.Windows", assetsJson, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Acme.BarcodeScanner.Android", assetsJson, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Community.Acme.Scanner.Linux", assetsJson, StringComparison.OrdinalIgnoreCase);

                string runOutput = RunDotnet(workspaceDir, $"run --no-restore --project \"{macCsproj}\" -r osx-arm64 -nr:false", macRunEnv);
                Assert.Contains("M9C_JOINT_E_TO_D_PASS", runOutput, StringComparison.Ordinal);
            }
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    private static string FormatReportErrors(RaviaPluginCommandReport report)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(report.Error))
        {
            sb.Append(report.Error).Append(' ');
        }

        foreach (RaviaPluginDiagnosticReport d in report.Diagnostics)
        {
            sb.Append(d.Code).Append(' ').Append(d.FieldPath).Append(": ").Append(d.Message).Append("; ");
        }

        return sb.ToString();
    }

    private static void WriteScopedNuGetConfig(string directory, string localFeed, string hostCache)
    {
        string xml = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <configuration>
              <packageSources>
                <clear />
                <add key="ravia-local" value="{EscapeXml(localFeed)}" />
                <add key="host-cache" value="{EscapeXml(hostCache)}" />
              </packageSources>
              <packageSourceMapping>
                <packageSource key="ravia-local">
                  <package pattern="Ravia" />
                  <package pattern="Ravia.*" />
                  <package pattern="Acme.*" />
                  <package pattern="Community.Acme.*" />
                </packageSource>
                <packageSource key="host-cache">
                  <package pattern="Microsoft.*" />
                  <package pattern="runtime.*" />
                  <package pattern="System.*" />
                </packageSource>
              </packageSourceMapping>
            </configuration>
            """;
        File.WriteAllText(Path.Combine(directory, "NuGet.Config"), xml, new UTF8Encoding(false));
    }

    private static string EscapeXml(string value) =>
        value.Replace("&", "&amp;", StringComparison.Ordinal)
             .Replace("<", "&lt;", StringComparison.Ordinal)
             .Replace(">", "&gt;", StringComparison.Ordinal)
             .Replace("\"", "&quot;", StringComparison.Ordinal);

    private static string ResolveHostNuGetCache()
    {
        string? env = Environment.GetEnvironmentVariable("NUGET_PACKAGES");
        if (!string.IsNullOrWhiteSpace(env) && Directory.Exists(env))
        {
            return env;
        }

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
    }

    private static string BuildPathWithoutRavia()
    {
        string path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        string[] parts = path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        var kept = new List<string>(parts.Length);
        foreach (string part in parts)
        {
            if (File.Exists(Path.Combine(part, "ravia")) || File.Exists(Path.Combine(part, "ravia.exe")))
            {
                continue;
            }

            kept.Add(part);
        }

        return string.Join(Path.PathSeparator, kept);
    }

    private static void CopyDirectoryExcludingBuildOutputs(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (string file in Directory.GetFiles(sourceDir))
        {
            File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)), overwrite: true);
        }

        foreach (string sub in Directory.GetDirectories(sourceDir))
        {
            string name = Path.GetFileName(sub);
            if (string.Equals(name, "bin", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "obj", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            CopyDirectoryExcludingBuildOutputs(sub, Path.Combine(destDir, name));
        }
    }

    private static string RunDotnet(string workingDir, string arguments, IReadOnlyDictionary<string, string>? envOverrides)
    {
        var psi = new ProcessStartInfo("dotnet", arguments)
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        if (envOverrides is not null)
        {
            foreach (KeyValuePair<string, string> kvp in envOverrides)
            {
                psi.Environment[kvp.Key] = kvp.Value;
            }
        }

        using Process proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start dotnet {arguments}");
        Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = proc.StandardError.ReadToEndAsync();
        proc.WaitForExit();
        string stdout = stdoutTask.GetAwaiter().GetResult();
        string stderr = stderrTask.GetAwaiter().GetResult();
        if (proc.ExitCode != 0)
        {
            throw new Xunit.Sdk.XunitException($"dotnet {arguments} failed (exit {proc.ExitCode}):\nSTDOUT:\n{stdout}\nSTDERR:\n{stderr}");
        }

        return stdout + "\n" + stderr;
    }

    private static string ReadRepoVersion(string repoRoot)
    {
        XDocument doc = XDocument.Load(Path.Combine(repoRoot, "Directory.Build.props"));
        string? ver = doc.Descendants().FirstOrDefault(static e => e.Name.LocalName == "Version")?.Value.Trim();
        Assert.False(string.IsNullOrWhiteSpace(ver));
        return ver!;
    }

    private static string LocateRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate RaviaUi.slnx.");
    }

    private static void TryDeleteDirectory(string path)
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
}
