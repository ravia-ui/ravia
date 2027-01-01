using Ravia.Bridge;
using Ravia.Host;
using Xunit;
using static Ravia.Tests.LaneDW3cBackgroundAndCrashTestsSupport;

namespace Ravia.Rendering.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneDW3cBackgroundAndCrashTests
{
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
