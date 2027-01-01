using Acme.Controls;
using Ravia.Samples.M16.LaneA;
using Ravia.Samples.M16.Shared;
using Xunit;

namespace Ravia.Samples.M16.Tests;

public sealed class LaneAM16ContextAndInvalidationTests
{
    [Fact]
    public void A9b_MF8_LaneAShowcasePageInteractiveA9bControlsZeroGcAndLocGate()
    {
        // 1. Mount LaneAShowcasePage in M16ShowcaseShell and standalone inside 904 x 470, exercise A9b buttons & verify 0 B GC.
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var shellHost = new ComponentHost();
        try
        {
            host.AttachStyleProvider(M16FakeStyleProviders.Glass);
            var page = new LaneAShowcasePage();
            ComponentId pageId = host.MountRoot(page);
            InteractionSnapshot snap = default;

            // Exercise A9b interactive controls: scope toggle (300), NoOp (301), PaletteOnly (302), Layout switch (303).
            uint[] a9bClicks = [300u, 301u, 302u, 303u, 300u];
            foreach (uint key in a9bClicks)
            {
                var click = new UiEvent(UiEventKind.Click, stableKey: key);
                host.DispatchEvent(pageId, ElementNode.SimpleEventSlot, in click);
                host.BeginRenderFrame();
                FrameBuilder fb = arena.BeginFrame(904f, 470f, 1f, in snap, host);
                host.RenderRoot(ref fb, pageId);
                host.PruneUnvisitedChildren();
                Assert.True(fb.NodeCount > 10u);
                Assert.False(fb.Truncated);
            }

            Assert.True(page.LastScopePlacementCount >= 2);
            Assert.True(page.ObservedNoOpCount >= 1L);
            Assert.True(page.ObservedPaletteOnlyCount >= 1L);
            Assert.True(page.ObservedLayoutInvalidationCount >= 1L);

            // Warmup + 0 B steady-state GC proof for upgraded LaneAShowcasePage.
            for (int w = 0; w < 8; w++)
            {
                host.BeginRenderFrame();
                FrameBuilder fb = arena.BeginFrame(904f, 470f, 1f, in snap, host);
                host.RenderRoot(ref fb, pageId);
                host.PruneUnvisitedChildren();
            }

            long gcBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 64; i++)
            {
                host.BeginRenderFrame();
                FrameBuilder fb = arena.BeginFrame(904f, 470f, 1f, in snap, host);
                host.RenderRoot(ref fb, pageId);
                host.PruneUnvisitedChildren();
            }

            long gcAfter = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(0L, gcAfter - gcBefore);

            // 2. Verify M16ShowcaseShell tab 1 mounts and renders cleanly within 960 x 620.
            shellHost.AttachStyleProvider(M16FakeStyleProviders.Glass);
            var shell = new M16ShowcaseShell(initialTab: 1);
            shell.AttachHost(shellHost);
            ComponentId shellId = shellHost.MountRoot(shell);
            shellHost.BeginRenderFrame();
            FrameBuilder shellFb = arena.BeginFrame(960f, 620f, 1f, in snap, shellHost);
            shellHost.RenderRoot(ref shellFb, shellId);
            shellHost.PruneUnvisitedChildren();
            Assert.False(shellFb.Truncated);

            // Unmount disposal + idempotent double-Dispose verification (releases LaneAShowcasePage._probeArena cleanly).
            host.Clear();
            page.Dispose();
        }
        finally
        {
            host.Clear();
            shellHost.Clear();
        }

        // 3. Enforce <= 1,000 LOC gate on every non-test file touched or added in A9b.
        string repoRoot = FindRepoRoot();
        string[] files =
        [
            "src/Ravia/Arena/FrameArena.Styles.cs",
            "src/Ravia/Arena/FrameBuilder.Styles.cs",
            "src/Ravia/Arena/FrameBuilderState.Styles.cs",
            "src/Ravia/Arena/FrameBuilder.StyledPrimitives.cs",
            "src/Ravia/Arena/FrameBuilder.Interaction.cs",
            "src/Ravia/Arena/FrameBuilder.Ownership.cs",
            "src/Ravia/Components/IComponentHost.cs",
            "src/Ravia/Components/ComponentHost.cs",
            "src/Ravia/Components/ComponentHost.Styles.cs",
            "src/Ravia/Components/ComponentHost.Memoization.cs",
            "src/Ravia/Components/ComponentHost.ErrorBoundary.cs",
            "src/Ravia/Components/ComponentHost.Profiler.cs",
            "src/Ravia/Components/ComponentHost.Web.cs",
            "src/Ravia/Components/RenderFragment.cs",
            "src/Ravia/Components/ErrorBoundary.cs",
            "samples/Ravia.Samples.M16/LaneA/LaneAShowcasePage.cs",
        ];

        foreach (string rel in files)
        {
            string full = Path.Combine(repoRoot, rel.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), $"Expected A9b file '{rel}' to exist.");
            int loc = File.ReadLines(full).Count();
            Assert.True(loc <= 1000, $"Non-test file '{rel}' has {loc} lines (exceeds 1,000 LOC gate).");
        }
    }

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
}
