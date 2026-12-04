using System.Diagnostics;
using System.Globalization;

namespace Ravia.Diagnostics;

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

    internal static void ValidateSafeIdentifier(string value, string paramName, bool allowColon = false)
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

            using Process proc = Process.Start(psi)
                ?? throw new InvalidOperationException($"Failed to start process '{fileName}'.");
            Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
            Task<string> stderrTask = proc.StandardError.ReadToEndAsync(ct);
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
            string stdout = await stdoutTask.ConfigureAwait(false);
            string stderr = await stderrTask.ConfigureAwait(false);
            return new ProcessCommandResult(proc.ExitCode, stdout, stderr);
        }
    }
}
