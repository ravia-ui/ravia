using Ravia.Diagnostics;

namespace Ravia.Learn.Snippets;

public static class LaneEW3aSnippets
{
    public static async Task<(DiagnosticsHotReloadStatus Before, RpcHotReloadTriggerResult Triggered)> TriggerStatefulHotReloadAsync(
        Uri endpoint,
        CancellationToken ct = default)
    {
        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(endpoint, ct: ct).ConfigureAwait(false);
        DiagnosticsHotReloadStatus before = await driver.GetHotReloadStatusAsync(ct).ConfigureAwait(false);
        RpcHotReloadTriggerResult triggered = await driver.TriggerHotReloadAsync(ct).ConfigureAwait(false);
        return (before, triggered);
    }

    public static async Task<RpcApplySourceStylePatchResult> PatchRaviaClassesLiveAsync(
        RaviaRemoteDriver driver,
        string raviaFilePath,
        int line,
        string newClasses,
        string baselineClasses,
        CancellationToken ct = default)
    {
        return await driver.ApplySourceStylePatchAsync(
            raviaFilePath,
            line,
            newClasses,
            baselineClasses,
            ct).ConfigureAwait(false);
    }

    public static void ValidateDeviceIdentifier(string serialOrUdid, bool allowColon = false)
    {
        MobileDiagnosticsHelper.ValidateSafeIdentifier(serialOrUdid, nameof(serialOrUdid), allowColon);
    }
}
