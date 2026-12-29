using Ravia.Cli;
using Ravia.Cli.Commands;
using Ravia.Diagnostics;
using Ravia.Tests.Fixtures;
using Xunit;

namespace Ravia.Integration.Tests;

[Trait("Group", "apps-m3a")]
[Trait("Requires", "M3a")]
public sealed class LaneEW2PackageMacOsTests
{

    // ── Must-Fail #8: Live macOS Debug-Staged M3a Signed .app Verification (make ci-safe) ────────

    [Fact]
    public async Task PackageMacOsCommand_LiveMacOsM3aBundle_PassesCodesignVerifyAndUnlocksNotifications()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        string repoRoot = FindRepoRoot();
        string m3aCsproj = Path.Combine(repoRoot, "samples", "Ravia.Samples.M3a", "Ravia.Samples.M3a.csproj");
        BuiltFixture m3a = BuiltFixtures.Get("M3a");

        // 1. Unbundled binary MUST return exit 1 (RequiresAppBundle / IsSupported == false)
        ProcessCommandResult unbundledProbe = await MobileDiagnosticsHelper.DefaultRunner.RunAsync(
            m3a.AppHostPath,
            ["--check-bundle"]);
        Assert.Equal(1, unbundledProbe.ExitCode);
        Assert.Contains("bundle-notifications-supported=false", unbundledProbe.StandardOutput, StringComparison.Ordinal);

        string tempOut = CreateTempDir("mf8");
        try
        {
            var stdout = new StringWriter();
            var stderr = new StringWriter();
            int exitCode = await RaviaCliApp.RunAsync(
                [
                    "package", "macos",
                    "--project", m3aCsproj,
                    "--publish-dir", m3a.Directory,
                    "--configuration", m3a.Configuration,
                    "--pkg",
                    "--out", tempOut,
                    "--json",
                ],
                stdout,
                stderr);

            Assert.True(exitCode == 0, $"ravia package macos failed (exit {exitCode}): {stderr}");

            string appPath = Path.Combine(tempOut, "Ravia M3a.app");
            string pkgPath = Path.Combine(tempOut, "Ravia M3a.pkg");
            string bundledExe = Path.Combine(appPath, "Contents", "MacOS", "Ravia.Samples.M3a");
            string bundledIcns = Path.Combine(appPath, "Contents", "Resources", "AppIcon.icns");

            Assert.True(Directory.Exists(appPath));
            Assert.True(File.Exists(pkgPath) && new FileInfo(pkgPath).Length > 0, "Expected live macOS pkgbuild to emit Ravia M3a.pkg.");
            Assert.True(File.Exists(bundledExe));
            Assert.True(File.Exists(bundledIcns));
            Assert.True(IcnsWriter.ValidateStandardMacOsIcns(File.ReadAllBytes(bundledIcns), out string? icnsErr), icnsErr);

            // Real codesign --verify --deep --strict
            ProcessCommandResult verifyRes = await MobileDiagnosticsHelper.DefaultRunner.RunAsync(
                "codesign",
                ["--verify", "--deep", "--strict", "--verbose=2", appPath]);
            Assert.True(verifyRes.ExitCode == 0, verifyRes.StandardError);

            // Real otool -l MUST contain @executable_path/../Frameworks
            ProcessCommandResult otoolRes = await MobileDiagnosticsHelper.DefaultRunner.RunAsync(
                "otool",
                ["-l", bundledExe]);
            Assert.Equal(0, otoolRes.ExitCode);
            Assert.Contains("@executable_path/../Frameworks", otoolRes.StandardOutput, StringComparison.Ordinal);

            // Bundled binary MUST return exit 0 (bundle-notifications-supported=true)!
            ProcessCommandResult bundledProbe = await MobileDiagnosticsHelper.DefaultRunner.RunAsync(
                bundledExe,
                ["--check-bundle"]);
            Assert.Equal(0, bundledProbe.ExitCode);
            Assert.Contains("bundle-notifications-supported=true", bundledProbe.StandardOutput, StringComparison.Ordinal);
        }
        finally
        {
            TryDelete(tempOut);
        }
    }

    private static string CreateTempDir(string suffix)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"ravia-e2-{suffix}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void TryDelete(string dir)
    {
        try
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch (IOException)
        {
            // Ignore cleanup failure in tests.
        }
    }

    private static string FindRepoRoot()
    {
        string? cur = AppContext.BaseDirectory;
        while (cur is not null)
        {
            if (File.Exists(Path.Combine(cur, "RaviaUi.slnx")))
            {
                return cur;
            }

            cur = Directory.GetParent(cur)?.FullName;
        }

        throw new DirectoryNotFoundException("Could not locate RaviaUi.slnx.");
    }
}
