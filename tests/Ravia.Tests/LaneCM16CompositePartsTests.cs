using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using Acme.Controls;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Ravia.Controls;
using Ravia.Gpu;
using Ravia.Samples.M16.LaneC;
using Ravia.Samples.M16.Shared;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Lane C Wave 9D (<c>C9c</c> — <c>M16e.2</c> Composite Parts) blocking Must-Fail verification suite
/// (<c>C9c-MF1</c>–<c>C9c-MF8</c>) covering <c>T3</c> manifest parity + Roslyn <c>RAV095</c> rejection,
/// <c>F4</c>-ready scoped <see cref="Slider"/> parts + reduced-effects fallback, <see cref="NumericField"/>
/// per-part states/IME/safety, <see cref="DataGrid"/> once-per-frame resolution/selection/virtualization,
/// <see cref="TreeView{TItem}"/> LTR/RTL depth indentation &amp; pre-resolved idle parts, public-API
/// <see cref="CustomKnob"/> + <see cref="Meter"/> nested scopes/resets/private-child refactor isolation,
/// upgraded <see cref="LaneCShowcasePage"/> <c>VisualLinter</c>, and <c>0 B</c> steady-state GC.
/// </summary>
public sealed class LaneCM16CompositePartsTests
{
    private const uint SliderTrackKey = 0x534C_4452u;
    private const uint NumericRootKey = 0x4E55_4D52u;
    private const uint NumericInputKey = 0x4E55_4D49u;
    private const uint NumericDecBtnKey = 0x4E55_4D44u;
    private const uint NumericIncBtnKey = 0x4E55_4D50u;
    private const uint GridRootKey = 0x4447_5254u;
    private const uint GridHeaderRowKey = 0x4447_4852u;
    private const uint GridColHeaderBarKey = 0x4447_4348u;
    private const uint GridRowHeaderBarKey = 0x4447_5248u;
    private const uint GridBodyScrollKey = 0x4447_5343u;
    private const uint GridCornerKey = 0x4447_434Eu;
    private const uint GridHeaderCellSalt = 0x4447_4843u;
    private const uint GridBodyRowSalt = 0x4447_4252u;
    private const uint GridBodyCellSalt = 0x4447_4243u;
    private const uint TreeScrollKey = 0x5452_5356u;
    private const uint TreeRowKeySalt = 0x5452_5257u;
    private const uint TreeToggleKeySalt = 0x5452_5447u;

    private static readonly StyleScopeId MixerScope = StyleScopeId.FromName("mixer");

    [Fact]
    public async Task C9c_MF1_ManifestPartParityRoslynEndToEndAndUnknownPartRejection_T3_F4()
    {
        // 1. Exhaustive audit of auto-emitted [assembly: RaviaStyleManifest] across all 55 concrete Ravia.Controls types.
        Assembly controlsAsm = typeof(Slider).Assembly;
        Dictionary<string, string?> manifests = controlsAsm
            .GetCustomAttributes<RaviaStyleManifestAttribute>()
            .ToDictionary(static a => a.TargetKey, static a => a.Parts, StringComparer.Ordinal);

        Assert.Equal(55, manifests.Count);

        var expectedCompositeParts = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Ravia.Controls/Slider"] = "fill|thumb|track",
            ["Ravia.Controls/NumericField"] = "decrement|increment|input",
            ["Ravia.Controls/DataGrid"] = "cell|header|row",
            ["Ravia.Controls/TreeView"] = "label|row|toggle",
        };

        Type[] reflectedControls = controlsAsm
            .GetTypes()
            .Where(static t => t.IsPublic && !t.IsAbstract && typeof(RaviaComponent).IsAssignableFrom(t))
            .OrderBy(static t => t.Name, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(55, reflectedControls.Length);

        foreach (Type t in reflectedControls)
        {
            string clrName = StripGenericArity(t.Name);
            string targetKey = "Ravia.Controls/" + clrName;
            Assert.True(manifests.TryGetValue(targetKey, out string? manifestParts), $"Missing manifest for '{targetKey}'.");

            string[] attrParts = t.GetCustomAttributes<RaviaStylePartAttribute>(inherit: false)
                .Select(static a => a.PartName)
                .OrderBy(static p => p, StringComparer.Ordinal)
                .ToArray();

            Assert.True(ControlStyleInventory.TryGetByTarget(StyleTargetId.ForQualified(targetKey), out ControlStyleDescriptor invDesc));
            string[] invParts = string.IsNullOrEmpty(invDesc.PlannedParts)
                ? []
                : invDesc.PlannedParts.Split('|').OrderBy(static p => p, StringComparer.Ordinal).ToArray();

            if (expectedCompositeParts.TryGetValue(targetKey, out string? expectedSorted))
            {
                Assert.Equal(expectedSorted, manifestParts);
                Assert.Equal(expectedSorted, string.Join('|', attrParts));
                Assert.Equal(expectedSorted, string.Join('|', invParts));
            }
            else
            {
                Assert.True(string.IsNullOrEmpty(manifestParts), $"Unexpected manifest parts '{manifestParts}' on '{targetKey}'.");
                Assert.Empty(attrParts);
                Assert.Empty(invParts);
            }
        }

        // Verify Ravia.Samples.M16 auto-emitted manifest for LaneC/Knob.
        RaviaStyleManifestAttribute? knobManifest = typeof(CustomKnob).Assembly
            .GetCustomAttributes<RaviaStyleManifestAttribute>()
            .FirstOrDefault(static a => string.Equals(a.TargetKey, "LaneC/Knob", StringComparison.Ordinal));
        Assert.NotNull(knobManifest);
        Assert.Equal("dial|indicator", knobManifest.Parts);

        // 2. Compile independent non-friend third-party library Studio/Knob via Roslyn, then compile a downstream app
        //    with Styles/{Default,Glass,Compact}.ravia.css targeting ALL 12 Ravia.Controls parts, Acme/Meter, and Studio/Knob,
        //    and execute the compiled @scope editor Slider provider live!
        string compilerDllPath = FindCompilerAssemblyPath();
        var compilerAlc = new AssemblyLoadContext("C9cCompilerLoader", isCollectible: true);
        AssemblyLoadContext? appAlc = null;
        try
        {
            Assembly compilerAsm = compilerAlc.LoadFromAssemblyPath(compilerDllPath);
            IIncrementalGenerator stylesheetGen = CreateGenerator(compilerAsm, "Ravia.Compiler.Styling.RaviaStylesheetGenerator");
            IIncrementalGenerator razorGen = CreateGenerator(compilerAsm, "Ravia.Compiler.RaviaRazorGenerator");
            var parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
            List<MetadataReference> baseRefs = CollectDownstreamReferences();

            // 2a. Compile non-friend third-party StudioKnobLib assembly.
            const string studioKnobSource = """
                using Ravia;
                [assembly: RaviaStyleLibraryAlias("Studio")]
                namespace Studio.Controls;
                [RaviaStyleTarget("Knob")]
                [RaviaStylePart("dial")]
                [RaviaStylePart("indicator")]
                public sealed class Knob : RaviaComponent
                {
                    public override StyleTargetId StyleTarget => StyleTargetId.ForQualified("Studio/Knob");
                    public override void Render(scoped ref FrameBuilder b) { }
                }
                """;
            CSharpCompilation studioComp = CSharpCompilation.Create(
                assemblyName: "StudioKnobLib",
                syntaxTrees: [CSharpSyntaxTree.ParseText(studioKnobSource, parseOpts, path: "/studio/Knob.cs")],
                references: baseRefs,
                options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
            GeneratorDriver studioDriver = CSharpGeneratorDriver.Create(
                generators: [stylesheetGen.AsSourceGenerator()],
                parseOptions: parseOpts,
                optionsProvider: new DownstreamOptionsProvider("StudioKnobLib", "/studio"));
            studioDriver.RunGeneratorsAndUpdateCompilation(studioComp, out Compilation studioOut, out ImmutableArray<Diagnostic> studioDiags);
            Assert.DoesNotContain(studioDiags, d => d.Severity == DiagnosticSeverity.Error);

            using var studioPe = new MemoryStream();
            var studioEmit = studioOut.Emit(studioPe);
            Assert.True(studioEmit.Success, string.Join(Environment.NewLine, studioEmit.Diagnostics));
            byte[] studioBytes = studioPe.ToArray();
            MetadataReference studioRef = MetadataReference.CreateFromImage(studioBytes);

            List<MetadataReference> downstreamRefs = [.. baseRefs, studioRef];

            // 2b. Valid downstream Styles/{Default,Glass,Compact}.ravia.css covering all 12 Ravia.Controls parts + Acme/Meter + Studio/Knob.
            const string defaultCss = """
                Ravia.Controls/Slider {
                    @part track { height: 6px; border-radius: 999px; }
                    @part fill  { background: var(--color-accent); }
                    @part thumb { width: 22px; height: 22px; border-radius: 999px; }
                }
                @scope editor {
                    Ravia.Controls/Slider {
                        @part track { height: 4px; }
                        @part fill  { background: var(--color-accent-hover); }
                        @part thumb { width: 18px; height: 18px; background: var(--color-accent); }
                    }
                }
                Ravia.Controls/NumericField {
                    @part input     { font-size: 15px; }
                    @part decrement { border-radius: 6px; }
                    @part increment { border-radius: 6px; }
                }
                Ravia.Controls/DataGrid {
                    @part header { border-color: var(--color-border-strong); }
                    @part row    { background: var(--color-surface); }
                    @part cell   { padding: 0px 8px; }
                }
                Ravia.Controls/TreeView {
                    @part row    { padding: 6px 10px; }
                    @part toggle { border-radius: 6px; }
                    @part label  { font-size: 14px; }
                }
                Acme/Meter { @part fill { background: var(--color-accent); } }
                Studio/Knob {
                    @part dial      { border-radius: 999px; }
                    @part indicator { background: var(--color-accent); }
                }
                """;
            const string glassCss = """
                Ravia.Controls/Slider {
                    @part track { height: 6px; }
                    @part fill  { background: var(--color-accent); }
                    @part thumb { @apply backdrop-glass-md shadow-inner rounded-full; width: 22px; height: 22px; }
                }
                @scope editor {
                    Ravia.Controls/Slider {
                        @part track { height: 4px; }
                        @part fill  { background: var(--color-accent); }
                        @part thumb { @apply backdrop-glass-md shadow-inner rounded-full; width: 18px; height: 18px; background: var(--color-accent); }
                    }
                }
                """;
            const string compactCss = """
                Ravia.Controls/Slider {
                    @part track { height: 3px; }
                    @part thumb { width: 16px; height: 16px; }
                }
                @scope editor {
                    Ravia.Controls/Slider {
                        @part track { height: 2px; }
                        @part thumb { width: 14px; height: 14px; }
                    }
                }
                """;

            CSharpCompilation appComp = CSharpCompilation.Create(
                assemblyName: "C9cDownstreamApp",
                syntaxTrees: [CSharpSyntaxTree.ParseText("namespace C9cDownstreamApp;", parseOpts, path: "/c9c/Empty.cs")],
                references: downstreamRefs,
                options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
            ImmutableArray<AdditionalText> validTexts =
            [
                new InMemoryAdditionalText("/c9c/Styles/Default.ravia.css", defaultCss),
                new InMemoryAdditionalText("/c9c/Styles/Glass.ravia.css", glassCss),
                new InMemoryAdditionalText("/c9c/Styles/Compact.ravia.css", compactCss),
            ];
            GeneratorDriver appDriver = CSharpGeneratorDriver.Create(
                generators: [stylesheetGen.AsSourceGenerator(), razorGen.AsSourceGenerator()],
                additionalTexts: validTexts,
                parseOptions: parseOpts,
                optionsProvider: new DownstreamOptionsProvider("C9cDownstreamApp", "/c9c"));
            appDriver.RunGeneratorsAndUpdateCompilation(appComp, out Compilation appOut, out ImmutableArray<Diagnostic> appDiags);
            Assert.DoesNotContain(appDiags, d => d.Severity == DiagnosticSeverity.Error);

            using var appPe = new MemoryStream();
            var appEmit = appOut.Emit(appPe);
            Assert.True(appEmit.Success, string.Join(Environment.NewLine, appEmit.Diagnostics));

            appPe.Position = 0;
            appAlc = new AssemblyLoadContext("C9cDownstreamAppAlc", isCollectible: true);
            Assembly appAsm = appAlc.LoadFromStream(appPe);
            Type providersType = appAsm.GetType("C9cDownstreamApp.RaviaStyleProviders", throwOnError: true)!;
            var compiledDefault = (IStyleProvider)providersType.GetProperty("Default")!.GetValue(null)!;
            var compiledGlass = (IStyleProvider)providersType.GetProperty("Glass")!.GetValue(null)!;
            var compiledCompact = (IStyleProvider)providersType.GetProperty("Compact")!.GetValue(null)!;

            // Execute compiled @scope editor Slider provider LIVE on a mounted Slider!
            using var arena = new FrameArena();
            var host = new ComponentHost();
            host.AttachStyleProvider(compiledDefault);
            var scene = new ScopedSliderScene();
            ComponentId rootId = host.MountRoot(scene);
            InteractionSnapshot snap = default;

            RenderHostFrame(arena, host, rootId, 500f, 200f, in snap, InputModality.Pointer);
            ReadSliderPartNodes(arena, scene.UnscopedSliderId.Value, out _, out int uTrack, out int uFill, out int uThumb);
            ReadSliderPartNodes(arena, scene.ScopedSliderId.Value, out _, out int sTrack, out int sFill, out int sThumb);

            Assert.Equal(Dimension.Px(6f), arena.ActiveNodes[uTrack].Style.Height);
            Assert.Equal(Dimension.Px(22f), arena.ActiveNodes[uThumb].Style.Width);
            Assert.Equal(Dimension.Px(4f), arena.ActiveNodes[sTrack].Style.Height);
            Assert.Equal(ColorToken.FromTheme(ThemeColorId.AccentHover), arena.ActiveNodes[sFill].Style.Background);
            Assert.Equal(Dimension.Px(18f), arena.ActiveNodes[sThumb].Style.Width);
            Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), arena.ActiveNodes[sThumb].Style.Background);

            // Switch live to compiled Glass and Compact providers!
            host.AttachStyleProvider(compiledGlass);
            RenderHostFrame(arena, host, rootId, 500f, 200f, in snap, InputModality.Pointer);
            ReadSliderPartNodes(arena, scene.ScopedSliderId.Value, out _, out _, out _, out int glassThumb);
            Assert.True(arena.TryGetNodeEffect((uint)glassThumb, out NodeEffectExt glassThumbEff));
            Assert.True(HasBackdropFxKind(arena, in glassThumbEff, GpuFxKind.LiquidGlass));
            Assert.True(glassThumbEff.BackdropFallbackColor.IsVisible);

            // F4 end-to-end proof: execute the Roslyn-compiled Glass scoped Slider provider directly in RaviaTestHost
            // under SoftwareOnly + capability-disabled + PrefersReducedTransparency fallback!
            using (RaviaTestHost<GlassScopedSliderFallbackScene> compiledFxHost = RaviaTestHost.Create(
                new GlassScopedSliderFallbackScene(),
                new RaviaTestHostOptions
                {
                    LogicalWidth = 440f,
                    LogicalHeight = 160f,
                    DpiScale = 1f,
                    RendererMode = RaviaRendererMode.SoftwareOnly,
                    InitialRenderCapabilities = RenderCapabilities.AllGpu,
                }))
            {
                compiledFxHost.ComponentHost.AttachStyleProvider(compiledGlass);
                compiledFxHost.PumpAndSettle();

                ComponentId liveSlId = FindMountedChildId<Slider>(compiledFxHost.Arena, compiledFxHost.ComponentHost);
                ReadSliderPartNodes(compiledFxHost.Arena, liveSlId.Value, out _, out int liveTrack, out _, out int liveThumb);
                Assert.Equal(Dimension.Px(4f), compiledFxHost.Arena.ActiveNodes[liveTrack].Style.Height);
                Assert.Equal(Dimension.Px(18f), compiledFxHost.Arena.ActiveNodes[liveThumb].Style.Width);

                CapabilityFallbackReport capRep = await compiledFxHost.AssertCapabilityDisabledFallbackAsync(
                    RenderCapabilities.LiquidGlass | RenderCapabilities.InnerShadow,
                    interactiveControlTarget: UiTarget.ByKey("f4-scoped-slider"));
                Assert.True(capRep.InteractiveControlHitTestable);
                Assert.Equal(0, capRep.IdleFramesSubmitted);

                ReducedTransparencyReport rtRep = await compiledFxHost.AssertReducedTransparencyFallbackAsync();
                Assert.Equal(0, rtRep.IdleFramesSubmitted);
            }

            host.AttachStyleProvider(compiledCompact);
            RenderHostFrame(arena, host, rootId, 500f, 200f, in snap, InputModality.Pointer);
            ReadSliderPartNodes(arena, scene.ScopedSliderId.Value, out _, out int cTrack, out _, out int cThumb);
            Assert.Equal(Dimension.Px(2f), arena.ActiveNodes[cTrack].Style.Height);
            Assert.Equal(Dimension.Px(14f), arena.ActiveNodes[cThumb].Style.Width);

            // 2c. Negative T3 check: unknown/unpublished parts MUST emit RAV095 with zero silent acceptance.
            const string badPartsCss = """
                Ravia.Controls/Slider { @part rail { height: 4px; } }
                Ravia.Controls/NumericField { @part badge { border-width: 1px; } }
                Button { @part label { font-size: 12px; } }
                Studio/Knob { @part bezel { border-width: 2px; } }
                """;
            GeneratorDriver badDriver = CSharpGeneratorDriver.Create(
                generators: [stylesheetGen.AsSourceGenerator()],
                additionalTexts: [new InMemoryAdditionalText("/c9c/Styles/Default.ravia.css", badPartsCss)],
                parseOptions: parseOpts,
                optionsProvider: new DownstreamOptionsProvider("C9cDownstreamApp", "/c9c"));
            badDriver.RunGeneratorsAndUpdateCompilation(appComp, out _, out ImmutableArray<Diagnostic> badDiags);

            Diagnostic[] rav095 = badDiags.Where(static d => d.Id == "RAV095").ToArray();
            Assert.True(rav095.Length >= 4, $"Expected >= 4 RAV095 diagnostics, got {rav095.Length}: {string.Join("; ", badDiags)}");
            Assert.Contains(rav095, static d => d.GetMessage().Contains("rail", StringComparison.Ordinal) && d.GetMessage().Contains("track", StringComparison.Ordinal));
            Assert.Contains(rav095, static d => d.GetMessage().Contains("badge", StringComparison.Ordinal) && d.GetMessage().Contains("input", StringComparison.Ordinal));
            Assert.Contains(rav095, static d => d.GetMessage().Contains("label", StringComparison.Ordinal));
            Assert.Contains(rav095, static d => d.GetMessage().Contains("bezel", StringComparison.Ordinal) && d.GetMessage().Contains("dial", StringComparison.Ordinal));
        }
        finally
        {
            appAlc?.Unload();
            compilerAlc.Unload();
        }
    }

    [Fact]
    public async Task C9c_MF2_SliderPartsScopedGpuSingleSlotAndReducedEffectsFallback_F4_T5()
    {
        StyleOverride baseTrack = StyleOverride.Empty.WithHeight(Dimension.Px(6f)).WithBackground(ColorToken.FromTheme(ThemeColorId.SurfaceElevated));
        StyleOverride editorTrack = StyleOverride.Empty.WithHeight(Dimension.Px(4f));
        StyleOverride mixerTrack = StyleOverride.Empty.WithHeight(Dimension.Px(8f));
        StyleOverride fillOpacity = StyleOverride.Empty.WithOpacity(0.8f);
        StyleOverride bigThumb = StyleOverride.Empty
            .WithWidth(Dimension.Px(28f))
            .WithHeight(Dimension.Px(28f))
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
            .WithOpacity(0.85f);
        StyleOverride hoverThumb = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.AccentHover));
        StyleOverride activeThumb = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.Danger));
        StyleOverride disabledThumb = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.TextMuted));
        StyleOverride hostileTrack = StyleOverride.Empty
            .WithWidth(Dimension.Px(50f))
            .WithPadding(Edges.All(8f))
            .WithHeight(Dimension.Px(0f));

        StyleRuleEntry[] rules =
        [
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.Slider, RaviaControlStyleTargets.SliderTrack), in baseTrack),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.Slider, RaviaControlStyleTargets.SliderTrack, M16FakeStyleProviders.EditorScope), in editorTrack),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.Slider, RaviaControlStyleTargets.SliderTrack, MixerScope), in mixerTrack),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.Slider, RaviaControlStyleTargets.SliderFill), in fillOpacity),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.Slider, RaviaControlStyleTargets.SliderThumb), in bigThumb),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.Slider, RaviaControlStyleTargets.SliderThumb, State: StyleConditionBucket.Hover), in hoverThumb),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.Slider, RaviaControlStyleTargets.SliderThumb, State: StyleConditionBucket.Active), in activeThumb),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.Slider, RaviaControlStyleTargets.SliderThumb, State: StyleConditionBucket.Disabled), in disabledThumb),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.Slider, RaviaControlStyleTargets.SliderTrack, Variant: M16FakeStyleProviders.PrimaryVariant), in hostileTrack),
        ];
        ImmutableStyleProvider provider = ImmutableStyleProvider.Create(DesignSystemId.FromName("SliderParts"), "SliderParts", rules: rules);

        // 1. Nested @scope editor -> @scope mixer, circular 28x28 thumb + drag math + 0 relayouts + single-slot VisualEffect + StyledRootNodeIndex intact.
        using (var arena = new FrameArena())
        using (var gpu = new RaviaGpuContext())
        {
            var host = new ComponentHost();
            host.AttachStyleProvider(provider);
            var scene = new NestedSliderTestScene();
            ComponentId rootId = host.MountRoot(scene);
            InteractionSnapshot snap = default;

            RenderHostFrame(arena, host, rootId, 480f, 320f, in snap, InputModality.Pointer);
            gpu.ComputeLayout(arena);
            host.SyncPostLayoutMetrics(arena);
            RenderHostFrame(arena, host, rootId, 480f, 320f, in snap, InputModality.Pointer);
            gpu.ComputeLayout(arena);

            // Nested scope: mixer (8px) beats editor (4px) beats base (6px).
            ReadSliderPartNodes(arena, scene.NestedSliderId.Value, out int nestedRoot, out int nestedTrack, out int nestedFill, out int nestedThumb);
            Assert.Equal(Dimension.Px(8f), arena.ActiveNodes[nestedTrack].Style.Height);

            // 28x28 thumb without explicit radius gets dynamic circular radius = 14f!
            Assert.Equal(Dimension.Px(28f), arena.ActiveNodes[nestedThumb].Style.Width);
            Assert.Equal(Dimension.Px(28f), arena.ActiveNodes[nestedThumb].Style.Height);
            Assert.Equal(Corners.All(14f), arena.ActiveNodes[nestedThumb].Style.BorderRadius);

            // StyledRootNodeIndex stays anchored to the outer Slider root (never overwritten by track/fill/thumb!).
            Assert.True(host.TryGetComponentStyledRootNodeIndex(scene.NestedSliderId, out uint cachedRoot));
            Assert.Equal((uint)nestedRoot, cachedRoot);

            // Single-slot VisualEffect discipline + non-identity Opacity composition on @part fill (0.8f) & @part thumb (0.85f)!
            int fillFxIdx = (int)arena.ActiveNodes[nestedFill].Style.VisualEffectIndex;
            int thumbFxIdx = (int)arena.ActiveNodes[nestedThumb].Style.VisualEffectIndex;
            Assert.True(fillFxIdx > 0);
            Assert.True(thumbFxIdx > 0);
            Assert.Equal(6, arena.ActiveVisualEffects.Length);
            Assert.Equal(0.8f, arena.ActiveVisualEffects[fillFxIdx - 1].Opacity, precision: 3);
            Assert.Equal(0.25f, arena.ActiveVisualEffects[fillFxIdx - 1].ScaleX, precision: 3);
            Assert.Equal(0.85f, arena.ActiveVisualEffects[thumbFxIdx - 1].Opacity, precision: 3);

            // Hover state on @part thumb applies hover: background cleanly!
            var hoverSlider = new InteractionSnapshot(hoveredComponentId: scene.NestedSliderId.Value, hoveredStableKey: SliderTrackKey);
            RenderHostFrame(arena, host, rootId, 480f, 320f, in hoverSlider, InputModality.Pointer);
            ReadSliderPartNodes(arena, scene.NestedSliderId.Value, out _, out _, out _, out int hoverThumbIdx);
            Assert.Equal(ColorToken.FromTheme(ThemeColorId.AccentHover), arena.ActiveNodes[hoverThumbIdx].Style.Background);

            // Hostile @part track (primary variant): Width stays Auto, Padding stays Zero, Height clamped >= 2f.
            ReadSliderPartNodes(arena, scene.HostileSliderId.Value, out _, out int hTrack, out _, out _);
            Assert.Equal(Dimension.Auto, arena.ActiveNodes[hTrack].Style.Width);
            Assert.Equal(Edges.Zero, arena.ActiveNodes[hTrack].Style.Padding);
            Assert.Equal(Dimension.Px(2f), arena.ActiveNodes[hTrack].Style.Height);

            // Unstyled="true": strips visual defaults & part rules while preserving 4pt structural track height & 2.5f focus ring.
            var focusUnstyled = new InteractionSnapshot(focusedComponentId: scene.UnstyledSliderId.Value, focusedStableKey: SliderTrackKey, isKeyboardFocus: true);
            RenderHostFrame(arena, host, rootId, 480f, 320f, in focusUnstyled, InputModality.Pointer);
            ReadSliderPartNodes(arena, scene.UnstyledSliderId.Value, out _, out int unTrack, out int unFill, out int unThumb);
            Assert.Equal(Dimension.Px(4f), arena.ActiveNodes[unTrack].Style.Height);
            Assert.Equal(ColorToken.Transparent, arena.ActiveNodes[unTrack].Style.Background);
            Assert.Equal(ColorToken.Transparent, arena.ActiveNodes[unFill].Style.Background);
            Assert.Equal(2.5f, arena.ActiveNodes[unThumb].Style.BorderWidth);
            Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), arena.ActiveNodes[unThumb].Style.BorderColor);

            // Drag with 28px thumb: reaches 100.0 cleanly, matches active: thumb rule, and freshly disabling drops active: immediately!
            int hitIdx = FindNodeIndex(arena, scene.NestedSliderId.Value, SliderTrackKey);
            LayoutBox hitBox = arena.ActiveLayoutBoxes[hitIdx];
            float midY = hitBox.Y + (hitBox.Height * 0.5f);
            var down = new UiEvent(UiEventKind.PointerDown, pointerX: hitBox.X + 14f, pointerY: midY, stableKey: SliderTrackKey);
            var move = new UiEvent(UiEventKind.PointerMove, pointerX: hitBox.X + hitBox.Width - 14f, pointerY: midY, stableKey: SliderTrackKey);
            host.DispatchEvent(scene.NestedSliderId, ElementNode.SimpleEventSlot, in down);
            host.DispatchEvent(scene.NestedSliderId, ElementNode.SimpleEventSlot, in move);
            Assert.Equal(100.0, scene.NestedValue, precision: 2);

            RenderHostFrame(arena, host, rootId, 480f, 320f, in snap, InputModality.Pointer);
            ReadSliderPartNodes(arena, scene.NestedSliderId.Value, out _, out _, out _, out int dragThumb);
            Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), arena.ActiveNodes[dragThumb].Style.Background);
            Assert.Equal(ColorToken.FromTheme(ThemeColorId.Danger), arena.ActiveNodes[dragThumb].Style.BorderColor);

            // Freshly disable while dragging: must clear _dragging BEFORE conditions & targetScale so active: orthogonal BorderColor (Danger)
            // does NOT leak, disabled: wins, AND thumb scale target drops off 1.15f!
            scene.DisableNested = true;
            scene.MarkDirty();
            RenderHostFrame(arena, host, rootId, 480f, 320f, in snap, InputModality.Pointer);
            ReadSliderPartNodes(arena, scene.NestedSliderId.Value, out _, out _, out _, out int disThumb);
            Assert.Equal(ColorToken.FromTheme(ThemeColorId.TextMuted), arena.ActiveNodes[disThumb].Style.Background);
            Assert.NotEqual(ColorToken.FromTheme(ThemeColorId.Danger), arena.ActiveNodes[disThumb].Style.BorderColor);
            VisualEffect disThumbFx = arena.ActiveVisualEffects[(int)arena.ActiveNodes[disThumb].Style.VisualEffectIndex - 1];
            Assert.NotEqual(1.15f, disThumbFx.ScaleX, precision: 3);
        }

        // 2. Software (RenderCapabilities.None) + PrefersReducedTransparency fallback on Glass scoped Slider parts (F4 readiness).
        using (RaviaTestHost<GlassScopedSliderFallbackScene> fxHost = RaviaTestHost.Create(
            new GlassScopedSliderFallbackScene(),
            new RaviaTestHostOptions
            {
                LogicalWidth = 440f,
                LogicalHeight = 160f,
                DpiScale = 1f,
                RendererMode = RaviaRendererMode.SoftwareOnly,
                InitialRenderCapabilities = RenderCapabilities.AllGpu,
            }))
        {
            fxHost.ComponentHost.AttachStyleProvider(LaneCControlStyleProviders.Glass);
            fxHost.PumpAndSettle();

            ComponentId slId = FindMountedChildId<Slider>(fxHost.Arena, fxHost.ComponentHost);
            ReadSliderPartNodes(fxHost.Arena, slId.Value, out _, out _, out _, out int thumbIdx);
            Assert.True(fxHost.Arena.TryGetNodeEffect((uint)thumbIdx, out NodeEffectExt thumbEff));
            Assert.True(HasBackdropFxKind(fxHost.Arena, in thumbEff, GpuFxKind.LiquidGlass));
            Assert.True(thumbEff.BackdropFallbackColor.IsVisible);
            Assert.False((thumbEff.Flags & NodeEffectFlags.BackdropFallbackSolid) != 0);

            CapabilityFallbackReport capReport = await fxHost.AssertCapabilityDisabledFallbackAsync(
                RenderCapabilities.LiquidGlass | RenderCapabilities.InnerShadow,
                interactiveControlTarget: UiTarget.ByKey("f4-scoped-slider"));
            Assert.True(capReport.InteractiveControlHitTestable);
            Assert.Equal(0, capReport.IdleFramesSubmitted);

            ReducedTransparencyReport rtReport = await fxHost.AssertReducedTransparencyFallbackAsync();
            Assert.Equal(0, rtReport.IdleFramesSubmitted);
        }
    }

    [Fact]
    public void C9c_MF3_NumericFieldPartsPerPartStatesImeTypographyAndSafety_T5()
    {
        StyleOverride inputPartOverride = StyleOverride.Empty
            .WithFontSize(16f)
            .WithTextColor(ColorToken.FromTheme(ThemeColorId.Accent))
            .WithBorderBottom(2f)
            .WithBackdropBlur(4f);
        StyleOverride decDisabled = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.AppBackground))
            .WithTextColor(ColorToken.FromTheme(ThemeColorId.Danger));
        StyleOverride incHover = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))
            .WithTextColor(ColorToken.FromTheme(ThemeColorId.BadgeText));
        StyleOverride hostileStepper = StyleOverride.Empty
            .WithWidth(Dimension.Px(10f))
            .WithHeight(Dimension.Px(10f))
            .WithBorderWidth(0f)
            .WithBorderBottom(2f);

        StyleRuleEntry[] rules =
        [
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.NumericField, RaviaControlStyleTargets.NumericFieldInput, Variant: M16FakeStyleProviders.PrimaryVariant), in inputPartOverride),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.NumericField, RaviaControlStyleTargets.NumericFieldDecrement, State: StyleConditionBucket.Disabled), in decDisabled),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.NumericField, RaviaControlStyleTargets.NumericFieldIncrement, State: StyleConditionBucket.Hover), in incHover),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.NumericField, RaviaControlStyleTargets.NumericFieldIncrement), in hostileStepper),
        ];
        ImmutableStyleProvider provider = ImmutableStyleProvider.Create(DesignSystemId.FromName("NfParts"), "NfParts", rules: rules);

        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.AttachStyleProvider(provider);
        var scene = new NumericPartsScene();
        ComponentId rootId = host.MountRoot(scene);

        // Initial mount frame to obtain mounted child ComponentIds.
        InteractionSnapshot emptyInit = default;
        RenderHostFrame(arena, host, rootId, 600f, 360f, in emptyInit, InputModality.Pointer);

        // 1. Hover ONLY Increment while Value == Min (0): increment gets hover Accent bg + BadgeText icon tint;
        //    decrement matches disabled: (AppBackground + Danger icon tint); input keeps root typography (17pt) when @part input omits typography!
        var hoverInc = new InteractionSnapshot(hoveredComponentId: scene.NormalId.Value, hoveredStableKey: NumericIncBtnKey);
        RenderHostFrame(arena, host, rootId, 600f, 360f, in hoverInc, InputModality.Pointer);

        int decIdx = FindNodeIndex(arena, scene.NormalId.Value, NumericDecBtnKey);
        int incIdx = FindNodeIndex(arena, scene.NormalId.Value, NumericIncBtnKey);
        int inIdx = FindNodeIndex(arena, scene.NormalId.Value, NumericInputKey);

        Assert.Equal(ColorToken.FromTheme(ThemeColorId.AppBackground), arena.ActiveNodes[decIdx].Style.Background);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Danger), arena.ActiveNodes[(int)arena.ActiveNodes[decIdx].FirstChildIndex].Style.TextColor);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), arena.ActiveNodes[incIdx].Style.Background);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.BadgeText), arena.ActiveNodes[(int)arena.ActiveNodes[incIdx].FirstChildIndex].Style.TextColor);
        Assert.Equal(17f, arena.ActiveNodes[inIdx].Style.FontSize); // Root typography preserved (s_inputVisualDefaults did NOT clobber)!
        Assert.Equal(Dimension.Px(34f), arena.ActiveNodes[incIdx].Style.Height); // Hostile 10px height rejected!

        // Disabled NumericField preserves TextMuted when @part input omits TextColor!
        int disInIdx = FindNodeIndex(arena, scene.DisabledId.Value, NumericInputKey);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.TextMuted), arena.ActiveNodes[disInIdx].Style.TextColor);

        // Primary variant: @part input overrides root typography cleanly (16pt + Accent) AND keeps focus ring + IME working!
        var focusPrimaryInput = new InteractionSnapshot(focusedComponentId: scene.PrimaryId.Value, focusedStableKey: NumericInputKey, isKeyboardFocus: true);
        RenderHostFrame(arena, host, rootId, 600f, 360f, in focusPrimaryInput, InputModality.Pointer);
        int primInIdx = FindNodeIndex(arena, scene.PrimaryId.Value, NumericInputKey);
        Assert.Equal(16f, arena.ActiveNodes[primInIdx].Style.FontSize);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), arena.ActiveNodes[primInIdx].Style.TextColor);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), arena.ActiveNodes[primInIdx].Style.ShadowColor);
        Assert.Equal(2f, arena.ActiveNodes[primInIdx].Style.ShadowSpread);
        Assert.Equal("nf-primary-input", FindTestId(host, (uint)primInIdx));
        Assert.Equal(AccessibilityRole.SpinButton, FindAccessibilityRole(host, (uint)FindNodeIndex(arena, scene.PrimaryId.Value, NumericRootKey)));

        // IME/UTF-8 edit + submit + invalid-input revert on blur.
        Assert.True(host.TextInputStates.SetTextUtf8(scene.PrimaryId, NumericInputKey, "88"u8, host));
        var inputEvt = new UiEvent(UiEventKind.Input, stableKey: NumericInputKey);
        var submitEvt = new UiEvent(UiEventKind.Submit, stableKey: NumericInputKey);
        host.DispatchEvent(scene.PrimaryId, slotId: 1, in inputEvt);
        host.DispatchEvent(scene.PrimaryId, slotId: 1, in submitEvt);
        Assert.Equal(88.0, scene.PrimaryValue, precision: 3);

        // Render frame so parent pushes updated PrimaryValue=88 into NumericField.Value before invalid edit + blur revert.
        RenderHostFrame(arena, host, rootId, 600f, 360f, in focusPrimaryInput, InputModality.Pointer);
        Assert.True(host.TextInputStates.SetTextUtf8(scene.PrimaryId, NumericInputKey, "bad"u8, host));
        var blurEvt = new UiEvent(UiEventKind.Blur, stableKey: NumericInputKey);
        host.DispatchEvent(scene.PrimaryId, slotId: 1, in inputEvt);
        host.DispatchEvent(scene.PrimaryId, slotId: 1, in blurEvt);
        Assert.Equal(88.0, scene.PrimaryValue, precision: 3);
        Assert.True(host.TextInputStates.TryGetTextUtf8(scene.PrimaryId.Value, NumericInputKey, out ReadOnlySpan<byte> revertedUtf8));
        Assert.Equal("88", System.Text.Encoding.UTF8.GetString(revertedUtf8));

        // 2. Focused stepper under hostile border-0 + border-b-2 still enforces 2f FocusRing & clears per-side borders!
        var focusInc = new InteractionSnapshot(focusedComponentId: scene.NormalId.Value, focusedStableKey: NumericIncBtnKey, isKeyboardFocus: true);
        RenderHostFrame(arena, host, rootId, 600f, 360f, in focusInc, InputModality.Pointer);
        int focusedIncIdx = FindNodeIndex(arena, scene.NormalId.Value, NumericIncBtnKey);
        Assert.Equal(2f, arena.ActiveNodes[focusedIncIdx].Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), arena.ActiveNodes[focusedIncIdx].Style.BorderColor);
        Assert.False(arena.TryGetNodeLayoutExt((uint)focusedIncIdx, out NodeLayoutExt incExt) && incExt.HasPerSideBorders);

        // 3. Touch modality enforces 44pt root MinHeight + 44pt stepper width despite hostile 10px rule, preserving locked 42pt inner fit!
        InteractionSnapshot empty = default;
        RenderHostFrame(arena, host, rootId, 600f, 360f, in empty, InputModality.Touch);
        int touchRootIdx = FindNodeIndex(arena, scene.NormalId.Value, NumericRootKey);
        int touchIncIdx = FindNodeIndex(arena, scene.NormalId.Value, NumericIncBtnKey);
        Assert.True(arena.ActiveNodes[touchRootIdx].Style.MinHeight.Value >= 44f);
        Assert.Equal(Dimension.Px(44f), arena.ActiveNodes[touchIncIdx].Style.Width);
        Assert.Equal(Dimension.Px(42f), arena.ActiveNodes[touchIncIdx].Style.Height);

        // 4. Unstyled="true" strips input padding & stepper bg while keeping readable TextPrimary ink & SpinButton semantics.
        int unInIdx = FindNodeIndex(arena, scene.UnstyledId.Value, NumericInputKey);
        int unIncIdx = FindNodeIndex(arena, scene.UnstyledId.Value, NumericIncBtnKey);
        Assert.Equal(Edges.Zero, arena.ActiveNodes[unInIdx].Style.Padding);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.TextPrimary), arena.ActiveNodes[unInIdx].Style.TextColor);
        Assert.Equal(ColorToken.Transparent, arena.ActiveNodes[unIncIdx].Style.Background);
    }

    [Fact]
    public void C9c_MF4_DataGridPartsOncePerFrameSelectionVirtualizationAndSafety_T5()
    {
        StyleOverride glassHeader = StyleOverride.Empty
            .WithBackground(ColorToken.FromHexRgba(0xFFFFFF20u))
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.Accent))
            .WithBorderWidth(1f)
            .WithPadding(Edges.Symmetric(0f, 4f))
            .WithMargin(Edges.All(9f));
        StyleOverride rowTint = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.SurfaceHover))
            .WithPadding(Edges.All(12f))
            .WithMargin(Edges.All(6f))
            .WithGap(14f);
        StyleOverride cellOverride = StyleOverride.Empty
            .WithPadding(Edges.Symmetric(0f, 6f))
            .WithMargin(Edges.All(5f))
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderStrong));
        StyleOverride focusPoison = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Danger));

        StyleRuleEntry[] rules =
        [
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.DataGrid, RaviaControlStyleTargets.DataGridHeader), in glassHeader),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.DataGrid, RaviaControlStyleTargets.DataGridRow), in rowTint),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.DataGrid, RaviaControlStyleTargets.DataGridCell), in cellOverride),
            // Must NEVER fire when GridRootKey is focused (DataGrid resolves parts strictly with StyleConditionFlags.None)!
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.DataGrid, RaviaControlStyleTargets.DataGridCell, State: StyleConditionBucket.Focus), in focusPoison),
        ];
        var innerProvider = ImmutableStyleProvider.Create(DesignSystemId.FromName("GridParts"), "GridParts", rules: rules);
        var counting = new CountingStyleProvider(innerProvider);

        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var host = new ComponentHost();
        host.AttachStyleProvider(counting);
        var scene = new DataGridPartsScene { WrapInRtl = true };
        ComponentId rootId = host.MountRoot(scene);

        // Initial mount & layout settle to obtain GridId, then focus GridRootKey and render with 60+ visible cells!
        InteractionSnapshot initSnap = default;
        RenderHostFrame(arena, host, rootId, 640f, 420f, in initSnap, InputModality.Pointer);
        gpu.ComputeLayout(arena);
        host.SyncPostLayoutMetrics(arena);

        var focusedGrid = new InteractionSnapshot(focusedComponentId: scene.GridId.Value, focusedStableKey: GridRootKey, isKeyboardFocus: true);
        counting.ResetCounts();
        RenderHostFrame(arena, host, rootId, 640f, 420f, in focusedGrid, InputModality.Pointer);
        gpu.ComputeLayout(arena);

        // 1. O(1) once-per-frame resolution: exact 1 lookup per part regardless of 60+ visible cells!
        Assert.Equal(1, counting.GetPartCalls(RaviaControlStyleTargets.DataGridHeader));
        Assert.Equal(1, counting.GetPartCalls(RaviaControlStyleTargets.DataGridRow));
        Assert.Equal(1, counting.GetPartCalls(RaviaControlStyleTargets.DataGridCell));

        // 2. Non-stacking translucent header strips (HeaderRowKey / ColHeaderBarKey / RowHeaderBarKey stripped to Transparent) + corner & header cells styled!
        Assert.Equal(ColorToken.Transparent, arena.ActiveNodes[FindNodeIndex(arena, scene.GridId.Value, GridHeaderRowKey)].Style.Background);
        Assert.Equal(ColorToken.Transparent, arena.ActiveNodes[FindNodeIndex(arena, scene.GridId.Value, GridColHeaderBarKey)].Style.Background);
        Assert.Equal(ColorToken.Transparent, arena.ActiveNodes[FindNodeIndex(arena, scene.GridId.Value, GridRowHeaderBarKey)].Style.Background);
        Assert.Equal(ColorToken.FromHexRgba(0xFFFFFF20u), arena.ActiveNodes[FindNodeIndex(arena, scene.GridId.Value, GridCornerKey)].Style.Background);

        // Highlighted column 0 header preserves AccentMuted; non-highlighted column 1 header receives @part header fill + sort right padding >= 22f!
        int col0HdrIdx = FindNodeIndex(arena, scene.GridId.Value, RaviaKeys.Combine(GridHeaderCellSalt, 1u));
        int col1HdrIdx = FindNodeIndex(arena, scene.GridId.Value, RaviaKeys.Combine(GridHeaderCellSalt, 2u));
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.AccentMuted), arena.ActiveNodes[col0HdrIdx].Style.Background);
        Assert.Equal(ColorToken.FromHexRgba(0xFFFFFF20u), arena.ActiveNodes[col1HdrIdx].Style.Background);
        Assert.True(arena.ActiveNodes[col1HdrIdx].Style.Padding.Right >= 22f, "Sorted column header must preserve SortIndicatorWidthPt right padding.");

        // LTR isolation under RTL parent preserved!
        Assert.True(arena.ActiveLayoutBoxes[col0HdrIdx].X < arena.ActiveLayoutBoxes[col1HdrIdx].X);

        // 3. @part row fill strips BodyScrollKey and default unselected cells to Transparent so row fill shows through; selected cell preserves ThemeColorId.Selection; root Focus does NOT poison cells!
        Assert.Equal(ColorToken.Transparent, arena.ActiveNodes[FindNodeIndex(arena, scene.GridId.Value, GridBodyScrollKey)].Style.Background);
        int firstRowIdx = FindNodeIndex(arena, scene.GridId.Value, RaviaKeys.Combine(GridBodyRowSalt, 1u));
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.SurfaceHover), arena.ActiveNodes[firstRowIdx].Style.Background);

        int selCellIdx = FindNodeIndex(arena, scene.GridId.Value, RaviaKeys.Combine(GridBodyCellSalt, 1u)); // (0,0) selected
        int unselCellIdx = FindNodeIndex(arena, scene.GridId.Value, RaviaKeys.Combine(GridBodyCellSalt, 2u)); // (0,1) unselected
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Selection), arena.ActiveNodes[selCellIdx].Style.Background);
        Assert.Equal(ColorToken.Transparent, arena.ActiveNodes[unselCellIdx].Style.Background);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.BorderStrong), arena.ActiveNodes[unselCellIdx].Style.BorderColor);
        Assert.NotEqual(ColorToken.FromTheme(ThemeColorId.Danger), arena.ActiveNodes[unselCellIdx].Style.Background);

        // Hostile @part row padding/margin/gap and @part cell/@part header margins are stripped so columns stay aligned with headers!
        Assert.Equal(Edges.Zero, arena.ActiveNodes[firstRowIdx].Style.Padding);
        Assert.Equal(Edges.Zero, arena.ActiveNodes[firstRowIdx].Style.Margin);
        Assert.Equal(0f, arena.ActiveNodes[firstRowIdx].Style.GapColumn);
        Assert.Equal(Edges.Zero, arena.ActiveNodes[unselCellIdx].Style.Margin);
        Assert.Equal(Edges.Zero, arena.ActiveNodes[col1HdrIdx].Style.Margin);
        Assert.Equal(arena.ActiveLayoutBoxes[col1HdrIdx].X, arena.ActiveLayoutBoxes[unselCellIdx].X, precision: 2);

        // Root 1.5f FocusRing preserved!
        ref readonly ElementNode gridRoot = ref arena.ActiveNodes[FindNodeIndex(arena, scene.GridId.Value, GridRootKey)];
        Assert.Equal(1.5f, gridRoot.Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), gridRoot.Style.BorderColor);

        // 4. BackdropBlur-only @part header & @part row strip opaque container strips so blur is never occluded,
        //    while clear-only FxPatch does NOT misclassify as a fill!
        ImmutableStyleProvider blurProvider = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("GridBlur"),
            "GridBlur",
            rules:
            [
                new(new StyleRuleLookupKey(RaviaControlStyleTargets.DataGrid, RaviaControlStyleTargets.DataGridHeader), StyleOverride.Empty.WithBackdropBlur(8f)),
                new(new StyleRuleLookupKey(RaviaControlStyleTargets.DataGrid, RaviaControlStyleTargets.DataGridRow), StyleOverride.Empty.WithBackdropBlur(8f)),
            ]);
        host.AttachStyleProvider(blurProvider);
        RenderHostFrame(arena, host, rootId, 640f, 420f, in focusedGrid, InputModality.Pointer);
        Assert.Equal(ColorToken.Transparent, arena.ActiveNodes[FindNodeIndex(arena, scene.GridId.Value, GridHeaderRowKey)].Style.Background);
        Assert.Equal(ColorToken.Transparent, arena.ActiveNodes[FindNodeIndex(arena, scene.GridId.Value, GridBodyScrollKey)].Style.Background);
        Assert.Equal(ColorToken.Transparent, arena.ActiveNodes[FindNodeIndex(arena, scene.GridId.Value, RaviaKeys.Combine(GridBodyCellSalt, 2u))].Style.Background);

        // 5. Measured row height mode keeps cellStyle.Height == Auto, and inline editing works cleanly!
        host.AttachStyleProvider(counting);
        scene.MeasuredMode = true;
        scene.MarkDirty();
        RenderHostFrame(arena, host, rootId, 640f, 420f, in focusedGrid, InputModality.Pointer);
        int measuredCellIdx = FindNodeIndex(arena, scene.GridId.Value, RaviaKeys.Combine(GridBodyCellSalt, 2u));
        Assert.Equal(Dimension.Auto, arena.ActiveNodes[measuredCellIdx].Style.Height);

        Assert.True(scene.MountedGrid!.BeginEdit(0, 1));
        Assert.True(scene.MountedGrid.IsEditing);
        Assert.True(scene.MountedGrid.CommitEdit("Edited"));
        Assert.False(scene.MountedGrid.IsEditing);
    }

    [Fact]
    public void C9c_MF5_TreeViewPartsIndentationContrastPreResolvedAndSafety_T5()
    {
        StyleOverride rowBase = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
            .WithPadding(Edges.Symmetric(6f, 10f))
            .WithBorderRadius(Corners.All(8f));
        StyleOverride toggleBase = StyleOverride.Empty
            .WithBorderRadius(Corners.All(6f))
            .WithTextColor(ColorToken.FromTheme(ThemeColorId.Accent));
        StyleOverride labelBase = StyleOverride.Empty
            .WithFontSize(15f)
            .WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary));
        StyleOverride rowHoverRule = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.BadgeBackground));

        StyleRuleEntry[] baseOnlyRules =
        [
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.TreeView, RaviaControlStyleTargets.TreeViewRow), in rowBase),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.TreeView, RaviaControlStyleTargets.TreeViewToggle), in toggleBase),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.TreeView, RaviaControlStyleTargets.TreeViewLabel), in labelBase),
        ];
        var baseOnlyInner = ImmutableStyleProvider.Create(DesignSystemId.FromName("TreeBase"), "TreeBase", rules: baseOnlyRules);
        var counting = new CountingStyleProvider(baseOnlyInner);

        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.AttachStyleProvider(counting);
        var scene = new TreePartsScene();
        ComponentId rootId = host.MountRoot(scene);

        // 1. Pre-resolved idle parts: with 8 visible rows (1 selected, 0 hovered), idle rows reuse baseRowResolved/baseToggleResolved/baseLabelResolved!
        InteractionSnapshot empty = default;
        RenderHostFrame(arena, host, rootId, 480f, 380f, in empty, InputModality.Pointer);
        counting.ResetCounts();
        RenderHostFrame(arena, host, rootId, 480f, 380f, in empty, InputModality.Pointer);

        // 1 pre-resolve + 1 selected row = 2 row calls (NOT 8!), 1 toggle call (NOT N!), 1 label call (NOT 8!).
        Assert.True(counting.GetPartCalls(RaviaControlStyleTargets.TreeViewRow) <= 2, $"Expected <= 2 row lookups, got {counting.GetPartCalls(RaviaControlStyleTargets.TreeViewRow)}.");
        Assert.Equal(1, counting.GetPartCalls(RaviaControlStyleTargets.TreeViewToggle));
        Assert.Equal(1, counting.GetPartCalls(RaviaControlStyleTargets.TreeViewLabel));

        // 2. LTR depth indentation preserved post-resolve: depth=0 has Padding.Left=10, depth=1 has 10 + 20 = 30!
        uint rootRowKey = TreeRowKeySalt ^ 1u; // depth 0 ("RootA", selected)
        uint childRowKey = TreeRowKeySalt ^ 2u; // depth 1 ("ChildA1", unselected)
        int rootRowIdx = FindNodeIndex(arena, scene.TreeId.Value, rootRowKey);
        int childRowIdx = FindNodeIndex(arena, scene.TreeId.Value, childRowKey);
        Assert.Equal(10f, arena.ActiveNodes[rootRowIdx].Style.Padding.Left);
        Assert.Equal(30f, arena.ActiveNodes[childRowIdx].Style.Padding.Left);

        // Toggle chevron inherits explicit @part toggle text-color (Accent) & label receives 15pt @part label!
        uint rootToggleKey = TreeToggleKeySalt ^ 1u;
        int rootToggleIdx = FindNodeIndex(arena, scene.TreeId.Value, rootToggleKey);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), arena.ActiveNodes[(int)arena.ActiveNodes[rootToggleIdx].FirstChildIndex].Style.TextColor);
        uint childLabelIdx = arena.ActiveNodes[(int)arena.ActiveNodes[childRowIdx].FirstChildIndex].NextSiblingIndex;
        Assert.Equal(15f, arena.ActiveNodes[(int)childLabelIdx].Style.FontSize);

        // 3. Hovering a SELECTED row under base-only @part row fill MUST preserve ThemeColorId.AccentMuted!
        var hoverSelected = new InteractionSnapshot(hoveredComponentId: scene.TreeId.Value, hoveredStableKey: rootRowKey);
        RenderHostFrame(arena, host, rootId, 480f, 380f, in hoverSelected, InputModality.Pointer);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.AccentMuted), arena.ActiveNodes[FindNodeIndex(arena, scene.TreeId.Value, rootRowKey)].Style.Background);

        // When an explicit hover: rule IS present, hovering the selected row applies the explicit hover: background!
        var withHover = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("TreeHover"),
            "TreeHover",
            rules: [.. baseOnlyRules, new StyleRuleEntry(new StyleRuleLookupKey(RaviaControlStyleTargets.TreeView, RaviaControlStyleTargets.TreeViewRow, State: StyleConditionBucket.Hover), in rowHoverRule)]);
        host.AttachStyleProvider(withHover);
        RenderHostFrame(arena, host, rootId, 480f, 380f, in hoverSelected, InputModality.Pointer);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.BadgeBackground), arena.ActiveNodes[FindNodeIndex(arena, scene.TreeId.Value, rootRowKey)].Style.Background);

        // Null provider preserves alpha.5 SurfaceHover on hovered unselected row & SurfaceElevated on hovered toggle!
        host.AttachStyleProvider(null);
        var hoverChild = new InteractionSnapshot(hoveredComponentId: scene.TreeId.Value, hoveredStableKey: childRowKey);
        RenderHostFrame(arena, host, rootId, 480f, 380f, in hoverChild, InputModality.Pointer);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.SurfaceHover), arena.ActiveNodes[FindNodeIndex(arena, scene.TreeId.Value, childRowKey)].Style.Background);
        var hoverToggle = new InteractionSnapshot(hoveredComponentId: scene.TreeId.Value, hoveredStableKey: rootToggleKey);
        RenderHostFrame(arena, host, rootId, 480f, 380f, in hoverToggle, InputModality.Pointer);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.SurfaceElevated), arena.ActiveNodes[FindNodeIndex(arena, scene.TreeId.Value, rootToggleKey)].Style.Background);

        // 4. RTL depth indentation adds IndentPx onto Padding.Right!
        host.AttachStyleProvider(baseOnlyInner);
        scene.IsRtl = true;
        scene.MarkDirty();
        RenderHostFrame(arena, host, rootId, 480f, 380f, in empty, InputModality.Pointer);
        Assert.Equal(30f, arena.ActiveNodes[FindNodeIndex(arena, scene.TreeId.Value, childRowKey)].Style.Padding.Right);
        Assert.Equal(10f, arena.ActiveNodes[FindNodeIndex(arena, scene.TreeId.Value, childRowKey)].Style.Padding.Left);

        // 5. Focus ring (1f FocusRing), Touch 44pt row & toggle minima, GapRow == 0f, and Unstyled TextPrimary legibility!
        var focusRootRow = new InteractionSnapshot(focusedComponentId: scene.TreeId.Value, focusedStableKey: rootRowKey, isKeyboardFocus: true);
        RenderHostFrame(arena, host, rootId, 480f, 380f, in focusRootRow, InputModality.Touch);
        int touchRowIdx = FindNodeIndex(arena, scene.TreeId.Value, rootRowKey);
        int touchToggleIdx = FindNodeIndex(arena, scene.TreeId.Value, rootToggleKey);
        Assert.Equal(1f, arena.ActiveNodes[touchRowIdx].Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), arena.ActiveNodes[touchRowIdx].Style.BorderColor);
        Assert.True(arena.ActiveNodes[touchRowIdx].Style.MinHeight.Value >= 44f);
        Assert.True(arena.ActiveNodes[touchToggleIdx].Style.Width.Value >= 44f);
        Assert.True(arena.ActiveNodes[touchToggleIdx].Style.Height.Value >= 44f);
        int scrollIdx = FindNodeIndex(arena, scene.TreeId.Value, TreeScrollKey);
        Assert.Equal(0f, arena.ActiveNodes[(int)arena.ActiveNodes[scrollIdx].FirstChildIndex].Style.GapRow);

        scene.UnstyledTree = true;
        scene.MarkDirty();
        RenderHostFrame(arena, host, rootId, 480f, 380f, in empty, InputModality.Pointer);
        int unSelectedRowIdx = FindNodeIndex(arena, scene.TreeId.Value, rootRowKey);
        uint unSelectedLabelIdx = arena.ActiveNodes[(int)arena.ActiveNodes[unSelectedRowIdx].FirstChildIndex].NextSiblingIndex;
        Assert.Equal(ColorToken.Transparent, arena.ActiveNodes[unSelectedRowIdx].Style.Background);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.TextPrimary), arena.ActiveNodes[(int)unSelectedLabelIdx].Style.TextColor);

        // 6. Custom ItemTemplate bypasses @part label while keeping @part row styled.
        scene.UnstyledTree = false;
        scene.UseCustomTemplate = true;
        scene.MarkDirty();
        RenderHostFrame(arena, host, rootId, 480f, 380f, in empty, InputModality.Pointer);
        int tplRowIdx = FindNodeIndex(arena, scene.TreeId.Value, childRowKey);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Surface), arena.ActiveNodes[tplRowIdx].Style.Background);
        uint tplContentIdx = arena.ActiveNodes[(int)arena.ActiveNodes[tplRowIdx].FirstChildIndex].NextSiblingIndex;
        Assert.Equal(11f, arena.ActiveNodes[(int)tplContentIdx].Style.FontSize); // Template's 11pt NOT overwritten by @part label 15pt!
    }

    [Fact]
    public void C9c_MF6_CustomKnobAcmeMeterNestedScopesResetsAndPrivateChildRefactorIsolation_T2_T5()
    {
        StyleOverride poison = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Danger))
            .WithBorderWidth(5f)
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.Danger))
            .WithBorderRadius(Corners.All(24f))
            .WithTextColor(ColorToken.FromTheme(ThemeColorId.Danger));

        StyleOverride glassRoot = StyleOverride.Empty
            .WithLiquidGlass(12f, 0.3f, 0.1f, 0.4f)
            .WithInnerShadow(new InnerShadow(0f, 1f, 6f, 0f, ColorToken.FromHexRgba(0xFFFFFF30u)))
            .WithBorderWidth(2f)
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderStrong));
        StyleOverride dialBase = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.SurfaceElevated));
        StyleOverride dialEditor = StyleOverride.Empty.WithBorderColor(ColorToken.FromTheme(ThemeColorId.Accent));
        StyleOverride dialMixer = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.BadgeBackground));
        StyleOverride indicatorMixer = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.AccentHover));
        StyleOverride meterFillBase = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent));
        StyleOverride meterFillMixer = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.AccentHover));

        StyleRuleEntry[] rules =
        [
            // Poison global rules on Button, Box, Text!
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.Button), in poison),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.Box), in poison),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.Text), in poison),
            // Legitimate rules on CustomKnob & Acme/Meter across unscoped, @scope editor, and nested @scope mixer!
            new(new StyleRuleLookupKey(CustomKnob.TargetId), in glassRoot),
            new(new StyleRuleLookupKey(CustomKnob.TargetId, CustomKnob.DialPart), in dialBase),
            new(new StyleRuleLookupKey(CustomKnob.TargetId, CustomKnob.DialPart, M16FakeStyleProviders.EditorScope), in dialEditor),
            new(new StyleRuleLookupKey(CustomKnob.TargetId, CustomKnob.DialPart, MixerScope), in dialMixer),
            new(new StyleRuleLookupKey(CustomKnob.TargetId, CustomKnob.IndicatorPart, MixerScope), in indicatorMixer),
            new(new StyleRuleLookupKey(M16FakeStyleProviders.AcmeMeterTarget, M16FakeStyleProviders.MeterFillPart), in meterFillBase),
            new(new StyleRuleLookupKey(M16FakeStyleProviders.AcmeMeterTarget, M16FakeStyleProviders.MeterFillPart, MixerScope), in meterFillMixer),
        ];
        ImmutableStyleProvider provider = ImmutableStyleProvider.Create(DesignSystemId.FromName("PoisonAndNested"), "PoisonAndNested", rules: rules);

        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.AttachStyleProvider(provider);
        var scene = new KnobAndIsolationScene();
        ComponentId rootId = host.MountRoot(scene);
        InteractionSnapshot snap = default;

        RenderHostFrame(arena, host, rootId, 800f, 520f, in snap, InputModality.Pointer);

        // 1. Positive control: poisoned Button/Box/Text provider DOES style public Button/Box/Text outside controls!
        ref readonly ElementNode posBtn = ref arena.ActiveNodes[FindNodeIndex(arena, rootId.Value, KnobAndIsolationScene.PositiveButtonKey)];
        ref readonly ElementNode posBox = ref arena.ActiveNodes[FindNodeIndex(arena, rootId.Value, KnobAndIsolationScene.PositiveBoxKey)];
        ref readonly ElementNode posTxt = ref arena.ActiveNodes[FindNodeIndex(arena, rootId.Value, KnobAndIsolationScene.PositiveTextKey)];
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Danger), posBtn.Style.Background);
        Assert.Equal(5f, posBtn.Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Danger), posBox.Style.Background);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Danger), posTxt.Style.TextColor);

        // 2. Nested @scope editor -> @scope mixer applies outer-to-inner on CustomKnob & Acme/Meter with zero leak to unscoped sibling!
        int scopedDialIdx = FindNodeIndex(arena, scene.ScopedKnobId.Value, CustomKnob.DialKey);
        int scopedIndIdx = FindNodeIndex(arena, scene.ScopedKnobId.Value, CustomKnob.IndicatorKey);
        int unscopedDialIdx = FindNodeIndex(arena, scene.UnscopedKnobId.Value, CustomKnob.DialKey);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.BadgeBackground), arena.ActiveNodes[scopedDialIdx].Style.Background);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), arena.ActiveNodes[scopedDialIdx].Style.BorderColor);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.AccentHover), arena.ActiveNodes[scopedIndIdx].Style.Background);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.SurfaceElevated), arena.ActiveNodes[unscopedDialIdx].Style.Background);

        int scopedMeterFillIdx = FindNodeIndex(arena, scene.ScopedMeterId.Value, 2u);
        int unscopedMeterFillIdx = FindNodeIndex(arena, scene.UnscopedMeterId.Value, 2u);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.AccentHover), arena.ActiveNodes[scopedMeterFillIdx].Style.Background);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), arena.ActiveNodes[unscopedMeterFillIdx].Style.Background);

        // 3. Incremental local resets on CustomKnob:
        //    (a) backdrop-glass-none + border-0 clears glass & border while preserving shadow-inner!
        int resetRootIdx = FindNodeIndex(arena, scene.ResetKnobId.Value, CustomKnob.RootKey);
        Assert.Equal(0f, arena.ActiveNodes[resetRootIdx].Style.BorderWidth);
        Assert.True(arena.TryGetNodeEffect((uint)resetRootIdx, out NodeEffectExt resetEff));
        Assert.False(HasBackdropFxKind(arena, in resetEff, GpuFxKind.LiquidGlass));
        Assert.True(resetEff.InnerShadowCount > 0);

        //    (b) adding shadow-inner-none clears inner shadow too!
        scene.ClearInnerShadowOnResetKnob = true;
        scene.MarkDirty();
        RenderHostFrame(arena, host, rootId, 800f, 520f, in snap, InputModality.Pointer);
        int fullResetIdx = FindNodeIndex(arena, scene.ResetKnobId.Value, CustomKnob.RootKey);
        Assert.False(arena.TryGetNodeEffect((uint)fullResetIdx, out NodeEffectExt fullResetEff) &&
                     fullResetEff.InnerShadowCount > 0);

        // 4. Private-child isolation BEFORE and AFTER toggling UseRefactoredPrivateChildren!
        Style rootBefore = arena.ActiveNodes[FindNodeIndex(arena, scene.ScopedKnobId.Value, CustomKnob.RootKey)].Style;
        Style dialBefore = arena.ActiveNodes[FindNodeIndex(arena, scene.ScopedKnobId.Value, CustomKnob.DialKey)].Style;
        Style indBefore = arena.ActiveNodes[FindNodeIndex(arena, scene.ScopedKnobId.Value, CustomKnob.IndicatorKey)].Style;

        AssertPrivateKnobNotPoisoned(arena, scene.ScopedKnobId.Value);
        AssertPrivateControlsNotPoisoned(arena, scene.NumericId.Value);

        scene.RefactorKnobChildren = true;
        scene.MarkDirty();
        RenderHostFrame(arena, host, rootId, 800f, 520f, in snap, InputModality.Pointer);

        Style rootAfter = arena.ActiveNodes[FindNodeIndex(arena, scene.ScopedKnobId.Value, CustomKnob.RootKey)].Style;
        Style dialAfter = arena.ActiveNodes[FindNodeIndex(arena, scene.ScopedKnobId.Value, CustomKnob.DialKey)].Style;
        Style indAfter = arena.ActiveNodes[FindNodeIndex(arena, scene.ScopedKnobId.Value, CustomKnob.IndicatorKey)].Style;
        Assert.Equal(rootBefore.Background, rootAfter.Background);
        Assert.Equal(dialBefore.Background, dialAfter.Background);
        Assert.Equal(dialBefore.BorderColor, dialAfter.BorderColor);
        Assert.Equal(indBefore.Background, indAfter.Background);
        AssertPrivateKnobNotPoisoned(arena, scene.ScopedKnobId.Value);

        // 5. Unstyled="true" on CustomKnob strips visual defaults & part rules, preserves focus ring & Touch 44x44, AND records 0 ReadsStyle deps!
        var focusUnstyledKnob = new InteractionSnapshot(focusedComponentId: scene.UnstyledKnobId.Value, focusedStableKey: CustomKnob.DialKey, isKeyboardFocus: true);
        RenderHostFrame(arena, host, rootId, 800f, 520f, in focusUnstyledKnob, InputModality.Touch);
        int unKnobRoot = FindNodeIndex(arena, scene.UnstyledKnobId.Value, CustomKnob.RootKey);
        int unKnobDial = FindNodeIndex(arena, scene.UnstyledKnobId.Value, CustomKnob.DialKey);
        int unKnobInd = FindNodeIndex(arena, scene.UnstyledKnobId.Value, CustomKnob.IndicatorKey);
        Assert.Equal(ColorToken.Transparent, arena.ActiveNodes[unKnobRoot].Style.Background);
        Assert.Equal(ColorToken.Transparent, arena.ActiveNodes[unKnobDial].Style.Background);
        Assert.Equal(ColorToken.Transparent, arena.ActiveNodes[unKnobInd].Style.Background);
        Assert.Equal(2f, arena.ActiveNodes[unKnobDial].Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), arena.ActiveNodes[unKnobDial].Style.BorderColor);
        Assert.True(arena.ActiveNodes[unKnobDial].Style.Width.Value >= 44f);
        Assert.True(arena.ActiveNodes[unKnobDial].Style.Height.Value >= 44f);
        Assert.Equal(AccessibilityRole.Slider, FindAccessibilityRole(host, (uint)unKnobDial));

        using (var soloArena = new FrameArena())
        {
            var soloHost = new ComponentHost();
            soloHost.AttachStyleProvider(LaneCControlStyleProviders.Default);
            var soloUnstyledKnob = new CustomKnob { Unstyled = true };
            ComponentId soloId = soloHost.MountRoot(soloUnstyledKnob);
            RenderHostFrame(soloArena, soloHost, soloId, 300f, 120f, in snap, InputModality.Pointer);

            soloHost.ResetStyleInvalidationStats();
            _ = soloHost.SwitchStyleProvider(LaneCControlStyleProviders.Glass);
            Assert.Equal(0L, soloHost.StyleInvalidationStats.InvalidatedSubtrees);
            Assert.True(soloHost.StyleInvalidationStats.PreservedCleanSubtrees >= 1L);

            // 6. Disabled CustomKnob composes root 0.55f dim + indicator rotation in exact 2 single-slot VisualEffects (0 orphaned).
            var disabledKnobHost = new ComponentHost();
            disabledKnobHost.AttachStyleProvider(LaneCControlStyleProviders.Glass);
            var disabledKnob = new CustomKnob { Value = 75.0, Disabled = true };
            ComponentId disKnobId = disabledKnobHost.MountRoot(disabledKnob);
            RenderHostFrame(soloArena, disabledKnobHost, disKnobId, 300f, 120f, in snap, InputModality.Pointer);
            int disRootIdx = FindNodeIndex(soloArena, disKnobId.Value, CustomKnob.RootKey);
            int disIndIdx = FindNodeIndex(soloArena, disKnobId.Value, CustomKnob.IndicatorKey);
            int disRootFx = (int)soloArena.ActiveNodes[disRootIdx].Style.VisualEffectIndex;
            int disIndFx = (int)soloArena.ActiveNodes[disIndIdx].Style.VisualEffectIndex;
            Assert.True(disRootFx > 0);
            Assert.True(disIndFx > 0);
            Assert.Equal(2, soloArena.ActiveVisualEffects.Length);
            Assert.Equal(0.55f, soloArena.ActiveVisualEffects[disRootFx - 1].Opacity, precision: 3);
            Assert.NotEqual(0f, soloArena.ActiveVisualEffects[disIndFx - 1].RotationRadians);
        }
    }

    [Fact]
    public async Task C9c_MF7_ShowcaseVisualLinterThemesTogglesTouchAndGlassPartsFallback_T5()
    {
        IStyleProvider[] providers = [LaneCControlStyleProviders.Default, LaneCControlStyleProviders.Glass, LaneCControlStyleProviders.Compact];
        ThemePalette[] palettes =
        [
            ThemePalettes.Light,
            ThemePalettes.Dark,
            CreateHighContrastDarkPalette(),
            CreateHighContrastLightPalette(),
        ];

        // 1. Standalone LaneCShowcasePage (904x470) across all 3 providers + toggles (scope, inner-0, unstyled).
        using (RaviaTestHost<LaneCShowcasePage> standaloneHost = RaviaTestHost.Create(
            new LaneCShowcasePage(),
            new RaviaTestHostOptions
            {
                LogicalWidth = 904f,
                LogicalHeight = 470f,
                DpiScale = 1f,
                InputModality = InputModality.Pointer,
            }))
        {
            foreach (IStyleProvider provider in providers)
            {
                standaloneHost.ComponentHost.AttachStyleProvider(provider);
                standaloneHost.PumpAndSettle();
                standaloneHost.AssertNoVisualIssues(VisualLintOptions.Default);
            }

            // Activate scope, inner-0, and unstyled toggles and verify 0 VisualLinter violations!
            ComponentId pageId = standaloneHost.RootId;
            standaloneHost.ComponentHost.AttachStyleProvider(LaneCControlStyleProviders.Glass);
            foreach (uint key in new[] { LaneCShowcasePage.ToggleEditorScopeKey, LaneCShowcasePage.ToggleShadowInnerNoneKey, LaneCShowcasePage.ToggleUnstyledKey })
            {
                var click = new UiEvent(UiEventKind.Click, stableKey: key);
                standaloneHost.ComponentHost.DispatchEvent(pageId, ElementNode.SimpleEventSlot, in click);
                standaloneHost.PumpAndSettle();
                standaloneHost.AssertNoVisualIssues(VisualLintOptions.Default);
            }
        }

        // 2. LaneCShowcasePage inside M16ShowcaseShell (960x620, 902 pt usable width) across Default/Glass/Compact x 4 palettes!
        var shellSafeOptions = new VisualLintOptions
        {
            Rules = VisualLintRule.All,
            IgnoreNode = static n => n.Bounds.Bottom < 96f && n.Text is "Default" or "Glass" or "Compact" or "System" or "Light" or "Dark" or "Overview" or "Lane A" or "Lane B" or "Lane C" or "Lane D" or "Lane E",
        };
        var layoutOnlyAllNodes = new VisualLintOptions
        {
            Rules = VisualLintRule.ChildOverflow | VisualLintRule.TextTruncation | VisualLintRule.InteractiveOverlap,
        };

        var shell = new M16ShowcaseShell(initialTab: 3);
        using (RaviaTestHost<M16ShowcaseShell> shellHost = RaviaTestHost.Create(
            shell,
            new RaviaTestHostOptions
            {
                LogicalWidth = 960f,
                LogicalHeight = 620f,
                DpiScale = 1f,
                InputModality = InputModality.Pointer,
            }))
        {
            shell.AttachHost(shellHost.ComponentHost);
            foreach (IStyleProvider provider in providers)
            {
                shellHost.ComponentHost.AttachStyleProvider(provider);
                for (int p = 0; p < palettes.Length; p++)
                {
                    shellHost.SetTheme(palettes[p]);
                    shellHost.SetAccessibilityPreferences(new AccessibilityPreferences(prefersHighContrast: p >= 2));
                    shellHost.PumpAndSettle();

                    VisualLintReport layoutReport = shellHost.RunVisualLint(layoutOnlyAllNodes);
                    Assert.False(layoutReport.HasViolations, $"Layout/toolbar violation on {provider.Name}/palette#{p}:\n{layoutReport.FormatSummary()}");

                    VisualLintReport fullReport = shellHost.RunVisualLint(shellSafeOptions);
                    Assert.False(fullReport.HasViolations, $"VisualLint violation on {provider.Name}/palette#{p}:\n{fullReport.FormatSummary()}");
                }
            }
        }

        // 3. Touch modality across all 4 composite controls + CustomKnob with active @part rules!
        var touchScene = new TouchPartsScene();
        using (RaviaTestHost<TouchPartsScene> touchHost = RaviaTestHost.Create(
            touchScene,
            new RaviaTestHostOptions
            {
                LogicalWidth = 520f,
                LogicalHeight = 760f,
                DpiScale = 1f,
                InputModality = InputModality.Touch,
            }))
        {
            foreach (IStyleProvider provider in providers)
            {
                touchHost.ComponentHost.AttachStyleProvider(provider);
                touchHost.PumpAndSettle();

                var touchOpts = new VisualLintOptions
                {
                    Rules = VisualLintRule.All,
                    IgnoreNode = n => n.ComponentId == touchScene.NumericId.Value &&
                        n.Bounds.Height is >= 41.9f and <= 42.1f,
                };
                touchHost.AssertNoVisualIssues(touchOpts);
            }
        }

        // 4. Glass composite parts + CustomKnob + Acme/Meter software & reduced-transparency fallback!
        using (RaviaTestHost<GlassCompositePartsFallbackScene> fxHost = RaviaTestHost.Create(
            new GlassCompositePartsFallbackScene(),
            new RaviaTestHostOptions
            {
                LogicalWidth = 540f,
                LogicalHeight = 300f,
                DpiScale = 1f,
                RendererMode = RaviaRendererMode.SoftwareOnly,
                InitialRenderCapabilities = RenderCapabilities.AllGpu,
            }))
        {
            fxHost.ComponentHost.AttachStyleProvider(LaneCControlStyleProviders.Glass);
            fxHost.PumpAndSettle();

            // Verify explicit BackdropFallbackColor on read-only Acme/Meter root & @part fill under Glass!
            ComponentId meterId = FindMountedChildId<Meter>(fxHost.Arena, fxHost.ComponentHost);
            int meterRootIdx = FindNodeIndex(fxHost.Arena, meterId.Value, 1u);
            Assert.True(fxHost.Arena.TryGetNodeEffect((uint)meterRootIdx, out NodeEffectExt meterRootEff));
            Assert.True(meterRootEff.BackdropFallbackColor.IsVisible);
            Assert.False((meterRootEff.Flags & NodeEffectFlags.BackdropFallbackSolid) != 0);

            int meterFillIdx = FindNodeIndex(fxHost.Arena, meterId.Value, 2u);
            Assert.True(fxHost.Arena.TryGetNodeEffect((uint)meterFillIdx, out NodeEffectExt meterFillEff));
            Assert.True(meterFillEff.BackdropFallbackColor.IsVisible);
            Assert.False((meterFillEff.Flags & NodeEffectFlags.BackdropFallbackSolid) != 0);

            CapabilityFallbackReport capReport = await fxHost.AssertCapabilityDisabledFallbackAsync(
                RenderCapabilities.LiquidGlass | RenderCapabilities.InnerShadow | RenderCapabilities.BackdropBlur,
                interactiveControlTarget: UiTarget.ByKey("glass-knob-dial"));
            Assert.True(capReport.InteractiveControlHitTestable);
            Assert.Equal(0, capReport.IdleFramesSubmitted);

            ReducedTransparencyReport rtReport = await fxHost.AssertReducedTransparencyFallbackAsync();
            Assert.Equal(0, rtReport.IdleFramesSubmitted);
        }
    }

    [Fact]
    public void C9c_MF8_ZeroGcSteadyStatePartSwitchesScrollAndFileLocGates_T7()
    {
        // 1. Live Default -> Glass -> Compact switching + ALL 6 LaneCShowcasePage toggles at 0 B GC!
        using (var arena = new FrameArena())
        using (var gpu = new RaviaGpuContext())
        {
            var host = new ComponentHost();
            host.AttachStyleProvider(LaneCControlStyleProviders.Default);
            var shell = new M16ShowcaseShell(initialTab: 3);
            shell.AttachHost(host);
            ComponentId rootId = host.MountRoot(shell);
            InteractionSnapshot snap = default;

            foreach (IStyleProvider prov in LaneCControlStyleProviders.All)
            {
                host.AttachStyleProvider(prov);
                RenderAndLayout(arena, gpu, host, rootId, 960f, 620f, in snap);
            }

            ComponentId laneCId = FindMountedChildId<LaneCShowcasePage>(arena, host);
            Assert.True(host.TryGetComponent(laneCId, out RaviaComponent? pageComp));
            var page = Assert.IsType<LaneCShowcasePage>(pageComp);

            uint[] allToggleKeys =
            [
                LaneCShowcasePage.TogglePx5Key,
                LaneCShowcasePage.ToggleBorder0Key,
                LaneCShowcasePage.ToggleGlassNoneKey,
                LaneCShowcasePage.ToggleShadowInnerNoneKey,
                LaneCShowcasePage.ToggleEditorScopeKey,
                LaneCShowcasePage.ToggleUnstyledKey,
            ];

            // Warm toggle on + off paths.
            for (int round = 0; round < 2; round++)
            {
                foreach (uint k in allToggleKeys)
                {
                    var evt = new UiEvent(UiEventKind.Click, stableKey: k);
                    host.DispatchEvent(laneCId, ElementNode.SimpleEventSlot, in evt);
                    RenderHostFrame(arena, host, rootId, 960f, 620f, in snap, InputModality.Pointer);
                }
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int iter = 0; iter < 3; iter++)
            {
                host.AttachStyleProvider(LaneCControlStyleProviders.All[iter]);
                RenderHostFrame(arena, host, rootId, 960f, 620f, in snap, InputModality.Pointer);
            }

            foreach (uint k in allToggleKeys)
            {
                var evt = new UiEvent(UiEventKind.Click, stableKey: k);
                host.DispatchEvent(laneCId, ElementNode.SimpleEventSlot, in evt);
                RenderHostFrame(arena, host, rootId, 960f, 620f, in snap, InputModality.Pointer);
            }

            long after = GC.GetAllocatedBytesForCurrentThread();
            Assert.True(page.ApplyPx5);
            Assert.True(page.ApplyBorder0);
            Assert.True(page.ApplyGlassNone);
            Assert.True(page.ApplyShadowInnerNone);
            Assert.True(page.ApplyEditorScope);
            Assert.True(page.ApplyUnstyled);
            Assert.Equal(0L, after - before);
        }

        // 2. 200-row x 12-col DataGrid scroll + 100-row TreeView scroll + Slider/NumericField/CustomKnob interaction with active parts at 0 B GC!
        using (var arena = new FrameArena())
        using (var gpu = new RaviaGpuContext())
        {
            var host = new ComponentHost();
            host.AttachStyleProvider(LaneCControlStyleProviders.Glass);
            var scrollScene = new LargeCompositeZeroGcScene();
            ComponentId rootId = host.MountRoot(scrollScene);
            InteractionSnapshot snap = default;

            // Warm layout & mid-list scroll + interaction paths across ALL 5 controls before measuring 0 B GC!
            for (int i = 0; i < 4; i++)
            {
                RenderAndLayout(arena, gpu, host, rootId, 900f, 600f, in snap);
            }

            scrollScene.ScrollTo(720f);
            host.ScrollStates.SetScrollOffset(scrollScene.TreeId, TreeScrollKey, 0f, 400f, host);
            RenderAndLayout(arena, gpu, host, rootId, 900f, 600f, in snap);
            scrollScene.ScrollTo(360f);
            host.ScrollStates.SetScrollOffset(scrollScene.TreeId, TreeScrollKey, 0f, 200f, host);
            RenderAndLayout(arena, gpu, host, rootId, 900f, 600f, in snap);

            var hoverInc = new InteractionSnapshot(hoveredComponentId: scrollScene.NumericId.Value, hoveredStableKey: NumericIncBtnKey);
            var incClick = new UiEvent(UiEventKind.Click, stableKey: NumericIncBtnKey);
            var sliderRight = new UiEvent(UiEventKind.KeyDown, keyCode: (ushort)KeyCode.Right, stableKey: SliderTrackKey);
            var knobClick = new UiEvent(UiEventKind.Click, stableKey: CustomKnob.DialKey);

            // Warm Slider KeyDown, NumericField hover + stepper Click, and CustomKnob Click paths!
            host.DispatchEvent(scrollScene.SliderId, ElementNode.SimpleEventSlot, in sliderRight);
            host.DispatchEvent(scrollScene.NumericId, ElementNode.SimpleEventSlot, in incClick);
            host.DispatchEvent(scrollScene.KnobId, ElementNode.SimpleEventSlot, in knobClick);
            host.MarkComponentDirty(scrollScene.NumericId);
            RenderHostFrame(arena, host, rootId, 900f, 600f, in hoverInc, InputModality.Pointer);
            host.MarkComponentDirty(scrollScene.NumericId);
            RenderHostFrame(arena, host, rootId, 900f, 600f, in snap, InputModality.Pointer);

            double sliderBefore = scrollScene.SliderValue;
            double numericBefore = scrollScene.NumericValue;
            double knobBefore = scrollScene.KnobValue;

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int step = 1; step <= 5; step++)
            {
                float targetY = 360f + (step * 180f);
                scrollScene.ScrollTo(targetY);
                host.ScrollStates.SetScrollOffset(scrollScene.TreeId, TreeScrollKey, 0f, 200f + (step * 120f), host);
                host.DispatchEvent(scrollScene.SliderId, ElementNode.SimpleEventSlot, in sliderRight);
                host.DispatchEvent(scrollScene.NumericId, ElementNode.SimpleEventSlot, in incClick);
                host.MarkComponentDirty(scrollScene.NumericId);
                RenderHostFrame(arena, host, rootId, 900f, 600f, in hoverInc, InputModality.Pointer);
                host.DispatchEvent(scrollScene.KnobId, ElementNode.SimpleEventSlot, in knobClick);
                host.MarkComponentDirty(scrollScene.NumericId);
                RenderHostFrame(arena, host, rootId, 900f, 600f, in snap, InputModality.Pointer);
            }

            long after = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(0L, after - before);
            Assert.True(scrollScene.SliderValue > sliderBefore, "Expected Slider value to advance during 0 B GC loop.");
            Assert.True(scrollScene.NumericValue > numericBefore, "Expected NumericField value to advance during 0 B GC loop.");
            Assert.True(scrollScene.KnobValue != knobBefore, "Expected CustomKnob value to advance during 0 B GC loop.");
            Assert.True(host.ScrollStates.TryGetMetrics(scrollScene.TreeId, TreeScrollKey, out _, out float treeScrollY, out _, out _, out _, out _));
            Assert.True(treeScrollY > 400f, $"Expected TreeView scroll offset to advance (got {treeScrollY}).");
            Assert.True(scrollScene.GridRenderedScrollY > 400f, $"Expected DataGrid scroll offset to advance (got {scrollScene.GridRenderedScrollY}).");
        }

        // 3. Modularity & C9a_MF8 strict per-file LOC gates!
        string repoRoot = FindRepoRoot();
        string[] dirsToAudit =
        [
            Path.Combine(repoRoot, "src", "Ravia.Controls"),
            Path.Combine(repoRoot, "samples", "Ravia.Samples.M16", "LaneC"),
        ];
        foreach (string dir in dirsToAudit)
        {
            foreach (string csFile in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                if (csFile.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ||
                    csFile.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                {
                    continue;
                }

                int loc = File.ReadLines(csFile).Count();
                Assert.True(loc <= 1000, $"Non-test source file '{Path.GetRelativePath(repoRoot, csFile)}' has {loc} LOC (limit: 1,000).");
            }
        }

        Assert.True(File.ReadLines(Path.Combine(repoRoot, "src", "Ravia.Controls", "Styling", "ControlRootStyleHelper.cs")).Count() <= 350);
        Assert.True(File.ReadLines(Path.Combine(repoRoot, "samples", "Ravia.Samples.M16", "LaneC", "LaneCControlStyleProviders.cs")).Count() <= 400);
    }

    // -------------------------------------------------------------------------
    // Helpers & Test Scenes
    // -------------------------------------------------------------------------

    private static void RenderHostFrame(
        FrameArena arena,
        ComponentHost host,
        ComponentId rootId,
        float width,
        float height,
        in InteractionSnapshot snap,
        InputModality modality)
    {
        host.BeginRenderFrame();
        FrameBuilder fb = arena.BeginFrame(width, height, 1f, in snap, host, modality);
        host.RenderRoot(ref fb, rootId);
        host.PruneUnvisitedChildren();
    }

    private static void RenderAndLayout(
        FrameArena arena,
        RaviaGpuContext gpu,
        ComponentHost host,
        ComponentId rootId,
        float width,
        float height,
        in InteractionSnapshot snap)
    {
        RenderHostFrame(arena, host, rootId, width, height, in snap, InputModality.Pointer);
        gpu.ComputeLayout(arena);
        host.SyncPostLayoutMetrics(arena);
    }

    private static void ReadSliderPartNodes(FrameArena arena, uint sliderCompId, out int rootIdx, out int trackIdx, out int fillIdx, out int thumbIdx)
    {
        int hitIdx = FindNodeIndex(arena, sliderCompId, SliderTrackKey);
        rootIdx = FindParentIndex(arena, (uint)hitIdx);
        trackIdx = (int)arena.ActiveNodes[hitIdx].FirstChildIndex;
        Assert.NotEqual(ElementNode.NoneIndex, (uint)trackIdx);
        fillIdx = (int)arena.ActiveNodes[trackIdx].FirstChildIndex;
        Assert.NotEqual(ElementNode.NoneIndex, (uint)fillIdx);
        thumbIdx = (int)arena.ActiveNodes[trackIdx].NextSiblingIndex;
        Assert.NotEqual(ElementNode.NoneIndex, (uint)thumbIdx);
    }

    private static void AssertPrivateKnobNotPoisoned(FrameArena arena, uint knobCompId)
    {
        int wrapIdx = FindNodeIndex(arena, knobCompId, CustomKnob.PrivateWrapperKey);
        int textIdx = FindNodeIndex(arena, knobCompId, CustomKnob.PrivateReadoutKey);
        Assert.NotEqual(ColorToken.FromTheme(ThemeColorId.Danger), arena.ActiveNodes[wrapIdx].Style.Background);
        Assert.NotEqual(5f, arena.ActiveNodes[wrapIdx].Style.BorderWidth);
        Assert.NotEqual(ColorToken.FromTheme(ThemeColorId.Danger), arena.ActiveNodes[textIdx].Style.TextColor);
        Assert.NotEqual(5f, arena.ActiveNodes[textIdx].Style.BorderWidth);
    }

    private static void AssertPrivateControlsNotPoisoned(FrameArena arena, uint numericCompId)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].ComponentId == numericCompId && nodes[i].Kind is ElementKind.Text or ElementKind.Icon)
            {
                Assert.NotEqual(ColorToken.FromTheme(ThemeColorId.Danger), nodes[i].Style.TextColor);
                Assert.NotEqual(5f, nodes[i].Style.BorderWidth);
            }
        }
    }

    private static int FindNodeIndex(FrameArena arena, uint componentId, uint stableKey)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].ComponentId == componentId && nodes[i].StableKey == stableKey)
            {
                return i;
            }
        }

        throw new Xunit.Sdk.XunitException($"Node not found: ComponentId={componentId}, StableKey=0x{stableKey:X8}.");
    }

    private static int FindParentIndex(FrameArena arena, uint childIndex)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            uint c = nodes[i].FirstChildIndex;
            while (c != ElementNode.NoneIndex)
            {
                if (c == childIndex)
                {
                    return i;
                }

                c = nodes[(int)c].NextSiblingIndex;
            }
        }

        throw new Xunit.Sdk.XunitException($"Parent node not found for childIndex={childIndex}.");
    }

    private static ComponentId FindMountedChildId<TComponent>(FrameArena arena, ComponentHost host)
        where TComponent : RaviaComponent
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            uint cid = nodes[i].ComponentId;
            if (cid != 0u && host.TryGetComponent(new ComponentId(cid), out RaviaComponent? comp) && comp is TComponent)
            {
                return new ComponentId(cid);
            }
        }

        throw new Xunit.Sdk.XunitException($"No mounted component of type {typeof(TComponent).Name} found.");
    }

    private static AccessibilityRole FindAccessibilityRole(ComponentHost host, uint nodeIndex) =>
        host.AccessibilityMetadata.TryGetNodeMetadata(nodeIndex, out NodeMetadataSnapshot snap) && snap.HasRoleOverride
            ? snap.RoleOverride
            : default;

    private static string? FindTestId(ComponentHost host, uint nodeIndex) =>
        host.AccessibilityMetadata.TryGetNodeMetadata(nodeIndex, out NodeMetadataSnapshot snap)
            ? snap.TestId
            : null;

    private static bool HasBackdropFxKind(FrameArena arena, in NodeEffectExt eff, GpuFxKind kind)
    {
        ReadOnlySpan<GpuFxDescriptor> fxs = arena.ActiveFxDescriptors;
        int start = eff.FxDescriptorStart;
        int end = start + eff.FxDescriptorCount;
        for (int i = start; i < end && i < fxs.Length; i++)
        {
            if (fxs[i].Kind == kind)
            {
                return true;
            }
        }

        return false;
    }

    private static string StripGenericArity(string typeName)
    {
        int tick = typeName.IndexOf('`');
        return tick >= 0 ? typeName[..tick] : typeName;
    }

    private static IIncrementalGenerator CreateGenerator(Assembly compilerAsm, string fullTypeName) =>
        (IIncrementalGenerator)Activator.CreateInstance(compilerAsm.GetType(fullTypeName, throwOnError: true)!)!;

    private static ThemePalette CreateHighContrastDarkPalette()
    {
        ThemePalette p = ThemePalettes.Dark;
        p.SetColor(ThemeColorId.AppBackground, ThemeColorRgba.FromHexRgba(0x000000FF));
        p.SetColor(ThemeColorId.Surface, ThemeColorRgba.FromHexRgba(0x0B0E14FF));
        p.SetColor(ThemeColorId.SurfaceElevated, ThemeColorRgba.FromHexRgba(0x141923FF));
        p.SetColor(ThemeColorId.BorderSubtle, ThemeColorRgba.FromHexRgba(0xFFFFFFFF));
        p.SetColor(ThemeColorId.BorderStrong, ThemeColorRgba.FromHexRgba(0xFFFFFFFF));
        p.SetColor(ThemeColorId.TextPrimary, ThemeColorRgba.FromHexRgba(0xFFFFFFFF));
        p.SetColor(ThemeColorId.TextSecondary, ThemeColorRgba.FromHexRgba(0xE2E8F0FF));
        p.SetColor(ThemeColorId.Accent, ThemeColorRgba.FromHexRgba(0x38E8FFFF));
        return p;
    }

    private static ThemePalette CreateHighContrastLightPalette()
    {
        ThemePalette p = ThemePalettes.Light;
        p.SetColor(ThemeColorId.AppBackground, ThemeColorRgba.FromHexRgba(0xFFFFFFFF));
        p.SetColor(ThemeColorId.Surface, ThemeColorRgba.FromHexRgba(0xFFFFFFFF));
        p.SetColor(ThemeColorId.SurfaceElevated, ThemeColorRgba.FromHexRgba(0xF1F5F9FF));
        p.SetColor(ThemeColorId.BorderSubtle, ThemeColorRgba.FromHexRgba(0x000000FF));
        p.SetColor(ThemeColorId.BorderStrong, ThemeColorRgba.FromHexRgba(0x000000FF));
        p.SetColor(ThemeColorId.TextPrimary, ThemeColorRgba.FromHexRgba(0x000000FF));
        p.SetColor(ThemeColorId.TextSecondary, ThemeColorRgba.FromHexRgba(0x111827FF));
        p.SetColor(ThemeColorId.Accent, ThemeColorRgba.FromHexRgba(0x0033CCFF));
        return p;
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root containing RaviaUi.slnx.");
    }

    private static string FindCompilerAssemblyPath()
    {
#if DEBUG
        const string primaryConfig = "Debug";
        const string fallbackConfig = "Release";
#else
        const string primaryConfig = "Release";
        const string fallbackConfig = "Debug";
#endif
        string repoRoot = FindRepoRoot();
        string primary = Path.Combine(repoRoot, "src", "Ravia.Compiler", "bin", primaryConfig, "netstandard2.0", "Ravia.Compiler.dll");
        if (File.Exists(primary))
        {
            return primary;
        }

        string fallback = Path.Combine(repoRoot, "src", "Ravia.Compiler", "bin", fallbackConfig, "netstandard2.0", "Ravia.Compiler.dll");
        if (File.Exists(fallback))
        {
            return fallback;
        }

        throw new FileNotFoundException("Could not locate Ravia.Compiler.dll.");
    }

    private static List<MetadataReference> CollectDownstreamReferences()
    {
        var refs = new List<MetadataReference>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string tpa)
        {
            foreach (string path in tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                if (File.Exists(path) && seen.Add(path))
                {
                    refs.Add(MetadataReference.CreateFromFile(path));
                }
            }
        }

        foreach (Assembly asm in new[] { typeof(ComponentHost).Assembly, typeof(Slider).Assembly, typeof(Meter).Assembly })
        {
            if (!string.IsNullOrEmpty(asm.Location) && seen.Add(asm.Location))
            {
                refs.Add(MetadataReference.CreateFromFile(asm.Location));
            }
        }

        return refs;
    }

    private sealed class CountingStyleProvider(IStyleProvider inner) : IStyleProvider
    {
        private readonly Dictionary<ulong, int> _partCounts = new();

        public DesignSystemId Id => inner.Id;
        public string Name => inner.Name;
        public uint Version => inner.Version;
        public bool HasTarget(StyleTargetId target) => inner.HasTarget(target);
        public bool HasPublicClass(StyleClassId classId) => inner.HasPublicClass(classId);

        public void ResetCounts() => _partCounts.Clear();

        public int GetPartCalls(StylePartId part) => _partCounts.TryGetValue(part.Value, out int n) ? n : 0;

        public bool TryApplyRule(in StyleRuleLookupKey key, ref StyleOverride target, ref StyleImpact impact)
        {
            if (key.Part.IsValid && key.Scope == StyleScopeId.None && key.Variant == StyleVariantId.None && key.State == StyleConditionBucket.Base && key.Breakpoint == StyleBreakpointBucket.None)
            {
                _partCounts[key.Part.Value] = (_partCounts.TryGetValue(key.Part.Value, out int cur) ? cur : 0) + 1;
            }

            return inner.TryApplyRule(in key, ref target, ref impact);
        }

        public bool TryApplyPublicClass(StyleClassId classId, StyleConditionBucket state, StyleBreakpointBucket breakpoint, ref StyleOverride target, ref StyleImpact impact) =>
            inner.TryApplyPublicClass(classId, state, breakpoint, ref target, ref impact);
    }

    private sealed class InMemoryAdditionalText(string path, string content) : AdditionalText
    {
        private readonly SourceText _text = SourceText.From(content);
        public override string Path { get; } = path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => _text;
    }

    private sealed class DictOptions(Dictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value) => values.TryGetValue(key, out value!);
    }

    private sealed class DownstreamOptionsProvider(string rootNamespace, string projectDir) : AnalyzerConfigOptionsProvider
    {
        private readonly AnalyzerConfigOptions _global = new DictOptions(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["build_property.RootNamespace"] = rootNamespace,
            ["build_property.ProjectDir"] = projectDir,
            ["build_property.RaviaEmitWeb"] = "false",
        });

        public override AnalyzerConfigOptions GlobalOptions => _global;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _global;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _global;
    }

    private sealed class ScopedSliderScene : RaviaComponent
    {
        public ComponentId UnscopedSliderId { get; private set; }
        public ComponentId ScopedSliderId { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Style.Default with { Width = Dimension.Percent(100f), GapRow = 8f });
            if (!b.TryGetChild(b.OwnerId, 1u, 1u, out Slider? s1, out ComponentId s1Id))
            {
                s1 = new Slider { Value = 50.0 };
                s1Id = b.MountChild(b.OwnerId, 1u, 1u, s1);
            }

            UnscopedSliderId = s1Id;
            b.RenderChild(s1, s1Id, paramsChanged: true);

            using (b.PushStyleScope(M16FakeStyleProviders.EditorScope))
            {
                if (!b.TryGetChild(b.OwnerId, 2u, 1u, out Slider? s2, out ComponentId s2Id))
                {
                    s2 = new Slider { Value = 50.0 };
                    s2Id = b.MountChild(b.OwnerId, 2u, 1u, s2);
                }

                ScopedSliderId = s2Id;
                b.RenderChild(s2, s2Id, paramsChanged: true);
            }

            b.CloseCol();
        }
    }

    private sealed class NestedSliderTestScene : RaviaComponent
    {
        private static readonly RaviaCallbackDelegate<double> s_onChanged = static (o, v) =>
        {
            var self = (NestedSliderTestScene)o;
            self.NestedValue = v;
            self.StateHasChanged();
        };

        private readonly RaviaCallback<double> _onChanged;
        public double NestedValue { get; set; } = 25.0;
        public bool DisableNested { get; set; }
        public ComponentId NestedSliderId { get; private set; }
        public ComponentId HostileSliderId { get; private set; }
        public ComponentId UnstyledSliderId { get; private set; }

        public NestedSliderTestScene() => _onChanged = new RaviaCallback<double>(this, s_onChanged);

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Style.Default with { Width = Dimension.Percent(100f), GapRow = 8f });
            using (b.PushStyleScope(M16FakeStyleProviders.EditorScope))
            using (b.PushStyleScope(MixerScope))
            {
                if (!b.TryGetChild(b.OwnerId, 1u, 1u, out Slider? s, out ComponentId id))
                {
                    s = new Slider();
                    id = b.MountChild(b.OwnerId, 1u, 1u, s);
                }

                s.Value = NestedValue;
                s.Disabled = DisableNested;
                s.ValueChanged = _onChanged;
                NestedSliderId = id;
                b.RenderChild(s, id, paramsChanged: true);
            }

            if (!b.TryGetChild(b.OwnerId, 2u, 1u, out Slider? h, out ComponentId hid))
            {
                h = new Slider { Value = 40.0, StyleVariant = M16FakeStyleProviders.PrimaryVariant };
                hid = b.MountChild(b.OwnerId, 2u, 1u, h);
            }

            HostileSliderId = hid;
            b.RenderChild(h, hid, paramsChanged: true);

            if (!b.TryGetChild(b.OwnerId, 3u, 1u, out Slider? u, out ComponentId uid))
            {
                u = new Slider { Value = 60.0, Unstyled = true };
                uid = b.MountChild(b.OwnerId, 3u, 1u, u);
            }

            UnstyledSliderId = uid;
            b.RenderChild(u, uid, paramsChanged: true);
            b.CloseCol();
        }
    }

    private sealed class GlassScopedSliderFallbackScene : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(16f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            });
            using (b.PushStyleScope(M16FakeStyleProviders.EditorScope))
            {
                if (!b.TryGetChild(b.OwnerId, 1u, 1u, out Slider? s, out ComponentId id))
                {
                    s = new Slider { Value = 65.0, AriaLabel = "Scoped Glass Slider", TestId = "f4-scoped-slider" };
                    id = b.MountChild(b.OwnerId, 1u, 1u, s);
                }

                b.RenderChild(s, id, paramsChanged: true);
            }

            b.CloseCol();
        }
    }

    private sealed class NumericPartsScene : RaviaComponent
    {
        private static readonly RaviaCallbackDelegate<double> s_onPrimary = static (o, v) =>
        {
            var self = (NumericPartsScene)o;
            self.PrimaryValue = v;
            self.StateHasChanged();
        };

        private readonly RaviaCallback<double> _onPrimary;
        public double PrimaryValue { get; set; } = 20.0;
        public ComponentId NormalId { get; private set; }
        public ComponentId DisabledId { get; private set; }
        public ComponentId PrimaryId { get; private set; }
        public ComponentId UnstyledId { get; private set; }

        public NumericPartsScene() => _onPrimary = new RaviaCallback<double>(this, s_onPrimary);

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Style.Default with { Width = Dimension.Percent(100f), GapRow = 8f });
            if (!b.TryGetChild(b.OwnerId, 1u, 1u, out NumericField? n1, out ComponentId n1Id))
            {
                n1 = new NumericField { Value = 0.0, Min = 0.0, Max = 100.0, Style = StyleOverride.Empty.WithFontSize(17f) };
                n1Id = b.MountChild(b.OwnerId, 1u, 1u, n1);
            }

            NormalId = n1Id;
            b.RenderChild(n1, n1Id, paramsChanged: true);

            if (!b.TryGetChild(b.OwnerId, 2u, 1u, out NumericField? n2, out ComponentId n2Id))
            {
                n2 = new NumericField { Value = 10.0, Disabled = true };
                n2Id = b.MountChild(b.OwnerId, 2u, 1u, n2);
            }

            DisabledId = n2Id;
            b.RenderChild(n2, n2Id, paramsChanged: true);

            if (!b.TryGetChild(b.OwnerId, 3u, 1u, out NumericField? n3, out ComponentId n3Id))
            {
                n3 = new NumericField
                {
                    StyleVariant = M16FakeStyleProviders.PrimaryVariant,
                    Style = StyleOverride.Empty.WithFontSize(18f),
                    TestId = "nf-primary-input",
                    AriaLabel = "Primary numeric",
                };
                n3Id = b.MountChild(b.OwnerId, 3u, 1u, n3);
            }

            n3.Value = PrimaryValue;
            n3.ValueChanged = _onPrimary;
            PrimaryId = n3Id;
            b.RenderChild(n3, n3Id, paramsChanged: true);

            if (!b.TryGetChild(b.OwnerId, 4u, 1u, out NumericField? n4, out ComponentId n4Id))
            {
                n4 = new NumericField { Value = 12.0, Unstyled = true };
                n4Id = b.MountChild(b.OwnerId, 4u, 1u, n4);
            }

            UnstyledId = n4Id;
            b.RenderChild(n4, n4Id, paramsChanged: true);
            b.CloseCol();
        }
    }

    private sealed class DataGridPartsScene : RaviaComponent
    {
        private static readonly DataGridSortDescriptor[] s_sorts = [new(1, DataGridSortDirection.Ascending)];
        private static readonly RenderFragmentDelegate<DataGridHeaderContext> s_hdr =
            static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _, in DataGridHeaderContext ctx) =>
            {
                _ = fb.Text(Style.Default with { FontSize = 12f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) }, $"H{ctx.ColumnIndex}");
            };
        private static readonly RenderFragmentDelegate<DataGridCellContext> s_cell =
            static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _, in DataGridCellContext ctx) =>
            {
                _ = fb.Text(Style.Default with { FontSize = 12f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) }, $"R{ctx.RowIndex}C{ctx.ColumnIndex}");
            };

        public bool WrapInRtl { get; set; }
        public bool MeasuredMode { get; set; }
        public ComponentId GridId { get; private set; }
        public DataGrid? MountedGrid { get; private set; }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            using (WrapInRtl ? b.PushDirection(TextDirection.Rtl) : default)
            {
                _ = b.OpenCol(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(400f) });
                if (!b.TryGetChild(b.OwnerId, 1u, 1u, out DataGrid? g, out ComponentId gId))
                {
                    g = new DataGrid();
                    gId = b.MountChild(b.OwnerId, 1u, 1u, g);
                }

                g.RowCount = 20;
                g.ColumnCount = 6;
                g.RowHeaderWidth = 48f;
                g.SortMode = DataGridSortMode.Single;
                g.SortDescriptors = s_sorts;
                g.RowHeightMode = MeasuredMode ? DataGridRowHeightMode.Measured : DataGridRowHeightMode.Fixed;
                g.Selection = new DataGridCellRange(new DataGridCell(0, 0), new DataGridCell(0, 0));
                g.ColumnHeaderTemplate = new RenderFragment<DataGridHeaderContext>(this, b.OwnerId, s_hdr, 1u);
                g.CellTemplate = new RenderFragment<DataGridCellContext>(this, b.OwnerId, s_cell, 2u);
                g.Style = StyleOverride.Empty.WithHeight(Dimension.Px(380f));
                GridId = gId;
                MountedGrid = g;
                b.RenderChild(g, gId, paramsChanged: true);
                b.CloseCol();
            }
        }
    }

    private sealed class TreePartsScene : RaviaComponent
    {
        private static readonly string[] s_roots = ["RootA", "RootB"];
        private static readonly string[] s_childrenA = ["ChildA1", "ChildA2", "ChildA3"];
        private static readonly string[] s_childrenB = ["ChildB1", "ChildB2", "ChildB3"];
        private static readonly string[] s_expanded = ["RootA", "RootB"];
        private static readonly Func<string, string> s_id = static s => s;
        private static readonly Func<string, IReadOnlyList<string>?> s_children = static s =>
            s == "RootA" ? s_childrenA : s == "RootB" ? s_childrenB : null;
        private static readonly RenderFragmentDelegate<TreeNodeContext<string>> s_tpl =
            static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _, in TreeNodeContext<string> ctx) =>
            {
                _ = fb.Text(Style.Default with { FontSize = 11f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) }, $"{ctx.Item}");
            };

        public bool IsRtl { get; set; }
        public bool UnstyledTree { get; set; }
        public bool UseCustomTemplate { get; set; }
        public ComponentId TreeId { get; private set; }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            using (IsRtl ? b.PushDirection(TextDirection.Rtl) : default)
            {
                _ = b.OpenCol(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(360f) });
                if (!b.TryGetChild(b.OwnerId, 1u, 1u, out TreeView<string>? tree, out ComponentId tId))
                {
                    tree = new TreeView<string>();
                    tId = b.MountChild(b.OwnerId, 1u, 1u, tree);
                }

                tree.Items = s_roots;
                tree.KeySelector = s_id;
                tree.ItemTextSelector = s_id;
                tree.ChildrenSelector = s_children;
                tree.ExpandedKeys = s_expanded;
                tree.SelectedItem = "RootA";
                tree.Unstyled = UnstyledTree;
                tree.ItemTemplate = UseCustomTemplate
                    ? new RenderFragment<TreeNodeContext<string>>(this, b.OwnerId, s_tpl, 1u)
                    : default;
                tree.Style = StyleOverride.Empty.WithHeight(Dimension.Px(340f));
                TreeId = tId;
                b.RenderChild(tree, tId, paramsChanged: true);
                b.CloseCol();
            }
        }
    }

    private sealed class KnobAndIsolationScene : RaviaComponent
    {
        public const uint PositiveButtonKey = 9001u;
        public const uint PositiveBoxKey = 9002u;
        public const uint PositiveTextKey = 9003u;

        public bool ClearInnerShadowOnResetKnob { get; set; }
        public bool RefactorKnobChildren { get; set; }
        public ComponentId ScopedKnobId { get; private set; }
        public ComponentId UnscopedKnobId { get; private set; }
        public ComponentId ResetKnobId { get; private set; }
        public ComponentId UnstyledKnobId { get; private set; }
        public ComponentId ScopedMeterId { get; private set; }
        public ComponentId UnscopedMeterId { get; private set; }
        public ComponentId NumericId { get; private set; }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Style.Default with { Width = Dimension.Percent(100f), GapRow = 8f });

            // Positive control public Button, Box, Text resolved through public GetComponentStyle proving poisoned provider is active!
            StyleOverride btnPatch = b.GetComponentStyle(RaviaControlStyleTargets.Button).ResolveRoot(StyleOverride.None, StyleOverride.None);
            _ = b.OpenButton(b.BuildStyle(Style.Default, in btnPatch), b.OwnerId.Value, PositiveButtonKey, InteractionPresets.Button, ElementNode.NoEventSlot);
            b.CloseButton();

            StyleOverride boxPatch = b.GetComponentStyle(RaviaControlStyleTargets.Box).ResolveRoot(StyleOverride.None, StyleOverride.None);
            _ = b.Box(b.BuildStyle(Style.Default with { Width = Dimension.Px(16f), Height = Dimension.Px(16f) }, in boxPatch), b.OwnerId.Value, PositiveBoxKey);

            StyleOverride txtPatch = b.GetComponentStyle(RaviaControlStyleTargets.Text).ResolveRoot(StyleOverride.None, StyleOverride.None);
            _ = b.Text(b.BuildStyle(Style.Default, in txtPatch), "Pos"u8, b.OwnerId.Value, PositiveTextKey);

            // Nested @scope editor -> @scope mixer
            using (b.PushStyleScope(M16FakeStyleProviders.EditorScope))
            using (b.PushStyleScope(MixerScope))
            {
                if (!b.TryGetChild(b.OwnerId, 1u, 1u, out CustomKnob? sk, out ComponentId skId))
                {
                    sk = new CustomKnob { Value = 55.0 };
                    skId = b.MountChild(b.OwnerId, 1u, 1u, sk);
                }

                sk.UseRefactoredPrivateChildren = RefactorKnobChildren;
                ScopedKnobId = skId;
                b.RenderChild(sk, skId, paramsChanged: true);

                if (!b.TryGetChild(b.OwnerId, 2u, 1u, out Meter? sm, out ComponentId smId))
                {
                    sm = new Meter { Value = 0.7f };
                    smId = b.MountChild(b.OwnerId, 2u, 1u, sm);
                }

                ScopedMeterId = smId;
                b.RenderChild(sm, smId, paramsChanged: true);
            }

            // Unscoped siblings
            if (!b.TryGetChild(b.OwnerId, 3u, 1u, out CustomKnob? uk, out ComponentId ukId))
            {
                uk = new CustomKnob { Value = 35.0 };
                ukId = b.MountChild(b.OwnerId, 3u, 1u, uk);
            }

            UnscopedKnobId = ukId;
            b.RenderChild(uk, ukId, paramsChanged: true);

            if (!b.TryGetChild(b.OwnerId, 4u, 1u, out Meter? um, out ComponentId umId))
            {
                um = new Meter { Value = 0.4f };
                umId = b.MountChild(b.OwnerId, 4u, 1u, um);
            }

            UnscopedMeterId = umId;
            b.RenderChild(um, umId, paramsChanged: true);

            // Incremental local reset knob
            if (!b.TryGetChild(b.OwnerId, 5u, 1u, out CustomKnob? rk, out ComponentId rkId))
            {
                rk = new CustomKnob { Value = 75.0 };
                rkId = b.MountChild(b.OwnerId, 5u, 1u, rk);
            }

            StyleOverride resetPatch = StyleOverride.Empty.ClearBackdropGlass().WithBorderWidth(0f);
            if (ClearInnerShadowOnResetKnob)
            {
                resetPatch = resetPatch.ClearInnerShadow();
            }

            rk.Style = resetPatch;
            ResetKnobId = rkId;
            b.RenderChild(rk, rkId, paramsChanged: true);

            // Unstyled knob
            if (!b.TryGetChild(b.OwnerId, 6u, 1u, out CustomKnob? unk, out ComponentId unkId))
            {
                unk = new CustomKnob { Value = 20.0, Unstyled = true, AriaLabel = "Unstyled knob" };
                unkId = b.MountChild(b.OwnerId, 6u, 1u, unk);
            }

            UnstyledKnobId = unkId;
            b.RenderChild(unk, unkId, paramsChanged: true);

            // NumericField with Prefix/Suffix & icons under poisoned Text/Button provider
            if (!b.TryGetChild(b.OwnerId, 7u, 1u, out NumericField? nf, out ComponentId nfId))
            {
                nf = new NumericField { Value = 42.0, Prefix = "$", Suffix = "pt", ShowSteppers = true };
                nfId = b.MountChild(b.OwnerId, 7u, 1u, nf);
            }

            NumericId = nfId;
            b.RenderChild(nf, nfId, paramsChanged: true);
            b.CloseCol();
        }
    }

    private sealed class TouchPartsScene : RaviaComponent
    {
        private static readonly string[] s_roots = ["A", "B"];
        private static readonly string[] s_kids = ["A1"];
        private static readonly Func<string, string> s_id = static s => s;
        private static readonly Func<string, IReadOnlyList<string>?> s_ch = static s => s == "A" ? s_kids : null;

        public ComponentId NumericId { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Style.Default with
            {
                Width = Dimension.Percent(100f),
                Padding = Edges.All(12f),
                GapRow = 12f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            });

            if (!b.TryGetChild(b.OwnerId, 1u, 1u, out Slider? sl, out ComponentId slId))
            {
                sl = new Slider { Value = 50.0, AriaLabel = "Touch slider" };
                slId = b.MountChild(b.OwnerId, 1u, 1u, sl);
            }

            b.RenderChild(sl, slId, paramsChanged: true);

            if (!b.TryGetChild(b.OwnerId, 2u, 1u, out NumericField? nf, out ComponentId nfId))
            {
                nf = new NumericField { Value = 24.0, AriaLabel = "Touch numeric" };
                nfId = b.MountChild(b.OwnerId, 2u, 1u, nf);
            }

            NumericId = nfId;
            b.RenderChild(nf, nfId, paramsChanged: true);

            if (!b.TryGetChild(b.OwnerId, 3u, 1u, out CustomKnob? kb, out ComponentId kbId))
            {
                kb = new CustomKnob { Value = 45.0, AriaLabel = "Touch knob" };
                kbId = b.MountChild(b.OwnerId, 3u, 1u, kb);
            }

            b.RenderChild(kb, kbId, paramsChanged: true);

            if (!b.TryGetChild(b.OwnerId, 4u, 1u, out TreeView<string>? tv, out ComponentId tvId))
            {
                tv = new TreeView<string>
                {
                    Items = s_roots,
                    KeySelector = s_id,
                    ItemTextSelector = s_id,
                    ChildrenSelector = s_ch,
                    ExpandedKeys = ["A"],
                    AriaLabel = "Touch tree",
                    Style = StyleOverride.Empty.WithHeight(Dimension.Px(160f)),
                };
                tvId = b.MountChild(b.OwnerId, 4u, 1u, tv);
            }

            b.RenderChild(tv, tvId, paramsChanged: true);
            b.CloseCol();
        }
    }

    private sealed class GlassCompositePartsFallbackScene : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(12f),
                GapRow = 10f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            });

            using (b.PushStyleScope(M16FakeStyleProviders.EditorScope))
            {
                if (!b.TryGetChild(b.OwnerId, 1u, 1u, out Slider? sl, out ComponentId slId))
                {
                    sl = new Slider { Value = 60.0, AriaLabel = "Glass slider" };
                    slId = b.MountChild(b.OwnerId, 1u, 1u, sl);
                }

                b.RenderChild(sl, slId, paramsChanged: true);

                if (!b.TryGetChild(b.OwnerId, 2u, 1u, out CustomKnob? kb, out ComponentId kbId))
                {
                    kb = new CustomKnob { Value = 70.0, AriaLabel = "Glass knob", TestId = "glass-knob-dial" };
                    kbId = b.MountChild(b.OwnerId, 2u, 1u, kb);
                }

                b.RenderChild(kb, kbId, paramsChanged: true);

                if (!b.TryGetChild(b.OwnerId, 3u, 1u, out Meter? m, out ComponentId mId))
                {
                    m = new Meter { Value = 0.65f };
                    mId = b.MountChild(b.OwnerId, 3u, 1u, m);
                }

                b.RenderChild(m, mId, paramsChanged: true);
            }

            b.CloseCol();
        }
    }

    private sealed class LargeCompositeZeroGcScene : RaviaComponent
    {
        private static readonly string[] s_treeItems = Enumerable.Range(0, 100).Select(static i => $"Node {i}").ToArray();
        private static readonly Func<string, string> s_id = static s => s;
        private static readonly RenderFragmentDelegate<DataGridHeaderContext> s_hdr =
            static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _, in DataGridHeaderContext _) =>
            {
                _ = fb.Text(Style.Default with { FontSize = 12f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) }, "Col"u8);
            };
        private static readonly RenderFragmentDelegate<DataGridCellContext> s_cell =
            static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _, in DataGridCellContext _) =>
            {
                _ = fb.Text(Style.Default with { FontSize = 12f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) }, "Val"u8);
            };

        private static readonly RaviaCallbackDelegate<double> s_onSlider = static (o, v) =>
        {
            var self = (LargeCompositeZeroGcScene)o;
            self.SliderValue = v;
            self.StateHasChanged();
        };

        private static readonly RaviaCallbackDelegate<double> s_onNumeric = static (o, v) =>
        {
            var self = (LargeCompositeZeroGcScene)o;
            self.NumericValue = v;
            self.StateHasChanged();
        };

        private static readonly RaviaCallbackDelegate<double> s_onKnob = static (o, v) =>
        {
            var self = (LargeCompositeZeroGcScene)o;
            self.KnobValue = v;
            self.StateHasChanged();
        };

        private readonly RaviaCallback<double> _onSlider;
        private readonly RaviaCallback<double> _onNumeric;
        private readonly RaviaCallback<double> _onKnob;
        private DataGrid? _grid;
        private RenderFragment<DataGridHeaderContext> _hdrFrag;
        private RenderFragment<DataGridCellContext> _cellFrag;
        private ComponentId _cachedOwner;

        public LargeCompositeZeroGcScene()
        {
            _onSlider = new RaviaCallback<double>(this, s_onSlider);
            _onNumeric = new RaviaCallback<double>(this, s_onNumeric);
            _onKnob = new RaviaCallback<double>(this, s_onKnob);
        }

        public double SliderValue { get; private set; } = 10.0;
        public double NumericValue { get; private set; } = 32.0;
        public double KnobValue { get; private set; } = 50.0;
        public float GridRenderedScrollY => _grid?.RenderedScrollY ?? 0f;
        public ComponentId SliderId { get; private set; }
        public ComponentId NumericId { get; private set; }
        public ComponentId KnobId { get; private set; }
        public ComponentId TreeId { get; private set; }

        public void ScrollTo(float y)
        {
            _grid?.ScrollCellIntoView((int)(y / 36f), 0);
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            if (_cachedOwner != b.OwnerId)
            {
                _cachedOwner = b.OwnerId;
                _hdrFrag = new RenderFragment<DataGridHeaderContext>(this, b.OwnerId, s_hdr, 1u);
                _cellFrag = new RenderFragment<DataGridCellContext>(this, b.OwnerId, s_cell, 2u);
            }

            _ = b.OpenCol(Style.Default with { Width = Dimension.Percent(100f), GapRow = 8f });

            if (!b.TryGetChild(b.OwnerId, 1u, 1u, out Slider? sl, out ComponentId slId))
            {
                sl = new Slider { Min = 0.0, Max = 100.0, Step = 2.0, ValueChanged = _onSlider };
                slId = b.MountChild(b.OwnerId, 1u, 1u, sl);
            }

            sl.Value = SliderValue;
            SliderId = slId;
            b.RenderChild(sl, slId, paramsChanged: true);

            if (!b.TryGetChild(b.OwnerId, 2u, 1u, out NumericField? nf, out ComponentId nfId))
            {
                nf = new NumericField { Min = 0.0, Max = 200.0, Step = 2.0, ValueChanged = _onNumeric };
                nfId = b.MountChild(b.OwnerId, 2u, 1u, nf);
            }

            nf.Value = NumericValue;
            NumericId = nfId;
            b.RenderChild(nf, nfId, paramsChanged: true);

            if (!b.TryGetChild(b.OwnerId, 3u, 1u, out CustomKnob? kb, out ComponentId kbId))
            {
                kb = new CustomKnob { ValueChanged = _onKnob };
                kbId = b.MountChild(b.OwnerId, 3u, 1u, kb);
            }

            kb.Value = KnobValue;
            KnobId = kbId;
            b.RenderChild(kb, kbId, paramsChanged: true);

            if (!b.TryGetChild(b.OwnerId, 4u, 1u, out DataGrid? g, out ComponentId gId))
            {
                g = new DataGrid
                {
                    RowCount = 200,
                    ColumnCount = 12,
                    ColumnHeaderTemplate = _hdrFrag,
                    CellTemplate = _cellFrag,
                    Style = StyleOverride.Empty.WithHeight(Dimension.Px(220f)),
                };
                gId = b.MountChild(b.OwnerId, 4u, 1u, g);
            }

            _grid = g;
            b.RenderChild(g, gId, paramsChanged: false);

            if (!b.TryGetChild(b.OwnerId, 5u, 1u, out TreeView<string>? tv, out ComponentId tvId))
            {
                tv = new TreeView<string>
                {
                    Items = s_treeItems,
                    KeySelector = s_id,
                    ItemTextSelector = s_id,
                    Style = StyleOverride.Empty.WithHeight(Dimension.Px(200f)),
                };
                tvId = b.MountChild(b.OwnerId, 5u, 1u, tv);
            }

            TreeId = tvId;
            b.RenderChild(tv, tvId, paramsChanged: false);
            b.CloseCol();
        }
    }

    [Fact]
    public void L7_L9_SliderThumbAndDataGridTreeViewPartSafetyInvariants()
    {
        GradientSpec opaqueGrad = GradientSpec.Linear(
            90f,
            ColorToken.FromHexRgba(0xFF0000FFu),
            ColorToken.FromHexRgba(0x00FF00FFu));

        ImmutableStyleProvider provider = ImmutableStyleProvider.Create(
            DesignSystemId.Default,
            "Default",
            1u,
            rules:
            [
                // L9: Slider thumb tries to set min/max/margin -> must be neutralized!
                new StyleRuleEntry(
                    new StyleRuleLookupKey(RaviaControlStyleTargets.Slider, RaviaControlStyleTargets.SliderThumb),
                    StyleOverride.Empty
                        .WithWidth(Dimension.Px(20f))
                        .WithHeight(Dimension.Px(20f))
                        .WithMinWidth(Dimension.Px(80f))
                        .WithMaxWidth(Dimension.Px(10f))
                        .WithMargin(Edges.All(12f))),
                // L9: DataGrid row sets uniform border + per-side left/bottom borders -> left/right neutralized, bottom preserved!
                new StyleRuleEntry(
                    new StyleRuleLookupKey(RaviaControlStyleTargets.DataGrid, RaviaControlStyleTargets.DataGridRow),
                    StyleOverride.Empty.WithBorderWidth(4f).WithBorderLeft(3f).WithBorderBottom(2f)),
                // L7: DataGrid header/cell & TreeView row set opaque gradient -> cleared on selected/highlighted nodes!
                new StyleRuleEntry(
                    new StyleRuleLookupKey(RaviaControlStyleTargets.DataGrid, RaviaControlStyleTargets.DataGridHeader),
                    StyleOverride.Empty.WithGradient(in opaqueGrad)),
                new StyleRuleEntry(
                    new StyleRuleLookupKey(RaviaControlStyleTargets.DataGrid, RaviaControlStyleTargets.DataGridCell),
                    StyleOverride.Empty.WithGradient(in opaqueGrad)),
                new StyleRuleEntry(
                    new StyleRuleLookupKey(RaviaControlStyleTargets.TreeView, RaviaControlStyleTargets.TreeViewRow),
                    StyleOverride.Empty.WithGradient(in opaqueGrad)),
            ]);

        // 1. Slider thumb min/max/margin neutralized.
        using (var arena = new FrameArena())
        {
            var host = new ComponentHost();
            host.AttachStyleProvider(provider);
            var slider = new Slider { Min = 0.0, Max = 100.0, Value = 50.0 };
            ComponentId rid = host.MountRoot(slider);
            InteractionSnapshot snap = default;
            RenderHostFrame(arena, host, rid, 300f, 80f, in snap, InputModality.Pointer);

            bool foundThumb = false;
            ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
            for (int i = 0; i < nodes.Length; i++)
            {
                if (nodes[i].Style.Position == PositionMode.Absolute &&
                    nodes[i].Style.Width.Unit == DimensionUnit.Pixels &&
                    nodes[i].Style.Width.Value == 20f)
                {
                    foundThumb = true;
                    Assert.Equal(DimensionUnit.Auto, nodes[i].Style.MinWidth.Unit);
                    Assert.Equal(DimensionUnit.Auto, nodes[i].Style.MaxWidth.Unit);
                    Assert.Equal(Edges.Zero, nodes[i].Style.Margin);
                }
            }

            Assert.True(foundThumb);
        }

        // 2. DataGrid row clears horizontal borders (preserving bottom border) & selected cell / highlighted header clear part gradient.
        using (var arena = new FrameArena())
        {
            var host = new ComponentHost();
            host.AttachStyleProvider(provider);
            var scene = new DataGridPartsScene();
            ComponentId rid = host.MountRoot(scene);
            InteractionSnapshot snap = default;
            RenderHostFrame(arena, host, rid, 640f, 420f, in snap, InputModality.Pointer);

            int rowIdx = FindNodeIndex(arena, scene.GridId.Value, RaviaKeys.Combine(GridBodyRowSalt, 1u));
            Assert.Equal(0f, arena.ActiveNodes[rowIdx].Style.BorderWidth);
            arena.ResolveNodeDirectionAndBorders((uint)rowIdx, out _, out _, out float top, out float right, out float bottom, out float left);
            Assert.Equal(4f, top);
            Assert.Equal(0f, left);
            Assert.Equal(0f, right);
            Assert.Equal(2f, bottom);

            // L17: Uniform-only `@part row { @apply border-2; }` converts to top/bottom borders while keeping left/right 0.
            var uniformRowBorderProvider = ImmutableStyleProvider.Create(
                DesignSystemId.FromName("UniformRowBorder"),
                "UniformRowBorder",
                1u,
                rules:
                [
                    new StyleRuleEntry(
                        new StyleRuleLookupKey(RaviaControlStyleTargets.DataGrid, RaviaControlStyleTargets.DataGridRow),
                        StyleOverride.Empty.WithBorderWidth(2f)),
                ]);
            host.AttachStyleProvider(uniformRowBorderProvider);
            RenderHostFrame(arena, host, rid, 640f, 420f, in snap, InputModality.Pointer);
            int uniRowIdx = FindNodeIndex(arena, scene.GridId.Value, RaviaKeys.Combine(GridBodyRowSalt, 1u));
            Assert.Equal(0f, arena.ActiveNodes[uniRowIdx].Style.BorderWidth);
            arena.ResolveNodeDirectionAndBorders((uint)uniRowIdx, out _, out _, out float uniTop, out float uniRight, out float uniBottom, out float uniLeft);
            Assert.Equal(2f, uniTop);
            Assert.Equal(2f, uniBottom);
            Assert.Equal(0f, uniLeft);
            Assert.Equal(0f, uniRight);

            // Restore original provider for header/cell gradient assertions.
            host.AttachStyleProvider(provider);
            RenderHostFrame(arena, host, rid, 640f, 420f, in snap, InputModality.Pointer);

            // Highlighted col 0 header (intersects Selection (0,0)) clears gradient; non-highlighted col 1 header keeps it.
            int col0HdrIdx = FindNodeIndex(arena, scene.GridId.Value, RaviaKeys.Combine(GridHeaderCellSalt, 1u));
            int col1HdrIdx = FindNodeIndex(arena, scene.GridId.Value, RaviaKeys.Combine(GridHeaderCellSalt, 2u));
            Assert.Equal(ColorToken.FromTheme(ThemeColorId.AccentMuted), arena.ActiveNodes[col0HdrIdx].Style.Background);
            Assert.False(arena.TryGetGradient((uint)col0HdrIdx, out _));
            Assert.True(arena.TryGetGradient((uint)col1HdrIdx, out _));

            // Selected cell (0,0) clears gradient; unselected cell (0,1) keeps it.
            int selCellIdx = FindNodeIndex(arena, scene.GridId.Value, RaviaKeys.Combine(GridBodyCellSalt, 1u));
            int unselCellIdx = FindNodeIndex(arena, scene.GridId.Value, RaviaKeys.Combine(GridBodyCellSalt, 2u));
            Assert.Equal(ColorToken.FromTheme(ThemeColorId.Selection), arena.ActiveNodes[selCellIdx].Style.Background);
            Assert.False(arena.TryGetGradient((uint)selCellIdx, out _));
            Assert.True(arena.TryGetGradient((uint)unselCellIdx, out _));
        }

        // 3. TreeView selected row clears part gradient while unselected row keeps it.
        using (var arena = new FrameArena())
        {
            var host = new ComponentHost();
            host.AttachStyleProvider(provider);
            var scene = new TreePartsScene();
            ComponentId rid = host.MountRoot(scene);
            InteractionSnapshot snap = default;
            RenderHostFrame(arena, host, rid, 480f, 380f, in snap, InputModality.Pointer);

            int selectedRowIdx = FindNodeIndex(arena, scene.TreeId.Value, TreeRowKeySalt ^ 1u);
            int unselectedRowIdx = FindNodeIndex(arena, scene.TreeId.Value, TreeRowKeySalt ^ 2u);
            Assert.Equal(ColorToken.FromTheme(ThemeColorId.AccentMuted), arena.ActiveNodes[selectedRowIdx].Style.Background);
            Assert.False(arena.TryGetGradient((uint)selectedRowIdx, out _));
            Assert.True(arena.TryGetGradient((uint)unselectedRowIdx, out _));
        }
    }
}
