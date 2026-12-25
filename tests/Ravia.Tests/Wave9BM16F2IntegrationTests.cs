using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Wave <c>9B</c> serial integration proof (<c>F2</c>): connects <c>D9a</c> (<see cref="HostAppearanceCoordinator"/>,
/// <see cref="WindowAppearanceHandle"/>, <see cref="FrameLoopController"/>) to <c>A9b</c>
/// (<see cref="ComponentHost"/> selective memoization, scope checkpoints, <see cref="StyleInvalidationStats"/>)
/// and real <c>B9b</c> Roslyn-generated <see cref="ImmutableStyleProvider"/> + <c>.ravia</c> public-class components.
/// Switches a cached fragment in a second window and asserts exact cache-hit, remeasurement, layout, paint,
/// cross-window isolation, and <c>0 B</c> steady-state GC counts.
/// </summary>
public sealed class Wave9BM16F2IntegrationTests
{
    private const string ThemeCss = """
        @theme {
            --color-brand: #2563EB;
            --color-content: #18181B;
            --spacing-control: 8px;
            --radius-control: 8px;
            --font-size-body: 14px;
        }
        @theme dark {
            --color-brand: #60A5FA;
            --color-content: #F4F4F5;
        }
        """;

    private const string DefaultCss = """
        .surface { border-width: 1px; border-radius: var(--radius-control); background: #F4F4F5FF; }
        Button { @apply px-4 py-2; text-color: var(--color-content); }
        Text { font-size: var(--font-size-body); }
        @scope editor { Button { padding: 6px 12px; } }
        """;

    private const string PaintBaseCss = """
        .surface { background: #F4F4F5FF; }
        Button { background: #2563EBFF; text-color: var(--color-content); }
        @scope editor { Button { background: #1D4ED8FF; } }
        """;

    private const string PaintAltCss = """
        .surface { background: #E2E8F0FF; }
        Button { background: #1D4ED8FF; text-color: var(--color-content); }
        @scope editor { Button { background: #1E40AFFF; } }
        """;

    private const string GlassCss = """
        .glass {
            @apply backdrop-glass-md shadow-inner;
            background: #FFFFFF20;
            border-width: 1px;
            border-color: #FFFFFF40;
        }
        .surface { @apply glass; }
        Button { @apply glass px-4 py-2 rounded-xl; min-width: 96px; text-color: var(--color-content); }
        Text { font-size: var(--font-size-body); }
        @scope editor { Button { padding: 4px 8px; } }
        """;

    private const string CompactCss = """
        @theme { --spacing-control: 4px; }
        .surface { border-width: 0px; background: #E4E4E7FF; }
        Button { padding: 4px 8px; width: 120px; text-color: var(--color-content); }
        Text { font-size: 13px; }
        @scope editor { Button { padding: 2px 6px; } }
        """;

    private const string SurfaceCardRazor = """
        @namespace F2CompiledApp
        <Box Class="surface rounded-xl">
            <Text>Surface</Text>
        </Box>
        """;

    [Fact]
    public void F2_TwoWindows_B9bGeneratedProviders_CachedFragmentScopeAndRemeasurementCounts()
    {
        using CompiledF2Bundle bundle = CompileB9bBundle();

        using var coordinator = new HostAppearanceCoordinator(
            bundle.AllProviders,
            initialSystem: bundle.GlassId,
            initialColorScheme: ColorScheme.System,
            initialOsScheme: SystemColorScheme.Light,
            coalesceNotifications: true);

        var rootA = new F2WindowRoot(bundle.CreateSurfaceCard);
        var rootB = new F2WindowRoot(bundle.CreateSurfaceCard);
        var sceneA = new ComponentScene<F2WindowRoot>(rootA, initialPalette: ThemePalettes.Light);
        var sceneB = new ComponentScene<F2WindowRoot>(rootB, initialPalette: ThemePalettes.Light);
        using var arenaA = new FrameArena();
        using var arenaB = new FrameArena();
        var rendererA = new F2TrackingRenderer();
        var rendererB = new F2TrackingRenderer();
        ViewportMetrics metrics = ViewportMetrics.FromLogical(800f, 600f, 1f);

        var controllerA = new FrameLoopController(sceneA, arenaA, rendererA, metrics);
        var controllerB = new FrameLoopController(sceneB, arenaB, rendererB, metrics);
        using IWindowAppearanceHandle winA = coordinator.AttachWindow(controllerA);
        using IWindowAppearanceHandle winB = coordinator.AttachWindow(controllerB);

        // 1. Initial render of both windows under B9b-generated Glass / Light.
        Assert.Equal(FrameStepKind.FullRender, controllerA.StepIfDirty().Kind);
        Assert.Equal(FrameStepKind.FullRender, controllerB.StepIfDirty().Kind);

        Assert.Equal(1, controllerA.FullRenderCount);
        Assert.Equal(1, controllerB.FullRenderCount);
        Assert.Equal(0, controllerA.CachedRedrawCount);
        Assert.Equal(0, controllerB.CachedRedrawCount);
        Assert.Same(bundle.Glass, sceneA.Host.ActiveStyleProvider);
        Assert.Same(bundle.Glass, sceneB.Host.ActiveStyleProvider);

        StyleInvalidationStats statsA1 = sceneA.Host.StyleInvalidationStats;
        StyleInvalidationStats statsB1 = sceneB.Host.StyleInvalidationStats;
        Assert.Equal(0L, statsA1.NoOpInvalidations);
        Assert.Equal(0L, statsB1.NoOpInvalidations);
        Assert.Equal(1L, statsA1.LayoutSolves);
        Assert.Equal(1L, statsB1.LayoutSolves);
        Assert.Equal(1L, statsA1.PaintPasses);
        Assert.Equal(1L, statsB1.PaintPasses);
        Assert.Equal(0L, statsA1.TextRemeasures);
        Assert.Equal(0L, statsB1.TextRemeasures);
        Assert.Equal(StyleImpact.None, sceneA.Host.PendingStyleImpact);
        Assert.Equal(StyleImpact.None, sceneB.Host.PendingStyleImpact);

        // Verify Glass rules applied to both the cached fragment's @scope editor button AND B9b's compiled .surface card.
        Assert.Equal(4f, rootB.LastFragmentButtonPaddingTop);
        Assert.Equal(8f, rootB.LastFragmentButtonPaddingLeft);
        Assert.True(HasBackdropGlassInArena(arenaB));
        Assert.True(HasRoundedXlSurfaceInArena(arenaB));
        Assert.Equal(1, rootB.CleanSiblingRenderCount);
        Assert.Equal(1, rootB.FragmentRenderCount);
        ComponentId initialFragHostIdB = rootB.FragmentHostMountedId;

        // 2. Equal-value pin on Window B (Glass) + unknown ID -> 0 frames, 0 invalidations.
        Assert.True(winB.SetDesignSystem(bundle.GlassId));
        Assert.False(winB.Current.InheritsSystem);
        Assert.False(winB.SetDesignSystem(DesignSystemId.FromName("does-not-exist")));
        Assert.False(controllerB.IsDirty);
        Assert.Equal(FrameStepKind.Idle, controllerB.StepIfDirty().Kind);
        Assert.Equal(1, controllerB.FullRenderCount);
        Assert.Equal(0, controllerB.CachedRedrawCount);

        // 3. Color-scheme-only switch on Window B (Light -> Dark) -> O(1) CachedThemeRedraw, 0 layout/remeasure/rebuilds.
        Assert.True(winB.SetColorScheme(ColorScheme.Dark));
        Assert.True(controllerB.IsDirty);
        Assert.False(controllerA.IsDirty);

        FrameStepResult paletteStepB = controllerB.StepIfDirty();
        Assert.Equal(FrameStepKind.CachedThemeRedraw, paletteStepB.Kind);
        Assert.Equal(FrameStepKind.Idle, controllerA.StepIfDirty().Kind);

        StyleInvalidationStats statsB2 = sceneB.Host.StyleInvalidationStats;
        Assert.Equal(StyleImpact.None, sceneB.Host.PendingStyleImpact);
        Assert.Equal(1, controllerB.FullRenderCount);
        Assert.Equal(1, controllerB.CachedRedrawCount);
        Assert.Equal(1L, statsB2.PaletteOnlyInvalidations);
        Assert.Equal(1L, statsB2.LayoutSolves);
        Assert.Equal(0L, statsB2.TextRemeasures);
        Assert.Equal(2L, statsB2.PaintPasses);
        Assert.Equal(1, rootB.FragmentRenderCount);
        Assert.Equal(1, rootB.CleanSiblingRenderCount);

        // 4. Switch Window B from B9b-generated Glass -> Compact (retaining Dark):
        //    - Cached fragment invalidates & updates editor button padding (4/8 -> 2/6)
        //    - B9b .surface card clears Glass backdrop while preserving local rounded-xl (12px)
        //    - Clean unstyled sibling stays memoized (SubtreeCacheHits++, render count stays 1)
        //    - Exact remeasure/layout/paint counts advance ONLY in Window B; Window A untouched!
        long hitsBeforeB = statsB2.SubtreeCacheHits;
        Assert.True(winB.SetDesignSystem(bundle.CompactId));
        Assert.True(controllerB.IsDirty);
        Assert.False(controllerA.IsDirty);

        FrameStepResult compactStepB = controllerB.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, compactStepB.Kind);
        Assert.Equal(FrameStepKind.Idle, controllerA.StepIfDirty().Kind);

        Assert.Equal(SystemColorScheme.Dark, winB.Current.EffectiveColorScheme);
        Assert.Same(bundle.Compact, sceneB.Host.ActiveStyleProvider);
        Assert.Equal(initialFragHostIdB, rootB.FragmentHostMountedId);
        Assert.Equal(2f, rootB.LastFragmentButtonPaddingTop);
        Assert.Equal(6f, rootB.LastFragmentButtonPaddingLeft);
        Assert.False(HasBackdropGlassInArena(arenaB));
        Assert.True(HasRoundedXlSurfaceInArena(arenaB));
        Assert.Equal(2, rootB.FragmentRenderCount);
        Assert.Equal(1, rootB.CleanSiblingRenderCount);

        StyleInvalidationStats statsB3 = sceneB.Host.StyleInvalidationStats;
        Assert.Equal(StyleImpact.None, sceneB.Host.PendingStyleImpact);
        Assert.Equal(0L, statsB3.NoOpInvalidations);
        Assert.Equal(2, controllerB.FullRenderCount);
        Assert.Equal(2L, statsB3.LayoutSolves);
        Assert.Equal(1L, statsB3.TextRemeasures);
        Assert.Equal(3L, statsB3.PaintPasses);
        Assert.True(statsB3.StyleVersionInvalidationMisses > 0L);
        Assert.True(statsB3.SubtreeCacheHits > hitsBeforeB);

        // Window A is still completely untouched on Glass / Light.
        Assert.Same(bundle.Glass, sceneA.Host.ActiveStyleProvider);
        Assert.Equal(4f, rootA.LastFragmentButtonPaddingTop);
        Assert.Equal(8f, rootA.LastFragmentButtonPaddingLeft);
        Assert.True(HasBackdropGlassInArena(arenaA));
        Assert.Equal(1, controllerA.FullRenderCount);
        Assert.Equal(1L, sceneA.Host.StyleInvalidationStats.LayoutSolves);
        Assert.Equal(0L, sceneA.Host.StyleInvalidationStats.TextRemeasures);

        // 5. Paint-only switch in Window A (PaintBase -> PaintAlt):
        //    ClassifyProviderSwitch classifies PaintBase -> PaintAlt as StyleImpact.Paint (0 TextRemeasures).
        Assert.True(winA.SetDesignSystem(bundle.PaintBaseId));
        Assert.Equal(FrameStepKind.FullRender, controllerA.StepIfDirty().Kind);
        long remeasuresAfterPaintBaseA = sceneA.Host.StyleInvalidationStats.TextRemeasures;
        long paintsAfterPaintBaseA = sceneA.Host.StyleInvalidationStats.PaintPasses;

        Assert.True(winA.SetDesignSystem(bundle.PaintAltId));
        Assert.Equal(FrameStepKind.FullRender, controllerA.StepIfDirty().Kind);
        Assert.Equal(FrameStepKind.Idle, controllerB.StepIfDirty().Kind);

        StyleInvalidationStats statsAPaint = sceneA.Host.StyleInvalidationStats;
        Assert.Equal(StyleImpact.Paint, sceneA.Host.LastStyleImpact);
        Assert.Equal(remeasuresAfterPaintBaseA, statsAPaint.TextRemeasures);
        Assert.Equal(paintsAfterPaintBaseA + 1L, statsAPaint.PaintPasses);

        // 6. Clear Window A system override + application-wide switch to Compact:
        //    Window A adopts Compact / Light and remeasures; pinned Window B (already Compact / Dark) does 0 work!
        Assert.True(winA.ClearDesignSystemOverride());
        Assert.Equal(FrameStepKind.FullRender, controllerA.StepIfDirty().Kind);
        long remeasuresBeforeAppSwitchA = sceneA.Host.StyleInvalidationStats.TextRemeasures;
        int fullB = controllerB.FullRenderCount;

        Assert.True(coordinator.SetDesignSystem(bundle.CompactId));
        Assert.True(controllerA.IsDirty);
        Assert.False(controllerB.IsDirty);
        Assert.Equal(FrameStepKind.FullRender, controllerA.StepIfDirty().Kind);
        Assert.Equal(FrameStepKind.Idle, controllerB.StepIfDirty().Kind);
        Assert.Equal(bundle.CompactId, winA.Current.EffectiveSystemId);
        Assert.Equal(SystemColorScheme.Light, winA.Current.EffectiveColorScheme);
        Assert.Equal(remeasuresBeforeAppSwitchA + 1L, sceneA.Host.StyleInvalidationStats.TextRemeasures);
        Assert.Equal(2f, rootA.LastFragmentButtonPaddingTop);
        Assert.Equal(6f, rootA.LastFragmentButtonPaddingLeft);
        Assert.Equal(fullB, controllerB.FullRenderCount);
    }

    [Fact]
    public void F2_WarmedFullStack_D9a_A9b_B9b_ZeroGcBytes()
    {
        using CompiledF2Bundle bundle = CompileB9bBundle();

        using var coordinator = new HostAppearanceCoordinator(
            bundle.AllProviders,
            initialSystem: bundle.GlassId,
            initialColorScheme: ColorScheme.Light,
            initialOsScheme: SystemColorScheme.Light,
            coalesceNotifications: true);

        var rootA = new F2WindowRoot(bundle.CreateSurfaceCard);
        var rootB = new F2WindowRoot(bundle.CreateSurfaceCard);
        var sceneA = new ComponentScene<F2WindowRoot>(rootA, initialPalette: ThemePalettes.Light);
        var sceneB = new ComponentScene<F2WindowRoot>(rootB, initialPalette: ThemePalettes.Light);
        using var arenaA = new FrameArena();
        using var arenaB = new FrameArena();
        var rendererA = new F2TrackingRenderer();
        var rendererB = new F2TrackingRenderer();
        ViewportMetrics metrics = ViewportMetrics.FromLogical(800f, 600f, 1f);

        var controllerA = new FrameLoopController(sceneA, arenaA, rendererA, metrics);
        var controllerB = new FrameLoopController(sceneB, arenaB, rendererB, metrics);
        using IWindowAppearanceHandle winA = coordinator.AttachWindow(controllerA);
        using IWindowAppearanceHandle winB = coordinator.AttachWindow(controllerB);

        // Warm up both windows across Glass <-> Compact and Light <-> Dark cycles.
        Assert.Equal(FrameStepKind.FullRender, controllerA.StepIfDirty().Kind);
        Assert.Equal(FrameStepKind.FullRender, controllerB.StepIfDirty().Kind);
        for (int i = 0; i < 6; i++)
        {
            Assert.True(winB.SetColorScheme((i & 1) == 0 ? ColorScheme.Dark : ColorScheme.Light));
            Assert.Equal(FrameStepKind.CachedThemeRedraw, controllerB.StepIfDirty().Kind);
            Assert.True(winB.SetDesignSystem((i & 1) == 0 ? bundle.CompactId : bundle.GlassId));
            Assert.Equal(FrameStepKind.FullRender, controllerB.StepIfDirty().Kind);
            Assert.Equal(FrameStepKind.Idle, controllerA.StepIfDirty().Kind);
        }

        // Measure 20 full steady-state switches (20 palette-only + 20 layout switches) across the combined D9a+A9b+B9b stack.
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            _ = winB.SetColorScheme((i & 1) == 0 ? ColorScheme.Dark : ColorScheme.Light);
            FrameStepResult pal = controllerB.StepIfDirty();
            if (pal.Kind != FrameStepKind.CachedThemeRedraw)
            {
                throw new InvalidOperationException($"Expected CachedThemeRedraw, got {pal.Kind}.");
            }

            _ = winB.SetDesignSystem((i & 1) == 0 ? bundle.CompactId : bundle.GlassId);
            FrameStepResult full = controllerB.StepIfDirty();
            if (full.Kind != FrameStepKind.FullRender)
            {
                throw new InvalidOperationException($"Expected FullRender, got {full.Kind}.");
            }

            FrameStepResult idleA = controllerA.StepIfDirty();
            if (idleA.Kind != FrameStepKind.Idle)
            {
                throw new InvalidOperationException($"Expected Window A Idle, got {idleA.Kind}.");
            }
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
    }

    private static bool HasBackdropGlassInArena(FrameArena arena)
    {
        ReadOnlySpan<GpuFxDescriptor> fxs = arena.ActiveFxDescriptors;
        for (int i = 0; i < fxs.Length; i++)
        {
            if (fxs[i].Kind is GpuFxKind.LiquidGlass or GpuFxKind.FlutedGlass)
            {
                return true;
            }
        }

        return false;
    }

    private static unsafe bool HasRoundedXlSurfaceInArena(FrameArena arena)
    {
        FramePacket packet = arena.BuildPacket();
        for (uint i = 0; i < packet.NodeCount; i++)
        {
            ElementNode* node = packet.Nodes + i;
            if (MathF.Abs(node->Style.BorderRadius.TopLeft - 14f) < 0.01f &&
                MathF.Abs(node->Style.BorderRadius.BottomRight - 14f) < 0.01f)
            {
                return true;
            }
        }

        return false;
    }

    private sealed class F2WindowRoot : RaviaComponent
    {
        private readonly Func<RaviaComponent> _surfaceCardFactory;
        private F2CleanSibling? _cleanSibling;

        public F2WindowRoot(Func<RaviaComponent> surfaceCardFactory)
        {
            _surfaceCardFactory = surfaceCardFactory;
        }

        public int CleanSiblingRenderCount => _cleanSibling?.RenderCount ?? 0;
        public int FragmentRenderCount { get; private set; }
        public float LastFragmentButtonPaddingTop { get; private set; }
        public float LastFragmentButtonPaddingLeft { get; private set; }
        public ComponentId FragmentHostMountedId { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Style.Default, componentId: b.OwnerId.Value, stableKey: 1u);

            if (!b.TryGetChild(b.OwnerId, 1u, 1u, out F2CleanSibling? clean, out ComponentId cleanId))
            {
                clean = new F2CleanSibling();
                cleanId = b.MountChild(b.OwnerId, 1u, 1u, clean);
            }

            _cleanSibling = clean;
            b.RenderChild(clean, cleanId, paramsChanged: false);

            var frag = new RenderFragment(
                this,
                b.OwnerId,
                static (object o, scoped ref FrameBuilder fb, ComponentId _, uint _) =>
                    ((F2WindowRoot)o).RenderCachedFragment(ref fb));

            if (!b.TryGetChild(b.OwnerId, 2u, 2u, out F2ScopedFragmentHost? fragHost, out ComponentId fragHostId))
            {
                fragHost = new F2ScopedFragmentHost(frag);
                fragHostId = b.MountChild(b.OwnerId, 2u, 2u, fragHost);
            }

            FragmentHostMountedId = fragHostId;
            b.RenderChild(fragHost, fragHostId, paramsChanged: false);

            if (!b.TryGetChild(b.OwnerId, 3u, 3u, out RaviaComponent? card, out ComponentId cardId))
            {
                card = _surfaceCardFactory();
                cardId = b.MountChild(b.OwnerId, 3u, 3u, card);
            }

            b.RenderChild(card, cardId, paramsChanged: false);

            b.CloseCol();
        }

        private void RenderCachedFragment(ref FrameBuilder b)
        {
            FragmentRenderCount++;
            ComponentStyleContext ctx = b.GetComponentStyle(PrimitiveStyleTargets.Button);
            StyleOverride resolved = ctx.ResolveRoot(StyleOverride.Empty, StyleOverride.Empty);
            Style style = b.BuildStyle(Style.Default, in resolved);
            LastFragmentButtonPaddingTop = style.Padding.Top;
            LastFragmentButtonPaddingLeft = style.Padding.Left;
            StyleOverride empty = StyleOverride.Empty;
            _ = b.Button("Save"u8, key: 10u, in empty);
        }
    }

    private sealed class F2CleanSibling : RaviaComponent
    {
        public int RenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            Style box = Style.Default with { Width = Dimension.Px(80f), Height = Dimension.Px(24f) };
            _ = b.Box(in box, componentId: b.OwnerId.Value, stableKey: 1u);
        }
    }

    private sealed class F2ScopedFragmentHost : RaviaComponent
    {
        private static readonly StyleScopeId EditorScope = StyleScopeId.FromName("editor");
        private readonly RenderFragment _fragment;

        public F2ScopedFragmentHost(RenderFragment fragment) => _fragment = fragment;

        public override void Render(scoped ref FrameBuilder b)
        {
            using StyleScopeHandle scope = b.PushStyleScope(EditorScope);
            _ = b.OpenCol(Style.Default, componentId: b.OwnerId.Value, stableKey: 1u);
            _fragment.Invoke(ref b);
            b.CloseCol();
        }
    }

    private sealed class F2TrackingRenderer : IFrameRenderer
    {
        public RaviaRenderStats RenderFrame(FrameArena arena) => new(1, arena.NodeCount, 0, 0);
        public RaviaRenderStats RedrawCached() => new(1, 1, 0, 0);
        public bool TryRedrawCached(out RaviaRenderStats stats)
        {
            stats = RedrawCached();
            return true;
        }

        public void Resize(uint width, uint height) { }
        public void SetTheme(in ThemePalette palette) { }
        public bool SetTransparentSwapchain(bool enabled) => true;
        public void Dispose() { }
    }

    private sealed class CompiledF2Bundle : IDisposable
    {
        private readonly AssemblyLoadContext _alc;
        private readonly Type _surfaceCardType;

        public CompiledF2Bundle(
            AssemblyLoadContext alc,
            IStyleProvider[] allProviders,
            IStyleProvider glass,
            IStyleProvider compact,
            DesignSystemId defaultId,
            DesignSystemId paintBaseId,
            DesignSystemId paintAltId,
            DesignSystemId glassId,
            DesignSystemId compactId,
            Type surfaceCardType)
        {
            _alc = alc;
            AllProviders = allProviders;
            Glass = glass;
            Compact = compact;
            DefaultId = defaultId;
            PaintBaseId = paintBaseId;
            PaintAltId = paintAltId;
            GlassId = glassId;
            CompactId = compactId;
            _surfaceCardType = surfaceCardType;
        }

        public IStyleProvider[] AllProviders { get; }
        public IStyleProvider Glass { get; }
        public IStyleProvider Compact { get; }
        public DesignSystemId DefaultId { get; }
        public DesignSystemId PaintBaseId { get; }
        public DesignSystemId PaintAltId { get; }
        public DesignSystemId GlassId { get; }
        public DesignSystemId CompactId { get; }

        public RaviaComponent CreateSurfaceCard() =>
            (RaviaComponent)(Activator.CreateInstance(_surfaceCardType)
                ?? throw new InvalidOperationException("Failed to instantiate compiled F2SurfaceCard."));

        public void Dispose() => _alc.Unload();
    }

    private static CompiledF2Bundle CompileB9bBundle()
    {
        string compilerDllPath = FindCompilerAssemblyPath();
        var compilerAlc = new AssemblyLoadContext("F2CompilerLoader", isCollectible: true);
        try
        {
            Assembly compilerAsm = compilerAlc.LoadFromAssemblyPath(compilerDllPath);
            IIncrementalGenerator stylesheetGen = (IIncrementalGenerator)Activator.CreateInstance(
                compilerAsm.GetType("Ravia.Compiler.Styling.RaviaStylesheetGenerator", throwOnError: true)!)!;
            IIncrementalGenerator razorGen = (IIncrementalGenerator)Activator.CreateInstance(
                compilerAsm.GetType("Ravia.Compiler.RaviaRazorGenerator", throwOnError: true)!)!;

            var parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
            var refs = CollectMetadataReferences();
            CSharpCompilation compilation = CSharpCompilation.Create(
                assemblyName: "F2CompiledApp",
                syntaxTrees: [CSharpSyntaxTree.ParseText("namespace F2CompiledApp;", parseOpts, path: "/f2/Empty.cs")],
                references: refs,
                options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));

            ImmutableArray<AdditionalText> additionalTexts =
            [
                new InMemoryAdditionalText("/f2/ravia.theme.css", ThemeCss),
                new InMemoryAdditionalText("/f2/Styles/Default.ravia.css", DefaultCss),
                new InMemoryAdditionalText("/f2/Styles/PaintBase.ravia.css", PaintBaseCss),
                new InMemoryAdditionalText("/f2/Styles/PaintAlt.ravia.css", PaintAltCss),
                new InMemoryAdditionalText("/f2/Styles/Glass.ravia.css", GlassCss),
                new InMemoryAdditionalText("/f2/Styles/Compact.ravia.css", CompactCss),
                new InMemoryAdditionalText("/f2/F2SurfaceCard.ravia", SurfaceCardRazor),
            ];

            GeneratorDriver driver = CSharpGeneratorDriver.Create(
                generators: [stylesheetGen.AsSourceGenerator(), razorGen.AsSourceGenerator()],
                additionalTexts: additionalTexts,
                parseOptions: parseOpts,
                optionsProvider: new F2OptionsProvider("F2CompiledApp", "/f2"));

            driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation outputCompilation, out ImmutableArray<Diagnostic> genDiags);
            Assert.DoesNotContain(genDiags, d => d.Severity == DiagnosticSeverity.Error);

            using var peStream = new MemoryStream();
            var emitResult = outputCompilation.Emit(peStream);
            Assert.True(emitResult.Success, string.Join(Environment.NewLine, emitResult.Diagnostics));

            peStream.Position = 0;
            var appAlc = new AssemblyLoadContext("F2CompiledAppAlc", isCollectible: true);
            Assembly appAsm = appAlc.LoadFromStream(peStream);

            Type providersType = appAsm.GetType("F2CompiledApp.RaviaStyleProviders", throwOnError: true)!;
            Type designSystemsType = appAsm.GetType("F2CompiledApp.DesignSystems", throwOnError: true)!;
            Type surfaceCardType = appAsm.GetType("F2CompiledApp.F2SurfaceCard", throwOnError: true)!;

            var allProviders = (IStyleProvider[])providersType.GetProperty("All")!.GetValue(null)!;
            var glass = (IStyleProvider)providersType.GetProperty("Glass")!.GetValue(null)!;
            var compact = (IStyleProvider)providersType.GetProperty("Compact")!.GetValue(null)!;
            var defaultId = (DesignSystemId)designSystemsType.GetProperty("Default")!.GetValue(null)!;
            var paintBaseId = (DesignSystemId)designSystemsType.GetProperty("PaintBase")!.GetValue(null)!;
            var paintAltId = (DesignSystemId)designSystemsType.GetProperty("PaintAlt")!.GetValue(null)!;
            var glassId = (DesignSystemId)designSystemsType.GetProperty("Glass")!.GetValue(null)!;
            var compactId = (DesignSystemId)designSystemsType.GetProperty("Compact")!.GetValue(null)!;

            return new CompiledF2Bundle(
                appAlc,
                allProviders,
                glass,
                compact,
                defaultId,
                paintBaseId,
                paintAltId,
                glassId,
                compactId,
                surfaceCardType);
        }
        finally
        {
            compilerAlc.Unload();
        }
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
        DirectoryInfo? dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            string primaryCandidate = Path.Combine(dir.FullName, "src", "Ravia.Compiler", "bin", primaryConfig, "netstandard2.0", "Ravia.Compiler.dll");
            if (File.Exists(primaryCandidate))
            {
                return primaryCandidate;
            }

            string fallbackCandidate = Path.Combine(dir.FullName, "src", "Ravia.Compiler", "bin", fallbackConfig, "netstandard2.0", "Ravia.Compiler.dll");
            if (File.Exists(fallbackCandidate))
            {
                return fallbackCandidate;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException("Could not locate Ravia.Compiler.dll under repository src/Ravia.Compiler/bin/.");
    }

    private static List<MetadataReference> CollectMetadataReferences()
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

        string raviaLoc = typeof(ComponentHost).Assembly.Location;
        if (!string.IsNullOrEmpty(raviaLoc) && seen.Add(raviaLoc))
        {
            refs.Add(MetadataReference.CreateFromFile(raviaLoc));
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

    private sealed class F2OptionsProvider(string rootNamespace, string projectDir) : AnalyzerConfigOptionsProvider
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
}
