using Ravia.Bridge;
using Ravia.Host;
using Xunit;
using static Ravia.Tests.LaneDW3cBackgroundAndCrashTestsSupport;

namespace Ravia.Portable.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneDW3cBackgroundAndCrashTests
{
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
}
