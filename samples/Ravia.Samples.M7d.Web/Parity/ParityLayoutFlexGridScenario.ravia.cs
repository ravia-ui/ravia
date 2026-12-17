namespace Ravia.Samples.M7d.Web.Parity;

/// <summary>Scenario 1 (<c>layout-flex-grid</c>): Flexbox, wrap, shrink/grow, CSS Grid, aspect-ratio, and responsive breakpoints.</summary>
public sealed partial class ParityLayoutFlexGridScenario : IParityScenarioComponent
{
    private bool _autoFit;

    [CascadingParameter]
    public ViewportInfo Viewport { get; set; }

    private string SizeClassLabel => Viewport.SizeClass switch
    {
        WindowSizeClass.Compact => "Compact",
        WindowSizeClass.Medium => "Medium",
        _ => "Expanded",
    };

    private void ToggleGridMode()
    {
        _autoFit = !_autoFit;
        StateHasChanged();
    }

    /// <inheritdoc />
    public string GetParityStateSummary() => $"grid={(_autoFit ? "autofit" : "fixed3")}";
}
