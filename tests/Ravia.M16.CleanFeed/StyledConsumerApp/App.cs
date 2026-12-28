using Ravia;

namespace StyledConsumerApp;

public static class App
{
    public static void Configure(RaviaAppBuilder builder)
    {
        // Runs inside the published NativeAOT binary, so trimming cannot silently drop packaged styling.
        if (Array.Exists(Environment.GetCommandLineArgs(), static a => string.Equals(a, "--smoke-check", StringComparison.Ordinal)))
        {
            PackagedStylingCheck.Run();
            Console.WriteLine("PackagedStyling=PASS (Default, Glass, Compact)");
        }

        builder
            .UseWindowTitle("StyledConsumerApp")
            .UseInitialSize(800f, 520f)
            .UseTheme(light: RaviaThemeTokens.Light, dark: RaviaThemeTokens.Dark)
            .UseStyleProviders(RaviaStyleProviders.Default, RaviaStyleProviders.Glass, RaviaStyleProviders.Compact)
            .UseDesignSystem(DesignSystems.Default)
            .UseColorScheme(ColorScheme.Light)
            .UseRoot<MainView>();
    }
}
