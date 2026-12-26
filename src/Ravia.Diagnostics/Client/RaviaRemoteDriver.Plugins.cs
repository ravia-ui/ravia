namespace Ravia.Diagnostics;

public sealed partial class RaviaRemoteDriver
{
    /// <summary>
    /// Queries <c>diagnostics.getPlugins</c> on the remote app and returns the cold-path startup
    /// snapshot of all activated CNG-generated and manual <see cref="IRaviaPlugin"/> registrations.
    /// </summary>
    public Task<DiagnosticsPluginsSnapshot> GetPluginsAsync(CancellationToken ct = default) =>
        CallRequiredAsync(
            "diagnostics.getPlugins",
            RaviaDiagnosticsJsonContext.Default.DiagnosticsPluginsSnapshot,
            ct);
}
