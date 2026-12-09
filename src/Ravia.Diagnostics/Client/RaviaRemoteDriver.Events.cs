using System.Text.Json;
using System.Threading.Channels;

namespace Ravia.Diagnostics;

public sealed partial class RaviaRemoteDriver
{
    private readonly record struct DispatchedNotification(
        DiagnosticsFrameUpdatedEvent? FrameUpdated,
        DiagnosticsNodePickedEvent? NodePicked,
        DiagnosticsStyleOverrideChangedEvent? StyleOverrideChanged);

    private readonly Channel<DispatchedNotification> _notificationChannel = Channel.CreateUnbounded<DispatchedNotification>(
        new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = true,
            AllowSynchronousContinuations = false,
        });

    private Task? _notificationLoopTask;

    /// <summary>
    /// Raised on a dedicated FIFO notification pump when the remote agent pushes <c>diagnostics.frameUpdated</c>
    /// (safe to invoke async <see cref="RaviaRemoteDriver"/> RPCs inside handlers without deadlocking).
    /// </summary>
    public event Action<DiagnosticsFrameUpdatedEvent>? FrameUpdated;

    /// <summary>
    /// Raised on a dedicated FIFO notification pump when the remote agent pushes <c>diagnostics.nodePicked</c>
    /// (safe to invoke async <see cref="RaviaRemoteDriver"/> RPCs inside handlers without deadlocking).
    /// </summary>
    public event Action<DiagnosticsNodePickedEvent>? NodePicked;

    /// <summary>
    /// Raised on a dedicated FIFO notification pump when the remote agent pushes <c>diagnostics.styleOverrideChanged</c>.
    /// </summary>
    public event Action<DiagnosticsStyleOverrideChangedEvent>? StyleOverrideChanged;

    /// <summary>
    /// Opts this diagnostics client into coalesced server-push notifications (<c>diagnostics.subscribe</c>).
    /// </summary>
    public Task<DiagnosticsSubscriptionResult> SubscribeEventsAsync(
        DiagnosticsSubscribeOptions? options = null,
        CancellationToken ct = default) =>
        CallRequiredAsync(
            "diagnostics.subscribe",
            options ?? new DiagnosticsSubscribeOptions(),
            RaviaDiagnosticsJsonContext.Default.DiagnosticsSubscribeOptions,
            RaviaDiagnosticsJsonContext.Default.DiagnosticsSubscriptionResult,
            ct);

    /// <summary>
    /// Unsubscribes this client from all or selected server-push notifications (<c>diagnostics.unsubscribe</c>).
    /// </summary>
    public Task<DiagnosticsSubscriptionResult> UnsubscribeEventsAsync(
        IReadOnlyList<string>? events = null,
        CancellationToken ct = default) =>
        CallRequiredAsync(
            "diagnostics.unsubscribe",
            new RpcUnsubscribeParams(events),
            RaviaDiagnosticsJsonContext.Default.RpcUnsubscribeParams,
            RaviaDiagnosticsJsonContext.Default.DiagnosticsSubscriptionResult,
            ct);

    /// <summary>
    /// Returns all currently active transient <see cref="StyleOverridePatch"/> entries tracked on the remote agent.
    /// </summary>
    public async Task<IReadOnlyList<DiagnosticsActiveOverrideInfo>> ListActiveOverridesAsync(CancellationToken ct = default)
    {
        RpcListActiveOverridesResult res = await CallRequiredAsync(
            "diagnostics.listActiveOverrides",
            RaviaDiagnosticsJsonContext.Default.RpcListActiveOverridesResult,
            ct).ConfigureAwait(false);
        return res.Overrides;
    }

    private void StartNotificationDispatchLoop()
    {
        _notificationLoopTask = Task.Run(() => PumpNotificationsAsync(_disposeCts.Token));
    }

    private void EnqueueServerNotification(string method, JsonElement paramElement)
    {
        try
        {
            switch (method)
            {
                case "diagnostics.frameUpdated":
                    {
                        DiagnosticsFrameUpdatedEvent? evt = JsonSerializer.Deserialize(
                            paramElement,
                            RaviaDiagnosticsJsonContext.Default.DiagnosticsFrameUpdatedEvent);
                        if (evt is not null)
                        {
                            _ = _notificationChannel.Writer.TryWrite(new DispatchedNotification(evt, null, null));
                        }

                        break;
                    }
                case "diagnostics.nodePicked":
                    {
                        DiagnosticsNodePickedEvent? evt = JsonSerializer.Deserialize(
                            paramElement,
                            RaviaDiagnosticsJsonContext.Default.DiagnosticsNodePickedEvent);
                        if (evt is not null)
                        {
                            _ = _notificationChannel.Writer.TryWrite(new DispatchedNotification(null, evt, null));
                        }

                        break;
                    }
                case "diagnostics.styleOverrideChanged":
                    {
                        DiagnosticsStyleOverrideChangedEvent? evt = JsonSerializer.Deserialize(
                            paramElement,
                            RaviaDiagnosticsJsonContext.Default.DiagnosticsStyleOverrideChangedEvent);
                        if (evt is not null)
                        {
                            _ = _notificationChannel.Writer.TryWrite(new DispatchedNotification(null, null, evt));
                        }

                        break;
                    }
            }
        }
        catch (JsonException)
        {
            // Ignore malformed or future unknown notification payloads gracefully.
        }
    }

    private async Task PumpNotificationsAsync(CancellationToken ct)
    {
        try
        {
            await foreach (DispatchedNotification item in _notificationChannel.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                if (item.FrameUpdated is { } fEvt)
                {
                    InvokeSafe(FrameUpdated, fEvt);
                }
                else if (item.NodePicked is { } pEvt)
                {
                    InvokeSafe(NodePicked, pEvt);
                }
                else if (item.StyleOverrideChanged is { } sEvt)
                {
                    InvokeSafe(StyleOverrideChanged, sEvt);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal disposal.
        }
    }

    private static void InvokeSafe<T>(Action<T>? handlers, T payload)
    {
        if (handlers is null)
        {
            return;
        }

        foreach (Delegate d in handlers.GetInvocationList())
        {
            try
            {
                ((Action<T>)d)(payload);
            }
            catch
            {
                // Isolate subscriber exceptions so the FIFO notification pump never stalls.
            }
        }
    }

    private async Task StopNotificationDispatchLoopAsync()
    {
        _notificationChannel.Writer.TryComplete();
        if (_notificationLoopTask is not null)
        {
            try
            {
                await _notificationLoopTask.ConfigureAwait(false);
            }
            catch
            {
                // Ignore shutdown cancellations.
            }
        }
    }
}
