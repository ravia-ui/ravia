using Xunit;

namespace Ravia.Runtime.Tests;

public sealed class M5a2CropRotateGradientsSvgOffscreenTests
{
    [Fact]
    public void ImageCrop_And_GradientSpec_Helpers_Sanitize_And_Quantize()
    {
        ImageCrop aligned = ImageCrop.FromAlignment(1f, -1f, 2.5f);
        Assert.Equal(1f, aligned.FocalX, 3);
        Assert.Equal(0f, aligned.FocalY, 3);
        Assert.Equal(2.5f, aligned.Zoom, 3);
        Assert.False(aligned.HasSourceRect);

        ImageCrop withRect = aligned.WithSourceRect(0.25f, 0.25f, 0.5f, 0.5f);
        Assert.True(withRect.HasSourceRect);
        Assert.Equal(0.25f, withRect.SrcX, 3);
        Assert.Equal(0.5f, withRect.SrcW, 3);

        ImageCrop dirty = new ImageCrop(float.NaN, 5f, 0.1f, ImageCropFlags.HasSourceRect, -1f, 0.5f, 2f, 2f).Sanitize();
        Assert.Equal(0.5f, dirty.FocalX, 3);
        Assert.Equal(1f, dirty.FocalY, 3);
        Assert.Equal(1f, dirty.Zoom, 3);
        Assert.True(dirty.SrcX >= 0f && dirty.SrcX + dirty.SrcW <= 1.0001f);

        GradientSpec lin = GradientSpec.Linear(
            90f,
            ColorToken.FromHexRgba(0xFF0000FFu),
            ColorToken.FromHexRgba(0x00FF00FFu),
            ColorToken.FromHexRgba(0x0000FFFFu),
            0f,
            0.5f,
            1f);
        Assert.Equal(GradientKind.Linear, lin.Kind);
        Assert.Equal(3, lin.StopCount);
        Assert.True(lin.IsActive);
        Assert.Equal(MathF.PI * 0.5f, lin.Param0, 3);
        Assert.Equal(0f, lin.Param1, 3);

        GradientSpec rad = GradientSpec.Radial(
            ColorToken.FromTheme(ThemeColorId.Accent),
            ColorToken.Transparent);
        Assert.Equal(GradientKind.Radial, rad.Kind);
        Assert.Equal(2, rad.StopCount);
        Assert.True(rad.IsActive);
    }

    [Fact]
    public void StyleOverride_Fluent_AspectRatio_Rotation_NegativeScale_And_Gradient()
    {
        GradientSpec g = GradientSpec.Linear(45f, ColorToken.FromHexRgba(0xFF0000FFu), ColorToken.FromHexRgba(0x0000FFFFu));
        StyleOverride a = StyleOverride.Empty
            .WithAspectRatio(21f / 9f)
            .WithRotationDegrees(45f)
            .WithScale(-1f, 2f)
            .WithGradient(in g);

        Assert.True(a.HasGradient);
        Assert.False(a.GradientCleared);
        Assert.True((a.Mask & StyleOverrideMask.Rotation) != 0);
        Assert.Equal(-1f, a.VisualEffect.ScaleX, 3);
        Assert.Equal(2f, a.VisualEffect.ScaleY, 3);
        Assert.Equal(MathF.PI / 4f, a.VisualEffect.RotationRadians, 4);
        Assert.Equal(21f / 9f, a.NodeExt.CustomAspectRatio, 3);

        // Preset aspect ratio clears CustomAspectRatio; WithoutGradient clears gradient.
        StyleOverride cleared = a.WithAspectRatio(AspectRatioPreset.Square).WithoutGradient();
        Assert.True(cleared.GradientCleared);
        Assert.Equal(AspectRatioPreset.Square, cleared.Values.AspectRatio);
        Assert.Equal(0, (int)(cleared.NodeExt.Flags & NodeExtFlags.HasCustomAspectRatio));

        // Merge preserves gradient and rotation.
        StyleOverride merged = StyleOverride.Merge(a, StyleOverride.Empty.WithOpacity(0.5f));
        Assert.Equal(0.5f, merged.VisualEffect.Opacity, 3);
        Assert.Equal(a.VisualEffect.RotationRadians, merged.VisualEffect.RotationRadians, 4);
        Assert.Equal(g, merged.Gradient);
    }

    [Fact]
    public void AnimationPool_Transitions_ChRotation_Smoothly()
    {
        var pool = new AnimationPool(32);
        var owner = new ComponentId(1, 1);
        Style s = Style.Default;
        VisualEffect fxStart = VisualEffect.Identity with { RotationRadians = 0f };
        bool hasFx = true;
        var spec = new TransitionSpec(TransitionProperty.Transform, durationSeconds: 0.2f, EasingCurve.Linear);
        ThemePalette palette = ThemePalettes.Light;

        pool.BeginFrame(1);
        pool.ApplyTransition(owner, 42u, ref s, ref fxStart, ref hasFx, in spec, in palette);
        Assert.Equal(0f, fxStart.RotationRadians, 4);

        // Target changes to +90 deg -> smoothly interpolates halfway at dt = 0.1s.
        VisualEffect fxTarget = VisualEffect.Identity with { RotationRadians = MathF.PI * 0.5f };
        pool.BeginFrame(2);
        pool.ApplyTransition(owner, 42u, ref s, ref fxTarget, ref hasFx, in spec, in palette);
        Assert.True(pool.HasActiveAnimations);
        Assert.Equal(0f, fxTarget.RotationRadians, 3);

        // AnimationPool clamps a single Step(dt) to 50ms max; two 50ms steps advance 100ms (50% of 200ms).
        _ = pool.Step(0.05f);
        _ = pool.Step(0.05f);
        VisualEffect fxMid = VisualEffect.Identity with { RotationRadians = MathF.PI * 0.5f };
        pool.BeginFrame(3);
        pool.ApplyTransition(owner, 42u, ref s, ref fxMid, ref hasFx, in spec, in palette);
        Assert.InRange(fxMid.RotationRadians, MathF.PI * 0.20f, MathF.PI * 0.30f);
    }

    [Fact]
    public void FrameArena_Memoization_Preserves_And_Remaps_ImageCrop_And_Gradient()
    {
        using var arena = new FrameArena();
        InteractionSnapshot interaction = default;

        // Frame 1: build root + child subtree with both ImageCrop and GradientSpec.
        FrameBuilder b1 = arena.BeginFrame(200f, 100f, 1f, in interaction);
        Style boxStyle = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(100f) };
        _ = b1.OpenBox(in boxStyle, 1u, 1u);
        uint n1 = b1.Box(in boxStyle, 1u, 10u);
        GradientSpec grad = GradientSpec.Linear(90f, ColorToken.FromHexRgba(0xFF0000FFu), ColorToken.FromHexRgba(0x0000FFFFu));
        ImageCrop crop = ImageCrop.FromFocal(0.8f, 0.2f, 2f);
        b1.AttachNodeVisuals(n1, 1.5f, hasCustomAspectRatio: true, in grad, hasGradient: true);
        Assert.True(b1.TryAttachImageCrop(n1, in crop));
        b1.CloseBox();
        uint prevGen = arena.ActiveGeneration;

        // Frame 2: copy memoized child subtree from previous half after emitting a leading sibling.
        FrameBuilder b2 = arena.BeginFrame(200f, 100f, 1f, in interaction);
        _ = b2.OpenBox(in boxStyle, 1u, 1u);
        _ = b2.Box(in boxStyle, 1u, 5u);
        Assert.True(b2.TryCopySubtreeFromPreviousHalf(prevGen, n1, 1u, 0u, 0u, out uint dstNode, out _));
        b2.CloseBox();
        Assert.Equal(2u, dstNode);
        Assert.Equal(1u, arena.ImageCropCount);
        Assert.Equal(1u, arena.GradientCount);
        Assert.Equal(1u, arena.NodeExtCount);

        NodeExt copiedExt = arena.ActiveNodeExts[0];
        Assert.Equal(1, copiedExt.ImageCropIndex);
        Assert.Equal(1, copiedExt.GradientIndex);
        Assert.Equal(1.5f, copiedExt.CustomAspectRatio, 3);
    }

    [Fact]
    public void ArenaOverlayCheckpoint_Restores_ImageCrop_And_Gradient_Counts()
    {
        using var arena = new FrameArena();
        InteractionSnapshot interaction = default;
        FrameBuilder b = arena.BeginFrame(100f, 100f, 1f, in interaction);
        Style boxStyle = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(100f) };
        uint baseNode = b.Box(in boxStyle, 1u, 1u);
        GradientSpec g1 = GradientSpec.Linear(90f, ColorToken.FromHexRgba(0xFF0000FFu), ColorToken.FromHexRgba(0x0000FFFFu));
        ImageCrop c1 = ImageCrop.FromFocal(0.25f, 0.75f, 2f);
        b.AttachNodeVisuals(baseNode, 1.5f, true, in g1, true);
        Assert.True(b.TryAttachImageCrop(baseNode, in c1));
        Assert.Equal(1u, arena.ImageCropCount);
        Assert.Equal(1u, arena.GradientCount);

        arena.BeginDiagnosticsOverlayPass(out FrameBuilder overlay, out ArenaOverlayCheckpoint cp);
        uint ovNode = overlay.Box(in boxStyle, 1u, 99u);
        GradientSpec g2 = GradientSpec.Radial(ColorToken.FromHexRgba(0x00FF00FFu), ColorToken.Transparent);
        ImageCrop c2 = ImageCrop.FromFocal(0.8f, 0.8f, 3f);
        overlay.AttachNodeVisuals(ovNode, 0f, false, in g2, true);
        Assert.True(overlay.TryAttachImageCrop(ovNode, in c2));
        Assert.Equal(2u, arena.ImageCropCount);
        Assert.Equal(2u, arena.GradientCount);

        arena.RestoreOverlayCheckpoint(in cp);
        Assert.Equal(1u, arena.ImageCropCount);
        Assert.Equal(1u, arena.GradientCount);
    }
}
