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
    private const uint SelectTriggerKey = 0x5345_4C54u;
    private const uint ComboTriggerKey = 0x4342_5452u;
    private const uint DateTriggerKey = 0x4454_5054u;
    private const uint ColorTriggerKey = 0x4350_5452u;
    private const uint AccordionHeaderKey = 0x4149_4844u; // 'AIHD'
    private const uint PagerViewportKey = 0x5047_5256u; // 'PGRV'
    private const uint TabBarRootKey = 0x5441_4254u; // 'TABT'
    private const uint CalendarRootKey = 0x4341_4C52u; // 'CALR'
    private const uint TimeSelectorRootKey = 0x544D_534Cu; // 'TMSL'
    private const uint TimeTriggerKey = 0x544D_5054u; // 'TMPT'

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

        string compilerDllPath = FindCompilerAssemblyPath();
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
    public void C9b_MF3_PrecedenceInteractiveConditionsAndEffectClears_T2()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.AttachStyleProvider(LaneCControlStyleProviders.Glass);
        var scene = new PrecedenceAndEffectsScene();
        ComponentId rootId = host.MountRoot(scene);
        InteractionSnapshot snap = default;

        // 1. Glass base applied: NumericField has LiquidGlass + InnerShadow, plus automatic BackdropFallbackColor with BackdropFallbackSolid == false!
        RenderHostFrame(arena, host, rootId, 800f, 480f, in snap, InputModality.Pointer);
        int nfIdx = FindNodeIndex(arena, scene.NumericId.Value, NumericRootKey);
        Assert.True(arena.TryGetNodeEffect((uint)nfIdx, out NodeEffectExt nfEff));
        Assert.True(HasBackdropFxKind(arena, in nfEff, GpuFxKind.LiquidGlass));
        Assert.True(nfEff.InnerShadowCount > 0);
        Assert.True(nfEff.BackdropFallbackColor.IsVisible);
        Assert.False(
            (nfEff.Flags & NodeEffectFlags.BackdropFallbackSolid) != 0,
            "Capable GPUs must NOT have BackdropFallbackSolid forced true by ControlRootStyleHelper.");

        // 2. Local backdrop-glass-none clears LiquidGlass ONLY while keeping InnerShadow & border!
        scene.NumericStyle = StyleOverride.Empty.ClearBackdropGlass();
        scene.MarkDirty();
        RenderHostFrame(arena, host, rootId, 800f, 480f, in snap, InputModality.Pointer);
        int nfNoGlassIdx = FindNodeIndex(arena, scene.NumericId.Value, NumericRootKey);
        ref readonly ElementNode nfNoGlass = ref arena.ActiveNodes[nfNoGlassIdx];
        Assert.True(arena.TryGetNodeEffect((uint)nfNoGlassIdx, out NodeEffectExt nfNoGlassEff));
        Assert.False(HasBackdropFxKind(arena, in nfNoGlassEff, GpuFxKind.LiquidGlass));
        Assert.True(nfNoGlassEff.InnerShadowCount > 0);
        Assert.Equal(1f, nfNoGlass.Style.BorderWidth);

        // 3. Local shadow-inner-none clears InnerShadow ONLY while keeping LiquidGlass!
        scene.NumericStyle = StyleOverride.Empty.ClearInnerShadow();
        scene.MarkDirty();
        RenderHostFrame(arena, host, rootId, 800f, 480f, in snap, InputModality.Pointer);
        int nfNoShadowIdx = FindNodeIndex(arena, scene.NumericId.Value, NumericRootKey);
        Assert.True(arena.TryGetNodeEffect((uint)nfNoShadowIdx, out NodeEffectExt nfNoShadowEff));
        Assert.True(HasBackdropFxKind(arena, in nfNoShadowEff, GpuFxKind.LiquidGlass));
        Assert.Equal(0, nfNoShadowEff.InnerShadowCount);

        // 3b. Local border-0 on NumericField clears BorderWidth ONLY while keeping Background, Radius, LiquidGlass, & InnerShadow!
        scene.NumericStyle = StyleOverride.Empty.WithBorderWidth(0f);
        scene.MarkDirty();
        RenderHostFrame(arena, host, rootId, 800f, 480f, in snap, InputModality.Pointer);
        int nfBorder0Idx = FindNodeIndex(arena, scene.NumericId.Value, NumericRootKey);
        ref readonly ElementNode nfBorder0 = ref arena.ActiveNodes[nfBorder0Idx];
        Assert.Equal(0f, nfBorder0.Style.BorderWidth);
        Assert.Equal(ColorToken.FromThemeOpacity(ThemeColorId.Surface, 26), nfBorder0.Style.Background);
        Assert.Equal(Corners.All(12f), nfBorder0.Style.BorderRadius);
        Assert.True(arena.TryGetNodeEffect((uint)nfBorder0Idx, out NodeEffectExt nfBorder0Eff));
        Assert.True(HasBackdropFxKind(arena, in nfBorder0Eff, GpuFxKind.LiquidGlass));
        Assert.True(nfBorder0Eff.InnerShadowCount > 0);
        scene.NumericStyle = StyleOverride.None;
        scene.MarkDirty();

        // 4. Local px-5 on Slider preserves Glass vertical padding (2pt), md: MinWidth (140pt at 800f), & LiquidGlass while overriding left/right to 20pt.
        scene.SliderStyle = M16FakeStyleProviders.PaddingX(20f);
        scene.MarkDirty();
        RenderHostFrame(arena, host, rootId, 800f, 480f, in snap, InputModality.Pointer);
        int slIdx = FindParentOfKey(arena, scene.SliderId.Value, SliderTrackKey);
        ref readonly ElementNode slNode = ref arena.ActiveNodes[slIdx];
        Assert.Equal(new Edges(2f, 20f, 2f, 20f), slNode.Style.Padding);
        Assert.Equal(Dimension.Px(140f), slNode.Style.MinWidth);
        Assert.True(arena.TryGetNodeEffect((uint)slIdx, out NodeEffectExt slEff));
        Assert.True(HasBackdropFxKind(arena, in slEff, GpuFxKind.LiquidGlass));

        // 5. Interactive hover: condition on Chip, NumericField, Select, AccordionItem (.surface hover: -> SurfaceHover).
        var hoverChip = new InteractionSnapshot(hoveredComponentId: scene.ChipId.Value, hoveredStableKey: ChipBodyKey);
        RenderHostFrame(arena, host, rootId, 800f, 480f, in hoverChip, InputModality.Pointer);
        Assert.Equal(
            ColorToken.FromTheme(ThemeColorId.SurfaceHover),
            arena.ActiveNodes[FindParentOfKey(arena, scene.ChipId.Value, ChipBodyKey)].Style.Background);

        var hoverNf = new InteractionSnapshot(hoveredComponentId: scene.NumericId.Value, hoveredStableKey: NumericInputKey);
        RenderHostFrame(arena, host, rootId, 800f, 480f, in hoverNf, InputModality.Pointer);
        Assert.Equal(
            ColorToken.FromTheme(ThemeColorId.SurfaceHover),
            arena.ActiveNodes[FindNodeIndex(arena, scene.NumericId.Value, NumericRootKey)].Style.Background);

        var hoverSelect = new InteractionSnapshot(hoveredComponentId: scene.SelectId.Value, hoveredStableKey: SelectTriggerKey);
        RenderHostFrame(arena, host, rootId, 800f, 480f, in hoverSelect, InputModality.Pointer);
        Assert.Equal(
            ColorToken.FromTheme(ThemeColorId.SurfaceHover),
            arena.ActiveNodes[FindParentOfKey(arena, scene.SelectId.Value, SelectTriggerKey)].Style.Background);

        var hoverAccordion = new InteractionSnapshot(hoveredComponentId: scene.AccordionItemId.Value, hoveredStableKey: AccordionHeaderKey);
        RenderHostFrame(arena, host, rootId, 800f, 480f, in hoverAccordion, InputModality.Pointer);
        Assert.Equal(
            ColorToken.FromTheme(ThemeColorId.SurfaceHover),
            arena.ActiveNodes[FindParentOfKey(arena, scene.AccordionItemId.Value, AccordionHeaderKey)].Style.Background);

        // 6. StyleScope rollback isolation (T2): Chip inside @scope editor gets editor padding; sibling Chip outside does NOT!
        host.AttachStyleProvider(LaneCControlStyleProviders.Default);
        RenderHostFrame(arena, host, rootId, 800f, 480f, in snap, InputModality.Pointer);
        int scopedChipBodyIdx = FindNodeIndex(arena, scene.ScopedChipId.Value, ChipBodyKey);
        int outsideChipBodyIdx = FindNodeIndex(arena, scene.OutsideChipId.Value, ChipBodyKey);
        ref readonly ElementNode scopedChip = ref arena.ActiveNodes[FindParentIndex(arena, (uint)scopedChipBodyIdx)];
        ref readonly ElementNode outsideChip = ref arena.ActiveNodes[FindParentIndex(arena, (uint)outsideChipBodyIdx)];
        Assert.Equal(new Edges(4f, 0f, 4f, 0f), scopedChip.Style.Padding);
        Assert.Equal(new Edges(0f, 10f, 0f, 10f), arena.ActiveNodes[scopedChipBodyIdx].Style.Padding);
        Assert.Equal(Edges.Zero, outsideChip.Style.Padding);
        Assert.Equal(new Edges(4f, 12f, 4f, 12f), arena.ActiveNodes[outsideChipBodyIdx].Style.Padding);
    }

    [Fact]
    public void C9b_MF4_UnstyledTriggerStrippingAndPrivateChildIsolation_T2_T5()
    {
        // Global provider targeting EVERY private child type + Select/ComboBox/DatePicker/ColorPicker/Chip/Tabs/Carousel!
        StyleOverride poisoned = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Danger))
            .WithBorderWidth(4f)
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.Danger))
            .WithBorderRadius(Corners.All(24f));

        StyleRuleEntry[] rules =
        [
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.Spinner), in poisoned),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.TabBar), in poisoned),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.TabView), in poisoned),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.PagerView), in poisoned),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.Calendar), in poisoned),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.TimeSelector), in poisoned),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.NavigationDrawer), in poisoned),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.Select), in poisoned),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.ComboBox), in poisoned),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.DatePicker), in poisoned),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.ColorPicker), in poisoned),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.Chip), in poisoned),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.NumericField), in poisoned),
        ];
        ImmutableStyleProvider poisonProvider = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("Poison"),
            "Poison",
            rules: rules);

        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.AttachStyleProvider(poisonProvider);
        var scene = new UnstyledAndIsolationScene();
        ComponentId rootId = host.MountRoot(scene);
        InteractionSnapshot snap = default;

        RenderHostFrame(arena, host, rootId, 800f, 900f, in snap, InputModality.Pointer);

        // 1. Unstyled="true" strips root visual defaults & global rules AND strips inner trigger chrome on Select/ComboBox/DatePicker/ColorPicker Compact!
        ref readonly ElementNode selTrigger = ref arena.ActiveNodes[FindNodeIndex(arena, scene.SelectId.Value, SelectTriggerKey)];
        Assert.Equal(ColorToken.Transparent, selTrigger.Style.Background);
        Assert.Equal(0f, selTrigger.Style.BorderWidth);
        Assert.Equal(Corners.Zero, selTrigger.Style.BorderRadius);
        Assert.Equal(AccessibilityRole.ComboBox, FindAccessibilityRole(host, (uint)FindNodeIndex(arena, scene.SelectId.Value, SelectTriggerKey)));

        ref readonly ElementNode comboTrigger = ref arena.ActiveNodes[FindNodeIndex(arena, scene.ComboId.Value, ComboTriggerKey)];
        Assert.Equal(ColorToken.Transparent, comboTrigger.Style.Background);
        Assert.Equal(0f, comboTrigger.Style.BorderWidth);
        Assert.Equal(Corners.Zero, comboTrigger.Style.BorderRadius);

        ref readonly ElementNode dateTrigger = ref arena.ActiveNodes[FindNodeIndex(arena, scene.DateId.Value, DateTriggerKey)];
        Assert.Equal(ColorToken.Transparent, dateTrigger.Style.Background);
        Assert.Equal(0f, dateTrigger.Style.BorderWidth);
        Assert.Equal(Corners.Zero, dateTrigger.Style.BorderRadius);

        ref readonly ElementNode colorTrigger = ref arena.ActiveNodes[FindNodeIndex(arena, scene.ColorId.Value, ColorTriggerKey)];
        Assert.Equal(ColorToken.Transparent, colorTrigger.Style.Background);
        Assert.Equal(0f, colorTrigger.Style.BorderWidth);
        Assert.Equal(Corners.Zero, colorTrigger.Style.BorderRadius);

        // Local Style on Unstyled NumericField still applies while global poison & visual defaults are stripped!
        ref readonly ElementNode nfUnstyled = ref arena.ActiveNodes[FindNodeIndex(arena, scene.NumericId.Value, NumericRootKey)];
        Assert.Equal(ColorToken.Transparent, nfUnstyled.Style.Background);
        Assert.Equal(0f, nfUnstyled.Style.BorderWidth);
        Assert.Equal(new Edges(0f, 18f, 0f, 18f), nfUnstyled.Style.Padding);

        // Unstyled Chip strips outer & body padding/radius/border/bg completely.
        int unstyledChipBodyIdx = FindNodeIndex(arena, scene.ChipId.Value, ChipBodyKey);
        ref readonly ElementNode chipBody = ref arena.ActiveNodes[unstyledChipBodyIdx];
        ref readonly ElementNode chipOuter = ref arena.ActiveNodes[FindParentIndex(arena, (uint)unstyledChipBodyIdx)];
        Assert.Equal(ColorToken.Transparent, chipOuter.Style.Background);
        Assert.Equal(0f, chipOuter.Style.BorderWidth);
        Assert.Equal(Corners.Zero, chipOuter.Style.BorderRadius);
        Assert.Equal(Edges.Zero, chipOuter.Style.Padding);
        Assert.Equal(Edges.Zero, chipBody.Style.Padding);
        Assert.Equal(Corners.Zero, chipBody.Style.BorderRadius);

        // 2. Unstyled="true" on Tabs forwards Unstyled to private TabBar & TabView (no default Surface bg or poisoned Danger bg!).
        ComponentId privateTabBarId = FindMountedChildId<TabBar>(arena, host);
        ref readonly ElementNode privateTabBarRoot = ref arena.ActiveNodes[FindNodeIndex(arena, privateTabBarId.Value, TabBarRootKey)];
        Assert.Equal(ColorToken.Transparent, privateTabBarRoot.Style.Background);
        Assert.Equal(0f, privateTabBarRoot.Style.BorderWidth);
        Assert.True(host.TryGetComponent(privateTabBarId, out RaviaComponent? privateTabBarComp));
        Assert.True(Assert.IsType<TabBar>(privateTabBarComp).Unstyled);

        ComponentId privateTabViewId = FindMountedChildId<TabView>(arena, host);
        Assert.True(host.TryGetComponent(privateTabViewId, out RaviaComponent? privateTabViewComp));
        Assert.True(Assert.IsType<TabView>(privateTabViewComp).Unstyled);
        ref readonly ElementNode privateTabViewRoot = ref arena.ActiveNodes[FindFirstNodeOfComponent(arena, privateTabViewId.Value)];
        Assert.NotEqual(ColorToken.FromTheme(ThemeColorId.Danger), privateTabViewRoot.Style.Background);
        Assert.Equal(0f, privateTabViewRoot.Style.BorderWidth);

        // 3. Private child isolation (T2): SearchBar's loading Spinner, Carousel's PagerView, DatePicker's Calendar,
        //    TimePicker's TimeSelector, and AdaptiveScaffold's NavigationDrawer do NOT receive poisoned Danger color/border!
        int spinnerCount = 0;
        for (int i = 0; i < arena.ActiveNodes.Length; i++)
        {
            uint cid = arena.ActiveNodes[i].ComponentId;
            if (cid != 0u && host.TryGetComponent(new ComponentId(cid), out RaviaComponent? comp) && comp is Spinner)
            {
                spinnerCount++;
                Assert.NotEqual(ColorToken.FromTheme(ThemeColorId.Danger), arena.ActiveNodes[i].Style.Background);
                Assert.Equal(0f, arena.ActiveNodes[i].Style.BorderWidth);
            }
        }

        Assert.True(spinnerCount >= 1, $"Expected SearchBar loading spinner to render (found {spinnerCount}).");

        // Private Carousel (Unstyled=true) -> PagerView receives Unstyled=true and zero poisoned Danger bg or 4px border.
        ComponentId privatePagerId = FindMountedChildId<PagerView>(arena, host);
        Assert.True(host.TryGetComponent(privatePagerId, out RaviaComponent? privatePagerComp));
        Assert.True(Assert.IsType<PagerView>(privatePagerComp).Unstyled);
        ref readonly ElementNode privatePager = ref arena.ActiveNodes[FindNodeIndex(arena, privatePagerId.Value, PagerViewportKey)];
        Assert.NotEqual(ColorToken.FromTheme(ThemeColorId.Danger), privatePager.Style.Background);
        Assert.Equal(0f, privatePager.Style.BorderWidth);

        // Open DatePicker & TimePicker popovers so private Calendar & TimeSelector mount and verify zero poison leakage!
        var openDateEvt = new UiEvent(UiEventKind.Click, stableKey: DateTriggerKey);
        var openTimeEvt = new UiEvent(UiEventKind.Click, stableKey: TimeTriggerKey);
        host.DispatchEvent(scene.DateId, slotId: 1, in openDateEvt);
        host.DispatchEvent(scene.TimeId, slotId: 1, in openTimeEvt);
        RenderHostFrame(arena, host, rootId, 800f, 900f, in snap, InputModality.Pointer);

        ComponentId privateCalId = FindMountedChildId<Calendar>(arena, host);
        ref readonly ElementNode privateCalRoot = ref arena.ActiveNodes[FindNodeIndex(arena, privateCalId.Value, CalendarRootKey)];
        Assert.NotEqual(ColorToken.FromTheme(ThemeColorId.Danger), privateCalRoot.Style.Background);
        Assert.Equal(1f, privateCalRoot.Style.BorderWidth);

        ComponentId privateTimeSelId = FindMountedChildId<TimeSelector>(arena, host);
        ref readonly ElementNode privateTimeSelRoot = ref arena.ActiveNodes[FindNodeIndex(arena, privateTimeSelId.Value, TimeSelectorRootKey)];
        Assert.NotEqual(ColorToken.FromTheme(ThemeColorId.Danger), privateTimeSelRoot.Style.Background);
        Assert.Equal(1f, privateTimeSelRoot.Style.BorderWidth);

        // AdaptiveScaffold compact drawer -> private NavigationDrawer receives zero poison leakage!
        using (var compactArena = new FrameArena())
        {
            var compactHost = new ComponentHost();
            compactHost.AttachStyleProvider(poisonProvider);
            var scaffold = new AdaptiveScaffold
            {
                CompactNavigationMode = CompactNavigationMode.Drawer,
                IsDrawerOpen = true,
                Destinations = [new AdaptiveDestination("home", "Home", RaviaIcon.Home)],
            };
            ComponentId scaffoldId = compactHost.MountRoot(scaffold);
            RenderHostFrame(compactArena, compactHost, scaffoldId, 390f, 844f, in snap, InputModality.Pointer);

            ComponentId privateDrawerId = FindMountedChildId<NavigationDrawer>(compactArena, compactHost);
            bool checkedDrawerNode = false;
            for (int i = 0; i < compactArena.ActiveNodes.Length; i++)
            {
                if (compactArena.ActiveNodes[i].ComponentId == privateDrawerId.Value)
                {
                    checkedDrawerNode = true;
                    Assert.NotEqual(ColorToken.FromTheme(ThemeColorId.Danger), compactArena.ActiveNodes[i].Style.Background);
                    Assert.NotEqual(4f, compactArena.ActiveNodes[i].Style.BorderWidth);
                }
            }

            Assert.True(checkedDrawerNode, "Expected AdaptiveScaffold private NavigationDrawer to render on compact viewport.");
        }

        // 4. Provider-free fast path (Major #4): Unstyled control with no PublicClass records ZERO ReadsStyle dependency!
        using (var unstyledArena = new FrameArena())
        {
            var unstyledHost = new ComponentHost();
            unstyledHost.AttachStyleProvider(LaneCControlStyleProviders.Default);
            var soloUnstyled = new NumericField { Value = 5, Unstyled = true };
            ComponentId soloId = unstyledHost.MountRoot(soloUnstyled);
            RenderHostFrame(unstyledArena, unstyledHost, soloId, 400f, 200f, in snap, InputModality.Pointer);

            // Switch design system -> Unstyled control is preserved clean (0 invalidated subtrees, >= 1 preserved)!
            unstyledHost.ResetStyleInvalidationStats();
            _ = unstyledHost.SwitchStyleProvider(LaneCControlStyleProviders.Glass);
            StyleInvalidationStats unstyledStats = unstyledHost.StyleInvalidationStats;
            Assert.Equal(0L, unstyledStats.InvalidatedSubtrees);
            Assert.True(
                unstyledStats.PreservedCleanSubtrees >= 1L,
                "Unstyled control with PublicClass=None must not record ReadsStyle dependency.");

            // Positive control: styled NumericField IS invalidated on Default -> Glass switch (non-vacuous proof).
            var styledHost = new ComponentHost();
            styledHost.AttachStyleProvider(LaneCControlStyleProviders.Default);
            var soloStyled = new NumericField { Value = 5, Unstyled = false };
            ComponentId styledId = styledHost.MountRoot(soloStyled);
            RenderHostFrame(unstyledArena, styledHost, styledId, 400f, 200f, in snap, InputModality.Pointer);
            styledHost.ResetStyleInvalidationStats();
            _ = styledHost.SwitchStyleProvider(LaneCControlStyleProviders.Glass);
            Assert.True(styledHost.StyleInvalidationStats.InvalidatedSubtrees >= 1L);
        }

        // 5. Focused trigger on Unstyled Select still preserves 1.5f FocusRing border!
        var focusSelect = new InteractionSnapshot(
            focusedComponentId: scene.SelectId.Value,
            focusedStableKey: SelectTriggerKey,
            isKeyboardFocus: true);
        RenderHostFrame(arena, host, rootId, 800f, 900f, in focusSelect, InputModality.Pointer);
        ref readonly ElementNode focusedSelTrig = ref arena.ActiveNodes[FindNodeIndex(arena, scene.SelectId.Value, SelectTriggerKey)];
        Assert.Equal(1.5f, focusedSelTrig.Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), focusedSelTrig.Style.BorderColor);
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

    [Fact]
    public async Task C9b_MF7_VisualLinterThemesTouchAndGlassBlurReducedTransparencyFallback_T5()
    {
        // 1. LaneCShowcasePage inside M16ShowcaseShell (tab 3) at 960x620 across Default, Glass, Compact
        //    and all 4 themes (Light, Dark, HighContrast Dark, HighContrast Light).
        IStyleProvider[] providers = [LaneCControlStyleProviders.Default, LaneCControlStyleProviders.Glass, LaneCControlStyleProviders.Compact];
        ThemePalette[] palettes =
        [
            ThemePalettes.Light,
            ThemePalettes.Dark,
            CreateHighContrastDarkPalette(),
            CreateHighContrastLightPalette(),
        ];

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
                    Assert.False(layoutReport.HasViolations, $"Layout violation on {provider.Name}/palette#{p}:\n{layoutReport.FormatSummary()}");

                    VisualLintReport fullReport = shellHost.RunVisualLint(shellSafeOptions);
                    Assert.False(fullReport.HasViolations, $"VisualLint violation on {provider.Name}/palette#{p}:\n{fullReport.FormatSummary()}");
                }
            }
        }

        // 2. Dedicated spacious TouchAdoptionScene under InputModality.Touch across Default/Glass/Compact
        //    (excluding only NumericField's locked 42pt alpha.5 inner fit).
        var touchScene = new TouchAdoptionScene();
        using (RaviaTestHost<TouchAdoptionScene> touchHost = RaviaTestHost.Create(
            touchScene,
            new RaviaTestHostOptions
            {
                LogicalWidth = 520f,
                LogicalHeight = 820f,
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

        // 3. BackdropGlass AND BackdropBlur reduced-transparency & capability-disabled opaque fallback on adopted controls.
        using (RaviaTestHost<GlassAndBlurFallbackScene> fxHost = RaviaTestHost.Create(
            new GlassAndBlurFallbackScene(),
            new RaviaTestHostOptions
            {
                LogicalWidth = 520f,
                LogicalHeight = 260f,
                DpiScale = 1f,
                RendererMode = RaviaRendererMode.SoftwareOnly,
                InitialRenderCapabilities = RenderCapabilities.AllGpu,
            }))
        {
            fxHost.ComponentHost.AttachStyleProvider(LaneCControlStyleProviders.Glass);
            fxHost.PumpAndSettle();

            // Verify BackdropBlur-styled TreeView also received automatic BackdropFallbackColor with BackdropFallbackSolid == false!
            int treeIdx = FindNodeIndex(fxHost.Arena, FindMountedChildId<TreeView<string>>(fxHost.Arena, fxHost.ComponentHost).Value, TreeScrollKey);
            Assert.True(fxHost.Arena.TryGetNodeEffect((uint)treeIdx, out NodeEffectExt treeEff));
            Assert.True(treeEff.BackdropBlurPx > 0f);
            Assert.True(treeEff.BackdropFallbackColor.IsVisible);
            Assert.False((treeEff.Flags & NodeEffectFlags.BackdropFallbackSolid) != 0);

            CapabilityFallbackReport capReport = await fxHost.AssertCapabilityDisabledFallbackAsync(
                RenderCapabilities.LiquidGlass | RenderCapabilities.InnerShadow | RenderCapabilities.BackdropBlur,
                interactiveControlTarget: UiTarget.ByKey("glass-chip-target"));
            Assert.True(capReport.InteractiveControlHitTestable);
            Assert.Equal(0, capReport.IdleFramesSubmitted);

            ReducedTransparencyReport rtReport = await fxHost.AssertReducedTransparencyFallbackAsync();
            Assert.Equal(0, rtReport.IdleFramesSubmitted);
        }
    }

    [Fact]
    public void C9b_MF8_ZeroGcSteadyStateSystemSwitchesAndFileLocGates()
    {
        // 1. Live Default -> Glass -> Compact provider switches + all 4 LaneCShowcasePage toggles at 0 B GC!
        using (var arena = new FrameArena())
        using (var gpu = new RaviaGpuContext())
        {
            var host = new ComponentHost();
            host.AttachStyleProvider(LaneCControlStyleProviders.Default);
            var shell = new M16ShowcaseShell(initialTab: 3);
            shell.AttachHost(host);
            ComponentId rootId = host.MountRoot(shell);
            InteractionSnapshot snap = default;

            // Warm layout & all 3 providers + toggles once.
            foreach (IStyleProvider prov in LaneCControlStyleProviders.All)
            {
                host.AttachStyleProvider(prov);
                host.BeginRenderFrame();
                FrameBuilder warmFb = arena.BeginFrame(960f, 620f, 1f, in snap, host);
                host.RenderRoot(ref warmFb, rootId);
                host.PruneUnvisitedChildren();
                gpu.ComputeLayout(arena);
                host.SyncPostLayoutMetrics(arena);
            }

            ComponentId laneCId = FindMountedChildId<LaneCShowcasePage>(arena, host);
            Assert.True(host.TryGetComponent(laneCId, out RaviaComponent? pageComp));
            var page = Assert.IsType<LaneCShowcasePage>(pageComp);

            var togglePx5 = new UiEvent(UiEventKind.Click, stableKey: LaneCShowcasePage.TogglePx5Key);
            var toggleBorder0 = new UiEvent(UiEventKind.Click, stableKey: LaneCShowcasePage.ToggleBorder0Key);
            var toggleGlassNone = new UiEvent(UiEventKind.Click, stableKey: LaneCShowcasePage.ToggleGlassNoneKey);
            var toggleUnstyled = new UiEvent(UiEventKind.Click, stableKey: LaneCShowcasePage.ToggleUnstyledKey);

            // Warm toggle paths once.
            foreach (UiEvent evt in new[] { togglePx5, toggleBorder0, toggleGlassNone, toggleUnstyled })
            {
                host.DispatchEvent(laneCId, ElementNode.SimpleEventSlot, in evt);
                host.BeginRenderFrame();
                FrameBuilder fb = arena.BeginFrame(960f, 620f, 1f, in snap, host);
                host.RenderRoot(ref fb, rootId);
                host.PruneUnvisitedChildren();
            }

            // Reset toggles back off before measuring.
            foreach (UiEvent evt in new[] { togglePx5, toggleBorder0, toggleGlassNone, toggleUnstyled })
            {
                host.DispatchEvent(laneCId, ElementNode.SimpleEventSlot, in evt);
                host.BeginRenderFrame();
                FrameBuilder fb = arena.BeginFrame(960f, 620f, 1f, in snap, host);
                host.RenderRoot(ref fb, rootId);
                host.PruneUnvisitedChildren();
            }

            // Measure live Default -> Glass -> Compact switching + ALL 4 toggle flips (0 B GC!).
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int iter = 0; iter < 3; iter++)
            {
                host.AttachStyleProvider(LaneCControlStyleProviders.All[iter]);
                host.BeginRenderFrame();
                FrameBuilder fb = arena.BeginFrame(960f, 620f, 1f, in snap, host);
                host.RenderRoot(ref fb, rootId);
                host.PruneUnvisitedChildren();
                Assert.True(fb.NodeCount > 0u);
                Assert.False(fb.Truncated);
            }

            host.DispatchEvent(laneCId, ElementNode.SimpleEventSlot, in togglePx5);
            host.BeginRenderFrame();
            FrameBuilder fbPx5 = arena.BeginFrame(960f, 620f, 1f, in snap, host);
            host.RenderRoot(ref fbPx5, rootId);
            host.PruneUnvisitedChildren();

            host.DispatchEvent(laneCId, ElementNode.SimpleEventSlot, in toggleBorder0);
            host.BeginRenderFrame();
            FrameBuilder fbBorder0 = arena.BeginFrame(960f, 620f, 1f, in snap, host);
            host.RenderRoot(ref fbBorder0, rootId);
            host.PruneUnvisitedChildren();

            host.DispatchEvent(laneCId, ElementNode.SimpleEventSlot, in toggleGlassNone);
            host.BeginRenderFrame();
            FrameBuilder fbGlass = arena.BeginFrame(960f, 620f, 1f, in snap, host);
            host.RenderRoot(ref fbGlass, rootId);
            host.PruneUnvisitedChildren();

            host.DispatchEvent(laneCId, ElementNode.SimpleEventSlot, in toggleUnstyled);
            host.BeginRenderFrame();
            FrameBuilder fbUnstyled = arena.BeginFrame(960f, 620f, 1f, in snap, host);
            host.RenderRoot(ref fbUnstyled, rootId);
            host.PruneUnvisitedChildren();
            long after = GC.GetAllocatedBytesForCurrentThread();

            Assert.True(page.ApplyPx5);
            Assert.True(page.ApplyBorder0);
            Assert.True(page.ApplyGlassNone);
            Assert.True(page.ApplyUnstyled);
            Assert.Equal(0L, after - before);
        }

        // 1b. Breakpoint non-invalidation check (400 -> 900 crosses Md breakpoint):
        //     Unstyled Slider (PublicClass=None) records 0 ReadsBreakpoint dependencies (reuses memoized subtree),
        //     whereas styled Slider with md: rule updates MinWidth from 80pt to 140pt!
        using (var bpArena = new FrameArena())
        {
            var bpHost = new ComponentHost();
            bpHost.AttachStyleProvider(LaneCControlStyleProviders.Glass);
            var bpScene = new BreakpointMemoizationScene();
            ComponentId bpRootId = bpHost.MountRoot(bpScene);
            InteractionSnapshot snap = default;

            RenderHostFrame(bpArena, bpHost, bpRootId, 400f, 300f, in snap, InputModality.Pointer);
            Assert.Equal(Dimension.Px(80f), bpArena.ActiveNodes[FindParentOfKey(bpArena, bpScene.StyledSliderId.Value, SliderTrackKey)].Style.MinWidth);
            Assert.Equal(1, bpScene.UnstyledChildRenderCount);
            Assert.Equal(1, bpScene.StyledChildRenderCount);

            // Resize across Md breakpoint (400 -> 900) without changing parameters:
            // unstyled Slider wrapper stays clean (re-render count stays 1), while styled Slider updates to 140pt!
            RenderHostFrame(bpArena, bpHost, bpRootId, 900f, 300f, in snap, InputModality.Pointer);
            Assert.Equal(Dimension.Px(140f), bpArena.ActiveNodes[FindParentOfKey(bpArena, bpScene.StyledSliderId.Value, SliderTrackKey)].Style.MinWidth);
            Assert.Equal(1, bpScene.UnstyledChildRenderCount);
            Assert.Equal(2, bpScene.StyledChildRenderCount);
        }

        // 2. Every non-test source file under src/Ravia.Controls/ and samples/Ravia.Samples.M16/LaneC/ must be <= 1,000 LOC!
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
    }

    [Fact]
    public void C9b_Smoke_All55ConcreteControlsRenderCleanlyUnderNullGlassAndUnstyled()
    {
        Assembly controlsAsm = typeof(Slider).Assembly;
        Type[] reflectedControls = controlsAsm
            .GetTypes()
            .Where(static t => t.IsPublic && !t.IsAbstract && typeof(RaviaComponent).IsAssignableFrom(t))
            .OrderBy(static t => t.Name, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(55, reflectedControls.Length);

        IStyleProvider?[] providers = [null, LaneCControlStyleProviders.Glass];
        foreach (Type t in reflectedControls)
        {
            foreach (IStyleProvider? provider in providers)
            {
                for (int u = 0; u < 2; u++)
                {
                    bool unstyled = u == 1;
                    RaviaComponent comp = InstantiateControl(t);
                    comp.GetType().GetProperty("Unstyled")!.SetValue(comp, unstyled);
                    if (comp is ValidationMessage vm)
                    {
                        var fctx = new FormContext();
                        fctx.SetError("field", "Sample error");
                        vm.Context = fctx;
                        vm.Field = "field";
                        vm.OnlyWhenTouchedOrSubmitted = false;
                    }
                    else if (comp is BottomSheet bs)
                    {
                        bs.IsVisible = true;
                    }
                    else if (comp is NavigationDrawer nd)
                    {
                        nd.IsOpen = true;
                    }
                    else if (comp is Menu menu)
                    {
                        menu.Items = [new RaviaMenuItem("a", "Item")];
                        menu.IsOpen = true;
                    }

                    using var arena = new FrameArena();
                    var host = new ComponentHost();
                    if (provider is not null)
                    {
                        host.AttachStyleProvider(provider);
                    }

                    ComponentId id = host.MountRoot(comp);
                    InteractionSnapshot snap = default;
                    host.BeginRenderFrame();
                    FrameBuilder fb = arena.BeginFrame(800f, 600f, 1f, in snap, host, InputModality.Pointer);
                    host.RenderRoot(ref fb, id);
                    host.PruneUnvisitedChildren();
                    Assert.True(fb.NodeCount > 0u, $"Control '{t.Name}' (provider={provider?.Name ?? "null"}, unstyled={unstyled}) emitted 0 nodes.");
                }
            }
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

    private static AccessibilityRole FindAccessibilityRole(ComponentHost host, uint nodeIndex)
    {
        return host.AccessibilityMetadata.TryGetNodeMetadata(nodeIndex, out NodeMetadataSnapshot snap) && snap.HasRoleOverride
            ? snap.RoleOverride
            : default;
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

    private sealed class PrecedenceAndEffectsScene : RaviaComponent
    {
        private static readonly SelectOption[] s_options = [new("a", "Alpha"), new("b", "Beta")];
        public StyleOverride NumericStyle { get; set; }
        public StyleOverride SliderStyle { get; set; }
        public ComponentId NumericId { get; private set; }
        public ComponentId SliderId { get; private set; }
        public ComponentId ChipId { get; private set; }
        public ComponentId SelectId { get; private set; }
        public ComponentId AccordionItemId { get; private set; }
        public ComponentId ScopedChipId { get; private set; }
        public ComponentId OutsideChipId { get; private set; }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style col = Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Percent(100f), GapRow = 8f };
            _ = b.OpenCol(in col);

            if (!b.TryGetChild(selfId, 1u, 1u, out NumericField? nf, out ComponentId nfId))
            {
                nf = new NumericField { Value = 10, PublicClass = M16FakeStyleProviders.SurfaceClass };
                nfId = b.MountChild(selfId, 1u, 1u, nf);
            }

            nf.Style = NumericStyle;
            NumericId = nfId;
            b.RenderChild(nf, nfId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 2u, 1u, out Slider? sl, out ComponentId slId))
            {
                sl = new Slider { Value = 50 };
                slId = b.MountChild(selfId, 2u, 1u, sl);
            }

            sl.Style = SliderStyle;
            SliderId = slId;
            b.RenderChild(sl, slId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 3u, 1u, out Chip? ch, out ComponentId chId))
            {
                ch = new Chip { Label = "HoverChip", PublicClass = M16FakeStyleProviders.SurfaceClass, OnClick = new RaviaCallback(this, static _ => { }) };
                chId = b.MountChild(selfId, 3u, 1u, ch);
            }

            ChipId = chId;
            b.RenderChild(ch, chId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 4u, 1u, out Select? sel, out ComponentId selId))
            {
                sel = new Select { Options = s_options, Value = "a", PublicClass = M16FakeStyleProviders.SurfaceClass };
                selId = b.MountChild(selfId, 4u, 1u, sel);
            }

            SelectId = selId;
            b.RenderChild(sel, selId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 5u, 1u, out AccordionItem? acc, out ComponentId accId))
            {
                acc = new AccordionItem { Key = "s1", Header = "Section", PublicClass = M16FakeStyleProviders.SurfaceClass };
                accId = b.MountChild(selfId, 5u, 1u, acc);
            }

            AccordionItemId = accId;
            b.RenderChild(acc, accId, paramsChanged: true);

            using (b.PushStyleScope(M16FakeStyleProviders.EditorScope))
            {
                if (!b.TryGetChild(selfId, 6u, 1u, out Chip? scopedCh, out ComponentId scopedChId))
                {
                    scopedCh = new Chip { Label = "Scoped" };
                    scopedChId = b.MountChild(selfId, 6u, 1u, scopedCh);
                }

                ScopedChipId = scopedChId;
                b.RenderChild(scopedCh, scopedChId, paramsChanged: true);
            }

            if (!b.TryGetChild(selfId, 7u, 1u, out Chip? outCh, out ComponentId outChId))
            {
                outCh = new Chip { Label = "Outside" };
                outChId = b.MountChild(selfId, 7u, 1u, outCh);
            }

            OutsideChipId = outChId;
            b.RenderChild(outCh, outChId, paramsChanged: true);

            b.CloseCol();
        }
    }

    private sealed class UnstyledAndIsolationScene : RaviaComponent
    {
        private static readonly SelectOption[] s_options = [new("a", "Alpha")];
        private static readonly string[] s_items = ["One", "Two"];
        private static readonly TabItem[] s_tabs = [new("t1", "Tab 1"), new("t2", "Tab 2")];

        public ComponentId SelectId { get; private set; }
        public ComponentId ComboId { get; private set; }
        public ComponentId DateId { get; private set; }
        public ComponentId TimeId { get; private set; }
        public ComponentId ColorId { get; private set; }
        public ComponentId NumericId { get; private set; }
        public ComponentId ChipId { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style col = Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Percent(100f), GapRow = 8f };
            _ = b.OpenCol(in col);

            if (!b.TryGetChild(selfId, 1u, 1u, out Select? sel, out ComponentId selId))
            {
                sel = new Select { Options = s_options, Value = "a", Unstyled = true };
                selId = b.MountChild(selfId, 1u, 1u, sel);
            }

            SelectId = selId;
            b.RenderChild(sel, selId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 2u, 1u, out ComboBox<string>? cb, out ComponentId cbId))
            {
                cb = new ComboBox<string> { Items = s_items, Value = "One", Unstyled = true };
                cbId = b.MountChild(selfId, 2u, 1u, cb);
            }

            ComboId = cbId;
            b.RenderChild(cb, cbId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 3u, 1u, out DatePicker? dp, out ComponentId dpId))
            {
                dp = new DatePicker { Value = new DateOnly(2026, 6, 15), Unstyled = true };
                dpId = b.MountChild(selfId, 3u, 1u, dp);
            }

            DateId = dpId;
            b.RenderChild(dp, dpId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 4u, 1u, out ColorPicker? cp, out ComponentId cpId))
            {
                cp = new ColorPicker { Variant = ColorPickerVariant.Compact, Unstyled = true };
                cpId = b.MountChild(selfId, 4u, 1u, cp);
            }

            ColorId = cpId;
            b.RenderChild(cp, cpId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 5u, 1u, out NumericField? nf, out ComponentId nfId))
            {
                nf = new NumericField { Value = 5, Unstyled = true, Style = M16FakeStyleProviders.PaddingX(18f) };
                nfId = b.MountChild(selfId, 5u, 1u, nf);
            }

            NumericId = nfId;
            b.RenderChild(nf, nfId, paramsChanged: false);

            if (!b.TryGetChild(selfId, 6u, 1u, out Chip? ch, out ComponentId chId))
            {
                ch = new Chip { Label = "Bare", Unstyled = true };
                chId = b.MountChild(selfId, 6u, 1u, ch);
            }

            ChipId = chId;
            b.RenderChild(ch, chId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 7u, 1u, out Tabs? tabs, out ComponentId tabsId))
            {
                tabs = new Tabs { Items = s_tabs, SelectedId = "t1", Unstyled = true };
                tabsId = b.MountChild(selfId, 7u, 1u, tabs);
            }

            b.RenderChild(tabs, tabsId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 8u, 1u, out SearchBar? sb, out ComponentId sbId))
            {
                sb = new SearchBar { IsLoading = true };
                sbId = b.MountChild(selfId, 8u, 1u, sb);
            }

            b.RenderChild(sb, sbId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 10u, 1u, out Carousel? car, out ComponentId carId))
            {
                car = new Carousel { ItemCount = 2, Unstyled = true };
                carId = b.MountChild(selfId, 10u, 1u, car);
            }

            b.RenderChild(car, carId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 11u, 1u, out TimePicker? tp, out ComponentId tpId))
            {
                tp = new TimePicker { Value = new TimeOnly(10, 30), Unstyled = true };
                tpId = b.MountChild(selfId, 11u, 1u, tp);
            }

            TimeId = tpId;
            b.RenderChild(tp, tpId, paramsChanged: true);

            b.CloseCol();
        }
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

    private sealed class BreakpointMemoizationScene : RaviaComponent
    {
        private static readonly ViewportInfo s_fixedViewport = ViewportInfo.Create(500f, 300f, 1f, SafeAreaInsets.Zero);

        public ComponentId StyledSliderId { get; private set; }
        public int UnstyledChildRenderCount { get; private set; }
        public int StyledChildRenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style col = Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Percent(100f), GapRow = 8f };
            _ = b.OpenCol(in col);

            // Isolate BreakpointEpoch invalidation from ViewportInfo cascading updates.
            ViewportInfo fixedVp = s_fixedViewport;
            using (b.PushCascadingValue(selfId, 10u, 0u, in fixedVp, name: null, isFixed: true))
            {
                if (!b.TryGetChild(selfId, 1u, 1u, out BreakpointCountingHost? unstyledHost, out ComponentId uId))
                {
                    unstyledHost = new BreakpointCountingHost(unstyled: true, () => UnstyledChildRenderCount++);
                    uId = b.MountChild(selfId, 1u, 1u, unstyledHost);
                }

                b.RenderChild(unstyledHost, uId, paramsChanged: false);

                if (!b.TryGetChild(selfId, 2u, 1u, out BreakpointCountingHost? styledHost, out ComponentId sId))
                {
                    styledHost = new BreakpointCountingHost(unstyled: false, () => StyledChildRenderCount++);
                    sId = b.MountChild(selfId, 2u, 1u, styledHost);
                }

                b.RenderChild(styledHost, sId, paramsChanged: false);
                StyledSliderId = styledHost.SliderId;
            }

            b.CloseCol();
        }
    }

    private sealed class BreakpointCountingHost(bool unstyled, Action onRender) : RaviaComponent
    {
        public ComponentId SliderId { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            onRender();
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 1u, out Slider? sl, out ComponentId slId))
            {
                sl = new Slider { Value = 50, Unstyled = unstyled };
                slId = b.MountChild(selfId, 1u, 1u, sl);
            }

            SliderId = slId;
            b.RenderChild(sl, slId, paramsChanged: false);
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

    private sealed class TouchAdoptionScene : RaviaComponent
    {
        private static readonly float[] s_colWidths = [140f, 140f];
        private static readonly string[] s_roots = ["Primitives", "Controls"];
        private static readonly string[] s_children = ["Button", "Text"];

        public ComponentId NumericId { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(16f),
                GapRow = 12f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenCol(in root);

            if (!b.TryGetChild(selfId, 1u, 1u, out Chip? ch, out ComponentId chId))
            {
                ch = new Chip { Label = "Touch Chip", Variant = ChipVariant.Outlined, OnClick = new RaviaCallback(this, static _ => { }) };
                chId = b.MountChild(selfId, 1u, 1u, ch);
            }

            b.RenderChild(ch, chId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 2u, 1u, out Switch? sw, out ComponentId swId))
            {
                sw = new Switch { Label = "Touch Switch", Value = true };
                swId = b.MountChild(selfId, 2u, 1u, sw);
            }

            b.RenderChild(sw, swId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 3u, 1u, out Slider? sl, out ComponentId slId))
            {
                sl = new Slider { Value = 50, ShowValueLabel = true, AriaLabel = "Touch slider" };
                slId = b.MountChild(selfId, 3u, 1u, sl);
            }

            b.RenderChild(sl, slId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 4u, 1u, out NumericField? nf, out ComponentId nfId))
            {
                nf = new NumericField { Value = 24, ShowSteppers = true, AriaLabel = "Touch numeric" };
                nfId = b.MountChild(selfId, 4u, 1u, nf);
            }

            NumericId = nfId;
            b.RenderChild(nf, nfId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 5u, 1u, out DataGrid? dg, out ComponentId dgId))
            {
                dg = new DataGrid
                {
                    RowCount = 2,
                    ColumnCount = 2,
                    ColumnWidths = s_colWidths,
                    RowHeight = 44f,
                    HeaderHeight = 44f,
                    AriaLabel = "Touch grid",
                    Style = StyleOverride.Empty.WithHeight(Dimension.Px(140f)),
                };
                dgId = b.MountChild(selfId, 5u, 1u, dg);
            }

            b.RenderChild(dg, dgId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 6u, 1u, out TreeView<string>? tv, out ComponentId tvId))
            {
                tv = new TreeView<string>
                {
                    Items = s_roots,
                    KeySelector = static s => s,
                    ItemTextSelector = static s => s,
                    ChildrenSelector = static s => s == "Primitives" ? s_children : null,
                    ExpandedKeys = ["Primitives"],
                    AriaLabel = "Touch tree",
                    Style = StyleOverride.Empty.WithHeight(Dimension.Px(190f)),
                };
                tvId = b.MountChild(selfId, 6u, 1u, tv);
            }

            b.RenderChild(tv, tvId, paramsChanged: true);

            b.CloseCol();
        }
    }

    private sealed class GlassAndBlurFallbackScene : RaviaComponent
    {
        private static readonly string[] s_roots = ["NodeA", "NodeB"];

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(16f),
                GapRow = 12f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenCol(in root);

            if (!b.TryGetChild(selfId, 1u, 1u, out Chip? ch, out ComponentId chId))
            {
                ch = new Chip
                {
                    Label = "Glass Chip",
                    TestId = "glass-chip-target",
                    OnClick = new RaviaCallback(this, static _ => { }),
                    PublicClass = M16FakeStyleProviders.SurfaceClass,
                };
                chId = b.MountChild(selfId, 1u, 1u, ch);
            }

            b.RenderChild(ch, chId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 2u, 1u, out TreeView<string>? tv, out ComponentId tvId))
            {
                tv = new TreeView<string>
                {
                    Items = s_roots,
                    KeySelector = static s => s,
                    ItemTextSelector = static s => s,
                    AriaLabel = "Blur tree",
                    Style = StyleOverride.Merge(
                        StyleOverride.Empty.WithHeight(Dimension.Px(140f)),
                        StyleOverride.Empty.WithBackdropBlur(12f)),
                };
                tvId = b.MountChild(selfId, 2u, 1u, tv);
            }

            b.RenderChild(tv, tvId, paramsChanged: true);

            b.CloseCol();
        }
    }
}
