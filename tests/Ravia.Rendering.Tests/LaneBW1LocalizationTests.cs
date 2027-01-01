using Ravia.Testing;
using Xunit;
using static Ravia.Tests.LaneBW1LocalizationTestsSupport;

namespace Ravia.Rendering.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneBW1LocalizationTests
{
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
}
