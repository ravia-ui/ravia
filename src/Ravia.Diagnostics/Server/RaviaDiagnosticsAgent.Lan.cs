using System.ComponentModel;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using Ravia.Host;

namespace Ravia.Diagnostics;

/// <summary>
/// Formats and parses authenticated LAN pairing URIs (<c>ravia-dev://&lt;host&gt;:&lt;port&gt;/?token=&lt;token&gt;&amp;v=1</c>)
/// with full IPv4 and bracketed IPv6 support.
/// </summary>
public static class RaviaLanPairingUri
{
    /// <summary>Custom URI scheme used for LAN QR pairing codes.</summary>
    public const string Scheme = "ravia-dev";

    /// <summary>Current pairing URI schema version.</summary>
    public const int CurrentVersion = 1;

    /// <summary>Formats a pairing URI for <paramref name="host"/>, <paramref name="port"/>, and <paramref name="token"/>.</summary>
    public static string Format(string host, int port, string token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        if (port is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), port, "Port must be between 1 and 65535.");
        }

        if (!RaviaDiagnosticsAgent.IsValidLanToken(token))
        {
            throw new ArgumentException(
                $"LAN pairing token must be at least {RaviaDiagnosticsAgent.MinimumLanTokenLength} URL-safe characters (>= 128 bits).",
                nameof(token));
        }

        string formattedHost = FormatHostForUri(host.Trim());
        string escapedToken = Uri.EscapeDataString(token);
        return $"{Scheme}://{formattedHost}:{port.ToString(CultureInfo.InvariantCulture)}/?token={escapedToken}&v={CurrentVersion.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>Parses and validates a <c>ravia-dev://</c> pairing URI.</summary>
    public static bool TryParse(
        string? uriText,
        out string host,
        out int port,
        out string token,
        out int version,
        out string? error)
    {
        host = string.Empty;
        port = 0;
        token = string.Empty;
        version = 0;
        error = null;

        if (string.IsNullOrWhiteSpace(uriText))
        {
            error = "Pairing URI cannot be empty.";
            return false;
        }

        if (!Uri.TryCreate(uriText.Trim(), UriKind.Absolute, out Uri? uri))
        {
            error = "Pairing URI is not a valid absolute URI.";
            return false;
        }

        if (!string.Equals(uri.Scheme, Scheme, StringComparison.OrdinalIgnoreCase))
        {
            error = $"Expected '{Scheme}://' URI scheme, got '{uri.Scheme}'.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(uri.Host) || uri.Port is < 1 or > 65535)
        {
            error = "Pairing URI must specify a valid host and explicit port (1..65535).";
            return false;
        }

        string? parsedToken = null;
        int parsedVersion = CurrentVersion;
        string query = uri.Query.TrimStart('?');
        if (!string.IsNullOrEmpty(query))
        {
            string[] pairs = query.Split('&', StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < pairs.Length; i++)
            {
                int eq = pairs[i].IndexOf('=');
                if (eq <= 0)
                {
                    continue;
                }

                string key = pairs[i][..eq];
                string val = Uri.UnescapeDataString(pairs[i][(eq + 1)..]);
                if (string.Equals(key, "token", StringComparison.Ordinal))
                {
                    parsedToken = val;
                }
                else if (string.Equals(key, "v", StringComparison.Ordinal) &&
                         int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
                {
                    parsedVersion = v;
                }
            }
        }

        if (!RaviaDiagnosticsAgent.IsValidLanToken(parsedToken))
        {
            error = $"Pairing URI token is missing or weaker than {RaviaDiagnosticsAgent.MinimumLanTokenLength} URL-safe characters.";
            return false;
        }

        host = UnbracketHost(uri.Host);
        port = uri.Port;
        token = parsedToken!;
        version = parsedVersion;
        return true;
    }

    /// <summary>Formats a host literal for URI authority placement, bracketing raw IPv6 addresses.</summary>
    public static string FormatHostForUri(string host)
    {
        string trimmed = host.Trim();
        if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
        {
            return trimmed;
        }

        if (IPAddress.TryParse(trimmed, out IPAddress? ip) && ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return "[" + trimmed + "]";
        }

        return trimmed;
    }

    private static string UnbracketHost(string host) =>
        host.Length >= 2 && host[0] == '[' && host[^1] == ']' ? host[1..^1] : host;
}

public sealed partial class RaviaDiagnosticsAgent
{
    /// <summary>Minimum URL-safe token length (<c>22</c> base64url chars = &gt;= 128 bits) required for LAN binding.</summary>
    public const int MinimumLanTokenLength = 22;

    /// <summary>Filename staged via Android <c>adb shell run-as</c> stdin and deleted immediately after one-shot read.</summary>
    public const string StagedLanConfigFileName = ".ravia-diagnostics-lan";

    private static int s_lanCapabilityEnabled;
    private static string[]? s_lanConfigProbePathsOverride;

    private readonly bool _lanEnabled;
    private readonly string? _lanHost;
    private readonly int _boundPort;

    /// <summary>
    /// <c>true</c> when consumer-app Debug bootstrap invoked <see cref="EnableLanCapability"/> and
    /// <see cref="RaviaDiagnosticsRegistry.IsSupported"/> is enabled. Always <c>false</c> in Release builds.
    /// </summary>
    public static bool IsLanCapabilityEnabled =>
        RaviaDiagnosticsRegistry.IsSupported && Volatile.Read(ref s_lanCapabilityEnabled) != 0;

    /// <summary><c>true</c> when this agent is actively bound to a non-loopback LAN interface.</summary>
    public bool IsLanEnabled => _lanEnabled;

    /// <summary>Detected non-secret LAN host IP when <see cref="IsLanEnabled"/> is <c>true</c>; otherwise <c>null</c>.</summary>
    public string? LanHost => _lanHost;

    /// <summary>Actual TCP port bound by this agent.</summary>
    public int BoundPort => _boundPort;

    /// <summary>
    /// Consumer-compiled <c>#if DEBUG</c> bootstrap hook (called by <c>buildTransitive/RaviaDiagnosticsBootstrap.cs</c>)
    /// unlocking opt-in authenticated LAN binding even when <c>Ravia.Diagnostics.nupkg</c> itself was packed in Release.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void EnableLanCapability()
    {
        if (RaviaDiagnosticsRegistry.IsSupported)
        {
            Volatile.Write(ref s_lanCapabilityEnabled, 1);
        }
    }

    internal static void SetLanCapabilityForTests(bool enabled) =>
        Volatile.Write(ref s_lanCapabilityEnabled, enabled ? 1 : 0);

    internal static void SetLanConfigProbePathsForTests(string[]? paths) =>
        s_lanConfigProbePathsOverride = paths;

    /// <summary>Generates a cryptographically random 256-bit base64url token (43 URL-safe characters).</summary>
    public static string GenerateSecureLanToken()
    {
        Span<byte> bytes = stackalloc byte[32];
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToBase64String(bytes)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
    }

    /// <summary>Returns <c>true</c> when <paramref name="token"/> has at least 128 bits of URL-safe entropy.</summary>
    public static bool IsValidLanToken(string? token)
    {
        if (string.IsNullOrEmpty(token) || token.Length < MinimumLanTokenLength)
        {
            return false;
        }

        for (int i = 0; i < token.Length; i++)
        {
            char c = token[i];
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Starts and attaches an authenticated LAN-capable <see cref="RaviaDiagnosticsAgent"/> onto
    /// <paramref name="controller"/>. Refuses non-loopback binding unless <see cref="IsLanCapabilityEnabled"/>
    /// is <c>true</c> (or <paramref name="allowLan"/> is explicitly passed by an in-process test).
    /// </summary>
    public static RaviaDiagnosticsAgent AttachLan(
        FrameLoopController controller,
        IDiagnosticsHostDispatcher dispatcher,
        RaviaDiagnosticsHostOptions options = default,
        bool allowLan = false)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(dispatcher);

        if (!RaviaDiagnosticsRegistry.IsSupported || (!IsLanCapabilityEnabled && !allowLan))
        {
            throw new InvalidOperationException(
                "LAN diagnostics binding is disabled outside Debug builds (EnableLanCapability() was not called).");
        }

        string title = string.IsNullOrWhiteSpace(options.ApplicationTitle) ? "RaviaApp" : options.ApplicationTitle;
        (TcpListener listener, Uri endpoint, string? token, bool lanEnabled, string? lanHost, int actualPort, bool fellBack) =
            ResolveBindOptionsAndListener(options, forceLan: true, allowLanOverride: allowLan);

        if (fellBack)
        {
            Console.Error.WriteLine($"[Ravia.Diagnostics] Default port {DefaultPort} is already in use; bound LAN diagnostics agent to {endpoint}");
        }

        var agent = new RaviaDiagnosticsAgent(controller, dispatcher, listener, endpoint, title, token, lanEnabled, lanHost, actualPort, options.RendererStartup);
        controller.AttachDiagnosticsSession(agent);
        return agent;
    }

    /// <summary>
    /// Detects the primary non-loopback IPv4 LAN address on this device for <see cref="DiagnosticsServerInfo.LanHost"/>
    /// and Dev Menu display. Never throws.
    /// </summary>
    public static string? DetectLocalLanAddress()
    {
        try
        {
            string? privateFallback = null;
            string? otherFallback = null;
            foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up ||
                    ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                IPInterfaceProperties props = ni.GetIPProperties();
                foreach (UnicastIPAddressInformation ua in props.UnicastAddresses)
                {
                    IPAddress addr = ua.Address;
                    if (addr.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(addr))
                    {
                        continue;
                    }

                    byte[] b = addr.GetAddressBytes();
                    if (b[0] == 169 && b[1] == 254)
                    {
                        continue; // Skip link-local APIPA.
                    }

                    if (b[0] == 192 && b[1] == 168)
                    {
                        return addr.ToString();
                    }

                    if (b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31))
                    {
                        privateFallback ??= addr.ToString();
                    }
                    else
                    {
                        otherFallback ??= addr.ToString();
                    }
                }
            }

            return privateFallback ?? otherFallback;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Probes standard Android/app-private directories (<c>HOME</c>, <see cref="Environment.SpecialFolder.Personal"/>,
    /// <see cref="Environment.SpecialFolder.LocalApplicationData"/>) for a one-shot <c>.ravia-diagnostics-lan</c>
    /// file, parses <c>port=</c> and <c>token=</c>, and deletes the file immediately in <c>finally</c>.
    /// </summary>
    internal static bool TryConsumeStagedLanConfig(out int? port, out string? token)
    {
        port = null;
        token = null;

        IEnumerable<string> candidates = s_lanConfigProbePathsOverride ?? EnumerateDefaultLanConfigCandidates();
        foreach (string path in candidates)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                continue;
            }

            string content;
            try
            {
                content = File.ReadAllText(path);
            }
            catch
            {
                continue;
            }
            finally
            {
                try
                {
                    File.Delete(path);
                }
                catch
                {
                    // Best-effort one-shot cleanup.
                }
            }

            string[] lines = content.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                int eq = line.IndexOf('=');
                if (eq <= 0)
                {
                    continue;
                }

                string key = line[..eq].Trim();
                string val = line[(eq + 1)..].Trim();
                if (string.Equals(key, "port", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedPort) &&
                    parsedPort is >= 0 and <= 65535)
                {
                    port = parsedPort;
                }
                else if (string.Equals(key, "token", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(val))
                {
                    token = val;
                }
            }

            return true;
        }

        return false;
    }

    private static IEnumerable<string> EnumerateDefaultLanConfigCandidates()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        string? home = Environment.GetEnvironmentVariable("HOME");
        if (!string.IsNullOrWhiteSpace(home))
        {
            string p1 = Path.Combine(home, StagedLanConfigFileName);
            if (seen.Add(p1)) yield return p1;

            string p2 = Path.Combine(home, "files", StagedLanConfigFileName);
            if (seen.Add(p2)) yield return p2;
        }

        string personal = Environment.GetFolderPath(Environment.SpecialFolder.Personal);
        if (!string.IsNullOrWhiteSpace(personal))
        {
            string p3 = Path.Combine(personal, StagedLanConfigFileName);
            if (seen.Add(p3)) yield return p3;
        }

        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            string p4 = Path.Combine(localAppData, StagedLanConfigFileName);
            if (seen.Add(p4)) yield return p4;
        }
    }

    private static (TcpListener Listener, Uri Endpoint, string? AuthToken, bool LanEnabled, string? LanHost, int ActualPort, bool FellBack)
        ResolveBindOptionsAndListener(
            RaviaDiagnosticsHostOptions options,
            bool forceLan = false,
            bool allowLanOverride = false)
    {
        bool consumedStaged = TryConsumeStagedLanConfig(out int? stagedPort, out string? stagedToken);
        string? lanEnv = Environment.GetEnvironmentVariable("RAVIA_DIAGNOSTICS_LAN");
        bool envRequestsLan = string.Equals(lanEnv, "1", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(lanEnv, "true", StringComparison.OrdinalIgnoreCase);

        bool lanRequested = forceLan || envRequestsLan || consumedStaged;
        bool lanAllowed = RaviaDiagnosticsRegistry.IsSupported && (IsLanCapabilityEnabled || allowLanOverride);
        bool useLan = lanRequested && lanAllowed;

        int? effectiveOptionPort = options.Port ?? stagedPort;
        ResolveRequestedPort(effectiveOptionPort, out int requestedPort, out bool explicitPort);

        string? token = options.AuthToken ?? stagedToken ?? Environment.GetEnvironmentVariable("RAVIA_DIAGNOSTICS_TOKEN");

        if (useLan)
        {
            if (string.IsNullOrEmpty(token))
            {
                token = GenerateSecureLanToken();
            }
            else if (!IsValidLanToken(token))
            {
                throw new ArgumentException(
                    $"LAN diagnostics requires an auth token of at least {MinimumLanTokenLength} URL-safe characters (>= 128 bits).",
                    nameof(options));
            }

            TcpListener lanListener = BindListener(IPAddress.Any, requestedPort, explicitPort, out int lanPort, out bool lanFellBack);
            string lanHost = DetectLocalLanAddress() ?? "127.0.0.1";
            string authorityHost = RaviaLanPairingUri.FormatHostForUri(lanHost);
            var lanEndpoint = new Uri($"ws://{authorityHost}:{lanPort.ToString(CultureInfo.InvariantCulture)}/");
            return (lanListener, lanEndpoint, token, true, lanHost, lanPort, lanFellBack);
        }

        TcpListener loopbackListener = BindListener(IPAddress.Loopback, requestedPort, explicitPort, out int actualPort, out bool fellBack);
        var loopbackEndpoint = new Uri($"ws://127.0.0.1:{actualPort.ToString(CultureInfo.InvariantCulture)}/");
        return (loopbackListener, loopbackEndpoint, token, false, null, actualPort, fellBack);
    }

    private static TcpListener BindListener(
        IPAddress address,
        int requestedPort,
        bool isExplicit,
        out int actualPort,
        out bool fellBackToEphemeral)
    {
        fellBackToEphemeral = false;
        var primary = new TcpListener(address, requestedPort);
        try
        {
            primary.Start();
            actualPort = ((IPEndPoint)primary.LocalEndpoint).Port;
            return primary;
        }
        catch (SocketException) when (!isExplicit && requestedPort != 0)
        {
            primary.Stop();
            if (requestedPort == DefaultPort)
            {
                for (int candidatePort = DefaultPort + 1; candidatePort <= DefaultPort + 4; candidatePort++)
                {
                    var candidate = new TcpListener(address, candidatePort);
                    try
                    {
                        candidate.Start();
                        actualPort = ((IPEndPoint)candidate.LocalEndpoint).Port;
                        fellBackToEphemeral = true;
                        return candidate;
                    }
                    catch (SocketException)
                    {
                        candidate.Stop();
                    }
                }
            }

            var fallback = new TcpListener(address, 0);
            fallback.Start();
            actualPort = ((IPEndPoint)fallback.LocalEndpoint).Port;
            fellBackToEphemeral = true;
            return fallback;
        }
    }
}
