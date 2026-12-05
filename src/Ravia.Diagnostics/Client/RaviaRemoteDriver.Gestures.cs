using Ravia.Testing;

namespace Ravia.Diagnostics;

public sealed partial class RaviaRemoteDriver
{
    /// <inheritdoc />
    public async Task TapAsync(UiTarget target, CancellationToken ct = default)
    {
        _ = await CallRequiredAsync(
            "driver.tap",
            new RpcTargetParams(target),
            RaviaDiagnosticsJsonContext.Default.RpcTargetParams,
            RaviaDiagnosticsJsonContext.Default.RpcAckResult,
            ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task DoubleTapAsync(UiTarget target, CancellationToken ct = default)
    {
        _ = await CallRequiredAsync(
            "driver.doubleTap",
            new RpcTargetParams(target),
            RaviaDiagnosticsJsonContext.Default.RpcTargetParams,
            RaviaDiagnosticsJsonContext.Default.RpcAckResult,
            ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task LongPressAsync(UiTarget target, TimeSpan? duration = null, CancellationToken ct = default)
    {
        if (duration.HasValue)
        {
            _ = RaviaDiagnosticsAgent.ValidateGestureDurationSeconds(duration.Value.TotalSeconds, defaultSeconds: 0.55f);
        }

        _ = await CallRequiredAsync(
            "driver.longPress",
            new RpcLongPressParams(target, duration?.TotalSeconds),
            RaviaDiagnosticsJsonContext.Default.RpcLongPressParams,
            RaviaDiagnosticsJsonContext.Default.RpcAckResult,
            ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task ContextMenuAsync(UiTarget target, CancellationToken ct = default)
    {
        _ = await CallRequiredAsync(
            "driver.contextMenu",
            new RpcTargetParams(target),
            RaviaDiagnosticsJsonContext.Default.RpcTargetParams,
            RaviaDiagnosticsJsonContext.Default.RpcAckResult,
            ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task DragAsync(
        UiPoint from,
        UiPoint to,
        int steps = 10,
        TimeSpan? duration = null,
        CancellationToken ct = default)
    {
        RaviaDiagnosticsAgent.ValidateFinitePoint(from, nameof(from));
        RaviaDiagnosticsAgent.ValidateFinitePoint(to, nameof(to));
        RaviaDiagnosticsAgent.ValidateDragSteps(steps);
        if (duration.HasValue)
        {
            _ = RaviaDiagnosticsAgent.ValidateGestureDurationSeconds(duration.Value.TotalSeconds, defaultSeconds: steps * (1f / 60f));
        }

        _ = await CallRequiredAsync(
            "driver.drag",
            new RpcDragParams(from, to, steps, duration?.TotalSeconds),
            RaviaDiagnosticsJsonContext.Default.RpcDragParams,
            RaviaDiagnosticsJsonContext.Default.RpcAckResult,
            ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task PinchAsync(
        UiPoint focalPoint,
        float scaleDelta,
        int steps = 10,
        TimeSpan? duration = null,
        CancellationToken ct = default)
    {
        RaviaDiagnosticsAgent.ValidateFinitePoint(focalPoint, nameof(focalPoint));
        _ = RaviaDiagnosticsAgent.ValidatePinchScaleDelta(scaleDelta);
        RaviaDiagnosticsAgent.ValidateDragSteps(steps);
        if (duration.HasValue)
        {
            _ = RaviaDiagnosticsAgent.ValidateGestureDurationSeconds(duration.Value.TotalSeconds, defaultSeconds: steps * (1f / 60f));
        }

        _ = await CallRequiredAsync(
            "driver.pinch",
            new RpcPinchParams(focalPoint, scaleDelta, steps, duration?.TotalSeconds),
            RaviaDiagnosticsJsonContext.Default.RpcPinchParams,
            RaviaDiagnosticsJsonContext.Default.RpcAckResult,
            ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<UiElementRef> ScrollUntilVisibleAsync(
        UiTarget scrollable,
        UiTarget target,
        ScrollSearchDirection direction = ScrollSearchDirection.Down,
        float stepDistancePt = 160f,
        int maxScrolls = 30,
        CancellationToken ct = default) =>
        CallRequiredAsync(
            "driver.scrollUntilVisible",
            new RpcScrollUntilVisibleParams(scrollable, target, direction, stepDistancePt, maxScrolls),
            RaviaDiagnosticsJsonContext.Default.RpcScrollUntilVisibleParams,
            RaviaDiagnosticsJsonContext.Default.UiElementRef,
            ct);

    /// <inheritdoc />
    public async Task EnterTextAsync(
        UiTarget target,
        string text,
        bool clearExisting = false,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        _ = await CallRequiredAsync(
            "driver.enterText",
            new RpcEnterTextParams(target, text, clearExisting),
            RaviaDiagnosticsJsonContext.Default.RpcEnterTextParams,
            RaviaDiagnosticsJsonContext.Default.RpcAckResult,
            ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task SendKeyAsync(
        KeyCode key,
        KeyModifiers modifiers = KeyModifiers.None,
        CancellationToken ct = default)
    {
        _ = await CallRequiredAsync(
            "driver.sendKey",
            new RpcSendKeyParams(key, modifiers),
            RaviaDiagnosticsJsonContext.Default.RpcSendKeyParams,
            RaviaDiagnosticsJsonContext.Default.RpcAckResult,
            ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<bool> BackAsync(CancellationToken ct = default)
    {
        RpcBackResult res = await CallRequiredAsync(
            "driver.back",
            RaviaDiagnosticsJsonContext.Default.RpcBackResult,
            ct).ConfigureAwait(false);
        return res.Handled;
    }
}
