using Acme.Scanner;
using Community.Acme;
using Ravia;
using Ravia.Bridge;
using Ravia.Host;

namespace Acme.ExternalConsumer;

internal static class ScannerConsumerScenarios
{
    private sealed class ScannerDashboardRoot : RaviaComponent
    {
        private static readonly RaviaCallbackDelegate<string> s_onScanned =
            static (owner, payload) => ((ScannerDashboardRoot)owner).HandleScanned(payload);

        private readonly List<string> _orderLog;

        public ScannerDashboardRoot(IBarcodeScannerService? scanner, List<string> orderLog)
        {
            Scanner = scanner;
            _orderLog = orderLog;
            _orderLog.Add($"root-ctor:{scanner?.GetType().Name ?? "null"}");
        }

        public IBarcodeScannerService? Scanner { get; }
        public BarcodeScannerPreview? FirstPreview { get; private set; }
        public BarcodeScannerPreview? SecondPreview { get; private set; }
        public List<string> ReceivedPayloads { get; } = new();
        public ScannerPreviewProps Props { get; set; } = new(0, false, "Scan");
        public bool ShowFirst { get; set; } = true;
        public bool ShowSecond { get; set; }
        public bool HideFirst { get; set; }

        public void TriggerRerender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default with { Width = Dimension.Px(480f), Height = Dimension.Px(320f) });

            if (ShowFirst)
            {
                if (!b.TryGetChild(selfId, callSiteId: 1u, stableKey: 1u, out BarcodeScannerPreview? first, out ComponentId id1))
                {
                    first = new BarcodeScannerPreview();
                    id1 = b.MountChild(selfId, callSiteId: 1u, stableKey: 1u, first);
                }

                FirstPreview = first;
                first.Props = Props;
                first.Hidden = HideFirst;
                first.OnScanned = new RaviaCallback<string>(this, s_onScanned);
                b.RenderChild(first, id1, paramsChanged: true);
            }

            if (ShowSecond)
            {
                if (!b.TryGetChild(selfId, callSiteId: 2u, stableKey: 2u, out BarcodeScannerPreview? second, out ComponentId id2))
                {
                    second = new BarcodeScannerPreview();
                    id2 = b.MountChild(selfId, callSiteId: 2u, stableKey: 2u, second);
                }

                SecondPreview = second;
                second.Props = Props;
                second.Hidden = false;
                second.OnScanned = new RaviaCallback<string>(this, s_onScanned);
                b.RenderChild(second, id2, paramsChanged: true);
            }

            b.CloseCol();
        }

        private void HandleScanned(string payload) => ReceivedPayloads.Add(payload);
    }

    public static async Task RunAllAsync()
    {
        await RunInMemoryAndZeroGcScenarioAsync();
        await RunAppleAdapterAndTwoWindowIsolationAsync();
        await RunLinuxReplacementAndOfficialStubsAsync();
        await RunPrecedenceOverrideAndFailureStatesAsync();
    }

    private static async Task RunInMemoryAndZeroGcScenarioAsync()
    {
        var orderLog = new List<string>();
        var adapters = new List<InMemoryScannerPreviewAdapter>();
        var inMemoryService = new InMemoryBarcodeScannerService(fixedResult: "SKU-MEM-42");
        ScannerDashboardRoot? root = null;

        RaviaAppConfiguration cfg = RaviaAppBuilder.Create()
            .UseWindowTitle("InMemory Scanner")
            .UseInMemoryBarcodeScanner(inMemoryService, adapter =>
            {
                // Enqueue a synchronous frame-1 scan right at creation to prove post-RenderChild drain
                // never strands frame-1 events (D-EXT-4 / MF2).
                adapter.SimulateNativeScan("FRAME1-SYNC-SCAN");
                adapters.Add(adapter);
            })
            .UseRoot(sp =>
            {
                root = new ScannerDashboardRoot(sp.GetService(typeof(IBarcodeScannerService)) as IBarcodeScannerService, orderLog);
                return root;
            })
            .BuildConfiguration();

        using var hostCtx = new ConsumerHostContext(generation: 10, osContext: null);
        using var extTex = new ExternalTextureHost(hostCtx.TryPostMainThreadAction);
        hostCtx.AttachExternalTextures(extTex);
        using var bridge = new RaviaBridgeServices();
        var pluginDisposables = new List<IDisposable>();
        _ = cfg.ApplyToHost(hostCtx, bridge, extTex, pluginDisposables);

        IRaviaScene scene = ComponentSceneFactory.CreateDeferred(cfg);
        var overlay = new RecordingOverlayBackend();
        using var nativeHosts = new NativeHostManager(overlay);
        scene.AttachBridge(bridge);
        scene.AttachNativeHostManager(nativeHosts);
        ComponentSceneFactory.MountDeferredRootIfPending(scene);

        AssertEx.NotNull(root, "InMemory root mounted");
        AssertEx.Equal("SKU-MEM-42", await root.Scanner!.ScanAsync(CancellationToken.None), "InMemory ScanAsync result");

        // Verify concurrent manual scans fail explicitly instead of orphaning the first pending scan.
        inMemoryService.RequireManualCompletion = true;
        ValueTask<string> pendingScan = inMemoryService.ScanAsync(CancellationToken.None);
        bool threwConcurrent = false;
        try
        {
            _ = await inMemoryService.ScanAsync(CancellationToken.None);
        }
        catch (InvalidOperationException)
        {
            threwConcurrent = true;
        }

        AssertEx.True(threwConcurrent, "Concurrent manual scan must fail explicitly without orphaning first scan");
        AssertEx.True(inMemoryService.CompletePendingScan("SKU-MANUAL-OK"), "First manual scan still completable");
        AssertEx.Equal("SKU-MANUAL-OK", await pendingScan, "First manual scan received payload");
        inMemoryService.RequireManualCompletion = false;

        using var arena = new FrameArena();
        var loop = new FrameLoopController(scene, arena, new StubFrameRenderer(RaviaRendererInfo.DefaultHardware), ViewportMetrics.FromLogical(480f, 320f, 1f));

        // Frame 1: adapter created and frame-1 synchronous scan drained immediately after RenderChild.
        _ = loop.StepIfDirty();
        AssertEx.Equal(1, adapters.Count, "Single preview adapter created");
        AssertEx.Equal(1, root.ReceivedPayloads.Count, "Frame-1 scan drained immediately");
        AssertEx.Equal("FRAME1-SYNC-SCAN", root.ReceivedPayloads[0], "Frame-1 scan payload");

        // Coalesced multi-wakeup delivery: enqueue 3 scans before stepping -> exact-once delivery for all 3.
        InMemoryScannerPreviewAdapter adapter = adapters[0];
        adapter.SimulateNativeScan("COALESCED-1");
        adapter.SimulateNativeScan("COALESCED-2");
        adapter.SimulateNativeScan("COALESCED-3");
        _ = loop.StepIfDirty();
        AssertEx.Equal(4, root.ReceivedPayloads.Count, "All coalesced scans delivered exactly once");
        AssertEx.Equal("COALESCED-1", root.ReceivedPayloads[1], "Coalesced scan 1");
        AssertEx.Equal("COALESCED-2", root.ReceivedPayloads[2], "Coalesced scan 2");
        AssertEx.Equal("COALESCED-3", root.ReceivedPayloads[3], "Coalesced scan 3");

        // Ring buffer drop-oldest overflow (> 16 queued without stepping).
        for (int i = 0; i < 20; i++)
        {
            adapter.SimulateNativeScan($"BURST-{i}");
        }

        AssertEx.Equal(4, adapter.DroppedResultCount, "Fixed 16-slot ring drops oldest 4 of 20");
        _ = loop.StepIfDirty();
        AssertEx.Equal(20, root.ReceivedPayloads.Count, "16 surviving burst items drained");
        AssertEx.Equal("BURST-4", root.ReceivedPayloads[4], "Oldest surviving item is BURST-4");
        AssertEx.Equal("BURST-19", root.ReceivedPayloads[^1], "Newest item is BURST-19");

        // Warm, then 1,000 steady-state frames with equal props -> 0 duplicate SDK writes & 0 B GC (MF2 + MF5).
        for (int i = 0; i < 4; i++)
        {
            loop.MarkDirty();
            _ = loop.StepIfDirty();
        }

        int writesBefore = adapter.PropsWriteCount;
        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            loop.MarkDirty();
            _ = loop.StepIfDirty();
        }

        long gcDelta = GC.GetAllocatedBytesForCurrentThread() - gcBefore;
        AssertEx.Equal(writesBefore, adapter.PropsWriteCount, "0 duplicate SDK prop writes over 1,000 equal frames");
        AssertEx.Equal(0L, gcDelta, "BarcodeScannerPreview steady-state GC delta must be 0 B");

        // Unmounting preview detaches and disposes the owned adapter once (zero double-release on teardown).
        root.ShowFirst = false;
        root.TriggerRerender();
        _ = loop.StepIfDirty();
        AssertEx.Equal(1, adapter.DisposeCount, "InMemory preview adapter disposed once on unmount");

        scene.UnmountScene();
        nativeHosts.Dispose();
        RaviaApp.DisposePluginsReverse(pluginDisposables);
        AssertEx.Equal(1, adapter.DisposeCount, "InMemory preview adapter not double-disposed on teardown");
    }

    private static async Task RunAppleAdapterAndTwoWindowIsolationAsync()
    {
        // Parameterless construction required by D5 / RAVPLG006.
        using var parameterlessPlugin = new AppleScannerPlugin();
        AssertEx.True(!parameterlessPlugin.IsDisposed, "Parameterless AppleScannerPlugin constructed");

        // Window A (generation 101) & Window B (generation 102).
        var adaptersA = new List<AppleScannerPreviewAdapter>();
        AppleBarcodeScannerService? serviceA = null;
        var logA = new List<string>();
        ScannerDashboardRoot? rootA = null;

        RaviaAppConfiguration cfgA = RaviaAppBuilder.Create()
            .UsePlugin(new AppleScannerPlugin(s => serviceA = s, a => adaptersA.Add(a)))
            .UseRoot(sp =>
            {
                rootA = new ScannerDashboardRoot(sp.GetService(typeof(IBarcodeScannerService)) as IBarcodeScannerService, logA);
                return rootA;
            })
            .BuildConfiguration();

        var adaptersB = new List<AppleScannerPreviewAdapter>();
        AppleBarcodeScannerService? serviceB = null;
        var logB = new List<string>();
        ScannerDashboardRoot? rootB = null;

        RaviaAppConfiguration cfgB = RaviaAppBuilder.Create()
            .UsePlugin(new AppleScannerPlugin(s => serviceB = s, a => adaptersB.Add(a)))
            .UseRoot(sp =>
            {
                rootB = new ScannerDashboardRoot(sp.GetService(typeof(IBarcodeScannerService)) as IBarcodeScannerService, logB);
                return rootB;
            })
            .BuildConfiguration();

        using var hostA = new ConsumerHostContext(101, new StubMacContext((nint)0xAA10, (nint)0xBB10, 101));
        using var hostB = new ConsumerHostContext(102, new StubMacContext((nint)0xAA20, (nint)0xBB20, 102));
        using var extA = new ExternalTextureHost(hostA.TryPostMainThreadAction);
        using var extB = new ExternalTextureHost(hostB.TryPostMainThreadAction);
        hostA.AttachExternalTextures(extA);
        hostB.AttachExternalTextures(extB);

        using var bridgeA = new RaviaBridgeServices();
        using var bridgeB = new RaviaBridgeServices();
        var disposablesA = new List<IDisposable>();
        var disposablesB = new List<IDisposable>();

        _ = cfgA.ApplyToHost(hostA, bridgeA, extA, disposablesA);
        _ = cfgB.ApplyToHost(hostB, bridgeB, extB, disposablesB);

        IRaviaScene sceneA = ComponentSceneFactory.CreateDeferred(cfgA);
        IRaviaScene sceneB = ComponentSceneFactory.CreateDeferred(cfgB);
        var overlayA = new RecordingOverlayBackend();
        var overlayB = new RecordingOverlayBackend();
        using var nativeHostsA = new NativeHostManager(overlayA);
        using var nativeHostsB = new NativeHostManager(overlayB);
        sceneA.AttachBridge(bridgeA);
        sceneA.AttachNativeHostManager(nativeHostsA);
        sceneB.AttachBridge(bridgeB);
        sceneB.AttachNativeHostManager(nativeHostsB);
        ComponentSceneFactory.MountDeferredRootIfPending(sceneA);
        ComponentSceneFactory.MountDeferredRootIfPending(sceneB);

        AssertEx.NotNull(serviceA, "Window A Apple service created");
        AssertEx.NotNull(serviceB, "Window B Apple service created");
        AssertEx.Equal(101L, serviceA.BoundWindowGeneration, "Window A generation");
        AssertEx.Equal(102L, serviceB.BoundWindowGeneration, "Window B generation");

        // Live scan on Window A succeeds (deterministic queue wait instead of sleep).
        ValueTask<string> scanA1 = serviceA.ScanAsync(CancellationToken.None);
        await hostA.WaitForQueuedActionAsync(TimeSpan.FromSeconds(2));
        AssertEx.Equal(1, hostA.Drain(), "Window A UI action drained");
        AssertEx.Equal("ACME-APPLE-GEN-101", await scanA1, "Window A scan result");

        // Mount previews on both windows; verify dual mount distinct instances & hide/unhide on Window B.
        using var arenaA = new FrameArena();
        using var arenaB = new FrameArena();
        var loopA = new FrameLoopController(sceneA, arenaA, new StubFrameRenderer(RaviaRendererInfo.DefaultHardware), ViewportMetrics.FromLogical(480f, 320f, 1f));
        var loopB = new FrameLoopController(sceneB, arenaB, new StubFrameRenderer(RaviaRendererInfo.DefaultHardware), ViewportMetrics.FromLogical(480f, 320f, 1f));

        _ = loopA.StepIfDirty();
        _ = loopB.StepIfDirty();
        AssertEx.Equal(1, adaptersA.Count, "Window A preview mounted");
        AssertEx.Equal(1, adaptersB.Count, "Window B preview mounted");

        // Late callback from Window A closing BEFORE drain must cancel cleanly and never bleed into Window B (MF2).
        ValueTask<string> lateScanA = serviceA.ScanAsync(CancellationToken.None);
        await hostA.WaitForQueuedActionAsync(TimeSpan.FromSeconds(2));
        hostA.RequestClose(clearQueue: false);
        AssertEx.Equal(1, hostA.Drain(executeEvenIfClosed: true), "Late callback was genuinely queued before Window A closed");

        bool lateCanceled = false;
        try
        {
            _ = await lateScanA;
        }
        catch (OperationCanceledException)
        {
            lateCanceled = true;
        }

        AssertEx.True(lateCanceled, "Late Window A callback after close must cancel");
        AssertEx.Equal(ScannerState.Disconnected, serviceA.State, "Closed Window A service transitions to Disconnected");
        AssertEx.True(!adaptersA[0].TryEmitNativeScan("LATE-A", 101), "Closed Window A preview rejects native scan");

        // Window B stays completely healthy and rejects cross-generation (101) callbacks while accepting gen 102.
        AssertEx.Equal(ScannerState.Ready, serviceB.State, "Window B remains Ready after Window A closes");
        AssertEx.True(!adaptersB[0].TryEmitNativeScan("WRONG-GEN-101", 101), "Window B rejects stale gen 101 callback");
        AssertEx.True(adaptersB[0].TryEmitNativeScan("LIVE-GEN-102", 102), "Window B accepts gen 102 callback");
        _ = loopB.StepIfDirty();
        AssertEx.Equal(1, rootB!.ReceivedPayloads.Count, "Window B received only its own gen 102 scan");
        AssertEx.Equal("LIVE-GEN-102", rootB.ReceivedPayloads[0], "Window B payload");

        ValueTask<string> scanB = serviceB.ScanAsync(CancellationToken.None);
        await hostB.WaitForQueuedActionAsync(TimeSpan.FromSeconds(2));
        AssertEx.Equal(1, hostB.Drain(), "Window B UI action drained");
        AssertEx.Equal("ACME-APPLE-GEN-102", await scanB, "Window B scan result");

        // Dual preview mount gets distinct adapter instances; Hide preserves without disposal.
        rootB.ShowSecond = true;
        rootB.TriggerRerender();
        _ = loopB.StepIfDirty();
        AssertEx.Equal(2, adaptersB.Count, "Second mount creates distinct adapter");
        AssertEx.True(!ReferenceEquals(adaptersB[0], adaptersB[1]), "Dual mounts must not share adapter");

        rootB.HideFirst = true;
        rootB.TriggerRerender();
        _ = loopB.StepIfDirty();
        AssertEx.Equal(0, adaptersB[0].DisposeCount, "Hidden suspends without disposing adapter");

        rootB.HideFirst = false;
        rootB.Props = new ScannerPreviewProps(1, true, "TorchOn");
        rootB.TriggerRerender();
        _ = loopB.StepIfDirty();
        AssertEx.Equal(new ScannerPreviewProps(1, true, "TorchOn"), adaptersB[0].LastProps, "Unhide applies updated props");

        sceneA.UnmountScene();
        sceneB.UnmountScene();
        nativeHostsA.Dispose();
        nativeHostsB.Dispose();
        RaviaApp.DisposePluginsReverse(disposablesA);
        RaviaApp.DisposePluginsReverse(disposablesB);
        AssertEx.Equal(1, adaptersA[0].DisposeCount, "Window A adapter disposed once");
        AssertEx.Equal(1, adaptersB[0].DisposeCount, "Window B adapter 0 disposed once");
        AssertEx.Equal(1, adaptersB[1].DisposeCount, "Window B adapter 1 disposed once");

        // Verify AppleBarcodeScannerService.Dispose() cancels an in-flight scan immediately while the host window remains open,
        // and HostWindowLifecycleEvent.Closing blocks subsequent ScanAsync calls immediately.
        using (var openHost = new ConsumerHostContext(103, new StubMacContext((nint)0xAA30, (nint)0xBB30, 103)))
        {
            var enteredHook = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var applePending = new AppleBarcodeScannerService(openHost)
            {
                BeforeMainThreadPostAsync = async ct =>
                {
                    _ = enteredHook.TrySetResult();
                    await Task.Delay(Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
                },
            };

            ValueTask<string> pendingAppleScan = applePending.ScanAsync(CancellationToken.None);
            await enteredHook.Task.WaitAsync(TimeSpan.FromSeconds(2));
            applePending.Dispose();

            bool appleDisposeCanceled = false;
            try
            {
                _ = await pendingAppleScan;
            }
            catch (OperationCanceledException)
            {
                appleDisposeCanceled = true;
            }

            AssertEx.True(appleDisposeCanceled, "Disposing AppleBarcodeScannerService must cancel pending ScanAsync immediately");
            AssertEx.Equal(ScannerState.Disconnected, applePending.State, "Disposed Apple scanner is Disconnected");

            using var closingService = new AppleBarcodeScannerService(openHost);
            AssertEx.True(openHost.Lifecycle.Publish(HostWindowLifecycleEvent.Closing), "Published Closing lifecycle event");
            AssertEx.Equal(ScannerState.Disconnected, closingService.State, "Closing transitions Apple scanner to Disconnected");
            bool closingBlocked = false;
            try
            {
                _ = await closingService.ScanAsync(CancellationToken.None);
            }
            catch (OperationCanceledException)
            {
                closingBlocked = true;
            }

            AssertEx.True(closingBlocked, "Closing must block new Apple ScanAsync calls");
        }
    }

    private static async Task RunLinuxReplacementAndOfficialStubsAsync()
    {
        // 1. Linux Wayland service-only replacement (SupportsNativeViewEmbedding == false -> portable fallback, 0 B GC).
        var logWayland = new List<string>();
        ScannerDashboardRoot? waylandRoot = null;
        var linuxPlugin = new LinuxScannerPlugin();

        RaviaAppConfiguration linuxCfg = RaviaAppBuilder.Create()
            .UsePlugin(linuxPlugin)
            .UseRoot(sp =>
            {
                waylandRoot = new ScannerDashboardRoot(sp.GetService(typeof(IBarcodeScannerService)) as IBarcodeScannerService, logWayland);
                return waylandRoot;
            })
            .BuildConfiguration();

        using var waylandHost = new ConsumerHostContext(
            201,
            new StubLinuxContext(LinuxDisplayBackend.Wayland, (nint)0x5001, (nint)0x6001, 201, supportsNativeViewEmbedding: false));
        using var waylandExt = new ExternalTextureHost(waylandHost.TryPostMainThreadAction);
        using var waylandBridge = new RaviaBridgeServices();
        var waylandDisposables = new List<IDisposable>();
        _ = linuxCfg.ApplyToHost(waylandHost, waylandBridge, waylandExt, waylandDisposables);

        IRaviaScene waylandScene = ComponentSceneFactory.CreateDeferred(linuxCfg);
        var overlay = new RecordingOverlayBackend();
        using var nativeHosts = new NativeHostManager(overlay);
        waylandScene.AttachBridge(waylandBridge);
        waylandScene.AttachNativeHostManager(nativeHosts);
        ComponentSceneFactory.MountDeferredRootIfPending(waylandScene);

        AssertEx.NotNull(waylandRoot, "Wayland root mounted");
        AssertEx.Equal(ScannerState.Ready, waylandRoot.Scanner!.State, "Wayland Linux service is Ready");
        ValueTask<string> waylandScan = waylandRoot.Scanner.ScanAsync(CancellationToken.None);
        await waylandHost.WaitForQueuedActionAsync(TimeSpan.FromSeconds(2));
        AssertEx.Equal(1, waylandHost.Drain(), "Wayland UI action drained");
        string waylandCode = await waylandScan;
        AssertEx.True(waylandCode.StartsWith("COMMUNITY-LINUX-Wayland-GEN-201", StringComparison.Ordinal), "Wayland scan payload");

        using var arena = new FrameArena();
        var loop = new FrameLoopController(waylandScene, arena, new StubFrameRenderer(RaviaRendererInfo.DefaultHardware), ViewportMetrics.FromLogical(480f, 320f, 1f));
        _ = loop.StepIfDirty();
        AssertEx.NotNull(waylandRoot.FirstPreview, "Wayland preview mounted");
        AssertEx.True(!waylandRoot.FirstPreview.IsNativePreviewActive, "Service-only Linux plugin must NOT register native preview");
        AssertEx.True(waylandRoot.FirstPreview.IsPortableFallbackActive, "BarcodeScannerPreview renders portable fallback on Linux");
        AssertEx.Equal(0, overlay.AttachCount, "Zero native overlays attached on service-only Linux adapter");

        // Warm & assert 0 B steady-state GC on portable fallback too.
        for (int i = 0; i < 4; i++)
        {
            loop.MarkDirty();
            _ = loop.StepIfDirty();
        }

        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            loop.MarkDirty();
            _ = loop.StepIfDirty();
        }

        AssertEx.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - gcBefore, "Portable fallback GC delta == 0 B");

        waylandScene.UnmountScene();
        RaviaApp.DisposePluginsReverse(waylandDisposables);
        AssertEx.True(linuxPlugin.IsDisposed, "LinuxScannerPlugin disposed on shutdown");

        // 2. Linux X11 non-dereferenced Window XID check.
        using var x11Host = new ConsumerHostContext(
            202,
            new StubLinuxContext(LinuxDisplayBackend.X11, (nint)0x00123456, (nint)0x7001, 202, supportsNativeViewEmbedding: true));
        using var x11Ext = new ExternalTextureHost(x11Host.TryPostMainThreadAction);
        using var x11Bridge = new RaviaBridgeServices();
        var x11Disposables = new List<IDisposable>();
        RaviaAppConfiguration x11Cfg = RaviaAppBuilder.Create().UsePlugin(new LinuxScannerPlugin()).BuildConfiguration();
        _ = x11Cfg.ApplyToHost(x11Host, x11Bridge, x11Ext, x11Disposables);
        AssertEx.True(x11Bridge.TryGetService<IBarcodeScannerService>(out IBarcodeScannerService? x11Scanner), "X11 scanner registered");
        ValueTask<string> x11Scan = x11Scanner!.ScanAsync(CancellationToken.None);
        await x11Host.WaitForQueuedActionAsync(TimeSpan.FromSeconds(2));
        AssertEx.Equal(1, x11Host.Drain(), "X11 UI action drained");
        AssertEx.True((await x11Scan).Contains("X11-GEN-202", StringComparison.Ordinal), "X11 scan succeeded without dereferencing XID");
        RaviaApp.DisposePluginsReverse(x11Disposables);

        // 3. Official Windows & Android stub plugins construct parameterlessly and execute under NativeAOT.
        using var winHost = new ConsumerHostContext(301, new StubWindowsContext((nint)0x1234, (nint)0x5678, 301));
        using var winExt = new ExternalTextureHost(winHost.TryPostMainThreadAction);
        using var winBridge = new RaviaBridgeServices();
        var winDisposables = new List<IDisposable>();
        RaviaAppConfiguration winCfg = RaviaAppBuilder.Create().UsePlugin(new WindowsScannerPlugin()).BuildConfiguration();
        _ = winCfg.ApplyToHost(winHost, winBridge, winExt, winDisposables);
        AssertEx.True(winBridge.TryGetService<IBarcodeScannerService>(out IBarcodeScannerService? winScanner), "Windows scanner registered");
        ValueTask<string> winScan = winScanner!.ScanAsync(CancellationToken.None);
        await winHost.WaitForQueuedActionAsync(TimeSpan.FromSeconds(2));
        AssertEx.Equal(1, winHost.Drain(), "Windows UI action drained");
        AssertEx.Equal("ACME-WIN-GEN-301", await winScan, "Windows scan result");

        // Verify WindowsBarcodeScannerService honors cancellation while queued on the main thread.
        using (var cancelWinCts = new CancellationTokenSource())
        {
            ValueTask<string> queuedWinScan = winScanner.ScanAsync(cancelWinCts.Token);
            await winHost.WaitForQueuedActionAsync(TimeSpan.FromSeconds(2));
            cancelWinCts.Cancel();
            bool winQueuedCanceled = false;
            try
            {
                _ = await queuedWinScan;
            }
            catch (OperationCanceledException)
            {
                winQueuedCanceled = true;
            }

            AssertEx.True(winQueuedCanceled, "WindowsBarcodeScannerService must cancel promptly while queued");
            _ = winHost.Drain();
        }

        RaviaApp.DisposePluginsReverse(winDisposables);

        using var andHost = new ConsumerHostContext(401, osContext: null);
        using var andExt = new ExternalTextureHost(andHost.TryPostMainThreadAction);
        using var andBridge = new RaviaBridgeServices();
        var andDisposables = new List<IDisposable>();
        RaviaAppConfiguration andCfg = RaviaAppBuilder.Create().UsePlugin(new AndroidScannerPlugin()).BuildConfiguration();
        _ = andCfg.ApplyToHost(andHost, andBridge, andExt, andDisposables);
        AssertEx.True(andBridge.TryGetService<IBarcodeScannerService>(out IBarcodeScannerService? andScanner), "Android scanner registered");
        AssertEx.Equal("ACME-ANDROID-001", await andScanner!.ScanAsync(CancellationToken.None), "Android scan result");

        // Verify post-dispose AndroidBarcodeScannerService.ScanAsync on an active host returns canceled cleanly.
        ((IDisposable)andScanner).Dispose();
        AssertEx.Equal(ScannerState.Disconnected, andScanner.State, "Disposed Android scanner is Disconnected");
        bool androidPostDisposeCanceled = false;
        try
        {
            _ = await andScanner.ScanAsync(CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            androidPostDisposeCanceled = true;
        }

        AssertEx.True(androidPostDisposeCanceled, "Disposed Android scanner must return canceled ValueTask on active host");
        RaviaApp.DisposePluginsReverse(andDisposables);
    }

    private static async Task RunPrecedenceOverrideAndFailureStatesAsync()
    {
        // 1. Precedence: app default -> AppleScannerPlugin -> ReplaceBridgeService<IBarcodeScannerService> -> eager root,
        //    WITHOUT clobbering AppleScannerPlugin's NativeView preview factory (MF3).
        var orderLog = new List<string>();
        var createdAdapters = new List<AppleScannerPreviewAdapter>();
        ScannerDashboardRoot? eagerRoot = null;

        RaviaAppConfiguration overrideCfg = RaviaAppBuilder.Create()
            .ConfigureBridge((bridge, _) =>
            {
                orderLog.Add("app-default");
                bridge.RegisterOrUpdateDefault<IBarcodeScannerService>(
                    static () => new InMemoryBarcodeScannerService("SKU-APP-DEFAULT"),
                    ownsLifetime: false);
            })
            .UsePlugin(new AppleScannerPlugin(
                onServiceCreated: _ => orderLog.Add("apple-service-created"),
                onAdapterCreated: adapter => createdAdapters.Add(adapter)))
            .ReplaceBridgeService<IBarcodeScannerService>(_ =>
            {
                orderLog.Add("override-factory");
                return new InMemoryBarcodeScannerService("SKU-OVERRIDE-99");
            })
            .UseRoot(sp =>
            {
                eagerRoot = new ScannerDashboardRoot(sp.GetService(typeof(IBarcodeScannerService)) as IBarcodeScannerService, orderLog);
                return eagerRoot;
            })
            .BuildConfiguration();

        using var hostCtx = new ConsumerHostContext(501, new StubMacContext((nint)0xEE01, (nint)0xFF01, 501));
        using var extTex = new ExternalTextureHost(hostCtx.TryPostMainThreadAction);
        using var bridge = new RaviaBridgeServices();
        var disposables = new List<IDisposable>();
        _ = overrideCfg.ApplyToHost(hostCtx, bridge, extTex, disposables);

        IRaviaScene scene = ComponentSceneFactory.CreateDeferred(overrideCfg);
        var overlay = new RecordingOverlayBackend();
        using var nativeHosts = new NativeHostManager(overlay);
        scene.AttachBridge(bridge);
        scene.AttachNativeHostManager(nativeHosts);
        ComponentSceneFactory.MountDeferredRootIfPending(scene);

        AssertEx.NotNull(eagerRoot, "Eager root mounted");
        AssertEx.Equal("SKU-OVERRIDE-99", await eagerRoot.Scanner!.ScanAsync(CancellationToken.None), "Explicit override won before eager root");
        AssertEx.Equal(3, orderLog.Count, "Exact registration order without creating superseded Apple service");
        AssertEx.Equal("app-default", orderLog[0], "Step 1 app-default");
        AssertEx.Equal("override-factory", orderLog[1], "Step 2 override-factory");
        AssertEx.Equal("root-ctor:InMemoryBarcodeScannerService", orderLog[2], "Step 3 eager root sees override");

        using var arena = new FrameArena();
        var loop = new FrameLoopController(scene, arena, new StubFrameRenderer(RaviaRendererInfo.DefaultHardware), ViewportMetrics.FromLogical(480f, 320f, 1f));
        _ = loop.StepIfDirty();
        AssertEx.Equal(1, createdAdapters.Count, "ReplaceBridgeService must NOT clobber plugin's NativeView preview factory");
        scene.UnmountScene();
        RaviaApp.DisposePluginsReverse(disposables);

        // 2. Denied / PermissionRequired non-looping contract (never prompts in Render, PermissionPromptCount <= 1) (MF3).
        var deniedPermissions = new StubPermissions(AppPermissionStatus.Unknown, AppPermissionStatus.Denied);
        AppleBarcodeScannerService? applePermService = null;
        ScannerDashboardRoot? permRoot = null;
        var permLog = new List<string>();

        RaviaAppConfiguration permCfg = RaviaAppBuilder.Create()
            .ConfigureBridge((b, _) => b.RegisterOrUpdateDefault<IPermissions>(deniedPermissions, ownsLifetime: false))
            .UsePlugin(new AppleScannerPlugin(s => applePermService = s))
            .UseRoot(sp =>
            {
                permRoot = new ScannerDashboardRoot(sp.GetService(typeof(IBarcodeScannerService)) as IBarcodeScannerService, permLog);
                return permRoot;
            })
            .BuildConfiguration();

        using var permHost = new ConsumerHostContext(502, new StubMacContext((nint)0xEE02, (nint)0xFF02, 502));
        using var permExt = new ExternalTextureHost(permHost.TryPostMainThreadAction);
        using var permBridge = new RaviaBridgeServices();
        var permDisposables = new List<IDisposable>();
        _ = permCfg.ApplyToHost(permHost, permBridge, permExt, permDisposables);

        IRaviaScene permScene = ComponentSceneFactory.CreateDeferred(permCfg);
        var permOverlay = new RecordingOverlayBackend();
        using var permNativeHosts = new NativeHostManager(permOverlay);
        permScene.AttachBridge(permBridge);
        permScene.AttachNativeHostManager(permNativeHosts);
        ComponentSceneFactory.MountDeferredRootIfPending(permScene);

        using var permArena = new FrameArena();
        var permLoop = new FrameLoopController(permScene, permArena, new StubFrameRenderer(RaviaRendererInfo.DefaultHardware), ViewportMetrics.FromLogical(480f, 320f, 1f));
        _ = permLoop.StepIfDirty();
        AssertEx.Equal(0, deniedPermissions.CheckCount, "Render must never check permissions");
        AssertEx.Equal(0, deniedPermissions.RequestCount, "Render must never prompt permissions");

        AssertEx.NotNull(applePermService, "Apple permission service created");
        ScannerOperationException? firstEx = null;
        try
        {
            _ = await applePermService.ScanAsync(CancellationToken.None);
        }
        catch (ScannerOperationException ex)
        {
            firstEx = ex;
        }

        AssertEx.NotNull(firstEx, "Denied ScanAsync must throw ScannerOperationException (not OperationCanceledException)");
        AssertEx.Equal(ScannerState.Denied, firstEx.State, "First denied scan transitions to Denied");
        AssertEx.Equal(1, applePermService.PermissionPromptCount, "Prompted exactly once");
        AssertEx.Equal(1, deniedPermissions.RequestCount, "IPermissions.RequestAsync called once");

        // Second ScanAsync must fail fast without re-prompting (zero permission loop!).
        ScannerOperationException? secondEx = null;
        try
        {
            _ = await applePermService.ScanAsync(CancellationToken.None);
        }
        catch (ScannerOperationException ex)
        {
            secondEx = ex;
        }

        AssertEx.NotNull(secondEx, "Second denied scan throws ScannerOperationException");
        AssertEx.Equal(1, applePermService.PermissionPromptCount, "Zero permission loop on repeated ScanAsync");
        AssertEx.Equal(1, deniedPermissions.RequestCount, "IPermissions.RequestAsync still 1");
        permScene.UnmountScene();
        RaviaApp.DisposePluginsReverse(permDisposables);

        // 3. Unmount during pending ScanAsync cancels cleanly (OperationCanceledException) (MF3).
        var pendingService = new InMemoryBarcodeScannerService("SKU-NEVER") { RequireManualCompletion = true };
        ScannerDashboardRoot? unmountRoot = null;
        var unmountLog = new List<string>();
        RaviaAppConfiguration unmountCfg = RaviaAppBuilder.Create()
            .UseInMemoryBarcodeScanner(pendingService)
            .UseRoot(sp =>
            {
                unmountRoot = new ScannerDashboardRoot(sp.GetService(typeof(IBarcodeScannerService)) as IBarcodeScannerService, unmountLog);
                return unmountRoot;
            })
            .BuildConfiguration();

        using var unmountHost = new ConsumerHostContext(503, osContext: null);
        using var unmountExt = new ExternalTextureHost(unmountHost.TryPostMainThreadAction);
        using var unmountBridge = new RaviaBridgeServices();
        var unmountDisposables = new List<IDisposable>();
        _ = unmountCfg.ApplyToHost(unmountHost, unmountBridge, unmountExt, unmountDisposables);
        IRaviaScene unmountScene = ComponentSceneFactory.CreateDeferred(unmountCfg);
        unmountScene.AttachBridge(unmountBridge);
        ComponentSceneFactory.MountDeferredRootIfPending(unmountScene);

        using var unmountArena = new FrameArena();
        var unmountLoop = new FrameLoopController(unmountScene, unmountArena, new StubFrameRenderer(RaviaRendererInfo.DefaultHardware), ViewportMetrics.FromLogical(480f, 320f, 1f));
        _ = unmountLoop.StepIfDirty();
        AssertEx.NotNull(unmountRoot!.FirstPreview, "Unmount preview mounted");

        ValueTask<string> pendingScan = unmountRoot.FirstPreview.StartOwnedScanAsync();
        AssertEx.True(!pendingScan.IsCompleted, "Manual pending scan is in-flight");
        unmountRoot.ShowFirst = false;
        unmountRoot.TriggerRerender();
        _ = unmountLoop.StepIfDirty();

        bool canceledOnUnmount = false;
        try
        {
            _ = await pendingScan;
        }
        catch (OperationCanceledException)
        {
            canceledOnUnmount = true;
        }

        AssertEx.True(canceledOnUnmount, "Unmounting preview during pending scan must cancel cleanly");
        unmountScene.UnmountScene();
        RaviaApp.DisposePluginsReverse(unmountDisposables);
    }
}
