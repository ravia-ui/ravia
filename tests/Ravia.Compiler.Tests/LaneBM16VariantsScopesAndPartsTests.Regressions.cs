using System.Collections.Immutable;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed partial class LaneBM16VariantsScopesAndPartsTests
{
    [Fact]
    public void B9c_Regression_DualStyleVariantParametersTieBreakingAndEmptyScopeOptIn()
    {
        const string dualCompSrc = """
            using Ravia;
            namespace RegDual;

            [RaviaStyleTarget("DualBtn")]
            public sealed class DualBtn : RaviaComponent
            {
                [Parameter] public StyleVariantId Variant { get; set; }
                [Parameter] public StyleVariantId StyleVariant { get; set; }
                public override void Render(scoped ref FrameBuilder b) { }
            }
            """;

        const string defCss = "DualBtn.primary { padding: 4px 8px; } @scope quiet { }";
        const string glassCss = "DualBtn.primary { padding: 8px 16px; } @scope quiet { DualBtn { padding: 2px 4px; } }";

        const string viewSrc = """
            <Col>
                <StyleScope Name="quiet">
                    <DualBtn Variant="primary" />
                    <DualBtn StyleVariant="primary" />
                </StyleScope>
            </Col>
            """;

        (CSharpCompilation comp, ImmutableArray<SyntaxTree> trees, ImmutableArray<Diagnostic> genDiags, ImmutableArray<Diagnostic> compDiags) =
            CompileWithGenerators(
                "RegDualApp",
                "RegDual",
                [dualCompSrc],
                [
                    ("/app/Styles/Default.ravia.css", defCss),
                    ("/app/Styles/Glass.ravia.css", glassCss),
                    ("/app/View.ravia", viewSrc),
                ]);

        Assert.Empty(genDiags);
        Assert.DoesNotContain(compDiags, d => d.Severity == DiagnosticSeverity.Error);
        string viewGen = trees.Single(t => t.FilePath.EndsWith("View.ravia.g.cs", StringComparison.Ordinal)).ToString();
        Assert.Contains(".Variant =", viewGen, StringComparison.Ordinal);
        Assert.Contains(".StyleVariant =", viewGen, StringComparison.Ordinal);
    }

    [Fact]
    public void B9c_Regression_DynamicStyleScopeNameNullWhitespaceSafeAndRowColDirectionOverride()
    {
        const string defCss = """
            Col { flex-direction: row; }
            Button { padding: 6px 12px; }
            @scope editor { Button { padding: 2px 4px; } }
            """;

        const string viewSrc = """
            <Col TestId="styled-col">
                <StyleScope Name="@ScopeName">
                    <Button TestId="dyn-scope-btn">Btn</Button>
                </StyleScope>
            </Col>
            @code {
                public string? ScopeName { get; set; } = "   ";
                public void SetScopeName(string? name) { ScopeName = name; StateHasChanged(); }
            }
            """;

        (CSharpCompilation comp, _, ImmutableArray<Diagnostic> genDiags, ImmutableArray<Diagnostic> compDiags) =
            CompileWithGenerators(
                "RegDynScopeApp",
                "RegDynScope",
                [],
                [
                    ("/app/Styles/Default.ravia.css", defCss),
                    ("/app/View.ravia", viewSrc),
                ]);

        Assert.Empty(genDiags);
        Assert.DoesNotContain(compDiags, d => d.Severity == DiagnosticSeverity.Error);

        byte[] bytes = EmitAssemblyBytes(comp);
        var alc = new CollectibleAssemblyContext();
        try
        {
            using var ms = new MemoryStream(bytes);
            Assembly asm = alc.LoadFromStream(ms);
            var prov = (IStyleProvider)asm.GetType("RegDynScope.RaviaStyleProviders")!.GetProperty("Default")!.GetValue(null)!;
            var view = (RaviaComponent)Activator.CreateInstance(asm.GetType("RegDynScope.View")!)!;

            using var arena = new FrameArena();
            var host = new ComponentHost();
            host.AttachStyleProvider(prov);
            ComponentId id = host.MountRoot(view);
            InteractionSnapshot snap = default;

            // Whitespace ScopeName must NOT throw and must resolve unscoped base padding (6/12).
            host.BeginRenderFrame();
            FrameBuilder fb1 = arena.BeginFrame(800f, 600f, 1f, in snap, host);
            host.RenderRoot(ref fb1, id);
            host.PruneUnvisitedChildren();

            Assert.Equal(FlexDirection.Row, arena.ActiveNodes[FindNodeByTestId(host, arena, "styled-col")].Style.Direction);
            Assert.Equal(new Edges(6f, 12f, 6f, 12f), arena.ActiveNodes[FindNodeByTestId(host, arena, "dyn-scope-btn")].Style.Padding);

            // Switch ScopeName to "editor" -> scoped padding (2/4)!
            view.GetType().GetMethod("SetScopeName")!.Invoke(view, ["editor"]);
            host.BeginRenderFrame();
            FrameBuilder fb2 = arena.BeginFrame(800f, 600f, 1f, in snap, host);
            host.RenderRoot(ref fb2, id);
            host.PruneUnvisitedChildren();

            Assert.Equal(new Edges(2f, 4f, 2f, 4f), arena.ActiveNodes[FindNodeByTestId(host, arena, "dyn-scope-btn")].Style.Padding);
        }
        finally
        {
            alc.Unload();
        }
    }

    [Fact]
    public void B9c_Regression_AdditionalPrimitivesAcceptVariantAndUnstyled()
    {
        const string defCss = """
            ScrollView.compact { padding: 4px 4px; }
            TextInput.compact { padding: 4px 8px; @apply focus:border-accent; }
            TextArea.compact { padding: 4px 8px; }
            Icon.compact { width: 16px; height: 16px; }
            RichText.compact { font-size: 12px; }
            Canvas.compact { width: 200px; height: 100px; }
            LayoutBox.compact { padding: 8px 8px; }
            """;

        const string viewSrc = """
            <ScrollView Variant="compact">
                <TextInput Variant="compact" Placeholder="Name" />
                <TextArea Variant="compact" Placeholder="Bio" />
                <Icon Name="Search" Variant="compact" />
                <RichText Variant="compact"><Span>Hello</Span></RichText>
                <Canvas Variant="compact" OnPaint="Paint" />
                <LayoutBox Variant="compact"><Box Unstyled="true" /></LayoutBox>
            </ScrollView>
            @code {
                private void Paint(ref CanvasDrawContext ctx, float w, float h) { }
            }
            """;

        (_, _, ImmutableArray<Diagnostic> genDiags, ImmutableArray<Diagnostic> compDiags) =
            CompileWithGenerators(
                "RegPrimsApp",
                "RegPrims",
                [],
                [
                    ("/app/Styles/Default.ravia.css", defCss),
                    ("/app/PrimsView.ravia", viewSrc),
                ]);

        Assert.Empty(genDiags);
        Assert.DoesNotContain(compDiags, d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void B9c_R1_TargetHoverFocusInteractionFlagsHitTestAndVariantIsolation()
    {
        const string defCss = """
            Box { width: 100px; height: 40px; background: #111111FF; @apply hover:bg-[#22AA22FF]; }
            Row.focusableCard { width: 100px; height: 40px; @apply focus:border-accent; }
            """;

        const string viewSrc = """
            <Col>
                <Box TestId="hover-box" />
                <Row TestId="plain-row" />
                <Row Variant="focusableCard" TestId="variant-row" />
                <Box Unstyled="true" TestId="unstyled-box" />
            </Col>
            """;

        (CSharpCompilation comp, _, ImmutableArray<Diagnostic> genDiags, ImmutableArray<Diagnostic> compDiags) =
            CompileWithGenerators(
                "R1FlagsApp",
                "R1Flags",
                [],
                [
                    ("/app/Styles/Default.ravia.css", defCss),
                    ("/app/FlagsView.ravia", viewSrc),
                ]);

        Assert.Empty(genDiags);
        Assert.DoesNotContain(compDiags, d => d.Severity == DiagnosticSeverity.Error);

        byte[] bytes = EmitAssemblyBytes(comp);
        var alc = new CollectibleAssemblyContext();
        try
        {
            using var ms = new MemoryStream(bytes);
            Assembly asm = alc.LoadFromStream(ms);
            var prov = (IStyleProvider)asm.GetType("R1Flags.RaviaStyleProviders")!.GetProperty("Default")!.GetValue(null)!;
            var view = (RaviaComponent)Activator.CreateInstance(asm.GetType("R1Flags.FlagsView")!)!;

            using var arena = new FrameArena();
            var host = new ComponentHost();
            host.AttachStyleProvider(prov);
            ComponentId rootId = host.MountRoot(view);
            InteractionSnapshot idle = default;

            host.BeginRenderFrame();
            FrameBuilder fb1 = arena.BeginFrame(400f, 300f, 1f, in idle, host);
            host.RenderRoot(ref fb1, rootId);
            host.PruneUnvisitedChildren();

            int hoverIdx = FindNodeByTestId(host, arena, "hover-box");
            int plainRowIdx = FindNodeByTestId(host, arena, "plain-row");
            int variantRowIdx = FindNodeByTestId(host, arena, "variant-row");
            int unstyledBoxIdx = FindNodeByTestId(host, arena, "unstyled-box");

            Assert.True(hoverIdx >= 0 && plainRowIdx >= 0 && variantRowIdx >= 0 && unstyledBoxIdx >= 0);

            // Base target Box has hover: -> Hoverable only (NOT Focusable!).
            Assert.Equal(InteractionFlags.Hoverable, arena.ActiveNodes[hoverIdx].InteractionFlags);
            // Plain <Row> has NO focus: on base Row -> stays InteractionFlags.None (variant Row.focusableCard does not leak!).
            Assert.Equal(InteractionFlags.None, arena.ActiveNodes[plainRowIdx].InteractionFlags);
            // Variant <Row Variant="focusableCard"> gets Focusable!
            Assert.Equal(InteractionFlags.Focusable, arena.ActiveNodes[variantRowIdx].InteractionFlags);
            // Unstyled="true" <Box> does NOT inherit Box's hover: flag!
            Assert.Equal(InteractionFlags.None, arena.ActiveNodes[unstyledBoxIdx].InteractionFlags);
            Assert.Equal(ColorToken.FromHexRgba(0x111111FFu), arena.ActiveNodes[hoverIdx].Style.Background);

            // Populate layout boxes and verify live InteractionController hit-test + hover activation!
            Span<LayoutBox> boxes = System.Runtime.InteropServices.MemoryMarshal.CreateSpan(
                ref System.Runtime.InteropServices.MemoryMarshal.GetReference(arena.ActiveLayoutBoxes),
                arena.ActiveLayoutBoxes.Length);
            boxes[0] = new LayoutBox(0f, 0f, 400f, 300f, 400f, 300f);
            boxes[hoverIdx] = new LayoutBox(0f, 0f, 100f, 40f, 100f, 40f);
            boxes[plainRowIdx] = new LayoutBox(0f, 40f, 100f, 40f, 100f, 40f);
            boxes[variantRowIdx] = new LayoutBox(0f, 80f, 100f, 40f, 100f, 40f);
            boxes[unstyledBoxIdx] = new LayoutBox(0f, 120f, 100f, 40f, 100f, 40f);

            var controller = new InteractionController();
            uint hoverKey = arena.ActiveNodes[hoverIdx].StableKey;
            Assert.True(controller.HandlePointerMove(arena, host, 50f, 20f));
            Assert.True(controller.Snapshot.IsHovered(rootId.Value, hoverKey));

            // Focus navigation hits ONLY variant-row (never plain-row or hover-box!).
            HitTestMatch firstFocus = FocusNavigator.StepFocus(arena.ActiveNodes, arena.RootNodeIndex, 0u, 0u, reverse: false);
            Assert.True(firstFocus.Found);
            Assert.Equal(arena.ActiveNodes[variantRowIdx].StableKey, firstFocus.StableKey);

            // Re-render with live controller.Snapshot -> hover-box background switches to #22AA22FF!
            InteractionSnapshot hoveredSnap = controller.Snapshot;
            host.BeginRenderFrame();
            FrameBuilder fb2 = arena.BeginFrame(400f, 300f, 1f, in hoveredSnap, host);
            host.RenderRoot(ref fb2, rootId);
            host.PruneUnvisitedChildren();
            int hoveredIdx = FindNodeByTestId(host, arena, "hover-box");
            Assert.Equal(ColorToken.FromHexRgba(0x22AA22FFu), arena.ActiveNodes[hoveredIdx].Style.Background);
        }
        finally
        {
            alc.Unload();
        }
    }

    [Fact]
    public void B9c_R1_TooltipInsideStyleScopeAndPascalCaseTargetCollisions()
    {
        // 1. <Tooltip> nested inside <StyleScope> (both direct and via <ChildContent>) marks enclosing host Hoverable!
        const string tipCss = "@scope editor { Tooltip { padding: 4px 8px; } }";
        const string tipView = """
            <Col>
                <Box TestId="tip-direct">
                    <StyleScope Name="editor">
                        <Tooltip><Text>Direct Tip</Text></Tooltip>
                    </StyleScope>
                </Box>
                <Box TestId="tip-cc">
                    <StyleScope Name="editor">
                        <ChildContent>
                            <Tooltip><Text>ChildContent Tip</Text></Tooltip>
                        </ChildContent>
                    </StyleScope>
                </Box>
            </Col>
            """;

        (CSharpCompilation tipComp, _, ImmutableArray<Diagnostic> tipGenDiags, ImmutableArray<Diagnostic> tipCompDiags) =
            CompileWithGenerators(
                "R1TipApp",
                "R1Tip",
                [],
                [
                    ("/app/Styles/Default.ravia.css", tipCss),
                    ("/app/TipView.ravia", tipView),
                ]);

        Assert.Empty(tipGenDiags);
        Assert.DoesNotContain(tipCompDiags, d => d.Severity == DiagnosticSeverity.Error);

        byte[] tipBytes = EmitAssemblyBytes(tipComp);
        var alc = new CollectibleAssemblyContext();
        try
        {
            using var ms = new MemoryStream(tipBytes);
            Assembly asm = alc.LoadFromStream(ms);
            var prov = (IStyleProvider)asm.GetType("R1Tip.RaviaStyleProviders")!.GetProperty("Default")!.GetValue(null)!;
            var view = (RaviaComponent)Activator.CreateInstance(asm.GetType("R1Tip.TipView")!)!;

            using var arena = new FrameArena();
            var host = new ComponentHost();
            host.AttachStyleProvider(prov);
            ComponentId id = host.MountRoot(view);
            InteractionSnapshot snap = default;
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(400f, 300f, 1f, in snap, host);
            host.RenderRoot(ref fb, id);
            host.PruneUnvisitedChildren();

            int directIdx = FindNodeByTestId(host, arena, "tip-direct");
            int ccIdx = FindNodeByTestId(host, arena, "tip-cc");
            Assert.True(directIdx >= 0 && ccIdx >= 0);
            Assert.True((arena.ActiveNodes[directIdx].InteractionFlags & InteractionFlags.Hoverable) != 0);
            Assert.True((arena.ActiveNodes[ccIdx].InteractionFlags & InteractionFlags.Hoverable) != 0);
        }
        finally
        {
            alc.Unload();
        }

        // 2. PascalCase collision across libraries: LibA/my-card & LibB/MyCard both map to "MyCard" -> qualify cleanly as LibAMyCard & LibBMyCard!
        (_, MetadataReference libARef, _) = BuildPrebuiltLibrary("LibA", """
            using Ravia;
            [assembly: RaviaStyleLibraryAlias("LibA")]
            namespace LibA;
            [RaviaStyleTarget("my-card")]
            public sealed class MyCardA : RaviaComponent { public override void Render(scoped ref FrameBuilder b) { } }
            """);
        (_, MetadataReference libBRef, _) = BuildPrebuiltLibrary("LibB", """
            using Ravia;
            [assembly: RaviaStyleLibraryAlias("LibB")]
            namespace LibB;
            [RaviaStyleTarget("MyCard")]
            public sealed class MyCardB : RaviaComponent { public override void Render(scoped ref FrameBuilder b) { } }
            """);

        const string pascalCss = """
            LibA/my-card { padding: 4px 4px; }
            LibB/MyCard { padding: 8px 8px; }
            """;

        (_, ImmutableArray<SyntaxTree> pascalTrees, ImmutableArray<Diagnostic> pascalGenDiags, ImmutableArray<Diagnostic> pascalCompDiags) =
            CompileWithGenerators(
                "R1PascalApp",
                "R1Pascal",
                [],
                [("/app/Styles/Default.ravia.css", pascalCss)],
                extraRefs: [libARef, libBRef]);

        Assert.Empty(pascalGenDiags);
        Assert.DoesNotContain(pascalCompDiags, d => d.Severity == DiagnosticSeverity.Error);
        string selectorsSrc = pascalTrees.Single(t => t.FilePath.EndsWith("RaviaStyleSelectors.g.cs", StringComparison.Ordinal)).ToString();
        Assert.Contains("StyleTargetId LibAMyCard =>", selectorsSrc, StringComparison.Ordinal);
        Assert.Contains("StyleTargetId LibBMyCard =>", selectorsSrc, StringComparison.Ordinal);
        Assert.DoesNotContain("StyleTargetId MyCard =>", selectorsSrc, StringComparison.Ordinal);
    }

    [Fact]
    public void R4_DisabledUtilityOnBuiltInPrimitiveTargets_EmitsRav098_AllowedOnCustomComponents()
    {
        (_, MetadataReference libRef, _) = BuildPrebuiltLibrary("Acme", """
            using Ravia;
            [assembly: RaviaStyleLibraryAlias("Acme")]
            namespace Acme;
            [RaviaStyleTarget("Switch")]
            public sealed class Switch : RaviaComponent { public override void Render(scoped ref FrameBuilder b) { } }
            """);

        // Base, @scope, variant, and @apply helper disabled: on built-in primitives -> RAV098!
        const string badBaseCss = "Button { @apply px-4 disabled:opacity-50; }";
        (_, _, ImmutableArray<Diagnostic> baseDiags, _) = CompileWithGenerators(
            "R4BaseApp", "R4Base", [], [("/app/Styles/Default.ravia.css", badBaseCss)], extraRefs: [libRef]);
        Assert.Contains(baseDiags, d => d.Id == "RAV098");

        const string badScopeCss = "@scope editor { Button { @apply disabled:opacity-50; } }";
        (_, _, ImmutableArray<Diagnostic> scopeDiags, _) = CompileWithGenerators(
            "R4ScopeApp", "R4Scope", [], [("/app/Styles/Default.ravia.css", badScopeCss)], extraRefs: [libRef]);
        Assert.Contains(scopeDiags, d => d.Id == "RAV098");

        const string badVariantCss = "Button.primary { @apply md:disabled:opacity-50; }";
        (_, _, ImmutableArray<Diagnostic> variantDiags, _) = CompileWithGenerators(
            "R4VarApp", "R4Var", [], [("/app/Styles/Default.ravia.css", badVariantCss)], extraRefs: [libRef]);
        Assert.Contains(variantDiags, d => d.Id == "RAV098");

        const string badHelperCss = """
            .dim-disabled { @apply disabled:opacity-50; }
            Button { @apply dim-disabled; }
            """;
        (_, _, ImmutableArray<Diagnostic> helperDiags, _) = CompileWithGenerators(
            "R4HelperApp", "R4Helper", [], [("/app/Styles/Default.ravia.css", badHelperCss)], extraRefs: [libRef]);
        Assert.Contains(helperDiags, d => d.Id == "RAV098");

        // Custom/library component target with disabled: -> allowed cleanly (0 diagnostics).
        const string okCustomCss = """
            Acme/Switch { @apply px-2 disabled:opacity-50; }
            @scope editor { Acme/Switch.primary { @apply md:disabled:opacity-50; } }
            """;
        (_, _, ImmutableArray<Diagnostic> okDiags, ImmutableArray<Diagnostic> okCompDiags) = CompileWithGenerators(
            "R4OkApp", "R4Ok", [], [("/app/Styles/Default.ravia.css", okCustomCss)], extraRefs: [libRef]);
        Assert.Empty(okDiags);
        Assert.DoesNotContain(okCompDiags, d => d.Severity == DiagnosticSeverity.Error);
    }
}
