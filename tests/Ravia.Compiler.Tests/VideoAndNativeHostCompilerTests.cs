using Microsoft.CodeAnalysis;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class VideoAndNativeHostCompilerTests
{
    [Fact]
    public void Video_Unlocked_EmitsOpenClose_Props_Events_And_TagScopedOnError()
    {
        const string markup = """
            @namespace Ravia.Tests
            <Col Class="w-full h-full">
                <VideoSurface Source="@_src"
                       Controller="@_ctrl"
                       Playing="@_playing"
                       Muted="true"
                       Loop="true"
                       Volume="0.75"
                       PlaybackRate="1.25"
                       DrmProtected="@_drm"
                       OnStateChanged="@HandleState(e)"
                       OnTimeUpdated="@HandleTime(e)"
                       OnEnded="@HandleEnded"
                       OnError="@HandleVideoError(e)"
                       AriaLabel="Demo Video"
                       Class="w-full aspect-video rounded-xl overflow-hidden object-contain">
                    <Row Class="absolute bottom-2 left-2">
                        <Text>Controls</Text>
                    </Row>
                </VideoSurface>
                <Image Src="logo.png" OnError="@HandleImageError" />
            </Col>
            @code {
                private string _src = "synthetic://nv12";
                private Ravia.IVideoController? _ctrl;
                private bool _playing = true;
                private bool _drm;
                private void HandleState(in Ravia.UiEvent e) { }
                private void HandleTime(in Ravia.UiEvent e) { }
                private void HandleEnded() { }
                private void HandleVideoError(in Ravia.UiEvent e) { }
                private void HandleImageError() { }
            }
            """;

        GeneratorDriverRunResult result = RazorParserTests.RunGenerator("VideoTest.ravia", markup);
        Assert.Empty(result.Diagnostics);
        string src = Assert.Single(result.GeneratedTrees).ToString();

        Assert.Contains("b.OpenVideo(", src, StringComparison.Ordinal);
        Assert.Contains("b.CloseVideo();", src, StringComparison.Ordinal);
        Assert.Contains("new global::Ravia.VideoProps(", src, StringComparison.Ordinal);
        Assert.Contains("controller: (global::Ravia.IVideoController?)(_ctrl)", src, StringComparison.Ordinal);
        Assert.Contains("muted: true", src, StringComparison.Ordinal);
        Assert.Contains("loop: true", src, StringComparison.Ordinal);
        Assert.Contains("volume: 0.75f", src, StringComparison.Ordinal);
        Assert.Contains("playbackRate: 1.25f", src, StringComparison.Ordinal);
        Assert.Contains("ariaLabel: \"Demo Video\"", src, StringComparison.Ordinal);
        Assert.Contains("AspectRatioPreset.Video", src, StringComparison.Ordinal);

        // Tag-scoped OnError: <Video> emits VideoError while <Image> continues emitting ImageError.
        Assert.Contains("global::Ravia.UiEventKind.VideoStateChanged:", src, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.UiEventKind.VideoTimeUpdated:", src, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.UiEventKind.VideoEnded:", src, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.UiEventKind.VideoError:", src, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.UiEventKind.ImageError:", src, StringComparison.Ordinal);
    }

    [Fact]
    public void Video_InvalidAttributes_EmitRav004()
    {
        GeneratorDriverRunResult badBool = RazorParserTests.RunGenerator("BadVideoBool.ravia", "<VideoSurface Source=\"a.mp4\" Playing=\"maybe\" />");
        Assert.Contains(badBool.Diagnostics, d => d.Id == "RAV004" && d.GetMessage().Contains("Playing", StringComparison.Ordinal));

        GeneratorDriverRunResult badFloat = RazorParserTests.RunGenerator("BadVideoFloat.ravia", "<VideoSurface Source=\"a.mp4\" Volume=\"loud\" />");
        Assert.Contains(badFloat.Diagnostics, d => d.Id == "RAV004" && d.GetMessage().Contains("Volume", StringComparison.Ordinal));

        GeneratorDriverRunResult badCtrl = RazorParserTests.RunGenerator("BadVideoCtrl.ravia", "<VideoSurface Source=\"a.mp4\" Controller=\"literal\" />");
        Assert.Contains(badCtrl.Diagnostics, d => d.Id == "RAV004" && d.GetMessage().Contains("IVideoController", StringComparison.Ordinal));

        GeneratorDriverRunResult unknown = RazorParserTests.RunGenerator("UnknownVideoAttr.ravia", "<VideoSurface Source=\"a.mp4\" Bogus=\"1\" />");
        Assert.Contains(unknown.Diagnostics, d => d.Id == "RAV004" && d.GetMessage().Contains("Bogus", StringComparison.Ordinal));

        GeneratorDriverRunResult badMuted = RazorParserTests.RunGenerator("BadVideoMuted.ravia", "<VideoSurface Source=\"a.mp4\" Muted=\"nope\" Loop=\"nope\" DrmProtected=\"nope\" PlaybackRate=\"fast\" />");
        Assert.True(badMuted.Diagnostics.Count(d => d.Id == "RAV004") >= 4);

        // Exercise expression bindings for Volume, PlaybackRate, Muted, Loop, pointer events, and @key.
        const string exprMarkup = """
            @namespace Ravia.Tests
            <Col>
                <VideoSurface @key="7"
                       Source="clip.mp4"
                       Playing="false"
                       Muted="@_muted"
                       Loop="@_loop"
                       Volume="@_vol"
                       PlaybackRate="@_rate"
                       DrmProtected="true"
                       OnClick="@OnTap"
                       OnPointerDown="@OnDown(e)"
                       OnPointerMove="@OnMove(e)"
                       OnPointerUp="@OnUp(e)" />
                <NativeHost @key="8" Host="@_surface" OnClick="@OnTap" OnPointerDown="@OnDown(e)" OnPointerMove="@OnMove(e)" OnPointerUp="@OnUp(e)" />
            </Col>
            @code {
                private bool _muted;
                private bool _loop;
                private float _vol = 0.5f;
                private float _rate = 1.5f;
                private Ravia.INativeHostSurface? _surface;
                private void OnTap() { }
                private void OnDown(in Ravia.UiEvent e) { }
                private void OnMove(in Ravia.UiEvent e) { }
                private void OnUp(in Ravia.UiEvent e) { }
            }
            """;
        GeneratorDriverRunResult exprOk = RazorParserTests.RunGenerator("VideoExprs.ravia", exprMarkup);
        Assert.Empty(exprOk.Diagnostics);
    }

    [Fact]
    public void NativeHost_Unlocked_EmitsOpenClose_AndValidatesHostAttribute()
    {
        const string markup = """
            @namespace Ravia.Tests
            <NativeHost Host="@_surface" AriaLabel="Protected Surface" Class="w-full aspect-4/3 rounded-lg">
                <Text>Overlay</Text>
            </NativeHost>
            @code {
                private Ravia.INativeHostSurface? _surface;
            }
            """;

        GeneratorDriverRunResult ok = RazorParserTests.RunGenerator("NativeHostOk.ravia", markup);
        Assert.Empty(ok.Diagnostics);
        string src = Assert.Single(ok.GeneratedTrees).ToString();
        Assert.Contains("b.OpenNativeHost(", src, StringComparison.Ordinal);
        Assert.Contains("(global::Ravia.INativeHostSurface?)(_surface)", src, StringComparison.Ordinal);
        Assert.Contains("ariaLabel: \"Protected Surface\"", src, StringComparison.Ordinal);
        Assert.Contains("AspectRatioPreset.Photo", src, StringComparison.Ordinal);
        Assert.Contains("b.CloseNativeHost();", src, StringComparison.Ordinal);

        GeneratorDriverRunResult missing = RazorParserTests.RunGenerator("MissingHost.ravia", "<NativeHost Class=\"w-full\" />");
        Assert.Contains(missing.Diagnostics, d => d.Id == "RAV004" && d.GetMessage().Contains("Host", StringComparison.Ordinal));

        GeneratorDriverRunResult literal = RazorParserTests.RunGenerator("LiteralHost.ravia", "<NativeHost Host=\"abc\" />");
        Assert.Contains(literal.Diagnostics, d => d.Id == "RAV004" && d.GetMessage().Contains("INativeHostSurface", StringComparison.Ordinal));

        GeneratorDriverRunResult unknown = RazorParserTests.RunGenerator("UnknownHostAttr.ravia", "<NativeHost Host=\"@_s\" Extra=\"1\" />");
        Assert.Contains(unknown.Diagnostics, d => d.Id == "RAV004" && d.GetMessage().Contains("Extra", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("aspect-auto", "AspectRatioPreset.None")]
    [InlineData("aspect-square", "AspectRatioPreset.Square")]
    [InlineData("aspect-video", "AspectRatioPreset.Video")]
    [InlineData("aspect-4/3", "AspectRatioPreset.Photo")]
    [InlineData("aspect-9/16", "AspectRatioPreset.Portrait")]
    public void AspectRatioTokens_EmitExpectedStylePreset(string token, string expectedPreset)
    {
        GeneratorDriverRunResult result = RazorParserTests.RunGenerator("AspectTest.ravia", $"<Box Class=\"{token}\" />");
        Assert.Empty(result.Diagnostics);
        string src = Assert.Single(result.GeneratedTrees).ToString();
        Assert.Contains(expectedPreset, src, StringComparison.Ordinal);
    }
}
