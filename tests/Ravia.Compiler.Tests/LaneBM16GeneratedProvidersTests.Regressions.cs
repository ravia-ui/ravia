using System.Collections.Immutable;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ravia.Compiler.Styling;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed partial class LaneBM16GeneratedProvidersTests
{
    [Fact]
    public void B9b_Regression_ManifestErrorsSuppressProviders_HandwrittenDedup_DuplicateQualified_CrossNamespace_AlphabeticalRav099()
    {
        const string validCss = """
            Button {
                @apply rounded-md;
            }
            """;

        // 1. T3: manifest error (abstract target / forbidden ravia alias) suppresses RaviaStyleProviders.g.cs even when Styles/Default.ravia.css is valid!
        (_, ImmutableArray<SyntaxTree> t3Trees, ImmutableArray<Diagnostic> t3Diags, _) = CompileWithGenerators(
            "ErrManifestApp",
            "ErrManifestApp",
            ["""
                using Ravia;
                [assembly: RaviaStyleLibraryAlias("ravia")]
                namespace ErrManifestApp;
                [RaviaStyleTarget("BaseCard")]
                public abstract class BaseCard : RaviaComponent { }
                """],
            [("/app/Styles/Default.ravia.css", validCss)]);
        Assert.Contains(t3Diags, d => d.Id == "RAV094" && d.GetMessage().Contains("reserved", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(t3Diags, d => d.Id == "RAV094" && d.GetMessage().Contains("BaseCard", StringComparison.Ordinal));
        Assert.DoesNotContain(t3Trees, t => t.FilePath.EndsWith("RaviaStyleProviders.g.cs", StringComparison.Ordinal));
        Assert.DoesNotContain(t3Trees, t => t.FilePath.EndsWith("RaviaStyleManifest.g.cs", StringComparison.Ordinal));

        // 2. Handwritten manifest dedup (matching parts -> no duplicate in RaviaStyleManifest.g.cs) & mismatch (-> RAV095).
        (_, ImmutableArray<SyntaxTree> hwMatchTrees, ImmutableArray<Diagnostic> hwMatchDiags, ImmutableArray<Diagnostic> hwMatchCompDiags) = CompileWithGenerators(
            "HwMatchLib",
            "HwMatchLib",
            ["""
                using Ravia;
                [assembly: RaviaStyleLibraryAlias("Hw")]
                [assembly: RaviaStyleManifest("Hw/Gauge", "fill|track")]
                namespace HwMatchLib;
                [RaviaStyleTarget("Gauge")]
                [RaviaStylePart("track")]
                [RaviaStylePart("fill")]
                public sealed class Gauge : RaviaComponent { public override void Render(scoped ref FrameBuilder b) { } }

                [RaviaStyleTarget("Chip")]
                public sealed class Chip : RaviaComponent { public override void Render(scoped ref FrameBuilder b) { } }
                """],
            []);
        Assert.Empty(hwMatchDiags);
        Assert.DoesNotContain(hwMatchCompDiags, d => d.Severity == DiagnosticSeverity.Error);
        string hwManifest = hwMatchTrees.Single(t => t.FilePath.EndsWith("RaviaStyleManifest.g.cs", StringComparison.Ordinal)).ToString();
        Assert.DoesNotContain("Hw/Gauge", hwManifest, StringComparison.Ordinal);
        Assert.Contains("Hw/Chip", hwManifest, StringComparison.Ordinal);

        // Verify RecordDeclarationSyntax with [RaviaStyleTarget] is discovered and diagnosed as non-RaviaComponent (RAV094).
        (_, _, ImmutableArray<Diagnostic> recordDiags, _) = CompileWithGenerators(
            "RecTargetLib",
            "RecTargetLib",
            ["""
                using Ravia;
                namespace RecTargetLib;
                [RaviaStyleTarget("RecChip")]
                public sealed record class RecChip;
                """],
            []);
        Assert.Contains(recordDiags, d => d.Id == "RAV094" && d.GetMessage().Contains("RecChip", StringComparison.Ordinal));

        (_, ImmutableArray<SyntaxTree> hwMismatchTrees, ImmutableArray<Diagnostic> hwMismatchDiags, _) = CompileWithGenerators(
            "HwMismatchLib",
            "HwMismatchLib",
            ["""
                using Ravia;
                [assembly: RaviaStyleLibraryAlias("Hw")]
                [assembly: RaviaStyleManifest("Hw/Gauge", "fill")]
                namespace HwMismatchLib;
                [RaviaStyleTarget("Gauge")]
                [RaviaStylePart("track")]
                public sealed class Gauge : RaviaComponent { public override void Render(scoped ref FrameBuilder b) { } }
                """],
            [("/app/Styles/Default.ravia.css", validCss)]);
        Assert.Contains(hwMismatchDiags, d => d.Id == "RAV095" && d.GetMessage().Contains("Hw/Gauge", StringComparison.Ordinal));
        Assert.DoesNotContain(hwMismatchTrees, t => t.FilePath.EndsWith("RaviaStyleProviders.g.cs", StringComparison.Ordinal));

        // 3. Handwritten manifest validation: reserved "ravia" alias -> RAV094; invalid part -> RAV095.
        (_, _, ImmutableArray<Diagnostic> badHwDiags, _) = CompileWithGenerators(
            "BadHwLib",
            "BadHwLib",
            ["""
                using Ravia;
                [assembly: RaviaStyleManifest("ravia/CustomBox")]
                [assembly: RaviaStyleManifest("Ok/Card", "bad part!")]
                """],
            []);
        Assert.Contains(badHwDiags, d => d.Id == "RAV094" && d.GetMessage().Contains("reserved", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(badHwDiags, d => d.Id == "RAV095" && d.GetMessage().Contains("bad part!", StringComparison.Ordinal));

        // 4. Cross-namespace duplicate [RaviaStyleTarget("Card")] -> RAV094 (Foo.Card vs Bar.Card).
        (_, _, ImmutableArray<Diagnostic> crossNsDiags, _) = CompileWithGenerators(
            "CrossNsLib",
            "CrossNsLib",
            ["""
                using Ravia;
                namespace Foo { [RaviaStyleTarget("Card")] public sealed class Card : RaviaComponent { public override void Render(scoped ref FrameBuilder b) { } } }
                namespace Bar { [RaviaStyleTarget("Card")] public sealed class Card : RaviaComponent { public override void Render(scoped ref FrameBuilder b) { } } }
                """],
            []);
        Assert.Contains(crossNsDiags, d => d.Id == "RAV094" && d.GetMessage().Contains("duplicate", StringComparison.OrdinalIgnoreCase));

        // 5. Two referenced libraries exporting the SAME qualified "Shared/Badge" -> RAV094 + 0 providers.
        (CSharpCompilation lib1, _, ImmutableArray<Diagnostic> lib1Diags, _) = CompileWithGenerators(
            "SharedLibA",
            "SharedLibA",
            ["""
                using Ravia;
                [assembly: RaviaStyleLibraryAlias("Shared")]
                namespace SharedLibA;
                [RaviaStyleTarget("Badge")]
                public sealed class BadgeA : RaviaComponent { public override void Render(scoped ref FrameBuilder b) { } }
                """],
            []);
        Assert.Empty(lib1Diags);
        (CSharpCompilation lib2, _, ImmutableArray<Diagnostic> lib2Diags, _) = CompileWithGenerators(
            "SharedLibB",
            "SharedLibB",
            ["""
                using Ravia;
                [assembly: RaviaStyleLibraryAlias("Shared")]
                namespace SharedLibB;
                [RaviaStyleTarget("Badge")]
                public sealed class BadgeB : RaviaComponent { public override void Render(scoped ref FrameBuilder b) { } }
                """],
            []);
        Assert.Empty(lib2Diags);
        MetadataReference ref1 = MetadataReference.CreateFromImage(EmitAssemblyBytes(lib1));
        MetadataReference ref2 = MetadataReference.CreateFromImage(EmitAssemblyBytes(lib2));

        (_, ImmutableArray<SyntaxTree> dupQualTrees, ImmutableArray<Diagnostic> dupQualDiags, _) = CompileWithGenerators(
            "DupQualApp",
            "DupQualApp",
            [],
            [("/app/Styles/Default.ravia.css", "Shared/Badge { @apply p-2; }")],
            extraRefs: [ref1, ref2]);
        Assert.Contains(dupQualDiags, d => d.Id == "RAV094" && d.GetMessage().Contains("Shared/Badge", StringComparison.Ordinal));
        Assert.DoesNotContain(dupQualTrees, t => t.FilePath.EndsWith("RaviaStyleProviders.g.cs", StringComparison.Ordinal));

        // 6. Alphabetical RAV099: local target "Acme/Alpha" (< "Zeta/Beta") collides with referenced "Zeta/Beta".
        (CSharpCompilation zetaLib, _, ImmutableArray<Diagnostic> zetaDiags, _) = CompileWithGenerators(
            "ZetaLib",
            "ZetaLib",
            ["""
                using Ravia;
                [assembly: RaviaStyleLibraryAlias("Zeta")]
                namespace ZetaLib;
                [RaviaStyleTarget("Beta")]
                public sealed class Beta : RaviaComponent { public override void Render(scoped ref FrameBuilder b) { } }
                """],
            []);
        Assert.Empty(zetaDiags);
        MetadataReference zetaRef = MetadataReference.CreateFromImage(EmitAssemblyBytes(zetaLib));

        StyleHashFunc collidingHash = static (prefix, value, asciiLowercase) =>
            string.Equals(prefix, "target:", StringComparison.Ordinal) &&
            (string.Equals(value, "Acme/Alpha", StringComparison.Ordinal) ||
             string.Equals(value, "Zeta/Beta", StringComparison.Ordinal))
                ? 0x1111_2222_3333_4444UL
                : StyleIdentityHash.Compute(prefix, value, asciiLowercase);

        (_, ImmutableArray<SyntaxTree> alphaCollTrees, ImmutableArray<Diagnostic> alphaCollDiags, _) = CompileWithGenerators(
            "AlphaCollApp",
            "AlphaCollApp",
            ["""
                using Ravia;
                [assembly: RaviaStyleLibraryAlias("Acme")]
                namespace AlphaCollApp;
                [RaviaStyleTarget("Alpha")]
                public sealed class Alpha : RaviaComponent { public override void Render(scoped ref FrameBuilder b) { } }
                """],
            [("/app/Styles/Default.ravia.css", validCss)],
            extraRefs: [zetaRef],
            hashFunc: collidingHash);
        Assert.Contains(alphaCollDiags, d => d.Id == "RAV099" && d.GetMessage().Contains("Acme/Alpha", StringComparison.Ordinal));
        Assert.DoesNotContain(alphaCollTrees, t => t.FilePath.EndsWith("RaviaStyleProviders.g.cs", StringComparison.Ordinal));
    }

    [Fact]
    public void B9b_Regression_GeneratedIdentifierCollisions_AllIds_PublicClasses_Transforms_AndShadowFallback()
    {
        // Reserved system/token/class names: Spacing.ravia.css, glass.ravia.css + create-glass.ravia.css,
        // equals.ravia.css, --spacing-spacing, --spacing-equals, .equals, private .glass helper,
        // plus transform (translate-x-2 scale-105) and shadow-md fallback color preservation.
        const string rootTheme = """
            @theme {
                --spacing-spacing: 8px;
                --spacing-equals: 12px;
            }
            """;
        const string defaultCss = """
            .equals {
                @apply p-2 translate-x-2 scale-105 shadow-md;
            }
            """;
        const string spacingCss = """
            .equals {
                @apply p-3;
            }
            """;
        const string glassCss = """
            .glass {
                @apply backdrop-glass-md;
            }
            .equals {
                @apply glass;
            }
            """;
        const string createGlassCss = """
            .equals {
                @apply p-4;
            }
            """;
        const string equalsCss = """
            .equals {
                @apply p-1;
            }
            """;

        const string allIdsProbe = """
            namespace CollisionSafeApp;
            public static class AllIdsProbe
            {
                public static int ReadAllIdsLength() => DesignSystems.AllIds.Length;
                public static bool ContainsGlass()
                {
                    var span = DesignSystems.AllIds;
                    for (int i = 0; i < span.Length; i++)
                    {
                        if (span[i] == DesignSystems.Glass) return true;
                    }
                    return false;
                }
            }
            """;

        (CSharpCompilation comp, ImmutableArray<SyntaxTree> trees, ImmutableArray<Diagnostic> genDiags, ImmutableArray<Diagnostic> compDiags) =
            CompileWithGenerators(
                "CollisionSafeApp",
                "CollisionSafeApp",
                [allIdsProbe],
                [
                    ("/app/ravia.theme.css", rootTheme),
                    ("/app/Styles/Default.ravia.css", defaultCss),
                    ("/app/Styles/Spacing.ravia.css", spacingCss),
                    ("/app/Styles/glass.ravia.css", glassCss),
                    ("/app/Styles/create-glass.ravia.css", createGlassCss),
                    ("/app/Styles/equals.ravia.css", equalsCss),
                ]);

        Assert.Empty(genDiags);
        Assert.DoesNotContain(compDiags, d => d.Severity == DiagnosticSeverity.Error);

        string providersSrc = trees.Single(t => t.FilePath.EndsWith("RaviaStyleProviders.g.cs", StringComparison.Ordinal)).ToString();
        Assert.Contains("public static global::System.ReadOnlySpan<global::Ravia.DesignSystemId> AllIds", providersSrc, StringComparison.Ordinal);
        Assert.Contains("public static partial class RaviaStyleClasses", providersSrc, StringComparison.Ordinal);
        Assert.Contains("Equals2", providersSrc, StringComparison.Ordinal);
        Assert.DoesNotContain("StyleClassId Glass =>", providersSrc, StringComparison.Ordinal);

        // Execute and verify AllIds, Glass vs CreateGlass2, RaviaStyleClasses.Equals2, transforms, and WithShadowColorFallback.
        byte[] bytes = EmitAssemblyBytes(comp);
        var alc = new CollectibleAssemblyContext();
        try
        {
            using var ms = new MemoryStream(bytes);
            Assembly asm = alc.LoadFromStream(ms);

            Type dsType = asm.GetType("CollisionSafeApp.DesignSystems")!;
            Type provType = asm.GetType("CollisionSafeApp.RaviaStyleProviders")!;
            Type clsType = asm.GetType("CollisionSafeApp.RaviaStyleClasses")!;

            // DesignSystems.AllIds works directly at runtime (cached ReadOnlySpan + ResetCache rebuild).
            var createAllIds = (DesignSystemId[])dsType.GetMethod("CreateAllIds")!.Invoke(null, null)!;
            Assert.Equal(5, createAllIds.Length);
            Type probeType = asm.GetType("CollisionSafeApp.AllIdsProbe")!;
            Assert.Equal(5, (int)probeType.GetMethod("ReadAllIdsLength")!.Invoke(null, null)!);
            Assert.True((bool)probeType.GetMethod("ContainsGlass")!.Invoke(null, null)!);
            provType.GetMethod("ResetCache")!.Invoke(null, null);
            Assert.Equal(5, (int)probeType.GetMethod("ReadAllIdsLength")!.Invoke(null, null)!);
            Assert.NotNull(provType.GetProperty("Glass"));
            Assert.NotNull(provType.GetProperty("CreateGlass2"));
            Assert.NotNull(provType.GetProperty("Spacing2"));
            Assert.NotNull(provType.GetProperty("Equals2"));

            // RaviaStyleClasses exposes .equals (disambiguated as Equals2) and omits private .glass!
            var equalsClassId = (StyleClassId)clsType.GetProperty("Equals2")!.GetValue(null)!;
            Assert.Equal(StyleClassId.FromName("equals"), equalsClassId);
            Assert.Null(clsType.GetProperty("Glass"));

            // Default .equals patch preserves transforms (translate-x-2 = 8px, scale-105 = 1.05f) and ShadowColorFallback!
            var defProv = (ImmutableStyleProvider)provType.GetProperty("Default")!.GetValue(null)!;
            ColorToken explicitRed = ColorToken.FromRgba(0xFF, 0x00, 0x00, 0xFF);
            StyleOverride patch = new StyleOverride(Style.Default with { ShadowColor = explicitRed }, StyleOverrideMask.ShadowColor);
            StyleImpact impact = StyleImpact.None;
            Assert.True(defProv.TryApplyPublicClass(equalsClassId, StyleConditionBucket.Base, StyleBreakpointBucket.None, ref patch, ref impact));
            Assert.True(patch.HasVisualEffect);
            VisualEffect fx = VisualEffect.Identity;
            patch.ApplyVisualEffectTo(ref fx);
            Assert.Equal(8f, fx.TranslateX);
            Assert.Equal(1.05f, fx.ScaleX);
            // Because shadow-md carries ShadowColorFallback=true, explicit base red shadow color is preserved!
            Assert.Equal(explicitRed, patch.Values.ShadowColor);
        }
        finally
        {
            alc.Unload();
        }
    }

    [Fact]
    public void B9b_Regression_PublicClassLowering_Cursor_TextCascade_Inheritance_Direction_Focus_HoverResponsive_Loop_AndPureDataGenerics()
    {
        const string defaultCss = """
            .surface {
                @apply p-2 hover:p-4 md:p-6 focus:ring-2;
            }
            .card-resp {
                @apply p-2 md:p-6;
            }
            .elevated {
                @apply p-1;
            }
            .badge-text {
                text-color: #00FF00FF;
                font-size: 20px;
            }
            .card-scope {
                text-color: #112233FF;
                font-size: 18px;
            }
            .row-layout {
                flex-direction: row;
            }
            """;

        const string helpersSource = """
            using Ravia;
            namespace RegApp;

            public sealed class GenericStyleCard<T> : RaviaComponent
            {
                [Parameter] public T? Item { get; set; }
                [Parameter] public StyleOverride Style { get; set; }
                public override void Render(scoped ref FrameBuilder b)
                {
                    Ravia.Style s = b.BuildStyle(Ravia.Style.Default, Style);
                    uint idx = b.Box(in s, b.OwnerId.Value, 1u);
                    b.ApplyStyleChannels(idx, Style);
                }
            }

            public sealed class GenericPubCard<T> : RaviaComponent
            {
                [Parameter] public T? Item { get; set; }
                [Parameter] public StyleClassId PublicClass { get; set; }
                public override void Render(scoped ref FrameBuilder b)
                {
                    ComponentStyleContext ctx = b.GetComponentStyle();
                    StyleOverride ov = ctx.ResolveRoot(StyleOverride.None, StyleOverride.None, PublicClass);
                    Ravia.Style s = b.BuildStyle(Ravia.Style.Default, in ov);
                    uint idx = b.Box(in s, b.OwnerId.Value, 1u);
                    b.ApplyStyleChannels(idx, in ov);
                }
            }

            public sealed class StyleOnlyRespCard : RaviaComponent
            {
                [Parameter] public StyleOverride Style { get; set; }
                public override void Render(scoped ref FrameBuilder b)
                {
                    Ravia.Style s = b.BuildStyle(Ravia.Style.Default, Style);
                    uint idx = b.Box(in s, b.OwnerId.Value, 1u);
                    b.ApplyStyleChannels(idx, Style);
                }
            }
            """;

        const string viewSource = """
            <Col>
                <Col Class="text-danger text-xs">
                    <Text Class="badge-text">Hi</Text>
                </Col>
                <Col Class="card-scope italic">
                    <Text>Inherited</Text>
                </Col>
                <Box Class="surface cursor-pointer" />
                <Text Class="surface italic underline" Style="@_clearItalic">NotItalic</Text>
                <Col Class="text-left">
                    <Text Class="surface">PhysLeft</Text>
                </Col>
                <Col Class="row-layout">
                    <Box />
                </Col>
                <Button Class="surface" @key="@("btn1")">Click</Button>
                <StyleOnlyRespCard Class="card-resp md:p-8" Style="@_overrideWidth" />
                <GenericStyleCard Item="@_num" Class="card-resp" />
                <GenericPubCard Item="@_num" Class="surface" />
                <Box Class="@(NextCond() ? "surface rounded-xl" : "elevated p-3")" />
                <RichText Class="@(NextRichCond() ? "surface italic underline" : "elevated")" Style="@_clearItalic"><Span>RT</Span></RichText>
                @foreach (int row in _rows)
                {
                    <Box @key="@row" Class="@(row == 0 ? "surface elevated" : "elevated")" />
                }
            </Col>
            @code {
                public int CondEvalCount;
                public int RichCondEvalCount;
                private int _num = 42;
                private int[] _rows = [0, 1];
                private Ravia.StyleOverride _clearItalic = Ravia.StyleOverride.Empty.WithItalic(false);
                private Ravia.StyleOverride _overrideWidth = Ravia.StyleOverride.Empty.WithWidth(Ravia.Dimension.Px(333f));
                private bool NextCond() { CondEvalCount++; return true; }
                private bool NextRichCond() { RichCondEvalCount++; return true; }
            }
            """;

        (CSharpCompilation comp, ImmutableArray<SyntaxTree> trees, ImmutableArray<Diagnostic> genDiags, ImmutableArray<Diagnostic> compDiags) =
            CompileWithGenerators(
                "RegApp",
                "RegApp",
                [helpersSource],
                [
                    ("/app/Styles/Default.ravia.css", defaultCss),
                    ("/app/RegView.ravia", viewSource),
                ]);

        Assert.Empty(genDiags);
        Assert.DoesNotContain(compDiags, d => d.Severity == DiagnosticSeverity.Error);

        string viewSrc = trees.Single(t => t.FilePath.EndsWith("RegView.ravia.g.cs", StringComparison.Ordinal)).ToString();
        // Zero stackalloc in generated render loops!
        Assert.DoesNotContain("stackalloc", viewSrc, StringComparison.Ordinal);
        // Public-class & target focus: checks active provider, target/scopes/variant, & breakpoint at runtime via __HasActiveStyleFocus (R3/B9c).
        Assert.Contains("__HasActiveStyleFocus", viewSrc, StringComparison.Ordinal);
        Assert.Contains("applyDefaultFocusRing: !__pcHasFocus", viewSrc, StringComparison.Ordinal);

        byte[] bytes = EmitAssemblyBytes(comp);
        var alc = new CollectibleAssemblyContext();
        try
        {
            using var ms = new MemoryStream(bytes);
            Assembly asm = alc.LoadFromStream(ms);

            var defProv = (ImmutableStyleProvider)asm.GetType("RegApp.RaviaStyleProviders")!.GetProperty("Default")!.GetValue(null)!;
            Type viewType = asm.GetType("RegApp.RegView")!;
            var view = (RaviaComponent)Activator.CreateInstance(viewType)!;

            using var arena = new FrameArena();
            var host = new ComponentHost();
            ComponentId rootId = host.MountRoot(view);
            host.AttachStyleProvider(defProv);

            // Render at viewport width 900px (>= md 768px) with no hover.
            InteractionSnapshot snap = default;
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(900f, 600f, 1f, in snap, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();

            // Conditional Class predicates on both <Box> and <RichText> evaluated ONCE (not twice)!
            Assert.Equal(1, (int)viewType.GetField("CondEvalCount")!.GetValue(view)!);
            Assert.Equal(1, (int)viewType.GetField("RichCondEvalCount")!.GetValue(view)!);

            // Locate key nodes by walking ActiveNodes in emitted order:
            // Verify badge-text beat ancestor static text-red-500 text-xs (green #00FF00FF, 20px).
            bool foundBadgeGreen = false;
            bool foundInheritedCardText = false;
            bool foundCursorPointer = false;
            bool foundNotItalic = false;
            bool foundPhysLeft = false;
            bool foundRowLayout = false;
            bool foundRespCard = false;
            bool foundGenericStyleCard = false;
            bool foundGenericPubCard = false;

            for (uint idx = 0; idx < (uint)arena.ActiveNodes.Length; idx++)
            {
                ref readonly ElementNode n = ref arena.ActiveNodes[(int)idx];
                if (n.Kind == ElementKind.Text && n.Style.FontSize == 20f && n.Style.TextColor == ColorToken.FromRgba(0x00, 0xFF, 0x00, 0xFF))
                {
                    foundBadgeGreen = true;
                }

                if (n.Kind == ElementKind.Text && n.Style.TextColor == ColorToken.FromRgba(0x11, 0x22, 0x33, 0xFF) && n.Style.FontSize == 18f)
                {
                    if (arena.TryGetNodeExt(idx, out NodeExt ext) && ext.IsItalic)
                    {
                        foundInheritedCardText = true;
                    }
                }

                if (n.Kind == ElementKind.Container && n.Style.Padding == Edges.All(24f))
                {
                    if (arena.TryGetNodeExt(idx, out NodeExt ext) && ext.CursorStyle == CursorStyle.Pointer)
                    {
                        foundCursorPointer = true;
                    }
                }

                if (n.Kind == ElementKind.Text && n.Style.Padding == Edges.All(24f))
                {
                    // NotItalic has local italic+underline AND StyleOverride.WithItalic(false) overriding local italic!
                    if (arena.TryGetNodeExt(idx, out NodeExt ext) && ext.IsUnderline && !ext.IsItalic)
                    {
                        foundNotItalic = true;
                    }

                    // PhysLeft inherited text-left physical alignment from parent Col!
                    if (arena.TryGetNodeLayoutExt(idx, out NodeLayoutExt layout) && (layout.Flags & NodeLayoutFlags.TextAlignPhysical) != 0)
                    {
                        foundPhysLeft = true;
                    }
                }

                if (n.Kind == ElementKind.Container && n.Style.Direction == FlexDirection.Row && n.ChildCount == 1)
                {
                    foundRowLayout = true;
                }

                // StyleOnlyRespCard: md:p-8 (32px) beat .surface's md:p-6 (24px) AND Style.Width=333px survived!
                if (n.Kind == ElementKind.Container && n.Style.Width == Dimension.Px(333f) && n.Style.Padding == Edges.All(32f))
                {
                    foundRespCard = true;
                }

                // GenericStyleCard received resolved .surface md:p-6 (24px) via Style;
                // GenericPubCard received StyleClassId.FromName("surface") via PublicClass (resolving Base p-2 = 8px)!
                if (n.Kind == ElementKind.Container && n.ComponentId != rootId.Value && n.Style.Padding == Edges.All(24f))
                {
                    foundGenericStyleCard = true;
                }

                if (n.Kind == ElementKind.Container && n.ComponentId != rootId.Value && n.Style.Padding == Edges.All(8f))
                {
                    foundGenericPubCard = true;
                }
            }

            Assert.True(foundBadgeGreen, "Expected .badge-text typography to override ancestor static text defaults.");
            Assert.True(foundInheritedCardText, "Expected child <Text> to inherit container public-class TextColor and Italic.");
            Assert.True(foundCursorPointer, "Expected local cursor-pointer on public-class <Box> to attach CursorStyle.Pointer.");
            Assert.True(foundNotItalic, "Expected Style=@_clearItalic to beat local italic on <Text Class='surface italic'>.");
            Assert.True(foundPhysLeft, "Expected <Text Class='surface'> inside text-left Col to inherit TextAlignPhysical.");
            Assert.True(foundRowLayout, "Expected <Col Class='row-layout'> to honor flex-direction: row from public class.");
            Assert.True(foundRespCard, "Expected StyleOnlyRespCard local md:p-8 and Style.Width=333 to beat .surface md:p-6.");
            Assert.True(foundGenericStyleCard, "Expected pure-data GenericStyleCard<T> to receive resolved .surface md:p-6 (24px).");
            Assert.True(foundGenericPubCard, "Expected pure-data GenericPubCard<T> to receive PublicClass=surface (base p-2 = 8px).");

            // Hover + narrow viewport (< md) check on <Box Class="surface cursor-pointer" /> (node key for that box).
            uint cursorBoxKey = 0u;
            for (uint idx = 0; idx < (uint)arena.ActiveNodes.Length; idx++)
            {
                if (arena.TryGetNodeExt(idx, out NodeExt ext) && ext.CursorStyle == CursorStyle.Pointer)
                {
                    cursorBoxKey = arena.ActiveNodes[(int)idx].StableKey;
                    break;
                }
            }

            Assert.NotEqual(0u, cursorBoxKey);
            var hoveredSnap = new InteractionSnapshot(
                hoveredComponentId: rootId.Value,
                hoveredStableKey: cursorBoxKey);
            host.BeginRenderFrame();
            FrameBuilder fbHover = arena.BeginFrame(500f, 600f, 1f, in hoveredSnap, host);
            host.RenderRoot(ref fbHover, rootId);
            host.PruneUnvisitedChildren();

            bool foundHoveredPadding = false;
            for (uint idx = 0; idx < (uint)arena.ActiveNodes.Length; idx++)
            {
                if (arena.ActiveNodes[(int)idx].StableKey == cursorBoxKey &&
                    arena.ActiveNodes[(int)idx].ComponentId == rootId.Value)
                {
                    // Narrow (< md) + Hovered -> .surface hover:p-4 (16px)!
                    foundHoveredPadding = arena.ActiveNodes[(int)idx].Style.Padding == Edges.All(16f);
                    break;
                }
            }

            Assert.True(foundHoveredPadding, "Expected hovered public-class <Box Class='surface'> at narrow width to apply hover:p-4 (16px).");
        }
        finally
        {
            alc.Unload();
        }
    }

    [Fact]
    public void B9b_Regression_RaviaRazorStylesheetPublicClassesIncrementalCache()
    {
        CSharpParseOptions parseOpts = CreateParseOptions();
        CSharpCompilation comp = CreateStrictCompilation("RazorCacheApp", ["public sealed class Dummy { public int X => 1; }"]);
        ISourceGenerator[] gens =
        [
            new RaviaRazorGenerator().AsSourceGenerator(),
            new RaviaStylesheetGenerator().AsSourceGenerator(),
        ];

        AdditionalText[] files =
        [
            new InMemoryAdditionalText("/app/Styles/Default.ravia.css", ".surface { @apply p-2; }"),
            new InMemoryAdditionalText("/app/View.ravia", "<Box Class=\"surface\" />"),
        ];

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: gens,
            additionalTexts: files,
            parseOptions: parseOpts,
            optionsProvider: new ProjectOptionsProvider("RazorCacheApp", "/app"),
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

        driver = driver.RunGenerators(comp);

        // Unrelated C# edit must keep RaviaRazor.StylesheetPublicClasses Cached/Unchanged!
        SyntaxTree updatedTree = CSharpSyntaxTree.ParseText("public sealed class Dummy { public int X => 2; }", parseOpts, path: "/app/Src0.cs");
        CSharpCompilation comp2 = comp.ReplaceSyntaxTree(comp.SyntaxTrees[0], updatedTree);
        driver = driver.RunGenerators(comp2);

        GeneratorRunResult razorRun = driver.GetRunResult().Results.Single(r => r.Generator.GetGeneratorType() == typeof(RaviaRazorGenerator));
        Assert.True(razorRun.TrackedSteps.TryGetValue("RaviaRazor.StylesheetPublicClasses", out ImmutableArray<IncrementalGeneratorRunStep> steps));
        Assert.All(steps.SelectMany(s => s.Outputs), o =>
            Assert.True(o.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
                $"Expected RaviaRazor.StylesheetPublicClasses Cached/Unchanged, got {o.Reason}"));
    }

    [Fact]
    public void B9b_ReviewR3_RuntimeFocusRingCheckRespectsActiveProviderAndBreakpoint()
    {
        const string defaultCss = ".surface { border-width: 1px; } .mdfocus { border-width: 1px; }";
        const string glassCss = """
            .surface { @apply focus:bg-accent; }
            .mdfocus { @apply md:focus:bg-accent; }
            """;
        const string viewSrc = """
            <Col>
                <Button Class="surface" @key="@("btn-surface")">Surface</Button>
                <Button Class="mdfocus" @key="@("btn-mdfocus")">MdFocus</Button>
                <Button @key="@("btn-plain")">Plain</Button>
            </Col>
            """;

        (CSharpCompilation comp, _, ImmutableArray<Diagnostic> genDiags, ImmutableArray<Diagnostic> compDiags) =
            CompileWithGenerators(
                "FocusRingApp",
                "FocusRingApp",
                [],
                [
                    ("/app/Styles/Default.ravia.css", defaultCss),
                    ("/app/Styles/Glass.ravia.css", glassCss),
                    ("/app/FocusView.ravia", viewSrc),
                ]);

        Assert.Empty(genDiags);
        Assert.DoesNotContain(compDiags, d => d.Severity == DiagnosticSeverity.Error);

        byte[] bytes = EmitAssemblyBytes(comp);
        var alc = new CollectibleAssemblyContext();
        try
        {
            using var ms = new MemoryStream(bytes);
            Assembly asm = alc.LoadFromStream(ms);
            Type provs = asm.GetType("FocusRingApp.RaviaStyleProviders")!;
            var defProv = (ImmutableStyleProvider)provs.GetProperty("Default")!.GetValue(null)!;
            var glassProv = (ImmutableStyleProvider)provs.GetProperty("Glass")!.GetValue(null)!;
            var view = (RaviaComponent)Activator.CreateInstance(asm.GetType("FocusRingApp.FocusView")!)!;

            using var arena = new FrameArena();
            var host = new ComponentHost();
            ComponentId rootId = host.MountRoot(view);

            // Capture button keys on an idle frame.
            InteractionSnapshot idle = default;
            host.BeginRenderFrame();
            FrameBuilder fb0 = arena.BeginFrame(500f, 400f, 1f, in idle, host);
            host.RenderRoot(ref fb0, rootId);
            host.PruneUnvisitedChildren();
            uint surfaceKey = arena.ActiveNodes[1].StableKey;
            uint mdFocusKey = arena.ActiveNodes[3].StableKey;
            uint plainKey = arena.ActiveNodes[5].StableKey;

            bool HasDefaultFocusRing(IStyleProvider? prov, float width, uint focusedKey, int nodeIdx)
            {
                host.AttachStyleProvider(prov);
                var snap = new InteractionSnapshot(
                    focusedComponentId: rootId.Value,
                    focusedStableKey: focusedKey,
                    isKeyboardFocus: true);
                host.BeginRenderFrame();
                FrameBuilder fb = arena.BeginFrame(width, 400f, 1f, in snap, host);
                host.RenderRoot(ref fb, rootId);
                host.PruneUnvisitedChildren();
                return arena.ActiveNodes[nodeIdx].Style.ShadowColor == ColorToken.FromTheme(ThemeColorId.FocusRing) &&
                       arena.ActiveNodes[nodeIdx].Style.ShadowSpread == 2f;
            }

            // Plain button shows focus ring.
            Assert.True(HasDefaultFocusRing(defProv, 500f, plainKey, 5));
            // Under Default (no focus rule on .surface), keyboard-focused button MUST show default focus ring!
            Assert.True(HasDefaultFocusRing(defProv, 500f, surfaceKey, 1));
            // Under null provider, keyboard-focused button MUST show default focus ring!
            Assert.True(HasDefaultFocusRing(null, 500f, surfaceKey, 1));
            // Under Glass (.surface has unprefixed focus:bg-accent), default focus ring IS suppressed.
            Assert.False(HasDefaultFocusRing(glassProv, 500f, surfaceKey, 1));
            // Under Glass (.mdfocus has md:focus:bg-accent): at 500px (< md), focus ring MUST show; at 900px (>= md), suppressed!
            Assert.True(HasDefaultFocusRing(glassProv, 500f, mdFocusKey, 3));
            Assert.False(HasDefaultFocusRing(glassProv, 900f, mdFocusKey, 3));
        }
        finally
        {
            alc.Unload();
        }
    }

    [Fact]
    public void B9b_ReviewR4_R5_R6_DynamicStyleSplitGradientsAndResponsiveHoverPrecedenceMatchNonPublicClassPath()
    {
        const string defaultCss = ".surface { border-width: 1px; }";
        const string viewSrc = """
            <Col>
                <Button Class="surface bg-accent hover:bg-danger" Style="@_ov" @key="@("r4-ov-pub")">A</Button>
                <Button Class="bg-accent hover:bg-danger" Style="@_ov" @key="@("r4-ov-plain")">B</Button>
                <Button Class="surface bg-accent hover:bg-danger" Style="@_fullStyle" @key="@("r4-st-pub")">C</Button>
                <Button Class="bg-accent hover:bg-danger" Style="@_fullStyle" @key="@("r4-st-plain")">D</Button>
                <Button Class="surface bg-gradient-to-r from-danger to-accent hover:to-success" @key="@("r5-hov-pub")">E</Button>
                <Button Class="bg-gradient-to-r from-danger to-accent hover:to-success" @key="@("r5-hov-plain")">F</Button>
                <Box Class="surface bg-gradient-to-r @(_cond ? "from-danger" : "from-accent") to-success" @key="@("r5-cond-pub")" />
                <Box Class="bg-gradient-to-r @(_cond ? "from-danger" : "from-accent") to-success" @key="@("r5-cond-plain")" />
                <Button Class="surface bg-accent md:bg-success hover:bg-danger" @key="@("r6-pub")">G</Button>
                <Button Class="bg-accent md:bg-success hover:bg-danger" @key="@("r6-plain")">H</Button>
            </Col>
            @code {
                public bool _cond = true;
                private readonly Ravia.StyleOverride _ov = Ravia.StyleOverride.Empty.WithBackground(Ravia.ColorToken.FromTheme(Ravia.ThemeColorId.StatusSuccess));
                private readonly Ravia.Style _fullStyle = Ravia.Style.Default with { Background = Ravia.ColorToken.FromTheme(Ravia.ThemeColorId.StatusSuccess) };
            }
            """;

        (CSharpCompilation comp, _, ImmutableArray<Diagnostic> genDiags, ImmutableArray<Diagnostic> compDiags) =
            CompileWithGenerators(
                "ParityApp",
                "ParityApp",
                [],
                [
                    ("/app/Styles/Default.ravia.css", defaultCss),
                    ("/app/ParityView.ravia", viewSrc),
                ]);

        Assert.Empty(genDiags);
        Assert.DoesNotContain(compDiags, d => d.Severity == DiagnosticSeverity.Error);

        byte[] bytes = EmitAssemblyBytes(comp);
        var alc = new CollectibleAssemblyContext();
        try
        {
            using var ms = new MemoryStream(bytes);
            Assembly asm = alc.LoadFromStream(ms);
            var defProv = (ImmutableStyleProvider)asm.GetType("ParityApp.RaviaStyleProviders")!.GetProperty("Default")!.GetValue(null)!;
            var view = (RaviaComponent)Activator.CreateInstance(asm.GetType("ParityApp.ParityView")!)!;

            using var arena = new FrameArena();
            var host = new ComponentHost();
            ComponentId rootId = host.MountRoot(view);
            host.AttachStyleProvider(defProv);

            // Render idle at 900px (>= md) to inspect keys & non-hovered values.
            InteractionSnapshot idle = default;
            host.BeginRenderFrame();
            FrameBuilder fbIdle = arena.BeginFrame(900f, 600f, 1f, in idle, host);
            host.RenderRoot(ref fbIdle, rootId);
            host.PruneUnvisitedChildren();

            // Locate nodes by order: 0=Col; buttons occupy 2 nodes (container + text):
            // 1=r4-ov-pub, 3=r4-ov-plain, 5=r4-st-pub, 7=r4-st-plain, 9=r5-hov-pub, 11=r5-hov-plain,
            // 13=r5-cond-pub (Box), 14=r5-cond-plain (Box), 15=r6-pub, 17=r6-plain.
            ColorToken success = ColorToken.FromTheme(ThemeColorId.StatusSuccess);
            ColorToken danger = ColorToken.FromTheme(ThemeColorId.Danger);
            ColorToken accent = ColorToken.FromTheme(ThemeColorId.Accent);

            // Idle: dynamic Style="@_ov" and Style="@_fullStyle" apply Success on both public and plain!
            Assert.Equal(success, arena.ActiveNodes[1].Style.Background);
            Assert.Equal(arena.ActiveNodes[3].Style.Background, arena.ActiveNodes[1].Style.Background);
            Assert.Equal(success, arena.ActiveNodes[5].Style.Background);
            Assert.Equal(arena.ActiveNodes[7].Style.Background, arena.ActiveNodes[5].Style.Background);

            // R5 conditional split gradient matches plain path!
            Assert.True(arena.TryGetGradient(13u, out GradientSpec condPubGrad));
            Assert.True(arena.TryGetGradient(14u, out GradientSpec condPlainGrad));
            Assert.Equal(condPlainGrad, condPubGrad);
            Assert.Equal(danger, condPubGrad.Stop0);
            Assert.Equal(success, condPubGrad.Stop1);

            // R5 idle base gradient: danger -> accent
            Assert.True(arena.TryGetGradient(9u, out GradientSpec hovIdlePubGrad));
            Assert.True(arena.TryGetGradient(11u, out GradientSpec hovIdlePlainGrad));
            Assert.Equal(hovIdlePlainGrad, hovIdlePubGrad);
            Assert.Equal(accent, hovIdlePubGrad.Stop1);

            uint r4OvPubKey = arena.ActiveNodes[1].StableKey;
            uint r4OvPlainKey = arena.ActiveNodes[3].StableKey;
            uint r4StPubKey = arena.ActiveNodes[5].StableKey;
            uint r4StPlainKey = arena.ActiveNodes[7].StableKey;
            uint r5HovPubKey = arena.ActiveNodes[9].StableKey;
            uint r5HovPlainKey = arena.ActiveNodes[11].StableKey;
            uint r6PubKey = arena.ActiveNodes[15].StableKey;
            uint r6PlainKey = arena.ActiveNodes[17].StableKey;

            void RenderHover(uint key)
            {
                var snap = new InteractionSnapshot(hoveredComponentId: rootId.Value, hoveredStableKey: key);
                host.BeginRenderFrame();
                FrameBuilder fb = arena.BeginFrame(900f, 600f, 1f, in snap, host);
                host.RenderRoot(ref fb, rootId);
                host.PruneUnvisitedChildren();
            }

            // R4: Hovered StyleOverride -> Danger (matches plain!)
            RenderHover(r4OvPubKey);
            ColorToken r4OvPubBg = arena.ActiveNodes[1].Style.Background;
            RenderHover(r4OvPlainKey);
            Assert.Equal(danger, r4OvPubBg);
            Assert.Equal(arena.ActiveNodes[3].Style.Background, r4OvPubBg);

            // R4: Hovered Ravia.Style -> Danger (matches plain!)
            RenderHover(r4StPubKey);
            ColorToken r4StPubBg = arena.ActiveNodes[5].Style.Background;
            RenderHover(r4StPlainKey);
            Assert.Equal(danger, r4StPubBg);
            Assert.Equal(arena.ActiveNodes[7].Style.Background, r4StPubBg);

            // R5: Hovered hover:to-success changes end stop from accent -> success (matches plain!)
            RenderHover(r5HovPubKey);
            Assert.True(arena.TryGetGradient(9u, out GradientSpec r5HovPubGrad));
            RenderHover(r5HovPlainKey);
            Assert.True(arena.TryGetGradient(11u, out GradientSpec r5HovPlainGrad));
            Assert.Equal(r5HovPlainGrad, r5HovPubGrad);
            Assert.Equal(danger, r5HovPubGrad.Stop0);
            Assert.Equal(success, r5HovPubGrad.Stop1);

            // R6: Hovered at 900px (>= md): hover:bg-danger beats md:bg-success with AND without .surface!
            RenderHover(r6PubKey);
            ColorToken r6PubBg = arena.ActiveNodes[15].Style.Background;
            RenderHover(r6PlainKey);
            Assert.Equal(danger, r6PubBg);
            Assert.Equal(arena.ActiveNodes[17].Style.Background, r6PubBg);
        }
        finally
        {
            alc.Unload();
        }
    }

    [Fact]
    public void B9b_ReviewR7_ContainerCursorDoesNotLeakIntoChildTextWithoutStylesheets()
    {
        const string viewSrc = """
            <Row Class="text-center md:text-left cursor-grab">
                <Button OnClick="@Go"><Text>Go</Text></Button>
            </Row>
            @code { private void Go() { } }
            """;

        // Zero stylesheets in project!
        (CSharpCompilation comp, _, ImmutableArray<Diagnostic> genDiags, ImmutableArray<Diagnostic> compDiags) =
            CompileWithGenerators("CursorNoLeakApp", "CursorNoLeakApp", [], [("/app/CursorView.ravia", viewSrc)]);

        Assert.Empty(genDiags);
        Assert.DoesNotContain(compDiags, d => d.Severity == DiagnosticSeverity.Error);

        byte[] bytes = EmitAssemblyBytes(comp);
        var alc = new CollectibleAssemblyContext();
        try
        {
            using var ms = new MemoryStream(bytes);
            Assembly asm = alc.LoadFromStream(ms);
            var view = (RaviaComponent)Activator.CreateInstance(asm.GetType("CursorNoLeakApp.CursorView")!)!;

            using var arena = new FrameArena();
            var host = new ComponentHost();
            ComponentId rootId = host.MountRoot(view);
            InteractionSnapshot snap = default;
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(900f, 400f, 1f, in snap, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();

            // Node 0 = Row (cursor-grab), Node 1 = Button (interactive -> Pointer), Node 2 = Text ("Go" -> must be Auto, NOT Grab!).
            Assert.True(arena.TryGetNodeExt(0u, out NodeExt rowExt));
            Assert.Equal(CursorStyle.Grab, rowExt.CursorStyle);
            bool textHasExt = arena.TryGetNodeExt(2u, out NodeExt textExt);
            Assert.Equal(CursorStyle.Auto, textHasExt ? textExt.CursorStyle : CursorStyle.Auto);
        }
        finally
        {
            alc.Unload();
        }
    }

    [Fact]
    public void B9b_ReviewR8_DiagnosesUnapplicablePublicClassStatesOnStyleOnlyComponentsAndPrimitives()
    {
        const string css = ".surface { @apply p-2 hover:bg-accent disabled:opacity-50; } .hoveronly { @apply p-2 hover:bg-accent; }";
        const string compSrc = """
            using Ravia;
            namespace R8App;
            public sealed class StyleOnlyCard : RaviaComponent
            {
                [Parameter] public StyleOverride Style { get; set; }
                public override void Render(scoped ref FrameBuilder b)
                {
                    Ravia.Style s = b.BuildStyle(Ravia.Style.Default, Style);
                    _ = b.Box(in s, b.OwnerId.Value, 1u);
                }
            }
            """;

        // 1. StyleOnlyCard with .hoveronly -> RAV025 (hover: cannot apply through StyleOverride-only target).
        (_, _, ImmutableArray<Diagnostic> cardDiags, _) = CompileWithGenerators(
            "R8CardApp",
            "R8CardApp",
            [compSrc],
            [
                ("/app/Styles/Default.ravia.css", css),
                ("/app/CardView.ravia", "<StyleOnlyCard Class=\"hoveronly\" />"),
            ]);
        Assert.Contains(cardDiags, d => d.Id == "RAV025");

        // 2. Primitive <Button Class="surface"> with disabled: in .surface -> RAV098 (primitive never sets Disabled flag).
        (_, _, ImmutableArray<Diagnostic> btnDiags, _) = CompileWithGenerators(
            "R8BtnApp",
            "R8BtnApp",
            [],
            [
                ("/app/Styles/Default.ravia.css", css),
                ("/app/BtnView.ravia", "<Button Class=\"surface\">Go</Button>"),
            ]);
        Assert.Contains(btnDiags, d => d.Id == "RAV098");
    }
}
