using System.Globalization;
using Ravia.Localization;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneBW1LocalizationTests</c> cases, used by more than one suite.</summary>
internal static class LaneBW1LocalizationTestsSupport
{
    internal sealed class TestCompiledCatalog : RaviaCompiledLocalizationBase, ILocalizedCatalog0
    {
        private static readonly string[] s_supportedLocales = ["en", "pl", "ar", "ja"];
        private static readonly CultureInfo?[] s_cultures = new CultureInfo?[4];

        public TestCompiledCatalog(string defaultCulture = "en")
            : base(defaultCulture, s_supportedLocales, s_cultures)
        {
        }

        public TestCompiledCatalog(ILocalization shared)
            : base(shared, s_supportedLocales, s_cultures)
        {
        }

        public static View For(ILocalization? localization)
        {
            int idx = localization is null
                ? 0
                : MatchLocaleIndex(localization.CurrentCulture, s_supportedLocales);
            return new View(idx);
        }

        public LocalizedText<TestCompiledCatalog> PageTitle => new(ResolveActiveLocaleIndex(), 0);

        public LocalizedText<Fmt_ItemsCount, int> ItemsCount(int count)
        {
            int loc = ResolveActiveLocaleIndex();
            return new LocalizedText<Fmt_ItemsCount, int>(loc, GetCulture(loc), count);
        }

        public LocalizedText<Fmt_OrderSummary, DateOnly, decimal> OrderSummary(DateOnly date, decimal total)
        {
            int loc = ResolveActiveLocaleIndex();
            return new LocalizedText<Fmt_OrderSummary, DateOnly, decimal>(loc, GetCulture(loc), date, total);
        }

        public LocalizedText<Fmt_LongBanner, string> LongBanner(string payload)
        {
            int loc = ResolveActiveLocaleIndex();
            return new LocalizedText<Fmt_LongBanner, string>(loc, GetCulture(loc), payload);
        }

        public LocalizedText<Fmt_PlaceRank, int> PlaceRank(int rank)
        {
            int loc = ResolveActiveLocaleIndex();
            return new LocalizedText<Fmt_PlaceRank, int>(loc, GetCulture(loc), rank);
        }

        public LocalizedText<Fmt_RoleGreeting, string, string> RoleGreeting(string role, string name)
        {
            int loc = ResolveActiveLocaleIndex();
            return new LocalizedText<Fmt_RoleGreeting, string, string>(loc, GetCulture(loc), role, name);
        }

        public readonly struct View
        {
            private readonly int _localeIndex;
            internal View(int localeIndex) => _localeIndex = localeIndex;

            public LocalizedText<TestCompiledCatalog> PageTitle => new(_localeIndex, 0);

            public LocalizedText<Fmt_ItemsCount, int> ItemsCount(int count) =>
                new(_localeIndex, GetOrWarmCulture(s_cultures, s_supportedLocales, _localeIndex), count);
        }

        public static ReadOnlySpan<byte> GetUtf8(int localeIndex, int messageId) => (messageId, localeIndex) switch
        {
            (0, 1) => "Tytuł"u8,
            (0, 2) => "العنوان"u8,
            (0, 3) => "タイトル"u8,
            (0, _) => "Title"u8,
            _ => default,
        };

        public static string GetString(int localeIndex, int messageId) => (messageId, localeIndex) switch
        {
            (0, 1) => "Tytuł",
            (0, 2) => "العنوان",
            (0, 3) => "タイトル",
            (0, _) => "Title",
            _ => string.Empty,
        };

        protected override bool TryGetStaticUtf8(int localeIndex, string key, out ReadOnlySpan<byte> utf8)
        {
            if (key == "pageTitle")
            {
                utf8 = GetUtf8(localeIndex, 0);
                return true;
            }

            utf8 = default;
            return false;
        }

        protected override bool TryGetStaticString(int localeIndex, string key, out string value)
        {
            if (key == "pageTitle")
            {
                value = GetString(localeIndex, 0);
                return true;
            }

            value = string.Empty;
            return false;
        }

        public readonly struct Fmt_ItemsCount : ILocalizedFormatter1<int>
        {
            public static bool TryFormatUtf8(int localeIndex, CultureInfo culture, int count, Span<byte> destination, out int bytesWritten)
            {
                var w = new Utf8FormatWriter(destination);
                switch (localeIndex)
                {
                    case 1:
                        if (count == 0)
                        {
                            if (!w.TryWriteUtf8("Brak"u8)) { bytesWritten = 0; return false; }
                        }
                        else
                        {
                            if (!w.TryWriteFormatted(count, "N0", culture)) { bytesWritten = 0; return false; }
                            ReadOnlySpan<byte> suffix = CldrPluralRules.SelectCardinalPolish(count) switch
                            {
                                CldrPluralCategory.One => " element"u8,
                                CldrPluralCategory.Few => " elementy"u8,
                                _ => " elementów"u8,
                            };
                            if (!w.TryWriteUtf8(suffix)) { bytesWritten = 0; return false; }
                        }

                        break;
                    case 2:
                        if (!w.TryWriteFormatted(count, "N0", culture)) { bytesWritten = 0; return false; }
                        ReadOnlySpan<byte> arSuffix = CldrPluralRules.SelectCardinalArabic(count) switch
                        {
                            CldrPluralCategory.Zero => " ar-zero"u8,
                            CldrPluralCategory.One => " ar-one"u8,
                            CldrPluralCategory.Two => " ar-two"u8,
                            CldrPluralCategory.Few => " ar-few"u8,
                            CldrPluralCategory.Many => " ar-many"u8,
                            _ => " ar-other"u8,
                        };
                        if (!w.TryWriteUtf8(arSuffix)) { bytesWritten = 0; return false; }
                        break;
                    case 3:
                        if (!w.TryWriteFormatted(count, "N0", culture) || !w.TryWriteUtf8(" 件"u8))
                        {
                            bytesWritten = 0;
                            return false;
                        }

                        break;
                    default:
                        if (!w.TryWriteFormatted(count, "N0", culture)) { bytesWritten = 0; return false; }
                        ReadOnlySpan<byte> enSuffix = CldrPluralRules.SelectCardinalOneOther(count) == CldrPluralCategory.One
                            ? " item"u8
                            : " items"u8;
                        if (!w.TryWriteUtf8(enSuffix)) { bytesWritten = 0; return false; }
                        break;
                }

                bytesWritten = w.BytesWritten;
                return true;
            }
        }

        public readonly struct Fmt_OrderSummary : ILocalizedFormatter2<DateOnly, decimal>
        {
            public static bool TryFormatUtf8(int localeIndex, CultureInfo culture, DateOnly date, decimal total, Span<byte> destination, out int bytesWritten)
            {
                _ = localeIndex;
                var w = new Utf8FormatWriter(destination);
                if (!w.TryWriteFormatted(date, "d", culture) ||
                    !w.TryWriteUtf8(" · "u8) ||
                    !w.TryWriteFormatted(total, "N2", culture))
                {
                    bytesWritten = 0;
                    return false;
                }

                bytesWritten = w.BytesWritten;
                return true;
            }
        }

        public readonly struct Fmt_LongBanner : ILocalizedFormatter1<string>
        {
            public static bool TryFormatUtf8(int localeIndex, CultureInfo culture, string payload, Span<byte> destination, out int bytesWritten)
            {
                _ = localeIndex;
                _ = culture;
                var w = new Utf8FormatWriter(destination);
                if (!w.TryWriteUtf8("Banner:"u8) || !w.TryWriteString(payload))
                {
                    bytesWritten = 0;
                    return false;
                }

                bytesWritten = w.BytesWritten;
                return true;
            }
        }

        public readonly struct Fmt_PlaceRank : ILocalizedFormatter1<int>
        {
            public static bool TryFormatUtf8(int localeIndex, CultureInfo culture, int rank, Span<byte> destination, out int bytesWritten)
            {
                var w = new Utf8FormatWriter(destination);
                switch (localeIndex)
                {
                    case 1:
                        if (!w.TryWriteFormatted(rank, "N0", culture) || !w.TryWriteUtf8(". miejsce"u8)) { bytesWritten = 0; return false; }
                        break;
                    case 2:
                        if (!w.TryWriteUtf8("المركز "u8) || !w.TryWriteFormatted(rank, "N0", culture)) { bytesWritten = 0; return false; }
                        break;
                    case 3:
                        if (!w.TryWriteUtf8("第 "u8) || !w.TryWriteFormatted(rank, "N0", culture) || !w.TryWriteUtf8(" 位"u8)) { bytesWritten = 0; return false; }
                        break;
                    default:
                        if (!w.TryWriteFormatted(rank, "N0", culture)) { bytesWritten = 0; return false; }
                        ReadOnlySpan<byte> ord = CldrPluralRules.SelectOrdinalEnglish(rank) switch
                        {
                            CldrPluralCategory.One => "st"u8,
                            CldrPluralCategory.Two => "nd"u8,
                            CldrPluralCategory.Few => "rd"u8,
                            _ => "th"u8,
                        };
                        if (!w.TryWriteUtf8(ord)) { bytesWritten = 0; return false; }
                        break;
                }

                bytesWritten = w.BytesWritten;
                return true;
            }
        }

        public readonly struct Fmt_RoleGreeting : ILocalizedFormatter2<string, string>
        {
            public static bool TryFormatUtf8(int localeIndex, CultureInfo culture, string role, string name, Span<byte> destination, out int bytesWritten)
            {
                _ = culture;
                var w = new Utf8FormatWriter(destination);
                ReadOnlySpan<byte> prefix = (localeIndex, role) switch
                {
                    (1, "admin") => "Administrator "u8,
                    (1, _) => "Gość "u8,
                    (2, "admin") => "المشرف "u8,
                    (2, _) => "الضيف "u8,
                    (3, "admin") => "管理者 "u8,
                    (3, _) => "ゲスト "u8,
                    (_, "admin") => "Admin "u8,
                    _ => "Guest "u8,
                };
                if (!w.TryWriteUtf8(prefix) || !w.TryWriteString(name))
                {
                    bytesWritten = 0;
                    return false;
                }

                bytesWritten = w.BytesWritten;
                return true;
            }
        }
    }
}
