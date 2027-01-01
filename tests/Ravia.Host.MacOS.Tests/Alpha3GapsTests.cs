using Ravia.Host.MacOS.Bridge;
using Xunit;

namespace Ravia.Host.MacOS.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class Alpha3GapsTests
{
    // ── Must-Fail #7 (G9): Default macOS Application menu spec ────────────────────────────────

    [Fact]
    public void MacOsMenuBar_BuildDefaultAppMenuSpec_ProducesStandardItemsAndFallbackTitle()
    {
        MacOsDefaultAppMenuItemSpec[] items = MacOsMenuBar.BuildDefaultAppMenuSpec("Perfect Timeline");
        Assert.Equal(5, items.Length);
        Assert.Equal("Hide Perfect Timeline", items[0].Title);
        Assert.Equal("hide:", items[0].SelectorName);
        Assert.Equal("h", items[0].KeyEquivalent);
        Assert.Equal(MacOsMenuBuilder.NsEventModifierFlagCommand, items[0].ModifierMask);

        Assert.Equal("Hide Others", items[1].Title);
        Assert.Equal("hideOtherApplications:", items[1].SelectorName);
        Assert.Equal(
            MacOsMenuBuilder.NsEventModifierFlagCommand | MacOsMenuBuilder.NsEventModifierFlagOption,
            items[1].ModifierMask);

        Assert.Equal("Show All", items[2].Title);
        Assert.Equal("unhideAllApplications:", items[2].SelectorName);

        Assert.True(items[3].IsSeparator);

        Assert.Equal("Quit Perfect Timeline", items[4].Title);
        Assert.Equal("q", items[4].KeyEquivalent);
        Assert.True(items[4].IsQuitAction);

        MacOsDefaultAppMenuItemSpec[] fallback = MacOsMenuBar.BuildDefaultAppMenuSpec("   ");
        Assert.Equal("Hide Ravia App", fallback[0].Title);
        Assert.Equal("Quit Ravia App", fallback[4].Title);

        // SmokeCheckMode and populated pre-existing mainMenu must skip default menu installation,
        // while a nil mainMenu or an AppKit-synthesized empty Application submenu stub must install it.
        Assert.True(Ravia.Host.MacOS.MacOsWindowBackend.ShouldInstallDefaultAppMenu(
            smokeCheckMode: false, existingMainMenu: 0, existingAppSubmenuItemCount: 0));
        Assert.True(Ravia.Host.MacOS.MacOsWindowBackend.ShouldInstallDefaultAppMenu(
            smokeCheckMode: false, existingMainMenu: 1, existingAppSubmenuItemCount: 0));
        Assert.False(Ravia.Host.MacOS.MacOsWindowBackend.ShouldInstallDefaultAppMenu(
            smokeCheckMode: true, existingMainMenu: 0, existingAppSubmenuItemCount: 0));
        Assert.False(Ravia.Host.MacOS.MacOsWindowBackend.ShouldInstallDefaultAppMenu(
            smokeCheckMode: false, existingMainMenu: 1, existingAppSubmenuItemCount: 5));
    }
}
