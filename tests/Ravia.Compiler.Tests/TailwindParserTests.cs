using Microsoft.CodeAnalysis;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class TailwindParserTests
{
    [Fact]
    public void ValidTokensVariantsAndConditionals_Compile_InvalidTokensEmitDiagnosticsWithHints()
    {
        // Valid rich utility set: spacing, sizing, inset, arbitrary px/%, hex/opacity, variants, mixed conditional
        GeneratorDriverRunResult okRun = RazorParserTests.RunGenerator("Styled.razor", """
            @namespace TestApp
            <Col Class="w-full h-[320px] min-w-[50%] max-w-full p-4 px-5 m-2 gap-y-3 relative overflow-hidden rounded-xl border-2 border-[#334155] bg-black/50 shadow-md shadow-[#00000044]">
                <Box Class="absolute top-0 right-2 w-1/2 h-auto pt-1 pr-2 pb-3 pl-4 mt-1 mr-2 mb-3 ml-4 flex-wrap justify-between items-center rounded-[10px] border-[3px] bg-[#1E293B]/80" />
                <Button Class="px-3 py-1.5 hover:px-6 focus:border-focus-ring active:bg-accent-pressed @(_on ? "bg-accent text-primary" : "bg-surface text-secondary")"
                        OnClick="Toggle">
                    Toggle
                </Button>
                <Text Class="text-[18px] leading-[24px] font-bold text-[#F8FAFC]">Styled</Text>
            </Col>
            @code {
                private bool _on;
                private void Toggle() => _on = !_on;
            }
            """);

        Assert.Empty(okRun.Diagnostics);
        string src = Assert.Single(okRun.GeneratedTrees).ToString();

        // Side-preserving delta: hover:px-6 preserves s.Padding.Top & s.Padding.Bottom!
        Assert.Contains("new global::Ravia.Edges(s.Padding.Top, 24f, s.Padding.Bottom, 24f)", src);
        // Inset top-0 right-2 preserves float.NaN (Edges.Auto) on untouched Bottom and Left!
        Assert.Contains("new global::Ravia.Edges(0f, 8f, float.NaN, float.NaN)", src);
        // Explicit shadow color preserved alongside shadow-md
        Assert.Contains("ShadowColor = global::Ravia.ColorToken.FromHexRgba(0x00000044u)", src);
        // Disambiguated text-[18px] vs text-[#F8FAFC] and border-[3px] vs border-[#334155]
        Assert.Contains("FontSize = 18f", src);
        Assert.Contains("LineHeight = 24f", src);
        Assert.Contains("BorderWidth = 3f", src);
        Assert.Contains("ColorToken.FromHexRgba(0xF8FAFCFFu)", src);
        Assert.Contains("ColorToken.FromHexRgba(0x334155FFu)", src);
        Assert.Contains("ColorToken.FromHexRgba(0x00000080u)", src); // bg-black/50

        // RAV010: Unknown token with Levenshtein typo suggestion
        GeneratorDriverRunResult typoRun = RazorParserTests.RunGenerator("Typo.razor", """
            <Box Class="bg-surfce" />
            """);
        Diagnostic typoDiag = Assert.Single(typoRun.Diagnostics, d => d.Id == "RAV010");
        Assert.Contains("bg-surface", typoDiag.GetMessage());

        // RAV011: Unsupported variant prefix
        GeneratorDriverRunResult variantRun = RazorParserTests.RunGenerator("BadVariant.razor", """
            <Box Class="md:p-4 dark:bg-surface" />
            """);
        Assert.Equal(2, variantRun.Diagnostics.Count(d => d.Id == "RAV011"));

        // RAV012: Malformed arbitrary values & colors
        GeneratorDriverRunResult badArbRun = RazorParserTests.RunGenerator("BadArb.razor", """
            <Box Class="w-[abc] bg-[#12345] bg-black/150 bg-surface/50" />
            """);
        Assert.Equal(4, badArbRun.Diagnostics.Count(d => d.Id == "RAV012"));
    }

    [Fact]
    public void ComprehensiveTailwindVocabulary_AndMalformedBranches_AreValidatedAccurately()
    {
        GeneratorDriverRunResult run = RazorParserTests.RunGenerator("AllTokens.razor", """
            @namespace TestApp
            <Col Class="flex-col flex-row-reverse flex-col-reverse flex-auto flex-none grow-0 shrink shrink-0 flex-nowrap flex-wrap-reverse justify-start justify-end justify-center justify-around justify-evenly items-stretch items-start items-end overflow-visible">
                <Box Class="w-1/3 h-2/3 min-w-1/4 min-h-3/4 max-w-[80%] max-h-auto m-2 mx-3 my-4 gap-2 gap-x-1 gap-y-3 inset-2 inset-x-1 inset-y-2 bottom-1 left-2" />
                <Box Class="border-0 border-4 shadow-none shadow-sm shadow shadow-lg shadow-xl bg-[#0F8]" />
                <Box Class="bg-[#11223344] text-danger border-badge" />
                <Box Class="bg-white text-warning" />
                <Box Class="bg-badge text-badge" />
                <Box Class="bg-transparent" />
                <Box Class="@(_a ? "hover:bg-surface-hover" : "focus:border-strong")" />
                <Box Class="@(_a ? "bg-accent" : "active:bg-accent-pressed")" />
                <Box Class="p-2 @(_a ? "bg-accent" : "bg-surface") rounded-sm" />
            </Col>
            @code { private bool _a; }
            """);

        Assert.Empty(run.Diagnostics);
        string src = Assert.Single(run.GeneratedTrees).ToString();
        Assert.Contains("ColorToken.FromHexRgba(0x00FF88FFu)", src);
        Assert.Contains("ColorToken.FromHexRgba(0x11223344u)", src);
        Assert.Contains("ThemeColorId.BadgeBackground", src);
        Assert.Contains("ThemeColorId.BadgeText", src);
        Assert.Contains("ThemeColorId.BadgeBorder", src);
        Assert.Contains("ThemeColorId.Danger", src);
        Assert.Contains("ThemeColorId.Warning", src);

        // Additional RAV004 / RAV011 / RAV012 edge cases
        GeneratorDriverRunResult errs = RazorParserTests.RunGenerator("AllErrors.razor", """
            <Col>
                <Box Class="p-2 @(_a ? "bg-app" : "bg-surface") @(_b ? "m-1" : "m-2")" />
                <Box Class="@(_a ? _x : _y)" />
                <Box Class="@(_a ? "bg-app" + "p-1" : "bg-surface")" />
                <Box Class="hover:focus:p-2" />
                <Box Class="w-[-5px] h-[bad%] p-[12em] rounded-[abc] leading-[bad] bg-[nothex] bg-[#GGG] text-[bad] border-[bad] bg-badge/50" />
            </Col>
            """);

        Assert.True(errs.Diagnostics.Count(d => d.Id == "RAV004") >= 3);
        Assert.Contains(errs.Diagnostics, d => d.Id == "RAV011");
        Assert.True(errs.Diagnostics.Count(d => d.Id == "RAV012") >= 8);

        // Regression: ?? and ?[ in conditional Class, gap-x/inset-x RAV012, non-duplicated prefix diagnostics, variant shadow preserving base color
        GeneratorDriverRunResult condReg = RazorParserTests.RunGenerator("CondReg.razor", """
            @namespace TestApp
            <Col Class="shadow-md shadow-[#1E293B88] hover:shadow-lg">
                <Box Class="@(_flag ?? false ? "bg-accent" : "bg-surface")" />
                <Box Class="@(_arr?[0] == 1 ? "p-2" : "p-4")" />
            </Col>
            @code {
                private bool? _flag;
                private int[]? _arr;
            }
            """);
        Assert.Empty(condReg.Diagnostics);
        string condSrc = Assert.Single(condReg.GeneratedTrees).ToString();
        Assert.Contains("(_flag ?? false)", condSrc);
        Assert.Contains("(_arr?[0] == 1)", condSrc);
        int hoverIdx = condSrc.IndexOf("private static global::Ravia.Style Style_N0_Hover", StringComparison.Ordinal);
        Assert.True(hoverIdx > 0);
        int hoverEnd = condSrc.IndexOf("};", hoverIdx, StringComparison.Ordinal);
        Assert.DoesNotContain("ShadowColor", condSrc.Substring(hoverIdx, hoverEnd - hoverIdx));

        GeneratorDriverRunResult prefixErrs = RazorParserTests.RunGenerator("PrefixErrs.razor", """
            <Col>
                <Box Class="gap-x-[bad] inset-x-[bad]" />
                <Box Class="bg-surfce @(_flag ? "p-2" : "p-4")" />
            </Col>
            """);
        Assert.Equal(2, prefixErrs.Diagnostics.Count(d => d.Id == "RAV012"));
        Assert.Single(prefixErrs.Diagnostics, d => d.Id == "RAV010");

        // Regression (neon-r1): shadow-none overridden by shadow-md, variant shadow before base shadow color, and shadow-none + hover:shadow-lg
        GeneratorDriverRunResult shadowOrder = RazorParserTests.RunGenerator("ShadowOrder.razor", """
            @namespace TestApp
            <Col Class="shadow-none shadow-md">
                <Box Class="hover:shadow-lg shadow-md shadow-[#1E293B88]" />
                <Box Class="shadow-none hover:shadow-lg" />
            </Col>
            """);
        Assert.Empty(shadowOrder.Diagnostics);
        string sSrc = Assert.Single(shadowOrder.GeneratedTrees).ToString();

        // N0: shadow-none followed by shadow-md must emit ThemeColorId.Shadow
        int n0Start = sSrc.IndexOf("private static global::Ravia.Style Style_N0()", StringComparison.Ordinal);
        int n0End = sSrc.IndexOf("};", n0Start, StringComparison.Ordinal);
        Assert.Contains("ThemeColorId.Shadow", sSrc.Substring(n0Start, n0End - n0Start));

        // N1_Hover: hover:shadow-lg appearing BEFORE shadow-[#1E293B88] must NOT overwrite base ShadowColor
        int n1hStart = sSrc.IndexOf("private static global::Ravia.Style Style_N1_Hover", StringComparison.Ordinal);
        int n1hEnd = sSrc.IndexOf("};", n1hStart, StringComparison.Ordinal);
        Assert.DoesNotContain("ShadowColor", sSrc.Substring(n1hStart, n1hEnd - n1hStart));

        // N2_Hover: shadow-none + hover:shadow-lg MUST apply ThemeColorId.Shadow on hover
        int n2hStart = sSrc.IndexOf("private static global::Ravia.Style Style_N2_Hover", StringComparison.Ordinal);
        int n2hEnd = sSrc.IndexOf("};", n2hStart, StringComparison.Ordinal);
        Assert.Contains("ThemeColorId.Shadow", sSrc.Substring(n2hStart, n2hEnd - n2hStart));

        // Regression (carbon-r1): negative arbitrary pixels allowed ONLY on margin/inset, rejected on padding/gap/radius/leading/text/border;
        // and shadow-md hover:shadow-none active:shadow-lg restores base shadow color on active.
        GeneratorDriverRunResult negOk = RazorParserTests.RunGenerator("NegOk.razor", """
            @namespace TestApp
            <Box Class="m-[-8px] top-[-4px] shadow-md hover:shadow-none active:shadow-lg" />
            """);
        Assert.Empty(negOk.Diagnostics);
        string negSrc = Assert.Single(negOk.GeneratedTrees).ToString();
        int activeStart = negSrc.IndexOf("private static global::Ravia.Style Style_N0_Active", StringComparison.Ordinal);
        int activeEnd = negSrc.IndexOf("};", activeStart, StringComparison.Ordinal);
        Assert.Contains("ThemeColorId.Shadow", negSrc.Substring(activeStart, activeEnd - activeStart));

        GeneratorDriverRunResult negErrs = RazorParserTests.RunGenerator("NegErrs.razor", """
            <Box Class="p-[-8px] gap-[-4px] rounded-[-4px] leading-[-10px] text-[-18px] border-[-2px]" />
            """);
        Assert.Equal(6, negErrs.Diagnostics.Count(d => d.Id == "RAV012"));

        // Regression (neon-r2): same-variant shadow-none followed by a shadow preset (static or C1 conditional)
        // must NOT leak ThemeColorId.Transparent onto the hover shadow.
        GeneratorDriverRunResult sameVarShadow = RazorParserTests.RunGenerator("SameVarShadow.razor", """
            @namespace TestApp
            <Col>
                <Box Class="shadow-md hover:shadow-none hover:shadow-lg" />
                <Box Class="shadow-md hover:shadow-none @(_lift ? "hover:shadow-lg" : "")" />
            </Col>
            @code { private bool _lift = true; }
            """);
        Assert.Empty(sameVarShadow.Diagnostics);
        string svSrc = Assert.Single(sameVarShadow.GeneratedTrees).ToString();

        int sv1hStart = svSrc.IndexOf("private static global::Ravia.Style Style_N1_Hover", StringComparison.Ordinal);
        int sv1hEnd = svSrc.IndexOf("};", sv1hStart, StringComparison.Ordinal);
        Assert.DoesNotContain("Transparent", svSrc.Substring(sv1hStart, sv1hEnd - sv1hStart));

        int sv2ThStart = svSrc.IndexOf("private static global::Ravia.Style Style_N2_T_Hover", StringComparison.Ordinal);
        int sv2ThEnd = svSrc.IndexOf("};", sv2ThStart, StringComparison.Ordinal);
        Assert.DoesNotContain("Transparent", svSrc.Substring(sv2ThStart, sv2ThEnd - sv2ThStart));

        int sv2FhStart = svSrc.IndexOf("private static global::Ravia.Style Style_N2_F_Hover", StringComparison.Ordinal);
        int sv2FhEnd = svSrc.IndexOf("};", sv2FhStart, StringComparison.Ordinal);
        Assert.Contains("Transparent", svSrc.Substring(sv2FhStart, sv2FhEnd - sv2FhStart));

        // Regression (carbon-r4): per-side/per-corner rounded-* preserves untouched base corners on hover,
        // and basis-* sets Style.FlexBasis cleanly.
        GeneratorDriverRunResult cornersAndBasis = RazorParserTests.RunGenerator("CornersAndBasis.razor", """
            @namespace TestApp
            <Col Class="rounded-md hover:rounded-t-xl basis-1/2">
                <Box Class="rounded-tl-[8px] rounded-br-lg basis-[120px]" />
                <Box Class="rounded-t rounded-r-sm rounded-b-none rounded-l-2xl basis-auto" />
                <Box Class="rounded-tr-md rounded-bl-full basis-full" />
            </Col>
            """);
        Assert.Empty(cornersAndBasis.Diagnostics);
        string cbSrc = Assert.Single(cornersAndBasis.GeneratedTrees).ToString();
        Assert.Contains("FlexBasis = global::Ravia.Dimension.Percent(50f)", cbSrc);
        Assert.Contains("FlexBasis = global::Ravia.Dimension.Px(120f)", cbSrc);
        Assert.Contains("FlexBasis = global::Ravia.Dimension.Auto", cbSrc);
        Assert.Contains("FlexBasis = global::Ravia.Dimension.Percent(100f)", cbSrc);
        int cbHoverStart = cbSrc.IndexOf("private static global::Ravia.Style Style_N0_Hover", StringComparison.Ordinal);
        int cbHoverEnd = cbSrc.IndexOf("};", cbHoverStart, StringComparison.Ordinal);
        string cbHoverBody = cbSrc.Substring(cbHoverStart, cbHoverEnd - cbHoverStart);
        Assert.Contains("new global::Ravia.Corners(14f, 14f, s.BorderRadius.BottomRight, s.BorderRadius.BottomLeft)", cbHoverBody);

        GeneratorDriverRunResult trailingHyphenRadius = RazorParserTests.RunGenerator("BadRadius.razor", """
            <Box Class="rounded-t- rounded-tl- rounded-" />
            """);
        Assert.Equal(3, trailingHyphenRadius.Diagnostics.Count(d => d.Id == "RAV010"));
    }
}
