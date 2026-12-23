using System.Xml.Linq;
using Ravia.Bridge;
using Ravia.Host;
using Ravia.Portable.Tests.Fixtures;
using Xunit;

namespace Ravia.Portable.Tests;

[Collection("DesktopHostRegistry")]
public sealed class LaneEM9PortableAndFakeHostTests
{
    [Fact]
    public void MF2_Portable_StandaloneManagedOnlyHasZeroCargoInGpuCsprojAndZeroNativeDylibs()
    {
        string repoRoot = FindRepoRoot();
        string gpuCsprojPath = Path.Combine(repoRoot, "src", "Ravia.Gpu", "Ravia.Gpu.csproj");
        Assert.True(File.Exists(gpuCsprojPath));

        string gpuCsproj = File.ReadAllText(gpuCsprojPath);
        Assert.DoesNotContain("BuildRaviaNative", gpuCsproj, StringComparison.Ordinal);
        Assert.DoesNotContain("ravia-cargo-build", gpuCsproj, StringComparison.Ordinal);
        Assert.DoesNotContain("cargo build", gpuCsproj, StringComparison.Ordinal);
        Assert.DoesNotContain("RaviaRustInputs", gpuCsproj, StringComparison.Ordinal);

        Assert.Contains("Include=\"Ravia.Host.MacOS\"", gpuCsproj, StringComparison.Ordinal);
        Assert.Contains("Include=\"Ravia.Host.Windows\"", gpuCsproj, StringComparison.Ordinal);
        Assert.Contains("Include=\"Ravia.Host.Linux\"", gpuCsproj, StringComparison.Ordinal);

        // Zero desktop native binaries and zero .stamp artifacts in ManagedOnly test output directory.
        string outputDir = AppContext.BaseDirectory;
        string[] leakedBinaries = Directory.GetFiles(outputDir, "*ravia_native*", SearchOption.AllDirectories);
        Assert.Empty(leakedBinaries);

        string[] leakedStamps = Directory.GetFiles(outputDir, "*.stamp", SearchOption.AllDirectories);
        Assert.Empty(leakedStamps);
    }

    [Fact]
    public void MF7_PerOsSolutionClosuresEnforceStrictHostBoundaries()
    {
        string repoRoot = FindRepoRoot();
        string solutionsDir = Path.Combine(repoRoot, "solutions");

        AssertSolutionClosure(
            Path.Combine(solutionsDir, "Ravia.Core.slnx"),
            requiredSubstrings: ["Ravia.Bridge.csproj", "Ravia.Gpu.csproj", "Ravia.Host.csproj", "Ravia.Portable.Tests.csproj"],
            forbiddenSubstrings: ["Ravia.Host.MacOS", "Ravia.Host.Windows", "Ravia.Host.Linux", "Ravia.Host.iOS", "Ravia.Host.Android", "Ravia.Cli", "Ravia.Native.", "Ravia.Web"]);

        AssertSolutionClosure(
            Path.Combine(solutionsDir, "Ravia.MacOS.slnx"),
            requiredSubstrings: ["Ravia.Host.MacOS.csproj", "Ravia.Host.MacOS.Tests.csproj", "Ravia.Portable.Tests.csproj"],
            forbiddenSubstrings: ["Ravia.Host.Windows", "Ravia.Host.Linux", "Ravia.Host.iOS", "Ravia.Host.Android", "Ravia.Web"]);

        AssertSolutionClosure(
            Path.Combine(solutionsDir, "Ravia.Windows.slnx"),
            requiredSubstrings: ["Ravia.Host.Windows.csproj", "Ravia.Portable.Tests.csproj"],
            forbiddenSubstrings: ["Ravia.Host.MacOS", "Ravia.Host.Linux", "Ravia.Host.iOS", "Ravia.Host.Android", "Ravia.Web"]);

        AssertSolutionClosure(
            Path.Combine(solutionsDir, "Ravia.Linux.slnx"),
            requiredSubstrings: ["Ravia.Host.Linux.csproj", "Ravia.Portable.Tests.csproj"],
            forbiddenSubstrings: ["Ravia.Host.MacOS", "Ravia.Host.Windows", "Ravia.Host.iOS", "Ravia.Host.Android", "Ravia.Web"]);

        AssertSolutionClosure(
            Path.Combine(solutionsDir, "Ravia.iOS.slnx"),
            requiredSubstrings: ["Ravia.Host.iOS.csproj", "Ravia.Bridge.MauiEssentials.csproj"],
            forbiddenSubstrings: ["Ravia.Host.MacOS", "Ravia.Host.Windows", "Ravia.Host.Linux", "Ravia.Host.Android", "Ravia.Native.", "Ravia.Camera.Apple", "Ravia.WebView.Apple", "Ravia.Web"]);

        AssertSolutionClosure(
            Path.Combine(solutionsDir, "Ravia.Android.slnx"),
            requiredSubstrings: ["Ravia.Host.Android.csproj", "Ravia.Bridge.MauiEssentials.csproj", "Ravia.Video.csproj"],
            forbiddenSubstrings: ["Ravia.Host.MacOS", "Ravia.Host.Windows", "Ravia.Host.Linux", "Ravia.Host.iOS", "Ravia.Native.", "Ravia.Camera.Android", "Ravia.WebView.Android", "Ravia.Web"]);

        AssertSolutionClosure(
            Path.Combine(solutionsDir, "Ravia.Web.slnx"),
            requiredSubstrings: ["Ravia.Web.csproj", "Ravia.WebGpu.csproj", "Ravia.Web.Tests.csproj", "Ravia.Web.DevHost.csproj", "Ravia.Samples.M7d.Web.csproj"],
            forbiddenSubstrings: ["Ravia.Host.MacOS", "Ravia.Host.Windows", "Ravia.Host.Linux", "Ravia.Host.iOS", "Ravia.Host.Android", "Ravia.Native."]);
    }

    [Fact]
    public void MF8_FakeHostNegativeControlsMissedWakeDuplicateCallbackLateTeardownAndZeroGc()
    {
        // Level 2 Fake Host negative controls: missed wake, duplicate callback, late teardown.
        using var window = new SimulatedWindowHostContext("NegativeControls", 1, new FakeMacOsWindowContext(0x10, 0x20, 1));
        int createdCount = 0;
        int closingCount = 0;
        int closedCount = 0;

        IDisposable sub = window.Lifecycle.Subscribe(evt =>
        {
            switch (evt)
            {
                case HostWindowLifecycleEvent.Created: createdCount++; break;
                case HostWindowLifecycleEvent.Closing: closingCount++; break;
                case HostWindowLifecycleEvent.Closed: closedCount++; break;
            }
        });

        // Duplicate Created suppressed; pre-Created Activated ignored.
        Assert.False(window.Lifecycle.Publish(HostWindowLifecycleEvent.Activated));
        Assert.True(window.Lifecycle.Publish(HostWindowLifecycleEvent.Created));
        Assert.False(window.Lifecycle.Publish(HostWindowLifecycleEvent.Created));
        Assert.Equal(1, createdCount);

        // Enqueue a callback that arrives right before teardown (late teardown must discard it).
        int lateActionExecuted = 0;
        Assert.True(window.TryPostMainThreadAction(() => lateActionExecuted++));

        // Close once; duplicate Closing/Closed must be suppressed and post-close wake rejected.
        window.RequestClose();
        Assert.False(window.Lifecycle.Publish(HostWindowLifecycleEvent.Closing));
        Assert.False(window.Lifecycle.Publish(HostWindowLifecycleEvent.Closed));
        Assert.Equal(1, closingCount);
        Assert.Equal(1, closedCount);

        // Missed wake after teardown: returns false and never executes.
        Assert.False(window.TryPostMainThreadAction(() => lateActionExecuted++));
        Assert.Equal(0, window.DrainPostedActions());
        Assert.Equal(0, lateActionExecuted);

        // Double unsubscribe is idempotent; subscribing post-close is a no-op.
        sub.Dispose();
        sub.Dispose();
        int postCloseCalls = 0;
        using (window.Lifecycle.Subscribe(_ => postCloseCalls++))
        {
            Assert.Equal(0, postCloseCalls);
        }

        // Steady-state 0 B GC allocation assertion across 120 full FrameLoopController render + idle + lifecycle read cycles.
        var provider = new FakeDesktopHostProvider("m9-1e-fake", "Ravia.Host.Fake");
        var windowOpts = new WindowOptions("M9.1E Fake ZeroGC", 800f, 600f);
        using INativeWindowBackend backend = provider.CreateWindowBackend(windowOpts, createGpuSurface: false);
        using IDesktopRendererStartupProbe probe = provider.CreateStartupProbe(backend, windowOpts, backend.CurrentMetrics);
        Span<RaviaRendererAttemptRecord> attempts = stackalloc RaviaRendererAttemptRecord[RaviaRendererSelector.MaxTotalAttempts];
        var req = new RaviaRendererSelectionRequest(
            AppRequestedMode: RaviaRendererMode.Auto,
            PhysicalWidth: backend.CurrentMetrics.PhysicalWidth,
            PhysicalHeight: backend.CurrentMetrics.PhysicalHeight,
            DpiScale: backend.CurrentMetrics.DpiScale,
            MaxImageCacheBytes: windowOpts.MaxImageCacheBytes,
            RequireCpuPresenter: true,
            InheritedBackend: null,
            InheritedPolicyResolution: null);
        RaviaRendererSelectionResult sel = RaviaRendererSelector.Select(probe, in req, attempts, out _);
        Assert.True(sel.Succeeded);
        using IDesktopWindowRendererSession session = probe.TakeSession(context: null, in sel, backend.CurrentMetrics.DpiScale);

        var root = new TwoWindowFixtureRoot();
        var scene = new ComponentScene<TwoWindowFixtureRoot>(root);
        using var arena = new FrameArena();
        var controller = new FrameLoopController(scene, arena, session.FrameRenderer, backend.CurrentMetrics);

        // Initial render + warm up JIT and pools.
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        for (int i = 0; i < 8; i++)
        {
            controller.MarkDirty();
            _ = controller.StepIfDirty();
            _ = controller.StepIfDirty();
            _ = window.Lifecycle.IsClosed;
            _ = window.Lifecycle.WindowGeneration;
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++)
        {
            controller.MarkDirty();
            FrameStepResult rendered = controller.StepIfDirty();
            FrameStepResult idle = controller.StepIfDirty();
            if (rendered.Kind != FrameStepKind.FullRender ||
                idle.Kind != FrameStepKind.Idle ||
                !window.Lifecycle.IsClosed ||
                window.Lifecycle.WindowGeneration != 1L)
            {
                throw new InvalidOperationException("Unexpected frame step or lifecycle state during steady-state read.");
            }
        }

        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, after - before);
    }

    private static void AssertSolutionClosure(
        string slnxPath,
        string[] requiredSubstrings,
        string[] forbiddenSubstrings)
    {
        Assert.True(File.Exists(slnxPath), $"Missing solution file: {slnxPath}");
        string slnDir = Path.GetDirectoryName(slnxPath)!;
        XDocument doc = XDocument.Load(slnxPath);
        List<string> paths = doc.Descendants("Project")
            .Select(static e => (string?)e.Attribute("Path") ?? string.Empty)
            .Where(static p => p.Length > 0)
            .ToList();

        Assert.NotEmpty(paths);
        foreach (string relPath in paths)
        {
            string fullPath = Path.GetFullPath(Path.Combine(slnDir, relPath.Replace('\\', Path.DirectorySeparatorChar)));
            Assert.True(File.Exists(fullPath), $"Solution '{Path.GetFileName(slnxPath)}' references missing project '{relPath}' ({fullPath}).");
        }

        foreach (string req in requiredSubstrings)
        {
            Assert.True(
                paths.Any(p => p.Contains(req, StringComparison.OrdinalIgnoreCase)),
                $"Solution '{Path.GetFileName(slnxPath)}' missing required project '{req}'.");
        }

        foreach (string bad in forbiddenSubstrings)
        {
            Assert.False(
                paths.Any(p => p.Contains(bad, StringComparison.OrdinalIgnoreCase)),
                $"Solution '{Path.GetFileName(slnxPath)}' unexpectedly references forbidden project '{bad}'.");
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
