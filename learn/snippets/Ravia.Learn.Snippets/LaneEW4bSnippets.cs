using Ravia.Diagnostics;
using Ravia.Host;

namespace Ravia.Learn.Snippets;

/// <summary>
/// Compile-checked snippets illustrating Lane E4b (<c>M11f</c>) APIs:
/// <c>ravia add</c> platform-conditional wiring, LAN pairing URIs, and
/// <see cref="RaviaDiagnosticsAgent.AttachLan"/>.
/// </summary>
public static class LaneEW4bSnippets
{
    #region RaviaAddCameraWiring
    /// <summary>
    /// Example <c>App.Configure</c> output emitted by <c>ravia add camera</c> across Android, iOS, macOS, and Desktop.
    /// </summary>
    public static void ConfigureWithAddedFeatures(RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder
            .UseWindowTitle("Field Scanner")
            .UseInitialSize(1024f, 680f);
    }
    #endregion

    #region LanPairingUriExample
    /// <summary>
    /// Formats and validates a <c>ravia-dev://</c> authenticated LAN pairing URI (supporting IPv4 and bracketed IPv6).
    /// </summary>
    public static string CreatePairingUri(string deviceLanIp, int port)
    {
        string ephemeralToken = RaviaDiagnosticsAgent.GenerateSecureLanToken();
        string pairingUri = RaviaLanPairingUri.Format(deviceLanIp, port, ephemeralToken);

        if (!RaviaLanPairingUri.TryParse(
            pairingUri,
            out string host,
            out int parsedPort,
            out string parsedToken,
            out int version,
            out string? error))
        {
            throw new InvalidOperationException(error);
        }

        _ = (host, parsedPort, parsedToken, version);
        return pairingUri;
    }
    #endregion

    #region AttachLanDiagnosticsExample
    /// <summary>
    /// Attaches an authenticated Debug-only LAN diagnostics listener with a 256-bit CSPRNG token.
    /// Consumer Debug builds unlock LAN binding automatically via <c>RaviaDiagnosticsBootstrap.cs</c>;
    /// Release builds strip diagnostics and refuse non-loopback binds.
    /// </summary>
    public static RaviaDiagnosticsAgent AttachAuthenticatedLanDiagnostics(
        FrameLoopController controller,
        IDiagnosticsHostDispatcher dispatcher)
    {
        string token = RaviaDiagnosticsAgent.GenerateSecureLanToken();
        return RaviaDiagnosticsAgent.AttachLan(
            controller,
            dispatcher,
            new RaviaDiagnosticsHostOptions(
                ApplicationTitle: "Field Scanner",
                Port: RaviaDiagnosticsAgent.DefaultPort,
                AuthToken: token));
    }
    #endregion
}
