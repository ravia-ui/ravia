using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Testing;

namespace Ravia.Diagnostics;

public sealed partial class RaviaDiagnosticsAgent
{
    private const int MinFrameThrottleMs = 16;
    private const int MaxFrameThrottleMs = 1000;
    private const int DefaultFrameThrottleMs = 100;
    private const int DisposingMask = unchecked((int)0x80000000);

    [Flags]
    internal enum DiagnosticsEventMask
    {
        None = 0,
        FrameUpdated = 1 << 0,
        NodePicked = 1 << 1,
        StyleOverrideChanged = 1 << 2,
        All = FrameUpdated | NodePicked | StyleOverrideChanged,
    }

    private struct StagedFrameSnapshot
    {
        public long FrameSequence;
        public int TotalPresentedFrames;
        public int FullRenderCount;
        public int CachedRedrawCount;
        public int NodeCount;
        public uint DrawCalls;
        public uint InstanceCount;
        public double LastFrameCpuMs;
        public long LastFrameAllocatedBytes;
        public bool IsDirty;
        public bool HasActiveAnimations;
        public long TreeVersion;
    }

    private struct StagedPickSnapshot
    {
        public uint NodeIndex;
        public uint ComponentId;
        public uint StableKey;
        public float X;
        public float Y;
        public bool HasSource;
        public RaviaSourceLocation Source;
    }

    private readonly AutoResetEvent _eventSignal = new(initialState: false);
    private readonly ManualResetEvent _shutdownSignal = new(initialState: false);
    private readonly WaitHandle[] _eventWaitHandles;
    private readonly Lock _eventPumpLock = new();
    private readonly ConcurrentQueue<DiagnosticsStyleOverrideChangedEvent> _styleOverrideEvents = new();
    private readonly Dictionary<(uint ComponentId, uint StableKey), StyleOverridePatch> _activeOverridePatches = new();

    private Thread? _eventPumpThread;
    private int _signalGate;
    private int _eventSubscriberCount;
    private int _hoverPickSubscriberCount;
    private int _minFrameThrottleMs = DefaultFrameThrottleMs;

    private long _frameSequence;
    private long _treeVersion;
    private int _lastObservedFullRenderCount = -1;
    private int _lastObservedNodeCount = -1;

    private int _frameSeqlock;
    private int _framePending;
    private StagedFrameSnapshot _stagedFrame;

    private int _lockedPickSeqlock;
    private int _lockedPickPending;
    private StagedPickSnapshot _stagedLockedPick;

    private int _hoverPickSeqlock;
    private int _hoverPickPending;
    private StagedPickSnapshot _stagedHoverPick;

    private void RecordFrameForPushZeroGc(FrameLoopController controller, in RaviaRenderStats stats, long frameAllocatedBytes)
    {
        // Always track committed FullRenderCount/NodeCount (pure integer checks, 0 B GC) so subscribing
        // mid-session does not falsely bump _treeVersion on an O(1) cached theme redraw.
        int fullCount = controller.FullRenderCount;
        int nodeCount = (int)controller.Arena.NodeCount;
        if (fullCount != _lastObservedFullRenderCount || nodeCount != _lastObservedNodeCount)
        {
            _lastObservedFullRenderCount = fullCount;
            _lastObservedNodeCount = nodeCount;
            _treeVersion++;
        }

        if (Volatile.Read(ref _eventSubscriberCount) == 0 || Volatile.Read(ref _disposedInt) != 0)
        {
            return;
        }

        long seq = ++_frameSequence;
        Interlocked.Increment(ref _frameSeqlock);
        _stagedFrame = new StagedFrameSnapshot
        {
            FrameSequence = seq,
            TotalPresentedFrames = controller.TotalPresentedFrames,
            FullRenderCount = fullCount,
            CachedRedrawCount = controller.CachedRedrawCount,
            NodeCount = nodeCount,
            DrawCalls = stats.DrawCalls,
            InstanceCount = stats.InstanceCount,
            LastFrameCpuMs = controller.LastFrameCpuMs,
            LastFrameAllocatedBytes = frameAllocatedBytes,
            IsDirty = controller.IsDirty,
            HasActiveAnimations = controller.HasActiveAnimations,
            TreeVersion = _treeVersion,
        };
        Interlocked.Increment(ref _frameSeqlock);
        Volatile.Write(ref _framePending, 1);
        TrySignalEventPumpZeroGc();
    }

    private void RecordPickForPushZeroGc(
        FrameLoopController controller,
        uint nodeIndex,
        uint compId,
        uint stableKey,
        float x,
        float y,
        bool locked)
    {
        if (Volatile.Read(ref _eventSubscriberCount) == 0 || Volatile.Read(ref _disposedInt) != 0)
        {
            return;
        }

        if (!locked && Volatile.Read(ref _hoverPickSubscriberCount) == 0)
        {
            return;
        }

        RaviaSourceLocation loc = default;
        bool hasSource = false;
        ComponentHost? host = controller.Scene.DiagnosticsComponentHost;
        if (host is not null && compId != 0)
        {
            hasSource = host.TryResolveNodeSourceLocation(compId, stableKey, out loc);
        }

        var snap = new StagedPickSnapshot
        {
            NodeIndex = nodeIndex,
            ComponentId = compId,
            StableKey = stableKey,
            X = x,
            Y = y,
            HasSource = hasSource,
            Source = loc,
        };

        if (locked)
        {
            Interlocked.Increment(ref _lockedPickSeqlock);
            _stagedLockedPick = snap;
            Interlocked.Increment(ref _lockedPickSeqlock);
            Volatile.Write(ref _lockedPickPending, 1);
        }
        else
        {
            Interlocked.Increment(ref _hoverPickSeqlock);
            _stagedHoverPick = snap;
            Interlocked.Increment(ref _hoverPickSeqlock);
            Volatile.Write(ref _hoverPickPending, 1);
        }

        TrySignalEventPumpZeroGc();
    }

    private void PublishStyleOverrideChanged(
        uint componentId,
        uint stableKey,
        bool clearedAll,
        bool hasOverride,
        StyleOverridePatch? patch)
    {
        if (Volatile.Read(ref _eventSubscriberCount) == 0 || Volatile.Read(ref _disposedInt) != 0)
        {
            return;
        }

        _styleOverrideEvents.Enqueue(new DiagnosticsStyleOverrideChangedEvent(
            componentId,
            stableKey,
            clearedAll,
            hasOverride,
            patch));
        TrySignalEventPumpZeroGc();
    }

    private void TrySignalEventPumpZeroGc()
    {
        int cur = Volatile.Read(ref _signalGate);
        while ((cur & DisposingMask) == 0)
        {
            int prev = Interlocked.CompareExchange(ref _signalGate, cur + 1, cur);
            if (prev == cur)
            {
                try
                {
                    _eventSignal.Set();
                }
                finally
                {
                    Interlocked.Decrement(ref _signalGate);
                }

                return;
            }

            cur = prev;
        }
    }

    private void EnsureEventPumpStarted()
    {
        if (Volatile.Read(ref _eventPumpThread) is not null || Volatile.Read(ref _disposedInt) != 0)
        {
            return;
        }

        lock (_eventPumpLock)
        {
            if (_eventPumpThread is not null || Volatile.Read(ref _disposedInt) != 0)
            {
                return;
            }

            var thread = new Thread(EventPumpThreadMain)
            {
                IsBackground = true,
                Name = "RaviaDiagnosticsEventPump",
            };
            Volatile.Write(ref _eventPumpThread, thread);
            thread.Start();
        }
    }

    private bool StopEventPumpForDispose()
    {
        Interlocked.Or(ref _signalGate, DisposingMask);
        var sw = new SpinWait();
        while ((Volatile.Read(ref _signalGate) & ~DisposingMask) != 0)
        {
            sw.SpinOnce();
        }

        try
        {
            _shutdownSignal.Set();
        }
        catch (ObjectDisposedException)
        {
            // Already disposed.
        }

        Thread? pump;
        lock (_eventPumpLock)
        {
            pump = _eventPumpThread;
        }

        if (pump is not null && pump.IsAlive)
        {
            return pump.Join(millisecondsTimeout: 500);
        }

        return true;
    }

    private void RecomputeEventSubscriberAggregatesLocked()
    {
        int subCount = 0;
        int hoverCount = 0;
        int minThrottle = MaxFrameThrottleMs;
        bool hasThrottledSubscriber = false;
        for (int i = 0; i < _clients.Count; i++)
        {
            ClientSession c = _clients[i];
            DiagnosticsEventMask events = c.SubscribedEvents;
            if (events != DiagnosticsEventMask.None)
            {
                subCount++;
                bool wantsHover = (events & DiagnosticsEventMask.NodePicked) != 0 && c.IncludeHoverPick;
                if (wantsHover)
                {
                    hoverCount++;
                }

                if ((events & DiagnosticsEventMask.FrameUpdated) != 0 || wantsHover)
                {
                    hasThrottledSubscriber = true;
                    if (c.FrameThrottleMs < minThrottle)
                    {
                        minThrottle = c.FrameThrottleMs;
                    }
                }
            }
        }

        Volatile.Write(ref _eventSubscriberCount, subCount);
        Volatile.Write(ref _hoverPickSubscriberCount, hoverCount);
        Volatile.Write(ref _minFrameThrottleMs, hasThrottledSubscriber ? minThrottle : DefaultFrameThrottleMs);
    }

    private JsonElement HandleSubscribeRpc(ClientSession client, JsonElement? rawParams)
    {
        DiagnosticsSubscribeOptions opts = rawParams is { ValueKind: JsonValueKind.Object } el
            ? JsonSerializer.Deserialize(el, RaviaDiagnosticsJsonContext.Default.DiagnosticsSubscribeOptions) ?? new DiagnosticsSubscribeOptions()
            : new DiagnosticsSubscribeOptions();

        DiagnosticsEventMask mask = ParseEventMask(opts.Events, defaultWhenEmpty: DiagnosticsEventMask.All);
        int throttleMs = Math.Clamp(opts.FrameThrottleMs, MinFrameThrottleMs, MaxFrameThrottleMs);

        lock (_clientsLock)
        {
            if (Volatile.Read(ref _disposedInt) == 0)
            {
                client.UpdateSubscription(client.SubscribedEvents | mask, throttleMs, opts.IncludeHoverPick);
                RecomputeEventSubscriberAggregatesLocked();
            }
        }

        if (mask != DiagnosticsEventMask.None)
        {
            EnsureEventPumpStarted();
        }

        var result = new DiagnosticsSubscriptionResult(
            FormatEventMask(client.SubscribedEvents),
            client.FrameThrottleMs,
            client.IncludeHoverPick);
        return ToElement(result, RaviaDiagnosticsJsonContext.Default.DiagnosticsSubscriptionResult);
    }

    private JsonElement HandleUnsubscribeRpc(ClientSession client, JsonElement? rawParams)
    {
        RpcUnsubscribeParams? p = rawParams is { ValueKind: JsonValueKind.Object } el
            ? JsonSerializer.Deserialize(el, RaviaDiagnosticsJsonContext.Default.RpcUnsubscribeParams)
            : null;

        DiagnosticsEventMask removeMask = ParseEventMask(p?.Events, defaultWhenEmpty: DiagnosticsEventMask.All);

        lock (_clientsLock)
        {
            DiagnosticsEventMask next = client.SubscribedEvents & ~removeMask;
            bool nextHover = (next & DiagnosticsEventMask.NodePicked) != 0 && client.IncludeHoverPick;
            client.UpdateSubscription(next, client.FrameThrottleMs, nextHover);
            RecomputeEventSubscriberAggregatesLocked();
        }

        var result = new DiagnosticsSubscriptionResult(
            FormatEventMask(client.SubscribedEvents),
            client.FrameThrottleMs,
            client.IncludeHoverPick);
        return ToElement(result, RaviaDiagnosticsJsonContext.Default.DiagnosticsSubscriptionResult);
    }

    private static DiagnosticsEventMask ParseEventMask(IReadOnlyList<string>? events, DiagnosticsEventMask defaultWhenEmpty)
    {
        if (events is null || events.Count == 0)
        {
            return defaultWhenEmpty;
        }

        DiagnosticsEventMask mask = DiagnosticsEventMask.None;
        for (int i = 0; i < events.Count; i++)
        {
            string? raw = events[i]?.Trim();
            if (string.IsNullOrEmpty(raw))
            {
                continue;
            }

            if (raw.Equals("frameUpdated", StringComparison.OrdinalIgnoreCase) ||
                raw.Equals("diagnostics.frameUpdated", StringComparison.OrdinalIgnoreCase))
            {
                mask |= DiagnosticsEventMask.FrameUpdated;
            }
            else if (raw.Equals("nodePicked", StringComparison.OrdinalIgnoreCase) ||
                     raw.Equals("diagnostics.nodePicked", StringComparison.OrdinalIgnoreCase))
            {
                mask |= DiagnosticsEventMask.NodePicked;
            }
            else if (raw.Equals("styleOverrideChanged", StringComparison.OrdinalIgnoreCase) ||
                     raw.Equals("diagnostics.styleOverrideChanged", StringComparison.OrdinalIgnoreCase))
            {
                mask |= DiagnosticsEventMask.StyleOverrideChanged;
            }
            else
            {
                throw new RaviaRpcDispatchException(
                    DiagnosticsRpcErrorCodes.InvalidParams,
                    $"Unknown diagnostics event '{raw}'. Supported events: frameUpdated, nodePicked, styleOverrideChanged.");
            }
        }

        return mask;
    }

    private static string[] FormatEventMask(DiagnosticsEventMask mask)
    {
        var list = new List<string>(3);
        if ((mask & DiagnosticsEventMask.FrameUpdated) != 0) list.Add("frameUpdated");
        if ((mask & DiagnosticsEventMask.NodePicked) != 0) list.Add("nodePicked");
        if ((mask & DiagnosticsEventMask.StyleOverrideChanged) != 0) list.Add("styleOverrideChanged");
        return list.ToArray();
    }

    private void EventPumpThreadMain()
    {
        long lastFrameBroadcastTs = 0;
        long lastHoverBroadcastTs = 0;
        bool deferredThrottlePending = false;

        try
        {
            while (Volatile.Read(ref _disposedInt) == 0)
            {
                int waitResult;
                if (deferredThrottlePending)
                {
                    int minThrottle = Volatile.Read(ref _minFrameThrottleMs);
                    long nowTs = Stopwatch.GetTimestamp();
                    double frameRemain = Volatile.Read(ref _framePending) != 0
                        ? (lastFrameBroadcastTs == 0 ? 0.0 : minThrottle - Stopwatch.GetElapsedTime(lastFrameBroadcastTs, nowTs).TotalMilliseconds)
                        : double.MaxValue;
                    double hoverRemain = Volatile.Read(ref _hoverPickPending) != 0
                        ? (lastHoverBroadcastTs == 0 ? 0.0 : minThrottle - Stopwatch.GetElapsedTime(lastHoverBroadcastTs, nowTs).TotalMilliseconds)
                        : double.MaxValue;
                    double minRemain = Math.Min(frameRemain, hoverRemain);
                    int sleepMs = minRemain > 0.0 && minRemain < MaxFrameThrottleMs
                        ? (int)Math.Ceiling(minRemain)
                        : (minRemain >= MaxFrameThrottleMs ? MaxFrameThrottleMs : 0);
                    if (sleepMs > 0)
                    {
                        waitResult = WaitHandle.WaitAny(_eventWaitHandles, sleepMs);
                        if (waitResult == 1)
                        {
                            break;
                        }
                    }
                }
                else
                {
                    waitResult = WaitHandle.WaitAny(_eventWaitHandles);
                    if (waitResult == 1)
                    {
                        break;
                    }
                }

                if (Volatile.Read(ref _disposedInt) != 0)
                {
                    break;
                }

                // 1. Immediate reliable events: click-lock nodePicked and styleOverrideChanged.
                if (TryReadStagedPick(ref _lockedPickPending, ref _lockedPickSeqlock, ref _stagedLockedPick, out StagedPickSnapshot lockedPick))
                {
                    var evt = new DiagnosticsNodePickedEvent(
                        lockedPick.NodeIndex,
                        lockedPick.ComponentId,
                        lockedPick.StableKey,
                        Locked: true,
                        lockedPick.X,
                        lockedPick.Y,
                        lockedPick.HasSource ? DiagnosticsSourceInfo.FromCore(in lockedPick.Source) : null);
                    byte[] bytes = SerializeNotification("diagnostics.nodePicked", evt, RaviaDiagnosticsJsonContext.Default.DiagnosticsNodePickedEvent);
                    BroadcastPush(DiagnosticsEventMask.NodePicked, bytes, PushDeliveryKind.Reliable);
                }

                while (_styleOverrideEvents.TryDequeue(out DiagnosticsStyleOverrideChangedEvent? styleEvt))
                {
                    byte[] bytes = SerializeNotification("diagnostics.styleOverrideChanged", styleEvt, RaviaDiagnosticsJsonContext.Default.DiagnosticsStyleOverrideChangedEvent);
                    BroadcastPush(DiagnosticsEventMask.StyleOverrideChanged, bytes, PushDeliveryKind.Reliable);
                }

                // 2. Coalesced throttled events: frameUpdated and optional hover nodePicked.
                int throttleMs = Volatile.Read(ref _minFrameThrottleMs);
                long now = Stopwatch.GetTimestamp();
                deferredThrottlePending = false;

                if (Volatile.Read(ref _framePending) != 0)
                {
                    double elapsedMs = lastFrameBroadcastTs == 0
                        ? throttleMs
                        : Stopwatch.GetElapsedTime(lastFrameBroadcastTs, now).TotalMilliseconds;
                    if (elapsedMs >= throttleMs)
                    {
                        if (TryReadStagedFrame(out StagedFrameSnapshot frame))
                        {
                            lastFrameBroadcastTs = now;
                            var evt = new DiagnosticsFrameUpdatedEvent(
                                frame.FrameSequence,
                                frame.TotalPresentedFrames,
                                frame.FullRenderCount,
                                frame.CachedRedrawCount,
                                frame.NodeCount,
                                frame.DrawCalls,
                                frame.InstanceCount,
                                frame.LastFrameCpuMs,
                                frame.LastFrameAllocatedBytes,
                                frame.IsDirty,
                                frame.HasActiveAnimations,
                                frame.TreeVersion);
                            byte[] bytes = SerializeNotification("diagnostics.frameUpdated", evt, RaviaDiagnosticsJsonContext.Default.DiagnosticsFrameUpdatedEvent);
                            BroadcastPush(DiagnosticsEventMask.FrameUpdated, bytes, PushDeliveryKind.LatestFrame);
                        }
                    }
                    else
                    {
                        deferredThrottlePending = true;
                    }
                }

                if (Volatile.Read(ref _hoverPickPending) != 0)
                {
                    double elapsedMs = lastHoverBroadcastTs == 0
                        ? throttleMs
                        : Stopwatch.GetElapsedTime(lastHoverBroadcastTs, now).TotalMilliseconds;
                    if (elapsedMs >= throttleMs)
                    {
                        if (TryReadStagedPick(ref _hoverPickPending, ref _hoverPickSeqlock, ref _stagedHoverPick, out StagedPickSnapshot hoverPick))
                        {
                            lastHoverBroadcastTs = now;
                            var evt = new DiagnosticsNodePickedEvent(
                                hoverPick.NodeIndex,
                                hoverPick.ComponentId,
                                hoverPick.StableKey,
                                Locked: false,
                                hoverPick.X,
                                hoverPick.Y,
                                hoverPick.HasSource ? DiagnosticsSourceInfo.FromCore(in hoverPick.Source) : null);
                            byte[] bytes = SerializeNotification("diagnostics.nodePicked", evt, RaviaDiagnosticsJsonContext.Default.DiagnosticsNodePickedEvent);
                            BroadcastPush(DiagnosticsEventMask.NodePicked, bytes, PushDeliveryKind.LatestHoverPick);
                        }
                    }
                    else
                    {
                        deferredThrottlePending = true;
                    }
                }
            }
        }
        catch (ObjectDisposedException) when (Volatile.Read(ref _disposedInt) != 0)
        {
            // Clean shutdown race.
        }
    }

    private bool TryReadStagedFrame(out StagedFrameSnapshot snapshot)
    {
        if (Interlocked.Exchange(ref _framePending, 0) == 0)
        {
            snapshot = default;
            return false;
        }

        for (int i = 0; i < 64; i++)
        {
            int s1 = Volatile.Read(ref _frameSeqlock);
            if ((s1 & 1) != 0)
            {
                Thread.SpinWait(4);
                continue;
            }

            Thread.MemoryBarrier();
            StagedFrameSnapshot copy = _stagedFrame;
            Thread.MemoryBarrier();
            int s2 = Volatile.Read(ref _frameSeqlock);
            if (s1 == s2)
            {
                snapshot = copy;
                return true;
            }
        }

        Volatile.Write(ref _framePending, 1);
        snapshot = default;
        return false;
    }

    private static bool TryReadStagedPick(
        ref int pendingFlag,
        ref int seqlock,
        ref StagedPickSnapshot slot,
        out StagedPickSnapshot snapshot)
    {
        if (Interlocked.Exchange(ref pendingFlag, 0) == 0)
        {
            snapshot = default;
            return false;
        }

        for (int i = 0; i < 64; i++)
        {
            int s1 = Volatile.Read(ref seqlock);
            if ((s1 & 1) != 0)
            {
                Thread.SpinWait(4);
                continue;
            }

            Thread.MemoryBarrier();
            StagedPickSnapshot copy = slot;
            Thread.MemoryBarrier();
            int s2 = Volatile.Read(ref seqlock);
            if (s1 == s2)
            {
                snapshot = copy;
                return true;
            }
        }

        Volatile.Write(ref pendingFlag, 1);
        snapshot = default;
        return false;
    }

    private void BroadcastPush(DiagnosticsEventMask requiredMask, byte[] utf8Json, PushDeliveryKind kind)
    {
        ClientSession[] targets;
        lock (_clientsLock)
        {
            if (_clients.Count == 0)
            {
                return;
            }

            targets = _clients.ToArray();
        }

        for (int i = 0; i < targets.Length; i++)
        {
            ClientSession c = targets[i];
            if ((c.SubscribedEvents & requiredMask) == 0)
            {
                continue;
            }

            if (kind == PushDeliveryKind.LatestHoverPick && !c.IncludeHoverPick)
            {
                continue;
            }

            c.EnqueuePush(utf8Json, kind);
        }
    }

    private static byte[] SerializeNotification<T>(string method, T payload, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo)
    {
        var env = new JsonRpcNotificationEnvelope
        {
            Method = method,
            Params = JsonSerializer.SerializeToElement(payload, typeInfo),
        };
        return JsonSerializer.SerializeToUtf8Bytes(env, RaviaDiagnosticsJsonContext.Default.JsonRpcNotificationEnvelope);
    }

    private void PruneStaleOverridePatchesOnUi()
    {
        if (_activeOverridePatches.Count == 0)
        {
            return;
        }

        ComponentHost? host = _controller.Scene.DiagnosticsComponentHost;
        if (host is null)
        {
            _activeOverridePatches.Clear();
            return;
        }

        List<(uint ComponentId, uint StableKey)>? stale = null;
        foreach (KeyValuePair<(uint ComponentId, uint StableKey), StyleOverridePatch> kv in _activeOverridePatches)
        {
            if (!host.TryGetDiagnosticsStyleOverride(kv.Key.ComponentId, kv.Key.StableKey, out _))
            {
                stale ??= new List<(uint, uint)>(4);
                stale.Add(kv.Key);
            }
        }

        if (stale is not null)
        {
            for (int i = 0; i < stale.Count; i++)
            {
                _ = _activeOverridePatches.Remove(stale[i]);
            }
        }
    }

    private DiagnosticsActiveOverrideInfo[] ListActiveOverridesOnUi()
    {
        PruneStaleOverridePatchesOnUi();
        if (_activeOverridePatches.Count == 0)
        {
            return Array.Empty<DiagnosticsActiveOverrideInfo>();
        }

        var result = new DiagnosticsActiveOverrideInfo[_activeOverridePatches.Count];
        int idx = 0;
        foreach (KeyValuePair<(uint ComponentId, uint StableKey), StyleOverridePatch> kv in _activeOverridePatches)
        {
            result[idx++] = new DiagnosticsActiveOverrideInfo(kv.Key.ComponentId, kv.Key.StableKey, kv.Value);
        }

        return result;
    }

    private static DiagnosticsComputedStyle? BuildComputedStyle(
        uint nodeIndex,
        ReadOnlySpan<ElementNode> nodes,
        in ThemePalette palette)
    {
        if (nodeIndex >= (uint)nodes.Length)
        {
            return null;
        }

        ref readonly Style s = ref nodes[(int)nodeIndex].Style;
        string? borderHex = ResolveColorHex(s.BorderColor, in palette);
        return new DiagnosticsComputedStyle(
            s.Direction,
            s.JustifyContent,
            s.AlignItems,
            s.FlexWrap,
            s.Position,
            CleanFinite(s.FlexGrow),
            CleanFinite(s.FlexShrink),
            s.IsGrid,
            CleanFinite(s.GapRow),
            CleanFinite(s.GapColumn),
            FormatDimensionSpec(s.Width),
            FormatDimensionSpec(s.Height),
            borderHex);
    }

    private static string FormatDimensionSpec(Dimension dim) => dim.Unit switch
    {
        DimensionUnit.Pixels => string.Create(CultureInfo.InvariantCulture, $"{CleanFinite(dim.Value):0.##}px"),
        DimensionUnit.Percent => string.Create(CultureInfo.InvariantCulture, $"{CleanFinite(dim.Value):0.##}%"),
        _ => "auto",
    };

    private static string? ResolveColorHex(ColorToken token, in ThemePalette palette)
    {
        ThemeColorRgba rgba = palette.Resolve(token);
        return rgba.A > 0f
            ? string.Create(CultureInfo.InvariantCulture, $"#{rgba.ToHexRgba():X8}")
            : null;
    }

    private static UiTreeNode? TryBuildHiddenArenaNode(
        uint componentId,
        uint stableKey,
        ReadOnlySpan<ElementNode> arenaNodes,
        uint preferredNodeIndex = ElementNode.NoneIndex)
    {
        if (preferredNodeIndex != ElementNode.NoneIndex && preferredNodeIndex < (uint)arenaNodes.Length)
        {
            ref readonly ElementNode preferred = ref arenaNodes[(int)preferredNodeIndex];
            if (preferred.ComponentId == componentId && preferred.StableKey == stableKey)
            {
                return BuildHiddenArenaNode(preferredNodeIndex, in preferred);
            }
        }

        for (int i = 0; i < arenaNodes.Length; i++)
        {
            ref readonly ElementNode raw = ref arenaNodes[i];
            if (raw.ComponentId == componentId && raw.StableKey == stableKey)
            {
                return BuildHiddenArenaNode((uint)i, in raw);
            }
        }

        return null;
    }

    private static UiTreeNode BuildHiddenArenaNode(uint nodeIndex, in ElementNode raw) => new()
    {
        NodeIndex = nodeIndex,
        Kind = raw.Kind,
        ComponentId = raw.ComponentId,
        StableKey = raw.StableKey,
        EventSlotId = raw.EventSlotId,
        IsVisible = false,
        Overflow = raw.Style.Overflow,
        StyleFlags = raw.Style.Flags,
        FontSize = raw.Style.FontSize,
        FontWeight = raw.Style.FontWeight,
        EffectiveOpacity = 0f,
    };

    internal enum PushDeliveryKind
    {
        Reliable = 0,
        LatestFrame = 1,
        LatestHoverPick = 2,
    }
}
