using System.Buffers;
using System.Globalization;
using Ravia.Localization;

namespace Ravia.Learn.Snippets;

#region LaneBW1CompiledLocalization
/// <summary>
/// Demonstrates compile-time generated <see cref="RaviaCompiledLocalizationBase"/> catalogs,
/// CLDR v46 cardinal/ordinal plural evaluation, and zero-GC UTF-8 <see cref="FrameBuilder"/> emission.
/// </summary>
public static class LaneBW1LocalizationSnippets
{
    /// <summary>Evaluates CLDR v46 cardinal and ordinal categories with 0 B GC across language families.</summary>
    public static (CldrPluralCategory Polish22, CldrPluralCategory Arabic2, CldrPluralCategory EnglishOrdinal3) EvaluateCldrExamples()
    {
        CldrPluralCategory pl22 = CldrPluralRules.SelectCardinal("pl", 22);   // Few
        CldrPluralCategory ar2 = CldrPluralRules.SelectCardinal("ar", 2);     // Two
        CldrPluralCategory en3 = CldrPluralRules.SelectOrdinal("en", 3);      // Few ("3rd")
        return (pl22, ar2, en3);
    }

    /// <summary>Formats a compile-time localized message directly into an <see cref="IBufferWriter{T}"/> with 0 B GC.</summary>
    public static int WriteExampleToBuffer<TFormatter>(
        in LocalizedText<TFormatter, int> localized,
        IBufferWriter<byte> writer)
        where TFormatter : ILocalizedFormatter1<int>
    {
        localized.WriteTo(writer);
        Span<byte> probe = stackalloc byte[64];
        return localized.TryFormatUtf8(probe, out int written) ? written : 0;
    }

    /// <summary>Resolves a BCP-47 parent-subtag culture index strictly over <see cref="ReadOnlySpan{T}"/> with 0 B GC.</summary>
    public static int MatchLocaleExample()
    {
        string[] supported = ["en", "pl", "ar", "ja"];
        return RaviaCompiledLocalizationBase.MatchLocaleIndex("pl-PL", supported); // returns 1 ("pl")
    }

    /// <summary>Pre-warms a catalog's <see cref="CultureInfo"/> cache safely (including under InvariantGlobalization=true).</summary>
    public static CultureInfo WarmSingleLocale(CultureInfo?[] cache, string[] tags, int index) =>
        RaviaCompiledLocalizationBase.GetOrWarmCulture(cache, tags, index);
}
#endregion
