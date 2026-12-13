using System.Text.Json.Serialization;
using Ravia.Audio;
using Ravia.Bridge;
using Ravia.Host;
using Ravia.Navigation;

namespace Ravia.Learn.Snippets;

#region RestorationJsonModel
public sealed record CheckoutDraftDto(string PromoCode, int Quantity);

[JsonSerializable(typeof(CheckoutDraftDto))]
internal partial class CheckoutDraftJsonContext : JsonSerializerContext;
#endregion

internal static class LaneDW3cSnippets
{
    #region RestorationAppBootstrap
    public static RaviaAppBuilder ConfigureRestorationAndCrashHooks(RaviaAppBuilder builder, IRaviaCrashReporter crashReporter) =>
        builder
            .UseRestoration(new RestorationOptions(MaxTotalBytes: 128 * 1024))
            .UseBackgroundTasks(static tasks =>
            {
                tasks.RegisterHandler("dev.raviaui.sync", SyncOfflineQueueHandler);
            })
            .UseCrashReporter(
                crashReporter,
                new CrashHookOptions(
                    CaptureErrorBoundaryFaults: true,
                    RecordLifecycleBreadcrumbs: true,
                    UnhandledFlushTimeout: TimeSpan.FromSeconds(2)));
    #endregion

    #region RestorationComponentPattern
    public sealed class RestorableCheckoutComponent : RaviaComponent
    {
        private readonly RaviaScrollController _feedScroll = new();
        private NavigationController _nav = null!;
        private IDisposable? _restorationReg;
        private string _noteDraft = string.Empty;
        private CheckoutDraftDto _checkoutDraft = new(string.Empty, 1);
        private float? _pendingAsyncScrollY;

        protected override void OnInitialized()
        {
            RouteRegistry routes = new RouteRegistry()
                .Map("/catalog", static _ => new EmptyView())
                .Map("/item/{id}", static _ => new EmptyView());
            _nav = new NavigationController(routes, initialPath: "/catalog");

            IRestorationState restoration = Bridge.Restoration;
            // One-shot TryConsumeBucket removes the bucket on first read so re-entering this screen
            // later in the same live session starts clean instead of replaying stale cold-boot drafts.
            if (restoration.TryConsumeBucket("checkout", out IRestorationReader? reader))
            {
                _ = NavigationRestoration.TryRestore(_nav, reader, "nav");
                _ = ScrollRestoration.TryRestore(_feedScroll, reader, "feed");
                if (ScrollRestoration.TryReadOffsets(reader, "asyncFeed", out _, out float asyncY))
                {
                    _pendingAsyncScrollY = asyncY;
                }

                if (reader.TryGetString("draft", out string? savedDraft))
                {
                    _noteDraft = savedDraft;
                }

                if (reader.TryGetJson("dto", CheckoutDraftJsonContext.Default.CheckoutDraftDto, out CheckoutDraftDto? dto) && dto is not null)
                {
                    _checkoutDraft = dto;
                }
            }

            // Pull-on-save: runs strictly on OS save transitions (0 B steady-state GC on scroll/typing).
            _restorationReg = restoration.RegisterParticipant("checkout", writer =>
            {
                _ = NavigationRestoration.Save(_nav, writer, "nav");
                _ = ScrollRestoration.Save(_feedScroll, writer, "feed");
                _ = writer.TrySetString("draft", _noteDraft);
                _ = writer.TrySetJson("dto", _checkoutDraft, CheckoutDraftJsonContext.Default.CheckoutDraftDto);
            });
        }

        // For async <Virtualize> feeds, apply the saved offset after initial items commit.
        public void OnAsyncItemsLoaded()
        {
            if (_pendingAsyncScrollY is float y)
            {
                _pendingAsyncScrollY = null;
                _feedScroll.ScrollTo(y: y);
            }
        }

        public override void OnUnmount()
        {
            _restorationReg?.Dispose();
            _nav.Dispose();
        }

        public override void Render(scoped ref FrameBuilder builder, ComponentId selfId)
        {
            _ = builder;
            _ = selfId;
        }

        private sealed class EmptyView : RaviaComponent
        {
            public override void Render(scoped ref FrameBuilder builder, ComponentId selfId)
            {
                _ = builder;
                _ = selfId;
            }
        }
    }
    #endregion

    #region BackgroundTaskColdRegistration
    // Annotate with [System.Runtime.CompilerServices.ModuleInitializer] in your executable app assembly
    // so handlers register before any Activity or UIWindowScene exists on cold OS background wakeups.
    internal static void RegisterColdBackgroundTasks()
    {
        BackgroundTaskHandlerRegistry.Register("dev.raviaui.sync", SyncOfflineQueueHandler);
    }

    private static async ValueTask<BackgroundTaskExecutionResult> SyncOfflineQueueHandler(
        BackgroundTaskContext ctx,
        CancellationToken ct)
    {
        // ctx.Bridge and ctx.Services resolve lazily even in headless background processes.
        SecureStoreResult tokenResult = await ctx.Bridge.SecureStore.GetAsync("app", "sync_token", ct);
        if (!tokenResult.IsSuccess || string.IsNullOrEmpty(tokenResult.Value))
        {
            return BackgroundTaskExecutionResult.Completed;
        }

        return ct.IsCancellationRequested
            ? BackgroundTaskExecutionResult.Retry
            : BackgroundTaskExecutionResult.Completed;
    }

    public static ValueTask<BackgroundTaskScheduleResult> ScheduleSyncAsync(IRaviaBridge bridge, CancellationToken ct) =>
        bridge.BackgroundTasks.ScheduleAsync(
            new BackgroundTaskRequest(
                TaskId: "dev.raviaui.sync",
                Kind: BackgroundTaskKind.AppRefresh,
                MinimumDelay: TimeSpan.FromMinutes(15),
                Constraints: new BackgroundTaskConstraints(RequiresNetwork: true)),
            ct);
    #endregion

    #region AndroidMediaSessionNowPlaying
    public static NowPlayingBinder BindAudioWithLockScreenControls(IAudioService audio)
    {
        IAudioPlayer player = audio.CreatePlayer(new AudioPlayerOptions(TimeSpan.FromMilliseconds(500)));
        // Automatically calls audio.NowPlaying.BindPlayer(player) so Android keeps only the bound
        // player running in the background via RaviaMediaPlaybackService.
        return new NowPlayingBinder(
            audio.NowPlaying,
            player,
            new NowPlayingInfo("SoundHelix Song 1", "SoundHelix", "Ravia Media Lab"),
            RemoteCommands.Transport | RemoteCommands.NextTrack | RemoteCommands.PreviousTrack);
    }
    #endregion

    #region SentryCrashReporterAdapter
    public static IRaviaCrashReporter CreateExampleSentryReporter(string dsn) => new ExampleSentryCrashReporter(dsn);

    public sealed class ExampleSentryCrashReporter : IRaviaCrashReporter
    {
        private readonly string _dsn;

        public ExampleSentryCrashReporter(string dsn) => _dsn = dsn;

        public bool IsEnabled => !string.IsNullOrWhiteSpace(_dsn);

        public void CaptureException(Exception exception, in CrashReportContext context)
        {
            // Forward to SentrySdk.CaptureException(exception, scope => { ... }) in your app assembly:
            // scope.SetTag("ravia.source", context.Source.ToString());
            // scope.SetTag("ravia.handled", context.Handled ? "true" : "false");
            _ = exception;
            _ = context;
        }

        public void AddBreadcrumb(in CrashBreadcrumb breadcrumb)
        {
            // Forward to SentrySdk.AddBreadcrumb(breadcrumb.Message, breadcrumb.Category, ...).
            _ = breadcrumb;
        }

        public void SetTag(string key, string? value)
        {
            _ = key;
            _ = value;
        }

        public void SetUser(string? userId, string? email = null, string? username = null)
        {
            _ = userId;
            _ = email;
            _ = username;
        }

        public void Flush(TimeSpan timeout)
        {
            // Forward to SentrySdk.Flush(timeout) on terminating AppDomain crashes.
            _ = timeout;
        }
    }
    #endregion

    #region EmbeddedMacOsRaviaView
    public static RaviaView CreateEmbeddedMacOsView(nint hostSuperviewHandle)
    {
        RaviaView view = RaviaView.Create<RestorableCheckoutComponent>(
            logicalWidth: 420f,
            logicalHeight: 320f,
            configure: static b => b.UseTheme(followMode: ThemeFollowMode.System),
            options: new RaviaViewOptions(MaxImageCacheBytes: 12UL * 1024 * 1024));
        view.SetFrame(16f, 16f, 420f, 320f);
        view.AttachToSuperview(hostSuperviewHandle);
        return view;
    }
    #endregion
}
