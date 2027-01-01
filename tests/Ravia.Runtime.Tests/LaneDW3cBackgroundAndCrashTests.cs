using Ravia.Bridge;
using Xunit;

namespace Ravia.Runtime.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneDW3cBackgroundAndCrashTests
{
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
}
