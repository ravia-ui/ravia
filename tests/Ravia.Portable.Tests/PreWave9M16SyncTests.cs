using System.Reflection;
using Acme.Controls;
using Xunit;
using static Ravia.Tests.PreWave9M16SyncTestsSupport;

namespace Ravia.Portable.Tests;

/// <summary>
/// <c>M16.0</c> serial coordinator sync must-fail verification covering runtime contracts,
/// <c>Ravia.Controls</c> <c>Variant</c> preservation (<c>MF5</c>), modularity LOC gates (<c>MF6</c>),
/// and <c>Ravia.Samples.M16</c> smoke verifier positive + negative checks (<c>MF8</c>).
/// </summary>
public sealed class PreWave9M16SyncTests
{
    [Fact]
    public void MF1_FixtureLibManifestAttributesAndZeroFriendAccess()
    {
        Assembly fixtureAsm = typeof(Meter).Assembly;
        RaviaStyleLibraryAliasAttribute? alias = fixtureAsm.GetCustomAttribute<RaviaStyleLibraryAliasAttribute>();
        Assert.NotNull(alias);
        Assert.Equal("Acme", alias.Alias);

        RaviaStyleManifestAttribute[] manifests = fixtureAsm.GetCustomAttributes<RaviaStyleManifestAttribute>().ToArray();
        Assert.Contains(manifests, m => m.TargetKey == "Acme/Button");
        Assert.Contains(manifests, m => m.TargetKey == "Acme/Meter" && m.Parts == "fill");
        Assert.Contains(manifests, m => m.TargetKey == "Acme/Panel");
        Assert.Contains(manifests, m => m.TargetKey == "Acme/Toolbar");

        // Verify Ravia.csproj and Ravia.Controls.csproj grant ZERO InternalsVisibleTo to Ravia.M16.FixtureLib.
        string repoRoot = FindRepoRoot();
        string raviaCsproj = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia", "Ravia.csproj"));
        string controlsCsproj = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia.Controls", "Ravia.Controls.csproj"));
        Assert.DoesNotContain("Ravia.M16.FixtureLib", raviaCsproj, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Ravia.M16.FixtureLib", controlsCsproj, StringComparison.OrdinalIgnoreCase);
    }
}
