using Ravia.Testing;

namespace Ravia.Learn.Snippets;

public static class M4cTestingSnippets
{
    public static async Task VerifyProfileSaveFlowAsync(IRaviaDriver driver)
    {
        await driver.SetViewportAsync(390f, 844f, dpiScale: 2f, modality: InputModality.Touch);
        await driver.WaitForSettledAsync();

        await driver.EnterTextAsync(UiTarget.ByKey("display-name-input"), "Ada Lovelace", clearExisting: true);
        await driver.TapAsync(UiTarget.ByKey("notifications-switch"));
        await driver.TapAsync(UiTarget.ByKey("save-btn"));
        await driver.WaitForSettledAsync();

        UiElementRef? banner = await driver.FindByKeyAsync("saved-banner");
        if (banner is null || !string.Equals(banner.Text, "Saved Ada Lovelace", StringComparison.Ordinal))
        {
            throw new RaviaAssertionException("Expected saved banner with updated display name.");
        }
    }

    public static async Task RunHeadlessSuiteAsync(string goldenPath, string artifactDir)
    {
        using RaviaTestHost<M4cTestingExample> host = RaviaTestHost.Create(
            new M4cTestingExample(),
            new RaviaTestHostOptions
            {
                LogicalWidth = 390f,
                LogicalHeight = 844f,
                DpiScale = 2f,
                InputModality = InputModality.Touch,
            });

        await VerifyProfileSaveFlowAsync(host);
        host.AssertNoVisualIssues();
        host.AssertSteadyStateZeroGc(warmupFrames: 3, measuredFrames: 30);
        host.AssertIdleZeroRenders(idleChecks: 5);

        await host.AssertMatchesGoldenAsync(
            goldenPath,
            new GoldenDiffOptions
            {
                MaxChannelDelta = 2,
                MaxDiffPixelRatio = 0.001,
                FailureArtifactDirectory = artifactDir,
            });
    }
}
