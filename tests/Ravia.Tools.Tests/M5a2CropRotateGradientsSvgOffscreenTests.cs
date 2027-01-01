using Ravia.Diagnostics;
using Xunit;

namespace Ravia.Tools.Tests;

public sealed class M5a2CropRotateGradientsSvgOffscreenTests
{
    [Fact]
    public void Diagnostics_TailwindStylePatchParser_Tweaks_M5a2_Tokens_And_Wins_Over_Base_Class()
    {
        Assert.True(TailwindStylePatchParser.TryParseClasses(
            "aspect-[21/9] rotate-45 -scale-x-100 bg-gradient-to-r from-accent via-[#8B5CF6] to-danger",
            out StyleOverride parsed,
            out string? err));
        Assert.Null(err);
        Assert.Equal(21f / 9f, parsed.NodeExt.CustomAspectRatio, 3);
        Assert.Equal(MathF.PI / 4f, parsed.VisualEffect.RotationRadians, 4);
        Assert.Equal(-1f, parsed.VisualEffect.ScaleX, 3);
        Assert.True(parsed.HasGradient);
        Assert.False(parsed.GradientCleared);
        Assert.Equal(3, parsed.Gradient.StopCount);

        Assert.True(TailwindStylePatchParser.TryParseClasses("bg-none aspect-square", out StyleOverride clearPatch, out _));
        Assert.True(clearPatch.HasGradient);
        Assert.True(clearPatch.GradientCleared);
        Assert.Equal(AspectRatioPreset.Square, clearPatch.Values.AspectRatio);

        // Verify diagnostics gradient override wins over base Class AttachNodeVisuals!
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var compId = new ComponentId(1, 1);
        host.SetDiagnosticsStyleOverride(compId, 77u, in clearPatch);

        InteractionSnapshot interaction = default;
        FrameBuilder b = arena.BeginFrame(100f, 100f, 1f, in interaction, host);
        Style s = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(100f) };
        uint nodeIdx = b.Box(in s, compId.Value, 77u);
        GradientSpec baseGrad = GradientSpec.Linear(90f, ColorToken.FromHexRgba(0xFF0000FFu), ColorToken.FromHexRgba(0x0000FFFFu));
        b.AttachNodeVisuals(nodeIdx, 2f, hasCustomAspectRatio: true, in baseGrad, hasGradient: true);

        // ClearPatch (bg-none + aspect-square) must have won over baseGrad + 2.0f!
        NodeExt ext = arena.ActiveNodeExts[arena.ActiveNodeExtIndices[(int)nodeIdx] - 1];
        Assert.Equal(0, ext.GradientIndex);
        Assert.Equal(0, (int)(ext.Flags & NodeExtFlags.HasCustomAspectRatio));
    }

    [Fact]
    public void Diagnostics_TailwindStylePatchParser_M5a2_Full_Token_Matrix_And_Validation()
    {
        string[] validSets =
        [
            "aspect-auto bg-gradient-to-t from-10% from-accent to-90% to-danger rotate-0 -scale-50",
            "aspect-video bg-gradient-to-tr from-accent via-50% via-surface to-danger -rotate-45 -scale-y-100",
            "aspect-4/3 bg-gradient-to-br from-accent to-danger rotate-[0.25turn] scale-x-150",
            "aspect-9/16 bg-gradient-to-b from-accent to-danger rotate-[1.5rad] scale-y-[-0.5]",
            "aspect-[1.618] bg-gradient-to-bl from-accent to-danger rotate-[100grad] scale-[1.25]",
            "bg-gradient-to-l from-accent to-danger",
            "bg-gradient-to-tl from-accent to-danger",
            "bg-gradient-[135deg] from-accent to-danger",
            "bg-radial from-accent via-surface to-danger",
            "bg-radial from-accent to-danger",
            "bg-none",
        ];

        foreach (string classes in validSets)
        {
            Assert.True(
                TailwindStylePatchParser.TryParseClasses(classes, out StyleOverride ov, out string? err),
                $"Expected valid diagnostics patch for '{classes}', got error: {err}");
            Assert.Null(err);
            Assert.True(ov.Mask != StyleOverrideMask.None || ov.HasGradient);
        }

        string[] invalidTokens =
        [
            "aspect-[0/1]",
            "aspect-[1/2/3]",
            "rotate-[bad]",
            "from-150%",
            "bg-gradient-[12px]",
        ];

        foreach (string bad in invalidTokens)
        {
            Assert.False(TailwindStylePatchParser.TryParseClasses(bad, out _, out string? err));
            Assert.NotNull(err);
        }
    }
}
