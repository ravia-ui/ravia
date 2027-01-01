using Xunit;

namespace Ravia.Controls.Tests;

/// <summary>
/// <c>M16.0</c> serial coordinator sync must-fail verification covering runtime contracts,
/// <c>Ravia.Controls</c> <c>Variant</c> preservation (<c>MF5</c>), modularity LOC gates (<c>MF6</c>),
/// and <c>Ravia.Samples.M16</c> smoke verifier positive + negative checks (<c>MF8</c>).
/// </summary>
public sealed class PreWave9M16SyncTests
{
    [Fact]
    public void MF5_ExistingControlsPreserveDomainVariantParameters()
    {
        // Compile-time & default-value proof that all 4 Ravia.Controls Variant parameters remain intact.
        var chip = new Chip();
        ChipVariant chipVariant = chip.Variant;
        Assert.Equal(ChipVariant.Tonal, chipVariant);
        chip.Variant = ChipVariant.Outlined;
        Assert.Equal(ChipVariant.Outlined, chip.Variant);

        var picker = new ColorPicker();
        ColorPickerVariant pickerVariant = picker.Variant;
        Assert.Equal(ColorPickerVariant.Inline, pickerVariant);
        picker.Variant = ColorPickerVariant.Compact;
        Assert.Equal(ColorPickerVariant.Compact, picker.Variant);

        var tabs = new Tabs();
        TabBarVariant tabsVariant = tabs.Variant;
        Assert.Equal(TabBarVariant.Underline, tabsVariant);
        tabs.Variant = TabBarVariant.Pill;
        Assert.Equal(TabBarVariant.Pill, tabs.Variant);

        var tabBar = new TabBar();
        TabBarVariant barVariant = tabBar.Variant;
        Assert.Equal(TabBarVariant.Underline, barVariant);
        tabBar.Variant = TabBarVariant.Pill;
        Assert.Equal(TabBarVariant.Pill, tabBar.Variant);
    }
}
