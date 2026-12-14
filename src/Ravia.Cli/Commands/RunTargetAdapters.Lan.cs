using System.Globalization;
using Ravia.Diagnostics;

namespace Ravia.Cli.Commands;

internal static partial class RunTargetAdapters
{
    private static void ResolveLanConfiguration(
        ResolvedRunProject project,
        SelectedRunDevice device,
        RunCommandOptions options,
        ILanAddressProvider lanProvider,
        List<string> warnings,
        ref string tunnelMode,
        ref int? hostPort,
        ref int? devicePort,
        out bool lanEnabled,
        out string? lanHost,
        out string? authToken)
    {
        lanEnabled = false;
        lanHost = null;
        authToken = null;

        bool requested = options.Lan || options.Qr || !string.IsNullOrWhiteSpace(options.LanHost);
        if (!requested)
        {
            return;
        }

        if (project.Target == RunTarget.Web)
        {
            warnings.Add("LAN QR pairing is not applicable to the 'web' target; ignoring --lan/--qr.");
            return;
        }

        if (options.IsRelease)
        {
            warnings.Add("Configuration 'Release' disables LAN diagnostics pairing to keep Release binaries production-identical.");
            return;
        }

        lanEnabled = true;
        authToken = RaviaDiagnosticsAgent.GenerateSecureLanToken();

        if (!string.IsNullOrWhiteSpace(options.LanHost))
        {
            lanHost = options.LanHost.Trim();
        }
        else if (project.Target == RunTarget.MacOs ||
                 (project.Target == RunTarget.Ios && device.IosKind == IosLaunchKind.Simulator))
        {
            lanHost = lanProvider.GetHostLanAddress() ?? "127.0.0.1";
        }
        else
        {
            // Physical iOS/Android devices report their own Wi-Fi IP via DiagnosticsServerInfo.LanHost after connect.
            lanHost = null;
        }

        // When --no-tunnel or explicit --lan-host is active with LAN enabled, route CLI RPC directly over LAN.
        if (options.NoTunnel || !string.IsNullOrWhiteSpace(options.LanHost))
        {
            tunnelMode = "lan";
            int effectivePort = options.ExplicitPort ?? devicePort ?? hostPort ?? RaviaDiagnosticsAgent.DefaultPort;
            devicePort = effectivePort;
            if (options.NoTunnel)
            {
                hostPort = null;
            }
            else if (hostPort is null)
            {
                hostPort = effectivePort;
            }
        }
    }

    private static void AppendLanEnvironment(
        bool lanEnabled,
        string? authToken,
        string envPrefix,
        Dictionary<string, string> env)
    {
        if (!lanEnabled)
        {
            return;
        }

        env[envPrefix + "RAVIA_DIAGNOSTICS_LAN"] = "1";
        if (!string.IsNullOrEmpty(authToken))
        {
            env[envPrefix + "RAVIA_DIAGNOSTICS_TOKEN"] = authToken;
        }
    }

    /// <summary>
    /// Stages a one-shot <c>0600</c> <c>.ravia-diagnostics-lan</c> file into the Android Debug app's private
    /// <c>files/</c> directory via <c>adb shell run-as &lt;pkg&gt;</c> piping <c>port=</c> and <c>token=</c>
    /// strictly over standard input (zero secrets on process argv or <c>logcat</c>).
    /// </summary>
    public static async Task<(bool Ok, string? Error)> StageAndroidLanConfigAsync(
        RunTargetPlan plan,
        IProcessCommandRunner runner,
        IStreamingProcessRunner streamingRunner,
        CancellationToken ct)
    {
        if (!plan.LanEnabled || string.IsNullOrEmpty(plan.DiagnosticsAuthToken))
        {
            return (true, null);
        }

        string appId = ResolveApplicationId(plan.Project) ?? plan.ApplicationId ?? plan.Project.AssemblyName;
        MobileDiagnosticsHelper.ValidateSafeIdentifier(appId, nameof(appId));

        int port = plan.DeviceDiagnosticsPort ?? plan.HostDiagnosticsPort ?? RaviaDiagnosticsAgent.DefaultPort;
        string stdinPayload = $"port={port.ToString(CultureInfo.InvariantCulture)}\ntoken={plan.DiagnosticsAuthToken}\n";

        string[] adbArgs =
        [
            "-s", plan.Device.DeviceId,
            "shell", "run-as", appId,
            "sh", "-c", "umask 077 && cat > files/.ravia-diagnostics-lan",
        ];

        ProcessCommandResult res = await ProcessCommandExtensions.RunWithStdinAsync(
            runner,
            streamingRunner,
            "adb",
            adbArgs,
            stdinPayload,
            ct).ConfigureAwait(false);
        if (res.ExitCode != 0)
        {
            return (false, $"Failed to stage Android LAN diagnostics config via 'adb shell run-as' ({res.ExitCode}): {FirstNonEmpty(res.StandardError, res.StandardOutput)}");
        }

        return (true, null);
    }

    private static RunPlannedCommand BuildAndroidLanStagingPlannedCommand(SelectedRunDevice device, string packageId) =>
        new(
            "adb",
            [
                "-s", device.DeviceId,
                "shell", "run-as", packageId,
                "sh", "-c", "umask 077 && cat > files/.ravia-diagnostics-lan",
            ]);
}
