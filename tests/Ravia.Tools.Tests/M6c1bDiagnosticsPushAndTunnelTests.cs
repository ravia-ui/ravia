using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text.Json;
using Ravia.Diagnostics;
using Ravia.Host;
using Ravia.Testing;
using Ravia.Tests;
using Ravia.Tools.Tests.Components;
using Xunit;

namespace Ravia.Tools.Tests;

[Collection("M4d1DiagnosticsNonParallel")]
public sealed class M6c1bDiagnosticsPushAndTunnelTests
{
    private sealed class InlineSyncDispatcher : IDiagnosticsHostDispatcher
    {
        public bool IsLiveClockHost => false;
        public bool IsUiThread => true;
        public bool CanResizeWindow => true;

        public bool TryPost(Action callback)
        {
            callback();
            return true;
        }
    }

    private sealed class FakeProcessRunner(Func<string, IReadOnlyList<string>, CancellationToken, Task<ProcessCommandResult>> handler)
        : IProcessCommandRunner
    {
        public List<(string FileName, string[] Args)> Invocations { get; } = new();

        public Task<ProcessCommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            Invocations.Add((fileName, arguments.ToArray()));
            return handler(fileName, arguments, ct);
        }
    }

    // Must-Fail #1: Subscribed server-push + active GPU overlay allocates 0 B on the UI thread,
    // preserves 0.0% idle CPU, and survives concurrent Dispose() cleanly.
    [Fact]
    public async Task SubscribedServerPush_UiThreadSteadyStateFrames_AllocateZeroBytes()
    {
        using RaviaTestHost<M4d1DiagnosticsShowcase> host = RaviaTestHost.Create(
            new M4d1DiagnosticsShowcase(),
            new RaviaTestHostOptions
            {
                LogicalWidth = 480f,
                LogicalHeight = 640f,
                DpiScale = 1f,
                SafeArea = new SafeAreaInsets(24f, 16f, 20f, 16f),
                EnableGpuRendering = true,
            });

        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            host.Controller,
            new InlineSyncDispatcher(),
            new RaviaDiagnosticsHostOptions("ZeroGcPushApp", Port: 0));

        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(agent.BoundEndpoint);
        int receivedFrames = 0;
        var firstFrameTcs = new TaskCompletionSource<DiagnosticsFrameUpdatedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        driver.FrameUpdated += evt =>
        {
            Interlocked.Increment(ref receivedFrames);
            firstFrameTcs.TrySetResult(evt);
        };

        DiagnosticsSubscriptionResult sub = await driver.SubscribeEventsAsync(new DiagnosticsSubscribeOptions
        {
            FrameThrottleMs = 20,
            IncludeHoverPick = true,
        });
        Assert.Equal(3, sub.SubscribedEvents.Count);
        Assert.True(sub.IncludeHoverPick);

        // Enable Box-Model + HUD + Safe-Area + Memo-Flash + PickMode overlay.
        Assert.True(host.Controller.HandleKeyDown(KeyCode.F12, KeyModifiers.None));
        Assert.True(host.Controller.HandleKeyDown(KeyCode.F12, KeyModifiers.Shift));
        Assert.True(agent.IsOverlayActive);
        Assert.True(agent.IsPickModeActive);

        UiElementRef plainBox = (await host.FindByKeyAsync("plain-box"))!;
        UiElementRef saveBtn = (await host.FindByKeyAsync("save-btn"))!;

        // Warm up 3 frames and hover moves.
        for (int w = 0; w < 3; w++)
        {
            host.Root.TickCount++;
            host.Root.NotifyExternalChange();
            _ = host.StepFrame();
        }

        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, plainBox.Bounds.CenterX, plainBox.Bounds.CenterY));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, saveBtn.Bounds.CenterX, saveBtn.Bounds.CenterY));

        // 1. 30 steady-state hover moves on UI thread while IncludeHoverPick == true -> 0 B GC!
        long hoverBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 30; i++)
        {
            float x = (i & 1) == 0 ? plainBox.Bounds.CenterX : saveBtn.Bounds.CenterX;
            float y = (i & 1) == 0 ? plainBox.Bounds.CenterY : saveBtn.Bounds.CenterY;
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, x, y));
        }

        long hoverDelta = GC.GetAllocatedBytesForCurrentThread() - hoverBefore;
        Assert.Equal(0L, hoverDelta);

        // 2. 30 steady-state GPU frames on UI thread while actively subscribed -> 0 B GC!
        long framesBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 30; i++)
        {
            host.Root.TickCount++;
            host.Root.NotifyExternalChange();
            _ = host.StepFrame();
        }

        long framesDelta = GC.GetAllocatedBytesForCurrentThread() - framesBefore;
        Assert.Equal(0L, framesDelta);

        DiagnosticsFrameUpdatedEvent got = await firstFrameTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(got.FrameSequence > 0);
        Assert.True(got.TotalPresentedFrames > 0);
        Assert.False(got.IsDirty);
        Assert.True(Volatile.Read(ref receivedFrames) >= 1);

        // 3. Idle check renders 0 frames (0.0% idle CPU).
        host.AssertIdleZeroRenders(idleChecks: 5);

        // 4. Concurrent Dispose while pushing frames throws zero exceptions.
        Task disposeTask = Task.Run(() => agent.Dispose());
        for (int i = 0; i < 10; i++)
        {
            host.Root.TickCount++;
            host.Root.NotifyExternalChange();
            _ = host.StepFrame();
        }

        await disposeTask.WaitAsync(TimeSpan.FromSeconds(3));
    }

    // Must-Fail #2: Post-commit FullRenderCount/IsDirty/TreeVersion, unsubscribed default off,
    // _rpcLock bypass, stalled-client isolation, and 5921..5925 sequential fallback.
    [Fact]
    public async Task ServerPush_PostCommitFrameUpdated_Coalesces_IsolatesSlowClients_AndDefaultsOff()
    {
        await using DiagnosticsLoopbackRig<M4d1DiagnosticsShowcase> rig = await DiagnosticsLoopbackRig<M4d1DiagnosticsShowcase>.StartAsync(
            () => new M4d1DiagnosticsShowcase());

        await using RaviaRemoteDriver unsubscribed = await RaviaRemoteDriver.ConnectAsync(rig.Endpoint);
        await using RaviaRemoteDriver subscriberA = await RaviaRemoteDriver.ConnectAsync(rig.Endpoint);
        await using RaviaRemoteDriver subscriberB = await RaviaRemoteDriver.ConnectAsync(rig.Endpoint);

        int unsubCount = 0;
        unsubscribed.FrameUpdated += _ => Interlocked.Increment(ref unsubCount);

        var eventsA = new ConcurrentQueue<DiagnosticsFrameUpdatedEvent>();
        var eventsB = new ConcurrentQueue<DiagnosticsFrameUpdatedEvent>();
        var firstATcs = new TaskCompletionSource<DiagnosticsFrameUpdatedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstBTcs = new TaskCompletionSource<DiagnosticsFrameUpdatedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        subscriberA.FrameUpdated += e => { eventsA.Enqueue(e); firstATcs.TrySetResult(e); };
        subscriberB.FrameUpdated += e => { eventsB.Enqueue(e); firstBTcs.TrySetResult(e); };

        // Subscribe both with short throttle; also accept qualified event name "diagnostics.frameUpdated".
        DiagnosticsSubscriptionResult subA = await subscriberA.SubscribeEventsAsync(new DiagnosticsSubscribeOptions
        {
            Events = ["diagnostics.frameUpdated"],
            FrameThrottleMs = 16,
        });
        Assert.Equal(["frameUpdated"], subA.SubscribedEvents);

        DiagnosticsSubscriptionResult subB = await subscriberB.SubscribeEventsAsync(new DiagnosticsSubscribeOptions
        {
            Events = ["frameUpdated"],
            FrameThrottleMs = 16,
        });
        Assert.Equal(["frameUpdated"], subB.SubscribedEvents);

        // Trigger a real full render on the UI thread.
        await rig.InvokeOnUiAsync(h =>
        {
            h.Root.TickCount++;
            h.Root.NotifyExternalChange();
            _ = h.StepFrame();
        });

        DiagnosticsFrameUpdatedEvent f1 = await firstATcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        DiagnosticsFrameUpdatedEvent f1B = await firstBTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(f1.IsDirty);
        Assert.True(f1.FullRenderCount >= 2);
        Assert.Equal(f1.FullRenderCount + f1.CachedRedrawCount, f1.TotalPresentedFrames);
        Assert.Equal(f1.TreeVersion, f1B.TreeVersion);
        Assert.Equal(0, Volatile.Read(ref unsubCount));

        // Now perform an O(1) cached theme redraw: CachedRedrawCount increments, TreeVersion MUST NOT bump!
        var themeEventTcs = new TaskCompletionSource<DiagnosticsFrameUpdatedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        subscriberA.FrameUpdated += e =>
        {
            if (e.CachedRedrawCount > f1.CachedRedrawCount)
            {
                themeEventTcs.TrySetResult(e);
            }
        };

        await Task.Delay(30);
        await unsubscribed.SetThemeAsync(RaviaThemeMode.Light);
        DiagnosticsFrameUpdatedEvent themeEvt = await themeEventTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(f1.FullRenderCount, themeEvt.FullRenderCount);
        Assert.True(themeEvt.CachedRedrawCount > f1.CachedRedrawCount);
        Assert.Equal(f1.TreeVersion, themeEvt.TreeVersion);
        Assert.False(themeEvt.IsDirty);

        // Unsubscribe stops further notifications and rejects unknown event names cleanly.
        DiagnosticsSubscriptionResult unsubRes = await subscriberA.UnsubscribeEventsAsync();
        Assert.Empty(unsubRes.SubscribedEvents);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            subscriberA.SubscribeEventsAsync(new DiagnosticsSubscribeOptions { Events = ["notARealEvent"] }));

        // Slow/disconnected subscriberB disposed abruptly must not stall healthy subscriberA when re-subscribed.
        await subscriberA.SubscribeEventsAsync(new DiagnosticsSubscribeOptions { Events = ["frameUpdated"], FrameThrottleMs = 16 });
        await subscriberB.DisposeAsync();
        var afterDropTcs = new TaskCompletionSource<DiagnosticsFrameUpdatedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        subscriberA.FrameUpdated += e =>
        {
            if (e.FullRenderCount > themeEvt.FullRenderCount)
            {
                afterDropTcs.TrySetResult(e);
            }
        };

        await Task.Delay(30);
        await rig.InvokeOnUiAsync(h =>
        {
            h.Root.TickCount++;
            h.Root.NotifyExternalChange();
            _ = h.StepFrame();
        });

        DiagnosticsFrameUpdatedEvent afterDrop = await afterDropTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(afterDrop.TreeVersion > themeEvt.TreeVersion);
        Assert.Equal(0, Volatile.Read(ref unsubCount));

        // Sequential fallback check: bind 5921 explicitly, then verify next default-port agent binds 5922..5925 (not jumping straight to 50xxx).
        var blocker = new TcpListener(IPAddress.Loopback, RaviaDiagnosticsAgent.DefaultPort);
        bool blockerBound = false;
        try
        {
            blocker.Start();
            blockerBound = true;
        }
        catch (SocketException)
        {
            // Port 5921 already busy on host; sequential fallback still applies.
        }

        try
        {
            using RaviaTestHost<M4d1DiagnosticsShowcase> fallbackHost = RaviaTestHost.Create(new M4d1DiagnosticsShowcase());
            using RaviaDiagnosticsAgent fallbackAgent = RaviaDiagnosticsAgent.Attach(
                fallbackHost.Controller,
                new InlineSyncDispatcher(),
                new RaviaDiagnosticsHostOptions("FallbackPortApp", Port: null));
            Assert.NotEqual(RaviaDiagnosticsAgent.DefaultPort, fallbackAgent.BoundEndpoint.Port);
            Assert.InRange(fallbackAgent.BoundEndpoint.Port, RaviaDiagnosticsAgent.DefaultPort + 1, 65535);
            if (blockerBound)
            {
                Assert.InRange(fallbackAgent.BoundEndpoint.Port, RaviaDiagnosticsAgent.DefaultPort + 1, RaviaDiagnosticsAgent.DefaultPort + 4);
            }
        }
        finally
        {
            if (blockerBound)
            {
                blocker.Stop();
            }
        }
    }

    // Must-Fail #3: Tap-to-Pick click-lock pushes nodePicked with resolved Source,
    // hover never clobbers click-lock, and re-entrant RPC inside NodePicked never deadlocks.
    [Fact]
    public async Task ServerPush_TapToPickClickLock_PushesSource_AndAllowsReentrantRpcWithoutDeadlock()
    {
        await using DiagnosticsLoopbackRig<M4d1DiagnosticsShowcase> rig = await DiagnosticsLoopbackRig<M4d1DiagnosticsShowcase>.StartAsync(
            () => new M4d1DiagnosticsShowcase());
        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(rig.Endpoint);

        await driver.SubscribeEventsAsync(new DiagnosticsSubscribeOptions
        {
            Events = ["nodePicked"],
            IncludeHoverPick = true,
            FrameThrottleMs = 50,
        });

        var reentrantInspectionTcs = new TaskCompletionSource<DiagnosticsElementInspection?>(TaskCreationOptions.RunContinuationsAsynchronously);
        DiagnosticsNodePickedEvent? lockedEvt = null;

        driver.NodePicked += evt =>
        {
            if (!evt.Locked)
            {
                return;
            }

            lockedEvt = evt;
            // Re-entrant synchronous-style wait / async RPC directly inside event handler MUST NOT deadlock ReceiveLoopAsync!
            DiagnosticsElementInspection? info = driver.InspectElementAsync(
                new UiTarget(UiTargetKind.Element, NodeIndex: evt.NodeIndex, ComponentId: evt.ComponentId, StableKey: evt.StableKey))
                .GetAwaiter()
                .GetResult();
            reentrantInspectionTcs.TrySetResult(info);
        };

        await driver.SetOverlayOptionsAsync(new DiagnosticsOverlayOptions
        {
            ShowBoxModel = true,
            PickMode = true,
        });

        UiElementRef saveBtn = (await driver.FindByKeyAsync("save-btn"))!;
        UiElementRef plainBox = (await driver.FindByKeyAsync("plain-box"))!;

        await rig.InvokeOnUiAsync(h =>
        {
            // Rapid hover over plain-box, then hover + click-lock on save-btn.
            _ = h.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, plainBox.Bounds.CenterX, plainBox.Bounds.CenterY));
            _ = h.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, saveBtn.Bounds.CenterX, saveBtn.Bounds.CenterY));
            _ = h.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, saveBtn.Bounds.CenterX, saveBtn.Bounds.CenterY, PointerButton.Primary, clickCount: 1));
            _ = h.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, saveBtn.Bounds.CenterX, saveBtn.Bounds.CenterY, PointerButton.Primary, clickCount: 1));
            _ = h.StepFrame();
        });

        DiagnosticsElementInspection? inspected = await reentrantInspectionTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotNull(lockedEvt);
        Assert.True(lockedEvt!.Locked);
        Assert.Equal(saveBtn.ComponentId, lockedEvt.ComponentId);
        Assert.True(lockedEvt.StableKey > 0);
        Assert.NotNull(lockedEvt.Source);
        Assert.EndsWith("M4d1DiagnosticsShowcase.ravia", lockedEvt.Source!.FilePath, StringComparison.OrdinalIgnoreCase);
        Assert.True(lockedEvt.Source.Line > 0);

        Assert.NotNull(inspected);
        Assert.Equal(lockedEvt.NodeIndex, inspected!.Element.NodeIndex);
        Assert.NotNull(inspected.ComputedStyle);
    }

    // Must-Fail #4: Per-edge StyleOverridePatch, Hidden (DisplayNone) hide->inspect->unhide/clear,
    // ComputedStyle JSON serialization, styleOverrideChanged broadcast, and unmount pruning.
    [Fact]
    public async Task StyleOverride_PerEdgeBoxModel_HiddenUnhide_ComputedStyle_AndUnmountPruning()
    {
        await using DiagnosticsLoopbackRig<M4d1DiagnosticsShowcase> rig = await DiagnosticsLoopbackRig<M4d1DiagnosticsShowcase>.StartAsync(
            () => new M4d1DiagnosticsShowcase());
        await using RaviaRemoteDriver driverA = await RaviaRemoteDriver.ConnectAsync(rig.Endpoint);
        await using RaviaRemoteDriver driverB = await RaviaRemoteDriver.ConnectAsync(rig.Endpoint);

        var overrideEventsB = new ConcurrentQueue<DiagnosticsStyleOverrideChangedEvent>();
        var firstOverrideTcs = new TaskCompletionSource<DiagnosticsStyleOverrideChangedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        driverB.StyleOverrideChanged += e =>
        {
            overrideEventsB.Enqueue(e);
            firstOverrideTcs.TrySetResult(e);
        };
        await driverB.SubscribeEventsAsync(new DiagnosticsSubscribeOptions { Events = ["styleOverrideChanged"] });

        UiElementRef plainBox = (await driverA.FindByKeyAsync("plain-box"))!;
        var elTarget = new UiTarget(UiTargetKind.Element, NodeIndex: plainBox.NodeIndex, ComponentId: plainBox.ComponentId, StableKey: plainBox.StableKey);

        // 1. Apply per-edge PaddingLeft + MarginTop independently without clobbering sibling edges.
        var edgePatch = new StyleOverridePatch
        {
            PaddingLeft = 28f,
            PaddingTop = 10f,
            MarginTop = 14f,
            MarginRight = 6f,
            BorderWidth = 2f,
            BorderColor = "#3B82F6FF",
        };
        await driverA.SetStyleOverrideAsync(elTarget, edgePatch);

        DiagnosticsStyleOverrideChangedEvent broadcast = await firstOverrideTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(broadcast.ClearedAll);
        Assert.True(broadcast.HasOverride);
        Assert.Equal(plainBox.ComponentId, broadcast.ComponentId);
        Assert.Equal(plainBox.StableKey, broadcast.StableKey);
        Assert.Equal(28f, broadcast.Patch?.PaddingLeft);

        DiagnosticsElementInspection? inspected = await driverA.InspectElementAsync(elTarget);
        Assert.NotNull(inspected);
        Assert.True(inspected!.HasStyleOverride);
        Assert.Equal(28f, inspected.BoxModel.PaddingLeft);
        Assert.Equal(10f, inspected.BoxModel.PaddingTop);
        Assert.Equal(14f, inspected.BoxModel.MarginTop);
        Assert.Equal(6f, inspected.BoxModel.MarginRight);
        Assert.Equal(2f, inspected.BoxModel.BorderWidth);
        Assert.NotNull(inspected.ComputedStyle);
        Assert.Equal("#3B82F6FF", inspected.ComputedStyle!.BorderColorHex);
        Assert.NotNull(inspected.ActiveStyleOverridePatch);
        Assert.Equal(28f, inspected.ActiveStyleOverridePatch!.PaddingLeft);

        // Verify enum string serialization matches wire contract ("Row"/"Column", not "0"/"1").
        string computedJson = JsonSerializer.Serialize(inspected.ComputedStyle, RaviaDiagnosticsJsonContext.Default.DiagnosticsComputedStyle);
        Assert.Contains("\"direction\":\"", computedJson, StringComparison.Ordinal);

        // 2. Active override tracking + ServerInfo.ActiveOverrideCount.
        IReadOnlyList<DiagnosticsActiveOverrideInfo> active = await driverA.ListActiveOverridesAsync();
        Assert.Single(active);
        DiagnosticsServerInfo serverInfo = await driverA.GetServerInfoAsync();
        Assert.Equal(1, serverInfo.ActiveOverrideCount);

        // 3. Hide element with DisplayNone = true, then inspect & unhide/clear the hidden element cleanly!
        await driverA.SetStyleOverrideAsync(elTarget, new StyleOverridePatch { DisplayNone = true });
        DiagnosticsElementInspection? hiddenInspect = await driverA.InspectElementAsync(elTarget);
        Assert.NotNull(hiddenInspect);
        Assert.False(hiddenInspect!.Element.IsVisible);
        Assert.True(hiddenInspect.ActiveStyleOverridePatch?.DisplayNone);

        // ClearStyleOverrideAsync must succeed even while DisplayNone hid the node!
        await driverA.ClearStyleOverrideAsync(elTarget);
        DiagnosticsElementInspection? restoredInspect = await driverA.InspectElementAsync(elTarget);
        Assert.NotNull(restoredInspect);
        Assert.True(restoredInspect!.Element.IsVisible);
        Assert.False(restoredInspect.HasStyleOverride);
        Assert.Empty(await driverA.ListActiveOverridesAsync());

        // 4. Apply override to a conditional child component (<M4d1MemoizedBadge>) and unmount it -> pruned cleanly!
        UiElementRef memoBadge = (await driverA.FindByKeyAsync("memo-badge"))!;
        var badgeTarget = new UiTarget(UiTargetKind.Element, NodeIndex: memoBadge.NodeIndex, ComponentId: memoBadge.ComponentId, StableKey: memoBadge.StableKey);
        await driverA.SetStyleOverrideAsync(badgeTarget, new StyleOverridePatch { PaddingRight = 18f, PaddingBottom = 9f, MarginX = 4f, MarginY = 5f, MarginBottom = 7f, MarginLeft = 3f });
        Assert.Single(await driverA.ListActiveOverridesAsync());

        await rig.InvokeOnUiAsync(h =>
        {
            h.Root.ShowMemoBadge = false;
            h.Root.NotifyExternalChange();
            _ = h.StepFrame();
        });

        Assert.Empty(await driverA.ListActiveOverridesAsync());
        Assert.Equal(0, (await driverA.GetServerInfoAsync()).ActiveOverrideCount);

        // 5. ClearAll broadcasts clearedAll = true.
        var clearAllTcs = new TaskCompletionSource<DiagnosticsStyleOverrideChangedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        driverB.StyleOverrideChanged += e =>
        {
            if (e.ClearedAll)
            {
                clearAllTcs.TrySetResult(e);
            }
        };
        await driverA.SetStyleOverrideAsync(elTarget, new StyleOverridePatch { Opacity = 0.5f });
        int cleared = await driverA.ClearStyleOverridesAsync();
        Assert.Equal(1, cleared);
        DiagnosticsStyleOverrideChangedEvent clearedEvt = await clearAllTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(clearedEvt.ClearedAll);
    }

    // Must-Fail #5: IosTunnelHelper parses both Xcode 16+ and legacy devicectl JSON, falls back to idevice_id on timeout,
    // validates UDIDs/ports strictly, invokes iproxy via ArgumentList, and terminates cleanly on DisposeAsync.
    [Fact]
    public async Task IosTunnelHelper_ParallelTimeout_ParsesDevices_AndDisposesIproxy()
    {
        // 1. Xcode 16+ unified properties + legacy hardwareProperties/deviceProperties JSON parsing (filters out non-iOS).
        const string MixedDevicectlJson = """
        {
          "result": {
            "devices": [
              {
                "properties": {
                  "udid": "00008130-0011223344556677",
                  "name": "Pawel iPhone 16 Pro",
                  "marketingName": "iPhone 16 Pro",
                  "transportType": "wired",
                  "platform": "iOS"
                }
              },
              {
                "identifier": "LEGACY-ID-001",
                "hardwareProperties": {
                  "udid": "00008120-AAAABBBBCCCCDDDD",
                  "marketingName": "iPad Pro",
                  "platform": "iOS"
                },
                "deviceProperties": { "name": "Studio iPad" },
                "connectionProperties": { "transportType": "usb" }
              },
              {
                "properties": {
                  "udid": "WATCH-IGNORE",
                  "name": "Apple Watch",
                  "platform": "watchOS"
                }
              }
            ]
          }
        }
        """;

        var devicectlRunner = new FakeProcessRunner((file, args, _) =>
            Task.FromResult(file == "xcrun"
                ? new ProcessCommandResult(0, MixedDevicectlJson, string.Empty)
                : new ProcessCommandResult(1, string.Empty, "unexpected")));

        DeviceProbeResult<PhysicalIosDeviceInfo> parsed = await IosTunnelHelper.ListPhysicalIosDevicesAsync(devicectlRunner);
        Assert.True(parsed.IsToolAvailable);
        Assert.Null(parsed.Warning);
        Assert.Equal(2, parsed.Items.Count);
        Assert.Equal("00008130-0011223344556677", parsed.Items[0].Udid);
        Assert.Equal("Pawel iPhone 16 Pro", parsed.Items[0].Name);
        Assert.Equal("iPhone 16 Pro", parsed.Items[0].Model);
        Assert.Equal("wired", parsed.Items[0].ConnectionType);
        Assert.Equal("00008120-AAAABBBBCCCCDDDD", parsed.Items[1].Udid);
        Assert.Equal("Studio iPad", parsed.Items[1].Name);

        // 2. Timeout on stalled devicectl falls back immediately to idevice_id -l.
        var timeoutFallbackRunner = new FakeProcessRunner(async (file, args, ct) =>
        {
            if (file == "xcrun")
            {
                await Task.Delay(TimeSpan.FromSeconds(10), ct);
                return new ProcessCommandResult(0, "{}", string.Empty);
            }

            if (file == "idevice_id")
            {
                return new ProcessCommandResult(0, "00008130-FALLBACK-USB\n", string.Empty);
            }

            return new ProcessCommandResult(1, string.Empty, "unknown");
        });

        DeviceProbeResult<PhysicalIosDeviceInfo> fallback = await IosTunnelHelper.ListPhysicalIosDevicesAsync(
            timeoutFallbackRunner,
            timeout: TimeSpan.FromMilliseconds(120));
        Assert.True(fallback.IsToolAvailable);
        Assert.Single(fallback.Items);
        Assert.Equal("00008130-FALLBACK-USB", fallback.Items[0].Udid);
        Assert.Equal("usb", fallback.Items[0].ConnectionType);

        // 3. Injection & port validation on StartIosUsbTunnelAsync.
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => IosTunnelHelper.StartIosUsbTunnelAsync(localPort: 0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => IosTunnelHelper.StartIosUsbTunnelAsync(devicePort: 70000));
        await Assert.ThrowsAsync<ArgumentException>(() => IosTunnelHelper.StartIosUsbTunnelAsync(deviceUdid: "--help"));
        await Assert.ThrowsAsync<ArgumentException>(() => IosTunnelHelper.StartIosUsbTunnelAsync(deviceUdid: "abc;rm -rf /"));

        // 4. StartIosUsbTunnelAsync passes exact libusbmuxd 2.x arguments and cancels cleanly on DisposeAsync.
        var cancelledTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var iproxyRunner = new FakeProcessRunner(async (file, args, ct) =>
        {
            try
            {
                await Task.Delay(Timeout.Infinite, ct);
            }
            catch (OperationCanceledException)
            {
                cancelledTcs.TrySetResult(true);
            }

            return new ProcessCommandResult(0, string.Empty, string.Empty);
        });

        await using (IosUsbTunnelHandle handle = await IosTunnelHelper.StartIosUsbTunnelAsync(
            localPort: 5930,
            devicePort: 5921,
            deviceUdid: "00008130-0011223344556677",
            runner: iproxyRunner))
        {
            Assert.Equal(5930, handle.LocalPort);
            Assert.Equal(5921, handle.DevicePort);
            Assert.Equal("ws://127.0.0.1:5930/", handle.Endpoint.ToString());
            Assert.False(handle.HasExited);
            Assert.Single(iproxyRunner.Invocations);
            Assert.Equal("iproxy", iproxyRunner.Invocations[0].FileName);
            Assert.Equal(["5930:5921", "-u", "00008130-0011223344556677"], iproxyRunner.Invocations[0].Args);
        }

        Assert.True(await cancelledTcs.Task.WaitAsync(TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public async Task DevicesCli_ListsPhysicalIosDevices_AndRunsTunnelIos()
    {
        var runner = new FakeProcessRunner((file, args, ct) =>
        {
            if (file == "adb")
            {
                return Task.FromResult(new ProcessCommandResult(0, "List of devices attached\nemulator-5554 device model:Pixel_8\n", string.Empty));
            }

            if (file == "xcrun" && args.Count > 0 && args[0] == "simctl")
            {
                return Task.FromResult(new ProcessCommandResult(0, "{\"devices\":{}}", string.Empty));
            }

            if (file == "xcrun" && args.Count > 0 && args[0] == "devicectl")
            {
                return Task.FromResult(new ProcessCommandResult(
                    0,
                    "{\"result\":{\"devices\":[{\"properties\":{\"udid\":\"IOS-CLI-1\",\"name\":\"Demo iPhone\",\"marketingName\":\"iPhone 16\",\"transportType\":\"usb\",\"platform\":\"iOS\"}}]}}",
                    string.Empty));
            }

            if (file == "iproxy")
            {
                return WaitUntilCanceledTunnelAsync(ct);
            }

            return Task.FromResult(new ProcessCommandResult(1, string.Empty, "not found"));
        });

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int exitJson = await Ravia.Cli.RaviaCliApp.RunAsync(["devices", "list", "--json"], stdout, stderr, runner: runner);
        Assert.Equal(0, exitJson);
        Assert.Contains("IOS-CLI-1", stdout.ToString(), StringComparison.Ordinal);
        Assert.Contains("Demo iPhone", stdout.ToString(), StringComparison.Ordinal);

        using var textOut = new StringWriter();
        using var textErr = new StringWriter();
        int exitText = await Ravia.Cli.RaviaCliApp.RunAsync(["devices", "list"], textOut, textErr, runner: runner);
        Assert.Equal(0, exitText);
        Assert.Contains("Physical iOS Devices (1):", textOut.ToString(), StringComparison.Ordinal);

        using var tunOut = new StringWriter();
        using var tunErr = new StringWriter();
        int exitTun = await Ravia.Cli.RaviaCliApp.RunAsync(
            ["devices", "tunnel-ios", "--port", "5931", "--device-port", "5921", "--udid", "IOS-CLI-1"],
            tunOut,
            tunErr,
            runner: runner);
        Assert.Equal(0, exitTun);
        Assert.Contains("ws://127.0.0.1:5931/", tunOut.ToString(), StringComparison.Ordinal);

        using var badOut = new StringWriter();
        using var badErr = new StringWriter();
        int badExit = await Ravia.Cli.RaviaCliApp.RunAsync(["devices", "tunnel-ios", "--port", "nope"], badOut, badErr, runner: runner);
        Assert.Equal(2, badExit);
    }

    [Fact]
    public async Task Round1Regressions_HeterogeneousThrottles_MidSessionThemeRedraw_AndGhostOverrideRejection()
    {
        await using DiagnosticsLoopbackRig<M4d1DiagnosticsShowcase> rig = await DiagnosticsLoopbackRig<M4d1DiagnosticsShowcase>.StartAsync(
            () => new M4d1DiagnosticsShowcase());

        // Advance initial frames BEFORE any client subscribes so mid-session subscribe observes pre-existing FullRenderCount.
        await rig.InvokeOnUiAsync(h =>
        {
            h.Root.TickCount++;
            h.Root.NotifyExternalChange();
            _ = h.StepFrame();
        });

        await using RaviaRemoteDriver fastClient = await RaviaRemoteDriver.ConnectAsync(rig.Endpoint);
        await using RaviaRemoteDriver slowClient = await RaviaRemoteDriver.ConnectAsync(rig.Endpoint);

        // Step one frame after attaching (so SetDiagnosticsAttached's one-time dirty flush completes BEFORE subscribing).
        await rig.InvokeOnUiAsync(h =>
        {
            h.Root.TickCount++;
            h.Root.NotifyExternalChange();
            _ = h.StepFrame();
        });

        long fastTreeVer = -1;
        long slowTreeVer = -1;
        var slowFinalTcs = new TaskCompletionSource<DiagnosticsFrameUpdatedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fastFirstTcs = new TaskCompletionSource<DiagnosticsFrameUpdatedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var slowFirstTcs = new TaskCompletionSource<DiagnosticsFrameUpdatedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);

        fastClient.FrameUpdated += e =>
        {
            Volatile.Write(ref fastTreeVer, e.TreeVersion);
            fastFirstTcs.TrySetResult(e);
        };
        slowClient.FrameUpdated += e =>
        {
            Volatile.Write(ref slowTreeVer, e.TreeVersion);
            slowFirstTcs.TrySetResult(e);
            if (e.FullRenderCount >= 5)
            {
                slowFinalTcs.TrySetResult(e);
            }
        };

        await fastClient.SubscribeEventsAsync(new DiagnosticsSubscribeOptions { Events = ["frameUpdated"], FrameThrottleMs = 16 });
        await slowClient.SubscribeEventsAsync(new DiagnosticsSubscribeOptions { Events = ["frameUpdated"], FrameThrottleMs = 180 });

        // 1. Mid-session O(1) cached theme redraw immediately after subscribing MUST NOT spuriously bump TreeVersion.
        await fastClient.SetThemeAsync(RaviaThemeMode.Light);
        DiagnosticsFrameUpdatedEvent themeFast = await fastFirstTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        DiagnosticsFrameUpdatedEvent themeSlow = await slowFirstTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(themeFast.TreeVersion, themeSlow.TreeVersion);
        Assert.True(themeFast.CachedRedrawCount >= 1);

        // 2. Render two quick frames within slowClient's 180 ms throttle window, then go idle:
        // slowClient MUST still receive the final settled frame (FullRenderCount >= 4) instead of dropping it!
        await Task.Delay(25);
        await rig.InvokeOnUiAsync(h =>
        {
            h.Root.TickCount++;
            h.Root.NotifyExternalChange();
            _ = h.StepFrame();
        });
        await Task.Delay(25);
        await rig.InvokeOnUiAsync(h =>
        {
            h.Root.TickCount++;
            h.Root.NotifyExternalChange();
            _ = h.StepFrame();
        });

        DiagnosticsFrameUpdatedEvent slowFinal = await slowFinalTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(slowFinal.TreeVersion > themeSlow.TreeVersion);
        Assert.False(slowFinal.IsDirty);

        // 3. Reject setStyleOverride for an unmounted / non-existent (ComponentId, StableKey) so ghost overrides cannot leak.
        var unmountedTarget = new UiTarget(UiTargetKind.Element, NodeIndex: 9999u, ComponentId: 9999u, StableKey: 8888u);
        await Assert.ThrowsAsync<RaviaAssertionException>(() =>
            fastClient.SetStyleOverrideAsync(unmountedTarget, new StyleOverridePatch { Opacity = 0.5f }));
        Assert.Empty(await fastClient.ListActiveOverridesAsync());
    }

    [Fact]
    public async Task Round2Regressions_MidBurstClientDisconnect_DeferredThrottleBursts_AndRunnerExitCode()
    {
        await using DiagnosticsLoopbackRig<M4d1DiagnosticsShowcase> rig = await DiagnosticsLoopbackRig<M4d1DiagnosticsShowcase>.StartAsync(
            () => new M4d1DiagnosticsShowcase());

        RaviaRemoteDriver transientClient = await RaviaRemoteDriver.ConnectAsync(rig.Endpoint);
        await using RaviaRemoteDriver survivorClient = await RaviaRemoteDriver.ConnectAsync(rig.Endpoint);

        await transientClient.SubscribeEventsAsync(new DiagnosticsSubscribeOptions { Events = ["frameUpdated"], FrameThrottleMs = 16 });
        await survivorClient.SubscribeEventsAsync(new DiagnosticsSubscribeOptions { Events = ["frameUpdated"], FrameThrottleMs = 45 });

        long lastSurvivorFullRender = 0;
        var finalReceived = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        survivorClient.FrameUpdated += e =>
        {
            Volatile.Write(ref lastSurvivorFullRender, e.FullRenderCount);
            if (e.FullRenderCount >= 12)
            {
                finalReceived.TrySetResult(e.FullRenderCount);
            }
        };

        // Trigger a burst across deferred throttle timeouts while disconnecting transientClient mid-stream.
        for (int i = 0; i < 12; i++)
        {
            if (i == 4)
            {
                await transientClient.DisposeAsync();
            }

            await rig.InvokeOnUiAsync(h =>
            {
                h.Root.TickCount++;
                h.Root.NotifyExternalChange();
                _ = h.StepFrame();
            });

            await Task.Delay(i % 3 == 0 ? 55 : 10);
        }

        long settledFullRender = await finalReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(settledFullRender >= 12);
        Assert.True(Volatile.Read(ref lastSurvivorFullRender) >= 12);

        // Verify IosUsbTunnelHandle.WaitForExitAsync preserves non-zero exit code from custom IProcessCommandRunner.
        var tunnelExitTcs = new TaskCompletionSource<ProcessCommandResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var failRunner = new FakeProcessRunner((exe, args, ct) =>
        {
            if (exe == "iproxy")
            {
                return tunnelExitTcs.Task;
            }

            return Task.FromResult(new ProcessCommandResult(1, "", ""));
        });
        await using IosUsbTunnelHandle handle = await IosTunnelHelper.StartIosUsbTunnelAsync(
            localPort: 5944,
            devicePort: 5921,
            runner: failRunner);
        tunnelExitTcs.SetResult(new ProcessCommandResult(ExitCode: 42, StandardOutput: "", StandardError: "usbmuxd disconnected"));
        int exitCode = await handle.WaitForExitAsync();
        Assert.Equal(42, exitCode);
    }

    [Fact]
    public async Task CodeReviewRegressions_RpcChainIsolatesUnexpectedWorkFaults_AndInjectedTunnelRejectsImmediateCleanExit()
    {
        // 1. ClientSession.RunChainedAsync must isolate unexpected exceptions from prior RPC work
        // so subsequent queued RPCs on the same session still execute.
        using var tcp = new TcpClient();
        using WebSocket ws = WebSocket.CreateFromStream(
            Stream.Null,
            isServer: true,
            subProtocol: null,
            keepAliveInterval: Timeout.InfiniteTimeSpan);
        using var session = new RaviaDiagnosticsAgent.ClientSession(tcp, ws, CancellationToken.None);

        int ranAfterFault = 0;
        session.EnqueueRpc(1, _ => Task.FromException(new InvalidOperationException("simulated unexpected RPC fault")));
        session.EnqueueRpc(2, _ =>
        {
            Interlocked.Increment(ref ranAfterFault);
            return Task.CompletedTask;
        });

        await session.AwaitInFlightAsync();
        Assert.Equal(1, Volatile.Read(ref ranAfterFault));

        // 2. StartIosUsbTunnelAsync with an injected runner must reject an immediate clean exit (exit code 0),
        // matching the native-process branch's contract that a healthy iproxy tunnel stays running.
        var immediateCleanExitRunner = new FakeProcessRunner((exe, _, _) =>
            Task.FromResult(new ProcessCommandResult(0, "exited cleanly", string.Empty)));
        InvalidOperationException cleanEx = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            IosTunnelHelper.StartIosUsbTunnelAsync(localPort: 5945, devicePort: 5921, runner: immediateCleanExitRunner));
        Assert.Contains("exited immediately with code 0", cleanEx.Message, StringComparison.Ordinal);

        var immediateErrorExitRunner = new FakeProcessRunner((exe, _, _) =>
            Task.FromResult(new ProcessCommandResult(1, string.Empty, "address already in use")));
        InvalidOperationException errEx = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            IosTunnelHelper.StartIosUsbTunnelAsync(localPort: 5946, devicePort: 5921, runner: immediateErrorExitRunner));
        Assert.Contains("exited immediately with code 1", errEx.Message, StringComparison.Ordinal);
        Assert.Contains("address already in use", errEx.Message, StringComparison.Ordinal);
    }

    private static async Task<ProcessCommandResult> WaitUntilCanceledTunnelAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Expected when IosUsbTunnelHandle is disposed.
        }

        return new ProcessCommandResult(0, string.Empty, string.Empty);
    }
}
