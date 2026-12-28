using Ravia.Samples.M16.Web;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Uses providers that a normal build generated for a library: lookup by ID, reload while the page is open, and page
/// state across a system switch. Reload changes process-wide state, so the class runs in the serial collection.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneEM16E9cGeneratedProviderTests : IDisposable
{
    public void Dispose()
    {
        // Leaves fresh providers and an empty reload registry for later tests.
        RaviaStyleProviders.ResetCache();
        RaviaStyleReloadRegistry.ResetForTests();
    }

    [Fact]
    public void EverySystem_IsFoundByItsId_AndAnUnknownIdIsNot()
    {
        Assert.Equal(DesignSystems.CreateAllIds(), DesignSystems.AllIds.ToArray());
        Assert.Equal(DesignSystems.CreateAllIds(), RaviaStyleProviders.All.Select(static p => p.Id));

        foreach (DesignSystemId id in DesignSystems.CreateAllIds())
        {
            Assert.True(RaviaStyleProviders.TryGet(id, out IStyleProvider? cached));
            Assert.True(RaviaStyleProviders.TryCreate(id, out ImmutableStyleProvider? created, version: 7u));
            Assert.Equal(id, cached!.Id);
            Assert.Equal(id, created!.Id);
            Assert.Equal(7u, created.Version);
            Assert.NotSame(cached, created);
        }

        DesignSystemId missing = DesignSystemId.FromName("missing");
        Assert.False(RaviaStyleProviders.TryGet(missing, out IStyleProvider? noCached));
        Assert.False(RaviaStyleProviders.TryCreate(missing, out ImmutableStyleProvider? noCreated));
        Assert.Null(noCached);
        Assert.Null(noCreated);
    }

    [Fact]
    public async Task Reload_KeepsAnOpenPageAndItsState()
    {
        int clicks = 0;
        using RaviaTestHost host = CreateHost(() => clicks++);
        await host.WaitForSettledAsync();
        await host.TapAsync(UiTarget.ByAriaLabel("p:btn-local"));
        await host.WaitForSettledAsync();
        UiElementRef before = (await host.FindByAriaLabelAsync("p:btn-local"))!;
        uint oldVersion = RaviaStyleProviders.CurrentVersion;

        Assert.True(RaviaStyleProviders.TryReload(out uint version, out string? error), error);
        _ = host.PumpAndSettle();

        UiElementRef after = (await host.FindByAriaLabelAsync("p:btn-local"))!;
        Assert.True(version > oldVersion);
        Assert.Equal(version, host.Appearance!.ActiveProvider!.Version); // the open page uses the reloaded styles
        Assert.Equal(version, RaviaStyleProviders.CurrentVersion);
        Assert.Null(RaviaStyleProviders.LastReloadError);
        Assert.All(RaviaStyleProviders.All, p => Assert.Equal(version, p.Version));
        Assert.Equal(before.ComponentId, after.ComponentId);
        Assert.Equal(before.Bounds, after.Bounds);
        Assert.True(after.IsFocused);
        Assert.Equal(1, clicks);
    }

    [Theory]
    [InlineData("throws", StyleReloadFailureKind.BuildFailed)]
    [InlineData("system removed", StyleReloadFailureKind.ValidationFailed)]
    [InlineData("old version", StyleReloadFailureKind.ValidationFailed)]
    [InlineData("shape changed", StyleReloadFailureKind.ManifestShapeChanged)]
    public void FailedReload_KeepsTheLastGoodStyles_AndReportsWhy(string failure, StyleReloadFailureKind expected)
    {
        ImmutableStyleProvider[] good = RaviaStyleProviders.All;
        uint goodVersion = RaviaStyleProviders.CurrentVersion;

        bool reloaded = RaviaStyleProviders.TryReload(
            out uint activeVersion,
            out string? error,
            next => failure switch
            {
                "throws" => throw new InvalidOperationException("broken stylesheet"),
                "system removed" => RaviaStyleProviders.CreateAll(next)[..2],
                "old version" => RaviaStyleProviders.CreateAll(goodVersion),
                _ => RaviaStyleProviders.CreateAll(next),
            },
            failure == "shape changed" ? 1UL : null);

        Assert.False(reloaded);
        Assert.False(string.IsNullOrEmpty(error));
        Assert.Equal(error, RaviaStyleProviders.LastReloadError);
        Assert.Equal(expected, RaviaStyleProviders.LastReloadFailureKind);
        Assert.Equal(goodVersion, activeVersion);
        Assert.Equal(goodVersion, RaviaStyleProviders.CurrentVersion);
        Assert.Equal(good, RaviaStyleProviders.All);

        // The next valid reload clears the error.
        Assert.True(RaviaStyleProviders.TryReload(out _, out string? later), later);
        Assert.Null(RaviaStyleProviders.LastReloadError);
        Assert.Equal(StyleReloadFailureKind.None, RaviaStyleProviders.LastReloadFailureKind);
    }

    [Fact]
    public async Task ClicksAndSliderValue_SurviveEverySystemSwitch()
    {
        int clicks = 0;
        GlobalStylingParityView? view = null;
        using RaviaTestHost host = CreateHost(() => clicks++, v => view = v);
        await host.WaitForSettledAsync();

        // One raw and one packaged button use the same handler.
        await host.TapAsync(UiTarget.ByAriaLabel("p:btn-local"));
        await host.TapAsync(UiTarget.ByAriaLabel("p:acme-local"));
        await host.TapAsync(UiTarget.ByAriaLabel("p:slider"));
        await host.WaitForSettledAsync();
        Assert.Equal(2, clicks);
        double level = view!.Level;
        Assert.NotEqual(64.0, level);

        foreach (DesignSystemId id in new[] { DesignSystems.Glass, DesignSystems.Compact, DesignSystems.Default })
        {
            Assert.True(host.Appearance!.SetDesignSystem(id));
            _ = host.PumpAndSettle();
            Assert.Equal(level, view.Level);
        }

        Assert.Equal(2, clicks);
    }

    private static RaviaTestHost CreateHost(Action onIncrement, Action<GlobalStylingParityView>? created = null)
    {
        RaviaAppBuilder builder = RaviaAppBuilder.Create()
            .UseTheme(light: RaviaThemeTokens.Light, dark: RaviaThemeTokens.Dark)
            .UseStyleProviders(RaviaStyleProviders.Default, RaviaStyleProviders.Glass, RaviaStyleProviders.Compact)
            .UseDesignSystem(DesignSystems.Default)
            .UseRoot(_ =>
            {
                var view = new GlobalStylingParityView { OnIncrement = new RaviaCallback(onIncrement, static owner => ((Action)owner)()) };
                created?.Invoke(view);
                return view;
            });
        return RaviaTestHost.Create(builder, new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 440f, DpiScale = 1f });
    }
}
