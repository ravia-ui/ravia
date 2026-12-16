using Ravia.Maps;
using Ravia.Navigation;

namespace Ravia.Samples.M7d.Web.Browser;

public partial class BrowserShowcaseApp
{
    private int _activeTab;
    private int _count;
    private string _note = string.Empty;
    private bool _popoverOpen;
    private readonly MapController _mapController = new(new GeoPoint(52.2297, 21.0122), zoom: 11.5);
    private readonly IMapTileSource _tileSource = MapTileSources.CreateOpenStreetMap("RaviaShowcase/0.1");

    public bool IsWebGpuHost { get; init; }

    private void SelectOverviewTab() => SelectTab(0);
    private void SelectAtlasTab() => SelectTab(1);
    private void SelectCssSpaTab() => SelectTab(2);
    private void SelectBridgesTab() => SelectTab(3);
    private void SelectWebGpuInteractiveTab() => SelectTab(4);
    private void SelectDomParityTab() => SelectTab(5);
    private void SelectControlsNavTab() => SelectTab(6);
    private void SelectRichTextA2UiTab() => SelectTab(7);
    private void SelectMediaMapsTab() => SelectTab(8);

    private void SelectTab(int tab)
    {
        if (_activeTab == tab)
        {
            return;
        }

        _activeTab = tab;
        StateHasChanged();
    }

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
