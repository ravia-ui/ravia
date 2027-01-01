using Xunit;

namespace Ravia.Runtime.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class M6c1aVisualPolishTests
{
    // -------------------------------------------------------------------------
    // Must-Fail #1: ABI / NodeEffectExt / StyleOverride.M6c / ArenaOverlayCheckpoint
    // -------------------------------------------------------------------------

    [Fact]
    public void MustFail1_NodeEffectExt_StyleOverride_And_ArenaOverlayCheckpoint_Isolation()
    {
        // Clamping via NodeEffectPatch application onto FrameArena.
        using var arena = new FrameArena();
        InteractionSnapshot interaction = default;
        FrameBuilder b = arena.BeginFrame(200f, 200f, 1f, in interaction);
        Style rootStyle = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(200f) };
        uint root = b.OpenBox(in rootStyle, 1u, 1u);

        NodeEffectPatch oversize = new(
            NodeEffectPatchMask.BackdropBlur | NodeEffectPatchMask.BackdropSaturation | NodeEffectPatchMask.ForegroundBlur,
            backdropBlurPx: 500f,
            backdropSaturation: 12f,
            foregroundBlurPx: 400f);
        b.ApplyNodeEffectPatch(root, in oversize);

        // Fluent StyleOverride.M6c builders & Merge.
        StyleOverride s = StyleOverride.Empty
            .WithBackdropBlur(24f)
            .WithBackdropSaturation(1.5f)
            .WithBackdropFallbackColor(ColorToken.FromTheme(ThemeColorId.SurfaceElevated))
            .WithBlur(16f)
            .WithShadows(
                new ShadowLayer(0f, 1f, 3f, 0f, ColorToken.FromRgba(0, 0, 0, 48)),
                new ShadowLayer(0f, 4f, 12f, 0f, ColorToken.FromRgba(0, 0, 0, 40)),
                new ShadowLayer(0f, 12f, 28f, -4f, ColorToken.FromRgba(0, 0, 0, 32)),
                new ShadowLayer(0f, 24f, 48f, -8f, ColorToken.FromRgba(37, 99, 235, 36)));

        Assert.True(s.HasEffects);
        Assert.Equal(24f, s.Effects.BackdropBlurPx);
        Assert.Equal(1.5f, s.Effects.BackdropSaturation);
        Assert.Equal(16f, s.Effects.ForegroundBlurPx);
        Assert.Equal(3, s.Effects.ExtraShadowCount);
        Assert.Equal(3f, s.Values.ShadowBlur);

        StyleOverride added = StyleOverride.Empty
            .AddShadow(new ShadowLayer(0f, 2f, 6f, 0f, ColorToken.FromRgba(0, 0, 0, 80)))
            .AddShadow(new ShadowLayer(0f, 8f, 16f, 0f, ColorToken.FromRgba(0, 0, 0, 40)));
        Assert.Equal(6f, added.Values.ShadowBlur);
        Assert.Equal(1, added.Effects.ExtraShadowCount);

        StyleOverride cleared = StyleOverride.Merge(s, StyleOverride.Empty.WithBackdropBlur(0f).WithBlur(0f));
        Assert.True((cleared.Effects.Mask & NodeEffectPatchMask.ClearBackdrop) != 0);
        Assert.True((cleared.Effects.Mask & NodeEffectPatchMask.ClearForegroundBlur) != 0);

        uint child = b.Box(Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(100f) }, 1u, 2u);
        NodeEffectPatch patch = s.Effects;
        b.ApplyNodeEffectPatch(child, in patch);
        b.CloseBox();

        Assert.True(arena.TryGetNodeEffect(root, out NodeEffectExt clampedRoot));
        Assert.Equal(NodeEffectExt.MaxBlurRadiusPx, clampedRoot.BackdropBlurPx);
        Assert.Equal(NodeEffectExt.MaxBackdropSaturation, clampedRoot.BackdropSaturation);
        Assert.Equal(NodeEffectExt.MaxBlurRadiusPx, clampedRoot.ForegroundBlurPx);

        Assert.Equal(2u, arena.NodeEffectCount);
        Assert.Equal(3u, arena.ExtraShadowCount);
        Assert.True(arena.TryGetNodeEffect(child, out NodeEffectExt childFx));
        Assert.Equal(24f, childFx.BackdropBlurPx);
        Assert.Equal((byte)3, childFx.ExtraShadowCount);

        // ArenaOverlayCheckpoint saves/restores NodeEffectCount + ExtraShadowCount and zeroes overlay node indices.
        Assert.True(arena.BeginDiagnosticsOverlayPass(out FrameBuilder ovBuilder, out ArenaOverlayCheckpoint cp));
        uint overlayIdx = ovBuilder.Box(Style.Default with { Width = Dimension.Px(40f), Height = Dimension.Px(40f) }, 99u, 99u);
        NodeEffectPatch ovPatch = new(
            NodeEffectPatchMask.ForegroundBlur | NodeEffectPatchMask.RingShadow,
            foregroundBlurPx: 8f,
            ringShadow: new ExtraShadow(0f, 0f, 0f, 2f, ColorToken.FromTheme(ThemeColorId.Accent)));
        ovBuilder.ApplyNodeEffectPatch(overlayIdx, in ovPatch);
        Assert.Equal(3u, arena.NodeEffectCount);
        Assert.Equal(4u, arena.ExtraShadowCount);
        Assert.True(arena.TryGetNodeEffect(overlayIdx, out _));

        arena.RestoreOverlayCheckpoint(in cp);
        Assert.Equal(2u, arena.NodeEffectCount);
        Assert.Equal(3u, arena.ExtraShadowCount);
        Assert.True(arena.TryGetNodeEffect(child, out _));
        Assert.False(arena.TryGetNodeEffect(overlayIdx, out _));
    }
}
