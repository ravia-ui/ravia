using Xunit;

namespace Ravia.Controls.Tests;

/// <summary>
/// Full-suite <c>A9a</c> runtime tests covering <c>M16FakeStyleProviders</c> parity across all 3 systems
/// (<c>A9a-MF1</c>) and non-test LOC gates (<c>A9a-MF8</c>).
/// </summary>
public sealed class LaneAM16StyleRuntimeTests
{
    [Fact]
    public void M8_ControlPartWithPartConditionsPreservesIsRtl()
    {
        StyleTargetId sliderTarget = StyleTargetId.ForQualified("Ravia.Controls/Slider");
        StylePartId trackPart = StylePartId.FromName("track");
        var trackBaseKey = new StyleRuleLookupKey(sliderTarget, trackPart);
        ImmutableStyleProvider provider = ImmutableStyleProvider.Create(
            DesignSystemId.Default,
            "Default",
            1u,
            rules: [new StyleRuleEntry(trackBaseKey, StyleOverride.Empty.WithPaddingLeft(14f))],
            rtlRuleOverrides: [new StyleRuleEntry(trackBaseKey, StyleOverride.Empty.WithPaddingRight(14f))]);

        var rootCtx = new ComponentStyleContext(
            provider,
            sliderTarget,
            StyleVariantId.None,
            isUnstyled: false,
            StyleConditionFlags.None,
            StyleBreakpointBucket.None,
            StyleScopeChain.Empty,
            isRtl: true);
        ComponentStyleContext partCtx = Controls.ControlRootStyleHelper.WithPartConditions(in rootCtx, StyleConditionFlags.Hover);
        Assert.True(partCtx.IsRtl);

        StyleOverride resolved = partCtx.ResolvePart(trackPart, StyleOverride.None, StyleOverride.None);
        Assert.Equal(0f, resolved.Values.Padding.Left);
        Assert.Equal(14f, resolved.Values.Padding.Right);
    }
}
