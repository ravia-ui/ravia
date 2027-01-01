using Ravia.Bridge;
using Ravia.Host.MacOS.Bridge;
using Xunit;

namespace Ravia.Host.MacOS.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneDW3cBackgroundAndCrashTests
{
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
}
