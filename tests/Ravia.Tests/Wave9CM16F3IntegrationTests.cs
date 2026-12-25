using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Ravia.Controls;
using Ravia.Diagnostics;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Wave <c>9C</c> serial cross-lane integration proof (<c>F3</c>): compiles a real consumer assembly
/// with <c>B9c</c> (<c>RaviaStylesheetGenerator</c> + <c>RaviaRazorGenerator</c>) referencing precompiled
/// <c>Ravia.Controls</c> (<c>C9b</c> auto-manifest + 55 adopted controls) and <c>Ravia.M16.FixtureLib</c>
/// (<c>Acme/*</c>), proving:
/// <list type="bullet">
///   <item><description><see cref="Chip.Variant"/> (<see cref="ChipVariant"/>), <see cref="ColorPicker.Variant"/>, <see cref="Tabs.Variant"/>, and <see cref="TabBar.Variant"/> are preserved verbatim alongside <c>StyleVariant</c> and <c>Unstyled</c>.</description></item>
///   <item><description>Local <c>Class="px-5"</c> and explicit clears (<c>border-0</c>, <c>backdrop-glass-none</c>) win across assembly boundaries on both <c>Ravia.Controls</c> and <c>Acme/Button</c> without clobbering scoped vertical padding or unrelated channels.</description></item>
///   <item><description><c>E9a</c> (<see cref="EffectiveStyleInspector"/>) accurately inspects real <c>B9c</c>-generated <see cref="ImmutableStyleProvider"/> tables for <c>C9b</c> targets with real <c>Styles/*.ravia.css</c> source spans, winning/discarded layers, and <c>0 B</c> steady-state GC.</description></item>
/// </list>
/// </summary>
public sealed class Wave9CM16F3IntegrationTests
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
        Button.primary { background: var(--color-brand); }
        Ravia.Controls/Chip { padding: 6px 14px; border-width: 1px; border-radius: 12px; }
        Ravia.Controls/Chip.primary { background: var(--color-brand); }
        Ravia.Controls/NumericField { padding: 6px 10px; border-width: 2px; border-radius: 10px; }
        Ravia.Controls/ColorPicker { padding: 4px 8px; }
        Ravia.Controls/ColorPicker.primary { border-width: 2px; }
        Ravia.Controls/Tabs { gap: 6px; }
        Ravia.Controls/Tabs.primary { border-width: 1px; }
        Ravia.Controls/TabBar { padding: 4px 8px; }
        Ravia.Controls/TabBar.primary { border-width: 2px; }
        Acme/Button { @apply px-4 py-2; text-color: var(--color-content); }
        Acme/Button.primary { background: var(--color-brand); }
        @scope editor {
            Button { padding: 4px 8px; }
            Ravia.Controls/Chip { padding: 4px 10px; }
            Acme/Button { padding: 4px 8px; }
        }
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
        Button.primary { background: var(--color-brand); }
        Ravia.Controls/Chip { @apply glass; padding: 6px 14px; border-width: 1px; border-radius: 16px; }
        Ravia.Controls/Chip.primary { background: var(--color-brand); }
        Ravia.Controls/NumericField { @apply glass; padding: 6px 10px; border-width: 2px; border-radius: 12px; }
        Ravia.Controls/ColorPicker { padding: 6px 10px; }
        Ravia.Controls/ColorPicker.primary { border-width: 2px; }
        Ravia.Controls/Tabs { gap: 8px; }
        Ravia.Controls/Tabs.primary { border-width: 1px; }
        Ravia.Controls/TabBar { padding: 6px 10px; }
        Ravia.Controls/TabBar.primary { border-width: 2px; }
        Acme/Button { @apply glass px-4 py-2 rounded-xl; min-width: 96px; text-color: var(--color-content); }
        Acme/Button.primary { background: var(--color-brand); }
        @scope editor {
            Button { padding: 4px 8px; }
            Ravia.Controls/Chip { padding: 4px 10px; }
            Acme/Button { padding: 4px 8px; }
        }
        """;

    private const string CompactCss = """
        @theme { --spacing-control: 4px; }
        .surface { border-width: 0px; background: #E4E4E7FF; }
        Button { padding: 4px 8px; width: 120px; text-color: var(--color-content); }
        Button.primary { background: var(--color-brand); }
        Ravia.Controls/Chip { padding: 2px 6px; border-width: 1px; border-radius: 6px; }
        Ravia.Controls/Chip.primary { background: var(--color-brand); }
        Ravia.Controls/NumericField { padding: 2px 6px; border-width: 1px; border-radius: 6px; }
        Ravia.Controls/ColorPicker { padding: 2px 4px; }
        Ravia.Controls/ColorPicker.primary { border-width: 1px; }
        Ravia.Controls/Tabs { gap: 2px; }
        Ravia.Controls/Tabs.primary { border-width: 1px; }
        Ravia.Controls/TabBar { padding: 2px 4px; }
        Ravia.Controls/TabBar.primary { border-width: 1px; }
        Acme/Button { padding: 4px 8px; width: 120px; text-color: var(--color-content); }
        Acme/Button.primary { background: var(--color-brand); }
        @scope editor {
            Button { padding: 2px 6px; }
            Ravia.Controls/Chip { padding: 2px 8px; }
            Acme/Button { padding: 2px 6px; }
        }
        """;

    private const string F3ConsumerViewRazor = """
        @namespace F3CompiledApp
        @using Acme.Controls
        @using Ravia.Controls

        <Col>
            <StyleScope Name="editor">
                <Chip Label="ScopedPrimary" Variant="Outlined" StyleVariant="primary" Class="px-5" TestId="f3-chip-scoped" />
                <Chip Label="UnstyledFilled" Variant="Filled" Unstyled="true" Class="px-5" TestId="f3-chip-unstyled" />
                <NumericField Value="42" Class="px-5 border-0" TestId="f3-num" />
                <Acme.Controls.Button Variant="primary" Class="px-5" Label="AcmeScoped" />
            </StyleScope>
            <ColorPicker Variant="Compact" StyleVariant="primary" Class="px-5" />
            <Tabs Variant="Pill" StyleVariant="primary" />
            <TabBar Variant="Underline" StyleVariant="primary" Class="px-5" />
        </Col>
        """;

    [Fact]
    public void F3_B9cPlusC9b_ChipVariantPreservedLocalClassWinsAcrossAssembliesAndZeroGc()
    {
        (Assembly asm, AssemblyLoadContext alc) = CompileF3ConsumerAssembly();
        try
        {
            Type providersType = asm.GetType("F3CompiledApp.RaviaStyleProviders", throwOnError: true)!;
            Type selectorsTargetsType = asm.GetType("F3CompiledApp.RaviaStyleTargets", throwOnError: true)!;
            Type selectorsVariantsType = asm.GetType("F3CompiledApp.RaviaStyleVariants", throwOnError: true)!;
            Type selectorsScopesType = asm.GetType("F3CompiledApp.RaviaStyleScopes", throwOnError: true)!;
            Type viewType = asm.GetType("F3CompiledApp.F3ConsumerView", throwOnError: true)!;

            // Verify B9c generated selectors imported C9b Ravia.Controls auto-manifest & Acme manifest cleanly.
            var chipTarget = (StyleTargetId)selectorsTargetsType.GetProperty("Chip")!.GetValue(null)!;
            var primaryVariant = (StyleVariantId)selectorsVariantsType.GetProperty("Primary")!.GetValue(null)!;
            var editorScope = (StyleScopeId)selectorsScopesType.GetProperty("Editor")!.GetValue(null)!;
            Assert.Equal(RaviaControlStyleTargets.Chip, chipTarget);
            Assert.Equal(StyleVariantId.FromName("primary"), primaryVariant);
            Assert.Equal(StyleScopeId.FromName("editor"), editorScope);

            var glass = (IStyleProvider)providersType.GetProperty("Glass")!.GetValue(null)!;
            var compact = (IStyleProvider)providersType.GetProperty("Compact")!.GetValue(null)!;
            var def = (IStyleProvider)providersType.GetProperty("Default")!.GetValue(null)!;

            var root = (RaviaComponent)Activator.CreateInstance(viewType)!;
            var host = new ComponentHost();
            ComponentId rootId = host.MountRoot(root);
            using var arena = new FrameArena();

            // 1. Render under Glass
            host.AttachStyleProvider(glass);
            RenderHost(host, rootId, arena);

            // Find mounted C9b Chip instances and verify domain Variant enums are preserved alongside StyleVariant/Unstyled!
            var chips = new List<Chip>();
            var acmeButtons = new List<Acme.Controls.Button>();
            var numericFields = new List<NumericField>();
            var colorPickers = new List<ColorPicker>();
            var tabsList = new List<Tabs>();
            var tabBars = new List<TabBar>();

            CollectMountedComponents(host, arena, chips, acmeButtons, numericFields, colorPickers, tabsList, tabBars);

            Assert.Equal(2, chips.Count);
            Chip scopedChip = Assert.Single(chips, static c => c.Label == "ScopedPrimary");
            Chip unstyledChip = Assert.Single(chips, static c => c.Label == "UnstyledFilled");
            Assert.Equal(ChipVariant.Outlined, scopedChip.Variant);
            Assert.Equal(primaryVariant, scopedChip.StyleVariant);
            Assert.False(scopedChip.Unstyled);
            Assert.Equal(ChipVariant.Filled, unstyledChip.Variant);
            Assert.True(unstyledChip.Unstyled);

            // Preserve all 3 other domain Variant controls alongside StyleVariant!
            ColorPicker picker = Assert.Single(colorPickers);
            Assert.Equal(ColorPickerVariant.Compact, picker.Variant);
            Assert.Equal(primaryVariant, picker.StyleVariant);
            Tabs tabs = Assert.Single(tabsList);
            Assert.Equal(TabBarVariant.Pill, tabs.Variant);
            Assert.Equal(primaryVariant, tabs.StyleVariant);
            TabBar tabBar = Assert.Single(tabBars, static tb => tb.Variant == TabBarVariant.Underline);
            Assert.Equal(primaryVariant, tabBar.StyleVariant);

            // Verify Glass cascade on real C9b Chip: local px-5 (20px) lives on interactive body (no dead zone), @scope editor (4px) wins vertical on outer, Glass radius (16px) & FX survive!
            int scopedChipBodyIdx = FindFirstNodeForComponent(arena, host, scopedChip);
            int scopedChipIdx = FindParentNode(arena, scopedChipBodyIdx);
            Assert.True(scopedChipIdx >= 0);
            ref readonly ElementNode scopedChipGlass = ref arena.ActiveNodes[scopedChipIdx];
            ref readonly ElementNode scopedChipBodyGlass = ref arena.ActiveNodes[scopedChipBodyIdx];
            Assert.Equal(0f, scopedChipGlass.Style.Padding.Left);
            Assert.Equal(0f, scopedChipGlass.Style.Padding.Right);
            Assert.Equal(20f, scopedChipBodyGlass.Style.Padding.Left);
            Assert.Equal(20f, scopedChipBodyGlass.Style.Padding.Right);
            Assert.Equal(4f, scopedChipGlass.Style.Padding.Top);
            Assert.Equal(4f, scopedChipGlass.Style.Padding.Bottom);
            Assert.Equal(16f, scopedChipGlass.Style.BorderRadius.TopLeft);
            Assert.True(arena.GetNodeFxDescriptors((uint)scopedChipIdx).Length > 0);

            // Verify Unstyled Chip: local px-5 (20px) lives on interactive body, Glass FX & global border/radius stripped!
            int unstyledChipBodyIdx = FindFirstNodeForComponent(arena, host, unstyledChip);
            int unstyledChipIdx = FindParentNode(arena, unstyledChipBodyIdx);
            Assert.True(unstyledChipIdx >= 0);
            ref readonly ElementNode unstyledChipNode = ref arena.ActiveNodes[unstyledChipIdx];
            ref readonly ElementNode unstyledChipBodyNode = ref arena.ActiveNodes[unstyledChipBodyIdx];
            Assert.Equal(0f, unstyledChipNode.Style.Padding.Left);
            Assert.Equal(0f, unstyledChipNode.Style.Padding.Right);
            Assert.Equal(20f, unstyledChipBodyNode.Style.Padding.Left);
            Assert.Equal(20f, unstyledChipBodyNode.Style.Padding.Right);
            Assert.Equal(0f, unstyledChipNode.Style.BorderWidth);
            Assert.Equal(0, arena.GetNodeFxDescriptors((uint)unstyledChipIdx).Length);

            // Verify C9b NumericField root wrapper: local px-5 border-0 wins across assembly boundary while Glass radius (12px) & vertical padding (6px) survive!
            NumericField numField = Assert.Single(numericFields);
            int numIdx = FindFirstNodeForComponent(arena, host, numField);
            Assert.True(numIdx >= 0);
            ref readonly ElementNode numGlass = ref arena.ActiveNodes[numIdx];
            Assert.Equal(20f, numGlass.Style.Padding.Left);
            Assert.Equal(20f, numGlass.Style.Padding.Right);
            Assert.Equal(6f, numGlass.Style.Padding.Top);
            Assert.Equal(0f, numGlass.Style.BorderWidth);
            Assert.Equal(12f, numGlass.Style.BorderRadius.TopLeft);

            // Verify cross-assembly Acme/Button: local px-5 wins horizontal while @scope editor (4px) vertical + Glass FX survive!
            Acme.Controls.Button acmeBtn = Assert.Single(acmeButtons);
            int acmeIdx = FindFirstNodeForComponent(arena, host, acmeBtn);
            Assert.True(acmeIdx >= 0);
            ref readonly ElementNode acmeGlass = ref arena.ActiveNodes[acmeIdx];
            Assert.Equal(20f, acmeGlass.Style.Padding.Left);
            Assert.Equal(20f, acmeGlass.Style.Padding.Right);
            Assert.Equal(4f, acmeGlass.Style.Padding.Top);
            Assert.True(arena.GetNodeFxDescriptors((uint)acmeIdx).Length > 0);

            // 2. Switch live Glass -> Compact without remounting!
            host.AttachStyleProvider(compact);
            RenderHost(host, rootId, arena);

            scopedChipBodyIdx = FindFirstNodeForComponent(arena, host, scopedChip);
            scopedChipIdx = FindParentNode(arena, scopedChipBodyIdx);
            ref readonly ElementNode scopedChipCompact = ref arena.ActiveNodes[scopedChipIdx];
            ref readonly ElementNode scopedChipBodyCompact = ref arena.ActiveNodes[scopedChipBodyIdx];
            Assert.Equal(0f, scopedChipCompact.Style.Padding.Left);
            Assert.Equal(0f, scopedChipCompact.Style.Padding.Right);
            Assert.Equal(20f, scopedChipBodyCompact.Style.Padding.Left);
            Assert.Equal(20f, scopedChipBodyCompact.Style.Padding.Right);
            Assert.Equal(2f, scopedChipCompact.Style.Padding.Top);
            Assert.Equal(6f, scopedChipCompact.Style.BorderRadius.TopLeft);
            Assert.Equal(0, arena.GetNodeFxDescriptors((uint)scopedChipIdx).Length);

            acmeIdx = FindFirstNodeForComponent(arena, host, acmeBtn);
            ref readonly ElementNode acmeCompact = ref arena.ActiveNodes[acmeIdx];
            Assert.Equal(20f, acmeCompact.Style.Padding.Left);
            Assert.Equal(2f, acmeCompact.Style.Padding.Top);
            Assert.Equal(120f, acmeCompact.Style.Width.Value);
            Assert.Equal(0, arena.GetNodeFxDescriptors((uint)acmeIdx).Length);

            // 3. Steady-state 0 B GC across repeated Default -> Glass -> Compact switches!
            for (int w = 0; w < 6; w++)
            {
                host.AttachStyleProvider(w % 3 == 0 ? def : w % 3 == 1 ? glass : compact);
                RenderHost(host, rootId, arena);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 30; i++)
            {
                host.AttachStyleProvider(i % 3 == 0 ? def : i % 3 == 1 ? glass : compact);
                RenderHost(host, rootId, arena);
            }

            long after = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(0L, after - before);
        }
        finally
        {
            alc.Unload();
        }
    }

    [Fact]
    public void F3_E9aInspectsB9cGeneratedProvidersAndC9bControlsWithRealSourceSpans()
    {
        (Assembly asm, AssemblyLoadContext alc) = CompileF3ConsumerAssembly();
        try
        {
            Type providersType = asm.GetType("F3CompiledApp.RaviaStyleProviders", throwOnError: true)!;
            var glass = (ImmutableStyleProvider)providersType.GetProperty("Glass")!.GetValue(null)!;
            var compact = (ImmutableStyleProvider)providersType.GetProperty("Compact")!.GetValue(null)!;

            var names = new EffectiveStyleNameTable()
                .AddTarget(RaviaControlStyleTargets.Chip, "Ravia.Controls/Chip")
                .AddScope(StyleScopeId.FromName("editor"), "editor")
                .AddVariant(StyleVariantId.FromName("primary"), "primary");

            // Inspect real B9c-generated Glass provider targeting C9b Ravia.Controls/Chip inside @scope editor + Variant=primary + local px-5!
            StyleScopeChain scopes = StyleScopeChain.Empty.Push(StyleScopeId.FromName("editor"));
            var req = new EffectiveStyleInspectionRequest
            {
                Provider = glass,
                Target = RaviaControlStyleTargets.Chip,
                Part = StylePartId.None,
                Variant = StyleVariantId.FromName("primary"),
                IsUnstyled = false,
                ActiveConditions = StyleConditionFlags.None,
                Breakpoint = StyleBreakpointBucket.None,
                Scopes = scopes,
                VisualDefaults = StyleOverride.Empty.WithBorderWidth(1f).WithBorderRadius(Corners.All(999f)),
                LocalClassOverride = StyleOverride.Empty.WithPaddingLeft(20f).WithPaddingRight(20f),
                LocalStyleOverride = StyleOverride.None,
                Names = names,
            };

            DiagnosticsEffectiveStyleInspection glassReport = EffectiveStyleInspector.Inspect(req, out StyleOverride glassResolved);
            Assert.Equal("Glass", glassReport.DesignSystem.DesignSystemName);
            Assert.True(glassReport.DesignSystem.HasDebugMetadata);
            Assert.Equal("Ravia.Controls/Chip", glassReport.TargetName);
            Assert.Equal("editor", Assert.Single(glassReport.ScopeChain).ScopeName);

            // LocalClass px-5 wins padding-left (20px) and demotes @scope editor (10px) and GlobalBase (14px) into Discarded with real Styles/Glass.ravia.css spans!
            Assert.True(glassReport.TryGetProperty("padding-left", out DiagnosticsStylePropertyEntry? pl));
            Assert.Equal(StyleOrigin.LocalClass, pl!.Winner!.Origin);
            Assert.Equal("20px", pl.Winner.FormattedValue);
            Assert.True(pl.Discarded.Length >= 2);
            Assert.Contains(pl.Discarded, static d =>
                d.Origin == StyleOrigin.Scope &&
                d.SourceFile is not null &&
                d.SourceFile.EndsWith("Glass.ravia.css", StringComparison.Ordinal) &&
                d.Line > 0);
            Assert.Contains(pl.Discarded, static d =>
                d.Origin == StyleOrigin.GlobalBase &&
                d.SourceFile is not null &&
                d.SourceFile.EndsWith("Glass.ravia.css", StringComparison.Ordinal) &&
                d.Line > 0);

            // Scope editor wins padding-top (4px) and demotes GlobalBase (6px) with real source spans!
            Assert.True(glassReport.TryGetProperty("padding-top", out DiagnosticsStylePropertyEntry? pt));
            Assert.Equal(StyleOrigin.Scope, pt!.Winner!.Origin);
            Assert.Equal("4px", pt.Winner.FormattedValue);
            Assert.NotNull(pt.Winner.SourceFile);
            Assert.EndsWith("Glass.ravia.css", pt.Winner.SourceFile, StringComparison.Ordinal);
            Assert.True(pt.Winner.Line > 0);

            // Variant primary wins background and demotes GlobalBase Glass background!
            Assert.True(glassReport.TryGetProperty("background", out DiagnosticsStylePropertyEntry? bg));
            Assert.Equal(StyleOrigin.Variant, bg!.Winner!.Origin);
            Assert.Contains(bg.Discarded, static d => d.Origin == StyleOrigin.GlobalBase);

            // Parity check against ComponentStyleContext.ResolveRoot on the exact same B9c provider!
            var ctx = new ComponentStyleContext(
                glass,
                RaviaControlStyleTargets.Chip,
                StyleVariantId.FromName("primary"),
                isUnstyled: false,
                StyleConditionFlags.None,
                StyleBreakpointBucket.None,
                in scopes);
            StyleOverride expected = ctx.ResolveRoot(
                StyleOverride.Empty.WithBorderWidth(1f).WithBorderRadius(Corners.All(999f)),
                StyleOverride.Empty.WithPaddingLeft(20f).WithPaddingRight(20f));
            Assert.Equal(expected, glassResolved);

            // Switch to B9c-generated Compact provider: scope vertical drops to 2px, px-5 still wins, Glass FX disappears!
            var compactReq = new EffectiveStyleInspectionRequest
            {
                Provider = compact,
                Target = req.Target,
                Part = req.Part,
                Variant = req.Variant,
                IsUnstyled = req.IsUnstyled,
                ActiveConditions = req.ActiveConditions,
                Breakpoint = req.Breakpoint,
                Scopes = req.Scopes,
                VisualDefaults = req.VisualDefaults,
                LocalClassOverride = req.LocalClassOverride,
                LocalStyleOverride = req.LocalStyleOverride,
                Names = req.Names,
            };
            DiagnosticsEffectiveStyleInspection compactReport = EffectiveStyleInspector.Inspect(compactReq, out _);
            Assert.Equal("Compact", compactReport.DesignSystem.DesignSystemName);
            Assert.True(compactReport.TryGetProperty("padding-top", out DiagnosticsStylePropertyEntry? compactPt));
            Assert.Equal("2px", compactPt!.Winner!.FormattedValue);
            Assert.False(compactReport.TryGetProperty("backdrop-glass", out _));
        }
        finally
        {
            alc.Unload();
        }
    }

    private static void RenderHost(ComponentHost host, ComponentId rootId, FrameArena arena)
    {
        InteractionSnapshot snap = default;
        host.BeginRenderFrame();
        FrameBuilder b = arena.BeginFrame(800f, 600f, 1f, in snap, host);
        host.RenderRoot(ref b, rootId);
        host.PruneUnvisitedChildren();
    }

    private static int FindParentNode(FrameArena arena, int childIdx)
    {
        if (childIdx < 0)
        {
            return -1;
        }

        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int p = 0; p < nodes.Length; p++)
        {
            uint cur = nodes[p].FirstChildIndex;
            while (cur != ElementNode.NoneIndex && cur < (uint)nodes.Length)
            {
                if ((int)cur == childIdx)
                {
                    return p;
                }

                cur = nodes[(int)cur].NextSiblingIndex;
            }
        }

        return -1;
    }

    private static int FindFirstNodeForComponent(FrameArena arena, ComponentHost host, RaviaComponent target)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            uint cid = nodes[i].ComponentId;
            if (cid != 0u &&
                host.TryGetComponent(new ComponentId(cid), out RaviaComponent? comp) &&
                ReferenceEquals(comp, target))
            {
                return i;
            }
        }

        return -1;
    }

    private static void CollectMountedComponents(
        ComponentHost host,
        FrameArena arena,
        List<Chip> chips,
        List<Acme.Controls.Button> acmeButtons,
        List<NumericField> numericFields,
        List<ColorPicker> colorPickers,
        List<Tabs> tabs,
        List<TabBar> tabBars)
    {
        var seen = new HashSet<uint>();
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            uint cid = nodes[i].ComponentId;
            if (cid == 0u || !seen.Add(cid) ||
                !host.TryGetComponent(new ComponentId(cid), out RaviaComponent? comp) ||
                comp is null)
            {
                continue;
            }

            switch (comp)
            {
                case Chip c: chips.Add(c); break;
                case Acme.Controls.Button b: acmeButtons.Add(b); break;
                case NumericField n: numericFields.Add(n); break;
                case ColorPicker cp: colorPickers.Add(cp); break;
                case Tabs t: tabs.Add(t); break;
                case TabBar tb: tabBars.Add(tb); break;
            }
        }
    }

    private static (Assembly Assembly, AssemblyLoadContext LoadContext) CompileF3ConsumerAssembly()
    {
        string compilerDllPath = FindCompilerAssemblyPath();
        var compilerAlc = new AssemblyLoadContext("F3CompilerAlc_" + Guid.NewGuid().ToString("N"), isCollectible: true);
        try
        {
            Assembly compilerAsm = compilerAlc.LoadFromAssemblyPath(compilerDllPath);
            IIncrementalGenerator styleGen = (IIncrementalGenerator)Activator.CreateInstance(
                compilerAsm.GetType("Ravia.Compiler.Styling.RaviaStylesheetGenerator", throwOnError: true)!)!;
            IIncrementalGenerator razorGen = (IIncrementalGenerator)Activator.CreateInstance(
                compilerAsm.GetType("Ravia.Compiler.RaviaRazorGenerator", throwOnError: true)!)!;

            string projectDir = "/tmp/ravia-f3-consumer";
            var additionalFiles = ImmutableArray.Create<AdditionalText>(
                new InMemoryAdditionalText($"{projectDir}/ravia.theme.css", ThemeCss),
                new InMemoryAdditionalText($"{projectDir}/Styles/Default.ravia.css", DefaultCss),
                new InMemoryAdditionalText($"{projectDir}/Styles/Glass.ravia.css", GlassCss),
                new InMemoryAdditionalText($"{projectDir}/Styles/Compact.ravia.css", CompactCss),
                new InMemoryAdditionalText($"{projectDir}/F3ConsumerView.ravia", F3ConsumerViewRazor));

            var refs = new List<MetadataReference>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Assembly loaded in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (!loaded.IsDynamic && !string.IsNullOrEmpty(loaded.Location) && seen.Add(loaded.Location))
                {
                    refs.Add(MetadataReference.CreateFromFile(loaded.Location));
                }
            }

            foreach (Type anchor in new[] { typeof(RaviaComponent), typeof(Chip), typeof(Acme.Controls.Button) })
            {
                string loc = anchor.Assembly.Location;
                if (!string.IsNullOrEmpty(loc) && seen.Add(loc))
                {
                    refs.Add(MetadataReference.CreateFromFile(loc));
                }
            }

            var parseOpts = new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: ["DEBUG"]);
            var compilation = CSharpCompilation.Create(
                "F3CompiledApp",
                [CSharpSyntaxTree.ParseText("namespace F3CompiledApp { }", parseOpts)],
                refs,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));

            var optionsProvider = new InMemoryOptionsProvider(projectDir, "F3CompiledApp");
            GeneratorDriver driver = CSharpGeneratorDriver.Create(
                generators: [styleGen.AsSourceGenerator(), razorGen.AsSourceGenerator()],
                additionalTexts: additionalFiles,
                parseOptions: parseOpts,
                optionsProvider: optionsProvider);

            driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation updatedCompilation, out ImmutableArray<Diagnostic> genDiags);
            Diagnostic[] genErrors = genDiags.Where(static d => d.Severity == DiagnosticSeverity.Error).ToArray();
            Assert.Empty(genErrors);

            using var peStream = new MemoryStream();
            Microsoft.CodeAnalysis.Emit.EmitResult emit = updatedCompilation.Emit(peStream);
            if (!emit.Success)
            {
                string errors = string.Join(Environment.NewLine, emit.Diagnostics.Where(static d => d.Severity == DiagnosticSeverity.Error));
                Assert.Fail($"F3 consumer compilation failed:{Environment.NewLine}{errors}");
            }

            peStream.Position = 0;
            var alc = new AssemblyLoadContext("F3ConsumerAlc_" + Guid.NewGuid().ToString("N"), isCollectible: true);
            Assembly asm = alc.LoadFromStream(peStream);
            return (asm, alc);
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

    private sealed class InMemoryAdditionalText(string path, string text) : AdditionalText
    {
        private readonly SourceText _source = SourceText.From(text, System.Text.Encoding.UTF8);
        public override string Path { get; } = path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => _source;
    }

    private sealed class InMemoryOptionsProvider(string projectDir, string rootNamespace) : AnalyzerConfigOptionsProvider
    {
        private readonly InMemoryOptions _global = new(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["build_property.projectdir"] = projectDir,
            ["build_property.rootnamespace"] = rootNamespace,
        });

        private readonly InMemoryOptions _empty = new(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

        public override AnalyzerConfigOptions GlobalOptions => _global;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _empty;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _empty;

        private sealed class InMemoryOptions(Dictionary<string, string> values) : AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, out string value) => values.TryGetValue(key, out value!);
        }
    }
}
