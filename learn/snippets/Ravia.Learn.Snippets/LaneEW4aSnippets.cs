using Ravia.Bridge;

namespace Ravia.Learn.Snippets;

public static class LaneEW4aSnippets
{
    #region ZeroPlatformsAppEntry
    /// <summary>
    /// Single cross-platform bootstrapper consumed by Ravia CNG entrypoints across
    /// Desktop, iOS, Android, and Browser WebAssembly (imports only <c>Ravia</c>).
    /// </summary>
    public static class App
    {
        public static void Configure(RaviaAppBuilder builder)
        {
            builder
                .UseWindowTitle("My Notes")
                .UseInitialSize(1024f, 680f)
                .UseFocusRingMode(FocusRingMode.ExplicitOnly)
                .UseRoot<ZeroPlatformsHomeView>();
        }
    }
    #endregion

    #region CustomAppEntryWithDi
    public static class CustomAppBootstrapper
    {
        public static void Configure(RaviaAppBuilder builder)
        {
            builder
                .UseWindowTitle("Custom Bootstrap")
                .UseInitialSize(1200f, 760f)
                .UseRoot(static services =>
                {
                    _ = services.GetService(typeof(IRaviaBridge));
                    return new ZeroPlatformsHomeView();
                });
        }
    }
    #endregion

    private sealed class ZeroPlatformsHomeView : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(16f),
            };
            _ = b.OpenCol(in root, selfId.Value, 1u);
            Style txt = Style.Default with { FontSize = 16f };
            _ = b.Text(in txt, "Hello from zero-Platforms Ravia CNG"u8, selfId.Value, 2u);
            b.CloseCol();
        }
    }
}
