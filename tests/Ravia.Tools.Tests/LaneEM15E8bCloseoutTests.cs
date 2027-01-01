using System.Xml.Linq;
using Xunit;

namespace Ravia.Tools.Tests;

/// <summary>
/// <c>M15f.2 / E8b</c> close-out contract tests verifying <c>0.1.0-alpha.6</c> pre-pack version alignment,
/// negative smoke verification failure (<c>lanes/README.md#m15m19-verification-coverage</c>),
/// Group 8 <c>m15-authoring-canvas</c> parity registration, and clean-feed Section 5b wiring.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneEM15E8bCloseoutTests
{
    private const string ExpectedVersion = "0.1.0-alpha.6";

    // E8b-MF1: Every active version pin (Directory.Build.props, Ravia.App.props, AddCommand, publish-nuget.yml,
    // and all 7 template files) aligns cleanly on 0.1.0-alpha.6 before packing.
    [Fact]
    public void E8b_MF1_VersionContracts_AllBuildCliWorkflowAndTemplatesPinAlpha6()
    {
        string repoRoot = LocateRepoRoot();

        XDocument buildProps = XDocument.Load(Path.Combine(repoRoot, "Directory.Build.props"));
        Assert.Equal(ExpectedVersion, buildProps.Descendants("Version").First().Value.Trim());

        string appProps = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia.App", "buildTransitive", "Ravia.App.props"));
        Assert.Contains($">{ExpectedVersion}<", appProps, StringComparison.Ordinal);

        string addCmd = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia.Cli", "Commands", "AddCommand.cs"));
        Assert.Contains($"DefaultFallbackVersion = \"{ExpectedVersion}\"", addCmd, StringComparison.Ordinal);

        string workflow = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "publish-nuget.yml"));
        Assert.Contains($"(e.g. {ExpectedVersion})", workflow, StringComparison.Ordinal);
        Assert.Contains($"default: \"{ExpectedVersion}\"", workflow, StringComparison.Ordinal);

        string[] templateFiles =
        [
            Path.Combine("templates", "Ravia.Templates", "content", "ravia-app", ".template.config", "template.json"),
            Path.Combine("templates", "Ravia.Templates", "content", "ravia-lib", ".template.config", "template.json"),
            Path.Combine("templates", "Ravia.Templates", "content", "ravia-lib", "RaviaComponentLib", "RaviaComponentLib.csproj"),
            Path.Combine("templates", "Ravia.Templates", "content", "ravia-plugin", ".template.config", "template.json"),
            Path.Combine("templates", "Ravia.Templates", "content", "ravia-plugin", "RaviaNativePlugin.Abstractions", "RaviaNativePlugin.Abstractions.csproj"),
            Path.Combine("templates", "Ravia.Templates", "content", "ravia-plugin", "RaviaNativePlugin.Apple", "RaviaNativePlugin.Apple.csproj"),
            Path.Combine("templates", "Ravia.Templates", "content", "ravia-plugin", "RaviaNativePlugin.Android", "RaviaNativePlugin.Android.csproj"),
        ];
        foreach (string rel in templateFiles)
        {
            string text = File.ReadAllText(Path.Combine(repoRoot, rel));
            Assert.Contains(ExpectedVersion, text, StringComparison.Ordinal);
            Assert.DoesNotContain("0.1.0-alpha.5", text, StringComparison.Ordinal);
        }
    }

    // E8b-MF2 / E8b-MF3 / E8b-MF4: Verify m15-authoring-canvas parity scripts, Section 5b clean-feed
    // helper wiring (<= 1,000 LOC), and Learn migration guide required coverage.
    [Fact]
    public void E8b_CloseoutContracts_WebParityNuGetHelperAndLearnMigrationAreWired()
    {
        string repoRoot = LocateRepoRoot();

        string verifyParitySh = File.ReadAllText(Path.Combine(repoRoot, "tools", "verify-web-parity.sh"));
        Assert.Contains("m15-authoring-canvas", verifyParitySh, StringComparison.Ordinal);

        string parityScenariosMjs = File.ReadAllText(Path.Combine(repoRoot, "tools", "web-e2e", "scenarios", "parity-scenarios.mjs"));
        Assert.Contains("slug: 'm15-authoring-canvas'", parityScenariosMjs, StringComparison.Ordinal);
        Assert.Contains("stepperA=0;stepperB=1;order=102,101;i101=1;i102=0;canvas=1", parityScenariosMjs, StringComparison.Ordinal);

        string verifyFeedPath = Path.Combine(repoRoot, "tools", "verify-nuget-feed.sh");
        string verifyM15Path = Path.Combine(repoRoot, "tools", "verify-nuget-m15-external.sh");
        Assert.True(File.Exists(verifyM15Path));
        Assert.Contains("verify-nuget-m15-external.sh", File.ReadAllText(verifyFeedPath), StringComparison.Ordinal);
        Assert.True(File.ReadAllLines(verifyFeedPath).Length <= 1000, "verify-nuget-feed.sh exceeded 1,000 LOC cap.");
        Assert.True(File.ReadAllLines(verifyM15Path).Length <= 1000, "verify-nuget-m15-external.sh exceeded 1,000 LOC cap.");

        string migrationDoc = File.ReadAllText(Path.Combine(repoRoot, "learn", "src", "content", "docs", "components", "custom-controls-and-migration.md"));
        Assert.Contains("FrameBuilder.OwnerId", migrationDoc, StringComparison.Ordinal);
        Assert.Contains("b.RenderChild", migrationDoc, StringComparison.Ordinal);
        Assert.Contains("child.Render(ref b)", migrationDoc, StringComparison.Ordinal);
        Assert.Contains("M15OwnerIdAndRenderChild", migrationDoc, StringComparison.Ordinal);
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

        throw new DirectoryNotFoundException("Could not locate RaviaUi.slnx ancestor.");
    }
}
