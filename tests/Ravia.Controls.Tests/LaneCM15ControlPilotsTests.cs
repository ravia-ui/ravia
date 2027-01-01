using Xunit;
using static Ravia.Tests.LaneCM15ControlPilotsTestsSupport;

namespace Ravia.Controls.Tests;

/// <summary>
/// Lane C Wave 8B (<c>M15c.2 / C8b</c>) blocking verification suite for ported <see cref="Slider"/>
/// and <see cref="NumericField"/> pilots (<c>C8b-MF1</c>–<c>C8b-MF8</c>).
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCM15ControlPilotsTests
{
    [Fact]
    public void C8b_MF6_ExactAlpha5TouchAndPointerBounds_And_FocusRings_PreservedAfterLocalStyleOverride()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost { FocusRingMode = FocusRingMode.KeyboardOnly };
        StyleOverride localReset = BuildDirectP4Px5Border0BgTransparentOverride();
        var harness = new PilotHarnessScene
        {
            SliderStyle = localReset,
            NumericStyle = localReset,
            RenderBlurTarget = false,
        };
        ComponentId harnessId = host.MountRoot(harness);
        InteractionSnapshot empty = default;

        // 1. Touch modality exact alpha.5 bounds.
        RenderHostFrame(arena, host, harnessId, 480f, 360f, in empty, InputModality.Touch);

        int slHitTouch = FindNodeIndex(arena, harness.SliderId.Value, SliderTrackKey);
        int slOuterTouch = FindParentNodeIndex(arena, (uint)slHitTouch);
        Assert.Equal(Dimension.Px(44f), arena.ActiveNodes[slHitTouch].Style.Height);
        Assert.Equal(Dimension.Px(80f), arena.ActiveNodes[slOuterTouch].Style.MinWidth);

        int nfRootTouch = FindNodeIndex(arena, harness.NumericId.Value, NumericRootKey);
        int nfDecTouch = FindNodeIndex(arena, harness.NumericId.Value, NumericDecBtnKey);
        int nfIncTouch = FindNodeIndex(arena, harness.NumericId.Value, NumericIncBtnKey);
        int nfInTouch = FindNodeIndex(arena, harness.NumericId.Value, NumericInputKey);
        Assert.Equal(Dimension.Px(44f), arena.ActiveNodes[nfRootTouch].Style.MinHeight);
        Assert.Equal(Dimension.Px(44f), arena.ActiveNodes[nfDecTouch].Style.Width);
        Assert.Equal(Dimension.Px(42f), arena.ActiveNodes[nfDecTouch].Style.Height);
        Assert.Equal(Dimension.Px(44f), arena.ActiveNodes[nfIncTouch].Style.Width);
        Assert.Equal(Dimension.Px(42f), arena.ActiveNodes[nfIncTouch].Style.Height);
        Assert.Equal(Dimension.Px(42f), arena.ActiveNodes[nfInTouch].Style.Height);

        // 2. Pointer modality exact alpha.5 bounds.
        RenderHostFrame(arena, host, harnessId, 480f, 360f, in empty, InputModality.Pointer);

        int slHitPtr = FindNodeIndex(arena, harness.SliderId.Value, SliderTrackKey);
        int slOuterPtr = FindParentNodeIndex(arena, (uint)slHitPtr);
        Assert.Equal(Dimension.Px(32f), arena.ActiveNodes[slHitPtr].Style.Height);
        Assert.Equal(Dimension.Px(80f), arena.ActiveNodes[slOuterPtr].Style.MinWidth);

        int nfRootPtr = FindNodeIndex(arena, harness.NumericId.Value, NumericRootKey);
        int nfDecPtr = FindNodeIndex(arena, harness.NumericId.Value, NumericDecBtnKey);
        int nfIncPtr = FindNodeIndex(arena, harness.NumericId.Value, NumericIncBtnKey);
        int nfInPtr = FindNodeIndex(arena, harness.NumericId.Value, NumericInputKey);
        Assert.Equal(Dimension.Px(36f), arena.ActiveNodes[nfRootPtr].Style.MinHeight);
        Assert.Equal(Dimension.Px(32f), arena.ActiveNodes[nfDecPtr].Style.Width);
        Assert.Equal(Dimension.Px(34f), arena.ActiveNodes[nfDecPtr].Style.Height);
        Assert.Equal(Dimension.Px(32f), arena.ActiveNodes[nfIncPtr].Style.Width);
        Assert.Equal(Dimension.Px(34f), arena.ActiveNodes[nfIncPtr].Style.Height);
        Assert.Equal(Dimension.Px(34f), arena.ActiveNodes[nfInPtr].Style.Height);

        // 3. Focus rings preserved under local StyleOverride on Slider thumb, NumericField InputKey, and both steppers.
        var sliderFocusSnap = new InteractionSnapshot(0u, 0u, 0u, 0u, harness.SliderId.Value, SliderTrackKey, isKeyboardFocus: true);
        harness.MarkDirty();
        RenderHostFrame(arena, host, harnessId, 480f, 360f, in sliderFocusSnap, InputModality.Touch);
        int thumbIdx = FindSliderThumbNodeIndex(arena, FindNodeIndex(arena, harness.SliderId.Value, SliderTrackKey));
        Assert.Equal(2.5f, arena.ActiveNodes[thumbIdx].Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), arena.ActiveNodes[thumbIdx].Style.BorderColor);

        var nfInputFocusSnap = new InteractionSnapshot(0u, 0u, 0u, 0u, harness.NumericId.Value, NumericInputKey, isKeyboardFocus: true);
        harness.MarkDirty();
        RenderHostFrame(arena, host, harnessId, 480f, 360f, in nfInputFocusSnap, InputModality.Touch);
        ElementNode nfInFocused = arena.ActiveNodes[FindNodeIndex(arena, harness.NumericId.Value, NumericInputKey)];
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), nfInFocused.Style.ShadowColor);
        Assert.Equal(2f, nfInFocused.Style.ShadowSpread);

        var nfDecFocusSnap = new InteractionSnapshot(0u, 0u, 0u, 0u, harness.NumericId.Value, NumericDecBtnKey, isKeyboardFocus: true);
        harness.MarkDirty();
        RenderHostFrame(arena, host, harnessId, 480f, 360f, in nfDecFocusSnap, InputModality.Touch);
        ElementNode nfDecFocused = arena.ActiveNodes[FindNodeIndex(arena, harness.NumericId.Value, NumericDecBtnKey)];
        Assert.Equal(2f, nfDecFocused.Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), nfDecFocused.Style.BorderColor);

        var nfIncFocusSnap = new InteractionSnapshot(0u, 0u, 0u, 0u, harness.NumericId.Value, NumericIncBtnKey, isKeyboardFocus: true);
        harness.MarkDirty();
        RenderHostFrame(arena, host, harnessId, 480f, 360f, in nfIncFocusSnap, InputModality.Touch);
        ElementNode nfIncFocused = arena.ActiveNodes[FindNodeIndex(arena, harness.NumericId.Value, NumericIncBtnKey)];
        Assert.Equal(2f, nfIncFocused.Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), nfIncFocused.Style.BorderColor);
    }
}
