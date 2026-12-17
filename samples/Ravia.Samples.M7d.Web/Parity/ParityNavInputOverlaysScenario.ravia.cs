using Ravia.Navigation;

namespace Ravia.Samples.M7d.Web.Parity;

/// <summary>Scenario 5 (<c>nav-input-overlays</c>): button click, single/multi-line IME input, anchored popover &amp; hover tooltip, <see cref="ICanDeactivate"/> leave guard, and SPA NavLink routing.</summary>
public sealed partial class ParityNavInputOverlaysScenario : IParityScenarioComponent
{
    private int _clicks;
    private bool _popoverOpen;
    private bool _blockLeave;
    private INavigator? _guardNavigator;
    private string _singleLine = string.Empty;
    private string _multiLine = string.Empty;

    [CascadingParameter]
    public INavigator? Navigator { get; set; }

    private string CurrentRoute => Navigator?.CurrentPath ?? "/";

    /// <inheritdoc />
    public bool CanDeactivateNow => !_blockLeave;

    /// <inheritdoc />
    public ValueTask<bool> CanDeactivateAsync(NavigationLeaveReason reason, CancellationToken cancellationToken = default)
    {
        _ = reason;
        _ = cancellationToken;
        return ValueTask.FromResult(!_blockLeave);
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        base.OnParametersSet();
        if (!ReferenceEquals(_guardNavigator, Navigator))
        {
            _guardNavigator?.UnregisterLeaveGuard(this);
            _guardNavigator = null;
            if (_blockLeave && Navigator is not null)
            {
                Navigator.RegisterLeaveGuard(this);
                _guardNavigator = Navigator;
            }
        }
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        _guardNavigator?.UnregisterLeaveGuard(this);
        _guardNavigator = null;
        base.OnUnmount();
    }

    private void IncrementClicks()
    {
        _clicks++;
        StateHasChanged();
    }

    private void TogglePopover()
    {
        _popoverOpen = !_popoverOpen;
        StateHasChanged();
    }

    private void ClosePopover()
    {
        if (!_popoverOpen) return;
        _popoverOpen = false;
        StateHasChanged();
    }

    private void ToggleGuard()
    {
        _blockLeave = !_blockLeave;
        if (_blockLeave)
        {
            if (!ReferenceEquals(_guardNavigator, Navigator))
            {
                _guardNavigator?.UnregisterLeaveGuard(this);
                _guardNavigator = Navigator;
            }

            _guardNavigator?.RegisterLeaveGuard(this);
        }
        else
        {
            _guardNavigator?.UnregisterLeaveGuard(this);
            _guardNavigator = null;
        }

        StateHasChanged();
    }

    /// <inheritdoc />
    public string GetParityStateSummary() =>
        $"clicks={_clicks};popover={(_popoverOpen ? "open" : "closed")};guard={(_blockLeave ? "on" : "off")};line={_singleLine};area={_multiLine};route={CurrentRoute}";
}
