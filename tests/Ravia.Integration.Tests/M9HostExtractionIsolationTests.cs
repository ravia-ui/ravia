using System.Diagnostics;
using Ravia.Host.MacOS;
using Ravia.Host;
using Xunit;

namespace Ravia.Integration.Tests;

[Collection("MacOsHostRegistry")]
[Trait("Group", "macos-host")]
public sealed class M9HostExtractionIsolationTests
{
    private sealed class DummyRoot : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(40f) });
            _ = b.Text(Style.Default, "Dummy"u8);
            b.CloseCol();
        }
    }

    private sealed class RecordingProvider(string platformId, string packageId, int exitCode) : IDesktopHostProvider
    {
        public int InteractiveCallCount { get; private set; }
        public string PlatformId => platformId;
        public string PackageId => packageId;
        public bool UsesNativeGpuContext => false;
        public bool IsGuiSessionAvailable() => false;
        public int RunInteractive(DesktopHostRunContext context)
        {
            _ = context;
            InteractiveCallCount++;
            return exitCode;
        }

        public INativeWindowBackend CreateWindowBackend(WindowOptions options, bool createGpuSurface) =>
            throw new NotSupportedException();

        public IDesktopRendererStartupProbe CreateStartupProbe(INativeWindowBackend backend, WindowOptions options, ViewportMetrics metrics) =>
            throw new NotSupportedException();

        public IRendererFailureReporter GetDefaultFailureReporter(bool isInteractiveSession) =>
            new ConsoleRendererFailureReporter();

        public void WarmupNativeSurface(IRaviaScene? scene, Action<IGpuViewportBackend> warmupSceneViewports) { }
    }

    [Fact]
    public void MF2_StartupSelectionTargetsAotAndConflictFailFast()
    {
        RaviaDesktopHostRegistry.ResetForTesting();
        try
        {
            // 1. Interactive RaviaApp.Run with no registered provider fails fast BEFORE opening a window.
            DesktopHostProviderException missingBuilderEx = Assert.Throws<DesktopHostProviderException>(() =>
                RaviaApp.Run(RaviaAppBuilder.Create().UseRoot<DummyRoot>()));
            Assert.False(string.IsNullOrWhiteSpace(missingBuilderEx.RequestedRid));
            Assert.False(string.IsNullOrWhiteSpace(missingBuilderEx.MissingPackageId));

            DesktopHostProviderException missingSceneEx = Assert.Throws<DesktopHostProviderException>(() =>
                RaviaApp.Run(new WindowOptions("LegacyNoProvider", 320, 200), new ComponentScene<DummyRoot>(new DummyRoot())));
            Assert.Contains(missingSceneEx.MissingPackageId!, missingSceneEx.Message, StringComparison.Ordinal);

            // 2. Explicit UseMacOsHost() / UseDesktopHostProvider() does not mutate global registry.
            RaviaAppConfiguration macExplicitCfg = RaviaAppBuilder.Create()
                .UseMacOsHost()
                .UseRoot<DummyRoot>()
                .BuildConfiguration();
            Assert.Same(
                MacOsDesktopHostProvider.Instance,
                RaviaApp.ResolveDesktopHostProvider(explicitProvider: null, macExplicitCfg));
            Assert.False(RaviaDesktopHostRegistry.TryGetDefaultProvider(out IDesktopHostProvider? stillUnset));
            Assert.Null(stillUnset);

            var explicitFake = new RecordingProvider("explicit", "Ravia.Host.ExplicitFake", exitCode: 42);
            int rcExplicit = RaviaApp.Run(
                RaviaAppBuilder.Create().UseDesktopHostProvider(explicitFake).UseRoot<DummyRoot>());
            Assert.Equal(42, rcExplicit);
            Assert.Equal(1, explicitFake.InteractiveCallCount);
            Assert.False(RaviaDesktopHostRegistry.TryGetDefaultProvider(out IDesktopHostProvider? stillUnsetExplicit));
            Assert.Null(stillUnsetExplicit);

            // 3. Unchanged 1-arg and 2-arg legacy callers dispatch through registered default provider.
            var registeredDefault = new RecordingProvider("default", "Ravia.Host.DefaultFake", exitCode: 7);
            RaviaDesktopHostRegistry.RegisterDefaultProvider(registeredDefault);
            Assert.Equal(7, RaviaApp.Run(RaviaAppBuilder.Create().UseRoot<DummyRoot>()));
            Assert.Equal(7, RaviaApp.Run(new WindowOptions("Legacy2Arg", 320, 200), new ComponentScene<DummyRoot>(new DummyRoot())));
            Assert.Equal(2, registeredDefault.InteractiveCallCount);

            // 4. Registering a distinct second provider throws naming both packages.
            DesktopHostProviderException conflictEx = Assert.Throws<DesktopHostProviderException>(() =>
                MacOsDesktopHostProvider.RegisterDefaultDesktopHost());
            Assert.Contains("Ravia.Host.DefaultFake", conflictEx.Message, StringComparison.Ordinal);
            Assert.Contains("Ravia.Host.MacOS", conflictEx.Message, StringComparison.Ordinal);
        }
        finally
        {
            RaviaDesktopHostRegistry.ResetForTesting();
        }

        // 5. Real self-cleaning temp-project MSBuild (RAVHOST001) + Release NativeAOT [ModuleInitializer] proof.
        string repoRoot = FindRepoRoot();
        string macProj = Path.Combine(repoRoot, "src", "Ravia.Host.MacOS", "Ravia.Host.MacOS.csproj");
        string macTargets = Path.Combine(repoRoot, "src", "Ravia.Host.MacOS", "buildTransitive", "Ravia.Host.MacOS.targets");
        string tempBase = OperatingSystem.IsMacOS() ? (Environment.GetEnvironmentVariable("RAVIA_RUN_TMP") ?? "/private/tmp") : Path.GetTempPath();
        string tempRoot = Path.Combine(tempBase, $"ravia-m9-1d-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(tempRoot);

            // 5a. Dual-provider build conflict -> RAVHOST001 naming both packages.
            string conflictDir = Path.Combine(tempRoot, "ConflictHead");
            Directory.CreateDirectory(conflictDir);
            File.WriteAllText(
                Path.Combine(conflictDir, "ConflictHead.csproj"),
                $$"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <ImplicitUsings>enable</ImplicitUsings>
                    <Nullable>enable</Nullable>
                    <NuGetAudit>false</NuGetAudit>
                    <RaviaNativeMode>ManagedOnly</RaviaNativeMode>
                  </PropertyGroup>
                  <ItemGroup>
                    <ProjectReference Include="{{macProj}}" />
                    <RaviaDesktopHostRegistration Include="Ravia.Host.Windows" />
                  </ItemGroup>
                  <Import Project="{{macTargets}}" />
                </Project>
                """);
            File.WriteAllText(Path.Combine(conflictDir, "Program.cs"), "return 0;\n");

            (int conflictExit, string conflictOutput) = RunProcess(
                "dotnet",
                $"build \"{Path.Combine(conflictDir, "ConflictHead.csproj")}\" -nr:false -p:RaviaNativeMode=ManagedOnly",
                conflictDir);
            Assert.True(conflictExit != 0, $"Expected ConflictHead build to fail with RAVHOST001, but exit was 0:\n{conflictOutput}");
            Assert.True(conflictOutput.Contains("RAVHOST001", StringComparison.Ordinal), $"Missing RAVHOST001 in:\n{conflictOutput}");
            Assert.Contains("Ravia.Host.MacOS", conflictOutput, StringComparison.Ordinal);
            Assert.Contains("Ravia.Host.Windows", conflictOutput, StringComparison.Ordinal);

            // 5b. Double-import idempotency: importing Ravia.Host.MacOS.targets twice must NOT false-fail RAVHOST001.
            string doubleImportDir = Path.Combine(tempRoot, "DoubleImportHead");
            Directory.CreateDirectory(doubleImportDir);
            File.WriteAllText(
                Path.Combine(doubleImportDir, "DoubleImportHead.csproj"),
                $$"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <ImplicitUsings>enable</ImplicitUsings>
                    <Nullable>enable</Nullable>
                    <NuGetAudit>false</NuGetAudit>
                    <RaviaNativeMode>ManagedOnly</RaviaNativeMode>
                  </PropertyGroup>
                  <ItemGroup>
                    <ProjectReference Include="{{macProj}}" />
                  </ItemGroup>
                  <Import Project="{{macTargets}}" />
                  <Import Project="{{macTargets}}" />
                </Project>
                """);
            File.WriteAllText(Path.Combine(doubleImportDir, "Program.cs"), "return 0;\n");

            (int doubleExit, string doubleOutput) = RunProcess(
                "dotnet",
                $"build \"{Path.Combine(doubleImportDir, "DoubleImportHead.csproj")}\" -nr:false -p:RaviaNativeMode=ManagedOnly",
                doubleImportDir);
            Assert.True(doubleExit == 0, $"Double-import of Ravia.Host.MacOS.targets should be idempotent, got exit {doubleExit}:\n{doubleOutput}");
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void MF2_NativeAotModuleInitializerAutoRegistration()
    {
        // Real self-cleaning Release NativeAOT PublishAot=true proof that MSBuild-generated [ModuleInitializer]
        // survives trimming and registers Ravia.Host.MacOS before Main executes.
        string repoRoot = FindRepoRoot();
        string macProj = Path.Combine(repoRoot, "src", "Ravia.Host.MacOS", "Ravia.Host.MacOS.csproj");
        string macTargets = Path.Combine(repoRoot, "src", "Ravia.Host.MacOS", "buildTransitive", "Ravia.Host.MacOS.targets");
        string tempBase = OperatingSystem.IsMacOS() ? (Environment.GetEnvironmentVariable("RAVIA_RUN_TMP") ?? "/private/tmp") : Path.GetTempPath();
        string tempRoot = Path.Combine(tempBase, $"ravia-m9-1d-aot-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(tempRoot);
            string aotDir = Path.Combine(tempRoot, "AotHead");
            Directory.CreateDirectory(aotDir);
            string publishDir = Path.Combine(aotDir, "publish");
            File.WriteAllText(
                Path.Combine(aotDir, "AotHead.csproj"),
                $$"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <ImplicitUsings>enable</ImplicitUsings>
                    <Nullable>enable</Nullable>
                    <PublishAot>true</PublishAot>
                    <DebugSymbols>false</DebugSymbols>
                    <StripSymbols>false</StripSymbols>
                    <InvariantGlobalization>true</InvariantGlobalization>
                    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
                    <NuGetAudit>false</NuGetAudit>
                    <RaviaNativeMode>ManagedOnly</RaviaNativeMode>
                  </PropertyGroup>
                  <ItemGroup>
                    <ProjectReference Include="{{macProj}}" />
                  </ItemGroup>
                  <Import Project="{{macTargets}}" />
                </Project>
                """);
            File.WriteAllText(
                Path.Combine(aotDir, "Program.cs"),
                """
                using Ravia.Host;

                if (!RaviaDesktopHostRegistry.TryGetDefaultProvider(out IDesktopHostProvider? provider))
                {
                    Console.Error.WriteLine("MISSING_PROVIDER");
                    return 2;
                }

                Console.WriteLine($"AOT_PROVIDER={provider.PackageId}");
                return string.Equals(provider.PackageId, "Ravia.Host.MacOS", StringComparison.Ordinal) ? 0 : 3;
                """);

            (int pubExit, string pubOutput) = RunProcess(
                "dotnet",
                $"publish \"{Path.Combine(aotDir, "AotHead.csproj")}\" -c Release -o \"{publishDir}\" -nr:false -p:RaviaNativeMode=ManagedOnly",
                aotDir);
            Assert.True(pubExit == 0, $"NativeAOT publish failed ({pubExit}):\n{pubOutput}");

            string binaryPath = Path.Combine(publishDir, OperatingSystem.IsWindows() ? "AotHead.exe" : "AotHead");
            Assert.True(File.Exists(binaryPath), $"Expected NativeAOT binary at {binaryPath}");

            (int runExit, string runOutput) = RunProcess(binaryPath, string.Empty, publishDir);
            Assert.True(runExit == 0, $"NativeAOT binary failed ({runExit}):\n{runOutput}");
            Assert.Contains("AOT_PROVIDER=Ravia.Host.MacOS", runOutput, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    private static (int ExitCode, string CombinedOutput) RunProcess(string fileName, string arguments, string workingDirectory)
    {
        var psi = new ProcessStartInfo(fileName, arguments)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        using Process proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start '{fileName}'.");
        Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = proc.StandardError.ReadToEndAsync();
        if (!proc.WaitForExit(120_000))
        {
            try
            {
                proc.Kill(entireProcessTree: true);
            }
            catch
            {
            }

            throw new TimeoutException($"Process '{fileName} {arguments}' timed out after 120s.");
        }

        string stdout = stdoutTask.GetAwaiter().GetResult();
        string stderr = stderrTask.GetAwaiter().GetResult();
        return (proc.ExitCode, stdout + "\n" + stderr);
    }

    private static string FindRepoRoot()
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

        throw new InvalidOperationException("Could not locate RaviaUi.slnx ancestor directory.");
    }
}
