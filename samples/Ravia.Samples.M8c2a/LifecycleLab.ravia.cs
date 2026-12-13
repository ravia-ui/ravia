using Ravia.Bridge;
using Ravia.Navigation;

namespace Ravia.Samples.M8c2a;

/// <summary>
/// Interactive desktop showcase for <see cref="IRestorationState"/> (navigation + scroll + form draft
/// with one-shot <c>TryConsumeBucket</c>), <see cref="IBackgroundTasks"/>, and <see cref="IRaviaCrashReporter"/>.
/// </summary>
public partial class LifecycleLab
{
    private const string BucketId = "lifecycle-lab";
    private const string SyncTaskId = "dev.raviaui.samples.m8c2a.sync";

    private static readonly RouteRegistry s_routes = BuildRoutes();

    private readonly RaviaScrollController _scroll = new();
    private NavigationController _nav = null!;
    private IDisposable? _restorationReg;
    private string _draftNote = string.Empty;
    private string _restorationStatus = "fresh";
    private string _bgStatus = "idle";
    private string _bgDetail = "Desktop macOS reports IsSupported=false (graceful Unavailable).";
    private string _crashStatus = "ready";
    private string _crashDetail = "No crash faults captured yet.";
    private int _breadcrumbCount;
    private int _faultCount;
    private bool _faultBoundary;
    private int _recoverKey;

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        _nav = new NavigationController(s_routes, initialPath: "/catalog");

        IRestorationState restoration = Bridge.Restoration;
        if (restoration.TryConsumeBucket(BucketId, out IRestorationReader? reader))
        {
            ApplyRestoredReader(reader);
            _restorationStatus = "restored-on-boot";
        }

        _restorationReg = restoration.RegisterParticipant(BucketId, SaveState);
        _bgStatus = Bridge.BackgroundTasks.IsSupported ? "supported" : "desktop-unavailable";
        RefreshCrashSummary();
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        _restorationReg?.Dispose();
        _restorationReg = null;
        _nav.Dispose();
    }

    private void SaveState(IRestorationWriter writer)
    {
        _ = NavigationRestoration.Save(_nav, writer, "nav");
        _ = ScrollRestoration.Save(_scroll, writer, "feed");
        _ = writer.TrySetString("draft", _draftNote);
    }

    private void ApplyRestoredReader(IRestorationReader reader)
    {
        _ = NavigationRestoration.TryRestore(_nav, reader, "nav");
        _ = ScrollRestoration.TryRestore(_scroll, reader, "feed");
        if (reader.TryGetString("draft", out string? savedDraft))
        {
            _draftNote = savedDraft;
        }
    }

    private void PushItem()
    {
        _nav.Push("/item/42");
        StateHasChanged();
    }

    private void PushCheckout()
    {
        _nav.Push("/checkout");
        StateHasChanged();
    }

    private void PopRoute()
    {
        _ = _nav.Pop();
        StateHasChanged();
    }

    private void ScrollDown()
    {
        _scroll.ScrollTo(y: 240f);
        StateHasChanged();
    }

    private void SimulateProcessDeath()
    {
        byte[] snapshot = Bridge.Restoration.CaptureSnapshot();
        using var sim = new InMemoryRestorationState(initialSnapshot: snapshot);

        // Reset live component state to cold defaults, then restore via one-shot TryConsumeBucket.
        _nav.RestoreStack(["/catalog"]);
        _scroll.ScrollTo(y: 0f);
        _draftNote = string.Empty;

        if (sim.TryConsumeBucket(BucketId, out IRestorationReader? reader))
        {
            ApplyRestoredReader(reader);
            _restorationStatus = $"round-tripped ({snapshot.Length} B)";
        }
        else
        {
            _restorationStatus = $"empty ({snapshot.Length} B)";
        }

        StateHasChanged();
    }

    private void ScheduleRefresh()
    {
        RunAsync(async () =>
        {
            BackgroundTaskScheduleResult res = await Bridge.BackgroundTasks.ScheduleAsync(
                new BackgroundTaskRequest(
                    TaskId: SyncTaskId,
                    Kind: BackgroundTaskKind.AppRefresh,
                    MinimumDelay: TimeSpan.FromMinutes(15),
                    Constraints: new BackgroundTaskConstraints(RequiresNetwork: true)));
            _bgStatus = res.Status.ToString();
            _bgDetail = res.ErrorMessage ?? $"Scheduled {SyncTaskId}";
            StateHasChanged();
        });
    }

    private void CancelRefresh()
    {
        RunAsync(async () =>
        {
            bool cancelled = await Bridge.BackgroundTasks.CancelAsync(SyncTaskId);
            _bgStatus = cancelled ? "cancelled" : "not-pending";
            _bgDetail = cancelled ? $"Cancelled {SyncTaskId}" : "No pending OS job.";
            StateHasChanged();
        });
    }

    private void AddBreadcrumb()
    {
        _breadcrumbCount++;
        var crumb = new CrashBreadcrumb("ui", $"LifecycleLab breadcrumb #{_breadcrumbCount}", CrashBreadcrumbLevel.Info);
        Bridge.CrashReporter.AddBreadcrumb(in crumb);
        RefreshCrashSummary();
        StateHasChanged();
    }

    private void TriggerHandledCrash()
    {
        _faultCount++;
        var ex = new InvalidOperationException($"Simulated LifecycleLab fault #{_faultCount}");
        var ctx = new CrashReportContext(CrashErrorSource.Manual, "LifecycleLab", IsTerminating: false, Handled: true);
        Bridge.CrashReporter.CaptureException(ex, in ctx);
        RefreshCrashSummary();
        StateHasChanged();
    }

    private void TripErrorBoundary()
    {
        _faultBoundary = true;
        StateHasChanged();
    }

    private void RecoverBoundary()
    {
        _faultBoundary = false;
        _recoverKey++;
        RefreshCrashSummary();
        StateHasChanged();
    }

    private void OnBoundaryError(Exception ex)
    {
        _ = ex;
        RefreshCrashSummary();
        StateHasChanged();
    }

    private void RefreshCrashSummary()
    {
        if (Bridge.CrashReporter is InMemoryCrashReporter mem)
        {
            IReadOnlyList<CapturedCrashReport> faults = mem.CapturedExceptions;
            IReadOnlyList<CrashBreadcrumb> crumbs = mem.Breadcrumbs;
            _crashStatus = $"faults={faults.Count}/crumbs={crumbs.Count}";
            string lastEntry = faults.Count > 0
                ? $"Last: [{faults[^1].Context.Source}] {faults[^1].Exception.Message}"
                : crumbs.Count > 0
                    ? $"Last crumb: [{crumbs[^1].Category}] {crumbs[^1].Message}"
                    : "No crash faults captured yet.";
            _crashDetail = $"InMemoryCrashReporter: {faults.Count} faults, {crumbs.Count} breadcrumbs. {lastEntry}";
            return;
        }

        _crashStatus = Bridge.CrashReporter.IsEnabled ? "enabled" : "disabled";
        _crashDetail = $"Recorded {_breadcrumbCount} breadcrumbs, {_faultCount} faults.";
    }

    private static RouteRegistry BuildRoutes() =>
        new RouteRegistry()
            .Map("/catalog", static _ => new PlaceholderRoute())
            .Map("/item/{id}", static _ => new PlaceholderRoute())
            .Map("/checkout", static _ => new PlaceholderRoute());

    private sealed class PlaceholderRoute : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder builder, ComponentId selfId)
        {
            _ = builder;
            _ = selfId;
        }
    }
}

/// <summary>Faultable child probe wrapped in <see cref="ErrorBoundary"/> inside <see cref="LifecycleLab"/>.</summary>
public sealed class FaultableLifecycleProbe : RaviaComponent
{
    /// <summary>When <c>true</c>, throws during render so <see cref="ErrorBoundary"/> and crash hooks capture the fault.</summary>
    [Parameter]
    public bool ShouldFault { get; set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder builder, ComponentId selfId)
    {
        if (ShouldFault)
        {
            throw new InvalidOperationException("Simulated LifecycleLab ErrorBoundary fault");
        }

        _ = builder.Text(Style.Default with { FontSize = 12f }, "ErrorBoundary child healthy"u8, selfId.Value, 1u);
    }
}
