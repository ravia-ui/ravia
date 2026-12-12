using Ravia.Diagnostics;

namespace Ravia.Cli.Commands;

/// <summary>Concrete device or host selection produced by <see cref="RunDeviceSelector"/>.</summary>
internal sealed record SelectedRunDevice(
    RunTarget Target,
    string DeviceId,
    string DeviceName,
    IosLaunchKind IosKind = IosLaunchKind.None,
    bool NeedsSimulatorBoot = false,
    bool NeedsSimulatorBootStatusWait = false);

/// <summary>
/// Deterministic target host and mobile device selector for <c>ravia run</c>, reusing
/// <see cref="MobileDiagnosticsHelper"/> and <see cref="IosTunnelHelper"/> with strict OS and
/// identifier safety guards.
/// </summary>
internal static class RunDeviceSelector
{
    public static async Task<(SelectedRunDevice? Device, string? Error, int ExitCode)> SelectAsync(
        RunTarget target,
        string? deviceQuery,
        IProcessCommandRunner runner,
        IDoctorEnvironment env,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(env);

        switch (target)
        {
            case RunTarget.MacOs:
                if (!env.IsMacOS)
                {
                    return (null, $"Target 'macos' requires a macOS host (current host: {env.OsDisplayName}).", 1);
                }

                return (new SelectedRunDevice(
                    RunTarget.MacOs,
                    DeviceId: "macos-local",
                    DeviceName: $"macOS ({env.ProcessArchitecture})"), null, 0);

            case RunTarget.Web:
                return (new SelectedRunDevice(
                    RunTarget.Web,
                    DeviceId: "browser-wasm",
                    DeviceName: "Browser (WebAssembly)"), null, 0);

            case RunTarget.Android:
                return await SelectAndroidAsync(deviceQuery, runner, ct).ConfigureAwait(false);

            case RunTarget.Ios:
                if (!env.IsMacOS)
                {
                    return (null, $"Target 'ios' requires a macOS host with Xcode (current host: {env.OsDisplayName}).", 1);
                }

                return await SelectIosAsync(deviceQuery, runner, ct).ConfigureAwait(false);

            default:
                return (null, $"Unsupported run target '{target}'.", 2);
        }
    }

    private static async Task<(SelectedRunDevice? Device, string? Error, int ExitCode)> SelectAndroidAsync(
        string? deviceQuery,
        IProcessCommandRunner runner,
        CancellationToken ct)
    {
        DeviceProbeResult<AndroidDeviceInfo> probe =
            await MobileDiagnosticsHelper.ListAndroidDevicesAsync(runner, ct).ConfigureAwait(false);

        if (!probe.IsToolAvailable)
        {
            return (null, $"Android 'adb' is unavailable: {probe.Warning ?? "not found on PATH"}. Run 'ravia doctor --target android' to verify SDK setup.", 1);
        }

        if (!string.IsNullOrWhiteSpace(probe.Warning) && probe.Items.Count == 0)
        {
            return (null, $"Failed to probe Android devices: {probe.Warning}", 1);
        }

        IReadOnlyList<AndroidDeviceInfo> all = probe.Items;
        List<AndroidDeviceInfo> online = all.Where(static d => string.Equals(d.State, "device", StringComparison.OrdinalIgnoreCase)).ToList();

        AndroidDeviceInfo? chosen;
        if (!string.IsNullOrWhiteSpace(deviceQuery))
        {
            string q = deviceQuery.Trim();
            AndroidDeviceInfo? exactAny = all.FirstOrDefault(d =>
                string.Equals(d.Serial, q, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(d.Model, q, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(d.Product, q, StringComparison.OrdinalIgnoreCase));

            if (exactAny is null)
            {
                string availableList = online.Count == 0
                    ? "none online"
                    : string.Join(", ", online.Select(static d => d.Serial));
                return (null, $"Android device '{q}' was not found. Online devices: {availableList}.", 1);
            }

            if (!string.Equals(exactAny.State, "device", StringComparison.OrdinalIgnoreCase))
            {
                return (null, FormatNonOnlineAndroidError(exactAny), 1);
            }

            chosen = exactAny;
        }
        else
        {
            if (online.Count == 0)
            {
                if (all.Count > 0)
                {
                    return (null, FormatNonOnlineAndroidError(all[0]), 1);
                }

                return (null, "No online Android device or emulator found. Start a hardware-accelerated Vulkan emulator via 'make android-emu' (never '-gpu swiftshader') or connect a USB device with debugging enabled.", 1);
            }

            chosen = online[0];
        }

        try
        {
            MobileDiagnosticsHelper.ValidateSafeIdentifier(chosen.Serial, nameof(chosen.Serial), allowColon: true);
        }
        catch (ArgumentException ex)
        {
            return (null, $"Resolved Android device serial '{chosen.Serial}' failed identifier validation: {ex.Message}", 1);
        }

        string displayName = string.IsNullOrWhiteSpace(chosen.Model)
            ? chosen.Serial
            : $"{chosen.Model} ({chosen.Serial})";
        return (new SelectedRunDevice(RunTarget.Android, chosen.Serial, displayName), null, 0);
    }

    private static string FormatNonOnlineAndroidError(AndroidDeviceInfo dev)
    {
        if (string.Equals(dev.State, "unauthorized", StringComparison.OrdinalIgnoreCase))
        {
            return $"Android device '{dev.Serial}' is 'unauthorized'. Unlock the device, accept the 'Allow USB debugging' prompt, or run 'adb reconnect'.";
        }

        if (string.Equals(dev.State, "offline", StringComparison.OrdinalIgnoreCase))
        {
            return $"Android device '{dev.Serial}' is 'offline'. Reconnect USB or restart the emulator via 'make android-emu'.";
        }

        return $"Android device '{dev.Serial}' is in state '{dev.State}' (expected 'device').";
    }

    private static async Task<(SelectedRunDevice? Device, string? Error, int ExitCode)> SelectIosAsync(
        string? deviceQuery,
        IProcessCommandRunner runner,
        CancellationToken ct)
    {
        DeviceProbeResult<IosSimulatorInfo> simProbe =
            await MobileDiagnosticsHelper.ListIosSimulatorsAsync(runner, availableOnly: true, ct).ConfigureAwait(false);
        DeviceProbeResult<PhysicalIosDeviceInfo> usbProbe =
            await IosTunnelHelper.ListPhysicalIosDevicesAsync(runner, ct: ct).ConfigureAwait(false);

        if (!simProbe.IsToolAvailable && !usbProbe.IsToolAvailable)
        {
            return (null, $"Neither Xcode 'xcrun simctl' nor physical iOS tools are available ({simProbe.Warning ?? usbProbe.Warning}). Run 'ravia doctor --target ios'.", 1);
        }

        IReadOnlyList<IosSimulatorInfo> sims = simProbe.Items;
        IReadOnlyList<PhysicalIosDeviceInfo> usbs = usbProbe.Items;

        if (!string.IsNullOrWhiteSpace(deviceQuery))
        {
            string q = deviceQuery.Trim();
            if (string.Equals(q, "usb", StringComparison.OrdinalIgnoreCase))
            {
                if (usbs.Count == 0)
                {
                    return (null, "No physical USB iOS device detected. Connect an unlocked paired device or run 'ravia devices'.", 1);
                }

                return BuildPhysicalIosSelection(usbs[0]);
            }

            if (string.Equals(q, "booted", StringComparison.OrdinalIgnoreCase))
            {
                IosSimulatorInfo? booted = sims.FirstOrDefault(static s => string.Equals(s.State, "Booted", StringComparison.OrdinalIgnoreCase));
                if (booted is null)
                {
                    return (null, "No booted iOS Simulator found. Omit '--device booted' to auto-boot the first available simulator.", 1);
                }

                return BuildSimulatorSelection(booted);
            }

            IosSimulatorInfo? matchedSim =
                sims.FirstOrDefault(s => string.Equals(s.Udid, q, StringComparison.OrdinalIgnoreCase))
                ?? sims.FirstOrDefault(s => string.Equals(s.Name, q, StringComparison.OrdinalIgnoreCase));
            if (matchedSim is not null)
            {
                return BuildSimulatorSelection(matchedSim);
            }

            PhysicalIosDeviceInfo? matchedUsb =
                usbs.FirstOrDefault(u => string.Equals(u.Udid, q, StringComparison.OrdinalIgnoreCase))
                ?? usbs.FirstOrDefault(u => string.Equals(u.Name, q, StringComparison.OrdinalIgnoreCase))
                ?? usbs.FirstOrDefault(u => !string.IsNullOrWhiteSpace(u.Model) && string.Equals(u.Model, q, StringComparison.OrdinalIgnoreCase));
            if (matchedUsb is not null)
            {
                return BuildPhysicalIosSelection(matchedUsb);
            }

            return (null, $"iOS target device '{q}' not found among available simulators ({sims.Count}) or connected USB devices ({usbs.Count}).", 1);
        }

        // Default selection: prefer an already-booted Simulator, then first available Simulator, then physical USB device.
        IosSimulatorInfo? defaultSim =
            sims.FirstOrDefault(static s => string.Equals(s.State, "Booted", StringComparison.OrdinalIgnoreCase))
            ?? sims.FirstOrDefault(static s => string.Equals(s.State, "Booting", StringComparison.OrdinalIgnoreCase))
            ?? sims.FirstOrDefault();

        if (defaultSim is not null)
        {
            return BuildSimulatorSelection(defaultSim);
        }

        if (usbs.Count > 0)
        {
            return BuildPhysicalIosSelection(usbs[0]);
        }

        return (null, "No available iOS Simulator or connected physical iOS device found. Install an iOS Simulator runtime in Xcode or run 'ravia doctor --target ios'.", 1);
    }

    private static (SelectedRunDevice? Device, string? Error, int ExitCode) BuildSimulatorSelection(IosSimulatorInfo sim)
    {
        try
        {
            MobileDiagnosticsHelper.ValidateSafeIdentifier(sim.Udid, nameof(sim.Udid));
        }
        catch (ArgumentException ex)
        {
            return (null, $"Resolved iOS Simulator UDID '{sim.Udid}' failed identifier validation: {ex.Message}", 1);
        }

        bool isShutdown = string.Equals(sim.State, "Shutdown", StringComparison.OrdinalIgnoreCase);
        bool isBooting = string.Equals(sim.State, "Booting", StringComparison.OrdinalIgnoreCase);
        bool isBooted = string.Equals(sim.State, "Booted", StringComparison.OrdinalIgnoreCase);

        return (new SelectedRunDevice(
            RunTarget.Ios,
            DeviceId: sim.Udid,
            DeviceName: $"{sim.Name} ({sim.Runtime})",
            IosKind: IosLaunchKind.Simulator,
            NeedsSimulatorBoot: isShutdown || (!isBooted && !isBooting),
            NeedsSimulatorBootStatusWait: !isBooted), null, 0);
    }

    private static (SelectedRunDevice? Device, string? Error, int ExitCode) BuildPhysicalIosSelection(PhysicalIosDeviceInfo usb)
    {
        try
        {
            MobileDiagnosticsHelper.ValidateSafeIdentifier(usb.Udid, nameof(usb.Udid));
        }
        catch (ArgumentException ex)
        {
            return (null, $"Resolved physical iOS device UDID '{usb.Udid}' failed identifier validation: {ex.Message}", 1);
        }

        string label = string.IsNullOrWhiteSpace(usb.Model) ? usb.Name : $"{usb.Name} ({usb.Model})";
        return (new SelectedRunDevice(
            RunTarget.Ios,
            DeviceId: usb.Udid,
            DeviceName: label,
            IosKind: IosLaunchKind.PhysicalUsb), null, 0);
    }
}
