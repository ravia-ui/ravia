using System.Reflection;
using Ravia.Controls;
using Ravia.Samples.M14.C;
using Ravia.Testing;
using Xunit;

namespace Ravia.Samples.M14.Tests;

public sealed class LaneCW7aFxAndCapabilityFallbackTests
{
    private static readonly VisualLintOptions AllVisualLintRules = new() { Rules = VisualLintRule.All };

    // ───────────────────────────── Must-Fail #6 ─────────────────────────────
    [Fact]
    public async Task MustFail6_ZeroGcAndZeroIdleCpu_AllControlsRichTextFxAndCapabilityView_SoftwareOnly()
    {
        using RaviaTestHost<LaneCShowcasePage> host = RaviaTestHost.CreateSoftwareOnly(
            new LaneCShowcasePage(),
            logicalWidth: 960f,
            logicalHeight: 620f);

        host.AssertNoWgpuInitialized();
        await host.WaitForSettledAsync();

        await host.SetThemeAsync(RaviaThemeMode.Dark);
        await host.WaitForSettledAsync();
        host.AssertNoVisualIssues(AllVisualLintRules);

        await host.SetThemeAsync(RaviaThemeMode.Light);
        await host.WaitForSettledAsync();
        host.AssertNoVisualIssues(AllVisualLintRules);

        host.AssertSteadyStateZeroGc(warmupFrames: 3, measuredFrames: 30);
        host.AssertIdleZeroRenders();
        Assert.Equal(0, host.ComponentHost.Animations.ActiveCount);
    }

    // ───────────────────────────── Must-Fail #7 ─────────────────────────────
    [Fact]
    public async Task MustFail7_M14ShowcaseShell_LaneCTab_InteractiveFlowOptInIsolationAndLearnSnippets()
    {
        // 1. Opt-in isolation: Ravia.Controls has zero assembly reference to Ravia.Fx.
        AssemblyName[] controlsRefs = typeof(CapabilityView).Assembly.GetReferencedAssemblies();
        Assert.DoesNotContain(controlsRefs, static r => string.Equals(r.Name, "Ravia.Fx", StringComparison.Ordinal));

        // 2. Mount M14ShowcaseShell directly at Lane C tab (initialTab: 2) under SoftwareOnly.
        using RaviaTestHost<M14ShowcaseShell> host = RaviaTestHost.CreateSoftwareOnly(
            new M14ShowcaseShell(initialTab: 2, requestedMode: RaviaRendererMode.SoftwareOnly),
            logicalWidth: 960f,
            logicalHeight: 620f);

        host.AssertNoWgpuInitialized();
        await host.WaitForSettledAsync();
        Assert.NotNull(await host.FindByKeyAsync("lane-c-status"));
        host.AssertIdleZeroRenders();

        // Interactive toggles: RTL, indeterminate progress, FX animation, Menu, ConfirmDialog, CapabilityView fallback button.
        await host.TapAsync(UiTarget.ByKey("lane-c-rtl-btn"));
        await host.WaitForSettledAsync();
        Assert.Contains("Dir=RTL", (await host.FindByKeyAsync("lane-c-status"))?.Text ?? string.Empty, StringComparison.Ordinal);

        await host.TapAsync(UiTarget.ByKey("lane-c-rtl-btn"));
        await host.WaitForSettledAsync();

        await host.TapAsync(UiTarget.ByKey("lane-c-progress-btn"));
        _ = host.Pump();
        await host.TapAsync(UiTarget.ByKey("lane-c-progress-btn"));
        await host.WaitForSettledAsync();

        await host.TapAsync(UiTarget.ByKey("lane-c-fx-btn"));
        _ = host.Pump();
        await host.TapAsync(UiTarget.ByKey("lane-c-fx-btn"));
        await host.WaitForSettledAsync();

        await host.TapAsync(UiTarget.ByKey("lane-c-menu-btn"));
        await host.WaitForSettledAsync();
        Assert.NotNull(await host.FindByKeyAsync("lane-c-menu"));
        await host.SendKeyAsync(KeyCode.Escape, KeyModifiers.None, isRepeat: false);
        await host.WaitForSettledAsync();

        var modalLintRules = new VisualLintOptions { Rules = VisualLintRule.All & ~VisualLintRule.InteractiveOverlap };
        await host.TapAsync(UiTarget.ByKey("lane-c-dialog-btn"));
        await host.WaitForSettledAsync();
        await host.SetThemeAsync(RaviaThemeMode.Light);
        host.AssertNoVisualIssues(modalLintRules);
        await host.SetThemeAsync(RaviaThemeMode.Dark);
        host.AssertNoVisualIssues(modalLintRules);
        await host.SendKeyAsync(KeyCode.Escape, KeyModifiers.None, isRepeat: false);
        await host.WaitForSettledAsync();

        // Verify full VisualLintRule.All at rest in Light & Dark before scrolling.
        await host.SetThemeAsync(RaviaThemeMode.Light);
        await host.WaitForSettledAsync();
        host.AssertNoVisualIssues(AllVisualLintRules);
        await host.SetThemeAsync(RaviaThemeMode.Dark);
        await host.WaitForSettledAsync();
        host.AssertNoVisualIssues(AllVisualLintRules);

        // Scroll Section 4 (CapabilityView) into view and verify non-protected preview is present while DRM preview is suppressed.
        await host.ScrollUntilVisibleAsync(UiTarget.ByKey("lane-c-scroll"), UiTarget.ByKey("lane-c-cap-action-btn"));
        Assert.NotNull(await host.FindByKeyAsync("lane-c-cap-preview-img"));
        Assert.Null(await host.FindByKeyAsync("lane-c-cap-drm-img"));
        await host.TapAsync(UiTarget.ByKey("lane-c-cap-action-btn"));
        await host.WaitForSettledAsync();
        Assert.Contains("Snapshot Exported", (await host.FindByKeyAsync("lane-c-status"))?.Text ?? string.Empty, StringComparison.Ordinal);

        // While scrolled down, verify contrast, truncation, overlap, and touch targets on the scrolled-in Section 4 cards.
        var scrolledLintRules = new VisualLintOptions { Rules = VisualLintRule.All & ~VisualLintRule.ChildOverflow };
        await host.SetThemeAsync(RaviaThemeMode.Light);
        await host.WaitForSettledAsync();
        host.AssertNoVisualIssues(scrolledLintRules);
        await host.SetThemeAsync(RaviaThemeMode.Dark);
        await host.WaitForSettledAsync();
        host.AssertNoVisualIssues(scrolledLintRules);

        // 3. Verify LaneCShowcasePage ALSO passes Light & Dark VisualLinter in GPU (HardwareOnly) mode.
        using (RaviaTestHost<LaneCShowcasePage> gpuPageHost = RaviaTestHost.CreateHardwareOnly(
            new LaneCShowcasePage(),
            logicalWidth: 960f,
            logicalHeight: 620f))
        {
            await gpuPageHost.SetThemeAsync(RaviaThemeMode.Dark);
            await gpuPageHost.WaitForSettledAsync();
            gpuPageHost.AssertNoVisualIssues(AllVisualLintRules);

            await gpuPageHost.SetThemeAsync(RaviaThemeMode.Light);
            await gpuPageHost.WaitForSettledAsync();
            gpuPageHost.AssertNoVisualIssues(AllVisualLintRules);
        }

        // 4. Verify LaneCW7aSnippets.cs covers PreviewImage, PreviewContent, protected mode, and CreateSoftwareOnly linting.
        string? repoRoot = FindWorktreeRoot();
        Assert.NotNull(repoRoot);
        string snippetPath = Path.Combine(repoRoot, "learn", "snippets", "Ravia.Learn.Snippets", "LaneCW7aSnippets.cs");
        Assert.True(File.Exists(snippetPath), $"Missing snippet file: {snippetPath}");
        string snippetSource = await File.ReadAllTextAsync(snippetPath);
        Assert.Contains("CreateComputeFallbackWithPreviewImage", snippetSource, StringComparison.Ordinal);
        Assert.Contains("CreateComputeFallbackWithPreviewContent", snippetSource, StringComparison.Ordinal);
        Assert.Contains("CreateProtectedMediaFallback", snippetSource, StringComparison.Ordinal);
        Assert.Contains("VerifySoftwareFallbackHost", snippetSource, StringComparison.Ordinal);
    }

    private static string? FindWorktreeRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "RaviaUi.slnx")))
            {
                return dir;
            }

            dir = Path.GetDirectoryName(dir);
        }

        return null;
    }
}
