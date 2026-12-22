using System.Text.Json;

namespace Ravia.Diagnostics;

public sealed partial class RaviaDiagnosticsAgent
{
    private async Task<JsonElement> HandleGetDuplicateTargetRpcAsync(CancellationToken ct)
    {
        DiagnosticsDuplicateTargetInfo? duplicate = await RunOnUiAsync(FindDuplicateTargetOnUi, ct).ConfigureAwait(false);
        return ToNullableElement(duplicate, RaviaDiagnosticsJsonContext.Default.DiagnosticsDuplicateTargetInfo);
    }

    private DiagnosticsDuplicateTargetInfo? FindDuplicateTargetOnUi()
    {
        EnsureFreshFrameIfDirtyOnUi();
        if (!DuplicateTargetDiagnostics.TryFind(_controller.Arena.ActiveNodes, out DuplicateTargetDiagnostic diag))
        {
            return null;
        }

        return new DiagnosticsDuplicateTargetInfo(
            diag.OwnerId.Value,
            diag.StableKey,
            diag.FirstNodeIndex,
            diag.DuplicateNodeIndex,
            diag.FirstKind,
            diag.DuplicateKind);
    }
}
