using Ravia.Localization;
using Xunit;

namespace Ravia.Runtime.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneBW1LocalizationTests
{
    [Fact]
    public void MustFail5_CldrPluralRules_CardinalAndOrdinal_V46_MatchesSpecIncludingDecimalMaxAndDoubleExponents()
    {
        // English / Germanic cardinal & ordinal
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinal("en", 0));
        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectCardinal("en", 1));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinal("en", 2));
        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectCardinal("de", -1));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinal("en", 1.0m)); // v != 0
        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectOrdinal("en", 1));
        Assert.Equal(CldrPluralCategory.Two, CldrPluralRules.SelectOrdinal("en", 2));
        Assert.Equal(CldrPluralCategory.Few, CldrPluralRules.SelectOrdinal("en", 3));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectOrdinal("en", 4));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectOrdinal("en", 11));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectOrdinal("en", 12));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectOrdinal("en", 13));
        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectOrdinal("en", 21));
        Assert.Equal(CldrPluralCategory.Two, CldrPluralRules.SelectOrdinal("en", 22));
        Assert.Equal(CldrPluralCategory.Few, CldrPluralRules.SelectOrdinal("en", 23));

        // Polish cardinal
        Assert.Equal(CldrPluralCategory.Many, CldrPluralRules.SelectCardinal("pl", 0));
        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectCardinal("pl", 1));
        Assert.Equal(CldrPluralCategory.Few, CldrPluralRules.SelectCardinal("pl", 2));
        Assert.Equal(CldrPluralCategory.Few, CldrPluralRules.SelectCardinal("pl", 4));
        Assert.Equal(CldrPluralCategory.Many, CldrPluralRules.SelectCardinal("pl", 5));
        Assert.Equal(CldrPluralCategory.Many, CldrPluralRules.SelectCardinal("pl", 12));
        Assert.Equal(CldrPluralCategory.Many, CldrPluralRules.SelectCardinal("pl", 14));
        Assert.Equal(CldrPluralCategory.Few, CldrPluralRules.SelectCardinal("pl", 22));
        Assert.Equal(CldrPluralCategory.Many, CldrPluralRules.SelectCardinal("pl", 100));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinal("pl", 1.5m));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectOrdinal("pl", 1));

        // East Slavic (ru / uk)
        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectCardinal("ru", 21));
        Assert.Equal(CldrPluralCategory.Many, CldrPluralRules.SelectCardinal("ru", 11));
        Assert.Equal(CldrPluralCategory.Few, CldrPluralRules.SelectCardinal("uk", 24));
        Assert.Equal(CldrPluralCategory.Few, CldrPluralRules.SelectOrdinal("uk", 3));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectOrdinal("uk", 13));

        // Czech / Slovak (including 1_000_003 not falsely matching i in 2..4!)
        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectCardinal("cs", 1));
        Assert.Equal(CldrPluralCategory.Few, CldrPluralRules.SelectCardinal("cs", 2));
        Assert.Equal(CldrPluralCategory.Few, CldrPluralRules.SelectCardinal("cs", 4));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinal("cs", 5));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinal("cs", 1_000_003));
        Assert.Equal(CldrPluralCategory.Many, CldrPluralRules.SelectCardinal("cs", 1.5m));
        Assert.Equal(CldrPluralCategory.Many, CldrPluralRules.SelectCardinal("cs", 1.0m));

        // Arabic 6-form
        Assert.Equal(CldrPluralCategory.Zero, CldrPluralRules.SelectCardinal("ar", 0));
        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectCardinal("ar", 1));
        Assert.Equal(CldrPluralCategory.Two, CldrPluralRules.SelectCardinal("ar", 2));
        Assert.Equal(CldrPluralCategory.Few, CldrPluralRules.SelectCardinal("ar", 3));
        Assert.Equal(CldrPluralCategory.Few, CldrPluralRules.SelectCardinal("ar", 10));
        Assert.Equal(CldrPluralCategory.Many, CldrPluralRules.SelectCardinal("ar", 11));
        Assert.Equal(CldrPluralCategory.Many, CldrPluralRules.SelectCardinal("ar", 99));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinal("ar", 100));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinal("ar", 101));
        Assert.Equal(CldrPluralCategory.Few, CldrPluralRules.SelectCardinal("ar", 103));
        Assert.Equal(CldrPluralCategory.Many, CldrPluralRules.SelectCardinal("ar", 111));

        // Romance (fr / es / pt / it)
        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectCardinal("fr", 0));
        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectCardinal("fr", 1));
        Assert.Equal(CldrPluralCategory.Many, CldrPluralRules.SelectCardinal("fr", 1_000_000));
        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectCardinal("es", 1.0m));
        Assert.Equal(CldrPluralCategory.Many, CldrPluralRules.SelectCardinal("es", 1_000_000));
        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectCardinal("pt", 0));
        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectCardinal("pt", 1));
        Assert.Equal(CldrPluralCategory.Many, CldrPluralRules.SelectCardinal("pt", 1_000_000));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinal("pt", 2));
        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectCardinal("it", 1));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinal("it", 0));
        Assert.Equal(CldrPluralCategory.Many, CldrPluralRules.SelectCardinal("it", 1_000_000));
        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectOrdinal("fr", 1));
        Assert.Equal(CldrPluralCategory.Many, CldrPluralRules.SelectOrdinal("it", 8));
        Assert.Equal(CldrPluralCategory.Many, CldrPluralRules.SelectOrdinal("it", 800));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectOrdinal("it", 1_000_008));
        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectOrdinal("sv", 2));

        // Lithuanian (1.0m -> f == 0 -> One; 1.5m -> f != 0 -> Many) & Romanian (101 -> Few!) & Welsh (cy)
        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectCardinal("lt", 1.0m));
        Assert.Equal(CldrPluralCategory.Many, CldrPluralRules.SelectCardinal("lt", 1.5m));
        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectCardinal("ro", 1));
        Assert.Equal(CldrPluralCategory.Few, CldrPluralRules.SelectCardinal("ro", 0));
        Assert.Equal(CldrPluralCategory.Few, CldrPluralRules.SelectCardinal("ro", 101));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinal("ro", 20));
        Assert.Equal(CldrPluralCategory.Few, CldrPluralRules.SelectCardinal("cy", 3));
        Assert.Equal(CldrPluralCategory.Many, CldrPluralRules.SelectCardinal("cy", 6));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinal("cy", 1_000_003));

        // CJK / Other-only & unknown language fallback
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinal("ja", 1));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectOrdinal("ja", 1));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinal("zh-Hans", 0));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinal("ko", 2));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinal("xx", 1));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectOrdinal("xx", 1));

        // Extreme / overflow-safe bounds: -0.0, long.MinValue, decimal.MaxValue, double scientific notation, NaN, Infinity
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinal("en", -0.0));
        Assert.Equal(CldrPluralCategory.Zero, CldrPluralRules.SelectCardinal("ar", -0.0));
        Assert.Equal(CldrPluralCategory.Many, CldrPluralRules.SelectCardinal("pl", long.MinValue));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinal("en", decimal.MaxValue));
        Assert.Equal(CldrPluralCategory.Many, CldrPluralRules.SelectCardinal("lt", 1e-5));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinal("en", 1e20));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinal("ar", double.NaN));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinal("pl", double.PositiveInfinity));
    }

}
