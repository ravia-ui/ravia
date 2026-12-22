using Ravia.Bridge;
using Ravia.Testing;
using Ravia.Video;

namespace Ravia.Learn.Snippets;

#region M6a1SharedStartup
public interface IMyPreviewBridge
{
    ExternalTextureId TextureId { get; }
}

public sealed class MyPreviewBridge(IExternalTextureHost textures) : IMyPreviewBridge, IDisposable
{
    public ExternalTextureId TextureId { get; } = textures.RegisterTexture();

    public void Dispose() => _ = textures.UnregisterTexture(TextureId);
}

public sealed class MyPreviewPlugin : IRaviaPlugin, IDisposable
{
    private IDisposable? _openUrlSub;

    public void Register(RaviaPluginContext context)
    {
        if (context.HostContext.TryGetHostExtension<IExternalTextureHost>(out IExternalTextureHost? textures))
        {
            context.Bridge.RegisterOrUpdateDefault<IMyPreviewBridge>(new MyPreviewBridge(textures));
        }

        if (context.HostContext.TryGetHostExtension<IAppleHostHooks>(out IAppleHostHooks? apple))
        {
            _openUrlSub = apple.RegisterOpenUrlHandler(static uri => uri.Scheme == "myapp");
        }
    }

    public void Dispose() => _openUrlSub?.Dispose();
}

public sealed class M6a1DemoRoot(IFileDialog fileDialog, IAppDirectories directories) : RaviaComponent
{
    public IFileDialog Dialogs { get; } = fileDialog;
    public IAppDirectories Directories { get; } = directories;

    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        Style colStyle = new() { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
        _ = b.OpenCol(in colStyle, selfId.Value);
        _ = b.Text(Style.Default, "RaviaAppBuilder Demo"u8);
        b.CloseCol();
    }
}

public static class M6a1StartupExamples
{
    public static void ConfigureSharedApp(RaviaAppBuilder builder, bool smokeCheck = false) =>
        builder
            .UseWindowTitle("My Ravia App")
            .UseInitialSize(1280f, 800f)
            .UseSmokeCheck(smokeCheck)
            .UseVideo()
            .UsePlugin(new MyPreviewPlugin())
            .UseRoot(sp => new M6a1DemoRoot(
                RaviaServiceLookup.GetRequired<IFileDialog>(sp, typeof(M6a1DemoRoot)),
                RaviaServiceLookup.GetRequired<IAppDirectories>(sp, typeof(M6a1DemoRoot))));

    public static RaviaTestHost CreateE2ETestHostWithFakes()
    {
        var fakeFiles = new InMemoryFileDialog();
        fakeFiles.EnqueueOpenResult(FileDialogResult.Selected("/tmp/sample-album"));

        RaviaAppBuilder builder = RaviaAppBuilder.Create();
        ConfigureSharedApp(builder);
        builder
            .ReplaceBridgeService<IFileDialog>(fakeFiles)
            .ReplaceBridgeService<IWebAuthenticator>(new InMemoryWebAuthenticator());

        return RaviaTestHost.Create(builder, new RaviaTestHostOptions { EnableGpuRendering = true });
    }
}
#endregion
