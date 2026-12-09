using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace Ravia.Diagnostics;

/// <summary>Physical USB/paired iOS device discovered via <c>xcrun devicectl</c> or <c>idevice_id</c>.</summary>
/// <param name="Udid">Unique device identifier (UDID / CoreDevice identifier).</param>
/// <param name="Name">Human-readable device display name.</param>
/// <param name="Model">Optional hardware marketing model name (e.g., <c>"iPhone 16 Pro"</c>).</param>
/// <param name="ConnectionType">Transport hint (<c>"usb"</c>, <c>"wired"</c>, <c>"localNetwork"</c>, etc.).</param>
public sealed record PhysicalIosDeviceInfo(
    string Udid,
    string Name,
    string? Model,
    string ConnectionType);

/// <summary>
/// Active <c>iproxy</c> (<c>libusbmuxd</c> 2.x) USB TCP tunnel forwarding a local loopback port to a physical
/// iOS device's <c>Ravia.Diagnostics</c> WebSocket port. Dispose to terminate the tunnel cleanly.
/// </summary>
public sealed class IosUsbTunnelHandle : IAsyncDisposable
{
    private readonly CancellationTokenSource _cts;
    private readonly Process? _process;
    private readonly Task<ProcessCommandResult>? _runnerTask;
    private int _disposed;

    internal IosUsbTunnelHandle(
        int localPort,
        int devicePort,
        string? deviceUdid,
        CancellationTokenSource cts,
        Process? process,
        Task<ProcessCommandResult>? runnerTask)
    {
        LocalPort = localPort;
        DevicePort = devicePort;
        DeviceUdid = deviceUdid;
        Endpoint = new Uri($"ws://127.0.0.1:{localPort.ToString(CultureInfo.InvariantCulture)}/");
        _cts = cts;
        _process = process;
        _runnerTask = runnerTask;
    }

    /// <summary>Local loopback TCP port bound on the host machine.</summary>
    public int LocalPort { get; }

    /// <summary>Target TCP port listening on the physical iOS device (default <c>5921</c>).</summary>
    public int DevicePort { get; }

    /// <summary>Optional target iOS device UDID passed via <c>-u</c>, or <c>null</c> for first USB device.</summary>
    public string? DeviceUdid { get; }

    /// <summary>Loopback WebSocket endpoint targeting this tunnel (<c>ws://127.0.0.1:&lt;LocalPort&gt;/</c>).</summary>
    public Uri Endpoint { get; }

    /// <summary><c>true</c> when the underlying <c>iproxy</c> tunnel process or runner has exited.</summary>
    public bool HasExited =>
        (_process is not null && SafeHasExited(_process)) ||
        (_runnerTask is not null && _runnerTask.IsCompleted);

    /// <summary>
    /// Waits for the underlying <c>iproxy</c> tunnel process or runner to exit and returns its exit code.
    /// </summary>
    public async Task<int> WaitForExitAsync(CancellationToken ct = default)
    {
        if (_process is not null)
        {
            await _process.WaitForExitAsync(ct).ConfigureAwait(false);
            return _process.ExitCode;
        }

        if (_runnerTask is not null)
        {
            ProcessCommandResult result = await _runnerTask.WaitAsync(ct).ConfigureAwait(false);
            return result.ExitCode;
        }

        return 0;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            _cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already disposed.
        }

        if (_process is not null)
        {
            TryKillProcessTree(_process);
            _process.Dispose();
        }

        if (_runnerTask is not null)
        {
            try
            {
                await _runnerTask.WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
            }
            catch
            {
                // Ignore cancellation or runner errors on teardown.
            }
        }

        _cts.Dispose();
    }

    private static bool SafeHasExited(Process proc)
    {
        try
        {
            return proc.HasExited;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }

    private static void TryKillProcessTree(Process proc)
    {
        try
        {
            if (!proc.HasExited)
            {
                proc.Kill(entireProcessTree: true);
            }

            _ = proc.WaitForExit(1000);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            // Process exited concurrently during teardown.
        }
    }
}

/// <summary>
/// Discovery and USB port-tunneling helpers for physical iOS devices over <c>xcrun devicectl</c>,
/// <c>idevice_id</c>, and <c>iproxy</c> (<c>libusbmuxd</c> 2.x) with strict identifier validation and bounded timeouts.
/// </summary>
public static class IosTunnelHelper
{
    /// <summary>Default timeout applied to <c>xcrun devicectl</c> / <c>idevice_id</c> discovery probes (<c>3.5 s</c>).</summary>
    public static readonly TimeSpan DefaultProbeTimeout = TimeSpan.FromMilliseconds(3500);

    private const int DefaultDiagnosticsPort = 5921;

    /// <summary>
    /// Lists connected physical iOS devices using <c>xcrun devicectl list devices --quiet --json-output -</c>
    /// under a hard timeout (default <c>3.5 s</c>, parsing both Xcode 16+ <c>properties.*</c> and legacy
    /// <c>*Properties</c> JSON shapes), falling back immediately to <c>idevice_id -l</c> when <c>devicectl</c>
    /// is unavailable, fails, or times out.
    /// </summary>
    public static async Task<DeviceProbeResult<PhysicalIosDeviceInfo>> ListPhysicalIosDevicesAsync(
        IProcessCommandRunner? runner = null,
        TimeSpan? timeout = null,
        CancellationToken ct = default)
    {
        TimeSpan effectiveTimeout = timeout is { } t && t > TimeSpan.Zero ? t : DefaultProbeTimeout;
        IProcessCommandRunner effective = runner ?? MobileDiagnosticsHelper.DefaultRunner;
        string? devicectlWarning = null;
        bool anyToolAvailable = false;

        if (runner is not null || OperatingSystem.IsMacOS())
        {
            (bool ran, bool ok, string? warning, List<PhysicalIosDeviceInfo> parsed) =
                await TryProbeDevicectlAsync(effective, effectiveTimeout, ct).ConfigureAwait(false);
            anyToolAvailable |= ran;
            if (ok)
            {
                return new DeviceProbeResult<PhysicalIosDeviceInfo>(true, null, parsed);
            }

            devicectlWarning = warning;
        }

        // Fast fallback: libimobiledevice `idevice_id -l` (USB-attached iOS devices).
        (bool ideviceRan, bool ideviceOk, string? ideviceWarning, List<PhysicalIosDeviceInfo> idevices) =
            await TryProbeIdeviceIdAsync(effective, effectiveTimeout, ct).ConfigureAwait(false);
        anyToolAvailable |= ideviceRan;
        if (ideviceOk)
        {
            return new DeviceProbeResult<PhysicalIosDeviceInfo>(true, null, idevices);
        }

        string? combinedWarning = devicectlWarning ?? ideviceWarning ?? "No physical iOS discovery tool (xcrun devicectl or idevice_id) available.";
        return new DeviceProbeResult<PhysicalIosDeviceInfo>(anyToolAvailable, combinedWarning, Array.Empty<PhysicalIosDeviceInfo>());
    }

    /// <summary>
    /// Starts an <c>iproxy</c> (<c>libusbmuxd</c> 2.x) USB TCP tunnel mapping host <c>127.0.0.1:&lt;localPort&gt;</c>
    /// to <c>&lt;devicePort&gt;</c> on a physical iOS device. Zero shell interpolation; strict identifier validation.
    /// </summary>
    public static async Task<IosUsbTunnelHandle> StartIosUsbTunnelAsync(
        int localPort = DefaultDiagnosticsPort,
        int devicePort = DefaultDiagnosticsPort,
        string? deviceUdid = null,
        IProcessCommandRunner? runner = null,
        CancellationToken ct = default)
    {
        if (localPort is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(localPort), localPort, "TCP port must be in the range 1..65535.");
        }

        if (devicePort is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(devicePort), devicePort, "TCP port must be in the range 1..65535.");
        }

        string[] args = BuildIproxyArgs(localPort, devicePort, deviceUdid);

        if (runner is not null)
        {
            var cts = new CancellationTokenSource();
            Task<ProcessCommandResult> runnerTask = runner.RunAsync("iproxy", args, cts.Token);
            if (runnerTask.IsCompleted)
            {
                try
                {
                    ProcessCommandResult res = await runnerTask.ConfigureAwait(false);
                    string detail = string.IsNullOrWhiteSpace(res.StandardError) ? res.StandardOutput.Trim() : res.StandardError.Trim();
                    throw new InvalidOperationException($"iproxy exited immediately with code {res.ExitCode}: {detail}");
                }
                finally
                {
                    cts.Dispose();
                }
            }

            return new IosUsbTunnelHandle(localPort, devicePort, deviceUdid, cts, null, runnerTask);
        }

        ct.ThrowIfCancellationRequested();
        var psi = new ProcessStartInfo("iproxy")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        for (int i = 0; i < args.Length; i++)
        {
            psi.ArgumentList.Add(args[i]);
        }

        Process proc;
        var startupOutputLock = new Lock();
        var startupOutput = new System.Text.StringBuilder(256);
        const int MaxStartupOutputChars = 4096;

        try
        {
            proc = new Process { StartInfo = psi };
            void AppendBounded(string? line)
            {
                if (string.IsNullOrEmpty(line))
                {
                    return;
                }

                lock (startupOutputLock)
                {
                    if (startupOutput.Length < MaxStartupOutputChars)
                    {
                        int remain = MaxStartupOutputChars - startupOutput.Length;
                        if (startupOutput.Length > 0 && remain > 1)
                        {
                            startupOutput.Append('\n');
                            remain--;
                        }

                        startupOutput.Append(line.Length <= remain ? line : line[..remain]);
                    }
                }
            }

            proc.OutputDataReceived += (_, e) => AppendBounded(e.Data);
            proc.ErrorDataReceived += (_, e) => AppendBounded(e.Data);
            if (!proc.Start())
            {
                proc.Dispose();
                throw new InvalidOperationException("Failed to start 'iproxy'. Install via 'brew install libimobiledevice'.");
            }

            // Continuously drain stdout/stderr so OS pipe buffers never fill and deadlock active USB tunnels.
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();
        }
        catch (Exception ex) when (ex is Win32Exception or FileNotFoundException)
        {
            throw new InvalidOperationException(
                "Could not locate 'iproxy' on PATH. Install libimobiledevice (e.g., 'brew install libimobiledevice') to tunnel physical iOS USB devices.",
                ex);
        }

        // Wait briefly to catch immediate bind/usage failures without delaying healthy tunnels.
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(120), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
            proc.Dispose();
            throw;
        }

        if (proc.HasExited)
        {
            int code = proc.ExitCode;
            try { proc.WaitForExit(200); } catch { }
            proc.Dispose();
            string detail;
            lock (startupOutputLock)
            {
                detail = startupOutput.ToString().Trim();
            }

            throw new InvalidOperationException($"iproxy exited immediately with code {code}: {detail}");
        }

        return new IosUsbTunnelHandle(localPort, devicePort, deviceUdid, new CancellationTokenSource(), proc, null);
    }

    internal static string[] BuildIproxyArgs(int localPort, int devicePort, string? deviceUdid)
    {
        string mapping = string.Create(CultureInfo.InvariantCulture, $"{localPort}:{devicePort}");
        if (!string.IsNullOrEmpty(deviceUdid))
        {
            MobileDiagnosticsHelper.ValidateSafeIdentifier(deviceUdid, nameof(deviceUdid));
            return [mapping, "-u", deviceUdid];
        }

        return [mapping];
    }

    private static async Task<(bool Ran, bool Ok, string? Warning, List<PhysicalIosDeviceInfo> Items)> TryProbeDevicectlAsync(
        IProcessCommandRunner runner,
        TimeSpan timeout,
        CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);

        ProcessCommandResult result;
        try
        {
            result = await runner.RunAsync(
                "xcrun",
                ["devicectl", "list", "devices", "--quiet", "--json-output", "-"],
                timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (true, false, $"xcrun devicectl timed out after {timeout.TotalSeconds:F1}s.", new List<PhysicalIosDeviceInfo>());
        }
        catch (Exception ex) when (ex is Win32Exception or FileNotFoundException)
        {
            return (false, false, "xcrun not found on PATH.", new List<PhysicalIosDeviceInfo>());
        }

        if (result.ExitCode != 0)
        {
            string msg = string.IsNullOrWhiteSpace(result.StandardError) ? result.StandardOutput.Trim() : result.StandardError.Trim();
            return (true, false, $"xcrun devicectl exited with code {result.ExitCode}: {msg}", new List<PhysicalIosDeviceInfo>());
        }

        var items = new List<PhysicalIosDeviceInfo>();
        try
        {
            using JsonDocument doc = JsonDocument.Parse(result.StandardOutput);
            if (doc.RootElement.TryGetProperty("result", out JsonElement resObj) &&
                resObj.ValueKind == JsonValueKind.Object &&
                resObj.TryGetProperty("devices", out JsonElement devicesArr) &&
                devicesArr.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement dev in devicesArr.EnumerateArray())
                {
                    if (dev.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    if (TryParseDevicectlEntry(dev, out PhysicalIosDeviceInfo? parsed) && parsed is not null)
                    {
                        items.Add(parsed);
                    }
                }
            }
        }
        catch (JsonException ex)
        {
            return (true, false, "Failed to parse xcrun devicectl JSON: " + ex.Message, new List<PhysicalIosDeviceInfo>());
        }

        return (true, true, null, items);
    }

    private static bool TryParseDevicectlEntry(JsonElement dev, out PhysicalIosDeviceInfo? info)
    {
        info = null;
        string? udid = null;
        string? name = null;
        string? model = null;
        string? transport = null;

        // Xcode 16+ unified `properties` object.
        if (dev.TryGetProperty("properties", out JsonElement props) && props.ValueKind == JsonValueKind.Object)
        {
            udid = TryGetString(props, "udid") ?? TryGetString(props, "identifier");
            name = TryGetString(props, "name");
            model = TryGetString(props, "marketingName") ?? TryGetString(props, "productType");
            transport = TryGetString(props, "transportType");
            string? platform = TryGetString(props, "platform");
            if (!string.IsNullOrEmpty(platform) &&
                !platform.Contains("iOS", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        // Legacy Xcode 15 `hardwareProperties` / `deviceProperties` / `connectionProperties`.
        if (dev.TryGetProperty("hardwareProperties", out JsonElement hw) && hw.ValueKind == JsonValueKind.Object)
        {
            string? platform = TryGetString(hw, "platform");
            if (!string.IsNullOrEmpty(platform) &&
                !platform.Contains("iOS", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            udid ??= TryGetString(hw, "udid");
            model ??= TryGetString(hw, "marketingName") ?? TryGetString(hw, "productType");
        }

        if (dev.TryGetProperty("deviceProperties", out JsonElement dp) && dp.ValueKind == JsonValueKind.Object)
        {
            name ??= TryGetString(dp, "name");
        }

        if (dev.TryGetProperty("connectionProperties", out JsonElement cp) && cp.ValueKind == JsonValueKind.Object)
        {
            transport ??= TryGetString(cp, "transportType");
        }

        udid ??= TryGetString(dev, "identifier");
        if (string.IsNullOrWhiteSpace(udid))
        {
            return false;
        }

        info = new PhysicalIosDeviceInfo(
            udid,
            string.IsNullOrWhiteSpace(name) ? udid : name,
            model,
            string.IsNullOrWhiteSpace(transport) ? "usb" : transport);
        return true;
    }

    private static async Task<(bool Ran, bool Ok, string? Warning, List<PhysicalIosDeviceInfo> Items)> TryProbeIdeviceIdAsync(
        IProcessCommandRunner runner,
        TimeSpan timeout,
        CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);

        ProcessCommandResult result;
        try
        {
            result = await runner.RunAsync("idevice_id", ["-l"], timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (true, false, $"idevice_id timed out after {timeout.TotalSeconds:F1}s.", new List<PhysicalIosDeviceInfo>());
        }
        catch (Exception ex) when (ex is Win32Exception or FileNotFoundException)
        {
            return (false, false, "idevice_id not found on PATH.", new List<PhysicalIosDeviceInfo>());
        }

        if (result.ExitCode != 0)
        {
            string msg = string.IsNullOrWhiteSpace(result.StandardError) ? result.StandardOutput.Trim() : result.StandardError.Trim();
            return (true, false, $"idevice_id exited with code {result.ExitCode}: {msg}", new List<PhysicalIosDeviceInfo>());
        }

        var items = new List<PhysicalIosDeviceInfo>();
        string[] lines = result.StandardOutput.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string udid = lines[i].Trim();
            if (udid.Length > 0)
            {
                items.Add(new PhysicalIosDeviceInfo(udid, udid, null, "usb"));
            }
        }

        return (true, true, null, items);
    }

    private static string? TryGetString(JsonElement obj, string propName) =>
        obj.TryGetProperty(propName, out JsonElement el) && el.ValueKind == JsonValueKind.String
            ? el.GetString()
            : null;
}
