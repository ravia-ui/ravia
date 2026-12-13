using Ravia.Diagnostics;
using Ravia.Host;
using Ravia.Testing.Devices;

namespace Ravia.Learn.Snippets;

public static class LaneEW3bSnippets
{
    public static HttpClient CreateInstrumentedHttpClient()
    {
        #region WrapHttpClient
        // Compiles identically in Debug and Release NativeAOT; constant-folds to
        // `return inner;` with 0 B overhead when Ravia.Diagnostics.IsSupported == false.
        HttpMessageHandler handler = RaviaDiagnosticsRegistry.WrapHttpHandler(new SocketsHttpHandler());
        return new HttpClient(handler);
        #endregion
    }

    public static HttpMessageHandler CreateCustomNetworkInspectorHandler()
    {
        #region CustomNetworkOptions
        return RaviaDiagnosticsHttpHandler.WrapIfSupported(
            new SocketsHttpHandler(),
            new NetworkInspectorOptions
            {
                MaxEntries = 256,
                CaptureBodyPreview = true,
                MaxBodyPreviewBytes = 2048,
                RedactSensitiveHeaders = true,
                RedactSensitiveQueryParams = true,
            });
        #endregion
    }

    public static async Task InspectProfilersAsync(Uri endpoint, CancellationToken ct)
    {
        #region QueryProfilers
        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(endpoint, ct: ct);

        DiagnosticsProfilerFramesSnapshot frames = await driver.GetProfilerFramesAsync(limit: 60, ct: ct);
        DiagnosticsMemoMissSnapshot misses = await driver.GetMemoMissesAsync(limit: 50, ct: ct);
        DiagnosticsVramBreakdown vram = await driver.GetVramBreakdownAsync(ct);
        DiagnosticsNetworkSnapshot network = await driver.GetNetworkRequestsAsync(limit: 50, ct: ct);

        _ = (frames.CurrentFps, misses.TotalMemoMissCount, vram.TotalGpuEstimatedBytes, network.TotalCapturedCount);
        #endregion
    }

    public static async Task<OsDialogResult> AllowAndroidPermissionAsync(string? serial, CancellationToken ct)
    {
        #region OsDialogHelper
        IOsDialogHelper dialogs = new OsDialogAutomator();
        OsDialogResult result = await dialogs.HandlePermissionDialogAsync(
            new OsDialogRequest
            {
                Platform = OsDialogPlatform.Android,
                Action = OsDialogAction.WhileUsing,
                DeviceId = serial,
            },
            ct);
        return result;
        #endregion
    }
}
