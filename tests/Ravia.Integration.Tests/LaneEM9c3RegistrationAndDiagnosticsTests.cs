using System.Diagnostics;
using System.Text.Json;
using Ravia.Cli.Plugins;
using Xunit;

namespace Ravia.Integration.Tests;

/// <summary>
/// <c>M9c.3</c> unit &amp; integration proofs (<c>MF2</c>–<c>MF5</c>, <c>MF7</c>, <c>MF8</c>):
/// generated static plugin registration, pure <c>BuildConfiguration()</c>, direct <c>RaviaApp.Run</c>
/// factory preservation, <c>RAVPLG003</c> duplicate/conflict/cycle enforcement, <c>RAVPLG006</c>
/// pure-BCL <c>System.Reflection.Metadata</c> verification, renderer-gated WebHost exposure,
/// runtime diagnostics RPC &amp; MCP <c>get_plugins</c>, and <c>dotnet new raviaplugin --kind</c> archetypes.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
[Trait("Group", "templates")]
public sealed class LaneEM9c3RegistrationAndDiagnosticsTests
{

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
}
