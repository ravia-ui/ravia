using Ravia.Maps;
using Ravia.Navigation;

namespace Ravia.Samples.M7d.Web.Browser;

public partial class BrowserShowcaseApp
{
    private int _count;
    private string _note = string.Empty;
    private bool _popoverOpen;
    private readonly MapController _mapController = new(new GeoPoint(52.2297, 21.0122), zoom: 11.5);

    public bool CanDeactivateNow => string.IsNullOrEmpty(_note);

    public ValueTask<bool> CanDeactivateAsync(NavigationLeaveReason reason, CancellationToken cancellationToken = default)
    {
        _ = reason;
        _ = cancellationToken;
        return ValueTask.FromResult(CanDeactivateNow);
    }

    private void Increment()
    {
        _count++;
        SyncChannel?.PostMessage($"clicks:{_count}");
        StateHasChanged();
    }

    private void TogglePopover()
    {
        _popoverOpen = !_popoverOpen;
        StateHasChanged();
    }
}
