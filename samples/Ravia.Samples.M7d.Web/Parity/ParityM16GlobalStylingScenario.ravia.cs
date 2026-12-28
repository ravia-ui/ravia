namespace Ravia.Samples.M7d.Web.Parity;

/// <summary>
/// Scenario 9 (<c>m16-global-styling</c>): Default, Glass and Compact on one mounted view. This project has no
/// stylesheets, so the wrapper must not use variants, scopes or public classes itself.
/// </summary>
public sealed partial class ParityM16GlobalStylingScenario : RaviaComponent, IParityScenarioComponent
{
    private int _clicks;

    /// <inheritdoc />
    public string GetParityStateSummary() => $"clicks={_clicks}";

    private void Increment()
    {
        _clicks++;
        StateHasChanged();
    }
}
