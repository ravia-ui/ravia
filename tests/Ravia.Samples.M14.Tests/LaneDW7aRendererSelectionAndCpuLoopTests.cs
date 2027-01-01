using Ravia.Gpu;
using Ravia.Samples.M14.D;
using Ravia.Testing;
using Xunit;

namespace Ravia.Samples.M14.Tests;

public sealed class LaneDW7aRendererSelectionAndCpuLoopTests
{
    // Must-Fail #8: LaneDShowcasePage interactive scenarios, presenter probe, WCAG AA / VisualLinter 0 violations, 0 idle frames, clean Dispose.
    [Fact]
    public async Task LaneDShowcasePage_InteractiveScenarios_And_PresenterProbe()
    {
        using RaviaTestHost host = RaviaTestHost.Create(
            new LaneDShowcasePage(),
            new RaviaTestHostOptions
            {
                LogicalWidth = 960f,
                LogicalHeight = 620f,
                RendererMode = RaviaRendererMode.SoftwareOnly,
                CpuPixelProducerFactory = static (w, h) => new SyntheticCpuPixelProducer(w, h, RaviaCpuPixelFormat.Rgba8Premul),
            });

        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, host.RendererInfo.ActiveBackend);
        Assert.False(host.RendererInfo.WgpuInitialized);

        UiElementRef? statusNode = await host.FindByKeyAsync("lane-d-status");
        Assert.NotNull(statusNode);
        Assert.NotNull(statusNode!.Text);
        Assert.Contains("Scenario S1", statusNode.Text!, StringComparison.Ordinal);
        Assert.NotNull(await host.FindByKeyAsync("lane-d-attempt-count"));
        Assert.NotNull(await host.FindByKeyAsync("lane-d-result-summary"));
        Assert.NotNull(await host.FindByKeyAsync("lane-d-presenter-summary"));
        host.AssertNoVisualIssues();
        host.AssertIdleZeroRenders();

        // Exercise Scenario 5 (failed surface -> BuiltInCpu) + Secondary Window simulation.
        await host.TapAsync(UiTarget.ByKey("lane-d-scenario-5"));
        await host.WaitForSettledAsync();
        string? s5Summary = (await host.FindByKeyAsync("lane-d-result-summary"))?.Text;
        Assert.NotNull(s5Summary);
        Assert.Contains("BuiltInCpu", s5Summary!, StringComparison.Ordinal);
        Assert.Contains("SurfaceCreation", s5Summary!, StringComparison.Ordinal);

        await host.TapAsync(UiTarget.ByKey("lane-d-secondary"));
        await host.WaitForSettledAsync();
        string? secondaryText = (await host.FindByKeyAsync("lane-d-secondary-summary"))?.Text;
        Assert.NotNull(secondaryText);
        Assert.Contains("WgpuProbed=False", secondaryText!, StringComparison.Ordinal);

        // Exercise Scenario 7 (terminal all-backends failure) + mode / env / software-compiled toggles.
        await host.TapAsync(UiTarget.ByKey("lane-d-scenario-7"));
        await host.WaitForSettledAsync();
        string? s7Summary = (await host.FindByKeyAsync("lane-d-result-summary"))?.Text;
        Assert.NotNull(s7Summary);
        Assert.Contains("AllBackendsFailed", s7Summary!, StringComparison.Ordinal);

        await host.TapAsync(UiTarget.ByKey("lane-d-mode-toggle"));
        await host.TapAsync(UiTarget.ByKey("lane-d-env-toggle"));
        await host.TapAsync(UiTarget.ByKey("lane-d-compiled-toggle"));
        await host.WaitForSettledAsync();

        // Exercise macOS CPU bitmap presenter probe controls.
        string? presenterBefore = (await host.FindByKeyAsync("lane-d-presenter-summary"))?.Text;
        await host.TapAsync(UiTarget.ByKey("lane-d-presenter-format"));
        await host.TapAsync(UiTarget.ByKey("lane-d-presenter-dpi"));
        await host.TapAsync(UiTarget.ByKey("lane-d-presenter-stride"));
        await host.TapAsync(UiTarget.ByKey("lane-d-presenter-present"));
        await host.WaitForSettledAsync();
        string? presenterAfter = (await host.FindByKeyAsync("lane-d-presenter-summary"))?.Text;
        Assert.NotNull(presenterAfter);
        if (OperatingSystem.IsMacOS())
        {
            Assert.NotEqual(presenterBefore, presenterAfter);
            Assert.Contains("PresentCount=", presenterAfter!, StringComparison.Ordinal);
            Assert.Contains("Status=Ok", presenterAfter!, StringComparison.Ordinal);
        }

        // Verify 0 visual lint violations in both Dark and Light themes, 0 idle renders, and zero wgpu initialization.
        host.AssertNoVisualIssues();
        await host.SetThemeAsync(RaviaThemeMode.Light);
        await host.WaitForSettledAsync();
        host.AssertNoVisualIssues();
        host.AssertIdleZeroRenders();
        Assert.False(host.RendererInfo.WgpuInitialized);
    }
}
