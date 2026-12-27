using Ravia;

namespace __RAVIA_SAFE_NAMESPACE__;

/// <summary>Cross-platform application bootstrapper consumed by Ravia CNG entrypoints.</summary>
public static class App
{
    /// <summary>
    /// Configures shared window options, custom <see cref="RaviaThemeTokens"/> palettes, switchable
    /// design-system providers (<c>Default</c>, <c>Glass</c>, <c>Compact</c>), and the root component.
    /// </summary>
    public static void Configure(RaviaAppBuilder builder)
    {
        builder
            .UseWindowTitle("RaviaStyledApp")
            .UseInitialSize(1024f, 680f)
            .UseTheme(light: RaviaThemeTokens.Light, dark: RaviaThemeTokens.Dark)
            .UseStyleProviders(
                RaviaStyleProviders.Default,
                RaviaStyleProviders.Glass,
                RaviaStyleProviders.Compact)
            .UseDesignSystem(DesignSystems.Glass)
            .UseColorScheme(ColorScheme.System)
            .UseRoot<MainView>();
    }
}
