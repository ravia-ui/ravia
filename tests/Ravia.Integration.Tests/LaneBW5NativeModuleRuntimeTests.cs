using System.Diagnostics;
using Ravia.Tests.Fixtures;
using Xunit;

namespace Ravia.Integration.Tests;

[Trait("Group", "apps-m3a")]
[Trait("Requires", "M3a")]
public sealed class LaneBW5NativeModuleRuntimeTests
{

    // Must-Fail #8
    [Fact]
    public void M3aNativeModuleSelfCheck_ZeroGcDrawCallBudgetAndAotCompatible()
    {
        BuiltFixture m3a = BuiltFixtures.Get("M3a");
        (int exitCode, string stdout, string stderr) = RunProcess(m3a.AppHostPath, ["--check-native-module"], m3a.Directory);
        Assert.True(exitCode == 0, $"M3a --check-native-module failed (exit {exitCode}):{Environment.NewLine}{stdout}{Environment.NewLine}{stderr}");
        Assert.Contains("native-module-check=ok", stdout, StringComparison.Ordinal);
        Assert.Contains("syncAlloc=0B", stdout, StringComparison.Ordinal);
        Assert.Contains("poolAlloc=0B", stdout, StringComparison.Ordinal);
        Assert.Contains("eventAlloc=0B", stdout, StringComparison.Ordinal);
        Assert.Contains("drawCallsOk=true", stdout, StringComparison.Ordinal);
    }

    private static (int ExitCode, string Stdout, string Stderr) RunProcess(string fileName, string[] args, string workingDir)
    {
        var psi = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        for (int i = 0; i < args.Length; i++)
        {
            psi.ArgumentList.Add(args[i]);
        }

        using Process proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start '{fileName}'.");
        string stdout = proc.StandardOutput.ReadToEnd();
        string stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        return (proc.ExitCode, stdout, stderr);
    }
}
