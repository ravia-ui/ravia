using Ravia.Samples.M14.E;
using Ravia.Testing;
using Xunit;

namespace Ravia.Samples.M14.Tests;

[Trait(RaviaTestTraits.BackendCategory, RaviaTestTraits.CpuOnly)]
public sealed class LaneEW7aCpuCaptureAndBenchmarkTests
{
    // Must-Fail #8: Interactive LaneEShowcasePage & M14ShowcaseShell tab 4 (0 VisualLinter issues, 0 B GC, 0 idle).
    [Fact]
    public async Task LaneEW7a_ShowcasePage_And_LearnSnippets_InteractiveAndZeroGc()
    {
        using RaviaTestHost<M14ShowcaseShell> shellHost = RaviaTestHost.CreateSoftwareOnly(
            new M14ShowcaseShell(initialTab: 4, requestedMode: RaviaRendererMode.SoftwareOnly),
            logicalWidth: 960f,
            logicalHeight: 620f,
            cpuPixelProducerFactory: static (w, h) => new SyntheticCpuPixelProducer(w, h));

        shellHost.AssertNoWgpuInitialized();
        shellHost.PumpAndSettle();

        UiElementRef? statusNode = await shellHost.FindByKeyAsync("lane-e-status");
        Assert.NotNull(statusNode);
        Assert.Contains("E7b Live", statusNode!.Text, StringComparison.Ordinal);
        Assert.NotNull(await shellHost.FindByKeyAsync("lane-e-caps-summary"));
        Assert.NotNull(await shellHost.FindByKeyAsync("lane-e-parity-swatch"));
        shellHost.AssertNoVisualIssues();
        shellHost.AssertIdleZeroRenders();

        // Tap policy buttons and verify live SW1 policy resolution updates.
        await shellHost.TapAsync(UiTarget.ByKey("lane-e-mode-hw"));
        await shellHost.TapAsync(UiTarget.ByKey("lane-e-env-sw"));
        Assert.Contains("HardwareOnly", (await shellHost.FindByKeyAsync("lane-e-policy-effective"))!.Text, StringComparison.Ordinal);
        Assert.Contains("IgnoredEnv: True", (await shellHost.FindByKeyAsync("lane-e-policy-ignored"))!.Text, StringComparison.Ordinal);

        await shellHost.TapAsync(UiTarget.ByKey("lane-e-mode-auto"));
        Assert.Contains("SoftwareOnly", (await shellHost.FindByKeyAsync("lane-e-policy-effective"))!.Text, StringComparison.Ordinal);
        Assert.Contains("EnvironmentOverride", (await shellHost.FindByKeyAsync("lane-e-policy-source"))!.Text, StringComparison.Ordinal);

        await shellHost.TapAsync(UiTarget.ByKey("lane-e-force-sys-toggle"));
        Assert.Contains("PreferSysSw=True", (await shellHost.FindByKeyAsync("lane-e-policy-effective"))!.Text, StringComparison.Ordinal);

        await shellHost.TapAsync(UiTarget.ByKey("lane-e-env-invalid"));
        Assert.Contains("EnvValid: False", (await shellHost.FindByKeyAsync("lane-e-policy-ignored"))!.Text, StringComparison.Ordinal);

        shellHost.AssertNoVisualIssues();
        shellHost.AssertSteadyStateZeroGc(warmupFrames: 3, measuredFrames: 20, label: "LaneEShowcasePage inside M14ShowcaseShell");
        shellHost.AssertIdleZeroRenders();

        // Also mount LaneEShowcasePage standalone.
        using RaviaTestHost<LaneEShowcasePage> pageHost = RaviaTestHost.CreateSoftwareOnly(
            new LaneEShowcasePage(),
            logicalWidth: 960f,
            logicalHeight: 620f,
            cpuPixelProducerFactory: static (w, h) => new SyntheticCpuPixelProducer(w, h));
        pageHost.PumpAndSettle();
        Assert.NotNull(await pageHost.FindByKeyAsync("lane-e-status"));
        pageHost.AssertNoVisualIssues();
        pageHost.AssertSteadyStateZeroGc(warmupFrames: 3, measuredFrames: 20, label: "LaneEShowcasePage standalone");
        pageHost.AssertIdleZeroRenders();

        // Verify LaneEW7aSnippets.cs structure, self-contained demo card, 4 regions, and zero samples/ dependency.
        string repoRoot = LocateRepoRoot();
        string snippetPath = Path.Combine(repoRoot, "learn", "snippets", "Ravia.Learn.Snippets", "LaneEW7aSnippets.cs");
        Assert.True(File.Exists(snippetPath), $"Expected snippet file at '{snippetPath}'.");
        string snippetSource = File.ReadAllText(snippetPath);
        Assert.Contains("namespace Ravia.Learn.Snippets;", snippetSource, StringComparison.Ordinal);
        Assert.Contains("class CpuFallbackDemoCard", snippetSource, StringComparison.Ordinal);
        Assert.Contains("#region CpuCaptureHarnessExample", snippetSource, StringComparison.Ordinal);
        Assert.Contains("#region CpuGpuParityExample", snippetSource, StringComparison.Ordinal);
        Assert.Contains("#region ForcedModeAndStartupSimulationExample", snippetSource, StringComparison.Ordinal);
        Assert.Contains("#region Sw3BenchmarkRunnerExample", snippetSource, StringComparison.Ordinal);
        Assert.DoesNotContain("Ravia.Samples.M14", snippetSource, StringComparison.Ordinal);
    }

    private static string LocateRepoRoot()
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

        throw new DirectoryNotFoundException("Could not locate RaviaUi.slnx ancestor directory.");
    }
}
