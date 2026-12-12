namespace Ravia.Bridge;

/// <summary>Reachability level reported by <see cref="IConnectivity"/>.</summary>
public enum NetworkAccess : byte
{
    /// <summary>Network state cannot be determined.</summary>
    Unknown = 0,

    /// <summary>No network connectivity is available.</summary>
    None = 1,

    /// <summary>Local network access only (no route to public internet).</summary>
    Local = 2,

    /// <summary>Limited internet access (e.g., captive portal or constrained/expensive path).</summary>
    ConstrainedInternet = 3,

    /// <summary>Local and public internet access.</summary>
    Internet = 4,
}

/// <summary>Bitmask of active OS network transport interfaces.</summary>
[Flags]
public enum ConnectionProfiles : uint
{
    /// <summary>No active interfaces.</summary>
    None = 0,

    /// <summary>Active interface of an unclassified type.</summary>
    Unknown = 1u << 0,

    /// <summary>Wi-Fi wireless LAN.</summary>
    WiFi = 1u << 1,

    /// <summary>Cellular mobile data connection.</summary>
    Cellular = 1u << 2,

    /// <summary>Wired Ethernet connection.</summary>
    Ethernet = 1u << 3,

    /// <summary>Bluetooth personal area network.</summary>
    Bluetooth = 1u << 4,
}

/// <summary>
/// Allocation-free snapshot of current network reachability and active transport interfaces.
/// </summary>
/// <param name="Access">Current reachability classification.</param>
/// <param name="Profiles">Active transport profile flags.</param>
public readonly record struct ConnectivityState(
    NetworkAccess Access,
    ConnectionProfiles Profiles)
{
    /// <summary>Offline state with no active interfaces.</summary>
    public static ConnectivityState Offline { get; } = new(NetworkAccess.None, ConnectionProfiles.None);

    /// <summary>True when at least local or internet connectivity is available.</summary>
    public bool IsConnected => Access is NetworkAccess.Internet or NetworkAccess.ConstrainedInternet or NetworkAccess.Local;

    /// <summary>True when internet connectivity (unconstrained or constrained) is available.</summary>
    public bool HasInternet => Access is NetworkAccess.Internet or NetworkAccess.ConstrainedInternet;
}

/// <summary>
/// Event-driven OS network connectivity observer. Observers attach strictly on demand to maintain 0% idle CPU
/// when unused, and <see cref="CurrentState"/> is allocation-free (0 B GC) in steady state.
/// </summary>
public interface IConnectivity
{
    /// <summary>True when this host supports reading OS network connectivity.</summary>
    bool IsSupported { get; }

    /// <summary>Current network connectivity snapshot (0 B GC in steady state).</summary>
    ConnectivityState CurrentState { get; }

    /// <summary>Raised whenever OS network access or transport profiles change.</summary>
    event Action<ConnectivityState>? ConnectivityChanged;
}
