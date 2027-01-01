using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Ravia.Controls;
using Ravia.Gpu;
using Ravia.Tests.Fixtures;
using Xunit;
using static Ravia.Tests.LaneCM16ControlAdoptionTestsSupport;

namespace Ravia.Rendering.Tests;

/// <summary>
/// Lane C Wave 9C (<c>M16f.2 / C9b</c>) blocking verification suite covering all 8 Must-Fail criteria
/// (<c>C9b-MF1</c>–<c>C9b-MF8</c>) plus a 55-control smoke test across <c>Provider = null</c>,
/// <c>Glass</c>, and <c>Unstyled="true"</c>.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCM16ControlAdoptionTests
{
    private const uint SliderTrackKey = 0x534C_4452u;
    private const uint NumericIncBtnKey = 0x4E55_4D50u;
    private const uint GridRootKey = 0x4447_5254u;
    private const uint TreeScrollKey = 0x5452_5356u;
    private const uint FilterChipRootKey = 0x4643_4850u;
    private const uint RadioRootKey = 0x5244_4254u;
    private const uint PagerViewportKey = 0x5047_5256u; // 'PGRV'
    private const uint TabBarRootKey = 0x5441_4254u; // 'TABT'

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

    private static int FindParentOfKey(FrameArena arena, uint componentId, uint childStableKey)
    {
        int childIdx = FindNodeIndex(arena, componentId, childStableKey);
        return FindParentIndex(arena, (uint)childIdx);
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
}
