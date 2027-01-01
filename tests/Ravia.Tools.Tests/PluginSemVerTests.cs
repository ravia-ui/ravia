using Ravia.Cli.Plugins;
using Xunit;

namespace Ravia.Tools.Tests;

/// <summary>Checks plugin versions, version ranges and version selection against the SemVer 2.0.0 rules.</summary>
public sealed class PluginSemVerTests
{
    [Theory]
    [InlineData("0.0.0")]
    [InlineData("1.2.3")]
    [InlineData("1.0.0-alpha")]
    [InlineData("1.0.0-0.3.7")]
    [InlineData("1.0.0-x-y-z.--")]
    [InlineData("1.0.0+20130313144700")]
    [InlineData("1.0.0-beta+exp.sha.5114f85")]
    [InlineData("1.0.0+001")]
    [InlineData("1.0.0+a-b")]
    public void ValidVersionsRoundTrip(string text)
    {
        Assert.True(RaviaSemVer.TryParse(text, out RaviaSemVer version));
        Assert.Equal(text, version.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("1.2")]
    [InlineData(".1.2")]
    [InlineData("1..2")]
    [InlineData("1.2.")]
    [InlineData("1.2.3.4")]
    [InlineData("01.2.3")]
    [InlineData("1.02.3")]
    [InlineData("1.2.03")]
    [InlineData("a.2.3")]
    [InlineData("1.2.x")]
    [InlineData("1.2.3-")]
    [InlineData("1.2.3-01")]
    [InlineData("1.2.3-a..b")]
    [InlineData("1.2.3-a_b")]
    [InlineData("1.2.3+")]
    [InlineData("1.2.3+a..b")]
    [InlineData("1.2.3+a_b")]
    public void InvalidVersionsAreRejected(string? text) => Assert.False(RaviaSemVer.TryParse(text, out _));

    [Fact]
    public void NumbersThatDoNotFitAreRejected()
    {
        // SemVer sets no limit; this parser stores each number as an int.
        Assert.True(RaviaSemVer.TryParse("1.2.2147483647", out _));
        Assert.False(RaviaSemVer.TryParse("1.2.2147483648", out _));
    }

    [Theory]
    [InlineData("[2.4.0]", "2.4.0")]
    [InlineData(" [ 2.4.0-rc.1 ] ", "2.4.0-rc.1")]
    [InlineData(" 2.4.0 ", "2.4.0")]
    public void ExactNuGetVersionsAreUnwrapped(string text, string expected)
    {
        Assert.True(RaviaSemVer.TryParseNuGetExactOrVersion(text, out RaviaSemVer version));
        Assert.Equal(expected, version.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("[]")]
    [InlineData("[1.0.0,2.0.0]")]
    [InlineData("[1.0.0,)")]
    [InlineData("[[1.0.0]]")]
    public void NuGetRangesAreNotExactVersions(string? text) =>
        Assert.False(RaviaSemVer.TryParseNuGetExactOrVersion(text, out _));

    [Fact]
    public void VersionsSortInSpecificationOrder()
    {
        // "alpha" to "rc.1" is the example from section 11.4 of the SemVer 2.0.0 specification. The numbers and "Beta"
        // check its other rules: numbers come first and compare as numbers, and text compares in ASCII order.
        string[] ascending =
        [
            "0.9.9", "1.0.0-1", "1.0.0-2", "1.0.0-10", "1.0.0-Beta", "1.0.0-alpha", "1.0.0-alpha.1", "1.0.0-alpha.beta", "1.0.0-beta",
            "1.0.0-beta.2", "1.0.0-beta.11", "1.0.0-rc.1", "1.0.0", "1.0.1", "1.1.0", "2.0.0",
        ];

        for (int i = 0; i < ascending.Length; i++)
        {
            for (int j = 0; j < ascending.Length; j++)
            {
                RaviaSemVer left = Version(ascending[i]);
                RaviaSemVer right = Version(ascending[j]);
                string pair = $"{left} and {right}";
                Assert.True(Math.Sign(left.CompareTo(right)) == Math.Sign(i.CompareTo(j)), pair);
                Assert.True((left < right) == (i < j), pair);
                Assert.True((left <= right) == (i <= j), pair);
                Assert.True((left > right) == (i > j), pair);
                Assert.True((left >= right) == (i >= j), pair);
            }
        }
    }

    [Fact]
    public void BuildMetadataDoesNotChangeTheOrder() =>
        Assert.Equal(0, Version("1.0.0+one").CompareTo(Version("1.0.0+two")));

    [Theory]
    [InlineData(">=1.0.0 <2.0.0", "1.0.0", true)]
    [InlineData(">=1.0.0 <2.0.0", "2.0.0", false)]
    [InlineData(">1.0.0", "1.0.0", false)]
    [InlineData(">1.0.0", "1.0.1", true)]
    [InlineData("<=1.0.0", "1.0.0", true)]
    [InlineData("<=1.0.0", "1.0.1", false)]
    [InlineData("=1.0.0", "1.0.0", true)]
    [InlineData("=1.0.0", "1.0.1", false)]
    [InlineData("=1.0.0", "0.9.9", false)]
    [InlineData("1.0.0", "1.0.0", true)]
    [InlineData("1.0.0", "1.0.1", false)]
    [InlineData("1.0.0", "0.9.9", false)]
    [InlineData(">=0.1.0-alpha.6 <1.0.0", "0.2.0-alpha.1", true)]
    [InlineData(">=0.1.0-alpha.6 <1.0.0", "0.1.0-alpha.5", false)]
    public void RangesAcceptOnlyMatchingVersions(string range, string version, bool expected)
    {
        Assert.True(RaviaSemVerRange.TryParse(range, out RaviaSemVerRange? parsed));
        Assert.Equal(expected, parsed!.IsSatisfiedBy(Version(version)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData(">=1.0.0\t<2.0.0")]
    [InlineData(">=1.0")]
    [InlineData("^1.0.0")]
    [InlineData(">= 1.0.0")]
    public void InvalidRangesAreRejected(string? range) => Assert.False(RaviaSemVerRange.TryParse(range, out _));

    [Theory]
    [InlineData("1.0.0 1.2.0 1.1.0 2.0.0-rc.1", "1.2.0")]
    [InlineData("1.0.0-alpha.2 1.0.0-alpha.10 1.0.0-alpha.9", "1.0.0-alpha.10")]
    public void TheHighestStableVersionWinsBeforeAnyPrerelease(string candidates, string expected)
    {
        Assert.True(Select(candidates, null, null, static _ => null, out RaviaSemVer selected, out string? reason));
        Assert.Equal(expected, selected.ToString());
        Assert.Null(reason);
    }

    [Fact]
    public void VersionsForAnotherRaviaVersionAreSkipped()
    {
        static string? Range(RaviaSemVer version) => version.Major switch
        {
            3 => "not a range",
            2 => ">=9.0.0",
            _ => ">=0.1.0",
        };

        Assert.True(Select("1.0.0 2.0.0 3.0.0", null, "0.5.0", Range, out RaviaSemVer selected, out _));
        Assert.Equal("1.0.0", selected.ToString());

        Assert.False(Select("2.0.0 3.0.0", null, "0.5.0", Range, out _, out string? reason));
        Assert.Contains("2 version(s), none compatible", reason, StringComparison.Ordinal);
        Assert.Contains("0.5.0", reason, StringComparison.Ordinal);
    }

    [Fact]
    public void NoVersionsGiveAReason()
    {
        Assert.False(Select(string.Empty, null, null, static _ => null, out _, out string? reason));
        Assert.Contains("No versions were found", reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1.0.0", ">=0.1.0", null)]
    [InlineData("1.0.0", null, null)]
    [InlineData("1.0", null, "not a valid exact SemVer")]
    [InlineData("7.0.0", null, "'7.0.0' was not found")]
    [InlineData("1.0.0", "nonsense", "invalid raviaVersionRange 'nonsense'")]
    [InlineData("1.0.0", ">=9.0.0", "incompatible with workspace Ravia version '0.5.0'")]
    public void AnExactRequestIsUsedOrExplained(string requested, string? range, string? expectedReason)
    {
        bool ok = Select("1.0.0 2.0.0", requested, "0.5.0", _ => range, out RaviaSemVer selected, out string? reason);

        Assert.Equal(expectedReason is null, ok);
        if (expectedReason is null)
        {
            Assert.Equal(requested, selected.ToString());
        }
        else
        {
            Assert.Contains(expectedReason, reason, StringComparison.Ordinal);
        }
    }

    private static bool Select(
        string candidates,
        string? requested,
        string? framework,
        Func<RaviaSemVer, string?> range,
        out RaviaSemVer selected,
        out string? reason) =>
        RaviaSemVerRange.TrySelectBestVersion(
            [.. candidates.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Version)],
            requested,
            framework is null ? null : Version(framework),
            range,
            out selected,
            out reason);

    private static RaviaSemVer Version(string text)
    {
        Assert.True(RaviaSemVer.TryParse(text, out RaviaSemVer version), text);
        return version;
    }
}
