using System.Diagnostics.CodeAnalysis;
using System.Text;
using Ravia.Diagnostics;

namespace Ravia.Cli.Commands;

/// <summary>Injectable host LAN IP provider for deterministic offline <c>ravia run --lan</c> tests.</summary>
internal interface ILanAddressProvider
{
    string? GetHostLanAddress();
}

/// <summary>Production LAN IP provider delegating to <see cref="RaviaDiagnosticsAgent.DetectLocalLanAddress"/>.</summary>
[ExcludeFromCodeCoverage]
internal sealed class SystemLanAddressProvider : ILanAddressProvider
{
    public static SystemLanAddressProvider Instance { get; } = new();

    public string? GetHostLanAddress() => RaviaDiagnosticsAgent.DetectLocalLanAddress();
}

/// <summary>
/// Thread-safe mutable holder for the active LAN pairing endpoint so <see cref="RunCommand"/> can refresh
/// the QR URI from <see cref="DiagnosticsServerInfo"/> after connecting to a physical device and the
/// interactive <c>[w]</c> hotkey always prints the current address/port.
/// </summary>
internal sealed class LanPairingState
{
    private readonly Lock _lock = new();
    private string? _host;
    private int? _port;
    private readonly string? _authToken;
    private readonly bool _enabled;

    public LanPairingState(bool enabled, string? host, int? port, string? authToken)
    {
        _enabled = enabled;
        _host = host;
        _port = port;
        _authToken = authToken;
    }

    public bool IsEnabled => _enabled;

    public string? AuthToken => _authToken;

    public (string? Host, int? Port) GetEndpoint()
    {
        lock (_lock)
        {
            return (_host, _port);
        }
    }

    public void UpdateFromServerInfo(DiagnosticsServerInfo info)
    {
        if (info is null)
        {
            return;
        }

        lock (_lock)
        {
            if (!string.IsNullOrWhiteSpace(info.LanHost))
            {
                _host = info.LanHost.Trim();
            }

            if (Uri.TryCreate(info.BoundEndpoint, UriKind.Absolute, out Uri? boundUri) && boundUri.Port is >= 1 and <= 65535)
            {
                _port = boundUri.Port;
            }
        }
    }

    public bool TryBuildPairingUri(out string? uri)
    {
        uri = null;
        if (!_enabled || string.IsNullOrWhiteSpace(_authToken))
        {
            return false;
        }

        string? host;
        int? port;
        lock (_lock)
        {
            host = _host;
            port = _port;
        }

        if (string.IsNullOrWhiteSpace(host) || port is null or < 1 or > 65535)
        {
            return false;
        }

        uri = RaviaLanPairingUri.Format(host, port.Value, _authToken);
        return true;
    }
}

/// <summary>
/// LAN QR pairing panel printer, <see cref="RunExecutionPlanReport"/> secret-redaction helper, and
/// overlay-preserving interactive hotkey dispatchers for <c>ravia run --watch</c>.
/// </summary>
internal static class RunLanQrPairing
{
    public const string InteractiveKeysBanner =
        "[ravia run] Keys: [r] hot reload  [R] full rebuild  [t] theme  [i] inspector/pick  [o] overlay  [s] stats  [w] QR  [q] quit";

    private const string RedactedPlaceholder = "<redacted>";

    public static async Task WriteQrPairingPanelAsync(
        TextWriter stdout,
        LanPairingState? state,
        bool useAnsi = true)
    {
        if (state is null || !state.IsEnabled)
        {
            await stdout.WriteLineAsync("[ravia run] LAN QR pairing is not enabled for this session. Restart with --lan (or --qr).").ConfigureAwait(false);
            return;
        }

        if (!state.TryBuildPairingUri(out string? pairingUri))
        {
            await stdout.WriteLineAsync("[ravia run] Waiting for device LAN IP / port from diagnostics agent (or pass --lan-host <device-ip>).").ConfigureAwait(false);
            return;
        }

        if (Encoding.UTF8.GetByteCount(pairingUri!) > QrCodeEncoder.MaxPayloadBytes)
        {
            await stdout.WriteLineAsync(
                $"[ravia run] Warning: Pairing URI exceeds QR Version 6 EC-L capacity ({QrCodeEncoder.MaxPayloadBytes} bytes); displaying URI directly.")
                .ConfigureAwait(false);
            await stdout.WriteLineAsync($"[ravia run] Pairing URI: {pairingUri}").ConfigureAwait(false);
            return;
        }

        QrCodeMatrix qr = QrCodeEncoder.Encode(pairingUri!);
        await stdout.WriteLineAsync("[ravia run] LAN Wi-Fi Pairing QR (Debug-only, 256-bit ephemeral token):").ConfigureAwait(false);
        await stdout.WriteLineAsync(qr.RenderTerminal(useAnsiHighContrast: useAnsi, quietZone: 2)).ConfigureAwait(false);
        await stdout.WriteLineAsync($"[ravia run] Pairing URI: {pairingUri}").ConfigureAwait(false);
    }

    public static IReadOnlyList<RunPlannedCommand> RedactPlannedCommands(IReadOnlyList<RunPlannedCommand> commands)
    {
        var redacted = new List<RunPlannedCommand>(commands.Count);
        for (int i = 0; i < commands.Count; i++)
        {
            RunPlannedCommand cmd = commands[i];
            if (cmd.Environment is null || cmd.Environment.Count == 0)
            {
                redacted.Add(cmd);
                continue;
            }

            Dictionary<string, string>? copy = null;
            foreach (KeyValuePair<string, string> kv in cmd.Environment)
            {
                if (IsSensitiveEnvKey(kv.Key))
                {
                    copy ??= new Dictionary<string, string>(cmd.Environment, StringComparer.Ordinal);
                    copy[kv.Key] = RedactedPlaceholder;
                }
            }

            redacted.Add(copy is null ? cmd : cmd with { Environment = copy });
        }

        return redacted;
    }

    public static bool IsSensitiveEnvKey(string key) =>
        key.EndsWith("RAVIA_DIAGNOSTICS_TOKEN", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Builds the next <see cref="DiagnosticsOverlayOptions"/> when toggling <c>[i]</c> (Inspector/Pick)
    /// while strictly preserving active <c>ShowBoxModel</c>, <c>ShowHud</c>, and <c>ShowPerfPill</c> layers.
    /// </summary>
    public static DiagnosticsOverlayOptions BuildInspectorToggleOptions(
        bool nextPickMode,
        bool overlayEnabled,
        bool showBoxModel,
        bool showHud,
        bool showPerfPill) =>
        new()
        {
            ShowBoxModel = nextPickMode || showBoxModel || overlayEnabled,
            ShowHud = showHud || overlayEnabled,
            ShowPerfPill = showPerfPill,
            PickMode = nextPickMode,
        };
}
