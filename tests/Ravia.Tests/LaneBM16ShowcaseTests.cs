using System.Text;
using Acme.Controls;
using Ravia.Samples.M16.LaneB;
using Ravia.Samples.M16.Shared;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Wave <c>9A</c>/<c>9B</c> Slice <c>B9a</c>/<c>B9b</c> showcase &amp; modularity gate tests:
/// verifies <see cref="LaneBShowcasePage"/> renders inside <see cref="M16ShowcaseShell"/> with
/// <c>0 B</c> steady-state GC allocation, Glass -&gt; Compact public-class effect clearing while
/// preserving local <c>rounded-xl</c>, and all touched Lane B non-test source files stay <c>&lt;= 1,000</c> LOC.
/// </summary>
public sealed class LaneBM16ShowcaseTests
{
    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate RaviaUi repository root.");
    }

    [Fact]
    public void B9a_MF8_LaneBShowcasePageRendersInsideShellWithZeroSteadyStateGcAndLocGate()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.AttachStyleProvider(M16FakeStyleProviders.Glass);
        var shell = new M16ShowcaseShell(initialTab: 2);
        shell.AttachHost(host);
        ComponentId rootId = host.MountRoot(shell);
        InteractionSnapshot snap = default;

        // Warm up mounting & switching across all 3 design systems.
        for (int s = 0; s < M16FakeStyleProviders.All.Length; s++)
        {
            host.AttachStyleProvider(M16FakeStyleProviders.All[s]);
            host.BeginRenderFrame();
            FrameBuilder warmFb = arena.BeginFrame(960f, 620f, 1f, in snap, host);
            host.RenderRoot(ref warmFb, rootId);
            host.PruneUnvisitedChildren();
            Assert.True(warmFb.NodeCount > 0u);
            Assert.False(warmFb.Truncated);
        }

        // Steady-state GC allocation gate on LaneBShowcasePage directly (inside 904 x 470 body budget).
        var directHost = new ComponentHost();
        directHost.AttachStyleProvider(M16FakeStyleProviders.Glass);
        var page = new LaneBShowcasePage();
        ComponentId pageId = directHost.MountRoot(page);

        uint lastNodeCount = 0u;
        bool anyTruncated = false;
        ZeroGcAssert.AssertZeroAllocations(
            () =>
            {
                directHost.BeginRenderFrame();
                FrameBuilder fb = arena.BeginFrame(904f, 470f, 1f, in snap, directHost);
                directHost.RenderRoot(ref fb, pageId);
                directHost.PruneUnvisitedChildren();
                lastNodeCount = fb.NodeCount;
                anyTruncated |= fb.Truncated;
            },
            warmupIterations: 3,
            measuredIterations: 10,
            label: "LaneBShowcasePage steady-state render");
        Assert.True(lastNodeCount >= 10u, $"Expected rich LaneBShowcasePage tree, got {lastNodeCount} nodes.");
        Assert.False(anyTruncated);

        // Verify Glass -> Compact switch clears Glass FX while preserving local rounded-xl (14px).
        directHost.AttachStyleProvider(M16FakeStyleProviders.Glass);
        directHost.BeginRenderFrame();
        FrameBuilder fbGlass = arena.BeginFrame(904f, 470f, 1f, in snap, directHost);
        directHost.RenderRoot(ref fbGlass, pageId);
        directHost.PruneUnvisitedChildren();
        string glassText = Encoding.UTF8.GetString(arena.ActiveUtf8Bytes);
        Assert.Contains("Glass=ON  Inner=ON  Radius=14px  Border=1px", glassText, StringComparison.Ordinal);

        directHost.AttachStyleProvider(M16FakeStyleProviders.Compact);
        directHost.BeginRenderFrame();
        FrameBuilder fbCompact = arena.BeginFrame(904f, 470f, 1f, in snap, directHost);
        directHost.RenderRoot(ref fbCompact, pageId);
        directHost.PruneUnvisitedChildren();
        string compactText = Encoding.UTF8.GetString(arena.ActiveUtf8Bytes);
        Assert.Contains("Glass=OFF  Inner=OFF  Radius=14px  Border=0px", compactText, StringComparison.Ordinal);

        // Standalone no-provider check: labels must reflect absent provider instead of pretending Glass is active.
        var unstyledHost = new ComponentHost();
        var unstyledPage = new LaneBShowcasePage();
        ComponentId unstyledPageId = unstyledHost.MountRoot(unstyledPage);
        for (int i = 0; i < 2; i++)
        {
            unstyledHost.BeginRenderFrame();
            FrameBuilder fbUnstyledWarm = arena.BeginFrame(904f, 470f, 1f, in snap, unstyledHost);
            unstyledHost.RenderRoot(ref fbUnstyledWarm, unstyledPageId);
            unstyledHost.PruneUnvisitedChildren();
        }

        long unstyledBefore = GC.GetAllocatedBytesForCurrentThread();
        unstyledHost.BeginRenderFrame();
        FrameBuilder fbUnstyled = arena.BeginFrame(904f, 470f, 1f, in snap, unstyledHost);
        unstyledHost.RenderRoot(ref fbUnstyled, unstyledPageId);
        unstyledHost.PruneUnvisitedChildren();
        long unstyledAlloc = GC.GetAllocatedBytesForCurrentThread() - unstyledBefore;
        Assert.Equal(0L, unstyledAlloc);
        string renderedUtf8 = Encoding.UTF8.GetString(arena.ActiveUtf8Bytes);
        Assert.Contains("System: None (Unstyled)", renderedUtf8, StringComparison.Ordinal);
        Assert.Contains("No Active Provider", renderedUtf8, StringComparison.Ordinal);
        Assert.DoesNotContain("System: Glass", renderedUtf8, StringComparison.Ordinal);

        // Modularity gate: every new or touched Lane B non-test file must be <= 1,000 LOC.
        string repoRoot = FindRepoRoot();
        string[] laneBFiles =
        [
            "src/Ravia/Components/RaviaHotReloadHandler.cs",
            "src/Ravia/Components/RaviaHotReloadHandler.Styles.cs",
            "src/Ravia.Compiler/buildTransitive/Ravia.Compiler.props",
            "src/Ravia.Compiler/buildTransitive/Ravia.Compiler.targets",
            "src/Ravia.Compiler/RaviaRazorGenerator.cs",
            "src/Ravia.Compiler/RaviaRazorGenerator.Styles.cs",
            "src/Ravia.Compiler/Parsing/ComponentMetadataTable.cs",
            "src/Ravia.Compiler/Parsing/ComponentMetadataTable.M4.cs",
            "src/Ravia.Compiler/Parsing/ComponentMetadataTable.Inherits.cs",
            "src/Ravia.Compiler/Parsing/ComponentMetadataTable.Styles.cs",
            "src/Ravia.Compiler/Styling/CustomThemeModel.cs",
            "src/Ravia.Compiler/Styling/CustomThemeParser.NonColorTokens.cs",
            "src/Ravia.Compiler/Styling/CustomThemeParser.cs",
            "src/Ravia.Compiler/Styling/ComponentStyleModel.cs",
            "src/Ravia.Compiler/Styling/ComponentStyleParser.cs",
            "src/Ravia.Compiler/Styling/ComponentStyleParser.Values.cs",
            "src/Ravia.Compiler/Styling/ComponentStyleResolver.cs",
            "src/Ravia.Compiler/Styling/ComponentStyleResolver.Apply.cs",
            "src/Ravia.Compiler/Styling/ComponentStyleResolver.Effects.cs",
            "src/Ravia.Compiler/Styling/RaviaStylesheetGenerator.cs",
            "src/Ravia.Compiler/Styling/StyleManifestTable.cs",
            "src/Ravia.Compiler/Styling/StylesheetPublicClassCatalog.cs",
            "src/Ravia.Compiler/Styling/StylesheetPublicClassCatalog.Selectors.cs",
            "src/Ravia.Compiler/Styling/TailwindParser.cs",
            "src/Ravia.Compiler/Styling/TailwindParser.Responsive.cs",
            "src/Ravia.Compiler/Styling/TailwindParser.TokenSpans.cs",
            "src/Ravia.Compiler/Styling/TailwindParser.PublicClasses.cs",
            "src/Ravia.Compiler/Styling/TailwindStyleModel.cs",
            "src/Ravia.Compiler/Styling/TailwindStyleModel.PublicClasses.cs",
            "src/Ravia.Compiler/Styling/TailwindTokenDescriptions.cs",
            "src/Ravia.Compiler/Emission/ComponentStyleEmitter.cs",
            "src/Ravia.Compiler/Emission/ComponentStyleEmitter.Reload.cs",
            "src/Ravia.Compiler/Emission/ComponentStyleEmitter.Patches.cs",
            "src/Ravia.Compiler/Emission/ComponentStyleEmitter.Selectors.cs",
            "src/Ravia.Compiler/Emission/StyleCodeEmitter.cs",
            "src/Ravia.Compiler/Emission/StyleCodeEmitter.M7b2.cs",
            "src/Ravia.Compiler/Emission/RazorCodeEmitter.cs",
            "src/Ravia.Compiler/Emission/RazorCodeEmitter.BindAndRef.cs",
            "src/Ravia.Compiler/Emission/RazorCodeEmitter.Helpers.cs",
            "src/Ravia.Compiler/Emission/RazorCodeEmitter.Styles.cs",
            "src/Ravia.Compiler/Emission/RazorCodeEmitter.StyleSelectors.cs",
            "src/Ravia.Compiler/Emission/RazorCodeEmitter.Fragments.cs",
            "src/Ravia.Compiler/Emission/RazorCodeEmitter.Generics.cs",
            "src/Ravia.Compiler/Emission/RazorCodeEmitter.Controls.cs",
            "src/Ravia.Compiler/Emission/RazorCodeEmitter.Scroll.cs",
            "src/Ravia.Compiler/Emission/RazorCodeEmitter.Image.cs",
            "src/Ravia.Compiler/Emission/RazorCodeEmitter.M4.cs",
            "src/Ravia.Compiler/Emission/RazorCodeEmitter.M4b.cs",
            "src/Ravia.Compiler/Emission/RazorCodeEmitter.M5a.cs",
            "src/Ravia.Compiler/Emission/RazorCodeEmitter.M5a.NodeExt.cs",
            "src/Ravia.Compiler/Emission/RazorCodeEmitter.M5a2.cs",
            "src/Ravia.Compiler/Emission/RazorCodeEmitter.M5b1.cs",
            "src/Ravia.Compiler/Emission/RazorCodeEmitter.M5b1.Dnd.cs",
            "src/Ravia.Compiler/Emission/RazorCodeEmitter.NativeHost.cs",
            "src/Ravia.Compiler/Emission/RazorCodeEmitter.Overlays.cs",
            "src/Ravia.Compiler/Emission/RazorCodeEmitter.SystemMaterial.cs",
            "src/Ravia.Compiler/Emission/RazorCodeEmitter.Video.cs",
            "src/Ravia.Compiler/Emission/RazorCodeEmitter.Viewport.cs",
            "src/Ravia.Compiler/Emission/RazorCodeEmitter.Web.cs",
            "src/Ravia.Compiler/Emission/RazorCodeEmitter.Web.M16Styles.cs",
            "src/Ravia.Compiler/Emission/RazorCodeEmitter.Web.Primitives.cs",
            "src/Ravia.Compiler/Emission/RazorCodeEmitter.Web.ControlsAndMedia.cs",
            "src/Ravia.Compiler/Emission/RazorCodeEmitter.Web.Parity.cs",
            "src/Ravia.Compiler/Emission/RazorCodeEmitter.PublicClasses.cs",
            "src/Ravia.Compiler/Emission/RazorCodeEmitter.PublicClasses.Helpers.cs",
            "src/Ravia.Compiler/Emission/RazorCodeEmitter.PublicClasses.Components.cs",
            "src/Ravia.Compiler/WebCss/WebCssStylesheetEmitter.cs",
            "src/Ravia.Compiler/WebCss/WebCssRuleEmitter.cs",
            "src/Ravia.Compiler/WebCss/WebCssRuleEmitter.VisualsAndLayout.cs",
            "src/Ravia.Compiler/WebCss/WebCssRuleEmitter.M13Fx.cs",
            "src/Ravia.Compiler/WebCss/WebCssTokenCollector.cs",
            "src/Ravia.Compiler/WebCss/WebCssDesignSystemEmitter.cs",
            "src/Ravia.Compiler/WebCss/WebCssDesignSystemEmitter.Declarations.cs",
            "src/Ravia.Web/Rendering/RaviaWebCssRegistry.cs",
            "src/Ravia.Web/Rendering/WebTreeTypes.cs",
            "src/Ravia.Web/Rendering/WebNodeTree.cs",
            "src/Ravia.Web/Rendering/WebTreeBuilder.M16Styles.cs",
            "src/Ravia.Web/Rendering/WebTreeDiffer.M16Styles.cs",
            "src/Ravia.Web/Rendering/WebTreeDiffer.cs",
            "src/Ravia.Web/Rendering/WebTreeDiffer.SemanticsAndOverlays.cs",
            "src/Ravia.Web/Rendering/WebFrameArenaStyleEmitter.cs",
            "src/Ravia.Web/Rendering/WebFrameArenaStyleEmitter.M13Fx.cs",
            "src/Ravia.Web/Rendering/WebFrameArenaTranslator.cs",
            "src/Ravia.Web/RaviaWebHost.Appearance.cs",
            "src/Ravia.Web/RaviaWebHost.cs",
            "src/Ravia.Web/RaviaWebHost.Environment.cs",
            "src/Ravia.Web/Rendering/InMemoryWebDomBackend.Parity.cs",
            "src/Ravia.Web/wwwroot/ravia-web.js",
            "src/Ravia.Web/wwwroot/ravia-web-parity.js",
            "src/Ravia.Web/wwwroot/ravia-web.css",
            "src/Ravia.LanguageServer/Protocol/LspModels.cs",
            "src/Ravia.LanguageServer/Workspace/DocumentStore.cs",
            "src/Ravia.LanguageServer/Workspace/IRoslynWorkspace.cs",
            "src/Ravia.LanguageServer/Workspace/StylesheetProjectHelper.cs",
            "src/Ravia.LanguageServer/Workspace/StylesheetProjectHelper.Index.cs",
            "src/Ravia.LanguageServer/Workspace/DirectCompilationWorkspace.cs",
            "src/Ravia.LanguageServer/Workspace/MsBuildRoslynWorkspace.cs",
            "src/Ravia.LanguageServer/Projection/IncompleteCursorScanner.cs",
            "src/Ravia.LanguageServer/Projection/StylesheetCursorScanner.cs",
            "src/Ravia.LanguageServer/Projection/VirtualCSharpProjector.cs",
            "src/Ravia.LanguageServer/Projection/VirtualCSharpProjector.M4e.cs",
            "src/Ravia.LanguageServer/Handlers/SemanticTokensHandler.cs",
            "src/Ravia.LanguageServer/Handlers/RaviaLspServer.cs",
            "src/Ravia.LanguageServer/Handlers/DiagnosticsHandler.cs",
            "src/Ravia.LanguageServer/Handlers/CompletionHandler.cs",
            "src/Ravia.LanguageServer/Handlers/StylesheetCompletionHelper.cs",
            "src/Ravia.LanguageServer/Handlers/NavigationAndHoverHandler.cs",
            "src/Ravia.LanguageServer/Handlers/StylesheetNavigationHelper.cs",
            "src/Ravia.LanguageServer/Handlers/StylesheetRenameHandler.cs",
            "src/Ravia.LanguageServer/Handlers/StylesheetRenameHandler.Scanning.cs",
            "src/Ravia.LanguageServer/Handlers/CodeActionHandler.cs",
            "samples/Ravia.Samples.M16/LaneB/LaneBShowcasePage.cs",
        ];

        foreach (string rel in laneBFiles)
        {
            string fullPath = Path.Combine(repoRoot, rel.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), $"Missing expected Lane B file '{rel}'.");
            int loc = File.ReadLines(fullPath).Count();
            Assert.True(loc <= 1000, $"Non-test file '{rel}' has {loc} lines (exceeds 1,000 LOC gate).");
        }
    }

    [Fact]
    public void B9d_MF8_ShowcaseReducedTransparencyToggleAndZeroGc()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.AttachStyleProvider(M16FakeStyleProviders.Glass);
        var page = new LaneBShowcasePage();
        ComponentId pageId = host.MountRoot(page);
        InteractionSnapshot snap = default;

        // Default Glass: Glass=ON, RT=0
        host.BeginRenderFrame();
        FrameBuilder fb0 = arena.BeginFrame(904f, 470f, 1f, in snap, host);
        host.RenderRoot(ref fb0, pageId);
        host.PruneUnvisitedChildren();
        string text0 = Encoding.UTF8.GetString(arena.ActiveUtf8Bytes);
        Assert.Contains("Lane B (B9e)", text0, StringComparison.Ordinal);
        Assert.Contains("Glass=ON  Inner=ON  Radius=14px  Border=1px", text0, StringComparison.Ordinal);
        Assert.Contains("RT=0", text0, StringComparison.Ordinal);

        // Toggle Reduced Transparency preview -> Glass=OFF, Inner=ON, RT=1
        page.ToggleReducedTransparencyPreview();
        host.BeginRenderFrame();
        FrameBuilder fb1 = arena.BeginFrame(904f, 470f, 1f, in snap, host);
        host.RenderRoot(ref fb1, pageId);
        host.PruneUnvisitedChildren();
        string text1 = Encoding.UTF8.GetString(arena.ActiveUtf8Bytes);
        Assert.Contains("Glass=OFF  Inner=ON  Radius=14px  Border=1px", text1, StringComparison.Ordinal);
        Assert.Contains("RT=1", text1, StringComparison.Ordinal);

        // Steady-state 0 B GC gate with RT enabled.
        for (int i = 0; i < 3; i++)
        {
            host.BeginRenderFrame();
            FrameBuilder fbWarm = arena.BeginFrame(904f, 470f, 1f, in snap, host);
            host.RenderRoot(ref fbWarm, pageId);
            host.PruneUnvisitedChildren();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
        {
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(904f, 470f, 1f, in snap, host);
            host.RenderRoot(ref fb, pageId);
            host.PruneUnvisitedChildren();
            Assert.False(fb.Truncated);
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void B9c_ShowcaseNestedScopeRollbackAndRealChipAcmeF3EndToEnd()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.AttachStyleProvider(M16FakeStyleProviders.Glass);
        var page = new LaneBShowcasePage();
        ComponentId pageId = host.MountRoot(page);
        InteractionSnapshot snap = default;

        // 1. Trigger live nested-scope caught throw rollback on LaneBShowcasePage.
        page.TriggerScopeRollbackCheck();
        host.BeginRenderFrame();
        FrameBuilder fbRollback = arena.BeginFrame(904f, 470f, 1f, in snap, host);
        host.RenderRoot(ref fbRollback, pageId);
        host.PruneUnvisitedChildren();

        Assert.True(page.RollbackVerified);
        Assert.Equal((byte)0, page.RollbackRestoredDepth);
        string showcaseText = Encoding.UTF8.GetString(arena.ActiveUtf8Bytes);
        Assert.Contains("Scopes: 0->1->2->1->0", showcaseText, StringComparison.Ordinal);
        Assert.Contains("Rollback: OK (depth=0)", showcaseText, StringComparison.Ordinal);
        Assert.Contains("RAV096", showcaseText, StringComparison.Ordinal);

        // Steady-state frames after rollback remain strictly 0 B GC.
        for (int i = 0; i < 3; i++)
        {
            host.BeginRenderFrame();
            FrameBuilder fbWarm = arena.BeginFrame(904f, 470f, 1f, in snap, host);
            host.RenderRoot(ref fbWarm, pageId);
            host.PruneUnvisitedChildren();
        }

        long beforePage = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
        {
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(904f, 470f, 1f, in snap, host);
            host.RenderRoot(ref fb, pageId);
            host.PruneUnvisitedChildren();
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - beforePage);

        // 2. Real end-to-end F3 readiness: compiled LaneBM16F3View with real Acme.Controls.Button + real Ravia.Controls.Chip.
        var f3Host = new ComponentHost();
        f3Host.AttachStyleProvider(M16FakeStyleProviders.Glass);
        var f3View = new LaneBM16F3View();
        ComponentId f3Id = f3Host.MountRoot(f3View);

        f3Host.BeginRenderFrame();
        FrameBuilder fbF3Glass = arena.BeginFrame(800f, 600f, 1f, in snap, f3Host);
        f3Host.RenderRoot(ref fbF3Glass, f3Id);
        f3Host.PruneUnvisitedChildren();

        bool foundScopedBtnGlass = false;
        bool foundAcmeBtnGlass = false;
        bool foundUnstyledAcme = false;
        bool foundRealChip = false;
        ReadOnlySpan<ElementNode> glassNodes = arena.ActiveNodes;
        for (int i = 0; i < glassNodes.Length; i++)
        {
            if (f3Host.AccessibilityMetadata.TryGetTestIdForNode((uint)i, out string? tid))
            {
                if (string.Equals(tid, "scoped-btn", StringComparison.Ordinal))
                {
                    foundScopedBtnGlass = true;
                    Assert.Equal(new Edges(4f, 20f, 4f, 20f), glassNodes[i].Style.Padding);
                }
                else if (string.Equals(tid, "real-chip", StringComparison.Ordinal))
                {
                    foundRealChip = true;
                    // Chip attaches TestId to its inner body box; its parent outer wrapper carries Variant="Outlined" (1px border) & Class="px-5" (20px).
                    int chipOuterIdx = -1;
                    for (int p = 0; p < glassNodes.Length; p++)
                    {
                        if (glassNodes[p].FirstChildIndex == (uint)i)
                        {
                            chipOuterIdx = p;
                            break;
                        }
                    }

                    Assert.True(chipOuterIdx >= 0, "Expected Chip outer wrapper box.");
                    ElementNode chipOuter = glassNodes[chipOuterIdx];
                    ElementNode chipBody = glassNodes[i];
                    Assert.Equal(1f, chipOuter.Style.BorderWidth);
                    Assert.Equal(0f, chipOuter.Style.Padding.Left);
                    Assert.Equal(0f, chipOuter.Style.Padding.Right);
                    Assert.Equal(20f, chipBody.Style.Padding.Left);
                    Assert.Equal(20f, chipBody.Style.Padding.Right);
                }
            }

            if (glassNodes[i].Style.Padding == new Edges(8f, 20f, 8f, 20f) &&
                glassNodes[i].Style.BorderWidth == 1f)
            {
                foundAcmeBtnGlass = true;
            }

            if (glassNodes[i].Style.Padding == new Edges(6f, 20f, 6f, 20f) &&
                glassNodes[i].Style.BorderWidth == 0f)
            {
                foundUnstyledAcme = true;
            }
        }

        Assert.True(foundScopedBtnGlass, "Expected <Button Variant='primary' Class='px-5'> inside @scope editor to resolve (4, 20, 4, 20) under Glass.");
        Assert.True(foundAcmeBtnGlass, "Expected Acme.Controls.Button with Class='px-5' to resolve (8, 20, 8, 20) under Glass.");
        Assert.True(foundUnstyledAcme, "Expected Unstyled Acme.Controls.Button to strip visual defaults while retaining structural V=6 and local px-5.");
        Assert.True(foundRealChip, "Expected real Ravia.Controls.Chip to render with Variant='Outlined' and Class='px-5'.");

        // Switch Glass -> Compact without remounting: scoped Button -> (2, 20, 2, 20), Acme/Button -> (4, 20, 4, 20).
        f3Host.AttachStyleProvider(M16FakeStyleProviders.Compact);
        f3Host.BeginRenderFrame();
        FrameBuilder fbF3Compact = arena.BeginFrame(800f, 600f, 1f, in snap, f3Host);
        f3Host.RenderRoot(ref fbF3Compact, f3Id);
        f3Host.PruneUnvisitedChildren();

        bool foundScopedBtnCompact = false;
        bool foundAcmeBtnCompact = false;
        ReadOnlySpan<ElementNode> compactNodes = arena.ActiveNodes;
        for (int i = 0; i < compactNodes.Length; i++)
        {
            if (f3Host.AccessibilityMetadata.TryGetTestIdForNode((uint)i, out string? tid) &&
                string.Equals(tid, "scoped-btn", StringComparison.Ordinal))
            {
                foundScopedBtnCompact = true;
                Assert.Equal(new Edges(2f, 20f, 2f, 20f), compactNodes[i].Style.Padding);
            }

            if (compactNodes[i].Style.Padding == new Edges(4f, 20f, 4f, 20f) &&
                !arena.TryGetNodeEffect((uint)i, out _))
            {
                foundAcmeBtnCompact = true;
            }
        }

        Assert.True(foundScopedBtnCompact, "Expected scoped Button to resolve (2, 20, 2, 20) under Compact.");
        Assert.True(foundAcmeBtnCompact, "Expected Acme.Controls.Button with px-5 to resolve (4, 20, 4, 20) and clear Glass FX under Compact.");

        // Steady-state 0 B GC gate on LaneBM16F3View.
        for (int i = 0; i < 3; i++)
        {
            f3Host.BeginRenderFrame();
            FrameBuilder fbWarm = arena.BeginFrame(800f, 600f, 1f, in snap, f3Host);
            f3Host.RenderRoot(ref fbWarm, f3Id);
            f3Host.PruneUnvisitedChildren();
        }

        long beforeF3 = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
        {
            f3Host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(800f, 600f, 1f, in snap, f3Host);
            f3Host.RenderRoot(ref fb, f3Id);
            f3Host.PruneUnvisitedChildren();
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - beforeF3);
    }

    [Fact]
    public void B9e_MF5_F5Readiness_FailedReloadPreservesLastGoodAcrossSchemeToggle()
    {
        RaviaStyleReloadRegistry.ResetForTests();
        try
        {
            var key = new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget);
            ImmutableStyleProvider glassV1 = ImmutableStyleProvider.Create(
                M16FakeStyleProviders.GlassId,
                "Glass",
                version: 1u,
                rules: [new StyleRuleEntry(key, StyleOverride.Empty.WithPadding(Edges.All(8f)))]);
            ImmutableStyleProvider glassV2 = ImmutableStyleProvider.Create(
                M16FakeStyleProviders.GlassId,
                "Glass",
                version: 2u,
                rules: [new StyleRuleEntry(key, StyleOverride.Empty.WithPadding(Edges.All(14f)))]);
            ImmutableStyleProvider compactV1 = ImmutableStyleProvider.Create(
                M16FakeStyleProviders.CompactId,
                "Compact",
                version: 1u,
                rules: [new StyleRuleEntry(key, StyleOverride.Empty.WithPadding(Edges.All(4f)))]);
            ImmutableStyleProvider compactV2 = ImmutableStyleProvider.Create(
                M16FakeStyleProviders.CompactId,
                "Compact",
                version: 2u,
                rules: [new StyleRuleEntry(key, StyleOverride.Empty.WithPadding(Edges.All(6f)))]);

            var appearance = new FakeAppearanceHostService(
                M16FakeStyleProviders.GlassId,
                ColorScheme.Light,
                SystemColorScheme.Light,
                [glassV1, compactV1]);

            var host = new ComponentHost();
            host.AttachStyleProvider(glassV1);
            var impacts = new List<StyleImpact>();
            var target = new RecordingStyleTarget(host, impacts);
            using IWindowAppearanceHandle windowHandle = appearance.CreateWindow(target);

            // 1. Valid reload commits v2 -> host switches to Glass v2 (14px padding).
            var v2Snapshot = new StyleReloadSnapshot(2u, [glassV2, compactV2], 0x1234UL);
            RaviaStyleReloadRegistry.PublishCommittedReload(v2Snapshot);
            StyleImpact reloadImpact = RaviaStyleReloadRegistry.ApplyLatestProviderOnUiThread(host);
            Assert.NotEqual(StyleImpact.None, reloadImpact);
            Assert.Equal(2u, host.ActiveStyleProvider!.Version);

            // 2. Failed reload retains Glass v2 and fires 0 events.
            int eventsAfterFail = 0;
            Action<StyleReloadSnapshot> listener = _ => eventsAfterFail++;
            RaviaStyleReloadRegistry.ProvidersReloaded += listener;
            try
            {
                RaviaStyleReloadRegistry.RecordFailedReload(2u, StyleReloadFailureKind.BuildFailed, "syntax error");
                Assert.Equal(0, eventsAfterFail);
                Assert.Equal(2u, RaviaStyleReloadRegistry.LastGoodSnapshot!.Value.Version);
                Assert.Equal(StyleImpact.None, RaviaStyleReloadRegistry.ApplyLatestProviderOnUiThread(host));
            }
            finally
            {
                RaviaStyleReloadRegistry.ProvidersReloaded -= listener;
            }

            // 3. Subsequent Light <-> Dark scheme switch still preserves Glass v2 rules with PaletteOnly impact!
            impacts.Clear();
            appearance.SetApplicationColorScheme(ColorScheme.Dark);
            Assert.Contains(StyleImpact.PaletteOnly, impacts);
            Assert.Equal(2u, host.ActiveStyleProvider!.Version);
            var ctx = new ComponentStyleContext(host.ActiveStyleProvider, M16FakeStyleProviders.ButtonTarget, StyleVariantId.None, false, StyleConditionFlags.None, StyleBreakpointBucket.None, StyleScopeChain.Empty);
            Assert.Equal(Edges.All(14f), ctx.ResolveRoot(StyleOverride.None, StyleOverride.None).Values.Padding);
        }
        finally
        {
            RaviaStyleReloadRegistry.ResetForTests();
        }
    }

    [Fact]
    public void B9e_MF8_ShowcaseReloadStatesAndApplyLatestProviderZeroGc()
    {
        RaviaStyleReloadRegistry.ResetForTests();
        try
        {
            using var arena = new FrameArena();
            var host = new ComponentHost();
            host.AttachStyleProvider(M16FakeStyleProviders.Glass);
            var page = new LaneBShowcasePage();
            ComponentId pageId = host.MountRoot(page);
            InteractionSnapshot snap = default;

            void RenderOne()
            {
                host.BeginRenderFrame();
                FrameBuilder fb = arena.BeginFrame(904f, 470f, 1f, in snap, host);
                host.RenderRoot(ref fb, pageId);
                host.PruneUnvisitedChildren();
                Assert.False(fb.Truncated);
            }

            // State 1: Initial v1 -> Trigger Valid Reload -> v2 -> Trigger Fail Reload (keeps v2) -> Trigger Shape Change (keeps v2)
            RenderOne();
            Assert.Equal(1u, page.ActiveReloadVersion);

            page.TriggerValidReloadPreview();
            RenderOne();
            Assert.Equal(2u, page.ActiveReloadVersion);
            Assert.Equal(StyleReloadFailureKind.None, page.LastReloadFailure);
            Assert.Contains("Hot Reload v2 OK", Encoding.UTF8.GetString(arena.ActiveUtf8Bytes), StringComparison.Ordinal);

            page.TriggerFailedReloadPreview();
            RenderOne();
            Assert.Equal(2u, page.ActiveReloadVersion);
            Assert.Equal(StyleReloadFailureKind.BuildFailed, page.LastReloadFailure);
            Assert.Contains("Last-good v2 kept", Encoding.UTF8.GetString(arena.ActiveUtf8Bytes), StringComparison.Ordinal);

            page.TriggerShapeChangePreview();
            RenderOne();
            Assert.Equal(2u, page.ActiveReloadVersion);
            Assert.Equal(StyleReloadFailureKind.ManifestShapeChanged, page.LastReloadFailure);
            Assert.Contains("Rebuild required", Encoding.UTF8.GetString(arena.ActiveUtf8Bytes), StringComparison.Ordinal);

            // Warm & assert 0 B steady-state GC across 10 frames in failed-reload / shape-change state + valid state.
            ZeroGcAssert.AssertZeroAllocations(
                RenderOne,
                warmupIterations: 3,
                measuredIterations: 10,
                label: "LaneBShowcasePage shape-change render");

            page.TriggerValidReloadPreview();
            ZeroGcAssert.AssertZeroAllocations(
                RenderOne,
                warmupIterations: 3,
                measuredIterations: 10,
                label: "LaneBShowcasePage valid-reload render");

            // Steady-state 0 B GC on RaviaStyleReloadRegistry.ApplyLatestProviderOnUiThread
            ImmutableStyleProvider v1 = ImmutableStyleProvider.Create(M16FakeStyleProviders.GlassId, "Glass", version: 1u);
            RaviaStyleReloadRegistry.PublishCommittedReload(new StyleReloadSnapshot(1u, [v1], 0x42UL));
            host.AttachStyleProvider(v1);

            ZeroGcAssert.AssertZeroAllocations(
                () =>
                {
                    if (RaviaStyleReloadRegistry.ApplyLatestProviderOnUiThread(host) != StyleImpact.None)
                    {
                        throw new InvalidOperationException("Expected StyleImpact.None on steady-state ApplyLatestProviderOnUiThread.");
                    }
                },
                warmupIterations: 3,
                measuredIterations: 20,
                label: "RaviaStyleReloadRegistry.ApplyLatestProviderOnUiThread");
        }
        finally
        {
            RaviaStyleReloadRegistry.ResetForTests();
        }
    }

    private sealed class RecordingStyleTarget(ComponentHost host, List<StyleImpact> impacts) : IStyleInvalidationTarget
    {
        public void InvalidateStyles(uint styleVersion, StyleImpact impact)
        {
            impacts.Add(impact);
            host.InvalidateStyles(styleVersion, impact);
        }
    }
}
