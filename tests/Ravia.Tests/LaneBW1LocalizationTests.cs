using System.Buffers;
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Ravia.Localization;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneBW1LocalizationTests
{
    private sealed class TestCompiledCatalog : RaviaCompiledLocalizationBase, ILocalizedCatalog0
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

    private sealed class MemoizedStaticSibling : RaviaComponent
    {
        public int RenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            _ = b.Text(Style.Default, "StaticSibling"u8, selfId.Value, 1u);
        }
    }

    private sealed class ZeroGcL10nRoot : RaviaComponent
    {
        private readonly TestCompiledCatalog _catalog;
        private readonly RaviaLocalization _externalSubtagLoc;
        public readonly MemoizedStaticSibling StaticSibling = new();
        private readonly DateOnly _date = new(2026, 12, 11);
        public int Count = 22;
        public int Rank = 3;
        public string Role = "admin";
        public string UserName = "Ada";
        public decimal Total = 1234.50m;

        public ZeroGcL10nRoot(TestCompiledCatalog catalog, RaviaLocalization externalSubtagLoc)
        {
            _catalog = catalog;
            _externalSubtagLoc = externalSubtagLoc;
        }

        protected override void OnInitialized() => Observe(_catalog);

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default, selfId.Value, 1u);
            // 0-arg ToString() returns interned string literal (0 B GC) + direct IUtf8SpanFormattable into FrameArena.
            string titleLabel = _catalog.PageTitle.ToString();
            uint titleNode = b.Text(Style.Default, $"{_catalog.PageTitle}", selfId.Value, 2u);
            b.SetAccessibilityLabel(titleNode, selfId.Value, 2u, titleLabel);
            _ = b.Text(Style.Default, $"{_catalog.ItemsCount(Count)}", selfId.Value, 3u);
            _ = b.Text(Style.Default, $"{_catalog.OrderSummary(_date, Total)}", selfId.Value, 4u);
            _ = b.Text(Style.Default, $"{_catalog.PlaceRank(Rank)}", selfId.Value, 6u);
            _ = b.Text(Style.Default, $"{_catalog.RoleGreeting(Role, UserName)}", selfId.Value, 7u);
            // AppStrings.For(externalLocalization) with subtagged "pl-PL" resolves via ReadOnlySpan<char> + static s_cultures (0 B GC)!
            TestCompiledCatalog.View view = TestCompiledCatalog.For(_externalSubtagLoc);
            _ = b.Text(Style.Default, $"{view.ItemsCount(Count)}", selfId.Value, 5u);

            if (!b.TryGetChild(selfId, 10u, 10u, out MemoizedStaticSibling? child, out ComponentId childId))
            {
                child = StaticSibling;
                childId = b.MountChild(selfId, 10u, 10u, child);
            }

            b.RenderChild(child!, childId, paramsChanged: false);
            b.CloseCol();
        }
    }

    [Fact]
    public async Task MustFail4_CompiledCatalog_SteadyState120Frames_PluralsSelectsDatesNumbers_ZeroGcAndZeroLeak()
    {
        var standalone = new TestCompiledCatalog("en");
        standalone.WarmAllCultures();

        var externalSubtag = new RaviaLocalization("pl-PL");
        var root = new ZeroGcL10nRoot(standalone, externalSubtag);

        using (RaviaTestHost<ZeroGcL10nRoot> host = RaviaTestHost.Create(
            root,
            new RaviaTestHostOptions { Localization = standalone }))
        {
            Assert.Equal(1, root.StaticSibling.RenderCount);
            Assert.NotNull(await host.FindByTextAsync("22 items"));
            Assert.NotNull(await host.FindByTextAsync("3rd"));
            Assert.NotNull(await host.FindByTextAsync("Admin Ada"));

            // Switch live across pl, ar, ja, and back to en — StaticSibling remains memoized (RenderCount == 1)!
            Assert.True(standalone.SetCulture("pl"));
            _ = host.Pump();
            Assert.NotNull(await host.FindByTextAsync("22 elementy"));
            Assert.NotNull(await host.FindByTextAsync("3. miejsce"));
            Assert.NotNull(await host.FindByTextAsync("Administrator Ada"));
            Assert.Equal(1, root.StaticSibling.RenderCount);

            Assert.True(standalone.SetCulture("ar"));
            _ = host.Pump();
            Assert.NotNull(await host.FindByTextAsync("22 ar-many"));
            Assert.Equal(1, root.StaticSibling.RenderCount);

            Assert.True(standalone.SetCulture("ja"));
            _ = host.Pump();
            Assert.NotNull(await host.FindByTextAsync("22 件"));
            Assert.NotNull(await host.FindByTextAsync("管理者 Ada"));
            Assert.Equal(1, root.StaticSibling.RenderCount);

            // Verify 0 B GC on steady-state frames including 0-arg ToString(), plurals, ordinals, select, dates/numbers, and AppStrings.For("pl-PL")!
            host.AssertSteadyStateZeroGc(warmupFrames: 5, measuredFrames: 120, label: "LaneBW1CompiledCatalog120Frames");

            // Warm all 4 live locale switches + frame pumps, then assert 0 B GC across full live SetCulture + Pump cycle!
            _ = standalone.SetCulture("en");
            _ = host.Pump();
            _ = standalone.SetCulture("pl");
            _ = host.Pump();
            _ = standalone.SetCulture("ar");
            _ = host.Pump();
            _ = standalone.SetCulture("ja");
            _ = host.Pump();

            long before = GC.GetAllocatedBytesForCurrentThread();
            _ = standalone.SetCulture("en");
            _ = host.Pump();
            _ = standalone.SetCulture("pl");
            _ = host.Pump();
            _ = standalone.SetCulture("ar");
            _ = host.Pump();
            _ = standalone.SetCulture("ja");
            _ = host.Pump();
            long after = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(0L, after - before);
        }

        // Verify linked mode observer passthrough + zero observer leak on unmount!
        var shared = new RaviaLocalization("en");
        var linked = new TestCompiledCatalog(shared);
        Assert.Equal(0, shared.ObserverCount);
        var linkedRoot = new ZeroGcL10nRoot(linked, externalSubtag);
        using (RaviaTestHost<ZeroGcL10nRoot> linkedHost = RaviaTestHost.Create(
            linkedRoot,
            new RaviaTestHostOptions { Localization = shared }))
        {
            // ComponentHost observer + linkedRoot observer = 2 on shared (zero self-subscription leak!).
            Assert.Equal(2, shared.ObserverCount);
            Assert.True(shared.SetCulture("pl"));
            _ = linkedHost.Pump();
            Assert.NotNull(await linkedHost.FindByTextAsync("22 elementy"));

            // Unmounting components drops linkedRoot's passthrough observer immediately (leaving only ComponentHost's own observer).
            linkedHost.ComponentHost.Clear();
            Assert.Equal(1, shared.ObserverCount);

            // Detaching host localization returns shared observer count to 0 (proving zero leaked observers).
            linkedHost.ComponentHost.Localization = null;
            Assert.Equal(0, shared.ObserverCount);
        }

        Assert.Equal(0, shared.ObserverCount);
    }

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

    [Fact]
    public void MustFail6_Utf8Formatting_OverflowRollback_LongMessagesOver256B_ParameterizedIndexer_AndInvariantFallback()
    {
        var catalog = new TestCompiledCatalog("en");

        // 1. Overflow rollback returns (false, bytesWritten == 0).
        Span<byte> tiny = stackalloc byte[3];
        Assert.False(catalog.ItemsCount(42).TryFormat(tiny, out int written, default, null));
        Assert.Equal(0, written);

        // 2. > 256 B UTF-8 message works cleanly in ISpanFormattable.TryFormat, ToString(), and WriteTo(IBufferWriter<byte>).
        string longPayload = new string('ą', 220); // 440 UTF-8 bytes (> 256 B stack buffer!)
        var msg = catalog.LongBanner(longPayload);
        string expected = "Banner:" + longPayload;

        Assert.Equal(expected, msg.ToString());

        char[] charBuf = new char[expected.Length];
        Assert.True(msg.TryFormat(charBuf, out int charsWritten, default, null));
        Assert.Equal(expected.Length, charsWritten);
        Assert.Equal(expected, new string(charBuf, 0, charsWritten));

        var writer = new ArrayBufferWriter<byte>(32); // Forces doubling in WriteTo!
        msg.WriteTo(writer);
        Assert.Equal(expected, Encoding.UTF8.GetString(writer.WrittenSpan));

        // 3. 0-arg keys resolve via TryGetUtf8/TryGetString; parameterized keys return false (never leak raw ICU source).
        Assert.True(catalog.TryGetUtf8("pageTitle", out ReadOnlySpan<byte> titleUtf8));
        Assert.Equal("Title", Encoding.UTF8.GetString(titleUtf8));
        Assert.Equal("Title", catalog.PageTitle.ToString());
        Assert.Equal("Title", Encoding.UTF8.GetString(catalog.PageTitle.AsUtf8()));

        Assert.False(catalog.TryGetUtf8("itemsCount", out _));
        Assert.False(catalog.TryGetString("itemsCount", out _));
        Assert.Equal("itemsCount", catalog["itemsCount"]);

        // 4. Unsupported/unknown culture tag gracefully falls back to index 0 (template locale) and CultureInfo.InvariantCulture without crashing.
        Assert.True(catalog.SetCulture("xx-Unknown"));
        Assert.Equal("Title", catalog.PageTitle.ToString());
        Assert.Equal("3 items", catalog.ItemsCount(3).ToString());
        Assert.True(ReferenceEquals(
            CultureInfo.InvariantCulture,
            RaviaCompiledLocalizationBase.GetOrWarmCulture(new CultureInfo?[1], ["not a culture!"], 0)));
    }

    [Fact]
    public void MustFail8_RaviaAppTargets_DefaultIcuFalse_AndLinkedModeLockstepSync()
    {
        // 1. Verify Ravia.App.targets defaults desktop InvariantGlobalization to false (still overridable via == '').
        string targetsPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Ravia.App", "buildTransitive", "Ravia.App.targets"));
        XDocument doc = XDocument.Load(targetsPath);
        XElement? invProp = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "InvariantGlobalization");
        Assert.NotNull(invProp);
        Assert.Equal("false", invProp!.Value.Trim(), ignoreCase: true);
        Assert.Contains("'$(InvariantGlobalization)' == ''", invProp.Attribute("Condition")?.Value ?? string.Empty, StringComparison.Ordinal);

        // 2. Verify linked mode synchronizes SetCulture, CultureEpoch, and fallback keys in lockstep without split-brain.
        var shared = new RaviaLocalization("en")
            .AddCulture("en", new() { ["legacy.key"] = "Legacy EN" })
            .AddCulture("pl", new() { ["legacy.key"] = "Legacy PL" });
        var linked = new TestCompiledCatalog(shared);

        Assert.Equal("Title", linked.PageTitle.ToString());
        Assert.Equal("Legacy EN", linked["legacy.key"]);

        uint epochBefore = linked.CultureEpoch;
        Assert.True(linked.SetCulture("pl"));
        Assert.Equal("pl", shared.CurrentCulture);
        Assert.Equal(shared.CultureEpoch, linked.CultureEpoch);
        Assert.True(linked.CultureEpoch > epochBefore);
        Assert.Equal("Tytuł", linked.PageTitle.ToString());
        Assert.Equal("Legacy PL", linked["legacy.key"]);

        // 3. Verify linked.ObserverCount mirrors shared.ObserverCount on subscribe/unsubscribe.
        var obs = new TestObserver();
        Assert.Equal(0, shared.ObserverCount);
        Assert.Equal(shared.ObserverCount, linked.ObserverCount);
        linked.Subscribe(obs);
        Assert.Equal(1, shared.ObserverCount);
        Assert.Equal(shared.ObserverCount, linked.ObserverCount);
        linked.Unsubscribe(obs);
        Assert.Equal(0, shared.ObserverCount);
        Assert.Equal(shared.ObserverCount, linked.ObserverCount);
    }

    [Fact]
    public void Coverage_LocalizedTextArities_Utf8FormatWriter_AndAllCldrOverloads()
    {
        CultureInfo en = CultureInfo.ReadOnly(new CultureInfo("en"));
        Span<byte> smallUtf8 = stackalloc byte[3];
        Span<byte> utf8Buf = stackalloc byte[256];
        Span<char> smallChars = stackalloc char[3];
        Span<char> charBuf = stackalloc char[256];

        // 1. 0-arg LocalizedText<TCatalog> formatting paths.
        var catalog = new TestCompiledCatalog();
        LocalizedText<TestCompiledCatalog> t0 = catalog.PageTitle;
        Assert.True(t0.TryFormat(utf8Buf, out int b0, default, null));
        Assert.Equal("Title", Encoding.UTF8.GetString(utf8Buf[..b0]));
        Assert.False(t0.TryFormat(smallUtf8, out _, default, null));
        Assert.True(t0.TryFormat(charBuf, out int c0, default, null));
        Assert.Equal("Title", new string(charBuf[..c0]));
        Assert.False(t0.TryFormat(smallChars, out _, default, null));
        Assert.Equal("Title", t0.ToString(null, null));
        var w0 = new ArrayBufferWriter<byte>(4);
        t0.WriteTo(w0);
        Assert.Equal("Title", Encoding.UTF8.GetString(w0.WrittenSpan));

        // 2. 1, 2, 3, and 4-arg LocalizedText<TFormatter, ...> paths + Utf8FormatWriter edge branches.
        var t1 = new LocalizedText<CovFmt1, string>(0, en, "Alpha");
        Assert.Equal("A:Alpha", t1.ToString());
        Assert.Equal("A:Alpha", t1.ToString(null, null));
        Assert.True(t1.TryFormat(utf8Buf, out int b1, default, null));
        Assert.Equal("A:Alpha", Encoding.UTF8.GetString(utf8Buf[..b1]));
        Assert.True(t1.TryFormat(charBuf, out int c1, default, null));
        Assert.Equal("A:Alpha", new string(charBuf[..c1]));
        var w1 = new ArrayBufferWriter<byte>(4);
        t1.WriteTo(w1);
        Assert.Equal("A:Alpha", Encoding.UTF8.GetString(w1.WrittenSpan));

        var t2 = new LocalizedText<CovFmt2, string, int>(0, en, "B", 42);
        Assert.Equal("B=42", t2.ToString());
        Assert.Equal("B=42", t2.ToString(null, null));
        Assert.True(t2.TryFormat(utf8Buf, out int b2, default, null));
        Assert.Equal("B=42", Encoding.UTF8.GetString(utf8Buf[..b2]));
        Assert.True(t2.TryFormat(charBuf, out int c2, default, null));
        Assert.Equal("B=42", new string(charBuf[..c2]));
        var w2 = new ArrayBufferWriter<byte>(4);
        t2.WriteTo(w2);
        Assert.Equal("B=42", Encoding.UTF8.GetString(w2.WrittenSpan));

        var t3 = new LocalizedText<CovFmt3, string, int, decimal>(0, en, "C", 7, 1.5m);
        Assert.Equal("C:7:1.50", t3.ToString());
        Assert.Equal("C:7:1.50", t3.ToString(null, null));
        Assert.True(t3.TryFormat(utf8Buf, out int b3, default, null));
        Assert.Equal("C:7:1.50", Encoding.UTF8.GetString(utf8Buf[..b3]));
        Assert.True(t3.TryFormat(charBuf, out int c3, default, null));
        Assert.Equal("C:7:1.50", new string(charBuf[..c3]));
        var w3 = new ArrayBufferWriter<byte>(4);
        t3.WriteTo(w3);
        Assert.Equal("C:7:1.50", Encoding.UTF8.GetString(w3.WrittenSpan));

        var t4 = new LocalizedText<CovFmt4, string, int, decimal, bool>(0, en, "D", 9, 2.5m, true);
        Assert.Equal("D:9:2.50:True", t4.ToString());
        Assert.Equal("D:9:2.50:True", t4.ToString(null, null));
        Assert.True(t4.TryFormat(utf8Buf, out int b4, default, null));
        Assert.Equal("D:9:2.50:True", Encoding.UTF8.GetString(utf8Buf[..b4]));
        Assert.True(t4.TryFormat(charBuf, out int c4, default, null));
        Assert.Equal("D:9:2.50:True", new string(charBuf[..c4]));
        Assert.False(t4.TryFormat(smallChars, out _, default, null));
        var w4 = new ArrayBufferWriter<byte>(4);
        t4.WriteTo(w4);
        Assert.Equal("D:9:2.50:True", Encoding.UTF8.GetString(w4.WrittenSpan));

        // Utf8FormatWriter edge cases (empty utf8/chars, null string, TryWriteBool, buffer overflow)
        var writerSmall = new Utf8FormatWriter(smallUtf8);
        Assert.True(writerSmall.TryWriteUtf8(ReadOnlySpan<byte>.Empty));
        Assert.True(writerSmall.TryWriteChars(ReadOnlySpan<char>.Empty));
        Assert.True(writerSmall.TryWriteString(null));
        Assert.True(writerSmall.TryWriteChars("ab".AsSpan()));
        Assert.False(writerSmall.TryWriteChars("cde".AsSpan()));
        Assert.False(writerSmall.TryWriteBool(false));
        Assert.False(writerSmall.TryWriteFormatted(123456, default, en));

        // 3. Exercise all public CldrPluralRules long/decimal/double overloads & edge values.
        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectCardinalOneOther(1L));
        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectCardinalOneOther(1m));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinalOneOther(1.5));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinalOneOther(double.NaN));

        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectCardinalFrench(0L));
        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectCardinalFrench(1.5m));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinalFrench(2.0));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinalFrench(double.PositiveInfinity));

        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectCardinalSpanish(1L));
        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectCardinalSpanish(1m));
        Assert.Equal(CldrPluralCategory.Many, CldrPluralRules.SelectCardinalSpanish(1_000_000.0));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinalSpanish(double.NaN));

        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectCardinalItalian(1L));
        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectCardinalItalian(1m));
        Assert.Equal(CldrPluralCategory.Many, CldrPluralRules.SelectCardinalItalian(1_000_000.0));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinalItalian(double.NaN));

        Assert.Equal(CldrPluralCategory.Few, CldrPluralRules.SelectCardinalPolish(2L));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinalPolish(1.5m));
        Assert.Equal(CldrPluralCategory.Many, CldrPluralRules.SelectCardinalPolish(5.0));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinalPolish(double.NaN));

        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectCardinalEastSlavic(21L));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinalEastSlavic(1.5m));
        Assert.Equal(CldrPluralCategory.Few, CldrPluralRules.SelectCardinalEastSlavic(2.0));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinalEastSlavic(double.NaN));

        Assert.Equal(CldrPluralCategory.Few, CldrPluralRules.SelectCardinalCzechSlovak(2L));
        Assert.Equal(CldrPluralCategory.Many, CldrPluralRules.SelectCardinalCzechSlovak(1.5m));
        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectCardinalCzechSlovak(1.0));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinalCzechSlovak(double.NaN));

        Assert.Equal(CldrPluralCategory.Zero, CldrPluralRules.SelectCardinalArabic(0L));
        Assert.Equal(CldrPluralCategory.Two, CldrPluralRules.SelectCardinalArabic(2m));
        Assert.Equal(CldrPluralCategory.Few, CldrPluralRules.SelectCardinalArabic(5.0));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinalArabic(double.NaN));

        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectCardinalLithuanian(21L));
        Assert.Equal(CldrPluralCategory.Many, CldrPluralRules.SelectCardinalLithuanian(1.5m));
        Assert.Equal(CldrPluralCategory.Few, CldrPluralRules.SelectCardinalLithuanian(3.0));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinalLithuanian(double.NaN));

        Assert.Equal(CldrPluralCategory.Few, CldrPluralRules.SelectCardinalRomanian(101L));
        Assert.Equal(CldrPluralCategory.Few, CldrPluralRules.SelectCardinalRomanian(1.5m));
        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectCardinalRomanian(1.0));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinalRomanian(double.NaN));

        Assert.Equal(CldrPluralCategory.Many, CldrPluralRules.SelectCardinalWelsh(6L));
        Assert.Equal(CldrPluralCategory.Few, CldrPluralRules.SelectCardinalWelsh(3m));
        Assert.Equal(CldrPluralCategory.Two, CldrPluralRules.SelectCardinalWelsh(2.0));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinalWelsh(double.NaN));

        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinalOtherOnly(1L));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinalOtherOnly(1m));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinalOtherOnly(1.0));

        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectOrdinalEnglish(1L));
        Assert.Equal(CldrPluralCategory.Two, CldrPluralRules.SelectOrdinalEnglish(2m));
        Assert.Equal(CldrPluralCategory.Few, CldrPluralRules.SelectOrdinalEnglish(3.0));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectOrdinalEnglish(double.NaN));

        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectOrdinalFrench(1L));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectOrdinalFrench(2m));
        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectOrdinalFrench(1.0));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectOrdinalFrench(double.NaN));

        Assert.Equal(CldrPluralCategory.Many, CldrPluralRules.SelectOrdinalItalian(8L));
        Assert.Equal(CldrPluralCategory.Many, CldrPluralRules.SelectOrdinalItalian(11m));
        Assert.Equal(CldrPluralCategory.Many, CldrPluralRules.SelectOrdinalItalian(800.0));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectOrdinalItalian(double.NaN));

        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectOrdinalSwedish(1L));
        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectOrdinalSwedish(2m));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectOrdinalSwedish(11.0));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectOrdinalSwedish(double.NaN));

        Assert.Equal(CldrPluralCategory.Few, CldrPluralRules.SelectOrdinalUkrainian(3L));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectOrdinalUkrainian(13m));
        Assert.Equal(CldrPluralCategory.Few, CldrPluralRules.SelectOrdinalUkrainian(23.0));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectOrdinalUkrainian(double.NaN));

        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectOrdinalOtherOnly(1L));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectOrdinalOtherOnly(1m));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectOrdinalOtherOnly(1.0));

        // SelectOrdinal(language, decimal/double) + scientific-notation double + decimal.MaxValue
        Assert.Equal(CldrPluralCategory.One, CldrPluralRules.SelectOrdinal("en", 21m));
        Assert.Equal(CldrPluralCategory.Two, CldrPluralRules.SelectOrdinal("en", 22.0));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectOrdinal("en", double.NaN));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinal("en", 1e-5));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinal("en", 1e20));
        Assert.Equal(CldrPluralCategory.Other, CldrPluralRules.SelectCardinal("en", decimal.MaxValue));
        Assert.Equal(CldrPluralCategory.Many, CldrPluralRules.SelectCardinal("es", 2_000_000m));

        // 4. RaviaCompiledLocalizationBase edge accessors & normalization paths.
        Assert.Equal("en", catalog.DefaultCulture);
        Assert.Equal("en", catalog.CurrentCulture);
        Assert.Throws<ArgumentException>(() => catalog.SetCulture("   "));
        Assert.False(catalog.SetCulture("en"));
        Assert.True(catalog.SetCulture(" pl_PL "));
        Assert.Equal("pl-PL", catalog.CurrentCulture);
        Assert.True(catalog.TryGetString("pageTitle", out string? plTitle));
        Assert.Equal("Tytuł", plTitle);
        Assert.Equal(0, RaviaCompiledLocalizationBase.MatchLocaleIndex(ReadOnlySpan<char>.Empty, ["en", "pl"]));
        Assert.True(ReferenceEquals(
            CultureInfo.InvariantCulture,
            RaviaCompiledLocalizationBase.GetOrWarmCulture(new CultureInfo?[1], ["en"], 5)));
        var sharedForUtf8 = new RaviaLocalization("en").AddCulture("en", new() { ["shared.only"] = "SharedValue" });
        var linkedForUtf8 = new TestCompiledCatalog(sharedForUtf8);
        Assert.True(linkedForUtf8.TryGetUtf8("shared.only", out ReadOnlySpan<byte> sharedUtf8));
        Assert.Equal("SharedValue", Encoding.UTF8.GetString(sharedUtf8));
    }

    private readonly struct CovFmt1 : ILocalizedFormatter1<string>
    {
        public static bool TryFormatUtf8(int localeIndex, CultureInfo culture, string a0, Span<byte> destination, out int bytesWritten)
        {
            var w = new Utf8FormatWriter(destination);
            if (!w.TryWriteUtf8("A:"u8) || !w.TryWriteString(a0)) { bytesWritten = 0; return false; }
            bytesWritten = w.BytesWritten;
            return true;
        }
    }

    private readonly struct CovFmt2 : ILocalizedFormatter2<string, int>
    {
        public static bool TryFormatUtf8(int localeIndex, CultureInfo culture, string a0, int a1, Span<byte> destination, out int bytesWritten)
        {
            var w = new Utf8FormatWriter(destination);
            if (!w.TryWriteString(a0) || !w.TryWriteUtf8("="u8) || !w.TryWriteFormatted(a1, default, culture)) { bytesWritten = 0; return false; }
            bytesWritten = w.BytesWritten;
            return true;
        }
    }

    private readonly struct CovFmt3 : ILocalizedFormatter3<string, int, decimal>
    {
        public static bool TryFormatUtf8(int localeIndex, CultureInfo culture, string a0, int a1, decimal a2, Span<byte> destination, out int bytesWritten)
        {
            var w = new Utf8FormatWriter(destination);
            if (!w.TryWriteString(a0) || !w.TryWriteUtf8(":"u8) || !w.TryWriteFormatted(a1, default, culture) || !w.TryWriteUtf8(":"u8) || !w.TryWriteFormatted(a2, "N2".AsSpan(), culture)) { bytesWritten = 0; return false; }
            bytesWritten = w.BytesWritten;
            return true;
        }
    }

    private readonly struct CovFmt4 : ILocalizedFormatter4<string, int, decimal, bool>
    {
        public static bool TryFormatUtf8(int localeIndex, CultureInfo culture, string a0, int a1, decimal a2, bool a3, Span<byte> destination, out int bytesWritten)
        {
            var w = new Utf8FormatWriter(destination);
            if (!w.TryWriteString(a0) || !w.TryWriteUtf8(":"u8) || !w.TryWriteFormatted(a1, default, culture) || !w.TryWriteUtf8(":"u8) || !w.TryWriteFormatted(a2, "N2".AsSpan(), culture) || !w.TryWriteUtf8(":"u8) || !w.TryWriteBool(a3)) { bytesWritten = 0; return false; }
            bytesWritten = w.BytesWritten;
            return true;
        }
    }

    private sealed class TestObserver : IRaviaObserver
    {
        public void OnObservableChanged()
        {
        }
    }
}
