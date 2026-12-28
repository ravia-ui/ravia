using Ravia;
using Ravia.Testing;
using Xunit;

namespace StyledConsumerApp.Tests;

public sealed class PackagedStylingTests
{
    public static TheoryData<string, float, float, float?, float> Systems => new()
    {
        { "Default", 6f, 12f, null, 140f },
        { "Glass", 10f, 16f, null, 180f },
        { "Compact", 4f, 8f, 120f, 96f },
    };

    [Theory]
    [MemberData(nameof(Systems))]
    public async Task PackagedControls_FollowEachSystem_AndLocalClassChangesOnlyItsOwnProperty(
        string system, float vertical, float horizontal, float? width, float meterWidth)
    {
        using RaviaTestHost host = CreateHost();
        await host.WaitForSettledAsync();
        Switch(host, system);

        foreach (string origin in new[] { "raw", "packed" })
        {
            ElementNode global = await NodeAsync(host, $"global-{origin}");
            Assert.Equal(new Edges(vertical, horizontal, vertical, horizontal), global.Style.Padding);

            ElementNode local = await NodeAsync(host, $"local-{origin}");
            Assert.Equal(new Edges(vertical, 20f, vertical, 20f), local.Style.Padding);

            // Default padding equals the control's own, so only the color proves that the Default file was applied.
            Assert.Equal((ushort)RaviaThemeTokens.ContentSlot, global.Style.TextColor.PaletteIndex);
            Assert.Equal((ushort)RaviaThemeTokens.ContentSlot, local.Style.TextColor.PaletteIndex);

            if (width is float expected)
            {
                Assert.Equal(Dimension.Px(expected), global.Style.Width);
                Assert.Equal(Dimension.Px(expected), local.Style.Width);
            }

            UiElementRef? element = await host.FindByKeyAsync($"local-{origin}");
            Assert.Equal(system == "Glass", host.Arena.GetNodeFxDescriptors(element!.NodeIndex).Length > 0);
        }

        foreach ((string testId, float expected) in new[] { ("packed-meter", meterWidth), ("packed-meter-local", 160f) })
        {
            UiElementRef meter = (await host.FindByKeyAsync(testId))!;
            ElementNode node = host.Arena.ActiveNodes[(int)meter.NodeIndex];
            Assert.Equal(Dimension.Px(expected), node.Style.Width);
            Assert.Equal(expected, meter.Bounds.Width, 0.5f);
            Assert.Equal(expected * 0.6f, host.Arena.ActiveLayoutBoxes[(int)node.FirstChildIndex].Width, 0.5f);
        }

        host.AssertNoDuplicateTargets();
    }

    [Fact]
    public async Task PackagedMeterFill_FollowsAReplacedPalette_WithoutRebuildingTheLibrary()
    {
        using RaviaTestHost host = CreateHost();
        await host.WaitForSettledAsync();

        ColorToken fill = await FillAsync(host);
        Assert.Equal((ushort)RaviaThemeTokens.BrandSlot, fill.PaletteIndex);
        Assert.Equal(ThemeColorRgba.FromHexRgba(0x2563EBFFu), host.Controller.ActivePalette.GetColor(fill.PaletteIndex));

        DesignSystemId before = host.Appearance!.Current.EffectiveSystemId;
        Assert.True(host.Appearance.SetColorScheme(ColorScheme.Dark));
        _ = host.PumpAndSettle();

        fill = await FillAsync(host);
        Assert.Equal((ushort)RaviaThemeTokens.BrandSlot, fill.PaletteIndex);
        Assert.Equal(ThemeColorRgba.FromHexRgba(0x60A5FAFFu), host.Controller.ActivePalette.GetColor(fill.PaletteIndex));
        Assert.Equal(before, host.Appearance.Current.EffectiveSystemId);
    }

    [Theory]
    [InlineData("local-raw")]
    [InlineData("local-packed")]
    public async Task SwitchingSystems_KeepsFocusStateIdentityAndScheme_WithoutAllocating(string testId)
    {
        using RaviaTestHost host = CreateHost();
        await host.WaitForSettledAsync();
        await host.TapAsync(UiTarget.ByKey(testId));
        await host.WaitForSettledAsync();

        UiElementRef before = (await host.FindByKeyAsync(testId))!;
        Assert.True(before.IsFocused);

        foreach (string system in new[] { "Glass", "Compact", "Default" })
        {
            Switch(host, system);
            UiElementRef after = (await host.FindByKeyAsync(testId))!;
            Assert.Equal(before.ComponentId, after.ComponentId);
            Assert.Equal(before.StableKey, after.StableKey);
            Assert.True(after.IsFocused, $"{testId} lost focus in {system}.");
            Assert.Equal("Clicks: 1", (await host.FindByKeyAsync("clicks"))!.Text);
            Assert.Equal(ColorScheme.Light, host.Appearance!.Current.RequestedColorScheme);
        }

        Assert.False(host.Appearance!.SetDesignSystem(DesignSystemId.FromName("missing")));
        Assert.Equal(DesignSystems.Default, host.Appearance.Current.EffectiveSystemId);
        host.AssertSteadyStateZeroGc(warmupFrames: 3, measuredFrames: 20, label: "PackagedStyling");
    }

    [Fact]
    public void SmokeCheck_PassesAgainstTheSamePackages() => PackagedStylingCheck.Run();

    private static RaviaTestHost CreateHost()
    {
        RaviaAppBuilder builder = RaviaAppBuilder.Create();
        App.Configure(builder);
        return RaviaTestHost.Create(
            builder,
            new RaviaTestHostOptions { LogicalWidth = 800f, LogicalHeight = 520f, DpiScale = 1f });
    }

    private static void Switch(RaviaTestHost host, string system)
    {
        _ = host.Appearance!.SetDesignSystem(DesignSystemId.FromName(system));
        _ = host.PumpAndSettle();
        Assert.Equal(DesignSystemId.FromName(system), host.Appearance.Current.EffectiveSystemId);
    }

    private static async Task<ColorToken> FillAsync(RaviaTestHost host)
    {
        ElementNode meter = await NodeAsync(host, "packed-meter");
        return host.Arena.ActiveNodes[(int)meter.FirstChildIndex].Style.Background;
    }

    private static async Task<ElementNode> NodeAsync(RaviaTestHost host, string testId)
    {
        UiElementRef? element = await host.FindByKeyAsync(testId);
        Assert.NotNull(element);
        return host.Arena.ActiveNodes[(int)element.NodeIndex];
    }
}
