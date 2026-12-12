using Ravia.Lottie;

namespace Ravia.Learn.Snippets;

/// <summary>Compile-checked documentation snippets for Lane A3 (<c>M8b</c>): Vector Canvas, Animated Images, Compressed Textures &amp; Lottie.</summary>
public sealed class LaneAW3Snippets
{
    private readonly CanvasPath _badgePath = new();
    private readonly CanvasPath _starPath = CanvasPath.ParseSvg("M 50 5 L 61 38 L 96 38 L 68 58 L 79 92 L 50 71 L 21 92 L 32 58 L 4 38 L 39 38 Z");

    /// <summary>Demonstrates zero-GC Bezier paths, linear gradients, premultiplied blend modes, transform stacks, and interpolated DrawText.</summary>
    public void RenderVectorCanvas(ref FrameBuilder b, ComponentId selfId)
    {
        Style style = Style.Default with { Width = Dimension.Px(320f), Height = Dimension.Px(200f) };
        CanvasDrawContext ctx = b.BeginCanvas(in style, out uint nodeIdx, out float w, out float h, selfId.Value, 101u);

        GradientSpec bgGrad = GradientSpec.Linear(135f, ColorToken.FromTheme(ThemeColorId.Accent), ColorToken.FromRgba(90, 56, 210, 255));
        ctx.FillRoundedRectGradient(8f, 8f, w - 16f, h - 16f, 16f, in bgGrad);

        _badgePath.Clear();
        _badgePath.MoveTo(24f, 96f);
        _badgePath.CubicTo(48f, 20f, 112f, 20f, 136f, 96f);
        _badgePath.QuadTo(80f, 132f, 24f, 96f);
        _badgePath.Close();
        ctx.FillPath(_badgePath, in bgGrad, CanvasFillRule.NonZero, opacity: 0.92f);
        ctx.StrokePath(
            _badgePath,
            strokeWidth: 3f,
            color: ColorToken.FromTheme(ThemeColorId.TextPrimary),
            cap: CanvasLineCap.Round,
            join: CanvasLineJoin.Round,
            dashLength: 8f,
            gapLength: 4f);

        CanvasTransform xf = CanvasTransform.Translate(180f, 24f).Rotate(0.25f);
        ctx.PushTransform(in xf);
        ctx.FillPath(_starPath, ColorToken.FromRgba(255, 204, 64, 255), blendMode: CanvasBlendMode.Screen);
        ctx.PopTransform();

        ctx.DrawText(
            24f,
            150f,
            maxWidth: 260f,
            fontSizePx: 15f,
            color: ColorToken.FromTheme(ThemeColorId.TextPrimary),
            text: $"Paths: {_badgePath.SegmentCount} · FPS: 120");

        b.CommitCanvasCommands(nodeIdx, ctx);
        b.EndCanvas();
    }

    /// <summary>Demonstrates parsing a Bodymovin v5.x animation and hosting <see cref="LottieView"/> and <see cref="AnimatedImage"/>.</summary>
    public void RenderMediaComponents(ref FrameBuilder b, ComponentId selfId, ImageSource animatedGif, LottieAnimation lottie, bool playing, float? scrub)
    {
        if (!b.TryGetChild(selfId, 201u, 1u, out AnimatedImage? animImg, out ComponentId animId))
        {
            animImg = new AnimatedImage();
            animId = b.MountChild(selfId, 201u, 1u, animImg);
        }

        animImg.Src = animatedGif;
        animImg.IsPlaying = playing;
        animImg.Loop = true;
        animImg.Style = StyleOverride.Empty.WithWidth(Dimension.Px(180f)).WithHeight(Dimension.Px(180f)).WithBorderRadius(Corners.All(12f));
        b.RenderChild(animImg, animId, paramsChanged: true);

        if (!b.TryGetChild(selfId, 202u, 2u, out LottieView? lottieView, out ComponentId lottieId))
        {
            lottieView = new LottieView();
            lottieId = b.MountChild(selfId, 202u, 2u, lottieView);
        }

        lottieView.Animation = lottie;
        lottieView.IsPlaying = playing;
        lottieView.Loop = true;
        lottieView.Progress = scrub;
        lottieView.Style = StyleOverride.Empty.WithWidth(Dimension.Px(220f)).WithHeight(Dimension.Px(220f));
        b.RenderChild(lottieView, lottieId, paramsChanged: true);
    }
}
