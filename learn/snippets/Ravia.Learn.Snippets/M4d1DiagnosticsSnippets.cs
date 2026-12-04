using Ravia.Diagnostics;
using Ravia.Diagnostics.Mcp;
using Ravia.Testing;

namespace Ravia.Learn.Snippets;

public static class M4d1DiagnosticsSnippets
{
    public static async Task RunLiveRemoteE2eFlowAsync()
    {
        // Pre-grant mobile runtime permissions and forward Android loopback port in CI:
        await MobileDiagnosticsHelper.GrantAndroidPermissionsAsync(
            packageName: "dev.raviaui.samples.m4b",
            permissions: ["android.permission.POST_NOTIFICATIONS"]);
        await MobileDiagnosticsHelper.ForwardAndroidPortAsync(hostPort: 5921, devicePort: 5921);

        // Connect RaviaRemoteDriver over ws://127.0.0.1:5921/ and reuse the exact IRaviaDriver test flow:
        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(
            new Uri("ws://127.0.0.1:5921/"));

        await M4cTestingSnippets.VerifyProfileSaveFlowAsync(driver);

        // Inspect compile-time .ravia SourceMap, box-model edges, and reflection-free component state:
        DiagnosticsElementInspection? info = await driver.InspectElementAsync(UiTarget.ByKey("save-btn"));
        if (info?.Source is not null)
        {
            _ = (info.Source.FilePath, info.Source.Line, info.Source.RawClass);
        }

        // Enable the in-engine single-pass GPU Box-Model + live Frame/GC HUD overlay:
        await driver.SetOverlayOptionsAsync(new DiagnosticsOverlayOptions
        {
            ShowBoxModel = true,
            ShowHud = true,
            ShowSafeAreas = true,
            ShowMemoizationFlash = true,
            InspectedTarget = UiTarget.ByKey("save-btn"),
        });

        // Live-tweak Tailwind utility classes without recompiling or restarting:
        await driver.SetStyleOverrideAsync(
            UiTarget.ByKey("save-btn"),
            tailwindClasses: "px-6 py-3 rounded-xl bg-accent opacity-90");
        await driver.ClearStyleOverridesAsync();
    }

    public static Task<int> RunMcpStdioBridgeAsync(CancellationToken ct) =>
        RaviaDiagnosticsMcpServer.RunStdioAsync(
            new RaviaMcpServerOptions
            {
                DiagnosticsEndpoint = new Uri("ws://127.0.0.1:5921/"),
            },
            ct);
}
