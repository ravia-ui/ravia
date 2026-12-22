using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Host.MacOS.Bridge;
using Xunit;

namespace Ravia.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneDW3cBackgroundAndCrashTests
{
    private sealed class FaultingChild : RaviaComponent
    {
        public bool ShouldThrowInRender { get; set; }

        public override void Render(scoped ref FrameBuilder builder)
        {
            ComponentId selfId = builder.OwnerId;
            if (ShouldThrowInRender)
            {
                throw new InvalidOperationException("ErrorBoundary child boom");
            }

            _ = builder.Box(Style.Default with { Width = Dimension.Px(10f), Height = Dimension.Px(10f) }, selfId.Value, 1u);
        }

        public void TriggerAsyncFault()
        {
            RunAsync(static async () =>
            {
                await Task.Yield();
                throw new ApplicationException("RunAsync boom");
            });
        }
    }

    private sealed class ErrorBoundaryHostRoot : RaviaComponent
    {
        public FaultingChild? Child { get; private set; }
        public bool FaultChild { get; set; }
        public int FallbackRenders { get; private set; }

        public void MarkDirty() => StateHasChanged();

        public void TriggerAsyncFault()
        {
            RunAsync(static async () =>
            {
                await Task.Yield();
                throw new ApplicationException("RunAsync boom");
            });
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 2u, 1u, out ErrorBoundary? eb, out ComponentId ebId))
            {
                eb = new ErrorBoundary();
                ebId = b.MountChild(selfId, 2u, 1u, eb);
            }

            eb.ChildContent = new RenderFragment(this, selfId, static (object owner, scoped ref FrameBuilder fb, ComponentId ownerId, uint _) =>
            {
                var self = (ErrorBoundaryHostRoot)owner;
                if (!fb.TryGetChild(ownerId, 21u, 1u, out FaultingChild? child, out ComponentId childId))
                {
                    child = new FaultingChild();
                    childId = fb.MountChild(ownerId, 21u, 1u, child);
                    self.Child = child;
                }

                child.ShouldThrowInRender = self.FaultChild;
                fb.RenderChild(child, childId, paramsChanged: true);
            });
            eb.ErrorContent = new RenderFragment<Exception>(this, selfId, static (object owner, scoped ref FrameBuilder fb, ComponentId ownerId, uint _, in Exception _) =>
            {
                var self = (ErrorBoundaryHostRoot)owner;
                self.FallbackRenders++;
                _ = fb.Box(Style.Default with { Width = Dimension.Px(30f), Height = Dimension.Px(10f) }, ownerId.Value, 22u);
            });
            b.RenderChild(eb, ebId, paramsChanged: true);
        }
    }

    private sealed class DummyFrameRenderer : IFrameRenderer
    {
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }
        public RaviaRenderStats RenderFrame(FrameArena arena) => default;
        public RaviaRenderStats RedrawCached() => default;
    }

    // ---- MF #3 ----

    [Fact]
    public async Task BackgroundTasks_ColdStaticRegistry_HeadlessContext_RetryExpire_AndNamespacedJobId()
    {
        const string taskId = "dev.raviaui.test.cold.sync";
        const string retryTaskId = "dev.raviaui.test.cold.retry";
        const string expireTaskId = "dev.raviaui.test.cold.expire";

        try
        {
            // 1. Request validation: empty ID, negative delay, periodic < 15 min.
            using var bridge = new InMemoryRaviaBridge();
            BackgroundTaskScheduleResult emptyRes = await bridge.BackgroundTasks.ScheduleAsync(new BackgroundTaskRequest(TaskId: ""));
            Assert.Equal(BackgroundTaskScheduleStatus.InvalidRequest, emptyRes.Status);
            Assert.False(emptyRes.IsScheduled);

            BackgroundTaskScheduleResult negDelayRes = await bridge.BackgroundTasks.ScheduleAsync(
                new BackgroundTaskRequest(TaskId: taskId, MinimumDelay: TimeSpan.FromSeconds(-1)));
            Assert.Equal(BackgroundTaskScheduleStatus.InvalidRequest, negDelayRes.Status);

            BackgroundTaskScheduleResult shortPeriodicRes = await bridge.BackgroundTasks.ScheduleAsync(
                new BackgroundTaskRequest(TaskId: taskId, PeriodicInterval: TimeSpan.FromMinutes(5)));
            Assert.Equal(BackgroundTaskScheduleStatus.InvalidRequest, shortPeriodicRes.Status);

            // 2. Namespaced Android JobScheduler IDs: 0x5256_0000 | (fnv1a & 0xFFFF).
            int jobId1 = BackgroundTaskHandlerRegistry.ComputeStableJobId(taskId);
            int jobId1Repeat = BackgroundTaskHandlerRegistry.ComputeStableJobId(taskId);
            int jobId2 = BackgroundTaskHandlerRegistry.ComputeStableJobId(retryTaskId);
            Assert.Equal(jobId1, jobId1Repeat);
            Assert.Equal(0x5256_0000, jobId1 & unchecked((int)0xFFFF_0000));
            Assert.True(jobId1 > 0);
            Assert.NotEqual(jobId1, jobId2);

            // 3. Process-early static BackgroundTaskHandlerRegistry + lazy headless BackgroundTaskContext (zero UI).
            BackgroundTaskHandlerRegistry.SetActiveHostServices(null, null);
            using var headlessBridge = new InMemoryRaviaBridge();
            _ = await headlessBridge.SecureStore.SetAsync("app", "sync_token", "tok_headless");
            BackgroundTaskHandlerRegistry.SetHeadlessServiceFactory(() => (headlessBridge, headlessBridge));

            string? observedToken = null;
            bool servicesNonNull = false;
            BackgroundTaskHandlerRegistry.Register(taskId, async (ctx, ct) =>
            {
                servicesNonNull = ctx.Services is not null;
                SecureStoreResult secret = await ctx.Bridge.SecureStore.GetAsync("app", "sync_token", ct);
                observedToken = secret.Value;
                return BackgroundTaskExecutionResult.Completed;
            });

            // Verify standalone cold context (no UI bridge passed) resolves headless Bridge & Services lazily!
            var coldContext = new BackgroundTaskContext(taskId, BackgroundTaskKind.AppRefresh);
            Assert.True(BackgroundTaskHandlerRegistry.TryGet(taskId, out IBackgroundTaskHandler? coldHandler));
            BackgroundTaskExecutionResult coldResult = await coldHandler.ExecuteAsync(coldContext, CancellationToken.None);
            Assert.Equal(BackgroundTaskExecutionResult.Completed, coldResult);
            Assert.True(servicesNonNull);
            Assert.Equal("tok_headless", observedToken);

            // 4. Schedule, inspect pending, execute Completed / Retry / Cooperative CTS Expiration, TooManyPending, Cancel / CancelAll.
            var bg = new InMemoryBackgroundTasks();
            bg.RegisterHandler(retryTaskId, static (_, _) => ValueTask.FromResult(BackgroundTaskExecutionResult.Retry));
            bg.RegisterHandler(expireTaskId, static (_, ct) =>
            {
                ct.ThrowIfCancellationRequested();
                return ValueTask.FromResult(BackgroundTaskExecutionResult.Completed);
            });

            BackgroundTaskScheduleResult ok1 = await bg.ScheduleAsync(new BackgroundTaskRequest(
                taskId,
                BackgroundTaskKind.Processing,
                MinimumDelay: TimeSpan.FromMinutes(15),
                Constraints: new BackgroundTaskConstraints(RequiresNetwork: true, RequiresCharging: true)));
            Assert.True(ok1.IsScheduled);

            BackgroundTaskScheduleResult ok2 = await bg.ScheduleAsync(new BackgroundTaskRequest(retryTaskId));
            Assert.True(ok2.IsScheduled);

            IReadOnlyList<string> pending = await bg.GetPendingTaskIdsAsync();
            Assert.Contains(taskId, pending);
            Assert.Contains(retryTaskId, pending);

            // Completed removes non-periodic request; Retry retains it for OS backoff.
            Assert.Equal(BackgroundTaskExecutionResult.Completed, await bg.TriggerAsync(taskId));
            Assert.DoesNotContain(taskId, await bg.GetPendingTaskIdsAsync());

            Assert.Equal(BackgroundTaskExecutionResult.Retry, await bg.TriggerAsync(retryTaskId));
            Assert.Contains(retryTaskId, await bg.GetPendingTaskIdsAsync());

            // Cooperative expiration cancels CTS and records WasExpired = true.
            Assert.Equal(BackgroundTaskExecutionResult.Retry, await bg.TriggerExpirationAsync(expireTaskId));
            Assert.Contains(bg.ExecutionHistory, r => r.TaskId == expireTaskId && r.WasExpired);

            // TooManyPending mapping (Android >100-job UID cap / iOS BGTaskSchedulerErrorCode).
            bg.SimulateTooManyPending = true;
            BackgroundTaskScheduleResult tooMany = await bg.ScheduleAsync(new BackgroundTaskRequest(expireTaskId));
            Assert.Equal(BackgroundTaskScheduleStatus.TooManyPending, tooMany.Status);
            bg.SimulateTooManyPending = false;

            // CancelAsync & CancelAllAsync.
            Assert.True(await bg.CancelAsync(retryTaskId));
            Assert.False(await bg.CancelAsync(retryTaskId));
            _ = await bg.ScheduleAsync(new BackgroundTaskRequest(taskId));
            await bg.CancelAllAsync();
            Assert.Empty(await bg.GetPendingTaskIdsAsync());

            // Graceful macOS & unsupported adapters report IsSupported == false and Unavailable.
            Assert.False(MacOsBackgroundTasks.Instance.IsSupported);
            BackgroundTaskScheduleResult macRes = await MacOsBackgroundTasks.Instance.ScheduleAsync(new BackgroundTaskRequest(taskId));
            Assert.Equal(BackgroundTaskScheduleStatus.Unavailable, macRes.Status);
            Assert.False(UnsupportedBackgroundTasks.Instance.IsSupported);
            BackgroundTaskScheduleResult unsupRes = await UnsupportedBackgroundTasks.Instance.ScheduleAsync(new BackgroundTaskRequest(taskId));
            Assert.Equal(BackgroundTaskScheduleStatus.Unavailable, unsupRes.Status);
        }
        finally
        {
            _ = BackgroundTaskHandlerRegistry.Unregister(taskId);
            _ = BackgroundTaskHandlerRegistry.Unregister(retryTaskId);
            _ = BackgroundTaskHandlerRegistry.Unregister(expireTaskId);
            BackgroundTaskHandlerRegistry.SetHeadlessServiceFactory(null);
            BackgroundTaskHandlerRegistry.SetActiveHostServices(null, null);
        }
    }

    // ---- MF #5 ----

    [Fact]
    public async Task CrashHooks_SyncContextDedup_CoexistsWithDiagnostics_AndIsolatesFaultyReporter()
    {
        var reporter = new InMemoryCrashReporter();
        var diagErrors = new List<(Exception Ex, string Source)>();
        var queue = new Queue<Action>();

        var syncCtx = new RaviaUiSynchronizationContext(
            action => { queue.Enqueue(action); return true; },
            static () => true,
            CancellationToken.None,
            (ex, src) => diagErrors.Add((ex, src)));

        var root = new ErrorBoundaryHostRoot();
        var scene = new ComponentScene<ErrorBoundaryHostRoot>(root);
        using var arena = new FrameArena();
        var controller = new FrameLoopController(scene, arena, new DummyFrameRenderer(), ViewportMetrics.FromLogical(400f, 300f, 1f));

        // Attach BOTH diagnostics error sink AND opt-in crash hook installer.
        ComponentHost componentHost = scene.DiagnosticsComponentHost!;
        componentHost.SetDiagnosticsErrorSink((ex, src) => diagErrors.Add((ex, src)));

        using var installer = new RaviaCrashHookInstaller(
            reporter,
            new CrashHookOptions(
                CaptureAppDomainUnhandled: true,
                CaptureUnobservedTasks: true,
                CaptureSynchronizationContextFaults: true,
                CaptureErrorBoundaryFaults: true,
                CaptureComponentRunAsyncFaults: true,
                RecordLifecycleBreadcrumbs: true,
                RecordMemoryPressureBreadcrumbs: true,
                UnhandledFlushTimeout: TimeSpan.FromMilliseconds(750)));
        installer.AttachSynchronizationContext(syncCtx);
        installer.AttachController(controller);

        // 1. Mount clean first so Child is mounted, then trigger <ErrorBoundary> catch + RunAsync fault.
        _ = controller.StepIfDirty();
        Assert.NotNull(root.Child);

        root.FaultChild = true;
        root.MarkDirty();
        _ = controller.StepIfDirty();
        Assert.Equal(1, root.FallbackRenders);
        Assert.Contains(diagErrors, e => e.Source.StartsWith("ErrorBoundary", StringComparison.Ordinal));
        Assert.Contains(reporter.CapturedExceptions, c => c.Context.Source == CrashErrorSource.ErrorBoundary && c.Context.Handled);

        // 2. Unhandled RunAsync fault on a mounted component routes to BOTH diagnostics AND crash reporter.
        SynchronizationContext? prevCtx = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(syncCtx);
        try
        {
            root.TriggerAsyncFault();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(prevCtx);
        }

        for (int spin = 0; spin < 40 && diagErrors.Count < 2; spin++)
        {
            while (queue.Count > 0)
            {
                queue.Dequeue()();
            }

            if (diagErrors.Count >= 2)
            {
                break;
            }

            await Task.Delay(5);
        }

        while (queue.Count > 0)
        {
            queue.Dequeue()();
        }

        Assert.Contains(diagErrors, e => e.Source.Contains("RunAsync", StringComparison.Ordinal));
        Assert.Contains(reporter.CapturedExceptions, c => c.Context.Source == CrashErrorSource.ComponentRunAsync && !c.Context.Handled);

        // 3. SynchronizationContext.Post fault -> captured once + delivered to diagnostics + DEDUPLICATED on AppDomain rethrow while STILL flushing on IsTerminating!
        int beforeSyncCount = reporter.CapturedExceptions.Count;
        var postException = new InvalidOperationException("SyncContext.Post rethrown boom");
        syncCtx.Post(_ => throw postException, null);
        Assert.Single(queue);
        Exception thrown = Assert.Throws<InvalidOperationException>(() => queue.Dequeue()());
        Assert.Same(postException, thrown);

        Assert.Equal(beforeSyncCount + 1, reporter.CapturedExceptions.Count);
        Assert.Equal(CrashErrorSource.SynchronizationContext, reporter.CapturedExceptions[^1].Context.Source);
        Assert.Contains(diagErrors, e => ReferenceEquals(e.Ex, postException) && e.Source == "SynchronizationContext.Post");

        // Simulate AppDomain.UnhandledException receiving the exact same rethrown exception with IsTerminating = true.
        installer.HandleAppDomainUnhandledForTesting(postException, isTerminating: true);
        Assert.Equal(beforeSyncCount + 1, reporter.CapturedExceptions.Count); // deduplicated — NO double report!
        Assert.Equal(1, reporter.FlushCount); // STILL flushed on terminating crash!
        Assert.Equal(TimeSpan.FromMilliseconds(750), reporter.LastFlushTimeout);

        // A brand-new unhandled AppDomain exception IS captured + flushed.
        var freshFatal = new Exception("Fatal unhandled crash");
        installer.HandleAppDomainUnhandledForTesting(freshFatal, isTerminating: true);
        Assert.Equal(beforeSyncCount + 2, reporter.CapturedExceptions.Count);
        Assert.Equal(CrashErrorSource.UnhandledAppDomain, reporter.CapturedExceptions[^1].Context.Source);
        Assert.True(reporter.CapturedExceptions[^1].Context.IsTerminating);
        Assert.Equal(2, reporter.FlushCount);

        // UnobservedTaskException captured cleanly.
        installer.HandleUnobservedTaskExceptionForTesting(new AggregateException(new Exception("unobserved")));
        Assert.Equal(CrashErrorSource.UnobservedTask, reporter.CapturedExceptions[^1].Context.Source);

        // 4. Lifecycle and memory-pressure breadcrumbs flow through FrameLoopController.
        controller.HandleLifecycleChanged(AppLifecycleState.Background);
        controller.HandleLifecycleChanged(AppLifecycleState.Active);
        controller.HandleMemoryPressure(MemoryPressureLevel.Warning);
        controller.HandleMemoryPressure(MemoryPressureLevel.Critical);
        Assert.Contains(reporter.Breadcrumbs, b => b.Category == "lifecycle" && b.Message == "AppLifecycleState.Background");
        Assert.Contains(reporter.Breadcrumbs, b => b.Category == "memory" && b.Message == "MemoryPressureLevel.Critical" && b.Level == CrashBreadcrumbLevel.Error);

        // 5. Faulty & re-entrant crash reporter is isolated cleanly.
        reporter.ThrowOnCapture = true;
        installer.CaptureComponentFault(new Exception("isolated-throw"), "ComponentHost.RunAsync");

        reporter.ThrowOnCapture = false;
        int reentrantCalls = 0;
        reporter.OnCaptureCallback = (ex, _) =>
        {
            reentrantCalls++;
            installer.CaptureComponentFault(new Exception("reentrant-nested"), "ComponentHost.RunAsync");
        };
        installer.CaptureComponentFault(new Exception("reentrant-outer"), "ComponentHost.RunAsync");
        Assert.Equal(1, reentrantCalls); // re-entrancy guard prevented recursion!
        reporter.OnCaptureCallback = null;

        // 6. Dispose detaches cleanly: further faults do NOT reach reporter, while diagnostics still receives them.
        int countAtDispose = reporter.CapturedExceptions.Count;
        int diagAtDispose = diagErrors.Count;
        installer.Dispose();
        installer.Dispose(); // idempotent

        syncCtx.Post(_ => throw new InvalidOperationException("after-dispose"), null);
        _ = Assert.Throws<InvalidOperationException>(() => queue.Dequeue()());
        Assert.Equal(countAtDispose, reporter.CapturedExceptions.Count);
        Assert.Equal(diagAtDispose + 1, diagErrors.Count);
    }

    [Fact]
    public void RaviaAppBuilder_UseRestoration_UseBackgroundTasks_UseCrashReporter_WireConfigurationCleanly()
    {
        const string builderTaskId = "dev.raviaui.test.builder.task";
        try
        {
            var reporter = new InMemoryCrashReporter();
            RaviaAppConfiguration config = RaviaAppBuilder.Create()
                .UseRestoration(new RestorationOptions(MaxTotalBytes: 64 * 1024, MaxEntryBytes: 8 * 1024, PersistAcrossDesktopLaunches: true))
                .UseBackgroundTasks(t => t.RegisterHandler(builderTaskId, static (_, _) => ValueTask.FromResult(BackgroundTaskExecutionResult.Completed)))
                .UseCrashReporter(reporter, new CrashHookOptions(CaptureUnobservedTasks: false))
                .BuildConfiguration();

            Assert.True(config.RestorationOptions.HasValue);
            Assert.Equal(64 * 1024, config.RestorationOptions.Value.MaxTotalBytes);
            Assert.True(config.RestorationOptions.Value.PersistAcrossDesktopLaunches);
            Assert.Contains(builderTaskId, config.BackgroundTaskIds);
            Assert.True(BackgroundTaskHandlerRegistry.TryGet(builderTaskId, out IBackgroundTaskHandler? handler));
            Assert.NotNull(handler);
            Assert.NotNull(config.CrashReporterFactory);
            Assert.False(config.CrashHookOptions.CaptureUnobservedTasks);

            // NullCrashReporter default is disabled and allocation-free.
            Assert.False(NullCrashReporter.Instance.IsEnabled);
            NullCrashReporter.Instance.SetTag("k", "v");
            NullCrashReporter.Instance.SetUser("u");
            NullCrashReporter.Instance.Flush(TimeSpan.FromSeconds(1));
        }
        finally
        {
            _ = BackgroundTaskHandlerRegistry.Unregister(builderTaskId);
        }
    }

    [Fact]
    public void UseCrashReporter_OmittedOptions_EnablesAll7HooksAndCapturesFaultsAndBreadcrumbs()
    {
        var reporter = new InMemoryCrashReporter();

        // 1. Both UseCrashReporter overloads and RaviaCrashHookInstaller ctor default all 7 flags to true when options omitted.
        RaviaAppConfiguration cfgDirect = RaviaAppBuilder.Create()
            .UseCrashReporter(reporter)
            .BuildConfiguration();
        AssertAll7CrashFlagsEnabled(cfgDirect.CrashHookOptions);

        RaviaAppConfiguration cfgFactory = RaviaAppBuilder.Create()
            .UseCrashReporter(_ => reporter)
            .BuildConfiguration();
        AssertAll7CrashFlagsEnabled(cfgFactory.CrashHookOptions);

        using (var directInstaller = new RaviaCrashHookInstaller(reporter))
        {
            AssertAll7CrashFlagsEnabled(directInstaller.Options);
        }

        // 2. End-to-end RaviaEmbeddedRuntime with omitted options captures ErrorBoundary faults & breadcrumbs!
        var root = new ErrorBoundaryHostRoot();
        RaviaAppConfiguration embeddedConfig = RaviaAppBuilder.Create()
            .UseRoot(_ => root)
            .UseCrashReporter(reporter)
            .BuildConfiguration();

        using var runtime = new RaviaEmbeddedRuntime(
            embeddedConfig,
            new SimpleHostContext(),
            initialRenderer: new DummyFrameRenderer(),
            initialMetrics: ViewportMetrics.FromLogical(400f, 300f, 1f));

        _ = runtime.StepIfDirty();
        root.FaultChild = true;
        root.MarkDirty();
        _ = runtime.StepIfDirty();

        runtime.SetPaused(true);
        runtime.HandleMemoryPressure(MemoryPressureLevel.Warning);

        Assert.Contains(reporter.CapturedExceptions, c => c.Context.Source == CrashErrorSource.ErrorBoundary && c.Context.Handled);
        Assert.Contains(reporter.Breadcrumbs, b => b.Category == "lifecycle");
        Assert.Contains(reporter.Breadcrumbs, b => b.Category == "memory" && b.Level == CrashBreadcrumbLevel.Warning);
    }

    [Fact]
    public void BackgroundTaskContext_HeadlessFactory_InvokedAtMostOnceForBridgeAndServices()
    {
        int factoryCalls = 0;
        using var headlessBridge = new InMemoryRaviaBridge();
        BackgroundTaskHandlerRegistry.SetActiveHostServices(null, null);
        BackgroundTaskHandlerRegistry.SetHeadlessServiceFactory(() =>
        {
            Interlocked.Increment(ref factoryCalls);
            return (headlessBridge, headlessBridge);
        });

        try
        {
            // Default constructor memoizes (Bridge, Services) in a single call.
            var ctx1 = new BackgroundTaskContext("dev.raviaui.test.memo.1", BackgroundTaskKind.AppRefresh);
            IRaviaBridge b1 = ctx1.Bridge;
            IServiceProvider s1 = ctx1.Services;
            Assert.Same(headlessBridge, b1);
            Assert.Same(headlessBridge, s1);
            Assert.Equal(1, factoryCalls);

            // Explicit headlessFactory constructor (used by iOS/Android background services) also invokes at most once.
            var ctx2 = new BackgroundTaskContext(
                "dev.raviaui.test.memo.2",
                BackgroundTaskKind.Processing,
                headlessFactory: static () => BackgroundTaskHandlerRegistry.ResolveHeadlessServices());
            IServiceProvider s2 = ctx2.Services;
            IRaviaBridge b2 = ctx2.Bridge;
            Assert.Same(headlessBridge, b2);
            Assert.Same(headlessBridge, s2);
            Assert.Equal(2, factoryCalls);
        }
        finally
        {
            BackgroundTaskHandlerRegistry.SetHeadlessServiceFactory(null);
            BackgroundTaskHandlerRegistry.SetActiveHostServices(null, null);
        }
    }

    private static void AssertAll7CrashFlagsEnabled(CrashHookOptions opts)
    {
        Assert.True(opts.CaptureAppDomainUnhandled);
        Assert.True(opts.CaptureUnobservedTasks);
        Assert.True(opts.CaptureSynchronizationContextFaults);
        Assert.True(opts.CaptureErrorBoundaryFaults);
        Assert.True(opts.CaptureComponentRunAsyncFaults);
        Assert.True(opts.RecordLifecycleBreadcrumbs);
        Assert.True(opts.RecordMemoryPressureBreadcrumbs);
    }

    private sealed class SimpleHostContext : IBridgeHostContext
    {
        public nint WindowHandle => 0;
        public nint ViewHandle => 0;
        public nint ApplicationHandle => 0;
        public string ApplicationTitle => "CrashDefaultTest";
        public bool IsMainThread => true;
        public void PostMainThreadAction(Action action) => action();
        public void RequestClose() { }
        public void GetLogicalContentSize(out float width, out float height) { width = 400f; height = 300f; }
    }
}
