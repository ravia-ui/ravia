using Xunit;
using static Ravia.Tests.LaneAM16StyleRuntimeTestsSupport;

namespace Ravia.Tools.Tests;

/// <summary>
/// Full-suite <c>A9a</c> runtime tests covering <c>M16FakeStyleProviders</c> parity across all 3 systems
/// (<c>A9a-MF1</c>) and non-test LOC gates (<c>A9a-MF8</c>).
/// </summary>
public sealed class LaneAM16StyleRuntimeTests
{
    [Fact]
    public void A9a_MF8_TouchedNonTestFilesStayWithinLocLimits()
    {
        string repoRoot = FindRepoRoot();
        (string Path, int MaxLoc)[] files =
        [
            ("src/Ravia/Primitives/StyleOverride.M16.cs", 1000),
            ("src/Ravia/Primitives/StyleOverride.cs", 965),
            ("src/Ravia/Styling/ImmutableStyleProvider.cs", 1000),
            ("src/Ravia/Styling/StyleResolver.cs", 1000),
            ("src/Ravia/Styling/ComponentStyleContext.cs", 580),
            ("samples/Ravia.Samples.M16/LaneA/LaneAShowcasePage.cs", 1000),
        ];

        foreach ((string rel, int maxLoc) in files)
        {
            string full = Path.Combine(repoRoot, rel.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), $"Expected A9a file '{rel}' to exist.");
            int loc = File.ReadLines(full).Count();
            Assert.True(loc <= maxLoc, $"File '{rel}' has {loc} lines (max allowed: {maxLoc}).");
        }
    }

    [Fact]
    public void M3_MultiPublicClassResolvesInStylesheetDeclarationOrderIncludingOverflowWithZeroGc()
    {
        // Declare 10 public classes in stylesheet order (c0..c9); c9 sets BorderWidth=10 and must win over c0..c8
        // regardless of attribute order passed to ResolveRoot (both <= 8 stack path and > 8 overflow path, 0 B GC).
        var classIds = new StyleClassId[10];
        var entries = new StylePublicClassEntry[10];
        for (int i = 0; i < 10; i++)
        {
            classIds[i] = StyleClassId.FromName($"cls_{i}");
            entries[i] = new StylePublicClassEntry(
                classIds[i],
                StyleConditionBucket.Base,
                StyleBreakpointBucket.None,
                StyleOverride.Empty.WithBorderWidth(i + 1f));
        }

        ImmutableStyleProvider provider = ImmutableStyleProvider.Create(
            DesignSystemId.Default,
            "Default",
            1u,
            rules: ReadOnlySpan<StyleRuleEntry>.Empty,
            publicClasses: entries);

        var ctx = new ComponentStyleContext(
            provider,
            StyleTargetId.None,
            StyleVariantId.None,
            isUnstyled: false,
            StyleConditionFlags.None,
            StyleBreakpointBucket.None,
            StyleScopeChain.Empty);

        // Reversed attribute order (2 classes): [c9, c0] -> c9 (declared later) still wins!
        StyleClassId[] reversedPair = [classIds[9], classIds[0]];
        StyleOverride resolvedPair = ctx.ResolveRoot(StyleOverride.None, StyleOverride.None, (ReadOnlySpan<StyleClassId>)reversedPair, out _);
        Assert.Equal(10f, resolvedPair.Values.BorderWidth);

        // Reversed attribute order (>8 overflow path, 10 classes): [c9..c0] -> c9 still wins with 0 B GC!
        StyleClassId[] reversedTen = [classIds[9], classIds[8], classIds[7], classIds[6], classIds[5], classIds[4], classIds[3], classIds[2], classIds[1], classIds[0]];
        for (int w = 0; w < 4; w++)
        {
            _ = ctx.ResolveRoot(StyleOverride.None, StyleOverride.None, (ReadOnlySpan<StyleClassId>)reversedTen, out _);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        StyleOverride resolvedTen = StyleOverride.None;
        for (int i = 0; i < 32; i++)
        {
            resolvedTen = ctx.ResolveRoot(StyleOverride.None, StyleOverride.None, (ReadOnlySpan<StyleClassId>)reversedTen, out _);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
        Assert.Equal(10f, resolvedTen.Values.BorderWidth);

        // EffectiveStyleInspector agrees on reversed attribute order too!
        Diagnostics.DiagnosticsEffectiveStyleInspection inspected = Diagnostics.EffectiveStyleInspector.Inspect(new Diagnostics.EffectiveStyleInspectionRequest
        {
            Provider = provider,
            PublicClasses = reversedPair,
        });
        Assert.True(inspected.TryGetProperty("border-width", out Diagnostics.DiagnosticsStylePropertyEntry? bw));
        Assert.Equal("10px", bw!.EffectiveValue);
    }

    [Fact]
    public void M7_PerSubtreeRtlRuleAndClassSelectionInvalidatesMemoizedChildrenWithZeroGc()
    {
        StyleTargetId boxTarget = PrimitiveStyleTargets.Box;
        StyleClassId chipClass = StyleClassId.FromName("chip");

        var baseRuleKey = new StyleRuleLookupKey(boxTarget);
        StyleOverride ltrRulePatch = StyleOverride.Empty.WithPaddingLeft(16f);
        StyleOverride rtlRulePatch = StyleOverride.Empty.WithPaddingRight(16f);
        StyleOverride ltrClassPatch = StyleOverride.Empty.WithMarginLeft(12f);
        StyleOverride rtlClassPatch = StyleOverride.Empty.WithMarginRight(12f);

        ImmutableStyleProvider dirProvider = ImmutableStyleProvider.Create(
            DesignSystemId.Default,
            "Default",
            1u,
            rules: [new StyleRuleEntry(baseRuleKey, in ltrRulePatch)],
            publicClasses: [new StylePublicClassEntry(chipClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, in ltrClassPatch)],
            rtlRuleOverrides: [new StyleRuleEntry(baseRuleKey, in rtlRulePatch)],
            rtlPublicClassOverrides: [new StylePublicClassEntry(chipClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, in rtlClassPatch)]);

        ImmutableStyleProvider ltrOnlyProvider = ImmutableStyleProvider.Create(
            DesignSystemId.Default,
            "Default",
            2u,
            rules: [new StyleRuleEntry(baseRuleKey, in ltrRulePatch)],
            publicClasses: [new StylePublicClassEntry(chipClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, in ltrClassPatch)]);

        Assert.True(dirProvider.HasDirectionalRules);
        Assert.False(ltrOnlyProvider.HasDirectionalRules);
        Assert.NotEqual(StyleImpact.None, StyleImpactClassifier.ClassifyProviderSwitch(ltrOnlyProvider, dirProvider));

        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.AttachStyleProvider(dirProvider);
        var root = new DirectionalMemoParentComponent(chipClass);
        ComponentId rootId = host.MountRoot(root);
        InteractionSnapshot emptyInput = default;

        // Frame 1: LTR subtree -> padding-left: 16, margin-left: 12.
        RenderOnce(host, arena, rootId, in emptyInput);
        Assert.Equal(1, root.Child.RenderCount);
        Assert.Equal(16f, root.Child.LastPaddingLeft);
        Assert.Equal(0f, root.Child.LastPaddingRight);
        Assert.Equal(12f, root.Child.LastMarginLeft);
        Assert.Equal(0f, root.Child.LastMarginRight);

        // Frame 2: Flip parent PushDirection to RTL -> memoized child MUST re-render and pick up RTL overrides!
        root.SetUseRtl(true);
        RenderOnce(host, arena, rootId, in emptyInput);
        Assert.Equal(2, root.Child.RenderCount);
        Assert.Equal(0f, root.Child.LastPaddingLeft);
        Assert.Equal(16f, root.Child.LastPaddingRight);
        Assert.Equal(0f, root.Child.LastMarginLeft);
        Assert.Equal(12f, root.Child.LastMarginRight);

        // Steady-state 0 B GC check on RTL resolution!
        var rtlCtx = new ComponentStyleContext(dirProvider, boxTarget, StyleVariantId.None, false, StyleConditionFlags.None, StyleBreakpointBucket.None, StyleScopeChain.Empty, isRtl: true);
        for (int w = 0; w < 4; w++)
        {
            _ = rtlCtx.ResolveRoot(StyleOverride.None, StyleOverride.None, chipClass);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        StyleOverride resolved = StyleOverride.None;
        for (int i = 0; i < 32; i++)
        {
            resolved = rtlCtx.ResolveRoot(StyleOverride.None, StyleOverride.None, chipClass);
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(16f, resolved.Values.Padding.Right);
        Assert.Equal(12f, resolved.Values.Margin.Right);

        // EffectiveStyleInspector agrees when IsRtl: true!
        Diagnostics.DiagnosticsEffectiveStyleInspection inspected = Diagnostics.EffectiveStyleInspector.Inspect(new Diagnostics.EffectiveStyleInspectionRequest
        {
            Provider = dirProvider,
            Target = boxTarget,
            PublicClasses = [chipClass],
            IsRtl = true,
        });
        Assert.True(inspected.TryGetProperty("padding-right", out Diagnostics.DiagnosticsStylePropertyEntry? pr));
        Assert.Equal("16px", pr!.EffectiveValue);
        Assert.True(inspected.TryGetProperty("margin-right", out Diagnostics.DiagnosticsStylePropertyEntry? mr));
        Assert.Equal("12px", mr!.EffectiveValue);
    }

    [Fact]
    public void L13_WrapperStyleProviderExposingDeclarationOrderMatchesStylesheetOrderWithZeroGc()
    {
        StyleClassId first = StyleClassId.FromName("surface");
        StyleClassId second = StyleClassId.FromName("accent");
        ColorToken firstBg = ColorToken.FromHexRgba(0x112233FFu);
        ColorToken secondBg = ColorToken.FromHexRgba(0x445566FFu);

        ImmutableStyleProvider inner = ImmutableStyleProvider.Create(
            DesignSystemId.Default,
            "Default",
            1u,
            rules: ReadOnlySpan<StyleRuleEntry>.Empty,
            publicClasses:
            [
                new StylePublicClassEntry(first, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleOverride.Empty.WithBackground(firstBg)),
                new StylePublicClassEntry(second, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleOverride.Empty.WithBackground(secondBg)),
            ]);
        IStyleProvider wrapper = new ForwardingStyleProviderWrapper(inner);

        var ctx = new ComponentStyleContext(
            wrapper,
            StyleTargetId.None,
            StyleVariantId.None,
            isUnstyled: false,
            StyleConditionFlags.None,
            StyleBreakpointBucket.None,
            StyleScopeChain.Empty);

        // Pass reversed attribute order [second, first] -> stylesheet second (`accent`) MUST still win!
        StyleClassId[] reversed = [second, first];
        for (int w = 0; w < 4; w++)
        {
            _ = ctx.ResolveRoot(StyleOverride.None, StyleOverride.None, (ReadOnlySpan<StyleClassId>)reversed, out _);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        StyleOverride resolved = ctx.ResolveRoot(StyleOverride.None, StyleOverride.None, (ReadOnlySpan<StyleClassId>)reversed, out _);
        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(secondBg, resolved.Values.Background);

        // StyleResolver and EffectiveStyleInspector agree via IStyleProvider.TryGetPublicClassDeclarationOrder!
        StyleResolutionTrace trace = StyleResolver.TraceRoot(in ctx, StyleOverride.None, StyleOverride.None, (ReadOnlySpan<StyleClassId>)reversed);
        Assert.Equal(secondBg, trace.Resolved.Values.Background);

        Diagnostics.DiagnosticsEffectiveStyleInspection inspected = Diagnostics.EffectiveStyleInspector.Inspect(new Diagnostics.EffectiveStyleInspectionRequest
        {
            Provider = wrapper,
            PublicClasses = reversed,
        });
        Assert.True(inspected.TryGetProperty("background", out Diagnostics.DiagnosticsStylePropertyEntry? bgProp));
        Assert.Equal("#445566", bgProp!.EffectiveValue);
    }

    private sealed class ForwardingStyleProviderWrapper(ImmutableStyleProvider inner) : IStyleProvider
    {
        public DesignSystemId Id => inner.Id;
        public string Name => inner.Name;
        public uint Version => inner.Version;
        public bool HasTarget(StyleTargetId target) => inner.HasTarget(target);
        public bool HasPublicClass(StyleClassId classId) => inner.HasPublicClass(classId);
        public bool TryApplyRule(in StyleRuleLookupKey key, ref StyleOverride target, ref StyleImpact impact) =>
            inner.TryApplyRule(in key, ref target, ref impact);
        public bool TryApplyPublicClass(StyleClassId classId, StyleConditionBucket state, StyleBreakpointBucket breakpoint, ref StyleOverride target, ref StyleImpact impact) =>
            inner.TryApplyPublicClass(classId, state, breakpoint, ref target, ref impact);
        public bool TryGetPublicClassDeclarationOrder(StyleClassId classId, out int declarationOrder) =>
            inner.TryGetPublicClassDeclarationOrder(classId, out declarationOrder);
    }

    private sealed class DirectionalMemoParentComponent(StyleClassId chipClass) : RaviaComponent
    {
        private bool _useRtl;
        public DirectionalMemoChildComponent Child { get; } = new(chipClass);

        public void SetUseRtl(bool useRtl)
        {
            _useRtl = useRtl;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Style.Default);
            using (b.PushDirection(_useRtl ? TextDirection.Rtl : TextDirection.Ltr))
            {
                if (!b.TryGetChild(Id, 1u, 1u, out DirectionalMemoChildComponent? c, out ComponentId cid))
                {
                    c = Child;
                    cid = b.MountChild(Id, 1u, 1u, c);
                }

                // Pass paramsChanged: false so child ONLY re-renders via ReadsDirection invalidation!
                b.RenderChild(c, cid, paramsChanged: false);
            }

            b.CloseCol();
        }
    }

    private sealed class DirectionalMemoChildComponent(StyleClassId chipClass) : RaviaComponent
    {
        public int RenderCount { get; private set; }
        public float LastPaddingLeft { get; private set; }
        public float LastPaddingRight { get; private set; }
        public float LastMarginLeft { get; private set; }
        public float LastMarginRight { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            ComponentStyleContext ctx = b.GetComponentStyle(PrimitiveStyleTargets.Box);
            StyleOverride ov = ctx.ResolveRoot(StyleOverride.None, StyleOverride.None, chipClass);
            Style s = Style.Default;
            ov.ApplyTo(ref s);
            LastPaddingLeft = s.Padding.Left;
            LastPaddingRight = s.Padding.Right;
            LastMarginLeft = s.Margin.Left;
            LastMarginRight = s.Margin.Right;
            _ = b.OpenBox(in s);
            b.CloseBox();
        }
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate RaviaUi repository root.");
    }
}
