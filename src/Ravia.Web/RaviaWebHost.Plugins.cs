using Ravia.Bridge;
using Ravia.Web.Bridges;

namespace Ravia.Web;

public sealed partial class RaviaWebHost
{
    /// <summary>
    /// Refreshes <see cref="BeforeUnloadGuardBridge"/> and <see cref="IBrowserHistory"/> bindings from
    /// the attached <see cref="IRaviaBridge"/> after <c>RaviaAppConfiguration.ApplyToHost</c> runs so
    /// plugin-provided or app-overridden navigation bridges take effect cleanly before root mount.
    /// </summary>
    public void RebindBridgeNavigationHooks()
    {
        if (_disposed)
        {
            return;
        }

        IRaviaBridge? bridge = _componentHost.Bridge;
        if (bridge is null)
        {
            return;
        }

        if (bridge.TryGetService<BeforeUnloadGuardBridge>(out BeforeUnloadGuardBridge? guardBridge))
        {
            _beforeUnloadGuard = guardBridge;
        }

        if (bridge.TryGetService<IBrowserHistory>(out IBrowserHistory? history) &&
            history is not null &&
            !ReferenceEquals(_browserHistory, history))
        {
            if (_browserHistory is not null)
            {
                _browserHistory.LocationChanged -= OnBrowserLocationChanged;
            }

            _browserHistory = history;
            history.LocationChanged += OnBrowserLocationChanged;
            _lastSyncedHistoryUrl = history.CurrentUrl;
        }
    }
}
