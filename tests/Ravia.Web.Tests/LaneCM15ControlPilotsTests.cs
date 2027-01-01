using Ravia.Controls;
using Ravia.Tests.Components.LaneCM15;
using Xunit;
using static Ravia.Tests.LaneCM15ControlPilotsTestsSupport;

namespace Ravia.Web.Tests;

/// <summary>
/// Lane C Wave 8B (<c>M15c.2 / C8b</c>) blocking verification suite for ported <see cref="Slider"/>
/// and <see cref="NumericField"/> pilots (<c>C8b-MF1</c>–<c>C8b-MF8</c>).
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCM15ControlPilotsTests
{
    private static StyleOverride BuildBaseNonZeroOverride()
    {
        Style values = Style.Default with
        {
            Padding = Edges.All(16f),
            BorderWidth = 1f,
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
        };
        return new StyleOverride(
            in values,
            StyleOverrideMask.PaddingTop |
            StyleOverrideMask.PaddingRight |
            StyleOverrideMask.PaddingBottom |
            StyleOverrideMask.PaddingLeft |
            StyleOverrideMask.BorderWidth |
            StyleOverrideMask.Background);
    }

    [Fact]
    public void C8b_MF5_M16Probe4_NonVacuousResets_And_RawHelperGeneratedStyleParity()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        InteractionSnapshot empty = default;

        // 1. Raw FrameBuilder reference styles (explicit structural + visual + p-4 + px-5 + border-0 + bg-transparent).
        Style rawSliderOuterStyle;
        Style rawNumericRootStyle;
        {
            FrameBuilder fbRaw = arena.BeginFrame(480f, 320f, 1f, in empty, host, InputModality.Pointer);
            _ = fbRaw.OpenCol(Style.Default);

            Style s = Style.Default with
            {
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                GapColumn = 10f,
                MinWidth = Dimension.Px(80f),
                Padding = new Edges(16f, 20f, 16f, 20f),
                BorderWidth = 0f,
                Background = ColorToken.Transparent,
            };
            uint rawSliderIdx = fbRaw.OpenBox(in s);
            fbRaw.CloseBox();

            Style n = Style.Default with
            {
                MinHeight = Dimension.Px(36f),
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                Overflow = OverflowMode.Clip,
                OverflowY = OverflowAxis.Clip,
                Background = ColorToken.Transparent,
                BorderWidth = 0f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                BorderRadius = Corners.All(8f),
                Padding = new Edges(16f, 20f, 16f, 20f),
            };
            uint rawNumericIdx = fbRaw.OpenBox(in n);
            fbRaw.CloseBox();
            fbRaw.CloseCol();

            rawSliderOuterStyle = arena.ActiveNodes[(int)rawSliderIdx].Style;
            rawNumericRootStyle = arena.ActiveNodes[(int)rawNumericIdx].Style;
        }

        // 2. Non-vacuous manual StyleOverride on Slider (base `p-4 border bg-surface` vs merged reset `px-5 border-0 bg-transparent`)
        //    and NumericField (default non-zero border/bg vs `p-4 px-5 border-0 bg-transparent`).
        StyleOverride baseSliderOverride = BuildBaseNonZeroOverride();
        StyleOverride resetPatch = BuildResetPatchOverride();
        StyleOverride mergedSliderOverride = StyleOverride.Merge(in baseSliderOverride, in resetPatch);
        StyleOverride directResetOverride = BuildDirectP4Px5Border0BgTransparentOverride();

        var harness = new PilotHarnessScene
        {
            SliderStyle = baseSliderOverride,
            NumericStyle = StyleOverride.None,
            RenderBlurTarget = false,
        };
        ComponentId harnessId = host.MountRoot(harness);

        // First render unreset bases and prove they are non-zero (non-vacuous baseline!).
        RenderHostFrame(arena, host, harnessId, 480f, 320f, in empty, InputModality.Pointer);

        int baseSliderHitIdx = FindNodeIndex(arena, harness.SliderId.Value, SliderTrackKey);
        Style manualSliderBaseStyle = arena.ActiveNodes[FindParentNodeIndex(arena, (uint)baseSliderHitIdx)].Style;
        Assert.Equal(Edges.All(16f), manualSliderBaseStyle.Padding);
        Assert.Equal(1f, manualSliderBaseStyle.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Surface), manualSliderBaseStyle.Background);

        int baseNumericRootIdx = FindNodeIndex(arena, harness.NumericId.Value, NumericRootKey);
        Style manualNumericBaseStyle = arena.ActiveNodes[baseNumericRootIdx].Style;
        Assert.Equal(1f, manualNumericBaseStyle.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Surface), manualNumericBaseStyle.Background);
        Assert.Equal(Corners.All(8f), manualNumericBaseStyle.BorderRadius);

        // Now apply merged reset overrides and capture manual StyleOverride output.
        harness.SliderStyle = mergedSliderOverride;
        harness.NumericStyle = directResetOverride;
        harness.MarkDirty();
        RenderHostFrame(arena, host, harnessId, 480f, 320f, in empty, InputModality.Pointer);

        int manualSliderHitIdx = FindNodeIndex(arena, harness.SliderId.Value, SliderTrackKey);
        Style manualSliderResetStyle = arena.ActiveNodes[FindParentNodeIndex(arena, (uint)manualSliderHitIdx)].Style;
        int manualNumericRootIdx = FindNodeIndex(arena, harness.NumericId.Value, NumericRootKey);
        Style manualNumericResetStyle = arena.ActiveNodes[manualNumericRootIdx].Style;

        // Assert lossless explicit zero/transparent resets without flattening unrelated edges/defaults.
        Assert.Equal(rawSliderOuterStyle, manualSliderResetStyle);
        Assert.Equal(rawNumericRootStyle, manualNumericResetStyle);
        Assert.Equal(16f, manualSliderResetStyle.Padding.Top);
        Assert.Equal(16f, manualSliderResetStyle.Padding.Bottom);
        Assert.Equal(20f, manualSliderResetStyle.Padding.Left);
        Assert.Equal(20f, manualSliderResetStyle.Padding.Right);
        Assert.Equal(0f, manualSliderResetStyle.BorderWidth);
        Assert.Equal(ColorToken.Transparent, manualSliderResetStyle.Background);

        Assert.Equal(16f, manualNumericResetStyle.Padding.Top);
        Assert.Equal(16f, manualNumericResetStyle.Padding.Bottom);
        Assert.Equal(20f, manualNumericResetStyle.Padding.Left);
        Assert.Equal(20f, manualNumericResetStyle.Padding.Right);
        Assert.Equal(0f, manualNumericResetStyle.BorderWidth);
        Assert.Equal(ColorToken.Transparent, manualNumericResetStyle.Background);
        Assert.Equal(Corners.All(8f), manualNumericResetStyle.BorderRadius);
        Assert.Equal(Dimension.Px(36f), manualNumericResetStyle.MinHeight);

        // 3. Compiled `.ravia` fixture (`LaneCM15PilotStyleProbe.ravia`) matches raw & manual output identically!
        var probeHost = new ComponentHost();
        var probe = new LaneCM15PilotStyleProbe();
        ComponentId probeId = probeHost.MountRoot(probe);
        RenderHostFrame(arena, probeHost, probeId, 480f, 320f, in empty, InputModality.Pointer);

        int genSliderBaseHit = FindNodeIndexByTestId(arena, probeHost, "probe-gen-slider-base");
        int genSliderResetHit = FindNodeIndexByTestId(arena, probeHost, "probe-gen-slider-reset");
        int genSliderDirectHit = FindNodeIndexByTestId(arena, probeHost, "probe-gen-slider-direct");
        int genNumericInput = FindNodeIndexByTestId(arena, probeHost, "probe-gen-numeric-reset");

        Style genSliderBaseStyle = arena.ActiveNodes[FindParentNodeIndex(arena, (uint)genSliderBaseHit)].Style;
        Style genSliderResetStyle = arena.ActiveNodes[FindParentNodeIndex(arena, (uint)genSliderResetHit)].Style;
        Style genSliderDirectStyle = arena.ActiveNodes[FindParentNodeIndex(arena, (uint)genSliderDirectHit)].Style;
        Style genNumericRootStyle = arena.ActiveNodes[FindParentNodeIndex(arena, (uint)genNumericInput)].Style;

        // Generated base is non-vacuously non-zero (border=1, bg=Surface, p-4).
        Assert.Equal(manualSliderBaseStyle, genSliderBaseStyle);
        // Generated resets (both merged-in-Class and direct) match raw FrameBuilder AND manual StyleOverride field-for-field!
        Assert.Equal(rawSliderOuterStyle, genSliderResetStyle);
        Assert.Equal(manualSliderResetStyle, genSliderResetStyle);
        Assert.Equal(rawSliderOuterStyle, genSliderDirectStyle);
        Assert.Equal(rawNumericRootStyle, genNumericRootStyle);
        Assert.Equal(manualNumericResetStyle, genNumericRootStyle);
    }

    private static int FindNodeIndexByTestId(FrameArena arena, ComponentHost host, string testId)
    {
        uint count = arena.NodeCount;
        for (uint i = 0; i < count; i++)
        {
            if (host.AccessibilityMetadata.TryGetTestIdForNode(i, out string? found) &&
                string.Equals(found, testId, StringComparison.Ordinal))
            {
                return (int)i;
            }
        }

        throw new Xunit.Sdk.XunitException($"Node with TestId '{testId}' not found.");
    }
}
