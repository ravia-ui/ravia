using System.Diagnostics;
using System.Text.RegularExpressions;
using Xunit;

namespace Ravia.Tools.Tests;

/// <summary>Keeps the M16 certification checks connected to the gates that run them.</summary>
public sealed class LaneEM16E9cCloseoutTests
{
    private const string Slug = "m16-global-styling";

    [Fact]
    public void Gates_RunTheM16Checks()
    {
        // A comment or a leftover import would also contain these names, so the active lines are matched.
        Assert.Matches(new Regex(@"^bash ""\$\{SCRIPT_DIR\}/verify-nuget-m16-styles\.sh"" ", RegexOptions.Multiline), Read("tools/verify-nuget-feed.sh"));
        Assert.Matches(new Regex($@"^VALID_SCENARIOS=""[^""]*\b{Slug}\b", RegexOptions.Multiline), Read("tools/verify-web-parity.sh"));

        string scenarios = Read("tools/web-e2e/scenarios/parity-scenarios.mjs");
        Match list = Regex.Match(scenarios, @"^export const PARITY_SCENARIOS = \[(?<items>.*?)^\];", RegexOptions.Multiline | RegexOptions.Singleline);
        Assert.True(list.Success, "The exported scenario list was not found.");
        Assert.Matches(new Regex(@"^\s*M16_GLOBAL_STYLING,\s*$", RegexOptions.Multiline), list.Groups["items"].Value);
        Assert.Matches(new Regex($@"^\s*slug: '{Slug}',", RegexOptions.Multiline), Read("tools/web-e2e/scenarios/m16-global-styling.mjs"));
    }

    [Fact]
    public void WebParityGate_RejectsAnUnknownScenario_BeforeBuilding()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var start = new ProcessStartInfo("bash", "tools/verify-web-parity.sh")
        {
            WorkingDirectory = Root,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        start.Environment["SCENARIO"] = Slug + "-missing";
        using Process process = Process.Start(start)!;
        if (!process.WaitForExit(20_000))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail("An unknown scenario must be rejected before anything is built.");
        }

        Assert.Equal(2, process.ExitCode);
        Assert.Contains("unknown SCENARIO", process.StandardError.ReadToEnd(), StringComparison.Ordinal);
    }

    private static string Root { get; } = FindRoot();

    private static string Read(string relativePath) => File.ReadAllText(Path.Combine(Root, relativePath));

    private static string FindRoot()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new DirectoryNotFoundException("RaviaUi.slnx was not found above the test directory.");
    }
}
