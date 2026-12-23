using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;
using Ravia.Gpu;
using Xunit;

namespace Ravia.Host.MacOS.Tests;

/// <summary>
/// Pure managed (zero native dylib load) tests for <see cref="DesktopWindowCoordinator"/>,
/// <see cref="DesktopWindowSession"/>, <see cref="DesktopWindowLoopScheduler"/>,
/// <see cref="IRaviaWindow.HostContext"/>, <see cref="HostWindowLifecycleCoordinator"/>,
/// and <see cref="RaviaView.EmbeddedBridgeHostContext"/> (<c>MF3</c> &amp; <c>MF4</c>).
/// </summary>
public sealed class M9DesktopOrchestrationTests
{
    private sealed class OrchestrationRoot : RaviaComponent
    {
        public const uint EditorKey = 50u;
        public const uint ButtonKey = 51u;

        public int Clicks { get; private set; }
        public int UnmountCount { get; private set; }
        public string LastWorkerNote { get; private set; } = string.Empty;

        public void ApplyWorkerNote(string note)
        {
            LastWorkerNote = note;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Style.Default with { Width = Dimension.Px(320f), Height = Dimension.Px(160f) });
            Style inputStyle = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(32f) };
            _ = b.TextInput(in inputStyle, value: null, hasControlledValue: false, componentId: Id.Value, stableKey: EditorKey);
            _ = b.Button("Click"u8, ButtonKey);
            b.CloseCol();
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind == UiEventKind.Click && e.StableKey == ButtonKey)
            {
                Clicks++;
                StateHasChanged();
            }
        }

        public override void OnUnmount() => UnmountCount++;
    }

    private sealed class ManagedFakeRenderer : IFrameRenderer
    {
        public int RenderCount { get; private set; }
        public RaviaRendererInfo RendererInfo => RaviaRendererInfo.DefaultHardware;
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) => _ = palette;
        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            RenderCount++;
            return new RaviaRenderStats(1, 4, 2, 0);
        }

        public RaviaRenderStats RenderFrame(FrameArena arena, out long cachedFrameGeneration)
        {
            cachedFrameGeneration = RenderCount + 1;
            return RenderFrame(arena);
        }

        public unsafe bool ComputeLayoutOnly(FrameArena arena)
        {
            FramePacket packet = arena.BuildPacket();
            for (uint i = 0; i < packet.NodeCount; i++)
            {
                packet.LayoutBoxesOut[i] = new LayoutBox(0f, 0f, 200f, 40f, 200f, 40f);
            }

            return true;
        }

        public RaviaRenderStats RedrawCached() => new(1, 4, 2, 0);
    }

    private sealed class ManagedRendererSession(Action? onDispose = null) : IDesktopWindowRendererSession
    {
        public bool IsBuiltInCpu => false;
        public IFrameRenderer FrameRenderer { get; } = new ManagedFakeRenderer();
        public RaviaGpuSurface? GpuSurface => null;
        public CpuFrameRenderer? CpuRenderer => null;
        public RaviaRendererInfo RendererInfo => RaviaRendererInfo.DefaultHardware;
        public int DisposeCount { get; private set; }

        public void Dispose()
        {
            DisposeCount++;
            onDispose?.Invoke();
        }
    }

    private sealed class ManagedStartupProbe(bool failProbe, Action? onSessionDispose = null) : IDesktopRendererStartupProbe
    {
        public bool IsSoftwareCompiled => true;
        public int MaxHardwareAttempts => 1;
        public int DisposeCount { get; private set; }

        public RaviaStartupProbeOutcome TryCreateHardware(int attemptIndex, bool disallowSystemSoftwareAdapter) =>
            failProbe
                ? RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.HardwareGpu, RaviaRendererFailureStage.SurfaceCreation, RaviaStatus.GpuInitFailed, "Injected failure")
                : RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.HardwareGpu, "ManagedFake");

        public RaviaStartupProbeOutcome TryCreateSystemSoftware() =>
            RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.SystemSoftwareGpu, RaviaRendererFailureStage.AdapterEnumeration, RaviaStatus.Unsupported);

        public RaviaStartupProbeOutcome TryCreateBuiltInCpu(uint physicalWidth, uint physicalHeight, ulong maxImageCacheBytes) =>
            RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.BuiltInCpu, RaviaRendererFailureStage.SoftwareInit, RaviaStatus.Unsupported);

        public RaviaStartupProbeOutcome TryCreateCpuPresenter(uint physicalWidth, uint physicalHeight, float dpiScale) =>
            RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.BuiltInCpu, RaviaRendererFailureStage.PresenterInit, RaviaStatus.Unsupported);

        public IDesktopWindowRendererSession TakeSession(RaviaGpuContext? context, in RaviaRendererSelectionResult selection, float dpiScale) =>
            new ManagedRendererSession(onSessionDispose);

        public void Dispose() => DisposeCount++;
    }

    private sealed class FakeManagedWindowBackend : INativeWindowBackend
    {
        private readonly Lock _queueLock = new();
        private readonly Queue<Action> _actions = new();
        private readonly CancellationTokenSource _shutdownCts = new();
        private readonly CancellationToken _shutdownToken;
        private readonly HostWindowLifecycleCoordinator _lifecycle;
        private readonly MacOsWindowBackend.MacOsWindowContextSnapshot _macContext;
        private readonly PerWindowBridgeContext _hostContext;
        private readonly nint _rawWindowHandle;
        private readonly nint _rawViewHandle;
        private ViewportMetrics _metrics;
        private Action<ViewportMetrics>? _onResize;
        private Action? _onWindowResignKey;
        private Action? _onCloseRequested;
        private Action? _onBecameKey;
        private int _hasPendingActions;
        private bool _closing;
        private int _disposedFlag;

        public FakeManagedWindowBackend(WindowOptions options, nint windowHandle, nint viewHandle)
        {
            _shutdownToken = _shutdownCts.Token;
            _rawWindowHandle = windowHandle;
            _rawViewHandle = viewHandle;
            _metrics = ViewportMetrics.FromLogical(options.LogicalWidth, options.LogicalHeight, 1f);
            long gen = MacOsWindowBackend.AllocateNextWindowGeneration();
            _lifecycle = new HostWindowLifecycleCoordinator(gen);
            _macContext = MacOsWindowBackend.CreateContextSnapshotForTesting(
                () => _rawWindowHandle,
                () => _rawViewHandle,
                _lifecycle);
            _hostContext = new PerWindowBridgeContext(this, options.Title);
            _ = _lifecycle.Publish(HostWindowLifecycleEvent.Created);
        }

        public HostWindowLifecycleCoordinator Lifecycle => _lifecycle;
        public IMacOsWindowContext MacContext => _macContext;
        public int DiscardImeCallCount { get; private set; }
        public int DisposeCount { get; private set; }
        public bool HandlesWereLiveDuringSessionDispose { get; set; }

        public nint NativeSurfaceHandle => _rawWindowHandle;
        public RaviaSurfaceKind SurfaceKind => RaviaSurfaceKind.None;
        public IBridgeHostContext? BridgeHostContext => _hostContext;
        public ViewportMetrics CurrentMetrics => _metrics;
        public bool ShouldClose => _closing;
        public bool HasPendingMainThreadActions => Volatile.Read(ref _hasPendingActions) != 0;

        public void SetCallbacks(Action<ViewportMetrics>? onResize, Action<KeyCode>? onKeyDown) =>
            SetInteractiveCallbacks(onResize, onKeyDown is null ? null : (k, _) => { onKeyDown(k); return true; }, null, null);

        public void SetInputCallbacks(Action<ViewportMetrics>? onResize, Action<KeyCode, KeyModifiers>? onKeyDown, Action<PointerInputEvent>? onPointer, Action? onWindowResignKey = null) =>
            SetInteractiveCallbacks(onResize, onKeyDown is null ? null : (k, m) => { onKeyDown(k, m); return true; }, null, onPointer, onWindowResignKey);

        public void SetInteractiveCallbacks(
            Action<ViewportMetrics>? onResize,
            Func<KeyCode, KeyModifiers, bool>? onKeyDown,
            TextInputCallback? onTextInput,
            Action<PointerInputEvent>? onPointer,
            Action? onWindowResignKey = null)
        {
            _onResize = onResize;
            _ = onKeyDown;
            _ = onTextInput;
            _ = onPointer;
            _onWindowResignKey = onWindowResignKey;
        }

        public void SetWindowLifecycleCallbacks(
            Action? onCloseRequested,
            Action<WindowState>? onStateChanged,
            Action? onBecameKey = null,
            Action? onPointerCancel = null,
            Action? onExpose = null)
        {
            _onCloseRequested = onCloseRequested;
            _ = onStateChanged;
            _onBecameKey = onBecameKey;
            _ = onPointerCancel;
            _ = onExpose;
        }

        public void DiscardImeMarkedText() => DiscardImeCallCount++;

        public void SimulateResize(float logicalW, float logicalH, float dpi)
        {
            float prevDpi = _metrics.DpiScale;
            _metrics = ViewportMetrics.FromLogical(logicalW, logicalH, dpi);
            if (MathF.Abs(prevDpi - dpi) > 0.0001f)
            {
                _ = _lifecycle.Publish(HostWindowLifecycleEvent.DpiChanged);
            }

            _onResize?.Invoke(_metrics);
        }

        public void SimulateResignKey()
        {
            _ = _lifecycle.Publish(HostWindowLifecycleEvent.Deactivated);
            _onWindowResignKey?.Invoke();
        }

        public void SimulateBecomeKey()
        {
            _ = _lifecycle.Publish(HostWindowLifecycleEvent.Activated);
            _onBecameKey?.Invoke();
        }

        public void SimulateUserClose() => _onCloseRequested?.Invoke();

        public void PostWakeup() { }
        public void WaitAndPumpEvents(double? timeoutSeconds) => _ = timeoutSeconds;
        public void RequestClose() => BeginClosing();

        public void BeginClosing()
        {
            if (_closing)
            {
                return;
            }

            _closing = true;
            if (!_shutdownCts.IsCancellationRequested)
            {
                _shutdownCts.Cancel();
            }

            lock (_queueLock)
            {
                _actions.Clear();
                Volatile.Write(ref _hasPendingActions, 0);
            }

            _ = _lifecycle.Publish(HostWindowLifecycleEvent.Closing);
        }

        public bool TryPostMainThreadAction(Action action)
        {
            if (_closing || Volatile.Read(ref _disposedFlag) != 0 || _shutdownCts.IsCancellationRequested)
            {
                return false;
            }

            lock (_queueLock)
            {
                if (_closing || Volatile.Read(ref _disposedFlag) != 0)
                {
                    return false;
                }

                _actions.Enqueue(action);
                Volatile.Write(ref _hasPendingActions, 1);
            }

            return true;
        }

        public void DrainMainThreadActions()
        {
            if (Volatile.Read(ref _hasPendingActions) == 0 || _closing)
            {
                return;
            }

            while (!_closing)
            {
                Action? next = null;
                lock (_queueLock)
                {
                    if (_actions.Count > 0)
                    {
                        next = _actions.Dequeue();
                    }

                    if (_actions.Count == 0)
                    {
                        Volatile.Write(ref _hasPendingActions, 0);
                    }
                }

                if (next is null)
                {
                    break;
                }

                next();
            }
        }

        public AutoreleasePoolScope EnterAutoreleasePool() => default;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposedFlag, 1) != 0)
            {
                return;
            }

            DisposeCount++;
            BeginClosing();
            _ = _lifecycle.Publish(HostWindowLifecycleEvent.Closed);
            _lifecycle.Dispose();
            _shutdownCts.Dispose();
        }

        private sealed class PerWindowBridgeContext(FakeManagedWindowBackend owner, string title) : IBridgeHostContext
        {
            public nint WindowHandle => owner._macContext.NsWindowHandle;
            public nint ViewHandle => owner._macContext.NsViewHandle;
            public nint ApplicationHandle => 0;
            public string ApplicationTitle => title;
            public bool IsMainThread => true;
            public CancellationToken ShutdownToken => owner._shutdownToken;
            public void PostMainThreadAction(Action action) => _ = owner.TryPostMainThreadAction(action);
            public bool TryPostMainThreadAction(Action action) => owner.TryPostMainThreadAction(action);
            public void RequestClose() => owner.BeginClosing();
            public void GetLogicalContentSize(out float width, out float height)
            {
                width = owner._metrics.LogicalWidth;
                height = owner._metrics.LogicalHeight;
            }

            public bool TryGetHostExtension<TExtension>([MaybeNullWhen(false)] out TExtension extension)
                where TExtension : class
            {
                if (owner._macContext is TExtension mac)
                {
                    extension = mac;
                    return true;
                }

                if (owner._lifecycle is TExtension life)
                {
                    extension = life;
                    return true;
                }

                extension = null;
                return false;
            }
        }
    }

    private sealed class ScriptedEventPump : IDesktopEventPump
    {
        private readonly Queue<Action<double?>> _steps = new();
        private readonly int _uiThreadId = Environment.CurrentManagedThreadId;
        private int _trailingEmptyWaits;
        public List<string> Trace { get; } = new();
        public List<double?> ObservedTimeouts { get; } = new();
        public Action? OnClearWakeupLatch { get; set; }
        public bool IsMainThread => Environment.CurrentManagedThreadId == _uiThreadId;
        public int WakeCount { get; private set; }
        public int ClearLatchCount { get; private set; }

        public void EnqueueStep(Action<double?> step) => _steps.Enqueue(step);

        public void Wake()
        {
            WakeCount++;
            Trace.Add("wake");
        }

        public void ClearWakeupLatch()
        {
            ClearLatchCount++;
            Trace.Add("clear-latch");
            OnClearWakeupLatch?.Invoke();
        }

        public void WaitAndPumpEvents(double? timeoutSeconds)
        {
            ObservedTimeouts.Add(timeoutSeconds);
            Trace.Add(timeoutSeconds.HasValue ? $"wait:{timeoutSeconds.Value:F3}" : "wait:inf");
            if (_steps.Count > 0)
            {
                _trailingEmptyWaits = 0;
                _steps.Dequeue()(timeoutSeconds);
                return;
            }

            if (++_trailingEmptyWaits > 32)
            {
                throw new TimeoutException("ScriptedEventPump exhausted all scripted steps without exiting the event loop.");
            }
        }
    }

    private sealed class AsyncToggleCloseGuard(bool allow) : IWindowCloseGuard
    {
        public int CallCount { get; private set; }
        public bool CanCloseNow() => false;
        public async ValueTask<bool> CanCloseAsync(CancellationToken cancellationToken = default)
        {
            CallCount++;
            await Task.Yield();
            return allow;
        }
    }

    private sealed class ThrowingCloseGuard : IWindowCloseGuard
    {
        public bool CanCloseNow() => throw new InvalidOperationException("Sync close guard boom");
        public ValueTask<bool> CanCloseAsync(CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Async close guard boom");
    }

    private sealed class CountingDisposable : IDisposable
    {
        public int DisposeCount { get; private set; }
        public void Dispose() => DisposeCount++;
    }

    private sealed class RecordingReporter : IRendererFailureReporter
    {
        public int CallCount { get; private set; }
        public RaviaRendererFailureInfo LastFailure { get; private set; }
        public void ReportTerminalFailure(in RaviaRendererFailureInfo failure, ReadOnlySpan<RaviaRendererAttemptRecord> attempts, bool isInteractiveSession)
        {
            CallCount++;
            LastFailure = failure;
        }
    }

    [Fact]
    public async Task MF3_LostWakeupTeardownGuardMultiWindowImeAndPresenterFailure()
    {
        // 1. Production ref-int lost-wakeup fence reads Volatile.Read(ref pendingFlag) strictly AFTER ClearWakeupLatch().
        var fencePump = new ScriptedEventPump();
        int pendingFlag = 0;
        fencePump.OnClearWakeupLatch = () => Volatile.Write(ref pendingFlag, 1);
        double? fencedRef = DesktopWindowLoopScheduler.ResolveWaitTimeoutWithFence(
            fencePump,
            candidateTimeout: null,
            ref pendingFlag,
            Array.Empty<DesktopWindowSession>());
        Assert.Equal(0.0, fencedRef);
        Assert.Equal(1, fencePump.ClearLatchCount);

        fencePump.OnClearWakeupLatch = null;
        int cleanFlag = 0;
        double? unfencedRef = DesktopWindowLoopScheduler.ResolveWaitTimeoutWithFence(
            fencePump,
            candidateTimeout: null,
            ref cleanFlag,
            Array.Empty<DesktopWindowSession>());
        Assert.Null(unfencedRef);

        // Also verify generic delegate overload ordering.
        fencePump.Trace.Clear();
        double? fenced = DesktopWindowLoopScheduler.ResolveWaitTimeoutWithFence(
            fencePump,
            candidateTimeout: null,
            hasPendingWork: () =>
            {
                fencePump.Trace.Add("recheck");
                return true;
            });
        Assert.Equal(0.0, fenced);
        Assert.Equal(["clear-latch", "recheck"], fencePump.Trace);

        // 2. Full DesktopWindowCoordinator multi-window run:
        //    - FlushAppRestoration must NOT fire on ordinary frames (only on last-window teardown!).
        //    - Window 2 DPI change fires DpiChanged ONLY on Window 2 (and not on same-DPI resize).
        //    - Focus loss during IME composition calls DiscardImeMarkedText().
        //    - OnMainWindowClose async guard closes secondary cleanly.
        var pump = new ScriptedEventPump();
        var backends = new List<FakeManagedWindowBackend>();
        int flushCount = 0;
        int releaseAppWideCount = 0;
        var dpiEventsW1 = new List<HostWindowLifecycleEvent>();
        var dpiEventsW2 = new List<HostWindowLifecycleEvent>();
        IRaviaWindow? win2 = null;
        var root1 = new OrchestrationRoot();
        var root2 = new OrchestrationRoot();
        int flushCountBeforeLastClose = -1;

        var coordinator = new DesktopWindowCoordinator(
            new WindowOptions("W1", 320f, 160f, ShutdownMode: WindowShutdownMode.OnMainWindowClose),
            appConfig: null,
            new DesktopCoordinatorHostHooks
            {
                EventPump = pump,
                UsesNativeGpuContext = false,
                QueryIsSoftwareCompiled = static () => true,
                GetDefaultFailureReporter = static _ => new ConsoleRendererFailureReporter(),
                CreateBackend = (opts, isPrimary, _) =>
                {
                    nint winHandle = isPrimary ? (nint)0x1001 : (nint)0x2002;
                    nint viewHandle = isPrimary ? (nint)0x1101 : (nint)0x2202;
                    var b = new FakeManagedWindowBackend(opts, winHandle, viewHandle);
                    backends.Add(b);
                    return b;
                },
                CreateStartupProbe = (_, _, _) => new ManagedStartupProbe(failProbe: false),
                FlushAppRestoration = () => flushCount++,
                ReleaseAppWideResources = () => releaseAppWideCount++,
            });

        // Step 1 (first wait): open Window 2, test IME resign-key on W1, test DPI isolation on W2, confirm flushCount == 0!
        pump.EnqueueStep(timeout =>
        {
            _ = timeout;
            flushCountBeforeLastClose = flushCount;

            _ = backends[0].Lifecycle.Subscribe(evt =>
            {
                if (evt == HostWindowLifecycleEvent.DpiChanged)
                {
                    dpiEventsW1.Add(evt);
                }
            });

            // IME composition + focus loss on Window 1.
            DesktopWindowSession s1 = coordinator.Sessions[0];
            Assert.True(s1.Controller.HandleKeyDown(KeyCode.Tab));
            _ = s1.Controller.StepIfDirty();
            Assert.True(s1.Controller.HandleImeSetMarkedText("nihon"u8, 5, 0, -1, 0));
            backends[0].SimulateResignKey();
            Assert.Equal(1, backends[0].DiscardImeCallCount);

            // Open Window 2 on main thread with an async close guard that permits closing.
            var asyncGuard = new AsyncToggleCloseGuard(allow: true);
            ValueTask<IRaviaWindow?> openTask = coordinator.OpenWindowAsync(
                new WindowCreateOptions("W2", 320f, 160f, CloseGuard: asyncGuard),
                () => root2);
            Assert.True(openTask.IsCompleted);
            win2 = openTask.Result;
            Assert.NotNull(win2);
            _ = backends[1].Lifecycle.Subscribe(evt =>
            {
                if (evt == HostWindowLifecycleEvent.DpiChanged)
                {
                    dpiEventsW2.Add(evt);
                }
            });

            // Same-DPI resize on W2 must NOT emit DpiChanged; DPI change 1x -> 2x emits exactly once on W2 only.
            backends[1].SimulateResize(400f, 200f, 1f);
            Assert.Empty(dpiEventsW2);
            backends[1].SimulateResize(400f, 200f, 2f);
            Assert.Single(dpiEventsW2);
            Assert.Empty(dpiEventsW1);
            Assert.Equal(1f, coordinator.Sessions[0].Controller.CurrentMetrics.DpiScale);
            Assert.Equal(2f, coordinator.Sessions[1].Controller.CurrentMetrics.DpiScale);
        });

        // Step 2: close Window 1 (OnMainWindowClose) -> evaluates W2 async close guard via RaviaUiSynchronizationContext
        // without blocking the UI thread, then closes both windows cleanly.
        Task<bool>? mainCloseTask = null;
        pump.EnqueueStep(_ =>
        {
            Assert.Equal(0, flushCount);
            mainCloseTask = coordinator.MainWindow!.CloseAsync(force: false).AsTask();
        });

        int rc = coordinator.RunPrimary(new ComponentScene<OrchestrationRoot>(root1));
        Assert.Equal(0, rc);
        Assert.NotNull(mainCloseTask);
        Assert.True(mainCloseTask!.IsCompletedSuccessfully);
        Assert.True(await mainCloseTask);
        Assert.Equal(0, flushCountBeforeLastClose);
        Assert.Equal(1, flushCount);
        Assert.Equal(1, releaseAppWideCount);
        Assert.Equal(1, root1.UnmountCount);
        Assert.Equal(1, root2.UnmountCount);
        Assert.Equal(1, backends[0].DisposeCount);
        Assert.Equal(1, backends[1].DisposeCount);

        // 3. Post-open presenter/surface failure: unattached backend & probe disposed once, and explicit coordinator's
        //    hook default failure reporter is NOT hijacked when MacOsDesktopHostProvider is globally registered.
        RaviaDesktopHostRegistry.ResetForTesting();
        MacOsDesktopHostProvider.RegisterDefaultDesktopHost();
        try
        {
            var failReporter = new RecordingReporter();
            var failBackends = new List<FakeManagedWindowBackend>();
            var failProbes = new List<ManagedStartupProbe>();
            var failCoordinator = new DesktopWindowCoordinator(
                new WindowOptions("FailStartup", 320f, 160f),
                RaviaAppBuilder.Create()
                    .UseRendererArgs(["--renderer=hardware"])
                    .BuildConfiguration(),
                new DesktopCoordinatorHostHooks
                {
                    EventPump = new ScriptedEventPump(),
                    UsesNativeGpuContext = false,
                    QueryIsSoftwareCompiled = static () => true,
                    GetDefaultFailureReporter = _ => failReporter,
                    CreateBackend = (opts, _, _) =>
                    {
                        var b = new FakeManagedWindowBackend(opts, (nint)0x3003, (nint)0x3303);
                        failBackends.Add(b);
                        return b;
                    },
                    CreateStartupProbe = (_, _, _) =>
                    {
                        var p = new ManagedStartupProbe(failProbe: true);
                        failProbes.Add(p);
                        return p;
                    },
                });
            int failRc = failCoordinator.RunPrimary(new ComponentScene<OrchestrationRoot>(new OrchestrationRoot()));
            Assert.Equal(1, failRc);
            Assert.Single(failBackends);
            Assert.Equal(1, failBackends[0].DisposeCount);
            Assert.Single(failProbes);
            Assert.Equal(1, failProbes[0].DisposeCount);
            Assert.Equal(1, failReporter.CallCount);
        }
        finally
        {
            RaviaDesktopHostRegistry.ResetForTesting();
        }

        // 4. Background-thread CloseAsync marshals cleanly onto the UI thread via TryPostManagerAction.
        var bgPump = new ScriptedEventPump();
        Task<bool>? bgCloseTask = null;
        int bgThreadId = 0;
        int uiThreadId = Environment.CurrentManagedThreadId;
        var bgCoordinator = new DesktopWindowCoordinator(
            new WindowOptions("BgClosePrimary", 320f, 160f),
            appConfig: null,
            new DesktopCoordinatorHostHooks
            {
                EventPump = bgPump,
                UsesNativeGpuContext = false,
                QueryIsSoftwareCompiled = static () => true,
                GetDefaultFailureReporter = static _ => new ConsoleRendererFailureReporter(),
                CreateBackend = static (opts, _, _) => new FakeManagedWindowBackend(opts, (nint)0x4004, (nint)0x4404),
                CreateStartupProbe = static (_, _, _) => new ManagedStartupProbe(failProbe: false),
            });

        bgPump.EnqueueStep(_ =>
        {
            IRaviaWindow primary = bgCoordinator.MainWindow!;
            bgCloseTask = Task.Run(async () =>
            {
                bgThreadId = Environment.CurrentManagedThreadId;
                return await primary.CloseAsync(force: true);
            });
            SpinWait.SpinUntil(() => bgCoordinator.HasPendingManagerActions, TimeSpan.FromSeconds(5));
        });

        int bgRc = bgCoordinator.RunPrimary(new ComponentScene<OrchestrationRoot>(new OrchestrationRoot()));
        Assert.Equal(0, bgRc);
        Assert.NotNull(bgCloseTask);
        Assert.True(await bgCloseTask!);
        Assert.NotEqual(0, bgThreadId);
        Assert.NotEqual(uiThreadId, bgThreadId);

        // 5. Background-thread CloseAsync when IWindowCloseGuard.CanCloseNow() throws synchronously:
        //    exception propagates cleanly to caller's Task without crashing DrainManagerActions or hanging.
        var throwGuardPump = new ScriptedEventPump();
        Task<bool>? throwingBgClose = null;
        var throwGuardCoordinator = new DesktopWindowCoordinator(
            new WindowOptions("ThrowGuardPrimary", 320f, 160f, CloseGuard: new ThrowingCloseGuard()),
            appConfig: null,
            new DesktopCoordinatorHostHooks
            {
                EventPump = throwGuardPump,
                UsesNativeGpuContext = false,
                QueryIsSoftwareCompiled = static () => true,
                GetDefaultFailureReporter = static _ => new ConsoleRendererFailureReporter(),
                CreateBackend = static (opts, _, _) => new FakeManagedWindowBackend(opts, (nint)0x5005, (nint)0x5505),
                CreateStartupProbe = static (_, _, _) => new ManagedStartupProbe(failProbe: false),
            });

        throwGuardPump.EnqueueStep(_ =>
        {
            IRaviaWindow primary = throwGuardCoordinator.MainWindow!;
            throwingBgClose = Task.Run(() => primary.CloseAsync(force: false).AsTask());
            SpinWait.SpinUntil(() => throwGuardCoordinator.HasPendingManagerActions, TimeSpan.FromSeconds(5));
        });
        throwGuardPump.EnqueueStep(timeout =>
        {
            _ = timeout;
            _ = throwGuardCoordinator.MainWindow!.CloseAsync(force: true);
        });

        Assert.Equal(0, throwGuardCoordinator.RunPrimary(new ComponentScene<OrchestrationRoot>(new OrchestrationRoot())));
        Assert.NotNull(throwingBgClose);
        InvalidOperationException guardEx = await Assert.ThrowsAsync<InvalidOperationException>(() => throwingBgClose!);
        Assert.Contains("Sync close guard boom", guardEx.Message, StringComparison.Ordinal);

        // 6. TryPostManagerAction & OpenWindowAsync after Dispose() return false/null (zero ObjectDisposedException).
        Assert.False(throwGuardCoordinator.TryPostManagerAction(static () => { }));
        Assert.Null(await throwGuardCoordinator.OpenWindowAsync(new WindowCreateOptions("Late", 200f, 100f), () => new OrchestrationRoot()));
    }

    [Fact]
    public void MF4_PerWindowHostContextBorrowedHandlesGenerationAndRaviaView()
    {
        // 1. Two windows acquire distinct IRaviaWindow.HostContext, distinct WindowGeneration,
        //    and ManagerBridgeHostContext explicitly refuses to alias window-scoped IMacOsWindowContext / IHostWindowLifecycle.
        var pump = new ScriptedEventPump();
        var backends = new List<FakeManagedWindowBackend>();
        var w2Events = new List<HostWindowLifecycleEvent>();
        bool w2HandlesLiveDuringSessionDispose = false;
        long gen1 = 0;
        long gen2 = 0;
        long gen3 = 0;
        int w1WorkerDelivered = 0;
        int w2WorkerDelivered = 0;
        bool postAfterW2Closing = true;

        var root1 = new OrchestrationRoot();
        var root2 = new OrchestrationRoot();
        var root3 = new OrchestrationRoot();

        using var macManagerForContextCheck = new MacOsWindowManager(new WindowOptions("NonAliasCheck", 320f, 160f), appConfig: null);

        var coordinator = new DesktopWindowCoordinator(
            new WindowOptions("W1", 320f, 160f, ShutdownMode: WindowShutdownMode.OnLastWindowClose),
            appConfig: null,
            new DesktopCoordinatorHostHooks
            {
                EventPump = pump,
                UsesNativeGpuContext = false,
                QueryIsSoftwareCompiled = static () => true,
                GetDefaultFailureReporter = static _ => new ConsoleRendererFailureReporter(),
                CreateBackend = (opts, isPrimary, _) =>
                {
                    // Window 2 and Window 3 intentionally reuse the SAME numeric OS handle (0x2002)
                    // to prove recycled handles get a strictly higher WindowGeneration.
                    nint winHandle = isPrimary ? (nint)0x1001 : (nint)0x2002;
                    nint viewHandle = isPrimary ? (nint)0x1101 : (nint)0x2202;
                    var b = new FakeManagedWindowBackend(opts, winHandle, viewHandle);
                    backends.Add(b);
                    return b;
                },
                CreateStartupProbe = (backend, _, _) => new ManagedStartupProbe(
                    failProbe: false,
                    onSessionDispose: () =>
                    {
                        if (backend is FakeManagedWindowBackend fb && fb.NativeSurfaceHandle == (nint)0x2002 && !w2HandlesLiveDuringSessionDispose)
                        {
                            // Handles MUST still be non-zero during Step 4 presentation disposal (before Closed).
                            w2HandlesLiveDuringSessionDispose = fb.MacContext.NsWindowHandle == (nint)0x2002 &&
                                fb.MacContext.NsViewHandle == (nint)0x2202 &&
                                !fb.Lifecycle.IsClosed;
                        }
                    }),
            });

        // Verify ManagerBridgeHostContext NEVER aliases IMacOsWindowContext / IHostWindowLifecycle.
        var nonAliasingCtx = new MacOsWindowManager.ManagerBridgeHostContext(macManagerForContextCheck, coordinator);
        Assert.False(nonAliasingCtx.TryGetHostExtension<IMacOsWindowContext>(out IMacOsWindowContext? aliasedMac));
        Assert.Null(aliasedMac);
        Assert.False(nonAliasingCtx.TryGetHostExtension<IHostWindowLifecycle>(out IHostWindowLifecycle? aliasedLife));
        Assert.Null(aliasedLife);

        IBridgeHostContext? ctx1 = null;
        IBridgeHostContext? ctx2 = null;
        IBridgeHostContext? ctx3 = null;

        pump.EnqueueStep(timeout =>
        {
            _ = timeout;
            IRaviaWindow w1 = coordinator.MainWindow!;
            ctx1 = w1.HostContext;
            Assert.NotNull(ctx1);
            Assert.True(ctx1!.TryGetHostExtension<IMacOsWindowContext>(out IMacOsWindowContext? mac1));
            gen1 = mac1!.WindowGeneration;
            Assert.Equal((nint)0x1001, mac1.NsWindowHandle);

            IRaviaWindow w2 = coordinator.OpenWindowAsync(new WindowCreateOptions("W2", 320f, 160f), () => root2).Result!;
            ctx2 = w2.HostContext;
            Assert.NotNull(ctx2);
            Assert.NotSame(ctx1, ctx2);
            Assert.True(ctx2!.TryGetHostExtension<IMacOsWindowContext>(out IMacOsWindowContext? mac2));
            Assert.True(ctx2.TryGetHostExtension<IHostWindowLifecycle>(out IHostWindowLifecycle? life2));
            gen2 = mac2!.WindowGeneration;
            Assert.True(gen2 > gen1);
            _ = life2!.Subscribe(evt => w2Events.Add(evt));

            // Queue worker updates to W1 and W2, then close W2 before draining.
            Assert.True(ctx1.TryPostMainThreadAction(() =>
            {
                w1WorkerDelivered++;
                root1.ApplyWorkerNote("w1-ok");
            }));
            Assert.True(ctx2.TryPostMainThreadAction(() =>
            {
                w2WorkerDelivered++;
                root2.ApplyWorkerNote("w2-stale");
            }));

            Assert.True(w2.CloseAsync(force: true).Result);
            postAfterW2Closing = ctx2.TryPostMainThreadAction(() => w2WorkerDelivered++);
        });

        pump.EnqueueStep(_ =>
        {
            // W2 is now fully torn down: Closed fired after presentation disposal, handles are 0, W1 unaffected.
            Assert.True(ctx2!.TryGetHostExtension<IMacOsWindowContext>(out IMacOsWindowContext? mac2Closed));
            Assert.True(ctx2.TryGetHostExtension<IHostWindowLifecycle>(out IHostWindowLifecycle? life2Closed));
            Assert.True(life2Closed!.IsClosed);
            Assert.True(ctx2.ShutdownToken.IsCancellationRequested);
            Assert.Equal(0, mac2Closed!.NsWindowHandle);
            Assert.Equal(0, mac2Closed.NsViewHandle);

            // Reopen W3 with recycled handle 0x2002 -> strictly higher WindowGeneration.
            IRaviaWindow w3 = coordinator.OpenWindowAsync(new WindowCreateOptions("W3", 320f, 160f), () => root3).Result!;
            ctx3 = w3.HostContext;
            Assert.True(ctx3!.TryGetHostExtension<IMacOsWindowContext>(out IMacOsWindowContext? mac3));
            gen3 = mac3!.WindowGeneration;
            Assert.Equal((nint)0x2002, mac3.NsWindowHandle);
            Assert.True(gen3 > gen2);

            // Close W3 and W1 to finish cleanly.
            Assert.True(w3.CloseAsync(force: true).Result);
            Assert.True(coordinator.MainWindow!.CloseAsync(force: true).Result);
        });

        int rc = coordinator.RunPrimary(new ComponentScene<OrchestrationRoot>(root1));
        Assert.Equal(0, rc);
        Assert.False(postAfterW2Closing);
        Assert.Equal(1, w1WorkerDelivered);
        Assert.Equal(0, w2WorkerDelivered);
        Assert.Equal("w1-ok", root1.LastWorkerNote);
        Assert.Equal(string.Empty, root2.LastWorkerNote);
        Assert.True(w2HandlesLiveDuringSessionDispose);
        Assert.Equal([HostWindowLifecycleEvent.Closing, HostWindowLifecycleEvent.Closed], w2Events);

        // Idempotent second Dispose() does not throw or re-fire Closed.
        backends[1].Dispose();
        Assert.Equal(1, backends[1].DisposeCount);
        Assert.Equal([HostWindowLifecycleEvent.Closing, HostWindowLifecycleEvent.Closed], w2Events);

        // 2. Embedded RaviaView D4 semantics: detach zeroes NsWindowHandle WITHOUT firing Closed (re-attach works);
        //    Dispose() cancels ShutdownToken BEFORE Closing, fires Closed, and keeps ShutdownToken readable after Dispose().
        nint attachedWindow = (nint)0x9001;
        nint embeddedView = (nint)0x9901;
        long embeddedGen = MacOsWindowBackend.AllocateNextWindowGeneration();
        using var embeddedLifecycle = new HostWindowLifecycleCoordinator(embeddedGen);
        var embeddedEvents = new List<HostWindowLifecycleEvent>();
        bool tokenCanceledInClosing = false;
        bool tokenCanceledInClosed = false;

        var embeddedCtx = new RaviaView.EmbeddedBridgeHostContext(
            "EmbeddedProbe",
            Environment.CurrentManagedThreadId,
            embeddedLifecycle,
            () => attachedWindow,
            () => embeddedView);

        RaviaAppConfiguration embeddedCfg = RaviaAppBuilder.Create().UseRoot<OrchestrationRoot>().BuildConfiguration();
        using var embeddedRuntime = new RaviaEmbeddedRuntime(
            embeddedCfg,
            embeddedCtx,
            onHostInfrastructureReady: (extTex, tok) => embeddedCtx.AttachHostInfrastructure(extTex, tok));
        embeddedCtx.AttachRuntime(embeddedRuntime);

        _ = embeddedLifecycle.Subscribe(evt =>
        {
            embeddedEvents.Add(evt);
            if (evt == HostWindowLifecycleEvent.Closing)
            {
                tokenCanceledInClosing = embeddedCtx.ShutdownToken.IsCancellationRequested;
            }
            else if (evt == HostWindowLifecycleEvent.Closed)
            {
                tokenCanceledInClosed = embeddedCtx.ShutdownToken.IsCancellationRequested;
            }
        });
        Assert.True(embeddedLifecycle.Publish(HostWindowLifecycleEvent.Created));

        Assert.True(embeddedCtx.TryGetHostExtension<IMacOsWindowContext>(out IMacOsWindowContext? embMac));
        Assert.True(embeddedCtx.TryGetHostExtension<IHostWindowLifecycle>(out IHostWindowLifecycle? embLife));
        Assert.Equal((nint)0x9001, embMac!.NsWindowHandle);
        Assert.Equal((nint)0x9901, embMac.NsViewHandle);
        Assert.Equal(embeddedGen, embMac.WindowGeneration);

        // Detach from superview -> NsWindowHandle becomes 0, view stays alive & NOT closed!
        attachedWindow = 0;
        Assert.Equal(0, embMac.NsWindowHandle);
        Assert.Equal((nint)0x9901, embMac.NsViewHandle);
        Assert.False(embLife!.IsClosed);
        Assert.True(embeddedCtx.TryPostMainThreadAction(static () => { }));

        // Re-attach to a new host window -> same WindowGeneration, live handle restored!
        attachedWindow = (nint)0x9002;
        Assert.Equal((nint)0x9002, embMac.NsWindowHandle);
        Assert.Equal(embeddedGen, embMac.WindowGeneration);
        Assert.False(embLife.IsClosed);

        // Dispose sequence (matches RaviaView.Dispose()): CancelShutdownToken -> BeginClosing -> runtime.Dispose() -> Closed.
        embeddedRuntime.CancelShutdownToken();
        embeddedCtx.BeginClosing();
        Assert.True(tokenCanceledInClosing);
        Assert.False(embeddedCtx.TryPostMainThreadAction(static () => { }));
        Assert.Equal((nint)0x9002, embMac.NsWindowHandle);
        Assert.False(embLife.IsClosed);

        embeddedRuntime.Dispose();
        Assert.True(embeddedLifecycle.Publish(HostWindowLifecycleEvent.Closed));
        Assert.True(tokenCanceledInClosed);
        Assert.True(embeddedCtx.ShutdownToken.IsCancellationRequested);
        Assert.True(embeddedRuntime.ShutdownToken.IsCancellationRequested);
        Assert.True(embLife.IsClosed);
        Assert.Equal(0, embMac.NsWindowHandle);
        Assert.Equal(0, embMac.NsViewHandle);
        Assert.Equal([HostWindowLifecycleEvent.Created, HostWindowLifecycleEvent.Closing, HostWindowLifecycleEvent.Closed], embeddedEvents);

        // 3. Throwing Closing/Closed lifecycle subscribers still release RaviaView & DesktopWindowSession resources cleanly.
        using var throwLifecycle = new HostWindowLifecycleCoordinator(MacOsWindowBackend.AllocateNextWindowGeneration());
        _ = throwLifecycle.Subscribe(evt =>
        {
            if (evt is HostWindowLifecycleEvent.Closing or HostWindowLifecycleEvent.Closed)
            {
                throw new InvalidOperationException($"Subscriber boom on {evt}");
            }
        });
        Assert.True(throwLifecycle.Publish(HostWindowLifecycleEvent.Created));
        var throwEmbCtx = new RaviaView.EmbeddedBridgeHostContext(
            "ThrowEmbedded",
            Environment.CurrentManagedThreadId,
            throwLifecycle,
            static () => (nint)0xA001,
            static () => (nint)0xA101);
        var throwEmbRuntime = new RaviaEmbeddedRuntime(
            RaviaAppBuilder.Create().UseRoot<OrchestrationRoot>().BuildConfiguration(),
            throwEmbCtx,
            onHostInfrastructureReady: (extTex, tok) => throwEmbCtx.AttachHostInfrastructure(extTex, tok));
        throwEmbCtx.AttachRuntime(throwEmbRuntime);
        var restorationDisp = new CountingDisposable();
        var overlayDisp = new CountingDisposable();
        var metalViewDisp = new CountingDisposable();

        InvalidOperationException rvEx = Assert.Throws<InvalidOperationException>(() =>
            RaviaView.DisposeManagedSequence(
                throwEmbRuntime,
                throwEmbCtx,
                throwLifecycle,
                restorationDisp,
                overlayDisp,
                metalViewDisp));
        Assert.Contains("Closing", rvEx.Message, StringComparison.Ordinal);
        Assert.True(throwEmbRuntime.IsDisposed);
        Assert.True(throwEmbCtx.ShutdownToken.IsCancellationRequested);
        Assert.True(throwLifecycle.IsClosed);
        Assert.Equal(1, restorationDisp.DisposeCount);
        Assert.Equal(1, overlayDisp.DisposeCount);
        Assert.Equal(1, metalViewDisp.DisposeCount);

        // DesktopWindowSession.Dispose() with throwing Closing & Closed subscribers still disposes renderer session & backend.
        int sessionDisposeCount = 0;
        var sessionThrowBackend = new FakeManagedWindowBackend(new WindowOptions("ThrowSession", 320f, 160f), (nint)0xB001, (nint)0xB101);
        _ = sessionThrowBackend.Lifecycle.Subscribe(evt =>
        {
            if (evt is HostWindowLifecycleEvent.Closing or HostWindowLifecycleEvent.Closed)
            {
                throw new InvalidOperationException($"Session subscriber boom on {evt}");
            }
        });
        var sessionThrowRoot = new OrchestrationRoot();
        using var dummyCoord = new DesktopWindowCoordinator(
            new WindowOptions("Dummy", 320f, 160f),
            appConfig: null,
            new DesktopCoordinatorHostHooks
            {
                EventPump = new ScriptedEventPump(),
                UsesNativeGpuContext = false,
                GetDefaultFailureReporter = static _ => new ConsoleRendererFailureReporter(),
                CreateBackend = static (o, _, _) => new FakeManagedWindowBackend(o, 1, 2),
                CreateStartupProbe = static (_, _, _) => new ManagedStartupProbe(failProbe: false),
            });
        using var throwExtTex = new ExternalTextureHost(static _ => true);
        using var throwBridge = new RaviaBridgeServices();
        var throwingSession = new DesktopWindowSession(
            dummyCoord,
            new WindowId(99),
            isMainWindow: true,
            new WindowOptions("ThrowSession", 320f, 160f),
            new ComponentScene<OrchestrationRoot>(sessionThrowRoot),
            throwBridge,
            imageFetcherFactory: null,
            videoPlayerFactory: null,
            customNativeHostBackend: null,
            throwExtTex,
            sessionThrowBackend,
            gpuContext: null,
            new ManagedRendererSession(() => sessionDisposeCount++));

        InvalidOperationException sessEx = Assert.Throws<InvalidOperationException>(() => throwingSession.Dispose());
        Assert.Contains("Closing", sessEx.Message, StringComparison.Ordinal);
        Assert.Equal(1, sessionThrowRoot.UnmountCount);
        Assert.Equal(1, sessionDisposeCount);
        Assert.Equal(1, sessionThrowBackend.DisposeCount);
        Assert.True(sessionThrowBackend.Lifecycle.IsClosed);
    }
}
