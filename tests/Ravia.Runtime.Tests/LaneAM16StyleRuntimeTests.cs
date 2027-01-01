using Xunit;
using static Ravia.Tests.LaneAM16StyleRuntimeTestsSupport;

namespace Ravia.Runtime.Tests;

/// <summary>
/// Full-suite <c>A9a</c> runtime tests covering <c>M16FakeStyleProviders</c> parity across all 3 systems
/// (<c>A9a-MF1</c>) and non-test LOC gates (<c>A9a-MF8</c>).
/// </summary>
public sealed class LaneAM16StyleRuntimeTests
{
    [Fact]
    public void M6_ProviderSwitchReorderingPublicClassesInvalidatesAndFlipsWinner()
    {
        StyleClassId surface = StyleClassId.FromName("surface");
        StyleClassId accent = StyleClassId.FromName("accent");
        ColorToken surfaceBg = ColorToken.FromHexRgba(0x112233FFu);
        ColorToken accentBg = ColorToken.FromHexRgba(0x445566FFu);
        ColorToken hoverBg = ColorToken.FromHexRgba(0x778899FFu);

        ImmutableStyleProvider provSurfaceThenAccent = ImmutableStyleProvider.Create(
            DesignSystemId.Default,
            "Default",
            1u,
            rules: ReadOnlySpan<StyleRuleEntry>.Empty,
            publicClasses:
            [
                new StylePublicClassEntry(surface, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleOverride.Empty.WithBackground(surfaceBg)),
                new StylePublicClassEntry(surface, StyleConditionBucket.Hover, StyleBreakpointBucket.None, StyleOverride.Empty.WithBackground(hoverBg)),
                new StylePublicClassEntry(accent, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleOverride.Empty.WithBackground(accentBg)),
            ]);

        // Same relative class order (.surface before .accent), only interleaved buckets -> StyleImpact.None!
        ImmutableStyleProvider provSameOrderInterleaved = ImmutableStyleProvider.Create(
            DesignSystemId.Default,
            "Default",
            2u,
            rules: ReadOnlySpan<StyleRuleEntry>.Empty,
            publicClasses:
            [
                new StylePublicClassEntry(surface, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleOverride.Empty.WithBackground(surfaceBg)),
                new StylePublicClassEntry(accent, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleOverride.Empty.WithBackground(accentBg)),
                new StylePublicClassEntry(surface, StyleConditionBucket.Hover, StyleBreakpointBucket.None, StyleOverride.Empty.WithBackground(hoverBg)),
            ]);

        // Reversed class declaration order (.accent before .surface) -> MUST classify as non-None and flip winner!
        ImmutableStyleProvider provAccentThenSurface = ImmutableStyleProvider.Create(
            DesignSystemId.Default,
            "Default",
            3u,
            rules: ReadOnlySpan<StyleRuleEntry>.Empty,
            publicClasses:
            [
                new StylePublicClassEntry(accent, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleOverride.Empty.WithBackground(accentBg)),
                new StylePublicClassEntry(surface, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleOverride.Empty.WithBackground(surfaceBg)),
                new StylePublicClassEntry(surface, StyleConditionBucket.Hover, StyleBreakpointBucket.None, StyleOverride.Empty.WithBackground(hoverBg)),
            ]);

        Assert.Equal(StyleImpact.None, StyleImpactClassifier.ClassifyProviderSwitch(provSurfaceThenAccent, provSameOrderInterleaved));
        Assert.NotEqual(StyleImpact.None, StyleImpactClassifier.ClassifyProviderSwitch(provSurfaceThenAccent, provAccentThenSurface));

        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.AttachStyleProvider(provSurfaceThenAccent);
        var root = new DualClassRootComponent(surface, accent);
        ComponentId rootId = host.MountRoot(root);
        InteractionSnapshot emptyInput = default;
        RenderOnce(host, arena, rootId, in emptyInput);
        Assert.Equal(accentBg, root.LastBackground);
        Assert.Equal(1, root.RenderCount);

        // Switching to reversed declaration order MUST invalidate and flip winning background to surfaceBg!
        StyleImpact impact = host.SwitchStyleProvider(provAccentThenSurface);
        Assert.NotEqual(StyleImpact.None, impact);
        Assert.True(host.HasDirtyComponents);
        RenderOnce(host, arena, rootId, in emptyInput);
        Assert.Equal(surfaceBg, root.LastBackground);
        Assert.Equal(2, root.RenderCount);
    }

    [Fact]
    public void L16_CustomProviderOverflowNinePlusClassesHandlesTiesNegativesAndIntMaxValueWithZeroGc()
    {
        // 10 distinct classes (>8 overflow path) + duplicate, negative rank, equal-rank tie, int.MaxValue rank, and unordered fallback!
        var cNeg = StyleClassId.FromName("l16-neg");
        var cTieA = StyleClassId.FromName("l16-tie-a");
        var cTieB = StyleClassId.FromName("l16-tie-b");
        var cMid1 = StyleClassId.FromName("l16-mid-1");
        var cMid2 = StyleClassId.FromName("l16-mid-2");
        var cMid3 = StyleClassId.FromName("l16-mid-3");
        var cMid4 = StyleClassId.FromName("l16-mid-4");
        var cMid5 = StyleClassId.FromName("l16-mid-5");
        var cMax = StyleClassId.FromName("l16-max");
        var cUnord = StyleClassId.FromName("l16-unord");

        var ranks = new Dictionary<StyleClassId, int>
        {
            [cNeg] = -10,
            [cTieA] = 0,
            [cTieB] = 0,
            [cMid1] = 1,
            [cMid2] = 2,
            [cMid3] = 3,
            [cMid4] = 4,
            [cMid5] = 5,
            [cMax] = int.MaxValue,
        };
        var patches = new Dictionary<StyleClassId, StyleOverride>
        {
            [cNeg] = StyleOverride.Empty.WithPaddingTop(11f),
            [cTieA] = StyleOverride.Empty.WithPaddingLeft(4f),
            [cTieB] = StyleOverride.Empty.WithPaddingLeft(9f),
            [cMid1] = StyleOverride.Empty.WithPaddingRight(1f),
            [cMid2] = StyleOverride.Empty.WithPaddingRight(2f),
            [cMid3] = StyleOverride.Empty.WithPaddingRight(3f),
            [cMid4] = StyleOverride.Empty.WithPaddingRight(4f),
            [cMid5] = StyleOverride.Empty.WithPaddingRight(5f),
            [cMax] = StyleOverride.Empty.WithPaddingBottom(20f).WithBorderWidth(2f),
            [cUnord] = StyleOverride.Empty.WithBorderWidth(6f),
        };
        IStyleProvider custom = new CustomRankedStyleProvider(ranks, patches);

        // Pass cUnord BEFORE cMax and cTieA BEFORE cTieB, with duplicate cTieA at the end:
        // Expected order: cNeg(-10) -> cTieA(0, idx 1) -> cTieB(0, idx 2) -> cMid1..5(1..5) -> cMax(int.MaxValue) -> cUnord(unordered).
        StyleClassId[] input = [cUnord, cTieA, cTieB, cMax, cMid5, cMid4, cMid3, cMid2, cMid1, cNeg, cTieA];
        var ctx = new ComponentStyleContext(
            custom,
            StyleTargetId.None,
            StyleVariantId.None,
            isUnstyled: false,
            StyleConditionFlags.None,
            StyleBreakpointBucket.None,
            StyleScopeChain.Empty);

        for (int w = 0; w < 4; w++)
        {
            _ = ctx.ResolveRoot(StyleOverride.None, StyleOverride.None, (ReadOnlySpan<StyleClassId>)input, out _);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        StyleOverride resolved = ctx.ResolveRoot(StyleOverride.None, StyleOverride.None, (ReadOnlySpan<StyleClassId>)input, out _);
        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);

        Assert.Equal(11f, resolved.Values.Padding.Top);     // cNeg (-10) applied!
        Assert.Equal(9f, resolved.Values.Padding.Left);     // cTieB (rank 0, later attr index) beat cTieA (rank 0), duplicate cTieA ignored!
        Assert.Equal(5f, resolved.Values.Padding.Right);    // cMid5 (rank 5) beat cMid1..4!
        Assert.Equal(20f, resolved.Values.Padding.Bottom);  // cMax (int.MaxValue) applied!
        Assert.Equal(6f, resolved.Values.BorderWidth);      // cUnord sorted AFTER cMax (int.MaxValue)!

        // StyleResolver.TraceRoot agrees identically on the same >8 custom provider input.
        StyleResolutionTrace trace = StyleResolver.TraceRoot(in ctx, StyleOverride.None, StyleOverride.None, (ReadOnlySpan<StyleClassId>)input);
        Assert.Equal(11f, trace.Resolved.Values.Padding.Top);
        Assert.Equal(9f, trace.Resolved.Values.Padding.Left);
        Assert.Equal(5f, trace.Resolved.Values.Padding.Right);
        Assert.Equal(20f, trace.Resolved.Values.Padding.Bottom);
        Assert.Equal(6f, trace.Resolved.Values.BorderWidth);
    }

    private sealed class CustomRankedStyleProvider(
        Dictionary<StyleClassId, int> ranks,
        Dictionary<StyleClassId, StyleOverride> patches) : IStyleProvider
    {
        public DesignSystemId Id => DesignSystemId.Default;
        public string Name => "CustomRanked";
        public uint Version => 1u;
        public bool HasTarget(StyleTargetId target) => false;
        public bool HasPublicClass(StyleClassId classId) => patches.ContainsKey(classId);
        public bool TryApplyRule(in StyleRuleLookupKey key, ref StyleOverride target, ref StyleImpact impact) => false;

        public bool TryApplyPublicClass(StyleClassId classId, StyleConditionBucket state, StyleBreakpointBucket breakpoint, ref StyleOverride target, ref StyleImpact impact)
        {
            if (state != StyleConditionBucket.Base || breakpoint != StyleBreakpointBucket.None || !patches.TryGetValue(classId, out StyleOverride patch))
            {
                return false;
            }

            target = StyleOverride.Merge(in target, in patch);
            impact |= StyleImpact.Layout;
            return true;
        }

        public bool TryGetPublicClassDeclarationOrder(StyleClassId classId, out int declarationOrder) =>
            ranks.TryGetValue(classId, out declarationOrder);
    }

    private sealed class DualClassRootComponent(StyleClassId first, StyleClassId second) : RaviaComponent
    {
        public ColorToken LastBackground { get; private set; }
        public int RenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            ReadOnlySpan<StyleClassId> classes = [first, second];
            ComponentStyleContext ctx = b.GetComponentStyle(StyleTargetId.None);
            StyleOverride ov = ctx.ResolveRoot(StyleOverride.None, StyleOverride.None, classes, out _);
            Style s = Style.Default;
            ov.ApplyTo(ref s);
            LastBackground = s.Background;
            _ = b.OpenBox(in s);
            b.CloseBox();
        }
    }
}
