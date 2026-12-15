using Ravia.Controls;

namespace Ravia.Samples.M7d.Web.Showcases;

/// <summary>
/// Interactive Wave 5B (<c>C5a</c>) showcase combining <c>Ravia.Controls</c> v1+v2 Accessibility v2
/// semantics (<see cref="TabBar"/>, <see cref="Switch"/>, <see cref="Checkbox"/>, <see cref="Slider"/>,
/// <see cref="ProgressBar"/>) with SPA <see cref="Navigation.NavLink"/> routing.
/// </summary>
public sealed partial class WebControlsNavShowcase
{
    private readonly TabItem[] _tabs =
    [
        new("inputs", "Inputs"),
        new("progress", "Progress"),
        new("routes", "Routes"),
    ];

    private readonly RaviaCallback<int> _onTabChanged;
    private int _selectedTab;
    private bool _notificationsEnabled = true;
    private bool _acceptedTerms;
    private double _sliderValue = 65.0;

    /// <summary>Creates a new <see cref="WebControlsNavShowcase"/>.</summary>
    public WebControlsNavShowcase()
    {
        _onTabChanged = new RaviaCallback<int>(this, static (owner, index) => ((WebControlsNavShowcase)owner).OnTabChanged(index));
    }

    private int _sliderPercent => (int)_sliderValue;

    private void OnTabChanged(int index)
    {
        if (_selectedTab == index)
        {
            return;
        }

        _selectedTab = index;
        StateHasChanged();
    }
}
