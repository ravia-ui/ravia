namespace Ravia.Samples.M15;

/// <summary>
/// Coordinator-owned tab shell routing to the shared <c>M15</c> overview scene and the isolated
/// per-lane showcase slots (<c>LaneA</c> through <c>LaneE</c>).
/// </summary>
public partial class M15ShowcaseShell : RaviaComponent
{
    private int _activeTab;

    /// <summary>Creates the showcase shell defaulting to the Overview tab.</summary>
    public M15ShowcaseShell()
        : this(initialTab: 0)
    {
    }

    /// <summary>Creates the showcase shell at <paramref name="initialTab"/> (<c>0..=5</c>).</summary>
    public M15ShowcaseShell(int initialTab)
    {
        _activeTab = Math.Clamp(initialTab, 0, 5);
    }

    private string ActiveTabLabel => _activeTab switch
    {
        1 => "Lane A",
        2 => "Lane B",
        3 => "Lane C",
        4 => "Lane D",
        5 => "Lane E",
        _ => "Overview",
    };

    private void SelectSharedTab() => SetTab(0);
    private void SelectLaneATab() => SetTab(1);
    private void SelectLaneBTab() => SetTab(2);
    private void SelectLaneCTab() => SetTab(3);
    private void SelectLaneDTab() => SetTab(4);
    private void SelectLaneETab() => SetTab(5);

    private void SetTab(int tab)
    {
        if (_activeTab != tab)
        {
            _activeTab = tab;
            StateHasChanged();
        }
    }
}
