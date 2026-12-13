using Ravia.Bridge;
using Ravia.Navigation;

namespace Ravia.Samples.M2c.Shared;

/// <summary>
/// Mobile showcase tab for <see cref="IRestorationState"/>, <see cref="IBackgroundTasks"/>,
/// and <see cref="IRaviaCrashReporter"/> breadcrumbs (Lane D Wave 3c / M8c.2c).
/// </summary>
public partial class MediaLabLifecycle
{
    /// <summary>Background app-refresh task ID registered by both iOS and Android sample heads.</summary>
    public const string RefreshTaskId = "dev.raviaui.samples.m2c.refresh";

    /// <summary>Background processing task ID registered by both iOS and Android sample heads.</summary>
    public const string ProcessingTaskId = "dev.raviaui.samples.m2c.processing";

    private const string BucketId = "m2c-lifecycle";

    private static readonly RouteRegistry s_routes = new RouteRegistry()
        .Map("/home", static _ => new EmptyRoute())
        .Map("/detail/{id}", static _ => new EmptyRoute());

    private readonly RaviaScrollController _scroll = new();
    private NavigationController _nav = null!;
    private IDisposable? _restorationReg;
    private string _draft = string.Empty;
    private string _restorationStatus = "fresh";
    private string _bgStatus = "idle";
    private int _breadcrumbs;

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        _nav = new NavigationController(s_routes, initialPath: "/home");

        IRestorationState restoration = Bridge.Restoration;
        if (restoration.TryConsumeBucket(BucketId, out IRestorationReader? reader))
        {
            _ = NavigationRestoration.TryRestore(_nav, reader, "nav");
            _ = ScrollRestoration.TryRestore(_scroll, reader, "scroll");
            if (reader.TryGetString("draft", out string? savedDraft))
            {
                _draft = savedDraft;
            }

            _restorationStatus = "restored";
        }

        _restorationReg = restoration.RegisterParticipant(BucketId, writer =>
        {
            _ = NavigationRestoration.Save(_nav, writer, "nav");
            _ = ScrollRestoration.Save(_scroll, writer, "scroll");
            _ = writer.TrySetString("draft", _draft);
        });

        _bgStatus = Bridge.BackgroundTasks.IsSupported ? "ready" : "unavailable";
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        _restorationReg?.Dispose();
        _restorationReg = null;
        _nav.Dispose();
    }

    private void PushDetail()
    {
        _nav.Push("/detail/42");
        StateHasChanged();
    }

    private void PopRoute()
    {
        _ = _nav.Pop();
        StateHasChanged();
    }

    private void SaveNow()
    {
        byte[] bytes = Bridge.Restoration.CaptureSnapshot();
        _restorationStatus = $"saved ({bytes.Length} B)";
        StateHasChanged();
    }

    private void ScheduleRefresh()
    {
        RunAsync(async () =>
        {
            BackgroundTaskScheduleResult result = await Bridge.BackgroundTasks.ScheduleAsync(
                new BackgroundTaskRequest(
                    TaskId: RefreshTaskId,
                    Kind: BackgroundTaskKind.AppRefresh,
                    MinimumDelay: TimeSpan.FromMinutes(15),
                    Constraints: new BackgroundTaskConstraints(RequiresNetwork: true)));
            _bgStatus = result.IsScheduled
                ? "scheduled"
                : $"{result.Status}: {result.ErrorMessage ?? "n/a"}";
            StateHasChanged();
        });
    }

    private void CancelAllTasks()
    {
        RunAsync(async () =>
        {
            await Bridge.BackgroundTasks.CancelAllAsync();
            _bgStatus = "cancelled-all";
            StateHasChanged();
        });
    }

    private void RecordBreadcrumb()
    {
        _breadcrumbs++;
        var crumb = new CrashBreadcrumb("mobile-lab", $"User tapped breadcrumb #{_breadcrumbs}", CrashBreadcrumbLevel.Info);
        Bridge.CrashReporter.AddBreadcrumb(in crumb);
        StateHasChanged();
    }

    private sealed class EmptyRoute : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder builder, ComponentId selfId)
        {
            _ = builder;
            _ = selfId;
        }
    }
}
