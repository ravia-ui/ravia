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

        // RAV011: Unsupported variant prefix (sm:/md:/lg:/xl: are supported in M4a.1; 2xl: and dark: remain unsupported)
        GeneratorDriverRunResult variantRun = RazorParserTests.RunGenerator("BadVariant.razor", """
            <Box Class="2xl:p-4 dark:bg-surface" />
            """);
        Assert.Equal(2, variantRun.Diagnostics.Count(d => d.Id == "RAV011"));

        // RAV012: Malformed arbitrary values & colors (note: semantic /0-/100 opacity like bg-surface/50 is supported in M4e; >100 still errors)
        GeneratorDriverRunResult badArbRun = RazorParserTests.RunGenerator("BadArb.razor", """
            <Box Class="w-[abc] bg-[#12345] bg-black/150 bg-surface/150" />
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
                <Box Class="@(_a ? _x : _y)" />
                <Box Class="@(_a ? "bg-app" + "p-1" : "bg-surface")" />
                <Box Class="hover:focus:p-2" />
                <Box Class="w-[-5px] h-[bad%] p-[12em] rounded-[abc] leading-[bad] bg-[nothex] bg-[#GGG] text-[bad] border-[bad] bg-badge/50" />
            </Col>
            """);

        Assert.True(errs.Diagnostics.Count(d => d.Id == "RAV004") >= 2);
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

    [Fact]
    public void RingTokens_OverrideShadowCleanly_AndSupportCustomColorsAndZero()
    {
        GeneratorDriverRunResult run = RazorParserTests.RunGenerator("Rings.razor", """
            @namespace TestApp
            <Col Class="p-2">
                <Button Class="shadow-md focus:ring-2" OnClick="Go">A</Button>
                <Button Class="ring ring-accent focus:ring-0" OnClick="Go">B</Button>
                <Button Class="ring-1 focus:ring-4 focus:ring-[#22C55E]" OnClick="Go">C</Button>
                <Button Class="@(_on ? "bg-accent focus:border-strong" : "bg-surface")" OnClick="Go">D</Button>
                <Button Class="@(_on ? "bg-accent" : "bg-surface focus:ring-2")" OnClick="Go">E</Button>
                <Button Class="bg-surface" OnClick="Go">F</Button>
            </Col>
            @code {
                private bool _on;
                private void Go() { }
            }
            """);

        Assert.Empty(run.Diagnostics);
        string src = Assert.Single(run.GeneratedTrees).ToString();

        // N1 (shadow-md focus:ring-2): focus delta MUST zero OffsetX/Y/Blur, set Spread=2f, and set ThemeColorId.FocusRing!
        int n1FocusStart = src.IndexOf("private static global::Ravia.Style Style_N1_Focus", StringComparison.Ordinal);
        int n1FocusEnd = src.IndexOf("};", n1FocusStart, StringComparison.Ordinal);
        string n1Focus = src.Substring(n1FocusStart, n1FocusEnd - n1FocusStart);
        Assert.Contains("ShadowOffsetX = 0f", n1Focus);
        Assert.Contains("ShadowOffsetY = 0f", n1Focus);
        Assert.Contains("ShadowBlur = 0f", n1Focus);
        Assert.Contains("ShadowSpread = 2f", n1Focus);
        Assert.Contains("ThemeColorId.FocusRing", n1Focus);

        // N2 (ring ring-accent focus:ring-0): base uses Accent, focus clears to Transparent
        int n2BaseStart = src.IndexOf("private static global::Ravia.Style Style_N2()", StringComparison.Ordinal);
        int n2BaseEnd = src.IndexOf("};", n2BaseStart, StringComparison.Ordinal);
        Assert.Contains("ThemeColorId.Accent", src.Substring(n2BaseStart, n2BaseEnd - n2BaseStart));

        int n2FocusStart = src.IndexOf("private static global::Ravia.Style Style_N2_Focus", StringComparison.Ordinal);
        int n2FocusEnd = src.IndexOf("};", n2FocusStart, StringComparison.Ordinal);
        Assert.Contains("ThemeColorId.Transparent", src.Substring(n2FocusStart, n2FocusEnd - n2FocusStart));

        // N3 (ring-1 focus:ring-4 focus:ring-[#22C55E]): custom hex ring color preserved
        int n3FocusStart = src.IndexOf("private static global::Ravia.Style Style_N3_Focus", StringComparison.Ordinal);
        int n3FocusEnd = src.IndexOf("};", n3FocusStart, StringComparison.Ordinal);
        string n3Focus = src.Substring(n3FocusStart, n3FocusEnd - n3FocusStart);
        Assert.Contains("ShadowSpread = 4f", n3Focus);
        Assert.Contains("0x22C55EFFu", n3Focus);

        // Asymmetric conditional focus branches emit dynamic applyDefaultFocusRing (!__cN / __cN)
        Assert.Contains("applyDefaultFocusRing: false", src);
        Assert.Contains("applyDefaultFocusRing: !__c4", src);
        Assert.Contains("applyDefaultFocusRing: __c5", src);

        // Invalid ring color emits RAV012 or RAV010
        GeneratorDriverRunResult badRing = RazorParserTests.RunGenerator("BadRing.razor", """
            <Box Class="ring-[#12345] ring-unknown" />
            """);
        Assert.Contains(badRing.Diagnostics, d => d.Id == "RAV012");
        Assert.Contains(badRing.Diagnostics, d => d.Id == "RAV010");

        // Regression: implicit FocusRing color and explicit ring-<color> must NOT bleed into shadow-* presets
        // (neither across variants nor within the same base/variant delta, and symmetrically shadow-<color> must not bleed into ring-*).
        GeneratorDriverRunResult bleedRun = RazorParserTests.RunGenerator("RingShadowBleed.razor", """
            @namespace TestApp
            <Col>
                <Box Class="ring-2 hover:shadow-md" />
                <Box Class="shadow-md focus:ring-2 active:shadow-lg" />
                <Box Class="ring-2 ring-accent hover:shadow-md" />
                <Box Class="ring-2 ring-accent focus:ring-0 active:shadow-lg" />
                <Box Class="ring-2 ring-accent shadow-md" />
                <Box Class="shadow-md shadow-[#FF0000] ring-2" />
            </Col>
            """);
        Assert.Empty(bleedRun.Diagnostics);
        string bleedSrc = Assert.Single(bleedRun.GeneratedTrees).ToString();

        int b1HoverStart = bleedSrc.IndexOf("private static global::Ravia.Style Style_N1_Hover", StringComparison.Ordinal);
        int b1HoverEnd = bleedSrc.IndexOf("};", b1HoverStart, StringComparison.Ordinal);
        Assert.Contains("ThemeColorId.Shadow", bleedSrc.Substring(b1HoverStart, b1HoverEnd - b1HoverStart));

        int b2ActiveStart = bleedSrc.IndexOf("private static global::Ravia.Style Style_N2_Active", StringComparison.Ordinal);
        int b2ActiveEnd = bleedSrc.IndexOf("};", b2ActiveStart, StringComparison.Ordinal);
        Assert.Contains("ThemeColorId.Shadow", bleedSrc.Substring(b2ActiveStart, b2ActiveEnd - b2ActiveStart));

        int b3HoverStart = bleedSrc.IndexOf("private static global::Ravia.Style Style_N3_Hover", StringComparison.Ordinal);
        int b3HoverEnd = bleedSrc.IndexOf("};", b3HoverStart, StringComparison.Ordinal);
        Assert.Contains("ThemeColorId.Shadow", bleedSrc.Substring(b3HoverStart, b3HoverEnd - b3HoverStart));

        int b4ActiveStart = bleedSrc.IndexOf("private static global::Ravia.Style Style_N4_Active", StringComparison.Ordinal);
        int b4ActiveEnd = bleedSrc.IndexOf("};", b4ActiveStart, StringComparison.Ordinal);
        Assert.Contains("ThemeColorId.Shadow", bleedSrc.Substring(b4ActiveStart, b4ActiveEnd - b4ActiveStart));

        int b5BaseStart = bleedSrc.IndexOf("private static global::Ravia.Style Style_N5()", StringComparison.Ordinal);
        int b5BaseEnd = bleedSrc.IndexOf("};", b5BaseStart, StringComparison.Ordinal);
        Assert.Contains("ThemeColorId.Shadow", bleedSrc.Substring(b5BaseStart, b5BaseEnd - b5BaseStart));

        int b6BaseStart = bleedSrc.IndexOf("private static global::Ravia.Style Style_N6()", StringComparison.Ordinal);
        int b6BaseEnd = bleedSrc.IndexOf("};", b6BaseStart, StringComparison.Ordinal);
        Assert.Contains("ThemeColorId.FocusRing", bleedSrc.Substring(b6BaseStart, b6BaseEnd - b6BaseStart));
    }

    [Fact]
    public void TextWrappingAndTruncateTokens_EmitFlagsAndPropagateToButtonLabels()
    {
        GeneratorDriverRunResult run = RazorParserTests.RunGenerator("TruncateTokens.razor", """
            @namespace TestApp
            <Col Class="p-2">
                <Text Class="truncate">Long Title</Text>
                <Text Class="whitespace-nowrap text-ellipsis">Manual Ellipsis</Text>
                <Text Class="whitespace-normal text-clip hover:truncate">Hover Truncate</Text>
                <Button Class="w-24 h-9 px-3 truncate" OnClick="Go">Pulse Success</Button>
                <Button Class="@(_clip ? "truncate" : "whitespace-nowrap")" OnClick="Go">Dynamic</Button>
                <Col Class="@(_clip ? "whitespace-nowrap" : "whitespace-normal")">
                    <Text Class="text-sm">Inherited Dynamic</Text>
                    <Text Class="whitespace-normal">Overridden</Text>
                </Col>
            </Col>
            @code {
                private bool _clip;
                private void Go() { }
            }
            """);

        Assert.Empty(run.Diagnostics);
        string src = Assert.Single(run.GeneratedTrees).ToString();

        // N1 (<Text Class="truncate">): sets Overflow=Clip, OverflowY=Clip, TextNoWrap | TextEllipsis.
        int n1Start = src.IndexOf("private static global::Ravia.Style Style_N1()", StringComparison.Ordinal);
        int n1End = src.IndexOf("};", n1Start, StringComparison.Ordinal);
        string n1 = src.Substring(n1Start, n1End - n1Start);
        Assert.Contains("Overflow = global::Ravia.OverflowMode.Clip", n1);
        Assert.Contains("OverflowY = global::Ravia.OverflowAxis.Clip", n1);
        Assert.Contains("StyleFlags.TextNoWrap", n1);
        Assert.Contains("StyleFlags.TextEllipsis", n1);

        // N3 (hover:truncate): preserves unrelated bits and toggles TextNoWrap | TextEllipsis on hover.
        int n3HoverStart = src.IndexOf("private static global::Ravia.Style Style_N3_Hover", StringComparison.Ordinal);
        int n3HoverEnd = src.IndexOf("};", n3HoverStart, StringComparison.Ordinal);
        string n3Hover = src.Substring(n3HoverStart, n3HoverEnd - n3HoverStart);
        Assert.Contains("StyleFlags.TextNoWrap", n3Hover);
        Assert.Contains("StyleFlags.TextEllipsis", n3Hover);

        // N4 (<Button Class="... truncate">): propagates TextNoWrap | TextEllipsis + Overflow=Clip to bare text child.
        int n4TextStart = src.IndexOf("private static global::Ravia.Style Style_N4_Text()", StringComparison.Ordinal);
        int n4TextEnd = src.IndexOf("};", n4TextStart, StringComparison.Ordinal);
        string n4Text = src.Substring(n4TextStart, n4TextEnd - n4TextStart);
        Assert.Contains("StyleFlags.TextNoWrap", n4Text);
        Assert.Contains("StyleFlags.TextEllipsis", n4Text);
        Assert.Contains("Overflow = global::Ravia.OverflowMode.Clip", n4Text);

        // N5 (conditional dynamic Button): copies TextNoWrap & TextEllipsis dynamically into label text.
        int n5TextStart = src.IndexOf("private static global::Ravia.Style Style_N5_Text(", StringComparison.Ordinal);
        int n5TextEnd = src.IndexOf("};", n5TextStart, StringComparison.Ordinal);
        string n5Text = src.Substring(n5TextStart, n5TextEnd - n5TextStart);
        Assert.Contains("StyleFlags.TextNoWrap", n5Text);
        Assert.Contains("StyleFlags.TextEllipsis", n5Text);
    }
}
