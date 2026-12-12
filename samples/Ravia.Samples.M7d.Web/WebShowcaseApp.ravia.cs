using Ravia.Maps;
using Ravia.Navigation;

namespace Ravia.Samples.M7d.Web;

public partial class WebShowcaseApp
{
    private int _count;
    private string _note = string.Empty;
    private bool _popoverOpen;
    private readonly MapController _mapController = new(new GeoPoint(52.2297, 21.0122), zoom: 11.5);

    /// <summary>Current click counter value.</summary>
    public int Count => _count;

    /// <summary>Current bound note value (non-empty marks the form dirty for <c>beforeunload</c>).</summary>
    public string Note => _note;

    /// <summary>True while the anchored popover is open.</summary>
    public bool PopoverOpen => _popoverOpen;

    /// <summary>Underlying observable map camera controller.</summary>
    public MapController MapController => _mapController;

    /// <inheritdoc />
    public bool CanDeactivateNow => string.IsNullOrEmpty(_note);

    /// <inheritdoc />
    public ValueTask<bool> CanDeactivateAsync(NavigationLeaveReason reason, CancellationToken cancellationToken = default)
    {
        _ = reason;
        _ = cancellationToken;
        return ValueTask.FromResult(CanDeactivateNow);
    }

    private void Increment()
    {
        _count++;
        SyncChannel?.PostMessage($"count={_count}");
        StateHasChanged();
    }

    private void TogglePopover()
    {
        _popoverOpen = !_popoverOpen;
        History?.ReplaceState(_popoverOpen ? "/showcase?popover=1" : "/showcase");
        StateHasChanged();
    }

    /// <summary>Programmatically resets the form note so <see cref="CanDeactivateNow"/> returns <c>true</c>.</summary>
    public void ClearNote()
    {
        _note = string.Empty;
        StateHasChanged();
    }
}
