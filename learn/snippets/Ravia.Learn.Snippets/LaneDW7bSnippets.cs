using Ravia.Host;
using Ravia.MapLibre;
using Ravia.Maps;
using Ravia.Video;

namespace Ravia.Learn.Snippets.LaneDW7b;

public static class LiveStartupAndServiceFallbackExamples
{
    // #region LaneDW7b_StartupAndFailureReporter
    public static RaviaAppBuilder ConfigureDesktopStartupWithFallback(string[] args)
    {
        return RaviaAppBuilder.Create()
            .UseWindowTitle("Ravia Live Fallback App")
            .UseInitialSize(960f, 620f)
            .UseRendererMode(RaviaRendererMode.Auto)
            .UseRendererArgs(args)
            .UseRendererFailureReporter(new ConsoleRendererFailureReporter());
    }

    public static RaviaRendererFailureMessage FormatTerminalStartupError(
        in RaviaRendererFailureInfo failure,
        ReadOnlySpan<RaviaRendererAttemptRecord> attempts) =>
        RaviaRendererFailureFormatter.Format(in failure, attempts);
    // #endregion LaneDW7b_StartupAndFailureReporter

    // #region LaneDW7b_ServiceFallback
    public static Ravia.Video.Video CreateCpuSafeVideoControl(object owner, ComponentId ownerId, bool drmProtected)
    {
        return new Ravia.Video.Video
        {
            Source = "synthetic://nv12",
            Title = "Feature Playback",
            DrmProtected = drmProtected,
            AutoPlay = false,
            Fallback = new RenderFragment<VideoControlsContext>(
                owner,
                ownerId,
                static (object _, scoped ref FrameBuilder b, ComponentId _, uint _, in VideoControlsContext ctx) =>
                {
                    Style boxStyle = Style.Default with
                    {
                        Width = Dimension.Percent(100f),
                        Height = Dimension.Percent(100f),
                        AlignItems = AlignItems.Center,
                        JustifyContent = JustifyContent.Center,
                        Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                    };
                    Style textStyle = Style.Default with
                    {
                        FontSize = 13f,
                        FontWeight = 600,
                        TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
                    };
                    _ = b.OpenBox(in boxStyle);
                    _ = b.Text(in textStyle, ctx.DrmProtected ? "Protected video requires GPU"u8 : "Video requires GPU"u8);
                    b.CloseBox();
                }),
        };
    }

    public static MapLibreView CreateMapLibreWith2DFallback(
        IMapTileSource offlineTiles,
        ComponentId ownerId)
    {
        MapLibreController cpuController = MapLibreController.CreateUnavailable(
            "3D vector map requires hardware GPU; showing 2D Canvas tiles.");
        return new MapLibreView
        {
            Controller = cpuController,
            AriaLabel = "Expedition Route Map",
            Fallback = new RenderFragment<MapViewportSnapshot>(
                offlineTiles,
                ownerId,
                static (object state, scoped ref FrameBuilder b, ComponentId _, uint _, in MapViewportSnapshot viewport) =>
                {
                    _ = viewport;
                    var tileSource = (IMapTileSource)state;
                    Style cardStyle = Style.Default with
                    {
                        Width = Dimension.Percent(100f),
                        Height = Dimension.Percent(100f),
                        AlignItems = AlignItems.Center,
                        JustifyContent = JustifyContent.Center,
                        Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                    };
                    Style labelStyle = Style.Default with
                    {
                        FontSize = 12f,
                        TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
                    };
                    _ = b.OpenBox(in cardStyle);
                    _ = b.Text(in labelStyle, $"{tileSource.Attribution}");
                    b.CloseBox();
                }),
        };
    }

    public static MapView Create2DCpuMapView() =>
        new()
        {
            TileSource = new ProceduralMapTileSource(darkTheme: true),
            Interactive = true,
            AriaLabel = "2D Offline Slippy Map",
        };
    // #endregion LaneDW7b_ServiceFallback
}
