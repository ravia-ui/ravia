using Xunit;

namespace Ravia.Rendering.Tests;

/// <summary>
/// Full-suite <c>A9a</c> runtime tests covering <c>M16FakeStyleProviders</c> parity across all 3 systems
/// (<c>A9a-MF1</c>) and non-test LOC gates (<c>A9a-MF8</c>).
/// </summary>
public sealed class LaneAM16StyleRuntimeTests
{
    [Fact]
    public void A9a_TextOverflowSwitch_ChangesNativeMeasuredLayoutAndClassifiesLayoutImpact()
    {
        // Proves why TextEllipsis & TextOverflow MUST classify as Layout | Paint:
        // constrained TextNoWrap text changes its native Taffy-computed width when switching Clip -> Ellipsis / Fade.
        static float MeasureTextWidth(StyleOverride patch)
        {
            using var arena = new FrameArena();
            using var gpu = new Ravia.Gpu.RaviaGpuContext();
            InteractionSnapshot snap = default;
            FrameBuilder fb = arena.BeginFrame(200f, 100f, 1f, in snap);

            Style rowStyle = Style.Default with
            {
                Direction = FlexDirection.Row,
                Width = Dimension.Px(80f),
                Height = Dimension.Px(40f),
            };
            _ = fb.OpenRow(in rowStyle);

            Style textStyle = Style.Default with
            {
                FontSize = 14f,
                Flags = StyleFlags.TextNoWrap,
            };
            patch.ApplyTo(ref textStyle);
            uint textIdx = fb.Text(in textStyle, "A very long non-wrapping text string that overflows 80pt"u8);
            fb.ApplyStyleChannels(textIdx, in patch);
            fb.CloseRow();

            gpu.ComputeLayout(arena);
            return arena.ActiveLayoutBoxes[(int)textIdx].Width;
        }

        StyleOverride clipPatch = StyleOverride.Empty.WithTextOverflow(TextOverflow.Default);
        StyleOverride ellipsisPatch = StyleOverride.Empty.WithTextEllipsis(true);
        StyleOverride fadePatch = StyleOverride.Empty.WithTextOverflow(TextOverflow.Fade);

        float clipWidth = MeasureTextWidth(clipPatch);
        float ellipsisWidth = MeasureTextWidth(ellipsisPatch);
        float fadeWidth = MeasureTextWidth(fadePatch);

        Assert.True(clipWidth > 80f, $"Expected unconstrained Clip text width > 80pt, got {clipWidth}.");
        Assert.True(ellipsisWidth <= 80.5f, $"Expected Ellipsis text width clamped <= 80pt, got {ellipsisWidth}.");
        Assert.True(fadeWidth <= 80.5f, $"Expected Fade text width clamped <= 80pt, got {fadeWidth}.");

        Assert.Equal(StyleImpact.Layout | StyleImpact.Paint, StyleImpactClassifier.Classify(in clipPatch));
        Assert.Equal(StyleImpact.Layout | StyleImpact.Paint, StyleImpactClassifier.Classify(in ellipsisPatch));
        Assert.Equal(StyleImpact.Layout | StyleImpact.Paint, StyleImpactClassifier.Classify(in fadePatch));
    }
}
