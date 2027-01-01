using Ravia.Gpu;
using Ravia.Host;
using Ravia.Video;
using Xunit;

namespace Ravia.Rendering.Tests;

public sealed class FragmentsAndVideoControlTests
{
    [Fact]
    public void BuiltInVideo_ArbitraryLayout_SettlesOnFrame1_ResizesGrowAndShrink_And_StaysZeroIdleCpu()
    {
        const uint InitW = 800;
        const uint InitH = 480;
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(InitW, InitH);
        headless.SetVideoBudget(32UL * 1024 * 1024);

        byte[] rgba = new byte[1200 * 800 * 4];
        using var videoManager = new VideoManager(headless, RaviaVideo.CreateDefaultFactory());

        // Sidebar (200px) + Header (60px) -> available stage on 800x480 is 600x420!
        var root = new SidebarVideoLayoutComponent
        {
            Source = "synthetic://nv12",
            AutoPlay = false,
            SidebarWidth = 200f,
            HeaderHeight = 60f,
            AutoHeightMode = false,
        };

        var scene = new ComponentScene<SidebarVideoLayoutComponent>(root);
        scene.AttachVideoManager(videoManager);

        var renderer = new RaviaApp.HeadlessFrameRenderer(ctx, headless, rgba);
        var loop = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(InitW, InitH, 1f));

        // 1. Frame 1: pre-present settle loop converges stage box (600x420) BEFORE first present!
        FrameStepResult frame1 = loop.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, frame1.Kind);

        Assert.True(TryFindVideoNodeBox(arena, out LayoutBox videoBox1));
        // 600x420 constrained by 16:9 aspect (border 1px -> inner 598x336.375) -> width ~598, height ~336.
        Assert.InRange(videoBox1.Width, 595f, 601f);
        Assert.InRange(videoBox1.Height, 333f, 340f);
        Assert.True(videoBox1.X >= 199f, $"Expected video shifted right of 200px sidebar, got X={videoBox1.X}");
        Assert.True(videoBox1.Y >= 59f, $"Expected video shifted below 60px header, got Y={videoBox1.Y}");

        // 2. Drain initial metadata arrival (Ready + 640x360 + duration from Frame-1 PrepareVideos),
        // then verify strict 0.0% idle CPU: zero active playback and 10 consecutive Idle steps!
        _ = loop.StepIfDirty();
        Assert.False(scene.HasActiveVideoPlayback);
        for (int i = 0; i < 10; i++)
        {
            Assert.Equal(FrameStepKind.Idle, loop.StepIfDirty().Kind);
        }

        // 3. Window SHRINK horizontally (800 -> 500 -> stage 300x420): frame MUST shrink cleanly without overflowing!
        FrameStepResult shrinkStep = loop.HandleResize(ViewportMetrics.FromLogical(500f, 480f, 1f));
        Assert.Equal(FrameStepKind.FullRender, shrinkStep.Kind);
        Assert.True(TryFindVideoNodeBox(arena, out LayoutBox videoBoxShrink));
        Assert.InRange(videoBoxShrink.Width, 295f, 301f);
        Assert.InRange(videoBoxShrink.Height, 165f, 172f);

        // 4. Window GROW wider (500 -> 1100, height 480 -> stage 900x420, height-limited!):
        // Frame must be height-limited (innerH = 418 -> innerW = 418 * 16/9 = 743.1) and NEVER exceed 16:9!
        FrameStepResult growStep = loop.HandleResize(ViewportMetrics.FromLogical(1100f, 480f, 1f));
        Assert.Equal(FrameStepKind.FullRender, growStep.Kind);
        Assert.True(TryFindVideoNodeBox(arena, out LayoutBox videoBoxGrow));
        Assert.InRange(videoBoxGrow.Height, 415f, 421f);
        Assert.InRange(videoBoxGrow.Width, 740f, 748f);

        // 5. Auto-height mode (`Class="w-full"` with Height = Auto): height follows width / aspect.
        root.AutoHeightMode = true;
        root.MarkDirty();
        FrameStepResult autoStep = loop.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, autoStep.Kind);
        Assert.True(TryFindVideoNodeBox(arena, out LayoutBox videoBoxAuto));
        // Stage width = 1100 - 200 = 900 -> auto height ~ 900 / (16/9) = 506!
        Assert.InRange(videoBoxAuto.Width, 895f, 901f);
        Assert.InRange(videoBoxAuto.Height, 502f, 510f);
    }

    [Fact]
    public void BuiltInVideo_AutoHeightWithMaxHeight_GrowsBackAfterNarrowResize()
    {
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(800, 600);
        headless.SetVideoBudget(32UL * 1024 * 1024);
        byte[] rgba = new byte[900 * 700 * 4];
        using var videoManager = new VideoManager(headless, RaviaVideo.CreateDefaultFactory());

        var root = new SidebarVideoLayoutComponent
        {
            Source = "synthetic://nv12",
            AutoPlay = false,
            SidebarWidth = 0f,
            HeaderHeight = 0f,
            AutoHeightMode = true,
            MaxHeightPx = 300f,
        };
        var scene = new ComponentScene<SidebarVideoLayoutComponent>(root);
        scene.AttachVideoManager(videoManager);

        var renderer = new RaviaApp.HeadlessFrameRenderer(ctx, headless, rgba);
        var loop = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(800f, 600f, 1f));
        _ = loop.StepIfDirty();
        _ = loop.StepIfDirty(); // drain metadata

        // Narrow to 320px wide -> 16:9 height ~ 180px (< 300px max-h).
        _ = loop.HandleResize(ViewportMetrics.FromLogical(320f, 600f, 1f));
        Assert.True(TryFindVideoNodeBox(arena, out LayoutBox narrowBox));
        Assert.InRange(narrowBox.Height, 176f, 184f);

        // Widen back to 800px wide -> MUST grow back to max-h=300px (NOT stay locked at 180px!).
        _ = loop.HandleResize(ViewportMetrics.FromLogical(800f, 600f, 1f));
        Assert.True(TryFindVideoNodeBox(arena, out LayoutBox wideBox));
        Assert.InRange(wideBox.Height, 295f, 301f);
        Assert.InRange(wideBox.Width, 526f, 536f);
    }

    private static bool TryFindVideoNodeBox(FrameArena arena, out LayoutBox box)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Kind == ElementKind.Video && i < boxes.Length)
            {
                box = boxes[i];
                return true;
            }
        }

        box = default;
        return false;
    }

    private sealed class SidebarVideoLayoutComponent : RaviaComponent
    {
        public string Source { get; set; } = "synthetic://nv12";
        public bool AutoPlay { get; set; }
        public float SidebarWidth { get; set; } = 200f;
        public float HeaderHeight { get; set; } = 60f;
        public bool AutoHeightMode { get; set; }
        public float MaxHeightPx { get; set; }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootRow = Style.Default with
            {
                Direction = FlexDirection.Row,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
            };
            Style sidebar = Style.Default with
            {
                Width = Dimension.Px(SidebarWidth),
                Height = Dimension.Percent(100f),
                FlexShrink = 0f,
            };
            Style mainCol = Style.Default with
            {
                Direction = FlexDirection.Column,
                FlexGrow = 1f,
                MinWidth = Dimension.Px(0f),
                MinHeight = Dimension.Px(0f),
                Height = Dimension.Percent(100f),
            };
            Style header = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(HeaderHeight),
                FlexShrink = 0f,
            };

            _ = b.OpenRow(in rootRow);
            _ = b.Box(in sidebar);
            _ = b.OpenCol(in mainCol);
            _ = b.Box(in header);

            if (!b.TryGetChild<Ravia.Video.Video>(selfId, 1u, 0u, out Ravia.Video.Video? video, out ComponentId videoId))
            {
                video = new Ravia.Video.Video();
                videoId = b.MountChild(selfId, 1u, 0u, video);
            }

            StyleOverride videoOverride = AutoHeightMode
                ? (MaxHeightPx > 0f
                    ? new StyleOverride(
                        Style.Default with { Width = Dimension.Percent(100f), MaxHeight = Dimension.Px(MaxHeightPx) },
                        StyleOverrideMask.Width | StyleOverrideMask.MaxHeight)
                    : new StyleOverride(
                        Style.Default with { Width = Dimension.Percent(100f) },
                        StyleOverrideMask.Width))
                : new StyleOverride(
                    Style.Default with { FlexGrow = 1f, Width = Dimension.Percent(100f) },
                    StyleOverrideMask.FlexGrow | StyleOverrideMask.Width);

            bool changed = false;
            if (RaviaParameterComparer.For(video.Source).HasChanged(Source, out string? nextSrc))
            {
                video.Source = nextSrc;
                changed = true;
            }

            if (RaviaParameterComparer.For(video.AutoPlay).HasChanged(AutoPlay, out bool nextAuto))
            {
                video.AutoPlay = nextAuto;
                changed = true;
            }

            if (RaviaParameterComparer.For(video.Style).HasChanged(videoOverride, out StyleOverride nextStyle))
            {
                video.Style = nextStyle;
                changed = true;
            }

            b.RenderChild(video, videoId, changed);

            b.CloseCol();
            b.CloseRow();
        }
    }
}
