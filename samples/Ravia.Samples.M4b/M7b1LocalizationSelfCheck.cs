using Ravia.Localization;

namespace Ravia.Samples.M4b;

/// <summary>
/// Deterministic NativeAOT post-smoke self-check verifying compile-time <see cref="ShowcaseStrings"/>
/// CLDR v46 plural/select formatting and real ICU date/number formatting without inflating idle
/// <c>phys_footprint</c> during <c>RaviaApp.Run</c>.
/// </summary>
public static class M7b1LocalizationSelfCheck
{
    /// <summary>Runs the M7b.1 NativeAOT localization and ICU formatting verification.</summary>
    public static void RunAotSelfCheck()
    {
        var strings = new ShowcaseStrings("en");

        string en22 = strings.ItemsCount(22).ToString();
        if (!string.Equals(en22, "22 items selected", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"M7b.1 en plural failed: '{en22}'.");
        }

        string enRank = strings.PlaceRank(3).ToString();
        if (!string.Equals(enRank, "Finished 3rd in leaderboard", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"M7b.1 en ordinal failed: '{enRank}'.");
        }

        _ = strings.SetCulture("pl");
        string pl22 = strings.ItemsCount(22).ToString();
        string pl5 = strings.ItemsCount(5).ToString();
        if (!string.Equals(pl22, "22 zaznaczone elementy", StringComparison.Ordinal) ||
            !string.Equals(pl5, "5 zaznaczonych elementów", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"M7b.1 pl plural failed: '{pl22}' / '{pl5}'.");
        }

        string plOrder = strings.OrderSummary(new DateOnly(2026, 12, 11), 1234.50m).ToString();
        if ((!plOrder.Contains("1234,50", StringComparison.Ordinal) &&
             !plOrder.Contains("234,50", StringComparison.Ordinal)) ||
            !plOrder.Contains("11.12.2026", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"M7b.1 pl ICU date/number formatting failed: '{plOrder}'.");
        }

        _ = strings.SetCulture("ar");
        string ar2 = strings.ItemsCount(2).ToString();
        string ar5 = strings.ItemsCount(5).ToString();
        string ar15 = strings.ItemsCount(15).ToString();
        if (!ar2.Contains("عنصران", StringComparison.Ordinal) ||
            !ar5.Contains("قلة", StringComparison.Ordinal) ||
            !ar15.Contains("كثرة", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"M7b.1 ar 6-form plural failed: '{ar2}' / '{ar5}' / '{ar15}'.");
        }

        _ = strings.SetCulture("ja");
        string ja0 = strings.ItemsCount(0).ToString();
        string ja5 = strings.ItemsCount(5).ToString();
        if (!string.Equals(ja0, "選択中のアイテムはありません", StringComparison.Ordinal) ||
            !string.Equals(ja5, "5 件のアイテムを選択中", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"M7b.1 ja plural failed: '{ja0}' / '{ja5}'.");
        }

        // Verify CldrPluralRules Romanian & Lithuanian decimal rules survive NativeAOT trimming.
        if (CldrPluralRules.SelectCardinal("ro", 101) != CldrPluralCategory.Few ||
            CldrPluralRules.SelectCardinal("lt", 1.0m) != CldrPluralCategory.One ||
            CldrPluralRules.SelectCardinal("lt", 1.5m) != CldrPluralCategory.Many)
        {
            throw new InvalidOperationException("M7b.1 CLDR v46 AOT verification failed.");
        }
    }
}
