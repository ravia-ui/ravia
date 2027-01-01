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
using Ravia.Tests.Fixtures;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Lane C Wave 9C (<c>M16f.2 / C9b</c>) blocking verification suite covering all 8 Must-Fail criteria
/// (<c>C9b-MF1</c>–<c>C9b-MF8</c>) plus a 55-control smoke test across <c>Provider = null</c>,
/// <c>Glass</c>, and <c>Unstyled="true"</c>.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCM16ControlAdoptionTests
{
    private const uint SliderTrackKey = 0x534C_4452u;
    private const uint NumericRootKey = 0x4E55_4D52u;
    private const uint NumericInputKey = 0x4E55_4D49u;
    private const uint NumericIncBtnKey = 0x4E55_4D50u;
    private const uint GridRootKey = 0x4447_5254u;
    private const uint TreeScrollKey = 0x5452_5356u;
    private const uint ChipBodyKey = 0x4348_5042u;
    private const uint FilterChipRootKey = 0x4643_4850u;
    private const uint RadioRootKey = 0x5244_4254u;
    private const uint SearchInputKey = 0x5342_494Eu;
    private const uint TagInputKey = 0x5447_494Eu;
    private const uint PagerViewportKey = 0x5047_5256u; // 'PGRV'
    private const uint TabBarRootKey = 0x5441_4254u; // 'TABT'

    [Fact]
    public void C9b_MF1_ManifestAutoEmissionAndAll55ControlTargetsAndParameters()
    {
        Assembly controlsAsm = typeof(Slider).Assembly;

        // 1. Assembly-level alias must be published as "Ravia.Controls".
        RaviaStyleLibraryAliasAttribute? aliasAttr = controlsAsm.GetCustomAttribute<RaviaStyleLibraryAliasAttribute>();
        Assert.NotNull(aliasAttr);
        Assert.Equal("Ravia.Controls", aliasAttr.Alias);

        // 2. Auto-emitted [assembly: RaviaStyleManifest("Ravia.Controls/<Name>")] must cover all 55 concrete controls.
        var manifests = controlsAsm
            .GetCustomAttributes<RaviaStyleManifestAttribute>()
            .Select(static a => a.TargetKey)
            .ToHashSet(StringComparer.Ordinal);

        Type[] reflectedControls = controlsAsm
            .GetTypes()
            .Where(static t => t.IsPublic && !t.IsAbstract && typeof(RaviaComponent).IsAssignableFrom(t))
            .OrderBy(static t => t.Name, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(55, reflectedControls.Length);

        foreach (Type t in reflectedControls)
        {
            string clrName = StripGenericArity(t.Name);
            string expectedQualified = "Ravia.Controls/" + clrName;
            StyleTargetId expectedId = StyleTargetId.ForQualified(expectedQualified);

            // [RaviaStyleTarget] attribute present and matches ClrName.
            RaviaStyleTargetAttribute? targetAttr = t.GetCustomAttribute<RaviaStyleTargetAttribute>(inherit: false);
            Assert.NotNull(targetAttr);
            Assert.Equal(clrName, targetAttr.TargetName);

            // Auto-emitted assembly manifest entry present (including generic components!).
            Assert.True(
                manifests.Contains(expectedQualified),
                $"Missing auto-emitted [assembly: RaviaStyleManifest(\"{expectedQualified}\")] for {t.FullName}.");

            // Public static StyleTargetId constant exists on RaviaControlStyleTargets and matches.
            FieldInfo? targetField = typeof(RaviaControlStyleTargets).GetField(clrName, BindingFlags.Public | BindingFlags.Static);
            Assert.NotNull(targetField);
            Assert.Equal(expectedId, (StyleTargetId)targetField.GetValue(null)!);

            // Instance StyleTarget matches expectedId.
            RaviaComponent instance = InstantiateControl(t);
            Assert.Equal(expectedId, instance.StyleTarget);

            // Uniform M16 parameters exist with [Parameter].
            AssertParameterProperty(t, "StyleVariant", typeof(StyleVariantId));
            AssertParameterProperty(t, "PublicClass", typeof(StyleClassId));
            AssertParameterProperty(t, "Unstyled", typeof(bool));

            PropertyInfo? styleProp = t.GetProperty("Style", BindingFlags.Public | BindingFlags.Instance);
            Assert.NotNull(styleProp);
            Assert.NotNull(styleProp.GetCustomAttribute<ParameterAttribute>());
            Type expectedStyleType = clrName is "DataGrid" or "InteractiveViewer"
                ? typeof(StyleOverride?)
                : typeof(StyleOverride);
            Assert.Equal(expectedStyleType, styleProp.PropertyType);
        }

        // 3. Domain Variant properties preserved verbatim with original enum types & defaults!
        Assert.Equal(typeof(ChipVariant), typeof(Chip).GetProperty("Variant")!.PropertyType);
        Assert.Equal(ChipVariant.Tonal, new Chip().Variant);
        Assert.Equal(typeof(ColorPickerVariant), typeof(ColorPicker).GetProperty("Variant")!.PropertyType);
        Assert.Equal(ColorPickerVariant.Inline, new ColorPicker().Variant);
        Assert.Equal(typeof(TabBarVariant), typeof(TabBar).GetProperty("Variant")!.PropertyType);
        Assert.Equal(TabBarVariant.Underline, new TabBar().Variant);
        Assert.Equal(typeof(TabBarVariant), typeof(Tabs).GetProperty("Variant")!.PropertyType);
        Assert.Equal(TabBarVariant.Underline, new Tabs().Variant);
    }

    [Fact]
    public void C9b_MF2_CrossAssemblyStylesheetAndRazorClassOverrideF3Readiness()
    {
        const string downstreamCss = """
            .surface { border-width: 2px; border-radius: 12px; }
            Ravia.Controls/Slider { padding: 4px 8px; }
            Ravia.Controls/Chip { padding: 6px 14px; border-width: 2px; border-radius: 10px; }
            Ravia.Controls/NumericField { border-width: 2px; border-radius: 12px; }
            """;

        const string downstreamRazor = """
            @namespace C9bDownstreamApp
            @using Ravia.Controls
            <Col>
                <Slider Class="surface px-5" Value="40" />
                <Chip Label="Tagged" Variant="ChipVariant.Outlined" Class="px-5 border-0" />
                <NumericField Value="12" Class="surface" />
            </Col>
            """;

        string compilerDllPath = BuiltFixtures.Get("Ravia.Compiler").AssemblyPath;
        var compilerAlc = new AssemblyLoadContext("C9bCompilerLoader", isCollectible: true);
        AssemblyLoadContext? appAlc = null;
        try
        {
            Assembly compilerAsm = compilerAlc.LoadFromAssemblyPath(compilerDllPath);
            IIncrementalGenerator stylesheetGen = (IIncrementalGenerator)Activator.CreateInstance(
                compilerAsm.GetType("Ravia.Compiler.Styling.RaviaStylesheetGenerator", throwOnError: true)!)!;
            IIncrementalGenerator razorGen = (IIncrementalGenerator)Activator.CreateInstance(
                compilerAsm.GetType("Ravia.Compiler.RaviaRazorGenerator", throwOnError: true)!)!;

            var parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
            List<MetadataReference> refs = CollectDownstreamReferences();
            CSharpCompilation compilation = CSharpCompilation.Create(
                assemblyName: "C9bDownstreamApp",
                syntaxTrees: [CSharpSyntaxTree.ParseText("namespace C9bDownstreamApp;", parseOpts, path: "/c9b/Empty.cs")],
                references: refs,
                options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));

            ImmutableArray<AdditionalText> additionalTexts =
            [
                new InMemoryAdditionalText("/c9b/Styles/Default.ravia.css", downstreamCss),
                new InMemoryAdditionalText("/c9b/C9bDownstreamView.ravia", downstreamRazor),
            ];

            GeneratorDriver driver = CSharpGeneratorDriver.Create(
                generators: [stylesheetGen.AsSourceGenerator(), razorGen.AsSourceGenerator()],
                additionalTexts: additionalTexts,
                parseOptions: parseOpts,
                optionsProvider: new DownstreamOptionsProvider("C9bDownstreamApp", "/c9b"));

            driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation outputCompilation, out ImmutableArray<Diagnostic> genDiags);
            Assert.DoesNotContain(genDiags, d => d.Severity == DiagnosticSeverity.Error);

            using var peStream = new MemoryStream();
            var emitResult = outputCompilation.Emit(peStream);
            Assert.True(emitResult.Success, string.Join(Environment.NewLine, emitResult.Diagnostics));

            peStream.Position = 0;
            appAlc = new AssemblyLoadContext("C9bDownstreamAppAlc", isCollectible: true);
            Assembly appAsm = appAlc.LoadFromStream(peStream);

            Type providersType = appAsm.GetType("C9bDownstreamApp.RaviaStyleProviders", throwOnError: true)!;
            var provider = (IStyleProvider)providersType.GetProperty("Default")!.GetValue(null)!;
            Type viewType = appAsm.GetType("C9bDownstreamApp.C9bDownstreamView", throwOnError: true)!;
            var view = (RaviaComponent)Activator.CreateInstance(viewType)!;

            // Verify compiled provider imported Ravia.Controls/* manifests cleanly.
            Assert.True(provider.HasTarget(RaviaControlStyleTargets.Slider));
            Assert.True(provider.HasTarget(RaviaControlStyleTargets.Chip));
            Assert.True(provider.HasTarget(RaviaControlStyleTargets.NumericField));

            using var arena = new FrameArena();
            var host = new ComponentHost();
            host.AttachStyleProvider(provider);
            ComponentId rootId = host.MountRoot(view);
            InteractionSnapshot snap = default;
            RenderHostFrame(arena, host, rootId, 640f, 320f, in snap, InputModality.Pointer);

            // 1. Slider: Class="surface px-5" -> .surface border-width=2 & r=12, global py=4 preserved, local px-5=20 beats global px=8!
            ComponentId sliderId = FindMountedChildId<Slider>(arena, host);
            int sliderRootIdx = FindParentOfKey(arena, sliderId.Value, SliderTrackKey);
            ref readonly ElementNode sliderNode = ref arena.ActiveNodes[sliderRootIdx];
            Assert.Equal(2f, sliderNode.Style.BorderWidth);
            Assert.Equal(Corners.All(12f), sliderNode.Style.BorderRadius);
            Assert.Equal(new Edges(4f, 20f, 4f, 20f), sliderNode.Style.Padding);

            // 2. Chip: Variant="ChipVariant.Outlined" preserved, Class="px-5 border-0" -> exact 20pt horizontal padding (no double padding!) & 0 border!
            ComponentId chipId = FindMountedChildId<Chip>(arena, host);
            Assert.True(host.TryGetComponent(chipId, out RaviaComponent? chipComp));
            var chip = Assert.IsType<Chip>(chipComp);
            Assert.Equal(ChipVariant.Outlined, chip.Variant);
            int chipBodyIdx = FindNodeIndex(arena, chipId.Value, ChipBodyKey);
            int chipRootIdx = FindParentIndex(arena, (uint)chipBodyIdx);
            ref readonly ElementNode chipRoot = ref arena.ActiveNodes[chipRootIdx];
            Assert.Equal(0f, chipRoot.Style.BorderWidth);
            Assert.Equal(0f, chipRoot.Style.Padding.Left);
            Assert.Equal(0f, chipRoot.Style.Padding.Right);
            Assert.Equal(6f, chipRoot.Style.Padding.Top); // global py=6 preserved!
            ref readonly ElementNode chipBody = ref arena.ActiveNodes[chipBodyIdx];
            Assert.Equal(20f, chipBody.Style.Padding.Left); // R1: resolved px-5 lives on interactive body (no dead zone)
            Assert.Equal(20f, chipBody.Style.Padding.Right);
            Assert.Equal(0f, chipBody.Style.Padding.Top); // global PaddingTop masked -> zero double padding!

            // 3. NumericField: global rule + .surface applied cleanly.
            ComponentId nfId = FindMountedChildId<NumericField>(arena, host);
            int nfRootIdx = FindNodeIndex(arena, nfId.Value, NumericRootKey);
            ref readonly ElementNode nfRoot = ref arena.ActiveNodes[nfRootIdx];
            Assert.Equal(2f, nfRoot.Style.BorderWidth);
            Assert.Equal(Corners.All(12f), nfRoot.Style.BorderRadius);
        }
        finally
        {
            appAlc?.Unload();
            compilerAlc.Unload();
        }
    }

    [Fact]
    public void C9b_MF5_FocusRingTouchMinimaAndStructuralSafetyUnderClears_T5()
    {
        // Compact stylesheet aggressively attempting to shrink min-height to 20pt and wipe borders.
        StyleOverride hostileShrink = StyleOverride.Empty
            .WithMinHeight(Dimension.Px(20f))
            .WithMinWidth(Dimension.Px(20f))
            .WithBorderWidth(0f)
            .WithGap(12f)
            .WithPadding(Edges.All(14f))
            .WithOverflow(OverflowMode.Visible);

        StyleRuleEntry[] rules =
        [
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.DataGrid), in hostileShrink),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.Chip), in hostileShrink),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.FilterChip), in hostileShrink),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.RadioButton), in hostileShrink),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.PagerView), in hostileShrink),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.SearchBar), in hostileShrink),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.TagInput), in hostileShrink),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.NumericField), in hostileShrink),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.Slider), in hostileShrink),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.TreeView), in hostileShrink),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.ReorderableList), in hostileShrink),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.InteractiveViewer), in hostileShrink),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.TabBar), StyleOverride.Empty.WithPadding(Edges.Symmetric(8f, 10f))),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.CapabilityView), StyleOverride.Empty.WithLiquidGlass(12f, 0.3f, 0.1f, 0.4f)),
        ];
        ImmutableStyleProvider hostile = ImmutableStyleProvider.Create(DesignSystemId.FromName("Hostile"), "Hostile", rules: rules);

        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var host = new ComponentHost();
        host.AttachStyleProvider(hostile);
        var scene = new SafetyInvariantsScene();
        ComponentId rootId = host.MountRoot(scene);

        // 1. Touch modality enforces >= 44pt minima despite hostile 20pt stylesheet!
        InteractionSnapshot snap = default;
        RenderHostFrame(arena, host, rootId, 800f, 900f, in snap, InputModality.Touch);
        gpu.ComputeLayout(arena);
        host.SyncPostLayoutMetrics(arena);
        RenderHostFrame(arena, host, rootId, 800f, 900f, in snap, InputModality.Touch);
        Assert.True(arena.ActiveNodes[FindParentOfKey(arena, scene.ChipId.Value, ChipBodyKey)].Style.MinHeight.Value >= 44f);
        Assert.True(arena.ActiveNodes[FindNodeIndex(arena, scene.FilterChipId.Value, FilterChipRootKey)].Style.MinHeight.Value >= 44f);
        Assert.True(arena.ActiveNodes[FindNodeIndex(arena, scene.RadioId.Value, RadioRootKey)].Style.MinHeight.Value >= 44f);
        Assert.True(arena.ActiveNodes[FindParentOfKey(arena, scene.SearchBarId.Value, SearchInputKey)].Style.MinHeight.Value >= 44f);
        Assert.True(arena.ActiveNodes[FindParentOfKey(arena, scene.TagInputId.Value, TagInputKey)].Style.MinHeight.Value >= 44f);
        Assert.True(arena.ActiveNodes[FindNodeIndex(arena, scene.NumericId.Value, NumericRootKey)].Style.MinHeight.Value >= 44f);

        // 2. Structural invariants survive hostile stylesheet:
        //    TreeView GapRow == 0f, ReorderableList Padding == Edges.Zero, InteractiveViewer Overflow == Clip,
        //    CapabilityView unavailable suppresses FxPatch.
        ref readonly ElementNode treeScroll = ref arena.ActiveNodes[FindNodeIndex(arena, scene.TreeId.Value, TreeScrollKey)];
        Assert.Equal(0f, arena.ActiveNodes[(int)treeScroll.FirstChildIndex].Style.GapRow);
        ref readonly ElementNode reorderRoot = ref arena.ActiveNodes[FindFirstNodeOfComponent(arena, scene.ReorderId.Value)];
        Assert.Equal(Edges.Zero, reorderRoot.Style.Padding);
        ref readonly ElementNode viewerRoot = ref arena.ActiveNodes[FindFirstNodeOfComponent(arena, scene.ViewerId.Value)];
        Assert.Equal(OverflowMode.Clip, viewerRoot.Style.Overflow);
        int capIdx = FindFirstNodeOfComponent(arena, scene.CapViewId.Value);
        Assert.False(arena.TryGetNodeEffect((uint)capIdx, out NodeEffectExt capEff) && HasBackdropFxKind(arena, in capEff, GpuFxKind.LiquidGlass));

        // TabBar Pill indicator uses resolved root padding (8pt) instead of hardcoded 3pt PillPadPt!
        ref readonly ElementNode tabBarRoot = ref arena.ActiveNodes[FindNodeIndex(arena, scene.TabBarId.Value, TabBarRootKey)];
        Assert.Equal(8f, tabBarRoot.Style.Padding.Top);
        bool foundAlignedIndicator = false;
        for (int i = 0; i < arena.ActiveNodes.Length; i++)
        {
            ref readonly ElementNode n = ref arena.ActiveNodes[i];
            if (n.Style.Position == PositionMode.Absolute && n.Style.Inset.Top == 8f && n.Style.Inset.Bottom == 8f)
            {
                foundAlignedIndicator = true;
                break;
            }
        }

        Assert.True(foundAlignedIndicator, "TabBar Pill indicator must align to resolved rootStyle.Padding.Top/Bottom (8pt).");

        // 3. Keyboard FocusRing survives local border-0 + per-side border-b-2 + Unstyled across ALL root & non-root focus targets!
        AssertRootFocusRing(arena, host, rootId, scene.GridId.Value, GridRootKey, useParentOfFocusKey: false, 1.5f);
        AssertRootFocusRing(arena, host, rootId, scene.ChipId.Value, ChipBodyKey, useParentOfFocusKey: true, 1.5f);
        AssertRootFocusRing(arena, host, rootId, scene.FilterChipId.Value, FilterChipRootKey, useParentOfFocusKey: false, 1.5f);
        AssertRootFocusRing(arena, host, rootId, scene.RadioId.Value, RadioRootKey, useParentOfFocusKey: false, 1.5f);
        AssertRootFocusRing(arena, host, rootId, scene.PagerId.Value, PagerViewportKey, useParentOfFocusKey: false, 2f);
        AssertRootFocusRing(arena, host, rootId, scene.SearchBarId.Value, SearchInputKey, useParentOfFocusKey: true, 1.5f);
        AssertRootFocusRing(arena, host, rootId, scene.TagInputId.Value, TagInputKey, useParentOfFocusKey: true, 1.5f);

        // Non-root focus rings: Slider thumb + NumericField inner input & steppers survive Unstyled + border-0!
        var focusSlider = new InteractionSnapshot(focusedComponentId: scene.SliderId.Value, focusedStableKey: SliderTrackKey, isKeyboardFocus: true);
        RenderHostFrame(arena, host, rootId, 800f, 900f, in focusSlider, InputModality.Pointer);
        int sliderHitIdx = FindNodeIndex(arena, scene.SliderId.Value, SliderTrackKey);
        uint sliderTrackIdx = arena.ActiveNodes[sliderHitIdx].FirstChildIndex;
        uint sliderThumbIdx = arena.ActiveNodes[(int)sliderTrackIdx].NextSiblingIndex;
        Assert.NotEqual(ElementNode.NoneIndex, sliderThumbIdx);
        ref readonly ElementNode sliderThumb = ref arena.ActiveNodes[(int)sliderThumbIdx];
        Assert.Equal(2.5f, sliderThumb.Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), sliderThumb.Style.BorderColor);

        var focusNfInput = new InteractionSnapshot(focusedComponentId: scene.NumericId.Value, focusedStableKey: NumericInputKey, isKeyboardFocus: true);
        RenderHostFrame(arena, host, rootId, 800f, 900f, in focusNfInput, InputModality.Pointer);
        ref readonly ElementNode nfInput = ref arena.ActiveNodes[FindNodeIndex(arena, scene.NumericId.Value, NumericInputKey)];
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), nfInput.Style.ShadowColor);
        Assert.Equal(2f, nfInput.Style.ShadowSpread);

        var focusNfInc = new InteractionSnapshot(focusedComponentId: scene.NumericId.Value, focusedStableKey: NumericIncBtnKey, isKeyboardFocus: true);
        RenderHostFrame(arena, host, rootId, 800f, 900f, in focusNfInc, InputModality.Pointer);
        ref readonly ElementNode nfInc = ref arena.ActiveNodes[FindNodeIndex(arena, scene.NumericId.Value, NumericIncBtnKey)];
        Assert.Equal(2f, nfInc.Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), nfInc.Style.BorderColor);
    }

    [Fact]
    public void C9b_MF6_TypographyPropagationVisualEffectSlotDisciplineAndAlpha5Parity()
    {
        StyleOverride typo = StyleOverride.Empty
            .WithFontSize(17f)
            .WithFontWeight(700)
            .WithLineHeight(1.4f)
            .WithTextColor(ColorToken.FromTheme(ThemeColorId.Accent))
            .WithLetterSpacing(1.25f);

        // 1. Typography propagation (strictly masked!) + NodeExt letter-spacing across all text-bearing controls.
        using (var arena = new FrameArena())
        {
            var host = new ComponentHost();
            var scene = new TypographyScene { TypoOverride = typo };
            ComponentId rootId = host.MountRoot(scene);
            InteractionSnapshot snap = default;
            RenderHostFrame(arena, host, rootId, 800f, 700f, in snap, InputModality.Pointer);

            AssertTextPropagated(arena, scene.ChipId.Value, "ChipTxt", 17f, 700, 1.4f, ThemeColorId.Accent, 1.25f);
            AssertTextPropagated(arena, scene.FilterChipId.Value, "FilterTxt", 17f, 700, 1.4f, ThemeColorId.Accent, 1.25f);
            AssertTextPropagated(arena, scene.CheckboxId.Value, "CheckTxt", 17f, 700, 1.4f, ThemeColorId.Accent, 1.25f);
            AssertTextPropagated(arena, scene.SwitchId.Value, "SwitchTxt", 17f, 700, 1.4f, ThemeColorId.Accent, 1.25f);
            AssertTextPropagated(arena, scene.RadioId.Value, "RadioLbl", 17f, 700, 1.4f, ThemeColorId.Accent, 1.25f);
            AssertTextPropagated(arena, scene.RadioId.Value, "RadioDesc", 17f, 700, 1.4f, ThemeColorId.Accent, 1.25f);
            AssertTextPropagated(arena, scene.ValidationId.Value, "ErrMsg", 17f, 700, 1.4f, ThemeColorId.Accent, 1.25f);
            AssertTextPropagated(arena, scene.ConfirmId.Value, "ConfirmBody", 17f, 700, 1.4f, ThemeColorId.Accent, 1.25f);
            AssertTextPropagated(arena, scene.SliderId.Value, "42", 17f, 700, 1.4f, ThemeColorId.Accent, 1.25f);

            // NumericField input, SearchBar input, TagInput input.
            int nfInIdx = FindNodeIndex(arena, scene.NumericId.Value, NumericInputKey);
            ref readonly ElementNode nfIn = ref arena.ActiveNodes[nfInIdx];
            Assert.Equal(17f, nfIn.Style.FontSize);
            Assert.Equal(700, nfIn.Style.FontWeight);
            Assert.Equal(1.4f, nfIn.Style.LineHeight);
            Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), nfIn.Style.TextColor);
            Assert.True(arena.TryGetNodeExt((uint)nfInIdx, out NodeExt nfExt));
            Assert.Equal(1.25f, nfExt.LetterSpacingPx);

            int sbInIdx = FindNodeIndex(arena, scene.SearchBarId.Value, SearchInputKey);
            ref readonly ElementNode sbIn = ref arena.ActiveNodes[sbInIdx];
            Assert.Equal(17f, sbIn.Style.FontSize);
            Assert.Equal(700, sbIn.Style.FontWeight);
            Assert.Equal(1.4f, sbIn.Style.LineHeight);
            Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), sbIn.Style.TextColor);
            Assert.True(arena.TryGetNodeExt((uint)sbInIdx, out NodeExt sbExt));
            Assert.Equal(1.25f, sbExt.LetterSpacingPx);

            int tagInIdx = FindNodeIndex(arena, scene.TagInputId.Value, TagInputKey);
            ref readonly ElementNode tagIn = ref arena.ActiveNodes[tagInIdx];
            Assert.Equal(17f, tagIn.Style.FontSize);
            Assert.Equal(700, tagIn.Style.FontWeight);
            Assert.Equal(1.4f, tagIn.Style.LineHeight);
            Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), tagIn.Style.TextColor);
            Assert.True(arena.TryGetNodeExt((uint)tagInIdx, out NodeExt tagExt));
            Assert.Equal(1.25f, tagExt.LetterSpacingPx);

            // Strictly masked check: when only FontSize is set on ValidationMessage, default weight (500), line-height (0), & Danger TextColor are preserved!
            scene.TypoOverride = StyleOverride.Empty.WithFontSize(16f);
            scene.MarkDirty();
            RenderHostFrame(arena, host, rootId, 800f, 700f, in snap, InputModality.Pointer);
            AssertTextPropagated(arena, scene.ValidationId.Value, "ErrMsg", 16f, 500, 0f, ThemeColorId.Danger, expectedLetterSpacing: null);
        }

        // 1b. Chip padding parity regression (default non-removable, default removable, px-5, py-3, and Unstyled):
        using (var arena = new FrameArena())
        {
            var host = new ComponentHost();
            var chipScene = new ChipPaddingRegressionScene();
            ComponentId chipRootId = host.MountRoot(chipScene);
            InteractionSnapshot snap = default;
            RenderHostFrame(arena, host, chipRootId, 600f, 300f, in snap, InputModality.Pointer);

            int defaultBodyIdx = FindNodeIndex(arena, chipScene.DefaultChipId.Value, ChipBodyKey);
            Assert.Equal(Edges.Zero, arena.ActiveNodes[FindParentIndex(arena, (uint)defaultBodyIdx)].Style.Padding);
            Assert.Equal(new Edges(4f, 12f, 4f, 12f), arena.ActiveNodes[defaultBodyIdx].Style.Padding);

            int remBodyIdx = FindNodeIndex(arena, chipScene.RemovableChipId.Value, ChipBodyKey);
            Assert.Equal(new Edges(0f, 4f, 0f, 0f), arena.ActiveNodes[FindParentIndex(arena, (uint)remBodyIdx)].Style.Padding);
            Assert.Equal(new Edges(4f, 6f, 4f, 12f), arena.ActiveNodes[remBodyIdx].Style.Padding);

            int px5BodyIdx = FindNodeIndex(arena, chipScene.Px5ChipId.Value, ChipBodyKey);
            Assert.Equal(Edges.Zero, arena.ActiveNodes[FindParentIndex(arena, (uint)px5BodyIdx)].Style.Padding);
            Assert.Equal(new Edges(4f, 20f, 4f, 20f), arena.ActiveNodes[px5BodyIdx].Style.Padding);

            int py3BodyIdx = FindNodeIndex(arena, chipScene.Py3ChipId.Value, ChipBodyKey);
            Assert.Equal(new Edges(12f, 0f, 12f, 0f), arena.ActiveNodes[FindParentIndex(arena, (uint)py3BodyIdx)].Style.Padding);
            Assert.Equal(new Edges(0f, 12f, 0f, 12f), arena.ActiveNodes[py3BodyIdx].Style.Padding);

            int unstyledBodyIdx = FindNodeIndex(arena, chipScene.UnstyledChipId.Value, ChipBodyKey);
            Assert.Equal(Edges.Zero, arena.ActiveNodes[FindParentIndex(arena, (uint)unstyledBodyIdx)].Style.Padding);
            Assert.Equal(Edges.Zero, arena.ActiveNodes[unstyledBodyIdx].Style.Padding);
        }

        // 2. Zero orphaned/duplicate VisualEffect arena slots across Disabled controls, idle Spinner, translating BottomSheet, & sliding NavigationDrawer!
        using (var arena = new FrameArena())
        {
            var host = new ComponentHost();
            var scene = new VisualEffectDisciplineScene();
            ComponentId rootId = host.MountRoot(scene);
            InteractionSnapshot snap = default;

            // Frame 0: NavigationDrawer mounts open (spring=1f); Frame 1: close it (target=0f);
            // Tick 16ms -> Frame 2: slide spring is mid-flight (|translateX| > 0.1f) while composing resolved 0.92 opacity!
            scene.DrawerOpen = true;
            RenderHostFrame(arena, host, rootId, 800f, 600f, in snap, InputModality.Pointer);
            scene.DrawerOpen = false;
            scene.MarkDirty();
            RenderHostFrame(arena, host, rootId, 800f, 600f, in snap, InputModality.Pointer);
            _ = host.Animations.Step(1f / 60f, host);
            RenderHostFrame(arena, host, rootId, 800f, 600f, in snap, InputModality.Pointer);

            // Every allocated VisualEffect slot in arena.ActiveVisualEffects must be referenced by a live node (0 orphaned/leaked slots!).
            var referencedSlots = new HashSet<uint>();
            ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
            for (int i = 0; i < nodes.Length; i++)
            {
                if (nodes[i].Style.VisualEffectIndex > 0)
                {
                    referencedSlots.Add(nodes[i].Style.VisualEffectIndex);
                }
            }

            Assert.Equal(arena.ActiveVisualEffects.Length, referencedSlots.Count);

            ref readonly ElementNode disabledNf = ref arena.ActiveNodes[FindNodeIndex(arena, scene.NumericId.Value, NumericRootKey)];
            Assert.True(disabledNf.Style.VisualEffectIndex > 0u);
            float actualOpacity = arena.ActiveVisualEffects[(int)disabledNf.Style.VisualEffectIndex - 1].Opacity;
            Assert.Equal(0.95f * 0.55f, actualOpacity, precision: 3);

            // Idle Spinner (Active = false) composes 0.90 * 0.35 = 0.315 in a single slot!
            ref readonly ElementNode idleSpinner = ref arena.ActiveNodes[FindFirstNodeOfComponent(arena, scene.SpinnerId.Value)];
            Assert.True(idleSpinner.Style.VisualEffectIndex > 0u);
            float spinnerOpacity = arena.ActiveVisualEffects[(int)idleSpinner.Style.VisualEffectIndex - 1].Opacity;
            Assert.Equal(0.90f * 0.35f, spinnerOpacity, precision: 3);

            // Translating BottomSheet & sliding NavigationDrawer each compose translate + resolved opacity in a single slot (0 orphans)!
            bool foundSheetFx = false;
            bool foundDrawerFx = false;
            for (int i = 0; i < nodes.Length; i++)
            {
                if (nodes[i].Style.VisualEffectIndex == 0u)
                {
                    continue;
                }

                ref readonly VisualEffect fx = ref arena.ActiveVisualEffects[(int)nodes[i].Style.VisualEffectIndex - 1];
                if (MathF.Abs(fx.TranslateY) > 0.1f && MathF.Abs(fx.Opacity - 0.94f) < 0.01f)
                {
                    foundSheetFx = true;
                }

                if (MathF.Abs(fx.TranslateX) > 0.1f && MathF.Abs(fx.Opacity - 0.92f) < 0.01f)
                {
                    foundDrawerFx = true;
                }
            }

            Assert.True(foundSheetFx, "Expected BottomSheet to compose translateY + 0.94 opacity in a single VisualEffect slot.");
            Assert.True(foundDrawerFx, "Expected NavigationDrawer to compose translateX + 0.92 opacity in a single VisualEffect slot.");
        }
    }

    // ── Helpers & Scenes ─────────────────────────────────────────────────────────────────────

    private static string StripGenericArity(string name)
    {
        int idx = name.IndexOf('`');
        return idx >= 0 ? name[..idx] : name;
    }

    private static RaviaComponent InstantiateControl(Type type)
    {
        Type concrete = type.IsGenericTypeDefinition
            ? type.MakeGenericType(Enumerable.Repeat(typeof(string), type.GetGenericArguments().Length).ToArray())
            : type;
        return (RaviaComponent)(Activator.CreateInstance(concrete)
            ?? throw new InvalidOperationException($"Failed to instantiate {concrete.FullName}."));
    }

    private static void AssertParameterProperty(Type type, string name, Type expectedType)
    {
        PropertyInfo? prop = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
        Assert.NotNull(prop);
        Assert.Equal(expectedType, prop.PropertyType);
        Assert.NotNull(prop.GetCustomAttribute<ParameterAttribute>());
    }

    private static void RenderHostFrame(
        FrameArena arena,
        ComponentHost host,
        ComponentId rootId,
        float w,
        float h,
        in InteractionSnapshot snap,
        InputModality modality)
    {
        host.BeginRenderFrame();
        FrameBuilder fb = arena.BeginFrame(w, h, 1f, in snap, host, modality);
        host.RenderRoot(ref fb, rootId);
        host.PruneUnvisitedChildren();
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

        throw new Xunit.Sdk.XunitException($"Node not found for ComponentId={componentId}, StableKey=0x{stableKey:X8}.");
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

    private static int FindParentOfKey(FrameArena arena, uint componentId, uint childStableKey)
    {
        int childIdx = FindNodeIndex(arena, componentId, childStableKey);
        return FindParentIndex(arena, (uint)childIdx);
    }

    private static int FindFirstNodeOfComponent(FrameArena arena, uint componentId)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].ComponentId == componentId)
            {
                return i;
            }
        }

        throw new Xunit.Sdk.XunitException($"No nodes found for ComponentId={componentId}.");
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

    private static void AssertRootFocusRing(
        FrameArena arena,
        ComponentHost host,
        ComponentId rootId,
        uint componentId,
        uint focusKey,
        bool useParentOfFocusKey,
        float minWidth)
    {
        var snap = new InteractionSnapshot(focusedComponentId: componentId, focusedStableKey: focusKey, isKeyboardFocus: true);
        RenderHostFrame(arena, host, rootId, 800f, 900f, in snap, InputModality.Pointer);
        int nodeIdx = useParentOfFocusKey
            ? FindParentOfKey(arena, componentId, focusKey)
            : FindNodeIndex(arena, componentId, focusKey);
        ref readonly ElementNode node = ref arena.ActiveNodes[nodeIdx];
        Assert.True(node.Style.BorderWidth >= minWidth, $"Expected focus ring >= {minWidth}pt on comp={componentId}, got {node.Style.BorderWidth}.");
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), node.Style.BorderColor);
        Assert.False(
            arena.TryGetNodeLayoutExt((uint)nodeIdx, out NodeLayoutExt layoutExt) && layoutExt.HasPerSideBorders,
            $"Per-side borders must be cleared when focus ring is active on comp={componentId}.");
    }

    private static void AssertTextPropagated(
        FrameArena arena,
        uint componentId,
        string expectedText,
        float expectedFontSize,
        int expectedWeight,
        float expectedLineHeight,
        ThemeColorId expectedColor,
        float? expectedLetterSpacing)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            ref readonly ElementNode n = ref nodes[i];
            if (n.Kind != ElementKind.Text || n.TextUtf8Length == 0u)
            {
                continue;
            }

            string text = System.Text.Encoding.UTF8.GetString(arena.ActiveUtf8Bytes.Slice((int)n.TextUtf8Offset, (int)n.TextUtf8Length));
            if (!string.Equals(text, expectedText, StringComparison.Ordinal))
            {
                continue;
            }

            Assert.Equal(expectedFontSize, n.Style.FontSize);
            Assert.Equal(expectedWeight, n.Style.FontWeight);
            Assert.Equal(expectedLineHeight, n.Style.LineHeight);
            Assert.Equal(ColorToken.FromTheme(expectedColor), n.Style.TextColor);
            if (expectedLetterSpacing.HasValue)
            {
                Assert.True(arena.TryGetNodeExt((uint)i, out NodeExt ext), $"Expected NodeExt letter-spacing on '{expectedText}' (comp={componentId}).");
                Assert.Equal(expectedLetterSpacing.Value, ext.LetterSpacingPx);
            }

            return;
        }

        throw new Xunit.Sdk.XunitException($"Text node '{expectedText}' not found for component {componentId}.");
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

        foreach (Assembly asm in new[] { typeof(ComponentHost).Assembly, typeof(Slider).Assembly })
        {
            if (!string.IsNullOrEmpty(asm.Location) && seen.Add(asm.Location))
            {
                refs.Add(MetadataReference.CreateFromFile(asm.Location));
            }
        }

        return refs;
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

    private sealed class SafetyInvariantsScene : RaviaComponent
    {
        private static readonly float[] s_colWidths = [100f, 100f];
        private static readonly string[] s_items = ["A", "B"];
        private static readonly TabItem[] s_tabs = [new("t1", "Tab 1"), new("t2", "Tab 2")];

        private static readonly StyleOverride s_clearAndPerSide = StyleOverride.Merge(
            StyleOverride.Empty.WithBorderWidth(0f),
            StyleOverride.Empty.WithBorderBottom(2f));

        public ComponentId GridId { get; private set; }
        public ComponentId ChipId { get; private set; }
        public ComponentId FilterChipId { get; private set; }
        public ComponentId RadioId { get; private set; }
        public ComponentId PagerId { get; private set; }
        public ComponentId SearchBarId { get; private set; }
        public ComponentId TagInputId { get; private set; }
        public ComponentId SliderId { get; private set; }
        public ComponentId NumericId { get; private set; }
        public ComponentId TreeId { get; private set; }
        public ComponentId ReorderId { get; private set; }
        public ComponentId ViewerId { get; private set; }
        public ComponentId TabBarId { get; private set; }
        public ComponentId CapViewId { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style col = Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Percent(100f), GapRow = 6f };
            _ = b.OpenCol(in col);

            if (!b.TryGetChild(selfId, 1u, 1u, out DataGrid? dg, out ComponentId dgId))
            {
                dg = new DataGrid { RowCount = 2, ColumnCount = 2, ColumnWidths = s_colWidths, Style = StyleOverride.Merge(s_clearAndPerSide, StyleOverride.Empty.WithHeight(Dimension.Px(120f))) };
                dgId = b.MountChild(selfId, 1u, 1u, dg);
            }

            GridId = dgId;
            b.RenderChild(dg, dgId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 2u, 1u, out Chip? ch, out ComponentId chId))
            {
                ch = new Chip { Label = "FocusChip", OnClick = new RaviaCallback(this, static _ => { }), Style = s_clearAndPerSide, Unstyled = true };
                chId = b.MountChild(selfId, 2u, 1u, ch);
            }

            ChipId = chId;
            b.RenderChild(ch, chId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 3u, 1u, out FilterChip? fc, out ComponentId fcId))
            {
                fc = new FilterChip { Label = "FocusFilter", Style = s_clearAndPerSide, Unstyled = true };
                fcId = b.MountChild(selfId, 3u, 1u, fc);
            }

            FilterChipId = fcId;
            b.RenderChild(fc, fcId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 4u, 1u, out RadioButton<string>? rb, out ComponentId rbId))
            {
                rb = new RadioButton<string> { Value = "a", Label = "Radio", Style = s_clearAndPerSide, Unstyled = true };
                rbId = b.MountChild(selfId, 4u, 1u, rb);
            }

            RadioId = rbId;
            b.RenderChild(rb, rbId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 5u, 1u, out PagerView? pv, out ComponentId pvId))
            {
                pv = new PagerView { PageCount = 2, Style = s_clearAndPerSide, Unstyled = true };
                pvId = b.MountChild(selfId, 5u, 1u, pv);
            }

            PagerId = pvId;
            b.RenderChild(pv, pvId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 6u, 1u, out SearchBar? sb, out ComponentId sbId))
            {
                sb = new SearchBar { Style = s_clearAndPerSide, Unstyled = true };
                sbId = b.MountChild(selfId, 6u, 1u, sb);
            }

            SearchBarId = sbId;
            b.RenderChild(sb, sbId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 7u, 1u, out TagInput? ti, out ComponentId tiId))
            {
                ti = new TagInput { Style = s_clearAndPerSide, Unstyled = true };
                tiId = b.MountChild(selfId, 7u, 1u, ti);
            }

            TagInputId = tiId;
            b.RenderChild(ti, tiId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 8u, 1u, out Slider? sl, out ComponentId slId))
            {
                sl = new Slider { Value = 50, Style = s_clearAndPerSide, Unstyled = true };
                slId = b.MountChild(selfId, 8u, 1u, sl);
            }

            SliderId = slId;
            b.RenderChild(sl, slId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 9u, 1u, out NumericField? nf, out ComponentId nfId))
            {
                nf = new NumericField { Value = 10, ShowSteppers = true, Style = s_clearAndPerSide, Unstyled = true };
                nfId = b.MountChild(selfId, 9u, 1u, nf);
            }

            NumericId = nfId;
            b.RenderChild(nf, nfId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 10u, 1u, out TreeView<string>? tv, out ComponentId tvId))
            {
                tv = new TreeView<string> { Items = s_items, KeySelector = static s => s, ItemTextSelector = static s => s };
                tvId = b.MountChild(selfId, 10u, 1u, tv);
            }

            TreeId = tvId;
            b.RenderChild(tv, tvId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 11u, 1u, out ReorderableList<string>? rl, out ComponentId rlId))
            {
                rl = new ReorderableList<string> { Items = s_items, KeySelector = static s => s };
                rlId = b.MountChild(selfId, 11u, 1u, rl);
            }

            ReorderId = rlId;
            b.RenderChild(rl, rlId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 12u, 1u, out InteractiveViewer? iv, out ComponentId ivId))
            {
                iv = new InteractiveViewer();
                ivId = b.MountChild(selfId, 12u, 1u, iv);
            }

            ViewerId = ivId;
            b.RenderChild(iv, ivId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 13u, 1u, out TabBar? tb, out ComponentId tbId))
            {
                tb = new TabBar { Items = s_tabs, SelectedId = "t1", Variant = TabBarVariant.Pill };
                tbId = b.MountChild(selfId, 13u, 1u, tb);
            }

            TabBarId = tbId;
            b.RenderChild(tb, tbId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 14u, 1u, out CapabilityView? cv, out ComponentId cvId))
            {
                cv = new CapabilityView { RequiredCapabilities = RenderCapabilities.LiquidGlass, Unavailable = true, Title = "Glass" };
                cvId = b.MountChild(selfId, 14u, 1u, cv);
            }

            CapViewId = cvId;
            b.RenderChild(cv, cvId, paramsChanged: true);

            b.CloseCol();
        }
    }

    private sealed class TypographyScene : RaviaComponent
    {
        public StyleOverride TypoOverride { get; set; }
        public ComponentId ChipId { get; private set; }
        public ComponentId FilterChipId { get; private set; }
        public ComponentId CheckboxId { get; private set; }
        public ComponentId SwitchId { get; private set; }
        public ComponentId RadioId { get; private set; }
        public ComponentId ValidationId { get; private set; }
        public ComponentId ConfirmId { get; private set; }
        public ComponentId NumericId { get; private set; }
        public ComponentId SearchBarId { get; private set; }
        public ComponentId TagInputId { get; private set; }
        public ComponentId SliderId { get; private set; }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style col = Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Percent(100f), GapRow = 6f };
            _ = b.OpenCol(in col);

            if (!b.TryGetChild(selfId, 1u, 1u, out Chip? ch, out ComponentId chId))
            {
                ch = new Chip { Label = "ChipTxt" };
                chId = b.MountChild(selfId, 1u, 1u, ch);
            }

            ch.Style = TypoOverride;
            ChipId = chId;
            b.RenderChild(ch, chId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 2u, 1u, out FilterChip? fc, out ComponentId fcId))
            {
                fc = new FilterChip { Label = "FilterTxt" };
                fcId = b.MountChild(selfId, 2u, 1u, fc);
            }

            fc.Style = TypoOverride;
            FilterChipId = fcId;
            b.RenderChild(fc, fcId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 3u, 1u, out Checkbox? cb, out ComponentId cbId))
            {
                cb = new Checkbox { Label = "CheckTxt" };
                cbId = b.MountChild(selfId, 3u, 1u, cb);
            }

            cb.Style = TypoOverride;
            CheckboxId = cbId;
            b.RenderChild(cb, cbId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 4u, 1u, out Switch? sw, out ComponentId swId))
            {
                sw = new Switch { Label = "SwitchTxt" };
                swId = b.MountChild(selfId, 4u, 1u, sw);
            }

            sw.Style = TypoOverride;
            SwitchId = swId;
            b.RenderChild(sw, swId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 5u, 1u, out RadioButton<string>? rb, out ComponentId rbId))
            {
                rb = new RadioButton<string> { Value = "r", Label = "RadioLbl", Description = "RadioDesc" };
                rbId = b.MountChild(selfId, 5u, 1u, rb);
            }

            rb.Style = TypoOverride;
            RadioId = rbId;
            b.RenderChild(rb, rbId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 6u, 1u, out ValidationMessage? vm, out ComponentId vmId))
            {
                var formCtx = new FormContext();
                formCtx.SetError("f", "ErrMsg");
                vm = new ValidationMessage { Context = formCtx, Field = "f", OnlyWhenTouchedOrSubmitted = false };
                vmId = b.MountChild(selfId, 6u, 1u, vm);
            }

            vm.Style = TypoOverride;
            ValidationId = vmId;
            b.RenderChild(vm, vmId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 7u, 1u, out ConfirmDialog? cd, out ComponentId cdId))
            {
                cd = new ConfirmDialog { Options = new ConfirmDialogOptions("Confirm", "ConfirmBody") };
                cdId = b.MountChild(selfId, 7u, 1u, cd);
            }

            cd.Style = TypoOverride;
            ConfirmId = cdId;
            b.RenderChild(cd, cdId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 8u, 1u, out NumericField? nf, out ComponentId nfId))
            {
                nf = new NumericField { Value = 5 };
                nfId = b.MountChild(selfId, 8u, 1u, nf);
            }

            nf.Style = TypoOverride;
            NumericId = nfId;
            b.RenderChild(nf, nfId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 9u, 1u, out SearchBar? sb, out ComponentId sbId))
            {
                sb = new SearchBar();
                sbId = b.MountChild(selfId, 9u, 1u, sb);
            }

            sb.Style = TypoOverride;
            SearchBarId = sbId;
            b.RenderChild(sb, sbId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 10u, 1u, out TagInput? ti, out ComponentId tiId))
            {
                ti = new TagInput();
                tiId = b.MountChild(selfId, 10u, 1u, ti);
            }

            ti.Style = TypoOverride;
            TagInputId = tiId;
            b.RenderChild(ti, tiId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 11u, 1u, out Slider? sl, out ComponentId slId))
            {
                sl = new Slider { Value = 42.0, ShowValueLabel = true, ValueFormat = "F0" };
                slId = b.MountChild(selfId, 11u, 1u, sl);
            }

            sl.Style = TypoOverride;
            SliderId = slId;
            b.RenderChild(sl, slId, paramsChanged: true);

            b.CloseCol();
        }
    }

    private sealed class ChipPaddingRegressionScene : RaviaComponent
    {
        public ComponentId DefaultChipId { get; private set; }
        public ComponentId RemovableChipId { get; private set; }
        public ComponentId Px5ChipId { get; private set; }
        public ComponentId Py3ChipId { get; private set; }
        public ComponentId UnstyledChipId { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style col = Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Percent(100f), GapRow = 6f };
            _ = b.OpenCol(in col);

            if (!b.TryGetChild(selfId, 1u, 1u, out Chip? defChip, out ComponentId defId))
            {
                defChip = new Chip { Label = "Def" };
                defId = b.MountChild(selfId, 1u, 1u, defChip);
            }

            DefaultChipId = defId;
            b.RenderChild(defChip, defId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 2u, 1u, out Chip? remChip, out ComponentId remId))
            {
                remChip = new Chip { Label = "Rem", Removable = true };
                remId = b.MountChild(selfId, 2u, 1u, remChip);
            }

            RemovableChipId = remId;
            b.RenderChild(remChip, remId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 3u, 1u, out Chip? px5Chip, out ComponentId px5Id))
            {
                px5Chip = new Chip { Label = "Px5", Style = M16FakeStyleProviders.PaddingX(20f) };
                px5Id = b.MountChild(selfId, 3u, 1u, px5Chip);
            }

            Px5ChipId = px5Id;
            b.RenderChild(px5Chip, px5Id, paramsChanged: true);

            if (!b.TryGetChild(selfId, 4u, 1u, out Chip? py3Chip, out ComponentId py3Id))
            {
                py3Chip = new Chip { Label = "Py3", Style = M16FakeStyleProviders.PaddingY(12f) };
                py3Id = b.MountChild(selfId, 4u, 1u, py3Chip);
            }

            Py3ChipId = py3Id;
            b.RenderChild(py3Chip, py3Id, paramsChanged: true);

            if (!b.TryGetChild(selfId, 5u, 1u, out Chip? unstyledChip, out ComponentId unstyledId))
            {
                unstyledChip = new Chip { Label = "Bare", Removable = true, Unstyled = true };
                unstyledId = b.MountChild(selfId, 5u, 1u, unstyledChip);
            }

            UnstyledChipId = unstyledId;
            b.RenderChild(unstyledChip, unstyledId, paramsChanged: true);

            b.CloseCol();
        }
    }

    private sealed class VisualEffectDisciplineScene : RaviaComponent
    {
        public bool DrawerOpen { get; set; }
        public ComponentId NumericId { get; private set; }
        public ComponentId SpinnerId { get; private set; }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style col = Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Percent(100f), GapRow = 8f };
            _ = b.OpenCol(in col);

            if (!b.TryGetChild(selfId, 1u, 1u, out NumericField? nf, out ComponentId nfId))
            {
                nf = new NumericField { Value = 5, Disabled = true, Style = StyleOverride.Empty.WithOpacity(0.95f) };
                nfId = b.MountChild(selfId, 1u, 1u, nf);
            }

            NumericId = nfId;
            b.RenderChild(nf, nfId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 2u, 1u, out Slider? sl, out ComponentId slId))
            {
                sl = new Slider { Value = 50, Disabled = true, Style = StyleOverride.Empty.WithOpacity(0.90f) };
                slId = b.MountChild(selfId, 2u, 1u, sl);
            }

            b.RenderChild(sl, slId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 3u, 1u, out Chip? ch, out ComponentId chId))
            {
                ch = new Chip { Label = "DimChip", Disabled = true, Style = StyleOverride.Empty.WithOpacity(0.85f) };
                chId = b.MountChild(selfId, 3u, 1u, ch);
            }

            b.RenderChild(ch, chId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 4u, 1u, out Spinner? sp, out ComponentId spId))
            {
                sp = new Spinner { Active = false, Style = StyleOverride.Empty.WithOpacity(0.90f) };
                spId = b.MountChild(selfId, 4u, 1u, sp);
            }

            SpinnerId = spId;
            b.RenderChild(sp, spId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 5u, 1u, out BottomSheet? bs, out ComponentId bsId))
            {
                bs = new BottomSheet { IsVisible = true, Style = StyleOverride.Empty.WithOpacity(0.94f) };
                bsId = b.MountChild(selfId, 5u, 1u, bs);
            }

            b.RenderChild(bs, bsId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 6u, 1u, out NavigationDrawer? nd, out ComponentId ndId))
            {
                nd = new NavigationDrawer { IsOpen = DrawerOpen, Style = StyleOverride.Empty.WithOpacity(0.92f) };
                ndId = b.MountChild(selfId, 6u, 1u, nd);
            }

            nd.IsOpen = DrawerOpen;
            b.RenderChild(nd, ndId, paramsChanged: true);

            b.CloseCol();
        }
    }
}
