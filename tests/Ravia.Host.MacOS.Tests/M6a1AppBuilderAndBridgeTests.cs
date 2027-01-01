using Ravia.Bridge;
using Ravia.Host.MacOS.Bridge;
using Ravia.Testing;
using Ravia.Video;
using Xunit;

namespace Ravia.Host.MacOS.Tests;

public sealed class M6a1AppBuilderAndBridgeTests
{
    [Fact]
    public async Task MacOsPureBridgeHelpersAndVideoPluginWorkDeterministically()
    {
        // MacOsAppDirectories sanitization
        Assert.Equal("Perfect-Timeline", MacOsAppDirectories.SanitizeFolderSegment("Perfect Timeline"));
        Assert.Equal("com.ravia.app", MacOsAppDirectories.SanitizeFolderSegment("com.ravia.app"));
        Assert.Equal("RaviaApp", MacOsAppDirectories.SanitizeFolderSegment("   "));

        // MacOsWebAuthenticator scheme validation
        Assert.False(MacOsWebAuthenticator.ValidateOptions(
            new WebAuthenticatorOptions(new Uri("https://a.com"), new Uri("https://cb.com")),
            out string? httpErr));
        Assert.NotNull(httpErr);
        Assert.True(MacOsWebAuthenticator.ValidateOptions(
            new WebAuthenticatorOptions(new Uri("https://a.com"), new Uri("ravia://cb")),
            out string? okErr));
        Assert.Null(okErr);

        // MacOsMediaPicker wrapper over IFileDialog
        var fakeDialog = new InMemoryFileDialog();
        fakeDialog.EnqueueOpenResult(FileDialogResult.Selected("/tmp/photo.heic", "/tmp/clip.mp4"));
        var picker = new MacOsMediaPicker(fakeDialog);
        Assert.True(picker.IsSupported);
        Assert.False(picker.IsCaptureSupported);
        MediaPickerResult picked = await picker.PickAsync(new MediaPickerOptions(MediaKind.Any, AllowMultiple: true));
        Assert.Equal(MediaPickerStatus.Picked, picked.Status);
        Assert.Equal(2, picked.Items.Length);
        Assert.Equal("image/heic", picked.Items[0].ContentType);
        Assert.Equal("video/mp4", picked.Items[1].ContentType);
        Assert.Equal(MediaPickerStatus.Unavailable, (await picker.CaptureAsync()).Status);

        // MacOsPrintService validation
        Assert.False(MacOsPrintService.ValidateRequest(
            new PrintRequest("Doc", PrintDocumentKind.PdfFile, FilePath: "/definitely/does/not/exist.pdf"),
            out string? missingFileErr));
        Assert.NotNull(missingFileErr);
        Assert.True(MacOsPrintService.ValidateRequest(
            new PrintRequest("Doc", PrintDocumentKind.PlainText, TextContent: "Hello"),
            out string? textOkErr));
        Assert.Null(textOkErr);

        // RaviaVideoPluginExtensions UseVideo() registers IVideoPlayerFactory via RaviaPluginContext
        RaviaAppBuilder videoBuilder = RaviaAppBuilder.Create()
            .UseVideo(syntheticOnly: true)
            .UseRoot<EmptyRoot>();
        using RaviaTestHost host = RaviaTestHost.Create(videoBuilder);
        Assert.True(host.Bridge.TryGetService<IVideoPlayerFactory>(out IVideoPlayerFactory? vFactory));
        Assert.NotNull(vFactory);
    }

    private sealed class EmptyRoot : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style style = Style.Default;
            _ = b.OpenCol(in style, selfId.Value);
            b.CloseCol();
        }
    }
}
