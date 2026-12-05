using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using Ravia.Diagnostics;
using Ravia.Host;
using Ravia.Testing;
using Ravia.Tests.Components;
using Xunit;

namespace Ravia.Tests;

internal sealed class DiagnosticsLoopbackRig<TRoot> : IAsyncDisposable
    where TRoot : RaviaComponent
{
    private readonly BlockingCollection<Action> _queue = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly Thread _uiThread;
    private readonly TaskCompletionSource<RaviaTestHost<TRoot>> _readyTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly DispatcherImpl _dispatcher;

    private RaviaTestHost<TRoot>? _host;
    private RaviaDiagnosticsAgent? _agent;
    private int _disposed;

    private DiagnosticsLoopbackRig(
        Func<TRoot> rootFactory,
        RaviaTestHostOptions hostOptions,
        RaviaDiagnosticsHostOptions agentOptions,
        bool isLiveClockHost,
        bool canResizeWindow)
    {
        _dispatcher = new DispatcherImpl(this, isLiveClockHost, canResizeWindow);
        _uiThread = new Thread(() => UiThreadMain(rootFactory, hostOptions, agentOptions, isLiveClockHost))
        {
            IsBackground = true,
            Name = "RaviaDiagnosticsTestUiThread",
        };
        _uiThread.Start();
    }

    public Uri Endpoint => _agent?.BoundEndpoint ?? throw new InvalidOperationException("Agent not initialized.");

    public RaviaDiagnosticsAgent Agent => _agent ?? throw new InvalidOperationException("Agent not initialized.");

    public int ResizeWindowCallCount => _dispatcher.ResizeCallCount;

    public (float Width, float Height) LastResizedWindow => _dispatcher.LastWindowSize;

    public static async Task<DiagnosticsLoopbackRig<TRoot>> StartAsync(
        Func<TRoot> rootFactory,
        RaviaTestHostOptions? hostOptions = null,
        RaviaDiagnosticsHostOptions? agentOptions = null,
        bool isLiveClockHost = false,
        bool canResizeWindow = true)
    {
        var rig = new DiagnosticsLoopbackRig<TRoot>(
            rootFactory,
            hostOptions ?? new RaviaTestHostOptions { LogicalWidth = 480f, LogicalHeight = 640f, DpiScale = 1f, CaptureExceptions = true },
            agentOptions ?? new RaviaDiagnosticsHostOptions("M4d1TestApp", Port: 0),
            isLiveClockHost,
            canResizeWindow);
        _ = await rig._readyTcs.Task.ConfigureAwait(false);
        return rig;
    }

    public Task<T> InvokeOnUiAsync<T>(Func<RaviaTestHost<TRoot>, T> func)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_dispatcher.TryPost(() =>
        {
            try
            {
                tcs.TrySetResult(func(_host!));
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        }))
        {
            tcs.TrySetException(new ObjectDisposedException(nameof(DiagnosticsLoopbackRig<TRoot>)));
        }

        return tcs.Task;
    }

    public Task InvokeOnUiAsync(Action<RaviaTestHost<TRoot>> action) =>
        InvokeOnUiAsync(h =>
        {
            action(h);
            return true;
        });

    private void UiThreadMain(
        Func<TRoot> rootFactory,
        RaviaTestHostOptions hostOptions,
        RaviaDiagnosticsHostOptions agentOptions,
        bool isLiveClockHost)
    {
        var syncCtx = new RaviaUiSynchronizationContext(
            tryPostToUiThread: action =>
            {
                if (_cts.IsCancellationRequested)
                {
                    return false;
                }

                try
                {
                    _queue.Add(action);
                    return true;
                }
                catch (InvalidOperationException)
                {
                    return false;
                }
            },
            isUiThread: () => Environment.CurrentManagedThreadId == _uiThread.ManagedThreadId,
            shutdownToken: _cts.Token,
            onUnhandledException: (ex, src) => _agent?.RecordRuntimeError(ex, src));

        SynchronizationContext.SetSynchronizationContext(syncCtx);

        try
        {
            _host = RaviaTestHost.Create(rootFactory(), hostOptions);
            _agent = RaviaDiagnosticsAgent.Attach(_host.Controller, _dispatcher, agentOptions);
            _readyTcs.TrySetResult(_host);
        }
        catch (Exception ex)
        {
            _readyTcs.TrySetException(ex);
            return;
        }

        int pollMs = isLiveClockHost ? 8 : 50;
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                if (_queue.TryTake(out Action? work, pollMs, _cts.Token))
                {
                    work();
                    while (_queue.TryTake(out Action? extra))
                    {
                        extra();
                    }
                }

                if (isLiveClockHost && _host is not null)
                {
                    if (_host.Controller.HasActiveAnimations)
                    {
                        _ = _host.Controller.TickAnimations(1f / 60f);
                    }

                    if (_host.Controller.IsDirty)
                    {
                        _ = _host.Controller.StepIfDirty();
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
        finally
        {
            _host?.Controller.ReleaseDiagnosticsResources();
            _host?.Dispose();
            SynchronizationContext.SetSynchronizationContext(null);
        }
    }

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return ValueTask.CompletedTask;
        }

        _cts.Cancel();
        _queue.CompleteAdding();
        _uiThread.Join(TimeSpan.FromSeconds(5));
        _queue.Dispose();
        _cts.Dispose();
        return ValueTask.CompletedTask;
    }

    private sealed class DispatcherImpl(
        DiagnosticsLoopbackRig<TRoot> owner,
        bool isLiveClockHost,
        bool canResizeWindow) : IDiagnosticsHostDispatcher
    {
        public int ResizeCallCount { get; private set; }

        public (float Width, float Height) LastWindowSize { get; private set; }

        public bool IsLiveClockHost => isLiveClockHost;

        public bool IsUiThread => Environment.CurrentManagedThreadId == owner._uiThread.ManagedThreadId;

        public bool CanResizeWindow => canResizeWindow;

        public bool TryPost(Action callback)
        {
            if (owner._cts.IsCancellationRequested)
            {
                return false;
            }

            try
            {
                owner._queue.Add(callback);
                return true;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        public void ResizeWindow(float logicalWidth, float logicalHeight)
        {
            ResizeCallCount++;
            LastWindowSize = (logicalWidth, logicalHeight);
        }
    }
}

[CollectionDefinition("M4d1DiagnosticsNonParallel", DisableParallelization = true)]
public sealed class M4d1DiagnosticsNonParallelCollection;

[Collection("M4d1DiagnosticsNonParallel")]
public sealed class M4d1RemoteDriverAndAgentTests
{
    [Fact]
    public async Task SharedDriverFlow_OverLoopbackWebSocket_SupportsMultiClientPortFallbackAndMobileInputCapture()
    {
        // 1. Run shared IRaviaDriver verification flow against in-process RaviaTestHost first.
        using (RaviaTestHost<M4d1DiagnosticsShowcase> localHost = RaviaTestHost.Create(
            new M4d1DiagnosticsShowcase(),
            new RaviaTestHostOptions { LogicalWidth = 480f, LogicalHeight = 640f, DpiScale = 1f, CaptureExceptions = true }))
        {
            await RunSharedDriverVerificationFlowAsync(localHost, () => Task.FromResult(localHost.Root));
        }

        // 2. Run the EXACT SAME IRaviaDriver flow over loopback WebSocket via RaviaRemoteDriver,
        // plus concurrent multi-client ref-counting, mobile focused <TextInput> capture unsuppression,
        // and suspended-surface error handling.
        await using DiagnosticsLoopbackRig<M4d1DiagnosticsShowcase> rig = await DiagnosticsLoopbackRig<M4d1DiagnosticsShowcase>.StartAsync(
            static () => new M4d1DiagnosticsShowcase());

        await using RaviaRemoteDriver driver1 = await RaviaRemoteDriver.ConnectAsync(rig.Endpoint);
        await RunSharedDriverVerificationFlowAsync(
            driver1,
            () => rig.InvokeOnUiAsync(static h => h.Root));

        Assert.Equal(2, rig.ResizeWindowCallCount);
        Assert.Equal((480f, 640f), rig.LastResizedWindow);

        // 3. Multi-client concurrency: attach second client simultaneously (e.g., E2E runner + MCP bridge).
        {
            await using RaviaRemoteDriver driver2 = await RaviaRemoteDriver.ConnectAsync(rig.Endpoint);
            DiagnosticsServerInfo info1 = await driver1.GetServerInfoAsync();
            DiagnosticsServerInfo info2 = await driver2.GetServerInfoAsync();
            Assert.Equal(2, info1.ActiveClientCount);
            Assert.Equal(2, info2.ActiveClientCount);
            Assert.True(await rig.InvokeOnUiAsync(static h => h.ComponentHost.IsDiagnosticsAttached));

            // Concurrent RPC requests from both clients execute cleanly without interleaving WebSocket frames.
            Task<UiTreeSnapshot> t1 = driver1.GetTreeAsync();
            Task<UiTreeSnapshot> t2 = driver2.GetTreeAsync();
            await Task.WhenAll(t1, t2);
            Assert.NotEmpty((await t1).Roots);
            Assert.NotEmpty((await t2).Roots);
        }

        // Wait briefly for server receive loop to observe driver2's close frame; driver1 is still connected!
        await WaitUntilAsync(() => rig.Agent.ActiveClientCount == 1);
        Assert.True(await rig.InvokeOnUiAsync(static h => h.ComponentHost.IsDiagnosticsAttached));

        // 4. Runtime error capture over remote driver: both synchronous DispatchEvent and async RunAsync!
        await rig.InvokeOnUiAsync(static h =>
        {
            h.Root.ThrowOnSave = true;
            h.Root.ThrowInAsync = true;
        });

        await driver1.TapAsync(UiTarget.ByKey("save-btn"));
        await driver1.TapAsync(UiTarget.ByKey("async-btn"));
        _ = await driver1.WaitForSettledAsync();

        IReadOnlyList<RuntimeErrorRecord> errors = await driver1.GetRuntimeErrorsAsync();
        Assert.Contains(errors, e => e.Message.Contains("Boom from sync save", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Message.Contains("Boom from async workflow", StringComparison.Ordinal));
        await driver1.ClearRuntimeErrorsAsync();
        Assert.Empty(await driver1.GetRuntimeErrorsAsync());

        await rig.InvokeOnUiAsync(static h =>
        {
            h.Root.ThrowOnSave = false;
            h.Root.ThrowInAsync = false;
        });

        // 5. Focused mobile <TextInput> screenshot capture temporarily unsuppresses GPU text glyphs
        // and restores UseNativeTextInputOverlay afterwards without disturbing focus!
        await driver1.EnterTextAsync(UiTarget.ByKey("name-input"), "VISIBLE_MOBILE_TEXT", clearExisting: true);
        int afterRenderSyncCalls = 0;
        await rig.InvokeOnUiAsync(h =>
        {
            h.ComponentHost.TextInputStates.SetUseNativeTextInputOverlay(true, h.ComponentHost);
            _ = h.StepFrame();
            _ = h.Pump();
            Assert.True(h.Controller.Scene.HasSuppressedMobileGpuText);
            _ = afterRenderSyncCalls;
        });

        // Capture screenshot while focused mobile <TextInput> has UseNativeTextInputOverlay == true!
        RgbaImage mobileShotWithText = await driver1.CaptureScreenshotAsync();
        Assert.Equal(480, mobileShotWithText.Width);
        Assert.Equal(640, mobileShotWithText.Height);

        // Verify UseNativeTextInputOverlay was restored to true right after capture!
        Assert.True(await rig.InvokeOnUiAsync(static h => h.ComponentHost.TextInputStates.UseNativeTextInputOverlay));

        // Compare input rect pixels against an empty input screenshot: glyphs MUST be visibly rendered!
        await driver1.EnterTextAsync(UiTarget.ByKey("name-input"), string.Empty, clearExisting: true);
        RgbaImage mobileShotEmpty = await driver1.CaptureScreenshotAsync();
        UiElementRef? nameInputRef = await driver1.FindByKeyAsync("name-input");
        Assert.NotNull(nameInputRef);
        int differingPixels = CountDifferingPixelsInRect(mobileShotWithText, mobileShotEmpty, nameInputRef.Bounds);
        Assert.True(differingPixels > 20, $"Expected visible GPU glyphs inside mobile focused <TextInput>, but only {differingPixels} pixels differed.");

        byte[] pngBytes = await driver1.CapturePngAsync();
        RgbaImage decodedPng = PngCodec.Decode(pngBytes);
        Assert.Equal(mobileShotEmpty.Width, decodedPng.Width);
        Assert.Equal(mobileShotEmpty.Height, decodedPng.Height);

        // 6. Suspended/backgrounded GPU surface returns -32003 mapped cleanly to RaviaAssertionException.
        await rig.InvokeOnUiAsync(static h => h.Controller.HandleLifecycleChanged(AppLifecycleState.Background));
        RaviaAssertionException bgEx = await Assert.ThrowsAsync<RaviaAssertionException>(() => driver1.CaptureScreenshotAsync());
        Assert.Contains("unavailable", bgEx.Message, StringComparison.OrdinalIgnoreCase);
        await rig.InvokeOnUiAsync(static h => h.Controller.HandleLifecycleChanged(AppLifecycleState.Active));

        // 7. Busy default port (5921) fallback vs explicit port SocketException.
        TcpListener? blocker = null;
        try
        {
            blocker = new TcpListener(IPAddress.Loopback, RaviaDiagnosticsAgent.DefaultPort);
            blocker.Start();
        }
        catch (SocketException)
        {
            // Port 5921 is already occupied on this machine — which STILL exercises the busy-port fallback!
            blocker?.Stop();
            blocker = null;
        }

        try
        {
            // Implicit default port (Port: null) MUST succeed by falling back to an OS-assigned ephemeral port!
            await using DiagnosticsLoopbackRig<M4d1DiagnosticsShowcase> fallbackRig =
                await DiagnosticsLoopbackRig<M4d1DiagnosticsShowcase>.StartAsync(
                    static () => new M4d1DiagnosticsShowcase(),
                    agentOptions: new RaviaDiagnosticsHostOptions("FallbackApp", Port: null));

            Assert.True(fallbackRig.Endpoint.Port > 0);
            Assert.NotEqual(RaviaDiagnosticsAgent.DefaultPort, fallbackRig.Endpoint.Port);

            // Explicit port collision MUST fail fast with SocketException instead of silently changing ports!
            using var occupiedExplicit = new TcpListener(IPAddress.Loopback, 0);
            occupiedExplicit.Start();
            int busyExplicitPort = ((IPEndPoint)occupiedExplicit.LocalEndpoint).Port;

            await Assert.ThrowsAsync<SocketException>(() =>
                DiagnosticsLoopbackRig<M4d1DiagnosticsShowcase>.StartAsync(
                    static () => new M4d1DiagnosticsShowcase(),
                    agentOptions: new RaviaDiagnosticsHostOptions("ExplicitPortCollision", Port: busyExplicitPort)));
        }
        finally
        {
            blocker?.Stop();
        }
    }

    [Fact]
    public async Task WebSocketUpgrade_WithUntrustedBrowserOriginHeader_IsRejectedWith403()
    {
        // 1. Without auth token: untrusted browser Origin header MUST be rejected with 403 Forbidden (CSWSH defense).
        await using DiagnosticsLoopbackRig<M4d1DiagnosticsShowcase> openRig =
            await DiagnosticsLoopbackRig<M4d1DiagnosticsShowcase>.StartAsync(
                static () => new M4d1DiagnosticsShowcase(),
                agentOptions: new RaviaDiagnosticsHostOptions("CswshTestApp", Port: 0, AuthToken: null));

        string rawOriginResponse = await SendRawHttpUpgradeAsync(
            openRig.Endpoint.Port,
            pathAndQuery: "/",
            extraHeaders: "Origin: https://evil.example\r\n");
        Assert.StartsWith("HTTP/1.1 403 Forbidden", rawOriginResponse, StringComparison.Ordinal);

        // Non-upgrade GET without WebSocket headers returns 400 Bad Request.
        string rawBadRequest = await SendRawHttpRequestAsync(
            openRig.Endpoint.Port,
            "GET / HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n");
        Assert.StartsWith("HTTP/1.1 400 Bad Request", rawBadRequest, StringComparison.Ordinal);

        // 2. With AuthToken configured: missing/wrong token returns 401; matching Bearer header OR ?token= query succeeds (even with Origin).
        const string SecretToken = "ravia_test_secret_token_42";
        await using DiagnosticsLoopbackRig<M4d1DiagnosticsShowcase> authRig =
            await DiagnosticsLoopbackRig<M4d1DiagnosticsShowcase>.StartAsync(
                static () => new M4d1DiagnosticsShowcase(),
                agentOptions: new RaviaDiagnosticsHostOptions("AuthTestApp", Port: 0, AuthToken: SecretToken));

        string unauthResponse = await SendRawHttpUpgradeAsync(authRig.Endpoint.Port, "/", extraHeaders: string.Empty);
        Assert.StartsWith("HTTP/1.1 401 Unauthorized", unauthResponse, StringComparison.Ordinal);

        string wrongTokenResponse = await SendRawHttpUpgradeAsync(
            authRig.Endpoint.Port,
            "/",
            extraHeaders: "Authorization: Bearer wrong_token\r\n");
        Assert.StartsWith("HTTP/1.1 401 Unauthorized", wrongTokenResponse, StringComparison.Ordinal);

        // Connect with valid Bearer token via RaviaRemoteDriver.
        await using (RaviaRemoteDriver authedDriver = await RaviaRemoteDriver.ConnectAsync(authRig.Endpoint, authToken: SecretToken))
        {
            DiagnosticsServerInfo info = await authedDriver.GetServerInfoAsync();
            Assert.Equal("AuthTestApp", info.ApplicationTitle);
        }

        // Connect with ?token= query string AND browser Origin header -> accepted (101 Switching Protocols)!
        string queryTokenResponse = await SendRawHttpUpgradeAsync(
            authRig.Endpoint.Port,
            $"/?token={SecretToken}",
            extraHeaders: "Origin: http://localhost:3000\r\n");
        Assert.StartsWith("HTTP/1.1 101 Switching Protocols", queryTokenResponse, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LiveClockHostPacing_AndRegistryRegistration_WorkCleanly()
    {
        RaviaDiagnosticsAgent.EnsureRegistered();
        Assert.True(RaviaDiagnosticsRegistry.IsSupported);

        await using DiagnosticsLoopbackRig<M4d1DiagnosticsShowcase> liveRig =
            await DiagnosticsLoopbackRig<M4d1DiagnosticsShowcase>.StartAsync(
                static () => new M4d1DiagnosticsShowcase(),
                hostOptions: new RaviaTestHostOptions { LogicalWidth = 480f, LogicalHeight = 640f, DpiScale = 2f, CaptureExceptions = true },
                isLiveClockHost: true);

        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(liveRig.Endpoint);
        DiagnosticsServerInfo info = await driver.GetServerInfoAsync();
        Assert.True(info.IsLiveClockHost);
        Assert.Equal(2f, info.DpiScale, precision: 2);

        await driver.DoubleTapAsync(UiTarget.ByKey("save-btn"));
        await driver.LongPressAsync(UiTarget.ByKey("save-btn"), TimeSpan.FromMilliseconds(40));
        UiElementRef? scrollEl = await driver.FindByKeyAsync("items-scroll");
        Assert.NotNull(scrollEl);
        await driver.DragAsync(
            new UiPoint(scrollEl.Bounds.CenterX, scrollEl.Bounds.CenterY + 25f),
            new UiPoint(scrollEl.Bounds.CenterX, scrollEl.Bounds.CenterY - 25f),
            steps: 3,
            duration: TimeSpan.FromMilliseconds(24));

        SettleResult settled = await driver.WaitForSettledAsync();
        Assert.True(settled.Settled);
        Assert.True(await liveRig.InvokeOnUiAsync(static h => h.Root.SaveCount >= 3));

        // Regression check: SetViewportAsync on a 2.0x Retina live desktop host MUST preserve DpiScale == 2.0f!
        await driver.SetViewportAsync(440f, 600f, modality: InputModality.Touch);
        DiagnosticsServerInfo afterResizeInfo = await driver.GetServerInfoAsync();
        Assert.Equal(440f, afterResizeInfo.LogicalWidth, precision: 1);
        Assert.Equal(2f, afterResizeInfo.DpiScale, precision: 2);

        // Fixed-surface mobile live host (CanResizeWindow == false): SetViewportAsync updates modality/safeArea without resizing dimensions!
        await using (DiagnosticsLoopbackRig<M4d1DiagnosticsShowcase> fixedSurfaceRig =
            await DiagnosticsLoopbackRig<M4d1DiagnosticsShowcase>.StartAsync(
                static () => new M4d1DiagnosticsShowcase(),
                hostOptions: new RaviaTestHostOptions { LogicalWidth = 390f, LogicalHeight = 844f, DpiScale = 3f, CaptureExceptions = true },
                isLiveClockHost: true,
                canResizeWindow: false))
        {
            await using RaviaRemoteDriver mobileDriver = await RaviaRemoteDriver.ConnectAsync(fixedSurfaceRig.Endpoint);
            await mobileDriver.SetViewportAsync(800f, 600f, dpiScale: 1f, modality: InputModality.Touch, safeArea: new SafeAreaInsets(47f, 0f, 34f, 0f));
            DiagnosticsServerInfo mobileInfo = await mobileDriver.GetServerInfoAsync();
            Assert.Equal(390f, mobileInfo.LogicalWidth, precision: 1);
            Assert.Equal(844f, mobileInfo.LogicalHeight, precision: 1);
            Assert.Equal(3f, mobileInfo.DpiScale, precision: 2);
        }

        await driver.DragAsync(
            new UiPoint(scrollEl.Bounds.CenterX, scrollEl.Bounds.CenterY - 25f),
            new UiPoint(scrollEl.Bounds.CenterX, scrollEl.Bounds.CenterY + 25f),
            steps: 3,
            duration: TimeSpan.FromMilliseconds(24));

        using (var rawWs = new ClientWebSocket())
        {
            await rawWs.ConnectAsync(liveRig.Endpoint, CancellationToken.None);

            // Notification (no id) produces zero reply; invalid JSON (-32700), missing method (-32600), unknown method (-32601) reply cleanly.
            await SendRawWsTextAsync(rawWs, """{"jsonrpc":"2.0","method":"diagnostics.clearOverlay"}""");
            await SendRawWsTextAsync(rawWs, "{malformed");
            Assert.Contains("-32700", await ReceiveRawWsTextAsync(rawWs), StringComparison.Ordinal);

            await SendRawWsTextAsync(rawWs, """{"jsonrpc":"2.0","id":1}""");
            Assert.Contains("-32600", await ReceiveRawWsTextAsync(rawWs), StringComparison.Ordinal);

            await SendRawWsTextAsync(rawWs, """{"jsonrpc":"2.0","id":2,"method":"does.not.exist"}""");
            Assert.Contains("-32601", await ReceiveRawWsTextAsync(rawWs), StringComparison.Ordinal);
        }

        // Exercise RaviaDiagnosticsRegistry.TryAttach (including default IDiagnosticsHostDispatcher members + RAVIA_DIAGNOSTICS=0 opt-out).
        using RaviaTestHost<M4d1DiagnosticsShowcase> regHost = RaviaTestHost.Create(new M4d1DiagnosticsShowcase());
        IDiagnosticsHostDispatcher minDisp = new MinimalDispatcher();
        Assert.False(minDisp.CanResizeWindow);
        minDisp.ResizeWindow(320f, 240f);

        using (IRaviaDiagnosticsSession? attached = RaviaDiagnosticsRegistry.TryAttach(
            regHost.Controller,
            minDisp,
            new RaviaDiagnosticsHostOptions("RegistryApp", Port: 0)))
        {
            Assert.NotNull(attached);
            Assert.NotNull(attached.BoundEndpoint);
            // PointerEventKind.Leave in PickMode clears hover cleanly.
            _ = attached.HandleKeyDown(KeyCode.F12, KeyModifiers.None, regHost.Controller);
            _ = regHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 30f, 30f));
            _ = regHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Leave, -1f, -1f));
        }

        regHost.Controller.ReleaseDiagnosticsResources();
        string? prevDiagEnv = Environment.GetEnvironmentVariable("RAVIA_DIAGNOSTICS");
        try
        {
            Environment.SetEnvironmentVariable("RAVIA_DIAGNOSTICS", "0");
            Assert.Null(RaviaDiagnosticsRegistry.TryAttach(
                regHost.Controller,
                minDisp,
                new RaviaDiagnosticsHostOptions("DisabledApp", Port: 0)));
        }
        finally
        {
            Environment.SetEnvironmentVariable("RAVIA_DIAGNOSTICS", prevDiagEnv);
            RaviaDiagnosticsAgent.ResetRegistrationForTests();
        }
    }

    [Fact]
    public async Task GestureValidationAndCancellation_RejectOutOfRangeInputs_AndReleasePointerAndTouchOnAbort()
    {
        await using DiagnosticsLoopbackRig<M4d1DiagnosticsShowcase> liveRig =
            await DiagnosticsLoopbackRig<M4d1DiagnosticsShowcase>.StartAsync(
                static () => new M4d1DiagnosticsShowcase(),
                hostOptions: new RaviaTestHostOptions { LogicalWidth = 480f, LogicalHeight = 640f, DpiScale = 1f, CaptureExceptions = true },
                isLiveClockHost: true);

        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(liveRig.Endpoint);
        UiElementRef? saveBtn = await driver.FindByKeyAsync("save-btn");
        Assert.NotNull(saveBtn);

        // 1. Client-side validation rejects non-positive/excessive durations, out-of-range drag steps, and non-finite points.
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            driver.LongPressAsync(UiTarget.ByKey("save-btn"), TimeSpan.Zero));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            driver.LongPressAsync(UiTarget.ByKey("save-btn"), TimeSpan.FromMilliseconds(-10)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            driver.LongPressAsync(UiTarget.ByKey("save-btn"), TimeSpan.FromSeconds(RaviaDiagnosticsAgent.MaxGestureDurationSeconds + 1.0)));

        var p0 = new UiPoint(40f, 40f);
        var p1 = new UiPoint(120f, 120f);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => driver.DragAsync(p0, p1, steps: 0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => driver.DragAsync(p0, p1, steps: -3));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => driver.DragAsync(p0, p1, steps: RaviaDiagnosticsAgent.MaxDragSteps + 1));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            driver.DragAsync(p0, p1, steps: 5, duration: TimeSpan.FromSeconds(RaviaDiagnosticsAgent.MaxGestureDurationSeconds + 5.0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            driver.DragAsync(new UiPoint(float.NaN, 10f), p1, steps: 5));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            driver.DragAsync(p0, new UiPoint(10f, float.PositiveInfinity), steps: 5));

        // 2. Server-side JSON-RPC validation rejects float-overflowing 1e39 durations and unbounded drag steps with -32602 InvalidParams
        // BEFORE dispatching Down (pointer never sticks pressed).
        using (var rawWs = new ClientWebSocket())
        {
            await rawWs.ConnectAsync(liveRig.Endpoint, CancellationToken.None);

            await SendRawWsTextAsync(rawWs, """{"jsonrpc":"2.0","id":10,"method":"driver.longPress","params":{"target":{"kind":0,"query":"save-btn"},"durationSeconds":1e39}}""");
            Assert.Contains("-32602", await ReceiveRawWsTextAsync(rawWs), StringComparison.Ordinal);

            await SendRawWsTextAsync(rawWs, """{"jsonrpc":"2.0","id":11,"method":"driver.longPress","params":{"target":{"kind":0,"query":"save-btn"},"durationSeconds":-0.5}}""");
            Assert.Contains("-32602", await ReceiveRawWsTextAsync(rawWs), StringComparison.Ordinal);

            await SendRawWsTextAsync(rawWs, """{"jsonrpc":"2.0","id":12,"method":"driver.drag","params":{"from":{"x":20,"y":20},"to":{"x":80,"y":80},"steps":1001}}""");
            Assert.Contains("-32602", await ReceiveRawWsTextAsync(rawWs), StringComparison.Ordinal);

            await SendRawWsTextAsync(rawWs, """{"jsonrpc":"2.0","id":13,"method":"driver.drag","params":{"from":{"x":20,"y":20},"to":{"x":80,"y":80},"steps":0}}""");
            Assert.Contains("-32602", await ReceiveRawWsTextAsync(rawWs), StringComparison.Ordinal);

            await SendRawWsTextAsync(rawWs, """{"jsonrpc":"2.0","id":14,"method":"driver.drag","params":{"from":{"x":20,"y":20},"to":{"x":80,"y":80},"steps":4,"durationSeconds":1e39}}""");
            Assert.Contains("-32602", await ReceiveRawWsTextAsync(rawWs), StringComparison.Ordinal);
        }

        Assert.Equal(0, await liveRig.InvokeOnUiAsync(static h => h.Root.SaveCount));
        Assert.False(await liveRig.InvokeOnUiAsync(static h => h.Controller.Scene.DiagnosticsInteractionController?.HasPointerCapture ?? false));

        // 3. Mid-gesture cancellation on Pointer LongPressAsync releases pointer capture & press without firing a spurious Click.
        using (var holdCts = new CancellationTokenSource())
        {
            Task holdTask = driver.LongPressAsync(UiTarget.ByKey("save-btn"), TimeSpan.FromSeconds(3), holdCts.Token);
            await WaitUntilAsync(() => liveRig.InvokeOnUiAsync(static h =>
                (h.Controller.Scene.DiagnosticsInteractionController?.Snapshot.PressedComponentId ?? 0u) != 0u).GetAwaiter().GetResult());

            holdCts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => holdTask);
        }

        await WaitUntilAsync(() => liveRig.InvokeOnUiAsync(static h =>
            (h.Controller.Scene.DiagnosticsInteractionController?.Snapshot.PressedComponentId ?? 0u) == 0u &&
            !(h.Controller.Scene.DiagnosticsInteractionController?.HasPointerCapture ?? false)).GetAwaiter().GetResult());
        Assert.Equal(0, await liveRig.InvokeOnUiAsync(static h => h.Root.SaveCount));

        // Subsequent tap succeeds cleanly because pointer capture was released.
        await driver.TapAsync(UiTarget.ByKey("save-btn"));
        Assert.Equal(1, await liveRig.InvokeOnUiAsync(static h => h.Root.SaveCount));

        // 4. Mid-gesture cancellation on Pointer DragAsync releases pointer capture & press.
        UiElementRef? scrollEl = await driver.FindByKeyAsync("items-scroll");
        Assert.NotNull(scrollEl);
        using (var dragCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(35)))
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                driver.DragAsync(
                    new UiPoint(saveBtn.Bounds.CenterX, saveBtn.Bounds.CenterY),
                    new UiPoint(saveBtn.Bounds.CenterX + 80f, saveBtn.Bounds.CenterY),
                    steps: 60,
                    duration: TimeSpan.FromSeconds(2),
                    ct: dragCts.Token));
        }

        await WaitUntilAsync(() => liveRig.InvokeOnUiAsync(static h =>
            (h.Controller.Scene.DiagnosticsInteractionController?.Snapshot.PressedComponentId ?? 0u) == 0u &&
            !(h.Controller.Scene.DiagnosticsInteractionController?.HasPointerCapture ?? false)).GetAwaiter().GetResult());
        Assert.Equal(1, await liveRig.InvokeOnUiAsync(static h => h.Root.SaveCount));

        // 5. Mid-gesture cancellation on Touch DragAsync cancels active touch contact cleanly so subsequent Touch taps work.
        await driver.SetViewportAsync(480f, 640f, dpiScale: 1f, modality: InputModality.Touch);
        using (var touchDragCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(35)))
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                driver.DragAsync(
                    new UiPoint(scrollEl.Bounds.CenterX, scrollEl.Bounds.CenterY + 30f),
                    new UiPoint(scrollEl.Bounds.CenterX, scrollEl.Bounds.CenterY - 30f),
                    steps: 60,
                    duration: TimeSpan.FromSeconds(2),
                    ct: touchDragCts.Token));
        }

        await Task.Delay(30);
        await driver.TapAsync(UiTarget.ByKey("save-btn"));
        Assert.Equal(2, await liveRig.InvokeOnUiAsync(static h => h.Root.SaveCount));
    }

    private sealed class MinimalDispatcher : IDiagnosticsHostDispatcher
    {
        public bool IsLiveClockHost => false;

        public bool IsUiThread => true;

        public bool TryPost(Action callback)
        {
            callback();
            return true;
        }
    }

    private static Task SendRawWsTextAsync(ClientWebSocket ws, string text) =>
        ws.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, endOfMessage: true, CancellationToken.None);

    private static async Task<string> ReceiveRawWsTextAsync(ClientWebSocket ws)
    {
        byte[] buf = new byte[4096];
        WebSocketReceiveResult res = await ws.ReceiveAsync(buf, CancellationToken.None);
        return Encoding.UTF8.GetString(buf, 0, res.Count);
    }

    private static async Task RunSharedDriverVerificationFlowAsync(
        IRaviaDriver driver,
        Func<Task<M4d1DiagnosticsShowcase>> getRootAsync)
    {
        // Queries: Key, Text, AriaLabel, Role.
        UiElementRef? saveBtn = await driver.FindByKeyAsync("save-btn");
        Assert.NotNull(saveBtn);
        Assert.Single(await driver.FindAllByKeyAsync("save-btn"));
        Assert.NotNull(await driver.FindByAriaLabelAsync("Save Changes"));
        Assert.NotNull(await driver.FindByRoleAsync(AccessibilityRole.Button, "Save Changes"));
        Assert.NotNull(await driver.FindByTextAsync("Saved: 0"));
        Assert.NotNull(await driver.FindByTextAsync("saved: 0", TextMatchMode.IgnoreCase));
        Assert.NotEmpty(await driver.FindAllByTextAsync("Item #", TextMatchMode.Contains));

        // Gestures: Tap, DoubleTap, LongPress, ContextMenu, Pinch (NotSupportedException).
        await driver.TapAsync(saveBtn);
        Assert.Equal(1, (await getRootAsync()).SaveCount);
        await driver.DoubleTapAsync(UiTarget.ByKey("save-btn"));
        Assert.Equal(3, (await getRootAsync()).SaveCount);
        await driver.LongPressAsync(UiTarget.ByKey("save-btn"), TimeSpan.FromMilliseconds(120));
        Assert.Equal(4, (await getRootAsync()).SaveCount);
        await driver.ContextMenuAsync(UiTarget.ByKey("save-btn"));
        Assert.Equal(1, (await getRootAsync()).ContextMenuCount);

        await driver.PinchAsync(new UiPoint(80f, 80f), scaleDelta: 1.25f);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            driver.PinchAsync(new UiPoint(80f, 80f), scaleDelta: -1f));

        // EnterText, SendKey, and read-only / non-input rejection.
        await driver.EnterTextAsync(UiTarget.ByKey("name-input"), "Grace", clearExisting: true);
        Assert.Equal("Grace", (await getRootAsync()).NameValue);
        await driver.SendKeyAsync(KeyCode.End);

        await Assert.ThrowsAsync<RaviaAssertionException>(() =>
            driver.EnterTextAsync(UiTarget.ByKey("readonly-input"), "blocked"));
        await Assert.ThrowsAsync<RaviaAssertionException>(() =>
            driver.EnterTextAsync(UiTarget.ByKey("save-btn"), "blocked"));

        // C# Ravia.Controls dogfooding: Switch.
        await driver.TapAsync(UiTarget.ByKey("notify-switch"));
        Assert.True((await getRootAsync()).NotifyEnabled);

        // Async RunAsync + WaitForSettledAsync.
        await driver.TapAsync(UiTarget.ByKey("async-btn"));
        SettleResult settled = await driver.WaitForSettledAsync();
        Assert.True(settled.Settled);
        Assert.NotNull(await driver.FindByTextAsync("Async OK"));

        // Pointer ScrollUntilVisibleAsync + Touch ScrollUntilVisibleAsync.
        UiElementRef row14 = await driver.ScrollUntilVisibleAsync(
            UiTarget.ByKey("items-scroll"),
            UiTarget.ByKey("row-14"),
            ScrollSearchDirection.Down,
            stepDistancePt: 140f,
            maxScrolls: 16);
        Assert.Equal("row-14", row14.TestId);

        await driver.SetViewportAsync(
            480f,
            640f,
            dpiScale: 1f,
            modality: InputModality.Touch,
            safeArea: new SafeAreaInsets(24f, 0f, 20f, 0f));

        UiElementRef row0 = await driver.ScrollUntilVisibleAsync(
            UiTarget.ByKey("items-scroll"),
            UiTarget.ByKey("row-0"),
            ScrollSearchDirection.Up,
            stepDistancePt: 110f,
            maxScrolls: 20);
        Assert.Equal("row-0", row0.TestId);

        // Restore Pointer modality, test BackAsync, SetThemeAsync, GetFrameMetricsAsync.
        await driver.SetViewportAsync(480f, 640f, dpiScale: 1f, modality: InputModality.Pointer, safeArea: default);
        Assert.True(await driver.BackAsync());
        Assert.Equal(1, (await getRootAsync()).BackCount);

        await driver.SetThemeAsync(RaviaThemeMode.Light);
        await driver.SetThemeAsync(RaviaThemeMode.Dark);
        FrameMetricsSnapshot metrics = await driver.GetFrameMetricsAsync();
        Assert.True(metrics.FullRenderCount >= 1);
        Assert.True(metrics.NodeCount > 0);
    }

    private static int CountDifferingPixelsInRect(RgbaImage a, RgbaImage b, UiRect rect)
    {
        int x0 = Math.Clamp((int)MathF.Floor(rect.X), 0, a.Width - 1);
        int y0 = Math.Clamp((int)MathF.Floor(rect.Y), 0, a.Height - 1);
        int x1 = Math.Clamp((int)MathF.Ceiling(rect.Right), 0, a.Width);
        int y1 = Math.Clamp((int)MathF.Ceiling(rect.Bottom), 0, a.Height);

        int diff = 0;
        for (int y = y0; y < y1; y++)
        {
            for (int x = x0; x < x1; x++)
            {
                int idx = ((y * a.Width) + x) * 4;
                if (a.Pixels[idx] != b.Pixels[idx] ||
                    a.Pixels[idx + 1] != b.Pixels[idx + 1] ||
                    a.Pixels[idx + 2] != b.Pixels[idx + 2])
                {
                    diff++;
                }
            }
        }

        return diff;
    }

    private static async Task WaitUntilAsync(Func<bool> predicate, int timeoutMs = 2000)
    {
        long start = Environment.TickCount64;
        while (!predicate())
        {
            if (Environment.TickCount64 - start > timeoutMs)
            {
                break;
            }

            await Task.Delay(15);
        }
    }

    private static Task<string> SendRawHttpUpgradeAsync(int port, string pathAndQuery, string extraHeaders)
    {
        string request =
            $"GET {pathAndQuery} HTTP/1.1\r\n" +
            $"Host: 127.0.0.1:{port.ToString(CultureInfo.InvariantCulture)}\r\n" +
            "Upgrade: websocket\r\n" +
            "Connection: Upgrade\r\n" +
            "Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\n" +
            "Sec-WebSocket-Version: 13\r\n" +
            extraHeaders +
            "\r\n";
        return SendRawHttpRequestAsync(port, request);
    }

    private static async Task<string> SendRawHttpRequestAsync(int port, string rawHttp)
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, port);
        NetworkStream stream = tcp.GetStream();
        byte[] reqBytes = Encoding.ASCII.GetBytes(rawHttp);
        await stream.WriteAsync(reqBytes);
        await stream.FlushAsync();

        byte[] buf = new byte[1024];
        int read = await stream.ReadAsync(buf);
        return Encoding.ASCII.GetString(buf, 0, read);
    }
}
