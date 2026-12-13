using Ravia;

namespace RaviaStarterApp;

/// <summary>Cross-platform application bootstrapper consumed by Ravia CNG entrypoints.</summary>
public static class App
{
    /// <summary>Configures shared window options, plugins, services, and the root component.</summary>
    public static void Configure(RaviaAppBuilder builder)
    {
        builder
            .UseWindowTitle("RaviaStarterApp")
            .UseInitialSize(1024f, 680f)
            .UseFocusRingMode(FocusRingMode.ExplicitOnly)
            .UseRoot<AppShell>(_ =>
            {
                var (root, _, _) = AppBootstrap.CreateShell();
                root.OwnsControllers = true;
                return root;
            });
    }
}
