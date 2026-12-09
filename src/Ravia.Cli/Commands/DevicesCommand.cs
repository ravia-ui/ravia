using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.Json;
using Ravia.Diagnostics;

namespace Ravia.Cli.Commands;

/// <summary>
/// Implements <c>ravia devices</c> (<c>list [--json]</c>, <c>forward [--remove]</c>, <c>grant-android</c>,
/// <c>grant-ios</c>) wrapping <see cref="MobileDiagnosticsHelper"/> with graceful missing-tool reporting.
/// </summary>
internal static class DevicesCommand
{
    public static async Task<int> RunAsync(
        IReadOnlyList<string> args,
        TextWriter stdout,
        TextWriter stderr,
        IProcessCommandRunner runner,
        CancellationToken ct)
    {
        if (args.Count > 0 && args[0] is "-h" or "--help")
        {
            WriteHelp(stdout);
            return 0;
        }

        string subcommand = args.Count == 0 || args[0].StartsWith("-", StringComparison.Ordinal)
            ? "list"
            : args[0].ToLowerInvariant();
        IReadOnlyList<string> subArgs = args.Count == 0 || args[0].StartsWith("-", StringComparison.Ordinal)
            ? args
            : args.Skip(1).ToArray();

        return subcommand switch
        {
            "list" => await RunListAsync(subArgs, stdout, stderr, runner, ct).ConfigureAwait(false),
            "forward" => await RunForwardAsync(subArgs, stdout, stderr, runner, ct).ConfigureAwait(false),
            "tunnel-ios" => await RunTunnelIosAsync(subArgs, stdout, stderr, runner, ct).ConfigureAwait(false),
            "grant-android" => await RunGrantAndroidAsync(subArgs, stdout, stderr, runner, ct).ConfigureAwait(false),
            "grant-ios" => await RunGrantIosAsync(subArgs, stdout, stderr, runner, ct).ConfigureAwait(false),
            _ => await WriteUnknownSubcommandAsync(subcommand, stderr).ConfigureAwait(false),
        };
    }

    private static async Task<int> RunListAsync(
        IReadOnlyList<string> args,
        TextWriter stdout,
        TextWriter stderr,
        IProcessCommandRunner runner,
        CancellationToken ct)
    {
        bool asJson = false;
        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--json":
                    asJson = true;
                    break;
                case "-h":
                case "--help":
                    WriteHelp(stdout);
                    return 0;
                default:
                    await stderr.WriteLineAsync($"Unknown option '{args[i]}' for 'ravia devices list'.").ConfigureAwait(false);
                    return 2;
            }
        }

        Task<DeviceProbeResult<AndroidDeviceInfo>> androidTask = MobileDiagnosticsHelper.ListAndroidDevicesAsync(runner, ct);
        Task<DeviceProbeResult<IosSimulatorInfo>> iosTask = MobileDiagnosticsHelper.ListIosSimulatorsAsync(runner, availableOnly: true, ct);
        Task<DeviceProbeResult<PhysicalIosDeviceInfo>> physicalIosTask = IosTunnelHelper.ListPhysicalIosDevicesAsync(runner, ct: ct);
        await Task.WhenAll(androidTask, iosTask, physicalIosTask).ConfigureAwait(false);
        DeviceProbeResult<AndroidDeviceInfo> android = androidTask.Result;
        DeviceProbeResult<IosSimulatorInfo> ios = iosTask.Result;
        DeviceProbeResult<PhysicalIosDeviceInfo> physicalIos = physicalIosTask.Result;

        var desktop = new DesktopHostInfo(
            RuntimeInformation.OSDescription.Trim(),
            RuntimeInformation.ProcessArchitecture.ToString(),
            OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64);

        var report = new DevicesListReport(
            Desktop: desktop,
            IosAvailable: ios.IsToolAvailable,
            IosWarning: ios.Warning,
            IosSimulators: ios.Items,
            AndroidAvailable: android.IsToolAvailable,
            AndroidWarning: android.Warning,
            AndroidDevices: android.Items,
            PhysicalIosAvailable: physicalIos.IsToolAvailable,
            PhysicalIosWarning: physicalIos.Warning,
            PhysicalIosDevices: physicalIos.Items);

        if (asJson)
        {
            string json = JsonSerializer.Serialize(report, RaviaCliJsonContext.Default.DevicesListReport);
            await stdout.WriteLineAsync(json).ConfigureAwait(false);
            return 0;
        }

        await stdout.WriteLineAsync($"Desktop: {desktop.OsDescription} ({desktop.Architecture}) [native host: {(desktop.IsSupportedHost ? "supported" : "headless-only")}]").ConfigureAwait(false);
        await stdout.WriteLineAsync($"iOS Simulators ({ios.Items.Count}):" + (ios.Warning is null ? string.Empty : $" [{ios.Warning}]")).ConfigureAwait(false);
        foreach (IosSimulatorInfo sim in ios.Items)
        {
            await stdout.WriteLineAsync($"  - {sim.Name} ({sim.Runtime}) [{sim.State}] {sim.Udid}").ConfigureAwait(false);
        }

        await stdout.WriteLineAsync($"Physical iOS Devices ({physicalIos.Items.Count}):" + (physicalIos.Warning is null ? string.Empty : $" [{physicalIos.Warning}]")).ConfigureAwait(false);
        foreach (PhysicalIosDeviceInfo pdev in physicalIos.Items)
        {
            string model = pdev.Model is null ? string.Empty : $" ({pdev.Model})";
            await stdout.WriteLineAsync($"  - {pdev.Name}{model} [{pdev.ConnectionType}] {pdev.Udid}").ConfigureAwait(false);
        }

        await stdout.WriteLineAsync($"Android Devices ({android.Items.Count}):" + (android.Warning is null ? string.Empty : $" [{android.Warning}]")).ConfigureAwait(false);
        foreach (AndroidDeviceInfo dev in android.Items)
        {
            string model = dev.Model is null ? string.Empty : $" ({dev.Model})";
            await stdout.WriteLineAsync($"  - {dev.Serial}{model} [{dev.State}]").ConfigureAwait(false);
        }

        return 0;
    }

    private static async Task<int> RunForwardAsync(
        IReadOnlyList<string> args,
        TextWriter stdout,
        TextWriter stderr,
        IProcessCommandRunner runner,
        CancellationToken ct)
    {
        int hostPort = 5921;
        int devicePort = 5921;
        string? serial = null;
        bool remove = false;

        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--port":
                    if (i + 1 >= args.Count || !int.TryParse(args[++i], out hostPort))
                    {
                        await stderr.WriteLineAsync("Invalid --port value.").ConfigureAwait(false);
                        return 2;
                    }

                    break;
                case "--device-port":
                    if (i + 1 >= args.Count || !int.TryParse(args[++i], out devicePort))
                    {
                        await stderr.WriteLineAsync("Invalid --device-port value.").ConfigureAwait(false);
                        return 2;
                    }

                    break;
                case "--serial":
                    if (i + 1 >= args.Count)
                    {
                        await stderr.WriteLineAsync("Option '--serial' requires a value.").ConfigureAwait(false);
                        return 2;
                    }

                    serial = args[++i];
                    break;
                case "--remove":
                    remove = true;
                    break;
                default:
                    await stderr.WriteLineAsync($"Unknown option '{args[i]}' for 'ravia devices forward'.").ConfigureAwait(false);
                    return 2;
            }
        }

        try
        {
            if (remove)
            {
                await MobileDiagnosticsHelper.RemoveAndroidPortForwardAsync(hostPort, serial, runner, ct).ConfigureAwait(false);
                await stdout.WriteLineAsync($"Removed Android TCP forward on host port {hostPort}.").ConfigureAwait(false);
            }
            else
            {
                await MobileDiagnosticsHelper.ForwardAndroidPortAsync(hostPort, devicePort, serial, runner, ct).ConfigureAwait(false);
                await stdout.WriteLineAsync($"Forwarded Android tcp:{hostPort} -> tcp:{devicePort}.").ConfigureAwait(false);
            }

            return 0;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception or FileNotFoundException)
        {
            await stderr.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 1;
        }
    }

    private static async Task<int> RunGrantAndroidAsync(
        IReadOnlyList<string> args,
        TextWriter stdout,
        TextWriter stderr,
        IProcessCommandRunner runner,
        CancellationToken ct)
    {
        string? packageName = null;
        string? permsRaw = null;
        string? serial = null;

        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--package":
                    if (i + 1 >= args.Count) { await stderr.WriteLineAsync("Option '--package' requires a value.").ConfigureAwait(false); return 2; }
                    packageName = args[++i];
                    break;
                case "--permissions":
                    if (i + 1 >= args.Count) { await stderr.WriteLineAsync("Option '--permissions' requires a value.").ConfigureAwait(false); return 2; }
                    permsRaw = args[++i];
                    break;
                case "--serial":
                    if (i + 1 >= args.Count) { await stderr.WriteLineAsync("Option '--serial' requires a value.").ConfigureAwait(false); return 2; }
                    serial = args[++i];
                    break;
                default:
                    await stderr.WriteLineAsync($"Unknown option '{args[i]}' for 'ravia devices grant-android'.").ConfigureAwait(false);
                    return 2;
            }
        }

        if (string.IsNullOrWhiteSpace(packageName) || string.IsNullOrWhiteSpace(permsRaw))
        {
            await stderr.WriteLineAsync("Usage: ravia devices grant-android --package <pkg> --permissions <p1,p2> [--serial <id>]").ConfigureAwait(false);
            return 2;
        }

        string[] perms = permsRaw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (perms.Length == 0)
        {
            await stderr.WriteLineAsync("At least one Android permission must be specified in '--permissions'.").ConfigureAwait(false);
            return 2;
        }

        try
        {
            await MobileDiagnosticsHelper.GrantAndroidPermissionsAsync(packageName, perms, serial, runner, ct).ConfigureAwait(false);
            await stdout.WriteLineAsync($"Granted {perms.Length} Android permission(s) to '{packageName}'.").ConfigureAwait(false);
            return 0;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception or FileNotFoundException)
        {
            await stderr.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 1;
        }
    }

    private static async Task<int> RunGrantIosAsync(
        IReadOnlyList<string> args,
        TextWriter stdout,
        TextWriter stderr,
        IProcessCommandRunner runner,
        CancellationToken ct)
    {
        string? bundleId = null;
        string? servicesRaw = null;
        string udid = "booted";

        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--bundle":
                    if (i + 1 >= args.Count) { await stderr.WriteLineAsync("Option '--bundle' requires a value.").ConfigureAwait(false); return 2; }
                    bundleId = args[++i];
                    break;
                case "--services":
                    if (i + 1 >= args.Count) { await stderr.WriteLineAsync("Option '--services' requires a value.").ConfigureAwait(false); return 2; }
                    servicesRaw = args[++i];
                    break;
                case "--udid":
                    if (i + 1 >= args.Count) { await stderr.WriteLineAsync("Option '--udid' requires a value.").ConfigureAwait(false); return 2; }
                    udid = args[++i];
                    break;
                default:
                    await stderr.WriteLineAsync($"Unknown option '{args[i]}' for 'ravia devices grant-ios'.").ConfigureAwait(false);
                    return 2;
            }
        }

        if (string.IsNullOrWhiteSpace(bundleId) || string.IsNullOrWhiteSpace(servicesRaw))
        {
            await stderr.WriteLineAsync("Usage: ravia devices grant-ios --bundle <id> --services <s1,s2> [--udid booted]").ConfigureAwait(false);
            return 2;
        }

        string[] services = servicesRaw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (services.Length == 0)
        {
            await stderr.WriteLineAsync("At least one iOS Simulator privacy service must be specified in '--services'.").ConfigureAwait(false);
            return 2;
        }

        try
        {
            await MobileDiagnosticsHelper.GrantIosSimulatorPrivacyAsync(bundleId, services, udid, runner, ct).ConfigureAwait(false);
            await stdout.WriteLineAsync($"Granted {services.Length} iOS Simulator privacy service(s) to '{bundleId}'.").ConfigureAwait(false);
            return 0;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception or FileNotFoundException)
        {
            await stderr.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 1;
        }
    }

    private static async Task<int> RunTunnelIosAsync(
        IReadOnlyList<string> args,
        TextWriter stdout,
        TextWriter stderr,
        IProcessCommandRunner runner,
        CancellationToken ct)
    {
        int localPort = 5921;
        int devicePort = 5921;
        string? udid = null;

        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--port":
                    if (i + 1 >= args.Count || !int.TryParse(args[++i], out localPort))
                    {
                        await stderr.WriteLineAsync("Invalid --port value.").ConfigureAwait(false);
                        return 2;
                    }

                    break;
                case "--device-port":
                    if (i + 1 >= args.Count || !int.TryParse(args[++i], out devicePort))
                    {
                        await stderr.WriteLineAsync("Invalid --device-port value.").ConfigureAwait(false);
                        return 2;
                    }

                    break;
                case "--udid":
                    if (i + 1 >= args.Count)
                    {
                        await stderr.WriteLineAsync("Option '--udid' requires a value.").ConfigureAwait(false);
                        return 2;
                    }

                    udid = args[++i];
                    break;
                default:
                    await stderr.WriteLineAsync($"Unknown option '{args[i]}' for 'ravia devices tunnel-ios'.").ConfigureAwait(false);
                    return 2;
            }
        }

        try
        {
            IProcessCommandRunner? explicitRunner = ReferenceEquals(runner, MobileDiagnosticsHelper.DefaultRunner) ? null : runner;
            await using IosUsbTunnelHandle handle = await IosTunnelHelper.StartIosUsbTunnelAsync(
                localPort,
                devicePort,
                udid,
                explicitRunner,
                ct).ConfigureAwait(false);
            await stdout.WriteLineAsync($"Tunneling iOS USB {handle.Endpoint} -> device:{handle.DevicePort}. Press Ctrl+C to stop.").ConfigureAwait(false);
            if (explicitRunner is null)
            {
                try
                {
                    int exitCode = await handle.WaitForExitAsync(ct).ConfigureAwait(false);
                    if (!ct.IsCancellationRequested)
                    {
                        await stderr.WriteLineAsync($"iproxy tunnel exited unexpectedly with code {exitCode}.").ConfigureAwait(false);
                        return 1;
                    }
                }
                catch (OperationCanceledException)
                {
                    // Clean shutdown via Ctrl+C.
                }
            }

            return 0;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception or FileNotFoundException)
        {
            await stderr.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 1;
        }
    }

    private static async Task<int> WriteUnknownSubcommandAsync(string subcommand, TextWriter stderr)
    {
        await stderr.WriteLineAsync($"Unknown 'ravia devices' subcommand '{subcommand}'.").ConfigureAwait(false);
        return 2;
    }

    private static void WriteHelp(TextWriter stdout)
    {
        stdout.WriteLine("Usage: ravia devices <subcommand> [options]");
        stdout.WriteLine("  list [--json]                                                      List desktop host, iOS Simulators, physical iOS USB devices, and Android devices");
        stdout.WriteLine("  forward [--port 5921] [--device-port 5921] [--serial id] [--remove] Forward/remove Android diagnostics TCP port");
        stdout.WriteLine("  tunnel-ios [--port 5921] [--device-port 5921] [--udid id]          Tunnel a physical iOS USB device diagnostics TCP port via iproxy");
        stdout.WriteLine("  grant-android --package <pkg> --permissions <p1,p2> [--serial id]  Pre-grant Android runtime permissions");
        stdout.WriteLine("  grant-ios --bundle <id> --services <s1,s2> [--udid booted]         Pre-grant iOS Simulator privacy services");
    }
}
