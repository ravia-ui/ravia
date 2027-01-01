using System.Xml.Linq;
using Xunit;
using static Ravia.Tests.Alpha3GapsTestsSupport;

namespace Ravia.Tools.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class Alpha3GapsTests
{
    // ── Must-Fail #8 (G10 & Release 0.1.0-alpha.3): Build scripts & version parity ────────────

    [Fact]
    public void Alpha3ReleaseSync_CargoDeployTargetAndVersionParity_MatchLockedPlan()
    {
        string repoRoot = LocateRepoRoot();

        string cargoScript = File.ReadAllText(Path.Combine(repoRoot, "tools", "ravia-cargo-build.sh"));
        Assert.Contains("MACOSX_DEPLOYMENT_TARGET=\"${MACOSX_DEPLOYMENT_TARGET:-13.0}\"", cargoScript, StringComparison.Ordinal);

        string makefile = File.ReadAllText(Path.Combine(repoRoot, "Makefile"));
        Assert.Contains("MACOSX_DEPLOYMENT_TARGET ?= 13.0", makefile, StringComparison.Ordinal);

        string verifyScript = File.ReadAllText(Path.Combine(repoRoot, "tools", "verify-nuget-feed.sh"));
        Assert.Contains("LC_DYLD_CHAINED_FIXUPS", verifyScript, StringComparison.Ordinal);

        XDocument buildProps = XDocument.Load(Path.Combine(repoRoot, "Directory.Build.props"));
        Assert.Equal("0.1.0-alpha.6", buildProps.Descendants("Version").First().Value.Trim());

        string appProps = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia.App", "buildTransitive", "Ravia.App.props"));
        Assert.Contains("0.1.0-alpha.6", appProps, StringComparison.Ordinal);

        string publishWorkflow = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "publish-nuget.yml"));
        Assert.Contains("default: \"0.1.0-alpha.6\"", publishWorkflow, StringComparison.Ordinal);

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
            Assert.Contains("0.1.0-alpha.6", text, StringComparison.Ordinal);
        }
    }
}
