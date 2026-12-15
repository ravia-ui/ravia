using Ravia.Controls;
using Ravia.Navigation;
using Ravia.Web.Bridges;

namespace Ravia.Learn.Snippets;

/// <summary>
/// Compile-checked snippets for Wave 5B Slice C5a (<c>M12c.1</c>): semantic ARIA controls
/// and zero-Web-dependency <see cref="NavigationHistorySynchronizer"/> wiring.
/// </summary>
public static class LaneCW5aSnippets
{
    public sealed class BrowserInteropHistoryTransport : INavigationHistoryTransport, IDisposable
    {
        private sealed class DirtyFlagGuard : ICanDeactivate
        {
            public bool IsDirty { get; set; }
            public bool CanDeactivateNow => !IsDirty;
            public ValueTask<bool> CanDeactivateAsync(NavigationLeaveReason reason, CancellationToken cancellationToken = default) =>
                ValueTask.FromResult(!IsDirty);
        }

        private readonly IBrowserNavigationInterop _interop;
        private readonly BeforeUnloadGuardBridge _beforeUnload;
        private readonly DirtyFlagGuard _guard = new();
        private readonly IDisposable _subscription;
        private string _url;
        private int _index;

        public BrowserInteropHistoryTransport(
            IBrowserNavigationInterop interop,
            BeforeUnloadGuardBridge beforeUnload)
        {
            _interop = interop;
            _beforeUnload = beforeUnload;
            _beforeUnload.RegisterGuard(_guard);
            _url = interop.HistoryGetCurrentUrl();
            _subscription = interop.RegisterPopStateObserver((url, index) =>
            {
                _url = url;
                _index = index;
                PopState?.Invoke(url, index);
            });
        }

        public string CurrentUrl => _url;
        public int CurrentIndex => _index;

        public event Action<string, int>? PopState;

        public void PushState(string url, string? title = null)
        {
            _index++;
            _url = url;
            _interop.HistoryPushState(url, title ?? string.Empty, _index);
        }

        public void ReplaceState(string url, string? title = null)
        {
            _url = url;
            _interop.HistoryReplaceState(url, title ?? string.Empty, _index);
        }

        public void Go(int delta)
        {
            _index = Math.Max(0, _index + delta);
            _interop.HistoryGo(delta);
        }

        public void SetBeforeUnloadAttached(bool attached)
        {
            _guard.IsDirty = attached;
            _ = _beforeUnload.Sync();
        }

        public void Dispose()
        {
            _guard.IsDirty = false;
            _beforeUnload.UnregisterGuard(_guard);
            _ = _beforeUnload.Sync();
            _subscription.Dispose();
        }
    }

    public static NavigationHistorySynchronizer AttachShellHistorySync(
        ShellNavigationController shell,
        INavigationHistoryTransport transport) =>
        new(
            shell,
            transport,
            new NavigationHistorySyncOptions(
                SyncInitialBrowserUrl: true,
                PreserveBranchStackOnPopState: true,
                SyncBeforeUnload: true,
                UseHistoryGoOnProgrammaticPop: true));

    public static AdaptiveScaffold CreateAccessibleWorkspaceScaffold(
        ShellNavigationController shell,
        IReadOnlyList<AdaptiveDestination> destinations) =>
        new()
        {
            ShellController = shell,
            Destinations = destinations,
            AriaLabel = "Primary workspace navigation",
        };

    public static DataGrid CreateAccessibleMetricsGrid() =>
        new()
        {
            RowCount = 100,
            ColumnCount = 4,
            RowHeaderWidth = 56f,
            SortMode = DataGridSortMode.Single,
            AriaLabel = "Release metrics",
        };
}
