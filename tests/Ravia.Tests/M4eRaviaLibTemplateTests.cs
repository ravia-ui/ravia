using System.Reflection;
using System.Text.Json;
using Ravia.Cli;
using Ravia.Controls;
using Xunit;

namespace Ravia.Tests;

public sealed class M4eRaviaLibTemplateTests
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

    [Fact]
    public void RaviaControls_DogfoodsRaviaAssetPackageAttribute_AndExposesEmbeddedMarkIcon()
    {
        Assembly controlsAsm = typeof(AdaptiveScaffold).Assembly;
        RaviaAssetPackageAttribute? pkgAttr = controlsAsm.GetCustomAttributes<RaviaAssetPackageAttribute>()
            .FirstOrDefault(static a => string.Equals(a.PackageId, "Ravia.Controls", StringComparison.Ordinal));

        Assert.NotNull(pkgAttr);
        Assert.NotNull(pkgAttr!.AnchorType);
        Assert.Equal(controlsAsm, pkgAttr.AnchorType.Assembly);
        Assert.Contains("assets/icons/ravia-mark.svg", pkgAttr.Assets);

        RaviaIconAsset icon = RaviaIconAsset.FromEmbedded(pkgAttr.AnchorType.Assembly, "assets/icons/ravia-mark.svg");
        Assert.True(icon.IsValid);
        Assert.False(icon.PathUtf8.IsEmpty);
    }

    [Fact]
    public async Task RaviaCliSchema_ExportsProjectCustomThemeColors_FromM4bSample()
    {
        string repoRoot = FindRepoRoot();
        string sampleDir = Path.Combine(repoRoot, "samples", "Ravia.Samples.M4b");
        Assert.True(File.Exists(Path.Combine(sampleDir, "ravia.theme.json")));

        var stdout = new StringWriter();
        var stderr = new StringWriter();
        int exit = await RaviaCliApp.RunAsync(["schema", "--format", "json", "--section", "project", "--project", sampleDir], stdout, stderr);
        Assert.Equal(0, exit);
        Assert.Empty(stderr.ToString());

        using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
        JsonElement customColors = doc.RootElement.GetProperty("customThemeColors");
        Assert.True(customColors.GetArrayLength() >= 2);
        string raw = customColors.GetRawText();
        Assert.Contains("brand-teal", raw, StringComparison.Ordinal);
        Assert.Contains("brand-coral", raw, StringComparison.Ordinal);

        // Markdown format also includes Project Custom Theme Colors section.
        var mdOut = new StringWriter();
        var mdErr = new StringWriter();
        int mdExit = await RaviaCliApp.RunAsync(["schema", "--format", "markdown", "--section", "project", "--project", sampleDir], mdOut, mdErr);
        Assert.Equal(0, mdExit);
        Assert.Contains("## Project Custom Theme Colors", mdOut.ToString(), StringComparison.Ordinal);
        Assert.Contains("brand-teal", mdOut.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void RaviaLibTemplate_ContainsCompletePortableLibraryLayoutAndZeroMauiControls()
    {
        string repoRoot = FindRepoRoot();
        string templateRoot = Path.Combine(repoRoot, "templates", "Ravia.Templates", "content", "ravia-lib");
        Assert.True(Directory.Exists(templateRoot));

        string templateJsonPath = Path.Combine(templateRoot, ".template.config", "template.json");
        Assert.True(File.Exists(templateJsonPath));
        using JsonDocument templateJson = JsonDocument.Parse(File.ReadAllText(templateJsonPath));
        Assert.Equal("ravialib", templateJson.RootElement.GetProperty("shortName").GetString());
        Assert.Equal("RaviaComponentLib", templateJson.RootElement.GetProperty("sourceName").GetString());

        string csprojPath = Path.Combine(templateRoot, "RaviaComponentLib", "RaviaComponentLib.csproj");
        string csprojText = File.ReadAllText(csprojPath);
        Assert.Contains("<TargetFramework>net11.0</TargetFramework>", csprojText, StringComparison.Ordinal);
        Assert.Contains("<IsAotCompatible>true</IsAotCompatible>", csprojText, StringComparison.Ordinal);
        Assert.Contains("<GenerateDocumentationFile>true</GenerateDocumentationFile>", csprojText, StringComparison.Ordinal);
        Assert.Contains("PrivateAssets=\"all\"", csprojText, StringComparison.Ordinal);
        Assert.Contains("Ravia.Compiler.props", csprojText, StringComparison.Ordinal);
        Assert.DoesNotContain("Microsoft.Maui.Controls", csprojText, StringComparison.Ordinal);

        Assert.True(File.Exists(Path.Combine(templateRoot, "RaviaComponentLib", "_Imports.ravia")));
        Assert.True(File.Exists(Path.Combine(templateRoot, "RaviaComponentLib", "Theme", "RaviaComponentLibTheme.cs")));
        Assert.True(File.Exists(Path.Combine(templateRoot, "RaviaComponentLib", "Components", "InfoBanner.ravia")));
        Assert.True(File.Exists(Path.Combine(templateRoot, "RaviaComponentLib", "assets", "icons", "spark.svg")));
        Assert.True(File.Exists(Path.Combine(templateRoot, "RaviaComponentLib", "assets", "badge.png")));
        Assert.True(File.Exists(Path.Combine(templateRoot, "RaviaComponentLib.Tests", "InfoBannerTests.cs")));

        string bannerRavia = File.ReadAllText(Path.Combine(templateRoot, "RaviaComponentLib", "Components", "InfoBanner.ravia"));
        Assert.Contains("asset://__RAVIA_PACKAGE_ID__/assets/icons/spark.svg", bannerRavia, StringComparison.Ordinal);
        Assert.Contains("asset://__RAVIA_PACKAGE_ID__/assets/badge.png", bannerRavia, StringComparison.Ordinal);
        Assert.Contains("[CascadingParameter]", bannerRavia, StringComparison.Ordinal);
    }
}
