using Xunit;

namespace Ravia.Tools.Tests;

/// <summary>
/// Source-only style check ensuring every shipped <c>Glass.ravia.css</c> tints with a theme color.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneEM16E9cFallbackCaptureTests
{
    /// <summary>
    /// Glass that loses its effect becomes a nearly solid fill of its own tint, so a fixed white tint hides light text in the
    /// dark scheme. Shipped styles must tint with a theme color, which changes with the scheme.
    /// </summary>
    [Theory]
    [InlineData("templates/Ravia.Templates/content/ravia-styled/RaviaStyledApp/Styles/Glass.ravia.css")]
    [InlineData("src/Ravia.Cli/Commands/StylesTemplates.cs")]
    [InlineData("learn/snippets/Ravia.Learn.Snippets/Styles/Glass.ravia.css")]
    [InlineData("samples/Ravia.Samples.M16/Fixtures/Styles/Glass.ravia.css")]
    [InlineData("samples/Ravia.Samples.M16.Web/Styles/Glass.ravia.css")]
    [InlineData("tests/Ravia.M16.CleanFeed/StyledConsumerApp/Styles/Glass.ravia.css")]
    public void ShippedGlassStyles_TintWithAThemeColor(string relativePath)
    {
        string css = File.ReadAllText(Path.Combine(FindRepositoryRoot(), relativePath));
        Assert.Matches(@"@apply backdrop-glass-md[^;]*\bbg-surface/\d+", css);
        Assert.DoesNotMatch(@"background:\s*#[0-9A-Fa-f]{6}(?!FF)[0-9A-Fa-f]{2}\s*;", css);
    }

    private static string FindRepositoryRoot()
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
