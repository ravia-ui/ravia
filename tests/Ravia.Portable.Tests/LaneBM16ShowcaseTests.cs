using Acme.Controls;
using Xunit;

namespace Ravia.Portable.Tests;

/// <summary>
/// Wave <c>9E</c> Slice <c>B9e</c> reload readiness test:
/// verifies failed style reload retains last-good rules across scheme toggles.
/// </summary>
public sealed class LaneBM16ShowcaseTests
{
    [Fact]
    public void B9e_MF5_F5Readiness_FailedReloadPreservesLastGoodAcrossSchemeToggle()
    {
        RaviaStyleReloadRegistry.ResetForTests();
        try
        {
            var key = new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget);
            ImmutableStyleProvider glassV1 = ImmutableStyleProvider.Create(
                M16FakeStyleProviders.GlassId,
                "Glass",
                version: 1u,
                rules: [new StyleRuleEntry(key, StyleOverride.Empty.WithPadding(Edges.All(8f)))]);
            ImmutableStyleProvider glassV2 = ImmutableStyleProvider.Create(
                M16FakeStyleProviders.GlassId,
                "Glass",
                version: 2u,
                rules: [new StyleRuleEntry(key, StyleOverride.Empty.WithPadding(Edges.All(14f)))]);
            ImmutableStyleProvider compactV1 = ImmutableStyleProvider.Create(
                M16FakeStyleProviders.CompactId,
                "Compact",
                version: 1u,
                rules: [new StyleRuleEntry(key, StyleOverride.Empty.WithPadding(Edges.All(4f)))]);
            ImmutableStyleProvider compactV2 = ImmutableStyleProvider.Create(
                M16FakeStyleProviders.CompactId,
                "Compact",
                version: 2u,
                rules: [new StyleRuleEntry(key, StyleOverride.Empty.WithPadding(Edges.All(6f)))]);

            var appearance = new FakeAppearanceHostService(
                M16FakeStyleProviders.GlassId,
                ColorScheme.Light,
                SystemColorScheme.Light,
                [glassV1, compactV1]);

            var host = new ComponentHost();
            host.AttachStyleProvider(glassV1);
            var impacts = new List<StyleImpact>();
            var target = new RecordingStyleTarget(host, impacts);
            using IWindowAppearanceHandle windowHandle = appearance.CreateWindow(target);

            // 1. Valid reload commits v2 -> host switches to Glass v2 (14px padding).
            var v2Snapshot = new StyleReloadSnapshot(2u, [glassV2, compactV2], 0x1234UL);
            RaviaStyleReloadRegistry.PublishCommittedReload(v2Snapshot);
            StyleImpact reloadImpact = RaviaStyleReloadRegistry.ApplyLatestProviderOnUiThread(host);
            Assert.NotEqual(StyleImpact.None, reloadImpact);
            Assert.Equal(2u, host.ActiveStyleProvider!.Version);

            // 2. Failed reload retains Glass v2 and fires 0 events.
            int eventsAfterFail = 0;
            Action<StyleReloadSnapshot> listener = _ => eventsAfterFail++;
            RaviaStyleReloadRegistry.ProvidersReloaded += listener;
            try
            {
                RaviaStyleReloadRegistry.RecordFailedReload(2u, StyleReloadFailureKind.BuildFailed, "syntax error");
                Assert.Equal(0, eventsAfterFail);
                Assert.Equal(2u, RaviaStyleReloadRegistry.LastGoodSnapshot!.Value.Version);
                Assert.Equal(StyleImpact.None, RaviaStyleReloadRegistry.ApplyLatestProviderOnUiThread(host));
            }
            finally
            {
                RaviaStyleReloadRegistry.ProvidersReloaded -= listener;
            }

            // 3. Subsequent Light <-> Dark scheme switch still preserves Glass v2 rules with PaletteOnly impact!
            impacts.Clear();
            appearance.SetApplicationColorScheme(ColorScheme.Dark);
            Assert.Contains(StyleImpact.PaletteOnly, impacts);
            Assert.Equal(2u, host.ActiveStyleProvider!.Version);
            var ctx = new ComponentStyleContext(host.ActiveStyleProvider, M16FakeStyleProviders.ButtonTarget, StyleVariantId.None, false, StyleConditionFlags.None, StyleBreakpointBucket.None, StyleScopeChain.Empty);
            Assert.Equal(Edges.All(14f), ctx.ResolveRoot(StyleOverride.None, StyleOverride.None).Values.Padding);
        }
        finally
        {
            RaviaStyleReloadRegistry.ResetForTests();
        }
    }

    private sealed class RecordingStyleTarget(ComponentHost host, List<StyleImpact> impacts) : IStyleInvalidationTarget
    {
        public void InvalidateStyles(uint styleVersion, StyleImpact impact)
        {
            impacts.Add(impact);
            host.InvalidateStyles(styleVersion, impact);
        }
    }
}
