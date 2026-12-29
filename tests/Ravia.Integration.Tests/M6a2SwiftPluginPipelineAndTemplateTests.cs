using System.Diagnostics;
using System.Text.Json;
using Xunit;

namespace Ravia.Integration.Tests;

[Collection("M4d1DiagnosticsNonParallel")]
[Trait("Group", "templates")]
public sealed unsafe partial class M6a2SwiftPluginPipelineAndTemplateTests
{

    private static string FindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "AGENTS.md")) && File.Exists(Path.Combine(dir, "Makefile")))
            {
                return dir;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new InvalidOperationException("Could not locate RaviaUi repository root.");
    }

    private static (int ExitCode, string Stdout, string Stderr) RunProcess(string fileName, IReadOnlyList<string> args, string workingDir)
    {
        var psi = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (string arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using Process proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {fileName}");
        string stdout = proc.StandardOutput.ReadToEnd();
        string stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        return (proc.ExitCode, stdout, stderr);
    }

    [Fact]
    public void DotnetNewRaviaPlugin_HermeticCustomHive_BuildsAndTestsWithZeroWarningsAndZeroMauiControls()
    {
        string repoRoot = FindRepoRoot();
        string templateDir = Path.Combine(repoRoot, "templates", "Ravia.Templates", "content", "ravia-plugin");
        Assert.True(Directory.Exists(templateDir));

        string templateJsonPath = Path.Combine(templateDir, ".template.config", "template.json");
        using (JsonDocument doc = JsonDocument.Parse(File.ReadAllText(templateJsonPath)))
        {
            Assert.Equal("raviaplugin", doc.RootElement.GetProperty("shortName").GetString());
            Assert.Equal("RaviaNativePlugin", doc.RootElement.GetProperty("sourceName").GetString());
        }

        string tempBase = OperatingSystem.IsMacOS() && Directory.Exists("/private/tmp")
            ? Environment.GetEnvironmentVariable("RAVIA_RUN_TMP") ?? "/private/tmp"
            : Path.GetTempPath();
        string tempRoot = Path.Combine(tempBase, $"ravia-plugin-tpl-{Guid.NewGuid():N}");
        string hiveDir = Path.Combine(tempRoot, "hive");
        string outDir = Path.Combine(tempRoot, "Acme.Biometrics");
        Directory.CreateDirectory(hiveDir);
        Directory.CreateDirectory(outDir);

        try
        {
            // 1. Install into isolated custom hive (never touches ~/.templateengine).
            (int installExit, string installOut, string installErr) = RunProcess(
                "dotnet",
                ["new", "install", templateDir, "--debug:custom-hive", hiveDir],
                repoRoot);
            Assert.True(installExit == 0, $"dotnet new install failed ({installExit}):\n{installOut}\n{installErr}");

            // 2. Instantiate template with dotted name (Plan §2.4 Example Usage: -n Acme.Biometrics) + --ravia-repo.
            (int createExit, string createOut, string createErr) = RunProcess(
                "dotnet",
                [
                    "new",
                    "raviaplugin",
                    "-n",
                    "Acme.Biometrics",
                    "--package-id",
                    "com.acme.biometrics",
                    "--ravia-repo",
                    repoRoot,
                    "-o",
                    outDir,
                    "--debug:custom-hive",
                    hiveDir,
                ],
                repoRoot);
            Assert.True(createExit == 0, $"dotnet new raviaplugin failed ({createExit}):\n{createOut}\n{createErr}");

            // 3. Verify generated files (dotted project names + dot-stripped identifiers) and zero forbidden references.
            Assert.True(File.Exists(Path.Combine(outDir, "Acme.Biometrics.slnx")));
            Assert.True(File.Exists(Path.Combine(outDir, "Acme.Biometrics.Abstractions", "Acme.Biometrics.Abstractions.csproj")));
            Assert.True(File.Exists(Path.Combine(outDir, "Acme.Biometrics.Abstractions", "IAcmeBiometricsService.cs")));
            Assert.True(File.Exists(Path.Combine(outDir, "Acme.Biometrics.Apple", "Acme.Biometrics.Apple.csproj")));
            Assert.True(Directory.Exists(Path.Combine(outDir, "Acme.Biometrics.Apple", "native", "Sources", "AcmeBiometricsApple")));
            Assert.True(File.Exists(Path.Combine(outDir, "Acme.Biometrics.Apple", "native", "Sources", "AcmeBiometricsApple", "AcmeBiometricsBridge.generated.swift")));
            Assert.True(File.Exists(Path.Combine(outDir, "Acme.Biometrics.Apple", "native", "Sources", "AcmeBiometricsApple", "AcmeBiometricsImpl.swift")));
            Assert.True(File.Exists(Path.Combine(outDir, "Acme.Biometrics.Android", "Acme.Biometrics.Android.csproj")));
            Assert.True(File.Exists(Path.Combine(outDir, "Acme.Biometrics.Android", "native", "src", "main", "kotlin", "dev", "raviaui", "plugin", "AcmeBiometricsFacade.generated.kt")));
            Assert.True(File.Exists(Path.Combine(outDir, "Acme.Biometrics.Android", "native", "src", "main", "kotlin", "dev", "raviaui", "plugin", "DefaultAcmeBiometricsImpl.kt")));
            Assert.True(File.Exists(Path.Combine(outDir, "Acme.Biometrics.Android", "native", "consumer-rules-acme_biometrics.generated.pro")));
            Assert.True(File.Exists(Path.Combine(outDir, "Acme.Biometrics.Tests", "Acme.Biometrics.Tests.csproj")));

            foreach (string file in Directory.EnumerateFiles(outDir, "*.*", SearchOption.AllDirectories))
            {
                string content = File.ReadAllText(file);
                Assert.DoesNotContain("PackageReference Include=\"Microsoft.Maui.Controls", content, StringComparison.Ordinal);
                Assert.DoesNotContain("using Microsoft.Maui.Controls", content, StringComparison.Ordinal);
                Assert.DoesNotContain("androidx.appcompat", content, StringComparison.Ordinal);
                Assert.DoesNotContain("extends AppCompatActivity", content, StringComparison.Ordinal);
                Assert.DoesNotContain(": AppCompatActivity", content, StringComparison.Ordinal);
            }

            // 4. Build & execute generated Abstractions + Tests under TreatWarningsAsErrors=true.
            string testsProj = Path.Combine(outDir, "Acme.Biometrics.Tests", "Acme.Biometrics.Tests.csproj");
            (int testExit, string testOut, string testErr) = RunProcess(
                "dotnet",
                [
                    "test",
                    testsProj,
                    "-p:TreatWarningsAsErrors=true",
                    "-p:RaviaExcludeDesktopNativeLib=true",
                    "-p:NuGetAudit=false",
                    "-p:RestoreIgnoreFailedSources=true",
                    "--verbosity",
                    "minimal",
                ],
                outDir);
            Assert.True(testExit == 0, $"Generated plugin tests failed ({testExit}):\n{testOut}\n{testErr}");
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}
