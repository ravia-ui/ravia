using Ravia.Testing;

namespace Ravia.Diagnostics;

public sealed partial class RaviaRemoteDriver
{
    /// <summary>
    /// Queries <c>diagnostics.inspectEffectiveStyle</c> on the remote app using a unified
    /// <see cref="DiagnosticsInspectEffectiveStyleParams"/> request (supporting live mounted
    /// <see cref="UiTarget"/> inspection, explicit cascade queries, or combined refinement).
    /// Returns <c>null</c> when a specified live <see cref="UiTarget"/> is not found.
    /// </summary>
    public Task<DiagnosticsEffectiveStyleInspection?> InspectEffectiveStyleAsync(
        DiagnosticsInspectEffectiveStyleParams request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return CallNullableAsync(
            "diagnostics.inspectEffectiveStyle",
            request,
            RaviaDiagnosticsJsonContext.Default.DiagnosticsInspectEffectiveStyleParams,
            RaviaDiagnosticsJsonContext.Default.DiagnosticsEffectiveStyleInspection,
            ct);
    }

    /// <summary>
    /// Convenience overload inspecting a live mounted <paramref name="target"/> with optional
    /// placement <paramref name="scopeNames"/>, <paramref name="variantName"/>,
    /// <paramref name="localClassTailwind"/>, and <paramref name="isUnstyled"/> overrides.
    /// </summary>
    public Task<DiagnosticsEffectiveStyleInspection?> InspectEffectiveStyleAsync(
        UiTarget target,
        string[]? scopeNames = null,
        string? variantName = null,
        string? localClassTailwind = null,
        bool? isUnstyled = null,
        CancellationToken ct = default) =>
        InspectEffectiveStyleAsync(
            new DiagnosticsInspectEffectiveStyleParams
            {
                Target = target,
                ScopeNames = scopeNames,
                VariantName = variantName,
                LocalClassTailwind = localClassTailwind,
                IsUnstyled = isUnstyled,
            },
            ct);
}
