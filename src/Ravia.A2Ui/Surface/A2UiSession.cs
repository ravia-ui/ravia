using System.Text;

namespace Ravia.A2Ui;

/// <summary>
/// Multi-surface, transport-agnostic A2UI v1.0 session coordinator owning the authoritative
/// <see cref="A2UiCatalogRegistry"/>, thread-safe background stream ingestion queue, surface lifecycle
/// (<c>createSurface</c>, <c>updateComponents</c>, <c>updateDataModel</c>, <c>deleteSurface</c>),
/// and bidirectional RPC (<c>callRendererFunction</c> / <c>callAgentFunction</c>).
/// </summary>
public sealed class A2UiSession
{
    private struct PendingRpcEntry
    {
        public string SurfaceId;
        public TaskCompletionSource<A2UiAgentFunctionResult> Tcs;
        public CancellationTokenRegistration Registration;
    }

    private readonly Lock _queueLock = new();
    private readonly Lock _applyLock = new();
    private readonly Queue<byte[]> _pendingMessages = new(16);
    private readonly Dictionary<string, A2UiSurfaceHandle> _handles = new(StringComparer.Ordinal);
    private readonly Dictionary<string, A2UiSurfaceState> _surfaces = new(StringComparer.Ordinal);
    private readonly Dictionary<string, PendingRpcEntry> _pendingAgentRpcs = new(StringComparer.Ordinal);
    private readonly IA2UiClientMessageSink? _sink;
    private int _pendingCount;
    private long _pendingBytes;
    private int _nextRpcId;
    private List<A2UiSurfaceHandle>? _deferredNotifyHandles;
    private List<A2UiClientMessage>? _deferredClientMessages;
    private List<PendingRpcEntry>? _deferredCancelRpcs;
    private List<(PendingRpcEntry Entry, A2UiAgentFunctionResult Result)>? _deferredCompleteRpcs;

    /// <summary>Creates an <see cref="A2UiSession"/>.</summary>
    public A2UiSession(
        A2UiCatalogRegistry? catalog = null,
        A2UiLimits? limits = null,
        A2UiSurfaceOptions? options = null,
        IA2UiClientMessageSink? clientMessageSink = null)
    {
        Catalog = catalog ?? A2UiCatalogRegistry.BasicDefault;
        Limits = limits ?? A2UiLimits.Default;
        Options = options ?? A2UiSurfaceOptions.Default;
        _sink = clientMessageSink;
    }

    /// <summary>Single authoritative catalog registry for all surfaces in this session.</summary>
    public A2UiCatalogRegistry Catalog { get; }

    /// <summary>Active security and resource limits.</summary>
    public A2UiLimits Limits { get; }

    /// <summary>Default host options used during <c>callRendererFunction</c> execution.</summary>
    public A2UiSurfaceOptions Options { get; }

    /// <summary>Optional event raised whenever an outgoing <see cref="A2UiClientMessage"/> is produced.</summary>
    public event Action<A2UiClientMessage>? ClientMessageProduced;

    /// <summary>Optional event raised whenever an incoming message fails strict v1.0 validation.</summary>
    public event Action<A2UiProtocolError>? ProtocolErrorOccurred;

    /// <summary>Number of background-enqueued messages waiting to be drained on the UI thread (0 B GC, lock-free).</summary>
    public int PendingMessageCount => Volatile.Read(ref _pendingCount);

    /// <summary>
    /// Returns a stable, reusable <see cref="A2UiSurfaceHandle"/> for <paramref name="surfaceId"/>,
    /// creating it lazily even before <c>createSurface</c> arrives.
    /// </summary>
    public A2UiSurfaceHandle GetSurfaceHandle(string surfaceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(surfaceId);
        lock (_applyLock)
        {
            if (!_handles.TryGetValue(surfaceId, out A2UiSurfaceHandle? handle))
            {
                handle = new A2UiSurfaceHandle(surfaceId);
                if (_surfaces.TryGetValue(surfaceId, out A2UiSurfaceState? existing))
                {
                    handle.SetState(existing, bumpGeneration: false);
                }

                _handles[surfaceId] = handle;
            }

            return handle;
        }
    }

    /// <summary>Attempts to retrieve an active <see cref="A2UiSurfaceState"/> by <paramref name="surfaceId"/>.</summary>
    public bool TryGetSurface(string surfaceId, out A2UiSurfaceState? state)
    {
        lock (_applyLock)
        {
            return _surfaces.TryGetValue(surfaceId, out state);
        }
    }

    /// <summary>
    /// Thread-safe background ingestion: copies a single UTF-8 JSON message into the bounded pending queue
    /// and wakes registered <see cref="A2UiSurfaceHandle"/> observers via <see cref="RaviaObservable"/>.
    /// </summary>
    public bool EnqueueMessage(ReadOnlySpan<byte> utf8Json, out A2UiProtocolError error)
    {
        error = default;
        if (utf8Json.Length > Limits.MaxMessageBytes)
        {
            error = new A2UiProtocolError(
                A2UiErrorCode.ResourceLimitExceeded,
                $"Enqueued message size {utf8Json.Length} B exceeds MaxMessageBytes ({Limits.MaxMessageBytes} B).");
            ReportProtocolError(in error);
            return false;
        }

        bool queueFull = false;
        bool bytesExceeded = false;
        lock (_queueLock)
        {
            if (_pendingMessages.Count >= Limits.MaxPendingMessages)
            {
                queueFull = true;
            }
            else if (_pendingBytes + utf8Json.Length > Limits.MaxPendingBytes)
            {
                bytesExceeded = true;
            }
            else
            {
                byte[] copy = utf8Json.ToArray();
                _pendingMessages.Enqueue(copy);
                _pendingBytes += copy.Length;
                Interlocked.Increment(ref _pendingCount);
            }
        }

        if (queueFull)
        {
            error = new A2UiProtocolError(
                A2UiErrorCode.ResourceLimitExceeded,
                $"Pending message queue exceeded MaxPendingMessages ({Limits.MaxPendingMessages}).");
            ReportProtocolError(in error);
            return false;
        }

        if (bytesExceeded)
        {
            error = new A2UiProtocolError(
                A2UiErrorCode.ResourceLimitExceeded,
                $"Pending message queue exceeded MaxPendingBytes ({Limits.MaxPendingBytes} B).");
            ReportProtocolError(in error);
            return false;
        }

        WakeAllHandles();
        return true;
    }

    /// <summary>
    /// Thread-safe streaming ingestion of UTF-8 JSONL (NDJSON) messages from <paramref name="utf8Stream"/>.
    /// Safe to run on background threads; enqueues framed messages and wakes mounted surfaces.
    /// </summary>
    public async Task<int> IngestJsonLinesAsync(Stream utf8Stream, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(utf8Stream);
        var framer = new A2UiStreamReader(Limits);
        byte[] readBuf = new byte[4096];
        int total = 0;

        while (true)
        {
            int read = await utf8Stream.ReadAsync(readBuf.AsMemory(0, readBuf.Length), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += framer.FeedChunk(
                readBuf.AsSpan(0, read),
                msg => EnqueueMessage(msg.Span, out _),
                err => ReportProtocolError(in err));
        }

        total += framer.Complete(msg => EnqueueMessage(msg.Span, out _));
        return total;
    }

    /// <summary>
    /// Thread-safe streaming ingestion of arbitrary UTF-8 JSONL byte chunks from an async sequence.
    /// </summary>
    public async Task<int> IngestAsync(IAsyncEnumerable<ReadOnlyMemory<byte>> chunks, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chunks);
        var framer = new A2UiStreamReader(Limits);
        int total = 0;

        await foreach (ReadOnlyMemory<byte> chunk in chunks.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            total += framer.FeedChunk(
                chunk.Span,
                msg => EnqueueMessage(msg.Span, out _),
                err => ReportProtocolError(in err));
        }

        total += framer.Complete(msg => EnqueueMessage(msg.Span, out _));
        return total;
    }

    /// <summary>
    /// Drains all pending background-enqueued messages on the UI thread.
    /// Allocates 0 B and takes 0 locks when <see cref="PendingMessageCount"/> is <c>0</c>.
    /// Pass <paramref name="suppressNotifyHandle"/> during <see cref="A2UiSurface.Render"/> to prevent self-re-dirtying.
    /// </summary>
    public int FlushPending(A2UiSurfaceHandle? suppressNotifyHandle = null)
    {
        if (Volatile.Read(ref _pendingCount) == 0)
        {
            return 0;
        }

        int processed = 0;
        while (true)
        {
            byte[]? next = null;
            lock (_queueLock)
            {
                if (_pendingMessages.Count > 0)
                {
                    next = _pendingMessages.Dequeue();
                    _pendingBytes -= next.Length;
                    Interlocked.Decrement(ref _pendingCount);
                }
            }

            if (next is null)
            {
                break;
            }

            ApplySingleMessage(next, suppressNotifyHandle, out _);
            processed++;
        }

        return processed;
    }

    /// <summary>
    /// Synchronously drains any pending background messages and applies a single UTF-8 A2UI v1.0 JSON message.
    /// Intended for UI-thread callers and deterministic unit tests.
    /// </summary>
    public bool IngestMessage(ReadOnlySpan<byte> utf8Json, out A2UiProtocolError error)
    {
        FlushPending();
        return ApplySingleMessage(utf8Json, suppressNotifyHandle: null, out error);
    }

    /// <summary>Synchronously applies a single UTF-8 A2UI v1.0 JSON message.</summary>
    public bool IngestMessage(ReadOnlySpan<byte> utf8Json) => IngestMessage(utf8Json, out _);

    /// <summary>Synchronously applies a single UTF-16 A2UI v1.0 JSON message.</summary>
    public bool IngestMessage(string json, out A2UiProtocolError error)
    {
        ArgumentNullException.ThrowIfNull(json);
        return IngestMessage(Encoding.UTF8.GetBytes(json), out error);
    }

    /// <summary>Synchronously applies a single UTF-16 A2UI v1.0 JSON message.</summary>
    public bool IngestMessage(string json) => IngestMessage(json, out _);

    /// <summary>
    /// Initiates a remote <c>callAgentFunction</c> RPC and returns a task completed when the matching
    /// <c>agentFunctionResponse</c> arrives (or cancelled if the surface is deleted).
    /// </summary>
    public Task<A2UiAgentFunctionResult> CallAgentFunctionAsync(
        string surfaceId,
        A2UiFunctionCall call,
        A2UiResolvedProperty[]? resolvedArgs = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(surfaceId);
        ArgumentNullException.ThrowIfNull(call);

        if (!Catalog.Functions.TryAuthorizeAgentInvocation(call, out A2UiProtocolError authErr))
        {
            return Task.FromResult(new A2UiAgentFunctionResult(false, A2UiValue.Undefined, authErr));
        }

        string callId = "fc_" + Interlocked.Increment(ref _nextRpcId).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var tcs = new TaskCompletionSource<A2UiAgentFunctionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration registration = default;
        lock (_applyLock)
        {
            _pendingAgentRpcs[callId] = new PendingRpcEntry
            {
                SurfaceId = surfaceId,
                Tcs = tcs,
                Registration = default,
            };
        }

        if (cancellationToken.CanBeCanceled)
        {
            registration = cancellationToken.Register(
                static state =>
                {
                    var (session, id) = ((A2UiSession, string))state!;
                    session.CancelAgentFunction(id);
                },
                (this, callId));

            bool disposeNow = false;
            lock (_applyLock)
            {
                if (_pendingAgentRpcs.TryGetValue(callId, out PendingRpcEntry entry))
                {
                    entry.Registration = registration;
                    _pendingAgentRpcs[callId] = entry;
                }
                else
                {
                    disposeNow = true;
                }
            }

            if (disposeNow)
            {
                registration.Dispose();
            }
        }

        var msg = A2UiClientMessage.CreateCallAgentFunction(surfaceId, callId, call.Name, call.CatalogId, resolvedArgs);
        EmitClientMessage(in msg);
        return tcs.Task;
    }

    internal Task<A2UiAgentFunctionResult> CallAgentFunctionFromSurfaceAsync(
        string surfaceId,
        A2UiFunctionCall call,
        A2UiResolvedProperty[]? resolvedArgs,
        out A2UiClientMessage? emittedMessage)
    {
        emittedMessage = null;
        if (!Catalog.Functions.TryAuthorizeAgentInvocation(call, out A2UiProtocolError authErr))
        {
            return Task.FromResult(new A2UiAgentFunctionResult(false, A2UiValue.Undefined, authErr));
        }

        string callId = "fc_" + Interlocked.Increment(ref _nextRpcId).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var tcs = new TaskCompletionSource<A2UiAgentFunctionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_applyLock)
        {
            _pendingAgentRpcs[callId] = new PendingRpcEntry
            {
                SurfaceId = surfaceId,
                Tcs = tcs,
                Registration = default,
            };
        }

        var msg = A2UiClientMessage.CreateCallAgentFunction(surfaceId, callId, call.Name, call.CatalogId, resolvedArgs);
        emittedMessage = msg;
        EmitClientMessage(in msg);
        return tcs.Task;
    }

    internal void EmitClientMessage(in A2UiClientMessage message)
    {
        _sink?.OnClientMessage(in message);
        ClientMessageProduced?.Invoke(message);
    }

    internal bool TryCreateSurfaceDraftInternal(
        string surfaceId,
        string catalogId,
        bool sendDataModel,
        out A2UiSurfaceState? state,
        out A2UiProtocolError error)
    {
        error = default;
        if (!_surfaces.ContainsKey(surfaceId) && _surfaces.Count >= Limits.MaxActiveSurfaces)
        {
            state = null;
            error = new A2UiProtocolError(
                A2UiErrorCode.ResourceLimitExceeded,
                $"Session exceeded MaxActiveSurfaces ({Limits.MaxActiveSurfaces}).",
                SurfaceId: surfaceId);
            return false;
        }

        state = new A2UiSurfaceState(surfaceId, catalogId, sendDataModel, Catalog, Limits);
        return true;
    }

    internal void CommitSurfaceInternal(A2UiSurfaceState state)
    {
        _surfaces[state.SurfaceId] = state;
        if (_handles.TryGetValue(state.SurfaceId, out A2UiSurfaceHandle? handle))
        {
            handle.SetState(state, bumpGeneration: true);
            QueueNotifyHandleLocked(handle);
        }
    }

    internal bool TryGetSurfaceInternal(string surfaceId, out A2UiSurfaceState? state) =>
        _surfaces.TryGetValue(surfaceId, out state);

    internal void DeleteSurfaceInternal(string surfaceId)
    {
        _surfaces.Remove(surfaceId);
        List<string>? keysToRemove = null;
        foreach (KeyValuePair<string, PendingRpcEntry> kv in _pendingAgentRpcs)
        {
            if (string.Equals(kv.Value.SurfaceId, surfaceId, StringComparison.Ordinal))
            {
                _deferredCancelRpcs ??= new List<PendingRpcEntry>(2);
                keysToRemove ??= new List<string>(2);
                _deferredCancelRpcs.Add(kv.Value);
                keysToRemove.Add(kv.Key);
            }
        }

        if (keysToRemove is not null)
        {
            for (int i = 0; i < keysToRemove.Count; i++)
            {
                _pendingAgentRpcs.Remove(keysToRemove[i]);
            }
        }

        if (_handles.TryGetValue(surfaceId, out A2UiSurfaceHandle? handle))
        {
            handle.SetState(null, bumpGeneration: true);
            QueueNotifyHandleLocked(handle);
        }
    }

    internal void NotifySurfaceChangedLocked(string surfaceId)
    {
        if (_handles.TryGetValue(surfaceId, out A2UiSurfaceHandle? handle))
        {
            QueueNotifyHandleLocked(handle);
        }
    }

    internal void NotifySurfaceChangedFromUi(string surfaceId)
    {
        A2UiSurfaceHandle? handle;
        lock (_applyLock)
        {
            _handles.TryGetValue(surfaceId, out handle);
        }

        handle?.RaiseChanged();
    }

    internal void ExecuteRendererFunctionInternal(string? surfaceId, string functionCallId, A2UiFunctionCall call)
    {
        A2UiDataModel dataModel = !string.IsNullOrEmpty(surfaceId) && _surfaces.TryGetValue(surfaceId, out A2UiSurfaceState? s)
            ? s.DataModel
            : new A2UiDataModel(64);

        var evalCtx = new A2UiEvalContext(
            dataModel,
            Catalog.Functions,
            Limits,
            Options,
            scopePrefix: null,
            A2UiInvocationOrigin.AgentRpc,
            callDepth: 0);

        A2UiFunctionResult res = A2UiExpressionEvaluator.EvaluateCall(call, in evalCtx);
        A2UiClientMessage response = res.HasError
            ? A2UiClientMessage.CreateRendererFunctionError(functionCallId, res.Error with { SurfaceId = surfaceId })
            : A2UiClientMessage.CreateRendererFunctionResponse(functionCallId, in res.Value);

        _deferredClientMessages ??= new List<A2UiClientMessage>(2);
        _deferredClientMessages.Add(response);
    }

    internal void CompleteAgentFunctionInternal(string functionCallId, A2UiAgentFunctionResult result)
    {
        if (_pendingAgentRpcs.TryGetValue(functionCallId, out PendingRpcEntry entry))
        {
            _pendingAgentRpcs.Remove(functionCallId);
            _deferredCompleteRpcs ??= new List<(PendingRpcEntry, A2UiAgentFunctionResult)>(2);
            _deferredCompleteRpcs.Add((entry, result));
        }
    }

    private void CancelAgentFunction(string functionCallId)
    {
        PendingRpcEntry entry;
        bool found;
        lock (_applyLock)
        {
            found = _pendingAgentRpcs.TryGetValue(functionCallId, out entry);
            if (found)
            {
                _pendingAgentRpcs.Remove(functionCallId);
            }
        }

        if (found)
        {
            entry.Registration.Dispose();
            entry.Tcs.TrySetCanceled();
        }
    }

    private A2UiSurfaceHandle? _suppressedHandle;

    private bool ApplySingleMessage(ReadOnlySpan<byte> utf8Json, A2UiSurfaceHandle? suppressNotifyHandle, out A2UiProtocolError error)
    {
        bool ok;
        List<A2UiSurfaceHandle>? notifyList;
        List<A2UiClientMessage>? msgList;
        List<PendingRpcEntry>? cancelList;
        List<(PendingRpcEntry Entry, A2UiAgentFunctionResult Result)>? completeList;

        lock (_applyLock)
        {
            A2UiSurfaceHandle? prevSuppressed = _suppressedHandle;
            _suppressedHandle = suppressNotifyHandle;
            _deferredNotifyHandles = null;
            _deferredClientMessages = null;
            _deferredCancelRpcs = null;
            _deferredCompleteRpcs = null;
            try
            {
                ok = A2UiProtocolParser.TryProcessMessage(this, utf8Json, out error);
            }
            finally
            {
                _suppressedHandle = prevSuppressed;
                notifyList = _deferredNotifyHandles;
                msgList = _deferredClientMessages;
                cancelList = _deferredCancelRpcs;
                completeList = _deferredCompleteRpcs;
                _deferredNotifyHandles = null;
                _deferredClientMessages = null;
                _deferredCancelRpcs = null;
                _deferredCompleteRpcs = null;
            }
        }

        if (cancelList is not null)
        {
            for (int i = 0; i < cancelList.Count; i++)
            {
                cancelList[i].Registration.Dispose();
                cancelList[i].Tcs.TrySetCanceled();
            }
        }

        if (completeList is not null)
        {
            for (int i = 0; i < completeList.Count; i++)
            {
                (PendingRpcEntry entry, A2UiAgentFunctionResult result) = completeList[i];
                entry.Registration.Dispose();
                entry.Tcs.TrySetResult(result);
            }
        }

        if (notifyList is not null)
        {
            for (int i = 0; i < notifyList.Count; i++)
            {
                notifyList[i].RaiseChanged();
            }
        }

        if (msgList is not null)
        {
            for (int i = 0; i < msgList.Count; i++)
            {
                A2UiClientMessage m = msgList[i];
                EmitClientMessage(in m);
            }
        }

        if (!ok)
        {
            ReportProtocolError(in error);
        }

        return ok;
    }

    private void QueueNotifyHandleLocked(A2UiSurfaceHandle handle)
    {
        if (!ReferenceEquals(handle, _suppressedHandle))
        {
            _deferredNotifyHandles ??= new List<A2UiSurfaceHandle>(2);
            _deferredNotifyHandles.Add(handle);
        }
    }

    private void WakeAllHandles()
    {
        A2UiSurfaceHandle[]? snapshot = null;
        lock (_applyLock)
        {
            if (_handles.Count > 0)
            {
                snapshot = new A2UiSurfaceHandle[_handles.Count];
                int i = 0;
                foreach (A2UiSurfaceHandle h in _handles.Values)
                {
                    snapshot[i++] = h;
                }
            }
        }

        if (snapshot is not null)
        {
            for (int i = 0; i < snapshot.Length; i++)
            {
                snapshot[i].RaiseChanged();
            }
        }
    }

    private void ReportProtocolError(in A2UiProtocolError error)
    {
        ProtocolErrorOccurred?.Invoke(error);
        var msg = A2UiClientMessage.CreateError(in error);
        EmitClientMessage(in msg);
    }
}
