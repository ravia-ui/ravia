using Ravia.Camera;
using Ravia.Diagnostics;
using Ravia.Video;

namespace Ravia.Learn.Snippets;

internal static class LaneEM9c3PluginSnippets
{
    private sealed class DemoRoot : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b) =>
            b.Text(Style.Default, "Plugins Ready"u8, b.OwnerId.Value, 1u);
    }

    public static RaviaAppConfiguration ConfigureWithGeneratedPluginsAndOverrides()
    {
        #region m9c3-app-override-precedence
        // CNG emits RaviaPlugins.g.cs automatically for plugins in ravia.plugins.json.
        // Portable fallback calls (UseCamera / UseVideo) use RegisterDefaultIfMissing so they
        // never overwrite generated native adapters, and ReplaceBridgeService<T> always wins
        // strictly after plugins and before eager root mount:
        RaviaAppBuilder builder = RaviaAppBuilder.Create()
            .UseWindowTitle("Scanner Terminal")
            .UseCamera()
            .UseVideo()
            .ReplaceBridgeService<ICameraService>(UnsupportedCameraService.Instance)
            .UseRoot<DemoRoot>();

        return builder.BuildConfiguration();
        #endregion
    }

    public static RaviaAppConfiguration OptOutGeneratedPluginsInTest()
    {
        #region m9c3-disable-generated-plugins
        // Headless unit tests can isolate a builder from head-level generated plugins cleanly:
        RaviaAppBuilder builder = RaviaAppBuilder.Create()
            .UseGeneratedPlugins(false)
            .UseRoot<DemoRoot>();

        return builder.BuildConfiguration();
        #endregion
    }

    public static async Task<DiagnosticsPluginsSnapshot> InspectActivatedPluginsAsync(
        RaviaRemoteDriver driver,
        CancellationToken ct)
    {
        #region m9c3-diagnostics-get-plugins
        // Inspect generated vs. manual IRaviaPlugin registrations, claimed bridge services,
        // and NativeView keys in Debug / EnableRaviaDiagnostics=true builds (0 B in Release):
        DiagnosticsPluginsSnapshot snapshot = await driver.GetPluginsAsync(ct);
        return snapshot;
        #endregion
    }
}
