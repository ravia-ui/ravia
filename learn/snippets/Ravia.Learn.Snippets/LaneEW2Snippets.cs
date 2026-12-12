using Ravia.Bridge;
using Ravia.Diagnostics;
using Ravia.Host;

namespace Ravia.Learn.Snippets;

public static class LaneEW2Snippets
{
    public static bool CheckMacOsBundleNotificationReadiness(IBridgeHostContext hostContext)
    {
        // Unbundled macOS CLI binaries have NSBundle.mainBundle.bundleIdentifier == null,
        // so UNUserNotificationCenter reports IsSupported == false (RequiresAppBundle).
        // Wrapping the executable with `ravia package macos` adds Contents/Info.plist +
        // CFBundleIdentifier and unlocks IsSupported == true automatically.
        IRaviaBridge bridge = MacOsBridge.CreateDefault(hostContext);
        return bridge.Notifications.IsSupported;
    }

    public static async Task<NotificationPermissionStatus> RequestNotificationPermissionSafelyAsync(
        IBridgeHostContext hostContext,
        CancellationToken ct = default)
    {
        IRaviaBridge bridge = MacOsBridge.CreateDefault(hostContext);
        if (!bridge.Notifications.IsSupported)
        {
            return NotificationPermissionStatus.RequiresAppBundle;
        }

        return await bridge.Notifications.RequestPermissionAsync(ct).ConfigureAwait(false);
    }

    public static async Task<(bool AndroidReady, bool IosReady)> ProbeConnectedTargetsAsync(
        IProcessCommandRunner? runner = null,
        CancellationToken ct = default)
    {
        // Ravia.Diagnostics exposes the same injectable IProcessCommandRunner seam used by
        // `ravia doctor`, `ravia devices`, and `ravia package macos` for offline-testable checks.
        DeviceProbeResult<AndroidDeviceInfo> android =
            await MobileDiagnosticsHelper.ListAndroidDevicesAsync(runner, ct).ConfigureAwait(false);
        DeviceProbeResult<IosSimulatorInfo> ios =
            await MobileDiagnosticsHelper.ListIosSimulatorsAsync(runner, availableOnly: true, ct).ConfigureAwait(false);

        return (android.IsToolAvailable, ios.IsToolAvailable);
    }
}
