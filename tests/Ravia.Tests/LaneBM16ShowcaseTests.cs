using Acme.Controls;
using Ravia.Samples.M16.LaneB;
using Ravia.Samples.M16.Shared;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Wave <c>9A</c> Slice <c>B9a</c> showcase &amp; modularity gate tests (<c>B9a-MF8</c>):
/// verifies <see cref="LaneBShowcasePage"/> renders inside <see cref="M16ShowcaseShell"/> with
/// <c>0 B</c> steady-state GC allocation and all touched Lane B non-test source files stay <c>&lt;= 1,000</c> LOC.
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

        for (int i = 0; i < 3; i++)
        {
            directHost.BeginRenderFrame();
            FrameBuilder fbWarm = arena.BeginFrame(904f, 470f, 1f, in snap, directHost);
            directHost.RenderRoot(ref fbWarm, pageId);
            directHost.PruneUnvisitedChildren();
        }

        uint lastNodeCount = 0u;
        bool anyTruncated = false;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
        {
            directHost.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(904f, 470f, 1f, in snap, directHost);
            directHost.RenderRoot(ref fb, pageId);
            directHost.PruneUnvisitedChildren();
            lastNodeCount = fb.NodeCount;
            anyTruncated |= fb.Truncated;
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
        Assert.True(lastNodeCount >= 10u, $"Expected rich LaneBShowcasePage tree, got {lastNodeCount} nodes.");
        Assert.False(anyTruncated);

        // Standalone no-provider check (Finding 12): labels must reflect absent provider instead of pretending Glass is active.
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
        string renderedUtf8 = System.Text.Encoding.UTF8.GetString(arena.ActiveUtf8Bytes);
        Assert.Contains("System: None (Unstyled)", renderedUtf8, StringComparison.Ordinal);
        Assert.Contains("No Active Provider", renderedUtf8, StringComparison.Ordinal);
        Assert.DoesNotContain("System: Glass", renderedUtf8, StringComparison.Ordinal);

        // Modularity gate: every new or touched Lane B non-test file must be <= 1,000 LOC.
        string repoRoot = FindRepoRoot();
        string[] laneBFiles =
        [
            "src/Ravia.Compiler/buildTransitive/Ravia.Compiler.props",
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
}
