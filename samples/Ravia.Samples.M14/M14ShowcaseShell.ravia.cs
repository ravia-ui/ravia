namespace Ravia.Samples.M14;

/// <summary>
/// Coordinator-owned tab shell routing to the shared <c>M14</c> benchmark form and the isolated
/// per-lane showcase slots (<c>A</c>, <c>C</c>, <c>D</c>, <c>E</c>).
/// </summary>
public partial class M14ShowcaseShell : RaviaComponent
{
    private readonly RaviaRendererMode _requestedMode;
    private int _activeTab;

    /// <summary>Creates the showcase shell defaulting to the Shared Form tab in <see cref="RaviaRendererMode.Auto"/> mode.</summary>
    public M14ShowcaseShell()
        : this(initialTab: 0, requestedMode: RaviaRendererMode.Auto)
    {
    }

    /// <summary>Creates the showcase shell at <paramref name="initialTab"/> (<c>0..=4</c>).</summary>
    public M14ShowcaseShell(int initialTab, RaviaRendererMode requestedMode = RaviaRendererMode.Auto)
    {
        _activeTab = Math.Clamp(initialTab, 0, 4);
        _requestedMode = requestedMode;
    }

    private string RequestedModeLabel => _requestedMode switch
    {
        RaviaRendererMode.HardwareOnly => "HardwareOnly",
        RaviaRendererMode.SoftwareOnly => "SoftwareOnly",
        _ => "Auto",
    };

    private string ActiveTabLabel => _activeTab switch
    {
        1 => "Lane A",
        2 => "Lane C",
        3 => "Lane D",
        4 => "Lane E",
        _ => "Shared",
    };

    private void SelectSharedTab() => SetTab(0);
    private void SelectLaneATab() => SetTab(1);
    private void SelectLaneCTab() => SetTab(2);
    private void SelectLaneDTab() => SetTab(3);
    private void SelectLaneETab() => SetTab(4);

    private void SetTab(int tab)
    {
        if (_activeTab != tab)
        {
            _activeTab = tab;
            StateHasChanged();
        }
    }
}
