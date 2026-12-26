using System.Text.Json;
using Ravia.Bridge;

namespace Ravia.Diagnostics;

public sealed partial class RaviaDiagnosticsAgent
{
    private async Task<JsonElement> HandleGetPluginsRpcAsync(CancellationToken ct)
    {
        DiagnosticsPluginsSnapshot snapshot = await RunOnUiAsync(BuildPluginsSnapshotOnUi, ct).ConfigureAwait(false);
        return ToElement(snapshot, RaviaDiagnosticsJsonContext.Default.DiagnosticsPluginsSnapshot);
    }

    private DiagnosticsPluginsSnapshot BuildPluginsSnapshotOnUi()
    {
        IRaviaBridge? bridge = _controller.Scene.DiagnosticsComponentHost?.Bridge;
        if (bridge is null ||
            !bridge.TryGetService<IRaviaPluginDiagnosticsSnapshot>(out IRaviaPluginDiagnosticsSnapshot? snapshot))
        {
            return new DiagnosticsPluginsSnapshot(Array.Empty<DiagnosticsPluginInfo>());
        }

        IReadOnlyList<RaviaRegisteredPluginRecord> records = snapshot.Plugins;
        if (records.Count == 0)
        {
            return new DiagnosticsPluginsSnapshot(Array.Empty<DiagnosticsPluginInfo>());
        }

        var items = new DiagnosticsPluginInfo[records.Count];
        for (int i = 0; i < records.Count; i++)
        {
            RaviaRegisteredPluginRecord rec = records[i];
            items[i] = new DiagnosticsPluginInfo(
                PluginId: rec.PluginId,
                EntryPointType: rec.EntryPointType,
                Origin: rec.Origin == RaviaPluginRegistrationOrigin.Generated ? "Generated" : "Manual",
                RegisteredServices: rec.RegisteredServices is string[] svcArr ? svcArr : [.. rec.RegisteredServices],
                RegisteredViewKeys: rec.RegisteredViewKeys is string[] viewArr ? viewArr : [.. rec.RegisteredViewKeys]);
        }

        return new DiagnosticsPluginsSnapshot(items);
    }
}
