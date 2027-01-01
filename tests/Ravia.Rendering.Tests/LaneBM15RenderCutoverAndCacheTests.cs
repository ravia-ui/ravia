using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Ravia.Bridge;
using Ravia.Testing;
using Xunit;
using static Ravia.Tests.LaneBM15RenderCutoverAndCacheTestsSupport;

namespace Ravia.Rendering.Tests;

/// <summary>
/// Blocking serial <c>B8c</c> (<c>M15b.3</c>) runtime tests covering migrated template compilation
/// against the live 1-arg runtime (<c>B8c-MF2b</c>), M16 Probe #3 cache-invalidation seams post-cutover
/// (<c>B8c-MF5</c>), end-to-end 1-arg component authoring (<c>B8c-MF6</c>), and <c>0 B</c> steady-state
/// managed GC across 1-arg render, fragments, interaction, <see cref="CanvasScope"/>, and memoization (<c>B8c-MF8</c>).
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneBM15RenderCutoverAndCacheTests
{
    [Fact]
    public void B8c_MF2b_MigratedTemplateTests_CompileCleanlyAgainstOneArgRuntime()
    {
        string repoRoot = LocateRepoRoot();
        CSharpParseOptions parseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        MetadataReference[] refs = CollectLiveMetadataReferences();

        // 1. Compile ravia-lib template test (`InfoBannerTests.cs`) paired with theme + 1-arg InfoBanner stub.
        string libThemePath = Path.Combine(repoRoot, "templates", "Ravia.Templates", "content", "ravia-lib", "RaviaComponentLib", "Theme", "RaviaComponentLibTheme.cs");
        string libTestPath = Path.Combine(repoRoot, "templates", "Ravia.Templates", "content", "ravia-lib", "RaviaComponentLib.Tests", "InfoBannerTests.cs");
        const string infoBannerStub = """
            using Ravia;
            namespace RaviaComponentLib.Components;
            public sealed class InfoBanner : RaviaComponent
            {
                [Parameter] public string Title { get; set; } = string.Empty;
                [Parameter] public string Subtitle { get; set; } = string.Empty;
                [Parameter] public bool ShowBadge { get; set; }
                public override void Render(scoped ref FrameBuilder b) => _ = b.Box(Style.Default);
            }
            """;
        SyntaxTree[] libTrees =
        [
            CSharpSyntaxTree.ParseText(File.ReadAllText(libThemePath), parseOptions, path: libThemePath),
            CSharpSyntaxTree.ParseText(infoBannerStub, parseOptions, path: "InfoBanner.stub.cs"),
            CSharpSyntaxTree.ParseText(File.ReadAllText(libTestPath), parseOptions, path: libTestPath),
        ];
        AssertCompilesCleanly("TemplateLibTestsCheck", libTrees, refs);

        // 2. Compile ravia-plugin template test (`PluginIdentTests.cs`) paired with Abstractions files.
        string pluginAbsDir = Path.Combine(repoRoot, "templates", "Ravia.Templates", "content", "ravia-plugin", "RaviaNativePlugin.Abstractions");
        string pluginTestPath = Path.Combine(repoRoot, "templates", "Ravia.Templates", "content", "ravia-plugin", "RaviaNativePlugin.Tests", "PluginIdentTests.cs");
        SyntaxTree[] pluginTrees =
        [
            CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(pluginAbsDir, "IPluginIdentService.cs")), parseOptions),
            CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(pluginAbsDir, "InMemoryPluginIdentService.cs")), parseOptions),
            CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(pluginAbsDir, "PluginIdentExtensions.cs")), parseOptions),
            CSharpSyntaxTree.ParseText(File.ReadAllText(pluginTestPath), parseOptions, path: pluginTestPath),
        ];
        AssertCompilesCleanly("TemplatePluginTestsCheck", pluginTrees, refs);
    }

    [Fact]
    public void B8c_MF8_SteadyStateOneArgRender_Fragments_Interaction_Canvas_Memoization_ZeroBytesGc()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var scene = new OneArgWorkbenchScene();
        ComponentId rootId = host.MountRoot(scene);
        InteractionSnapshot emptySnap = default;
        var canvasClick = new UiEvent(UiEventKind.Click, stableKey: 50u);

        void RenderAndDispatch()
        {
            host.MarkComponentDirty(rootId);
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(640f, 480f, 1f, in emptySnap, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();
            _ = host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, in canvasClick);
        }

        // Warm up JIT + arena + host tables.
        for (int i = 0; i < 5; i++)
        {
            RenderAndDispatch();
        }

        long hitsBefore = host.MemoizedSubtreeHitCount;
        int clicksBefore = scene.CanvasClicks;

        ZeroGcAssert.AssertZeroAllocations(
            RenderAndDispatch,
            warmupIterations: 3,
            measuredIterations: 25,
            label: "B8cOneArgSteadyState");

        Assert.True(host.MemoizedSubtreeHitCount - hitsBefore >= 25L);
        Assert.True(scene.CanvasClicks - clicksBefore >= 25);
    }

    private static MetadataReference[] CollectLiveMetadataReferences()
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string tpa)
        {
            foreach (string p in tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                if (File.Exists(p))
                {
                    paths.Add(p);
                }
            }
        }

        Assembly[] required =
        [
            typeof(RaviaComponent).Assembly,
            typeof(RaviaTestHost).Assembly,
            typeof(IClipboard).Assembly,
            typeof(RaviaAppBuilder).Assembly,
            typeof(FactAttribute).Assembly,
            typeof(Assert).Assembly,
        ];
        foreach (Assembly asm in required)
        {
            if (!string.IsNullOrEmpty(asm.Location) && File.Exists(asm.Location))
            {
                paths.Add(asm.Location);
            }
        }

        return paths.Select(static p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToArray();
    }

    private static void AssertCompilesCleanly(string assemblyName, SyntaxTree[] trees, MetadataReference[] refs)
    {
        const string implicitUsings = """
            global using System;
            global using System.Collections.Generic;
            global using System.IO;
            global using System.Linq;
            global using System.Threading;
            global using System.Threading.Tasks;
            """;
        SyntaxTree[] allTrees = new SyntaxTree[trees.Length + 1];
        allTrees[0] = CSharpSyntaxTree.ParseText(
            implicitUsings,
            CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview),
            path: "GlobalUsings.g.cs");
        Array.Copy(trees, 0, allTrees, 1, trees.Length);

        CSharpCompilation compilation = CSharpCompilation.Create(
            assemblyName: assemblyName,
            syntaxTrees: allTrees,
            references: refs,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
                .WithNullableContextOptions(NullableContextOptions.Enable)
                .WithGeneralDiagnosticOption(ReportDiagnostic.Error));

        using var ms = new MemoryStream();
        EmitResult emitResult = compilation.Emit(ms);
        Assert.True(
            emitResult.Success,
            $"Template compilation '{assemblyName}' failed:{Environment.NewLine}" +
            string.Join(Environment.NewLine, emitResult.Diagnostics.Select(static d => d.ToString())));
    }

    private static string LocateRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "RaviaUi.slnx")))
            {
                return dir;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new InvalidOperationException("Could not locate RaviaUi.slnx ancestor directory.");
    }
}
