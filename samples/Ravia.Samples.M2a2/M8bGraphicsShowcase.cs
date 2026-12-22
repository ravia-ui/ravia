using Ravia.Lottie;

namespace Ravia.Samples.M2a2;

/// <summary>
/// Interactive <c>M8b</c> vector &amp; media showcase panel mounted inside <see cref="App"/>:
/// Bezier/SVG/Gradient/Blend/Text <c>&lt;Canvas&gt;</c>, Play/Pause <see cref="AnimatedImage"/>
/// (GIF &amp; APNG), compressed <c>KTX2</c> texture tile, and Play/Pause/Scrub/Speed <see cref="LottieView"/>.
/// </summary>
public sealed class M8bGraphicsShowcase : RaviaComponent
{
    private const uint CanvasKey = 0x4D38_0001u;
    private const uint AnimToggleKey = 0x4D38_0002u;
    private const uint LottieToggleKey = 0x4D38_0003u;
    private const uint LottieScrubKey = 0x4D38_0004u;
    private const uint LottieSpeedKey = 0x4D38_0005u;
    private const ushort SlotAnimToggle = 1;
    private const ushort SlotLottieToggle = 2;
    private const ushort SlotLottieScrub = 3;
    private const ushort SlotLottieSpeed = 4;

    private readonly CanvasPath _badgePath = new();
    private readonly CanvasPath _starPath = CanvasPath.ParseSvg("M 50 5 L 61 38 L 96 38 L 68 58 L 79 92 L 50 71 L 21 92 L 32 58 L 4 38 L 39 38 Z");
    private readonly ImageSource _animatedGifSource = ImageSource.FromBytes("ravia://m8b/gif", ProceduralMediaFixtures.CreateTwoFrameAnimatedGif(64, 64));
    private readonly ImageSource _compressedTileSource = ImageSource.FromBytes("ravia://m8b/ktx2-astc", ProceduralMediaFixtures.CreateKtx2Astc4x4(34, 34));
    private readonly LottieAnimation _lottieAnimation = LottieAnimation.Parse(ProceduralMediaFixtures.CreateSampleLottieJson());

    private bool _animPlaying = true;
    private bool _lottiePlaying = true;
    private float? _lottieScrub;
    private float _lottieSpeed = 1f;

    /// <summary>When <c>true</c>, pauses both <see cref="AnimatedImage"/> and <see cref="LottieView"/> for 0 idle frames.</summary>
    [Parameter]
    public bool Paused { get; set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        bool effectiveAnimPlay = _animPlaying && !Paused;
        bool effectiveLottiePlay = _lottiePlaying && !Paused;

        Style rootStyle = Style.Default with
        {
            Direction = FlexDirection.Column,
            FlexGrow = 1f,
            GapRow = 12f,
            Padding = Edges.All(8f),
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
            BorderRadius = Corners.All(10f),
        };
        _ = b.OpenCol(in rootStyle, selfId.Value, 0x4D38_0000u);

        // Top row: interactive vector <Canvas> (Bezier + SVG + Gradients + Premul Blend Modes + DrawText)
        Style canvasStyle = Style.Default with
        {
            Width = Dimension.Px(460f),
            Height = Dimension.Px(190f),
            BorderRadius = Corners.All(12f),
            FlexShrink = 0f,
        };
        CanvasDrawContext ctx = b.BeginCanvas(in canvasStyle, out uint canvasNode, out float cw, out float ch, selfId.Value, CanvasKey);
        if (cw > 0f && ch > 0f)
        {
            GradientSpec bgGrad = GradientSpec.Linear(
                135f,
                ColorToken.FromTheme(ThemeColorId.Accent),
                ColorToken.FromRgba(95, 58, 220, 255));
            ctx.FillRoundedRectGradient(4f, 4f, cw - 8f, ch - 8f, 14f, in bgGrad);

            _badgePath.Clear();
            _badgePath.MoveTo(20f, 110f);
            _badgePath.CubicTo(44f, 22f, 112f, 22f, 136f, 110f);
            _badgePath.QuadTo(78f, 148f, 20f, 110f);
            _badgePath.Close();
            GradientSpec badgeGrad = GradientSpec.Radial(
                ColorToken.FromRgba(255, 220, 90, 255),
                ColorToken.FromRgba(245, 75, 130, 255));
            ctx.FillPath(_badgePath, in badgeGrad, CanvasFillRule.NonZero, opacity: 0.94f);
            ctx.StrokePath(
                _badgePath,
                strokeWidth: 3f,
                color: ColorToken.FromTheme(ThemeColorId.TextPrimary),
                cap: CanvasLineCap.Round,
                join: CanvasLineJoin.Round,
                dashLength: 8f,
                gapLength: 4f);

            CanvasTransform starXf = CanvasTransform.Translate(164f, 20f).Rotate(0.18f);
            ctx.PushTransform(in starXf);
            ctx.FillPath(_starPath, ColorToken.FromRgba(255, 205, 65, 240), blendMode: CanvasBlendMode.Screen);
            ctx.PopTransform();

            ctx.DrawCircle(320f, 74f, 34f, ColorToken.FromRgba(250, 95, 120, 220), blendMode: CanvasBlendMode.Multiply);
            ctx.DrawCircle(356f, 74f, 34f, ColorToken.FromRgba(65, 200, 255, 200), blendMode: CanvasBlendMode.Plus);

            ctx.DrawText(
                20f,
                156f,
                maxWidth: cw - 40f,
                fontSizePx: 14f,
                color: ColorToken.FromRgba(255, 255, 255, 255),
                text: $"M8b Vector Canvas · Segs: {_badgePath.SegmentCount} · Blend: Screen/Multiply/Plus");
        }

        b.CommitCanvasCommands(canvasNode, ctx);
        b.EndCanvas();

        // Bottom row: AnimatedImage (GIF), Compressed KTX2 tile, and LottieView with controls
        Style mediaRow = Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            GapColumn = 14f,
        };
        _ = b.OpenRow(in mediaRow, selfId.Value, 0x4D38_0010u);

        Style cardStyle = Style.Default with
        {
            Direction = FlexDirection.Column,
            AlignItems = AlignItems.Center,
            GapRow = 6f,
            Padding = Edges.All(8f),
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            BorderRadius = Corners.All(10f),
        };

        // Card 1: AnimatedImage + Play/Pause
        _ = b.OpenCol(in cardStyle, selfId.Value, 0x4D38_0011u);
        RenderAnimatedImageChild(ref b, selfId, effectiveAnimPlay);
        EmitControlButton(ref b, selfId, AnimToggleKey, SlotAnimToggle, "m8b-anim-toggle", effectiveAnimPlay ? "Pause GIF"u8 : "Play GIF"u8);
        b.CloseCol();

        // Card 2: Compressed KTX2 tile
        _ = b.OpenCol(in cardStyle, selfId.Value, 0x4D38_0013u);
        Style compImgStyle = Style.Default with
        {
            Width = Dimension.Px(72f),
            Height = Dimension.Px(72f),
            BorderRadius = Corners.All(8f),
        };
        uint compNode = b.Image(
            in compImgStyle,
            in _compressedTileSource,
            ImageFit.Cover,
            ColorToken.FromTheme(ThemeColorId.Surface),
            selfId.Value,
            0x4D38_0014u,
            InteractionFlags.None,
            ElementNode.NoEventSlot,
            "Compressed KTX2 tile");
        b.SetTestId(compNode, selfId.Value, 0x4D38_0014u, "m8b-compressed-tile");
        Style labelStyle = Style.Default with { FontSize = 11f, TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary) };
        _ = b.Text(in labelStyle, "KTX2/ASTC"u8, selfId.Value, 0x4D38_0015u);
        b.CloseCol();

        // Card 3: LottieView + Play/Pause/Scrub/Speed
        _ = b.OpenCol(in cardStyle, selfId.Value, 0x4D38_0016u);
        RenderLottieChild(ref b, selfId, effectiveLottiePlay);

        Style btnRow = Style.Default with { Direction = FlexDirection.Row, GapColumn = 6f };
        _ = b.OpenRow(in btnRow, selfId.Value, 0x4D38_0018u);
        EmitControlButton(ref b, selfId, LottieToggleKey, SlotLottieToggle, "m8b-lottie-toggle", effectiveLottiePlay ? "Pause"u8 : "Play"u8);
        EmitControlButton(ref b, selfId, LottieScrubKey, SlotLottieScrub, "m8b-lottie-scrub", _lottieScrub.HasValue ? "Auto"u8 : "Scrub 50%"u8);
        EmitControlButton(ref b, selfId, LottieSpeedKey, SlotLottieSpeed, "m8b-lottie-speed", _lottieSpeed > 1.5f ? "1x"u8 : "2x"u8);
        b.CloseRow();
        b.CloseCol();

        b.CloseRow(); // mediaRow
        b.CloseCol(); // rootStyle
    }

    private void RenderAnimatedImageChild(ref FrameBuilder b, ComponentId selfId, bool playing)
    {
        bool mounted = b.TryGetChild(selfId, 0x4D38_0012u, 1u, out AnimatedImage? child, out ComponentId childId);
        if (!mounted || child is null)
        {
            child = new AnimatedImage();
            childId = b.MountChild(selfId, 0x4D38_0012u, 1u, child);
        }

        StyleOverride style = StyleOverride.Empty
            .WithWidth(Dimension.Px(72f))
            .WithHeight(Dimension.Px(72f))
            .WithBorderRadius(Corners.All(8f));
        bool changed = !mounted || child.Src != _animatedGifSource || child.IsPlaying != playing || !child.Loop || child.Style != style;
        child.Src = _animatedGifSource;
        child.IsPlaying = playing;
        child.Loop = true;
        child.TestId = "m8b-animated-gif";
        child.Style = style;
        b.RenderChild(child, childId, changed);
    }

    private void RenderLottieChild(ref FrameBuilder b, ComponentId selfId, bool playing)
    {
        bool mounted = b.TryGetChild(selfId, 0x4D38_0017u, 2u, out LottieView? child, out ComponentId childId);
        if (!mounted || child is null)
        {
            child = new LottieView();
            childId = b.MountChild(selfId, 0x4D38_0017u, 2u, child);
        }

        StyleOverride style = StyleOverride.Empty
            .WithWidth(Dimension.Px(88f))
            .WithHeight(Dimension.Px(88f));
        bool changed = !mounted ||
            !ReferenceEquals(child.Animation, _lottieAnimation) ||
            child.IsPlaying != playing ||
            !child.Loop ||
            child.Speed != _lottieSpeed ||
            child.Progress != _lottieScrub ||
            child.Style != style;
        child.Animation = _lottieAnimation;
        child.IsPlaying = playing;
        child.Loop = true;
        child.Speed = _lottieSpeed;
        child.Progress = _lottieScrub;
        child.TestId = "m8b-lottie-view";
        child.Style = style;
        b.RenderChild(child, childId, changed);
    }

    private static void EmitControlButton(
        ref FrameBuilder b,
        ComponentId selfId,
        uint key,
        ushort slot,
        string testId,
        ReadOnlySpan<byte> labelUtf8)
    {
        Style btnStyle = Style.Default with
        {
            Height = Dimension.Px(28f),
            Padding = new Edges(4f, 10f, 4f, 10f),
            Background = ColorToken.FromTheme(ThemeColorId.Accent),
            BorderRadius = Corners.All(6f),
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.Center,
        };
        uint btnNode = b.OpenRow(in btnStyle, selfId.Value, key, InteractionFlags.Clickable, slot);
        b.SetTestId(btnNode, selfId.Value, key, testId);
        Style txtStyle = Style.Default with { FontSize = 11f, TextColor = ColorToken.FromRgba(255, 255, 255, 255) };
        _ = b.Text(in txtStyle, labelUtf8, selfId.Value, key + 0x100u);
        b.CloseRow();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (e.Kind != UiEventKind.Click)
        {
            return;
        }

        switch (slotId)
        {
            case SlotAnimToggle:
                _animPlaying = !_animPlaying;
                StateHasChanged();
                break;
            case SlotLottieToggle:
                _lottiePlaying = !_lottiePlaying;
                StateHasChanged();
                break;
            case SlotLottieScrub:
                _lottieScrub = _lottieScrub.HasValue ? null : 0.5f;
                StateHasChanged();
                break;
            case SlotLottieSpeed:
                _lottieSpeed = _lottieSpeed > 1.5f ? 1f : 2f;
                StateHasChanged();
                break;
        }
    }
}
