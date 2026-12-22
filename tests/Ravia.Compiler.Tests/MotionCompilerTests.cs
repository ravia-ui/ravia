using System.Collections.Immutable;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class MotionCompilerTests
{
    private const string CustomCardCs = """
        using Ravia;

        namespace TestMotion
        {
            public sealed class MotionCard : RaviaComponent
            {
                [Parameter] public StyleOverride Style { get; set; }

                public override void Render(scoped ref FrameBuilder b)
                {
                    ComponentId selfId = b.OwnerId;
                    Style s = global::Ravia.Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(50f) };
                    VisualEffect fx = VisualEffect.Identity;
                    bool hasFx = false;
                    RaviaStyleMerge.Apply(ref s, ref fx, ref hasFx, Style);
                    if (hasFx)
                    {
                        b.AttachVisualEffect(ref s, in fx);
                    }

                    _ = b.Box(in s, selfId.Value, 1u);
                }
            }
        }
        """;

    private static (GeneratorDriverRunResult Result, Compilation OutputCompilation) RunMotion(
        (string FileName, string Content)[] files,
        string? extraCs = CustomCardCs)
    {
        SyntaxTree[] trees = extraCs is not null
            ? [CSharpSyntaxTree.ParseText(extraCs)]
            : Array.Empty<SyntaxTree>();
        CSharpCompilation compilation = RazorParserTests.CreateBaseCompilation(trees);

        var texts = new AdditionalText[files.Length];
        for (int i = 0; i < files.Length; i++)
        {
            texts[i] = new RazorParserTests.InMemoryAdditionalText("/proj/" + files[i].FileName, files[i].Content);
        }

        var generator = new RaviaRazorGenerator();
        var options = new RazorParserTests.TestAnalyzerConfigOptionsProvider("TestMotion", "/proj");
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator.AsSourceGenerator()],
            additionalTexts: ImmutableArray.Create(texts),
            optionsProvider: options);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
        return (driver.GetRunResult(), output);
    }

    private static void AssertCompilesWithoutErrors(Compilation compilation)
    {
        Diagnostic[] errors = compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();
        Assert.Empty(errors);
    }

    private static Assembly EmitAssembly(Compilation compilation)
    {
        using var ms = new MemoryStream();
        var emit = compilation.Emit(ms);
        Assert.True(emit.Success, string.Join("\n", emit.Diagnostics));
        ms.Position = 0;
        return Assembly.Load(ms.ToArray());
    }

    [Fact]
    public void AllMotionTokens_TransitionsVariantsAndNegatedTranslates_CompileAndExecuteZeroClosure()
    {
        const string markup = """
            @namespace TestMotion
            @using Ravia

            <Col Class="w-full h-full gap-2">
                <Button Class="bg-surface hover:bg-accent transition-colors duration-150 ease-out active:scale-95 origin-center">Save</Button>
                <Box Class="opacity-50 scale-x-105 scale-y-95 translate-x-4 -translate-y-2 origin-top-left transition-all duration-[250ms] ease-spring" />
                <Box Class="-translate-x-[12px] translate-y-[-8px] opacity-[0.35] scale-[1.03] transition-transform ease-linear duration-0" />
                <Box Class="w-6 h-6 @(_loading ? "animate-spin" : "animate-none")" />
                <Box Class="w-4 h-4 @(_pulse ? "animate-pulse" : "animate-bounce")" />
                <Box Class="w-4 h-4 @(_useTrans ? "transition-opacity duration-200 ease-in" : "transition-none") @(_hidden ? "opacity-0" : "opacity-100")" />
                <Box Class="bg-surface" Style="@_dynamicOverride" />
                <MotionCard Class="opacity-75 scale-90 translate-x-2" />
            </Col>

            @code {
                public bool _loading = true;
                public bool _pulse = true;
                public bool _useTrans = true;
                public bool _hidden;
                public StyleOverride _dynamicOverride = StyleOverride.None.WithOpacity(0.4f).WithTranslateX(15f);
            }
            """;

        (GeneratorDriverRunResult result, Compilation output) = RunMotion([("MotionView.ravia", markup)]);
        Assert.Empty(result.Diagnostics);
        AssertCompilesWithoutErrors(output);

        SyntaxTree genTree = Assert.Single(result.GeneratedTrees);
        string generated = genTree.ToString();
        // Zero anonymous lambdas or display-class closures in generated code.
        Assert.Empty(genTree.GetRoot().DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.AnonymousFunctionExpressionSyntax>());
        Assert.Contains("b.ApplyTransition(", generated, StringComparison.Ordinal);
        Assert.Contains("b.ApplyPresetAnimation(", generated, StringComparison.Ordinal);
        Assert.Contains("b.AttachVisualEffect(", generated, StringComparison.Ordinal);
        Assert.Contains("RaviaStyleMerge.Apply(ref ", generated, StringComparison.Ordinal);

        // Execute generated component at runtime and verify emitted VisualEffects!
        Assembly asm = EmitAssembly(output);
        Type viewType = asm.GetType("TestMotion.MotionView")!;
        var instance = (RaviaComponent)Activator.CreateInstance(viewType)!;
        var host = new ComponentHost();
        ComponentId rootId = host.MountRoot(instance);
        using var arena = new FrameArena();

        host.BeginRenderFrame();
        FrameBuilder b = arena.BeginFrame(400f, 300f, 1f);
        b.AttachContext(default, host);
        host.RenderRoot(ref b, rootId);
        host.PruneUnvisitedChildren();

        Assert.Equal(4u, arena.VisualEffectCount);
        // Check that _dynamicOverride (opacity 0.4, translateX 15) reached VisualEffect side-table even though Class="bg-surface" had no motion tokens!
        bool foundDynamicOverride = false;
        bool foundNegatedTranslate = false;
        bool foundCardOpacity = false;
        foreach (VisualEffect fx in arena.ActiveVisualEffects)
        {
            if (MathF.Abs(fx.Opacity - 0.4f) < 0.01f && MathF.Abs(fx.TranslateX - 15f) < 0.01f)
            {
                foundDynamicOverride = true;
            }

            if (MathF.Abs(fx.TranslateX - (-12f)) < 0.01f && MathF.Abs(fx.TranslateY - (-8f)) < 0.01f && MathF.Abs(fx.Opacity - 0.35f) < 0.01f && MathF.Abs(fx.ScaleX - 1.03f) < 0.01f)
            {
                foundNegatedTranslate = true;
            }

            if (MathF.Abs(fx.Opacity - 0.75f) < 0.01f && MathF.Abs(fx.ScaleX - 0.9f) < 0.01f && MathF.Abs(fx.TranslateX - 8f) < 0.01f)
            {
                foundCardOpacity = true;
            }
        }

        Assert.True(foundDynamicOverride, "Style=\"@expr\" with WithOpacity/WithTranslateX must attach VisualEffect even without motion tokens in Class.");
        Assert.True(foundNegatedTranslate, "-translate-x-[12px] translate-y-[-8px] opacity-[0.35] scale-[1.03] must emit exact VisualEffect.");
        Assert.True(foundCardOpacity, "Custom component Class=\"opacity-75 scale-90 translate-x-2\" must forward VisualEffect via StyleOverride.");
        Assert.True(host.Animations.HasActiveAnimations);

        // Step animations and re-render: animate-spin & animate-pulse must now emit non-identity VisualEffects.
        Assert.True(host.Animations.Step(0.05f, host));
        host.BeginRenderFrame();
        FrameBuilder b2 = arena.BeginFrame(400f, 300f, 1f);
        b2.AttachContext(default, host);
        host.RenderRoot(ref b2, rootId);
        host.PruneUnvisitedChildren();
        Assert.True(arena.VisualEffectCount >= 6u);
        Assert.Contains(arena.ActiveVisualEffects.ToArray(), fx => fx.RotationRadians > 0.1f);
    }

    [Theory]
    [InlineData("hover:transition-colors", "RAV012")]
    [InlineData("sm:animate-spin", "RAV012")]
    [InlineData("focus:duration-150", "RAV012")]
    [InlineData("active:ease-out", "RAV012")]
    [InlineData("--translate-x-4", "RAV012")]
    [InlineData("-translate-x-[-12px]", "RAV012")]
    [InlineData("opacity-[1.5]", "RAV012")]
    [InlineData("opacity-[-0.1]", "RAV012")]
    [InlineData("scale-[abc]", "RAV012")]
    [InlineData("duration-[-50ms]", "RAV012")]
    [InlineData("duration-[200s]", "RAV012")]
    [InlineData("animate-wiggle", "RAV010")]
    [InlineData("transition-bogus", "RAV010")]
    public void InvalidMotionTokens_EmitExpectedDiagnostics(string badToken, string expectedCode)
    {
        string markup = $"""
            @namespace TestMotion
            @using Ravia

            <Box Class="{badToken}" />
            """;

        (GeneratorDriverRunResult result, _) = RunMotion([("BadMotion.ravia", markup)]);
        Assert.Contains(result.Diagnostics, d => d.Id == expectedCode);
    }

    [Theory]
    [InlineData("transition-colors duration-150")]
    [InlineData("animate-spin")]
    [InlineData("ease-spring")]
    [InlineData("duration-200")]
    public void MotionDirectivesOnCustomComponent_EmitRAV029(string motionTokens)
    {
        string markup = $"""
            @namespace TestMotion
            @using Ravia

            <MotionCard Class="{motionTokens}" />
            """;

        (GeneratorDriverRunResult result, _) = RunMotion([("BadCard.ravia", markup)]);
        Assert.Contains(result.Diagnostics, d => d.Id == "RAV029");
    }

    [Fact]
    public void ImplicitInlineTextInsideOpacityContainer_NeverDoubleAppliesVisualEffectIndex()
    {
        const string markup = """
            @namespace TestMotion
            @using Ravia

            <Col Class="opacity-50 text-sm">Hello Motion</Col>
            """;

        (GeneratorDriverRunResult result, Compilation output) = RunMotion([("OpacityText.ravia", markup)]);
        Assert.Empty(result.Diagnostics);
        AssertCompilesWithoutErrors(output);

        Assembly asm = EmitAssembly(output);
        var instance = (RaviaComponent)Activator.CreateInstance(asm.GetType("TestMotion.OpacityText")!)!;
        var host = new ComponentHost();
        ComponentId rootId = host.MountRoot(instance);
        using var arena = new FrameArena();

        host.BeginRenderFrame();
        FrameBuilder b = arena.BeginFrame(200f, 100f, 1f);
        b.AttachContext(default, host);
        host.RenderRoot(ref b, rootId);
        host.PruneUnvisitedChildren();

        Assert.Equal(2u, arena.NodeCount);
        Assert.Equal(1u, arena.ActiveNodes[0].Style.VisualEffectIndex); // Parent <Col> has opacity-50
        Assert.Equal(0u, arena.ActiveNodes[1].Style.VisualEffectIndex); // Child implicit <Text> MUST NOT copy VisualEffectIndex!
    }

    [Fact]
    public void ResponsiveAndConditionalSingleBranchMotion_CompileCleanly()
    {
        const string markup = """
            @namespace TestMotion
            @using Ravia

            <Col Class="w-full">
                <Box Class="sm:opacity-75 md:translate-x-2 lg:scale-105 xl:origin-bottom-right sm:hover:opacity-100 md:active:scale-95" />
                <Box Class="origin-top origin-top-right origin-right origin-bottom-right origin-bottom origin-bottom-left origin-left origin-top-left origin-center" />
                <Box Class="@(_a ? "transition duration-75 ease-in-out" : "") @(_b ? "opacity-50" : "opacity-100")" />
                <Box Class="@(_a ? "" : "transition-shadow duration-300 ease-out") @(_b ? "animate-ping" : "")" />
                <Box Class="@(_a ? "" : "animate-bounce") @(_b ? "sm:opacity-50 md:hover:scale-90" : "sm:opacity-100")" />
            </Col>

            @code {
                public bool _a = true;
                public bool _b = true;
            }
            """;

        (GeneratorDriverRunResult result, Compilation output) = RunMotion([("MotionMatrix.ravia", markup)]);
        Assert.Empty(result.Diagnostics);
        AssertCompilesWithoutErrors(output);
    }

    [Fact]
    public void MultipleTransitionUtilities_CombineFlagsWithBitwiseOrAndResetOnTransitionNone()
    {
        const string markup = """
            @namespace TestMotion
            @using Ravia

            <Col Class="w-full">
                <Button Class="transition-colors transition-transform duration-150 ease-out active:scale-95 bg-surface hover:bg-accent">Both</Button>
                <Box Class="transition-colors @(_extra ? "transition-transform" : "transition-opacity")" />
                <Box Class="transition-colors @(_a ? "bg-accent" : "bg-surface") @(_extra ? "transition-transform" : "transition-none")" />
                <Box Class="transition-opacity @(_a ? "transition-none transition-colors" : "") @(_extra ? "bg-accent" : "bg-surface")" />
                <Box Class="transition-colors transition-none" />
            </Col>

            @code {
                public bool _a = true;
                public bool _extra = true;
            }
            """;

        (GeneratorDriverRunResult result, Compilation output) = RunMotion([("CombinedTransitions.ravia", markup)]);
        Assert.Empty(result.Diagnostics);
        AssertCompilesWithoutErrors(output);

        string generated = Assert.Single(result.GeneratedTrees).ToString();
        Assert.Contains(
            "global::Ravia.TransitionProperty.Colors | global::Ravia.TransitionProperty.Transform",
            generated,
            StringComparison.Ordinal);
        Assert.Contains(
            "global::Ravia.TransitionProperty.Colors | global::Ravia.TransitionProperty.Opacity",
            generated,
            StringComparison.Ordinal);
        Assert.Contains("|= global::Ravia.TransitionProperty.Colors;", generated, StringComparison.Ordinal);
        Assert.Contains("|= global::Ravia.TransitionProperty.Transform;", generated, StringComparison.Ordinal);
        Assert.Contains("= global::Ravia.TransitionProperty.None;", generated, StringComparison.Ordinal);
        // Multi-segment `transition-none transition-colors` overwrites prior `transition-opacity` with `= Colors;` (not `|=`).
        Assert.Contains("= global::Ravia.TransitionProperty.Colors;", generated, StringComparison.Ordinal);
        // Fifth box (transition-colors transition-none) resets mask to 0 and skips ApplyTransition.
        int applyCount = generated.Split("b.ApplyTransition(", StringSplitOptions.None).Length - 1;
        Assert.Equal(4, applyCount);
    }
}
