using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace Ravia.Diagnostics;

/// <summary>Connected Android device or emulator parsed from <c>adb devices -l</c>.</summary>
public sealed record AndroidDeviceInfo(
    string Serial,
    string State,
    string? Model,
    string? Product,
    string? TransportId);

/// <summary>iOS Simulator parsed from <c>xcrun simctl list devices --json</c>.</summary>
public sealed record IosSimulatorInfo(
    string Udid,
    string Name,
    string State,
    string Runtime,
    bool IsAvailable);

/// <summary>Structured result returned by device discovery probes so missing host tools degrade gracefully.</summary>
public sealed record DeviceProbeResult<T>(
    bool IsToolAvailable,
    string? Warning,
    IReadOnlyList<T> Items);

/// <summary>
/// Result of executing a host CLI subprocess (<c>adb</c> or <c>xcrun simctl</c>) via <see cref="IProcessCommandRunner"/>.
/// </summary>
public readonly record struct ProcessCommandResult(
    int ExitCode,
    string StandardOutput,
    string StandardError);

/// <summary>
/// Testable subprocess runner abstraction used by <see cref="MobileDiagnosticsHelper"/> so CI permission
/// pre-grant and TCP port-forwarding helpers are 100% deterministic in unit tests without requiring live emulators.
/// </summary>
public interface IProcessCommandRunner
{
    /// <summary>Executes <paramref name="fileName"/> with <paramref name="arguments"/> via <c>ArgumentList</c> (zero shell interpolation).</summary>
    Task<ProcessCommandResult> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        CancellationToken ct = default);
}

/// <summary>
/// CI and live-device helper utilities for forwarding <c>ws://127.0.0.1:5921</c> over Android <c>adb</c>
/// and pre-granting runtime OS permissions on Android Emulators/devices (<c>adb shell pm grant</c>) and
/// iOS Simulators (<c>xcrun simctl privacy</c>) before running <see cref="RaviaRemoteDriver"/> E2E tests.
/// </summary>
public static class MobileDiagnosticsHelper
{
    private const int DefaultDiagnosticsPort = 5921;
    private const int MaxIdentifierLength = 256;

    /// <summary>Default OS subprocess runner invoking <see cref="Process"/> with <see cref="ProcessStartInfo.ArgumentList"/>.</summary>
    public static IProcessCommandRunner DefaultRunner { get; } = new SystemProcessCommandRunner();

    /// <summary>
    /// Forwards <c>tcp:&lt;hostPort&gt;</c> on the host machine to <c>tcp:&lt;devicePort&gt;</c> on an Android
    /// Emulator or USB-connected device via <c>adb forward</c>.
    /// </summary>
    public static async Task ForwardAndroidPortAsync(
        int hostPort = DefaultDiagnosticsPort,
        int devicePort = DefaultDiagnosticsPort,
        string? deviceSerial = null,
        IProcessCommandRunner? runner = null,
        CancellationToken ct = default)
    {
        ValidatePort(hostPort, nameof(hostPort));
        ValidatePort(devicePort, nameof(devicePort));
        var args = new List<string>(5);
        if (!string.IsNullOrEmpty(deviceSerial))
        {
            ValidateSafeIdentifier(deviceSerial, nameof(deviceSerial), allowColon: true);
            args.Add("-s");
            args.Add(deviceSerial);
        }

        args.Add("forward");
        args.Add("tcp:" + hostPort.ToString(CultureInfo.InvariantCulture));
        args.Add("tcp:" + devicePort.ToString(CultureInfo.InvariantCulture));
        await RunCheckedAsync("adb", args, runner, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Removes an existing <c>adb forward</c> rule for <paramref name="hostPort"/>.
    /// </summary>
    public static async Task RemoveAndroidPortForwardAsync(
        int hostPort = DefaultDiagnosticsPort,
        string? deviceSerial = null,
        IProcessCommandRunner? runner = null,
        CancellationToken ct = default)
    {
        ValidatePort(hostPort, nameof(hostPort));
        var args = new List<string>(5);
        if (!string.IsNullOrEmpty(deviceSerial))
        {
            ValidateSafeIdentifier(deviceSerial, nameof(deviceSerial), allowColon: true);
            args.Add("-s");
            args.Add(deviceSerial);
        }

        args.Add("forward");
        args.Add("--remove");
        args.Add("tcp:" + hostPort.ToString(CultureInfo.InvariantCulture));
        await RunCheckedAsync("adb", args, runner, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Pre-grants runtime Android permissions (e.g., <c>android.permission.POST_NOTIFICATIONS</c>,
    /// <c>android.permission.ACCESS_FINE_LOCATION</c>) via <c>adb shell pm grant</c>.
    /// </summary>
    public static async Task GrantAndroidPermissionsAsync(
        string packageName,
        IEnumerable<string> permissions,
        string? deviceSerial = null,
        IProcessCommandRunner? runner = null,
        CancellationToken ct = default)
    {
        ValidateSafeIdentifier(packageName, nameof(packageName));
        ArgumentNullException.ThrowIfNull(permissions);
        if (!string.IsNullOrEmpty(deviceSerial))
        {
            ValidateSafeIdentifier(deviceSerial, nameof(deviceSerial), allowColon: true);
        }

        foreach (string permission in permissions)
        {
            ct.ThrowIfCancellationRequested();
            ValidateSafeIdentifier(permission, nameof(permissions));

            var args = new List<string>(7);
            if (!string.IsNullOrEmpty(deviceSerial))
            {
                args.Add("-s");
                args.Add(deviceSerial);
            }

            args.Add("shell");
            args.Add("pm");
            args.Add("grant");
            args.Add(packageName);
            args.Add(permission);
            await RunCheckedAsync("adb", args, runner, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Pre-grants iOS Simulator privacy services (e.g., <c>photos</c>, <c>location-always</c>,
    /// <c>camera</c>, <c>microphone</c>) via <c>xcrun simctl privacy &lt;udid&gt; grant &lt;service&gt; &lt;bundleId&gt;</c>.
    /// </summary>
    public static async Task GrantIosSimulatorPrivacyAsync(
        string bundleId,
        IEnumerable<string> services,
        string simulatorUdid = "booted",
        IProcessCommandRunner? runner = null,
        CancellationToken ct = default)
    {
        ValidateSafeIdentifier(bundleId, nameof(bundleId));
        ValidateSafeIdentifier(simulatorUdid, nameof(simulatorUdid));
        ArgumentNullException.ThrowIfNull(services);

        foreach (string service in services)
        {
            ct.ThrowIfCancellationRequested();
            ValidateSafeIdentifier(service, nameof(services));

            string[] args = ["simctl", "privacy", simulatorUdid, "grant", service, bundleId];
            await RunCheckedAsync("xcrun", args, runner, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Lists connected Android devices and emulators via <c>adb devices -l</c>, degrading gracefully when
    /// <c>adb</c> is not installed on <c>PATH</c>.
    /// </summary>
    public static async Task<DeviceProbeResult<AndroidDeviceInfo>> ListAndroidDevicesAsync(
        IProcessCommandRunner? runner = null,
        CancellationToken ct = default)
    {
        IProcessCommandRunner effective = runner ?? DefaultRunner;
        ProcessCommandResult result;
        try
        {
            result = await effective.RunAsync("adb", ["devices", "-l"], ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is Win32Exception or FileNotFoundException)
        {
            return new DeviceProbeResult<AndroidDeviceInfo>(false, "adb not found on PATH.", Array.Empty<AndroidDeviceInfo>());
        }

        if (result.ExitCode != 0)
        {
            string msg = string.IsNullOrWhiteSpace(result.StandardError) ? result.StandardOutput.Trim() : result.StandardError.Trim();
            return new DeviceProbeResult<AndroidDeviceInfo>(true, $"adb devices exited with code {result.ExitCode}: {msg}", Array.Empty<AndroidDeviceInfo>());
        }

        var items = new List<AndroidDeviceInfo>();
        string[] lines = result.StandardOutput.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (line.Length == 0 ||
                line.StartsWith("List of devices", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("*", StringComparison.Ordinal))
            {
                continue;
            }

            string[] tokens = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length < 2)
            {
                continue;
            }

            string serial = tokens[0];
            string state = tokens[1];
            string? model = null;
            string? product = null;
            string? transportId = null;
            for (int t = 2; t < tokens.Length; t++)
            {
                if (tokens[t].StartsWith("model:", StringComparison.Ordinal))
                {
                    model = tokens[t].Substring("model:".Length);
                }
                else if (tokens[t].StartsWith("product:", StringComparison.Ordinal))
                {
                    product = tokens[t].Substring("product:".Length);
                }
                else if (tokens[t].StartsWith("transport_id:", StringComparison.Ordinal))
                {
                    transportId = tokens[t].Substring("transport_id:".Length);
                }
            }

            items.Add(new AndroidDeviceInfo(serial, state, model, product, transportId));
        }

        return new DeviceProbeResult<AndroidDeviceInfo>(true, null, items);
    }

    /// <summary>
    /// Lists iOS Simulators via <c>xcrun simctl list devices --json</c> using NativeAOT-safe <see cref="JsonDocument"/>
    /// parsing, degrading gracefully on non-macOS hosts or when Xcode command-line tools are unavailable.
    /// </summary>
    public static async Task<DeviceProbeResult<IosSimulatorInfo>> ListIosSimulatorsAsync(
        IProcessCommandRunner? runner = null,
        bool availableOnly = true,
        CancellationToken ct = default)
    {
        if (runner is null && !OperatingSystem.IsMacOS())
        {
            return new DeviceProbeResult<IosSimulatorInfo>(false, "xcrun simctl is only available on macOS.", Array.Empty<IosSimulatorInfo>());
        }

        IProcessCommandRunner effective = runner ?? DefaultRunner;
        ProcessCommandResult result;
        try
        {
            result = await effective.RunAsync("xcrun", ["simctl", "list", "devices", "--json"], ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is Win32Exception or FileNotFoundException)
        {
            return new DeviceProbeResult<IosSimulatorInfo>(false, "xcrun not found on PATH.", Array.Empty<IosSimulatorInfo>());
        }

        if (result.ExitCode != 0)
        {
            string msg = string.IsNullOrWhiteSpace(result.StandardError) ? result.StandardOutput.Trim() : result.StandardError.Trim();
            return new DeviceProbeResult<IosSimulatorInfo>(true, $"xcrun simctl exited with code {result.ExitCode}: {msg}", Array.Empty<IosSimulatorInfo>());
        }

        var items = new List<IosSimulatorInfo>();
        try
        {
            using JsonDocument doc = JsonDocument.Parse(result.StandardOutput);
            if (doc.RootElement.TryGetProperty("devices", out JsonElement devicesObj) &&
                devicesObj.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty runtimeProp in devicesObj.EnumerateObject())
                {
                    if (runtimeProp.Value.ValueKind != JsonValueKind.Array)
                    {
                        continue;
                    }

                    string runtime = SimplifySimRuntime(runtimeProp.Name);
                    foreach (JsonElement dev in runtimeProp.Value.EnumerateArray())
                    {
                        if (dev.ValueKind != JsonValueKind.Object)
                        {
                            continue;
                        }

                        bool isAvail = !dev.TryGetProperty("isAvailable", out JsonElement availEl) ||
                            availEl.ValueKind != JsonValueKind.False;
                        if (availableOnly && !isAvail)
                        {
                            continue;
                        }

                        string udid = dev.TryGetProperty("udid", out JsonElement uEl) ? uEl.GetString() ?? string.Empty : string.Empty;
                        string name = dev.TryGetProperty("name", out JsonElement nEl) ? nEl.GetString() ?? string.Empty : string.Empty;
                        string state = dev.TryGetProperty("state", out JsonElement sEl) ? sEl.GetString() ?? string.Empty : string.Empty;
                        if (udid.Length > 0)
                        {
                            items.Add(new IosSimulatorInfo(udid, name, state, runtime, isAvail));
                        }
                    }
                }
            }
        }
        catch (JsonException ex)
        {
            return new DeviceProbeResult<IosSimulatorInfo>(true, "Failed to parse xcrun simctl JSON: " + ex.Message, Array.Empty<IosSimulatorInfo>());
        }

        return new DeviceProbeResult<IosSimulatorInfo>(true, null, items);
    }

    private static string SimplifySimRuntime(string runtime)
    {
        const string Prefix = "com.apple.CoreSimulator.SimRuntime.";
        return runtime.StartsWith(Prefix, StringComparison.Ordinal)
            ? runtime.Substring(Prefix.Length)
            : runtime;
    }

    private static async Task RunCheckedAsync(
        string fileName,
        IReadOnlyList<string> args,
        IProcessCommandRunner? runner,
        CancellationToken ct)
    {
        IProcessCommandRunner effective = runner ?? DefaultRunner;
        ProcessCommandResult result = await effective.RunAsync(fileName, args, ct).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            string joined = string.Join(' ', args);
            string detail = string.IsNullOrWhiteSpace(result.StandardError)
                ? result.StandardOutput.Trim()
                : result.StandardError.Trim();
            throw new InvalidOperationException(
                $"Command '{fileName} {joined}' failed with exit code {result.ExitCode}: {detail}");
        }
    }

    private static void ValidatePort(int port, string paramName)
    {
        if (port is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(paramName, port, "TCP port must be in the range 1..65535.");
        }
    }

    /// <summary>
    /// Validates that <paramref name="value"/> is a safe CLI identifier containing only ASCII letters,
    /// digits, <c>_</c>, <c>.</c>, <c>-</c> (and optionally <c>:</c> when <paramref name="allowColon"/> is <c>true</c>),
    /// never starting with <c>'-'</c> (preventing option injection into subprocess <c>ArgumentList</c> calls).
    /// </summary>
    /// <param name="value">Identifier to validate (e.g., UDID, serial, bundle ID, application ID, or TFM).</param>
    /// <param name="paramName">Parameter name reported in thrown <see cref="ArgumentException"/> instances.</param>
    /// <param name="allowColon">When <c>true</c>, permits <c>':'</c> (e.g., TCP <c>adb</c> device serials like <c>127.0.0.1:5555</c>).</param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="value"/> is null, whitespace, exceeds 256 characters, starts with <c>'-'</c>, or contains disallowed characters.</exception>
    public static void ValidateSafeIdentifier(string value, string paramName, bool allowColon = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, paramName);
        if (value.Length > MaxIdentifierLength)
        {
            throw new ArgumentException($"Identifier '{paramName}' exceeds {MaxIdentifierLength} characters.", paramName);
        }

        if (value[0] == '-')
        {
            throw new ArgumentException($"Identifier '{value}' must not start with '-' (CLI option injection guard).", paramName);
        }

        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            bool ok = char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-' || (allowColon && c == ':');
            if (!ok)
            {
                throw new ArgumentException(
                    $"Identifier '{value}' contains disallowed character '{c}'; only [A-Za-z0-9_.-] are permitted.",
                    paramName);
            }
        }
    }

    private sealed class SystemProcessCommandRunner : IProcessCommandRunner
    {
        public async Task<ProcessCommandResult> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            CancellationToken ct = default)
        {
            var psi = new ProcessStartInfo(fileName)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            for (int i = 0; i < arguments.Count; i++)
            {
                psi.ArgumentList.Add(arguments[i]);
            }

            ct.ThrowIfCancellationRequested();
            using Process proc = Process.Start(psi)
                ?? throw new InvalidOperationException($"Failed to start process '{fileName}'.");
            Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
            Task<string> stderrTask = proc.StandardError.ReadToEndAsync(ct);
            try
            {
                await proc.WaitForExitAsync(ct).ConfigureAwait(false);
                string stdout = await stdoutTask.ConfigureAwait(false);
                string stderr = await stderrTask.ConfigureAwait(false);
                return new ProcessCommandResult(proc.ExitCode, stdout, stderr);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                TryTerminateAndReap(proc);
                throw;
            }
        }

        private static void TryTerminateAndReap(Process proc)
        {
            try
            {
                if (!proc.HasExited)
                {
                    proc.Kill(entireProcessTree: true);
                }

                proc.WaitForExit(1000);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
            {
                // Process exited concurrently during teardown.
            }
        }
    }
}
