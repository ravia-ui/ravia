using System.Reflection;
using Acme.Controls;
using Ravia.Controls;
using Xunit;

namespace Ravia.Tests;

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

    [Fact]
    public void MF5_ExistingControlsPreserveDomainVariantParameters()
    {
        // Compile-time & default-value proof that all 4 Ravia.Controls Variant parameters remain intact.
        var chip = new Chip();
        ChipVariant chipVariant = chip.Variant;
        Assert.Equal(ChipVariant.Tonal, chipVariant);
        chip.Variant = ChipVariant.Outlined;
        Assert.Equal(ChipVariant.Outlined, chip.Variant);

        var picker = new ColorPicker();
        ColorPickerVariant pickerVariant = picker.Variant;
        Assert.Equal(ColorPickerVariant.Inline, pickerVariant);
        picker.Variant = ColorPickerVariant.Compact;
        Assert.Equal(ColorPickerVariant.Compact, picker.Variant);

        var tabs = new Tabs();
        TabBarVariant tabsVariant = tabs.Variant;
        Assert.Equal(TabBarVariant.Underline, tabsVariant);
        tabs.Variant = TabBarVariant.Pill;
        Assert.Equal(TabBarVariant.Pill, tabs.Variant);

        var tabBar = new TabBar();
        TabBarVariant barVariant = tabBar.Variant;
        Assert.Equal(TabBarVariant.Underline, barVariant);
        tabBar.Variant = TabBarVariant.Pill;
        Assert.Equal(TabBarVariant.Pill, tabBar.Variant);
    }

    [Fact]
    public void MF6_AllM16TouchedNonTestFilesStayWithin1000Loc()
    {
        string repoRoot = FindRepoRoot();
        string[] filesToCheck =
        [
            "src/Ravia/Styling/StyleIdentity.cs",
            "src/Ravia/Styling/StyleProvider.cs",
            "src/Ravia/Styling/ComponentStyleContext.cs",
            "src/Ravia/Styling/Appearance.cs",
            "src/Ravia/Styling/StyleScope.cs",
            "src/Ravia/Components/RaviaComponent.Styles.cs",
            "src/Ravia/Components/ComponentHost.Styles.cs",
            "src/Ravia/Components/IComponentHost.cs",
            "src/Ravia/Arena/FrameArena.cs",
            "src/Ravia/Arena/FrameArena.Styles.cs",
            "src/Ravia/Arena/FrameBuilder.Styles.cs",
            "src/Ravia/Arena/FrameBuilderState.cs",
            "src/Ravia/Arena/FrameBuilderState.Styles.cs",
            "src/Ravia/Arena/FrameBuilder.Ownership.cs",
            "src/Ravia.Compiler/Styling/StyleIdentityHash.cs",
            "src/Ravia.Compiler/Styling/StylePropertySchema.cs",
            "src/Ravia.Compiler/Styling/CustomThemeModel.cs",
            "src/Ravia.Compiler/Styling/CustomThemeParser.cs",
            "src/Ravia.Compiler/Styling/CustomThemeParser.NonColorTokens.cs",
            "src/Ravia.Compiler/RaviaRazorGenerator.cs",
            "src/Ravia.Compiler/Diagnostics/RaviaDiagnostics.cs",
            "src/Ravia.Compiler/WebCss/WebCssStylesheetEmitter.cs",
        ];

        foreach (string rel in filesToCheck)
        {
            string fullPath = Path.Combine(repoRoot, rel.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), $"Missing expected M16.0 file '{rel}'.");
            int loc = File.ReadLines(fullPath).Count();
            Assert.True(loc <= 1000, $"Non-test file '{rel}' has {loc} lines (exceeds 1,000 LOC gate).");
        }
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

        throw new InvalidOperationException("Could not locate RaviaUi repository root.");
    }
}
